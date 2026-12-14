using System.IO.Pipes;

namespace BudsSwitch;

/// <summary>
/// Starting the app while it is running opens the running copy's panel. A tray icon is not a given
/// on Linux (GNOME shows none without an extension), and without one the app would have no way in
/// and no Exit; this way always works, and a launcher or a keyboard shortcut can use it.
/// </summary>
internal static class SecondStart
{
    // Only this user's own programs can reach it (PipeOptions.CurrentUserOnly).
    private const string PIPE_NAME = "BudsSwitch-open";
    private const int TELL_TIMEOUT_MS = 1000;

    /// <summary>Waits, on a thread of its own, for later starts and posts the tray icon's click for each.</summary>
    public static void Listen(nint window, uint clickMessage) => new Thread(() =>
    {
        while (true)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(PIPE_NAME, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                pipe.WaitForConnection();
                Native.PostMessageW(window, clickMessage, 0, (nint)Native.NIN_SELECT);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Write($"a second start cannot open the panel: {ex.Message}");
                return;
            }
        }
    }) { IsBackground = true, Name = "second start" }.Start();

    /// <summary>Called by the copy that found another one running, just before it ends.</summary>
    public static void Tell()
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", PIPE_NAME, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(TELL_TIMEOUT_MS);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException) { }
    }
}
