using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using SingboxGui.Services;

namespace SingboxGui;

internal static class Program
{
    private static Mutex? _mutex;
    private static bool _ownsMutex;

    [STAThread]
    public static void Main(string[] args)
    {
        _mutex = new Mutex(true, @"Local\SingboxGui.SingleInstance", out var createdNew);

        // 管理员重启时，新实例先等旧实例释放互斥体，避免“重启”变成激活旧窗口。
        if (!createdNew && args.Contains("--replace", StringComparer.OrdinalIgnoreCase))
        {
            for (var i = 0; i < 100 && !createdNew; i++)
            {
                Thread.Sleep(100);
                try
                {
                    if (_mutex.WaitOne(0)) createdNew = true;
                }
                catch (AbandonedMutexException)
                {
                    createdNew = true;
                }
            }
        }

        if (!createdNew)
        {
            ActivateExistingWindow();
            _mutex.Dispose();
            return;
        }
        _ownsMutex = true;

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.Error("未处理异常：" + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("未观察的任务异常：" + e.Exception);
            e.SetObserved();
        };

        App.Args = args;
        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            if (_ownsMutex)
            {
                try { _mutex.ReleaseMutex(); } catch { }
            }
            _mutex.Dispose();
        }
    }

    private static void ActivateExistingWindow()
    {
        if (!OperatingSystem.IsWindows()) return;
        var hwnd = FindWindow(null, AppServices.DisplayName);
        // 兼容改名后仍在运行的旧版本窗口
        if (hwnd == IntPtr.Zero) hwnd = FindWindow(null, "sing-box GUI");
        if (hwnd == IntPtr.Zero) return;
        ShowWindow(hwnd, 9);
        SetForegroundWindow(hwnd);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string lpWindowName);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
