using System.IO;
using System.Windows;

namespace Chainwake;

public partial class App : Application
{
    Mutex? single;
    EventWaitHandle? showSignal, quitSignal;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Length == 2 && e.Args[0] == "--selftest") { ShutdownMode = ShutdownMode.OnExplicitShutdown; Shutdown(await SelfTest.Run(e.Args[1])); return; }
        if (e.Args.Length == 2 && e.Args[0] == "--selftest-window") { ShutdownMode = ShutdownMode.OnExplicitShutdown; Shutdown(await SelfTest.Window(e.Args[1])); return; }

        if (e.Args.Length == 2 && e.Args[0] is "--selftest-bat" or "--selftest-steps") { ShutdownMode = ShutdownMode.OnExplicitShutdown; Shutdown(await SelfTestBat.Run(e.Args[1], e.Args[0] == "--selftest-steps")); return; }
        if (e.Args.Length == 3 && e.Args[0] == "--shot-bat") { ShutdownMode = ShutdownMode.OnExplicitShutdown; await SelfTestBat.Picture(e.Args[1], e.Args[2]); Shutdown(); return; }

        // --shot <picture> <settings folder>: takes a picture of the window with other settings, never the real ones
        bool shot = e.Args.Length == 3 && e.Args[0] == "--shot";
        if (e.Args.Contains("--quit")) // closes a running Chainwake properly, used before installing an update
        {
            if (EventWaitHandle.TryOpenExisting("Chainwake-quit", out var q)) q.Set();
            Shutdown();
            return;
        }
        if (!shot)
        {
            single = new Mutex(true, "Chainwake-single-instance", out bool first);
            if (!first)
            {
                if (EventWaitHandle.TryOpenExisting("Chainwake-show", out var s)) s.Set();
                Shutdown(1);
                return;
            }
        }
        var data = shot ? e.Args[2] : Path.Combine(AppContext.BaseDirectory, "data");
        Directory.CreateDirectory(data);
        var w = new MainWindow(data) { ShotTo = shot ? e.Args[1] : null };
        MainWindow = w;
        SessionEnding += (_, _) => w.Quit();
        if (!shot)
        {
            showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "Chainwake-show");
            ThreadPool.RegisterWaitForSingleObject(showSignal, (_, _) => Dispatcher.BeginInvoke(w.Reveal), null, -1, false);
            quitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "Chainwake-quit");
            ThreadPool.RegisterWaitForSingleObject(quitSignal, (_, _) => Dispatcher.BeginInvoke(() => { w.Quit(); w.Close(); }), null, -1, true);
        }
        w.Show();
    }
}
