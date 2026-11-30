using Wintainium.Core.SelfInstall;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.SelfInstall;

/// <summary>Retrying file steps while antivirus scans a freshly written exe (I-01).</summary>
public sealed class LockRetryTests : IDisposable
{
    private static readonly Version V040 = new(0, 4, 0, 0);
    private readonly TempDir dir = new();
    private readonly List<TimeSpan> waits = [];

    public void Dispose() => dir.Dispose();

    private string Install => dir.File("Programs/Wintainium");

    private static IOException Win32Io(int code) => new("The process cannot access the file") { HResult = unchecked((int)0x80070000) | code };

    [Theory]
    [InlineData(32)] // ERROR_SHARING_VIOLATION
    [InlineData(33)] // ERROR_LOCK_VIOLATION
    public void A_file_in_use_is_retried_until_it_is_free(int code)
    {
        int tries = 0;
        LockRetry.Run(
            () =>
            {
                if (++tries < 4)
                {
                    throw Win32Io(code);
                }
            },
            waits.Add);
        Assert.Equal(4, tries);
        Assert.Equal(LockRetry.Delays.Take(3), waits);
    }

    [Fact]
    public void A_file_that_stays_in_use_fails_after_about_fifteen_seconds()
    {
        int tries = 0;
        Assert.Throws<IOException>(() => LockRetry.Run(() => { tries++; throw Win32Io(32); }, waits.Add));
        Assert.Equal(LockRetry.Delays.Count + 1, tries);
        double total = waits.Sum(w => w.TotalSeconds);
        Assert.InRange(total, 10, 20);
    }

    [Fact]
    public void Other_errors_are_not_retried()
    {
        int tries = 0;
        Assert.Throws<FileNotFoundException>(() => LockRetry.Run(() => { tries++; throw new FileNotFoundException("gone"); }, waits.Add));
        Assert.Throws<IOException>(() => LockRetry.Run(() => { tries++; throw Win32Io(112); }, waits.Add)); // disk full
        Assert.Throws<InvalidOperationException>(() => LockRetry.Run(() => { tries++; throw new InvalidOperationException(); }, waits.Add));
        Assert.Equal(3, tries);
        Assert.Empty(waits);
    }

    [Fact]
    public void Install_waits_while_a_scanner_holds_the_new_file()
    {
        string own = dir.Write("Downloads/Wintainium.exe", "new exe");
        string temp = Path.Combine(Install, "Wintainium.exe.new");
        dir.Write("Programs/Wintainium/Wintainium.exe.new", "half");

        // like Defender: the file is open for reading while it is scanned, then closed
        FileStream? scanner = new(temp, FileMode.Open, FileAccess.Read, FileShare.Read);
        string exe = SelfInstaller.Install(own, Install, V040, w =>
        {
            waits.Add(w);
            scanner?.Dispose();
            scanner = null;
        });

        Assert.Single(waits);
        Assert.Equal("new exe", File.ReadAllText(exe));
        Assert.False(File.Exists(temp));
        Assert.Equal(V040, SelfInstaller.ReadMarker(Install));
    }

    [Fact]
    public void A_stale_new_file_from_an_earlier_try_is_replaced()
    {
        string own = dir.Write("Downloads/Wintainium.exe", "new exe");
        dir.Write("Programs/Wintainium/Wintainium.exe.new", "a much longer leftover from a failed install");
        string exe = SelfInstaller.Install(own, Install, V040, waits.Add);
        Assert.Equal("new exe", File.ReadAllText(exe));
        Assert.False(File.Exists(exe + ".new"));
        Assert.Empty(waits);
    }

    [Fact]
    public void A_failed_install_leaves_no_new_file_behind()
    {
        string own = dir.Write("Downloads/Wintainium.exe", "new exe");

        // something that can't be replaced where the exe goes
        Directory.CreateDirectory(Path.Combine(Install, "Wintainium.exe", "x"));
        Assert.ThrowsAny<Exception>(() => SelfInstaller.Install(own, Install, V040, waits.Add));
        Assert.False(File.Exists(Path.Combine(Install, "Wintainium.exe.new")));
        Assert.Null(SelfInstaller.ReadMarker(Install));
    }
}
