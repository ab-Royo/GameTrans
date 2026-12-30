using System.IO;
using System.Text;
using System.Text.Json;

namespace GameTrans.Core;

public static class SettingsStore
{
    public static string AppDir { get; } = AppContext.BaseDirectory;

    public static string DataDir { get; } =
        Environment.GetEnvironmentVariable("GAMETRANS_DATA") is { Length: > 0 } env
            ? env
            : File.Exists(Path.Combine(AppDir, "portable.txt"))
                ? AppDir
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GameTrans");

    public static string SettingsPath => Path.Combine(DataDir, "settings.json");
    public static string LogPath => Path.Combine(DataDir, "GameTrans.log");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath, Encoding.UTF8);
                var s = Deserialize(json);
                if (s != null) return s;
            }
        }
        catch (Exception ex)
        {
            Log.Warn("读取配置失败，使用默认值: " + ex.Message);
        }

        var def = new AppSettings();
        def.Normalize();
        return def;
    }

    /// <summary>
    /// 反序列化配置并完成旧格式迁移（1.7.x 的单目标游戏 → 游戏列表）。
    /// 迁移只依据原始 JSON 里是否存在 <c>games</c> 字段判断，迁移后保存即写入新格式。
    /// </summary>
    internal static AppSettings? Deserialize(string json)
    {
        var s = JsonSerializer.Deserialize<AppSettings>(json, AppSettings.JsonOpts);
        if (s == null) return null;

        var legacy = ReadLegacy(json);
        if (legacy != null)
        {
            s.Games = GamesOptions.FromLegacy(legacy.GameName, legacy.Region, legacy.Glossary);
            Log.Info("已迁移旧配置：目标游戏 → " + s.Games.Current);
        }

        s.Normalize();
        return s;
    }

    /// <summary>1.7.x 及更早版本的单一目标游戏字段（只读，用于迁移）。</summary>
    private sealed class LegacyConfig
    {
        public string? GameName { get; set; }
        public RegionOptions? Region { get; set; }
        public List<GlossaryEntry>? Glossary { get; set; }
    }

    private static LegacyConfig? ReadLegacy(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;

        // 新格式已含 games：不再读取旧字段，避免重复迁移覆盖用户改动
        if (root.TryGetProperty("games", out _)) return null;

        var legacy = new LegacyConfig();
        if (root.TryGetProperty("region", out var region) && region.ValueKind == JsonValueKind.Object)
            legacy.Region = JsonSerializer.Deserialize<RegionOptions>(region.GetRawText(), AppSettings.JsonOpts);

        if (root.TryGetProperty("prompt", out var prompt) && prompt.ValueKind == JsonValueKind.Object)
        {
            if (prompt.TryGetProperty("gameName", out var gameName) && gameName.ValueKind == JsonValueKind.String)
                legacy.GameName = gameName.GetString();
            if (prompt.TryGetProperty("glossary", out var glossary) && glossary.ValueKind == JsonValueKind.Array)
                legacy.Glossary = JsonSerializer.Deserialize<List<GlossaryEntry>>(glossary.GetRawText(),
                    AppSettings.JsonOpts);
        }

        return legacy;
    }

    public static void Save(AppSettings s)
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            var json = JsonSerializer.Serialize(s, AppSettings.JsonOpts);
            File.WriteAllText(SettingsPath, json, new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            Log.Error("保存配置失败: " + ex);
        }
    }

    public static void SaveApiKey(AppSettings s, string plain) =>
        s.Api.ApiKeyProtected = ProtectKey(plain);

    public static string ReadApiKey(AppSettings s) => UnprotectKey(s.Api.ApiKeyProtected);

    /// <summary>保存某个自定义接口的 API Key（DPAPI 加密，与 DeepSeek Key 同一方式）。</summary>
    public static void SaveCustomApiKey(CustomApiProfile profile, string plain) =>
        profile.ApiKeyProtected = ProtectKey(plain);

    /// <summary>读取某个自定义接口的 API Key 明文（仅内存使用，不落盘、不写日志）。</summary>
    public static string ReadCustomApiKey(CustomApiProfile? profile) =>
        profile == null ? "" : UnprotectKey(profile.ApiKeyProtected);

    /// <summary>保存自定义语音接口的 API Key（DPAPI 加密）。</summary>
    public static void SaveVoiceApiKey(AppSettings s, string plain) =>
        s.Voice.CustomApiKeyProtected = ProtectKey(plain);

    /// <summary>读取自定义语音接口的 API Key 明文（仅内存使用）。</summary>
    public static string ReadVoiceApiKey(AppSettings s) => UnprotectKey(s.Voice.CustomApiKeyProtected);

    private static string ProtectKey(string plain)
    {
        if (string.IsNullOrWhiteSpace(plain)) return "";
        var cipher = Win32.Protect(Encoding.UTF8.GetBytes(plain.Trim()));
        return cipher == null ? "" : Convert.ToBase64String(cipher);
    }

    private static string UnprotectKey(string? protectedBase64)
    {
        if (string.IsNullOrEmpty(protectedBase64)) return "";
        try
        {
            var cipher = Convert.FromBase64String(protectedBase64);
            var plain = Win32.Unprotect(cipher);
            return plain == null ? "" : Encoding.UTF8.GetString(plain);
        }
        catch
        {
            return "";
        }
    }
}

public static class Log
{
    private static readonly object Gate = new();

    public static void Info(string msg) => Write("INFO", msg);
    public static void Warn(string msg) => Write("WARN", msg);
    public static void Error(string msg) => Write("ERROR", msg);

    private static void Write(string level, string msg)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(SettingsStore.DataDir);
                var fi = new FileInfo(SettingsStore.LogPath);
                if (fi.Exists && fi.Length > 2 * 1024 * 1024)
                {
                    var bak = SettingsStore.LogPath + ".1";
                    File.Delete(bak);
                    File.Move(SettingsStore.LogPath, bak);
                }

                File.AppendAllText(SettingsStore.LogPath,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {msg}{Environment.NewLine}",
                    Encoding.UTF8);
            }
        }
        catch
        {
            // 日志失败不影响主流程
        }
    }
}
