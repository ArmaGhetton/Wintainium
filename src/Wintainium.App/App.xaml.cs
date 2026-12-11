using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Wintainium.App.Localization;
using Wintainium.Core;
using Wintainium.Core.Logging;
using Wintainium.Core.Session;
using Wintainium.Core.Status;
using Wintainium.Core.Token;

namespace Wintainium.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        SelfSetup.WindowsIntegration.SetProcessAppId();

        // Russian UI from Localization/ru.json; every window and control is translated as it loads.
        Localizer.Load();
        EventManager.RegisterClassHandler(
            typeof(FrameworkElement),
            FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) => Localizer.HandleLoaded(sender)),
            true);

        DispatcherUnhandledException += (_, ex) =>
        {
            // an error nothing else caught goes to the log pane instead of closing Wintainium
            if (MainWindow is MainWindow w)
            {
                w.WindowLog.Write($"Error: {ex.Exception.Message}", LogColor.Red);
                ex.Handled = true;
            }
        };
        CommandLine cl = CommandLine.Parse(e.Args);
        if (cl.Error is not null)
        {
            if (!ConsoleOut.Attach())
            {
                MessageBox.Show($"{Localizer.T(cl.Error)}\n\n{Localizer.T(CommandLine.Usage)}", AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            else
            {
                Console.Error.WriteLine(Localizer.T(cl.Error));
                Console.Error.WriteLine(Localizer.T(CommandLine.Usage));
            }

            Shutdown(2);
            return;
        }

        string data = cl.Data is null ? AppContext.BaseDirectory : Path.GetFullPath(Environment.ExpandEnvironmentVariables(cl.Data));

        // "language": "en" in wintainium-settings.json keeps the author's English UI
        Localizer.Configure(Path.Combine(data, "wintainium-settings.json"));

        if (cl.List)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = RunListAsync(data);
            return;
        }

        if (cl.Uninstall)
        {
            Shutdown(SelfSetup.SelfStart.Uninstall());
            return;
        }

        // I-01 / I-02 / I-07: downloaded on its own, Wintainium installs itself and starts that copy
        if (cl.Data is null && SelfSetup.SelfStart.Run(e.Args, cl.InstallOnly) is int code)
        {
            Shutdown(code);
            return;
        }

        var main = new MainWindow(data, setupFirst: cl.Setup);
        MainWindow = main;
        main.Show();
    }

    /// <summary>L-02: the table to the console Wintainium was started from, then exit.</summary>
    private async Task RunListAsync(string data)
    {
        ConsoleOut.Attach();
        var console = new ConsoleLog();
        var log = new LocalizingLog(console, console.EndProgress);
        int code = 0;
        try
        {
            log.Write("");
            log.Write($"{AppInfo.Name} {AppInfo.Version}", LogColor.Cyan);
            using AppSession s = AppSession.Open(data, log, SecretProtector.ForCurrentUser(), self: new StatusEngine.SelfInfo(AppContext.BaseDirectory, AppInfo.Version));
            IReadOnlyList<AppRow> rows = await Task.Run(() => s.RefreshAsync(false, new Ui.DirectProgress(log.Progress)));
            log.EndProgress();
            foreach ((string text, LogColor color) in RowViews.Table(rows))
            {
                log.Write(text, color);
            }

            s.WriteLookupNotes();
        }
#pragma warning disable CA1031 // any error is printed and gives exit code 1
        catch (Exception ex)
#pragma warning restore CA1031
        {
            log.EndProgress();
            log.Write($"Error: {ex.Message}", LogColor.Red);
            code = 1;
        }

        Console.Out.Flush();
        Shutdown(code);
    }
}

/// <summary>The console for --list: coloured lines, and progress on one line that is overwritten.</summary>
internal sealed class ConsoleLog : ILog
{
    private int progressWidth;

    public void Write(string text, LogColor color = LogColor.Default)
    {
        EndProgress();
        ConsoleColor before = Console.ForegroundColor;
        if (color != LogColor.Default && !Console.IsOutputRedirected)
        {
            Console.ForegroundColor = color switch
            {
                LogColor.Yellow => ConsoleColor.Yellow,
                LogColor.Red => ConsoleColor.Red,
                LogColor.Green => ConsoleColor.Green,
                LogColor.Cyan => ConsoleColor.Cyan,
                LogColor.DarkCyan => ConsoleColor.DarkCyan,
                LogColor.DarkGray => ConsoleColor.DarkGray,
                LogColor.Gray => ConsoleColor.Gray,
                _ => ConsoleColor.White,
            };
        }

        Console.WriteLine(text);
        if (!Console.IsOutputRedirected)
        {
            Console.ForegroundColor = before;
        }
    }

    public void Progress(string text)
    {
        if (Console.IsOutputRedirected)
        {
            return;
        }

        text = (text ?? "").Trim();
        Console.Write("\r" + text.PadRight(progressWidth));
        progressWidth = Math.Max(progressWidth, text.Length);
    }

    public void EndProgress()
    {
        if (progressWidth > 0)
        {
            Console.Write("\r" + new string(' ', progressWidth) + "\r");
            progressWidth = 0;
        }
    }
}

/// <summary>A window app has no console of its own; --list writes to the one it was started from.</summary>
internal static partial class ConsoleOut
{
    private const int AttachParentProcess = -1;

    /// <summary>
    /// Attaches to the starting console first: in a window app, Console.IsOutputRedirected can't be
    /// trusted before that. Output redirected to a file or pipe works without a console.
    /// </summary>
    public static bool Attach()
    {
        bool attached = AttachConsole(AttachParentProcess) || Console.IsOutputRedirected;
        if (attached)
        {
            // Russian text in --list needs UTF-8; the console usually defaults to the OEM code page
            try
            {
                Console.OutputEncoding = System.Text.Encoding.UTF8;
            }
            catch (IOException)
            {
                // no console handle to set it on (output goes to a file)
            }
        }

        return attached;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(int processId);
}
