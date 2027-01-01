using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace RawDesk
{
    internal static class RafIntegrityTests
    {
        const int Width=256, Height=160, Stride=Width*2, Pixels=Height*Stride;
        const int DirectorySize=512, Margin=64;

        static void Tag(BinaryWriter writer,int id,int value)
        {
            writer.Write((ushort)id);
            writer.Write((ushort)(id==0xf000?13:4));
            writer.Write(1);
            writer.Write(value);
        }

        internal static byte[] Sample(bool damaged)
        {
            // PreviewTests reserves 512 bytes for CFA after the JPEG and metadata.
            var data=PreviewTests.Raf(PreviewTests.Jpeg(1));
            int start=data.Length-DirectorySize;
            Array.Resize(ref data,data.Length+Pixels);
            BitConverter.GetBytes(start).Reverse().ToArray().CopyTo(data,100);
            BitConverter.GetBytes(DirectorySize+Pixels).Reverse().ToArray().CopyTo(data,104);
            using(var writer=new BinaryWriter(new MemoryStream(data)))
            {
                writer.BaseStream.Position=start;
                writer.Write(0x002a4949); writer.Write(8);
                writer.Write((ushort)1); Tag(writer,0xf000,26); writer.Write(0);
                writer.Write((ushort)5);
                Tag(writer,0xf001,Width); Tag(writer,0xf002,Height); Tag(writer,0xf003,14);
                Tag(writer,0xf007,DirectorySize); Tag(writer,0xf008,Pixels);
            }
            // Black first rows, valid samples with FF low bytes and a fixed zero margin.
            for(int y=4;y<Height;y++)
                for(int x=0;x<Stride-Margin;x+=2)
                {
                    int at=data.Length-Pixels+y*Stride+x;
                    data[at]=255; data[at+1]=3;
                }
            if(damaged)
                for(int i=0;i<16384;i++) data[data.Length-Pixels+65536-8192+i]=255;
            return data;
        }

        static Frame Expect(string path,byte[] data,RafStatus expected,string detail)
        {
            File.WriteAllBytes(path,data);
            var info=new FileInfo(path);
            var frame=new Frame { FilePath=path, Length=info.Length, WriteUtcTicks=info.LastWriteTimeUtc.Ticks };
            // Holding a read-only share also fails the test if the scanner requests write access.
            using(File.OpenRead(path))
            {
                var actual=RafIntegrity.Check(frame,CancellationToken.None);
                if(actual!=expected) throw new Exception("RAF integrity: "+detail+" expected "+expected+", got "+actual);
            }
            return frame;
        }

        internal static void Run()
        {
            string path=Path.Combine("build",Guid.NewGuid().ToString("N")+".RAF");
            try
            {
                var normal=Sample(false);
                var frame=Expect(path,normal,RafStatus.NoIssues,"normal margin");
                try
                {
                    RafIntegrity.Check(frame,new CancellationToken(true));
                    throw new Exception("RAF integrity: cancellation ignored");
                }
                catch(OperationCanceledException) { }
                frame.WriteUtcTicks--;
                if(RafIntegrity.Check(frame,CancellationToken.None)!=RafStatus.Unreadable)
                    throw new Exception("RAF integrity: stale file reported as checked");

                var broken=Sample(true);
                Expect(path,broken,RafStatus.InvalidSamples,"erased 16 KiB block");
                if(Preview.Decode(path,0).PixelWidth!=96) throw new Exception("RAF integrity: embedded JPEG lost");
                int start=broken.Length-Pixels-DirectorySize;
                broken[start+28+2*12+8]=16; // Unknown sample layout, even with FF blocks.
                Expect(path,broken,RafStatus.HeaderOnly,"unsupported bit depth");
                broken[start+28+2*12+8]=14;
                BitConverter.GetBytes(uint.MaxValue).CopyTo(broken,start+28+4*12+8);
                Expect(path,broken,RafStatus.Truncated,"CFA data exceeds directory bounds");
                Expect(path,PreviewTests.Raf(PreviewTests.Jpeg(1)),RafStatus.HeaderOnly,"preview only");

                var repeated=(byte[])normal.Clone();
                int first=repeated.Length-Pixels+8192,last=first+65536;
                var noise=new Random(65);
                for(int i=0;i<4096;i+=2) repeated[first+i]=(byte)noise.Next(256);
                Buffer.BlockCopy(repeated,first,repeated,last,4096);
                repeated[last+2]^=1; // Same samples for lookup, different actual bytes.
                Expect(path,repeated,RafStatus.NoIssues,"fingerprint match only");
                repeated[last+2]^=1;
                Expect(path,repeated,RafStatus.RepeatedBlock,"copied 4 KiB block across reads");
                Array.Clear(repeated,repeated.Length-Pixels,Pixels);
                Expect(path,repeated,RafStatus.InvalidSamples,"no sensor samples at all");
                BitConverter.GetBytes(uint.MaxValue).CopyTo(repeated,start+4);
                Expect(path,repeated,RafStatus.InvalidHeader,"TIFF pointer outside the CFA section");

                // Move the entire margin into the image across the 64 KiB read boundary.
                var shifted=(byte[])normal.Clone();
                for(int y=124;y<132;y++)
                {
                    int at=shifted.Length-Pixels+y*Stride;
                    Buffer.BlockCopy(shifted,at,shifted,at+Stride-Margin,Margin);
                    Array.Clear(shifted,at+128,Margin);
                    if(y==124) Expect(path,shifted,RafStatus.NoIssues,"one unusual row");
                }
                Expect(path,shifted,RafStatus.ShiftedRows,"displaced margin");
                Array.Resize(ref normal,normal.Length-1);
                Expect(path,normal,RafStatus.Truncated,"missing last byte");
                normal[0]=0;
                Expect(path,normal,RafStatus.InvalidHeader,"wrong signature");
                Expect(path,new byte[107],RafStatus.Truncated,"short header");
                Console.WriteLine("RAF integrity OK: header, CFA bounds, samples, row alignment and cancellation.");
            }
            finally { File.Delete(path); }
        }
    }
}
