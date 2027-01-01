using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RawDesk
{
    // Saving a local edit is separate from developing a RAF through the camera.
    internal static class EditedImage
    {
        enum Format { Jpeg, Png, Bmp, Tiff }

        static Format Output(Frame frame,bool allowRafPreview=false)
        {
            if(frame.IsJpeg || (frame.IsRaw && (!frame.IsRaf || allowRafPreview))) return Format.Jpeg;
            switch(frame.Kind)
            {
                case "PNG": return Format.Png;
                case "BMP": return Format.Bmp;
                case "TIF": case "TIFF": return Format.Tiff;
                default: throw new NotSupportedException(L.T("Этот формат нельзя сохранить как обычное изображение."));
            }
        }

        static bool Taken(string path) { return File.Exists(path) || Directory.Exists(path); }
        static string NextPath(Frame frame,ref int number)
        {
            string path=Path.GetFullPath(frame.FilePath);
            string stem=Path.Combine(Path.GetDirectoryName(path),Path.GetFileNameWithoutExtension(path));
            string extension=frame.IsRaw?".jpg":Path.GetExtension(path);
            string next;
            do { next=stem+"-"+(++number).ToString(CultureInfo.InvariantCulture)+extension; } while(Taken(next));
            return next;
        }
        internal static string NextPath(Frame frame,bool allowRafPreview=false)
        {
            Output(frame,allowRafPreview);
            int number=0;
            return NextPath(frame,ref number);
        }

        static string Unsafe { get { return L.T("Заменить оригинал без потери данных нельзя. Сохраните копию."); } }
        static string Invalid { get { return L.T("Не удалось проверить сохранённое изображение."); } }

        static void CheckSource(Frame frame,bool replace)
        {
            var file=new FileInfo(frame.FilePath);
            if(!file.Exists || file.Length!=frame.Length || file.LastWriteTimeUtc.Ticks!=frame.WriteUtcTicks)
                throw new IOException(L.F("Файл изменился или недоступен. Откройте папку заново.   ·   {0}",frame.Name));
            if(replace && (frame.IsRaw || (file.Attributes & (FileAttributes.ReadOnly|FileAttributes.ReparsePoint|FileAttributes.Encrypted))!=0))
                throw new NotSupportedException(Unsafe);
        }

        static BitmapDecoder Open(Stream file,Format format)
        {
            var decoder=BitmapDecoder.Create(file,BitmapCreateOptions.PreservePixelFormat |
                BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.None);
            if(!(format==Format.Jpeg && decoder is JpegBitmapDecoder ||
                 format==Format.Png && decoder is PngBitmapDecoder ||
                 format==Format.Bmp && decoder is BmpBitmapDecoder ||
                 format==Format.Tiff && decoder is TiffBitmapDecoder))
                throw new InvalidDataException(L.T("Формат изображения не соответствует расширению файла."));
            var frame=decoder.Frames[0];
            if((long)frame.PixelWidth*frame.PixelHeight>160000000)
                throw new InvalidDataException(L.T("Недопустимый размер изображения."));
            return decoder;
        }

        static bool HighDepth(PixelFormat format)
        {
            return format.BitsPerPixel>32 || format==PixelFormats.Gray16 ||
                format==PixelFormats.Gray32Float || format==PixelFormats.Bgr101010;
        }

        // Scan compressed bytes in blocks. FF 00 encodes a literal FF, and
        // restart markers belong to the same scan even across a block boundary.
        static int ScanMarker(Stream input,byte[] buffer)
        {
            bool prefix=false;
            int count;
            while((count=input.Read(buffer,0,buffer.Length))!=0)
            {
                for(int i=0;i<count;i++)
                {
                    int code=buffer[i];
                    if(code==0xff) { prefix=true; continue; }
                    if(!prefix) continue;
                    prefix=false;
                    if(code==0 || (code>=0xd0 && code<=0xd7)) continue;
                    input.Position-=count-i-1;
                    return code;
                }
            }
            return -1;
        }

        static bool SingleJpeg(Stream input)
        {
            input.Position=0;
            if(input.ReadByte()!=0xff || input.ReadByte()!=0xd8) return false;
            long end=input.Length;
            var buffer=new byte[65536];
            bool scan=false,hasScan=false;
            while(input.Position<end)
            {
                int marker;
                if(scan) marker=ScanMarker(input,buffer);
                else
                {
                    if(input.ReadByte()!=0xff) return false;
                    do { marker=input.ReadByte(); } while(marker==0xff);
                }
                if(marker<=0 || marker==0xd8) return false;
                // Only the first real EOI counts. A second JPEG, gain map or
                // movie following it would be discarded by the JPEG encoder.
                if(marker==0xd9) return hasScan && input.Position==end;
                if(marker==1) continue; // TEM, no length.
                int high=input.ReadByte(),low=input.ReadByte();
                int payload=(high<<8)+low-2;
                long next=input.Position+payload;
                if(low<0 || payload<0 || next>end) return false;
                // Skip length-delimited metadata (including EXIF thumbnails).
                // An APP2 MPF index identifies a multi-picture file even when
                // the installed decoder only reports its primary photograph.
                if(marker==0xe2 && payload>=2)
                {
                    int a=input.ReadByte(),b=input.ReadByte();
                    if(a==0xff && b==0xd8) return false;
                    if(payload>=4 && a=='M' && b=='P' && input.ReadByte()=='F' && input.ReadByte()==0) return false;
                }
                input.Position=next;
                if(marker==0xda) scan=hasScan=true; // SOS, possibly another progressive scan.
                else if(marker!=0xdc) scan=false; // DNL may interrupt a scan.
            }
            return false;
        }

        static bool SingleImage(Stream input,BitmapDecoder decoder)
        {
            if(decoder.Frames.Count!=1) return false;
            long position=input.Position;
            try
            {
                if(decoder is JpegBitmapDecoder) return SingleJpeg(input);
                if(!(decoder is PngBitmapDecoder)) return true;
                // WIC can expose an APNG as one frame. Check for the animation
                // control chunk before the first image data chunk.
                input.Position=8;
                using(var reader=new BinaryReader(input,System.Text.Encoding.UTF8,true))
                {
                    while(input.Position+12<=input.Length)
                    {
                        int size=System.Net.IPAddress.NetworkToHostOrder(reader.ReadInt32());
                        int type=System.Net.IPAddress.NetworkToHostOrder(reader.ReadInt32());
                        if(size<0 || input.Position+size+4>input.Length || type==0x6163544c) return false; // acTL
                        if(type==0x49444154) return true; // IDAT
                        input.Position+=size+4L;
                    }
                }
                return false;
            }
            finally { input.Position=position; }
        }

        static bool SafeToReplace(Stream input,BitmapDecoder decoder,Crop crop)
        {
            if(!SingleImage(input,decoder)) return false;
            var source=decoder.Frames[0];
            if(source.Format==PixelFormats.Cmyk32 || (decoder is BmpBitmapDecoder && CropRenderer.HasAlpha(source))) return false;
            if(HighDepth(source.Format) && (crop.Angle!=0 || !crop.Perspective.IsIdentity || crop.Edits.ChangesPixels)) return false;
            if(decoder is TiffBitmapDecoder)
            {
                // Sub-IFDs, DNG tags and Photoshop layers may contain other images
                // even if WIC reports just one page.
                var meta=source.Metadata as BitmapMetadata;
                if(meta!=null && (meta.ContainsQuery("/ifd/{ushort=330}") || meta.ContainsQuery("/ifd/{ushort=50706}") ||
                    meta.ContainsQuery("/ifd/{ushort=37724}"))) return false;
            }
            return true;
        }

        internal static bool CanReplace(Frame frame,Crop crop)
        {
            if(frame.IsRaw) return false;
            try
            {
                CheckSource(frame,true);
                using(var file=File.OpenRead(frame.FilePath))
                    return SafeToReplace(file,Open(file,Output(frame)),crop);
            }
            catch(Exception) { return false; } // Save independently rechecks the actual file.
        }

        static void WriteJpeg(Stream input,Stream output,BitmapFrame original,Crop crop,out int width,out int height)
        {
            int orientation=Preview.Orientation(original);
            bool swap=(orientation>=5 && orientation<=8)!=(crop.Turns%2!=0);
            width=Math.Max(1,(int)Math.Round((swap?original.PixelHeight:original.PixelWidth)*crop.Width,MidpointRounding.AwayFromZero));
            height=Math.Max(1,(int)Math.Round((swap?original.PixelWidth:original.PixelHeight)*crop.Height,MidpointRounding.AwayFromZero));
            input.Position=0;
            byte[] bytes;
            using(var reader=new BinaryReader(input,System.Text.Encoding.UTF8,true))
                bytes=reader.ReadBytes(checked((int)input.Length));
            if(bytes.Length!=input.Length) throw new EndOfStreamException();
            var jpeg=CropRenderer.Jpeg(bytes,crop);
            output.Write(jpeg,0,jpeg.Length);
        }

        static BitmapMetadata TiffTags(BitmapFrame original,int width,int height)
        {
            var source=original.Metadata as BitmapMetadata;
            if(source==null) return null;
            source=source.Clone();
            var metadata=new BitmapMetadata("tiff");
            // Preserve camera, author, copyright and capture details without
            // copying the old TIFF's strip offsets, orientation or thumbnail.
            foreach(string query in new[]{"/ifd/{ushort=271}","/ifd/{ushort=272}","/ifd/{ushort=306}",
                "/ifd/{ushort=315}","/ifd/{ushort=33432}","/ifd/exif","/ifd/gps"})
            {
                object value=source.GetQuery(query);
                if(value!=null) metadata.SetQuery(query,value);
            }
            metadata.SetQuery("/ifd/{ushort=274}",(ushort)1);
            if(metadata.ContainsQuery("/ifd/exif"))
            {
                metadata.SetQuery("/ifd/exif/{ushort=40962}",(uint)width);
                metadata.SetQuery("/ifd/exif/{ushort=40963}",(uint)height);
            }
            return metadata;
        }

        static void WriteImage(Stream output,Frame frame,Format format,BitmapFrame original,Crop crop,out int width,out int height)
        {
            var source=frame.IsRaw?Preview.Decode(frame.FilePath,0):Preview.DecodeForEdit(frame.FilePath);
            var image=CropRenderer.Apply(source,crop);
            width=image.PixelWidth; height=image.PixelHeight;
            BitmapEncoder encoder;
            switch(format)
            {
                case Format.Png: encoder=new PngBitmapEncoder(); break;
                case Format.Bmp: encoder=new BmpBitmapEncoder(); break;
                case Format.Tiff: encoder=new TiffBitmapEncoder { Compression=TiffCompressOption.Zip }; break;
                default: encoder=new JpegBitmapEncoder { QualityLevel=97 }; break;
            }
            var metadata=format==Format.Tiff?TiffTags(original,width,height):null;
            var profiles=original==null || format==Format.Bmp || (original.Format!=image.Format &&
                (original.Format==PixelFormats.Cmyk32 || original.Format==PixelFormats.Gray8 ||
                 original.Format==PixelFormats.Gray16))?null:original.ColorContexts;
            encoder.Frames.Add(BitmapFrame.Create(image,null,metadata,profiles));
            encoder.Save(output);
        }

        static void Verify(Stream file,Format format,int width,int height,BitmapFrame replacing)
        {
            file.Position=0;
            var decoder=Open(file,format);
            var image=decoder.Frames[0];
            if(!SingleImage(file,decoder) || image.PixelWidth!=width || image.PixelHeight!=height)
                throw new InvalidDataException(Invalid);
            if(replacing!=null && ((HighDepth(replacing.Format) && replacing.Format!=image.Format) ||
                (CropRenderer.HasAlpha(replacing) && !CropRenderer.HasAlpha(image)))) throw new NotSupportedException(Unsafe);
            // Decode every row before publication, not just the WIC header.
            int stride=checked((width*image.Format.BitsPerPixel+7)/8);
            int rows=Math.Min(height,Math.Max(1,1048576/stride));
            var buffer=new byte[checked(stride*rows)];
            for(int y=0;y<height;y+=rows)
                image.CopyPixels(new Int32Rect(0,y,width,Math.Min(rows,height-y)),buffer,stride,0);
        }

        internal static string Save(Frame frame,Crop crop,bool replace,bool allowRafPreview=false)
        {
            var format=Output(frame,allowRafPreview);
            if(crop==null) throw new ArgumentNullException("crop");
            string path=Path.GetFullPath(frame.FilePath);
            string temporary=Path.Combine(Path.GetDirectoryName(path),Guid.NewGuid().ToString("N")+".tmp");
            bool created=false;
            try
            {
                CheckSource(frame,replace);
                using(var input=File.OpenRead(path))
                {
                    var decoder=frame.IsRaw?null:Open(input,format);
                    if(replace && !SafeToReplace(input,decoder,crop)) throw new NotSupportedException(Unsafe);
                    var original=decoder==null?null:decoder.Frames[0];
                    using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))
                    {
                        created=true;
                        int w,h;
                        if(frame.IsJpeg) WriteJpeg(input,output,original,crop,out w,out h);
                        else WriteImage(output,frame,format,original,crop,out w,out h);
                        output.Flush(true);
                        Verify(output,format,w,h,replace?original:null);
                    }
                }
                CheckSource(frame,replace);
                if(replace)
                {
                    File.Replace(temporary,path,null,true);
                    created=false;
                    return path;
                }
                int number=0;
                for(;;)
                {
                    string copy=NextPath(frame,ref number);
                    try { File.Move(temporary,copy); created=false; return copy; }
                    catch(IOException) { if(!Taken(copy)) throw; }
                }
            }
            finally { if(created) File.Delete(temporary); }
        }
    }
}
