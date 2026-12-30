using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace CompInfo
{
    // Office network profiles from the cloud (web page «Сеть»), cached in network-profiles.json.
    public class NetworkProfiles
    {
        public class Location
        {
            public string Name;
            public int ThirdOctet, PrefixLength, GatewayOctet, FirstHostOctet, LastHostOctet;
            public string SubnetMask;
            public List<string> DnsServers = new List<string>();
            public List<int> Segments;          // own segments, or null for the common list
            public string Tk;                   // number of the telecom room (ТК), or null
        }

        // Addresses without a device record (servers, cameras, computers that cannot be identified): address -> note.
        public Dictionary<string, string> Reserved = new Dictionary<string, string>(StringComparer.Ordinal);

        public bool Missing = true;
        public List<Location> Locations = new List<Location>();
        public List<int> Segments = new List<int>();
        public int FirstOctet = 10;
        public string DomainCheckHost;
        // Domain computers are joined to: «Домен», or else the domain check host; null when neither is set.
        public string DomainName;

        public static string MaskFromPrefix(int prefixLength)
        {
            uint mask = 0;
            for (int bit = 0; bit < prefixLength; bit++) mask |= 1u << (31 - bit);
            return string.Format("{0}.{1}.{2}.{3}", (mask >> 24) & 255, (mask >> 16) & 255, (mask >> 8) & 255, mask & 255);
        }

        static List<int> Ints(object value)
        {
            List<int> result = new List<int>();
            System.Collections.IList list = value as System.Collections.IList;
            if (list != null) foreach (object item in list) result.Add(Convert.ToInt32(item));
            return result;
        }

        static int Int(JsonObject o, string name) { return o[name] == null ? 0 : Convert.ToInt32(o[name]); }

        public static NetworkProfiles Read(string path)
        {
            NetworkProfiles empty = new NetworkProfiles();
            if (!File.Exists(path)) return empty;
            try
            {
                JsonObject value = Files.ReadRecord(path)["value"] as JsonObject;
                if (value == null) return empty;
                NetworkProfiles p = new NetworkProfiles();
                System.Collections.IList locations = value["locations"] as System.Collections.IList;
                if (locations != null)
                {
                    foreach (object item in locations)
                    {
                        JsonObject o = item as JsonObject;
                        if (o == null) continue;
                        Location l = new Location();
                        l.Name = o.Text("name") ?? "";
                        l.ThirdOctet = Int(o, "thirdOctet");
                        l.PrefixLength = Int(o, "prefixLength");
                        l.SubnetMask = MaskFromPrefix(l.PrefixLength);
                        l.GatewayOctet = Int(o, "gatewayOctet");
                        l.FirstHostOctet = Int(o, "firstHostOctet");
                        l.LastHostOctet = Int(o, "lastHostOctet");
                        System.Collections.IList dns = o["dnsServers"] as System.Collections.IList;
                        if (dns != null) foreach (object d in dns) l.DnsServers.Add(Convert.ToString(d));
                        List<int> own = Ints(o["segments"]);
                        l.Segments = own.Count > 0 ? own : null;
                        string tk = (o.Text("tk") ?? "").Trim();
                        l.Tk = tk.Length > 0 ? tk : null;
                        p.Locations.Add(l);
                    }
                }
                if (p.Locations.Count == 0) return empty;
                p.Missing = false;
                p.Segments = Ints(value["segments"]);
                p.FirstOctet = value["firstOctet"] == null ? 10 : Convert.ToInt32(value["firstOctet"]);
                string host = value.Text("domainCheckHost");
                p.DomainCheckHost = string.IsNullOrEmpty(host) ? null : host;
                string domain = (value.Text("domainName") ?? p.DomainCheckHost ?? "").Trim().ToLowerInvariant();
                System.Collections.IList reserved = value["reservedAddresses"] as System.Collections.IList;
                if (reserved != null)
                {
                    foreach (object item in reserved)
                    {
                        JsonObject o = item as JsonObject;
                        string address = o == null ? "" : (o.Text("address") ?? "").Trim();
                        string last = o == null ? "" : (o.Text("lastAddress") ?? "").Trim();
                        string note = o == null ? "" : (o.Text("note") ?? "").Trim();
                        foreach (string a in Range(address, last))
                            if (!p.Reserved.ContainsKey(a)) p.Reserved[a] = note;
                    }
                }
                p.DomainName = System.Text.RegularExpressions.Regex.IsMatch(domain, "^(?=.{1,253}$)[a-z0-9]+(?:[.-][a-z0-9]+)*\\.[a-z0-9]*[a-z][a-z0-9]*$") ? domain : null;
                return p;
            }
            catch (Exception) { return empty; }
        }

        // The addresses of a reserved entry: the address alone, or every address up to `last` (the cloud allows
        // ranges up to 1024 addresses; anything longer or broken counts as the first address only).
        static IEnumerable<string> Range(string first, string last)
        {
            if (first.Length == 0) yield break;
            IPAddress a, b;
            if (last.Length == 0 || !IPAddress.TryParse(first, out a) || !IPAddress.TryParse(last, out b) ||
                a.AddressFamily != AddressFamily.InterNetwork || b.AddressFamily != AddressFamily.InterNetwork)
            {
                yield return first;
                yield break;
            }
            uint from = Number(a), to = Number(b);
            if (to < from || to - from >= 1024) { yield return first; yield break; }
            for (uint n = from; ; n++)
            {
                yield return string.Format("{0}.{1}.{2}.{3}", n >> 24, (n >> 16) & 255, (n >> 8) & 255, n & 255);
                if (n == to) break;
            }
        }

        static uint Number(IPAddress address)
        {
            byte[] o = address.GetAddressBytes();
            return ((uint)o[0] << 24) | ((uint)o[1] << 16) | ((uint)o[2] << 8) | o[3];
        }

        // Address inside one of the office networks (from the gateway to the last host).
        public bool IsOfficeAddress(string address) { return OfficeOf(address) != null; }

        public Location OfficeOf(string address)
        {
            IPAddress parsed;
            if (!IPAddress.TryParse(address ?? "", out parsed) || parsed.AddressFamily != AddressFamily.InterNetwork) return null;
            byte[] o = parsed.GetAddressBytes();
            foreach (Location l in Locations)
            {
                List<int> segments = l.Segments ?? Segments;
                if (o[0] == FirstOctet && segments.Contains(o[1]) && o[2] == l.ThirdOctet && o[3] >= l.GatewayOctet && o[3] <= l.LastHostOctet)
                    return l;
            }
            return null;
        }

        // The office, segment and computer octet a configured address was made from, so the network page can start
        // from the computer's own settings. Only host addresses of a profile match: not the gateway, not another office.
        public bool Match(string address, out Location location, out int segment, out int host)
        {
            location = null; segment = host = 0;
            IPAddress parsed;
            if (!IPAddress.TryParse(address ?? "", out parsed) || parsed.AddressFamily != AddressFamily.InterNetwork) return false;
            byte[] o = parsed.GetAddressBytes();
            if (o[0] != FirstOctet) return false;
            foreach (Location l in Locations)
            {
                List<int> segments = l.Segments ?? Segments;
                if (segments.Contains(o[1]) && o[2] == l.ThirdOctet && o[3] >= l.FirstHostOctet && o[3] <= l.LastHostOctet)
                {
                    location = l; segment = o[1]; host = o[3];
                    return true;
                }
            }
            return false;
        }

        public string Address(Location l, int segment, int host)
        {
            return FirstOctet + "." + segment + "." + l.ThirdOctet + "." + host;
        }

        public string Gateway(Location l, int segment)
        {
            return Address(l, segment, l.GatewayOctet);
        }
    }

    // A short coloured mark after a value of the record: what the value means.
    public class ValueMark
    {
        public string Text, Tip;
        public string Kind;   // Good, Info, Warn, Bad or Muted: the Tag of the style Pill

        static ValueMark Of(string kind, string text, string tip) { return new ValueMark { Kind = kind, Text = text, Tip = tip }; }

        public static ValueMark Membership(object partOfDomain)
        {
            return !(partOfDomain is bool) ? null : (bool)partOfDomain ? Of("Good", L.T("в домене"), null) : Of("Info", L.T("рабочая группа"), null);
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
        public static ValueMark Address(string address, NetworkProfiles profiles)
        {
            IPAddress parsed;
            if (!IPAddress.TryParse(address ?? "", out parsed) || parsed.AddressFamily != AddressFamily.InterNetwork) return null;
            NetworkProfiles.Location office = profiles.OfficeOf(address);
            if (office != null) return Of("Good", office.Name, L.T("Локальная сеть ГУ, адрес этого корпуса."));
            byte[] o = parsed.GetAddressBytes();
            if ((o[0] == 192 && o[1] == 168) || (o[0] == 172 && o[1] >= 16 && o[1] <= 31))
                return Of("Info", L.T("за роутером (NAT)"), L.T("Частный адрес: скорее всего, его выдал роутер. Это не локальная сеть ГУ."));
            if (o[0] == 10)
                return profiles.Missing ? null : Of("Muted", L.T("неизвестная сеть"), L.T("Внутренний адрес, которого нет в профилях корпусов."));
            if (o[0] == 100 && o[1] >= 64 && o[1] <= 127)
                return Of("Muted", L.T("VPN или NAT провайдера"), L.T("Диапазон 100.64.0.0/10: такие адреса выдают провайдеры и VPN вроде Tailscale."));
            if (o[0] == 0 || o[0] == 127 || (o[0] == 169 && o[1] == 254) || o[0] >= 224) return null;
            return Of("Warn", L.T("внешний адрес"), L.T("Адрес виден прямо из интернета, без роутера."));
        }
    }

    // Which office addresses are taken by computers in the local copy of the database (data\*.json).
    public class AddressBook
    {
        // Address -> name of the computer whose record holds it.
        public readonly Dictionary<string, string> Used = new Dictionary<string, string>(StringComparer.Ordinal);
        // Names of the other computers of the database.
        public readonly List<string> Names = new List<string>();

        // ownPath: the record of this computer, its address is not taken by someone else.
        public static AddressBook Read(string dataPath, string ownPath)
        {
            AddressBook book = new AddressBook();
            if (!Directory.Exists(dataPath)) return book;
            foreach (string file in Directory.GetFiles(dataPath, "*.json"))
            {
                if (ownPath != null && string.Equals(Path.GetFullPath(file), Path.GetFullPath(ownPath), StringComparison.OrdinalIgnoreCase)) continue;
                JsonObject record;
                try { record = Files.ReadRecord(file); }
                catch (Exception) { continue; }
                string name = record.Text("hostname");
                if (string.IsNullOrEmpty(name)) name = Path.GetFileNameWithoutExtension(file);
                book.Names.Add(name);
                book.Add(record.Text("ip"), name);
            }
            return book;
        }

        // Addresses of the other computers of the database and the reserved ones of the network settings: the address of
        // this computer's own record is not someone else's. Runs on a worker thread (reads every record).
        public static AddressBook ForThisComputer(string dataPath, NetworkProfiles profiles)
        {
            string own = null;
            try
            {
                Dictionary<string, object> product = Wmi.First(Wmi.Cimv2, "SELECT UUID FROM Win32_ComputerSystemProduct");
                Dictionary<string, object> bios = Wmi.First(Wmi.Cimv2, "SELECT SerialNumber FROM Win32_BIOS");
                own = Identity.Find(Wmi.Str(product, "UUID"), (Wmi.Str(bios, "SerialNumber") ?? "").Trim(), Identity.WindowsInstallationId(), dataPath).Path;
            }
            catch (Exception) { }
            AddressBook book = Read(dataPath, own);
            if (profiles != null) book.AddReserved(profiles);
            return book;
        }

        public void Add(string addresses, string name)
        {
            foreach (string a in (addresses ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (!Used.ContainsKey(a)) Used[a] = name;
        }

        // The reserved addresses of the cloud network settings; a record that has the address names it first.
        public void AddReserved(NetworkProfiles p)
        {
            foreach (KeyValuePair<string, string> r in p.Reserved)
                Add(r.Key, L.T("занятые адреса на сайте") + (r.Value.Length > 0 ? " (" + r.Value + ")" : ""));
        }

        // Name of the computer that has this address in the database, or null.
        public string Owner(string address)
        {
            string name;
            return Used.TryGetValue(address ?? "", out name) ? name : null;
        }

        // First computer octet of the office range that nobody in the database has, after `after` (round),
        // or -1 when the whole range is taken.
        public int FirstFree(NetworkProfiles p, NetworkProfiles.Location l, int segment, int after, ICollection<string> alsoTaken)
        {
            int count = l.LastHostOctet - l.FirstHostOctet + 1;
            if (count <= 0) return -1;
            int start = after < l.FirstHostOctet || after >= l.LastHostOctet ? l.FirstHostOctet : after + 1;
            for (int i = 0; i < count; i++)
            {
                int host = l.FirstHostOctet + (start - l.FirstHostOctet + i) % count;
                string ip = p.Address(l, segment, host);
                if (!Used.ContainsKey(ip) && (alsoTaken == null || !alsoTaken.Contains(ip))) return host;
            }
            return -1;
        }
    }

    // Quick ping: own address, gateway, DNS, then domain or internet.
    public static class QuickPing
    {
        public class Target
        {
            public string Label;
            public string Address;
        }

        public class Plan
        {
            public string AdapterName;
            public int AdapterIndex;
            public List<Target> Targets = new List<Target>();
        }

        // Active adapter with the best default route and the addresses to check, in order.
        public static Plan Prepare(NetworkProfiles profiles)
        {
            Dictionary<long, Dictionary<string, object>> connected = new Dictionary<long, Dictionary<string, object>>();
            foreach (Dictionary<string, object> row in Wmi.Query(Wmi.Net, "SELECT InterfaceIndex, InterfaceAlias, InterfaceMetric, ConnectionState FROM MSFT_NetIPInterface WHERE AddressFamily=2"))
                if (Wmi.Num(row, "ConnectionState") == 1) connected[Wmi.Num(row, "InterfaceIndex")] = row;

            long bestIndex = -1, bestMetric = long.MaxValue;
            string gateway = null;
            foreach (Dictionary<string, object> route in Wmi.Query(Wmi.Net, "SELECT InterfaceIndex, NextHop, RouteMetric FROM MSFT_NetRoute WHERE AddressFamily=2 AND DestinationPrefix='0.0.0.0/0'"))
            {
                long index = Wmi.Num(route, "InterfaceIndex");
                Dictionary<string, object> ipInterface;
                if (!connected.TryGetValue(index, out ipInterface)) continue;
                long metric = Wmi.Num(route, "RouteMetric") + Wmi.Num(ipInterface, "InterfaceMetric");
                if (metric < bestMetric) { bestMetric = metric; bestIndex = index; gateway = Wmi.Str(route, "NextHop"); }
            }
            if (bestIndex < 0)
            {
                foreach (KeyValuePair<long, Dictionary<string, object>> p in connected)
                {
                    long metric = Wmi.Num(p.Value, "InterfaceMetric");
                    if (metric < bestMetric) { bestMetric = metric; bestIndex = p.Key; }
                }
            }
            if (bestIndex < 0) throw new InvalidOperationException(L.T("Не найдено активное IPv4-подключение."));

            Plan plan = new Plan();
            plan.AdapterIndex = (int)bestIndex;
            plan.AdapterName = Wmi.Str(connected[bestIndex], "InterfaceAlias") ?? "";
            string local = null;
            foreach (Dictionary<string, object> row in Wmi.Query(Wmi.Net, "SELECT IPAddress, AddressState, SkipAsSource FROM MSFT_NetIPAddress WHERE AddressFamily=2 AND InterfaceIndex=" + bestIndex))
            {
                if (Wmi.Num(row, "AddressState") == 4 && !Wmi.Bool(row, "SkipAsSource")) { local = Wmi.Str(row, "IPAddress"); break; }
            }
            List<string> dns = new List<string>();
            foreach (Dictionary<string, object> row in Wmi.Query(Wmi.Net, "SELECT ServerAddresses FROM MSFT_DNSClientServerAddress WHERE AddressFamily=2 AND InterfaceIndex=" + bestIndex))
                foreach (string s in Wmi.Strings(row, "ServerAddresses"))
                    if (!string.IsNullOrWhiteSpace(s) && !dns.Contains(s)) dns.Add(s);

            Add(plan, L.T("Свой IP"), local);
            Add(plan, L.T("Основной шлюз"), gateway);
            if (dns.Count == 0) Add(plan, "DNS", null);
            for (int i = 0; i < dns.Count; i++) Add(plan, "DNS " + (i + 1), dns[i]);
            // The domain host comes from the cloud network profiles (cached by synchronization).
            if (profiles.DomainCheckHost != null && profiles.IsOfficeAddress(local)) Add(plan, L.T("Домен"), profiles.DomainCheckHost);
            else Add(plan, L.T("Интернет"), "1.1.1.1");
            return plan;
        }

        static void Add(Plan plan, string label, string address)
        {
            Target t = new Target();
            t.Label = label;
            t.Address = address;
            plan.Targets.Add(t);
        }

        // One request, up to 2 seconds. Returns null on success, otherwise the reason.
        public static string Ping(string address, out string details)
        {
            details = "";
            if (string.IsNullOrWhiteSpace(address)) return L.T("адрес не настроен");
            try
            {
                using (Ping ping = new Ping())
                {
                    PingReply reply = ping.Send(address, 2000);
                    if (reply.Status == IPStatus.Success)
                    {
                        details = string.Format(L.T("{0}, {1} мс, TTL={2}"), reply.Address, reply.RoundtripTime, reply.Options != null ? reply.Options.Ttl : 0);
                        return null;
                    }
                    return StatusText(reply.Status);
                }
            }
            catch (Exception e) { return e.GetBaseException().Message; }
        }

        static string StatusText(IPStatus status)
        {
            switch (status)
            {
                case IPStatus.TimedOut: return L.T("нет ответа (истекло время ожидания)");
                case IPStatus.DestinationHostUnreachable: return L.T("узел недоступен");
                case IPStatus.DestinationNetworkUnreachable: return L.T("сеть недоступна");
                default: return L.T("нет ответа (") + status + ")";
            }
        }
    }
}
