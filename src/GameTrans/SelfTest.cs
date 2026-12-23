using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameTrans.Core;
using GameTrans.UI;

namespace GameTrans;

/// <summary>无界面自检：验证截图、PNG 编码、叠加层离屏渲染与请求体结构，不弹任何窗口。</summary>
internal static class SelfTest
{
    public static int Run(string[] args)
    {
        var outDir = args.Length > 1 && !args[1].StartsWith('-')
            ? args[1]
            : Path.Combine(Path.GetTempPath(), "GameTrans-selftest");
        Directory.CreateDirectory(outDir);

        bool headless = args.Any(a => a.Equals("--headless", StringComparison.OrdinalIgnoreCase));

        var log = new StringBuilder();
        int failures = 0;

        void Step(string name, Action body)
        {
            try
            {
                body();
                log.AppendLine($"[ OK ] {name}");
            }
            catch (Exception ex)
            {
                failures++;
                log.AppendLine($"[FAIL] {name}: {ex.GetType().Name}: {ex.Message}");
                log.AppendLine("       " + (ex.StackTrace ?? "").Replace(Environment.NewLine, Environment.NewLine + "       "));
            }
        }

        Step("配置默认值与夹紧", () =>
        {
            var s = new AppSettings();
            s.Overlay.BgOpacity = 5.0;
            s.Api.MaxTokens = 999999;
            s.Overlay.BgColor = "zzz";
            s.Normalize();
            if (s.Overlay.BgOpacity > 1.0) throw new Exception("BgOpacity 未夹紧");
            if (s.Api.MaxTokens > 8192) throw new Exception("MaxTokens 未夹紧");
            if (!s.Overlay.BgColor.StartsWith('#')) throw new Exception("颜色未归一化: " + s.Overlay.BgColor);
            if (s.Ui.Language != Loc.Chinese) throw new Exception("默认界面语言应为中文");
            if (s.Api.Site != ApiSites.China) throw new Exception("中文界面默认目标 API 应为中国站");
            if (s.Prompt.TargetLanguage != Languages.Chinese) throw new Exception("默认目标语言应为中文");
            if (s.Prompt.SourceLanguage != Languages.Auto) throw new Exception("默认源语言应为 auto");
            if (s.Prompt.InputTargetLanguage != Languages.English) throw new Exception("F9 默认目标语言应为英文");
            if (s.Behavior.SimulateInput) throw new Exception("模拟输入默认应关闭");
            if (!s.Behavior.CopyInputResult) throw new Exception("F9 默认应自动复制到剪贴板");
            if (s.Api.EnableThinking) throw new Exception("「打开思考」默认应关闭");
            if (s.Api.ScreenshotDetail != "auto")
                throw new Exception("截图细节默认应为 auto: " + s.Api.ScreenshotDetail);
            if (!s.Overlay.ExcludeFromCapture) throw new Exception("叠加层默认应从截图 / 录制中排除");
            if (s.Behavior.CheckUpdates) throw new Exception("启动时自动检查更新默认应关闭");
            if (s.Games.Current != Games.Generic) throw new Exception("默认目标游戏应为「通用」");
            if (s.Games.List.Count != 1 || !s.Games.List[0].IsGeneric)
                throw new Exception("默认应只内置一个「通用」游戏");

            var json = JsonSerializer.Serialize(s, AppSettings.JsonOpts);
            var back = JsonSerializer.Deserialize<AppSettings>(json, AppSettings.JsonOpts)
                       ?? throw new Exception("反序列化失败");
            if (Math.Abs(back.Overlay.BgOpacity - s.Overlay.BgOpacity) > 1e-9) throw new Exception("往返不一致");
            if (back.Ui.Language != s.Ui.Language || back.Api.Site != s.Api.Site) throw new Exception("语言/站点未往返");
            if (back.Behavior.SimulateInput) throw new Exception("模拟输入往返异常");
            if (back.Api.EnableThinking) throw new Exception("思考开关关闭状态未往返");

            s.Behavior.SimulateInput = true;
            var simJson = JsonSerializer.Serialize(s, AppSettings.JsonOpts);
            var simBack = JsonSerializer.Deserialize<AppSettings>(simJson, AppSettings.JsonOpts)
                          ?? throw new Exception("模拟输入反序列化失败");
            if (!simBack.Behavior.SimulateInput) throw new Exception("模拟输入未往返");

            s.Api.EnableThinking = true;
            var thinkJson = JsonSerializer.Serialize(s, AppSettings.JsonOpts);
            var thinkBack = JsonSerializer.Deserialize<AppSettings>(thinkJson, AppSettings.JsonOpts)
                            ?? throw new Exception("思考开关反序列化失败");
            if (!thinkBack.Api.EnableThinking) throw new Exception("思考开关开启状态未往返");
            s.Api.EnableThinking = false;

            s.Api.ScreenshotDetail = "low";
            var detailJson = JsonSerializer.Serialize(s, AppSettings.JsonOpts);
            using (var detailDoc = JsonDocument.Parse(detailJson))
            {
                var apiNode = detailDoc.RootElement.GetProperty("api");
                if (apiNode.TryGetProperty("detail", out _))
                    throw new Exception("旧 detail 配置字段仍被序列化");
                if (apiNode.GetProperty("screenshotDetail").GetString() != "low")
                    throw new Exception("新 screenshotDetail 配置未写入");
            }
            var detailBack = JsonSerializer.Deserialize<AppSettings>(detailJson, AppSettings.JsonOpts)
                             ?? throw new Exception("截图细节反序列化失败");
            if (detailBack.Api.ScreenshotDetail != "low") throw new Exception("截图细节未往返");

            // 旧字段 detail 作废：保留在旧配置里也不应被读取，新配置仍为默认 auto。
            var legacyDetail = JsonSerializer.Deserialize<AppSettings>("{\"api\":{\"detail\":\"low\"}}",
                                    AppSettings.JsonOpts) ?? throw new Exception("旧 detail 配置反序列化失败");
            legacyDetail.Normalize();
            if (legacyDetail.Api.ScreenshotDetail != "auto")
                throw new Exception("旧 detail 字段不应覆盖新 screenshotDetail 默认值");

            s.Api.ScreenshotDetail = "invalid";
            s.Normalize();
            if (s.Api.ScreenshotDetail != "auto") throw new Exception("非法截图细节未回退 auto");
            s.Api.ScreenshotDetail = "auto";

            // 关闭「从截图 / 录制中排除」后必须原样往返（关闭状态不能被默认值覆盖回去）
            s.Overlay.ExcludeFromCapture = false;
            var capJson = JsonSerializer.Serialize(s, AppSettings.JsonOpts);
            var capBack = JsonSerializer.Deserialize<AppSettings>(capJson, AppSettings.JsonOpts)
                          ?? throw new Exception("叠加层排除标记反序列化失败");
            if (capBack.Overlay.ExcludeFromCapture) throw new Exception("叠加层排除标记未往返");
            s.Overlay.ExcludeFromCapture = true;

            File.WriteAllText(Path.Combine(outDir, "settings.sample.json"), json);
        });

        Step("叠加层位置求解（覆盖 / 上 / 下 / 左 / 右）", () =>
        {
            // 默认覆盖，未知值归一化为覆盖
            var s = new AppSettings();
            s.Normalize();
            if (s.Overlay.Placement != "overlay")
                throw new Exception("叠加层默认位置应为覆盖: " + s.Overlay.Placement);
            if (OverlayLayout.Parse(null) != OverlayPlacement.Overlay)
                throw new Exception("空位置应解析为覆盖");

            foreach (var code in new[] { "above", "below", "left", "right" })
            {
                var t = new AppSettings();
                t.Overlay.Placement = code;
                t.Normalize();
                if (t.Overlay.Placement != code)
                    throw new Exception($"合法位置被改写: {code} -> {t.Overlay.Placement}");
                if (OverlayLayout.Parse(code) == OverlayPlacement.Overlay)
                    throw new Exception("位置解析失败: " + code);
            }

            s.Overlay.Placement = "diagonal";
            s.Normalize();
            if (s.Overlay.Placement != "overlay")
                throw new Exception("非法位置应回退为覆盖: " + s.Overlay.Placement);

            var right = new AppSettings();
            right.Overlay.Placement = "right";
            var json = JsonSerializer.Serialize(right, AppSettings.JsonOpts);
            var back = JsonSerializer.Deserialize<AppSettings>(json, AppSettings.JsonOpts)
                       ?? throw new Exception("叠加层位置反序列化失败");
            if (back.Overlay.Placement != "right")
                throw new Exception("叠加层位置未往返: " + back.Overlay.Placement);

            var region = new Rect(600, 100, 400, 120);
            var work = new Rect(0, 0, 1920, 1080);

            // 覆盖：与选区左上对齐、同宽；译文更高时向下扩展，字号不变
            var cover = OverlayLayout.Cover(region, work, 80);
            if (cover.Bounds != new Rect(600, 100, 400, 120) || cover.Used != OverlayPlacement.Overlay)
                throw new Exception("覆盖位置异常: " + cover.Bounds);
            var coverTall = OverlayLayout.Cover(region, work, 320);
            if (coverTall.Bounds != new Rect(600, 100, 400, 320))
                throw new Exception("覆盖模式未按文本向下扩展: " + coverTall.Bounds);

            // 下方 / 上方：贴边、同宽
            var below = OverlayLayout.Beside(OverlayPlacement.Below, region, work, 80);
            if (below.Bounds != new Rect(600, 220, 400, 80) || below.Flipped || below.FellBack)
                throw new Exception("下方位置异常: " + below.Bounds);
            var above = OverlayLayout.Beside(OverlayPlacement.Above, region, work, 80);
            if (above.Bounds != new Rect(600, 20, 400, 80))
                throw new Exception("上方位置异常: " + above.Bounds);

            // 底部选区：下方放不下 → 翻到上方
            var flip = OverlayLayout.Beside(OverlayPlacement.Below, new Rect(600, 900, 400, 120), work, 80);
            if (flip.Used != OverlayPlacement.Above || !flip.Flipped || flip.Bounds.Top != 820)
                throw new Exception("下方空间不足时未翻到上方: " + flip);

            // 上下都放不下 → 回退为覆盖
            var fallback = OverlayLayout.Beside(OverlayPlacement.Below, new Rect(600, 40, 400, 1000), work, 200);
            if (!fallback.FellBack || fallback.Used != OverlayPlacement.Overlay)
                throw new Exception("上下都放不下时应回退为覆盖: " + fallback);

            // 左 / 右：与选区同宽、贴边
            var rightSide = OverlayLayout.Beside(OverlayPlacement.Right, region, work, 80);
            if (rightSide.Bounds != new Rect(1000, 100, 400, 80))
                throw new Exception("右侧位置异常: " + rightSide.Bounds);
            var leftSide = OverlayLayout.Beside(OverlayPlacement.Left, region, work, 80);
            if (leftSide.Bounds != new Rect(200, 100, 400, 80))
                throw new Exception("左侧位置异常: " + leftSide.Bounds);

            // 右侧放不下 → 翻到左侧
            var flipLeft = OverlayLayout.Beside(OverlayPlacement.Right, new Rect(1400, 100, 400, 120), work, 80);
            if (flipLeft.Used != OverlayPlacement.Left || !flipLeft.Flipped || flipLeft.Bounds.Left != 1000)
                throw new Exception("右侧空间不足时未翻到左侧: " + flipLeft);

            // 选区比两侧空间都宽 → 回退为覆盖
            var wideFallback = OverlayLayout.Beside(OverlayPlacement.Right, new Rect(200, 100, 1600, 120), work, 80);
            if (!wideFallback.FellBack || wideFallback.Bounds.Width != 1600)
                throw new Exception("左右都放不下时应回退为覆盖: " + wideFallback);

            // 左 / 右：竖直方向夹在工作区内
            var lowRight = OverlayLayout.Beside(OverlayPlacement.Right, new Rect(1000, 1000, 400, 60), work, 200);
            if (lowRight.Bounds.Top != 880)
                throw new Exception("贴边高度应夹在工作区内: " + lowRight.Bounds);
        });

        Step("目标游戏与每游戏保存的区域 / 术语表", () =>
        {
            var s = new AppSettings();
            s.Normalize();
            if (s.Games.Current != Games.Generic) throw new Exception("默认当前游戏应为通用");

            var apex = s.Games.Add("Apex");
            s.Games.Add("LOL");
            if (s.Games.List.Count != 3) throw new Exception("新增游戏后数量异常: " + s.Games.List.Count);
            if (!ReferenceEquals(s.Games.Add("apex"), apex)) throw new Exception("重名新增应复用已有游戏");

            // Apex：设置自己的区域与术语表
            if (!s.Games.SetCurrent("Apex")) throw new Exception("切换到 Apex 失败");
            s.Region.HasRegion = true;
            s.Region.Left = 100;
            s.Region.Top = 200;
            s.Region.Right = 500;
            s.Region.Bottom = 340;
            s.Glossary.Add(new GlossaryEntry { Term = "烤肠", Meaning = "敌方狙击手" });
            s.Normalize();
            if (!s.Region.IsUsable || s.Region.Width != 400) throw new Exception("Apex 区域未保存");
            if (s.Glossary.Count != 1) throw new Exception("Apex 术语表未保存");

            // LOL：区域与术语表互相隔离
            if (!s.Games.SetCurrent("LOL")) throw new Exception("切换到 LOL 失败");
            if (s.Region.IsUsable || s.Region.Width != 0) throw new Exception("LOL 不应继承 Apex 的区域");
            if (s.Glossary.Count != 0) throw new Exception("LOL 不应继承 Apex 的术语表");
            s.Glossary.Add(new GlossaryEntry { Term = "GG", Meaning = "打完这局" });

            // 切回 Apex：数据仍在
            s.Games.SetCurrent("Apex");
            if (s.Region.Width != 400) throw new Exception("切回 Apex 后区域丢失");
            if (s.Glossary.Count != 1 || s.Glossary[0].Term != "烤肠") throw new Exception("切回 Apex 后术语表丢失");
            s.Normalize();

            // 序列化往返：游戏、当前选择、各自区域 / 术语表都要保留，派生属性不落盘
            var round = JsonSerializer.Serialize(s, AppSettings.JsonOpts);
            var back = JsonSerializer.Deserialize<AppSettings>(round, AppSettings.JsonOpts)
                       ?? throw new Exception("游戏配置反序列化失败");
            back.Normalize();
            if (back.Games.Current != "Apex") throw new Exception("当前游戏未往返: " + back.Games.Current);
            var apexBack = back.Games.Find("Apex");
            if (apexBack == null) throw new Exception("游戏列表未往返");
            if (!apexBack.Region.IsUsable || apexBack.Region.Width != 400)
                throw new Exception("每游戏区域未往返");
            if (apexBack.Glossary.Count != 1 || apexBack.Glossary[0].Term != "烤肠")
                throw new Exception("每游戏术语表未往返");
            if (round.Contains("displayName", StringComparison.Ordinal) ||
                round.Contains("currentProfile", StringComparison.Ordinal))
                throw new Exception("派生属性不应写入配置");
            File.WriteAllText(Path.Combine(outDir, "settings.games.sample.json"), round);

            // 通用不可删除，其它可删除（删除当前游戏时回落到通用）
            if (s.Games.Remove(Games.Generic)) throw new Exception("内置「通用」不应被删除");
            if (!s.Games.Remove("LOL")) throw new Exception("删除 LOL 失败");
            if (s.Games.Find("LOL") != null) throw new Exception("LOL 删除后仍存在");
            s.Games.SetCurrent("Apex");
            if (!s.Games.Remove("Apex")) throw new Exception("删除当前游戏失败");
            if (s.Games.Current != Games.Generic) throw new Exception("删除当前游戏后应回落到通用");

            // 归一化：去空、去重、内置置顶
            var messy = new GamesOptions();
            messy.List.Add(new GameProfile { Name = "B" });
            messy.List.Add(new GameProfile { Name = "b" });
            messy.List.Add(new GameProfile { Name = "  " });
            messy.List.Add(new GameProfile { Name = Games.Generic });
            messy.Current = "b";
            messy.Normalize();
            if (messy.List.Count != 2) throw new Exception("游戏列表去重异常: " + messy.List.Count);
            if (!messy.List[0].IsGeneric) throw new Exception("内置「通用」应置顶");
            if (messy.Current != "B") throw new Exception("当前游戏名称未归一化: " + messy.Current);
        });

        Step("旧版单一目标游戏配置迁移", () =>
        {
            const string legacy = """
            {
              "ui": { "language": "zh" },
              "api": { "site": "cn", "model": "deepseek-flash" },
              "prompt": {
                "gameName": "Apex",
                "sourceLanguage": "auto",
                "targetLanguage": "zh",
                "inputSourceLanguage": "zh",
                "inputTargetLanguage": "en",
                "outputMode": "translated",
                "glossary": [ { "term": "B点", "meaning": "地图西侧的占领点" } ]
              },
              "region": { "hasRegion": true, "left": 10, "top": 20, "right": 410, "bottom": 150 }
            }
            """;

            var s = SettingsStore.Deserialize(legacy) ?? throw new Exception("旧配置迁移失败");
            if (s.Games.Current != "Apex") throw new Exception("自定义作品名应迁移为当前游戏: " + s.Games.Current);
            if (s.Games.List.Count != 2) throw new Exception("迁移后应包含「通用」与自定义游戏");
            if (!s.Region.IsUsable || s.Region.Width != 400) throw new Exception("旧区域未迁移到自定义游戏");
            if (s.Glossary.Count != 1) throw new Exception("旧术语表未迁移到自定义游戏");

            var legacyDefault = legacy.Replace("\"gameName\": \"Apex\"", "\"gameName\": \"战狗\"");
            var d = SettingsStore.Deserialize(legacyDefault) ?? throw new Exception("旧默认作品名迁移失败");
            if (d.Games.Current != Games.Generic) throw new Exception("旧默认作品名应并入「通用」: " + d.Games.Current);
            if (d.Games.List.Count != 1) throw new Exception("旧默认作品名不应额外新建游戏");
            if (!d.Region.IsUsable || d.Glossary.Count != 1) throw new Exception("旧默认作品数据未并入通用");

            // 新格式再次读取时不应重复迁移
            var migratedJson = JsonSerializer.Serialize(s, AppSettings.JsonOpts);
            var again = SettingsStore.Deserialize(migratedJson) ?? throw new Exception("新格式读取失败");
            if (again.Games.List.Count != 2 || again.Games.Current != "Apex")
                throw new Exception("新格式配置被重复迁移: " + again.Games.Current);
        });

        Step("提示词目标游戏（通用 / 具体作品）", () =>
        {
            var generic = new AppSettings();
            generic.Normalize();
            var genericSystem = Prompts.System(generic);
            var genericText = Prompts.TextSystem(generic);
            if (!genericSystem.Contains("PC 游戏", StringComparison.Ordinal))
                throw new Exception("「通用」画面翻译提示词缺少通用表述");
            if (genericSystem.Contains("《通用》", StringComparison.Ordinal) ||
                genericText.Contains("《通用》", StringComparison.Ordinal))
                throw new Exception("「通用」不应作为作品名写入提示词");

            var named = new AppSettings();
            named.Games.Add("Apex");
            named.Games.SetCurrent("Apex");
            named.Normalize();
            if (!Prompts.System(named).Contains("《Apex》", StringComparison.Ordinal))
                throw new Exception("具体作品名未写入画面翻译提示词");
            if (!Prompts.TextSystem(named).Contains("《Apex》", StringComparison.Ordinal))
                throw new Exception("具体作品名未写入 F9 提示词");

            File.WriteAllText(Path.Combine(outDir, "prompt.games.txt"),
                "== 通用 · 画面翻译 ==\n" + genericSystem +
                "\n\n== Apex · 画面翻译 ==\n" + Prompts.System(named));
        });

        Step("更新检查解析与版本比较", () =>
        {
            if (UpdateChecker.ParseVersion("v1.8.0") != new Version(1, 8, 0, 0))
                throw new Exception("v1.8.0 版本解析异常");
            if (UpdateChecker.ParseVersion("1.8") != new Version(1, 8, 0, 0))
                throw new Exception("1.8 版本解析异常");
            if (UpdateChecker.ParseVersion("v1.8.0-beta.1") != new Version(1, 8, 0, 0))
                throw new Exception("预发布 tag 解析异常");
            if (UpdateChecker.ParseVersion("latest") != null)
                throw new Exception("非法版本号不应解析成功");

            if (!UpdateChecker.IsNewer("v1.9.0", "1.8.0")) throw new Exception("1.9.0 应识别为更新");
            if (UpdateChecker.IsNewer("1.7.9", "1.8.0")) throw new Exception("1.7.9 不应识别为更新");
            if (UpdateChecker.IsNewer("v1.8.0", "1.8.0")) throw new Exception("同版本不应识别为更新");
            if (!UpdateChecker.IsNewer("v1.10.0", "1.9.9")) throw new Exception("1.10.0 应高于 1.9.9");
            if (UpdateChecker.IsNewer("bad", "1.8.0")) throw new Exception("非法 tag 不应识别为更新");

            const string gitHubJson = """
            {
              "tag_name": "v9.9.9",
              "html_url": "https://github.com/ab-Royo/GameTrans/releases/tag/v9.9.9",
              "name": "9.9.9：示例更新",
              "body": "示例更新说明"
            }
            """;
            var release = UpdateChecker.ParseGitHubJson(gitHubJson)
                          ?? throw new Exception("GitHub API JSON 解析失败");
            if (release.Version != "v9.9.9") throw new Exception("tag 解析异常: " + release.Version);
            if (!release.Url.EndsWith("/tag/v9.9.9", StringComparison.Ordinal))
                throw new Exception("Release 链接解析异常: " + release.Url);

            var jina = "Title: \n\nMarkdown Content:\n" + gitHubJson + "\n\n尾部说明";
            if (UpdateChecker.ParseJinaReader(jina)?.Version != "v9.9.9")
                throw new Exception("Jina 输出解析失败");

            const string jsDelivrJson = """
            { "versions": [ { "version": "1.6.0" }, { "version": "1.10.0" }, { "version": "1.9.9" } ] }
            """;
            var fallback = UpdateChecker.ParseJsDelivr(jsDelivrJson)
                           ?? throw new Exception("jsDelivr 版本列表解析失败");
            if (fallback.Version != "1.10.0")
                throw new Exception("jsDelivr 最大版本选择异常: " + fallback.Version);
            if (!fallback.Url.EndsWith("/tag/v1.10.0", StringComparison.Ordinal))
                throw new Exception("jsDelivr Release 链接异常: " + fallback.Url);

            if (UpdateChecker.Sources.Length < 4) throw new Exception("更新源数量不足");
            if (UpdateChecker.Sources[0].Name != "GitHub") throw new Exception("首个更新源应为 GitHub 直连");
            if (!UpdateChecker.Sources.Any(src => src.Url.Contains("gh-proxy.com", StringComparison.Ordinal)))
                throw new Exception("缺少 gh-proxy 镜像源");
            if (!UpdateChecker.Sources.Any(src => src.Url.Contains("r.jina.ai", StringComparison.Ordinal)))
                throw new Exception("缺少 Jina 镜像源");
            if (!UpdateChecker.Sources.Any(src => src.Url.Contains("data.jsdelivr.com", StringComparison.Ordinal)))
                throw new Exception("缺少 jsDelivr 兜底源");

            File.WriteAllText(Path.Combine(outDir, "update.sample.txt"),
                "sources:\n" +
                string.Join("\n", UpdateChecker.Sources.Select(s => $"- {s.Name}: {s.Url}")) +
                "\n\nlatest=9.9.9 url=" + release.Url +
                "\njsDelivr latest=" + fallback.Version);
        });

        Step("启动页更新状态展示（不弹窗）", () =>
        {
            Loc.SetLanguage(Loc.Chinese);
            var s = new AppSettings();
            s.Normalize();
            var w = new StartupWindow(s, _ => { }, () => { }, () => { }, () => { }, () => { }, _ => { });

            w.SetUpdateChecking();
            if (!w.UpdateTextForTest.Contains("检查中", StringComparison.Ordinal))
                throw new Exception("检查中状态未显示: " + w.UpdateTextForTest);

            w.SetUpdate(new UpdateProbe
            {
                Status = UpdateStatus.NewVersion,
                LatestVersion = "v9.9.9",
                ReleaseUrl = AppLinks.Releases + "/tag/v9.9.9",
                ReleaseTitle = "9.9.9：示例更新",
            });
            if (!w.UpdateTextForTest.Contains("v9.9.9", StringComparison.Ordinal))
                throw new Exception("新版本号未显示: " + w.UpdateTextForTest);
            if (w.UpdateLinksVisibilityForTest != Visibility.Visible || w.UpdateLinkCountForTest < 2)
                throw new Exception("新版本应显示 GitHub 与 QQ 群两个更新入口");
            if (!w.UpdateTextForTest.Contains("当前", StringComparison.Ordinal))
                throw new Exception("新版本提示缺少当前版本: " + w.UpdateTextForTest);

            w.SetUpdate(new UpdateProbe { Status = UpdateStatus.UpToDate });
            if (!w.UpdateTextForTest.Contains("已是最新", StringComparison.Ordinal))
                throw new Exception("已是最新状态未显示: " + w.UpdateTextForTest);
            if (w.UpdateLinksVisibilityForTest != Visibility.Collapsed)
                throw new Exception("已是最新时不应显示更新入口");

            w.SetUpdate(UpdateProbe.Failed("network unavailable"));
            if (!w.UpdateTextForTest.Contains("检查失败", StringComparison.Ordinal))
                throw new Exception("检查失败状态未显示: " + w.UpdateTextForTest);
            if (w.UpdateLinksVisibilityForTest != Visibility.Visible || w.UpdateLinkCountForTest < 2)
                throw new Exception("检查失败时也应给出 GitHub / QQ 群入口");

            w.Close();
        });

        Step("版本号一致性（界面 / 程序集 / 发布包名）", () =>
        {
            var expected = UpdateChecker.ParseVersion(AppInfo.Version)
                           ?? throw new Exception("AppInfo.Version 不是合法版本号: " + AppInfo.Version);
            var assembly = typeof(AppInfo).Assembly.GetName().Version
                           ?? throw new Exception("无法读取程序集版本");
            var actual = new Version(assembly.Major, assembly.Minor,
                Math.Max(0, assembly.Build), Math.Max(0, assembly.Revision));
            if (expected != actual)
                throw new Exception($"AppInfo.Version={AppInfo.Version} 与程序集版本 {assembly} 不一致");

            // 发布脚本用 csproj 的 <Version> 生成 GameTrans_v<版本>.exe；这里保证同一次构建里
            // 发布文件名、关于页与更新比较使用同一个版本号。
            File.WriteAllText(Path.Combine(outDir, "version.sample.txt"),
                $"AppInfo.Version={AppInfo.Version}\n" +
                $"assembly={assembly}\n" +
                $"release file name=GameTrans_v{AppInfo.Version}.exe");
        });

        Step("多显示器窗口工作区夹紧（设置页不越界）", () =>
        {
            // 1080p 100% 的第二屏：设置窗口 780x830 放得下，应居中在第二屏工作区。
            var normal = WindowPlacement.Fit(2560, 232, 1920, 1032, 780, 830, 12);
            if (normal.Width != 780 || normal.Height != 830)
                throw new Exception("工作区足够时不应缩小窗口: " + normal);
            if (normal.Left != 2560 + (1920 - 780) / 2 || normal.Top != 232 + (1032 - 830) / 2)
                throw new Exception("第二屏居中位置异常: " + normal);

            // 1080p @150%：工作区物理高约 1040px，830 DIP 的窗口约 1245px，必须缩到工作区内。
            var highDpi = WindowPlacement.Fit(0, 0, 1920, 1040, (int)Math.Round(780 * 1.5), (int)Math.Round(830 * 1.5), 18);
            if (highDpi.Height > 1040 - 18 * 2 || highDpi.Top < 0)
                throw new Exception("高缩放下窗口顶部仍可能越界: " + highDpi);
            if (highDpi.Left < 0 || highDpi.Top < 0)
                throw new Exception("窗口位置出现负坐标: " + highDpi);

            // 工作量极端不足（窗口比工作区还大）时也不能出现负坐标或越界。
            var tiny = WindowPlacement.Fit(-1920, 0, 1280, 720, 3000, 3000, 16);
            if (tiny.Left < -1920 || tiny.Top < 0 || tiny.Width > 1280 || tiny.Height > 720)
                throw new Exception("工作区小于窗口时夹紧异常: " + tiny);

            File.WriteAllText(Path.Combine(outDir, "window-placement.sample.txt"),
                $"second-monitor={normal}\nhigh-dpi={highDpi}\ntiny={tiny}");
        });

        Step("管理员权限检测与模拟输入提示", () =>
        {
            // 只验证不抛异常；CI runner 可能本身就是管理员，因此不断言 IsElevated 的值。
            _ = AdminHelper.IsElevated;
            if (!AdminHelper.SimulateInputFullWarning.Contains("管理员", StringComparison.Ordinal))
                throw new Exception("中文管理员提示缺少关键字");
            if (!AdminHelper.SimulateInputShortWarning.Contains("模拟输入", StringComparison.Ordinal))
                throw new Exception("中文模拟输入警示缺少关键字");

            try
            {
                Loc.SetLanguage(Loc.English);
                if (!AdminHelper.SimulateInputFullWarning.Contains("administrator", StringComparison.OrdinalIgnoreCase))
                    throw new Exception("英文管理员提示缺少关键字");
                if (!AdminHelper.SimulateInputShortWarning.Contains("Simulated input", StringComparison.OrdinalIgnoreCase))
                    throw new Exception("英文模拟输入警示缺少关键字");
            }
            finally
            {
                Loc.SetLanguage(Loc.Chinese);
            }

            File.WriteAllText(Path.Combine(outDir, "admin-warning.sample.txt"),
                "elevated: " + AdminHelper.IsElevated + Environment.NewLine +
                AdminHelper.SimulateInputFullWarning);
        });

        Step("模拟输入文本规整", () =>
        {
            if (InputSimulator.Sanitize(null) != "") throw new Exception("null 规整异常");
            if (InputSimulator.Sanitize("  ") != "") throw new Exception("空白规整异常");
            if (InputSimulator.Sanitize(" hello\r\nworld ") != "hello world") throw new Exception("换行未转空格");
            if (InputSimulator.Sanitize("a\tb") != "a b") throw new Exception("制表符未转空格");
            if (InputSimulator.Sanitize("a\u0007b") != "ab") throw new Exception("控制字符未丢弃");
            if (InputSimulator.Sanitize("收到，前往 B 点支援") != "收到，前往 B 点支援") throw new Exception("中文被改动");
            if (Win32.SendUnicodeText("")) throw new Exception("空文本不应发送按键");
            if (Win32.SendUnicodeText("\r\n")) throw new Exception("仅换行不应发送按键");
            int expectedInputSize = IntPtr.Size == 8 ? 40 : 28;
            if (System.Runtime.InteropServices.Marshal.SizeOf<Win32.INPUT>() != expectedInputSize)
                throw new Exception($"INPUT 结构体大小异常: {System.Runtime.InteropServices.Marshal.SizeOf<Win32.INPUT>()} != {expectedInputSize}");
        });

        Step("界面语言与本地化", () =>
        {
            try
            {
                Loc.SetLanguage(Loc.Chinese);
                if (Loc.IsEnglish || Loc.T("保存", "Save") != "保存") throw new Exception("中文文案异常");
                if (Languages.Display(Languages.Chinese) != "中文") throw new Exception("中文语言名异常");
                if (Languages.Display(Languages.Japanese) != "日文") throw new Exception("日文语言名异常");
                if (Languages.Display(Languages.Russian) != "俄文") throw new Exception("俄文语言名异常");

                Loc.SetLanguage(Loc.English);
                if (!Loc.IsEnglish || Loc.T("保存", "Save") != "Save") throw new Exception("英文文案异常");
                if (Languages.Display(Languages.Chinese) != "Chinese") throw new Exception("英文语言名异常");
                if (Languages.Display(Languages.Korean) != "Korean") throw new Exception("韩文语言名异常");
                if (Languages.Display(Languages.Russian) != "Russian") throw new Exception("俄文英文语言名异常");
                if (Languages.Display(Languages.Auto) != "Auto") throw new Exception("自动语言名异常");
                if (!Loc.NativeName(Loc.English).StartsWith("English", StringComparison.Ordinal)) throw new Exception("语言切换项异常");

                var en = new AppSettings();
                en.Ui.Language = Loc.English;
                en.Normalize();
                if (en.Ui.Language != Loc.English) throw new Exception("英文界面语言未生效");
                if (en.Api.Site != ApiSites.International) throw new Exception("英文界面默认目标 API 应为国际站");

                File.WriteAllText(Path.Combine(outDir, "i18n.sample.txt"),
                    "zh: " + Loc.T("保存", "Save") + "\n" +
                    "en: Save\n" +
                    "language zh -> " + Loc.NativeName(Loc.Chinese) + ", en -> " + Loc.NativeName(Loc.English));
            }
            finally
            {
                Loc.SetLanguage(Loc.Chinese);
            }
        });

        Step("语言代码归一化", () =>
        {
            var s = new AppSettings();
            s.Prompt.SourceLanguage = "自动识别";
            s.Prompt.TargetLanguage = "中文（简体）";
            s.Prompt.InputSourceLanguage = "中文";
            s.Prompt.InputTargetLanguage = "English";
            s.Normalize();
            if (s.Prompt.SourceLanguage != "auto") throw new Exception("旧源语言未归一化: " + s.Prompt.SourceLanguage);
            if (s.Prompt.TargetLanguage != "zh") throw new Exception("旧目标语言未归一化: " + s.Prompt.TargetLanguage);
            if (s.Prompt.InputSourceLanguage != "zh") throw new Exception("旧输入源语言未归一化");
            if (s.Prompt.InputTargetLanguage != "en") throw new Exception("旧输入目标语言未归一化");

            var t = new AppSettings();
            t.Prompt.TargetLanguage = "auto";
            t.Prompt.SourceLanguage = "日语";
            t.Prompt.InputTargetLanguage = "韩语";
            t.Prompt.InputSourceLanguage = "俄语";
            t.Normalize();
            if (t.Prompt.TargetLanguage != "zh") throw new Exception("目标语言不允许 auto");
            if (t.Prompt.SourceLanguage != "ja") throw new Exception("日语未归一化");
            if (t.Prompt.InputTargetLanguage != "ko") throw new Exception("韩语未归一化");
            if (t.Prompt.InputSourceLanguage != "ru") throw new Exception("俄语未归一化");

            // 俄文作为目标语言：旧配置里的俄文名 / 代码都要归一化到 ru
            foreach (var alias in new[] { "ru", "ru-RU", "俄文", "俄语", "Russian", "русский" })
            {
                if (Languages.NormalizeTarget(alias) != Languages.Russian)
                    throw new Exception($"俄文别名未归一化: {alias} -> {Languages.NormalizeTarget(alias)}");
            }

            foreach (var code in Languages.TargetCodes)
            {
                if (!new[] { "zh", "en", "ko", "ja", "ru" }.Contains(code)) throw new Exception("目标语言集合异常: " + code);
            }

            if (Languages.TargetCodes.Length != 5) throw new Exception("目标语言应为 5 种");
            if (Languages.SourceCodes.Length != 6) throw new Exception("源语言应为 auto + 5 种");
            if (Array.IndexOf(Languages.TargetCodes, Languages.Russian) < 0)
                throw new Exception("目标语言缺少俄文");
            if (Array.IndexOf(Languages.SourceCodes, Languages.Russian) < 0)
                throw new Exception("源语言缺少俄文");
            if (Languages.CodeFromDisplay(Languages.Display(Languages.Russian)) != Languages.Russian)
                throw new Exception("俄文下拉显示名无法反解为语言代码");
        });

        Step("网络错误分类与诊断建议", () =>
        {
            var (host, port) = NetworkDiagnostics.Endpoint("https://api.deepseek.com");
            if (host != "api.deepseek.com" || port != 443)
                throw new Exception($"Base URL 解析异常: {host}:{port}");
            var (fallbackHost, fallbackPort) = NetworkDiagnostics.Endpoint("not a url");
            if (fallbackHost != "api.deepseek.com" || fallbackPort != 443)
                throw new Exception("非法 Base URL 未回落到官方端点");

            // 加速器 / 代理改写 DNS 时，.NET 抛出的正是这种「不知道这样的主机」
            var dns = new HttpRequestException("不知道这样的主机。 (api.deepseek.com:443)",
                new SocketException((int)SocketError.HostNotFound));
            if (!NetworkDiagnostics.IsNameResolutionFailure(dns))
                throw new Exception("DNS 失败未被识别");
            var dnsText = NetworkDiagnostics.ExplainRequestFailure(dns, "https://api.deepseek.com");
            if (!dnsText.Contains("DNS", StringComparison.Ordinal) || !dnsText.Contains("api.deepseek.com", StringComparison.Ordinal))
                throw new Exception("DNS 失败提示缺少主机信息: " + dnsText);
            if (!dnsText.Contains("加速器", StringComparison.Ordinal))
                throw new Exception("DNS 失败提示缺少排查建议: " + dnsText);

            var refused = new HttpRequestException("connection refused",
                new SocketException((int)SocketError.ConnectionRefused));
            if (NetworkDiagnostics.IsNameResolutionFailure(refused))
                throw new Exception("连接被拒绝被误判为 DNS 失败");
            var refusedText = NetworkDiagnostics.ExplainRequestFailure(refused, "https://api.deepseek.com");
            if (!refusedText.Contains("拒绝", StringComparison.Ordinal))
                throw new Exception("连接被拒绝提示异常: " + refusedText);

            try
            {
                Loc.SetLanguage(Loc.English);
                var en = NetworkDiagnostics.ExplainRequestFailure(dns, "https://api.deepseek.com");
                if (!en.Contains("DNS", StringComparison.Ordinal) || !en.Contains("accelerator", StringComparison.OrdinalIgnoreCase))
                    throw new Exception("英文网络提示异常: " + en);
            }
            finally
            {
                Loc.SetLanguage(Loc.Chinese);
            }

            var probe = new NetworkProbe(NetworkStatus.DnsFailed, "summary", "advice", "api.deepseek.com", 443, 10);
            if (probe.Ok || probe.FullText != "summary\nadvice") throw new Exception("NetworkProbe 展示文本异常");
            File.WriteAllText(Path.Combine(outDir, "network.sample.txt"), dnsText + "\n\n" + refusedText);
        });

        Step("目标 API 预设与链接", () =>
        {
            var cn = ApiSites.DefaultFor(Loc.Chinese);
            var intl = ApiSites.DefaultFor(Loc.English);
            if (cn.Code != ApiSites.China) throw new Exception("中文默认站点异常");
            if (intl.Code != ApiSites.International) throw new Exception("英文默认站点异常");
            if (cn.BaseUrl != "https://api.deepseek.com") throw new Exception("中国站 Base URL 异常");
            if (intl.BaseUrl != "https://api.deepseek.com") throw new Exception("国际站 Base URL 异常");
            if (!cn.PlatformUrl.StartsWith("https://platform.deepseek.com", StringComparison.Ordinal))
                throw new Exception("开放平台链接异常");
            if (!Uri.TryCreate(cn.DocsUrl, UriKind.Absolute, out _) ||
                !Uri.TryCreate(intl.DocsUrl, UriKind.Absolute, out _))
                throw new Exception("文档链接异常");

            var s = new AppSettings { Api = { Site = "intl" } };
            s.Normalize();
            if (ApiSites.Resolve(s.Api.Site).Code != ApiSites.International) throw new Exception("站点配置未保留");

            var unknown = new AppSettings { Api = { Site = "zzz" } };
            unknown.Normalize();
            if (unknown.Api.Site != ApiSites.China) throw new Exception("未知站点未回退");

            File.WriteAllText(Path.Combine(outDir, "api-sites.sample.txt"),
                $"cn: {cn.BaseUrl} | {cn.PlatformUrl} | {cn.DocsUrl}\n" +
                $"intl: {intl.BaseUrl} | {intl.PlatformUrl} | {intl.DocsUrl}\n");
        });

        Step("设置页就地切换语言", () =>
        {
            try
            {
                var s = new AppSettings();
                s.Normalize();
                var w = new SettingsWindow(s, _ => { });
                w.SelectLanguageForTest(Loc.English);
                if (!Loc.IsEnglish) throw new Exception("设置页未切到英文");
                if (w.Title != "GameTrans Settings") throw new Exception("设置页标题未本地化: " + w.Title);
                w.SelectLanguageForTest(Loc.Chinese);
                if (Loc.IsEnglish) throw new Exception("设置页未切回中文");
                if (w.Title != "GameTrans 设置") throw new Exception("设置页标题未还原: " + w.Title);
                w.Close();
            }
            finally
            {
                Loc.SetLanguage(Loc.Chinese);
            }
        });

        Step("设置页“打开思考”默认关闭并带延迟提醒", () =>
        {
            try
            {
                Loc.SetLanguage(Loc.Chinese);
                var s = new AppSettings();
                s.Normalize();
                var w = new SettingsWindow(s, _ => { });
                if (w.ThinkingCheckedForTest) throw new Exception("“打开思考”复选框默认应未勾选");
                if (w.ThinkingOptionForTest) throw new Exception("“打开思考”配置默认应为 false");
                if (!w.ThinkingHintForTest.Contains("显著增加翻译延迟", StringComparison.Ordinal) ||
                    !w.ThinkingHintForTest.Contains("不建议开启", StringComparison.Ordinal))
                    throw new Exception("缺少思考延迟提醒: " + w.ThinkingHintForTest);

                w.ToggleThinkingForTest(true);
                if (!w.ThinkingOptionForTest) throw new Exception("勾选“打开思考”后配置未变为 true");
                w.ToggleThinkingForTest(false);
                if (w.ThinkingOptionForTest) throw new Exception("取消“打开思考”后配置未变为 false");
                w.Close();

                var enSettings = new AppSettings();
                enSettings.Ui.Language = Loc.English;
                enSettings.Normalize();
                Loc.SetLanguage(Loc.English);
                var wEn = new SettingsWindow(enSettings, _ => { });
                if (!wEn.ThinkingHintForTest.Contains("significantly increases translation latency",
                        StringComparison.OrdinalIgnoreCase))
                    throw new Exception("英文思考延迟提醒异常: " + wEn.ThinkingHintForTest);
                wEn.Close();
            }
            finally
            {
                Loc.SetLanguage(Loc.Chinese);
            }
        });

        Step("设置页布局：高级折叠默认折叠", () =>
        {
            try
            {
                Loc.SetLanguage(Loc.Chinese);
                var s = new AppSettings();
                s.Normalize();
                var w = new SettingsWindow(s, _ => { });
                if (w.ApiAdvancedExpandedForTest) throw new Exception("模型接口“高级参数”默认应折叠");
                if (w.PromptAdvancedExpandedForTest) throw new Exception("翻译行为“高级”默认应折叠");
                if (w.ScreenshotDetailOptionForTest != "auto" || w.ScreenshotDetailValueForTest != "auto")
                    throw new Exception($"截图细节下拉默认应为 auto，实际 option={w.ScreenshotDetailOptionForTest} value={w.ScreenshotDetailValueForTest}");

                w.ToggleApiAdvancedForTest();
                if (!w.ApiAdvancedExpandedForTest) throw new Exception("模型接口“高级参数”未能展开");
                w.ToggleApiAdvancedForTest();
                if (w.ApiAdvancedExpandedForTest) throw new Exception("模型接口“高级参数”未能收起");

                w.TogglePromptAdvancedForTest();
                if (!w.PromptAdvancedExpandedForTest) throw new Exception("翻译行为“高级”未能展开");
                w.TogglePromptAdvancedForTest();
                if (w.PromptAdvancedExpandedForTest) throw new Exception("翻译行为“高级”未能收起");
                w.Close();
            }
            finally
            {
                Loc.SetLanguage(Loc.Chinese);
            }
        });

        Step("下拉选项悬停高对比与设置页滚动条样式", () =>
        {
            var dd = new DropDown(new[] { "auto", "high", "low" }, "high", _ => { });
            // 收起状态的下拉框本身也必须用自定义悬停样式，不能被系统默认浅色样式接管。
            var mainHover = dd.Style?.Triggers.OfType<Trigger>()
                .FirstOrDefault(t => t.Property == UIElement.IsMouseOverProperty);
            if (mainHover == null) throw new Exception("下拉框主控件缺少悬停触发器");
            var mainFg = mainHover.Setters.OfType<Setter>()
                .FirstOrDefault(s => s.Property == Control.ForegroundProperty)?.Value as SolidColorBrush;
            var mainBg = mainHover.Setters.OfType<Setter>()
                .FirstOrDefault(s => s.Property == Control.BackgroundProperty)?.Value as SolidColorBrush;
            var mainBorder = mainHover.Setters.OfType<Setter>()
                .FirstOrDefault(s => s.Property == Control.BorderBrushProperty)?.Value as SolidColorBrush;
            if (mainFg == null || mainBg == null || mainBorder == null)
                throw new Exception("下拉框主控件悬停样式缺少前景色、背景色或边框色");
            if (mainFg.Color != Theme.TextColor ||
                mainBg.Color != Color.FromRgb(0x2E, 0x32, 0x40) ||
                mainBorder.Color != Theme.AccentColor)
                throw new Exception($"下拉框主控件悬停配色异常: fg={mainFg.Color} bg={mainBg.Color} border={mainBorder.Color}");

            var buttons = dd.ItemButtonsForTest;
            if (buttons.Count != 3) throw new Exception("下拉选项按钮数量异常");
            foreach (var b in buttons)
            {
                var trigger = b.Style?.Triggers.OfType<Trigger>()
                    .FirstOrDefault(t => t.Property == UIElement.IsMouseOverProperty);
                if (trigger == null) throw new Exception("下拉选项缺少悬停触发器");
                var fg = trigger.Setters.OfType<Setter>()
                    .FirstOrDefault(s => s.Property == Control.ForegroundProperty)?.Value as SolidColorBrush;
                var bg = trigger.Setters.OfType<Setter>()
                    .FirstOrDefault(s => s.Property == Control.BackgroundProperty)?.Value as SolidColorBrush;
                if (fg == null || bg == null) throw new Exception("下拉选项悬停样式缺少前景色或背景色");
                if (fg.Color != Theme.TextColor ||
                    bg.Color != Color.FromRgb(0x35, 0x39, 0x52))
                    throw new Exception($"下拉选项悬停配色异常: fg={fg.Color} bg={bg.Color}");
            }

            if (Theme.ScrollBarStyle.TargetType != typeof(System.Windows.Controls.Primitives.ScrollBar))
                throw new Exception("设置页滚动条样式目标类型异常");
        });

        Step("标准按钮悬停与按下样式", () =>
        {
            var primary = Theme.Btn("保存", () => { }, true);
            var secondary = Theme.Btn("取消", () => { }, false);
            foreach (var (name, button) in new[] { ("主按钮", primary), ("次按钮", secondary) })
            {
                if (button.Style == null) throw new Exception(name + "缺少样式");
                if (!button.Style.Setters.OfType<Setter>().Any(s => s.Property == Control.TemplateProperty))
                    throw new Exception(name + "缺少自定义模板");
                foreach (var prop in new[] { UIElement.IsMouseOverProperty,
                             System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty })
                {
                    var trigger = button.Style.Triggers.OfType<Trigger>()
                        .FirstOrDefault(t => t.Property == prop);
                    if (trigger == null) throw new Exception($"{name}缺少 {prop.Name} 触发器");
                    var fg = trigger.Setters.OfType<Setter>()
                        .FirstOrDefault(s => s.Property == Control.ForegroundProperty)?.Value as SolidColorBrush;
                    var bg = trigger.Setters.OfType<Setter>()
                        .FirstOrDefault(s => s.Property == Control.BackgroundProperty)?.Value as SolidColorBrush;
                    var border = trigger.Setters.OfType<Setter>()
                        .FirstOrDefault(s => s.Property == Control.BorderBrushProperty)?.Value as SolidColorBrush;
                    if (fg == null || bg == null || border == null)
                        throw new Exception($"{name} {prop.Name} 配色不完整");
                    if (fg.Color != Theme.TextColor)
                        throw new Exception($"{name} {prop.Name} 应保持亮色文字，实际 {fg.Color}");
                }
            }

            var primaryHoverBg = primary.Style!.Triggers.OfType<Trigger>()
                .FirstOrDefault(t => t.Property == UIElement.IsMouseOverProperty)!
                .Setters.OfType<Setter>().First(s => s.Property == Control.BackgroundProperty).Value;
            var secondaryHoverBg = secondary.Style!.Triggers.OfType<Trigger>()
                .FirstOrDefault(t => t.Property == UIElement.IsMouseOverProperty)!
                .Setters.OfType<Setter>().First(s => s.Property == Control.BackgroundProperty).Value;
            if (Equals(primaryHoverBg, secondaryHoverBg))
                throw new Exception("主 / 次按钮悬停背景不应相同");
            if (Theme.GhostButtonStyle == null) throw new Exception("缺少幽灵按钮样式");
        });

        var vs = ScreenCapture.VirtualScreen();
        var region = new RegionPx(vs.Left + Math.Max(0, vs.Width / 2 - 300),
            vs.Top + Math.Max(0, vs.Height / 2 - 130), 0, 0);
        region = new RegionPx(region.Left, region.Top, region.Left + 600, region.Top + 260);

        BitmapSource? shot = null;
        if (headless)
        {
            log.AppendLine("[SKIP] 截屏（headless 模式，无桌面会话）");
        }
        else
        Step($"截屏 {region.Width}x{region.Height} @ ({region.Left},{region.Top})", () =>
        {
            // 与 TrayApp 的截图路径一致：先等 DWM 提交一帧，再取图
            Win32.DwmFlush();
            shot = ScreenCapture.Capture(region);
            if (shot.PixelWidth != region.Width || shot.PixelHeight != region.Height)
                throw new Exception($"尺寸不符: {shot.PixelWidth}x{shot.PixelHeight}");

            var png = ScreenCapture.ToPng(shot);
            File.WriteAllBytes(Path.Combine(outDir, "capture.png"), png);

            // 解码校验
            using var ms = new MemoryStream(png);
            var dec = new PngBitmapDecoder(ms, BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnLoad);
            var frame = dec.Frames[0];
            if (frame.PixelWidth != region.Width) throw new Exception("PNG 解码尺寸不符");

            // 非全黑校验
            var conv = new FormatConvertedBitmap(shot, PixelFormats.Bgra32, null, 0);
            int stride = conv.PixelWidth * 4;
            var buf = new byte[stride * conv.PixelHeight];
            conv.CopyPixels(buf, stride, 0);
            long sum = 0;
            for (int i = 0; i < buf.Length; i += 4) sum += buf[i] + buf[i + 1] + buf[i + 2];
            double avg = sum / (double)(buf.Length / 4) / 3.0;
            log.AppendLine($"       平均亮度 {avg:0.0} / PNG {png.Length / 1024} KB");
            if (avg < 1.0) throw new Exception("截图为纯黑，可能被 DWM 保护或权限不足");
        });

        if (headless)
        {
            log.AppendLine("[SKIP] 叠加层离屏渲染（headless 模式）");
        }
        else
        Step("叠加层离屏渲染", () =>
        {
            var s = new AppSettings();
            s.Normalize();
            var content = new OverlayContent();
            content.Width = 600;
            content.Height = 260;
            content.ApplyStyle(s.Overlay, 600);
            content.SetText("示例：敌方五人推中，先别开团，等我绕后。\nOur mid lane is pushing, don't engage yet.",
                "128 ms · deepseek-flash");

            content.Measure(new Size(600, 260));
            content.Arrange(new Rect(0, 0, 600, 260));
            content.UpdateLayout();

            var rtb = new RenderTargetBitmap(600, 260, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(content);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using var ms = new MemoryStream();
            enc.Save(ms);
            File.WriteAllBytes(Path.Combine(outDir, "overlay-render.png"), ms.ToArray());
        });

        if (headless)
        {
            log.AppendLine("[SKIP] 叠加层捕获排除标记（headless 模式）");
        }
        else
        Step("叠加层捕获排除标记", () =>
        {
            var s = new AppSettings();
            s.Normalize();
            var region = new RegionPx(0, 0, 320, 120);

            // 默认开启：显示时带 WDA_EXCLUDEFROMCAPTURE，隐藏时必须释放（否则继续阻断 NVIDIA 录制）
            var on = new OverlayWindow();
            on.ShowText(region, s, "affinity on");
            var onHwnd = new System.Windows.Interop.WindowInteropHelper(on).Handle;
            Win32.GetWindowDisplayAffinity(onHwnd, out uint shown);
            on.Dismiss();
            Win32.GetWindowDisplayAffinity(onHwnd, out uint hidden);
            on.Close();
            if (shown != Win32.WDA_EXCLUDEFROMCAPTURE)
                throw new Exception($"默认应带 WDA_EXCLUDEFROMCAPTURE，实际 0x{shown:X}");
            if (hidden != Win32.WDA_NONE)
                throw new Exception($"隐藏后应释放排除标记，实际 0x{hidden:X}");

            // 关闭设置：不再带标记，NVIDIA 即时重放不再被阻断
            s.Overlay.ExcludeFromCapture = false;
            var off = new OverlayWindow();
            off.ShowText(region, s, "affinity off");
            var offHwnd = new System.Windows.Interop.WindowInteropHelper(off).Handle;
            Win32.GetWindowDisplayAffinity(offHwnd, out uint plain);
            off.Close();
            if (plain != Win32.WDA_NONE)
                throw new Exception($"关闭设置后不应带排除标记，实际 0x{plain:X}");

            log.AppendLine($"       shown=0x{shown:X} hidden=0x{hidden:X} off=0x{plain:X}");
        });

        if (headless)
        {
            log.AppendLine("[SKIP] 叠加层贴边定位（headless 模式）");
        }
        else
        Step("叠加层贴边定位（真实窗口）", () =>
        {
            var s = new AppSettings();
            s.Normalize();

            // 选区取「虚拟屏幕中心所在显示器」的工作区中心：四周都留足空间，五种位置都应放得下。
            var probe = new RegionPx(vs.Left + vs.Width / 2 - 4, vs.Top + vs.Height / 2 - 4,
                vs.Left + vs.Width / 2, vs.Top + vs.Height / 2);
            var work = ScreenCapture.WorkAreaForRegion(probe);
            int cx = work.Left + work.Width / 2;
            int cy = work.Top + work.Height / 2;
            var anchor = new RegionPx(cx - 200, cy - 60, cx + 200, cy + 60);
            double scale = ScreenCapture.ScaleForRegion(anchor);
            int tol = Math.Max(2, (int)Math.Round(scale * 2));

            (int Left, int Top, int Width, int Height) Measure(string placement)
            {
                s.Overlay.Placement = placement;
                var ov = new OverlayWindow();
                ov.ShowText(anchor, s, Loc.T("位置测试", "position test"));
                var hwnd = new System.Windows.Interop.WindowInteropHelper(ov).Handle;
                Win32.GetWindowRect(hwnd, out var rc);
                ov.Dismiss();
                ov.Close();
                return (rc.Left, rc.Top, rc.Width, rc.Height);
            }

            // 用物理像素比较：与控制台 DPI 无关，直接验证用户看到的位置关系。
            var cover = Measure("overlay");
            if (Math.Abs(cover.Left - anchor.Left) > tol || Math.Abs(cover.Top - anchor.Top) > tol)
                throw new Exception($"覆盖位置异常: {cover}，选区 {anchor}");

            var below = Measure("below");
            if (Math.Abs(below.Top - anchor.Bottom) > tol || Math.Abs(below.Left - anchor.Left) > tol)
                throw new Exception($"下方位置异常: {below}，选区 {anchor}");

            var above = Measure("above");
            if (Math.Abs(above.Top + above.Height - anchor.Top) > tol || Math.Abs(above.Left - anchor.Left) > tol)
                throw new Exception($"上方位置异常: {above}，选区 {anchor}");

            var right = Measure("right");
            if (Math.Abs(right.Left - anchor.Right) > tol || Math.Abs(right.Top - anchor.Top) > tol)
                throw new Exception($"右侧位置异常: {right}，选区 {anchor}");

            var left = Measure("left");
            if (Math.Abs(left.Left + left.Width - anchor.Left) > tol || Math.Abs(left.Top - anchor.Top) > tol)
                throw new Exception($"左侧位置异常: {left}，选区 {anchor}");

            log.AppendLine($"       选区 {anchor.Width}x{anchor.Height} @ ({anchor.Left},{anchor.Top})");
            log.AppendLine($"       覆盖=({cover.Left},{cover.Top}) 下=({below.Left},{below.Top}) " +
                           $"上底={above.Top + above.Height} 右={right.Left} 左底={left.Left + left.Width}");
        });

        Step("请求体结构（视觉翻译）", () =>
        {
            var s = new AppSettings();
            s.Normalize();
            var userContent = new object[]
            {
                new Dictionary<string, object?>
                {
                    ["type"] = "text",
                    ["text"] = Prompts.ImageInstruction(s),
                },
                new Dictionary<string, object?>
                {
                    ["type"] = "image_url",
                    ["image_url"] = new Dictionary<string, object?>
                    {
                        ["url"] = "data:image/png;base64,<BASE64>",
                        ["detail"] = s.Api.ScreenshotDetail,
                    },
                },
            };
            var body = DeepSeekClient.BuildRequestBody(s, Prompts.System(s), userContent);

            var json = JsonSerializer.Serialize(body, AppSettings.JsonOpts);
            File.WriteAllText(Path.Combine(outDir, "request.image.sample.json"), json);

            var node = JsonDocument.Parse(json);
            var content = node.RootElement.GetProperty("messages")[1].GetProperty("content");
            if (content.GetArrayLength() != 2) throw new Exception("content block 数不是 2");
            var type0 = content[0].GetProperty("type").GetString();
            var type1 = content[1].GetProperty("type").GetString();
            if (type0 != "text" || type1 != "image_url") throw new Exception($"block 类型异常: {type0}/{type1}");

            var model = node.RootElement.GetProperty("model").GetString();
            if (string.IsNullOrEmpty(model)) throw new Exception("model 为空");

            // 默认关闭思考：发送 thinking.type=disabled，不能同时携带 reasoning_effort。
            if (node.RootElement.TryGetProperty("reasoning_effort", out _))
                throw new Exception("关闭思考时不应发送 reasoning_effort");
            var thinkingType = node.RootElement.GetProperty("thinking").GetProperty("type").GetString();
            if (thinkingType != "disabled")
                throw new Exception($"关闭思考时 thinking.type 应为 disabled，实际 {thinkingType}");
            if (node.RootElement.GetProperty("stream").GetBoolean())
                throw new Exception("stream 应为 false");

            // 打开思考：只发送 reasoning_effort=high，不携带 thinking。
            s.Api.EnableThinking = true;
            var thinkingBody = DeepSeekClient.BuildRequestBody(s, Prompts.System(s), userContent);
            var thinkingJson = JsonSerializer.Serialize(thinkingBody, AppSettings.JsonOpts);
            File.WriteAllText(Path.Combine(outDir, "request.image.thinking.sample.json"), thinkingJson);
            using var thinkingNode = JsonDocument.Parse(thinkingJson);
            if (thinkingNode.RootElement.TryGetProperty("thinking", out _))
                throw new Exception("打开思考时不应发送 thinking");
            var highEffort = thinkingNode.RootElement.GetProperty("reasoning_effort").GetString();
            if (highEffort != "high") throw new Exception($"打开思考时 reasoning_effort 应为 high，实际 {highEffort}");

            log.AppendLine($"       model={model} 端点 {BuildEndpoint(s.Api.BaseUrl)} " +
                           $"关闭:thinking.type={thinkingType} 打开:reasoning_effort={highEffort}");
        });

        Step("提示词生成（三种输出模式）", () =>
        {
            foreach (var mode in new[] { "translated", "bilingual", "ocr" })
            {
                var s = new AppSettings();
                s.Prompt.OutputMode = mode;
                s.Normalize();
                var sys = Prompts.System(s);
                if (!sys.Contains("硬性规则")) throw new Exception(mode + " 缺少规则段");
                File.WriteAllText(Path.Combine(outDir, $"prompt.{mode}.txt"), sys);
            }

            var textSettings = new AppSettings();
            textSettings.Normalize();
            var textSys = Prompts.TextSystem(textSettings);
            if (!textSys.Contains("只输出译文正文")) throw new Exception("F9 提示词异常");
            File.WriteAllText(Path.Combine(outDir, "prompt.text.txt"), textSys);

            var ja = new AppSettings();
            ja.Prompt.TargetLanguage = "ja";
            ja.Prompt.InputTargetLanguage = "ko";
            ja.Normalize();
            if (!Prompts.System(ja).Contains("日语")) throw new Exception("日文目标语言未写入提示词");
            if (!Prompts.TextSystem(ja).Contains("韩语")) throw new Exception("韩文目标语言未写入提示词");

            var ru = new AppSettings();
            ru.Prompt.TargetLanguage = "ru";
            ru.Prompt.InputTargetLanguage = "ru";
            ru.Normalize();
            if (!Prompts.System(ru).Contains("俄语")) throw new Exception("俄文目标语言未写入画面翻译提示词");
            if (!Prompts.TextSystem(ru).Contains("俄语")) throw new Exception("俄文目标语言未写入 F9 提示词");
            if (!Prompts.TextInstruction(ru).Contains("俄语")) throw new Exception("俄文目标语言未写入 F9 指令");
            File.WriteAllText(Path.Combine(outDir, "prompt.ru.txt"),
                "== 画面翻译 ==\n" + Prompts.System(ru) + "\n\n== F9 输入翻译 ==\n" + Prompts.TextSystem(ru));
        });

        Step("术语表提示词注入", () =>
        {
            var s = new AppSettings();
            s.Glossary = new List<GlossaryEntry>
            {
                new() { Term = "烤肠", Meaning = "敌方狙击手" },
                new() { Term = "B点", Meaning = "地图西侧的占领点 B" },
            };
            s.Normalize();

            var img = Prompts.System(s);
            var txt = Prompts.TextSystem(s);
            if (!img.Contains("烤肠 = 敌方狙击手")) throw new Exception("画面翻译提示词缺少术语表");
            if (!txt.Contains("B点 = 地图西侧的占领点 B")) throw new Exception("F9 提示词缺少术语表");

            File.WriteAllText(Path.Combine(outDir, "prompt.glossary.txt"),
                "== 画面翻译 ==\n" + img + "\n\n== F9 输入翻译 ==\n" + txt);
        });

        Step("鼠标键热键名称与配置", () =>
        {
            if (KeyName.Format(0, Win32.VK_MBUTTON) != "鼠标中键") throw new Exception("中键名称异常");
            if (KeyName.Format(Win32.MOD_CONTROL, Win32.VK_XBUTTON1) != "Ctrl+鼠标侧键1") throw new Exception("侧键1 名称异常");
            if (KeyName.Format(Win32.MOD_SHIFT, Win32.VK_XBUTTON2) != "Shift+鼠标侧键2") throw new Exception("侧键2 名称异常");
            if (!Win32.IsMouseVk(Win32.VK_MBUTTON) || !Win32.IsMouseVk(Win32.VK_XBUTTON1)
                || !Win32.IsMouseVk(Win32.VK_XBUTTON2) || Win32.IsMouseVk(0x77))
                throw new Exception("鼠标键判定异常");

            var s = new AppSettings();
            s.Hotkeys.TranslateVk = Win32.VK_XBUTTON2;
            s.Hotkeys.TranslateMods = 0;
            s.Hotkeys.InputVk = Win32.VK_MBUTTON;
            s.Hotkeys.InputMods = Win32.MOD_SHIFT;
            s.Normalize();
            if (s.Hotkeys.TranslateText != "鼠标侧键2") throw new Exception("翻译热键往返异常: " + s.Hotkeys.TranslateText);
            if (s.Hotkeys.InputText != "Shift+鼠标中键") throw new Exception("输入热键往返异常: " + s.Hotkeys.InputText);

            // 重新选区热键：默认不绑定，绑定后可往返序列化
            var def = new AppSettings();
            def.Normalize();
            if (def.Hotkeys.RegionVk != 0 || def.Hotkeys.HasRegionHotkey)
                throw new Exception("重新选区热键应默认不绑定");
            if (def.Hotkeys.RegionText != "未绑定")
                throw new Exception("未绑定热键显示异常: " + def.Hotkeys.RegionText);

            var withRegion = new AppSettings();
            withRegion.Hotkeys.RegionVk = 0x79; // F10
            withRegion.Hotkeys.RegionMods = Win32.MOD_CONTROL;
            withRegion.Normalize();
            if (!withRegion.Hotkeys.HasRegionHotkey) throw new Exception("重新选区热键未生效");
            if (withRegion.Hotkeys.RegionText != "Ctrl+F10")
                throw new Exception("重新选区热键显示异常: " + withRegion.Hotkeys.RegionText);

            var regionJson = JsonSerializer.Serialize(withRegion, AppSettings.JsonOpts);
            var regionBack = JsonSerializer.Deserialize<AppSettings>(regionJson, AppSettings.JsonOpts)
                             ?? throw new Exception("重新选区热键反序列化失败");
            if (regionBack.Hotkeys.RegionVk != 0x79 || regionBack.Hotkeys.RegionMods != Win32.MOD_CONTROL)
                throw new Exception("重新选区热键往返异常");
        });

        var report = string.Join(Environment.NewLine,
            $"GameTrans self-test  {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
            $"虚拟屏幕: ({vs.Left},{vs.Top}) {vs.Width}x{vs.Height}",
            $"输出目录: {outDir}",
            "",
            log.ToString(),
            failures == 0 ? "结果: 全部通过" : $"结果: {failures} 项失败");

        File.WriteAllText(Path.Combine(outDir, "report.txt"), report, Encoding.UTF8);
        Console.WriteLine(report);
        return failures == 0 ? 0 : 1;
    }

    private static string BuildEndpoint(string baseUrl)
    {
        var b = (baseUrl ?? "").Trim().TrimEnd('/');
        if (b.Length == 0) b = "https://api.deepseek.com";
        return b.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
            ? b
            : b + "/chat/completions";
    }
}
