using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RawDesk
{
    internal static class EditedImageTests
    {
        static void Check(bool success,string detail)
        {
            if(!success) throw new Exception("Save image: "+detail);
        }

        static Frame FileFrame(string path)
        {
            var file=new FileInfo(path);
            return new Frame { FilePath=path,Length=file.Length,WriteUtcTicks=file.LastWriteTimeUtc.Ticks };
        }

        static void Refuse(Frame frame,Crop crop)
        {
            var bytes=File.ReadAllBytes(frame.FilePath);
            bool failed=false;
            try { EditedImage.Save(frame,crop,true); }
            catch(IOException) { failed=true; }
            catch(InvalidDataException) { failed=true; }
            catch(NotSupportedException) { failed=true; }
            catch(UnauthorizedAccessException) { failed=true; }
            Check(failed && File.ReadAllBytes(frame.FilePath).SequenceEqual(bytes),"Unsafe replacement "+frame.Name);
        }

        static void Jpeg(string dir)
        {
            string path=Path.Combine(dir,"Вид.JpEg");
            var input=PreviewTests.Jpeg(6,3072,2048);
            File.WriteAllBytes(path,input);
            File.WriteAllText(Path.Combine(dir,"Вид-1.JpEg"),"existing");
            Directory.CreateDirectory(Path.Combine(dir,"Вид-2.JpEg"));
            var frame=FileFrame(path);
            var crop=new Crop { Width=.5,Perspective=new Perspective { Vertical=15 } };
            string next=EditedImage.NextPath(frame);
            Check(next==Path.Combine(dir,"Вид-3.JpEg") && EditedImage.CanReplace(frame,crop),"JPEG options");
            var copy=Task.Run(()=>EditedImage.Save(frame,crop,false)).Result;
            Check(copy==next && File.ReadAllBytes(path).SequenceEqual(input) &&
                File.ReadAllText(Path.Combine(dir,"Вид-1.JpEg"))=="existing","Copy changed the original or a neighbour");
            var photo=Preview.Metadata(copy);
            Check(photo.PreviewWidth==1024 && photo.PreviewHeight==3072 && photo.Camera=="X-T30 II" &&
                photo.IsoValue==160,"Full-size JPEG, EXIF or orientation");
            Check(EditedImage.Save(frame,crop,true)==path && File.ReadAllBytes(copy).SequenceEqual(File.ReadAllBytes(path)),
                "Different copy and replacement");
            Refuse(frame,crop); // Stale record of a full-size original.
            frame=FileFrame(path);
            File.SetLastWriteTimeUtc(path,DateTime.UtcNow.AddMinutes(-3));
            Check(!EditedImage.CanReplace(frame,crop),"Stale timestamp");
            Refuse(frame,crop);
            frame=FileFrame(path);
            Refuse(frame,new Crop { Angle=double.NaN }); // Rendering failed after creating the temporary file.
            File.SetAttributes(path,FileAttributes.ReadOnly);
            try { Check(!EditedImage.CanReplace(frame,crop),"Read-only file"); Refuse(frame,crop); }
            finally { File.SetAttributes(path,FileAttributes.Normal); }
            string mismatch=Path.Combine(dir,"wrong.png");
            File.WriteAllBytes(mismatch,input);
            Refuse(FileFrame(mismatch),crop);
            using(var tail=File.Open(path,FileMode.Append)) tail.WriteByte(42);
            Refuse(FileFrame(path),crop); // Do not discard extra content after the JPEG.
        }

        static byte[] App2(byte[] jpeg,byte[] payload)
        {
            int length=payload.Length+2;
            var header=new byte[]{0xff,0xd8,0xff,0xe2,(byte)(length>>8),(byte)length};
            return header.Concat(payload).Concat(jpeg.Skip(2)).ToArray();
        }

        static void MultiPicture(string dir)
        {
            var first=PreviewTests.Jpeg(1);
            var second=PreviewTests.Jpeg(1,48,32);
            var crop=new Crop { Width=.5 };
            foreach(var input in new[]{
                App2(first,new byte[]{77,80,70,0}), // MPF index without appended bytes
                App2(first,second),                 // Embedded secondary picture
                first.Concat(second).ToArray(),     // Concatenated JPEGs, both ending in FF D9
                first.Concat(new byte[]{1,2,3,0xff,0xd9}).ToArray() })
            {
                string path=Path.Combine(dir,"Multiple.jpg");
                File.WriteAllBytes(path,input);
                var frame=FileFrame(path);
                Check(!EditedImage.CanReplace(frame,crop),"Secondary JPEG content at risk");
                Refuse(frame,crop);
                string copy=EditedImage.Save(frame,crop,false);
                Check(Preview.Decode(copy,0).PixelWidth==48 && File.ReadAllBytes(path).SequenceEqual(input),
                    "Primary JPEG copy failed or changed the original");
            }

            // A thumbnail has its own FF D9 inside APP1. A normal ICC profile
            // also uses APP2. Neither makes a single photograph multi-picture.
            using(var stream=new MemoryStream(first))
            {
                var source=new JpegBitmapDecoder(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad).Frames[0];
                var thumb=new TransformedBitmap(source,new ScaleTransform(.25,.25));
                var profiles=new System.Collections.ObjectModel.ReadOnlyCollection<ColorContext>(
                    new[]{new ColorContext(PixelFormats.Bgr24)});
                var encoder=new JpegBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(source,thumb,(BitmapMetadata)source.Metadata,profiles));
                string path=Path.Combine(dir,"Single.jpg");
                using(var output=File.Create(path)) encoder.Save(output);
                Check(EditedImage.CanReplace(FileFrame(path),crop),"EXIF thumbnail or ICC blocked normal JPEG");
            }
        }

        static Frame Encode(string path,BitmapEncoder encoder,BitmapSource image,int pages=1)
        {
            for(int i=0;i<pages;i++) encoder.Frames.Add(BitmapFrame.Create(image));
            using(var file=File.Create(path)) encoder.Save(file);
            return FileFrame(path);
        }

        static void Raster(string dir)
        {
            var opaque=BitmapSource.Create(80,48,96,96,PixelFormats.Bgr24,null,new byte[80*48*3],80*3);
            var alpha=BitmapSource.Create(80,48,96,96,PixelFormats.Bgra32,null,new byte[80*48*4],80*4);
            var crop=new Crop { Turns=1,Width=.5,Perspective=new Perspective { Rotate=-4 } };
            foreach(var frame in new[]{
                Encode(Path.Combine(dir,"A.PnG"),new PngBitmapEncoder(),alpha),
                Encode(Path.Combine(dir,"B.BMP"),new BmpBitmapEncoder(),opaque),
                Encode(Path.Combine(dir,"C.tIfF"),new TiffBitmapEncoder(),opaque) })
            {
                var input=File.ReadAllBytes(frame.FilePath);
                string copy=EditedImage.Save(frame,crop,false);
                Check(copy==Path.Combine(dir,frame.Stem+"-1"+Path.GetExtension(frame.Name)) &&
                    File.ReadAllBytes(frame.FilePath).SequenceEqual(input),"Wrong output name or changed source");
                Check(EditedImage.CanReplace(frame,crop),"Unexpected copy-only format "+frame.Name);
                EditedImage.Save(frame,crop,true);
                var result=Preview.DecodeForEdit(frame.FilePath);
                Check(result.PixelWidth==24 && result.PixelHeight==80,"Raster dimensions "+frame.Name);
                if(frame.Kind=="PNG") Check(CropRenderer.HasAlpha(result),"Lost PNG alpha");
            }
            var multi=Encode(Path.Combine(dir,"Pages.tif"),new TiffBitmapEncoder(),opaque,2);
            Check(!EditedImage.CanReplace(multi,crop),"Multi-page TIFF replacement offered");
            Refuse(multi,crop);
            Check(Preview.DecodeForEdit(EditedImage.Save(multi,crop,false)).PixelWidth==24,"First TIFF page copy");
            // A valid APNG animation-control chunk immediately after IHDR.
            byte[] control={0,0,0,8,97,99,84,76,0,0,0,2,0,0,0,0,243,141,147,112};
            var png=File.ReadAllBytes(Path.Combine(dir,"A.PnG"));
            string animated=Path.Combine(dir,"Animated.png");
            File.WriteAllBytes(animated,png.Take(33).Concat(control).Concat(png.Skip(33)).ToArray());
            Check(!EditedImage.CanReplace(FileFrame(animated),crop),"Animation stripped on replacement");
            var metadata=new BitmapMetadata("tiff");
            metadata.SetQuery("/ifd/{ushort=274}",(ushort)6);
            metadata.SetQuery("/ifd/{ushort=272}","Sample");
            metadata.SetQuery("/ifd/exif/{ushort=34855}",(ushort)800);
            string tiff=Path.Combine(dir,"Portrait.tif");
            var encoder=new TiffBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(opaque,null,metadata,null));
            using(var stream=File.Create(tiff)) encoder.Save(stream);
            EditedImage.Save(FileFrame(tiff),new Crop { Width=.5 },true);
            var info=Preview.Metadata(tiff);
            Check(info.PreviewWidth==24 && info.PreviewHeight==80 && info.Camera=="Sample" && info.IsoValue==800,
                "TIFF EXIF or double orientation");
            var gray=BitmapSource.Create(80,48,96,96,PixelFormats.Gray16,null,new ushort[80*48],160);
            var deep=Encode(Path.Combine(dir,"Gray.png"),new PngBitmapEncoder(),gray);
            Check(!EditedImage.CanReplace(deep,crop),"Destructive bit depth conversion offered");
            Refuse(deep,crop);
            Check(Preview.DecodeForEdit(EditedImage.Save(deep,crop,false)).PixelWidth==24,"16-bit copy");
            EditedImage.Save(deep,new Crop { Width=.5 },true);
            Check(Preview.DecodeForEdit(deep.FilePath).Format==PixelFormats.Gray16,"Simple crop lost 16-bit data");
        }

        static void Raw(string dir)
        {
            var crop=new Crop { Width=.5 };
            string path=Path.Combine(dir,"Pair.NEF");
            var nef=RawPreviewTests.Sample(".NEF");
            File.WriteAllBytes(path,nef);
            var raw=FileFrame(path);
            Check(!EditedImage.CanReplace(raw,crop),"RAW replacement offered");
            Refuse(raw,crop);
            string copy=EditedImage.Save(raw,crop,false);
            var result=Preview.Decode(copy,0);
            Check(copy==Path.Combine(dir,"Pair-1.jpg") && result.PixelWidth==32 && result.PixelHeight==96 &&
                File.ReadAllBytes(path).SequenceEqual(nef),"RAW preview, EXIF orientation or filename");
            path=Path.Combine(dir,"Fuji.RAF");
            File.WriteAllBytes(path,PreviewTests.Raf(PreviewTests.Jpeg(1)));
            var raf=FileFrame(path);
            Refuse(raf,crop);
            try { EditedImage.Save(raf,crop,false); }
            catch(NotSupportedException) { return; }
            throw new Exception("RAF bypassed camera development");
        }

        internal static void Run()
        {
            var dir=Directory.CreateDirectory(Path.Combine("build","image-save-"+Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                Jpeg(dir); MultiPicture(dir); Raster(dir); Raw(dir);
                Check(Directory.GetFiles(dir,"*.tmp").Length==0,"Left temporary files");
                Console.WriteLine("Image saving OK: numbered files, replace, metadata, colour depth, RAW and safety checks.");
            }
            finally { TestSuite.DeleteTestDirectory(dir); }
        }
    }
}
