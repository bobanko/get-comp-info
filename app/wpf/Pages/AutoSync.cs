using System;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Interop;
using System.Windows.Threading;

namespace CompInfo.Wpf
{
    // The synchronization the program starts by itself («Автоматически» of «Синхронизация», autoSync of comp-info.ini):
    // after the start, after a change of a record, when the network appears, when a section needs the colleagues' data and
    // every 15 minutes (AutoSyncSchedule). It is silent: without the key, the internet or an answer of the user it waits.
    // The synchronizations started by the user go through Enter/Leave: only one runs at a time.
    public static class AutoSync
    {
        static readonly AutoSyncSchedule schedule = new AutoSyncSchedule();
        static readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
        static DispatcherTimer timer;
        static bool enabled = true, notify;
        static string rejectedKey, newVersion;

        // Without the automatic synchronization (it asks for the version itself) new versions are looked up apart.
        const int VersionPeriod = 60 * 60, VersionRetry = 5 * 60;
        static readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        static double versionDue = AutoSyncSchedule.AfterStart;

        // An operation that changes the network, the domain or the program itself runs: no synchronization now.
        public static bool Held;

        // The main window tells its sections (SyncAware) that a synchronization ended.
        public static Action Ended;

        // The last result, for «Синхронизация»; Message is null before the first attempt.
        public static string Message { get; private set; }
        public static Severity Level { get; private set; }
        // A version of the program newer than this one, or null; the main window offers it (ToolboxWindow.ShowOffer).
        public static string NewVersion { get { return newVersion == InstalledVersion ? null : newVersion; } }
        // Installed by «Обновление» already, the program has only to be restarted.
        public static string InstalledVersion;
        // The user has to do something: conflicts, errors in files, the key.
        public static bool Attention { get; private set; }
        // cloud-key.txt holds an unprotected key of an older version and there is internet to replace it: the main window asks.
        public static bool KeyOutdated { get; private set; }
        // The last synchronization changed records or their cloud status (false after an attempt that did nothing).
        public static bool DataChanged { get; private set; }

        public static bool Enabled
        {
            get { return enabled; }
            set
            {
                enabled = value;
                Settings.Set("autoSync", value ? "on" : "off");
                if (value) schedule.Request(DateTime.UtcNow, 0);
            }
        }

        // Once, when the program starts (not for screenshots: they must not write to the database).
        public static void Start()
        {
            enabled = Settings.Get("autoSync", "on") != "off";
            schedule.Request(DateTime.UtcNow, AutoSyncSchedule.AfterStart);
            Records.Changed += delegate { schedule.Request(DateTime.UtcNow, AutoSyncSchedule.AfterChange); };
            NetworkChange.NetworkAddressChanged += delegate { schedule.NetworkChanged(DateTime.UtcNow); };
            // After sleep the due time is long past: the first tick synchronizes.
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += delegate { Tick(); };
            timer.Start();
        }

        // «Домен», «Настройка сети», «База устройств» are opened: old data are updated.
        public static void DataNeeded() { schedule.DataNeeded(DateTime.UtcNow); }

        // A new key was entered: no reason to wait for the next time.
        public static void KeyChanged()
        {
            KeyOutdated = false;
            rejectedKey = null;
            versionDue = 0;
            schedule.Request(DateTime.UtcNow, 1);
        }

        public static Task Enter() { return gate.WaitAsync(); }
        public static void Leave() { gate.Release(); }

        // A synchronization started by the user ended with these counts.
        public static void Done(SyncCounts c)
        {
            schedule.Started();
            schedule.Finished(DateTime.UtcNow, true);
            rejectedKey = null;
            Show(c);
            notify = true;
        }

        static async void Tick()
        {
            // a dialog is open: nothing changes under it
            if (ComponentDispatcher.IsThreadModal) return;
            if (notify) { notify = false; if (Ended != null) Ended(); }
            if (Held) return;
            if (!enabled) { LookForVersion(); return; }
            if (!schedule.Due(DateTime.UtcNow) || !gate.Wait(0)) return;
            bool success = false;
            try
            {
                schedule.Started();
                DataChanged = false;
                success = await Task.Run(() => Run());
            }
            catch (Exception e) { Set(Severity.Warning, L.T("не удалось: ") + e.Message, false); }
            finally
            {
                schedule.Finished(DateTime.UtcNow, success);
                gate.Release();
                notify = true;
            }
        }

        // Quiet: a failure is not shown, «Обновление» tells the reason when the user checks there.
        static async void LookForVersion()
        {
            if (clock.Elapsed.TotalSeconds < versionDue || !gate.Wait(0)) return;
            versionDue = double.MaxValue;
            DataChanged = false;
            bool asked = false;
            try
            {
                asked = await Task.Run(() =>
                {
                    string root = AppPaths.Root, foreign, key = KeyFile.Read(root, out foreign);
                    KeyOutdated = KeyFile.OldKey(root) != null && Internet.Available();
                    if (key == null || key == rejectedKey || !Internet.Available()) return false;
                    newVersion = new CloudClient(CloudConfig.ReadApiUrl(root), key).NewVersion();
                    return true;
                });
            }
            catch (Exception) { asked = true; }   // no need to hurry: the cloud refused or is not available
            finally
            {
                versionDue = clock.Elapsed.TotalSeconds + (asked ? VersionPeriod : VersionRetry);
                gate.Release();
                if (NewVersion != null || KeyOutdated) notify = true;
            }
        }

        // On a worker thread. false: try again soon.
        static bool Run()
        {
            string root = AppPaths.Root, error;
            string key = KeyFile.Read(root, out error);
            if (error != null)
            {
                KeyOutdated = KeyFile.OldKey(root) != null && Internet.Available();
                Set(Severity.Warning, error, true);
                return false;
            }
            if (key == null)
            {
                Set(Severity.Info, L.T("нужен ключ: нажмите «Синхронизировать» и сохраните его в этой копии программы."), false);
                return false;
            }
            // a revoked key is not sent again and again
            if (key == rejectedKey) return false;
            if (!Internet.Available())
            {
                Set(Severity.Info, L.T("нет интернета (8.8.8.8 и 1.1.1.1 не отвечают на ping). Данные отправятся, когда он появится."), false);
                return false;
            }
            var client = new CloudClient(CloudConfig.ReadApiUrl(root), key);
            client.User = client.Me(out error);
            if (client.User == null)
            {
                rejectedKey = key;
                Set(Severity.Warning, L.T("Ключ из cloud-key.txt не подошёл: ") + error, true);
                return false;
            }
            Show(new CloudSync(root, client, new SilentQuestions()).Run());
            return true;
        }

        static void Show(SyncCounts c)
        {
            newVersion = c.NewVersion;
            DataChanged = c.PushedNew + c.PushedUpdated + c.PushedSame + c.ReceivedNew + c.ReceivedUpdated + c.Deleted + c.Merged + c.Bound > 0 || c.People == "updated";
            string text = DateTime.Now.ToString("HH:mm") + L.T(" — отправлено ") + (c.PushedNew + c.PushedUpdated) +
                L.T(", получено ") + (c.ReceivedNew + c.ReceivedUpdated) + (c.Deleted > 0 ? L.T(", удалено ") + c.Deleted : "") + ".";
            if (c.Deferred > 0) text += " " + L.T("Ждут вашего решения: ") + c.Deferred + L.T(". Нажмите «Синхронизировать».");
            if (c.Errors.Count > 0) text += "\r\n" + L.T("Ошибки:\r\n") + string.Join("\r\n", c.Errors);
            bool attention = c.Deferred > 0 || c.Errors.Count > 0;
            Set(attention ? Severity.Warning : Severity.Success, text, attention);
        }

        static void Set(Severity level, string message, bool attention)
        {
            Level = level;
            Message = message;
            Attention = attention;
        }
    }
}
