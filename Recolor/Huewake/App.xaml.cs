using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace Huewake;

public partial class App : Application
{
    Mutex? single;
    Engine? engine;
    EventWaitHandle? showSignal, quitSignal;
    public static bool StartedWithWindows;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Contains("--unlock-range")) { UnlockRange(); Shutdown(); return; }

        if (e.Args.Contains("--quit")) // closes a running Huewake properly, used before installing an update
        {
            if (EventWaitHandle.TryOpenExisting("Huewake-quit", out var q)) q.Set();
            Shutdown();
            return;
        }

        single = new Mutex(true, "Huewake-single-instance", out bool first);
        if (!first)
        {
            // Already running, maybe hidden next to the clock: ask that one to show itself.
            if (EventWaitHandle.TryOpenExisting("Huewake-show", out var s)) s.Set();
            Shutdown(1);
            return;
        }

        var data = Path.Combine(AppContext.BaseDirectory, "data");
        Directory.CreateDirectory(data);
        StartedWithWindows = e.Args.Contains("--background");
        engine = new Engine(data);
        AppDomain.CurrentDomain.UnhandledException += (_, _) => engine.Restore();
        DispatcherUnhandledException += (_, _) => engine.Restore();
        Exit += (_, _) => engine.Restore();

        if (e.Args.Length == 2 && e.Args[0] == "--selftest")
        {
            int bad = SelfTest.Run(engine, e.Args[1]);
            Shutdown(bad);
            return;
        }
        Huewake.MainWindow.IgnoreWindowsNight = e.Args.Contains("--ignore-windows-night");
        var w = new MainWindow(engine, data);
        MainWindow = w;
        if (e.Args.Length == 2 && e.Args[0] == "--shot") w.ShotTo = e.Args[1];
        SessionEnding += (_, _) => w.Quitting = true;
        showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "Huewake-show");
        ThreadPool.RegisterWaitForSingleObject(showSignal, (_, _) => Dispatcher.BeginInvoke(w.Reveal), null, -1, false);
        quitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "Huewake-quit");
        ThreadPool.RegisterWaitForSingleObject(quitSignal, (_, _) => Dispatcher.BeginInvoke(() => { w.Quitting = true; w.Close(); }), null, -1, true);
        w.Begin();
        if (!e.Args.Contains("--background")) w.Show();
    }

    static void UnlockRange()
    {
        try
        {
            Registry.SetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ICM", "GdiIcmGammaRange", 256, RegistryValueKind.DWord);
            Ask.Show(null, "Full range is unlocked", "Restart Windows to use it.", "OK");
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException)
        {
            Ask.Show(null, "Windows did not allow the change", null, "OK");
        }
    }

    public static void AskUnlock()
    {
        try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--unlock-range") { UseShellExecute = true, Verb = "runas" }); }
        catch (System.ComponentModel.Win32Exception) { /* the admin prompt was declined */ }
    }
}
