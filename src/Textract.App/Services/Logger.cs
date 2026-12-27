using System.IO;

namespace Textract.App.Services;

public static class Logger
{
    private static readonly object Sync = new();
    private static readonly string LogDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Textract",
        "logs");

    public static string LogFilePath => Path.Combine(LogDir, "textract.log");

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message} :: {ex}");

    private static void Write(string level, string message)
    {
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(LogDir);
                if (File.Exists(LogFilePath) && new FileInfo(LogFilePath).Length > 1_000_000)
                {
                    var oldPath = LogFilePath + ".old";
                    File.Move(LogFilePath, oldPath, overwrite: true);
                }
                File.AppendAllText(LogFilePath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Logging must never crash the app.
        }
    }
}
