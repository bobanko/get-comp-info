using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace CompInfo.Wpf
{
    // The tray icon and all of the utility's work: polls the drives, starts a copy (CopyJob) for a new flash drive,
    // and changes the icon (a violet flash drive + a status badge). The menu is a WPF ContextMenu styled like the
    // program (TrayMenu.xaml); the tray icon itself stays on the WinForms NotifyIcon, since WPF has no tray icon.
    public sealed class TrayController : IDisposable
    {
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);

        readonly IniSettings settings;
        readonly Forms.NotifyIcon notify = new Forms.NotifyIcon();
        DispatcherTimer poll, blink;
        Window menuOwner;   // an invisible window: it takes focus so the WPF menu closes on a click outside
        ContextMenu trayMenu;
        MenuItem settingsItem, pauseItem, exitItem, updateItem;
        int activeCopies;
        DispatcherOperation pendingMenu;
        bool menuActive, reopenMenu;

        readonly Dictionary<string, string> seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, CopyJob> jobs = new Dictionary<string, CopyJob>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // blacklisted serials
        List<DriveRow> present = new List<DriveRow>();   // what is inserted right now

        ArchiveOptions opts;
        int processed;
        bool paused;
        bool blinkOn;
        bool scanning, initialized, disposed;
        DateTime lastOk = DateTime.MinValue, lastErr = DateTime.MinValue;
        string lastLabel = "";

        Drawing.Icon iconIdle, iconCopyOn, iconCopyOff, iconError, iconPaused, doneIcon;
        int doneCount = -1;

        SettingsWindow settingsWindow;

        // Letters and serials of USB disks (BusType=7); cached for a few seconds to avoid hitting WMI too often.
        Dictionary<string, UsbDisk> usbInfoCache;
        DateTime usbInfoAt = DateTime.MinValue;

        public TrayController(IniSettings settings) { this.settings = settings; }

        public void Start()
        {
            opts = ArchiveOptions.From(settings);
            LoadExcluded();
            EnsureBaseDir();

            iconIdle = TrayIcons.Make(TrayIcons.Badge.Wait, TrayIcons.Wait);

            notify.Icon = iconIdle;
            notify.Text = L.T("FlashStashBee — ожидание флешки");
            notify.MouseUp += (s, e) =>
            {
                if (e.Button == Forms.MouseButtons.Right) QueueMenu();
            };
            notify.MouseDoubleClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) ExitApp(); };
            notify.Visible = true;
            App.Updates.BlockReason = () => activeCopies > 0 ? L.T("Обновление можно установить после завершения копирования.") : null;
            InitializeMenu();
            App.Updates.Changed += UpdateMenuLabels;
            StartAutoUpdate();

            poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
            poll.Tick += delegate { Poll(); };
            poll.Start();

            blink = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            blink.Tick += delegate { if (!paused && jobs.Count > 0) { blinkOn = !blinkOn; UpdateIcon(); } };
            blink.Start();

            Poll();
        }

        // ---------- WPF menu ----------

        void InitializeMenu()
        {
            menuOwner = new Window
            {
                Width = 1, Height = 1, Left = -32000, Top = -32000,
                ShowInTaskbar = false, ShowActivated = false,
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                AllowsTransparency = true, Background = Brushes.Transparent
            };
            new WindowInteropHelper(menuOwner).EnsureHandle();

            trayMenu = new ContextMenu { Placement = PlacementMode.MousePoint };
            updateItem = Item(Glyph.Update, delegate
            {
                OpenSettings();
                settingsWindow.ShowUpdateAbout();
            });
            settingsItem = Item(Glyph.Settings, delegate { OpenSettings(); });
            pauseItem = Item(Glyph.Pause, delegate { TogglePause(); });
            exitItem = Item(Glyph.Power, delegate { ExitApp(); });
            trayMenu.Items.Add(updateItem);
            trayMenu.Items.Add(settingsItem);
            trayMenu.Items.Add(pauseItem);
            trayMenu.Items.Add(new Separator());
            trayMenu.Items.Add(exitItem);
            UpdateMenuLabels();
            trayMenu.ApplyTemplate();
            trayMenu.Closed += delegate
            {
                menuActive = false;
                if (disposed) return;
                if (reopenMenu) QueueMenu();
                else menuOwner.Hide();
                reopenMenu = false;
            };
        }

        void UpdateMenuLabels()
        {
            updateItem.Visibility = App.Updates.Available == null ? Visibility.Collapsed : Visibility.Visible;
            updateItem.Header = L.T("Новая версия");
            updateItem.IsEnabled = exitItem.IsEnabled = !App.Updates.Installing;
            settingsItem.Header = L.T("Настройки");
            pauseItem.Header = paused ? L.T("Возобновить") : L.T("Пауза");
            ((TextBlock)pauseItem.Icon).Text = paused ? Glyph.Play : Glyph.Pause;
            exitItem.Header = L.T("Выход");
        }

        void QueueMenu()
        {
            // Let WPF finish processing the mouse gesture or releasing the previous popup's capture.
            if (!disposed && pendingMenu == null)
                pendingMenu = Application.Current.Dispatcher.BeginInvoke(new Action(ShowMenu), DispatcherPriority.Background);
        }

        void ShowMenu()
        {
            pendingMenu = null;
            if (disposed) return;
            if (menuActive)
            {
                // IsOpen becomes false before WPF finishes closing the popup. Wait for Closed.
                reopenMenu = true;
                trayMenu.IsOpen = false;
                return;
            }

            // For the menu to close on a click outside, its owner window needs foreground focus.
            UpdateMenuLabels();
            menuOwner.Show();
            SetForegroundWindow(new WindowInteropHelper(menuOwner).Handle);
            menuActive = true;
            trayMenu.IsOpen = true;
        }

        static MenuItem Item(string glyph, RoutedEventHandler onClick)
        {
            var mi = new MenuItem { Icon = Glyph.Block(glyph, 15, "Muted") };
            mi.Click += onClick;
            return mi;
        }

        void TogglePause()
        {
            paused = !paused;
            UpdateIcon();
        }

        internal void OpenSettings()
        {
            if (disposed) return;
            if (settingsWindow != null)
            {
                if (settingsWindow.WindowState == WindowState.Minimized) settingsWindow.WindowState = WindowState.Normal;
                settingsWindow.Activate();
                return;
            }
            settingsWindow = new SettingsWindow(settings);
            settingsWindow.SettingsChanged += delegate { opts = ArchiveOptions.From(settings); LoadExcluded(); EnsureBaseDir(); };
            settingsWindow.ReopenRequested += delegate { Application.Current.Dispatcher.BeginInvoke(new Action(OpenSettings)); };
            // after the language-change reopen (queued earlier), so a reopened window still holds the update back
            settingsWindow.Closed += delegate
            {
                settingsWindow = null;
                Application.Current.Dispatcher.BeginInvoke(new Action(TryAutoUpdate), DispatcherPriority.Background);
            };
            settingsWindow.Show();
            settingsWindow.Activate();
            // the window shows whether there is a new version: look again unless a check was just made
            _ = App.Updates.CheckIfStale(TimeSpan.FromMinutes(10));
        }

        // ---------- automatic update ----------

        // On by default. A new version is installed quietly when nobody can notice the restart: the settings window is
        // closed, the menu is not open and nothing is being copied. The tray program then restarts as the new version.
        internal const string AutoUpdateKey = "autoUpdate";
        DispatcherTimer updateTimer;
        bool autoInstalling;
        string autoFailed;   // a version whose quiet install failed: not retried in a loop, «О программе» still offers it

        void StartAutoUpdate()
        {
            App.Updates.Changed += TryAutoUpdate;
            // weeks in the tray: look for a new version every few hours, not only at startup
            updateTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(30) };
            updateTimer.Tick += delegate
            {
                if (disposed) return;
                _ = App.Updates.CheckIfStale(TimeSpan.FromHours(6));
                TryAutoUpdate();   // also a version found while the window or the menu was open
            };
            updateTimer.Start();
        }

        async void TryAutoUpdate()
        {
            string version = App.Updates.Available;
            if (disposed || autoInstalling || version == null || version == autoFailed || settingsWindow != null || menuActive ||
                App.Updates.Checking || App.Updates.Installing || App.Updates.InstallBlocked != null ||
                settings.Get(AutoUpdateKey, "on") != "on") return;
            autoInstalling = true;
            try { if (!await App.Updates.InstallQuietly()) autoFailed = version; }
            finally { autoInstalling = false; }
        }

        void ExitApp()
        {
            if (App.Updates.Installing) return;
            Dispose();
            if (Application.Current != null) Application.Current.Shutdown();
        }

        // ---------- blacklist ----------

        // The blacklist is edited in the settings window; here it is only read (again after every change).
        void LoadExcluded()
        {
            excluded.Clear();
            foreach (string s in (settings.Get("excludeSerials", "") ?? "").Split(new[] { ',', ';', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                excluded.Add(s.Trim());
            CancelExcluded();
        }

        // By the whole serial or, in entries made by older versions, the cut one.
        bool IsExcluded(DriveRow d)
        {
            return d.Serial.Length > 0 && (excluded.Contains(d.Serial) || excluded.Contains(d.CutSerial));
        }

        // Stop a running copy of a blacklisted flash drive: one just added to the list, or one whose serial
        // became known only after its copy had started.
        void CancelExcluded()
        {
            foreach (DriveRow d in present)
                if (IsExcluded(d) && jobs.ContainsKey(d.Letter))
                {
                    jobs[d.Letter].Cancel();
                    jobs.Remove(d.Letter);
                }
        }

        // A volume is ready before Windows' storage WMI links it to its USB disk, so right after insertion the
        // serial may still be unknown. Without the serial the blacklist cannot be checked: wait for it a little
        // before copying. A drive that never gets one (a card reader that is not on USB) is copied after the wait.
        static readonly TimeSpan SerialWait = TimeSpan.FromSeconds(10);
        readonly Dictionary<string, DateTime> serialWaitSince = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        bool WaitingForSerial(DriveRow d)
        {
            if (d.Serial.Length > 0) return false;
            DateTime since;
            if (!serialWaitSince.TryGetValue(d.Letter, out since)) serialWaitSince[d.Letter] = since = DateTime.Now;
            return DateTime.Now - since < SerialWait;
        }

        // ---------- polling and copying ----------

        struct DriveRow
        {
            public string Letter, Root, Label, Serial, CutSerial, Signature;
            public long Used;
        }

        // known: the letters already taken in (copied, skipped or present at startup); only a new letter is worth
        // asking WMI again for, so a drive that never has a serial does not cost a WMI query on every poll.
        List<DriveRow> Scan(HashSet<string> known)
        {
            var list = new List<DriveRow>();
            Dictionary<string, UsbDisk> usb = null;
            bool refreshed = false;
            foreach (DriveInfo d in DriveInfo.GetDrives())
            {
                // Only removable volumes qualify. Check the type before touching the filesystem.
                if (d.DriveType != DriveType.Removable) continue;
                bool ready;
                try { ready = d.IsReady; } catch (Exception) { ready = false; }
                if (!ready) continue;

                string letter = d.Name.Substring(0, 1);
                if (usb == null) usb = UsbInfo(false);
                // A letter the cached map does not know (or knows without a serial) is a fresh insertion:
                // the cache was made before it, so ask WMI again instead of waiting out the cache interval.
                UsbDisk cached;
                if (!refreshed && !known.Contains(letter) && (!usb.TryGetValue(letter, out cached) || string.IsNullOrEmpty(cached.Serial)))
                {
                    usb = UsbInfo(true);
                    refreshed = true;
                }

                var row = new DriveRow();
                row.Letter = letter;
                row.Root = d.Name;
                string label = "";
                try { label = d.VolumeLabel ?? ""; } catch (Exception) { }
                row.Label = label;
                UsbDisk disk;
                usb.TryGetValue(letter, out disk);
                row.Serial = disk != null ? disk.Serial ?? "" : "";
                row.CutSerial = disk != null ? disk.InstanceSerial ?? "" : "";
                long total = 0, free = 0;
                try { total = d.TotalSize; free = d.TotalFreeSpace; } catch (Exception) { }
                row.Used = total - free;
                row.Signature = (row.Serial.Length > 0 ? "serial:" + row.Serial : "vol:" + label) + "|" + total;
                list.Add(row);
            }
            // Refresh serials on the next insertion, even if it happens within the cache interval.
            if (usb == null) usbInfoCache = null;
            return list;
        }

        // Letter -> USB disk (core, BusType=7). Its serial may be empty.
        Dictionary<string, UsbDisk> UsbInfo(bool fresh)
        {
            if (!fresh && usbInfoCache != null && (DateTime.Now - usbInfoAt).TotalSeconds < 4) return usbInfoCache;
            usbInfoCache = FlashDrives.UsbDisks();
            usbInfoAt = DateTime.Now;
            return usbInfoCache;
        }

        async void Poll()
        {
            if (scanning || disposed) return;
            scanning = true;
            try
            {
                var known = new HashSet<string>(seen.Keys, StringComparer.OrdinalIgnoreCase);
                List<DriveRow> drives = await Task.Run(() => Scan(known));
                if (disposed) return;
                present = drives;
                if (!initialized)
                {
                    // The first successful scan establishes the baseline, even if a timer tick already fired.
                    foreach (DriveRow d in present) seen[d.Letter] = d.Signature;
                    initialized = true;
                    return;
                }
                ProcessVolumes();
            }
            catch (Exception) { }
            finally { scanning = false; }
        }

        void FinishCopies()
        {
            foreach (string letter in new List<string>(jobs.Keys))
            {
                CopyJob job = jobs[letter];
                if (!job.Done) continue;
                if (job.Success) { processed++; lastOk = DateTime.Now; }
                else lastErr = DateTime.Now;
                lastLabel = job.Label;
                jobs.Remove(letter);
            }
        }

        void ProcessVolumes()
        {
            FinishCopies();
            CancelExcluded();
            if (App.Updates.Installing) return;
            // Current volumes; new (or swapped) ones are copied.
            var current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var stillWaiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (DriveRow d in present)
            {
                current[d.Letter] = d.Signature;
                if (paused) continue;
                if (IsExcluded(d)) continue;   // blacklist
                bool isNew = !seen.ContainsKey(d.Letter) || seen[d.Letter] != d.Signature;
                if (!isNew || jobs.ContainsKey(d.Letter)) continue;
                if (WaitingForSerial(d))
                {
                    // Not remembered as seen: the next poll looks at it again, with its serial by then.
                    current.Remove(d.Letter);
                    stillWaiting.Add(d.Letter);
                    continue;
                }

                if (opts.MaxBytes > 0 && d.Used > opts.MaxBytes)
                {
                    lastErr = DateTime.Now;
                    lastLabel = DisplayLabel(d) + " — " + L.T("слишком большой");
                }
                else StartCopy(d);
            }

            // Remember the inserted volumes; forget the removed ones.
            seen.Clear();
            foreach (KeyValuePair<string, string> kv in current) seen[kv.Key] = kv.Value;
            foreach (string letter in new List<string>(serialWaitSince.Keys))
                if (!stillWaiting.Contains(letter)) serialWaitSince.Remove(letter);

            UpdateIcon();
        }

        void StartCopy(DriveRow d)
        {
            string dest = Path.Combine(opts.BaseDir, FlashDrives.Renamed(opts.BaseDir, FolderName(d, d.CutSerial), FolderName(d, UsbDisk.ShortSerial(d.Serial))));
            var job = new CopyJob(d.Root, dest, DisplayLabel(d), d.Serial, opts);
            // React the moment the copy ends (not on the next poll tick), so the icon stops blinking at once.
            job.Finished += delegate
            {
                Application app = Application.Current;
                if (app != null) app.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (disposed) return;
                    activeCopies--;
                    App.Updates.NotifyChanged();
                    FinishCopies();
                    UpdateIcon();
                }));
            };
            jobs[d.Letter] = job;
            try { job.Start(); }
            catch { jobs.Remove(d.Letter); throw; }
            activeCopies++;
            App.Updates.NotifyChanged();
        }

        static string DisplayLabel(DriveRow d)
        {
            return string.IsNullOrWhiteSpace(d.Label) ? d.Letter + ":" : d.Label;
        }

        // This flash drive's folder: the same one across insertions (keyed by serial), so backups are not duplicated.
        // Without a serial — by the volume label and size.
        static string FolderName(DriveRow d, string serial)
        {
            string label = string.IsNullOrWhiteSpace(d.Label) ? "USB-" + d.Letter : d.Label;
            string tag = serial.Length > 0 ? serial : "vol";
            return Sanitize(label) + " [" + Sanitize(tag) + "]";
        }

        static string Sanitize(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s.Trim().Trim('.');
        }

        // ---------- icon ----------

        void UpdateIcon()
        {
            string text;
            if (paused)
            {
                notify.Icon = iconPaused ?? (iconPaused = TrayIcons.Make(TrayIcons.Badge.Pause, TrayIcons.Pause));
                text = L.T("FlashStashBee: пауза");
            }
            else if (jobs.Count > 0)
            {
                notify.Icon = blinkOn
                    ? iconCopyOn ?? (iconCopyOn = TrayIcons.Make(TrayIcons.Badge.Down, TrayIcons.DownOn))
                    : iconCopyOff ?? (iconCopyOff = TrayIcons.Make(TrayIcons.Badge.Down, TrayIcons.DownOff));
                CopyJob j = FirstJob();
                string one = j != null ? j.Label : "";
                int pct = j != null ? j.Percent : 0;
                if (j != null && j.Packing)
                    text = L.F("Упаковываю в ZIP: {0} — {1}%", one, pct);
                else
                    text = jobs.Count > 1 ? L.F("Копирую: {0} — {1}% (+{2})", one, pct, jobs.Count - 1)
                                          : L.F("Копирую: {0} — {1}%", one, pct);
            }
            else
            {
                DateTime now = DateTime.Now;
                if ((now - lastErr).TotalSeconds < 6)
                {
                    notify.Icon = iconError ?? (iconError = TrayIcons.Make(TrayIcons.Badge.Error, TrayIcons.Error));
                    text = L.F("Ошибка: {0}", lastLabel);
                }
                else if ((now - lastOk).TotalSeconds < 4) { notify.Icon = DoneIcon(); text = L.F("Готово: {0}", lastLabel); }
                else { notify.Icon = iconIdle; text = L.T("FlashStashBee — ожидание флешки"); }
            }
            notify.Text = Clip(text);
        }

        Drawing.Icon DoneIcon()
        {
            if (doneCount != processed)
            {
                if (doneIcon != null) doneIcon.Dispose();
                doneIcon = TrayIcons.Make(TrayIcons.Badge.Count, TrayIcons.Done, processed > 9 ? "9+" : processed.ToString());
                doneCount = processed;
            }
            return doneIcon;
        }

        CopyJob FirstJob()
        {
            foreach (CopyJob j in jobs.Values) return j;
            return null;
        }

        // The NotifyIcon tooltip has a limited length — trim it with a margin.
        static string Clip(string s)
        {
            return s != null && s.Length > 62 ? s.Substring(0, 61) + "…" : s;
        }

        void EnsureBaseDir()
        {
            try { Directory.CreateDirectory(opts.BaseDir); } catch (Exception) { }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            App.Updates.Changed -= UpdateMenuLabels;
            App.Updates.Changed -= TryAutoUpdate;
            if (updateTimer != null) updateTimer.Stop();
            App.Updates.BlockReason = null;
            if (pendingMenu != null) pendingMenu.Abort();
            if (trayMenu != null) trayMenu.IsOpen = false;
            if (poll != null) poll.Stop();
            if (blink != null) blink.Stop();
            foreach (CopyJob j in jobs.Values) j.Cancel();
            if (notify != null) { notify.Visible = false; notify.Dispose(); }
            if (menuOwner != null) { try { menuOwner.Close(); } catch (Exception) { } }
            foreach (Drawing.Icon ic in new[] { iconIdle, iconCopyOn, iconCopyOff, iconError, iconPaused, doneIcon })
                if (ic != null) ic.Dispose();
        }
    }
}
