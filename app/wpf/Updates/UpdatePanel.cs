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
                Changed?.Invoke();
                return;
            }
            _ = Check();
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

    internal sealed class UpdatePanel : StackPanel
    {
        public UpdatePanel(UpdateState updates)
        {
            Margin = new Thickness(0, 0, 0, 12);
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var actions = new WrapPanel();
            var check = new Button();
            var install = new Button { Margin = new Thickness(0, 0, 6, 0) };
            Children.Add(status);
            Children.Add(actions);
            actions.Children.Add(install);
            actions.Children.Add(check);
            check.Click += async delegate { await updates.Check(); };
            install.Click += delegate { updates.Install(Window.GetWindow(this)); };
            void Render()
            {
                string version = updates.Available;
                status.Text = updates.Installing ? L.T("Установка обновления…") :
                    updates.Checking ? L.T("Проверка обновлений…") :
                    updates.Failed ? L.T("Не удалось проверить обновления.") :
                    version != null ? updates.InstallBlocked ?? (L.T("Доступна новая версия программы ") + version) :
                    updates.Checked ? L.T("Обновлений нет.") : "";
                status.Visibility = status.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                Glyph.Label(check, updates.Failed ? Glyph.Globe : Glyph.Refresh,
                    updates.Failed ? L.T("Повторить") : L.T("Проверить обновления"));
                install.Visibility = version == null ? Visibility.Collapsed : Visibility.Visible;
                if (version != null) Glyph.Label(install, Glyph.Update, L.F("Обновить до {0}", version));
                actions.IsEnabled = !updates.Checking && !updates.Installing;
                install.IsEnabled = updates.InstallBlocked == null;
            }
            Loaded += delegate { updates.Changed += Render; Render(); };
            Unloaded += delegate { updates.Changed -= Render; };
        }
    }
}
