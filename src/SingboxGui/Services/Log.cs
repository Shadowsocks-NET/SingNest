using System.Text;

namespace SingboxGui.Services;

/// <summary>GUI 自身的日志：写入 logs/gui.log，同时保留内存环形缓冲给界面展示。</summary>
public static class Log
{
    private const int MemoryCapacity = 2000;
    private static readonly object Gate = new();
    private static readonly Queue<string> Memory = new();
    private static readonly List<string> Ring = new(MemoryCapacity);
    private static StreamWriter? _writer;
    private static long _bytesWritten;

    public static event Action<string>? LineAdded;

    public static IReadOnlyList<string> Recent
    {
        get { lock (Gate) return Ring.ToArray(); }
    }

    public static void Init()
    {
        try
        {
            AppPaths.EnsureCreated();
            var path = AppPaths.GuiLogFile;
            if (File.Exists(path) && new FileInfo(path).Length > 2 * 1024 * 1024)
            {
                File.Move(path, path + ".1", true);
            }
            _writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false))
            {
                AutoFlush = true
            };
        }
        catch
        {
            _writer = null;
        }
    }

    public static void Debug(string message) => Write("DBG", message);
    public static void Info(string message) => Write("INF", message);
    public static void Warn(string message) => Write("WRN", message);
    public static void Error(string message) => Write("ERR", message);

    public static void Write(string level, string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss} {level} {message}";
        lock (Gate)
        {
            Ring.Add(line);
            if (Ring.Count > MemoryCapacity) Ring.RemoveAt(0);
            try
            {
                _writer?.WriteLine(line);
                _bytesWritten += line.Length;
                if (_bytesWritten > 4 * 1024 * 1024)
                {
                    _bytesWritten = 0;
                    _writer?.Flush();
                }
            }
            catch { /* 日志失败不影响主流程 */ }
        }
        try { LineAdded?.Invoke(line); } catch { }
    }

    public static void Shutdown()
    {
        lock (Gate)
        {
            try { _writer?.Flush(); _writer?.Dispose(); } catch { }
            _writer = null;
        }
    }
}
