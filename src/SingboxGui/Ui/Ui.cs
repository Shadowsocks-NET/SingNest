using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using SingboxGui.Services;

namespace SingboxGui.UiKit;

/// <summary>界面构建辅助方法，统一视觉语言。</summary>
public static class Ui
{
    public static readonly FontFamily UiFont = new("Microsoft YaHei UI, Segoe UI, Inter");
    public static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas, Microsoft YaHei UI");

    public static TextBlock T(string text, double size = 13, IBrush? color = null, FontWeight? weight = null)
        => new()
        {
            Text = text,
            FontSize = size,
            Foreground = color ?? Palette.TextPrimary,
            FontWeight = weight ?? FontWeight.Normal,
            FontFamily = UiFont,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };

    public static TextBlock H1(string text) => T(text, 25, Palette.TextPrimary, FontWeight.SemiBold);
    public static TextBlock H2(string text) => T(text, 15.5, Palette.TextPrimary, FontWeight.SemiBold);
    public static TextBlock Sub(string text) => T(text, 12.5, Palette.TextSecondary);
    public static TextBlock Muted(string text) => T(text, 12, Palette.TextMuted);
    public static TextBlock Mono(string text, double size = 12) => new()
    {
        Text = text,
        FontFamily = MonoFont,
        FontSize = size,
        Foreground = Palette.TextSecondary,
        TextWrapping = TextWrapping.NoWrap
    };

    public static Control Icon(string key, double size = 18, IBrush? color = null)
        => new Avalonia.Controls.Shapes.Path
        {
            Data = Icons.Get(key),
            Fill = color ?? Palette.TextSecondary,
            Width = size,
            Height = size,
            Stretch = Avalonia.Media.Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

    public static Border Card(Control child, double padding = 18, IBrush? background = null, double radius = 12)
        => new()
        {
            Background = background ?? Palette.CardBg,
            BorderBrush = Palette.CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(radius),
            Padding = new Thickness(padding),
            BoxShadow = Palette.CardShadow,
            Child = child
        };

    public static Border Divider(double margin = 0)
        => new()
        {
            Height = 1,
            Background = Palette.CardBorder,
            Margin = new Thickness(0, margin, 0, margin)
        };

    public static Control VSpace(double height) => new Border { Height = height, Background = Brushes.Transparent };
    public static Control HSpace(double width) => new Border { Width = width, Background = Brushes.Transparent };

    public static StackPanel Row(double spacing = 8, params Control[] children)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = spacing,
            VerticalAlignment = VerticalAlignment.Center
        };
        foreach (var c in children) panel.Children.Add(c);
        return panel;
    }

    public static StackPanel Col(double spacing = 8, params Control[] children)
    {
        var panel = new StackPanel { Orientation = Orientation.Vertical, Spacing = spacing };
        foreach (var c in children) panel.Children.Add(c);
        return panel;
    }

    /// <summary>把子元素拉伸到整行。</summary>
    public static T Stretch<T>(T control, bool horizontal = true) where T : Control
    {
        if (horizontal) control.HorizontalAlignment = HorizontalAlignment.Stretch;
        return control;
    }

    public static Button Btn(string text, Action? click = null, string kind = "secondary", string? icon = null, bool small = false)
    {
        text = L.Tr(text);
        var button = new Button
        {
            Padding = small ? new Thickness(10, 4) : new Thickness(14, 7),
            MinHeight = small ? 28 : 34,
            CornerRadius = new CornerRadius(8),
            FontSize = small ? 12 : 13,
            FontWeight = FontWeight.Medium,
            FontFamily = UiFont,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            BorderThickness = new Thickness(1),
            Cursor = new Cursor(StandardCursorType.Hand),
            Background = Brushes.Transparent
        };

        Control content;
        if (icon is not null)
        {
            content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children =
                {
                    Icon(icon, small ? 14 : 15, kind == "primary" ? Palette.White : Palette.TextSecondary),
                    T(text, small ? 12 : 13, kind == "primary" ? Palette.White : Palette.TextPrimary, FontWeight.Medium)
                }
            };
        }
        else
        {
            content = T(text, small ? 12 : 13, kind == "primary" ? Palette.White : Palette.TextPrimary, FontWeight.Medium);
        }
        button.Content = content;

        switch (kind)
        {
            case "primary":
                button.Background = Palette.Accent;
                button.Foreground = Palette.White;
                button.BorderBrush = Brushes.Transparent;
                button.Resources["ButtonBackgroundPointerOver"] = Palette.AccentHover;
                button.Resources["ButtonBackgroundPressed"] = Palette.AccentPressed;
                button.Resources["ButtonForegroundPointerOver"] = Palette.White;
                button.Resources["ButtonForegroundPressed"] = Palette.White;
                button.Resources["ButtonBorderBrushPointerOver"] = Brushes.Transparent;
                button.Resources["ButtonBorderBrushPressed"] = Brushes.Transparent;
                break;
            case "danger":
                button.Background = Palette.DangerSoft;
                button.Foreground = Palette.Danger;
                button.BorderBrush = Brushes.Transparent;
                button.Resources["ButtonBackgroundPointerOver"] = Palette.DangerSoft;
                button.Resources["ButtonBackgroundPressed"] = Palette.DangerSoft;
                break;
            case "ghost":
                button.Background = Brushes.Transparent;
                button.Foreground = Palette.TextSecondary;
                button.BorderBrush = Brushes.Transparent;
                button.Resources["ButtonBackgroundPointerOver"] = Palette.HoverBg;
                button.Resources["ButtonBackgroundPressed"] = Palette.PressedBg;
                button.Resources["ButtonBorderBrush"] = Brushes.Transparent;
                button.Resources["ButtonBorderBrushPointerOver"] = Brushes.Transparent;
                break;
            default:
                button.Background = Palette.CardBg;
                button.Foreground = Palette.TextPrimary;
                button.BorderBrush = Palette.CardBorder;
                button.Resources["ButtonBackgroundPointerOver"] = Palette.HoverBg;
                button.Resources["ButtonBackgroundPressed"] = Palette.PressedBg;
                button.Resources["ButtonBorderBrushPointerOver"] = Palette.CardBorder;
                button.Resources["ButtonBorderBrushPressed"] = Palette.CardBorder;
                break;
        }

        if (click is not null) button.Click += (_, _) => click();
        return button;
    }

    public static Button Btn(string text, Func<Task> click, string kind = "secondary", string? icon = null, bool small = false)
    {
        var button = Btn(text, (Action?)null, kind, icon, small);
        button.Click += async (_, _) =>
        {
            try
            {
                await click();
            }
            catch (Exception ex)
            {
                Log.Error($"界面操作异常：{ex}");
            }
        };
        return button;
    }

    public static Button IconBtn(string icon, string tooltip, Action? click = null, bool danger = false)
    {
        var button = new Button
        {
            Width = 32,
            Height = 32,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(8),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand),
            Content = Icon(icon, 16, danger ? Palette.Danger : Palette.TextSecondary)
        };
        button.Resources["ButtonBackgroundPointerOver"] = danger ? Palette.DangerSoft : Palette.HoverBg;
        button.Resources["ButtonBackgroundPressed"] = Palette.PressedBg;
        button.Resources["ButtonBorderBrush"] = Brushes.Transparent;
        button.Resources["ButtonBorderBrushPointerOver"] = Brushes.Transparent;
        ToolTip.SetTip(button, tooltip);
        if (click is not null) button.Click += (_, _) => click();
        return button;
    }

    public static Button IconBtn(string icon, string tooltip, Func<Task> click, bool danger = false)
    {
        var button = IconBtn(icon, tooltip, (Action?)null, danger);
        button.Click += async (_, _) =>
        {
            try
            {
                await click();
            }
            catch (Exception ex)
            {
                Log.Error($"界面操作异常：{ex}");
            }
        };
        return button;
    }

    public static Border Badge(string text, IBrush foreground, IBrush background)
        => new()
        {
            Background = background,
            CornerRadius = new CornerRadius(99),
            Padding = new Thickness(9, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Child = T(text, 11.5, foreground, FontWeight.SemiBold)
        };

    public static Border Dot(IBrush color, double size = 8)
        => new()
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2),
            Background = color,
            VerticalAlignment = VerticalAlignment.Center
        };

    public static TextBox Input(string? watermark = null, string? text = null, bool multiline = false, double? height = null)
    {
        var box = new TextBox
        {
            PlaceholderText = watermark is null ? null : L.Tr(watermark),
            Text = text ?? "",
            FontSize = 13,
            FontFamily = UiFont,
            MinHeight = 34,
            Padding = new Thickness(10, 6),
            CornerRadius = new CornerRadius(8),
            Background = Palette.CardBg,
            BorderBrush = Palette.CardBorder,
            BorderThickness = new Thickness(1),
            Foreground = Palette.TextPrimary,
            AcceptsReturn = multiline,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
            VerticalContentAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center
        };
        if (height is not null) box.Height = height.Value;
        return box;
    }

    public static ComboBox Combo(IEnumerable<string> options, int selected = 0, double? width = null)
    {
        var combo = new ComboBox
        {
            ItemsSource = options.ToList(),
            SelectedIndex = selected,
            FontSize = 13,
            FontFamily = UiFont,
            MinHeight = 34,
            Padding = new Thickness(10, 5),
            CornerRadius = new CornerRadius(8),
            Background = Palette.CardBg,
            BorderBrush = Palette.CardBorder,
            Foreground = Palette.TextPrimary
        };
        if (width is not null) combo.Width = width.Value;
        return combo;
    }

    public static Control Field(string label, Control input, string? hint = null)
    {
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(T(L.Tr(label), 12, Palette.TextSecondary, FontWeight.Medium));
        panel.Children.Add(input);
        if (!string.IsNullOrWhiteSpace(hint))
            panel.Children.Add(Muted(L.Tr(hint)));
        return panel;
    }

    public static CheckBox Check(string text, bool value = false, Action<bool>? changed = null)
    {
        var cb = new CheckBox
        {
            Content = T(L.Tr(text), 12.5, Palette.TextPrimary),
            IsChecked = value,
            FontFamily = UiFont,
            MinHeight = 26
        };
        if (changed is not null) cb.IsCheckedChanged += (_, _) => changed(cb.IsChecked == true);
        return cb;
    }

    public static ToggleSwitch Switch(bool value, Action<bool>? changed = null, string? on = null, string? off = null)
    {
        var sw = new ToggleSwitch
        {
            IsChecked = value,
            OnContent = on,
            OffContent = off,
            FontFamily = UiFont,
            FontSize = 12.5,
            MinHeight = 28,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (changed is not null) sw.IsCheckedChanged += (_, _) => changed(sw.IsChecked == true);
        return sw;
    }

    public static Control SectionHeader(string title, string? subtitle = null, params Control[] actions)
    {
        var left = new StackPanel { Spacing = 3 };
        left.Children.Add(H2(title));
        if (!string.IsNullOrWhiteSpace(subtitle)) left.Children.Add(Muted(subtitle));

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(left);
        if (actions.Length > 0)
        {
            var right = Row(8, actions);
            Grid.SetColumn(right, 1);
            grid.Children.Add(right);
        }
        return grid;
    }

    public static Control EmptyState(string icon, string title, string? subtitle = null, Control? action = null)
    {
        var panel = new StackPanel
        {
            Spacing = 10,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 40)
        };
        panel.Children.Add(new Border
        {
            Width = 52,
            Height = 52,
            CornerRadius = new CornerRadius(16),
            Background = Palette.AccentSoft,
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = Icon(icon, 24, Palette.Accent)
        });
        panel.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            Foreground = Palette.TextPrimary,
            HorizontalAlignment = HorizontalAlignment.Center,
            FontFamily = UiFont
        });
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            panel.Children.Add(new TextBlock
            {
                Text = subtitle,
                FontSize = 12,
                Foreground = Palette.TextMuted,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 360,
                HorizontalAlignment = HorizontalAlignment.Center,
                FontFamily = UiFont
            });
        }
        if (action is not null)
        {
            action.HorizontalAlignment = HorizontalAlignment.Center;
            panel.Children.Add(action);
        }
        return panel;
    }

    public static TextBlock Ellipsis(string text, double size = 13, IBrush? color = null)
    {
        var t = T(text, size, color);
        t.TextTrimming = TextTrimming.CharacterEllipsis;
        t.TextWrapping = TextWrapping.NoWrap;
        return t;
    }
}
