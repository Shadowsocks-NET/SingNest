using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using SingboxGui.Services;
using SingboxGui.UiKit;

namespace SingboxGui.Views.Pages;

/// <summary>页面基类：统一标题区、边距与资源释放。</summary>
public abstract class PageBase : UserControl, IDisposable
{
    protected MainWindow Host { get; }
    protected AppServices App => AppServices.Current;

    protected PageBase(MainWindow host)
    {
        Host = host;
        Background = Palette.Bg;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
    }

    protected Control Header(string title, string? subtitle = null, params Control[] actions)
    {
        var left = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(Ui.H1(title));
        if (!string.IsNullOrWhiteSpace(subtitle)) left.Children.Add(Ui.Sub(subtitle));

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(left);
        if (actions.Length > 0)
        {
            var right = Ui.Row(8, actions);
            right.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(right, 1);
            grid.Children.Add(right);
        }
        return new Border { Padding = new Thickness(28, 22, 28, 14), Child = grid };
    }

    protected static Grid Layout(Control header, Control body)
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        grid.Children.Add(header);
        Grid.SetRow(body, 1);
        body.Margin = new Thickness(28, 0, 28, 24);
        grid.Children.Add(body);
        return grid;
    }

    protected static ScrollViewer Scroll(Control content)
        => new()
        {
            Content = content,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        };

    public virtual void Dispose()
    {
    }
}

public static class Format
{
    public static string Bytes(long bytes)
    {
        if (bytes < 0) bytes = 0;
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{value:F0} {units[unit]}" : $"{value:F1} {units[unit]}";
    }

    public static string Speed(long bytesPerSecond) => Bytes(bytesPerSecond) + "/s";

    public static string Duration(TimeSpan span)
    {
        if (L.IsChinese)
        {
            if (span.TotalHours >= 1) return $"{(int)span.TotalHours} 小时 {span.Minutes} 分";
            if (span.TotalMinutes >= 1) return $"{span.Minutes} 分 {span.Seconds} 秒";
            return $"{span.Seconds} 秒";
        }

        if (span.TotalHours >= 1) return $"{(int)span.TotalHours}h {span.Minutes}m";
        if (span.TotalMinutes >= 1) return $"{span.Minutes}m {span.Seconds}s";
        return $"{span.Seconds}s";
    }

    public static string Ago(DateTime? time)
    {
        if (time is null) return L.T("从未", "never");
        var span = DateTime.Now - time.Value;
        if (span.TotalMinutes < 1) return L.T("刚刚", "just now");
        if (span.TotalMinutes < 60) return L.T($"{(int)span.TotalMinutes} 分钟前", $"{(int)span.TotalMinutes} minutes ago");
        if (span.TotalHours < 24) return L.T($"{(int)span.TotalHours} 小时前", $"{(int)span.TotalHours} hours ago");
        return time.Value.ToString("MM-dd HH:mm");
    }
}
