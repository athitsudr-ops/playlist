using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace EmuLauncher
{
    // Full console mode: Windows Explorer (taskbar, desktop, Start) is closed while Playlist is open and comes back when it closes.
    // The registry is never touched, so Windows always starts with Explorer. A second, windowless Playlist watches the first one
    // and brings Explorer back even when the first one crashed or was ended; without it Explorer is never closed.
    static class Shell
    {
        const string WatchStart = "/watch", Watching = "/watching";
        static string Tag(int id) { return "Playlist.Watch." + id; }

        // the taskbar stands for the whole of it
        public static bool Present { get { return Tray() != IntPtr.Zero; } }

        static IntPtr Tray()
        {
            var tray = FindWindow("Shell_TrayWnd", null);
            if (tray == IntPtr.Zero) return tray;
            var path = Win32.PathOf(Win32.ProgramOf(tray));
            return path == null || Path.GetFileName(path).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) ? tray : IntPtr.Zero;
        }

        // A folder, or Explorer still copying or deleting something: closing it would cut that short
        public static bool Busy
        {
            get
            {
                bool any = false;
                Win32.EachWindow(h =>
                {
                    if (any || !Win32.IsWindowVisible(h)) return;
                    var kind = Win32.ClassOf(h);
                    any = kind == "CabinetWClass" || kind == "ExploreWClass" || kind == "OperationStatusWindow";
                });
                return any;
            }
        }

        // Explorer started by an administrator would hand those rights to everything opened from the desktop
        public static bool Elevated
        {
            get { using (var me = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator); }
        }

        // Asks Explorer to leave in its own way. False when it is still there or came straight back. Blocking.
        public static bool Close()
        {
            var tray = Tray();
            if (tray == IntPtr.Zero) return true;
            if (!Watch()) return false;
            // Its process may stay for a while without the taskbar and the desktop, as long as another program uses it; that is no
            // reason to wait. One that does not answer is left alone: it would read the message much later, when nobody expects it.
            for (int n = 0; n < 2 && Present; n++)
            {
                IntPtr none;
                if (SendMessageTimeout(tray, 0, IntPtr.Zero, IntPtr.Zero, 2, 3000, out none) == IntPtr.Zero) return !Present;
                PostMessage(tray, 0x5B4, IntPtr.Zero, IntPtr.Zero); // what "Exit Explorer" does
                Left(8000);
            }
            for (int n = 0; n < 20; n++) { if (Present) return false; Thread.Sleep(100); } // Windows may start it again
            return true;
        }

        // Starts Explorer unless it is there, and waits for the taskbar. Blocking.
        public static bool Open()
        {
            using (var one = new Mutex(false, "Playlist.Shell")) // two at once would open a folder window instead
            {
                bool mine;
                try { mine = one.WaitOne(20000); }
                catch (AbandonedMutexException) { mine = true; }
                try
                {
                    if (Present) return true;
                    var exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                    Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) }).Dispose();
                    for (int n = 0; n < 150; n++) { if (Present) return true; Thread.Sleep(100); }
                    return false;
                }
                finally { if (mine) one.ReleaseMutex(); }
            }
        }

        static bool Left(int ms)
        {
            for (int n = 0; n < ms / 100 && Present; n++) Thread.Sleep(100);
            return !Present;
        }

        // ---------- the one that watches ----------

        static bool Watched(int id)
        {
            Mutex there;
            if (!Mutex.TryOpenExisting(Tag(id), out there)) return false;
            there.Dispose();
            return true;
        }

        // Makes sure that this program is watched. False when that could not be done.
        static bool Watch()
        {
            int me = Process.GetCurrentProcess().Id;
            if (Watched(me)) return true;
            Run(WatchStart, me);
            for (int n = 0; n < 80; n++) { if (Watched(me)) return true; Thread.Sleep(100); }
            return false;
        }

        static void Run(string what, int id)
        {
            Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, what + " " + id) { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() }).Dispose();
        }

        // True when this process was only started to watch. It is started in two steps, so that ending Playlist with everything it started leaves it alone.
        public static bool Watcher(string[] args)
        {
            int id;
            if (args.Length != 2 || !int.TryParse(args[1], out id)) return false;
            if (args[0] == WatchStart) { Run(Watching, id); return true; }
            if (args[0] != Watching) return false;
            bool first;
            using (new Mutex(true, Tag(id), out first))
            {
                if (!first) return true;
                try { using (var p = Process.GetProcessById(id)) p.WaitForExit(); }
                catch (ArgumentException) { } // already gone
                for (int n = 0; n < 5 && !Open(); n++) Thread.Sleep(1000);
            }
            return true;
        }

        // On the way out: the watcher does it, and only if that is missing this program does it itself
        public static void Leave(bool closed)
        {
            if (closed && !Watched(Process.GetCurrentProcess().Id)) Open();
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string kind, string title);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int message, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, int message, IntPtr w, IntPtr l, int how, int ms, out IntPtr result);
    }

    public partial class App
    {
        const int BootWait = 30000; // ms: Explorer itself opens what starts with Windows, and has to be done with that

        readonly DispatcherTimer consoleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        bool consoleBusy, consoleFailed, consoleTold;
        static bool shellClosed; // by this program
        int consoleFrom; // not before this moment
        bool bootFront; // Windows has just started: what else opens now stays behind this window until Explorer is closed
        int bootEnd;

        void SetUpConsole(bool boot)
        {
            consoleFrom = Environment.TickCount + (boot ? BootWait : 3000);
            bootFront = boot && data.FullConsole;
            bootEnd = Environment.TickCount + BootWait + 30000;
            var on = Get<CheckBox>("FullConsole");
            on.IsChecked = data.FullConsole;
            OnToggle(on, () =>
            {
                data.FullConsole = on.IsChecked == true;
                consoleFailed = consoleTold = false;
                consoleFrom = Environment.TickCount;
                Save();
                bool early = data.FullConsole;
                Task.Run(() => { try { Startup.Keep(early); } catch (Exception) { } });
                if (!data.FullConsole) WithDesktop(() => { });
            });
            consoleTimer.Tick += (s, e) => { KeepBootFront(); if (data.FullConsole) EnterConsole(); };
            consoleTimer.Start();
            win.Closed += (s, e) => consoleTimer.Stop();
        }

        void KeepBootFront()
        {
            if (!bootFront) return;
            if (running != null || !data.FullConsole || win.WindowState == WindowState.Minimized || Environment.TickCount - bootEnd > 0) { EndBootFront(); return; }
            // a window can count as active here without having the keyboard
            if (Win32.ProgramOf(Win32.GetForegroundWindow()) != Process.GetCurrentProcess().Id) Win32.ToFront(new WindowInteropHelper(win).Handle);
        }

        void EndBootFront()
        {
            if (!bootFront) return;
            bootFront = false;
            win.Topmost = false;
        }

        // Closes Explorer once this window is in front: at the start, and after every way back from the desktop
        async void EnterConsole()
        {
            if (consoleBusy || consoleFailed || !win.IsActive || Environment.TickCount - consoleFrom < 0 || !Shell.Present) return;
            if (Shell.Elevated)
            {
                consoleFailed = true;
                SetStatus(L.T("Full console mode does not work while Playlist runs as administrator. Open it normally."));
                return;
            }
            if (Shell.Busy)
            {
                if (!consoleTold) SetStatus(L.T("A folder window is open, so Windows Explorer stays open for now. It closes once that window is closed."));
                consoleTold = true;
                return;
            }
            consoleBusy = true;
            bool done = false;
            shellClosed = true; // before it happens, so that it comes back in any case
            try { done = await Task.Run(() => Shell.Close()); }
            catch (Exception) { }
            consoleBusy = consoleTold = false;
            if (!done)
            {
                consoleFailed = true;
                SetStatus(L.T("Windows Explorer could not be closed, so it stays open. Switch full console mode off and on to try again."));
                try { await Task.Run(() => Shell.Open()); } // it may have got half way
                catch (Exception) { }
                return;
            }
            if (!data.FullConsole || win.WindowState == WindowState.Minimized) { WithDesktop(() => { }); return; } // changed in the meantime
            EndBootFront();
            if (running == null) Win32.ToFront(new WindowInteropHelper(win).Handle);
        }

        // For what needs the desktop: brings Explorer back first where it is closed
        async void WithDesktop(Action act)
        {
            EndBootFront();
            while (consoleBusy) await Task.Delay(100);
            consoleFrom = Environment.TickCount + 20000; // the window that opens now takes a moment to come
            if (!Shell.Present && (data.FullConsole || shellClosed))
            {
                consoleBusy = true;
                SetStatus(L.T("Bringing back Windows Explorer..."));
                try { await Task.Run(() => Shell.Open()); }
                catch (Exception ex) { SetStatus(L.F("Windows could not do that: {0}", ex.Message)); }
                consoleBusy = false;
                if (Shell.Present) { shellClosed = false; SetStatus(null); }
                await Task.Delay(700); // the desktop is drawn a little after the taskbar
            }
            consoleFrom = Environment.TickCount + 6000;
            act();
        }

        // folder: the arguments for Explorer
        void ShowInExplorer(string what)
        {
            WithDesktop(() =>
            {
                try { using (Process.Start("explorer.exe", what)) { } }
                catch (Exception ex) { SetStatus(L.F("Windows could not do that: {0}", ex.Message)); }
            });
        }
    }
}
