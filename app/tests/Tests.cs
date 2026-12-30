// Checks of the program core, without touching the computer: run by tools\build.BAT.
// tests.exe --check-data <program folder>: compares record hashes with cloud-state.json of a real copy.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace CompInfo
{
    static class Tests
    {
        static int failures;
        static string here;

        static void Check(bool ok, string message)
        {
            if (ok) return;
            failures++;
            Console.WriteLine("FAIL: " + message);
        }

        static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            here = Path.GetDirectoryName(typeof(Tests).Assembly.Location);
            if (args.Length == 2 && args[0] == "--check-data") return CheckData(args[1]);
            if (args.Length == 1 && args[0] == "--security-smoke") return SecuritySmoke();
            if (args.Length == 1 && args[0] == "--recycle-smoke") return RecycleSmoke();
            if (args.Length == 2 && args[0] == "--fake-cloud") return FakeCloudSession(args[1]);
            string fixtures = args.Length > 0 ? args[0] : Path.Combine(here, @"..\app\tests");
            Run("JSON hashes match PowerShell", delegate { HashesMatchPowerShell(fixtures); });
            Run("JSON round trip", JsonRoundTrip);
            Run("record ids and file names", RecordIds);
            Run("computer identity", IdentityMatching);
            Run("CSV export matches PowerShell", delegate { CsvMatchesPowerShell(fixtures); });
            Run("network profiles", Profiles);
            Run("free addresses from the database", FreeAddresses);
            Run("USB serial numbers", UsbSerials);
            Run("USB drive list", UsbDriveList);
            Run("device list", DeviceListing);
            Run("collected record", CollectedRecord);
            Run("search in any alphabet", LooseSearchMatches);
            Run("cloud state", CloudStateFile);
            Run("computer names", ComputerNames);
            Run("a join goes on after the rename", JoinAfterRename);
            Run("a domain account refused by Windows", RefusedAccount);
            Run("trigger words", TriggerWordList);
            Run("trigger words from the cloud", TriggerWordsFromCloud);
            Run("security document scan", SecurityDocumentScan);
            Run("deleting found documents", DocumentDeletion);
            Run("found documents by user and place", DocumentPlaces);
            Run("the bins of other users", OtherUsersBins);
            Run("document search", DocumentSearchFiles);
            Run("standalone SUSpector", StandaloneSuspector);
            Run("toolbox sections", ToolboxSections);
            Run("SUSpector update install", SuspectorInstall);
            Run("youSBee GitHub releases and portable update", delegate { PortableUpdate("youSBee", "yousbee-v", "flashstashbee-v"); });
            Run("FlashStashBee GitHub releases and portable update", delegate { PortableUpdate("FlashStashBee", "flashstashbee-v", "yousbee-v"); });
            Run("record differences and merge", Differences);
            Run("program files and versions", ProgramFiles);
            Run("program update install", InstallRelease);
            Run("synchronization with a fake cloud", Synchronization);
            Run("automatic synchronization", AutomaticSynchronization);
            Run("the key bound to the drive", BoundKey);
            Run("translations cover the interface", delegate { Translations(Path.Combine(fixtures, "..")); });
            Run("settings file", SettingsFile);
            Console.WriteLine(failures == 0 ? "All checks passed." : failures + " check(s) failed.");
            return failures == 0 ? 0 : 1;
        }

        static void Run(string name, Action test)
        {
            int before = failures;
            try { test(); }
            catch (Exception e) { failures++; Console.WriteLine("FAIL: " + name + ": " + e); }
            Console.WriteLine((failures == before ? "ok    " : "FAILED ") + name);
        }

        // Runs the read-only security review against the current computer. This is not part of the
        // regular build because the document scan can take a while; it is useful before a release.
        static int SecuritySmoke()
        {
            foreach (SecurityCheck check in SecurityAudit.Run(delegate (string title) { Console.WriteLine("checking " + title); }))
                Console.WriteLine(check.Level + "\t" + check.Title + "\t" + check.Summary +
                    (check.Level == SecurityLevel.Error ? "\t" + check.Details : ""));
            return 0;
        }

        static int RecycleSmoke()
        {
            List<RecycleFile> files = RecycleBin.Files();
            Console.WriteLine("Recycle Bin items available through Windows Shell: " + files.Count);
            var drives = new List<string>();
            foreach (DriveInfo drive in DriveInfo.GetDrives())
                if (drive.IsReady && drive.DriveType == DriveType.Fixed) drives.Add(drive.RootDirectory.FullName);
            var denied = new List<string>();
            string mine = System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;
            Console.WriteLine("Items in the bins of the other users: " + RecycleFolders.Files(drives, mine, denied).Count + "; denied: " + string.Join(", ", denied.ToArray()));
            Console.WriteLine("Own bin read as folders: " + RecycleFolders.Files(drives, null, new List<string>()).Count + " items (other users included)");
            return 0;
        }

        static string TempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "comp-info-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        static void WriteRecord(string dir, string name, string json)
        {
            File.WriteAllText(Path.Combine(dir, name), json, new UTF8Encoding(true));
        }

        // Expected values were produced by Get-RecordHash / Get-CanonicalJson of the PowerShell version.
        static void HashesMatchPowerShell(string fixtures)
        {
            IList records = (IList)Json.Parse(File.ReadAllText(Path.Combine(fixtures, "hash-records.json"), Encoding.UTF8));
            string[] expected = File.ReadAllLines(Path.Combine(fixtures, "hash-expected.txt"), Encoding.UTF8);
            Check(records.Count == expected.Length, "fixture count");
            for (int i = 0; i < records.Count && i < expected.Length; i++)
            {
                string hash = expected[i].Substring(0, 64);
                string canonical = expected[i].Substring(66);
                Check(Json.Canonical(records[i]) == canonical, "canonical JSON of record " + i + ":\n  " + Json.Canonical(records[i]) + "\n  " + canonical);
                Check(Json.Hash(records[i]) == hash, "hash of record " + i);
            }
        }

        static void JsonRoundTrip()
        {
            JsonObject o = Json.ParseObject("{\"b\":1,\"a\":[true,null,\"т<е>кст\",1.50,{\"x\":{}}],\"c\":\"\"}");
            string pretty = Json.Pretty(o);
            JsonObject back = Json.ParseObject(pretty);
            Check(Json.Hash(o) == Json.Hash(back), "hash changes after a write");
            Check(back.Names[0] == "b" && back.Names[1] == "a", "field order is lost");
            Check(Json.Compact(back) == "{\"b\":1,\"a\":[true,null,\"т\\u003cе\\u003eкст\",1.50,{\"x\":{}}],\"c\":\"\"}", "compact form: " + Json.Compact(back));
            back["a"] = null;
            back.Remove("b");
            back["d"] = "new";
            Check(string.Join(",", back.Names) == "a,c,d", "set/remove order");
            bool refused = false;
            try { Json.ParseObject("{\"a\":1,\"A\":2}"); } catch (FormatException) { refused = true; }
            Check(refused, "fields differing only by case must be refused, as PowerShell does");
        }

        static void RecordIds()
        {
            JsonObject withId = Json.ParseObject("{\"computerId\":\"ID-1\"}");
            Check(Records.CloudId(withId, "other.json") == "ID-1", "computerId wins");
            Check(Records.CloudId(Json.ParseObject("{\"computerId\":\" \"}"), "O.E.M..json") == "O.E.M.", "legacy id from file name");
            Check(Records.SafeFileName("a/b:c*d.") == "a_b_c_d..json", "safe file name: " + Records.SafeFileName("a/b:c*d."));
        }

        static void IdentityMatching()
        {
            string dir = TempDir();
            try
            {
                const string uuid = "03341FE8-9B79-4CC9-8CBD-A82BDD18C277";
                const string win = "11111111-2222-3333-4444-555555555555";
                Identity.Result fresh = Identity.Find(uuid.ToLowerInvariant(), "SER1", win, dir);
                Check(fresh.Id == uuid && fresh.Source == "smbiosUuid" && fresh.Path == null, "new computer by UUID");
                Check(Identity.Find(null, "To be filled by O.E.M.", win, dir).Id == "WINDOWS-" + win, "placeholder serial falls back to Windows ID");
                Check(Identity.Find("FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF", " SER2 ", win, dir).Id == "SER2", "invalid UUID falls back to serial");

                WriteRecord(dir, "OLD-HOST.json", "{\"computerId\":\"OLD-HOST\",\"computerIdSource\":\"hostname\",\"hostname\":\"pc1\",\"smbiosUuid\":\"" + uuid + "\"}");
                Identity.Result old = Identity.Find(uuid, "SER1", win, dir);
                Check(old.Id == "OLD-HOST" && old.Source == "legacyId" && old.Path.EndsWith("OLD-HOST.json"), "old cloud key is kept");

                // Same serial but another valid UUID: a different computer.
                Identity.Result other = Identity.Find("A3341FE8-9B79-4CC9-8CBD-A82BDD18C277", "SER1", "99999999-2222-3333-4444-555555555555", dir);
                Check(other.Path == null, "serial must not match a record with another UUID");

                WriteRecord(dir, "dup.json", "{\"computerId\":\"DUP\",\"windowsMachineGuid\":\"" + win + "\"}");
                bool refused = false;
                string why = "";
                List<string> ids = null;
                try { Identity.Find(uuid, "SER1", win, dir); } catch (DuplicateRecordsException e) { refused = true; why = e.Message; ids = e.Ids; }
                Check(refused, "two records of one computer must stop the collection");
                Check(why.Contains("OLD-HOST (pc1)") && why.Contains("DUP (?)") && why.Contains("веб-интерфейсе"), "duplicates are named: " + why);
                Check(ids != null && ids.Count == 2 && ids.Contains("OLD-HOST") && ids.Contains("DUP"), "the ids for the web links");
                Check(Records.CardUrl(dir, "C/1 x") == "https://comp-info.chagear.top/#/devices/C%2F1%20x", "web card link: " + Records.CardUrl(dir, "C/1 x"));
                File.Delete(Path.Combine(dir, "dup.json"));

                // One record in two files (a copied data\ next to a record just saved): merged into the file of the id.
                WriteRecord(dir, uuid + ".json", "{\"computerId\":\"OLD-HOST\",\"hostname\":\"pc1-new\",\"smbiosUuid\":\"" + uuid +
                    "\",\"collectedAt\":\"2026-11-20T23:10:00+02:00\",\"createdAt\":\"2026-11-20T23:10:00+02:00\",\"comment\":\"\"}");
                WriteRecord(dir, "OLD-HOST.json", "{\"computerId\":\"OLD-HOST\",\"computerIdSource\":\"hostname\",\"hostname\":\"pc1\",\"smbiosUuid\":\"" + uuid +
                    "\",\"collectedAt\":\"2026-11-17T11:45:00+02:00\",\"createdAt\":\"2026-11-01T09:00:00+02:00\",\"comment\":\"старый\",\"inventoried\":true}");
                Identity.Result merged = Identity.Find(uuid, "SER1", win, dir);
                JsonObject kept = Files.ReadRecord(merged.Path);
                Check(merged.Merged == 2 && merged.Id == "OLD-HOST" && merged.Path.EndsWith("OLD-HOST.json") && !File.Exists(Path.Combine(dir, uuid + ".json")),
                    "one record in two files kept in the file of its id: " + merged.Path);
                Check(kept.Text("hostname") == "pc1-new" && kept.Text("createdAt") == "2026-11-01T09:00:00+02:00" && kept.Text("comment") == "старый" &&
                    kept["inventoried"] is bool, "the newest collection with the earliest creation, the comment and the web marks: " + Json.Compact(kept));
                string[] backups = Directory.GetDirectories(Path.Combine(dir, ".duplicates"));
                Check(backups.Length == 1 && Directory.GetFiles(backups[0]).Length == 2, "both old files are kept in data\\.duplicates");

                string legacyDir = TempDir();
                WriteRecord(legacyDir, "PC-7.json", "{\"hostname\":\"PC-7\",\"serial\":\"Default string\"}");
                List<Identity.Match> legacy = Identity.FindUnboundLegacy(legacyDir, "pc-7");
                Check(legacy.Count == 1 && legacy[0].Id == "PC-7", "unbound legacy record by host name");
                Directory.Delete(legacyDir, true);
            }
            finally { Directory.Delete(dir, true); }
        }

        // Expected file was written by export-comp-info.ps1 of the former console version from the same fixture records.
        static void CsvMatchesPowerShell(string fixtures)
        {
            string output = Path.Combine(TempDir(), "out.csv");
            int n = CsvExport.Write(Path.Combine(fixtures, "export-data"), output, new CloudState(), ';');
            Check(n == 3, "exported count");
            byte[] actual = File.ReadAllBytes(output);
            byte[] expected = File.ReadAllBytes(Path.Combine(fixtures, "export-expected.csv"));
            Check(Encoding.UTF8.GetString(actual) == Encoding.UTF8.GetString(expected), "CSV differs:\n" + Encoding.UTF8.GetString(actual) + "\nexpected:\n" + Encoding.UTF8.GetString(expected));
            Check(actual.Length > 3 && actual[0] == 0xEF, "CSV must start with a UTF-8 BOM for Excel");
            bool refused = false;
            try { CsvExport.Write(Path.Combine(fixtures, "export-data"), output, new CloudState(), ';'); } catch (IOException) { refused = true; }
            Check(refused, "an existing export must not be overwritten");
            Directory.Delete(Path.GetDirectoryName(output), true);
        }

        static void Profiles()
        {
            Check(NetworkProfiles.MaskFromPrefix(25) == "255.255.255.128" && NetworkProfiles.MaskFromPrefix(0) == "0.0.0.0", "subnet mask");
            string dir = TempDir();
            string path = Path.Combine(dir, "network-profiles.json");
            File.WriteAllText(path, "{\"key\":\"network\",\"value\":{\"firstOctet\":10,\"segments\":[111,112],\"domainCheckHost\":\"dc.example\"," +
                "\"locations\":[{\"name\":\"Штаб\",\"thirdOctet\":171,\"prefixLength\":25,\"gatewayOctet\":129,\"firstHostOctet\":130,\"lastHostOctet\":254,\"dnsServers\":[\"10.121.1.2\"]}," +
                "{\"name\":\"Склад\",\"thirdOctet\":5,\"prefixLength\":24,\"gatewayOctet\":1,\"firstHostOctet\":2,\"lastHostOctet\":200,\"dnsServers\":[],\"segments\":[113]}]}}", Encoding.UTF8);
            NetworkProfiles p = NetworkProfiles.Read(path);
            Check(!p.Missing && p.Locations.Count == 2 && p.DomainCheckHost == "dc.example" && p.DomainName == "dc.example", "profiles read, domain falls back to the check host");
            Check(p.IsOfficeAddress("10.112.171.200") && !p.IsOfficeAddress("10.112.171.100") && !p.IsOfficeAddress("10.113.171.200"), "office address by common segments");
            Check(p.IsOfficeAddress("10.113.5.20") && !p.IsOfficeAddress("10.111.5.20"), "office address by own segments");
            NetworkProfiles.Location office;
            int segment, host;
            Check(p.Match("10.112.171.200", out office, out segment, out host) && office.Name == "Штаб" && segment == 112 && host == 200, "current address picks office, segment and computer");
            Check(p.Match("10.113.5.20", out office, out segment, out host) && office.Name == "Склад" && segment == 113 && host == 20, "current address in an office with own segments");
            Check(!p.Match("10.112.171.129", out office, out segment, out host) && office == null, "the gateway is not a computer address");
            Check(!p.Match("10.112.171.100", out office, out segment, out host) && !p.Match("192.168.1.10", out office, out segment, out host) &&
                !p.Match("", out office, out segment, out host) && !p.Match("fe80::1", out office, out segment, out host), "foreign addresses leave the form as it is");
            Func<string, string> mark = a => { ValueMark v = ValueMark.Address(a, p, new ComputerPolicy()); return v == null ? null : v.Kind + ":" + v.Text; };
            Check(mark("10.112.171.200") == "Good:Штаб" && mark("10.113.5.20") == "Good:Склад", "mark of an office address: " + mark("10.112.171.200"));
            string router = "Info:" + L.T("за роутером (NAT)");
            Check(mark("192.168.1.10") == router && mark("172.16.0.5") == router && mark("172.32.0.5") == "Warn:" + L.T("внешний адрес"), "mark of an address behind a router");
            Check(mark("10.193.104.5") == "Muted:" + L.T("неизвестная сеть") && ValueMark.Address("10.193.104.5", new NetworkProfiles(), new ComputerPolicy()) == null, "mark of an unknown internal network");
            Check(mark("10.100.22.5") == "Info:" + L.T("провайдер ОКП"), "mark of the provider");
            Check(mark("100.92.1.1") == "Muted:" + L.T("VPN или NAT провайдера") && mark("100.128.1.1") == "Warn:" + L.T("внешний адрес"), "mark of a provider address");
            Check(mark("") == null && mark(null) == null && mark("169.254.1.1") == null && mark("fe80::1") == null, "no mark without an address");
            Func<string, bool, string, string> named = (n, member, d) => { ValueMark v = ValueMark.Name(n, member, d, new ComputerPolicy()); return v.Kind + ":" + v.Text; };
            Check(named("FR-042-TOC3", true, "gu.gvardia.mvs") == "Good:" + L.T("сеть GU") && named("fr-042-toc3", true, "MOSI.gvardia.mvs") == "Good:" + L.T("закрытая сеть") &&
                named("EIF-042-006-PET", true, "gu.gvardia.mvs") == "Good:" + L.T("удалённый доступ") && named("IF-042-PET", false, "WORKGROUP") == "Good:" + L.T("интернет"), "mark of a right name");
            Check(named("FR-042-TOC3", false, "WORKGROUP") == "Warn:FR" + L.T(", но не в домене") && named("IF-042-PET", true, "gu.gvardia.mvs") == "Warn:IF" + L.T(", но в домене"), "mark of a name that does not fit the domain");
            Check(named("DESKTOP-26ABC", false, "WORKGROUP") == "Warn:" + L.T("не по правилам") && named("ENH-042-PETR", true, "gu.gvardia.mvs") == "Warn:" + L.T("не по правилам"), "mark of a wrong name");
            Check(ValueMark.Name("IF-042-PET", null, null, new ComputerPolicy()).Kind == "Good" && ValueMark.Name("", false, null, new ComputerPolicy()) == null, "mark of a name without the membership");
            Check(ValueMark.Mac(new Adapter { Wifi = true, Hardware = true }).Text == "WiFi" && ValueMark.Mac(new Adapter { Wired = true, Hardware = true }).Text == L.T("кабель") &&
                ValueMark.Mac(new Adapter { Wired = true }).Kind == "Muted" && ValueMark.Mac(null) == null, "mark of the adapter");
            JsonObject home = Json.ParseObject("{\"hostname\":\"DESKTOP-26ABC\",\"ip\":\"10.100.22.5\",\"windows\":\"Microsoft Windows 10 Home\",\"partOfDomain\":false,\"domain\":\"WORKGROUP\",\"mac\":\"40-D1-00-00-00-02\"}");
            Func<string, int> count = f => ValueMark.ForField(home, f, p, new ComputerPolicy()).Count;
            Check(count("windows") == 2 && count("hostname") == 1 && count("ip") == 1 && count("domain") == 1 && count("mac") == 0 && count("serial") == 0, "marks of the fields of a record");
            Check(ValueMark.ForField(Json.ParseObject("{\"hostname\":\"\"}"), "domain", p, new ComputerPolicy()).Count == 0, "no marks in an old record");
            Adapter vpn = new Adapter { Status = "Up", Mac = "00-FF-00-00-00-01", Wired = true }, card = new Adapter { Status = "Up", Mac = "40-D1-00-00-00-02", Hardware = true, Wired = true },
                off = new Adapter { Status = "Disabled", Mac = "40-D1-00-00-00-03", Hardware = true };
            Check(Adapter.Main(new[] { vpn, off, card }) == card && Adapter.Main(new[] { off, vpn }) == vpn && Adapter.Main(new[] { off }) == null, "the MAC address of a physical adapter first");
            Check(ValueMark.Edition("Майкрософт Windows 11 Домашняя") != null && ValueMark.Edition("Майкрософт Windows 11 Home") != null && ValueMark.Edition("Microsoft Windows 11 Pro") == null, "mark of a Home edition");
            Func<string, string> windows = c => { ValueMark v = ValueMark.Windows(c); return v == null ? null : v.Kind; };
            Check(windows("Майкрософт Windows 11 Pro") == "Good" && windows("Microsoft Windows 10 Pro") == "Warn" && windows("Microsoft Windows 8.1 Pro") == "Bad" &&
                windows("Microsoft Windows 10 Enterprise LTSC") == null && windows("Microsoft Windows Server 2019 Standard") == null && windows(null) == null, "mark of the Windows version");
            Check(NetworkProfiles.Read(Path.Combine(dir, "none.json")).Missing && NetworkProfiles.Read(Path.Combine(dir, "none.json")).DomainName == null, "missing profiles");
            File.WriteAllText(path, "{\"value\":{\"domainCheckHost\":\"10.0.0.1\",\"domainName\":\" Corp.Example \",\"locations\":[{\"name\":\"A\",\"thirdOctet\":1}]}}", Encoding.UTF8);
            Check(NetworkProfiles.Read(path).DomainName == "corp.example", "domain from the «Домен» field");
            File.WriteAllText(path, "{\"value\":{\"domainCheckHost\":\"10.0.0.1\",\"locations\":[{\"name\":\"A\",\"thirdOctet\":1}]}}", Encoding.UTF8);
            Check(NetworkProfiles.Read(path).DomainName == null, "an IP address is not a domain");
            Directory.Delete(dir, true);
        }

        static void FreeAddresses()
        {
            string dir = TempDir();
            string path = Path.Combine(dir, "network-profiles.json");
            File.WriteAllText(path, "{\"value\":{\"firstOctet\":10,\"segments\":[111,112]," +
                "\"locations\":[{\"name\":\"Штаб\",\"tk\":\"ТК1\",\"thirdOctet\":171,\"prefixLength\":25,\"gatewayOctet\":129,\"firstHostOctet\":130,\"lastHostOctet\":133,\"dnsServers\":[\"10.121.1.2\"]}]," +
                "\"reservedAddresses\":[{\"address\":\"10.111.171.130\",\"note\":\"камера\"},{\"address\":\"10.112.171.130\",\"note\":\"\"}]}}", Encoding.UTF8);
            NetworkProfiles p = NetworkProfiles.Read(path);
            NetworkProfiles.Location l = p.Locations[0];
            Check(l.Tk == "ТК1" && p.Reserved.Count == 2 && p.Reserved["10.111.171.130"] == "камера", "telecom room and reserved addresses are read");
            Check(p.Address(l, 112, 130) == "10.112.171.130" && p.Gateway(l, 112) == "10.112.171.129", "address and gateway of an office");
            string data = Path.Combine(dir, "data");
            Directory.CreateDirectory(data);
            WriteRecord(data, "A.json", "{\"computerId\":\"A\",\"hostname\":\"FR-042-A\",\"ip\":\"10.112.171.130\"}");
            WriteRecord(data, "B.json", "{\"computerId\":\"B\",\"hostname\":\"FR-042-B\",\"ip\":\"10.112.171.131\"}");
            WriteRecord(data, "OWN.json", "{\"computerId\":\"OWN\",\"hostname\":\"IF-042-OWN\",\"ip\":\"10.112.171.132\"}");
            WriteRecord(data, "C.json", "{\"computerId\":\"C\",\"ip\":null}");
            File.WriteAllText(Path.Combine(data, "broken.json"), "{", Encoding.UTF8);
            Adapter cable = new Adapter { Name = "Ethernet", Hardware = true, Wired = true, Status = "Up" }, wifi = new Adapter { Name = "Wi-Fi", Hardware = true, Wifi = true, Status = "Up" },
                tap = new Adapter { Name = "TAP", Wired = true, Status = "Up" };
            string cableIp = "10.112.171.130";
            Func<Adapter, string> ipOf = delegate (Adapter a) { return a == wifi ? "192.168.1.5" : a == tap ? "10.112.171.140" : cableIp; };
            Check(WifiConflict.WithOffice(new[] { cable, wifi }, p, ipOf) == "Wi-Fi", "WiFi next to the office cable");
            Check(WifiConflict.WithOffice(new[] { tap, wifi }, p, ipOf) == null, "WiFi with VPN is not a conflict");
            cableIp = "192.168.1.6";
            Check(WifiConflict.WithOffice(new[] { cable, wifi }, p, ipOf) == null, "a cable of another network");
            cableIp = null;
            Check(WifiConflict.WithOffice(new[] { cable, wifi }, p, ipOf) == null, "a cable without an address");
            cableIp = "10.112.171.130"; cable.Status = "Disconnected";
            Check(WifiConflict.WithOffice(new[] { cable, wifi }, p, ipOf) == null && WifiConflict.Connected(new[] { cable, wifi }) == "Wi-Fi", "an unplugged cable");
            cable.Status = "Up"; wifi.Status = "Disconnected";
            Check(WifiConflict.WithOffice(new[] { cable, wifi }, p, ipOf) == null && WifiConflict.Connected(new[] { cable, wifi }) == null, "WiFi without a connection");
            AddressBook book = AddressBook.Read(data, Path.Combine(data, "OWN.json"));
            Check(book.Owner("10.112.171.130") == "FR-042-A" && book.Owner("10.112.171.132") == null, "own record does not take its address");
            Check(book.Names.Contains("FR-042-A") && !book.Names.Contains("IF-042-OWN"), "names of the other computers");
            Check(book.FirstFree(p, l, 112, -1, null) == 132, "first free address: " + book.FirstFree(p, l, 112, -1, null));
            Check(book.FirstFree(p, l, 112, 132, null) == 133, "next free address");
            Check(book.FirstFree(p, l, 112, 133, null) == 132, "next free address goes round the range");
            Check(book.FirstFree(p, l, 112, -1, new[] { "10.112.171.132" }) == 133, "address found in use on the network is skipped");
            Check(book.FirstFree(p, l, 111, -1, null) == 130, "another segment is free");
            book.AddReserved(p);
            Check(book.FirstFree(p, l, 111, -1, null) == 131, "a reserved address is not free");
            Check(book.Owner("10.111.171.130").Contains("камера") && book.Owner("10.112.171.130") == "FR-042-A", "a record names its address before the reserved list");
            File.WriteAllText(path, "{\"value\":{\"locations\":[{\"name\":\"A\",\"thirdOctet\":1}],\"reservedAddresses\":[" +
                "{\"address\":\"10.1.1.254\",\"lastAddress\":\"10.1.2.1\",\"note\":\"принтеры\"}," +
                "{\"address\":\"10.1.3.1\",\"lastAddress\":\"10.1.9.1\",\"note\":\"too long\"},{\"address\":\"10.1.4.5\",\"lastAddress\":\"x\"}]}}", Encoding.UTF8);
            NetworkProfiles ranges = NetworkProfiles.Read(path);
            Check(ranges.Reserved.Count == 6 && ranges.Reserved["10.1.2.0"] == "принтеры" && ranges.Reserved.ContainsKey("10.1.2.1") &&
                ranges.Reserved.ContainsKey("10.1.3.1") && !ranges.Reserved.ContainsKey("10.1.3.2") && ranges.Reserved.ContainsKey("10.1.4.5"),
                "a reserved range takes all its addresses; a broken one only its first: " + string.Join(",", ranges.Reserved.Keys));
            book.Add("10.112.171.132, 10.112.171.133", "X");
            Check(book.FirstFree(p, l, 112, -1, null) == -1, "whole range taken");
            Check(AddressBook.Read(Path.Combine(dir, "none"), null).Used.Count == 0, "no data folder");
            Directory.Delete(dir, true);

            LanSetup.State s = new LanSetup.State();
            s.Ip = "10.112.171.132"; s.Mask = "255.255.255.128"; s.Gateway = "10.112.171.129"; s.Dns.Add("10.121.1.2");
            List<string> dns = new List<string> { "10.121.1.2" };
            Check(LanSetup.Configured(s, "10.112.171.132", "255.255.255.128", "10.112.171.129", dns), "same static settings need no change");
            Check(!LanSetup.Configured(s, "10.112.171.133", "255.255.255.128", "10.112.171.129", dns), "another address is a change");
            s.Dhcp = true;
            Check(!LanSetup.Configured(s, "10.112.171.132", "255.255.255.128", "10.112.171.129", dns), "DHCP is a change");

            string leave = ComputerChange.LeaveScript("WORKGROUP");
            Check(leave.Contains("FUnjoinOptions = [uint32]0") && leave.Contains("Name = 'WORKGROUP'") && !leave.Contains("Read-Secret") && !leave.Contains("Remove-Computer"),
                "leaving uses no domain account and does not touch the AD object");
        }

        static void UsbSerials()
        {
            Check(UsbDisk.SerialFromDeviceId(@"USBSTOR\DISK&VEN_GENERAL&PROD_USB_DISK&REV_5.00\7&2A5A8D4F&0") == "", "generated id is not a serial");
            Check(UsbDisk.SerialFromDeviceId(@"USBSTOR\DISK&VEN_KINGSTON&PROD_DT&REV_PMAP\408D5C1EB2F1E12039CF0A27&0") == "408D5C1EB2F1E12039CF0A27", "serial with LUN");
            Check(UsbDisk.SerialFromDeviceId(@"SCSI\DISK&VEN_NVME\5&1") == "", "not a USB disk");
            Check(UsbDisk.FullSerial(UsbDisk.SerialFromDeviceId(@"USBSTOR\DISK&VEN_SANDISK&PROD_ULTRA&REV_1.00\04012BDECE3BEC11BAFC81AF70BBDE5BA077B1757C0948D39789700C292CF24"), @"USB\VID_0781&PID_558A\04012bdece3bec11bafc81af70bbde5ba077b1757c0948d39789700c292cf2483143000000000000000000001348e614000675188a55810769b2057b") == "04012BDECE3BEC11BAFC81AF70BBDE5BA077B1757C0948D39789700C292CF2483143000000000000000000001348E614000675188A55810769B2057B", "a long serial cut by Windows comes from the parent");
            string longSerial = new string('A', 70);
            Check(UsbDisk.ShortSerial("408D5C1EB2F1E12039CF0A27") == "408D5C1EB2F1E12039CF0A27" && UsbDisk.ShortSerial("") == "", "an ordinary serial stays in the folder name");
            Check(System.Text.RegularExpressions.Regex.IsMatch(UsbDisk.ShortSerial(longSerial), "^AAAAAAAA-[0-9A-F]{8}$") && UsbDisk.ShortSerial(longSerial) == UsbDisk.ShortSerial(longSerial.ToLowerInvariant()).ToUpperInvariant() &&
                UsbDisk.ShortSerial(longSerial) != UsbDisk.ShortSerial(longSerial + "B"), "a long serial is shortened, another end gives another name");
            UsbDisk cut = new UsbDisk { Serial = "ABCDEF", InstanceSerial = "ABCD" };
            Check(cut.HasSerial("abcdef") && cut.HasSerial("ABCD") && !cut.HasSerial("ABC") && !cut.HasSerial("") && !new UsbDisk { Serial = "", InstanceSerial = "" }.HasSerial(""), "a drive by its whole or cut serial");
            Check(UsbDisk.FullSerial("ABC", @"USB\ROOT_HUB30\4&1&0&0") == "ABC", "another parent leaves the serial");
            Check(UsbDisk.FullSerial("", @"USB\VID_0781&PID_558A\04012bdece3bec11bafc81af70bbde5ba077b1757c0948d39789700c292cf2483143000000000000000000001348e614000675188a55810769b2057b") == "", "no serial stays none");
        }

        // The list of «USB-накопители»: removed drives stay, new ones are marked, «Обновить» starts over.
        static void UsbDriveList()
        {
            Func<int, string, string, UsbDisk> disk = delegate (int number, string name, string serial)
            {
                UsbDisk d = new UsbDisk();
                d.Number = number; d.Name = name; d.Serial = serial; d.Size = 8L << 30; d.VolumeName = ""; d.DriveLetters = "E:";
                return d;
            };
            UsbList list = new UsbList();
            Check(list.Merge(new List<UsbDisk> { disk(1, "Kingston", "AAA") }, false).Count == 0, "drives present at start are not new");
            List<UsbEntry> arrived = list.Merge(new List<UsbDisk> { disk(1, "Kingston", "AAA"), disk(2, "Generic", "") }, false);
            Check(arrived.Count == 1 && arrived[0].Key == "disk:2|Generic" && !arrived[0].HasSerial, "a new drive without a serial is keyed by disk and name");
            list.Merge(new List<UsbDisk> { disk(2, "Generic", "") }, false);
            Check(list.Entries.Count == 2 && !list.Entries[0].Connected && list.AnyRemoved, "a removed drive stays, not connected");
            // the same drive plugged in again (another disk number): the same row, connected and lit up again
            arrived = list.Merge(new List<UsbDisk> { disk(3, "Kingston", "AAA"), disk(2, "Generic", "") }, false);
            Check(list.Entries.Count == 2 && list.Entries[0].Connected && list.Entries[0].Disk.Number == 3 && arrived.Count == 1, "a drive back again");
            list.Merge(new List<UsbDisk> { disk(2, "Generic", "") }, false);
            Check(list.Merge(new List<UsbDisk> { disk(2, "Generic", "") }, true).Count == 0 && list.Entries.Count == 1 && !list.AnyRemoved,
                "«Обновить» forgets the removed drives and lights nothing up");
            UsbDisk labelled = disk(4, "SanDisk Ultra", "BBB");
            labelled.VolumeName = "WORK";
            Check(UsbList.Name(labelled) == "WORK" && UsbList.FullName(labelled) == "WORK — SanDisk Ultra" && UsbList.Name(disk(5, "X", "")) == "X", "names");
        }

        // «База устройств»: repeats across the base, filters, search in any alphabet, order, naming policy, the comment.
        static void DeviceListing()
        {
            string root = Path.Combine(Path.GetTempPath(), "compinfo-devices-" + Guid.NewGuid().ToString("N"));
            string data = Path.Combine(root, "data");
            Directory.CreateDirectory(data);
            try
            {
                Action<string, string> write = delegate (string name, string json) { File.WriteAllText(Path.Combine(data, name + ".json"), json, new UTF8Encoding(false)); };
                write("a", "{\"computerId\":\"A\",\"hostname\":\"IF-042-PC1\",\"ip\":\"10.0.0.10\",\"serial\":\"S1\",\"esetInstalled\":true,\"inventoried\":true,\"comment\":\"кабинет 12\"}");
                write("b", "{\"computerId\":\"B\",\"hostname\":\"if-042-pc1\",\"ip\":\"10.0.0.9\",\"serial\":\"S2\",\"esetInstalled\":false,\"username\":\"petrov\"}");
                write("c", "{\"computerId\":\"C\",\"hostname\":\"DESKTOP-AB12\",\"ip\":\"10.0.0.9\",\"serial\":\"S3\"}");
                write("d", "{\"computerId\":\"D\",\"hostname\":\"BAD\",\"ip\":\"10.0.0.100\",\"serial\":\"S3\",\"esetInstalled\":true}");
                DeviceList list = new DeviceList();
                list.Load(root);
                Check(list.All.Count == 4 && list.Warnings.Count == 0, "records read");
                Func<int, int, int, List<string>, string> ids = delegate (int eset, int inventory, int repeats, List<string> words)
                {
                    List<string> result = new List<string>();
                    foreach (RecordFile r in list.Shown(words ?? new List<string>(), eset, inventory, repeats, 0, false)) result.Add(r.Id);
                    return string.Join(",", result.ToArray());
                };
                Check(list.RepeatFilters[1].EndsWith("1") && list.RepeatFilters[2].EndsWith("1") && list.RepeatFilters[3].EndsWith("1"), "one repeated IP, name and serial");
                Check(ids(0, 0, 1, null) == "C,B", "repeated IP, ordered by name");
                Check(ids(0, 0, 2, null) == "A,B", "repeated names, case does not matter");
                Check(ids(0, 0, 3, null) == "D,C", "repeated serial numbers, ordered by name");
                Check(ids(1, 0, 0, null) == "D,A" && ids(2, 0, 0, null) == "B" && ids(3, 0, 0, null) == "C", "ESET filter");
                Check(ids(0, 1, 0, null) == "A" && ids(0, 2, 0, null) == "D,C,B", "inventory filter");
                Check(ids(0, 0, 0, LooseSearch.Words("кабинет")) == "A" && ids(0, 0, 0, LooseSearch.Words("петров")) == "B", "search in any alphabet");
                List<string> byIp = new List<string>();
                foreach (RecordFile r in list.Shown(new List<string>(), 0, 0, 0, 1, false)) byIp.Add(r.Id);
                Check(string.Join(",", byIp.ToArray()) == "C,B,A,D", "IP order is numeric, ties by name: " + string.Join(",", byIp.ToArray()));
                Check(DeviceList.HostIssue("IF-042-PC1") == null && DeviceList.HostIssue("DESKTOP-AB12") != null && DeviceList.HostIssue("BAD") != null, "naming policy");
                Check(DeviceList.Recent(DateTime.Now.AddDays(-2).ToString("o")) && !DeviceList.Recent(DateTime.Now.AddDays(-9).ToString("o")), "collected during 7 days");
                RecordFile b = list.All.Find(delegate (RecordFile r) { return r.Id == "B"; });
                RecordFile saved = DeviceList.SaveComment(b, "новый", list.Cloud);
                Check(saved.Data.Text("comment") == "новый" && saved.Data.Text("username") == "petrov", "comment saved, other fields kept");
            }
            finally { Directory.Delete(root, true); }
        }

        static void CollectedRecord()
        {
            Collection c = new Collection();
            c.Snapshot = new ComputerSnapshot();
            c.Snapshot.Hostname = "IF-042-PC"; c.Snapshot.Serial = "S1"; c.Snapshot.Manufacturer = "LENOVO"; c.Snapshot.Model = "82YU";
            c.Snapshot.EsetInstalled = true; c.Snapshot.Domain = "WORKGROUP"; c.Snapshot.Username = "user"; c.Snapshot.Windows = "Windows 11";
            c.Identity = new Identity.Result();
            c.Identity.Id = "S1"; c.Identity.Source = "serial"; c.Identity.InstallationId = "11111111-2222-3333-4444-555555555555";
            JsonObject record = c.Build("note", "2026-11-04T10:00:00.0000000+02:00");
            Check(string.Join(",", record.Names) == "computerId,computerIdSource,hostname,ip,mac,serial,smbiosUuid,windowsMachineGuid,partOfDomain,domain," +
                "manufacturer,model,username,comment,windows,esetInstalled,collectedAt,createdAt", "field order of the console version");
            Check(record["ip"] == null && record.Has("ip"), "missing IP is saved as null");
            Check(c.HasChanges("note"), "new record has changes");
            c.Previous = record;
            Check(!c.HasChanges("note"), "same data: nothing to save");
            Check(c.HasChanges("other"), "comment change is a change");
            c.Previous = Json.ParseObject("{\"collectedAt\":\"2020-01-01T00:00:00\"}");
            Check((string)c.Build("", "now")["createdAt"] == "2020-01-01T00:00:00", "legacy createdAt from collectedAt");
            Check(!c.Build("", "now").Has("inventoried"), "no inventory mark unless the web set it");
            c.Previous = Json.ParseObject("{\"inventoried\":true,\"userId\":12,\"ownerId\":7}");
            Check(c.Build("", "now")["inventoried"] is bool && (bool)c.Build("", "now")["inventoried"], "the inventory mark from the web is kept");
            Check(People.Id(c.Build("", "now")["userId"]) == 12 && People.Id(c.Build("", "now")["ownerId"]) == 7, "the people linked on the web are kept");

            // Saved right after a change made by the program: expected name, domain and address.
            c.Previous = Json.ParseObject("{\"username\":\"petrenko\",\"comment\":\"кабинет 5\"}");
            c.Snapshot.Ip = "10.112.171.140"; c.Snapshot.Username = "admin";
            Collection.Expected join = new Collection.Expected();
            join.Hostname = "FR-042-PC"; join.PartOfDomain = true; join.Domain = "corp.example"; join.SetIp = true; join.Ip = "10.112.171.132";
            c.Apply(join);
            JsonObject after = c.Build(c.PreviousComment, "now");
            Check(after.Text("hostname") == "FR-042-PC" && (bool)after["partOfDomain"] && after.Text("domain") == "corp.example" && after.Text("ip") == "10.112.171.132",
                "join: expected name, domain and address");
            Check(after.Text("username") == "petrenko" && after.Text("comment") == "кабинет 5", "user and comment are kept");
            Collection.Expected leave = new Collection.Expected();
            leave.Hostname = "IF-042-PC"; leave.PartOfDomain = false; leave.Domain = "WORKGROUP"; leave.OldIps = new[] { "10.112.171.132" };
            c.Apply(leave);
            after = c.Build("", "now");
            Check(after.Text("hostname") == "IF-042-PC" && !(bool)after["partOfDomain"] && after["ip"] == null, "leave: the old static address is not saved again");
        }

        // Same cases as the web interface (cloud/test/web-logic.test.ts).
        static void LooseSearchMatches()
        {
            string[][] found =
            {
                new[] { "IF-042-BOB", "боб" }, new[] { "Бобров", "bob" }, new[] { "vmyshko komp", "мишко" }, new[] { "Мишко", "mishko" },
                new[] { "Дмитрий", "dmitriy" }, new[] { "Київ", "kyiv" }, new[] { "Kharkiv", "харків" }, new[] { "Tsentr", "центр" },
                new[] { "juristka mujichekk sprava", "мужичек" }, new[] { "юристка мужичек", "mujichek" }, new[] { "melnik s4 vaxa comp", "ваха" },
                new[] { "ваха", "vaxa" }, new[] { "Zhytomyr", "житомир" }, new[] { "borsch", "борщ" }, new[] { "10.100.22.131", "10.100" },
            };
            foreach (string[] f in found) Check(LooseSearch.Matches(f[0], f[1], null), f[1] + " finds " + f[0]);
            Check(!LooseSearch.Matches("лука миша", "kompik", null), "unrelated words do not match");
            Check(!LooseSearch.Matches("10.10.22.131", "10.100", null), "digits stay exact");
            Func<string, string, string> ranges = delegate (string text, string word)
            {
                List<string> parts = new List<string>();
                foreach (int[] r in LooseSearch.MatchRanges(text, new[] { word })) parts.Add(r[0] + "-" + r[1]);
                return string.Join(",", parts);
            };
            Check(ranges("IF-042-BOB", "боб") == "7-10", "highlight of a Latin match: " + ranges("IF-042-BOB", "боб"));
            Check(ranges("vmyshko komp", "мишко") == "1-7", "highlight inside a word: " + ranges("vmyshko komp", "мишко"));
            Check(ranges("Харків", "kharkiv") == "0-6", "highlight of a Cyrillic match: " + ranges("Харків", "kharkiv"));
            Check(ranges("Bob bob", "bob") == "0-3,4-7", "every occurrence: " + ranges("Bob bob", "bob"));
            Check(ranges("juristka mujichekk", "мужичек") == "9-18", "informal spelling highlighted whole: " + ranges("juristka mujichekk", "мужичек"));
            Check(LooseSearch.WordKeys("жжжжжжжжжжжж").Count <= 32, "variants are limited");
            Check(LooseSearch.Words("  Боб   ip ").Count == 2, "query words");
        }

        static void CloudStateFile()
        {
            string dir = TempDir();
            CloudState s = new CloudState();
            s.ApiUrl = "https://example/api/client";
            s.Cursor = 12345678901;
            CloudState.Entry e = new CloudState.Entry();
            e.File = "a.json"; e.Revision = 3; e.Hash = "ABC";
            s.Records["ID-a"] = e;
            s.Save(dir);
            CloudState back = CloudState.Read(dir, s.ApiUrl);
            Check(back.Cursor == s.Cursor && back.Records["ID-a"].Revision == 3 && back.Records["ID-a"].Hash == "ABC", "state round trip");
            Check(CloudState.Read(dir, "https://other/api").Records.Count == 0, "state of another cloud is ignored");
            RecordFile r = new RecordFile();
            r.Id = "ID-a"; r.Hash = "ABC";
            Check(back.StatusOf(r) == CloudState.Synced, "synced status");
            r.Hash = "DEF";
            Check(back.StatusOf(r) == CloudState.Changed, "changed status");
            r.Id = "id-a";
            Check(back.StatusOf(r) == CloudState.Missing, "ids are case-sensitive");
            Directory.Delete(dir, true);
        }

        // The text of Add-Computer around the reason of Windows, in the language of this Windows.
        static void RefusedAccount()
        {
            foreach (int code in new[] { 1326, 1909, 5 })
            {
                string reason = new System.ComponentModel.Win32Exception(code).Message.TrimEnd('.', ' ');
                try
                {
                    ComputerChange.RunWithAccount("throw \"Computer 'A' failed to join domain 'B' from its current workgroup 'C' with following error message: $(([ComponentModel.Win32Exception]" + code + ").Message).\"", null);
                    Check(false, "no error for code " + code);
                }
                catch (ComputerChange.AccountException e) { Check(e.Message == reason, "the reason of code " + code + ": " + e.Message); }
            }
            try { ComputerChange.RunWithAccount("throw 'The network path was not found.'", null); Check(false, "no error"); }
            catch (InvalidOperationException e) { Check(!(e is ComputerChange.AccountException) && e.Message == "The network path was not found.", "another error is not about the account: " + e.Message); }
            ComputerChange.RunWithAccount("$x = Read-Secret; if ($x -ne 'пароль') { throw 'secret' }", new[] { "пароль" });
        }

        // «Домен» under a new name: the rename and the restart first, then the join with the remembered form.
        static void JoinAfterRename()
        {
            JsonObject plan = Json.ParseObject("{\"name\":\"FR-042-BOB\",\"domain\":\"gu.gvardia.mvs\",\"host\":131}");
            ComputerState s = new ComputerState { Name = "IF-042-BOB", Domain = "WORKGROUP", Boot = "1", PendingName = "FR-042-BOB", JoinPlan = plan };
            s.Receipt = new Dictionary<string, string> { { "Boot", "1" }, { "Operation", "Rename" }, { "Name", "FR-042-BOB" }, { "Domain", "WORKGROUP" }, { "PartOfDomain", "0" } };
            Check(s.NextJoin == null && s.HasUnfinishedChange, "no join before the restart");
            s.Boot = "2"; s.PendingName = null;
            Check(s.NextJoin == null, "restarted, but the name did not change");
            s.Name = "fr-042-bob";
            Check(s.NextJoin == plan, "renamed and restarted: the join goes on");
            s.PendingDomain = true;
            Check(s.NextJoin == null, "a domain change is waiting");
            s.PendingDomain = false; s.Receipt["PartOfDomain"] = "1";
            Check(s.NextJoin == null, "an unconfirmed join is not repeated by itself");
            s.Receipt = null;
            Check(s.NextJoin == plan, "the receipt is already cleared");
            s.PartOfDomain = true;
            Check(s.NextJoin == null, "already in a domain");
            Check(RunAfterRestart.Command(@"E:\my tools\comp-info.exe", "domain") == "\"E:\\my tools\\comp-info.exe\" --page domain", "command after the restart");
            using (System.Security.Principal.WindowsIdentity me = System.Security.Principal.WindowsIdentity.GetCurrent())
                if (Environment.UserInteractive && Environment.GetEnvironmentVariable("CI") == null)
                    Check(RunAfterRestart.SessionUserSid() == me.User.Value, "the user signed in to Windows");
        }

        // The spelling of names is that of zayavki-ngu (its Transliterations test).
        static void ComputerNames()
        {
            string[][] designations = { new[] { "отдел 5", "OTDEL-5" }, new[] { "ivanov", "IVANOV" }, new[] { "Іванов", "IVANOV" }, new[] { "Цех №3", "TSEKH-№3" },
                new[] { "Згурський", "ZGHURSKYI" }, new[] { "ЗГУРСЬКИЙ", "ZGHURSKYI" }, new[] { "Їжакевич", "YIZHAKEVYCH" }, new[] { "Київська", "KYIVSKA" },
                new[] { "Єнакієве", "YENAKIIEVE" }, new[] { "Юрій", "YURII" }, new[] { "Знам'янка", "ZNAMIANKA" }, new[] { "Знам’янка", "ZNAMIANKA" },
                new[] { "Петро-Водкін Іван", "PETRO-VODKIN-IVAN" }, new[] { "Розгон", "ROZGHON" }, new[] { "Яблунівка", "YABLUNIVKA" }, new[] { "Марія", "MARIIA" },
                new[] { "Гнатюк", "HNATIUK" }, new[] { "Щукін-Їжак", "SHCHUKIN-YIZHAK" }, new[] { "Ёлка Ґ", "ELKA-G" }, new[] { "Объём Шъ", "OBEM-SH" } };
            foreach (string[] d in designations) Check(ComputerNaming.Designation(d[0]) == d[1], "designation of " + d[0] + ": " + ComputerNaming.Designation(d[0]));
            ComputerPolicy p = new ComputerPolicy();
            Check(p.Domains.Count == 2 && p.Domains[0] == "gu.gvardia.mvs" && p.Domains[1] == "mosi.gvardia.mvs", "unit domains: main first");
            Check(p.KnownDomain("GU.GVARDIA.MVS.") == "gu.gvardia.mvs" && p.KnownDomain("Mosi.Gvardia.Mvs") == "mosi.gvardia.mvs", "unit domain in any case");
            Check(p.KnownDomain("other.example") == null && p.KnownDomain(null) == null && p.KnownDomain("WORKGROUP") == null, "not a unit domain");
            Check(p.IsClosed("mosi.gvardia.mvs") && !p.IsClosed("gu.gvardia.mvs") && !p.IsClosed(""), "closed network domain");
            Check(ComputerNaming.Suggested("IF-042-IVANOV", "FR", p, null, null) == "FR-042-IVANOV", "suggested: keep designation");
            Check(ComputerNaming.Suggested("DESKTOP-ABC", "IF", p, "Петров", null) == "IF-042-PETROV", "suggested: from designation");
            Check(ComputerNaming.Suggested("DESKTOP-ABC", "IF", p, null, "10.111.171.130") == "IF-042-171-130", "suggested: from IP");
            Check(ComputerNaming.Suggested("DESKTOP-ABC", "FR", p, null, null) == "FR-042-PC", "suggested: fallback");
            Check(ComputerNaming.Suggested("XX-042-VERYLONGNAMEHERE", "IF", p, null, null) == "IF-042-VERYLONG", "suggested: cut to 15");
            Check(ComputerNaming.Suggested("DESKTOP", "IF", p, "---", null) == "IF-042-PC", "suggested: only hyphens");
            // the names BarrierHostsCheckingTool 2.1.0 accepts: a number of three digits and three letters
            Check(ComputerNaming.Issue("EIF-042-006-PET", "EIF", p) == null && ComputerNaming.MatchesPolicy("EIF-042-006-PET"), "remote access name");
            foreach (string n in new[] { "EIF-042-PETRENK", "EIF-042-06-LAD", "EIF-042-006-PE", "EIF-042-006-PETR", "EIF-042-006-P4T", "EIF-042-006-", "EIF-042-PET-006", "ENH-042-006-PET" })
                Check(ComputerNaming.Issue(n, "EIF", p) != null, "invalid remote access name " + n);
            foreach (string[] e in new[] { new[] { "6", "Петренко", "006-PET" }, new[] { "012", "shevchenko", "012-SHE" }, new[] { "1", "c004-iva", "001-IVA" },
                new[] { "2", "Коваленко Іван", "002-KOV" }, new[] { "3", "Юк", "003-YUK" }, new[] { "", "Ї", "000-YI" }, new[] { "4", "", "004-" } })
                Check(ComputerNaming.RemoteEnding(e[0], e[1]) == e[2], "remote access ending: " + ComputerNaming.RemoteEnding(e[0], e[1]));
            foreach (string[] e in new[] { new[] { "Fr-042-c004-pet", "PET" }, new[] { "IF-042-PETRENKO", "PETRENKO" }, new[] { "EIF-042-006-PET", "PET" },
                new[] { "ENH-042-PETRENK", "PETRENK" }, new[] { "FR-042-PC", "" }, new[] { "IF-042-171-130", "" }, new[] { "DESKTOP-ABC", "" } })
                Check(ComputerNaming.SurnameOf(e[0]) == e[1], "surname of " + e[0] + ": " + ComputerNaming.SurnameOf(e[0]));
            Check(ComputerNaming.RemoteNumber("eif-042-006-pet", p) == 6 && ComputerNaming.RemoteNumber("ENH-042-PETRENK", p) == 0 && ComputerNaming.RemoteNumber(null, p) == 0, "number of a remote access name");
            Check(ComputerNaming.FreeRemoteNumber(new[] { "EIF-042-001-SHE", "EIF-042-003-KOV", "FR-042-002" }, p) == 2 && ComputerNaming.FreeRemoteNumber(new string[0], p) == 1, "free number");
            Check(p.PrefixOf("EIF-042-001-SHE") == "EIF" && p.PrefixOf("ENH-042-A") == "EIF" && p.PrefixOf("fr-042-A") == "FR" && p.PrefixOf("IF-042-A") == "IF" && p.PrefixOf("DESKTOP-A") == "IF", "network type of a name");
            Check(p.ForDomain("FR") && p.ForDomain("EIF") && !p.ForDomain("IF"), "names for the domain");
            string script = LanSetup.DnsScript(7, p.RemoteDns);
            Check(script.Contains("$index = 7; $dns = @('1.1.1.1', '8.8.8.8')") && !script.Contains("netsh") && !script.Contains("Gateway"), "remote access sets DNS alone");
            LanSetup.State wifi = new LanSetup.State { Dhcp = true, DnsManual = true, Dns = new List<string> { "1.1.1.1", "8.8.8.8" } };
            Check(LanSetup.HasDns(wifi, p.RemoteDns), "DNS already set");
            wifi.DnsManual = false;
            Check(!LanSetup.HasDns(wifi, p.RemoteDns) && !LanSetup.HasDns(null, p.RemoteDns), "the same DNS from DHCP is not set by hand");
            const string bad = "Нужно имя IF-042-...: латиница, цифры и дефис; окончание без дефиса по краям.";
            Check(ComputerNaming.Issue("IF-042-IVANOV", "IF", p) == null, "valid name");
            foreach (string n in new[] { "IF-042-", "IF-042--A", "IF-042-A-", "IF-042-ivanov", "IF-043-A", "IF-042-A_B" })
                Check(ComputerNaming.Issue(n, "IF", p) == bad, "invalid name " + n);
            Check(ComputerNaming.Issue("FR-042-IVANOV-PETR", "IF", p) == "Полное имя должно содержать не больше 15 символов.", "too long");
            foreach (string name in new[] { "IF-042-PC", "ABC-123-WORK-1", "AA-000-A" })
                Check(ComputerNaming.MatchesPolicy(name), "valid generic hostname policy: " + name);
            foreach (string name in new[] { "A-123-PC", "ABCD-123-PC", "AA-12-PC", "AA-123-", "AA-123-A-", "aa-123-PC", "AA-123-A_B", "ABC-123-TOO-LONG" })
                Check(!ComputerNaming.MatchesPolicy(name), "invalid generic hostname policy: " + name);
        }

        static string WordList(TriggerWords list)
        {
            List<string> parts = new List<string>();
            foreach (TriggerWord w in list.Words) parts.Add(w.Text + ":" + w.Level);
            return string.Join(", ", parts.ToArray());
        }

        static void TriggerWordList()
        {
            TriggerWords parsed = TriggerWords.Parse("# comment\r\nДСК\r\n\r\n[высокий]\n  таємно  \nдск\n[low]\nштат\n[нет такого]\nбчс\n[Середній]\nт.  в. о.");
            Check(WordList(parsed) == "ДСК:2, таємно:3, штат:1, бчс:1, т. в. о.:2",
                "trigger words: levels, comments, blanks and repeats: " + WordList(parsed));
            TriggerWords built = SecurityAudit.BuiltInWords();
            string all = WordList(built);
            Check(all.Contains("ТФД:2") && all.Contains("ДСК-ЕП:3") && all.Contains("ДСК:3") && all.Contains("штат:1") && all.Contains("т. в. о.:2"),
                "trigger-words.txt with its levels is built into the program: " + all);

            TriggerWords list = TriggerWords.Parse("[высокий]\nДСК\nДСК-ЕП\n[средний]\nштатка\nт. в. о.\n[низкий]\nштат");
            int[] c = list.Count("ДСК, дск-еп; ДСК-ЕП. Штатка, штатний розпис, ШТАТ; т.в.о. начальника, т. в. о., Т.В. О.");
            Check(c[0] == 1 && c[1] == 2 && c[2] == 1 && c[3] == 3 && c[4] == 2,
                "only the longest of overlapping words counts, spaces in a phrase are optional: " + string.Join(",", Array.ConvertAll(c, x => x.ToString())));
            Check(TriggerWords.Parse("").Count("ДСК").Length == 0, "an empty list finds nothing");
            Check(TriggerWords.LevelOf("Високий") == TriggerWords.High && TriggerWords.LevelOf("medium") == TriggerWords.Medium &&
                TriggerWords.LevelOf("низкий") == TriggerWords.Low && TriggerWords.LevelOf("важный") == 0, "level names in three languages");

            // masks of file names: *.pfx finds the files by the name alone, it is not searched for in the text
            TriggerWords masked = TriggerWords.Parse("[высокий]\nДСК\n[низкий]\n*.pfx\nкл?ч*.p12\nфайл *.txt");
            Check(TriggerWords.IsMask("*.pfx") && !TriggerWords.IsMask("файл *.txt") && !TriggerWords.IsMask("ДСК"), "a mask has * or ? and no spaces");
            Check(masked.NameMatches("VPN Іванов.PFX") && masked.NameMatches("ключ-2026.p12") && !masked.NameMatches("a.pfx.docx") && !masked.NameMatches("a.docx"),
                "masks match the whole file name, any case");
            int[] byName = masked.MatchName("ДСК.pfx");
            Check(byName[1] == 1 && byName[2] == 0 && byName[0] == 0, "a matching mask counts once, the words are not counted by MatchName");
            Check(masked.Count("about *.pfx files")[1] == 0, "a mask is not searched in the text");
            Check(!list.HasMasks && masked.HasMasks, "a list knows whether it has masks");
            TriggerWords keep = SecurityAudit.Words;
            string certs = TempDir();
            try
            {
                SecurityAudit.Words = masked;
                File.WriteAllText(Path.Combine(certs, "vpn.pfx"), "binary");
                File.WriteAllText(Path.Combine(certs, "ДСК.pfx"), "binary");
                File.WriteAllText(Path.Combine(certs, "notes.txt"), "*.pfx ДСК");
                SecurityCheck found = SecurityAudit.CheckDocumentsAt(new[] { certs });
                List<string> names = new List<string>();
                foreach (SecurityDetail item in found.Items) names.Add(Path.GetFileName(item.FilePath) + ":" + item.Level + ":" + item.FileType);
                Check(string.Join(" ", names.ToArray()) == "ДСК.pfx:3:PFX vpn.pfx:1:PFX",
                    "files of a mask are found whatever their type, the words in their names count too: " + string.Join(" ", names.ToArray()));
            }
            finally
            {
                SecurityAudit.Words = keep;
                Directory.Delete(certs, true);
            }

            // the most important documents come first, whatever the order of the scan
            TriggerWords saved = SecurityAudit.Words;
            string dir = TempDir();
            try
            {
                SecurityAudit.Words = list;
                File.WriteAllText(Path.Combine(dir, "a штат штат штат штат.doc"), "x");
                File.WriteAllText(Path.Combine(dir, "b штатка.doc"), "x");
                File.WriteAllText(Path.Combine(dir, "c ДСК.doc"), "x");
                File.WriteAllText(Path.Combine(dir, "d ДСК ДСК.doc"), "x");
                SecurityCheck check = SecurityAudit.CheckDocumentsAt(new[] { dir });
                List<string> order = new List<string>();
                foreach (SecurityDetail item in check.Items) order.Add(Path.GetFileName(item.FilePath).Substring(0, 1) + item.Level);
                Check(string.Join(" ", order.ToArray()) == "d3 c3 b2 a1", "found documents are ordered by importance: " + string.Join(" ", order.ToArray()));
                SecurityDetail top = check.Items[0];
                Check(top.ToolTip.StartsWith("Важность: высокая\r\nДСК — 2"), "the tooltip starts with the importance: " + top.ToolTip);
            }
            finally
            {
                SecurityAudit.Words = saved;
                Directory.Delete(dir, true);
            }
        }

        static void TriggerWordsFromCloud()
        {
            string dir = TempDir();
            string cache = Path.Combine(dir, "profile", "SUSpector-words.json");
            try
            {
                using (FakeCloud cloud = new FakeCloud())
                {
                    string url = cloud.ApiUrl.Replace("/api/client", "/api/suspector/trigger-words");
                    string source;
                    TriggerWords none = SuspectorUpdate.LoadTriggerWords(url, cache, out source);
                    Check(source.Contains("встроенный") && WordList(none) == WordList(SecurityAudit.BuiltInWords()) && !File.Exists(cache),
                        "without a list in the cloud the built-in one is used: " + source);

                    cloud.TriggerWordsJson = "{\"revision\":2,\"updatedAt\":\"2026-11-23T10:00:00.000Z\",\"text\":\"[высокий]\\nБЧС\\n[низкий]\\nштат\"}";
                    TriggerWords fresh = SuspectorUpdate.LoadTriggerWords(url, cache, out source);
                    Check(WordList(fresh) == "БЧС:3, штат:1" && source.Contains("из облака от ") && source.Contains("23.11.2026") && File.Exists(cache),
                        "the cloud list is used and saved: " + source);

                    cloud.TriggerWordsJson = "{\"revision\":3,\"text\":\"# only a comment\"}";
                    TriggerWords empty = SuspectorUpdate.LoadTriggerWords(url, cache, out source);
                    Check(WordList(empty) == "БЧС:3, штат:1" && source.Contains("сохранённый"), "a cloud list without words is not used: " + source);

                    cloud.TriggerWordsJson = null;
                    SuspectorUpdate.LoadTriggerWords(url, cache, out source);
                    Check(!File.Exists(cache) && source.Contains("встроенный"), "the copy goes when the cloud list is removed");

                    cloud.TriggerWordsJson = "{\"revision\":4,\"updatedAt\":\"2026-11-23T10:00:00.000Z\",\"text\":\"ЗВДТ\"}";
                    SuspectorUpdate.LoadTriggerWords(url, cache, out source);
                }
                // the cloud is gone: the saved copy, then the built-in list
                string offline;
                TriggerWords copy = SuspectorUpdate.LoadTriggerWords("http://127.0.0.1:1/api/suspector/trigger-words", cache, out offline);
                Check(WordList(copy) == "ЗВДТ:2" && offline.Contains("сохранённый"), "without internet the saved copy is used: " + offline);
                File.Delete(cache);
                SuspectorUpdate.LoadTriggerWords("http://127.0.0.1:1/api/suspector/trigger-words", cache, out offline);
                Check(offline.Contains("встроенный"), "without internet and a copy the built-in list is used");
            }
            finally { Directory.Delete(dir, true); }
        }

        static void DocumentDeletion()
        {
            List<string> tags = SecurityAudit.LocationTags(@"C:\Users\me\Documents\SupraWeed\out\ДСК отчёт.docx", false);
            Check(tags.Count == 2 && tags[0] == "#SupraWeed" && tags[1] == "#документы", "files in a SupraWeed folder get their own tag first");
            Check(!SecurityAudit.LocationTags(@"C:\Users\me\Downloads\supraweed ДСК.docx", false).Contains("#SupraWeed"), "the file name alone is no SupraWeed folder");
            Check(SecurityAudit.LocationTags(@"C:\Users\me\Documents\ViberDownloads\ДСК.docx", false).Contains("#Viber"), "Viber downloads are tagged");
            Check(SecurityAudit.RecycleInfoFile(@"C:\$Recycle.Bin\S-1-5-21-1\$RAB12CD.docx") == @"C:\$Recycle.Bin\S-1-5-21-1\$IAB12CD.docx",
                "a file in the bin takes its $I record along");
            Check(SecurityAudit.RecycleInfoFile(@"C:\Users\me\$Report.docx") == null && SecurityAudit.RecycleInfoFile(@"C:\Users\me\a.docx") == null,
                "ordinary files have no bin record");
            string dir = TempDir();
            try
            {
                string doc = Path.Combine(dir, "ДСК отчёт.docx");
                File.WriteAllText(doc, "fixture", Encoding.UTF8);
                File.SetAttributes(doc, FileAttributes.ReadOnly);
                SecurityAudit.DeleteDocument(doc);
                Check(!File.Exists(doc), "a read-only document is deleted");
                bool missing = false;
                try { SecurityAudit.DeleteDocument(doc); }
                catch (FileNotFoundException) { missing = true; }
                Check(missing, "a file that is already gone is reported");
            }
            finally { Directory.Delete(dir, true); }
        }

        static void DocumentPlaces()
        {
            var profiles = new ProfileFolders();
            profiles.Paths.Add(@"C:\Users\olena");
            profiles.Paths.Add(@"D:\Profiles\ivan.CORP");
            profiles.Roots.Add(@"C:\Users");
            profiles.BySid.Add("S-1-5-21-7-1001", @"D:\Profiles\ivan.CORP");
            DocumentPlace p = DocumentPlace.Of(@"C:\Users\olena\Documents\Звіти\2026\ДСК.docx", false, profiles, null);
            Check(p.OwnerKind == "user" && p.Owner == "olena" && p.FolderKind == "folder" && p.Folder == L.T("Документы") && p.Rest == @"Звіти\2026\ДСК.docx",
                "a document of a profile is under its user and the first folder");
            p = DocumentPlace.Of(@"D:\Profiles\ivan.CORP\Desktop\a.docx", false, profiles, null);
            Check(p.Owner == "ivan.CORP" && p.Folder == L.T("Рабочий стол") && p.Rest == "a.docx", "a profile outside C:\\Users is found by ProfileList");
            p = DocumentPlace.Of(@"C:\Users\old\Downloads\Telegram Desktop\x.docx", false, profiles, null);
            Check(p.Owner == "old" && p.FolderKind == "app" && p.Folder == "Telegram" && p.Rest == @"Downloads\Telegram Desktop\x.docx",
                "a removed profile still counts as a user; Telegram comes before Downloads");
            p = DocumentPlace.Of(@"C:\Users\olena\Documents\x.docx", true, profiles, null);
            Check(p.FolderKind == "bin" && p.Folder == L.T("Корзина") && p.Rest == @"Documents\x.docx", "a file in the bin is under its user's bin");
            p = DocumentPlace.Of(@"C:\Users\olena\AppData\Roaming\Claude\a.docx", false, profiles, null);
            Check(p.FolderKind == "app" && p.Folder == "Claude", "Claude files have their own place");
            p = DocumentPlace.Of(@"C:\Users\olena\ДСК.docx", false, profiles, null);
            Check(p.FolderKind == "root" && p.Rest == "ДСК.docx", "a file straight in the profile");
            p = DocumentPlace.Of(@"E:\Архів\2025\ДСК.xlsx", false, profiles, null);
            Check(p.OwnerKind == "drive" && p.OwnerPath == @"E:\" && p.Folder == "Архів" && p.Rest == @"2025\ДСК.xlsx", "a file outside the profiles is under its disk");
            p = DocumentPlace.Of(@"C:\Users\ДСК.docx", false, profiles, null);
            Check(p.OwnerKind == "drive" && p.Folder == "Users", "a file straight in C:\\Users is no one's");
            p = DocumentPlace.Of("ДСК.docx", true, profiles, null);
            Check(p.OwnerKind == "unknown" && p.FolderKind == "bin", "a bin file without its folder");
            Check(DocumentPlace.Of(@"C:\Users\OLENA\Documents\a.docx", false, profiles, null).OwnerKey ==
                  DocumentPlace.Of(@"C:\Users\olena\Desktop\a.docx", false, profiles, null).OwnerKey, "the owner does not depend on the case of the path");

            // a file in another user's bin is under the user of that bin, wherever it was deleted from
            string binOwner = profiles.BinOwner(@"E:\$Recycle.Bin\S-1-5-21-7-1001\$RAB12.docx");
            Check(binOwner == @"D:\Profiles\ivan.CORP", "the bin of a SID belongs to its profile");
            Check(profiles.BinOwner(@"E:\$Recycle.Bin\S-1-5-21-9-9\$RAB12.docx") == null && profiles.BinOwner(@"C:\Users\olena\a.docx") == null,
                "an unknown SID or no bin: no owner");
            p = DocumentPlace.Of(@"E:\Обмін\ДСК.docx", true, profiles, binOwner);
            Check(p.Owner == "ivan.CORP" && p.FolderKind == "bin" && p.Rest == @"E:\Обмін\ДСК.docx", "deleted outside the profile: the whole path under the user's bin");
            p = DocumentPlace.Of(@"D:\Profiles\ivan.CORP\Documents\ДСК.docx", true, profiles, binOwner);
            Check(p.Owner == "ivan.CORP" && p.Rest == @"Documents\ДСК.docx", "deleted from the profile: the path under it");
        }

        static byte[] RecycleRecord(int version, string path, DateTime deleted)
        {
            var data = new List<byte>();
            data.AddRange(BitConverter.GetBytes((long)version));
            data.AddRange(BitConverter.GetBytes(1234L));
            data.AddRange(BitConverter.GetBytes(deleted.ToFileTime()));
            if (version == 2)
            {
                data.AddRange(BitConverter.GetBytes(path.Length + 1));
                data.AddRange(Encoding.Unicode.GetBytes(path + "\0"));
            }
            else
            {
                byte[] name = new byte[520];
                Encoding.Unicode.GetBytes(path).CopyTo(name, 0);
                data.AddRange(name);
            }
            return data.ToArray();
        }

        static void OtherUsersBins()
        {
            DateTime when = new DateTime(2026, 11, 20, 14, 30, 0);
            DateTime deleted;
            Check(RecycleFolders.ReadInfo(RecycleRecord(2, @"C:\Users\olena\Documents\ДСК.docx", when), out deleted) == @"C:\Users\olena\Documents\ДСК.docx" && deleted == when,
                "a $I record of Windows 10 and later");
            Check(RecycleFolders.ReadInfo(RecycleRecord(1, @"D:\a.xlsx", when), out deleted) == @"D:\a.xlsx", "a $I record of Windows Vista to 8.1");
            Check(RecycleFolders.ReadInfo(new byte[] { 9, 0, 0, 0, 0, 0, 0, 0 }, out deleted) == null, "an unknown record is skipped");

            // a disk with the bins of two users: a file, a deleted folder with a file inside, a record without its item
            string drive = TempDir();
            try
            {
                string mine = Path.Combine(drive, @"$Recycle.Bin\S-1-5-21-1-500");
                string other = Path.Combine(drive, @"$Recycle.Bin\S-1-5-21-1-1001");
                Directory.CreateDirectory(mine);
                Directory.CreateDirectory(Path.Combine(other, @"$R2\Накази"));
                File.WriteAllBytes(Path.Combine(other, "$I1.docx"), RecycleRecord(2, @"C:\Users\olena\Desktop\ДСК.docx", when));
                File.WriteAllText(Path.Combine(other, "$R1.docx"), "x");
                File.WriteAllBytes(Path.Combine(other, "$I2"), RecycleRecord(2, @"C:\Users\olena\Documents\Старе", when));
                File.WriteAllText(Path.Combine(other, @"$R2\Накази\наказ.docx"), "x");
                File.WriteAllBytes(Path.Combine(other, "$I3.pfx"), RecycleRecord(2, @"C:\Users\olena\vpn.pfx", when));
                File.WriteAllBytes(Path.Combine(mine, "$I4.docx"), RecycleRecord(2, @"C:\Users\me\mine.docx", when));
                File.WriteAllText(Path.Combine(mine, "$R4.docx"), "x");
                var denied = new List<string>();
                List<RecycleFile> files = RecycleFolders.Files(new[] { drive }, "S-1-5-21-1-500", denied);
                files.Sort(delegate (RecycleFile a, RecycleFile b) { return string.CompareOrdinal(a.OriginalName, b.OriginalName); });
                Check(files.Count == 2 && files[0].OriginalName == "ДСК.docx" && files[0].OriginalFolder == @"C:\Users\olena\Desktop" &&
                      files[0].Path == Path.Combine(other, "$R1.docx") && files[0].DeletedAt == when.ToString("g") &&
                      files[1].OriginalName == "наказ.docx" && files[1].OriginalFolder == @"C:\Users\olena\Documents\Старе\Накази",
                    "the bins of the other users: files and the files of deleted folders, not the bin read through the Shell: " + files.Count);
                Check(denied.Count == 0, "nothing denied in a folder that opens");
                Check(RecycleFolders.Files(new[] { drive }, null, denied).Count == 3, "without the Shell the own bin is read as folders too");
            }
            finally { Directory.Delete(drive, true); }
        }

        static void SecurityDocumentScan()
        {
            List<SecurityCheck> plan = SecurityAudit.Plan();
            Check(plan.Count == 9 && plan[0].Key == "hostname" && plan[6].Key == "administrators" && plan[7].Key == "passwords" && plan[8].Key == "documents",
                "fast security checks precede the document scan");
            List<SecurityCheck> noDocuments = SecurityAudit.Plan(false);
            Check(noDocuments.Count == 9 && noDocuments[8].Key == "documents" && noDocuments[8].Summary.StartsWith("Пропущено") &&
                noDocuments[7].Summary == plan[7].Summary, "document scan can be left out and is shown as skipped");
            Check(SecurityAudit.AdministratorLevel(1) == SecurityLevel.Good && SecurityAudit.AdministratorLevel(2) == SecurityLevel.Good &&
                SecurityAudit.AdministratorLevel(3) == SecurityLevel.Warning && SecurityAudit.AdministratorLevel(4) == SecurityLevel.Warning &&
                SecurityAudit.AdministratorLevel(5) == SecurityLevel.Bad, "administrator account thresholds");
            string dir = TempDir();
            try
            {
                string named = Path.Combine(dir, "ТФД список.doc");
                File.WriteAllText(named, "fixture", Encoding.UTF8);
                string documents = Path.Combine(dir, "Documents");
                string desktop = Path.Combine(dir, "Desktop");
                string telegram = Path.Combine(dir, "Downloads", "Telegram Desktop");
                string whatsapp = Path.Combine(dir, "WhatsApp");
                string claude = Path.Combine(dir, "AppData", "Roaming", "Claude", "Cache");
                Directory.CreateDirectory(documents);
                Directory.CreateDirectory(desktop);
                Directory.CreateDirectory(telegram);
                Directory.CreateDirectory(whatsapp);
                Directory.CreateDirectory(claude);
                string excel = Path.Combine(documents, "відомість.xlsx");
                string powerpoint = Path.Combine(dir, "доповідь.pptx");
                File.WriteAllText(excel, "fixture", Encoding.UTF8);
                File.WriteAllText(powerpoint, "fixture", Encoding.UTF8);
                string telegramFile = Path.Combine(telegram, "ДСК telegram.doc");
                string whatsappFile = Path.Combine(whatsapp, "МОСІ whatsapp.doc");
                string claudeFile = Path.Combine(claude, "ДСК Claude cache.doc");
                File.WriteAllText(telegramFile, "fixture", Encoding.UTF8);
                File.WriteAllText(whatsappFile, "fixture", Encoding.UTF8);
                File.WriteAllText(claudeFile, "fixture", Encoding.UTF8);
                string content = Path.Combine(desktop, "ДСК ordinary.docx");
                using (ZipArchive zip = ZipFile.Open(content, ZipArchiveMode.Create))
                {
                    ZipArchiveEntry entry = zip.CreateEntry("word/document.xml");
                    using (StreamWriter writer = new StreamWriter(entry.Open(), new UTF8Encoding(false)))
                        writer.Write("<w:document><w:t>телефонний</w:t><w:t> довідник ДСК дск ДСК-ЕП дск-еп для службового користування МОСІ таємно особливої важливості</w:t></w:document>");
                }
                List<SecurityProgress> progress = new List<SecurityProgress>();
                SecurityCheck check = SecurityAudit.CheckDocumentsAt(new[] { dir }, delegate (SecurityProgress value) { progress.Add(value); });
                SecurityProgress finalProgress = progress[progress.Count - 1];
                Check(progress.Count >= 3 && progress[0].Indeterminate && !finalProgress.Indeterminate,
                    "document scan reports discovery and inspection phases");
                Check(finalProgress.Total == 7 && finalProgress.Checked == 7 && finalProgress.Matches == 7,
                    "document scan progress reaches the exact total");
                bool word = false, excelType = false, powerpointType = false, counts = false, telegramTag = false, whatsappTag = false, claudeTag = false;
                bool onlyFiles = true;
                foreach (SecurityDetail item in check.Items)
                {
                    if (item.FilePath.Length == 0) onlyFiles = false;
                    if (item.FilePath == named && item.FileType == "WORD") word = true;
                    if (item.FilePath == excel && item.FileType == "EXCEL" && item.Note.Contains("#документы")) excelType = true;
                    if (item.FilePath == powerpoint && item.FileType == "PPT") powerpointType = true;
                    if (item.FilePath == content && item.Note == "#Desktop · 10" &&
                        item.ToolTip.Contains("ДСК — 3") && item.ToolTip.Contains("ДСК-ЕП — 2") &&
                        item.ToolTip.Contains("МОСІ — 1") && item.ToolTip.Contains("для службового користування — 1") &&
                        item.ToolTip.Contains("таємно — 1") && item.ToolTip.Contains("особливої важливості — 1") &&
                        item.ToolTip.Contains("\r\n")) counts = true;
                    if (item.FilePath == telegramFile && item.Note.Contains("#телеграм") && item.Note.Contains("#даунлоадс")) telegramTag = true;
                    if (item.FilePath == whatsappFile && item.Note.Contains("#WhatsApp")) whatsappTag = true;
                    if (item.FilePath == claudeFile && item.Note.Contains("#Claude")) claudeTag = true;
                }
                Check(check.Level == SecurityLevel.Bad && check.Details.Contains(named) && check.Details.Contains(content), "name and Open XML content matches");
                Check(check.Summary.Contains("Проверено: 7") && check.Summary.Contains("помечено как ДСК: 7"), "document totals in the main result");
                Check(word && excelType && powerpointType, "Office file types in structured security details");
                Check(counts, "total occurrence count with a line-by-line tooltip");
                Check(telegramTag && whatsappTag && claudeTag, "messenger, Claude and downloads tags");
                Check(onlyFiles, "document detail table contains files only");
                File.Delete(named);
                File.Delete(excel);
                File.Delete(powerpoint);
                File.Delete(telegramFile);
                File.Delete(whatsappFile);
                File.Delete(claudeFile);
                File.Delete(content);
                check = SecurityAudit.CheckDocumentsAt(new[] { dir });
                Check(check.Level == SecurityLevel.Good && check.Summary.Contains("Проверено: 0") && check.Items.Count == 0, "empty document scan");
            }
            finally { Directory.Delete(dir, true); }
        }

        static void StandaloneSuspector()
        {
            string path = Path.GetFullPath(Path.Combine(here, @"..\bin\SUSpector.exe"));
            Check(File.Exists(path), "SUSpector.exe was built");
            if (!File.Exists(path)) return;
            System.Diagnostics.FileVersionInfo version = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
            // SUSpector has its own version (app\SUSpector.version), not the toolbox one the tests are built with.
            string expected = File.ReadAllText(Path.GetFullPath(Path.Combine(here, @"..\app\SUSpector.version"))).Trim();
            Check(version.FileVersion == expected && version.ProductName == "SUSpector", "SUSpector version and product metadata: " + version.FileVersion + " / " + expected);
            System.Reflection.Assembly assembly = System.Reflection.Assembly.LoadFrom(path);
            Check(assembly.GetType("CompInfo.Wpf.SuspectorWindow", false) != null && assembly.GetType("CompInfo.Wpf.SecurityView", false) != null &&
                assembly.GetType("CompInfo.Wpf.SearchView", false) != null, "SUSpector contains the security application and the document search");
            Check(assembly.GetType("CompInfo.Wpf.ToolboxWindow", false) == null && assembly.GetType("CompInfo.Wpf.DatabaseView", false) == null &&
                assembly.GetType("CompInfo.Wpf.SyncView", false) == null && assembly.GetType("CompInfo.CloudClient", false) == null,
                "SUSpector excludes the toolbox, device database and cloud UI");
        }

        // The security check and the USB drives are SUSpector and youSBee only, not sections of the toolbox.
        static void ToolboxSections()
        {
            string path = Path.GetFullPath(Path.Combine(here, @"..\bin\comp-info.exe"));
            Check(File.Exists(path), "comp-info.exe was built");
            if (!File.Exists(path)) return;
            System.Reflection.Assembly assembly = System.Reflection.Assembly.LoadFrom(path);
            Check(assembly.GetType("CompInfo.Wpf.ToolboxWindow", false) != null && assembly.GetType("CompInfo.Wpf.SearchView", false) != null,
                "comp-info.exe contains the toolbox");
            Check(assembly.GetType("CompInfo.Wpf.SecurityView", false) == null && assembly.GetType("CompInfo.Wpf.UsbView", false) == null &&
                assembly.GetType("CompInfo.UsbList", false) == null, "comp-info.exe excludes the security check and the USB drives");
        }

        static void ZipWith(string path, string entry, string xml)
        {
            using (ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create))
            using (StreamWriter w = new StreamWriter(zip.CreateEntry(entry).Open(), new UTF8Encoding(false))) w.Write(xml);
        }

        static void DocumentSearchFiles()
        {
            string dir = TempDir();
            try
            {
                // Word splits words into runs when formatting changes inside them; the phrase must still be found.
                ZipWith(Path.Combine(dir, "a.docx"), "word/document.xml",
                    "<w:document><w:body><w:p><w:r><w:t>Это сек</w:t></w:r><w:r><w:rPr><w:b/></w:rPr><w:t>ретный</w:t></w:r><w:r><w:t xml:space=\"preserve\"> план</w:t></w:r></w:p>" +
                    "<w:p><w:r><w:t>Секретный план &amp; ещё раз</w:t></w:r></w:p></w:body></w:document>");
                ZipWith(Path.Combine(dir, "styles-only.docx"), "word/styles.xml", "<w:styles><w:name w:val=\"секретный план\"/>секретный план</w:styles>");
                ZipWith(Path.Combine(dir, "b.xlsx"), "xl/sharedStrings.xml", "<sst><si><t>секретный</t></si><si><t>план</t></si><si><t>Секретный план</t></si></sst>");
                ZipWith(Path.Combine(dir, "c.odt"), "content.xml", "<office:text><text:p>Секретный<text:s/>план</text:p></office:text>");
                File.WriteAllBytes(Path.Combine(dir, "d.txt"), Encoding.GetEncoding(1251).GetBytes("Секретный\r\n   план, абзац"));
                // «план» as Word writes it: \u + UTF-16 code, then a code page fallback byte to skip.
                string u = "\\" + "u";
                File.WriteAllText(Path.Combine(dir, "e.rtf"), @"{\rtf1\ansi\ansicpg1251{\fonttbl{\f0 Arial;}}\f0 \'d1\'e5\'ea\'f0\'e5\'f2\'ed\'fb\'e9 \uc1" +
                    u + @"1087\'ef" + u + @"1083\'eb" + u + @"1072\'e0" + u + @"1085\'ed\par}");
                byte[] noise = { 0xD0, 0xCF, 0x11, 0xE0, 0, 0, 0, 1, 2 };
                byte[] text = Encoding.Unicode.GetBytes("СЕКРЕТНЫЙ ПЛАН");
                byte[] doc = new byte[noise.Length + text.Length + noise.Length];
                noise.CopyTo(doc, 0); text.CopyTo(doc, noise.Length); noise.CopyTo(doc, noise.Length + text.Length);
                File.WriteAllBytes(Path.Combine(dir, "f.doc"), doc);
                File.WriteAllText(Path.Combine(dir, "Секретный план.pdf"), "%PDF-1.4");
                File.WriteAllText(Path.Combine(dir, "other.txt"), "секретный, но не план");
                // settings of programs and files below AppData are matched by name only
                File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"note\":\"секретный план\"}");
                Directory.CreateDirectory(Path.Combine(dir, "user", "AppData"));
                File.WriteAllText(Path.Combine(dir, "user", "AppData", "cache.txt"), "секретный план");

                Check(DocumentSearch.RtfText(File.ReadAllText(Path.Combine(dir, "e.rtf"))).Contains("Секретный план"), "RTF code page letters and \\u with fallback");
                string fragment;
                Check(DocumentSearch.Count("x Секретный\r\n план y секретный план", "секретный план", out fragment) == 2 && fragment.StartsWith("x Секретный план"), "count ignores case and line breaks");

                SearchOptions options = new SearchOptions();
                options.Phrase = "  секретный   план ";
                options.Roots.Add(dir);
                options.Recycle = false;
                List<string> streamed = new List<string>();
                SearchResult r = DocumentSearch.Run(options, System.Threading.CancellationToken.None, null, delegate (SearchHit h) { streamed.Add(Path.GetFileName(h.Path)); });
                Dictionary<string, SearchHit> hits = new Dictionary<string, SearchHit>();
                foreach (SearchHit h in r.Hits) hits[Path.GetFileName(h.Path)] = h;
                foreach (string name in new[] { "a.docx", "b.xlsx", "c.odt", "d.txt", "e.rtf", "f.doc", "Секретный план.pdf" })
                    Check(hits.ContainsKey(name), "document search finds " + name);
                Check(!hits.ContainsKey("other.txt") && !hits.ContainsKey("styles-only.docx"), "no match without the phrase or only in styles: " + string.Join(",", streamed));
                Check(hits.ContainsKey("a.docx") && hits["a.docx"].Count == 2 && hits["a.docx"].Fragment.Contains("Это секретный план"), "words split into runs are found");
                Check(hits.ContainsKey("Секретный план.pdf") && hits["Секретный план.pdf"].InName && hits["Секретный план.pdf"].Count == 0 && hits["Секретный план.pdf"].Type == "PDF", "PDF by name");
                Check(streamed.Count == r.Hits.Count && r.MatchCount == r.Hits.Count && r.Files == 11 && !r.Cancelled, "results stream as found: " + r.Files);
                Check(!hits.ContainsKey("settings.json") && !hits.ContainsKey("cache.txt"), "program settings and AppData are not read: " + string.Join(",", streamed));

                options.Contents = false;
                r = DocumentSearch.Run(options, System.Threading.CancellationToken.None, null, null);
                Check(r.Hits.Count == 1 && r.Hits[0].InName, "names only when contents are off");

                System.Threading.CancellationTokenSource cancelled = new System.Threading.CancellationTokenSource();
                cancelled.Cancel();
                Check(DocumentSearch.Run(options, cancelled.Token, null, null).Cancelled, "search can be stopped");
            }
            finally { Directory.Delete(dir, true); }
        }

        static void PortableUpdate(string product, string prefix, string otherPrefix)
        {
            string dir = TempDir();
            try
            {
                string target = Path.Combine(dir, product + " (1).exe"), next = Path.Combine(dir, "next.exe");
                const string current = "2026.11.25.1", newer = "2026.11.25.10";
                using (var compiler = new Microsoft.CSharp.CSharpCodeProvider())
                {
                    foreach (string path in new[] { target, next })
                    {
                        string version = path == target ? current : newer;
                        var options = new System.CodeDom.Compiler.CompilerParameters { OutputAssembly = path, GenerateExecutable = true };
                        string source = "using System.Reflection; [assembly:AssemblyProduct(\"" + product + "\")] " +
                            "[assembly:AssemblyInformationalVersion(\"" + version + "\")] class Program { static void Main() {} }";
                        if (compiler.CompileAssemblyFromSource(options, source).Errors.HasErrors) throw new Exception("fixture build failed");
                    }
                }
                byte[] bytes = File.ReadAllBytes(next);
                string expected = SuspectorUpdate.Sha256(next), original = SuspectorUpdate.Sha256(target);
                var client = new GitHubExeUpdate(product, prefix, current);
                var row = Json.ParseObject("{\"draft\":false,\"prerelease\":false,\"assets\":[{\"name\":\"" + product + ".exe\",\"state\":\"uploaded\",\"size\":" +
                    bytes.Length + ",\"digest\":\"sha256:" + expected + "\"}]}");
                var rows = new[] { row };
                foreach (string tag in new[] { otherPrefix + newer, prefix + current, prefix + "bad" })
                {
                    row["tag_name"] = tag;
                    Check(client.Select(rows, null) == null, "ignore tag " + tag);
                }
                row["tag_name"] = prefix + newer;
                row["prerelease"] = true;
                Check(client.Select(rows, null) == null, "ignore preview");
                row["prerelease"] = false;
                var release = client.Select(rows, null);
                Check(release != null && release.VersionText == newer, "find newer product release");
                var unfinished = Json.ParseObject("{\"tag_name\":\"" + prefix + "2026.11.26.1\",\"draft\":false,\"prerelease\":false,\"assets\":[]}");
                var picked = client.Select(new object[] { unfinished, row }, null);
                Check(picked != null && picked.VersionText == newer, "skip a newer release without the exe");
                release.Digest = new string('0', 64);
                try { client.Install(release, bytes, target, delegate { }); Check(false, "reject corrupt download"); }
                catch (InvalidDataException) { }
                Check(SuspectorUpdate.Sha256(target) == original, "integrity failure preserves installed exe");
                release.Digest = expected;
                try { client.Install(release, bytes, target, delegate { throw new IOException("Cannot restart"); }); Check(false, "restart failure reported"); }
                catch (IOException) { }
                Check(SuspectorUpdate.Sha256(target) == original, "restore after restart failure");
                bool restarted = false;
                client.Install(release, bytes, target, delegate (string path) { restarted = path == target; });
                Check(restarted && SuspectorUpdate.Sha256(target) == expected, "update renamed portable exe in place");
                new GitHubExeUpdate(product, prefix, newer).CleanPrevious(target);
                Check(Directory.GetFiles(dir).Length == 2, "clean previous version and staged files");
            }
            finally { Directory.Delete(dir, true); }
        }

        static void SuspectorInstall()
        {
            string dir = TempDir();
            try
            {
                Dictionary<string, string> exe = new Dictionary<string, string> { { "SUSpector.exe", "exe v2" } };
                // Browsers save a repeated download under another name: the running file is replaced, whatever it is called.
                string target = Path.Combine(dir, "SUSpector (1).exe");
                File.WriteAllText(target, "exe v1");

                bool refused = false;
                try { SuspectorUpdate.Install(target, MakeRelease(dir, "2026.11.12.2", exe, "evil.ps1"), "2026.11.12.2"); } catch (InvalidDataException) { refused = true; }
                Check(refused && File.ReadAllText(target) == "exe v1", "SUSpector: an archive with an extra file must change nothing");
                refused = false;
                try { SuspectorUpdate.Install(target, MakeRelease(dir, "2026.11.12.2", new Dictionary<string, string> { { "comp-info.exe", "x" } }, null), "2026.11.12.2"); } catch (InvalidDataException) { refused = true; }
                Check(refused && File.ReadAllText(target) == "exe v1", "SUSpector: a toolbox archive must be refused");
                refused = false;
                try { SuspectorUpdate.Install(target, MakeRelease(dir, "2026.11.12.2", exe, null), "2026.11.12.3"); } catch (InvalidDataException) { refused = true; }
                Check(refused && File.ReadAllText(target) == "exe v1", "SUSpector: wrong version must be refused");

                SuspectorUpdate.Install(target, MakeRelease(dir, "2026.11.12.2", exe, null), "2026.11.12.2");
                Check(File.ReadAllText(target) == "exe v2", "SUSpector: new executable installed under the running name");
                Check(File.ReadAllText(target + ".old") == "exe v1", "SUSpector: previous executable kept until restart");
                Check(!File.Exists(Path.Combine(dir, "SUSpector.exe")), "SUSpector: no second copy next to it");
                SuspectorUpdate.RemoveLeftovers(target);
                Check(!File.Exists(target + ".old"), "SUSpector: leftovers removed after restart");

                Check(SuspectorUpdate.IsVersion("2026.11.12.1") && !SuspectorUpdate.IsVersion("../x") && !SuspectorUpdate.IsVersion("2026.11.12.1/../a") && !SuspectorUpdate.IsVersion(null),
                    "SUSpector: only release version numbers go into the download URL");
            }
            finally { Directory.Delete(dir, true); }
        }

        static void Differences()
        {
            JsonObject local = Json.ParseObject("{\"a\":1,\"b\":\"x\",\"c\":null,\"only\":true}");
            JsonObject cloud = Json.ParseObject("{\"a\":1,\"b\":\"y\",\"c\":null,\"new\":[1]}");
            Check(string.Join(",", RecordDiff.Differences(local, cloud)) == "b,new,only", "differences: " + string.Join(",", RecordDiff.Differences(local, cloud)));
            JsonObject merged = RecordDiff.Merge(local, cloud, new[] { "b", "only" });
            Check(Json.Compact(merged) == "{\"a\":1,\"c\":null,\"b\":\"y\"}", "merge: " + Json.Compact(merged));
            Check(Json.Compact(local) == "{\"a\":1,\"b\":\"x\",\"c\":null,\"only\":true}", "merge must not change the local record");
            Check(RecordDiff.ValueText(local, "missing") == "(поле отсутствует)" && RecordDiff.ValueText(local, "c") == "(null)", "value texts");
        }

        static void ProgramFiles()
        {
            foreach (string ok in new[] { "cloud-config.json", "comp-info.exe", "COMP-INFO.EXE", "a.ps1", "menu.BAT", "x.cmd", "console/a.ps1", "Console\\b.ps1", "console/menu.BAT", "console/x.cmd" })
                Check(ProgramUpdate.IsProgramFile(ok), "program file " + ok);
            // only scripts and launchers in the script folder, one level deep
            foreach (string no in new[] { "data.json", "other.exe", "sub/a.ps1", "..\\a.ps1", "cloud-key.txt", "Cloud-Config.json",
                "console/notes.txt", "console/x/a.ps1", "console/../a.ps1", "console/comp-info.exe" })
                Check(!ProgramUpdate.IsProgramFile(no), "not a program file " + no);
            Check(ProgramUpdate.IsNewer("2026.11.05.1", "2026.11.04.12") && !ProgramUpdate.IsNewer("2026.11.04.1", "2026.11.04.1") && !ProgramUpdate.IsNewer("x", "1.0"), "versions");
        }

        static string MakeRelease(string dir, string version, Dictionary<string, string> files, string extra)
        {
            string content = Path.Combine(dir, "content-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(content);
            List<object> list = new List<object>();
            foreach (KeyValuePair<string, string> f in files)
            {
                string path = Path.Combine(content, f.Key);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, f.Value, new UTF8Encoding(false));
                JsonObject entry = new JsonObject();
                entry["path"] = f.Key; entry["sha256"] = ProgramUpdate.Sha256(path); entry["size"] = new FileInfo(path).Length;
                list.Add(entry);
            }
            if (extra != null) File.WriteAllText(Path.Combine(content, extra), "x");
            JsonObject manifest = new JsonObject();
            manifest["version"] = version; manifest["files"] = list;
            File.WriteAllText(Path.Combine(content, "manifest.json"), Json.Compact(manifest));
            string zip = Path.Combine(dir, "release-" + Guid.NewGuid().ToString("N") + ".zip");
            System.IO.Compression.ZipFile.CreateFromDirectory(content, zip);
            return zip;
        }

        static void InstallRelease()
        {
            string dir = TempDir();
            try
            {
                string root = Path.Combine(dir, "copy");
                Directory.CreateDirectory(Path.Combine(root, "data"));
                File.WriteAllText(Path.Combine(root, "old.ps1"), "old");
                File.WriteAllText(Path.Combine(root, "keep.ps1"), "v1");
                File.WriteAllText(Path.Combine(root, "comp-info.exe"), "exe v1");
                File.WriteAllText(Path.Combine(root, "data", "r.json"), "{}");
                Dictionary<string, string> files = new Dictionary<string, string> { { "keep.ps1", "v2" }, { "new.BAT", "@echo off" }, { "cloud-config.json", "{}" } };

                bool refused = false;
                try { ProgramUpdate.Install(root, MakeRelease(dir, "2.0", files, "evil.ps1"), "2.0", "1.0"); } catch (InvalidDataException) { refused = true; }
                Check(refused && File.ReadAllText(Path.Combine(root, "keep.ps1")) == "v1", "an archive with an extra file must change nothing");
                refused = false;
                try { ProgramUpdate.Install(root, MakeRelease(dir, "2.0", files, null), "3.0", "1.0"); } catch (InvalidDataException) { refused = true; }
                Check(refused, "wrong version must be refused");

                ProgramUpdate.Result r = ProgramUpdate.Install(root, MakeRelease(dir, "2.0", files, null), "2.0", "1.0");
                Check(File.ReadAllText(Path.Combine(root, "keep.ps1")) == "v2" && File.Exists(Path.Combine(root, "new.BAT")), "files installed");
                Check(!File.Exists(Path.Combine(root, "old.ps1")) && r.Removed.Contains("old.ps1"), "old program file removed");
                Check(File.Exists(Path.Combine(root, "comp-info.exe")), "the window program is kept by a release without it");
                Check(File.Exists(Path.Combine(root, "data", "r.json")), "data untouched");
                Check(File.ReadAllText(Path.Combine(r.Backup, "keep.ps1")) == "v1", "backup of the previous version");

                // The console version moves to console\: the root copies go away, the backup keeps the old places.
                Dictionary<string, string> moved = new Dictionary<string, string> { { "console/keep.ps1", "v3" }, { "console/new.BAT", "@echo v3" }, { "cloud-config.json", "{}" } };
                r = ProgramUpdate.Install(root, MakeRelease(dir, "3.0", moved, null), "3.0", "2.0");
                Check(File.ReadAllText(Path.Combine(root, "console", "keep.ps1")) == "v3" && !File.Exists(Path.Combine(root, "keep.ps1")) && r.Removed.Contains("keep.ps1"),
                    "a script moved into the script folder: " + string.Join(", ", r.Removed.ToArray()));
                Check(File.ReadAllText(Path.Combine(root, "console", "new.BAT")) == "@echo v3" && !File.Exists(Path.Combine(root, "new.BAT")) && File.ReadAllText(Path.Combine(r.Backup, "keep.ps1")) == "v2",
                    "the launcher moved too, backup of the old place");
                // and back: a later release in the old layout removes console\ scripts it does not have
                Dictionary<string, string> back = new Dictionary<string, string> { { "keep.ps1", "v4" }, { "cloud-config.json", "{}" } };
                r = ProgramUpdate.Install(root, MakeRelease(dir, "4.0", back, null), "4.0", "3.0");
                Check(File.ReadAllText(Path.Combine(root, "keep.ps1")) == "v4" && !File.Exists(Path.Combine(root, "console", "keep.ps1")) && r.Removed.Contains("console/keep.ps1"),
                    "a script moved back to the root");
                Check(File.ReadAllText(Path.Combine(r.Backup, "console", "keep.ps1")) == "v3", "the backup keeps the script folder");
                // a release of the program alone: the scripts go away, the cloud address set for this copy stays
                r = ProgramUpdate.Install(root, MakeRelease(dir, "5.0", new Dictionary<string, string> { { "comp-info.exe", "exe v5" } }, null), "5.0", "4.0");
                Check(File.ReadAllText(Path.Combine(root, "comp-info.exe")) == "exe v5" && File.Exists(Path.Combine(root, "cloud-config.json")) &&
                    !File.Exists(Path.Combine(root, "keep.ps1")), "a release with comp-info.exe alone");
            }
            finally { Directory.Delete(dir, true); }
        }

        // obj\tests.exe --fake-cloud <folder>: a copy of the program data against the fake cloud, for trying the windows of
        // the synchronization by hand (COMPINFO_ROOT=<folder>): a record changed on both sides (a conflict), a record deleted
        // in the cloud but changed here, a new record in the cloud. Runs until a file named stop appears in the folder.
        static int FakeCloudSession(string root)
        {
            using (FakeCloud cloud = new FakeCloud())
            {
                string data = Path.Combine(root, "data");
                Directory.CreateDirectory(data);
                Files.WriteJson(Path.Combine(root, "cloud-config.json"), Json.ParseObject("{\"apiUrl\":\"" + cloud.ApiUrl + "\"}"));
                KeyFile.Save(root, FakeCloud.Key);
                cloud.LatestVersion = "2099.1.1.1";   // offered by the main window
                Files.WriteJson(Path.Combine(data, "A.json"), Rec("A", "IF-042-PC1", "кабинет 12"));
                Files.WriteJson(Path.Combine(data, "B.json"), Rec("B", "IF-042-PC2", ""));
                new CloudSync(root, new CloudClient(cloud.ApiUrl, FakeCloud.Key), new ScriptedQuestions()).Run();
                // changed on both sides
                cloud.Put("A", Rec("A", "IF-042-PC1", "кабинет 14, Петров"), false);
                Files.WriteJson(Path.Combine(data, "A.json"), Rec("A", "FR-042-PC1", "кабинет 12"));
                // deleted in the cloud, changed here
                cloud.Put("B", null, true);
                Files.WriteJson(Path.Combine(data, "B.json"), Rec("B", "IF-042-PC2", "новый комментарий"));
                // new in the cloud
                cloud.Put("C", Rec("C", "IF-042-PC3", "из облака"), false);
                Console.WriteLine("ready " + cloud.ApiUrl);
                // until a file named stop appears in the folder (or 15 minutes)
                for (int i = 0; i < 15 * 60 * 4 && !File.Exists(Path.Combine(root, "stop")); i++) System.Threading.Thread.Sleep(250);
            }
            return 0;
        }

        static JsonObject Rec(string id, string host, string comment)
        {
            JsonObject r = new JsonObject();
            r["computerId"] = id; r["hostname"] = host; r["comment"] = comment;
            return r;
        }

        // Saves a record while the cloud is asked: Progress comes between the reading of data\ and the requests.
        class SavingQuestions : ScriptedQuestions, ISyncQuestions
        {
            public Action Save;
            void ISyncQuestions.Progress(string text) { if (Save != null) { Action a = Save; Save = null; a(); } }
        }

        static void BoundKey()
        {
            string root = TempDir(), path = Path.Combine(root, "cloud-key.txt"), error;
            Func<string, KeyFile.Place> real = KeyFile.Locate;
            try
            {
                Check(KeyFile.Read(root, out error) == null && error == null, "no file, no key");
                // this folder on the real drive of this computer
                KeyFile.Save(root, "secret-key");
                Check(!File.ReadAllText(path).Contains("secret-key"), "the key is not readable in the file");
                Check(KeyFile.Read(root, out error) == "secret-key" && error == null, "and is read here");

                KeyFile.Locate = delegate { return new KeyFile.Place("usb", "0401AB"); };
                Check(KeyFile.Read(root, out error) == null && error != null, "copied from the computer to a flash drive");
                KeyFile.Save(root, "ключ");
                Check(KeyFile.Read(root, out error) == "ключ", "a new key replaces it");
                KeyFile.Locate = delegate { return new KeyFile.Place("usb", "0401ab "); };
                Check(KeyFile.Read(root, out error) == "ключ", "the case of the serial number does not matter");
                string bound = File.ReadAllText(path);
                KeyFile.Locate = delegate { return new KeyFile.Place("usb", "0401AC"); };
                Check(KeyFile.Read(root, out error) == null && error != null, "copied to another flash drive");
                KeyFile.Locate = delegate { return new KeyFile.Place("volume", "0401AB"); };
                Check(KeyFile.Read(root, out error) == null && error != null, "another kind of place");
                KeyFile.Locate = delegate { throw new IOException("WMI"); };
                bool thrown = false;
                try { KeyFile.Read(root, out error); } catch (IOException) { thrown = true; }
                Check(thrown, "an unreadable serial number is not a foreign key");
                Check(File.ReadAllText(path) == bound, "reading does not change a bound file");
                KeyFile.Locate = delegate { return new KeyFile.Place("usb", "0401AB"); };
                foreach (string damaged in new[] { "comp-info-key-1 usb", "comp-info-key-1 usb !!!", "comp-info-key-1 usb AAAA", bound.Trim().Replace(" usb ", " usb AAAA") })
                {
                    File.WriteAllText(path, damaged);
                    Check(KeyFile.Read(root, out error) == null && error != null, "a damaged file: " + damaged);
                }

                // the file of an older version
                File.WriteAllText(path, "\r\n  plain-key \r\n");
                Check(KeyFile.Read(root, out error) == null && error != null && KeyFile.OldKey(root) == "plain-key", "an unprotected key is not used");
                Check(File.ReadAllText(path).Contains("plain-key"), "and is kept until a new one is entered");
                KeyFile.Save(root, "new-key");
                Check(KeyFile.Read(root, out error) == "new-key" && KeyFile.OldKey(root) == null && Directory.GetFiles(root).Length == 1, "the new key replaces it");
                using (FakeCloud cloud = new FakeCloud())
                {
                    CloudClient old = new CloudClient(cloud.ApiUrl, FakeCloud.OldKey);
                    cloud.NoRevoke = true;
                    Check(!old.RevokeKey() && old.Me(out error) != null, "an older cloud cannot revoke");
                    cloud.NoRevoke = false;
                    Check(old.RevokeKey() && old.Me(out error) == null, "the old key is revoked");
                    Check(old.RevokeKey(), "revoked already");
                }
                Check(CloudConfig.KeysUrl("https://a.example/api/client") == "https://a.example/#/keys", "the page of the keys");
            }
            finally { KeyFile.Locate = real; Directory.Delete(root, true); }
        }

        static void AutomaticSynchronization()
        {
            // the times
            DateTime t = new DateTime(2026, 12, 29, 9, 0, 0, DateTimeKind.Utc);
            AutoSyncSchedule s = new AutoSyncSchedule();
            Check(!s.Due(t.AddDays(1)), "nothing is due before the first request");
            s.Request(t, AutoSyncSchedule.AfterStart);
            Check(!s.Due(t) && s.Due(t.AddSeconds(1)), "due after the start");
            s.Started();
            Check(!s.Due(t.AddSeconds(5)), "not due while running");
            s.Request(t, AutoSyncSchedule.AfterChange);
            s.Finished(t.AddSeconds(5), true);
            Check(s.Due(t.AddSeconds(10)), "a change made during a synchronization is sent soon");
            s.Started(); s.Finished(t, true);
            Check(!s.Due(t.AddSeconds(AutoSyncSchedule.Period - 1)) && s.Due(t.AddSeconds(AutoSyncSchedule.Period)), "then every 15 minutes");
            s.DataNeeded(t.AddSeconds(60));
            Check(!s.Due(t.AddSeconds(60)), "fresh data are not asked again");
            s.DataNeeded(t.AddSeconds(AutoSyncSchedule.FreshEnough + 1));
            Check(s.Due(t.AddSeconds(AutoSyncSchedule.FreshEnough + 1)), "old data are");
            s.Started(); s.Finished(t, false);
            Check(!s.Due(t.AddSeconds(59)) && s.Due(t.AddSeconds(60)), "a failure is repeated in a minute");
            s.Started(); s.Finished(t, false);
            Check(!s.Due(t.AddSeconds(119)) && s.Due(t.AddSeconds(120)), "then the pauses grow");
            s.NetworkChanged(t);
            Check(s.Due(t.AddSeconds(5)), "the network appeared");
            s.Started(); s.Finished(t, false);
            Check(s.Due(t.AddSeconds(60)), "and the pauses start again");
            s.Started(); s.Finished(t, true);
            Check(!s.Due(t.AddDays(-30)) && s.Due(t.AddDays(-30).AddSeconds(AutoSyncSchedule.Period)), "the clock was set back");

            string root = TempDir();
            using (FakeCloud cloud = new FakeCloud())
            {
                try
                {
                    string data = Path.Combine(root, "data"), a = Path.Combine(data, "A.json"), n = Path.Combine(data, "N.json");
                    Directory.CreateDirectory(data);
                    CloudClient client = new CloudClient(cloud.ApiUrl, FakeCloud.Key);
                    Files.WriteJson(a, Rec("A", "pc-a", "1"));
                    new CloudSync(root, client, new SilentQuestions()).Run();
                    Check(cloud.Devices["A"].Data.Text("comment") == "1", "the silent synchronization sends");
                    Check(client.NewVersion() == null, "no published version");
                    cloud.LatestVersion = AppVersion.Text;
                    Check(client.NewVersion() == null, "the same version is not offered");
                    cloud.LatestVersion = "2020.1.1.1";
                    Check(client.NewVersion() == null, "an older one neither");
                    cloud.LatestVersion = "2099.1.1.1";
                    Check(client.NewVersion() == "2099.1.1.1" && new CloudSync(root, client, new SilentQuestions()).Run().NewVersion == "2099.1.1.1", "a newer version is found");

                    // the record is saved while it is being sent
                    Files.WriteJson(a, Rec("A", "pc-a", "2"));
                    SavingQuestions ui = new SavingQuestions { Save = () => Files.WriteJson(a, Rec("A", "pc-a", "3")) };
                    SyncCounts c = new CloudSync(root, client, ui).Run();
                    Check(cloud.Devices["A"].Data.Text("comment") == "2" && Files.ReadRecord(a).Text("comment") == "3", "a record saved meanwhile is not overwritten");
                    c = new CloudSync(root, client, new SilentQuestions()).Run();
                    Check(c.PushedUpdated == 1 && c.Deferred == 0 && cloud.Devices["A"].Data.Text("comment") == "3", "and goes to the cloud next time");

                    // a cloud version comes for a record saved meanwhile: a conflict next time, nobody's change is lost
                    cloud.Put("A", Rec("A", "pc-a", "cloud"), false);
                    cloud.Put("N", Rec("N", "pc-n", "cloud"), false);
                    ui.Save = () => { Files.WriteJson(a, Rec("A", "pc-a", "4")); Files.WriteJson(n, Rec("N", "pc-n", "local")); };
                    c = new CloudSync(root, client, ui).Run();
                    Check(Files.ReadRecord(a).Text("comment") == "4" && Files.ReadRecord(n).Text("comment") == "local", "the cloud version does not overwrite them");
                    c = new CloudSync(root, client, new SilentQuestions()).Run();
                    Check(c.Deferred == 2 && cloud.Devices["A"].Data.Text("comment") == "cloud" && Files.ReadRecord(a).Text("comment") == "4", "conflicts wait for the user: " + c.Deferred);

                    // deleted in the cloud, changed here meanwhile
                    Files.WriteJson(Path.Combine(data, "D.json"), Rec("D", "pc-d", ""));
                    new CloudSync(root, client, new SilentQuestions()).Run();
                    cloud.Put("D", null, true);
                    ui.Save = () => Files.WriteJson(Path.Combine(data, "D.json"), Rec("D", "pc-d", "new"));
                    new CloudSync(root, client, ui).Run();
                    Check(File.Exists(Path.Combine(data, "D.json")), "a record changed meanwhile is not deleted");

                    // one at a time
                    string refused = null;
                    ui.Save = () => { try { new CloudSync(root, client, new SilentQuestions()).Run(); } catch (IOException e) { refused = e.Message; } };
                    new CloudSync(root, client, ui).Run();
                    Check(refused != null && refused.Contains("другое окно"), "a second synchronization of the copy is refused: " + refused);
                    Check(!File.Exists(Path.Combine(root, "cloud-sync.lock")), "the lock file disappears");

                    // the collection in memory is older than the file
                    Collection k = new Collection { Snapshot = new ComputerSnapshot { Hostname = "pc-k" }, Identity = new Identity.Result { Id = "K", Source = "uuid" }, FilePath = Path.Combine(data, "K.json") };
                    int raised = 0;
                    Action count = () => raised++;
                    Records.Changed += count;
                    k.Previous = k.Save("old");
                    JsonObject web = Files.ReadRecord(k.FilePath);
                    web["comment"] = "from the web"; web["inventoried"] = true;
                    Files.WriteJson(k.FilePath, web);
                    JsonObject kept = k.Save("old");
                    Check(kept.Text("comment") == "from the web" && true.Equals(kept["inventoried"]), "the comment and marks that came from the cloud stay");
                    Check(k.Save("typed").Text("comment") == "typed" && raised == 3, "a comment typed here wins; saves are announced: " + raised);
                    Records.Changed -= count;
                }
                finally { Directory.Delete(root, true); }
            }
        }

        static void Synchronization()
        {
            // The cloud answers in English; known error codes are shown in the program's language.
            CloudClient.Response answer = new CloudClient.Response();
            answer.Status = 401;
            answer.Body = Json.Parse("{\"error\":{\"code\":\"invalid_key\",\"message\":\"The key is wrong or revoked.\"}}");
            Check(answer.ErrorMessage == "Ключ неверный или отозван.", "known cloud errors are translated by code");
            answer.Body = Json.Parse("{\"error\":{\"code\":\"invalid_something\",\"message\":\"Some English text.\"}}");
            Check(answer.ErrorMessage == "Some English text.", "unknown cloud errors show the cloud message");
            string root = TempDir();
            using (FakeCloud cloud = new FakeCloud())
            {
                try
                {
                    string data = Path.Combine(root, "data");
                    Directory.CreateDirectory(data);
                    Check(CloudConfig.ReadApiUrl(root) == CloudConfig.DefaultApiUrl, "the built-in cloud address without cloud-config.json");
                    Files.WriteJson(Path.Combine(root, "cloud-config.json"), Json.ParseObject("{\"apiUrl\":\"" + cloud.ApiUrl + "\"}"));
                    Check(CloudConfig.ReadApiUrl(root) == cloud.ApiUrl, "local test cloud address accepted");
                    CloudClient client = new CloudClient(cloud.ApiUrl, FakeCloud.Key);
                    string error;
                    Check(client.Me(out error) != null, "key accepted");
                    Check(new CloudClient(cloud.ApiUrl, "wrong").Me(out error) == null && error == "Ключ не подошёл.", "wrong key: " + error);

                    JsonObject a = Rec("A", "pc-a", "первый");
                    a["addedToExternalDatabase"] = true;
                    Files.WriteJson(Path.Combine(data, "A.json"), a);
                    Files.WriteJson(Path.Combine(data, "O.E.M..json"), Rec(null, "pc-b", ""));
                    ScriptedQuestions ui = new ScriptedQuestions();
                    SyncCounts c = new CloudSync(root, client, ui).Run();
                    Check(c.PushedNew == 2 && c.Errors.Count == 0 && c.NetworkProfiles == "missing", "first sync pushes both: " + c.PushedNew + " " + string.Join("; ", c.Errors));
                    Check(c.People == "updated" && People.Read(Path.Combine(root, "people.json"))[12] == "Іваненко Іван", "the people list is saved: " + c.People);
                    Check(new CloudSync(root, client, new ScriptedQuestions()).Run().People == "unchanged", "the same people list is not written again");
                    People.Load(root);
                    JsonObject linked = Json.ParseObject("{\"userId\":12,\"ownerId\":99,\"username\":\"TZ\"}");
                    Check(DeviceList.Person(linked) == "Іваненко Іван" && DeviceList.CardValue(linked, "ownerId").StartsWith("#99") &&
                        DeviceList.Person(Json.ParseObject("{\"username\":\"TZ\"}")) == "TZ", "people names in the table and the card");
                    People.Use(new Dictionary<long, string>());
                    Check(cloud.Devices.ContainsKey("O.E.M."), "legacy id with dots reaches the cloud unchanged: " + string.Join(" | ", new List<string>(cloud.Devices.Keys)));
                    Check(!Files.ReadRecord(Path.Combine(data, "A.json")).Has("addedToExternalDatabase"), "deprecated field removed");
                    CloudState state = CloudState.ForDisplay(root);
                    Check(state.StatusOf(Records.Load(Path.Combine(data, "A.json"), null)) == CloudState.Synced, "record synced");

                    int puts = cloud.Puts;
                    c = new CloudSync(root, client, ui).Run();
                    Check(cloud.Puts == puts && c.PushedNew + c.PushedUpdated + c.ReceivedNew + c.ReceivedUpdated == 0, "nothing to do the second time");

                    // Changed on both sides: the user keeps the cloud comment and the local hostname.
                    cloud.Put("A", Rec("A", "pc-a", "из облака"), false);
                    Files.WriteJson(Path.Combine(data, "A.json"), Rec("A", "pc-a2", "первый"));
                    ui.CloudFields.Add("comment");
                    c = new CloudSync(root, client, ui).Run();
                    JsonObject saved = Files.ReadRecord(Path.Combine(data, "A.json"));
                    Check(ui.Conflicts == 1 && c.PushedUpdated == 1, "conflict resolved and sent");
                    Check(saved.Text("hostname") == "pc-a2" && saved.Text("comment") == "из облака", "merged record: " + Json.Compact(saved));
                    Check(!ui.LastCloudNewer, "the local change after the cloud one is offered first");
                    Check(Json.Canonical(cloud.Devices["A"].Data) == Json.Canonical(saved), "cloud has the merged record");

                    // New record in the cloud, the other one deleted there.
                    cloud.Put("C/1", Rec("C/1", "pc-c", ""), false);
                    cloud.Put("O.E.M.", null, true);
                    c = new CloudSync(root, client, ui).Run();
                    Check(c.ReceivedNew == 1 && File.Exists(Path.Combine(data, "C_1.json")), "new cloud record downloaded into a safe file name");
                    Check(c.Deleted == 1 && !File.Exists(Path.Combine(data, "O.E.M..json")), "record deleted in the cloud is deleted here");

                    // An old copy of a computer uploaded under its file name collides with the record in that file.
                    JsonObject old = Rec(null, "pc-old", "");
                    old["serial"] = "SER-X";
                    JsonObject current = Rec("UUID-X", "pc-new", "");
                    current["serial"] = "SER-X";
                    Files.WriteJson(Path.Combine(data, "SER-X.json"), current);
                    c = new CloudSync(root, client, ui).Run();
                    cloud.Put("SER-X", old, false);
                    c = new CloudSync(root, client, ui).Run();
                    Check(c.Errors.Count == 1 && c.Errors[0].Contains("запись UUID-X, pc-new") && c.Errors[0].Contains("дубликат"), "duplicate explained: " + string.Join("; ", c.Errors));
                    Check(Files.ReadRecord(Path.Combine(data, "SER-X.json")).Text("computerId") == "UUID-X", "the local record is kept");
                    File.Delete(Path.Combine(data, "SER-X.json"));
                    cloud.Put("SER-X", null, true);
                    cloud.Put("UUID-X", null, true);
                    c = new CloudSync(root, client, ui).Run();

                    // A file deleted by hand comes back: local deletion never deletes in the cloud.
                    File.Delete(Path.Combine(data, "C_1.json"));
                    c = new CloudSync(root, client, ui).Run();
                    Check(File.Exists(Path.Combine(data, "C_1.json")), "locally deleted record downloaded again");

                    // Deleted in the cloud but changed here: the user restores it.
                    cloud.Put("A", null, true);
                    Files.WriteJson(Path.Combine(data, "A.json"), Rec("A", "pc-a3", ""));
                    ui.DeletedAnswer = 0;
                    c = new CloudSync(root, client, ui).Run();
                    Check(ui.Deletions == 1 && !cloud.Devices["A"].Deleted && cloud.Devices["A"].Data.Text("hostname") == "pc-a3", "restored in the cloud");
                    Check(!ui.LastDeletionNewer && ui.LastDetails.Contains("Локальное изменение новее"), "a local change after the deletion: restore offered first: " + ui.LastDetails);

                    // Deleted in the cloud after the last change here: deleting the local copy is offered first.
                    cloud.Put("A", null, true);
                    Files.WriteJson(Path.Combine(data, "A.json"), Rec("A", "pc-a4", ""));
                    File.SetLastWriteTimeUtc(Path.Combine(data, "A.json"), new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc));
                    ui.DeletedAnswer = 1;
                    c = new CloudSync(root, client, ui).Run();
                    Check(ui.LastDeletionNewer && ui.LastDetails.Contains("Удаление в облаке новее") && c.Deleted == 1 && !File.Exists(Path.Combine(data, "A.json")),
                        "the newer deletion offered first: " + ui.LastDetails);
                    cloud.Put("A", Rec("A", "pc-a5", ""), false);
                    c = new CloudSync(root, client, ui).Run();

                    // Of two collections the later one is newer, whenever it reached the cloud.
                    JsonObject early = Rec("A", "x", ""), late = Rec("A", "x", "");
                    early["collectedAt"] = "2026-11-17T11:45:00+02:00"; late["collectedAt"] = "2026-11-20T23:10:00+02:00";
                    Check(Recency.CloudNewer(early, Path.Combine(data, "A.json"), late, "2026-01-01T00:00:00Z") &&
                        !Recency.CloudNewer(late, Path.Combine(data, "A.json"), early, "2030-01-01T00:00:00Z"), "the later collection is newer");
                    Check(Recency.CloudNewer(Rec("A", "x", ""), Path.Combine(data, "A.json"), Rec("A", "y", ""), "2030-01-01T00:00:00Z") &&
                        !Recency.CloudNewer(Rec("A", "x", ""), Path.Combine(data, "A.json"), Rec("A", "y", ""), null), "the same collection: the later change, the local one without dates");

                    // Two files with one id are merged into one, then synchronized as usual.
                    JsonObject copy = Rec("A", "copy", "");
                    copy["collectedAt"] = "2030-01-01T00:00:00Z";
                    Files.WriteJson(Path.Combine(data, "dup.json"), copy);
                    c = new CloudSync(root, client, ui).Run();
                    Check(c.Merged == 1 && c.Errors.Count == 0 && !File.Exists(Path.Combine(data, "dup.json")) &&
                        Files.ReadRecord(Path.Combine(data, "A.json")).Text("hostname") == "copy" && cloud.Devices["A"].Data.Text("hostname") == "copy",
                        "one record in two files merged and sent: " + string.Join("; ", c.Errors));

                    // A new record of a computer the cloud has under an old id (a copy without that record): the user continues it.
                    JsonObject legacy = Rec("PF58Y8F9", "pc-d", "заметка из веба");
                    legacy["serial"] = "PF58Y8F9"; legacy["createdAt"] = "2026-11-01T09:00:00Z"; legacy["collectedAt"] = "2026-11-17T09:45:00Z";
                    cloud.Put("PF58Y8F9", legacy, false);
                    JsonObject fresh = Rec("UUID-D", "pc-d-new", "");
                    fresh["serial"] = "PF58Y8F9"; fresh["createdAt"] = "2026-11-21T00:10:00Z"; fresh["collectedAt"] = "2026-11-21T00:10:00Z";
                    Files.WriteJson(Path.Combine(data, "UUID-D.json"), fresh);
                    ui.SameComputerAnswer = 2;
                    c = new CloudSync(root, client, ui).Run();
                    Check(ui.SameComputerAsked == 1 && c.Deferred == 1 && !cloud.Devices.ContainsKey("UUID-D") && File.Exists(Path.Combine(data, "UUID-D.json")),
                        "a second record of one computer is not created without the user");
                    Check(ui.LastDetails.Contains("PF58Y8F9 (pc-d") && ui.LastDetails.Contains("UUID-D (pc-d-new"), "both records are named: " + ui.LastDetails);
                    // Meanwhile the download brought the cloud record here too: continuing it leaves one file.
                    Check(File.Exists(Path.Combine(data, "PF58Y8F9.json")), "the cloud record is downloaded as usual");
                    ui.SameComputerAnswer = 0;
                    c = new CloudSync(root, client, ui).Run();
                    JsonObject bound = File.Exists(Path.Combine(data, "PF58Y8F9.json")) ? Files.ReadRecord(Path.Combine(data, "PF58Y8F9.json")) : new JsonObject();
                    Check(c.Bound == 1 && !File.Exists(Path.Combine(data, "UUID-D.json")) && !cloud.Devices.ContainsKey("UUID-D"), "the cloud record is continued: " + string.Join("; ", c.Errors));
                    Check(bound.Text("computerId") == "PF58Y8F9" && bound.Text("hostname") == "pc-d-new" && bound.Text("comment") == "заметка из веба" &&
                        bound.Text("createdAt") == "2026-11-01T09:00:00Z", "one record: the newer collection, the web comment, the first creation: " + Json.Compact(bound));
                    Check(cloud.Devices["PF58Y8F9"].Data.Text("hostname") == "pc-d-new", "the continued record reaches the cloud");

                    // Kept apart on purpose: a separate record.
                    JsonObject twin = Rec("UUID-E", "pc-e", "");
                    twin["serial"] = "PF58Y8F9";
                    Files.WriteJson(Path.Combine(data, "UUID-E.json"), twin);
                    ui.SameComputerAnswer = 1;
                    c = new CloudSync(root, client, ui).Run();
                    Check(c.PushedNew == 1 && cloud.Devices.ContainsKey("UUID-E"), "a separate record on the user's word");
                }
                finally { Directory.Delete(root, true); }
            }
        }
        static void SettingsFile()
        {
            string dir = TempDir();
            string saved = AppPaths.Root;
            AppPaths.Root = dir;
            try
            {
                File.WriteAllText(Path.Combine(dir, "app-settings.json"), "{\"theme\":\"dark\"}");
                Check(Settings.Get("theme", "system") == "dark", "theme taken over from app-settings.json");
                Settings.Set("language", "uk");
                Settings.Set("domainUser", "CORP\\admin");
                string ini = File.ReadAllText(Path.Combine(dir, "comp-info.ini"));
                Check(ini.Contains("theme=dark") && ini.Contains("language=uk") && ini.Contains("domainUser=CORP\\admin") && ini.Contains("[settings]"), "ini written: " + ini);
                File.WriteAllText(Path.Combine(dir, "comp-info.ini"), "; hand-edited\r\n[settings]\r\n Theme = light \r\nlanguage=en\r\n");
                Check(Settings.Get("theme", "system") == "light" && Settings.Get("language", "") == "en" && Settings.Get("missing", "x") == "x", "hand-edited ini read");
                Settings.Set("domainUser", "");
                Check(!File.ReadAllText(Path.Combine(dir, "comp-info.ini")).Contains("domainUser="), "empty values are dropped");
                L.Choice = "system"; L.ApplyChoice();
                Check(Array.IndexOf(L.Codes, L.Code) >= 0, "system language mapped to a supported one");
                L.Choice = "en"; L.ApplyChoice();
                Check(L.Code == "en", "chosen language");
            }
            finally { AppPaths.Root = saved; L.Code = "ru"; L.Choice = "system"; Directory.Delete(dir, true); }
        }

        // Every L.T / L.F text of the programs has Ukrainian and English versions with the same edges and placeholders:
        // the WinForms sources (app\src) and the WPF ones (app\wpf, with their subfolders). XAML holds no texts:
        // they are set from the code through L.T, so a Cyrillic letter in a .xaml file is a missed translation.
        static void Translations(string app)
        {
            List<string> files = new List<string>(Directory.GetFiles(Path.Combine(app, "src"), "*.cs"));
            string wpf = Path.Combine(app, "wpf");
            if (Directory.Exists(wpf))
                foreach (string file in Directory.GetFiles(wpf, "*.*", SearchOption.AllDirectories))
                {
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    if (ext == ".cs") files.Add(file);
                    else if (ext == ".xaml")
                    {
                        string[] lines = File.ReadAllLines(file, Encoding.UTF8);
                        for (int n = 0; n < lines.Length; n++)
                        {
                            // comments may be in any language
                            string line = System.Text.RegularExpressions.Regex.Replace(lines[n], "<!--.*?(-->|$)", "");
                            Check(!System.Text.RegularExpressions.Regex.IsMatch(line, "[А-Яа-яЁёІіЇїЄєҐґ]"),
                                Path.GetFileName(file) + ":" + (n + 1) + ": a text in XAML, set it from the code with L.T");
                        }
                    }
                }
            TranslationsOf(files);
        }

        static void TranslationsOf(List<string> files)
        {
            Dictionary<string, string[]> table = new Dictionary<string, string[]>(StringComparer.Ordinal);
            for (int i = 0; i + 2 < Strings.All.Length; i += 3)
            {
                Check(!table.ContainsKey(Strings.All[i]), "translated twice: " + Strings.All[i]);
                table[Strings.All[i]] = new[] { Strings.All[i + 1], Strings.All[i + 2] };
            }
            Check(Strings.All.Length % 3 == 0, "Strings.All must hold triples");
            System.Text.RegularExpressions.Regex call = new System.Text.RegularExpressions.Regex("L\\.[TF]\\(\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            System.Text.RegularExpressions.Regex holes = new System.Text.RegularExpressions.Regex("\\{\\d+[^}]*\\}");
            int used = 0;
            foreach (string file in files)
            {
                foreach (System.Text.RegularExpressions.Match m in call.Matches(File.ReadAllText(file, Encoding.UTF8)))
                {
                    string key = System.Text.RegularExpressions.Regex.Unescape(m.Groups[1].Value);
                    used++;
                    string[] v;
                    if (!table.TryGetValue(key, out v)) { Check(false, Path.GetFileName(file) + ": no translation for «" + key + "»"); continue; }
                    foreach (string t in v)
                    {
                        Check(t.Length > 0, "empty translation of «" + key + "»");
                        Check(t.Length - t.TrimStart().Length == key.Length - key.TrimStart().Length && t.Length - t.TrimEnd().Length == key.Length - key.TrimEnd().Length,
                            "spaces at the edges differ: «" + key + "» / «" + t + "»");
                        Check(holes.Matches(t).Count == holes.Matches(key).Count, "placeholders differ: «" + key + "» / «" + t + "»");
                    }
                }
            }
            Check(used > 300, "too few interface texts found: " + used);
            L.Code = "en";
            Check(L.T("Отмена") == "Cancel" && L.F("{0:N1} ГБ", 2.0).EndsWith("GB") && L.T("нет такой строки") == "нет такой строки", "lookup");
            L.Code = "ru";
        }

        // Real copy: every record the console version marked as synced must still be synced here.
        static int CheckData(string root)
        {
            CloudState state = CloudState.ForDisplay(root);
            List<string> warnings = new List<string>();
            List<RecordFile> records = Records.ReadAll(Path.Combine(root, "data"), state, warnings);
            int synced = 0, changed = 0, missing = 0;
            foreach (RecordFile r in records)
            {
                if (r.CloudStatus == CloudState.Synced) synced++;
                else if (r.CloudStatus == CloudState.Changed) { changed++; Console.WriteLine("changed: " + r.FileName); }
                else missing++;
            }
            foreach (string w in warnings) Console.WriteLine("warning: " + w);
            Console.WriteLine("records " + records.Count + ", synced " + synced + ", changed " + changed + ", not in cloud " + missing);
            return 0;
        }
    }
}
