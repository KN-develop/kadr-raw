using System;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RawDesk
{
    internal static class RasterTests
    {
        static void Check(bool success,string detail)
        {
            if(!success) throw new Exception("Raster: "+detail);
        }

        static void Save(string path,BitmapEncoder encoder,BitmapSource image,BitmapMetadata metadata=null)
        {
            encoder.Frames.Add(BitmapFrame.Create(image,null,metadata,null));
            using(var output=File.Create(path)) encoder.Save(output);
        }

        static void Alpha(BitmapSource image)
        {
            // Transparent blue beside opaque red must not leave a blue halo.
            int stride=image.PixelWidth*4;
            var bytes=new byte[stride*image.PixelHeight];
            new FormatConvertedBitmap(image,PixelFormats.Bgra32,null,0).CopyPixels(bytes,stride,0);
            bool clear=false,opaque=false,translucent=false;
            for(int i=0;i<bytes.Length;i+=4)
            {
                int alpha=bytes[i+3];
                if(alpha==0) clear=true;
                else if(alpha==255) opaque=true;
                else
                {
                    translucent=true;
                    Check(bytes[i]==0 && bytes[i+2]>=250,"colour from an invisible pixel");
                }
            }
            Check(clear && translucent && opaque,"alpha lost");
        }

        static void Png(string path)
        {
            var data=new byte[96*64*4];
            for(int i=0;i<96*64;i++)
            {
                int x=i%96;
                data[4*i+(x<48?0:2)]=255;
                data[4*i+3]=(byte)(x<48?0:x<64?255:128);
            }
            Save(path,new PngBitmapEncoder(),BitmapSource.Create(96,64,96,96,PixelFormats.Bgra32,null,data,96*4));
            var source=Preview.DecodeForEdit(path);
            Alpha(source);
            Alpha(Preview.Decode(path,0));
            Alpha(Preview.Decode(path,48));
            Alpha(CropRenderer.Apply(source,new Crop { Turns=1,FlipX=true,Top=.125,Height=.75 }));
            var crop=new Crop { Left=.125,Top=.125,Width=.75,Height=.75,Angle=6,
                Perspective=new Perspective { Vertical=12, Rotate=-2 } };
            var warped=CropRenderer.Apply(source,crop);
            Check(warped.IsFrozen && warped.PixelWidth==72 && warped.PixelHeight==48,"warped PNG size");
            Alpha(warped);
            Save(path,new PngBitmapEncoder(),warped);
            Alpha(Preview.DecodeForEdit(path));

            var palette=new BitmapPalette(new[]{Color.FromArgb(0,0,0,255),Colors.Red,Color.FromArgb(128,255,0,0)});
            var indexes=Enumerable.Range(0,96*64).Select(i=>(byte)(i%96<48?0:i%96<64?1:2)).ToArray();
            var indexed=BitmapSource.Create(96,64,96,96,PixelFormats.Indexed8,palette,indexes,96);
            Alpha(CropRenderer.Apply(indexed,crop));
        }

        static void Tiff(string path)
        {
            var metadata=new BitmapMetadata("tiff");
            metadata.SetQuery("/ifd/{ushort=274}",(ushort)6);
            metadata.SetQuery("/ifd/{ushort=272}","Test camera");
            metadata.SetQuery("/ifd/exif/{ushort=34855}",(ushort)800);
            var image=BitmapSource.Create(96,64,96,96,PixelFormats.Bgr24,null,new byte[96*64*3],96*3);
            Save(path,new TiffBitmapEncoder(),image,metadata);
            var info=Preview.Metadata(path);
            Check(info.Width==64 && info.Height==96 && info.PreviewWidth==64 && info.PreviewHeight==96 &&
                info.Camera=="Test camera" && info.IsoValue==800,"TIFF IFD0, EXIF or orientation");
            Check(Preview.Decode(path,0).PixelHeight==96 && Preview.DecodeForEdit(path).PixelWidth==64,
                "TIFF orientation not applied to full image");
        }

        internal static void Run()
        {
            string dir=Directory.CreateDirectory(Path.Combine("build","raster-"+Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                Png(Path.Combine(dir,"Pair.PnG"));
                Tiff(Path.Combine(dir,"Pair.TiF"));
                Tiff(Path.Combine(dir,"Pair.tiff"));
                var img=BitmapSource.Create(96,64,96,96,PixelFormats.Bgr24,null,new byte[96*64*3],96*3);
                Save(Path.Combine(dir,"Pair.BMP"),new BmpBitmapEncoder(),img);
                var files=Frame.List(dir,null);
                Check(files.Count==4 && files.All(f=>f.IsRaster && !f.IsJpeg && !f.IsRaw),"file type selection");
                foreach(var file in files)
                {
                    Check(file.PreviewTitle==(file.Kind=="TIF"?"TIFF":file.Kind),"preview title");
                    var small=Preview.Thumbnail(file,24);
                    Check(small.IsFrozen && Math.Max(small.PixelWidth,small.PixelHeight)==24,"thumbnail "+file.Name);
                }
                var raw=new Frame { FilePath=Path.Combine(dir,"Pair.RAF") };
                var jpg=new Frame { FilePath=Path.Combine(dir,"Pair.JPG") };
                var ordered=Frame.Ordered(files.Concat(new[]{raw,jpg})).ToArray();
                Check(ordered.Length==6 && files.All(f=>f.PairRaw==null) && raw.LinkedJpegs.SequenceEqual(new[]{jpg}),
                    "non-JPEG files were linked to the RAW");
                var deep=BitmapSource.Create(8,4,96,96,PixelFormats.Gray16,null,new ushort[32],16);
                foreach(var ext in new[]{"png","tiff"})
                {
                    string path=Path.Combine(dir,"depth."+ext);
                    Save(path,ext=="png"?(BitmapEncoder)new PngBitmapEncoder():new TiffBitmapEncoder(),deep);
                    Check(Preview.DecodeForEdit(path).Format==PixelFormats.Gray16,"full resolution depth "+ext);
                }
                Console.WriteLine("Raster OK: PNG transparency, BMP, TIFF EXIF, depth, thumbnails and pairing.");
            }
            finally { TestSuite.DeleteTestDirectory(dir); }
        }
    }
}
