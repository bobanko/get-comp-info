using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace CompInfo.Wpf
{
    // «Имя компьютера» and «Домен» (ComputerPage of SystemPages.cs on WinForms).
    // Joining first sets a free office address from the database and gives the domain name prefix; leaving needs only
    // a local administrator, gives back the internet name prefix and turns the network back to DHCP.
    // Windows takes a new name only with a restart, so a join that changes the name is made in two steps: the rename and the
    // restart, as on «Имя компьютера», then the program opens here by itself with the form filled (ComputerState.NextJoin).
    // The page opens and is filled without administrator rights; after «Применить» and the confirmation the program starts
    // again with them on this section and hands the whole form over (AdminHandoff), the new copy goes on by itself.
    // The change itself is ComputerChange of SystemChanges.cs, Windows PowerShell commands.
    public class ComputerView : ScrollViewer, ISection, Resumable, SyncAware
    {
        // Starts the program again with administrator rights on a section, handing over a form (null: none).
        public Action<string, JsonObject> RestartAsAdministrator;

        readonly bool domainMode;
        readonly string key;
        ComputerPolicy policy = ComputerPolicy.Load();
        readonly TextBlock now = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        readonly StatusLine state = new StatusLine { Margin = new Thickness(0, 0, 0, 10) };
        readonly StackPanel stateActions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        readonly StackPanel editor = new StackPanel { Visibility = Visibility.Collapsed };
        readonly FormGrid form = new FormGrid();
        readonly RadioButton internet = new RadioButton { Margin = new Thickness(0, 0, 18, 0) }, domainNet = new RadioButton { Margin = new Thickness(0, 0, 18, 0) }, remoteNet = new RadioButton();
        readonly WrapPanel networkRow = new WrapPanel();
        // The remote access: what happens to the network (LoadRemote), or what to do next when joining.
        readonly TextBlock remoteNote = new TextBlock { TextWrapping = TextWrapping.Wrap };
        List<Adapter> wifiToSet = new List<Adapter>();   // without the DNS servers of the policy
        bool remoteOutside;   // chosen on «Имя компьютера» of a computer that is not in the domain yet
        string suggestedIp;
        // Joining: the main domain (address from the database) or the closed network (address from its DHCP).
        readonly RadioButton mainDomain = new RadioButton { Margin = new Thickness(0, 0, 0, 4) }, closedDomain = new RadioButton();
        readonly StackPanel domainRow = new StackPanel();
        string accountDomain;   // the domain whose remembered account the account button shows
        readonly CheckBox renameOnLeave = new CheckBox { IsChecked = true };
        readonly TextBox designation = new TextBox { Width = 170, MaxLength = 64 };
        readonly TextBox number = new TextBox { Width = 70, MaxLength = 3 };   // in the name for the remote access
        readonly TextBlock preview = new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold };
        // Joining: the address in the domain network.
        // adapter and building narrow with the window (FormGrid.Add with a width); the address and the database rows wrap
        readonly ComboBox lanAdapter = new ComboBox(), office = new ComboBox(), segment = new ComboBox { Width = 100 };
        readonly WrapPanel ipRow = new WrapPanel(), syncRow = new WrapPanel();
        readonly TextBlock ipStart = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 15 }, ipNote = new TextBlock { VerticalAlignment = VerticalAlignment.Center },
            syncInfo = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap }, profilesNote = new TextBlock { TextWrapping = TextWrapping.Wrap };
        readonly TextBox host = new TextBox { Width = 70, FontSize = 15, TextAlignment = TextAlignment.Center, MaxLength = 3, Margin = new Thickness(0, 0, 8, 0) };
        readonly Button nextFree = new Button { Margin = new Thickness(0, 0, 10, 0) }, syncNow = new Button { Margin = new Thickness(0, 0, 10, 0) };
        // Leaving: adapters with a static address go back to DHCP. Joining the closed network: always.
        readonly CheckBox dhcpOnLeave = new CheckBox { IsChecked = true };
        readonly TextBlock dhcpOnJoin = new TextBlock { TextWrapping = TextWrapping.Wrap };
        // The accounts: buttons with their names that open the dialog of Windows for the password (CredentialPrompt).
        readonly AccountChoice localAccount = new AccountChoice(L.T("Локальный администратор"),
            L.T("Локальный администратор этого компьютера: после вывода из домена войти можно будет только под ним."));
        readonly AccountChoice domainAccount = new AccountChoice(L.T("Доменная учётная запись"),
            L.T("Учётная запись домена с правом вводить компьютеры в домен и переименовывать их. Пароль нигде не сохраняется."));
        readonly Button apply = new Button { HorizontalAlignment = HorizontalAlignment.Left };
        readonly StatusLine status = new StatusLine { Margin = new Thickness(0, 10, 0, 0) };
        ComputerState current;
        string operation;   // Rename, Join, Leave
        bool running, syncing, filling, designationEdited, numberEdited;
        NetworkProfiles profiles = new NetworkProfiles();
        AddressBook book = new AddressBook();
        List<Adapter> wired = new List<Adapter>();
        readonly Dictionary<int, LanSetup.State> wiredStates = new Dictionary<int, LanSetup.State>();
        List<Adapter> staticAdapters = new List<Adapter>();
        readonly List<string> staticIps = new List<string>();   // their addresses, dropped from the record after the switch to DHCP
        // Addresses Windows found in use on the network during this session, though the database has no owner for them.
        readonly HashSet<string> takenInNetwork = new HashSet<string>(StringComparer.Ordinal);
        JsonObject handoff;   // form filled before the restart with administrator rights
        const string KeepNetwork = "keep";

        string Title { get { return domainMode ? L.T("Домен") : L.T("Имя компьютера"); } }

        public ComputerView(bool domainMode)
        {
            this.domainMode = domainMode;
            key = domainMode ? "domain" : "name";
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            Focusable = false;
            var page = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
            Content = page;
            page.Children.Add(now);
            page.Children.Add(state);
            page.Children.Add(stateActions);
            page.Children.Add(editor);
            page.Children.Add(status);

            internet.Content = policy.InternetPrefix + L.T(" — интернет");
            domainNet.Content = policy.DomainPrefix + L.T(" — локальная доменная сеть");
            remoteNet.Content = policy.RemotePrefix + L.T(" — удалённый доступ к СЕД/MIA");
            string group = Guid.NewGuid().ToString("N");
            foreach (RadioButton r in new[] { internet, domainNet, remoteNet })
            {
                r.GroupName = group;
                r.Checked += delegate
                {
                    if (filling) return;
                    if (!designationEdited && current != null) SuggestDesignation(suggestedIp ?? PlannedAddress());   // the length left depends on the prefix
                    UpdateRows();
                };
                networkRow.Children.Add(r);
            }
            // long labels wrap in a narrow window
            mainDomain.Content = Wrapped(policy.DomainName + L.T(" — сеть корпусов, адрес из базы"));
            closedDomain.Content = Wrapped(policy.ClosedDomainName + L.T(" — закрытая сеть, адрес по DHCP"));
            string domainGroup = Guid.NewGuid().ToString("N");
            foreach (RadioButton r in new[] { mainDomain, closedDomain })
            {
                r.GroupName = domainGroup;
                r.Checked += delegate { if (!filling) DomainChanged(); };
                domainRow.Children.Add(r);
            }
            renameOnLeave.Content = L.T("Сменить префикс на ") + policy.InternetPrefix + L.T(" (интернет)");
            renameOnLeave.Click += delegate { if (!filling) UpdateRows(); };
            designation.TextChanged += delegate { if (!filling) designationEdited = true; UpdatePreview(); };
            System.Windows.Automation.AutomationProperties.SetName(designation, L.T("Обозначение"));
            number.TextChanged += delegate { if (!filling) numberEdited = true; UpdatePreview(); };
            number.ToolTip = L.T("Порядковый номер компьютера в части. Предлагается первый свободный по локальной копии базы.");

            lanAdapter.SelectionChanged += delegate { if (!filling) AdapterChanged(); };
            office.SelectionChanged += delegate { if (!filling) OfficeChanged(); };
            segment.SelectionChanged += delegate { if (!filling) PickFree(-1); };
            ipStart.SetResourceReference(TextBlock.FontFamilyProperty, "MonoFont");
            host.SetResourceReference(FontFamilyProperty, "MonoFont");
            host.TextChanged += delegate { if (!filling) AddressChanged(); };
            host.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Up && e.Key != Key.Down) return;
                SetHost(Host + (e.Key == Key.Up ? 1 : -1));
                e.Handled = true;
            };
            Glyph.Label(nextFree, Glyph.Forward, L.T("Следующий свободный"));
            nextFree.Click += delegate { PickFree(Host); };
            ipRow.Children.Add(ipStart);
            ipRow.Children.Add(host);
            ipRow.Children.Add(nextFree);
            ipRow.Children.Add(ipNote);
            Glyph.Label(syncNow, Glyph.Sync, L.T("Синхронизировать базу"));
            syncNow.ToolTip = L.T("Свободный адрес выбирается по локальной копии базы. Синхронизируйте её, пока есть интернет, чтобы видеть адреса, выданные коллегами.");
            syncNow.Click += delegate { SyncDatabase(); };
            syncRow.Children.Add(syncNow);
            syncRow.Children.Add(syncInfo);
            profilesNote.Text = L.T("Профили сети не загружены: синхронизируйте базу или настройте сеть в разделе «Настройка сети».");
            profilesNote.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
            dhcpOnLeave.Content = L.T("Переключить сеть на DHCP");
            dhcpOnLeave.Click += delegate { if (!filling) UpdatePreview(); };
            domainAccount.UserChanged = user => DomainAccount.Save(AccountDomain, user);

            form.Add(L.T("Домен"), domainRow);
            form.Add(L.T("Назначение сети"), networkRow);
            form.Add(L.T("Имя"), renameOnLeave);
            form.Add(L.T("Порядковый номер"), number);
            form.Add(L.T("Обозначение"), designation);
            form.Add(L.T("Полное имя"), preview);
            form.Add(L.T("База"), syncRow);
            form.Add(L.T("Сеть"), profilesNote);
            form.Add(L.T("Адаптер"), lanAdapter, 380);
            form.Add(L.T("Корпус"), office, 380);
            form.Add(L.T("Сегмент"), segment);
            form.Add(L.T("IP-адрес"), ipRow);
            form.Add(L.T("Локальный администратор"), localAccount);
            form.Add(L.T("Сеть"), dhcpOnLeave);
            form.Add(L.T("Сеть"), dhcpOnJoin);
            form.Add(L.T("Удалённый доступ"), remoteNote);
            form.Add(L.T("Доменная учётная запись"), domainAccount);
            editor.Children.Add(form);

            apply.SetResourceReference(StyleProperty, "AccentButton");
            apply.Margin = new Thickness(0, 10, 0, 0);
            apply.Click += delegate { Apply(false); };
            editor.Children.Add(apply);
            var hint = new TextBlock { Text = Brand.Keep(L.T("Пароли вводятся в окне Windows и нигде не сохраняются, запоминается только имя доменной учётной записи. Транслитерация выполняется автоматически: «отдел 5» → OTDEL-5.")),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            editor.Children.Add(hint);
        }

        int Host { get { int n; return int.TryParse(host.Text, out n) ? n : 0; } }

        public bool CanLeave()
        {
            if (running || syncing) Dialog.Show(Window.GetWindow(this), L.T("Дождитесь окончания операции."), Severity.Info, Title);
            return !running && !syncing;
        }

        public void Resume(JsonObject form) { handoff = form; }

        public void Opened()
        {
            if (!running && !syncing) Refresh(true);
        }

        public bool Shortcut(KeyEventArgs e)
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { if (editor.IsVisible && apply.IsEnabled) Apply(false); return true; }
            if (e.Key == Key.F5 && Keyboard.Modifiers == ModifierKeys.None) { if (!running && !syncing) Refresh(true); return true; }
            return false;
        }

        public void DevicesChanged() { }

        void StateButton(string text, string glyph, bool primary, Action click)
        {
            var b = new Button { Margin = new Thickness(0, 0, 8, 0) };
            Glyph.Label(b, glyph, text);
            if (primary) b.SetResourceReference(StyleProperty, "AccentButton");
            b.Click += delegate { click(); };
            stateActions.Children.Add(b);
        }

        async void Refresh(bool verify)
        {
            // A handed-over form is used once, and only if the page comes to the same operation.
            JsonObject resumed = handoff;
            handoff = null;
            stateActions.Children.Clear();
            editor.Visibility = Visibility.Collapsed;
            state.Note(Glyph.More, L.T("Чтение состояния компьютера…"));
            try { current = await Task.Run(() => ComputerState.Read()); }
            catch (Exception e) { state.Show(Severity.Error, Glyph.Warning, L.T("Не удалось прочитать состояние компьютера: ") + e.Message); return; }
            ComputerState s = current;
            policy = ComputerPolicy.Load();
            now.Text = L.T("Сейчас: ") + s.Name + L.T("\r\nДомен / рабочая группа: ") + s.Domain + (s.PartOfDomain ? L.T(" (член домена)") : L.T(" (рабочая группа)")) +
                (s.PendingName != null ? L.T("\r\nПосле перезагрузки имя станет: ") + s.PendingName : "");
            // COMPINFO_UI_PREVIEW shows the form without rights (screenshots); the change itself still checks real rights.
            bool admin = PowerShell.IsAdministrator() || Environment.GetEnvironmentVariable("COMPINFO_UI_PREVIEW") == "1";

            // Result of the previous change, after the restart (Confirm-ComputerWizardState).
            if (s.Receipt != null && s.RebootedSinceReceipt && admin && verify)
            {
                bool matches = s.ReceiptMatches;
                string channelError = "", channelNote = "";
                if (matches && s.PartOfDomain)
                {
                    state.Note(Glyph.More, L.T("Проверка связи с доменом…"));
                    try { if (!await Task.Run(() => ComputerChange.TestSecureChannel())) { matches = false; channelError = L.T("Доверительный канал с доменом не подтверждён."); } }
                    catch (Exception e) { matches = false; channelError = e.Message; }
                    // away from the local network the domain answers only by VPN
                    if (!matches && policy.PrefixOf(s.Name) == policy.RemotePrefix)
                    {
                        matches = true;
                        channelNote = L.T("Связь с доменом сейчас не подтверждена, для удалённого компьютера без VPN это нормально: ") + channelError + "\r\n";
                    }
                }
                if (matches)
                {
                    ComputerChange.ClearReceipt();
                    // The real values after the restart (the address from DHCP, for example) replace the expected ones.
                    state.Note(Glyph.More, L.T("Обновление записи в локальной базе…"));
                    bool saved = false;
                    string note = await Task.Run(() => RecordUpdate.Save(null, out saved));
                    status.Show(saved && channelNote.Length == 0 ? Severity.Success : Severity.Warning, Glyph.Check, L.T("Изменение после перезагрузки подтверждено.") + "\r\n" + channelNote + note);
                    handoff = resumed;   // the join handed over after the restart goes on
                    Refresh(false);
                    return;
                }
                state.Show(Severity.Warning, Glyph.Warning, L.T("Ожидаемое состояние не подтверждено: предыдущее действие могло выполниться частично.\r\n") +
                    L.T("Ожидалось: ") + s.ReceiptValue("Name") + "; " + s.ReceiptValue("Domain") + L.T("; член домена: ") + (s.ReceiptMember ? L.T("да") : L.T("нет")) + "\r\n" +
                    L.T("Сейчас: ") + s.Name + "; " + s.Domain + L.T("; член домена: ") + (s.PartOfDomain ? L.T("да") : L.T("нет")) +
                    (channelError.Length > 0 ? "\r\n" + channelError : ""));
                StateButton(L.T("Подтвердить и разрешить повторную настройку"), Glyph.Check, false, () =>
                {
                    try { ComputerChange.ClearReceipt(); Refresh(false); }
                    catch (Exception e) { status.Show(Severity.Error, Glyph.Warning, e.Message); }
                });
                return;
            }
            // Renamed for the domain and restarted: the join goes on. The copy with administrator rights clears the receipt.
            JsonObject next = domainMode ? s.NextJoin : null;
            if (s.HasUnfinishedChange && next == null)
            {
                state.Show(Severity.Warning, Glyph.Warning, s.Receipt != null && s.RebootedSinceReceipt
                    ? L.T("После перезагрузки нужно проверить результат предыдущего изменения: для этого нужны права администратора.")
                    : L.T("Есть незавершённое изменение. Сначала перезагрузите компьютер и откройте этот раздел для проверки."));
                if (s.Receipt != null && s.RebootedSinceReceipt && !admin)
                    StateButton(L.T("Продолжить с правами администратора"), Glyph.Shield, true, () => { if (RestartAsAdministrator != null) RestartAsAdministrator(key, null); });
                else StateButton(L.T("Перезагрузить сейчас"), Glyph.Power, true, RestartComputer);
                return;
            }
            if (s.DomainRole >= 4) { state.Show(Severity.Error, Glyph.Warning, L.T("Изменения на контроллере домена не поддерживаются.")); return; }
            if (domainMode) now.Text += L.T("\r\nДомены подразделения: ") + string.Join(", ", policy.Domains);
            if (s.PartOfDomain && policy.KnownDomain(s.Domain) == null)
            {
                state.Show(Severity.Error, Glyph.Warning, L.T("Компьютер состоит в другом домене. Автоматический перенос не поддерживается."));
                return;
            }
            state.Clear();
            if (verify) status.Clear();   // otherwise it holds the result of the change just made
            await BuildEditor(s);
            if (resumed != null && resumed.Text("page") == key && resumed.Text("operation") == operation)
            {
                Fill(resumed);
                if (apply.IsEnabled) Apply(true);
            }
            else if (next != null && operation == "Join")
            {
                Fill(next);
                state.Show(Severity.Info, Glyph.Domain, L.T("Шаг 2 из 2. Компьютер переименован в ") + s.Name + L.T(", осталось ввести его в домен ") + JoinDomain +
                    L.T(". Проверьте данные и нажмите кнопку ввода внизу."));
            }
        }

        async Task BuildEditor(ComputerState s)
        {
            operation = domainMode ? (s.PartOfDomain ? "Leave" : "Join") : "Rename";
            designationEdited = numberEdited = false;
            filling = true;
            localAccount.ClearPassword();
            // the domain chosen last time: a technician usually prepares several computers of one network in a row
            bool closed = operation == "Join" && policy.IsClosed(Settings.Get("joinDomain", ""));
            closedDomain.IsChecked = closed;
            mainDomain.IsChecked = !closed;
            LoadAccount();
            if (operation == "Rename")
            {
                string prefix = policy.PrefixOf(s.Name);
                NetworkButton(s.PartOfDomain && !policy.ForDomain(prefix) ? policy.DomainPrefix : prefix).IsChecked = true;
            }
            else NetworkButton(operation != "Join" ? policy.InternetPrefix : policy.PrefixOf(s.Name) == policy.RemotePrefix ? policy.RemotePrefix : policy.DomainPrefix).IsChecked = true;
            renameOnLeave.IsChecked = dhcpOnLeave.IsChecked = true;
            filling = false;
            LabelApply();
            apply.ToolTip = "Ctrl+Enter";
            UpdateRows();
            editor.Visibility = Visibility.Visible;

            string ip = null;
            if (operation == "Join") await LoadJoinData();
            else if (operation == "Leave") await LoadLeaveData();
            else if (s.PartOfDomain) await LoadRemote();
            if (operation != "Join" || Closed) { try { ip = ComputerSnapshot.MainIpAddress(); } catch (Exception) { } }
            suggestedIp = ip;
            SuggestDesignation(ip ?? (Closed ? null : PlannedAddress()));
            designationEdited = false;
            UpdatePreview();
            if (designation.IsVisible && operation != "Leave") designation.Focus();
            else if (operation == "Leave") localAccount.FocusButton();
        }

        void SuggestDesignation(string ip)
        {
            string suggested = Remote ? ComputerNaming.SurnameOf(current.Name)
                : ComputerNaming.Suggested(current.Name, Prefix, policy, null, ip).Substring((Prefix + "-" + policy.UnitCode + "-").Length);
            filling = true;
            designation.Text = suggested;
            filling = false;
            SuggestNumber();
        }

        // The number the computer already has, otherwise the first free one of the database.
        void SuggestNumber()
        {
            if (numberEdited || current == null) return;
            int n = ComputerNaming.RemoteNumber(current.Name, policy);
            filling = true;
            number.Text = (n > 0 ? n : ComputerNaming.FreeRemoteNumber(book.Names, policy)).ToString("000");
            filling = false;
        }

        // The name for the remote access is chosen: when joining, or on «Имя компьютера».
        bool Remote { get { return remoteNet.IsChecked == true && (operation == "Rename" || (operation == "Join" && !Closed)); } }

        bool SameName { get { return current != null && string.Equals(current.Name, FullName, StringComparison.OrdinalIgnoreCase); } }

        // A new name for a member of the main domain: it leaves under the new name, restarts and joins again.
        bool Rejoins { get { return operation == "Rename" && current != null && current.PartOfDomain && !SameName && policy.RejoinsToRename(current.Domain); } }

        RadioButton NetworkButton(string prefix) { return prefix == policy.DomainPrefix ? domainNet : prefix == policy.RemotePrefix ? remoteNet : internet; }

        // A computer of the domain going over to WiFi and VPN: which adapters lose a static address, which get the DNS servers.
        async Task LoadRemote()
        {
            string[] dns = policy.RemoteDns;
            wifiToSet = new List<Adapter>();
            string names = await LoadStaticAdapters();
            if (policy.RejoinsToRename(current.Domain)) await LoadLocalAdministrator();
            string dataPath = AppPaths.Data;
            try { book = await Task.Run(() => AddressBook.ForThisComputer(dataPath, null)); } catch (Exception) { }   // for the number in the name
            var wifi = new List<Adapter>();
            string error = null;
            try
            {
                wifi = await Task.Run(() => LanSetup.WifiAdapters());
                foreach (Adapter a in wifi)
                {
                    LanSetup.State st = LanSetup.Read(a.Guid);
                    bool dhcp = st != null && st.Dhcp, ready = LanSetup.HasDns(st, dns);
                    // the DNS servers of WiFi are no reason to reset it, a static address is
                    if (dhcp) staticAdapters.RemoveAll(x => x.Index == a.Index);
                    if (!dhcp || !ready || a.Status == "Disabled") wifiToSet.Add(a);
                }
                names = string.Join(", ", staticAdapters.ConvertAll(a => a.Name));
            }
            catch (Exception e) { error = e.Message; }
            string servers = string.Join(", ", dns);
            remoteReady = (names.Length > 0 ? L.T("Сброс IP-адреса и шлюза (DHCP): ") + names : L.T("Статических IP-адресов нет")) + ".\r\n" +
                (error != null ? L.T("Не удалось прочитать сетевые адаптеры: ") + error
                : wifi.Count == 0 ? L.T("WiFi-адаптер не найден, DNS ") + servers + L.T(" задайте вручную.")
                : wifiToSet.Count == 0 ? L.T("DNS WiFi уже настроены: ") + servers + "."
                : string.Join(", ", wifiToSet.ConvertAll(a => a.Name)) + " → DNS " + servers + ".") +
                L.T("\r\nДелайте это последним, перед выдачей: пользователь должен хотя бы раз войти в домен на этом ПК по локальной сети. После настройки отсоедините сетевой кабель.");
            UpdateRows();
        }

        string remoteReady = "";

        // ---------- the domain ----------

        // Joining the closed network: its DHCP gives the address, the network is not touched.
        bool Closed { get { return operation == "Join" && closedDomain.IsChecked == true; } }

        string JoinDomain { get { return closedDomain.IsChecked == true ? policy.ClosedDomainName : policy.DomainName; } }

        // The domain the account is for: the one to join, or the one the computer is in.
        string AccountDomain
        {
            get { return operation == "Join" ? JoinDomain : current != null && current.PartOfDomain ? current.Domain : policy.DomainName; }
        }

        // The remembered name of the domain account of this domain (comp-info.ini); a password kept by an older version is wiped.
        // A name already shown stays while the domain is the same.
        void LoadAccount()
        {
            string d = policy.KnownDomain(AccountDomain) ?? AccountDomain;
            if (d == accountDomain && domainAccount.User.Length > 0) return;
            accountDomain = d;
            domainAccount.Set(DomainAccount.Load(d), null);
        }

        void LabelApply()
        {
            string leaving = current != null ? policy.KnownDomain(current.Domain) ?? current.Domain : policy.DomainName;
            AdminGlyph.Label(apply, operation == "Rename" ? (Remote && SameName ? L.T("Настроить сеть") : Rejoins ? L.T("Вывести из домена и переименовать") : L.T(" Переименовать").Trim()) : operation == "Join" ? L.T(" Ввести в ").Trim() + " " + JoinDomain : L.T(" Вывести из ").Trim() + " " + leaving);
        }

        void DomainChanged()
        {
            Settings.Set("joinDomain", JoinDomain);
            LoadAccount();
            LabelApply();
            if (!designationEdited && current != null && !System.Text.RegularExpressions.Regex.IsMatch(current.Name, "^[A-Z]{2,3}-\\d{3}-.+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                string ip = null;
                if (Closed) { try { ip = ComputerSnapshot.MainIpAddress(); } catch (Exception) { } }
                else ip = PlannedAddress();
                SuggestDesignation(ip);
            }
            UpdateRows();
        }

        // Rows of the operation: the name for all but a leave without renaming, domain, network and database for joining
        // (no network in the closed one), local administrator and DHCP for leaving, domain account where the domain is contacted.
        void UpdateRows()
        {
            bool join = operation == "Join", leave = operation == "Leave";
            bool named = !leave || renameOnLeave.IsChecked == true;
            form.Show(domainRow, join && !string.IsNullOrEmpty(policy.ClosedDomainName));
            form.Show(networkRow, operation == "Rename" || (join && !Closed));
            internet.Visibility = operation == "Rename" && current != null && !current.PartOfDomain ? Visibility.Visible : Visibility.Collapsed;
            form.Show(renameOnLeave, leave);
            form.Show(number, Remote);
            form.Rename(designation, Remote ? L.T("Фамилия") : L.T("Обозначение"));
            System.Windows.Automation.AutomationProperties.SetName(designation, Remote ? L.T("Фамилия") : L.T("Обозначение"));
            form.Show(designation, named);
            form.Show(preview, named);
            bool byOffice = join && !Closed;
            form.Show(syncRow, byOffice);
            form.Show(profilesNote, byOffice && profiles.Missing);
            bool lan = byOffice && !profiles.Missing;
            form.Show(lanAdapter, lan);
            form.Show(office, lan);
            bool keepNetwork = lan && Office == null;
            form.Show(segment, lan && !keepNetwork);
            form.Show(ipRow, lan && !keepNetwork);
            form.Show(dhcpOnLeave, leave && staticAdapters.Count > 0);
            form.Show(dhcpOnJoin, Closed);
            UpdatePreview();
        }

        // Depends on the name typed too: with a new one the computer is to join again.
        void UpdateRemoteNote()
        {
            bool join = operation == "Join";
            remoteOutside = Remote && !join && current != null && !current.PartOfDomain;
            remoteNote.Text = join || Rejoins ? L.T("Ввод идёт по локальной сети с адресом корпуса. Когда пользователь войдёт в домен, откройте «Имя компьютера»: там сбрасываются IP-адрес и шлюз и задаются DNS WiFi.")
                : remoteOutside ? L.T("Такой компьютер должен состоять в домене. Сначала введите его в разделе «Домен», выбрав там это же назначение сети, затем вернитесь сюда настроить WiFi.")
                : remoteReady;
            remoteNote.SetResourceReference(TextBlock.ForegroundProperty, remoteOutside ? "Warn" : "Text");
            form.Show(remoteNote, Remote && remoteNote.Text.Length > 0);
        }

        // ---------- leaving ----------

        async Task LoadLeaveData()
        {
            string names = await LoadStaticAdapters();
            await LoadLocalAdministrator();
            dhcpOnLeave.Content = Wrapped(L.T("Переключить на DHCP: ") + names);
            UpdateRows();
        }

        async Task LoadLocalAdministrator()
        {
            string admin = "";
            try { admin = await Task.Run(() => ComputerChange.DefaultLocalAdministrator()); } catch (Exception) { }
            if (localAccount.User.Length == 0) localAccount.Set(admin, null);
        }

        // Adapters with a static address or hand-set DNS and their addresses; returns «Ethernet (10.1.2.3), …».
        async Task<string> LoadStaticAdapters()
        {
            List<LanSetup.State> states = null;
            try { staticAdapters = await Task.Run(() => LanSetup.StaticAdapters(out states)); }
            catch (Exception e) { staticAdapters = new List<Adapter>(); status.Show(Severity.Warning, Glyph.Warning, L.T("Не удалось прочитать сетевые адаптеры: ") + e.Message); }
            var names = new List<string>();
            staticIps.Clear();
            for (int i = 0; i < staticAdapters.Count; i++)
            {
                bool hasStatic = states != null && states[i].Ip.Length > 0 && !states[i].Dhcp;
                names.Add(staticAdapters[i].Name + (hasStatic ? " (" + states[i].Ip + ")" : ""));
                if (hasStatic) staticIps.Add(states[i].Ip);
            }
            return string.Join(", ", names);
        }

        static TextBlock Wrapped(string text) { return new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }; }

        // ---------- joining: database, adapter, office, address ----------

        async Task LoadJoinData()
        {
            // the closed network: these go to DHCP before the join
            string names = await LoadStaticAdapters();
            dhcpOnJoin.Text = names.Length > 0 ? L.T("будет переключена на DHCP: ") + names : L.T("уже получает адрес по DHCP");
            profiles = NetworkProfiles.Read(AppPaths.File("network-profiles.json"));
            ShowSyncInfo();
            string dataPath = AppPaths.Data;
            try
            {
                NetworkProfiles known = profiles;
                book = await Task.Run(() => AddressBook.ForThisComputer(dataPath, known));
                wired = await Task.Run(() =>
                {
                    List<Adapter> list = LanSetup.WiredAdapters();
                    var states = new Dictionary<int, LanSetup.State>();
                    foreach (Adapter a in list) { try { states[a.Index] = LanSetup.Read(a.Guid); } catch (Exception) { } }
                    lock (wiredStates) { wiredStates.Clear(); foreach (var p in states) wiredStates[p.Key] = p.Value; }
                    return list;
                });
            }
            catch (Exception e) { status.Show(Severity.Warning, Glyph.Warning, L.T("Не удалось прочитать базу или сетевые адаптеры: ") + e.Message); }

            filling = true;
            office.Items.Clear();
            foreach (NetworkProfiles.Location l in profiles.Locations) office.Items.Add(new Choice { Text = l.Name, Value = l });
            office.Items.Add(new Choice { Text = L.T("— не менять настройки сети"), Value = KeepNetwork });
            lanAdapter.Items.Clear();
            int select = 0;
            foreach (Adapter a in wired)
            {
                bool good, bad;
                LanSetup.State st = StateOf(a);
                // Prefer the adapter that already has an office address.
                NetworkProfiles.Location l; int seg, last;
                if (st != null && !st.Dhcp && profiles.Match(st.Ip, out l, out seg, out last) && select == 0 && lanAdapter.Items.Count > 0) select = lanAdapter.Items.Count;
                lanAdapter.Items.Add(new Choice { Text = a.Name + " — " + LanSetup.StatusText(a, out good, out bad) + "  (" + a.Description + ")", Value = a });
            }
            if (lanAdapter.Items.Count > 0) lanAdapter.SelectedIndex = select;
            filling = false;
            if (wired.Count == 0 && !profiles.Missing && !Closed) status.Show(Severity.Error, Glyph.Warning, L.T("Проводные сетевые адаптеры не найдены."));
            AdapterChanged();
        }

        void ShowSyncInfo()
        {
            string last = null;
            try { last = CloudState.ForDisplay(AppPaths.Root).LastSyncAt; } catch (Exception) { }
            DateTime when;
            bool known = DateTime.TryParse(last ?? "", out when);
            bool old = !known || (DateTime.Now - when).TotalHours > 12;
            syncInfo.Text = (known ? L.T("последняя синхронизация: ") + Fmt.Date(last) : L.T("синхронизации ещё не было")) +
                (old ? L.T("\r\nсинхронизируйте, пока есть интернет") : "");
            syncInfo.SetResourceReference(TextBlock.ForegroundProperty, old ? "Warn" : "Muted");
        }

        Adapter SelectedAdapter { get { var c = lanAdapter.SelectedItem as Choice; return c == null ? null : (Adapter)c.Value; } }

        LanSetup.State StateOf(Adapter a)
        {
            LanSetup.State s;
            lock (wiredStates) return a != null && wiredStates.TryGetValue(a.Index, out s) ? s : null;
        }

        NetworkProfiles.Location Office { get { var c = office.SelectedItem as Choice; return c == null ? null : c.Value as NetworkProfiles.Location; } }

        int? Segment { get { var c = segment.SelectedItem as Choice; return c == null ? (int?)null : (int)c.Value; } }

        // The adapter's own office address is kept when nobody else in the database has it; otherwise the first free one.
        void AdapterChanged()
        {
            if (profiles.Missing || office.Items.Count == 0) { UpdateRows(); return; }
            LanSetup.State st = StateOf(SelectedAdapter);
            NetworkProfiles.Location l; int seg, last;
            if (st != null && !st.Dhcp && profiles.Match(st.Ip, out l, out seg, out last))
            {
                SelectOffice(l, seg);
                if (book.Owner(st.Ip) == null) SetHost(last); else PickFree(-1);
            }
            else
            {
                if (office.SelectedItem == null) SelectOffice(profiles.Locations[0], -1);
                PickFree(-1);
            }
            UpdateRows();
        }

        void SelectOffice(NetworkProfiles.Location l, int seg)
        {
            filling = true;
            foreach (Choice i in office.Items) if (ReferenceEquals(i.Value, l)) office.SelectedItem = i;
            FillSegments(seg);
            filling = false;
        }

        int hostMin, hostMax = 255;

        void FillSegments(int keep)
        {
            NetworkProfiles.Location l = Office;
            int? previous = keep >= 0 ? keep : Segment;
            segment.Items.Clear();
            if (l == null) return;
            foreach (int s in l.Segments ?? profiles.Segments)
            {
                segment.Items.Add(new Choice { Text = s.ToString(), Value = s });
                if (previous.HasValue && previous.Value == s) segment.SelectedIndex = segment.Items.Count - 1;
            }
            if (segment.SelectedIndex < 0 && segment.Items.Count > 0) segment.SelectedIndex = 0;
            hostMin = l.FirstHostOctet;
            hostMax = Math.Max(l.FirstHostOctet, l.LastHostOctet);
        }

        void OfficeChanged()
        {
            filling = true;
            FillSegments(-1);
            filling = false;
            if (Office != null) PickFree(-1);
            UpdateRows();
        }

        // First free address after `after` (-1: from the start of the range).
        void PickFree(int after)
        {
            NetworkProfiles.Location l = Office;
            if (l == null || !Segment.HasValue) { AddressChanged(); return; }
            int free = book.FirstFree(profiles, l, Segment.Value, after, takenInNetwork);
            SetHost(free >= 0 ? free : (after >= 0 ? after : l.FirstHostOctet));
        }

        void SetHost(int value)
        {
            filling = true;
            host.Text = Math.Max(hostMin, Math.Min(hostMax, value)).ToString();
            filling = false;
            AddressChanged();
        }

        string PlannedAddress()
        {
            NetworkProfiles.Location l = Office;
            if (operation != "Join" || l == null || !Segment.HasValue) return null;
            return profiles.Address(l, Segment.Value, Host);
        }

        void AddressChanged()
        {
            NetworkProfiles.Location l = Office;
            if (l == null || !Segment.HasValue) { ipStart.Text = ""; ipNote.Text = ""; UpdatePreview(); return; }
            ipStart.Text = profiles.FirstOctet + "." + Segment.Value + "." + l.ThirdOctet + ".";
            string ip = PlannedAddress();
            string owner = book.Owner(ip);
            LanSetup.State st = StateOf(SelectedAdapter);
            bool good = false;
            if (Host < hostMin || Host > hostMax) ipNote.Text = L.T("Введите последний октет от ") + hostMin + L.T(" до ") + hostMax + ".";
            else if (owner != null) ipNote.Text = L.T("занят: ") + owner;
            else if (takenInNetwork.Contains(ip)) ipNote.Text = L.T("занят в сети");
            else if (st != null && !st.Dhcp && st.Ip == ip) { ipNote.Text = L.T("текущий адрес ПК"); good = true; }
            else if (book.FirstFree(profiles, l, Segment.Value, -1, takenInNetwork) < 0) ipNote.Text = L.T("свободных нет");
            else { ipNote.Text = L.T("свободен по базе"); good = true; }
            ipNote.SetResourceReference(TextBlock.ForegroundProperty, good ? "Good" : "Bad");
            // A name made from the address follows it until the technician types a designation.
            if (!designationEdited && !Closed && current != null &&!System.Text.RegularExpressions.Regex.IsMatch(current.Name, "^[A-Z]{2,3}-\\d{3}-.+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                SuggestDesignation(ip);
            UpdatePreview();
        }

        async void SyncDatabase()
        {
            if (syncing || running) return;
            syncing = true;
            syncNow.IsEnabled = apply.IsEnabled = false;
            status.Note(Glyph.More, L.T("Подключение к облаку…"));
            bool entered = false;
            try
            {
                await AutoSync.Enter();
                entered = true;
                Window owner = Window.GetWindow(this);
                CloudClient client = await CloudConnect.Connect(owner);
                if (client == null) status.Show(Severity.Warning, Glyph.Info, L.T("Синхронизация отменена: ключ не введён."));
                else
                {
                    var sync = new CloudSync(AppPaths.Root, client, new SyncQuestions(owner, text => status.Note(Glyph.More, text)));
                    SyncCounts c = await Task.Run(() => sync.Run());
                    AutoSync.Done(c);
                    if (c.Errors.Count == 0) status.Show(Severity.Success, Glyph.Check, L.T("База синхронизирована: получено новых ") + c.ReceivedNew + L.T(", обновлено ") + c.ReceivedUpdated + L.T(". Адрес выбран заново."));
                    else status.Show(Severity.Warning, Glyph.Warning, L.T("Синхронизация завершена с ошибками (") + c.Errors.Count + "): " + c.Errors[0]);
                }
            }
            catch (Exception e) { status.Show(Severity.Error, Glyph.Warning, L.T("Синхронизация не завершена: ") + e.Message); }
            finally
            {
                if (entered) AutoSync.Leave();
                syncing = false;
                syncNow.IsEnabled = true;
            }
            if (operation == "Join" && !running) { await LoadJoinData(); SuggestNumber(); }
            UpdatePreview();
        }

        // A synchronization ended in the background: the addresses the colleagues took meanwhile. What the technician
        // has filled in stays, only an address that turned out to be taken is replaced with the next free one.
        public async void Synced()
        {
            if (!IsVisible || operation != "Join" || running || syncing) return;
            ShowSyncInfo();
            if (profiles == null) return;
            if (profiles.Missing) { await LoadJoinData(); SuggestNumber(); UpdatePreview(); return; }
            string dataPath = AppPaths.Data;
            NetworkProfiles known = profiles;
            AddressBook fresh;
            try { fresh = await Task.Run(() => AddressBook.ForThisComputer(dataPath, known)); }
            catch (Exception) { return; }
            if (operation != "Join" || running || syncing || !ReferenceEquals(known, profiles)) return;
            string planned = PlannedAddress();
            bool wasFree = planned != null && book.Owner(planned) == null;
            book = fresh;
            SuggestNumber();
            if (wasFree && book.Owner(planned) != null) PickFree(-1); else AddressChanged();
        }

        // ---------- name, apply ----------

        string Prefix { get { return operation == "Leave" ? policy.InternetPrefix : Remote ? policy.RemotePrefix : domainNet.IsChecked == true || operation != "Rename" ? policy.DomainPrefix : policy.InternetPrefix; } }

        string FullName { get { return Prefix + "-" + policy.UnitCode + "-" + (Remote ? ComputerNaming.RemoteEnding(number.Text, designation.Text) : ComputerNaming.Designation(designation.Text)); } }

        bool Renames { get { return operation != "Leave" || renameOnLeave.IsChecked == true; } }

        void UpdatePreview()
        {
            if (operation == null) return;
            // the rename before a join does not contact the domain
            form.Show(domainAccount, (operation == "Join" && !RenamesFirst) || (operation == "Rename" && current != null && current.PartOfDomain && !SameName && !Rejoins));
            form.Show(localAccount, operation == "Leave" || Rejoins);
            UpdateRemoteNote();
            if (operation == "Rename") LabelApply();
            string issue = null;
            if (Renames)
            {
                string name = FullName;
                issue = ComputerNaming.Issue(name, Prefix, policy);
                int n = Remote ? ComputerNaming.RemoteNumber(name, policy) : 0;
                string sameNumber = n > 0 ? book.Names.Find(x => ComputerNaming.RemoteNumber(x, policy) == n) : null;
                preview.Text = name + (issue != null ? "   — " + issue : RenamesFirst ? L.T("   — сначала переименование и перезагрузка, затем ввод в домен") :
                    Rejoins ? L.T("   — вывод из домена, перезагрузка и повторный ввод") : "") +
                    (sameNumber != null ? L.T("\r\nВ базе этот номер уже у ") + sameNumber : "");
                preview.SetResourceReference(TextBlock.ForegroundProperty, issue != null ? "Bad" : sameNumber != null ? "Warn" : "Accent");
            }
            bool hostOk = Host >= hostMin && Host <= hostMax;
            bool networkReady = operation != "Join" || Closed || profiles.Missing || Office == null ||(SelectedAdapter != null && Segment.HasValue && hostOk);
            apply.IsEnabled = issue == null && !remoteOutside && networkReady && !running && !syncing;
        }

        ComputerChange.NetworkPlan NetworkPlan()
        {
            NetworkProfiles.Location l = Office;
            Adapter a = SelectedAdapter;
            if (operation != "Join" || Closed || profiles.Missing || l == null || a == null || !Segment.HasValue) return null;
            return new ComputerChange.NetworkPlan
            {
                AdapterIndex = a.Index, AdapterName = a.Name, AdapterGuid = a.Guid, Ip = PlannedAddress(), Mask = l.SubnetMask,
                PrefixLength = l.PrefixLength, Gateway = profiles.Gateway(l, Segment.Value), Dns = new List<string>(l.DnsServers),
            };
        }

        // Everything typed and chosen, for the copy started with administrator rights.
        JsonObject FormData()
        {
            var o = new JsonObject();
            o["page"] = key;
            o["operation"] = operation;
            o["domain"] = JoinDomain;
            o["designation"] = designation.Text;
            o["number"] = number.Text;
            o["network"] = Prefix;
            o["renameOnLeave"] = renameOnLeave.IsChecked == true;
            o["dhcpOnLeave"] = dhcpOnLeave.IsChecked == true;
            // the passwords go over the local pipe to the copy with administrator rights only, never to a file
            o["localUser"] = localAccount.User;
            o["localPassword"] = localAccount.Password;
            o["domainUser"] = domainAccount.User;
            o["domainPassword"] = domainAccount.Password;
            Adapter a = SelectedAdapter;
            o["adapter"] = a != null ? a.Guid : null;
            o["office"] = Office != null ? Office.Name : office.SelectedItem != null ? KeepNetwork : null;
            o["segment"] = Segment.HasValue ? (object)Segment.Value : null;
            o["host"] = Host;
            return o;
        }

        // What to go on with after the restart: the choices for the join, without accounts and passwords.
        JsonObject JoinPlan()
        {
            JsonObject form = FormData(), plan = new JsonObject();
            plan["name"] = FullName;
            foreach (string field in new[] { "domain", "network", "designation", "number", "adapter", "office", "segment", "host" }) plan[field] = form[field];
            return plan;
        }

        // The same for leaving under a new name: the page for joining chooses adapter, building and address by itself
        // (an office address the adapter already has stays).
        JsonObject RejoinPlan()
        {
            JsonObject plan = new JsonObject();
            plan["name"] = FullName;
            plan["domain"] = policy.KnownDomain(current.Domain);
            plan["network"] = Prefix;
            plan["designation"] = designation.Text;
            plan["number"] = number.Text;
            return plan;
        }

        // Joining under a new name: the rename and the restart come first.
        bool RenamesFirst { get { return operation == "Join" && current != null && !string.Equals(current.Name, FullName, StringComparison.OrdinalIgnoreCase); } }

        // Puts a handed-over or remembered form back.
        void Fill(JsonObject o)
        {
            filling = true;
            if (operation == "Join" && policy.KnownDomain(o.Text("domain")) != null)
            {
                closedDomain.IsChecked = policy.IsClosed(o.Text("domain"));
                mainDomain.IsChecked = closedDomain.IsChecked != true;
                accountDomain = policy.KnownDomain(AccountDomain);
                LabelApply();
            }
            if (operation != "Leave" && o.Text("network") != null) NetworkButton(o.Text("network")).IsChecked = true;
            if (o["renameOnLeave"] is bool) renameOnLeave.IsChecked = (bool)o["renameOnLeave"];
            if (o["dhcpOnLeave"] is bool) dhcpOnLeave.IsChecked = (bool)o["dhcpOnLeave"];
            designation.Text = o.Text("designation") ?? "";
            if (o.Text("number") != null) { number.Text = o.Text("number"); numberEdited = true; }
            // the form remembered for after the restart has no accounts
            if (o.Text("localUser") != null) localAccount.Set(o.Text("localUser"), o.Text("localPassword"));
            if (o.Text("domainUser") != null) domainAccount.Set(o.Text("domainUser"), o.Text("domainPassword"));
            else { accountDomain = null; LoadAccount(); }
            filling = false;
            designationEdited = true;
            if (operation == "Join" && !Closed && !profiles.Missing)
            {
                foreach (Choice i in lanAdapter.Items)
                    if (((Adapter)i.Value).Guid == o.Text("adapter")) { filling = true; lanAdapter.SelectedItem = i; filling = false; }
                string officeName = o.Text("office");
                if (officeName == KeepNetwork)
                {
                    filling = true;
                    foreach (Choice i in office.Items) if (KeepNetwork.Equals(i.Value)) office.SelectedItem = i;
                    filling = false;
                }
                else
                {
                    NetworkProfiles.Location l = profiles.Locations.Find(x => x.Name == officeName);
                    int seg;
                    if (l != null && int.TryParse(o.Text("segment"), out seg)) SelectOffice(l, seg);
                    int last;
                    if (int.TryParse(o.Text("host"), out last)) SetHost(last);
                }
            }
            UpdateRows();
        }

        async void Apply(bool confirmed)
        {
            ComputerState s = current;
            Window owner = Window.GetWindow(this);
            bool renameFirst = RenamesFirst;
            bool rejoin = Rejoins;
            string change = renameFirst ? "Rename" : rejoin ? "Leave" : operation;
            bool needsDomain = change == "Join" || (change == "Rename" && s.PartOfDomain && !SameName);
            if (!confirmed && needsDomain && !policy.IsClosed(AccountDomain) && !await WifiOff(owner)) return;
            // a password not typed yet: the dialog of Windows now
            if (change == "Leave" && (!localAccount.HasPassword || localAccount.User.Length == 0) && !localAccount.Ask()) return;
            if (needsDomain && (!domainAccount.HasPassword || domainAccount.User.Length == 0) && !domainAccount.Ask()) return;
            if (change == "Leave" && localAccount.User.Length == 0) { status.Show(Severity.Error, Glyph.Warning, L.T("Укажите локального администратора: доменные профили не преобразуются в локальные.")); return; }
            if (needsDomain && domainAccount.User.Length == 0) { status.Show(Severity.Error, Glyph.Warning, L.T("Укажите доменную учётную запись с правом выполнения операции.")); return; }
            if (needsDomain) DomainAccount.Save(AccountDomain, domainAccount.User);
            var r = new ComputerChange.Request
            {
                Operation = change,
                Name = operation == "Leave" && renameOnLeave.IsChecked != true ? s.Name : FullName,
                Domain = change == "Join" ? JoinDomain : null,
                LocalUser = localAccount.User, LocalPassword = localAccount.Password ?? "",
                DomainUser = domainAccount.User, DomainPassword = domainAccount.Password ?? "",
                Network = renameFirst ? null : NetworkPlan(),
                JoinAfterRestart = renameFirst ? JoinPlan() : rejoin ? RejoinPlan() : null,
            };
            if ((operation == "Leave" && dhcpOnLeave.IsChecked == true) || (Closed && !renameFirst)) r.DhcpAdapters = new List<Adapter>(staticAdapters);
            bool toRemote = Remote && operation == "Rename" && !rejoin;   // after joining again the user signs in over the local network first
            if (toRemote)
            {
                r.RemoteDnsAdapters = new List<Adapter>(wifiToSet);
                r.DhcpAdapters = new List<Adapter>(staticAdapters);
            }
            bool networkOnly = toRemote && SameName && r.RemoteDnsAdapters.Count + r.DhcpAdapters.Count > 0;
            string targetDomain = change == "Join" ? JoinDomain : change == "Leave" ? policy.WorkgroupName : s.Domain;
            if (!confirmed)
            {
                string action = networkOnly ? L.T("Настройка сети для удалённого доступа") : renameFirst ? L.T("Ввод в домен, шаг 1 из 2: переименование") : rejoin ? L.T("Смена имени, шаг 1 из 2: вывод из домена") : operation == "Rename" ? L.T("Переименование") : operation == "Join" ? L.T("Ввод в домен") : L.T("Вывод из домена");
                string question = action + L.T("\n\nИмя: ") + s.Name + " → " + r.Name + L.T("\nДомен / рабочая группа: ") + s.Domain + " → " + targetDomain;
                if (r.Network != null)
                {
                    string addressOwner = book.Owner(r.Network.Ip);
                    question += L.T("\nСеть: «") + r.Network.AdapterName + "» → " + r.Network.Ip + "/" + r.Network.PrefixLength + L.T(", шлюз ") + r.Network.Gateway +
                        (r.Network.Dns.Count > 0 ? ", DNS " + string.Join(", ", r.Network.Dns) : "") +
                        (addressOwner != null ? L.T("\nВнимание: в базе этот адрес у ") + addressOwner + "." : "");
                }
                else if (Closed && !renameFirst && r.DhcpAdapters.Count == 0) question += L.T("\nСеть: уже по DHCP, адрес выдаёт DHCP закрытой сети");
                if (r.DhcpAdapters.Count > 0)
                {
                    var names = new List<string>();
                    foreach (Adapter a in r.DhcpAdapters) names.Add(a.Name);
                    question += L.T("\nСеть: ") + string.Join(", ", names) + L.T(" → автоматически (DHCP)");
                }
                if (r.RemoteDnsAdapters.Count > 0)
                    question += L.T("\nСеть: ") + string.Join(", ", r.RemoteDnsAdapters.ConvertAll(a => a.Name)) + " → DNS " + string.Join(", ", policy.RemoteDns);
                if (operation == "Leave") question += L.T("\n\nДоменная учётная запись не нужна: объект компьютера в домене останется как есть.");
                if (rejoin) question += L.T("\n\nВ этом домене имя не меняется, поэтому компьютер выйдет из него сразу с новым именем. После перезагрузки войдите как ") + localAccount.User +
                    L.T(" (доменные учётные записи работать не будут) и откройте раздел «Домен»: форма ввода будет заполнена. Для ввода понадобится доменная учётная запись.");
                else if (renameFirst) question += L.T("\n\nWindows примет новое имя только после перезагрузки. После неё войдите в Windows: программа откроется сама и продолжит ввод в домен ") + JoinDomain + ".";
                else if (!networkOnly) question += L.T("\n\nПотребуется перезагрузка. Новое состояние будет проверено при следующем открытии раздела.");
                if (!Dialog.Ask(owner, question, L.T("Применить изменения"), L.T("Назад"), Severity.Warning, Title)) return;
            }

            // Viewing and filling the form does not need UAC. Ask only after the user has confirmed a real change;
            // the new copy gets the whole form and goes on by itself.
            if (!PowerShell.IsAdministrator()) { if (RestartAsAdministrator != null) RestartAsAdministrator(key, FormData()); return; }

            AutoSync.Held = running = true;
            apply.IsEnabled = syncNow.IsEnabled = false;
            status.Note(Glyph.More, L.T("Выполнение…"));
            r.Progress = text => Dispatcher.BeginInvoke(new Action(() => status.Note(Glyph.More, text)));
            string dataPath = AppPaths.Data;
            ComputerPolicy p = policy;
            bool refresh = true;
            string rejected = null;   // why the domain refused the account
            try
            {
                bool changed = await Task.Run(() =>
                {
                    if (r.Operation != "Leave" || r.Name != s.Name) ComputerChange.AssertInventoryReady(dataPath);
                    return ComputerChange.Apply(r, p);
                });
                if (!changed && networkOnly)
                {
                    bool kept = false;
                    var now = new Collection.Expected { Hostname = s.Name, OldIps = new List<string>(staticIps) };
                    string text = await Task.Run(() => RecordUpdate.Save(now, out kept));
                    bool good = kept && r.Warnings.Count == 0;
                    status.Show(good ? Severity.Success : Severity.Warning, good ? Glyph.Check : Glyph.Warning,
                        (r.Warnings.Count == 0 ? L.T("Сеть настроена для удалённого доступа, перезагрузка не нужна.") : string.Join("\r\n", r.Warnings)) + "\r\n" + text);
                    return;
                }
                if (!changed) { status.Show(Severity.Success, Glyph.Check, L.T("Компьютер уже имеет это имя. Изменения не требуются.")); return; }
                // The record gets the values that will be there after the restart: name, domain, address.
                status.Note(Glyph.More, L.T("Обновление записи в локальной базе…"));
                var expected = new Collection.Expected { Hostname = r.Name };
                if (r.Operation != "Rename") { expected.PartOfDomain = r.Operation == "Join"; expected.Domain = targetDomain; }
                if (r.Network != null) { expected.SetIp = true; expected.Ip = r.Network.Ip; }
                if (r.DhcpAdapters.Count > 0) expected.OldIps = new List<string>(staticIps);
                bool twoSteps = renameFirst || rejoin;
                bool reopens = twoSteps && (!rejoin || RunAfterRestart.SessionUserIsLocal()) && RunAfterRestart.Set("domain");
                bool saved = false;
                string note = await Task.Run(() => RecordUpdate.Save(expected, out saved));
                if (!saved) r.Warnings.Add(note);
                status.Show(r.Warnings.Count > 0 ? Severity.Warning : Severity.Success, r.Warnings.Count > 0 ? Glyph.Warning : Glyph.Check,
                    L.T("Windows подтвердила команду. Ожидаемое имя: ") + r.Name + L.T("; домен / группа: ") + targetDomain +
                    (r.Network != null ? L.T("; адрес ") + r.Network.Ip : "") +
                    (!twoSteps ? L.T(".\r\nПосле перезагрузки откройте этот раздел для проверки: запись в базе обновится ещё раз уже по факту.")
                        : reopens ? L.T(".\r\nПосле перезагрузки программа откроется сама и продолжит ввод в домен.")
                        : L.T(".\r\nПосле перезагрузки откройте раздел «Домен», чтобы продолжить ввод в домен.")) +
                    (saved ? "\r\n" + note : "") + (r.Warnings.Count > 0 ? "\r\n" + string.Join("\r\n", r.Warnings) : ""));
                string restart = !twoSteps ? L.T("Для завершения нужна перезагрузка компьютера.")
                    : reopens ? L.T("Для продолжения нужна перезагрузка компьютера. После неё программа откроется сама и продолжит ввод в домен.")
                    : L.T("Для продолжения нужна перезагрузка компьютера. После неё откройте в программе раздел «Домен».");
                if (Dialog.Ask(owner, restart, L.T("Перезагрузить сейчас"), L.T("Позже"), Severity.Info, Title)) RestartComputer();
            }
            catch (Exception e)
            {
                if (e is ComputerChange.AccountException)
                {
                    refresh = false;   // the form stays for another account
                    rejected = e.Message;
                    status.Show(Severity.Error, Glyph.Warning, L.T("Домен не принял учётную запись ") + r.DomainUser + ": " + rejected + L.T(".\r\nИмя и домен компьютера не изменены, перезагрузка не нужна."));
                    return;
                }
                // Windows found the new address in use: remember it and offer the next free one.
                if (e is ComputerChange.AddressInUseException)
                {
                    takenInNetwork.Add(r.Network.Ip);
                    refresh = false;
                    PickFree(Host);
                }
                status.Show(Severity.Error, Glyph.Warning, e.Message + L.T("\r\nЕсли команда Windows уже запускалась, результат может быть частичным. Перезагрузите компьютер и откройте раздел для проверки."));
            }
            finally
            {
                r.LocalPassword = r.DomainPassword = null;
                localAccount.ClearPassword();
                domainAccount.ClearPassword();
                AutoSync.Held = running = false;
                syncNow.IsEnabled = true;
                if (refresh) Refresh(false); else UpdatePreview();
                // after this method: the page is free again by then
                if (rejected != null) Dispatcher.BeginInvoke(new Action(() => OfferAnotherAccount(rejected)));
            }
        }

        // The domain is reached over the local network, which does not work while WiFi is connected.
        // False: the user goes to turn it off and applies the form again.
        async Task<bool> WifiOff(Window owner)
        {
            string wifi = null;
            apply.IsEnabled = false;   // no second click meanwhile
            try { wifi = await Task.Run(() => WifiConflict.Connected(Adapter.List())); }
            catch (Exception) { }
            finally { UpdatePreview(); }
            if (wifi == null) return true;
            int answer = Dialog.Choose(owner, Title, L.T("Подключён WiFi: «") + wifi + L.T("». Пока он работает, локальная сеть ГУ не работает и домен может быть недоступен.\n\nВыключите WiFi и повторите."),
                Severity.Warning, L.T("Открыть параметры WiFi"), L.T("Продолжить с WiFi"), L.T("Отмена"));
            if (answer == 0) WifiSettings.Open();
            return answer == 1;
        }

        void OfferAnotherAccount(string reason)
        {
            string user = domainAccount.User;
            int answer = Dialog.Choose(Window.GetWindow(this), Title, L.T("Домен не принял учётную запись ") + user + ":\n" + reason + ".\n\n" +
                L.T("Имя и домен компьютера не изменены. Попробовать с другой учётной записью?"), Severity.Warning,
                L.T("Другая учётная запись"), L.T("Ввести пароль ещё раз"), L.T("Отмена"));
            if (answer != 0 && answer != 1) return;
            if (answer == 0) domainAccount.Set("", null);   // an empty dialog
            if (domainAccount.Ask()) Apply(true);
            else domainAccount.Set(user, null);
        }

        void RestartComputer()
        {
            try { ComputerChange.Restart(); }
            catch (Exception e) { Dialog.Show(Window.GetWindow(this), L.T("Не удалось перезагрузить компьютер: ") + e.Message); }
        }
    }
}
