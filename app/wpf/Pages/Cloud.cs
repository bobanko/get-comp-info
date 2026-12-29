using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Diagnostics;
using System.IO;

namespace CompInfo.Wpf
{
    // Connection with the personal key (CloudSession of CloudPages.cs on WinForms): from cloud-key.txt,
    // or asked from the user in KeyWindow.
    public static class CloudConnect
    {
        // The client with a checked key, or null when the user cancels.
        public static async Task<CloudClient> Connect(Window owner)
        {
            string root = AppPaths.Root;
            string apiUrl = CloudConfig.ReadApiUrl(root);
            string error = null;
            // the serial number of the drive takes a moment
            string fileKey = await Task.Run(() => KeyFile.Read(root, out error));
            string old = KeyFile.OldKey(root);
            if (fileKey != null)
            {
                var client = new CloudClient(apiUrl, fileKey);
                string reason = null;
                JsonObject me = await Task.Run(() => { string r; JsonObject m = client.Me(out r); reason = r; return m; });
                if (me != null) { client.User = me; return client; }
                error = L.T("Ключ из cloud-key.txt не подошёл: ") + reason;
            }
            var dialog = new KeyWindow(apiUrl, File.Exists(Path.Combine(root, KeyFile.Name)), error, old) { Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            if (dialog.ShowDialog() != true) return null;
            if (dialog.SaveKey) await Task.Run(() => KeyFile.Save(root, dialog.Client.Key));
            if (old != null) await Retire(owner, root, new CloudClient(apiUrl, old), dialog.SaveKey);
            AutoSync.KeyChanged();
            return dialog.Client;
        }

        // The unprotected key of an older version is revoked, so copies of the folder made earlier stop working too.
        static async Task Retire(Window owner, string root, CloudClient old, bool replaced)
        {
            bool revoked;
            try { revoked = await Task.Run(() => old.RevokeKey()); }
            catch (Exception) { revoked = false; }
            if (!revoked)
            {
                Dialog.Show(owner, L.T("Новый ключ принят, но старый отозвать не удалось. Отзовите его сами на портале, в разделе «Ключи»: пока он действует, им могут пользоваться скопированные папки."),
                    Severity.Warning, L.T("Ключ доступа к облаку"));
                return;
            }
            // the new key was not saved: the revoked one is of no use to anybody
            if (!replaced && KeyFile.OldKey(root) == old.Key) File.Delete(Path.Combine(root, KeyFile.Name));
        }
    }

    // Asks the personal key; checks it with the cloud before closing (KeyDialog on WinForms).
    public class KeyWindow : Window
    {
        readonly string apiUrl, old;
        readonly PasswordBox key = new PasswordBox { Margin = new Thickness(0, 10, 0, 10) };
        readonly CheckBox save = new CheckBox();
        readonly StatusLine status = new StatusLine { Margin = new Thickness(0, 12, 0, 0) };
        readonly Button connect = new Button { IsDefault = true };
        public CloudClient Client { get; private set; }
        public bool SaveKey { get { return save.IsChecked == true; } }

        // old: the unprotected key of an older version that has to be replaced, or null
        public KeyWindow(string apiUrl, bool replacing, string error, string old = null)
        {
            this.old = old;
            this.apiUrl = apiUrl;
            Title = L.T("Ключ доступа к облаку");
            Width = 520;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            UseLayoutRounding = true;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13.333;
            SetResourceReference(BackgroundProperty, "WindowBack");
            SetResourceReference(ForegroundProperty, "Text");

            var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
            Content = root;
            root.Children.Add(new TextBlock { Text = Brand.Keep(L.T("Введите личный ключ доступа. Его создают в веб-интерфейсе облака (раздел «Ключи»).")), TextWrapping = TextWrapping.Wrap });
            string portal = CloudConfig.KeysUrl(apiUrl);
            var link = new Button { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-11, 4, 0, 0), ToolTip = portal };
            Glyph.Label(link, Glyph.Globe, L.T("Создать ключ на портале"));
            link.SetResourceReference(StyleProperty, "Link");
            link.Click += delegate
            {
                try { Process.Start(new ProcessStartInfo(portal) { UseShellExecute = true }); }
                catch (Exception e) { status.Show(Severity.Error, Glyph.Warning, portal + "\r\n" + e.Message); }
            };
            root.Children.Add(link);
            System.Windows.Automation.AutomationProperties.SetName(key, L.T("Ключ доступа к облаку"));
            root.Children.Add(key);
            save.Content = replacing ? L.T("Заменить ключ в cloud-key.txt") : L.T("Сохранить ключ в этой копии программы");
            save.IsChecked = old != null;   // it was saved before
            root.Children.Add(save);
            var warning = new TextBlock
            {
                Text = Brand.Keep(L.T("Сохранённый ключ действует только на этой флешке или компьютере, в скопированной папке его придётся ввести заново. ") +
                    L.T("Тот, кто получит флешку с сохранённым ключом, сможет синхронизироваться от вашего имени. ") +
                    L.T("Если такая флешка потеряется, сразу отзовите ключ в веб-интерфейсе.")),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0)
            };
            warning.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            root.Children.Add(warning);
            if (error != null) status.Show(Severity.Error, Glyph.Warning, error);
            root.Children.Add(status);

            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            Glyph.Label(connect, Glyph.Cloud, L.T("Подключиться"));
            connect.SetResourceReference(StyleProperty, "AccentButton");
            connect.Click += delegate { Check(); };
            var cancel = new Button { Content = L.T("Отмена"), IsCancel = true, MinWidth = 100, Margin = new Thickness(8, 0, 0, 0) };
            cancel.Click += delegate { DialogResult = false; };   // IsCancel alone answers only Esc
            actions.Children.Add(connect);
            actions.Children.Add(cancel);
            root.Children.Add(actions);

            WpfTheme.DarkTitle(this);
            Loaded += delegate { key.Focus(); };
        }

        async void Check()
        {
            string value = key.Password.Trim();
            if (value.Length == 0) { status.Show(Severity.Error, Glyph.Warning, L.T("Ключ не может быть пустым.")); return; }
            if (value == old) { status.Show(Severity.Error, Glyph.Warning, L.T("Это старый ключ. Нужен новый: создайте его на портале.")); return; }
            connect.IsEnabled = false;
            status.Note(Glyph.More, L.T("Проверка ключа…"));
            try
            {
                var client = new CloudClient(apiUrl, value);
                string reason = null;
                JsonObject me = await Task.Run(() => { string r; JsonObject m = client.Me(out r); reason = r; return m; });
                if (me == null) { status.Show(Severity.Error, Glyph.Warning, reason); return; }
                client.User = me;
                Client = client;
                DialogResult = true;
            }
            catch (Exception e) { status.Show(Severity.Error, Glyph.Warning, e.Message); }
            finally { connect.IsEnabled = true; }
        }
    }
}
