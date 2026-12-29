using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CompInfo
{
    // HTTP access to the cloud API with the personal key.
    public class CloudClient
    {
        public class Response
        {
            public int Status;
            public object Body;
            public JsonObject Object { get { return Body as JsonObject; } }

            public string ErrorMessage
            {
                get
                {
                    JsonObject error = Object == null ? null : Object["error"] as JsonObject;
                    string known = error == null ? null : ErrorText(error.Text("code"));
                    if (known != null) return known;
                    string message = error == null ? null : error.Text("message");
                    return string.IsNullOrEmpty(message) ? L.T("Облако ответило кодом ") + Status + "." : message;
                }
            }
        }

        // The cloud answers errors in English; the program shows its own translation by error code
        // and the cloud's message for codes it does not know.
        public static string ErrorText(string code)
        {
            switch (code)
            {
                case "unauthorized": return L.T("Нужен личный ключ доступа.");
                case "invalid_key": return L.T("Ключ неверный или отозван.");
                case "user_disabled": return L.T("Пользователь отключён.");
                case "forbidden": return L.T("Недостаточно прав: роль пользователя не даёт доступа к этому действию.");
                case "invalid_id": return L.T("Недопустимый идентификатор устройства.");
                case "invalid_data": return L.T("Запись устройства должна быть JSON-объектом.");
                case "id_mismatch": return L.T("computerId записи не совпадает с её идентификатором.");
                case "too_large": return L.T("Запись устройства больше 64 КБ.");
                case "busy": return L.T("Запись одновременно изменяется. Повторите попытку.");
                case "conflict": return L.T("Запись уже изменили в облаке.");
                case "deleted": return L.T("Запись удалена в облаке.");
                case "no_release": return L.T("В облаке ещё нет опубликованных версий программы.");
                case "no_settings": return L.T("Настройки сети в облаке ещё не заданы.");
                case "not_found": return L.T("Не найдено в облаке.");
                case "internal": return L.T("Внутренняя ошибка сервера.");
                default: return null;
            }
        }

        public readonly string ApiUrl;
        public string Key;
        public JsonObject User;      // owner of the key, after Me()

        public CloudClient(string apiUrl, string key)
        {
            ApiUrl = apiUrl;
            Key = key;
        }

        HttpWebRequest NewRequest(string method, string url)
        {
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = method;
            request.Timeout = 60000;
            request.ReadWriteTimeout = 60000;
            request.UserAgent = "comp-info/" + AppVersion.Text;
            request.Headers["Authorization"] = "Bearer " + Key;
            IWebProxy proxy = WebRequest.GetSystemWebProxy();
            proxy.Credentials = CredentialCache.DefaultNetworkCredentials;
            request.Proxy = proxy;
            return request;
        }

        // Error statuses come back as responses; only an unreachable cloud throws.
        static HttpWebResponse Send(HttpWebRequest request, byte[] body)
        {
            try
            {
                if (body != null)
                {
                    request.ContentLength = body.Length;
                    using (Stream s = request.GetRequestStream()) s.Write(body, 0, body.Length);
                }
                return (HttpWebResponse)request.GetResponse();
            }
            catch (WebException e)
            {
                if (e.Response == null) throw new IOException(L.T("Облако недоступно (") + request.RequestUri + "): " + e.Message, e);
                return (HttpWebResponse)e.Response;
            }
        }

        static object ReadBody(HttpWebResponse response)
        {
            string text;
            using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8)) text = reader.ReadToEnd();
            if (string.IsNullOrWhiteSpace(text)) return null;
            try { return Json.Parse(text); } catch (Exception) { return null; }
        }

        public Response Request(string method, string url, object body)
        {
            HttpWebRequest request = NewRequest(method, url);
            request.Accept = "application/json";
            byte[] bytes = null;
            if (body != null)
            {
                bytes = Encoding.UTF8.GetBytes(Json.Compact(body));
                request.ContentType = "application/json; charset=utf-8";
            }
            using (HttpWebResponse response = Send(request, bytes))
            {
                Response r = new Response();
                r.Status = (int)response.StatusCode;
                r.Body = ReadBody(response);
                return r;
            }
        }

        public void Download(string url, string path)
        {
            using (HttpWebResponse response = Send(NewRequest("GET", url), null))
            {
                if ((int)response.StatusCode != 200)
                {
                    Response r = new Response();
                    r.Status = (int)response.StatusCode;
                    r.Body = ReadBody(response);
                    throw new IOException(r.ErrorMessage);
                }
                using (FileStream output = File.Create(path)) response.GetResponseStream().CopyTo(output);
            }
        }

        // GET /me: the owner of the key, or null when the key is not accepted (the reason goes to error).
        public JsonObject Me(out string error)
        {
            Response r = Request("GET", ApiUrl + "/me", null);
            error = null;
            if (r.Status == 200) return r.Object ?? new JsonObject();
            if (r.Status == 401) { error = r.ErrorMessage; return null; }
            throw new IOException(r.ErrorMessage);
        }

        public static string UserText(JsonObject me)
        {
            return me.Text("name") + " <" + me.Text("email") + L.T(">, роль ") + me.Text("role");
        }

        // ---------- personal key ----------

        public static string KeyFromFile(string root)
        {
            string path = Path.Combine(root, "cloud-key.txt");
            if (!File.Exists(path)) return null;
            foreach (string line in File.ReadAllLines(path))
                if (line.Trim().Length > 0) return line.Trim();
            return null;
        }

        public static void SaveKey(string root, string key)
        {
            string path = Path.Combine(root, "cloud-key.txt");
            Files.AssertNoLink(path);
            File.WriteAllText(path, key + Environment.NewLine, new UTF8Encoding(false));
        }

        // ---------- network profiles ----------

        // Saves the cloud network profiles to network-profiles.json. Returns updated | unchanged | missing.
        public string UpdateNetworkProfiles(string root)
        {
            Response r = Request("GET", ApiUrl + "/settings/network", null);
            if (r.Status == 404) return "missing";
            if (r.Status != 200) throw new IOException(r.ErrorMessage);
            string path = Path.Combine(root, "network-profiles.json");
            if (File.Exists(path))
            {
                try { if (Json.Hash(Files.ReadRecord(path)) == Json.Hash(r.Body)) return "unchanged"; }
                catch (Exception) { }
            }
            Files.WriteJson(path, r.Body);
            return "updated";
        }

        // Saves the names of the people records link to people.json. Returns updated | unchanged | missing (an older cloud).
        public string UpdatePeople(string root)
        {
            Response r = Request("GET", ApiUrl + "/people", null);
            if (r.Status == 404) return "missing";
            if (r.Status != 200) throw new IOException(r.ErrorMessage);
            string path = Path.Combine(root, "people.json");
            if (File.Exists(path))
            {
                try { if (Json.Hash(Files.ReadRecord(path)) == Json.Hash(r.Body)) return "unchanged"; }
                catch (Exception) { }
            }
            Files.WriteJson(path, r.Body);
            return "updated";
        }

        // Current release in the cloud, or null when nothing is published.
        public JsonObject LatestRelease()
        {
            Response r = Request("GET", ApiUrl + "/program/latest", null);
            if (r.Status == 200) return r.Object;
            if (r.Status == 404) return null;
            throw new IOException(r.ErrorMessage);
        }

        // The current version in the cloud when it is newer than this program, otherwise null.
        public string NewVersion()
        {
            JsonObject release = LatestRelease();
            string version = release == null ? null : release.Text("version");
            return version != null && ProgramUpdate.IsNewer(version, AppVersion.Text) ? version : null;
        }
    }

    // Comparison and merge of two versions of a record.
    public static class RecordDiff
    {
        static Dictionary<string, string> Labels { get { return new Dictionary<string, string>
        {
            { "computerId", L.T("Идентификатор компьютера") }, { "computerIdSource", L.T("Источник идентификатора") },
            { "hostname", L.T("Имя компьютера") }, { "ip", L.T("IP-адрес") }, { "mac", L.T("MAC-адрес") },
            { "serial", L.T("Серийный номер") }, { "smbiosUuid", "UUID" }, { "manufacturer", L.T("Производитель") },
            { "windowsMachineGuid", L.T("ID установки Windows") }, { "partOfDomain", L.T("Член домена") }, { "domain", L.T("Домен / рабочая группа") },
            { "model", L.T("Модель") }, { "username", L.T("Учётная запись Windows") }, { "userId", L.T("Пользователь (по факту)") }, { "ownerId", L.T("МВО (по ведомости)") },
            { "comment", L.T("Комментарий") },
            { "windows", "Windows" }, { "esetInstalled", L.T("ESET установлен") }, { "collectedAt", L.T("Дата сбора") }, { "createdAt", L.T("Дата создания") },
        }; } }

        public static string Label(string name)
        {
            string label;
            return Labels.TryGetValue(name, out label) ? label : name;
        }

        public static string ValueText(JsonObject record, string name)
        {
            if (!record.Has(name)) return L.T("(поле отсутствует)");
            object v = record[name];
            if (v == null) return "(null)";
            string s = v as string;
            if (s != null) return s.Length == 0 ? L.T("(пустая строка)") : s;
            if (Array.IndexOf(People.Fields, name) >= 0 && People.Id(v).HasValue) return People.Label(v);
            return Json.Compact(v);
        }

        // Names present in either version, in the order they appear.
        public static List<string> AllFields(JsonObject local, JsonObject incoming)
        {
            List<string> names = new List<string>(local.Names);
            foreach (string n in incoming.Names) if (!names.Contains(n)) names.Add(n);
            return names;
        }

        public static List<string> Differences(JsonObject local, JsonObject incoming)
        {
            List<string> names = AllFields(local, incoming);
            names.Sort(StringComparer.Create(CultureInfo.CurrentCulture, true));
            List<string> result = new List<string>();
            foreach (string n in names)
            {
                if (local.Has(n) != incoming.Has(n) || Json.Canonical(local[n]) != Json.Canonical(incoming[n])) result.Add(n);
            }
            return result;
        }

        // Local version with the given fields taken from the incoming one.
        public static JsonObject Merge(JsonObject local, JsonObject incoming, IEnumerable<string> incomingFields)
        {
            JsonObject result = local.Clone();
            foreach (string name in incomingFields)
            {
                result.Remove(name);
                if (incoming.Has(name)) result[name] = incoming[name] == null ? null : Json.Parse(Json.Compact(incoming[name]));
            }
            return result;
        }
    }

    // Decisions the synchronization needs from the user; called on the sync thread.
    // The newer version is the one offered by default (user's choice, 21.11.2026; Recency).
    public interface ISyncQuestions
    {
        void Progress(string text);
        // Conflict with the cloud version: returns cloud | local | merged | defer and the record to keep.
        string ResolveConflict(string title, JsonObject local, JsonObject cloud, bool cloudNewer, out JsonObject result);
        // The record was deleted in the cloud but changed here: 0 restore, 1 delete locally, 2 defer.
        // deletionNewer: the deletion came after the last local change, so «delete locally» is offered first.
        int DeletedInCloud(string title, string details, bool deletionNewer);
        // The cloud has another record of this computer: 0 continue it (one record), 1 send a separate record, 2 defer.
        int SameComputer(string title, string details);
    }

    // Which version of a record is newer. Without the dates the local version wins, as before.
    public static class Recency
    {
        public static DateTime FileTime(string path)
        {
            try { return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue; }
            catch (Exception) { return DateTime.MinValue; }
        }

        // A conflict: the later collection (collectedAt); for the same collection the later change —
        // of the local file or in the cloud (updatedAt of the cloud version). A late synchronization of an old
        // collection elsewhere does not make the cloud version newer.
        public static bool CloudNewer(JsonObject local, string localPath, JsonObject cloud, string cloudChangedAt)
        {
            DateTime a = Fmt.Moment(local == null ? null : local.Text("collectedAt"));
            DateTime b = Fmt.Moment(cloud == null ? null : cloud.Text("collectedAt"));
            if (a != DateTime.MinValue && b != DateTime.MinValue && a != b) return b > a;
            return Fmt.Moment(cloudChangedAt) > FileTime(localPath);
        }

        // A record deleted in the cloud but changed here: the deletion is newer than the last change of the local file.
        public static bool DeletionNewer(string localPath, string deletedAt)
        {
            return Fmt.Moment(deletedAt) > FileTime(localPath);
        }
    }

    public class SyncCounts
    {
        public int PushedNew, PushedUpdated, PushedSame, ReceivedNew, ReceivedUpdated, Deleted, Deferred;
        // Extra files of a record that were merged into one (Records.MergeDuplicates).
        public int Merged;
        // Local records that continued the cloud record of the same computer instead of making a second one.
        public int Bound;
        public List<string> Errors = new List<string>();
        public string NetworkProfiles;
        public string People;
        public string NewVersion;
    }

    // Full synchronization of one copy of the program (Invoke-CloudSync).
    public class CloudSync
    {
        public const int PageSize = 200;

        class Item
        {
            public string Id, Path, File, Hash;
            public JsonObject Record;
        }

        readonly string root, dataPath;
        readonly CloudClient client;
        readonly ISyncQuestions ui;
        CloudState state;
        readonly Dictionary<string, Item> local = new Dictionary<string, Item>(StringComparer.Ordinal);
        readonly Dictionary<string, List<string>> skipped = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        public readonly SyncCounts Counts = new SyncCounts();

        public CloudSync(string root, CloudClient client, ISyncQuestions ui)
        {
            this.root = root;
            this.client = client;
            this.ui = ui;
            dataPath = Path.Combine(root, "data");
            state = CloudState.Read(root, client.ApiUrl);
        }

        public static StringComparer NameOrder { get { return StringComparer.Create(CultureInfo.CurrentCulture, true); } }

        // One synchronization of a copy at a time, also from another window of the program (the one with administrator
        // rights): the lock file is held while it runs and disappears by itself, even when the program is killed.
        public SyncCounts Run()
        {
            FileStream held;
            try { held = new FileStream(Path.Combine(root, "cloud-sync.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
            catch (IOException e)
            {
                if ((e.HResult & 0xFFFF) != 32) throw;   // ERROR_SHARING_VIOLATION
                throw new IOException(L.T("Эту копию базы уже синхронизирует другое окно программы."), e);
            }
            using (held)
            {
                state = CloudState.Read(root, client.ApiUrl);
                return Synchronize();
            }
        }

        SyncCounts Synchronize()
        {
            ReadLocal();
            ui.Progress(L.T("Отправка изменений…"));
            List<string> ids = new List<string>(local.Keys);
            ids.Sort(NameOrder);
            foreach (string id in ids)
            {
                Item item = local[id];
                CloudState.Entry entry;
                if (state.Records.TryGetValue(id, out entry) && entry.Hash == item.Hash) continue;
                SendRecord(item);
                state.Save(root);
            }

            // A record deleted locally comes back with a full download: local deletion never deletes in the cloud.
            bool missing = false;
            foreach (string id in state.Records.Keys)
                if (!local.ContainsKey(id) && !skipped.ContainsKey(id)) { missing = true; break; }
            ui.Progress(L.T("Загрузка базы из облака…"));
            Receive(missing);

            state.LastSyncAt = DateTime.Now.ToString("o");
            state.Save(root);

            try { Counts.NetworkProfiles = client.UpdateNetworkProfiles(root); }
            catch (Exception e) { Counts.Errors.Add(L.T("Профили сети не загружены: ") + e.Message); }
            try { Counts.People = client.UpdatePeople(root); }
            catch (Exception e) { Counts.Errors.Add(L.T("Список людей не загружен: ") + e.Message); }

            // A newer program version is only a hint: failing to check it must not fail the sync.
            try
            {
                Counts.NewVersion = client.NewVersion();
            }
            catch (Exception) { }
            return Counts;
        }

        // Reads data\*.json and drops deprecated fields from the files. Files sharing one id are merged into one
        // (Records.MergeDuplicates); when that fails, the record is skipped until the user keeps only one of the files.
        void ReadLocal()
        {
            Directory.CreateDirectory(dataPath);
            string[] files = Directory.GetFiles(dataPath, "*.json");
            Array.Sort(files, NameOrder);
            foreach (string path in files)
            {
                string file = Path.GetFileName(path);
                JsonObject record;
                try
                {
                    record = Files.ReadRecord(path);
                    bool removed = false;
                    foreach (string name in Records.DeprecatedFields) removed |= record.Remove(name);
                    if (removed) Files.WriteJson(path, record);
                }
                catch (Exception e)
                {
                    Counts.Errors.Add(file + ": " + e.Message);
                    continue;
                }
                string id = Records.CloudId(record, file);
                if (local.ContainsKey(id) || skipped.ContainsKey(id))
                {
                    if (local.ContainsKey(id)) { skipped[id] = new List<string> { local[id].File }; local.Remove(id); }
                    skipped[id].Add(file);
                    continue;
                }
                Item item = new Item();
                item.Id = id; item.Path = path; item.File = file; item.Record = record; item.Hash = Json.Hash(record);
                local[id] = item;
            }
            // One record in several files: one file is kept (Records.MergeDuplicates), the record takes part as usual.
            foreach (string id in new List<string>(skipped.Keys))
            {
                List<string> files2 = skipped[id];
                try
                {
                    string kept = Records.MergeDuplicates(id, files2.ConvertAll(f => Path.Combine(dataPath, f)));
                    JsonObject record = Files.ReadRecord(kept);
                    Item item = new Item();
                    item.Id = id; item.Path = kept; item.File = Path.GetFileName(kept); item.Record = record; item.Hash = Json.Hash(record);
                    local[id] = item;
                    skipped.Remove(id);
                    Counts.Merged += files2.Count - 1;
                }
                catch (Exception e)
                {
                    Counts.Errors.Add(L.T("Несколько файлов с идентификатором ") + id + ": " + string.Join(", ", files2) + L.T(". Оставьте один и повторите синхронизацию.") +
                        " (" + e.Message + ")");
                }
            }
        }

        // The program saved the record after this synchronization had read it (or created its file): the newer file stays
        // and goes to the cloud next time. Under Files.RecordLock.
        bool ChangedMeanwhile(string id, string path)
        {
            Item known;
            if (!local.TryGetValue(id, out known)) return File.Exists(path);
            if (!File.Exists(known.Path)) return false;
            try { return Json.Hash(Files.ReadRecord(known.Path)) != known.Hash; }
            catch (Exception) { return true; }
        }

        // A version of the cloud goes to the file; false: the file was changed meanwhile and nothing is done, so the next
        // synchronization finds the change on the old revision (a conflict, not a silent overwrite of the cloud version).
        bool TakeCloud(string id, string path, JsonObject record, int revision)
        {
            lock (Files.RecordLock)
            {
                if (ChangedMeanwhile(id, path)) return false;
                SetLocal(id, path, record, revision);
                return true;
            }
        }

        // The cloud accepted the local version. A file changed meanwhile keeps its values: they are based on that version.
        void Accepted(Item item, JsonObject record, int revision)
        {
            lock (Files.RecordLock)
            {
                if (!ChangedMeanwhile(item.Id, item.Path)) { SetLocal(item.Id, item.Path, record, revision); return; }
                CloudState.Entry entry = new CloudState.Entry();
                entry.File = item.File; entry.Revision = revision; entry.Hash = Json.Hash(record);
                state.Records[item.Id] = entry;
                item.Hash = "";   // differs from the entry: Receive leaves the file alone
            }
        }

        void SetLocal(string id, string path, JsonObject record, int revision)
        {
            Files.WriteJson(path, record);
            JsonObject saved = Files.ReadRecord(path);
            Item item = new Item();
            item.Id = id; item.Path = path; item.File = Path.GetFileName(path); item.Record = saved; item.Hash = Json.Hash(saved);
            local[id] = item;
            CloudState.Entry entry = new CloudState.Entry();
            entry.File = item.File; entry.Revision = revision; entry.Hash = item.Hash;
            state.Records[id] = entry;
        }

        // false: the file was changed meanwhile and stays (as a record deleted in the cloud but changed here).
        bool RemoveLocal(string id)
        {
            lock (Files.RecordLock)
            {
                Item item;
                if (local.TryGetValue(id, out item) && File.Exists(item.Path))
                {
                    if (ChangedMeanwhile(id, item.Path)) return false;
                    File.Delete(item.Path);
                }
                local.Remove(id);
                state.Records.Remove(id);
                return true;
            }
        }

        static string Title(Item item)
        {
            string hostname = item.Record.Text("hostname") ?? "";
            if (hostname.Length == 0) hostname = item.Id;
            return hostname + " — " + item.File;
        }

        // .NET Framework silently drops trailing dots from URL path segments ("O.E.M." -> "O.E.M"),
        // so dots are escaped too; the server decodes them back.
        string DeviceUrl(string id)
        {
            return client.ApiUrl + "/devices/" + Uri.EscapeDataString(id).Replace(".", "%2E");
        }

        static int Int(object v) { return v == null ? 0 : Convert.ToInt32(v); }

        // Uploads one local record, resolving conflicts and cloud deletions with the user.
        void SendRecord(Item item)
        {
            CloudState.Entry entry;
            object baseRevision = state.Records.TryGetValue(item.Id, out entry) ? (object)entry.Revision : null;
            JsonObject record = item.Record;
            bool restore = false, duplicateCheck = true;
            while (true)
            {
                JsonObject body = new JsonObject();
                body["baseRevision"] = baseRevision;
                body["data"] = record;
                body["restore"] = restore;
                // A new record of a computer that the cloud already has under another id is refused (409 duplicate).
                body["duplicateCheck"] = duplicateCheck;
                CloudClient.Response r = client.Request("PUT", DeviceUrl(item.Id), body);
                JsonObject o = r.Object ?? new JsonObject();
                if (r.Status == 200)
                {
                    JsonObject device = (JsonObject)o["device"];
                    int revision = Int(device["revision"]);
                    Accepted(item, (JsonObject)device["data"], revision);
                    if (!(o["changed"] is bool && (bool)o["changed"])) Counts.PushedSame++;
                    else if (revision == 1) Counts.PushedNew++;
                    else Counts.PushedUpdated++;
                    return;
                }
                JsonObject error = o["error"] as JsonObject;
                if (r.Status == 409 && error != null && error.Text("code") == "duplicate" && o["existing"] is JsonObject)
                {
                    JsonObject existing = (JsonObject)o["existing"];
                    string existingId = existing.Text("id");
                    string details = L.T("В облаке уже есть запись этого компьютера: ") + Describe(existingId, existing["data"] as JsonObject) +
                        L.T(", изменил(а) ") + existing.Text("updatedBy") + ", " + Fmt.Date(existing.Text("updatedAt")) + ".\n" +
                        L.T("Эта запись: ") + Describe(item.Id, record) + ".\n\n" +
                        L.T("«Продолжить запись из облака» объединит их в одну: останется более новый сбор, комментарий не потеряется, второй записи в облаке не будет.");
                    int choice = ui.SameComputer(Title(item), details);
                    if (choice == 1) { duplicateCheck = false; continue; }
                    if (choice != 0) { Counts.Deferred++; return; }
                    Counts.Bound++;
                    SendRecord(Bind(item, record, existingId, existing));
                    return;
                }
                if (r.Status == 409)
                {
                    JsonObject current = (JsonObject)o["current"];
                    string title = Title(item) + L.T(" | в облаке изменил(а) ") + current.Text("updatedBy") + ", " + Fmt.Date(current.Text("updatedAt"));
                    JsonObject result;
                    bool cloudNewer = Recency.CloudNewer(record, item.Path, (JsonObject)current["data"], current.Text("updatedAt"));
                    string action = ui.ResolveConflict(title, record, (JsonObject)current["data"], cloudNewer, out result);
                    if (action == "defer") { Counts.Deferred++; return; }
                    if (action == "cloud")
                    {
                        if (TakeCloud(item.Id, item.Path, (JsonObject)current["data"], Int(current["revision"]))) Counts.ReceivedUpdated++;
                        else Counts.Deferred++;
                        return;
                    }
                    // Local or merged version: send it on top of the cloud revision just reviewed.
                    record = result;
                    baseRevision = Int(current["revision"]);
                    continue;
                }
                if (r.Status == 410)
                {
                    JsonObject current = o["current"] as JsonObject ?? new JsonObject();
                    DateTime changed = Recency.FileTime(item.Path);
                    string details = L.T("Запись удалена в облаке: ") + current.Text("updatedBy") + ", " + Fmt.Date(current.Text("updatedAt")) +
                        L.T(".\nЛокальная копия изменена после последней синхронизации.");
                    if (changed != DateTime.MinValue) details += "\n" + L.T("Локальное изменение: ") + Fmt.Date(changed.ToString("o"));
                    bool deletionNewer = Recency.DeletionNewer(item.Path, current.Text("updatedAt"));
                    if (changed != DateTime.MinValue && Fmt.Moment(current.Text("updatedAt")) != DateTime.MinValue)
                        details += "\n\n" + (deletionNewer ? L.T("Удаление в облаке новее локального изменения.") : L.T("Локальное изменение новее удаления в облаке."));
                    int choice = ui.DeletedInCloud(Title(item), details, deletionNewer);
                    if (choice == 0) { restore = true; continue; }
                    if (choice == 1) { if (RemoveLocal(item.Id)) Counts.Deleted++; else Counts.Deferred++; return; }
                    Counts.Deferred++;
                    return;
                }
                if (r.Status == 400 || r.Status == 413)
                {
                    Counts.Errors.Add(item.File + ": " + r.ErrorMessage);
                    return;
                }
                throw new IOException(item.File + ": " + r.ErrorMessage);
            }
        }

        static string Describe(string id, JsonObject data)
        {
            data = data ?? new JsonObject();
            string collected = Fmt.Date(data.Text("collectedAt"));
            return id + " (" + (data.Text("hostname") ?? "?") + (collected.Length > 0 ? L.T(", собрана ") + collected : "") + ")";
        }

        // The local record continues the cloud record of the same computer (the user's answer to a duplicate): one record
        // under the cloud id (Records.Combine of both versions, newest first), in the file of that id. The old file is
        // copied to data\.duplicates first. Returns the record to send on top of the cloud revision.
        Item Bind(Item item, JsonObject record, string id, JsonObject existing)
        {
            JsonObject cloudData = existing["data"] as JsonObject ?? new JsonObject();
            string target = Path.Combine(dataPath, Records.SafeFileName(id));
            Item there;
            if (local.TryGetValue(id, out there)) target = there.Path;
            bool cloudNewer = Recency.CloudNewer(record, item.Path, cloudData, existing.Text("updatedAt"));
            List<JsonObject> versions = cloudNewer
                ? new List<JsonObject> { cloudData.Clone(), record.Clone() }
                : new List<JsonObject> { record.Clone(), cloudData.Clone() };
            if (there != null && there != item) versions.Add(there.Record.Clone());
            JsonObject merged = Records.Combine(versions);
            merged["computerId"] = id;
            merged["computerIdSource"] = cloudData.Text("computerIdSource") ?? "legacyId";

            string backup = Path.Combine(dataPath, ".duplicates", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(backup);
            File.Copy(item.Path, Path.Combine(backup, item.File), true);
            if (File.Exists(target) && !string.Equals(item.Path, target, StringComparison.OrdinalIgnoreCase))
                File.Copy(target, Path.Combine(backup, Path.GetFileName(target)), true);
            Files.WriteJson(target, merged);
            if (!string.Equals(item.Path, target, StringComparison.OrdinalIgnoreCase)) File.Delete(item.Path);
            local.Remove(item.Id);
            state.Records.Remove(item.Id);

            CloudState.Entry entry = new CloudState.Entry();
            entry.File = Path.GetFileName(target);
            entry.Revision = Int(existing["revision"]);
            entry.Hash = Json.Hash(cloudData);
            state.Records[id] = entry;
            JsonObject saved = Files.ReadRecord(target);
            Item bound = new Item();
            bound.Id = id; bound.Path = target; bound.File = Path.GetFileName(target); bound.Record = saved; bound.Hash = Json.Hash(saved);
            local[id] = bound;
            return bound;
        }

        // Downloads cloud changes since the saved cursor. Locally changed records that were not sent stay as they are.
        void Receive(bool full)
        {
            long since = full ? 0 : state.Cursor;
            bool more;
            do
            {
                CloudClient.Response r = client.Request("GET", client.ApiUrl + "/devices?since=" + since + "&limit=" + PageSize, null);
                if (r.Status != 200) throw new IOException(r.ErrorMessage);
                JsonObject o = r.Object;
                IList devices = o["devices"] as IList ?? new List<object>();
                foreach (object d in devices)
                {
                    JsonObject device = (JsonObject)d;
                    string id = device.Text("id");
                    if (skipped.ContainsKey(id)) continue;
                    Item item;
                    local.TryGetValue(id, out item);
                    CloudState.Entry entry;
                    state.Records.TryGetValue(id, out entry);
                    bool locallyChanged = item != null && (entry == null || entry.Hash != item.Hash);
                    if (device["deleted"] is bool && (bool)device["deleted"])
                    {
                        if (item == null) state.Records.Remove(id);
                        else if (!locallyChanged && RemoveLocal(id)) Counts.Deleted++;
                        continue;
                    }
                    if (locallyChanged) continue;
                    JsonObject data = (JsonObject)device["data"];
                    string path;
                    if (item != null) path = item.Path;
                    else
                    {
                        string fileName = Records.SafeFileName(id);
                        path = Path.Combine(dataPath, fileName);
                        if (File.Exists(path))
                        {
                            // Usually an old copy of the same computer uploaded under its file name: say which records collide.
                            Item occupant = null;
                            foreach (Item other in local.Values) if (string.Equals(other.Path, path, StringComparison.OrdinalIgnoreCase)) occupant = other;
                            string cloudHost = data.Text("hostname") ?? "";
                            string mine = occupant == null ? "" : L.T(" (запись ") + occupant.Id + ", " + (occupant.Record.Text("hostname") ?? "") + ")";
                            bool sameComputer = occupant != null && !string.IsNullOrEmpty(data.Text("serial")) &&
                                string.Equals(data.Text("serial"), occupant.Record.Text("serial"), StringComparison.OrdinalIgnoreCase);
                            Counts.Errors.Add(fileName + L.T(": файл занят") + mine + L.T(", запись ") + id + (cloudHost.Length > 0 ? " (" + cloudHost + ")" : "") + L.T(" из облака не загружена.") +
                                (sameComputer ? L.T(" У них один серийный номер — похоже на дубликат одного компьютера: удалите лишнюю запись в веб-интерфейсе.") : ""));
                            continue;
                        }
                        // The saved file must be recognized as the same record on the next run.
                        if (Records.CloudId(data, fileName) != id)
                        {
                            Counts.Errors.Add(L.T("Запись ") + id + L.T(" из облака не загружена: без computerId её нельзя сохранить в файл с тем же идентификатором."));
                            continue;
                        }
                    }
                    bool isNew = item == null;
                    if (isNew || Json.Hash(data) != item.Hash)
                    {
                        if (!TakeCloud(id, path, data, Int(device["revision"]))) continue;
                        if (isNew) Counts.ReceivedNew++; else Counts.ReceivedUpdated++;
                    }
                    else
                    {
                        CloudState.Entry e = new CloudState.Entry();
                        e.File = item.File; e.Revision = Int(device["revision"]); e.Hash = item.Hash;
                        state.Records[id] = e;
                    }
                }
                since = Convert.ToInt64(o["cursor"]);
                state.Cursor = since;
                state.Save(root);
                more = o["hasMore"] is bool && (bool)o["hasMore"];
            } while (more);
        }
    }

    // New versions of the program from the cloud (Invoke-ProgramUpdate / Install-ProgramRelease).
    public static class ProgramUpdate
    {
        public const string ExeName = "comp-info.exe";

        // The console version (removed after 2026.12.16.1) had its scripts and menu here (console\*.ps1, *.bat, *.cmd).
        // The updater must still know them: it deletes them from old copies and can roll back to those releases.
        public const string ScriptFolder = "console";

        // Files that make up the program, by their path from the root ("console/menu.ps1" or "console\menu.ps1");
        // must match isProgramFile in cloud/src/releases.ts.
        public static bool IsProgramFile(string name)
        {
            name = (name ?? "").Replace('\\', '/');
            if (name.StartsWith(ScriptFolder + "/", StringComparison.OrdinalIgnoreCase))
                return Regex.IsMatch(name.Substring(ScriptFolder.Length + 1), "^[^\\\\/:*?\"<>|\\x00-\\x1f]+\\.(ps1|bat|cmd)$", RegexOptions.IgnoreCase);
            return name == CloudConfig.FileName || string.Equals(name, ExeName, StringComparison.OrdinalIgnoreCase) ||
                Regex.IsMatch(name, "^[^\\\\/:*?\"<>|\\x00-\\x1f]+\\.(ps1|bat|cmd)$", RegexOptions.IgnoreCase);
        }

        // The path of a program file from the root, with "/" as in manifest.json.
        public static string Relative(string root, string path)
        {
            return Path.GetFullPath(path).Substring(Path.GetFullPath(root).TrimEnd('\\').Length + 1).Replace('\\', '/');
        }

        // The program files of a copy: in the root and in the script folder; full paths.
        public static List<string> ProgramFiles(string root)
        {
            List<string> result = new List<string>();
            foreach (string path in Directory.GetFiles(root))
                if (IsProgramFile(Path.GetFileName(path))) result.Add(path);
            string scripts = Path.Combine(root, ScriptFolder);
            if (Directory.Exists(scripts))
                foreach (string path in Directory.GetFiles(scripts))
                    if (IsProgramFile(ScriptFolder + "/" + Path.GetFileName(path))) result.Add(path);
            return result;
        }

        static bool SameName(string a, string b) { return string.Equals(a.Replace('\\', '/'), b.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase); }

        static bool Contains(List<string> names, string name)
        {
            foreach (string n in names) if (SameName(n, name)) return true;
            return false;
        }

        public static Version Parse(string text)
        {
            Version v;
            return Version.TryParse(text ?? "", out v) ? v : null;
        }

        public static bool IsNewer(string candidate, string current)
        {
            Version a = Parse(candidate), b = Parse(current);
            return a != null && b != null && a > b;
        }

        public static string Sha256(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream s = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(s)).Replace("-", "").ToLowerInvariant();
        }

        public class Result
        {
            public int Installed;
            public List<string> Removed = new List<string>();
            public string Backup;
        }

        // Moves a file over target; the running program file is renamed to *.old first (Windows allows that).
        static void Place(string temporary, string target)
        {
            if (string.Equals(Path.GetFullPath(target), Path.GetFullPath(Fmt.ExePath), StringComparison.OrdinalIgnoreCase) && File.Exists(target))
            {
                string old = target + ".old";
                if (File.Exists(old)) File.Delete(old);
                File.Move(target, old);
                File.Move(temporary, target);
                return;
            }
            Files.MoveIntoPlace(temporary, target, 10);
        }

        // Installs a downloaded, already checksum-verified archive. Nothing in root changes unless every file
        // matches manifest.json; on a failure while replacing files the previous version is restored.
        public static Result Install(string root, string zipPath, string expectedVersion, string currentVersion)
        {
            string updateRoot = Path.Combine(root, ".update");
            string extract = Path.Combine(updateRoot, "extract-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(updateRoot);
            try
            {
                ZipFile.ExtractToDirectory(zipPath, extract);
                string manifestPath = Path.Combine(extract, "manifest.json");
                if (!File.Exists(manifestPath)) throw new InvalidDataException(L.T("В архиве нет manifest.json."));
                JsonObject manifest = Files.ReadRecord(manifestPath);
                if (manifest.Text("version") != expectedVersion) throw new InvalidDataException(L.T("Архив содержит версию ") + manifest.Text("version") + L.T(", ожидалась ") + expectedVersion + ".");
                IList files = manifest["files"] as IList;
                if (files == null || files.Count == 0) throw new InvalidDataException(L.T("В manifest.json нет файлов."));
                List<string> names = new List<string>();
                foreach (object f in files)
                {
                    JsonObject file = (JsonObject)f;
                    string name = file.Text("path") ?? "";
                    string source = Path.Combine(extract, name);
                    if (!IsProgramFile(name)) throw new InvalidDataException(L.T("Недопустимый файл в архиве: ") + name);
                    if (!File.Exists(source)) throw new InvalidDataException(L.T("В архиве нет файла ") + name + ".");
                    if (new FileInfo(source).Length != Convert.ToInt64(file["size"]) || Sha256(source) != (file.Text("sha256") ?? "").ToLowerInvariant())
                        throw new InvalidDataException(L.T("Файл ") + name + L.T(" в архиве не совпадает с manifest.json."));
                    names.Add(name);
                }
                foreach (string entry in Directory.GetFiles(extract, "*", SearchOption.AllDirectories))
                {
                    string relative = entry.Substring(extract.Length + 1);
                    if (relative != "manifest.json" && !Contains(names, relative)) throw new InvalidDataException(L.T("Лишний файл в архиве: ") + relative);
                }

                // The backup keeps the paths from the root (console\…), so it can be put back as it was.
                string backup = Path.Combine(updateRoot, "backup-" + currentVersion + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                Directory.CreateDirectory(backup);
                foreach (string existing in ProgramFiles(root))
                {
                    string copy = Path.Combine(backup, Relative(root, existing));
                    Directory.CreateDirectory(Path.GetDirectoryName(copy));
                    File.Copy(existing, copy);
                }

                Result result = new Result();
                result.Backup = backup;
                try
                {
                    foreach (object f in files)
                    {
                        JsonObject file = (JsonObject)f;
                        string name = file.Text("path");
                        string target = Path.Combine(root, name);
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        string temporary = Path.Combine(root, Guid.NewGuid().ToString("N") + ".tmp");
                        File.Copy(Path.Combine(extract, name), temporary);
                        Place(temporary, target);
                        if (Sha256(target) != file.Text("sha256").ToLowerInvariant()) throw new IOException(L.T("Файл ") + name + L.T(" записан с ошибкой."));
                    }
                    // The window program itself is never removed, even by a release without it. A script that moved
                    // between the root and the script folder is removed from its old place. cloud-config.json stays too:
                    // releases no longer have it, so it is the address someone set for this copy.
                    foreach (string old in ProgramFiles(root))
                    {
                        string name = Relative(root, old);
                        if (Contains(names, name) || SameName(name, ExeName) || SameName(name, CloudConfig.FileName)) continue;
                        File.Delete(old);
                        result.Removed.Add(name);
                    }
                }
                catch (Exception e)
                {
                    try { RestoreBackup(root, backup, names); }
                    catch (Exception restoreError)
                    {
                        throw new IOException(L.T("Обновление не удалось (") + e.Message + L.T("), и прежнюю версию восстановить не получилось: ") + restoreError.Message + L.T(". Файлы прежней версии лежат в ") + backup);
                    }
                    throw new IOException(L.T("Обновление не удалось, прежняя версия восстановлена: ") + e.Message);
                }
                result.Installed = files.Count;
                RemoveOldFiles(updateRoot, 2);
                return result;
            }
            finally
            {
                try { if (Directory.Exists(extract)) Directory.Delete(extract, true); } catch (Exception) { }
            }
        }

        // Puts the backed-up program files back and removes files the failed update added.
        static void RestoreBackup(string root, string backup, List<string> newNames)
        {
            List<string> backupNames = new List<string>();
            foreach (string f in Directory.GetFiles(backup, "*", SearchOption.AllDirectories)) backupNames.Add(Relative(backup, f));
            foreach (string name in newNames)
            {
                string path = Path.Combine(root, name);
                if (!Contains(backupNames, name) && File.Exists(path)) File.Delete(path);
            }
            foreach (string name in backupNames)
            {
                string file = Path.Combine(backup, name);
                string target = Path.Combine(root, name);
                // A file the update never managed to replace is already the old one.
                if (File.Exists(target) && Sha256(target) == Sha256(file)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                string temporary = Path.Combine(root, Guid.NewGuid().ToString("N") + ".tmp");
                File.Copy(file, temporary);
                Place(temporary, target);
            }
        }

        // Keeps the most recent backups and downloaded archives in .update.
        static void RemoveOldFiles(string updateRoot, int keep)
        {
            List<DirectoryInfo> backups = new List<DirectoryInfo>(new DirectoryInfo(updateRoot).GetDirectories("backup-*"));
            backups.Sort(delegate (DirectoryInfo a, DirectoryInfo b) { return b.LastWriteTime.CompareTo(a.LastWriteTime); });
            for (int i = keep; i < backups.Count; i++) { try { backups[i].Delete(true); } catch (Exception) { } }
            List<FileInfo> zips = new List<FileInfo>(new DirectoryInfo(updateRoot).GetFiles("*.zip"));
            zips.Sort(delegate (FileInfo a, FileInfo b) { return b.LastWriteTime.CompareTo(a.LastWriteTime); });
            for (int i = keep; i < zips.Count; i++) { try { zips[i].Delete(); } catch (Exception) { } }
        }

        // The previous program file left by an update, removed on the next start.
        public static void RemoveLeftovers()
        {
            try
            {
                string old = Fmt.ExePath + ".old";
                if (File.Exists(old)) File.Delete(old);
            }
            catch (Exception) { }
        }
    }
}
