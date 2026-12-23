using System;
using System.Runtime.InteropServices;

namespace EmuLauncher
{
    // What the PC says about itself: master volume, Wi-Fi, Bluetooth and battery. Each part is null or None when the PC does not have it.
    // The network names are left out on purpose: Windows treats them as the location of the PC and would ask for permission.
    static class SystemStatus
    {
        public enum Radio { None, Off, On, Connected }

        public class Sound { public int Volume; public bool Muted; } // 0 to 100
        public class Battery { public int Percent; public bool Charging; }

        // ---------- volume ----------

        public static Sound ReadSound()
        {
            return WithSound(v =>
            {
                float level;
                bool mute;
                Marshal.ThrowExceptionForHR(v.GetMasterVolumeLevelScalar(out level));
                Marshal.ThrowExceptionForHR(v.GetMute(out mute));
                return new Sound { Volume = (int)Math.Round(level * 100), Muted = mute };
            });
        }

        // null when there is nothing to play sound on
        public static Sound SetSound(int volume, bool muted)
        {
            return WithSound(v =>
            {
                var none = Guid.Empty;
                volume = Math.Max(0, Math.Min(100, volume));
                Marshal.ThrowExceptionForHR(v.SetMasterVolumeLevelScalar(volume / 100f, ref none));
                Marshal.ThrowExceptionForHR(v.SetMute(muted, ref none));
                return new Sound { Volume = volume, Muted = muted };
            });
        }

        // the default device is looked up every time, because headphones come and go
        static Sound WithSound(Func<IAudioEndpointVolume, Sound> act)
        {
            object list = null, volume = null;
            IMMDevice device = null;
            try
            {
                list = new DeviceEnumerator();
                if (((IMMDeviceEnumerator)list).GetDefaultAudioEndpoint(0, 1, out device) != 0) return null;
                var id = typeof(IAudioEndpointVolume).GUID;
                if (device.Activate(ref id, 23, IntPtr.Zero, out volume) != 0) return null;
                return act((IAudioEndpointVolume)volume);
            }
            catch (COMException) { return null; } // the device was unplugged in between
            finally
            {
                foreach (var o in new[] { volume, device, list }) if (o != null) Marshal.ReleaseComObject(o);
            }
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class DeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, int states, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid id, int context, IntPtr options, [MarshalAs(UnmanagedType.IUnknown)] out object made);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr client);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr client);
            [PreserveSig] int GetChannelCount(out uint count);
            [PreserveSig] int SetMasterVolumeLevel(float db, ref Guid context);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
            [PreserveSig] int GetMasterVolumeLevel(out float db);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            [PreserveSig] int SetChannelVolumeLevel(uint channel, float db, ref Guid context);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
            [PreserveSig] int GetChannelVolumeLevel(uint channel, out float db);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }

        // ---------- battery of the PC ----------

        public static Battery ReadBattery()
        {
            PowerNow p;
            if (!GetSystemPowerStatus(out p) || (p.Flag & 128) != 0 || p.Percent > 100) return null; // 128: no battery, 255: not known
            return new Battery { Percent = p.Percent, Charging = p.Plugged == 1 };
        }

        [StructLayout(LayoutKind.Sequential)]
        struct PowerNow { public byte Plugged, Flag, Percent, Saver; public int Left, Full; }
        [DllImport("kernel32.dll")]
        static extern bool GetSystemPowerStatus(out PowerNow status);

        // ---------- Wi-Fi ----------

        public static Radio ReadWifi()
        {
            uint version;
            IntPtr handle, list;
            try { if (WlanOpenHandle(2, IntPtr.Zero, out version, out handle) != 0) return Radio.None; }
            catch (DllNotFoundException) { return Radio.None; }
            try
            {
                if (WlanEnumInterfaces(handle, IntPtr.Zero, out list) != 0) return Radio.None;
                var best = Radio.None;
                try
                {
                    int count = Marshal.ReadInt32(list);
                    for (int i = 0; i < count; i++)
                    {
                        // one entry: the id (16 bytes), the name (512) and the state (4), where 1 is connected
                        var entry = new IntPtr(list.ToInt64() + 8 + i * 532);
                        var id = (Guid)Marshal.PtrToStructure(entry, typeof(Guid));
                        var now = Marshal.ReadInt32(entry, 528) == 1 ? Radio.Connected : WifiOn(handle, id) ? Radio.On : Radio.Off;
                        if (now > best) best = now;
                    }
                }
                finally { WlanFreeMemory(list); }
                return best;
            }
            finally { WlanCloseHandle(handle, IntPtr.Zero); }
        }

        static bool WifiOn(IntPtr handle, Guid id)
        {
            int size;
            IntPtr data;
            if (WlanQueryInterface(handle, ref id, 4, IntPtr.Zero, out size, out data, IntPtr.Zero) != 0) return true; // not known
            try
            {
                // a number of radios, then for each its index and the two switches (Windows and the PC itself), where 2 is off
                int count = Marshal.ReadInt32(data);
                for (int i = 0; i < count && 16 + i * 12 <= size; i++)
                    if (Marshal.ReadInt32(data, 8 + i * 12) != 2 && Marshal.ReadInt32(data, 12 + i * 12) != 2) return true;
                return count == 0;
            }
            finally { WlanFreeMemory(data); }
        }

        [DllImport("wlanapi.dll")]
        static extern int WlanOpenHandle(uint version, IntPtr reserved, out uint used, out IntPtr handle);
        [DllImport("wlanapi.dll")]
        static extern int WlanCloseHandle(IntPtr handle, IntPtr reserved);
        [DllImport("wlanapi.dll")]
        static extern int WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr list);
        [DllImport("wlanapi.dll")]
        static extern int WlanQueryInterface(IntPtr handle, ref Guid id, int what, IntPtr reserved, out int size, out IntPtr data, IntPtr type);
        [DllImport("wlanapi.dll")]
        static extern void WlanFreeMemory(IntPtr memory);

        // ---------- Bluetooth ----------

        // Windows only lists a radio that is switched on; the adapter itself stays among the devices when it is off
        public static Radio ReadBluetooth()
        {
            try
            {
                int size = 4;
                IntPtr radio, find = BluetoothFindFirstRadio(ref size, out radio);
                if (find != IntPtr.Zero)
                {
                    CloseHandle(radio);
                    BluetoothFindRadioClose(find);
                    return Radio.On;
                }
                int length;
                const uint PresentOfClass = 0x100 | 0x200;
                return CM_Get_Device_ID_List_Size(out length, "{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}", PresentOfClass) == 0 && length > 1 ? Radio.Off : Radio.None;
            }
            catch (DllNotFoundException) { return Radio.None; }
        }

        [DllImport("bluetoothapis.dll")]
        static extern IntPtr BluetoothFindFirstRadio(ref int size, out IntPtr radio);
        [DllImport("bluetoothapis.dll")]
        static extern bool BluetoothFindRadioClose(IntPtr find);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr handle);
        [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_ID_List_SizeW", CharSet = CharSet.Unicode)]
        static extern int CM_Get_Device_ID_List_Size(out int length, string filter, uint flags);
    }
}
