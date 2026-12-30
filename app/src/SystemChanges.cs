using System;
using System.Collections.Generic;
using System.DirectoryServices.AccountManagement;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace CompInfo
{
    // Static IPv4 or DHCP on a wired adapter.
    public static class LanSetup
    {
        // Wired hardware adapters: the usual "Ethernet" first, disabled ones last.
        public static List<Adapter> WiredAdapters()
        {
            List<Adapter> result = new List<Adapter>();
            foreach (Adapter a in Adapter.List()) if (a.Hardware && a.Wired) result.Add(a);
            result.Sort(delegate (Adapter x, Adapter y)
            {
                int c = Priority(x).CompareTo(Priority(y));
                if (c == 0) c = (x.Status == "Disabled").CompareTo(y.Status == "Disabled");
                if (c == 0) c = string.Compare(x.Name, y.Name, StringComparison.CurrentCultureIgnoreCase);
                return c;
            });
            return result;
        }

        // Built-in and USB WiFi adapters.
        public static List<Adapter> WifiAdapters()
        {
            List<Adapter> result = new List<Adapter>();
            foreach (Adapter a in Adapter.List()) if (a.Hardware && a.Wifi) result.Add(a);
            return result;
        }

        static int Priority(Adapter a)
        {
            if (string.Equals(a.Name, "Ethernet", StringComparison.OrdinalIgnoreCase)) return 0;
            return 1;
        }

        public static string StatusText(Adapter a, out bool good, out bool bad)
        {
            good = bad = false;
            switch (a.Status)
            {
                case "Disabled": bad = true; return L.T("отключён — будет включён");
                case "Up": good = true; return L.T("включён");
                case "Disconnected": return L.T("включён, нет подключения");
                default: return a.Status;
            }
        }

        // Same commands as Invoke-NetworkConfiguration of the console version.
        public static string Script(int index, bool dhcp, string ip, int prefixLength, string gateway, IList<string> dns)
        {
            StringBuilder s = new StringBuilder();
            s.Append("$index = " + index + "\n");
            s.Append("try { $adapter = Get-NetAdapter -InterfaceIndex $index -ErrorAction Stop } catch { throw \"Не удалось получить адаптер с индексом ${index}: $($_.Exception.Message)\" }\n");
            s.Append("if ($adapter.Status -eq 'Disabled') {\n" +
                     "  try { $adapter | Enable-NetAdapter -Confirm:$false -ErrorAction Stop } catch { throw \"Не удалось включить адаптер '$($adapter.Name)': $($_.Exception.Message)\" }\n}\n");
            if (dhcp)
            {
                s.Append("try {\n" +
                    "  foreach ($store in @('PersistentStore', 'ActiveStore')) {\n" +
                    "    Get-NetRoute -PolicyStore $store -ErrorAction Stop | Where-Object { $_.InterfaceIndex -eq $index -and $_.AddressFamily -eq 'IPv4' -and $_.DestinationPrefix -eq '0.0.0.0/0' -and $_.Protocol -eq 'NetMgmt' } | Remove-NetRoute -Confirm:$false -ErrorAction Stop\n" +
                    "    Get-NetIPAddress -PolicyStore $store -ErrorAction Stop | Where-Object { $_.InterfaceIndex -eq $index -and $_.AddressFamily -eq 'IPv4' -and $_.PrefixOrigin -eq 'Manual' } | Remove-NetIPAddress -Confirm:$false -ErrorAction Stop\n" +
                    "  }\n" +
                    "  Set-NetIPInterface -InterfaceIndex $index -AddressFamily IPv4 -Dhcp Enabled -ErrorAction Stop\n" +
                    "  Set-DnsClientServerAddress -InterfaceIndex $index -ResetServerAddresses -ErrorAction Stop\n" +
                    "} catch { throw \"Не удалось полностью включить автоматическую настройку адаптера '$($adapter.Name)': $($_.Exception.Message)\" }\n");
                return s.ToString();
            }
            List<string> quoted = new List<string>();
            foreach (string d in dns) quoted.Add(PowerShell.Quote(d));
            s.Append("$ip = " + PowerShell.Quote(ip) + "; $prefix = " + prefixLength + "; $gateway = " + PowerShell.Quote(gateway) + "; $dns = @(" + string.Join(", ", quoted) + ")\n");
            // netsh, not Set-NetIPInterface + New-NetIPAddress: on an adapter without a cable
            // Set-NetIPInterface switches DHCP off only until reboot, and New-NetIPAddress then refuses with
            // "Inconsistent parameters PolicyStore PersistentStore and Dhcp Enabled". netsh switches DHCP off,
            // replaces previous addresses and gateways and stores the result permanently.
            s.Append("$netshOutput = netsh interface ipv4 set address \"name=$index\" source=static \"address=$ip/$prefix\" \"gateway=$gateway\" gwmetric=256\n" +
                     "if ($LASTEXITCODE -ne 0) { throw \"Не удалось назначить адрес $ip/$prefix и шлюз $gateway адаптеру '$($adapter.Name)': $((@($netshOutput) -join ' ').Trim())\" }\n");
            s.Append("try { Set-DnsClientServerAddress -InterfaceIndex $index -ServerAddresses $dns -ErrorAction Stop }\n" +
                     "catch { throw \"IP-адрес назначен, но не удалось установить DNS $($dns -join ', '): $($_.Exception.Message)\" }\n");
            return s.ToString();
        }

        public static void Apply(int index, bool dhcp, string ip, int prefixLength, string gateway, IList<string> dns)
        {
            PowerShell.Run(Script(index, dhcp, ip, prefixLength, gateway, dns), null, !PowerShell.IsAdministrator());
        }

        // DNS servers alone: the address and the gateway stay as they are. An adapter just enabled may need a moment.
        public static string DnsScript(int index, IList<string> dns)
        {
            List<string> quoted = new List<string>();
            foreach (string d in dns) quoted.Add(PowerShell.Quote(d));
            return "$index = " + index + "; $dns = @(" + string.Join(", ", quoted) + ")\n" +
                "$adapter = Get-NetAdapter -InterfaceIndex $index -ErrorAction Stop\n" +
                "$tries = 1\n" +
                "if ($adapter.Status -eq 'Disabled') { $adapter | Enable-NetAdapter -Confirm:$false -ErrorAction Stop; $tries = 10 }\n" +
                "for ($i = 1; ; $i++) {\n" +
                "  try { Set-DnsClientServerAddress -InterfaceIndex $index -ServerAddresses $dns -ErrorAction Stop; break }\n" +
                "  catch { if ($i -ge $tries) { throw \"Не удалось установить DNS $($dns -join ', ') на адаптере '$($adapter.Name)': $($_.Exception.Message)\" }; Start-Sleep -Milliseconds 500 }\n" +
                "}\n";
        }

        // The adapter has exactly these DNS servers, set by hand.
        public static bool HasDns(State s, IList<string> dns)
        {
            if (s == null || !s.DnsManual || s.Dns.Count != dns.Count) return false;
            for (int i = 0; i < dns.Count; i++) if (s.Dns[i] != dns[i]) return false;
            return true;
        }

        // Configured IPv4 settings of an adapter.
        public class State
        {
            public bool Dhcp;
            public string Ip = "", Mask = "", Gateway = "";
            public List<string> Dns = new List<string>();
            public bool DnsManual;
        }

        // Read from the TCP/IP settings in the registry rather than the live addresses: a static address set
        // on an adapter without a cable is shown too, as is DHCP without a lease yet.
        public static State Read(string guid)
        {
            State s = new State();
            if (string.IsNullOrEmpty(guid)) return null;
            using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (RegistryKey key = hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + guid))
            {
                if (key == null) return null;
                s.Dhcp = Convert.ToInt32(key.GetValue("EnableDHCP", 0)) != 0;
                s.Ip = FirstAddress(key, s.Dhcp ? "DhcpIPAddress" : "IPAddress");
                s.Mask = FirstAddress(key, s.Dhcp ? "DhcpSubnetMask" : "SubnetMask");
                s.Gateway = FirstAddress(key, s.Dhcp ? "DhcpDefaultGateway" : "DefaultGateway");
                s.Dns = Addresses(key, "NameServer");
                s.DnsManual = s.Dns.Count > 0;
                if (!s.DnsManual && s.Dhcp) s.Dns = Addresses(key, "DhcpNameServer");
            }
            return s;
        }

        // REG_SZ or REG_MULTI_SZ, entries separated by commas or spaces; 0.0.0.0 means "not set".
        static List<string> Addresses(RegistryKey key, string name)
        {
            List<string> result = new List<string>();
            object value = key.GetValue(name);
            string[] parts = value is string[] ? (string[])value : new[] { Convert.ToString(value ?? "") };
            foreach (string part in parts)
                foreach (string address in part.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries))
                    if (address != "0.0.0.0" && !result.Contains(address)) result.Add(address);
            return result;
        }

        static string FirstAddress(RegistryKey key, string name)
        {
            List<string> all = Addresses(key, name);
            return all.Count > 0 ? all[0] : "";
        }

        // Network adapters with a static IPv4 address or hand-set DNS: after leaving the domain they go back to DHCP.
        public static List<Adapter> StaticAdapters(out List<State> states)
        {
            List<Adapter> result = new List<Adapter>();
            states = new List<State>();
            foreach (Adapter a in Adapter.List())
            {
                if (!a.Hardware) continue;
                State s = Read(a.Guid);
                if (s == null || (s.Dhcp && !s.DnsManual)) continue;
                result.Add(a);
                states.Add(s);
            }
            return result;
        }

        // The adapter already has exactly these static settings.
        public static bool Configured(State s, string ip, string mask, string gateway, IList<string> dns)
        {
            if (s == null || s.Dhcp || s.Ip != ip || s.Mask != mask || s.Gateway != gateway || s.Dns.Count != dns.Count) return false;
            for (int i = 0; i < dns.Count; i++) if (s.Dns[i] != dns[i]) return false;
            return true;
        }

        // Windows checks a new static address for duplicates (Tentative → Preferred or Duplicate).
        // Waits up to the timeout; returns the last state: 4 Preferred, 2 Duplicate, 1 Tentative, 0 not seen.
        public static int WaitForAddress(int index, string ip, int milliseconds)
        {
            int state = 0;
            DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (true)
            {
                state = 0;
                foreach (Dictionary<string, object> row in Wmi.Query(Wmi.Net, "SELECT IPAddress, AddressState FROM MSFT_NetIPAddress WHERE AddressFamily=2 AND InterfaceIndex=" + index))
                    if (Wmi.Str(row, "IPAddress") == ip) state = (int)Wmi.Num(row, "AddressState");
                if (state == 4 || state == 2 || DateTime.UtcNow >= end) return state;
                System.Threading.Thread.Sleep(500);
            }
        }
    }

    // The local network of the offices does not work while WiFi is connected: the user has to turn WiFi off. A WiFi that is on
    // without a connection does no harm, and Windows does not tell it from one turned off.
    public static class WifiConflict
    {
        // Name of the connected WiFi adapter, or null.
        public static string Connected(IEnumerable<Adapter> adapters)
        {
            foreach (Adapter a in adapters) if (a.Hardware && a.Wifi && a.Status == "Up") return a.Name;
            return null;
        }

        // The same, but only when a cable with an office address is connected too: elsewhere WiFi is in nobody's way.
        public static string WithOffice(ICollection<Adapter> adapters, NetworkProfiles profiles, Func<Adapter, string> address)
        {
            string wifi = Connected(adapters);
            if (wifi == null) return null;
            foreach (Adapter a in adapters)
                if (a.Hardware && a.Wired && !a.Wifi && a.Status == "Up" && profiles.IsOfficeAddress(address(a))) return wifi;
            return null;
        }

        // Now, on this computer. Runs on a worker thread (WMI).
        public static string Read(NetworkProfiles profiles)
        {
            return WithOffice(Adapter.List(), profiles, delegate (Adapter a) { LanSetup.State s = LanSetup.Read(a.Guid); return s == null ? null : s.Ip; });
        }
    }

    // Naming rules of the unit.
    public class ComputerPolicy
    {
        public string UnitCode = "042";
        public string DomainName = "gu.gvardia.mvs";
        // The closed network: addresses come from its DHCP, so joining it sets no address, only the domain.
        public string ClosedDomainName = "mosi.gvardia.mvs";
        public string WorkgroupName = "WORKGROUP";
        public string InternetPrefix = "IF";
        public string DomainPrefix = "FR";
        // EIF = External, Ivano-Frankivsk. Remote access to СЕД/MIA: a computer of the domain that reaches the local network by VPN over the internet. It joins
        // in the local network, with an address of an office; before it goes to its user the static addresses are dropped
        // and WiFi gets public DNS servers, so that the provider cannot filter the names (the network manual).
        // Its names have to pass the host name check for the VPN: EIF-042-001-ABC, a number in the unit and three letters of
        // the surname. The check refuses a whole surname and the prefix ENH of the network manual.
        public string RemotePrefix = "EIF";
        public string OldRemotePrefix = "ENH";   // names given before: still remote access, a new name gets the prefix above
        public string[] RemoteDns = { "1.1.1.1", "8.8.8.8" };

        // Addresses of the internet provider ОКП in the unit (the user's guess of 30.12.2026).
        public string ProviderNetwork = "10.100.";

        // Names a member of the domain may have.
        public bool ForDomain(string prefix) { return prefix == DomainPrefix || prefix == RemotePrefix; }

        // The network type of a name; the internet when it has none of the prefixes.
        public string PrefixOf(string name)
        {
            foreach (string prefix in new[] { DomainPrefix, RemotePrefix })
                if ((name ?? "").StartsWith(prefix + "-", StringComparison.OrdinalIgnoreCase)) return prefix;
            if ((name ?? "").StartsWith(OldRemotePrefix + "-", StringComparison.OrdinalIgnoreCase)) return RemotePrefix;
            return InternetPrefix;
        }

        public static string NoDomain { get { return L.T("Домен не задан: синхронизируйтесь с облаком, чтобы загрузить профили сети (в веб-интерфейсе — страница «Сеть», поле «Домен»)."); } }

        public static ComputerPolicy Load()
        {
            return new ComputerPolicy();
        }

        // The domains a computer of the unit may be in: the main one first.
        public List<string> Domains
        {
            get
            {
                List<string> list = new List<string>();
                if (!string.IsNullOrEmpty(DomainName)) list.Add(DomainName);
                if (!string.IsNullOrEmpty(ClosedDomainName)) list.Add(ClosedDomainName);
                return list;
            }
        }

        // The name of the unit's domain as Windows gives it (any case, with or without the final dot), or null.
        public string KnownDomain(string domain)
        {
            string d = (domain ?? "").Trim().TrimEnd('.');
            foreach (string known in Domains) if (string.Equals(d, known, StringComparison.OrdinalIgnoreCase)) return known;
            return null;
        }

        public bool IsClosed(string domain)
        {
            return !string.IsNullOrEmpty(ClosedDomainName) && KnownDomain(domain) == ClosedDomainName;
        }
    }

    // A short coloured mark after a value of the record: what the value means.
    public class ValueMark
    {
        public string Text, Tip;
        public string Kind;   // Good, Info, Warn, Bad or Muted: the Tag of the style Pill

        static ValueMark Of(string kind, string text, string tip) { return new ValueMark { Kind = kind, Text = text, Tip = tip }; }

        // The marks of a field of a record: the same on «Сбор информации» and in the card of the database.
        public static List<ValueMark> ForField(JsonObject record, string field, NetworkProfiles profiles, ComputerPolicy p)
        {
            List<ValueMark> marks = new List<ValueMark>();
            string value = record.Text(field);
            if (field == "domain") marks.Add(Membership(record["partOfDomain"]));
            if (field == "hostname") marks.Add(Name(value, record["partOfDomain"], record.Text("domain"), p));
            if (field == "ip") marks.Add(Address(value, profiles, p));
            if (field == "windows") { marks.Add(Windows(value)); marks.Add(Edition(value)); }
            marks.RemoveAll(delegate (ValueMark m) { return m == null; });
            return marks;
        }

        public static ValueMark Membership(object partOfDomain)
        {
            return !(partOfDomain is bool) ? null : (bool)partOfDomain ? Of("Good", L.T("в домене"), null) : Of("Info", L.T("рабочая группа"), null);
        }

        // What the computer is for by its name, or what is wrong: not a name of the unit, or one that does not fit the domain.
        public static ValueMark Name(string name, object partOfDomain, string domain, ComputerPolicy p)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string prefix = p.PrefixOf(name);
            string issue = ComputerNaming.Issue(name.ToUpperInvariant(), prefix, p);
            if (issue != null) return Of("Warn", L.T("не по правилам"), issue);
            if (partOfDomain is bool && (bool)partOfDomain != p.ForDomain(prefix))
                return (bool)partOfDomain
                    ? Of("Warn", prefix + L.T(", но в домене"), L.T("Префикс для интернета, а компьютер состоит в домене. Переименуйте его или выведите из домена."))
                    : Of("Warn", prefix + L.T(", но не в домене"), L.T("Префикс доменной сети, а компьютер в рабочей группе. Введите его в домен или переименуйте."));
            if (prefix == p.InternetPrefix) return Of("Good", L.T("интернет"), null);
            if (prefix == p.RemotePrefix) return Of("Good", L.T("удалённый доступ"), null);
            return Of("Good", p.IsClosed(domain) ? L.T("закрытая сеть") : L.T("сеть GU"), null);
        }

        // The kind of adapter as Windows reports it: the address itself does not tell.
        public static ValueMark Mac(Adapter a)
        {
            if (a == null) return null;
            if (a.Wifi) return Of("Info", "WiFi", a.Description);
            if (!a.Hardware) return Of("Muted", L.T("виртуальный адаптер"), a.Description);
            return a.Wired ? Of("Info", L.T("кабель"), a.Description) : null;
        }

        // Home editions cannot join a domain.
        public static ValueMark Edition(string caption)
        {
            return System.Text.RegularExpressions.Regex.IsMatch(caption ?? "", "Windows.*(\\bHome\\b|Домашн)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                ? Of("Warn", L.T("Home: в домен не ввести"), L.T("Для домена нужна редакция Pro, Enterprise или Education.")) : null;
        }

        // By the name of the system: «Microsoft Windows 11 Pro». Null for servers and what is not recognised; LTSC editions of
        // Windows 10 have support of their own.
        public static ValueMark Windows(string caption)
        {
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(caption ?? "", "Windows (\\d+)");
            if (!m.Success) return null;
            int version = int.Parse(m.Groups[1].Value);
            if (version >= 11) return Of("Good", L.T("актуальная"), null);
            if (version == 10) return caption.Contains("LTSC") ? null
                : Of("Warn", L.T("лучше обновить до 11"), L.T("Обычная поддержка Windows 10 закончилась 14.10.2025."));
            return Of("Bad", L.T("устарела"), L.T("Эта версия Windows больше не получает обновлений безопасности."));
        }

        // The network of an address: an office of the profiles by its name, a private range behind a router, or something else.
        public static ValueMark Address(string address, NetworkProfiles profiles, ComputerPolicy p)
        {
            System.Net.IPAddress parsed;
            if (!System.Net.IPAddress.TryParse(address ?? "", out parsed) || parsed.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return null;
            NetworkProfiles.Location office = profiles.OfficeOf(address);
            if (office != null) return Of("Good", office.Name, L.T("Локальная сеть ГУ, адрес этого корпуса."));
            byte[] o = parsed.GetAddressBytes();
            if ((o[0] == 192 && o[1] == 168) || (o[0] == 172 && o[1] >= 16 && o[1] <= 31))
                return Of("Info", L.T("за роутером (NAT)"), L.T("Частный адрес: скорее всего, его выдал роутер. Это не локальная сеть ГУ."));
            if (address.StartsWith(p.ProviderNetwork, StringComparison.Ordinal))
                return Of("Info", L.T("провайдер ОКП"), L.T("Интернет от провайдера, не локальная сеть ГУ."));
            if (o[0] == 10)
                return profiles.Missing ? null : Of("Muted", L.T("неизвестная сеть"), L.T("Внутренний адрес, которого нет в профилях корпусов."));
            if (o[0] == 100 && o[1] >= 64 && o[1] <= 127)
                return Of("Muted", L.T("VPN или NAT провайдера"), L.T("Диапазон 100.64.0.0/10: такие адреса выдают провайдеры и VPN вроде Tailscale."));
            if (o[0] == 0 || o[0] == 127 || (o[0] == 169 && o[1] == 254) || o[0] >= 224) return null;
            return Of("Warn", L.T("внешний адрес"), L.T("Адрес виден прямо из интернета, без роутера."));
        }
    }

    // Computer name and domain membership.
    public static class ComputerNaming
    {
        // Ukrainian to Latin as the state service does it (dmsu.gov.ua/services/transliteration.html), the same rules as in
        // the project zayavki-ngu (Transliteration.cs), so that a computer name and a login spell a surname alike. Applied one
        // after another to every word in lower case; "^" means "at the start of the word".
        static readonly string[,] Rules =
        {
            { "а", "a" }, { "б", "b" }, { "в", "v" }, { "зг", "zgh" }, { "г", "h" }, { "ґ", "g" }, { "д", "d" }, { "е", "e" },
            { "^є", "ye" }, { "є", "ie" }, { "ж", "zh" }, { "з", "z" }, { "и", "y" }, { "і", "i" }, { "^ї", "yi" }, { "ї", "i" },
            { "^й", "y" }, { "й", "i" }, { "к", "k" }, { "л", "l" }, { "м", "m" }, { "н", "n" }, { "о", "o" }, { "п", "p" },
            { "р", "r" }, { "с", "s" }, { "т", "t" }, { "у", "u" }, { "ф", "f" }, { "х", "kh" }, { "ц", "ts" }, { "ч", "ch" },
            { "ш", "sh" }, { "щ", "shch" }, { "ьо", "io" }, { "ьї", "ii" }, { "ь", "" }, { "^ю", "yu" }, { "ю", "iu" },
            { "^я", "ya" }, { "я", "ia" }, { "’", "" }, { "'", "" }, { "`", "" }, { "ʼ", "" },
            // Russian letters, which the service does not know
            { "ё", "e" }, { "ъ", "" }, { "ы", "y" }, { "э", "e" },
        };

        // Cyrillic to Latin, spaces to hyphens: "отдел 5" -> "OTDEL-5".
        public static string Designation(string text)
        {
            string[] words = Regex.Split((text ?? "").Trim().ToLowerInvariant(), "([-_\\s])");   // the separators stay in the list
            for (int w = 0; w < words.Length; w++)
            {
                string word = words[w];
                for (int i = 0; i < Rules.GetLength(0); i++)
                {
                    string from = Rules[i, 0], to = Rules[i, 1];
                    if (from[0] != '^') word = word.Replace(from, to);
                    else if (word.StartsWith(from.Substring(1), StringComparison.Ordinal)) word = to + word.Substring(from.Length - 1);
                }
                words[w] = word.Length == 1 && char.IsWhiteSpace(word[0]) ? "-" : word;
            }
            return string.Concat(words).ToUpperInvariant();
        }

        // Null when the name is valid, otherwise the reason.
        public static string Issue(string name, string prefix, ComputerPolicy p)
        {
            if (prefix != p.InternetPrefix && prefix != p.DomainPrefix && prefix != p.RemotePrefix) return L.T("Неизвестный тип сети.");
            if (name.Length > 15) return L.T("Полное имя должно содержать не больше 15 символов.");
            string start = Regex.Escape(prefix + "-" + p.UnitCode + "-");
            if (prefix == p.RemotePrefix)
                return Regex.IsMatch(name, "^" + start + "[0-9]{3}-[A-Z]{3}$") ? null
                    : L.T("Нужно имя ") + prefix + "-" + p.UnitCode + L.T("-001-ABC: порядковый номер из трёх цифр и три буквы фамилии.");
            if (!Regex.IsMatch(name, "^" + start + "[A-Z0-9](?:[A-Z0-9-]*[A-Z0-9])?$"))
                return L.T("Нужно имя ") + prefix + "-" + p.UnitCode + L.T("-...: латиница, цифры и дефис; окончание без дефиса по краям.");
            return null;
        }

        // The surname in a designation: its first word of three letters or more ("C004-PET" -> "PET"), otherwise all its letters.
        public static string Surname(string designation)
        {
            string text = Designation(designation);
            Match m = Regex.Match(text, "[A-Z]{3,}");
            return m.Success ? m.Value : Regex.Replace(text, "[^A-Z]", "");
        }

        // The surname in the name of a computer of the unit; empty when there is none: an address or «PC» in its place is no help.
        public static string SurnameOf(string computerName)
        {
            Match m = Regex.Match(computerName ?? "", "^[A-Z]{2,3}-\\d{3}-(.+)$", RegexOptions.IgnoreCase);
            string surname = m.Success ? Surname(m.Groups[1].Value) : "";
            return surname.Length < 3 ? "" : surname;
        }

        // The ending of a name for the remote access: "6", "Петренко" -> "006-PET".
        public static string RemoteEnding(string number, string surname)
        {
            string letters = Surname(surname);
            return (number ?? "").Trim().PadLeft(3, '0') + "-" + letters.Substring(0, Math.Min(3, letters.Length));
        }

        // The number in a name for the remote access, or 0.
        public static int RemoteNumber(string name, ComputerPolicy p)
        {
            Match m = Regex.Match(name ?? "", "^" + Regex.Escape(p.RemotePrefix + "-" + p.UnitCode + "-") + "([0-9]{3})-[A-Z]{3}$", RegexOptions.IgnoreCase);
            return m.Success ? int.Parse(m.Groups[1].Value) : 0;
        }

        // The first number none of these computers has.
        public static int FreeRemoteNumber(IEnumerable<string> names, ComputerPolicy p)
        {
            HashSet<int> taken = new HashSet<int>();
            foreach (string name in names) taken.Add(RemoteNumber(name, p));
            int n = 1;
            while (taken.Contains(n)) n++;
            return n;
        }

        // Generic inventory policy used by the security review: AA-XXX-... or AAA-XXX-....
        public static bool MatchesPolicy(string name)
        {
            return !string.IsNullOrEmpty(name) && name.Length <= 15 &&
                Regex.IsMatch(name, "^[A-Z]{2,3}-[0-9]{3}-[A-Z0-9](?:[A-Z0-9-]*[A-Z0-9])?$");
        }

        public static string Suggested(string currentName, string prefix, ComputerPolicy p, string designation, string ip)
        {
            string suffix = "";
            Match m = Regex.Match(currentName ?? "", "^[A-Z]{2,3}-\\d{3}-(.+)$", RegexOptions.IgnoreCase);
            if (m.Success) suffix = Designation(m.Groups[1].Value);
            if (suffix.Length == 0 && !string.IsNullOrEmpty(designation)) suffix = Designation(designation);
            m = Regex.Match(ip ?? "", "^\\d{1,3}\\.\\d{1,3}\\.(\\d{1,3})\\.(\\d{1,3})$");
            if (suffix.Length == 0 && m.Success) suffix = m.Groups[1].Value + "-" + m.Groups[2].Value;
            if (suffix.Length == 0) suffix = "PC";
            suffix = Regex.Replace(suffix, "[^A-Z0-9-]", "", RegexOptions.IgnoreCase).Trim('-');
            if (suffix.Length == 0) suffix = "PC";
            string start = prefix + "-" + p.UnitCode + "-";
            suffix = suffix.Substring(0, Math.Min(suffix.Length, 15 - start.Length)).TrimEnd('-');
            return start + suffix;
        }
    }

    public class ComputerState
    {
        public string Name, Domain, Boot, PendingName;
        public bool PartOfDomain, PendingDomain;
        public int DomainRole, ProductType;
        public Dictionary<string, string> Receipt;   // expected result of an unfinished change, or null

        // The join to go on with after the restart that gives the computer its new name: the form of «Домен» without
        // accounts and passwords, or null. NextJoin says whether it still applies.
        public JsonObject JoinPlan;

        public const string JoinKey = @"SYSTEM\CurrentControlSet\Control\ComputerInventoryCollector\PendingJoin";
        public const string ReceiptKey = @"SYSTEM\CurrentControlSet\Control\ComputerInventoryCollector\PendingChange";

        public static ComputerState Read()
        {
            ComputerState s = new ComputerState();
            Dictionary<string, object> cs = Wmi.First(Wmi.Cimv2, "SELECT Name, Domain, PartOfDomain, DomainRole FROM Win32_ComputerSystem");
            Dictionary<string, object> os = Wmi.First(Wmi.Cimv2, "SELECT ProductType, LastBootUpTime FROM Win32_OperatingSystem");
            s.Name = Wmi.Str(cs, "Name") ?? "";
            s.Domain = Wmi.Str(cs, "Domain") ?? "";
            s.PartOfDomain = Wmi.Bool(cs, "PartOfDomain");
            s.DomainRole = (int)Wmi.Num(cs, "DomainRole");
            s.ProductType = (int)Wmi.Num(os, "ProductType");
            s.Boot = ManagementDateTimeConverter.ToDateTime(Wmi.Str(os, "LastBootUpTime")).ToUniversalTime().ToString("o");
            using (RegistryKey lm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32))
            {
                string active = Value(lm, @"SYSTEM\CurrentControlSet\Control\ComputerName\ActiveComputerName", "ComputerName");
                string configured = Value(lm, @"SYSTEM\CurrentControlSet\Control\ComputerName\ComputerName", "ComputerName");
                s.PendingName = string.Equals(active, configured, StringComparison.OrdinalIgnoreCase) ? null : configured;
                using (RegistryKey netlogon = lm.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Netlogon"))
                    s.PendingDomain = netlogon != null && (netlogon.GetValue("JoinDomain") != null || netlogon.GetValue("AvoidSpnSet") != null);
                using (RegistryKey receipt = lm.OpenSubKey(ReceiptKey))
                {
                    if (receipt != null)
                    {
                        s.Receipt = new Dictionary<string, string>();
                        foreach (string n in receipt.GetValueNames()) s.Receipt[n] = Convert.ToString(receipt.GetValue(n));
                    }
                }
                using (RegistryKey join = lm.OpenSubKey(JoinKey))
                {
                    if (join != null)
                        try { s.JoinPlan = Json.ParseObject(Convert.ToString(join.GetValue("Form"))); }
                        catch (Exception) { }   // damaged: the form is filled by hand
                }
            }
            return s;
        }

        static string Value(RegistryKey root, string path, string name)
        {
            using (RegistryKey k = root.OpenSubKey(path)) return k == null ? null : Convert.ToString(k.GetValue(name));
        }

        public string ReceiptValue(string name)
        {
            string v;
            return Receipt != null && Receipt.TryGetValue(name, out v) ? v : "";
        }

        public bool ReceiptMember { get { int v; return int.TryParse(ReceiptValue("PartOfDomain"), out v) && v != 0; } }

        public bool HasUnfinishedChange { get { return PendingName != null || PendingDomain || Receipt != null; } }

        // The computer restarted after the change and is in the expected state.
        public bool ReceiptMatches
        {
            get
            {
                return Receipt != null && string.Equals(Name, ReceiptValue("Name"), StringComparison.OrdinalIgnoreCase) && PartOfDomain == ReceiptMember &&
                    string.Equals(Domain, ReceiptValue("Domain"), StringComparison.OrdinalIgnoreCase);
            }
        }

        // The join waiting for the restart that has now happened: the computer has the name of the plan and nothing else is
        // unfinished. The receipt of the rename may still be there: clearing it needs administrator rights.
        public JsonObject NextJoin
        {
            get
            {
                if (JoinPlan == null || PartOfDomain || PendingName != null || PendingDomain) return null;
                if (!string.Equals(Name, JoinPlan.Text("name"), StringComparison.OrdinalIgnoreCase)) return null;
                return Receipt == null || (RebootedSinceReceipt && ReceiptMatches) ? JoinPlan : null;
            }
        }

        public bool RebootedSinceReceipt { get { return Receipt != null && ReceiptValue("Boot") != Boot; } }
    }

    public static class ComputerChange
    {
        public static void WriteReceipt(ComputerState state, string operation, string name, string domain, bool member)
        {
            using (RegistryKey lm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32))
            using (RegistryKey k = lm.CreateSubKey(ComputerState.ReceiptKey))
            {
                k.SetValue("Boot", state.Boot, RegistryValueKind.String);
                k.SetValue("Operation", operation, RegistryValueKind.String);
                k.SetValue("Name", name, RegistryValueKind.String);
                k.SetValue("Domain", domain, RegistryValueKind.String);
                k.SetValue("PartOfDomain", member ? "1" : "0", RegistryValueKind.String);
            }
        }

        public static void ClearReceipt()
        {
            using (RegistryKey lm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32))
                lm.DeleteSubKeyTree(ComputerState.ReceiptKey, false);
        }

        static void WriteJoinPlan(JsonObject plan)
        {
            using (RegistryKey lm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32))
            {
                if (plan == null) { lm.DeleteSubKeyTree(ComputerState.JoinKey, false); return; }
                using (RegistryKey k = lm.CreateSubKey(ComputerState.JoinKey)) k.SetValue("Form", Json.Compact(plan), RegistryValueKind.String);
            }
        }

        // The change is done: its plan is replaced by the next one (null: none). A failure here must not look like a failed change.
        static void KeepJoinPlan(Request r)
        {
            try { WriteJoinPlan(r.JoinAfterRestart); }
            catch (Exception e) { if (r.JoinAfterRestart != null) r.Warnings.Add(L.T("Данные для ввода в домен не сохранены, после перезагрузки заполните форму ещё раз: ") + e.Message); }
        }

        static void AssertEditionCanJoin(ComputerState state)
        {
            if (state.ProductType != 1) return;
            string edition;
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion")) edition = Convert.ToString(k.GetValue("EditionID"));
            if (!Regex.IsMatch(edition ?? "", "^(Professional|Enterprise|Education|IoTEnterprise|Ultimate)", RegexOptions.IgnoreCase))
                throw new InvalidOperationException(L.T("Эта редакция Windows не поддерживается для ввода в домен."));
        }

        public static void AssertAllowed(ComputerState s)
        {
            if (s.DomainRole >= 4) throw new InvalidOperationException(L.T("Изменения на контроллере домена не поддерживаются."));
            if (s.HasUnfinishedChange) throw new InvalidOperationException(L.T("Есть незавершённое изменение. Сначала перезагрузите компьютер и проверьте результат."));
        }

        // DNS knows the domain controllers and one of them answers. Returns their names.
        public static string TestDomain(string domain)
        {
            string script =
                "$srv = @(Resolve-DnsName -Name " + PowerShell.Quote("_ldap._tcp.dc._msdcs." + domain) + " -Type SRV -DnsOnly -ErrorAction Stop | Where-Object { $_.NameTarget })\n" +
                "if ($srv.Count -eq 0) { throw 'DNS не вернул контроллеры домена. Проверьте DNS LAN-адаптера.' }\n" +
                "$details = & \"$env:SystemRoot\\System32\\nltest.exe\" " + PowerShell.Quote("/dsgetdc:" + domain) + " '/force' 2>&1\n" +
                "if ($LASTEXITCODE -ne 0) { throw \"Контроллер домена недоступен. Проверьте LAN, DNS и время Windows. $($details -join ' ')\" }\n" +
                "$srv.NameTarget -join ', '";
            return PowerShell.Run(script, null, false);
        }

        public static bool TestSecureChannel()
        {
            return PowerShell.Run("Test-ComputerSecureChannel -ErrorAction Stop", null, false).Trim() == "True";
        }

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool LogonUser(string user, string domain, string password, int type, int provider, out IntPtr token);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CloseHandle(IntPtr handle);

        // Enabled local user that is directly in the Administrators group and can log on with this password.
        public static string CheckLocalAdministrator(string userName, string password, string computerName)
        {
            string[] parts = (userName ?? "").Split('\\');
            string name = parts[parts.Length - 1].Trim();
            if ((parts.Length > 1 && (parts.Length != 2 || !(parts[0] == "." || string.Equals(parts[0], computerName, StringComparison.OrdinalIgnoreCase)))) ||
                name.Contains("@") || name.Length == 0)
                throw new InvalidOperationException(L.T("Укажите локальную учётную запись: .\\имя или ИМЯ-ПК\\имя."));
            using (PrincipalContext machine = new PrincipalContext(ContextType.Machine))
            using (UserPrincipal user = UserPrincipal.FindByIdentity(machine, IdentityType.SamAccountName, name))
            using (GroupPrincipal admins = GroupPrincipal.FindByIdentity(machine, IdentityType.Sid, "S-1-5-32-544"))
            {
                bool ok = user != null && user.Enabled == true && !user.IsAccountLockedOut() && admins != null;
                if (ok)
                {
                    ok = false;
                    foreach (Principal member in admins.GetMembers(false))
                        using (member) if (member.Sid == user.Sid) ok = true;
                }
                if (!ok) throw new InvalidOperationException(L.T("Нужен включённый локальный пользователь, непосредственно входящий в группу администраторов."));
            }
            IntPtr token;
            if (!LogonUser(name, computerName, password, 2, 0, out token))
                throw new InvalidOperationException(L.T("Локальный вход не подтверждён (код ") + Marshal.GetLastWin32Error() + L.T("). Проверьте пароль и право локального входа."));
            CloseHandle(token);
            return name;
        }

        // The local administrator to offer for leaving the domain: the current user when it is one
        // (e.g. the account entered in the UAC window), otherwise the first enabled direct member of Administrators.
        // Returns ".\name" or "".
        public static string DefaultLocalAdministrator()
        {
            try
            {
                string current;
                using (WindowsIdentity me = WindowsIdentity.GetCurrent()) current = me.Name ?? "";
                string[] parts = current.Split('\\');
                bool currentIsLocal = parts.Length == 2 && string.Equals(parts[0], Environment.MachineName, StringComparison.OrdinalIgnoreCase);
                string fallback = null, builtin = null;
                using (PrincipalContext machine = new PrincipalContext(ContextType.Machine))
                using (GroupPrincipal admins = GroupPrincipal.FindByIdentity(machine, IdentityType.Sid, "S-1-5-32-544"))
                {
                    if (admins == null) return "";
                    foreach (Principal member in admins.GetMembers(false))
                    {
                        using (member)
                        {
                            UserPrincipal user = member as UserPrincipal;
                            if (user == null || member.ContextType != ContextType.Machine || user.Enabled != true) continue;
                            string name = member.SamAccountName;
                            if (currentIsLocal && string.Equals(name, parts[1], StringComparison.OrdinalIgnoreCase)) return ".\\" + name;
                            if (member.Sid.Value.EndsWith("-500")) { if (builtin == null) builtin = name; }
                            else if (fallback == null) fallback = name;
                        }
                    }
                }
                string chosen = fallback ?? builtin;
                return chosen == null ? "" : ".\\" + chosen;
            }
            catch (Exception) { return ""; }   // domain members of the group may not resolve offline
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool SetComputerNameEx(int type, string name);

        // Local rename that does not touch Active Directory; takes effect after the restart.
        static void SetLocalName(string name)
        {
            const int ComputerNamePhysicalDnsHostname = 5;
            if (!SetComputerNameEx(ComputerNamePhysicalDnsHostname, name))
                throw new InvalidOperationException(L.T("Компьютер выведен из домена, но имя не изменено: ") + new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message);
        }

        // Windows found the new static address on another device.
        public class AddressInUseException : InvalidOperationException
        {
            public AddressInUseException(string message) : base(message) { }
        }

        // The domain refused the account (password, rights, locked…), or a rename in the domain failed for any reason, and nothing
        // was changed: another account may do. The message is the reason given by Windows.
        public class AccountException : InvalidOperationException
        {
            public AccountException(string message) : base(message) { }
        }

        // Reasons another account or password can help with: no rights, wrong name or password, restrictions, not allowed here,
        // expired, disabled, no such logon right, expired account, password to be changed, locked, bad name, the computer
        // object of somebody else, too many computers joined by this account.
        const string AccountErrors = "5, 86, 1326, 1327, 1328, 1329, 1330, 1331, 1385, 1793, 1907, 1909, 2202, 2732, 8557";
        const string AccountMark = "ACCOUNT:";

        // Runs a command that signs in to the domain. Add-Computer and Rename-Computer give no error code, only the text of
        // Windows for it inside their own, so the texts of the codes are looked for.
        public static void RunWithAccount(string script, string[] secrets)
        {
            try
            {
                PowerShell.Run("try {\n" + script + "\n} catch {\n" +
                    "  foreach ($code in " + AccountErrors + ") {\n" +
                    "    $text = ([ComponentModel.Win32Exception][int]$code).Message.TrimEnd('.', ' ')\n" +
                    "    if ($text -and $_.Exception.Message.Contains($text)) { throw ('" + AccountMark + "' + $text) }\n" +
                    "  }\n  throw\n}\n", secrets, false);
            }
            catch (InvalidOperationException e)
            {
                if (e.Message.StartsWith(AccountMark)) throw new AccountException(e.Message.Substring(AccountMark.Length));
                throw;
            }
        }

        // Static address for the domain network, set before joining.
        public class NetworkPlan
        {
            public int AdapterIndex;
            public string AdapterName, AdapterGuid;
            public string Ip, Mask, Gateway;
            public int PrefixLength;
            public List<string> Dns = new List<string>();
        }

        public class Request
        {
            public string Operation;      // Rename, Join, Leave
            public string Name;           // Leave: the new local name (internet prefix), or the current one to keep it
            public string Domain;         // Join: one of the unit's domains, null for the main one
            public string DomainUser, DomainPassword;
            public string LocalUser, LocalPassword;
            public NetworkPlan Network;   // Join: static address to set first, or null to keep the network as it is
            // Adapters to switch to DHCP: after leaving, or before joining the closed network (whose DHCP gives the address)
            // or when a computer for the remote access is made ready for its user
            public List<Adapter> DhcpAdapters = new List<Adapter>();
            public List<Adapter> RemoteDnsAdapters = new List<Adapter>();   // Rename for the remote access: they get ComputerPolicy.RemoteDns
            public JsonObject JoinAfterRestart;   // Rename: the first step of a join, its form for after the restart
            public Action<string> Progress = delegate { };
            public readonly List<string> Warnings = new List<string>();
        }

        // Invoke-ComputerManagementChange: checks everything again, writes the receipt, then runs the Windows command.
        // Returns false when the computer already has this name.
        public static bool Apply(Request r, ComputerPolicy p)
        {
            if (p.DomainName == null && (r.Operation != "Rename" || ComputerState.Read().PartOfDomain)) throw new InvalidOperationException(ComputerPolicy.NoDomain);
            if (!PowerShell.IsAdministrator()) throw new InvalidOperationException(L.T("Нужны права локального администратора."));
            ComputerState state = ComputerState.Read();
            AssertAllowed(state);
            string prefix = null;
            bool leaveRename = r.Operation == "Leave" && !string.IsNullOrEmpty(r.Name) && !string.Equals(r.Name, state.Name, StringComparison.OrdinalIgnoreCase);
            if (r.Operation != "Leave" || leaveRename)
            {
                prefix = p.PrefixOf(r.Name);
                if (r.Operation == "Leave" && prefix != p.InternetPrefix) throw new InvalidOperationException(L.T("После вывода из домена нужно имя с префиксом интернет-сети."));
                string issue = ComputerNaming.Issue(r.Name, prefix, p);
                if (issue != null) throw new InvalidOperationException(issue);
            }
            if (state.PartOfDomain && p.KnownDomain(state.Domain) == null)
                throw new InvalidOperationException(L.T("Компьютер состоит в другом домене. Автоматический перенос не поддерживается."));
            string joinDomain = r.Operation != "Join" ? null : string.IsNullOrEmpty(r.Domain) ? p.DomainName : p.KnownDomain(r.Domain);
            if (r.Operation == "Join" && joinDomain == null) throw new InvalidOperationException(L.T("Неизвестный домен: ") + r.Domain);
            if (joinDomain != null && p.IsClosed(joinDomain) && r.Network != null)
                throw new InvalidOperationException(L.T("В закрытой сети адрес выдаёт DHCP: статический адрес не назначается."));
            if (r.Operation == "Rename" && state.PartOfDomain && !p.ForDomain(prefix))
                throw new InvalidOperationException(L.T("Сначала выведите компьютер из домена, затем назначайте имя интернет-сети."));
            if (r.Operation == "Rename" && string.Equals(state.Name, r.Name, StringComparison.OrdinalIgnoreCase))
            {
                SetRemoteNetwork(r, p);
                return false;
            }
            if (r.Operation == "Join")
            {
                if (state.PartOfDomain) throw new InvalidOperationException(L.T("Компьютер уже состоит в домене."));
                if (!p.ForDomain(prefix)) throw new InvalidOperationException(L.T("Для домена требуется префикс доменной сети."));
                // Windows takes a new name only with a restart, so the rename comes first, as a change of its own.
                if (!string.Equals(state.Name, r.Name, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(L.T("Сначала переименуйте компьютер и перезагрузите его, затем вводите в домен."));
            }
            // before the rename too: a computer that cannot join is not renamed for it
            if (r.Operation == "Join" || r.JoinAfterRestart != null) AssertEditionCanJoin(state);
            if (r.Operation == "Leave" && !state.PartOfDomain) throw new InvalidOperationException(L.T("Компьютер уже находится в рабочей группе."));
            if (r.Operation == "Leave")
            {
                r.Progress(L.T("Проверка локального администратора…"));
                CheckLocalAdministrator(r.LocalUser, r.LocalPassword, state.Name);
            }
            // Leaving needs no domain account: the computer leaves locally, its object in Active Directory stays as it is.
            bool needsDomain = r.Operation == "Join" || (r.Operation == "Rename" && state.PartOfDomain);
            if (needsDomain && string.IsNullOrEmpty(r.DomainUser)) throw new InvalidOperationException(L.T("Нужны доменные учётные данные."));
            bool closedJoin = joinDomain != null && p.IsClosed(joinDomain);
            if (r.Operation == "Join" && r.Network != null) SetDomainNetwork(r.Network, r.Progress);
            if (closedJoin) SwitchToDhcpBeforeJoin(r);
            if (needsDomain)
            {
                r.Progress(L.T("Проверка домена…"));
                // a lease from DHCP takes longer than a static address
                TestDomainAfterNetworkChange(joinDomain ?? state.Domain, r.Network != null ? 4 : closedJoin && r.DhcpAdapters.Count > 0 ? 10 : 1);
            }
            string targetName = r.Operation == "Leave" ? (leaveRename ? r.Name : state.Name) : r.Name;
            string targetDomain = r.Operation == "Join" ? joinDomain : r.Operation == "Leave" ? p.WorkgroupName : state.Domain;
            bool targetMember = r.Operation == "Join" || (r.Operation != "Leave" && state.PartOfDomain);
            // Written BEFORE the system command: a partial failure must not permit a second change.
            WriteReceipt(state, r.Operation, targetName, targetDomain, targetMember);

            r.Progress(r.Operation == "Join" ? L.T("Ввод в домен…") : r.Operation == "Leave" ? L.T("Вывод из домена…") : L.T("Переименование…"));
            if (r.Operation == "Leave")
            {
                PowerShell.Run(LeaveScript(p.WorkgroupName), null, false);
                if (leaveRename) SetLocalName(r.Name);
                SwitchToDhcp(r);
                KeepJoinPlan(r);
                return true;
            }
            StringBuilder s = new StringBuilder();
            if (needsDomain)
                s.Append("$user = Read-Secret\n$password = ConvertTo-SecureString (Read-Secret) -AsPlainText -Force\n$credential = New-Object System.Management.Automation.PSCredential($user, $password)\n");
            if (r.Operation == "Join")
                s.Append("$result = Add-Computer -DomainName " + PowerShell.Quote(joinDomain) + " -Credential $credential -Force -PassThru -ErrorAction Stop\n");
            else
                s.Append("$result = Rename-Computer -NewName " + PowerShell.Quote(r.Name) + (state.PartOfDomain ? " -DomainCredential $credential" : "") + " -Force -PassThru -ErrorAction Stop\n");
            s.Append("if (-not $result.HasSucceeded) { throw 'Windows не подтвердила изменение. Перезагрузите компьютер и проверьте состояние.' }\n");
            if (!needsDomain) PowerShell.Run(s.ToString(), null, false);
            else
                try { RunWithAccount(s.ToString(), new[] { r.DomainUser, r.DomainPassword }); }
                catch (InvalidOperationException e)
                {
                    // A rename in the domain fails with various errors that another account gets past, so any of them counts.
                    if (!(e is AccountException) && r.Operation != "Rename") throw;
                    // Nothing was changed: no restart is needed, the command can be repeated at once with another account.
                    ComputerState after = ComputerState.Read();
                    if (after.Name != state.Name || after.PartOfDomain != state.PartOfDomain || after.PendingName != null || after.PendingDomain)
                        throw new InvalidOperationException(e.Message);
                    ClearReceipt();
                    if (e is AccountException) throw;
                    throw new AccountException(e.Message.TrimEnd('.', ' ', '\r', '\n'));
                }
            KeepJoinPlan(r);
            if (r.Operation == "Rename") SetRemoteNetwork(r, p);   // last: the rename needs the domain, and so the local network
            return true;
        }

        // Leaves the domain without contacting it (FUnjoinOptions 0: the computer account in AD is neither
        // disabled nor deleted), then joins the workgroup. Remove-Computer would need a domain account for that.
        public static string LeaveScript(string workgroup)
        {
            return "$cs = Get-CimInstance -ClassName Win32_ComputerSystem -ErrorAction Stop\n" +
                "$r = Invoke-CimMethod -InputObject $cs -MethodName UnjoinDomainOrWorkgroup -Arguments @{ FUnjoinOptions = [uint32]0 } -ErrorAction Stop\n" +
                "if ($r.ReturnValue -ne 0) { throw \"Windows не вывела компьютер из домена (код $($r.ReturnValue)): $(([ComponentModel.Win32Exception][int]$r.ReturnValue).Message)\" }\n" +
                "$r = Invoke-CimMethod -InputObject $cs -MethodName JoinDomainOrWorkgroup -Arguments @{ Name = " + PowerShell.Quote(workgroup) + " } -ErrorAction Stop\n" +
                "if ($r.ReturnValue -ne 0) { throw \"Компьютер выведен из домена, но рабочая группа " + workgroup.Replace("\"", "") + " не назначена (код $($r.ReturnValue)): $(([ComponentModel.Win32Exception][int]$r.ReturnValue).Message)\" }\n";
        }

        // Static address of the domain network on the chosen adapter; refuses an address another device already uses.
        static void SetDomainNetwork(NetworkPlan n, Action<string> progress)
        {
            if (LanSetup.Configured(LanSetup.Read(n.AdapterGuid), n.Ip, n.Mask, n.Gateway, n.Dns)) return;
            progress(L.T("Настройка сети: ") + n.Ip + "…");
            PowerShell.Run(LanSetup.Script(n.AdapterIndex, false, n.Ip, n.PrefixLength, n.Gateway, n.Dns), null, false);
            progress(L.T("Проверка, что адрес ") + n.Ip + L.T(" свободен в сети…"));
            if (LanSetup.WaitForAddress(n.AdapterIndex, n.Ip, 8000) == 2)
                throw new AddressInUseException(L.T("Адрес ") + n.Ip + L.T(" уже занят в сети другим устройством, хотя в базе его нет. Выберите другой адрес и повторите ввод в домен."));
        }

        // Right after an address change DNS and the domain controller may need a few seconds.
        static void TestDomainAfterNetworkChange(string domain, int attempts)
        {
            for (int attempt = 1; ; attempt++)
            {
                try { TestDomain(domain); return; }
                catch (Exception)
                {
                    if (attempt >= attempts) throw;
                    System.Threading.Thread.Sleep(3000);
                }
            }
        }

        // Before joining the closed network: its DHCP gives the address and DNS, so a static address or hand-set DNS
        // would keep the computer out of it. The computer has not joined yet, so a failure stops here.
        static void SwitchToDhcpBeforeJoin(Request r)
        {
            foreach (Adapter a in r.DhcpAdapters)
            {
                r.Progress(L.T("Автоматическая настройка сети (DHCP): ") + a.Name + "…");
                PowerShell.Run(LanSetup.Script(a.Index, true, null, 0, null, null), null, false);
            }
        }

        // After leaving: the adapters go back to automatic settings for the internet. The computer has already left,
        // so a failure here is a warning, not an error.
        static void SwitchToDhcp(Request r)
        {
            foreach (Adapter a in r.DhcpAdapters)
            {
                r.Progress(L.T("Автоматическая настройка сети (DHCP): ") + a.Name + "…");
                try { PowerShell.Run(LanSetup.Script(a.Index, true, null, 0, null, null), null, false); }
                catch (Exception e) { r.Warnings.Add(L.T("Адаптер «") + a.Name + L.T("» не переключён на DHCP: ") + e.Message); }
            }
        }

        // The computer goes over to WiFi and VPN: no static address or gateway, public DNS on WiFi. DHCP first, it resets the DNS.
        // The name may have changed already, so a failure here is a warning; the page can be applied again.
        static void SetRemoteNetwork(Request r, ComputerPolicy p)
        {
            SwitchToDhcp(r);
            foreach (Adapter a in r.RemoteDnsAdapters)
            {
                r.Progress(L.T("Настройка DNS: ") + a.Name + "…");
                try { PowerShell.Run(LanSetup.DnsScript(a.Index, p.RemoteDns), null, false); }
                catch (Exception e) { r.Warnings.Add(e.Message); }
            }
        }

        // The record of this computer can be found without the old name (Assert-InventoryReadyForRename).
        public static void AssertInventoryReady(string dataPath)
        {
            Dictionary<string, object> product = Wmi.First(Wmi.Cimv2, "SELECT UUID FROM Win32_ComputerSystemProduct");
            Dictionary<string, object> bios = Wmi.First(Wmi.Cimv2, "SELECT SerialNumber FROM Win32_BIOS");
            Identity.Result identity = Identity.Find(Wmi.Str(product, "UUID"), (Wmi.Str(bios, "SerialNumber") ?? "").Trim(), Identity.WindowsInstallationId(), dataPath);
            if (identity.Path == null && Identity.FindUnboundLegacy(dataPath, Environment.MachineName).Count > 0)
                throw new InvalidOperationException(L.T("Есть старая запись без устойчивого ID. Сначала выполните «Сбор информации» и подтвердите её привязку, затем изменяйте имя."));
        }

        public static void Restart()
        {
            System.Diagnostics.ProcessStartInfo info = new System.Diagnostics.ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/r /t 0");
            info.CreateNoWindow = true;
            info.UseShellExecute = false;
            System.Diagnostics.Process.Start(info);
        }
    }
}
