using System.Diagnostics;
using Wintainium.Core.SelfInstall;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.SelfInstall;

/// <summary>
/// Reproduces the first-run install failure on real Windows: another process (standing in for
/// Microsoft Defender scanning the new exe) holds Wintainium.exe.new open without delete or write
/// sharing for a few seconds, while the real install runs with its real waits.
/// </summary>
public sealed class InstallLockReproTests
{
    private static readonly Version V040 = new(0, 4, 0, 0);

    [WindowsFact]
    public void Install_succeeds_while_another_process_holds_the_new_file()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var dir = new TempDir();
        string own = dir.Write("Downloads/Wintainium.exe", "new exe");
        string install = dir.File("Programs/Wintainium");
        string temp = dir.Write("Programs/Wintainium/Wintainium.exe.new", "being scanned");

        // a separate process opens the file for reading, sharing only reads, like a scanner does
        string script =
            "$f = [IO.File]::Open('" + temp.Replace("'", "''") + "', 'Open', 'Read', 'Read'); " +
            "[Console]::Out.WriteLine('ready'); [Console]::Out.Flush(); " +
            "Start-Sleep -Milliseconds 3000; $f.Close()";
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        };
        foreach (string a in new[] { "-NoProfile", "-NonInteractive", "-Command", script })
        {
            psi.ArgumentList.Add(a);
        }

        using Process holder = Process.Start(psi)!;
        try
        {
            Assert.Equal("ready", holder.StandardOutput.ReadLine());
            var clock = Stopwatch.StartNew();

            // the same call the downloaded exe makes on first run, with real waits
            string exe = SelfInstaller.Install(own, install, V040);

            Assert.Equal("new exe", File.ReadAllText(exe));
            Assert.False(File.Exists(temp));
            Assert.True(clock.Elapsed > TimeSpan.FromSeconds(1), "the install should have waited for the holder");
        }
        finally
        {
            if (!holder.WaitForExit(10_000))
            {
                holder.Kill();
            }
        }
    }
}
