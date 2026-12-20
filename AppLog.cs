using System.Text;

namespace TaskbarProWakeRestart;

internal static class AppLog
{
    private static readonly object Gate = new();
    private const long MaxLogBytes = 512 * 1024;

    public static void Write(string message, string level = "INFO")
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppPaths.InstallDirectory);
                var logFile = AppPaths.LogFile;
                if (File.Exists(logFile) && new FileInfo(logFile).Length > MaxLogBytes)
                {
                    var oldFile = logFile + ".old";
                    File.Move(logFile, oldFile, overwrite: true);
                }

                var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} [{level}] {message}{Environment.NewLine}";
                File.AppendAllText(logFile, line, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
        }
        catch
        {
            // 日志失败不能影响主流程。
        }
    }

    public static string ReadTail(int maxLines = 200)
    {
        try
        {
            if (!File.Exists(AppPaths.LogFile))
            {
                return string.Empty;
            }

            var lines = File.ReadLines(AppPaths.LogFile, Encoding.UTF8).ToArray();
            return string.Join(Environment.NewLine, lines.TakeLast(maxLines));
        }
        catch (Exception ex)
        {
            return $"读取日志失败：{ex.Message}";
        }
    }
}
