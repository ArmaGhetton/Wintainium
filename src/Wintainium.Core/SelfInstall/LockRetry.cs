namespace Wintainium.Core.SelfInstall;

/// <summary>
/// Retries a file step that fails because another process briefly holds the file. Right after a new
/// exe is written, antivirus (Microsoft Defender, SmartScreen) opens it to scan it, and renaming or
/// rewriting it then fails with "being used by another process" until the scan ends.
/// </summary>
public static class LockRetry
{
    private const int ErrorAccessDenied = 5;
    private const int ErrorSharingViolation = 32;
    private const int ErrorLockViolation = 33;

    /// <summary>The waits between tries: about 15 seconds in all, short at first.</summary>
    public static readonly IReadOnlyList<TimeSpan> Delays =
    [
        .. new[] { 100, 250, 500, 1000, 1000, 1000, 1000, 1000, 1000, 1000, 1000, 1000, 1000, 1000, 1000, 1000 }
            .Select(ms => TimeSpan.FromMilliseconds(ms)),
    ];

    /// <summary>
    /// True for "being used by another process" (sharing or lock violation). A file that a scanner
    /// still holds while it is being replaced can also answer "access denied" for a moment.
    /// </summary>
    public static bool IsTransient(Exception ex) => ex switch
    {
        IOException io => (io.HResult & 0xFFFF) is ErrorSharingViolation or ErrorLockViolation
            || io.Message.Contains("being used by another process", StringComparison.OrdinalIgnoreCase),
        UnauthorizedAccessException ua => (ua.HResult & 0xFFFF) == ErrorAccessDenied,
        _ => false,
    };

    /// <summary>Runs <paramref name="step"/>, retrying after each wait in <see cref="Delays"/> while it fails with a transient error.</summary>
    public static void Run(Action step, Action<TimeSpan>? sleep = null)
    {
        ArgumentNullException.ThrowIfNull(step);
        sleep ??= Thread.Sleep;
        for (int i = 0; ; i++)
        {
            try
            {
                step();
                return;
            }
            catch (Exception ex) when (i < Delays.Count && IsTransient(ex))
            {
                sleep(Delays[i]);
            }
        }
    }
}
