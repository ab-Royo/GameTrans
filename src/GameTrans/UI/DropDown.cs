using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;

namespace GameTrans.UI;

/// <summary>
/// 轻量下拉：用 Popup + 深色按钮列表，避免 WPF 默认 ComboBox 在深色主题下发白、文字不可见。
/// </summary>
public sealed class DropDown : Button
{
    private string[] _items;
    private readonly Action<string>? _onChange;
    private readonly Popup _popup;
    private readonly StackPanel _list;

    public string Value { get; private set; }

    public DropDown(IEnumerable<string> items, string selected, Action<string> onChange,
        double width = 160)
    {
        _items = Array.Empty<string>();
        _onChange = onChange;
        Value = "";

        Style = BuildControlStyle();
        MinWidth = width;
        Cursor = System.Windows.Input.Cursors.Hand;

        _list = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(4) };
        _popup = new Popup
        {
            PlacementTarget = this,
            Placement = PlacementMode.Bottom,
            StaysOpen = false,
            AllowsTransparency = true,
            Child = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(250, 30, 32, 39)),
                BorderBrush = Theme.Line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Child = _list,
                MinWidth = width,
            },
        };

        SetItems(items, selected);
        Click += (_, _) => _popup.IsOpen = !_popup.IsOpen;
    }

    /// <summary>
    /// 替换下拉项（目标游戏等列表会随编辑变化）。不触发 <c>onChange</c>，仅更新显示与可选项。
    /// </summary>
    public void SetItems(IEnumerable<string> items, string? selected = null)
    {
        _items = items.ToArray();
        if (!string.IsNullOrEmpty(selected) && _items.Contains(selected)) Value = selected;
        else if (!_items.Contains(Value)) Value = _items.FirstOrDefault() ?? "";
        Content = Value + "   ▾";
        _popup.IsOpen = false;
        RebuildList();
    }

    private void RebuildList()
    {
        _list.Children.Clear();
        foreach (var it in _items)
        {
            var selected = it == Value;
            var b = new Button
            {
                Content = (selected ? "✓ " : "    ") + it,
                Style = BuildItemStyle(selected),
            };
            var captured = it;
            b.Click += (_, _) =>
            {
                Value = captured;
                Content = Value + "   ▾";
                _popup.IsOpen = false;
                RebuildList();
                _onChange?.Invoke(Value);
            };
            _list.Children.Add(b);
        }
    }

    /// <summary>
    /// 收起状态的下拉框也使用自定义模板，避免系统默认浅色悬停样式覆盖深色外观。
    /// 悬停 / 按下时只切换深色背景和主题紫边框，文字始终保持白色。
    /// </summary>
    private static Style BuildControlStyle()
    {
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.BackgroundProperty,
            new SolidColorBrush(Color.FromRgb(0x1B, 0x1D, 0x23))));
        style.Setters.Add(new Setter(Control.ForegroundProperty, Theme.Text));
        style.Setters.Add(new Setter(Control.BorderBrushProperty, Theme.Line));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 6, 10, 6)));
        style.Setters.Add(new Setter(Control.FontFamilyProperty, Theme.Font));
        style.Setters.Add(new Setter(Control.FontSizeProperty, 13.0));
        style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Left));
        style.Setters.Add(new Setter(Control.TemplateProperty, BuildButtonTemplate(4)));

        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Control.BackgroundProperty,
            new SolidColorBrush(Color.FromRgb(0x2E, 0x32, 0x40))));
        hover.Setters.Add(new Setter(Control.BorderBrushProperty, Theme.Accent));
        hover.Setters.Add(new Setter(Control.ForegroundProperty, Theme.Text));
        style.Triggers.Add(hover);

        var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(Control.BackgroundProperty,
            new SolidColorBrush(Color.FromRgb(0x35, 0x39, 0x52))));
        pressed.Setters.Add(new Setter(Control.BorderBrushProperty, Theme.Accent));
        pressed.Setters.Add(new Setter(Control.ForegroundProperty, Theme.Text));
        style.Triggers.Add(pressed);

        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.55));
        style.Triggers.Add(disabled);
        return style;
    }

    /// <summary>
    /// 自定义深色选项样式：悬停时使用深灰紫高亮，并把文字切回白色，
    /// 避免系统默认浅色按钮背景 + 白色文字导致选项无法辨认。
    /// </summary>
    private static Style BuildItemStyle(bool selected)
    {
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        style.Setters.Add(new Setter(Control.BorderBrushProperty, Brushes.Transparent));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 6, 8, 6)));
        style.Setters.Add(new Setter(Control.FontFamilyProperty, Theme.Font));
        style.Setters.Add(new Setter(Control.FontSizeProperty, 13.0));
        style.Setters.Add(new Setter(Control.ForegroundProperty, selected ? Theme.Accent : Theme.Text));
        style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Left));
        style.Setters.Add(new Setter(FrameworkElement.CursorProperty, System.Windows.Input.Cursors.Hand));
        style.Setters.Add(new Setter(Control.TemplateProperty, BuildButtonTemplate(4)));

        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Control.BackgroundProperty,
            new SolidColorBrush(Color.FromRgb(0x35, 0x39, 0x52))));
        hover.Setters.Add(new Setter(Control.ForegroundProperty, Theme.Text));
        style.Triggers.Add(hover);
        return style;
    }

    private static ControlTemplate BuildButtonTemplate(double cornerRadius)
    {
        var template = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border), "buttonBorder");
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(cornerRadius));
        border.SetValue(Border.SnapsToDevicePixelsProperty, true);

        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(Button.ContentProperty));
        presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        presenter.SetValue(TextElement.ForegroundProperty, new TemplateBindingExtension(Button.ForegroundProperty));
        border.AppendChild(presenter);
        template.VisualTree = border;
        return template;
    }

    /// <summary>自检钩子：读取当前下拉选项按钮。</summary>
    internal IReadOnlyList<Button> ItemButtonsForTest => _list.Children.OfType<Button>().ToList();
}
