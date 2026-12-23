using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;
using Windows.Devices.WiFi;
using Windows.Foundation;
using Windows.Networking.Connectivity;
using Windows.Security.Credentials;

namespace EmuLauncher
{
    // Switches Wi-Fi and Bluetooth, joins networks and pairs devices, through what is built into Windows 10 and 11.
    // Everything here may take seconds, so it is never called on the window's own thread.
    static class Radios
    {
        // waits without the helpers of System.Runtime.WindowsRuntime, which cannot be compiled against without the Windows SDK
        static T Wait<T>(IAsyncOperation<T> op, int ms)
        {
            int from = Environment.TickCount;
            while (op.Status == AsyncStatus.Started)
            {
                if (Environment.TickCount - from > ms) { op.Cancel(); throw new TimeoutException(L.T("Windows did not answer in time.")); }
                Thread.Sleep(25);
            }
            if (op.Status == AsyncStatus.Error) throw op.ErrorCode;
            if (op.Status == AsyncStatus.Canceled) throw new OperationCanceledException();
            return op.GetResults();
        }

        // ---------- on and off ----------

        public static void Switch(bool bluetooth, bool on)
        {
            if (Wait(Radio.RequestAccessAsync(), 10000) != RadioAccessStatus.Allowed) throw new InvalidOperationException(L.T("Windows does not let Playlist switch this. Allow it under Privacy & security > Radios."));
            var kind = bluetooth ? RadioKind.Bluetooth : RadioKind.WiFi;
            var all = Wait(Radio.GetRadiosAsync(), 10000).Where(r => r.Kind == kind).ToList();
            if (all.Count == 0) throw new InvalidOperationException(L.T("Not found on this PC"));
            foreach (var r in all)
                if (Wait(r.SetStateAsync(on ? RadioState.On : RadioState.Off), 15000) != RadioAccessStatus.Allowed) throw new InvalidOperationException(L.T("Windows did not allow it. A switch or key on the PC may have turned it off."));
        }

        // ---------- Wi-Fi ----------

        public class Network
        {
            public string Name;
            public int Bars; // 0 to 4
            public bool Known, Open, Company, Here; // Known: Windows has its password; Company: signs in with an account; Here: connected
            internal WiFiAvailableNetwork Found;
        }

        // Windows treats the names of the networks around as the location of the PC. Asks for permission the first time.
        public static bool MayLook() { return Wait(WiFiAdapter.RequestAccessAsync(), 60000) == WiFiAccessStatus.Allowed; }

        static WiFiAdapter Adapter()
        {
            var all = Wait(WiFiAdapter.FindAllAdaptersAsync(), 10000);
            if (all.Count == 0) throw new InvalidOperationException(L.T("Not found on this PC"));
            return all[0];
        }

        // null when there is no connection
        public static string Joined()
        {
            foreach (var p in NetworkInformation.GetConnectionProfiles())
                if (p.IsWlanConnectionProfile && p.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None) return p.ProfileName;
            return null;
        }

        // The networks around, strongest first. With look false only those Windows already knows, for which it needs no permission.
        public static List<Network> Networks(bool look)
        {
            var known = Profiles();
            var here = Joined();
            if (!look) return known.Select(n => new Network { Name = n, Bars = -1, Known = true, Here = n == here }).OrderByDescending(n => n.Here).ToList();
            var adapter = Adapter();
            var scan = adapter.ScanAsync();
            int from = Environment.TickCount;
            while (scan.Status == AsyncStatus.Started && Environment.TickCount - from < 12000) Thread.Sleep(50);
            return adapter.NetworkReport.AvailableNetworks.Where(n => !string.IsNullOrEmpty(n.Ssid)).GroupBy(n => n.Ssid).Select(g =>
            {
                var best = g.OrderByDescending(n => n.NetworkRssiInDecibelMilliwatts).First();
                var kind = best.SecuritySettings.NetworkAuthenticationType;
                return new Network
                {
                    Name = g.Key, Bars = best.SignalBars, Found = best, Here = g.Key == here, Known = known.Contains(g.Key),
                    Open = kind == NetworkAuthenticationType.Open80211 && best.SecuritySettings.NetworkEncryptionType == NetworkEncryptionType.None,
                    Company = kind == NetworkAuthenticationType.Wpa || kind == NetworkAuthenticationType.Rsna
                };
            }).OrderByDescending(n => n.Here).ThenByDescending(n => n.Bars).ThenBy(n => n.Name).ToList();
        }

        // password is null for a network that is open or known. Null when it worked, otherwise what went wrong.
        public static string Join(Network n, string password)
        {
            if (n.Known && password == null)
            {
                JoinKnown(n.Name);
                for (int i = 0; i < 40; i++) { Thread.Sleep(500); if (Joined() == n.Name) return null; }
                return L.T("There was no connection. The network may be out of reach, or its password has changed.");
            }
            WiFiConnectionResult r;
            if (password == null) r = Wait(Adapter().ConnectAsync(n.Found, WiFiReconnectionKind.Automatic), 45000);
            else r = Wait(Adapter().ConnectAsync(n.Found, WiFiReconnectionKind.Automatic, new PasswordCredential { Password = password }), 45000);
            switch (r.ConnectionStatus)
            {
                case WiFiConnectionStatus.Success: return null;
                case WiFiConnectionStatus.InvalidCredential: return L.T("The password is not right.");
                case WiFiConnectionStatus.NetworkNotAvailable: return L.T("The network is out of reach.");
                case WiFiConnectionStatus.AccessRevoked: return L.T("Windows did not allow it.");
                default: return L.T("There was no connection. Check the password and try again.");
            }
        }

        public static void Part()
        {
            WithWifi((handle, id) => { Check(WlanDisconnect(handle, ref id, IntPtr.Zero)); return true; });
        }

        static void Check(int code) { if (code != 0) throw new System.ComponentModel.Win32Exception(code); }

        static T WithWifi<T>(Func<IntPtr, Guid, T> act)
        {
            uint version;
            IntPtr handle, list;
            Check(WlanOpenHandle(2, IntPtr.Zero, out version, out handle));
            try
            {
                Check(WlanEnumInterfaces(handle, IntPtr.Zero, out list));
                Guid id;
                try
                {
                    if (Marshal.ReadInt32(list) == 0) throw new InvalidOperationException(L.T("Not found on this PC"));
                    id = (Guid)Marshal.PtrToStructure(new IntPtr(list.ToInt64() + 8), typeof(Guid));
                }
                finally { WlanFreeMemory(list); }
                return act(handle, id);
            }
            finally { WlanCloseHandle(handle, IntPtr.Zero); }
        }

        // the networks Windows has saved, in its own order
        static List<string> Profiles()
        {
            return WithWifi((handle, id) =>
            {
                IntPtr list;
                Check(WlanGetProfileList(handle, ref id, IntPtr.Zero, out list));
                try
                {
                    var names = new List<string>();
                    int count = Marshal.ReadInt32(list);
                    for (int i = 0; i < count; i++) names.Add(Marshal.PtrToStringUni(new IntPtr(list.ToInt64() + 8 + i * 516))); // 256 letters and a number
                    return names;
                }
                finally { WlanFreeMemory(list); }
            });
        }

        static void JoinKnown(string profile)
        {
            WithWifi((handle, id) =>
            {
                var how = new Connect { Mode = 0, Profile = profile, Kind = 3 };
                Check(WlanConnect(handle, ref id, ref how, IntPtr.Zero));
                return true;
            });
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Connect
        {
            public int Mode;
            [MarshalAs(UnmanagedType.LPWStr)] public string Profile;
            public IntPtr Name, Stations;
            public int Kind, Flags;
        }
        [DllImport("wlanapi.dll")] static extern int WlanOpenHandle(uint version, IntPtr reserved, out uint used, out IntPtr handle);
        [DllImport("wlanapi.dll")] static extern int WlanCloseHandle(IntPtr handle, IntPtr reserved);
        [DllImport("wlanapi.dll")] static extern int WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr list);
        [DllImport("wlanapi.dll")] static extern int WlanGetProfileList(IntPtr handle, ref Guid id, IntPtr reserved, out IntPtr list);
        [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)] static extern int WlanConnect(IntPtr handle, ref Guid id, ref Connect how, IntPtr reserved);
        [DllImport("wlanapi.dll")] static extern int WlanDisconnect(IntPtr handle, ref Guid id, IntPtr reserved);
        [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr memory);

        // ---------- Bluetooth ----------

        public class Thing
        {
            public string Id, Name;
            public bool Paired, Connected;
        }

        // the devices this PC is paired with
        public static List<Thing> Paired()
        {
            var on = new HashSet<string>();
            foreach (var d in Wait(DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected)), 15000)) on.Add(d.Id);
            foreach (var d in Wait(DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected)), 15000)) on.Add(d.Id);
            var all = new List<Thing>();
            foreach (var look in new[] { BluetoothDevice.GetDeviceSelectorFromPairingState(true), BluetoothLEDevice.GetDeviceSelectorFromPairingState(true) })
                foreach (var d in Wait(DeviceInformation.FindAllAsync(look), 15000))
                    if (!string.IsNullOrEmpty(d.Name) && !all.Any(t => t.Id == d.Id)) all.Add(new Thing { Id = d.Id, Name = d.Name, Paired = true, Connected = on.Contains(d.Id) });
            return all.OrderByDescending(t => t.Connected).ThenBy(t => t.Name).ToList();
        }

        // Looks for devices that want to be paired until it is stopped. What it finds is told on another thread.
        public class Search : IDisposable
        {
            readonly List<DeviceWatcher> watchers = new List<DeviceWatcher>();
            readonly Dictionary<string, string> found = new Dictionary<string, string>();

            public Search()
            {
                foreach (var look in new[] { BluetoothDevice.GetDeviceSelectorFromPairingState(false), BluetoothLEDevice.GetDeviceSelectorFromPairingState(false) })
                {
                    var w = DeviceInformation.CreateWatcher(look);
                    w.Added += (s, d) => { if (!string.IsNullOrEmpty(d.Name)) lock (found) found[d.Id] = d.Name; };
                    w.Removed += (s, d) => { lock (found) found.Remove(d.Id); };
                    w.Updated += (s, d) => { };
                    w.Start();
                    watchers.Add(w);
                }
            }

            public List<Thing> Found { get { lock (found) return found.Select(f => new Thing { Id = f.Key, Name = f.Value }).OrderBy(t => t.Name).ToList(); } }

            public void Dispose()
            {
                foreach (var w in watchers) if (w.Status == DeviceWatcherStatus.Started || w.Status == DeviceWatcherStatus.EnumerationCompleted) w.Stop();
                watchers.Clear();
            }
        }

        // ask: gets the code to compare or to type on the device, and whether the person has to agree; answers whether to go on.
        // code: asks for the code the device shows, null to stop. Null when it worked, otherwise what went wrong.
        public static string Pair(string id, Func<string, bool, bool> ask, Func<string> code)
        {
            var custom = Wait(DeviceInformation.CreateFromIdAsync(id), 15000).Pairing.Custom;
            custom.PairingRequested += (s, e) =>
            {
                var wait = e.GetDeferral(); // until the person has answered
                try
                {
                    if (e.PairingKind == DevicePairingKinds.ConfirmOnly) e.Accept();
                    else if (e.PairingKind == DevicePairingKinds.ProvidePin)
                    {
                        var pin = code();
                        if (!string.IsNullOrEmpty(pin)) e.Accept(pin);
                    }
                    else if (ask(e.Pin, e.PairingKind == DevicePairingKinds.ConfirmPinMatch)) e.Accept();
                }
                finally { wait.Complete(); }
            };
            var r = Wait(custom.PairAsync(DevicePairingKinds.ConfirmOnly | DevicePairingKinds.ConfirmPinMatch | DevicePairingKinds.DisplayPin | DevicePairingKinds.ProvidePin), 90000);
            if (r.Status == DevicePairingResultStatus.Paired || r.Status == DevicePairingResultStatus.AlreadyPaired) return null;
            return r.Status == DevicePairingResultStatus.AuthenticationFailure ? L.T("The code did not match.")
                : r.Status == DevicePairingResultStatus.RejectedByHandler || r.Status == DevicePairingResultStatus.PairingCanceled ? L.T("Pairing was cancelled.")
                : L.T("The device did not answer. Put it in pairing mode and try again.");
        }

        public static void Forget(string id)
        {
            var r = Wait(Wait(DeviceInformation.CreateFromIdAsync(id), 15000).Pairing.UnpairAsync(), 30000);
            if (r.Status != DeviceUnpairingResultStatus.Unpaired && r.Status != DeviceUnpairingResultStatus.AlreadyUnpaired) throw new InvalidOperationException(L.T("The device could not be removed."));
        }
    }
}
