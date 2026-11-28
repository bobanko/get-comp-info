using System;
using System.Diagnostics;
using Microsoft.Win32;

namespace CompInfo.Wpf
{
    // Start when Windows starts — through the HKCU\...\Run key (no administrator rights needed,
    // for the current user only).
    public static class Autostart
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ValueName = "CHAGEAR FlashStashBee";
        // Tells a start at logon from a start by hand: only the latter opens the settings window.
        public const string Argument = "--autostart";

        static string ExePath
        {
            get
            {
                try { return Process.GetCurrentProcess().MainModule.FileName; }
                catch (Exception) { return null; }
            }
        }

        public static bool Enabled
        {
            get
            {
                try
                {
                    using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey))
                        return key != null && key.GetValue(ValueName) != null;
                }
                catch (Exception) { return false; }
            }
        }

        public static void Set(bool on)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (key == null) return;
                    if (on)
                    {
                        string exe = ExePath;
                        if (!string.IsNullOrEmpty(exe)) key.SetValue(ValueName, Command(exe));
                    }
                    else if (key.GetValue(ValueName) != null)
                    {
                        key.DeleteValue(ValueName, false);
                    }
                }
            }
            catch (Exception) { }
        }

        static string Command(string exe) { return "\"" + exe + "\" " + Argument; }

        // Versions before --autostart wrote only the quoted path: add the argument, or every logon would open the settings.
        // Only an entry for this very file is touched — another copy registered for autostart stays as it is.
        public static void Refresh()
        {
            try
            {
                string exe = ExePath;
                if (string.IsNullOrEmpty(exe)) return;
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey, true))
                    if (key != null && string.Equals(key.GetValue(ValueName) as string, "\"" + exe + "\"", StringComparison.OrdinalIgnoreCase))
                        key.SetValue(ValueName, Command(exe));
            }
            catch (Exception) { }
        }
    }
}
