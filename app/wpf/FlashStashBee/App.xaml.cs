using System;
using System.Threading;
using System.Windows;

namespace CompInfo.Wpf
{
    // FlashStashBee: a background tray utility (FLASHSTASHBEE.md). A start by hand opens the settings window; at Windows
    // logon and after a quiet update there is only the tray icon, and the settings open from its menu.
    public partial class App : Application
    {
        // Only harmless settings next to the program: theme, language, the window position and the copy options.
        public static readonly IniSettings Settings = new IniSettings("flashstashbee.ini", "FlashStashBee settings",
            "theme", "language", "window", "baseDir", "maxSizeOn", "maxSizeGb", "maxFileOn", "maxFileMb", "stubs",
            "extensions", "extensionsExclude", "zip", "excludeSerials", "updateChecked", "autoUpdate");
        internal const string RestartArgument = "--after-update", ShowArgument = "--show";
        internal static readonly GitHubUpdateState Updates = new GitHubUpdateState(Settings, "FlashStashBee", "flashstashbee-v",
            RestartArgument, RestartArgument + " " + ShowArgument);

        Mutex single;
        bool ownsMutex;
        EventWaitHandle showRequest;
        TrayController tray;
        const string ShowEventName = "CHAGEAR.flashstashbee.show";

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            CrashReport.Install(this, "FlashStashBee", "flashstashbee@chagear.top");
            Dialog.AppTitle = "FlashStashBee";

            // Check the settings-window layout without the tray: FlashStashBee.exe --screenshot file.png [ms] [--about]
            if (Array.IndexOf(e.Args, "--screenshot") >= 0)
            {
                TitleIcon.Install();
                StandaloneStart.Run(this, e.Args, "FlashStashBee", Settings, delegate { return new SettingsWindow(Settings); });
                return;
            }

            // Started by hand: the settings window right away. Not at Windows logon (Autostart passes --autostart)
            // and not after a quiet update; after an update the user ran from «О программе» --show brings it back.
            bool quiet = Array.IndexOf(e.Args, Autostart.Argument) >= 0 || Array.IndexOf(e.Args, RestartArgument) >= 0;
            bool show = !quiet || Array.IndexOf(e.Args, ShowArgument) >= 0;

            // One instance in the tray per user.
            single = new Mutex(false, "CHAGEAR.flashstashbee.single");
            try { ownsMutex = single.WaitOne(Array.IndexOf(e.Args, RestartArgument) >= 0 ? 15000 : 0); }
            catch (AbandonedMutexException) { ownsMutex = true; }
            if (!ownsMutex)
            {
                // Already in the tray: a start by hand opens the settings of that copy instead.
                if (show)
                    try { using (var running = EventWaitHandle.OpenExisting(ShowEventName)) running.Set(); }
                    catch (Exception) { }
                Shutdown();
                return;
            }

            // No main window: the program lives in the tray and exits only through the "Exit" menu item.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            TitleIcon.Install();
            WpfTheme.Start(StandaloneStart.Option(e.Args, "--theme", 1) ?? Settings.Get("theme", "system"));
            L.Choice = StandaloneStart.Option(e.Args, "--language", 1) ?? Settings.Get("language", "system");
            L.ApplyChoice();

            tray = new TrayController(Settings);
            tray.Start();
            Autostart.Refresh();
            if (show) tray.OpenSettings();
            showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            ThreadPool.RegisterWaitForSingleObject(showRequest, delegate
            {
                Dispatcher.BeginInvoke(new Action(delegate { if (tray != null) tray.OpenSettings(); }));
            }, null, Timeout.Infinite, false);
            Dispatcher.BeginInvoke(new Action(Updates.Start), System.Windows.Threading.DispatcherPriority.Background);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (tray != null) tray.Dispose();
            tray = null;
            if (ownsMutex) single.ReleaseMutex();
            if (single != null) single.Dispose();
            base.OnExit(e);
        }
    }
}
