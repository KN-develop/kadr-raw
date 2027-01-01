using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace RawDesk
{
    // The WPD interface path is the same PnP name that IPortableDeviceManager
    // returns. Normal Open/Close calls on a portable device do not end its visit.
    internal static class CameraNotifications
    {
        const int DeviceChange=0x0219, Arrival=0x8000, Removal=0x8004, DeviceInterface=5;
        static readonly Guid WpdClass=new Guid("6AC27878-A6FA-4155-BA85-F98F491D4F33");

        [StructLayout(LayoutKind.Sequential)]
        struct DeviceFilter
        {
            public int Size,Type,Reserved;
            public Guid Class;
            public ushort FirstCharacter;
        }

        [DllImport("user32.dll",ExactSpelling=true)]
        static extern IntPtr RegisterDeviceNotificationW(IntPtr window,ref DeviceFilter filter,int flags);
        [DllImport("user32.dll")]
        static extern bool UnregisterDeviceNotification(IntPtr handle);

        internal static bool Listen(Window window,Action<string,bool> changed)
        {
            var source=(HwndSource)PresentationSource.FromVisual(window);
            var filter=new DeviceFilter { Size=Marshal.SizeOf(typeof(DeviceFilter)),Type=DeviceInterface,Class=WpdClass };
            IntPtr registration=RegisterDeviceNotificationW(source.Handle,ref filter,0);
            if(registration==IntPtr.Zero) return false;
            int offset=Marshal.OffsetOf(typeof(DeviceFilter),"FirstCharacter").ToInt32();
            HwndSourceHook hook=delegate(IntPtr hwnd,int message,IntPtr wParam,IntPtr data,ref bool handled)
            {
                if(message!=DeviceChange || data==IntPtr.Zero ||
                    (wParam!=(IntPtr)Arrival && wParam!=(IntPtr)Removal)) return IntPtr.Zero;
                int size=Marshal.ReadInt32(data);
                if(size<=offset || size>65536 || Marshal.ReadInt32(data,4)!=DeviceInterface) return IntPtr.Zero;
                string path=Marshal.PtrToStringUni(IntPtr.Add(data,offset),(size-offset)/2).Split('\0')[0];
                if(Wpd.IsFuji(path))
                    window.Dispatcher.BeginInvoke(new Action(()=>changed(path,wParam==(IntPtr)Arrival)));
                return IntPtr.Zero;
            };
            source.AddHook(hook);
            window.Closed+=delegate
            {
                source.RemoveHook(hook);
                UnregisterDeviceNotification(registration);
            };
            return true;
        }
    }
}
