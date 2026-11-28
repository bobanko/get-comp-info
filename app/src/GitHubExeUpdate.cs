using System;
using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace CompInfo
{
    // Public, single-executable releases in the shared repository. The URL is built locally
    // from a validated tag and the expected asset name, including for renamed portable copies.
    internal sealed class GitHubExeUpdate
    {
        const string Repository = "bobanko/get-comp-info";
        const int MaxExeBytes = 16 * 1024 * 1024;
        readonly string product, tagPrefix;
        readonly Version installed;

        internal sealed class Release
        {
            public string Tag, VersionText, Digest;
            public int Size;
        }

        public GitHubExeUpdate(string product, string tagPrefix, string currentVersion)
        {
            this.product = product;
            this.tagPrefix = tagPrefix;
            installed = new Version(currentVersion);
        }

        HttpClient Client(int timeout)
        {
            // Without a TargetFrameworkAttribute (the csproj turns it off) .NET Framework may keep TLS 1.0, which GitHub refuses.
            System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(timeout), MaxResponseContentBufferSize = MaxExeBytes };
            client.DefaultRequestHeaders.UserAgent.ParseAdd(product);
            return client;
        }

        public async Task<Release> Latest()
        {
            using (var client = Client(5))
            using (var deadline = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(10)))
            {
                Release best = null;
                for (int page = 1; ; page++)
                {
                    string url = "https://api.github.com/repos/" + Repository + "/releases?per_page=50&page=" + page;
                    using (var response = await client.GetAsync(url, deadline.Token).ConfigureAwait(false))
                    {
                        response.EnsureSuccessStatusCode();
                        var rows = Json.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false)) as IList;
                        if (rows == null) throw new InvalidDataException();
                        best = Select(rows, best);
                        if (rows.Count < 50) return best;
                    }
                }
            }
        }

        internal Release Select(IList rows, Release best)
        {
            foreach (object item in rows)
            {
                var row = item as JsonObject;
                if (row == null) continue;
                string tag = row.Text("tag_name") ?? "";
                if (!Equals(row["draft"], false) || !Equals(row["prerelease"], false) ||
                    !tag.StartsWith(tagPrefix, StringComparison.Ordinal)) continue;
                string text = tag.Substring(tagPrefix.Length);
                Version version;
                if (!Regex.IsMatch(text, @"\A[0-9]{4}\.[0-9]{2}\.[0-9]{2}\.[0-9]+\z") ||
                    !Version.TryParse(text, out version) || version <= installed ||
                    (best != null && version <= new Version(best.VersionText))) continue;
                // A release without a verifiable exe (still uploading, made by hand) is skipped rather than failing the
                // whole check: an older complete release is still offered. Install verifies the bytes either way.
                Release candidate = null;
                foreach (object entry in row["assets"] as IList ?? new object[0])
                {
                    var asset = entry as JsonObject;
                    if (asset == null || asset.Text("name") != product + ".exe" || asset.Text("state") != "uploaded") continue;
                    string digest = asset.Text("digest") ?? "";
                    int size;
                    if (Regex.IsMatch(digest, @"\Asha256:[a-fA-F0-9]{64}\z") &&
                        int.TryParse(asset.Text("size"), NumberStyles.None, CultureInfo.InvariantCulture, out size) &&
                        size > 0 && size <= MaxExeBytes)
                        candidate = new Release { Tag = tag, VersionText = text, Digest = digest.Substring(7), Size = size };
                    break;
                }
                if (candidate != null) best = candidate;
            }
            return best;
        }

        public async Task DownloadAndRestart(Release release, string target, string restartArguments)
        {
            byte[] bytes;
            using (var client = Client(45))
                bytes = await client.GetByteArrayAsync("https://github.com/" + Repository + "/releases/download/" +
                    release.Tag + "/" + product + ".exe").ConfigureAwait(false);
            Install(release, bytes, target, path =>
            {
                using (Process child = Process.Start(new ProcessStartInfo(path, restartArguments) { UseShellExecute = false,
                    WorkingDirectory = Path.GetDirectoryName(path) }))
                    if (child == null) throw new IOException();
            });
        }

        string Backup(string target) { return target + "." + product + ".old"; }

        bool IsProduct(string path, Version version)
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            Version actual;
            return info.ProductName == product && Version.TryParse(info.ProductVersion, out actual) && actual == version;
        }

        public void CleanPrevious(string target)
        {
            try
            {
                string backup = Backup(target);
                if (!File.Exists(backup) || !IsProduct(target, installed)) return;
                var info = FileVersionInfo.GetVersionInfo(backup);
                Version previous;
                if (info.ProductName == product && Version.TryParse(info.ProductVersion, out previous) && previous < installed)
                    File.Delete(backup);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        internal void Install(Release release, byte[] bytes, string target, Action<string> restart)
        {
            using (var hash = SHA256.Create())
                if (bytes.Length != release.Size || !string.Equals(BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", ""),
                    release.Digest, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(L.T("Не удалось подтвердить файл обновления."));

            string staged = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            string backup = Backup(target);
            try
            {
                using (var file = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    file.Write(bytes, 0, bytes.Length);
                var next = new Version(release.VersionText);
                if (next <= installed || !IsProduct(staged, next) || !IsProduct(target, installed))
                    throw new InvalidDataException(L.T("Не удалось подтвердить файл обновления."));
                CleanPrevious(target);
                File.Move(target, backup);
                bool replaced = false;
                try
                {
                    File.Move(staged, target);
                    replaced = true;
                    restart(target);
                }
                catch
                {
                    if (replaced) File.Move(target, staged);
                    File.Move(backup, target);
                    throw;
                }
            }
            finally { if (File.Exists(staged)) File.Delete(staged); }
        }
    }
}
