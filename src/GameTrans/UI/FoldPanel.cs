using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace GameTrans.UI;

/// <summary>深色主题的折叠面板：标题可点击展开 / 收起，默认折叠。</summary>
internal sealed class FoldPanel : StackPanel
{
    private readonly string _title;
    private readonly TextBlock _header;
    private readonly Border _bodyHost;

    public bool IsExpanded { get; private set; }

    public FoldPanel(string title, UIElement content, bool expanded = false)
    {
        _title = title;
        Orientation = Orientation.Vertical;
        IsExpanded = expanded;

        _header = Theme.L("", 13, Theme.Accent, true);
        _header.Cursor = Cursors.Hand;
        _header.Margin = new Thickness(0, 4, 0, 2);
        _header.MouseLeftButtonUp += (_, _) => Toggle();

        _bodyHost = new Border
        {
            Child = content,
            Margin = new Thickness(0, 4, 0, 2),
            Visibility = expanded ? Visibility.Visible : Visibility.Collapsed,
        };

        Children.Add(_header);
        Children.Add(_bodyHost);
        UpdateHeader();
    }

    public void Toggle()
    {
        IsExpanded = !IsExpanded;
        _bodyHost.Visibility = IsExpanded ? Visibility.Visible : Visibility.Collapsed;
        UpdateHeader();
    }

    private void UpdateHeader() => _header.Text = (IsExpanded ? "▾ " : "▸ ") + _title;
}
