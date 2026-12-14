using System.Security;

namespace BudsSwitch;

/// <summary>
/// Starting with the session, which Windows keeps in its registry. On Linux it is a desktop entry in
/// the autostart folder (freedesktop.org's Desktop Application Autostart Specification), on macOS a
/// launch agent ("Creating Launch Daemons and Agents" in Apple's documentation archive). Each is one
/// small file the user can also delete by hand.
/// </summary>
internal static class Autostart
{
    private const string ENTRY_NAME = "budsswitch.desktop", AGENT_NAME = "budsswitch.plist", AGENT_LABEL = "budsswitch";

    private static string File =>
        OperatingSystem.IsMacOS()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents", AGENT_NAME)
            : Path.Combine(Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } config ? config
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config"), "autostart", ENTRY_NAME);

    /// <summary>Whether the file is there and starts this very program.</summary>
    public static bool Enabled
    {
        get
        {
            try
            {
                return System.IO.File.Exists(File) && System.IO.File.ReadAllText(File).Contains(Escaped(Environment.ProcessPath!), StringComparison.Ordinal);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    public static void Set(bool enabled)
    {
        try
        {
            if (!enabled)
            {
                System.IO.File.Delete(File);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(File)!);
            string path = Escaped(Environment.ProcessPath!);
            System.IO.File.WriteAllText(File, OperatingSystem.IsMacOS()
                ? $"""
                   <?xml version="1.0" encoding="UTF-8"?>
                   <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                   <plist version="1.0">
                   <dict>
                       <key>Label</key><string>{AGENT_LABEL}</string>
                       <key>ProgramArguments</key><array><string>{path}</string></array>
                       <key>RunAtLoad</key><true/>
                   </dict>
                   </plist>

                   """
                : $"""
                   [Desktop Entry]
                   Type=Application
                   Name={Program.APP_NAME}
                   Exec="{path}"
                   X-GNOME-Autostart-enabled=true

                   """);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write($"start at login NOT changed: {ex.Message}"); }
    }

    /// <summary>The program's path as each file writes it: XML text on macOS, a quoted Exec argument on Linux.</summary>
    private static string Escaped(string path) =>
        OperatingSystem.IsMacOS() ? SecurityElement.Escape(path) : path.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("$", "\\$").Replace("`", "\\`");
}
