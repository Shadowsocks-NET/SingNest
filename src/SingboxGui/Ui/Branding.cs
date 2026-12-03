using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using SingboxGui.Services;

namespace SingboxGui.UiKit;

public static class Branding
{
    /// <summary>用代码绘制应用图标，避免额外资源依赖。</summary>
    public static WindowIcon CreateIcon()
    {
        try
        {
            const int size = 64;
            var root = new Border
            {
                Width = size,
                Height = size,
                Background = Palette.AccentGradient(),
                CornerRadius = new CornerRadius(16),
                Child = new TextBlock
                {
                    Text = "S",
                    FontSize = 36,
                    FontWeight = FontWeight.Bold,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    FontFamily = new FontFamily("Segoe UI, Inter")
                }
            };
            root.Measure(new Size(size, size));
            root.Arrange(new Rect(0, 0, size, size));

            var bitmap = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));
            bitmap.Render(root);
            using var stream = new MemoryStream();
            bitmap.Save(stream, PngBitmapEncoderOptions.Default);
            stream.Position = 0;
            return new WindowIcon(stream);
        }
        catch (Exception ex)
        {
            Log.Warn($"生成图标失败：{ex.Message}");
            return new WindowIcon(new MemoryStream());
        }
    }

    /// <summary>把窗口图标保存成 PNG，供托盘等需要文件/流的地方复用。</summary>
    public static Stream? IconStream()
    {
        try
        {
            const int size = 64;
            var root = new Border
            {
                Width = size,
                Height = size,
                Background = Palette.AccentGradient(),
                CornerRadius = new CornerRadius(16),
                Child = new TextBlock
                {
                    Text = "S",
                    FontSize = 36,
                    FontWeight = FontWeight.Bold,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            root.Measure(new Size(size, size));
            root.Arrange(new Rect(0, 0, size, size));
            var bitmap = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));
            bitmap.Render(root);
            var ms = new MemoryStream();
            bitmap.Save(ms, PngBitmapEncoderOptions.Default);
            ms.Position = 0;
            return ms;
        }
        catch
        {
            return null;
        }
    }
}
