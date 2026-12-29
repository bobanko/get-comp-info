using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace CompInfo
{
    // cloud-key.txt: the personal key, encrypted for the flash drive or the computer the program is on. A copy of the folder
    // on another drive or computer cannot use the key of its owner. This stops copying, not a deliberate attack: the serial
    // number is no secret, and whoever holds the flash drive itself can use the key (CLOUD_SYNC.md).
    public static class KeyFile
    {
        public const string Name = "cloud-key.txt";
        // One line: "comp-info-key-1 <kind> <base64 of salt, IV, encrypted key and HMAC>". A line without this mark is the
        // key itself, as older versions saved it. Nobody can tell the owner's file from a copied one, so such a key is not
        // used and not bound: the program asks for a new key and revokes the old one (CloudConnect).
        const string Mark = "comp-info-key-1";
        const int SaltSize = 16, IvSize = 16, MacSize = 32, Iterations = 20000;

        // What the key is bound to. Kind: usb (serial number of the flash drive), volume (serial of the file system, for a
        // drive without its own), computer.
        public class Place
        {
            public readonly string Kind, Id;
            public Place(string kind, string id) { Kind = kind; Id = id; }
        }

        // Tests put their own.
        public static Func<string, Place> Locate = Find;

        // The unprotected key of an older version, or null.
        public static string OldKey(string root)
        {
            string line = Line(root);
            return line == null || line == Mark || line.StartsWith(Mark + " ", StringComparison.Ordinal) ? null : line;
        }

        static string Line(string root)
        {
            string path = Path.Combine(root, Name);
            if (!File.Exists(path)) return null;
            foreach (string text in File.ReadAllLines(path))
                if (text.Trim().Length > 0) return text.Trim();
            return null;
        }

        // The key, or null: no file, or (error is set) the key is of an older version or the file is not for this place. An unreadable serial number is an
        // exception, so that nobody replaces a good key because of it.
        public static string Read(string root, out string error)
        {
            error = null;
            string line = Line(root);
            if (line == null) return null;
            if (OldKey(root) != null)
            {
                error = L.T("Ключ в cloud-key.txt сохранён прежней версией без защиты от копирования. Создайте на портале новый ключ и введите его: старый будет отозван и перестанет работать во всех копиях.");
                return null;
            }
            string key = Unprotect(line, Locate(root));
            if (key == null) error = L.T("Ключ в cloud-key.txt сохранён на другой флешке или компьютере и здесь не действует. Введите свой ключ.");
            return key;
        }

        public static void Save(string root, string key)
        {
            string path = Path.Combine(root, Name), temporary = path + ".tmp";
            Files.AssertNoLink(path);
            Files.AssertNoLink(temporary);
            string line = Protect(key, Locate(root));
            File.WriteAllText(temporary, line + Environment.NewLine, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }

        public static string Protect(string key, Place place)
        {
            byte[] salt = new byte[SaltSize];
            using (RandomNumberGenerator random = RandomNumberGenerator.Create()) random.GetBytes(salt);
            using (Aes aes = Aes.Create())
            {
                byte[] macKey;
                aes.Key = Keys(place, salt, out macKey);
                byte[] text = Encoding.UTF8.GetBytes(key), encrypted;
                using (ICryptoTransform t = aes.CreateEncryptor()) encrypted = t.TransformFinalBlock(text, 0, text.Length);
                List<byte> all = new List<byte>(salt);
                all.AddRange(aes.IV);
                all.AddRange(encrypted);
                using (HMACSHA256 mac = new HMACSHA256(macKey)) all.AddRange(mac.ComputeHash(all.ToArray()));
                return Mark + " " + place.Kind + " " + Convert.ToBase64String(all.ToArray());
            }
        }

        // null: the line is damaged or was made for another place.
        public static string Unprotect(string line, Place place)
        {
            string[] parts = line.Split(' ');
            if (parts.Length != 3 || parts[0] != Mark || parts[1] != place.Kind) return null;
            byte[] all;
            try { all = Convert.FromBase64String(parts[2]); }
            catch (FormatException) { return null; }
            int signed = all.Length - MacSize, length = signed - SaltSize - IvSize;
            if (length <= 0) return null;
            byte[] salt = new byte[SaltSize], iv = new byte[IvSize], macKey;
            Array.Copy(all, salt, SaltSize);
            Array.Copy(all, SaltSize, iv, 0, IvSize);
            byte[] key = Keys(place, salt, out macKey);
            using (HMACSHA256 mac = new HMACSHA256(macKey))
            {
                byte[] sum = mac.ComputeHash(all, 0, signed);
                int different = 0;
                for (int i = 0; i < MacSize; i++) different |= sum[i] ^ all[signed + i];
                if (different != 0) return null;
            }
            using (Aes aes = Aes.Create())
            using (ICryptoTransform t = aes.CreateDecryptor(key, iv))
                return Encoding.UTF8.GetString(t.TransformFinalBlock(all, SaltSize + IvSize, length));
        }

        static byte[] Keys(Place place, byte[] salt, out byte[] macKey)
        {
            using (Rfc2898DeriveBytes d = new Rfc2898DeriveBytes(place.Kind + "|" + place.Id.Trim().ToUpperInvariant(), salt, Iterations, HashAlgorithmName.SHA256))
            {
                byte[] key = d.GetBytes(32);
                macKey = d.GetBytes(32);
                return key;
            }
        }

        // ---------- the place ----------

        static readonly Dictionary<string, Place> known = new Dictionary<string, Place>(StringComparer.OrdinalIgnoreCase);

        // Some seconds on a cold WMI: call it on a worker thread. The place of a running copy does not change.
        static Place Find(string root)
        {
            string drive = Path.GetPathRoot(Path.GetFullPath(root));
            lock (known)
            {
                Place place;
                if (!known.TryGetValue(drive, out place)) known[drive] = place = FindDrive(drive);
                return place;
            }
        }

        static Place FindDrive(string drive)
        {
            // a network folder has no drive of its own here: the computer that works with it
            if (drive.Length < 2 || drive[1] != ':' || new DriveInfo(drive).DriveType == DriveType.Network) return Computer();
            string letter = char.ToUpperInvariant(drive[0]) + ":";
            foreach (UsbDisk disk in UsbDisk.List())
                if (Array.IndexOf(disk.DriveLetters.ToUpperInvariant().Split(new[] { ", " }, StringSplitOptions.None), letter) >= 0)
                    return Identity.UsableSerial(disk.Serial) ? new Place("usb", disk.Serial) : Volume(drive);
            return new DriveInfo(drive).DriveType == DriveType.Fixed ? Computer() : Volume(drive);
        }

        static Place Volume(string drive)
        {
            uint serial, length, flags;
            if (!GetVolumeInformation(drive, null, 0, out serial, out length, out flags, null, 0)) throw new System.ComponentModel.Win32Exception();
            return new Place("volume", serial.ToString("X8"));
        }

        static Place Computer()
        {
            string uuid = Identity.NormalizeUuid(Wmi.Str(Wmi.First(Wmi.Cimv2, "SELECT UUID FROM Win32_ComputerSystemProduct"), "UUID"));
            return new Place("computer", uuid ?? Identity.WindowsInstallationId());
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetVolumeInformation(string root, StringBuilder name, int nameSize, out uint serial, out uint maximumLength, out uint flags, StringBuilder system, int systemSize);
    }
}
