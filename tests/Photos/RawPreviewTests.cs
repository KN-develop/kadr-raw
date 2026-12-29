using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RawDesk
{
    internal sealed class RawPreviewTests
    {
        const int Start=512;
        readonly byte[] data;
        readonly bool big;
        int entry;

        void Put(int at,int value,int size=4)
        {
            for(int i=0;i<size;i++) data[at+(big?size-i-1:i)]=(byte)(value>>(8*i));
        }
        void Ifd(int at,int count,int next=0)
        {
            Put(at,count,2);
            entry=at+2;
            Put(entry+count*12,next);
        }
        void Tag(int id,int type,int value,int count=1)
        {
            Put(entry,id,2); Put(entry+2,type,2); Put(entry+4,count);
            Put(entry+8,value,type==3?2:4);
            entry+=12;
        }
        static byte[] Thumbnail()
        {
            var source=BitmapSource.Create(12,8,96,96,PixelFormats.Gray8,null,new byte[96],12);
            var encoder=new JpegBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using(var buffer=new MemoryStream()) { encoder.Save(buffer); return buffer.ToArray(); }
        }
        RawPreviewTests(string ext)
        {
            big=ext==".nef";
            bool canon=ext==".cr2",panasonic=ext==".raw",dng=ext==".dng";
            bool sony=ext==".arw" || ext==".sr2" || ext==".srf";
            int root=panasonic?24:sony || dng?8:16;
            var jpeg=PreviewTests.Jpeg(0); // All orientation and EXIF tags live outside the JPEG.
            var other=big || sony?Thumbnail():canon?PreviewTests.Jpeg(1):new byte[0];
            int second=Start+jpeg.Length;
            data=new byte[second+other.Length];
            jpeg.CopyTo(data,Start);
            other.CopyTo(data,second);
            Put(0,big?0x4d4d:0x4949,2); Put(2,panasonic?85:42,2); Put(4,root);
            if(canon)
            {
                Put(8,0x00025243); Put(12,208); // CR2 header and pointer to sensor data
                // Simulate a larger lossless JPEG strip (SOF3), unusable as a preview.
                for(int i=second;i<data.Length-9;i++)
                    if(data[i]==0xff && data[i+1]==0xc0)
                    {
                        data[i+1]=0xc3; data[i+4]=14; data[i+5]=8; data[i+7]=12;
                        break;
                    }
                Ifd(208,3); Tag(259,3,6); Tag(273,4,second); Tag(279,4,other.Length);
            }
            if(big)
            {
                // Two SubIFDs, with a circular next pointer in the first.
                Put(288,208); Put(292,256);
                Ifd(208,1,208); Tag(259,3,1);
                Ifd(256,2); Tag(513,4,Start); Tag(514,4,jpeg.Length);
            }
            if(sony)
            {
                // Sony stores the preview in IFD0 and a smaller JPEG in the next IFD.
                Ifd(208,2); Tag(513,4,second); Tag(514,4,other.Length);
            }
            if(dng)
            {
                Ifd(208,3); Tag(259,3,7); Tag(273,4,Start); Tag(279,4,jpeg.Length);
            }
            Ifd(root,panasonic?4:sony || dng?5:6,canon || sony?208:0);
            if(panasonic) Tag(46,7,Start,jpeg.Length); // Panasonic JpgFromRaw
            if(canon) Tag(259,3,6);
            Tag(272,2,320,9);
            if(canon) Tag(273,4,Start);
            Tag(274,3,6);
            if(canon) Tag(279,4,jpeg.Length);
            if(big) { Tag(330,4,288,2); Tag(513,4,second); Tag(514,4,other.Length); }
            if(sony) { Tag(513,4,Start); Tag(514,4,jpeg.Length); }
            if(dng) Tag(330,4,208);
            Tag(34665,4,112);
            if(dng) Tag(50706,1,0x0401,4); // DNGVersion 1.4.0.0
            Ifd(112,6);
            Tag(33434,5,400); Tag(33437,5,408); Tag(34855,3,800);
            Tag(36867,2,368,20); Tag(37386,5,416); Tag(42036,2,344,8);
            Encoding.ASCII.GetBytes("Camera X").CopyTo(data,320);
            Encoding.ASCII.GetBytes("Lens 50").CopyTo(data,344);
            Encoding.ASCII.GetBytes("2026:12:28 14:25:00").CopyTo(data,368);
            Put(400,1); Put(404,500); Put(408,35); Put(412,10); Put(416,50); Put(420,1);
        }
        // Canon CMT1 is a standalone TIFF directory within the movie's UUID box.
        RawPreviewTests()
        {
            data=new byte[48];
            Put(0,0x4949,2); Put(2,42,2); Put(4,8);
            Ifd(8,2); Tag(272,2,38,9); Tag(274,3,6);
            Encoding.ASCII.GetBytes("Camera X").CopyTo(data,38);
        }
        static byte[] BE(int n) { return BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(n)); }
        static byte[] Box(string type,params byte[][] parts)
        {
            return BE(8+parts.Sum(p=>p.Length)).Concat(Encoding.ASCII.GetBytes(type)).Concat(parts.SelectMany(p=>p)).ToArray();
        }
        static byte[] Cr3(bool distant)
        {
            // Deliberately keep only the thumbnail near the start of the large sample.
            int offset=4096+(distant?16*1024*1024:0);
            var jpeg=PreviewTests.Jpeg(0);
            var thumb=Thumbnail();
            var ftyp=Box("ftyp",Encoding.ASCII.GetBytes("crx "),BE(0),Encoding.ASCII.GetBytes("crx isom"));
            var uuid=Box("uuid",new byte[]{0x85,0xc0,0xb6,0x87,0x82,0x0f,0x11,0xe0,0x81,0x11,0xf4,0xce,0x46,0x2b,0x6a,0x48},
                Box("CMT1",new RawPreviewTests().data),
                Box("THMB",BE(0),BE((12<<16)|8),BE(thumb.Length),BE(0),thumb));
            var visual=new byte[78];
            visual[7]=1; visual[25]=96; visual[27]=64; // Data reference, width, height
            var table=Box("stbl",Box("stsd",BE(0),BE(1),Box("CRAW",visual)),
                distant?Box("co64",BE(0),BE(1),BE(0),BE(offset)):Box("stco",BE(0),BE(1),BE(offset)),
                Box("stsz",BE(0),BE(0),BE(1),BE(jpeg.Length)));
            var moov=Box("moov",uuid,Box("trak",Box("mdia",Box("minf",table))));
            var bytes=new byte[offset+jpeg.Length];
            ftyp.CopyTo(bytes,0); moov.CopyTo(bytes,ftyp.Length);
            int mdat=ftyp.Length+moov.Length;
            BE(bytes.Length-mdat).CopyTo(bytes,mdat); Encoding.ASCII.GetBytes("mdat").CopyTo(bytes,mdat+4);
            jpeg.CopyTo(bytes,offset);
            return bytes;
        }
        internal static byte[] Sample(string ext)
        {
            ext=ext.ToLowerInvariant();
            return ext==".cr3"?Cr3(false):new RawPreviewTests(ext).data;
        }

        static void Reject(string path,byte[] bad)
        {
            File.WriteAllBytes(path,bad);
            try { Preview.Decode(path,48); }
            catch(InvalidDataException) { return; }
            throw new Exception("Invalid RAW preview accepted: "+path);
        }
        internal static void Check()
        {
            foreach(var ext in new[]{".NEF",".Cr2",".raw",".ARW",".sr2",".SrF",".DNG",".CR3"})
            {
                string path=Path.Combine("build",Guid.NewGuid().ToString("N")+ext);
                try
                {
                    var bytes=ext==".CR3"?Cr3(true):Sample(ext);
                    File.WriteAllBytes(path,bytes);
                    var full=Preview.Decode(path,0);
                    var small=Preview.Decode(path,48);
                    var info=Preview.Metadata(path);
                    if(!full.IsFrozen || full.PixelWidth!=64 || full.PixelHeight!=96 ||
                        !small.IsFrozen || small.PixelWidth!=32 || small.PixelHeight!=48 ||
                        info.PreviewWidth!=64 || info.PreviewHeight!=96)
                        throw new Exception(ext+" preview selection, orientation or scaling");
                    if(info.Camera!="Camera X") throw new Exception(ext+" camera model");
                    if(ext==".CR3")
                    {
                        if(!bytes.SequenceEqual(File.ReadAllBytes(path))) throw new Exception("CR3 original changed");
                        // A broken 64-bit offset must leave the small thumbnail available.
                        int marker=Encoding.ASCII.GetString(bytes,0,4096).IndexOf("co64",StringComparison.Ordinal);
                        bytes[marker+12]=0xff;
                        using(var stream=new MemoryStream(bytes))
                        {
                            var fallback=RawPreview.Read(stream);
                            if(fallback.Start<=0 || fallback.Start>=4096 || fallback.Orientation!=6)
                                throw new Exception("CR3 thumbnail fallback");
                        }
                        continue;
                    }
                    if(info.Lens!="Lens 50" || info.IsoValue!=800 ||
                        info.Shutter!="1/500 с" || info.Aperture!="f/3.5" || info.Focal!="50 мм" ||
                        info.Date!="28.12.2026 14:25:00") throw new Exception(ext+" TIFF metadata");
                    if(!bytes.SequenceEqual(File.ReadAllBytes(path))) throw new Exception(ext+" original changed");
                    if(ext==".DNG") continue; // Missing previews can route to an installed RAW codec.
                    if(ext==".raw")
                    {
                        // Non-TIFF container with a JPEG signature split across two search blocks.
                        File.WriteAllBytes(path,new byte[65535].Concat(PreviewTests.Jpeg(6)).ToArray());
                        var picture=DisplayFrame.Load(new Frame { FilePath=path });
                        if(picture.Image==null || picture.Image.PixelWidth!=64 || picture.Info.IsoValue!=160)
                            throw new Exception("Unindexed JPEG or embedded EXIF in RAW");
                    }
                    Reject(path,bytes.Take(Start).ToArray());
                    bytes[Start]=0;
                    if(ext==".Cr2" || ext==".raw") Reject(path,bytes);
                    else
                    {
                        File.WriteAllBytes(path,bytes);
                        if(Preview.Decode(path,0).PixelHeight!=12) throw new Exception(ext+" thumbnail fallback");
                    }
                }
                finally { File.Delete(path); }
            }
            Console.WriteLine("RAW previews OK: NEF, CR2, CR3, DNG, Panasonic RAW, Sony ARW/SR2/SRF, EXIF and invalid previews.");
        }
    }
}
