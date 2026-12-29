using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace RawDesk
{
    // Exercises real WPD COM classes without opening a camera or issuing PTP operations.
    internal static class TransportTests
    {
        static void Assert(bool ok, string description)
        {
            if (!ok) throw new Exception(description);
        }

        static readonly Guid Common = new Guid("f0422a9c-5dc8-4440-b5bd-5df28835658a");

        // Simulates only the driver. Parameter serialization and transfer loops use the real COM value objects.
        sealed class Driver : Wpd.IDevice
        {
            public bool Closed, UnknownSize, Truncate;
            public int Finishes;
            public uint Response = 0x2001;
            public byte[] Input = new byte[] {6, 0};
            public readonly MemoryStream Output = new MemoryStream();
            int position;
            public void Open(string id, Wpd.IValues client) { }
            public void Close() { Closed = true; }
            public void Content() { throw new NotSupportedException(); }
            public void Capabilities() { throw new NotSupportedException(); }
            public void Cancel() { throw new NotSupportedException(); }
            public void SendCommand(uint flags, Wpd.IValues request, out Wpd.IValues response)
            {
                var input = new Wpd.Values(request);
                var reply = new Wpd.Values();
                response = reply.Native;
                var hr = new Wpd.Key(Common, 1003);
                response.SetError(ref hr, 0);
                uint command, count;
                Assert(input.TryNumber(new Wpd.Key(Common, 1002), out command), "No command");
                if (command >= 15) Assert(input.Context() == "test", "Transfer context");
                switch (command)
                {
                    case 13:
                    case 14:
                        position = 0;
                        if (command == 13) reply.Size(UnknownSize ? UInt32.MaxValue : (ulong)Input.Length);
                        reply.Number(Wpd.Mtp(1013), 3);
                        reply.String(Wpd.Mtp(1006), "test");
                        break;
                    case 15:
                        Assert(input.TryNumber(Wpd.Mtp(1008), out count) && count <= 3, "Bad read chunk");
                        int size = Truncate ? 0 : Math.Min((int)count, Input.Length - position);
                        reply.Number(Wpd.Mtp(1009), (uint)size);
                        if (size > 0) reply.Buffer(Input.Skip(position).Take(size).ToArray(), size);
                        position += size;
                        break;
                    case 16:
                        Assert(input.TryNumber(Wpd.Mtp(1010), out count) && count <= 3, "Bad write chunk");
                        var block = new byte[count];
                        input.CopyBuffer(block, (int)count, (int)count);
                        int accepted = Math.Min(2, (int)count); // Force partial writes.
                        Output.Write(block, 0, accepted);
                        reply.Number(Wpd.Mtp(1011), (uint)accepted);
                        break;
                    case 17:
                        Finishes++;
                        reply.Number(Wpd.Mtp(1003), Response);
                        break;
                    case 12:
                        reply.Number(Wpd.Mtp(1003), Response);
                        break;
                    default: throw new Exception("Unexpected command");
                }
            }
        }

        static void CheckTransfers()
        {
            var driver = new Driver { Input = new byte[] {5, 0} };
            try { FujiTransport.OpenDevice(driver, "test", "X-T5"); throw new Exception("Wrong USB mode accepted"); }
            catch (IOException) { Assert(driver.Closed, "Wrong mode leaked session"); }
            driver = new Driver();
            using (var camera = FujiTransport.OpenDevice(driver, "test", "X-T5"))
            {
                Assert(camera.Model == "X-T5" && camera.DeviceId == "test", "Device identity changed during open");
                driver.Input = new byte[] {1,2,3,4,5,6,7,8};
                Assert(camera.Read(0x1009, 1).SequenceEqual(driver.Input), "Chunked read");
                driver.UnknownSize = true;
                Assert(camera.Read(0x1009, 1).SequenceEqual(driver.Input), "Unknown length");
                driver.Input = new byte[] {1,2,3,4,5,6};
                Assert(camera.Read(0x1009, 1).SequenceEqual(driver.Input), "Unknown length, zero terminator");
                driver.UnknownSize = false;
                camera.Write(0x900D, driver.Input);
                Assert(driver.Output.ToArray().SequenceEqual(driver.Input), "Partial write");
                camera.Command(0x100B, 3);
                try { camera.Command(0x100B, UInt32.MaxValue); throw new Exception("Accepted global delete"); }
                catch (InvalidOperationException) { }
                try { camera.Write(0x1016, new byte[] {8,0}, 0xD18C); throw new Exception("Accepted invalid bank index"); }
                catch (InvalidOperationException) { }
                driver.Truncate = true;
                int previous = driver.Finishes;
                try { camera.Read(0x1009, 1); throw new Exception("Truncated input accepted"); }
                catch (IOException) { Assert(driver.Finishes == previous + 1, "Missing end transfer"); }
                driver.Input = new byte[0];
                driver.Response = 0x2019;
                try { camera.Read(0x1015, 0xD185); throw new Exception("Ignored PTP status"); }
                catch (PtpException ex) { Assert(ex.Code == 0x2019, "PTP error"); }
            }
            Assert(driver.Closed, "Session leak");
        }

        [MTAThread]
        public static int Main()
        {
            try { Run(); return 0; }
            catch (COMException ex)
            {
                Console.Error.WriteLine("WPD COM failure (0x{0:X8}). The transport tests require Windows Portable Devices " +
                    "COM components registered for x64. No physical camera is required.", ex.ErrorCode);
                throw;
            }
        }

        static void Run()
        {
            Assert(Marshal.SizeOf(typeof(Wpd.Key)) == 20 && Marshal.SizeOf(typeof(Wpd.UIntVariant)) == 24, "ABI");
            Assert(CameraModel.IsTested("FUJIFILM X-T30 II") && CameraModel.IsTested("X-T30II"), "Model");
            Assert(!CameraModel.IsTested("X-T30") && !CameraModel.IsTested("X-T30 III") &&
                !CameraModel.IsTested("X-T3") && !CameraModel.IsTested(""), "Untested model");
            Assert(CameraModel.FromWindows("MTP USB Device", "FUJIFILM X-T5") == "X-T5" &&
                CameraModel.FromWindows("GFX100 II", "X-T30 II") == "GFX100 II" &&
                CameraModel.FromWindows("FUJIFILM", "Camera") == "", "WPD model discovery");
            Assert(CameraModel.Matches("FUJIFILM GFX 100 II", "GFX100II") &&
                !CameraModel.Matches("", ""), "RAF model comparison");
            const string fuji = "USB#VID_04CB&PID_1234", other = "USB#VID_1234&PID_0000";
            Assert(Wpd.SingleFuji(new[] {other}) == null &&
                Wpd.SingleFuji(new[] {other, fuji}) == fuji, "FUJIFILM vendor filter");
            try { Wpd.SingleFuji(new[] {fuji, "usb#vid_04cb&pid_5678"}); throw new Exception("Ambiguous camera"); }
            catch (IOException) { }
            Assert(FujiTransport.IsRawMode(new byte[] {6,0}) && FujiTransport.IsRawMode(new byte[] {6,0,0,0}), "RAW mode");
            Assert(!FujiTransport.IsRawMode(new byte[] {6,1}) && !FujiTransport.IsRawMode(new byte[] {5,0}), "Wrong mode");
            using (var bag = new Wpd.Values())
            {
                var common = Common;
                var key = new Wpd.Key(common, 1001);
                bag.Header(13);
                Guid category;
                uint n;
                bag.Native.GetGuid(ref key, out category);
                Assert(category == Wpd.Mtp(0).Format && bag.TryNumber(new Wpd.Key(common, 1002), out n) && n == 13, "MTP header");
                bag.String(Wpd.Mtp(1006), "Передача");
                bag.Size(0x100000005);
                Assert(bag.Context() == "Передача" && bag.Size() == 0x100000005, "Context/size");
                foreach (uint[] args in new[] { new uint[0], new uint[] {0xFFFFFFFF, 0, 0xD185} })
                {
                    bag.Arguments(args);
                    key = Wpd.Mtp(1002);
                    Wpd.ICollection values;
                    bag.Native.GetCollection(ref key, out values);
                    try
                    {
                        values.GetCount(out n);
                        Assert(n == args.Length, "PTP parameter count");
                        for (uint i = 0; i < n; i++)
                        {
                            Wpd.UIntVariant item;
                            values.GetAt(i, out item);
                            Assert(item.Type == 19 && item.Value == args[i], "PTP parameter");
                        }
                    }
                    finally { Marshal.ReleaseComObject(values); }
                }
                bag.Buffer(new byte[] { 1, 2, 3, 4, 5 }, 4);
                byte[] copy = new byte[5];
                Assert(bag.CopyBuffer(copy, 4, null) == 4 && copy[3] == 4 && copy[4] == 0, "Buffer");
                bool rejected = false;
                try { bag.CopyBuffer(copy, 4, 5); }
                catch (IOException) { rejected = true; }
                Assert(rejected, "Short buffer");
                key = new Wpd.Key(common, 1003);
                bag.Native.SetError(ref key, 0);
                bag.Check(0x1015, false);
                rejected = false;
                try { bag.Check(0x1015, true); }
                catch (IOException) { rejected = true; }
                Assert(rejected, "Missing response code");
                bag.Number(Wpd.Mtp(1003), 0x2001);
                bag.Check(0x1015, true);
                bag.Number(Wpd.Mtp(1003), 0x2019);
                rejected = false;
                try { bag.Check(0x1015, true); }
                catch (PtpException ex) { rejected = ex.Code == 0x2019; }
                Assert(rejected, "Busy response code");
            }
            var device = Wpd.Create<Wpd.IDevice>(Wpd.DeviceId);
            Marshal.ReleaseComObject(device);
            CheckTransfers();
            string model;
            Console.WriteLine(Wpd.FindCamera(out model) == null ? "No camera connected." : "Camera present. No operations issued.");
            Console.WriteLine("WPD tests passed.");
        }
    }
}
