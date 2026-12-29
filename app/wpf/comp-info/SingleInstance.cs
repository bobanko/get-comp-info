using System;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Interop;

namespace CompInfo.Wpf
{
    // One toolbox per Windows session, from whatever folder it is started. A second start shows the window that is
    // already open and ends. The program itself starts again in two places (administrator rights, a new version):
    // they call Release first, so the new process finds the place free.
    static class SingleInstance
    {
        const int WM_DESTROY = 0x2, SW_RESTORE = 9, MSGFLT_ALLOW = 1;

        static Mutex held;
        static IntPtr window;

        // COMPINFO_ROOT (tests, development) is a program of its own: it does not meet the one in use.
        static readonly string Name = "CHAGEAR.comp-info" + Suffix();
        static readonly uint ShowMessage = RegisterWindowMessage(Name + ".show");

        static string Suffix()
        {
            string forced = Environment.GetEnvironmentVariable("COMPINFO_ROOT");
            return string.IsNullOrEmpty(forced) ? "" : "." + forced.ToLowerInvariant().Replace('\\', '/').TrimEnd('/');
        }

        // The existence of the mutex is the sign, not its ownership: Windows removes it even when the program is killed.
        public static bool Take()
        {
            if (held != null) return true;
            try
            {
                // the copy with administrator rights may run with another account
                var security = new MutexSecurity();
                security.AddAccessRule(new MutexAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null), MutexRights.FullControl, AccessControlType.Allow));
                bool created;
                var mutex = new Mutex(false, @"Local\" + Name, out created, security);
                if (created) held = mutex;
                else mutex.Dispose();
                return created;
            }
            // held by the copy with administrator rights: this one may not open it
            catch (UnauthorizedAccessException) { return false; }
        }

        public static void Release()
        {
            if (held == null) return;
            if (window != IntPtr.Zero) RemoveProp(window, Name);
            held.Dispose();
            held = null;
        }

        // Another process was not started after all.
        public static void TakeAgain()
        {
            if (Take() && window != IntPtr.Zero) SetProp(window, Name, new IntPtr(1));
        }

        // True: this process is the only one and goes on. False: the open window is shown, or the user is told why not.
        // page: the 1-based number of the section asked for with --page, 0 for none.
        public static bool Start(int page)
        {
            // The other copy may be starting or closing: its window appears or the place gets free.
            for (int i = 0; i < 150; i++)
            {
                if (Take()) return true;
                IntPtr other = FindOther();
                if (other != IntPtr.Zero)
                {
                    string path = PathOf(other);
                    bool same = path == null || string.Equals(path, System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName, StringComparison.OrdinalIgnoreCase);
                    // another folder (a flash drive) has another database: do not pass its window off as this one
                    if (!same)
                        Dialog.Show(null, L.T("Уже открыта другая копия программы:\r\n") + path + L.T("\r\n\r\nУ каждой копии своя база. Чтобы открыть эту копию, сначала закройте ту."),
                            Severity.Info, L.T("Программа уже запущена"));
                    uint id;
                    GetWindowThreadProcessId(other, out id);
                    AllowSetForegroundWindow(id);
                    PostMessage(other, ShowMessage, new IntPtr(same ? page : 0), IntPtr.Zero);
                    return false;
                }
                Thread.Sleep(100);
            }
            Dialog.Show(null, L.T("Программа уже запущена, но её окно не найдено. Завершите comp-info.exe в диспетчере задач и запустите программу ещё раз."),
                Severity.Warning, L.T("Программа уже запущена"));
            return false;
        }

        // The main window can be found by a second start. open: shows the section with the given number.
        public static void Attach(HwndSource source, Action<int> open)
        {
            if (held == null) return;   // --screenshot
            window = source.Handle;
            SetProp(window, Name, new IntPtr(1));
            // a program without administrator rights may send this message to the one that has them
            ChangeWindowMessageFilterEx(window, ShowMessage, MSGFLT_ALLOW, IntPtr.Zero);
            source.AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
            {
                if (msg == WM_DESTROY)
                {
                    RemoveProp(hwnd, Name);
                    if (window == hwnd) window = IntPtr.Zero;
                }
                else if ((uint)msg == ShowMessage)
                {
                    handled = true;
                    if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);
                    // an open dialog goes first: the window under it does not take input
                    SetForegroundWindow(GetLastActivePopup(hwnd));
                    int page = wParam.ToInt32();
                    if (page > 0 && !ComponentDispatcher.IsThreadModal) open(page);
                }
                return IntPtr.Zero;
            });
        }

        static IntPtr FindOther()
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows((hwnd, data) =>
            {
                if (GetProp(hwnd, Name) == IntPtr.Zero) return true;
                found = hwnd;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        // The exe of the window's process; null when Windows does not tell.
        static string PathOf(IntPtr hwnd)
        {
            uint id;
            GetWindowThreadProcessId(hwnd, out id);
            IntPtr process = OpenProcess(0x1000, false, id);   // PROCESS_QUERY_LIMITED_INFORMATION
            if (process == IntPtr.Zero) return null;
            try
            {
                var path = new StringBuilder(32768);
                int length = path.Capacity;
                return QueryFullProcessImageName(process, 0, path, ref length) ? path.ToString() : null;
            }
            finally { CloseHandle(process); }
        }

        delegate bool EnumProc(IntPtr hwnd, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SetProp(IntPtr hwnd, string name, IntPtr value);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetProp(IntPtr hwnd, string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr RemoveProp(IntPtr hwnd, string name);
        [DllImport("user32.dll")] static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, uint message, int action, IntPtr status);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint process);
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(uint process);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr GetLastActivePopup(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int command);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, uint process);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int length);
    }
}
