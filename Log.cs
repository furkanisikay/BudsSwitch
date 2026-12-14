using System.IO;

namespace BudsSwitch;

/// <summary>Appends timestamped lines to a small log file in the user's local app data folder.</summary>
internal static class Log
{
#if DEBUG && !WINDOWS
    /// <summary>
    /// Names a folder for the log of a development run. "--hostcheck" opens the app's real windows and
    /// refuses to start without it, so that its lines never land in the log of the app someone uses.
    /// </summary>
    public const string CHECK_FOLDER_VARIABLE = "BUDSSWITCH_CHECK_DATA";
#endif

    public static readonly string FilePath = Path.Combine(
#if DEBUG && !WINDOWS
        Environment.GetEnvironmentVariable(CHECK_FOLDER_VARIABLE) is { Length: > 0 } checkFolder ? checkFolder :
#endif
        // Named without checking that it exists: on Linux a fresh account may not have the folder yet, and
        // the answer for a missing folder is an empty path, which would put the log wherever the app was started.
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "BudsSwitch", "budsswitch.log");

    /// <summary>Starts a line that is there for working on the app; the history window leaves these out.</summary>
    public const string DIAGNOSTIC = "DIAG ";

    /// <summary>The length of the time every line starts with, and of the blank after it.</summary>
    public const int TIME_LENGTH = 15;

    private const long MAX_BYTES = 1024 * 1024;
    private static readonly Lock _gate = new();

    /// <summary>Called after each new line, on the thread that wrote it.</summary>
    public static Action? Written { get; set; }

    public static void Write(string message)
    {
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MAX_BYTES)
                {
                    // The newer half stays, so the history never comes up empty.
                    string[] lines = File.ReadAllLines(FilePath);
                    File.WriteAllLines(FilePath, lines[(lines.Length / 2)..]);
                }
                // Shared, so that a program that has the log open never costs a line.
                using var writer = new StreamWriter(new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite));
                writer.Write($"{DateTime.Now:MM-dd HH:mm:ss} {message}{Environment.NewLine}");
            }
            catch (IOException)
            {
                // Logging must never take the watcher down.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
        Written?.Invoke();
    }

    /// <summary>Every line of the log, oldest first; empty when it cannot be read.</summary>
    public static string[] ReadLines()
    {
        lock (_gate)
        {
            try
            {
                if (!File.Exists(FilePath)) return [];
                // Shared for writing too: a second copy of the app that only looks must never make the running one lose a line.
                using var reader = new StreamReader(new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
                return reader.ReadToEnd().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return [];
            }
        }
    }
}
