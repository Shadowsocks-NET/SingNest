using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using SingboxGui.Services;
using SingboxGui.UiKit;

namespace SingboxGui.Views;

public static class Dialogs
{
    public static async Task<bool> ConfirmAsync(Window owner, string title, string message, string okText = "确定", bool danger = true)
    {
        var dialog = CreateBase(title, 430);
        JsonEditorParts(dialog, message, out var body);
        var result = false;
        var ok = Ui.Btn(okText, (Action?)null, danger ? "danger" : "primary");
        var cancel = Ui.Btn("取消", (Action?)null, "secondary");
        var buttons = Ui.Row(8, cancel, ok);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;

        var root = new StackPanel { Spacing = 18, Margin = new Thickness(22) };
        root.Children.Add(body);
        root.Children.Add(buttons);
        dialog.Content = root;

        ok.Click += (_, _) => { result = true; dialog.Close(); };
        cancel.Click += (_, _) => dialog.Close();
        await dialog.ShowDialog(owner);
        return result;
    }

    public static async Task<string?> PromptAsync(Window owner, string title, string label, string initial = "", string? watermark = null, string? hint = null)
    {
        var dialog = CreateBase(title, 440);
        var box = Ui.Input(watermark, initial);
        box.MinHeight = 38;
        string? result = null;
        var ok = Ui.Btn("保存", (Action?)null, "primary");
        var cancel = Ui.Btn("取消", (Action?)null, "secondary");
        var buttons = Ui.Row(8, cancel, ok);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;

        var root = new StackPanel { Spacing = 16, Margin = new Thickness(22) };
        root.Children.Add(Ui.Field(label, box, hint));
        root.Children.Add(buttons);
        dialog.Content = root;

        void Submit()
        {
            var text = box.Text?.Trim();
            if (string.IsNullOrWhiteSpace(text)) return;
            result = text;
            dialog.Close();
        }

        ok.Click += (_, _) => Submit();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter) Submit();
        };
        cancel.Click += (_, _) => dialog.Close();
        dialog.Opened += (_, _) => box.Focus();
        await dialog.ShowDialog(owner);
        return result;
    }

    public static async Task MessageAsync(Window owner, string title, string message, bool isError = false)
    {
        var dialog = CreateBase(title, 470);
        var panel = new StackPanel { Spacing = 14, Margin = new Thickness(22) };
        if (isError)
        {
            panel.Children.Add(new Border
            {
                Background = Palette.DangerSoft,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12),
                Child = Ui.T(message, 12.5, Palette.Danger)
            });
        }
        else
        {
            panel.Children.Add(Ui.T(message, 13, Palette.TextSecondary));
        }

        var ok = Ui.Btn("知道了", (Action?)null, "primary");
        ok.HorizontalAlignment = HorizontalAlignment.Right;
        panel.Children.Add(ok);
        dialog.Content = panel;
        ok.Click += (_, _) => dialog.Close();
        await dialog.ShowDialog(owner);
    }

    public static async Task<string?> TextEditorAsync(Window owner, string title, string initial, string? hint = null, bool readOnly = false)
    {
        var dialog = CreateBase(title, 760, 640);
        string? result = null;
        var box = Ui.Input(null, initial, multiline: true);
        box.FontFamily = Ui.MonoFont;
        box.FontSize = 12;
        box.IsReadOnly = readOnly;
        box.AcceptsTab = true;
        box.VerticalContentAlignment = VerticalAlignment.Top;

        var ok = Ui.Btn(readOnly ? "关闭" : "保存", (Action?)null, "primary");
        var cancel = Ui.Btn("取消", (Action?)null, "secondary");
        cancel.IsVisible = !readOnly;
        var buttons = Ui.Row(8, cancel, ok);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;

        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            Margin = new Thickness(20)
        };
        if (!string.IsNullOrWhiteSpace(hint))
        {
            var hintBlock = Ui.Muted(hint);
            hintBlock.Margin = new Thickness(0, 0, 0, 10);
            grid.Children.Add(hintBlock);
        }
        Grid.SetRow(box, 1);
        grid.Children.Add(box);
        Grid.SetRow(buttons, 2);
        buttons.Margin = new Thickness(0, 14, 0, 0);
        grid.Children.Add(buttons);
        dialog.Content = grid;

        ok.Click += (_, _) => { result = box.Text ?? ""; dialog.Close(); };
        cancel.Click += (_, _) => dialog.Close();
        await dialog.ShowDialog(owner);
        return result;
    }

    public static async Task<bool> RunWithProgressAsync(Window owner, string title, Func<IProgress<(double progress, string status)>, Task> action)
    {
        var dialog = new ProgressDialog(title);
        var task = dialog.ShowDialog(owner);
        try
        {
            await action(dialog.Progress);
            dialog.Complete();
            await Task.Delay(350);
            try { dialog.Close(); } catch { }
            await task;
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"{title}失败：{ex.Message}");
            dialog.Fail(ex.Message);
            await task; // 等待用户关闭错误对话框
            return false;
        }
    }

    internal static Window CreateBase(string title, double width, double height = 0)
    {
        var w = new Window
        {
            Title = title,
            Width = width,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Background = Palette.Bg,
            FontFamily = Ui.UiFont,
            SizeToContent = height <= 0 ? SizeToContent.Height : SizeToContent.Manual
        };
        if (height > 0) w.Height = height;
        if (SingboxGui.App.MainWindow is { } mw && mw.Icon is not null) w.Icon = mw.Icon;
        return w;
    }

    private static void JsonEditorParts(Window dialog, string message, out Control body)
    {
        body = Ui.T(message, 13, Palette.TextSecondary);
    }

    public sealed class ProgressDialog : Window
    {
        private readonly TextBlock _status;
        private readonly ProgressBar _bar;
        private readonly TextBlock _error;
        private readonly Button _close;

        public IProgress<(double progress, string status)> Progress { get; }

        public ProgressDialog(string title) : base()
        {
            Title = title;
            Width = 460;
            CanResize = false;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Palette.Bg;
            FontFamily = Ui.UiFont;

            _status = Ui.T("准备中…", 12.5, Palette.TextSecondary);
            _bar = new ProgressBar { Minimum = 0, Maximum = 100, Value = 0, Height = 6, CornerRadius = new CornerRadius(3) };
            _error = Ui.T("", 12, Palette.Danger);
            _error.IsVisible = false;
            _close = Ui.Btn("关闭", (Action?)null, "secondary");
            _close.IsVisible = false;
            _close.HorizontalAlignment = HorizontalAlignment.Right;
            _close.Click += (_, _) => Close();

            var panel = new StackPanel { Spacing = 14, Margin = new Thickness(22) };
            panel.Children.Add(Ui.T(title, 15, Palette.TextPrimary, FontWeight.SemiBold));
            panel.Children.Add(_bar);
            panel.Children.Add(_status);
            panel.Children.Add(_error);
            panel.Children.Add(_close);
            Content = panel;

            Progress = new Progress<(double, string)>(value => Dispatcher.UIThread.Post(() =>
            {
                _bar.Value = Math.Clamp(value.Item1 * 100, 0, 100);
                _status.Text = value.Item2;
            }));
        }

        public void Complete()
        {
            _bar.Value = 100;
            _status.Text = "完成";
        }

        public void Fail(string message)
        {
            _error.Text = message;
            _error.IsVisible = true;
            _status.Text = "操作失败";
            _close.IsVisible = true;
        }
    }
}
