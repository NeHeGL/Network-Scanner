using System.IO;

namespace NetworkScanner.Services;

/// <summary>
/// Crash-safe file writes plus handling for data files that cannot be read.
/// </summary>
public static class SafeFile
{
    private static readonly object WarningsLock = new();
    private static readonly List<string> Warnings = new();

    /// <summary>
    /// Writes to a temporary file first and swaps it in only once complete, so a crash or
    /// power loss mid-write never leaves a half-written data file behind.
    /// </summary>
    public static void WriteAllTextAtomic(string path, string contents)
    {
        var tempPath = path + ".tmp";

        // Antivirus, backup tools or a second copy of the app can hold either file for a moment.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.WriteAllText(tempPath, contents);
                File.Move(tempPath, path, overwrite: true);
                return;
            }
            catch (Exception ex) when (attempt < 5 && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(50 * attempt);
            }
        }
    }

    /// <summary>
    /// Moves an unreadable data file aside (instead of letting it be overwritten) and records
    /// a warning to show the user.
    /// </summary>
    public static void Quarantine(string path, Exception error, string description)
    {
        string message;
        try
        {
            var backup = $"{path}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Move(path, backup);
            message = $"{description} could not be read and was set aside as:\n{backup}\n\n" +
                      "Starting with an empty copy. The original was kept so nothing is lost.";
        }
        catch (Exception moveError)
        {
            message = $"{description} could not be read ({path}), and it could not be set aside: {moveError.Message}";
        }

        AppLog.Write($"Unreadable data file {path}", error);
        lock (WarningsLock)
            Warnings.Add(message);
    }

    /// <summary>Returns and clears the warnings collected while loading data files.</summary>
    public static IReadOnlyList<string> TakeWarnings()
    {
        lock (WarningsLock)
        {
            var copy = Warnings.ToList();
            Warnings.Clear();
            return copy;
        }
    }
}

/// <summary>Plain-text error log in the app data folder.</summary>
public static class AppLog
{
    private static readonly object Lock = new();

    public static string LogPath { get; } = Path.Combine(AppPaths.DataDirectory,
        "app.log");

    public static void Write(string message, Exception? error = null)
    {
        try
        {
            lock (Lock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);

                // Keep the log small: start over once it passes 1 MB.
                var info = new FileInfo(LogPath);
                if (info.Exists && info.Length > 1_000_000)
                    File.Delete(LogPath);

                var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}";
                if (error is not null)
                    line += Environment.NewLine + error;
                File.AppendAllText(LogPath, line + Environment.NewLine);
            }
        }
        catch
        {
            // Logging must never take the app down.
        }
    }
}
