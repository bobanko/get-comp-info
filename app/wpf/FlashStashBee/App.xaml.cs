using System;
using System.Threading;
using System.Windows;

namespace CompInfo.Wpf
{
    // FlashStashBee: a background tray utility (FLASHSTASHBEE.md). There is no window by default — only the tray icon;
    // the settings window opens from its menu.
    public partial class App : Application
    {
        // Only harmless settings next to the program: theme, language, the window position and the copy options.
        public static readonly IniSettings Settings = new IniSettings("flashstashbee.ini", "FlashStashBee settings",
            "theme", "language", "window", "baseDir", "maxSizeOn", "maxSizeGb", "maxFileOn", "maxFileMb", "stubs",
            "extensions", "extensionsExclude", "zip", "excludeSerials", "updateChecked");
        internal const string RestartArgument = "--after-update";
        internal static readonly GitHubUpdateState Updates = new GitHubUpdateState(Settings, "FlashStashBee", "flashstashbee-v", RestartArgument);

        Mutex single;
        bool ownsMutex;
        TrayController tray;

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

            // One instance in the tray per user.
            single = new Mutex(false, "CHAGEAR.flashstashbee.single");
            try { ownsMutex = single.WaitOne(Array.IndexOf(e.Args, RestartArgument) >= 0 ? 15000 : 0); }
            catch (AbandonedMutexException) { ownsMutex = true; }
            if (!ownsMutex) { Shutdown(); return; }

            // No main window: the program lives in the tray and exits only through the "Exit" menu item.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            TitleIcon.Install();
            WpfTheme.Start(StandaloneStart.Option(e.Args, "--theme", 1) ?? Settings.Get("theme", "system"));
            L.Choice = StandaloneStart.Option(e.Args, "--language", 1) ?? Settings.Get("language", "system");
            L.ApplyChoice();

            tray = new TrayController(Settings);
            tray.Start();
            Dispatcher.BeginInvoke(new Action(Updates.Start), System.Windows.Threading.DispatcherPriority.Background);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (tray != null) tray.Dispose();
            if (ownsMutex) single.ReleaseMutex();
            if (single != null) single.Dispose();
            base.OnExit(e);
        }
    }
}
