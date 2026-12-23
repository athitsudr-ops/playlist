using System;
using System.IO;
using System.Reflection;
using System.Security;
using System.Security.Principal;
using Microsoft.Win32;

namespace EmuLauncher
{
    // Opens the app together with Windows, for this user only. Normally that is an entry in the registry, which Explorer goes through
    // one by one some time after signing in. For full console mode it is a task instead, which Windows starts right at signing in,
    // without waiting for Explorer. What Windows has is itself the setting, so the switch always shows what will really happen.
    // setup\Setup.cs removes both again.
    static class Startup
    {
        public const string Argument = "/boot";
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "Playlist";
        const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

        static string Exe { get { return Assembly.GetExecutingAssembly().Location; } }
        static string Command { get { return "\"" + Exe + "\" " + Argument; } }

        // an entry of a copy in another folder does not count
        static bool Entry
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(Key))
                    return k != null && Command.Equals(k.GetValue(Name) as string, StringComparison.OrdinalIgnoreCase);
            }
        }

        // switched off in the Task Manager
        static bool Blocked
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(Approved))
                {
                    var b = k == null ? null : k.GetValue(Name) as byte[];
                    return b != null && b.Length > 0 && (b[0] & 1) != 0;
                }
            }
        }

        public static bool On { get { return Entry || Task() != null; } }

        public static void Set(bool on, bool early)
        {
            if (on && early)
            {
                try { AddTask(); }
                catch (Exception) { early = false; } // not allowed on this PC: then the usual way
            }
            if (on && !early) using (var k = Registry.CurrentUser.CreateSubKey(Key)) k.SetValue(Name, Command);
            if (!(on && !early) && Entry) using (var k = Registry.CurrentUser.OpenSubKey(Key, true)) k.DeleteValue(Name, false);
            if (!(on && early)) RemoveTask();
        }

        // full console mode was switched, or an older version made the entry
        public static void Keep(bool early)
        {
            if (early ? Entry && !Blocked : Task() != null) Set(true, early);
        }

        // ---------- the task ----------

        // each user and each copy has its own
        static string TaskName
        {
            get
            {
                uint n = 2166136261;
                foreach (var c in (WindowsIdentity.GetCurrent().User.Value + "|" + Exe).ToLowerInvariant()) n = unchecked((n ^ c) * 16777619);
                return Name + " " + n.ToString("x8");
            }
        }

        static object Call(object o, string name, params object[] a) { return o.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, o, a); }

        static object Tasks()
        {
            var service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            Call(service, "Connect");
            return Call(service, "GetFolder", "\\");
        }

        static object Task()
        {
            try
            {
                var t = Call(Tasks(), "GetTask", TaskName);
                return (bool)t.GetType().InvokeMember("Enabled", BindingFlags.GetProperty, null, t, null) ? t : null;
            }
            catch (TargetInvocationException) { return null; } // there is none
            catch (IOException) { return null; }
        }

        static void RemoveTask()
        {
            if (Task() != null) Call(Tasks(), "DeleteTask", TaskName, 0);
        }

        // Tasks normally run with little priority, end after three days and stop on battery; none of that suits a program one plays with.
        static void AddTask()
        {
            var me = WindowsIdentity.GetCurrent().User.Value;
            var xml = "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">"
                + "<RegistrationInfo><Description>Opens Playlist right after signing in (full console mode)</Description></RegistrationInfo>"
                + "<Triggers><LogonTrigger><UserId>" + me + "</UserId></LogonTrigger></Triggers>"
                + "<Principals><Principal id=\"Author\"><UserId>" + me + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>"
                + "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>"
                + "<ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>4</Priority></Settings>"
                + "<Actions Context=\"Author\"><Exec><Command>" + SecurityElement.Escape(Exe) + "</Command><Arguments>" + Argument + "</Arguments><WorkingDirectory>" + SecurityElement.Escape(Path.GetDirectoryName(Exe)) + "</WorkingDirectory></Exec></Actions></Task>";
            Call(Tasks(), "RegisterTask", TaskName, xml, 6, null, null, 3, null); // made or replaced, runs as the signed-in user
        }
    }
}