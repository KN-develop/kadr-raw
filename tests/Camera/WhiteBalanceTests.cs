using System;
using System.IO;
using System.Linq;

namespace RawDesk
{
    internal sealed class WhiteBalanceTests : IPtp
    {
        public string Model {get {return "X-T30 II";}}
        public string DeviceId {get {return "white-balance";}}
        public void Dispose() {}
        public void Command(ushort op,params uint[] args) {throw new Exception("Unexpected PTP command on read");}
        public void Write(ushort op,byte[] data,params uint[] args) {throw new Exception("Unexpected PTP write on read");}
        bool changed;
        ushort mode=0x8021;
        int reads;
        public byte[] Read(ushort op,params uint[] args)
        {
            if(op!=0x1015) throw new Exception("Unexpected PTP operation");
            switch(args.Single())
            {
                case 0xD18C: return BitConverter.GetBytes((ushort)(++reads==2 && changed?7:1));
                case 0xD199: return BitConverter.GetBytes(mode);
                case 0xD19A: return BitConverter.GetBytes((short)2);
                case 0xD19B: return BitConverter.GetBytes((short)-3);
                case 0xD19C:
                    if(mode!=0x8007) throw new Exception("Unexpected Kelvin request");
                    return BitConverter.GetBytes((ushort)6100);
                default: throw new Exception("Unexpected property");
            }
        }
        public static void Check()
        {
            var r=CameraWhiteBalance.Read(new WhiteBalanceTests());
            if(r.WB!=0x8021 || r.Name!="C1" || r.Red!=2 || r.Blue!=-3) throw new Exception("USB WB pair");
            r=CameraWhiteBalance.Read(new WhiteBalanceTests{mode=0x8007});
            if(r.Kelvin!=6100) throw new Exception("USB Kelvin");
            try { CameraWhiteBalance.Read(new WhiteBalanceTests{changed=true}); throw new Exception("Mixed banks"); }
            catch(IOException) {}
            Console.WriteLine("Camera WB OK: signed axes, Kelvin, no writes, selector consistency.");
        }
    }
}
