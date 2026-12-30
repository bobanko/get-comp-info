using System;
using System.Collections.Generic;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace CompInfo
{
    // Thin WMI wrapper: rows as property dictionaries, so callers do not touch ManagementObject.
    public static class Wmi
    {
        public const string Cimv2 = @"root\cimv2";
        public const string Net = @"root\StandardCimv2";
        public const string Storage = @"root\Microsoft\Windows\Storage";

        public static List<Dictionary<string, object>> Query(string scope, string wql)
        {
            List<Dictionary<string, object>> rows = new List<Dictionary<string, object>>();
            using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(new ManagementScope(scope), new ObjectQuery(wql)))
            using (ManagementObjectCollection items = searcher.Get())
            {
                foreach (ManagementBaseObject item in items)
                {
                    using (item)
                    {
                        Dictionary<string, object> row = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                        foreach (PropertyData p in item.Properties) row[p.Name] = p.Value;
                        rows.Add(row);
                    }
                }
            }
            return rows;
        }

        public static Dictionary<string, object> First(string scope, string wql)
        {
            List<Dictionary<string, object>> rows = Query(scope, wql);
            if (rows.Count == 0) throw new InvalidOperationException(L.T("WMI не вернул данные: ") + wql);
            return rows[0];
        }

        public static string Str(Dictionary<string, object> row, string name)
        {
            object v;
            return row.TryGetValue(name, out v) && v != null ? Convert.ToString(v) : null;
        }

        public static long Num(Dictionary<string, object> row, string name)
        {
            object v;
            return row.TryGetValue(name, out v) && v != null ? Convert.ToInt64(v) : 0;
        }

        public static bool Bool(Dictionary<string, object> row, string name)
        {
            object v;
            return row.TryGetValue(name, out v) && v is bool && (bool)v;
        }

        public static string[] Strings(Dictionary<string, object> row, string name)
        {
            object v;
            return row.TryGetValue(name, out v) && v is string[] ? (string[])v : new string[0];
        }
    }

    // Network adapter as Get-NetAdapter shows it.
    public class Adapter
    {
        public int Index;
        public string Name;
        public string Description;
        public string Status;        // Up, Disabled, Disconnected, ...
        public string Mac;           // 00-11-22-33-44-55
        public bool Hardware;
        public bool Wired;           // NdisMedium 0 = 802.3
        public bool Wifi;            // NdisPhysicalMedium 9 = native 802.11
        public string Guid = "";     // {…}: key of its TCP/IP settings in the registry

        public static List<Adapter> List()
        {
            List<Adapter> result = new List<Adapter>();
            foreach (Dictionary<string, object> row in Wmi.Query(Wmi.Net, "SELECT * FROM MSFT_NetAdapter"))
            {
                if (Wmi.Bool(row, "Hidden")) continue;   // Get-NetAdapter hides them too
                Adapter a = new Adapter();
                a.Index = (int)Wmi.Num(row, "InterfaceIndex");
                a.Name = Wmi.Str(row, "Name") ?? "";
                a.Description = Wmi.Str(row, "InterfaceDescription") ?? "";
                a.Status = StatusOf(row);
                string[] addresses = Wmi.Strings(row, "NetworkAddresses");
                a.Mac = addresses.Length > 0 ? FormatMac(addresses[0]) : "";
                a.Hardware = Wmi.Bool(row, "HardwareInterface");
                a.Wired = Wmi.Num(row, "NdisMedium") == 0;
                a.Wifi = Wmi.Num(row, "NdisPhysicalMedium") == 9;
                a.Guid = Wmi.Str(row, "InterfaceGuid") ?? "";
                result.Add(a);
            }
            return result;
        }

        // The connected adapter whose MAC address goes into the record: a physical one, a virtual one (VPN) only when there is
        // no other; null when nothing is connected.
        public static Adapter Main(IEnumerable<Adapter> adapters)
        {
            Adapter fallback = null;
            foreach (Adapter a in adapters)
            {
                if (a.Status != "Up" || string.IsNullOrEmpty(a.Mac)) continue;
                if (a.Hardware) return a;
                if (fallback == null) fallback = a;
            }
            return fallback;
        }

        static string StatusOf(Dictionary<string, object> row)
        {
            switch (Wmi.Num(row, "InterfaceOperationalStatus"))
            {
                case 1: return "Up";
                case 3: return "Testing";
                case 4: return "Unknown";
                case 5: return "Dormant";
                case 6: return "Not Present";
                case 7: return "Lower Layer Down";
                case 2:
                    if (Wmi.Num(row, "InterfaceAdminStatus") == 2) return "Disabled";
                    List<string> parts = new List<string>();
                    if (Wmi.Bool(row, "OperationalStatusDownDefaultPortNotAuthenticated")) parts.Add("Not Authenticated");
                    if (Wmi.Bool(row, "OperationalStatusDownMediaDisconnected")) parts.Add("Disconnected");
                    if (Wmi.Bool(row, "OperationalStatusDownLowPowerState")) parts.Add("Low Power State");
                    return string.Join(", ", parts);
                default: return "";
            }
        }

        static string FormatMac(string raw)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < raw.Length; i++)
            {
                if (i > 0 && i % 2 == 0) sb.Append('-');
                sb.Append(raw[i]);
            }
            return sb.ToString();
        }
    }

    // Information collected from this computer.
    public class ComputerSnapshot
    {
        public string Hostname, Serial, SmbiosUuid, Manufacturer, Model, Windows, Domain, Ip, Mac, Username, InstallationId;
        public bool PartOfDomain;
        public bool? EsetInstalled;
        public Adapter MacAdapter;   // the adapter of Mac; only shown, not in the record

        public static ComputerSnapshot Collect()
        {
            ComputerSnapshot s = new ComputerSnapshot();
            Dictionary<string, object> cs = Wmi.First(Wmi.Cimv2, "SELECT Name, Manufacturer, Model, PartOfDomain, Domain, UserName FROM Win32_ComputerSystem");
            Dictionary<string, object> bios = Wmi.First(Wmi.Cimv2, "SELECT SerialNumber FROM Win32_BIOS");
            Dictionary<string, object> product = Wmi.First(Wmi.Cimv2, "SELECT UUID FROM Win32_ComputerSystemProduct");
            Dictionary<string, object> os = Wmi.First(Wmi.Cimv2, "SELECT Caption FROM Win32_OperatingSystem");
            s.Hostname = Wmi.Str(cs, "Name") ?? "";
            s.Serial = (Wmi.Str(bios, "SerialNumber") ?? "").Trim();
            s.SmbiosUuid = Identity.NormalizeUuid(Wmi.Str(product, "UUID"));
            s.Manufacturer = (Wmi.Str(cs, "Manufacturer") ?? "").Trim();
            s.Model = (Wmi.Str(cs, "Model") ?? "").Trim();
            s.PartOfDomain = Wmi.Bool(cs, "PartOfDomain");
            s.Domain = Wmi.Str(cs, "Domain") ?? "";
            s.Windows = Wmi.Str(os, "Caption");
            s.EsetInstalled = CheckEset();
            s.InstallationId = Identity.WindowsInstallationId();
            s.Ip = MainIpAddress();
            s.MacAdapter = Adapter.Main(Adapter.List());
            s.Mac = s.MacAdapter == null ? null : s.MacAdapter.Mac;
            // The user signed in at the computer, not the account of this process: a copy started with
            // administrator rights may run as the administrator from the UAC window. Remote sessions have none.
            string sessionUser = Wmi.Str(cs, "UserName") ?? "";
            s.Username = sessionUser.Length > 0 ? sessionUser.Substring(sessionUser.LastIndexOf('\\') + 1) : Environment.UserName;
            return s;
        }

        // Installed antivirus service, running or not; the ESET Management Agent alone does not count.
        public static bool CheckEset()
        {
            try { return Wmi.Query(Wmi.Cimv2, "SELECT Name FROM Win32_Service WHERE Name='ekrn'").Count > 0; }
            catch (Exception e) { throw new InvalidOperationException(L.T("Проверка ESET не удалась: ") + e.Message, e); }
        }

        public static string EsetText(object value)
        {
            if (value == null) return L.T("Не проверено");
            if (value is bool && (bool)value) return L.T("Установлен");
            return L.T("Не установлен");
        }

        // First IPv4 address that is not link-local and not on a loopback, virtual or VPN interface.
        // A working (Preferred) address wins over one on a disconnected adapter.
        public static string MainIpAddress()
        {
            string fallback = null;
            foreach (Dictionary<string, object> row in Wmi.Query(Wmi.Net, "SELECT IPAddress, InterfaceAlias, AddressState FROM MSFT_NetIPAddress WHERE AddressFamily=2"))
            {
                string ip = Wmi.Str(row, "IPAddress") ?? "";
                string alias = Wmi.Str(row, "InterfaceAlias") ?? "";
                if (ip.Length == 0 || ip.StartsWith("169.") || ip.StartsWith("127.") ||
                    System.Text.RegularExpressions.Regex.IsMatch(alias, "Loopback|vEthernet|VPN")) continue;
                if (Wmi.Num(row, "AddressState") == 4) return ip;
                if (fallback == null) fallback = ip;
            }
            return fallback;
        }
    }

    // How the viewer recognises the record of the computer it runs on.
    public class CurrentComputer
    {
        public string Uuid = "", Serial = "", Hostname = "";

        public static CurrentComputer Read()
        {
            CurrentComputer c = new CurrentComputer();
            try { c.Uuid = Identity.NormalizeUuid(Wmi.Str(Wmi.First(Wmi.Cimv2, "SELECT UUID FROM Win32_ComputerSystemProduct"), "UUID")) ?? ""; } catch (Exception) { }
            try
            {
                string serial = Wmi.Str(Wmi.First(Wmi.Cimv2, "SELECT SerialNumber FROM Win32_BIOS"), "SerialNumber");
                c.Serial = Identity.UsableSerial(serial) ? serial.Trim() : "";
            }
            catch (Exception) { }
            c.Hostname = (Environment.MachineName ?? "").Trim();
            return c;
        }

        public bool Matches(JsonObject data)
        {
            string uuid = Identity.NormalizeUuid(data["smbiosUuid"]) ?? "";
            if (uuid.Length == 0 && data.Text("computerIdSource") == "smbiosUuid") uuid = Identity.NormalizeUuid(data["computerId"]) ?? "";
            if (uuid.Length > 0 && Uuid.Length > 0) return uuid == Uuid;

            string serial = Identity.UsableSerial(data.Text("serial")) ? data.Text("serial").Trim() : "";
            if (serial.Length == 0 && data.Text("computerIdSource") == "serial" && Identity.UsableSerial(data.Text("computerId"))) serial = data.Text("computerId").Trim();
            if (serial.Length > 0 && Serial.Length > 0) return string.Equals(serial, Serial, StringComparison.OrdinalIgnoreCase);

            string hostname = (data.Text("hostname") ?? "").Trim();
            return hostname.Length > 0 && string.Equals(hostname, Hostname, StringComparison.OrdinalIgnoreCase);
        }
    }

    // USB disk with the serial number the device reports (youSBee).
    public class UsbDisk
    {
        public int Number;
        public string Name;
        public long Size;
        public string Serial;
        // The serial as USBSTOR has it, cut if long. Older FlashStashBee named its folders and kept its blacklist by it.
        public string InstanceSerial;

        // For the name of a backup folder: a long serial as its start and a hash of the whole, "04012BDE-7F3A91C2".
        public static string ShortSerial(string serial)
        {
            if (serial == null || serial.Length <= 24) return serial ?? "";
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
                return serial.Substring(0, 8) + "-" + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(serial.ToUpperInvariant())), 0, 4).Replace("-", "");
        }

        // This disk is meant by a serial written down earlier: the whole one or the cut one.
        public bool HasSerial(string serial)
        {
            return !string.IsNullOrEmpty(serial) && (string.Equals(serial, Serial, StringComparison.OrdinalIgnoreCase) || string.Equals(serial, InstanceSerial, StringComparison.OrdinalIgnoreCase));
        }

        public string VolumeName;
        public string DriveLetters;

        public static List<UsbDisk> List()
        {
            // The providers are independent. Starting the four queries together hides most of WMI's cold-start
            // latency instead of paying it once for every piece of the same USB-drive row.
            Task<List<Dictionary<string, object>>> devicesTask = Task.Run(() =>
                Wmi.Query(Wmi.Cimv2, "SELECT Index, PNPDeviceID FROM Win32_DiskDrive"));
            Task<List<Dictionary<string, object>>> volumesTask = Task.Run(() =>
                Wmi.Query(Wmi.Storage, "SELECT DriveLetter, FileSystemLabel FROM MSFT_Volume"));
            Task<List<Dictionary<string, object>>> partitionsTask = Task.Run(() =>
                Wmi.Query(Wmi.Storage, "SELECT DiskNumber, DriveLetter FROM MSFT_Partition"));
            Task<List<Dictionary<string, object>>> disksTask = Task.Run(() =>
                Wmi.Query(Wmi.Storage, "SELECT Number, FriendlyName, Size, BusType FROM MSFT_Disk WHERE BusType=7"));

            // GetAwaiter().GetResult() preserves the provider's original exception instead of wrapping it in
            // AggregateException; all tasks have already been started, so these waits are still concurrent.
            List<Dictionary<string, object>> deviceRows = devicesTask.GetAwaiter().GetResult();
            List<Dictionary<string, object>> volumeRows = volumesTask.GetAwaiter().GetResult();
            List<Dictionary<string, object>> partitionRows = partitionsTask.GetAwaiter().GetResult();
            List<Dictionary<string, object>> diskRows = disksTask.GetAwaiter().GetResult();
            Dictionary<long, string> deviceIds = new Dictionary<long, string>();
            foreach (Dictionary<string, object> row in deviceRows)
                deviceIds[Wmi.Num(row, "Index")] = Wmi.Str(row, "PNPDeviceID") ?? "";
            Dictionary<string, string> volumeLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Dictionary<string, object> row in volumeRows)
            {
                string letter = Wmi.Str(row, "DriveLetter");
                if (!string.IsNullOrEmpty(letter)) volumeLabels[letter] = Wmi.Str(row, "FileSystemLabel") ?? "";
            }
            Dictionary<long, List<string>> driveLetters = new Dictionary<long, List<string>>();
            foreach (Dictionary<string, object> row in partitionRows)
            {
                string letter = Wmi.Str(row, "DriveLetter");
                if (string.IsNullOrEmpty(letter)) continue;
                long number = Wmi.Num(row, "DiskNumber");
                List<string> letters;
                if (!driveLetters.TryGetValue(number, out letters)) { letters = new List<string>(); driveLetters[number] = letters; }
                letters.Add(letter);
            }
            List<UsbDisk> result = new List<UsbDisk>();
            foreach (Dictionary<string, object> row in diskRows)
            {
                UsbDisk d = new UsbDisk();
                d.Number = (int)Wmi.Num(row, "Number");
                d.Name = Wmi.Str(row, "FriendlyName") ?? "";
                d.Size = Wmi.Num(row, "Size");
                string id;
                deviceIds.TryGetValue(d.Number, out id);
                d.InstanceSerial = SerialFromDeviceId(id);
                d.Serial = FullSerial(d.InstanceSerial, ParentId(id));
                List<string> letters;
                if (driveLetters.TryGetValue(d.Number, out letters))
                {
                    d.DriveLetters = string.Join(", ", letters.ConvertAll(delegate (string letter) { return letter + ":"; }).ToArray());
                    d.VolumeName = string.Join(", ", letters.ConvertAll(delegate (string letter) { return volumeLabels.ContainsKey(letter) ? volumeLabels[letter].Trim() : ""; }).FindAll(delegate (string label) { return label.Length > 0; }).ToArray());
                }
                else { d.DriveLetters = ""; d.VolumeName = ""; }
                result.Add(d);
            }
            result.Sort(delegate (UsbDisk a, UsbDisk b) { return a.Number.CompareTo(b.Number); });
            return result;
        }

        // USBSTOR's instance holds the USB serial followed by the LUN suffix (it may be cut, see FullSerial).
        // Windows-generated instance IDs contain '&' and are not device serials.
        public static string SerialFromDeviceId(string pnpDeviceId)
        {
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(pnpDeviceId ?? "", @"^USBSTOR\\[^\\]+\\([^\\]+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!m.Success) return "";
            string serial = System.Text.RegularExpressions.Regex.Replace(m.Groups[1].Value, @"&\d*$", "");
            return serial.Contains("&") ? "" : serial;
        }

        // Windows cuts the instance ID of a USBSTOR disk to 63 characters, and a longer serial with it. The parent, the
        // USB device itself (USB\VID_...&PID_...\<serial>), keeps the whole serial.
        public static string FullSerial(string serial, string parentId)
        {
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(parentId ?? "", @"^USB\\[^\\]+\\([^\\]+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return !string.IsNullOrEmpty(serial) && m.Success && m.Groups[1].Value.StartsWith(serial, StringComparison.OrdinalIgnoreCase)
                ? m.Groups[1].Value.ToUpperInvariant() : serial;
        }

        // The instance ID of the parent device; "" if the device is gone or has none.
        static string ParentId(string deviceId)
        {
            uint device, parent;
            StringBuilder id = new StringBuilder(201);   // MAX_DEVICE_ID_LEN + 1
            return !string.IsNullOrEmpty(deviceId) && CM_Locate_DevNodeW(out device, deviceId, 0) == 0 && CM_Get_Parent(out parent, device, 0) == 0
                && CM_Get_Device_IDW(parent, id, id.Capacity, 0) == 0 ? id.ToString() : "";
        }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint device, string deviceId, uint flags);
        [DllImport("cfgmgr32.dll")] static extern int CM_Get_Parent(out uint parent, uint device, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_IDW(uint device, StringBuilder id, int length, uint flags);
    }
}
