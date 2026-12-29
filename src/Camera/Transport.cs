using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace RawDesk
{
    internal interface IPtp : IDisposable
    {
        string Model { get; }
        byte[] Read(ushort op, params uint[] args);
        void Write(ushort op, byte[] data, params uint[] args);
        void Command(ushort op, params uint[] args);
    }

    internal sealed class PtpException : IOException
    {
        public readonly ushort Code;
        public PtpException(ushort op, ushort code)
            : base(L.F("Камера ответила 0x{0:X4} на команду 0x{1:X4}. {2}", code, op, Explain(code)))
        {
            Code = code;
        }

        static string Explain(ushort code)
        {
            switch (code)
            {
                case 0x2002: return L.T("Проверьте режим USB и совместимость исходного RAF с этой камерой.");
                case 0x2005: case 0x200A: return L.T("Эта операция недоступна на камере в текущем режиме.");
                case 0x2019: return L.T("Камера занята. Дождитесь окончания обработки, затем переподключите её.");
                case 0x201C: case 0x201D: return L.T("Камера отклонила значение параметра.");
                default: return L.T("Проверьте подключение и режим USB.");
            }
        }
    }

    // Windows manages the PTP session. Keep one instance on one worker for the whole conversion.
    internal sealed class FujiTransport : IPtp
    {
        const int MaxBytes = 256 * 1024 * 1024;
        static string UsbMode { get { return L.T("Выберите в камере USB RAW CONV./BACKUP RESTORE и закройте X RAW Studio."); } }
        Wpd.IDevice device;
        bool opened;
        // Only this model has a verified conversion profile and bank layout.
        internal const string SupportedModel = "X-T30 II";
        public string Model { get { return SupportedModel; } }

        FujiTransport() { }

        public static IPtp Open()
        {
            try
            {
                string id = Wpd.FindCamera();
                if (id == null)
                    throw new IOException(L.F("X-T30 II не найдена. Подключите включённую камеру кабелем USB для передачи данных. {0}", UsbMode));
                return OpenDevice(Wpd.Create<Wpd.IDevice>(Wpd.DeviceId), id);
            }
            catch (Exception ex)
            {
                if (ex is IOException) throw;
                throw new IOException(L.F("Windows не удалось открыть камеру (0x{0:X8}). {1}", ex.HResult, UsbMode), ex);
            }
        }

        internal static IPtp OpenDevice(Wpd.IDevice device, string id)
        {
            var camera = new FujiTransport { device = device };
            try
            {
                using (var client = new Wpd.Values())
                {
                    client.String(Wpd.Client(2), "Kadr RAW");
                    client.Number(Wpd.Client(3), 1);
                    client.Number(Wpd.Client(4), 0);
                    client.Number(Wpd.Client(5), 0);
                    client.Number(Wpd.Client(8), 0x00020000); // SECURITY_IMPERSONATION
                    client.Number(Wpd.Client(9), 0xC0000000); // GENERIC_READ | GENERIC_WRITE
                    camera.device.Open(id, client.Native);
                    camera.opened = true;
                }
                byte[] mode = camera.Read(0x1015, 0xD16E);
                if (!IsRawMode(mode)) throw new IOException(L.F("Камера работает в другом режиме USB. {0}", UsbMode));
                return camera;
            }
            catch { camera.Dispose(); throw; }
        }

        internal static bool IsRawMode(byte[] mode)
        {
            return (mode.Length == 1 && mode[0] == 6) ||
                   (mode.Length == 2 && BitConverter.ToUInt16(mode, 0) == 6) ||
                   (mode.Length == 4 && BitConverter.ToUInt32(mode, 0) == 6);
        }

        public void Dispose()
        {
            if (device == null) return;
            try { if (opened) device.Close(); }
            catch (COMException) { } // May already have been unplugged.
            finally { if (Marshal.IsComObject(device)) Marshal.ReleaseComObject(device); device = null; }
        }

        public byte[] Read(ushort op, params uint[] args)
        {
            if (op != 0x1015 && op != 0x1007 && op != 0x1008 && op != 0x1009)
                throw new InvalidOperationException(L.T("Недопустимая операция чтения PTP."));
            return Execute(op, args, 13, null);
        }

        static bool BankProperty(uint code,byte[] data)
        {
            if(code==0xD18D)
                return data.Length>=3 && data.Length<=53 && data[0]*2+1==data.Length &&
                    data[data.Length-1]==0 && data[data.Length-2]==0;
            if(data.Length!=2) return false;
            if(code==0xD18C) return data[1]==0 && data[0]>=1 && data[0]<=7;
            return (code>=0xD190 && code<=0xD197) || (code>=0xD199 && code<=0xD1A2);
        }

        public void Write(ushort op, byte[] data, params uint[] args)
        {
            if (data == null || data.Length == 0 || data.Length > MaxBytes)
                throw new ArgumentOutOfRangeException("data");
            if (op != 0x900C && op != 0x900D && !(op == 0x1016 && args.Length == 1 &&
                (BankProperty(args[0],data) || args[0] == 0xD185 || (args[0] == 0xD183 && data.Length == 2 && data[0] <= 1 && data[1] == 0))))
                throw new InvalidOperationException(L.T("Запись за пределами профиля конвертации запрещена."));
            Execute(op, args, 14, data);
        }

        public void Command(ushort op, params uint[] args)
        {
            if (op != 0x100B || args.Length < 1 || args.Length > 2 || args[0] == 0 ||
                args[0] == UInt32.MaxValue || (args.Length == 2 && args[1] != 0))
                throw new InvalidOperationException(L.T("Недопустимая команда очистки результата конвертации."));
            Execute(op, args, 12, null);
        }

        byte[] Execute(ushort op, uint[] args, uint kind, byte[] data)
        {
            if (device == null) throw new ObjectDisposedException("FujiTransport");
            if (args == null || args.Length > 5) throw new ArgumentException(L.T("Неверные параметры PTP."));
            try
            {
                using (var start = Send(op, kind, delegate(Wpd.Values p)
                {
                    p.Number(Wpd.Mtp(1001), op);
                    p.Arguments(args);
                    if (data != null) p.Size((ulong)data.Length);
                }))
                {
                    if (kind == 12) return null;
                    string context = start.Context();
                    if (String.IsNullOrEmpty(context)) throw new IOException(L.T("Windows не вернула идентификатор передачи USB."));
                    byte[] result;
                    try
                    {
                        uint block;
                        if (!start.TryNumber(Wpd.Mtp(1013), out block) || block == 0) block = 64 * 1024;
                        int chunk = (int)Math.Min(block, 1024u * 1024u);
                        result = Transfer(op, context, chunk, data, data == null ? start.Size() : (ulong)data.Length);
                    }
                    catch
                    {
                        // Do not conceal a failed data phase with a secondary error on cleanup.
                        try { Finish(op, context); } catch (Exception) { }
                        throw;
                    }
                    Finish(op, context);
                    return result;
                }
            }
            catch (Exception ex)
            {
                if (ex is IOException) throw;
                throw new IOException(L.F("Ошибка Windows WPD 0x{0:X8} при операции 0x{1:X4}. {2}", ex.HResult, op, UsbMode), ex);
            }
        }

        // WpdMtpExtensions.h: 12–14 start a command, 15/16 read/write a block, 17 returns the PTP result.
        Wpd.Values Send(ushort op, uint command, Action<Wpd.Values> fill)
        {
            using (var request = new Wpd.Values())
            {
                request.Header(command);
                fill(request);
                Wpd.IValues response;
                device.SendCommand(0, request.Native, out response);
                var result = new Wpd.Values(response);
                try
                {
                    result.Check(op, command == 12 || command == 17);
                    return result;
                }
                catch { result.Dispose(); throw; }
            }
        }

        void Finish(ushort op, string context)
        {
            using (Send(op, 17, p => p.String(Wpd.Mtp(1006), context))) { }
        }

        byte[] Transfer(ushort op, string context, int chunk, byte[] data, ulong total)
        {
            bool read = data == null, unknown = total == UInt32.MaxValue;
            if (!unknown && total > MaxBytes) throw new IOException(L.T("Слишком большой объём данных от камеры."));
            int limit = unknown ? MaxBytes : (int)total;
            byte[] buffer = new byte[Math.Min(chunk, limit)];
            using (var stream = new MemoryStream(read && !unknown ? limit : 0))
            {
                int offset = 0;
                while (offset < limit)
                {
                    int count = Math.Min(chunk, limit - offset);
                    if (!read) Buffer.BlockCopy(data, offset, buffer, 0, count);
                    using (var reply = Send(op, read ? 15u : 16u, delegate(Wpd.Values p)
                    {
                        p.String(Wpd.Mtp(1006), context);
                        p.Number(Wpd.Mtp(read ? 1008u : 1010u), (uint)count);
                        p.Buffer(buffer, count);
                    }))
                    {
                        uint n;
                        bool known = reply.TryNumber(Wpd.Mtp(read ? 1009u : 1011u), out n);
                        if (read && (!known || n > 0)) n = reply.CopyBuffer(buffer, count, known ? (int?)n : null);
                        if (n > count || (n == 0 && !unknown)) throw new IOException(L.T("Некорректная длина блока USB."));
                        if (read) stream.Write(buffer, 0, (int)n);
                        offset += (int)n;
                        if (unknown && n < count) return stream.ToArray();
                    }
                }
                if (unknown) throw new IOException(L.T("Камера не завершила передачу данных."));
                return read ? stream.GetBuffer() : null;
            }
        }
    }

    // Minimal Windows SDK declarations. Keep the vtable slots in PortableDeviceApi.idl /
    // PortableDeviceTypes.idl order. The uncalled slots are placeholders only.
    internal static class Wpd
    {
        const string ManagerId = "0af10cec-2ecd-4b92-9581-34f6ae0637f3";
        internal const string DeviceId = "f7c0039a-4762-488a-b4b3-760ef9a1ba9b"; // PortableDeviceFTM
        const string ValuesId = "0c15d503-d017-47ce-9016-7b3f978721cc";
        const string CollectionId = "08a99e2f-6d6d-4b80-af5a-baf2bcbe4cb9";
        static readonly Guid ClientId = new Guid("204d9f0c-2292-4080-9f42-40664e70f859");
        static readonly Guid CommonId = new Guid("f0422a9c-5dc8-4440-b5bd-5df28835658a");
        static readonly Guid MtpId = new Guid("4d545058-1a2e-4106-a357-771e0819fc56");
        internal static T Create<T>(string id) { return (T)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid(id), true)); }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        internal struct Key
        {
            internal Guid Format;
            internal uint Id;
            internal Key(Guid format, uint id) { Format = format; Id = id; }
        }
        internal static Key Client(uint id) { return new Key(ClientId, id); }
        internal static Key Mtp(uint id) { return new Key(MtpId, id); }

        [StructLayout(LayoutKind.Explicit, Size = 24)]
        internal struct UIntVariant
        {
            [FieldOffset(0)] internal ushort Type;
            [FieldOffset(8)] internal uint Value;
        }

        [ComImport, Guid("a1567595-4c2f-4574-a6fa-ecef917b9a40"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IManager
        {
            void GetDevices(IntPtr ids, ref uint count);
            void RefreshDeviceList();
            [PreserveSig] int GetDeviceFriendlyName([MarshalAs(UnmanagedType.LPWStr)] string id,
                [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder value, ref uint size);
            [PreserveSig] int GetDeviceDescription([MarshalAs(UnmanagedType.LPWStr)] string id,
                [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder value, ref uint size);
        }

        [ComImport, Guid("625e2df8-6392-4cf0-9ad1-3cfa5f17775c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IDevice
        {
            void Open([MarshalAs(UnmanagedType.LPWStr)] string device, IValues client);
            void SendCommand(uint flags, IValues request, out IValues response);
            void Content(); void Capabilities(); void Cancel(); void Close();
        }

        [ComImport, Guid("89b2e422-4f1b-4316-bcef-a44afea83eb3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface ICollection
        {
            void GetCount(out uint count);
            void GetAt(uint index, out UIntVariant value);
            void Add(ref UIntVariant value);
        }

        [ComImport, Guid("6848f6f2-3155-4f86-b6f5-263eeeab3143"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IValues
        {
            void GetCount(); void GetAt(); void SetValue(); void GetValue();
            void SetString(ref Key k, [MarshalAs(UnmanagedType.LPWStr)] string s);
            void GetString(ref Key k, [MarshalAs(UnmanagedType.LPWStr)] out string s);
            void SetUInt(ref Key k, uint n);
            [PreserveSig] int GetUInt(ref Key k, out uint n);
            void SetInt(); void GetInt();
            void SetULong(ref Key k, ulong n);
            void GetULong(ref Key k, out ulong n);
            void SetLong(); void GetLong(); void SetFloat(); void GetFloat();
            void SetError(ref Key k, int hr); void GetError(ref Key k, out int hr);
            void SetKey(); void GetKey(); void SetBool(); void GetBool(); void SetUnknown(); void GetUnknown();
            void SetGuid(ref Key k, ref Guid value); void GetGuid(ref Key k, out Guid value);
            void SetBuffer(ref Key k, [In, MarshalAs(UnmanagedType.LPArray, SizeParamIndex=2)] byte[] buffer, uint size);
            void GetBuffer(ref Key k, out IntPtr buffer, out uint size);
            void SetValues(); void GetValues();
            void SetCollection(ref Key k, ICollection collection);
            void GetCollection(ref Key k, out ICollection collection);
        }

        internal sealed class Values : IDisposable
        {
            internal readonly IValues Native;
            internal Values() : this(Create<IValues>(ValuesId)) { }
            internal Values(IValues native)
            {
                if (native == null) throw new IOException(L.T("Нет ответа от драйвера Windows WPD."));
                Native = native;
            }
            public void Dispose() { Marshal.ReleaseComObject(Native); }
            internal void Number(Key k, uint n) { Native.SetUInt(ref k, n); }
            internal bool TryNumber(Key k, out uint n) { return Native.GetUInt(ref k, out n) >= 0; }
            internal void String(Key k, string s) { Native.SetString(ref k, s); }
            internal string Context() { string s; var k = Mtp(1006); Native.GetString(ref k, out s); return s; }
            internal void Size(ulong n) { var k = Mtp(1007); Native.SetULong(ref k, n); }
            internal ulong Size() { ulong n; var k = Mtp(1007); Native.GetULong(ref k, out n); return n; }
            internal void Header(uint command)
            {
                var k = new Key(CommonId, 1001);
                var category = MtpId;
                Native.SetGuid(ref k, ref category);
                Number(new Key(CommonId, 1002), command);
            }
            internal void Check(ushort op, bool final)
            {
                int hr;
                var k = new Key(CommonId, 1003);
                Native.GetError(ref k, out hr);
                uint rc;
                bool received = TryNumber(Mtp(1003), out rc);
                if (received && rc != 0x2001 && (final || rc != 0)) throw new PtpException(op, checked((ushort)rc));
                if (hr < 0) throw new COMException(L.T("Ошибка драйвера WPD."), hr);
                if (final && !received) throw new IOException(L.F("Камера не подтвердила команду 0x{0:X4}.", op));
            }
            internal void Arguments(uint[] args)
            {
                var collection = Create<ICollection>(CollectionId);
                try
                {
                    foreach (uint value in args)
                    {
                        var v = new UIntVariant { Type = 19, Value = value }; // VT_UI4
                        collection.Add(ref v);
                    }
                    var k = Mtp(1002);
                    Native.SetCollection(ref k, collection);
                }
                finally { Marshal.ReleaseComObject(collection); }
            }
            internal void Buffer(byte[] data, int length)
            {
                var k = Mtp(1012);
                Native.SetBuffer(ref k, data, (uint)length);
            }
            internal uint CopyBuffer(byte[] data, int requested, int? reported)
            {
                var k = Mtp(1012);
                IntPtr bytes;
                uint length;
                Native.GetBuffer(ref k, out bytes, out length);
                try
                {
                    int count = reported ?? checked((int)length);
                    if (count < 0 || count > requested || count > length || count > data.Length ||
                        (bytes == IntPtr.Zero && count > 0)) throw new IOException(L.T("Повреждён блок данных USB."));
                    if (count > 0) Marshal.Copy(bytes, data, 0, count);
                    return (uint)count;
                }
                finally { Marshal.FreeCoTaskMem(bytes); }
            }
        }

        internal static bool IsModel(string name)
        {
            var model = name.Trim().Replace(" ", "").Replace("-", "").ToUpperInvariant();
            var supported = FujiTransport.SupportedModel.Replace(" ", "").Replace("-", "");
            return model == supported || model == "FUJIFILM" + supported;
        }

        static IEnumerable<string> DeviceIds(IManager manager)
        {
            uint capacity = 0;
            manager.GetDevices(IntPtr.Zero, ref capacity);
            if (capacity == 0) yield break;
            int size = checked((int)capacity * IntPtr.Size);
            var table = Marshal.AllocCoTaskMem(size);
            for (int i = 0; i < size; i += IntPtr.Size) Marshal.WriteIntPtr(table, i, IntPtr.Zero);
            try
            {
                uint count = capacity;
                manager.GetDevices(table, ref count);
                for (int i = 0; i < Math.Min(count, capacity); i++)
                {
                    var p = Marshal.ReadIntPtr(table, i * IntPtr.Size);
                    if (p != IntPtr.Zero) yield return Marshal.PtrToStringUni(p);
                }
            }
            finally
            {
                for (int i = 0; i < size; i += IntPtr.Size) Marshal.FreeCoTaskMem(Marshal.ReadIntPtr(table, i));
                Marshal.FreeCoTaskMem(table);
            }
        }

        internal static string FindCamera()
        {
            var manager = Create<IManager>(ManagerId);
            try
            {
                manager.RefreshDeviceList();
                string candidate = null;
                bool foundFuji = false;
                foreach (string id in DeviceIds(manager))
                {
                    if (id.IndexOf("usb#vid_04cb&pid_", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    foundFuji = true;
                    uint len = 1024;
                    var name = new StringBuilder((int)len);
                    if (manager.GetDeviceDescription(id, name, ref len) < 0 || !IsModel(name.ToString()))
                    {
                        len = 1024;
                        name.Clear();
                        if (manager.GetDeviceFriendlyName(id, name, ref len) < 0 || !IsModel(name.ToString())) continue;
                    }
                    if (candidate != null) throw new IOException(L.T("Подключите только одну X-T30 II."));
                    candidate = id;
                }
                if (candidate == null && foundFuji)
                    throw new IOException(L.T("Windows обнаружила FUJIFILM, но не распознала модель X-T30 II. Проверьте режим USB."));
                return candidate;
            }
            finally { Marshal.ReleaseComObject(manager); }
        }
    }
}
