using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace EmuLauncher
{
    // Puts the PC to sleep, restarts it or turns it off. Nothing is forced: a program with unsaved work can still stop Windows.
    static class Power
    {
        // the call only returns once the PC is awake again, so it must not hold up the window
        public static Task Sleep()
        {
            return Task.Run(() =>
            {
                if (!System.Windows.Forms.Application.SetSuspendState(System.Windows.Forms.PowerState.Suspend, false, false)) throw new Win32Exception();
            });
        }

        public static Task Restart() { return Shutdown("/r /t 0"); }
        public static Task Off() { return Shutdown("/s /t 0"); }

        static Task Shutdown(string args)
        {
            return Task.Run(() =>
            {
                var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), args) { UseShellExecute = false, CreateNoWindow = true };
                using (var p = Process.Start(info))
                {
                    p.WaitForExit();
                    if (p.ExitCode != 0) throw new Win32Exception(p.ExitCode);
                }
            });
        }
    }
}
