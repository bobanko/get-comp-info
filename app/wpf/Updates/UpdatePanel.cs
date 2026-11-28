using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace CompInfo.Wpf
{
    // Shared by standalone apps; language changes preserve an in-flight check.
    internal abstract class UpdateState
    {
        readonly IniSettings settings;
        Task pending;
        bool started;
        protected UpdateState(IniSettings settings) { this.settings = settings; }
        protected abstract Task<string> FindNewVersion();
        protected virtual void Cleanup() { }
        public abstract void Install(Window owner);
        public virtual string InstallBlocked { get { return null; } }
        public bool Checking { get; private set; }
        public bool Checked { get; private set; }
        public bool Failed { get; private set; }
        public bool Installing { get; protected set; }
        public string Available { get; private set; }
        public Exception Error { get; private set; }
        // the last successful check (UTC), also one remembered from an earlier run
        public DateTime LastChecked { get; private set; }
        public event Action Changed;
        public void NotifyChanged() { Changed?.Invoke(); }

        public void Start()
        {
            if (started) return;
            started = true;
            Cleanup();
            string[] stamp = settings.Get("updateChecked", "").Split('|');
            long ticks;
            if (stamp.Length == 2 && stamp[0] == AppVersion.Text && long.TryParse(stamp[1], out ticks) &&
                ticks <= DateTime.UtcNow.Ticks && ticks >= DateTime.UtcNow.AddHours(-6).Ticks)
            {
                Checked = true;
                LastChecked = new DateTime(ticks, DateTimeKind.Utc);
                Changed?.Invoke();
                return;
            }
            _ = Check();
        }

        // A check unless a successful one is fresher than maxAge (opening a window should not hit GitHub every time).
        public Task CheckIfStale(TimeSpan maxAge)
        {
            if (Checking || Installing || (Checked && !Failed && DateTime.UtcNow - LastChecked < maxAge)) return pending ?? Task.CompletedTask;
            return Check();
        }

        public Task Check()
        {
            if (Installing) return Task.CompletedTask;
            if (pending == null || pending.IsCompleted) pending = Refresh();
            return pending;
        }

        async Task Refresh()
        {
            Checking = true;
            Changed?.Invoke();
            try
            {
                Available = await FindNewVersion();
                Checked = true;
                LastChecked = DateTime.UtcNow;
                Failed = false;
                Error = null;
                settings.Set("updateChecked", Available == null
                    ? AppVersion.Text + "|" + DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture) : "");
            }
            catch (Exception e)
            {
                Error = e;
                Available = null;
                Failed = true;
                settings.Set("updateChecked", "");
            }
            finally { Checking = false; Changed?.Invoke(); }
        }

    }

    // The tail of the version line in «О программе»: «Версия … · ✓ У вас последняя версия ⟳».
    // After a check the button gets a shorter label, so the line stays short.
    internal sealed class UpdatePanel : WrapPanel
    {
        public UpdatePanel(UpdateState updates)
        {
            Margin = new Thickness(4, 0, 0, 0);
            var mark = Glyph.Block(Glyph.Check, 13, "Muted");
            mark.Margin = new Thickness(6, 1, 6, 0);   // the icon font sits 1 px high next to Segoe UI
            var status = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            status.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            var install = new Button();
            var check = new Button();
            // even vertical padding (the Link style has 5/6): the label sits on the same line as the texts beside it
            foreach (var b in new[] { install, check })
            {
                b.SetResourceReference(StyleProperty, "Link");
                b.VerticalAlignment = VerticalAlignment.Center;
                b.Padding = new Thickness(9, 5, 9, 5);
            }
            Children.Add(mark);
            Children.Add(status);
            Children.Add(install);
            Children.Add(check);
            check.Click += async delegate { await updates.Check(); };
            install.Click += delegate { updates.Install(Window.GetWindow(this)); };
            void Render()
            {
                string version = updates.Available;
                bool latest = updates.Checked && !updates.Failed && version == null;
                status.Text = updates.Installing ? L.T("Установка обновления…") :
                    updates.Checking ? L.T("Проверка обновлений…") :
                    updates.Failed ? L.T("Не удалось проверить обновления.") :
                    version != null ? updates.InstallBlocked ?? "" :
                    latest ? L.T("У вас последняя версия.") : "";
                status.Margin = new Thickness(latest ? 0 : 6, 0, 0, 0);
                status.Visibility = status.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                mark.Visibility = latest && !updates.Checking ? Visibility.Visible : Visibility.Collapsed;
                install.Visibility = version == null || updates.Checking || updates.Installing ? Visibility.Collapsed : Visibility.Visible;
                if (version != null) Glyph.Label(install, Glyph.Update, L.F("Обновить до {0}", version));
                install.IsEnabled = updates.InstallBlocked == null;

                // after a successful check a shorter label keeps the line from wrapping
                Glyph.Label(check, Glyph.Refresh, updates.Failed ? L.T("Повторить") :
                    updates.Checked ? L.T("Проверить снова") : L.T("Проверить обновления"));
                // Hidden, not collapsed: the line keeps the button's height, so the text below does not jump during a check.
                check.Visibility = updates.Checking || updates.Installing ? Visibility.Hidden : Visibility.Visible;
            }
            Loaded += delegate { updates.Changed += Render; Render(); };
            Unloaded += delegate { updates.Changed -= Render; };
        }
    }

    // «Доступна версия X» in green next to the header buttons; shown only while a newer version is known.
    internal static class NewVersionButton
    {
        public static Button Create(UpdateState updates, Func<string> tip = null)
        {
            var button = new Button { Visibility = Visibility.Collapsed };
            button.SetResourceReference(FrameworkElement.StyleProperty, "Link");
            button.SetResourceReference(Control.ForegroundProperty, "Good");
            button.Padding = new Thickness(9, 5, 9, 5);
            void Render()
            {
                string version = updates.Available;
                button.Visibility = version == null ? Visibility.Collapsed : Visibility.Visible;
                if (version == null) return;
                Glyph.Label(button, Glyph.Update, L.F("Доступна версия {0}", version));
                button.ToolTip = tip?.Invoke();
            }
            button.Loaded += delegate { updates.Changed += Render; Render(); };
            button.Unloaded += delegate { updates.Changed -= Render; };
            Render();
            return button;
        }
    }
}
