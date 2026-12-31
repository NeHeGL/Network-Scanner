namespace NetworkScanner.Services;

/// <summary>
/// The per-user data folder: %LOCALAPPDATA%\NetworkScanner on Windows,
/// ~/.local/share/NetworkScanner on Linux, ~/Library/Application Support/NetworkScanner on macOS.
/// </summary>
public static class AppPaths
{
    // Create: on Linux and macOS the plain lookup returns "" when the base folder does not exist yet.
    public static string DataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.Create),
        "NetworkScanner");
}
