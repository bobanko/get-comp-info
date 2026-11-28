using System;
using System.IO;
using System.Runtime;

namespace CompInfo.Wpf
{
    static class StartupProfile
    {
        // The CLR records startup methods on the first run and compiles them in the background on later runs.
        public static void Start(string name, IniSettings settings = null)
        {
            try
            {
                string fileName = name + ".startup.profile";
                string directory;
                if (settings != null)
                    directory = Path.GetDirectoryName(settings.Beside(fileName));
                else
                {
                    string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    if (string.IsNullOrEmpty(local)) return;
                    directory = Path.Combine(local, "CHAGEAR");
                }
                Directory.CreateDirectory(directory);
                ProfileOptimization.SetProfileRoot(directory);
                ProfileOptimization.StartProfile(fileName);
            }
            catch (Exception) { } // The optional profile may be unavailable on a read-only drive.
        }
    }
}
