using System;
using System.Collections.Generic;
using System.IO;

namespace CompInfo.Wpf
{
    // A flash drive inserted right now: its letter, volume label and USB serial (may be empty).
    public class FlashDrive
    {
        public string Letter, Label, Serial;
        public UsbDisk Disk;   // null if it is not known

        // The drive of a blacklist entry; entries made by older versions have a long serial cut.
        public bool Is(string serial) { return Disk != null && Disk.HasSerial(serial); }

        public string Display
        {
            get { return string.IsNullOrWhiteSpace(Label) ? Letter + ":" : Label + " (" + Letter + ":)"; }
        }
    }

    // The flash drives inserted right now — for the blacklist in the settings window.
    public static class FlashDrives
    {
        // Letter -> USB disk (core, BusType=7). Its serial may be empty.
        public static Dictionary<string, UsbDisk> UsbDisks()
        {
            var map = new Dictionary<string, UsbDisk>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (UsbDisk disk in UsbDisk.List())
                    foreach (string tok in (disk.DriveLetters ?? "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string t = tok.Trim();
                        if (t.Length >= 1 && char.IsLetter(t[0])) map[t.Substring(0, 1)] = disk;
                    }
            }
            catch (Exception) { }
            return map;
        }

        // Ordinary flash drives (removable volumes) that are ready now.
        public static List<FlashDrive> Present()
        {
            var list = new List<FlashDrive>();
            Dictionary<string, UsbDisk> usb = UsbDisks();
            foreach (DriveInfo d in DriveInfo.GetDrives())
            {
                bool ready;
                try { ready = d.IsReady; } catch (Exception) { ready = false; }
                if (!ready || d.DriveType != DriveType.Removable) continue;
                string letter = d.Name.Substring(0, 1);
                string label = "";
                try { label = d.VolumeLabel ?? ""; } catch (Exception) { }
                UsbDisk disk;
                usb.TryGetValue(letter, out disk);
                list.Add(new FlashDrive { Letter = letter, Label = label, Disk = disk, Serial = disk != null ? disk.Serial ?? "" : "" });
            }
            return list;
        }

        // The backup of a drive made under an older name (a long serial as Windows cut it) gets the new one: its folder and its ZIP.
        // Returns the name to go on with: the old one if it could not be renamed (open in another program), so that there is
        // no second backup; the next insertion tries again.
        public static string Renamed(string baseDir, string oldName, string newName)
        {
            if (string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase)) return newName;
            string from = Path.Combine(baseDir, oldName), to = Path.Combine(baseDir, newName);
            if (Directory.Exists(to) || File.Exists(to + ".zip")) return newName;
            bool folder = false;
            try
            {
                if (Directory.Exists(from)) { Directory.Move(from, to); folder = true; }
                if (File.Exists(from + ".zip")) File.Move(from + ".zip", to + ".zip");
                return newName;
            }
            catch (Exception)
            {
                try { if (folder) Directory.Move(to, from); }
                catch (Exception) { return newName; }   // the folder has the new name already
                return oldName;
            }
        }
    }
}
