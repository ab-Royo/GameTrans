using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GameTrans.Core;

namespace GameTrans.UI;

/// <summary>
/// 目标游戏编辑器：新增 / 重命名 / 删除「目标游戏」下拉框里的游戏。
/// 每个游戏档案保留自己的识别区域与术语表；编辑结果由调用方应用（设置页保存后落盘）。
/// </summary>
public sealed class GameListWindow : Window
{
    private sealed class Row
    {
        public required Grid Root;
        public required TextBox Name;
        public required GameProfile Profile;
        public required string OriginalName;
    }

    private readonly List<Row> _rows = new();
    private readonly StackPanel _list;
    private readonly TextBlock _status;
    private readonly string _currentName;
    private ScrollViewer? _scroll;

    /// <summary>点击「保存」后的结果；取消为 null。</summary>
    public GamesEditResult? Result { get; private set; }

    public GameListWindow(IReadOnlyList<GameProfile> current, string currentName)
    {
        _currentName = currentName ?? Games.Generic;

        WindowStyle = WindowStyle.SingleBorderWindow;
        Title = Loc.T("GameTrans 目标游戏", "GameTrans Target Games");
        Width = 620;
        Height = 560;
        MinWidth = 520;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Theme.Bg;
        FontFamily = Theme.Font;
        Foreground = Theme.Text;
        ShowInTaskbar = true;

        _list = new StackPanel { Orientation = Orientation.Vertical };
        _status = Theme.L("", 12, Theme.Sub);
        _status.TextWrapping = TextWrapping.Wrap;

        var head = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 0, 0, 10) };
        head.Children.Add(Theme.L(Loc.T("目标游戏", "Target games"), 16, Theme.Text, true));
        head.Children.Add(new Border { Height = 8 });
        head.Children.Add(Theme.L(Loc.T(
            "新增或重命名游戏。每个游戏的识别区域与术语表分别保存，切换游戏时一起切换，互不混用。\n" +
            "内置「通用」不可删除；此处保存后会回到设置页，仍需在设置页点「保存」才会写入配置文件。",
            "Add or rename games. Each game keeps its own capture region and glossary; switching games switches both.\n" +
            "The built-in \"General\" game cannot be deleted. Saving here returns to Settings — click Save there to write the config."),
            12, Theme.Sub));

        var scroll = new ScrollViewer
        {
            Content = _list,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        scroll.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = Theme.ScrollBarStyle;
        _scroll = scroll;
        var listBox = new Border
        {
            Background = Theme.CardBg,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10),
            Child = scroll,
        };

        var addBtn = Theme.Btn(Loc.T("添加游戏", "Add game"), AddRow, false, 110);
        var tools = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, 8),
            Children = { addBtn },
        };

        var saveBtn = Theme.Btn(Loc.T("保存", "Save"), Save, true, 96);
        var cancelBtn = Theme.Btn(Loc.T("取消", "Cancel"), Close, false, 96);
        var bottom = new Border
        {
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1A1C22")!),
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(16, 10, 16, 10),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Children = { _status, cancelBtn, saveBtn },
            },
        };
        _status.Margin = new Thickness(0, 0, 14, 0);
        _status.VerticalAlignment = VerticalAlignment.Center;

        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);
        DockPanel.SetDock(tools, Dock.Top);
        root.Children.Add(tools);
        root.Children.Add(listBox);
        Content = root;

        foreach (var profile in current)
            AddRow(profile.Clone());

        if (_rows.Count == 0) AddRow(new GameProfile { Name = Games.Generic });

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
        };
        Loaded += (_, _) => WindowPlacement.FitToCursorMonitor(this);
    }

    private void AddRow() => AddRow(new GameProfile { Name = "" }, focus: true);

    private void AddRow(GameProfile profile, bool focus = false)
    {
        var row = new Row
        {
            Root = null!,
            Name = null!,
            Profile = profile,
            OriginalName = profile.Name,
        };

        var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var nameBox = Theme.T(profile.IsGeneric ? profile.DisplayName : profile.Name, double.NaN);
        nameBox.Padding = new Thickness(8, 5, 8, 5);
        nameBox.MaxLength = Games.MaxNameLength;
        if (profile.IsGeneric)
        {
            nameBox.IsReadOnly = true;
            nameBox.ToolTip = Loc.T("内置游戏，不可重命名或删除", "Built-in game; cannot be renamed or deleted");
        }

        var badge = Theme.L(
            profile.IsGeneric
                ? Loc.T("内置", "Built-in")
                : string.Equals(profile.Name, _currentName, StringComparison.Ordinal)
                    ? Loc.T("当前", "Current")
                    : "",
            12,
            profile.IsGeneric
                ? Theme.Sub
                : string.Equals(profile.Name, _currentName, StringComparison.Ordinal)
                    ? Theme.Accent
                    : Theme.Sub);
        badge.VerticalAlignment = VerticalAlignment.Center;
        badge.Margin = new Thickness(10, 0, 10, 0);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { badge },
        };

        if (profile.IsGeneric)
        {
            actions.Children.Add(new Border { Width = 80 });
        }
        else
        {
            var del = Theme.Btn(Loc.T("删除", "Delete"), () =>
            {
                _list.Children.Remove(grid);
                _rows.RemoveAll(r => ReferenceEquals(r.Root, grid));
                RefreshStatus();
            }, false, 72);
            actions.Children.Add(del);
        }

        Grid.SetColumn(nameBox, 0);
        Grid.SetColumn(actions, 1);
        grid.Children.Add(nameBox);
        grid.Children.Add(actions);

        _list.Children.Add(grid);
        row.Root = grid;
        row.Name = nameBox;
        _rows.Add(row);
        RefreshStatus();

        if (!focus) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _scroll?.ScrollToEnd();
            nameBox.Focus();
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void RefreshStatus()
    {
        int n = _rows.Count;
        _status.Foreground = Theme.Sub;
        _status.Text = Loc.F("共 {0} 个游戏", "{0} games", n);
    }

    private void Save()
    {
        var games = new List<GameProfile>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var displays = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Row? currentRow = null;

        foreach (var row in _rows)
        {
            var name = row.Profile.IsGeneric
                ? Games.Generic
                : (row.Name.Text ?? "").Trim();

            // 新增但没填名字的行直接忽略，避免空白项出现在下拉框里；
            // 已有游戏被清空名称则视为误操作，提示修正（删除请用「删除」按钮）。
            if (name.Length == 0)
            {
                if (row.OriginalName.Length == 0) continue;
                Fail(Loc.T("游戏名称不能为空", "Game name cannot be empty"), row);
                return;
            }

            if (!row.Profile.IsGeneric && Games.IsGeneric(name))
            {
                Fail(Loc.T("「通用」是内置游戏，不能重复创建", "\"General\" is built-in and cannot be recreated"), row);
                return;
            }

            if (!names.Add(name))
            {
                Fail(Loc.F("游戏名称重复：{0}", "Duplicate game name: {0}", name), row);
                return;
            }

            var display = Games.IsGeneric(name) ? Loc.T("通用", "General") : name;
            if (!displays.Add(display))
            {
                Fail(Loc.F("名称与已有游戏冲突：{0}", "Name conflicts with an existing game: {0}", display), row);
                return;
            }

            row.Profile.Name = name;
            games.Add(row.Profile);
            if (string.Equals(row.OriginalName, _currentName, StringComparison.Ordinal)) currentRow = row;
        }

        if (games.Count == 0)
        {
            Fail(Loc.T("至少保留一个游戏", "Keep at least one game"), null);
            return;
        }

        if (!games.Any(g => Games.IsGeneric(g.Name)))
            games.Insert(0, new GameProfile { Name = Games.Generic });

        var current = currentRow != null && games.Contains(currentRow.Profile)
            ? currentRow.Profile.Name
            : Games.Generic;

        Result = new GamesEditResult { Games = games, Current = current };
        Close();
    }

    private void Fail(string message, Row? row)
    {
        _status.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B));
        _status.Text = Loc.T("⚠ ", "⚠ ") + message;
        if (row == null) return;
        row.Name.Focus();
        row.Name.SelectAll();
    }

    /// <summary>打开游戏编辑器；取消返回 null。</summary>
    public static GamesEditResult? Edit(IReadOnlyList<GameProfile> current, string currentName, Window? owner = null)
    {
        var w = new GameListWindow(current, currentName);
        if (owner != null) w.Owner = owner;
        w.ShowDialog();
        return w.Result;
    }
}
