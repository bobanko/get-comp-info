using System;
using System.Collections.Generic;
using System.IO;

namespace CompInfo
{
    // Building and saving the record of this computer.
    public class Collection
    {
        public ComputerSnapshot Snapshot;
        public Identity.Result Identity;
        public string FilePath;
        public JsonObject Previous;       // saved record of this computer, or null
        public string PreviousError;     // the saved record exists but cannot be read
        public Identity.Match Legacy;    // old record that may belong to this computer, to confirm with the user

        public class Field
        {
            public string Name;      // record field, or "computer" for manufacturer + model
            public string Label;
            public string Previous;
            public string Current;
            public bool Changed { get { return Previous != Current; } }
        }

        public static Collection Start(string dataPath)
        {
            Collection c = new Collection();
            c.Snapshot = ComputerSnapshot.Collect();
            c.Identity = CompInfo.Identity.Find(c.Snapshot.SmbiosUuid, c.Snapshot.Serial, c.Snapshot.InstallationId, dataPath);
            if (c.Identity.Path == null)
            {
                List<Identity.Match> legacy = CompInfo.Identity.FindUnboundLegacy(dataPath, c.Snapshot.Hostname);
                if (legacy.Count > 1) throw new InvalidDataException(L.T("Несколько старых записей с таким именем. Сначала устраните дубликаты."));
                if (legacy.Count == 1) c.Legacy = legacy[0];
            }
            c.ResolvePath(dataPath);
            c.ExpectPendingChange();
            return c;
        }

        // Before the restart Windows still reports the old name and domain. A rename or domain change waiting for the
        // restart is saved as it will be, or an automatic save would put the old values back into the record.
        void ExpectPendingChange()
        {
            ComputerState s;
            try { s = ComputerState.Read(); }
            catch (Exception) { return; }
            if (s.PendingName != null) Snapshot.Hostname = s.PendingName;
            if (s.Receipt != null && !s.RebootedSinceReceipt)
            {
                if (s.ReceiptValue("Name").Length > 0) Snapshot.Hostname = s.ReceiptValue("Name");
                if (s.ReceiptValue("Domain").Length > 0) { Snapshot.Domain = s.ReceiptValue("Domain"); Snapshot.PartOfDomain = s.ReceiptMember; }
            }
        }

        // The user confirmed that the old record belongs to this computer.
        public void BindLegacy(string dataPath)
        {
            Identity.Id = Legacy.Id;
            Identity.Source = "legacyId";
            Identity.Path = Legacy.Path;
            Legacy = null;
            ResolvePath(dataPath);
        }

        void ResolvePath(string dataPath)
        {
            string safe = System.Text.RegularExpressions.Regex.Replace(Identity.Id, "[<>:\"/\\\\|?*]", "_").Trim().TrimEnd('.');
            FilePath = Identity.Path ?? Path.Combine(dataPath, safe + ".json");
            Previous = null;
            PreviousError = null;
            if (File.Exists(FilePath))
            {
                try { Previous = Files.ReadRecord(FilePath); }
                catch (Exception e) { PreviousError = e.Message; }
            }
        }

        public string PreviousComment
        {
            get { return Previous == null ? "" : (Previous.Text("comment") ?? ""); }
        }

        // The record exactly as it will be saved, in the field order of the console version.
        public JsonObject Build(string comment, string savedAt)
        {
            ComputerSnapshot s = Snapshot;
            JsonObject r = new JsonObject();
            r["computerId"] = Identity.Id;
            r["computerIdSource"] = Identity.Source;
            r["hostname"] = s.Hostname;
            r["ip"] = s.Ip;
            r["mac"] = s.Mac;
            r["serial"] = s.Serial;
            r["smbiosUuid"] = s.SmbiosUuid;
            r["windowsMachineGuid"] = Identity.InstallationId;
            r["partOfDomain"] = s.PartOfDomain;
            r["domain"] = s.Domain;
            r["manufacturer"] = s.Manufacturer;
            r["model"] = s.Model;
            r["username"] = s.Username;
            r["comment"] = comment;
            r["windows"] = s.Windows;
            r["esetInstalled"] = s.EsetInstalled.HasValue ? (object)s.EsetInstalled.Value : null;
            r["collectedAt"] = savedAt;
            r["createdAt"] = savedAt;
            if (Previous != null)
            {
                if (!string.IsNullOrWhiteSpace(Previous.Text("createdAt"))) r["createdAt"] = Previous["createdAt"];
                // Legacy records only have the date of their last collection.
                else if (!string.IsNullOrWhiteSpace(Previous.Text("collectedAt"))) r["createdAt"] = Previous["collectedAt"];
                // Fields set in the web interface, not on the computer, are kept.
                foreach (string name in Records.WebFields)
                    if (Previous[name] != null) r[name] = Previous[name];
            }
            return r;
        }

        public static string Show(JsonObject r, string name)
        {
            if (r == null) return null;
            if (name == "computer")
            {
                List<string> parts = new List<string>();
                foreach (string n in new string[] { "manufacturer", "model" })
                    if (!string.IsNullOrWhiteSpace(r.Text(n))) parts.Add(r.Text(n));
                return parts.Count > 0 ? string.Join(" ", parts) : "";
            }
            if (name == "esetInstalled") return ComputerSnapshot.EsetText(r[name]);
            if (name == "partOfDomain") { object v = r[name]; return v == null ? "" : (v is bool && (bool)v ? L.T("да") : L.T("нет")); }
            return r.Text(name) ?? "";
        }

        static string[][] FieldNames { get { return new[]
        {
            new[] { "computerId", L.T("ID компьютера") },
            new[] { "hostname", L.T("Имя компьютера") },
            new[] { "windowsMachineGuid", L.T("ID установки Windows") },
            new[] { "partOfDomain", L.T("Член домена") },
            new[] { "domain", L.T("Домен / группа") },
            new[] { "ip", L.T("IP-адрес") },
            new[] { "mac", L.T("MAC-адрес") },
            new[] { "serial", L.T("Серийный номер") },
            new[] { "computer", L.T("Компьютер") },
            new[] { "username", L.T("Учётная запись Windows") },
            new[] { "comment", L.T("Комментарий") },
            new[] { "windows", "Windows" },
            new[] { "esetInstalled", "ESET" },
        }; } }

        public List<Field> Compare(JsonObject current)
        {
            List<Field> fields = new List<Field>();
            foreach (string[] f in FieldNames)
            {
                Field field = new Field();
                field.Name = f[0];
                field.Label = f[1];
                field.Current = Show(current, f[0]);
                field.Previous = Previous == null ? null : Show(Previous, f[0]);
                fields.Add(field);
            }
            return fields;
        }

        public bool HasChanges(string comment)
        {
            if (Previous == null) return true;
            foreach (Field f in Compare(Build(comment, "")))
                if (f.Changed) return true;
            return false;
        }

        public JsonObject Save(string comment)
        {
            JsonObject record;
            lock (Files.RecordLock)
            {
                comment = Refresh(comment);
                // The actual save time, after the user has confirmed.
                record = Build(comment, DateTime.Now.ToString("o"));
                Files.WriteJson(FilePath, record);
            }
            Records.RaiseChanged();
            return record;
        }

        // The file may be newer than Previous: a synchronization brought the comment and the marks of the web interface.
        // Returns the comment to show and save: the one of the file unless the user has changed it here.
        public string Refresh(string comment)
        {
            JsonObject now;
            try
            {
                if (!File.Exists(FilePath)) return comment;
                now = Files.ReadRecord(FilePath);
            }
            catch (Exception) { return comment; }
            bool edited = (comment ?? "") != PreviousComment;
            Previous = now;
            return edited ? comment : PreviousComment;
        }

        // Values the program has just set; null fields are taken from the computer as it is now.
        public class Expected
        {
            public string Hostname;      // the name after the restart
            public bool? PartOfDomain;
            public string Domain;
            public bool SetIp;           // use Ip below (null: no address yet, e.g. DHCP without a lease)
            public string Ip;
            public ICollection<string> OldIps;   // addresses the computer no longer has, not to be saved again
        }

        // Saves the record of this computer right after the program changed its name, domain or address, so the
        // local database (and, after synchronization, the colleagues' free addresses) knows the new values at once.
        // The comment and, if the record exists, the user are kept: the change is not about them.
        // Returns the saved record, or null with the reason when the record has to be saved through «Сбор информации».
        public static JsonObject SaveAfterChange(string dataPath, Expected e, out string skipped)
        {
            skipped = null;
            Collection c = Start(dataPath);
            if (c.Legacy != null) { skipped = L.T("есть старая запись без устойчивого ID, подтвердите её в «Сборе информации»"); return null; }
            if (c.PreviousError != null) { skipped = L.T("запись не читается: ") + c.PreviousError; return null; }
            c.Apply(e);
            return c.Save(c.PreviousComment);
        }

        public void Apply(Expected e)
        {
            // The program may run as the administrator from the UAC window: the user of the computer stays.
            if (Previous != null && !string.IsNullOrEmpty(Previous.Text("username"))) Snapshot.Username = Previous.Text("username");
            if (e == null) return;
            if (!string.IsNullOrEmpty(e.Hostname)) Snapshot.Hostname = e.Hostname;
            if (e.PartOfDomain.HasValue) Snapshot.PartOfDomain = e.PartOfDomain.Value;
            if (e.Domain != null) Snapshot.Domain = e.Domain;
            if (e.SetIp) Snapshot.Ip = string.IsNullOrEmpty(e.Ip) ? null : e.Ip;
            else if (e.OldIps != null && Snapshot.Ip != null && e.OldIps.Contains(Snapshot.Ip)) Snapshot.Ip = null;
        }
    }
}
