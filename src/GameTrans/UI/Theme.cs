using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace GameTrans.UI;

internal static class Theme
{
    public static readonly Color BgColor = (Color)ColorConverter.ConvertFromString("#15161A")!;
    public static readonly Color CardColor = (Color)ColorConverter.ConvertFromString("#22242B")!;
    public static readonly Color AccentColor = (Color)ColorConverter.ConvertFromString("#7C6BFF")!;
    public static readonly Color TextColor = (Color)ColorConverter.ConvertFromString("#ECEDF0")!;
    public static readonly Color SubColor = (Color)ColorConverter.ConvertFromString("#9AA0A6")!;

    public static readonly Brush Bg = new SolidColorBrush(BgColor);
    public static readonly Brush CardBg = new SolidColorBrush(CardColor);
    public static readonly Brush Accent = new SolidColorBrush(AccentColor);
    public static readonly Brush Text = new SolidColorBrush(TextColor);
    public static readonly Brush Sub = new SolidColorBrush(SubColor);
    public static readonly Brush Line = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#32353D")!);
    public static readonly Color DangerColor = Color.FromRgb(0xFF, 0x6B, 0x6B);
    public static readonly Brush Danger = new SolidColorBrush(DangerColor);

    public static readonly FontFamily Font = new("Microsoft YaHei UI, Segoe UI, Microsoft YaHei");
    public static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Courier New");
    public static readonly Style ScrollBarStyle = BuildScrollBarStyle();
    public static readonly Style PrimaryButtonStyle = BuildButtonStyle(true);
    public static readonly Style SecondaryButtonStyle = BuildButtonStyle(false);
    public static readonly Style GhostButtonStyle = BuildGhostButtonStyle();

    static Theme()
    {
        Bg.Freeze();
        CardBg.Freeze();
        Accent.Freeze();
        Text.Freeze();
        Sub.Freeze();
        Line.Freeze();
        Danger.Freeze();
    }

    public static Color ParseColor(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        try
        {
            var c = (Color)ColorConverter.ConvertFromString(hex.Trim())!;
            return c;
        }
        catch
        {
            return fallback;
        }
    }

    public static Brush BrushFromHex(string? hex, double alpha = 1.0)
    {
        var c = ParseColor(hex, Colors.Black);
        var b = new SolidColorBrush(Color.FromArgb((byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255), c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    // ---------------- 控件工厂 ----------------

    public static TextBlock L(string text, double size = 13, Brush? fg = null, bool bold = false) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = fg ?? Text,
        FontFamily = Font,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(0, 0, 0, 0),
    };

    public static TextBox T(string text, double width = double.NaN, bool multiline = false, int lines = 1)
    {
        var tb = new TextBox
        {
            Text = text,
            FontFamily = Font,
            FontSize = 13,
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1B1D23")!),
            Foreground = Text,
            CaretBrush = Text,
            BorderBrush = Line,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 4, 6, 4),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        if (!double.IsNaN(width)) tb.Width = width;
        if (multiline)
        {
            tb.AcceptsReturn = true;
            tb.TextWrapping = TextWrapping.Wrap;
            tb.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            tb.Height = 20 * lines + 12;
            tb.VerticalContentAlignment = VerticalAlignment.Top;
        }

        return tb;
    }

    public static Button Btn(string text, Action click, bool primary = false, double width = double.NaN)
    {
        var b = new Button
        {
            Content = text,
            Style = primary ? PrimaryButtonStyle : SecondaryButtonStyle,
            FontFamily = Font,
            FontSize = 13,
            Padding = new Thickness(14, 7, 14, 7),
            Cursor = System.Windows.Input.Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        if (!double.IsNaN(width)) b.MinWidth = width;
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>可点击的链接文本（打开外部页面）。</summary>
    public static TextBlock Link(string text, string url, double size = 12, Brush? fg = null) =>
        LinkAction(text, () => OpenUrl(url), size, fg, url);

    /// <summary>可点击的链接文本（执行自定义动作，例如复制群号）。</summary>
    public static TextBlock LinkAction(string text, Action click, double size = 12, Brush? fg = null,
        string? tooltip = null)
    {
        var tb = L(text, size, fg ?? Accent);
        tb.TextDecorations = TextDecorations.Underline;
        tb.Cursor = Cursors.Hand;
        if (!string.IsNullOrEmpty(tooltip)) tb.ToolTip = tooltip;
        tb.MouseLeftButtonUp += (_, _) => click();
        return tb;
    }

    /// <summary>打开外部链接；失败静默（不打断主流程）。</summary>
    public static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // 打不开浏览器时不影响功能
        }
    }

    public static CheckBox Chk(string text, bool value, Action<bool> onChange, bool wrap = false)
    {
        var c = new CheckBox
        {
            Content = wrap ? L(text, 13, Text) : (object)text,
            IsChecked = value,
            FontFamily = Font,
            FontSize = 13,
            Foreground = Text,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        c.Checked += (_, _) => onChange(true);
        c.Unchecked += (_, _) => onChange(false);
        return c;
    }

    public static Slider Sld(double min, double max, double val, Action<double> onChange, double width = 200)
    {
        var s = new Slider
        {
            Minimum = min,
            Maximum = max,
            Value = val,
            Width = width,
            VerticalAlignment = VerticalAlignment.Center,
            IsSnapToTickEnabled = false,
        };
        s.ValueChanged += (_, e) => onChange(e.NewValue);
        return s;
    }

    public static ComboBox Cmb(IEnumerable<string> items, string selected, Action<string> onChange)
    {
        var cb = new ComboBox
        {
            FontFamily = Font,
            FontSize = 13,
            MinWidth = 160,
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1B1D23")!),
            Foreground = Text,
        };
        foreach (var it in items) cb.Items.Add(it);
        if (cb.Items.Contains(selected)) cb.SelectedItem = selected;
        else if (cb.Items.Count > 0) cb.SelectedIndex = 0;
        cb.SelectionChanged += (_, _) =>
        {
            if (cb.SelectedItem is string s) onChange(s);
        };
        return cb;
    }

    public static StackPanel Row(double gap, params UIElement[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < items.Length; i++)
        {
            if (i > 0) items[i].SetValue(FrameworkElement.MarginProperty, new Thickness(gap, 0, 0, 0));
            p.Children.Add(items[i]);
        }

        return p;
    }

    public static StackPanel Col(double gap, params UIElement[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Vertical };
        for (int i = 0; i < items.Length; i++)
        {
            if (i > 0) items[i].SetValue(FrameworkElement.MarginProperty, new Thickness(0, gap, 0, 0));
            p.Children.Add(items[i]);
        }

        return p;
    }

    public static Border Card(string? title, params UIElement[] items)
    {
        var inner = new StackPanel { Orientation = Orientation.Vertical };
        if (!string.IsNullOrEmpty(title))
        {
            inner.Children.Add(L(title, 14, Text, true));
            inner.Children.Add(new Border { Height = 1, Background = Line, Margin = new Thickness(0, 8, 0, 10) });
        }

        foreach (var it in items) inner.Children.Add(it);

        return new Border
        {
            Background = CardBg,
            CornerRadius = new CornerRadius(8),
            BorderBrush = Line,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 12, 14, 14),
            Child = inner,
        };
    }

    public static Border Field(string label, UIElement control, double labelWidth = 96) =>
        Field(L(label, 13, Sub), control, labelWidth);

    public static Border Field(TextBlock lb, UIElement control, double labelWidth = 96)
    {
        var g = new Grid { Margin = new Thickness(0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        lb.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(lb, 0);
        Grid.SetColumn(control, 1);
        g.Children.Add(lb);
        g.Children.Add(control);
        return new Border { Child = g };
    }

    public static bool TryParseDouble(string s, out double v) =>
        double.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v);

    /// <summary>
    /// 标准按钮的深色主题样式：主按钮 / 次按钮分别配色，悬停和按下都保持文字为亮色，
    /// 不再让 WPF 默认模板接管（默认浅色高亮 + 白字会导致看不清）。
    /// </summary>
    private static Style BuildButtonStyle(bool primary)
    {
        var bg = primary ? Color.FromRgb(0x7C, 0x6B, 0xFF) : Color.FromRgb(0x2C, 0x2F, 0x37);
        var border = primary ? Color.FromRgb(0x7C, 0x6B, 0xFF) : Color.FromRgb(0x32, 0x35, 0x3D);
        var hoverBg = primary ? Color.FromRgb(0x6F, 0x5F, 0xF5) : Color.FromRgb(0x38, 0x3C, 0x4B);
        var hoverBorder = primary ? Color.FromRgb(0xA7, 0x9B, 0xFF) : Color.FromRgb(0x7C, 0x6B, 0xFF);
        var pressedBg = primary ? Color.FromRgb(0x65, 0x55, 0xE8) : Color.FromRgb(0x45, 0x4A, 0x5D);
        var pressedBorder = primary ? Color.FromRgb(0xA7, 0x9B, 0xFF) : Color.FromRgb(0x7C, 0x6B, 0xFF);

        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(bg)));
        style.Setters.Add(new Setter(Control.ForegroundProperty, Text));
        style.Setters.Add(new Setter(Control.BorderBrushProperty, new SolidColorBrush(border)));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(14, 7, 14, 7)));
        style.Setters.Add(new Setter(Control.FontFamilyProperty, Font));
        style.Setters.Add(new Setter(Control.FontSizeProperty, 13.0));
        style.Setters.Add(new Setter(Control.TemplateProperty, BuildButtonTemplate(6)));

        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(hoverBg)));
        hover.Setters.Add(new Setter(Control.BorderBrushProperty, new SolidColorBrush(hoverBorder)));
        hover.Setters.Add(new Setter(Control.ForegroundProperty, Text));
        style.Triggers.Add(hover);

        var pressed = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(pressedBg)));
        pressed.Setters.Add(new Setter(Control.BorderBrushProperty, new SolidColorBrush(pressedBorder)));
        pressed.Setters.Add(new Setter(Control.ForegroundProperty, Text));
        style.Triggers.Add(pressed);

        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.55));
        style.Triggers.Add(disabled);
        return style;
    }

    private static Style BuildGhostButtonStyle()
    {
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        style.Setters.Add(new Setter(Control.ForegroundProperty, Sub));
        style.Setters.Add(new Setter(Control.BorderBrushProperty, Brushes.Transparent));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
        style.Setters.Add(new Setter(Control.FontFamilyProperty, Font));
        style.Setters.Add(new Setter(Control.FontSizeProperty, 13.0));
        style.Setters.Add(new Setter(Control.TemplateProperty, BuildButtonTemplate(6)));

        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0x2E, 0x32, 0x40))));
        hover.Setters.Add(new Setter(Control.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(0x7C, 0x6B, 0xFF))));
        hover.Setters.Add(new Setter(Control.ForegroundProperty, Text));
        style.Triggers.Add(hover);

        var pressed = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0x35, 0x39, 0x52))));
        pressed.Setters.Add(new Setter(Control.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(0x7C, 0x6B, 0xFF))));
        pressed.Setters.Add(new Setter(Control.ForegroundProperty, Text));
        style.Triggers.Add(pressed);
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
        presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        presenter.SetValue(System.Windows.Documents.TextElement.ForegroundProperty,
            new TemplateBindingExtension(Button.ForegroundProperty));
        border.AppendChild(presenter);
        template.VisualTree = border;
        return template;
    }

    /// <summary>设置页滚动条：深色细轨 + 圆角滑块，悬停 / 拖动时使用主题高亮色，去掉系统默认箭头按钮。</summary>
    private static Style BuildScrollBarStyle()
    {
        const string xaml = """
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
  <ControlTemplate x:Key="VerticalScrollBarTemplate" TargetType="{x:Type ScrollBar}">
    <Grid Background="Transparent">
      <Border Width="4" Margin="0,4,0,4" Background="#282B34" CornerRadius="2" HorizontalAlignment="Center"/>
      <Track x:Name="PART_Track" Orientation="Vertical" IsDirectionReversed="True">
        <Track.DecreaseRepeatButton>
          <RepeatButton Command="{x:Static ScrollBar.PageUpCommand}" Focusable="False">
            <RepeatButton.Template>
              <ControlTemplate TargetType="{x:Type RepeatButton}">
                <Border Background="Transparent"/>
              </ControlTemplate>
            </RepeatButton.Template>
          </RepeatButton>
        </Track.DecreaseRepeatButton>
        <Track.IncreaseRepeatButton>
          <RepeatButton Command="{x:Static ScrollBar.PageDownCommand}" Focusable="False">
            <RepeatButton.Template>
              <ControlTemplate TargetType="{x:Type RepeatButton}">
                <Border Background="Transparent"/>
              </ControlTemplate>
            </RepeatButton.Template>
          </RepeatButton>
        </Track.IncreaseRepeatButton>
        <Track.Thumb>
          <Thumb MinHeight="30">
            <Thumb.Template>
              <ControlTemplate TargetType="{x:Type Thumb}">
                <Border x:Name="ThumbBody" Margin="2,0,2,0" Background="#464B5E" CornerRadius="3"/>
                <ControlTemplate.Triggers>
                  <Trigger Property="IsMouseOver" Value="True">
                    <Setter TargetName="ThumbBody" Property="Background" Value="#7C6BFF"/>
                  </Trigger>
                  <Trigger Property="IsDragging" Value="True">
                    <Setter TargetName="ThumbBody" Property="Background" Value="#A79BFF"/>
                  </Trigger>
                </ControlTemplate.Triggers>
              </ControlTemplate>
            </Thumb.Template>
          </Thumb>
        </Track.Thumb>
      </Track>
    </Grid>
  </ControlTemplate>
  <ControlTemplate x:Key="HorizontalScrollBarTemplate" TargetType="{x:Type ScrollBar}">
    <Grid Background="Transparent">
      <Border Height="4" Margin="4,0,4,0" Background="#282B34" CornerRadius="2" VerticalAlignment="Center"/>
      <Track x:Name="PART_Track" Orientation="Horizontal" IsDirectionReversed="False">
        <Track.DecreaseRepeatButton>
          <RepeatButton Command="{x:Static ScrollBar.PageLeftCommand}" Focusable="False">
            <RepeatButton.Template>
              <ControlTemplate TargetType="{x:Type RepeatButton}">
                <Border Background="Transparent"/>
              </ControlTemplate>
            </RepeatButton.Template>
          </RepeatButton>
        </Track.DecreaseRepeatButton>
        <Track.IncreaseRepeatButton>
          <RepeatButton Command="{x:Static ScrollBar.PageRightCommand}" Focusable="False">
            <RepeatButton.Template>
              <ControlTemplate TargetType="{x:Type RepeatButton}">
                <Border Background="Transparent"/>
              </ControlTemplate>
            </RepeatButton.Template>
          </RepeatButton>
        </Track.IncreaseRepeatButton>
        <Track.Thumb>
          <Thumb MinWidth="30">
            <Thumb.Template>
              <ControlTemplate TargetType="{x:Type Thumb}">
                <Border x:Name="ThumbBody" Margin="0,2,0,2" Background="#464B5E" CornerRadius="3"/>
                <ControlTemplate.Triggers>
                  <Trigger Property="IsMouseOver" Value="True">
                    <Setter TargetName="ThumbBody" Property="Background" Value="#7C6BFF"/>
                  </Trigger>
                  <Trigger Property="IsDragging" Value="True">
                    <Setter TargetName="ThumbBody" Property="Background" Value="#A79BFF"/>
                  </Trigger>
                </ControlTemplate.Triggers>
              </ControlTemplate>
            </Thumb.Template>
          </Thumb>
        </Track.Thumb>
      </Track>
    </Grid>
  </ControlTemplate>
  <Style x:Key="GameTransScrollBarStyle" TargetType="{x:Type ScrollBar}">
    <Setter Property="Background" Value="Transparent"/>
    <Setter Property="Width" Value="10"/>
    <Setter Property="MinWidth" Value="10"/>
    <Setter Property="Margin" Value="2,2,0,2"/>
    <Setter Property="Template" Value="{StaticResource VerticalScrollBarTemplate}"/>
    <Style.Triggers>
      <Trigger Property="Orientation" Value="Horizontal">
        <Setter Property="Width" Value="Auto"/>
        <Setter Property="MinWidth" Value="0"/>
        <Setter Property="Height" Value="10"/>
        <Setter Property="MinHeight" Value="10"/>
        <Setter Property="Margin" Value="2,2,2,0"/>
        <Setter Property="Template" Value="{StaticResource HorizontalScrollBarTemplate}"/>
      </Trigger>
    </Style.Triggers>
  </Style>
</ResourceDictionary>
""";
        var dictionary = (ResourceDictionary)System.Windows.Markup.XamlReader.Parse(xaml);
        return (Style)dictionary["GameTransScrollBarStyle"];
    }
}
