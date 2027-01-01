using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RawDesk
{
    internal sealed class PhotoInfo
    {
        public string Camera { get; set; }
        public string Lens { get; set; }
        public string Aperture { get; set; }
        // Cached frames can outlive a language change. Add units only for display.
        internal string ShutterValue, FocalValue;
        internal DateTime? TakenAt;
        public string Shutter { get { return ShutterValue == null ? "" : L.F("{0} с", ShutterValue); } }
        public string Focal { get { return FocalValue == null ? "" : L.F("{0} мм", FocalValue); } }
        public string Iso { get; set; }
        public int IsoValue { get; set; }
        public string Date
        {
            get { return TakenAt.HasValue ? TakenAt.Value.ToString(L.T("dd.MM.yyyy HH:mm:ss"), CultureInfo.InvariantCulture) : ""; }
        }
        public int Width, Height;
        public string Dimensions { get { return Width>0 && Height>0 ? Width+" × "+Height : ""; } }
        public int PreviewWidth { get; set; }
        public int PreviewHeight { get; set; }
        public Recipe AsShot = new Recipe();

        public PhotoInfo()
        {
            Camera = Lens = Aperture = Iso = "";
        }
    }

    internal static class Preview
    {
        private const string Ifd = "/app1/ifd/";
        private const string Exif = Ifd + "exif/";
        const BitmapCreateOptions Native = BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        internal static BitmapSource Thumbnail(Frame frame, int edge, string path = null, BitmapSource proof = null,
            Action<Crop> onCrop = null)
        {
            Crop crop = null;
            try { crop = CropStore.Read(frame); }
            catch { } // A stale or damaged crop must not hide a readable photo.
            if(crop!=null && onCrop!=null) onCrop(crop);
            if (crop != null && crop.IsEmpty) crop = null;
            BitmapSource source;
            if (proof == null) source = Decode(path ?? frame.FilePath, edge, null, crop);
            else
            {
                // The viewer's proof already has its EXIF orientation applied.
                int width = proof.PixelWidth, height = proof.PixelHeight;
                double scale = (double)ThumbnailEdge(edge, width, height, 1, crop) / Math.Max(width, height);
                source = scale >= 1 ? proof : new TransformedBitmap(proof, new ScaleTransform(scale, scale));
            }
            BitmapSource image;
            try { image = CropRenderer.Apply(source, crop); }
            catch { return Decode(path ?? frame.FilePath, edge); }
            if (proof == null && !(image is CroppedBitmap)) return image;
            // Detach the pixels from the full-size source. Constructing a WriteableBitmap
            // from a proof being displayed can deadlock with WPF's render thread.
            int stride = (image.PixelWidth * image.Format.BitsPerPixel + 7) / 8;
            var pixels = new byte[stride * image.PixelHeight];
            image.CopyPixels(pixels, stride, 0);
            var copy = BitmapSource.Create(image.PixelWidth, image.PixelHeight, image.DpiX, image.DpiY,
                image.Format, image.Palette, pixels, stride);
            copy.Freeze();
            return copy;
        }

        static int ThumbnailEdge(int edge, int width, int height, int orientation, Crop crop)
        {
            if (crop == null) return edge;
            // Target the long edge of the crop, bounded by the viewer's decode size.
            bool swap = (orientation >= 5 && orientation <= 8) != (crop.Turns % 2 != 0);
            double x = swap ? crop.Height : crop.Width;
            double y = swap ? crop.Width : crop.Height;
            double scale = Math.Min(Math.Ceiling(edge / x) / width, Math.Ceiling(edge / y) / height);
            return (int)Math.Min(2560, Math.Ceiling(scale * Math.Max(width, height)));
        }

        // maxEdge == 0 requests the full resolution of the chosen preview.
        public static BitmapSource Decode(string path, int maxEdge, PhotoInfo info = null)
        {
            return Decode(path, maxEdge, info, null);
        }

        // Save in the source colour space when the encoder will retain its profile.
        internal static BitmapSource DecodeForEdit(string path)
        {
            return Decode(path,0,null,null,true);
        }

        static BitmapSource Decode(string path, int maxEdge, PhotoInfo info, Crop scaleForCrop, bool forEdit=false)
        {
            if (maxEdge < 0) throw new ArgumentOutOfRangeException("maxEdge");
            using (var file = Open(path))
            {
                var stream = new PreviewStream(file);
                var frame = Header(stream);
                if (info != null)
                {
                    // A RAW codec can decode the entire image just to open a frame.
                    // Reuse it for the viewer's metadata and keep optional EXIF non-fatal.
                    try { ReadMetadata(path, stream, frame, info); }
                    catch (Exception e) { if (!IsMetadataError(e)) throw; }
                }
                int orientation = stream.Raw.Orientation != 0 ? stream.Raw.Orientation : Orientation(frame);
                int width = frame.PixelWidth, height = frame.PixelHeight;
                maxEdge = ThumbnailEdge(maxEdge, width, height, orientation, scaleForCrop);
                if (stream.CodecExtension != null || forEdit)
                {
                    BitmapSource source = frame;
                    if (maxEdge > 0 && maxEdge < Math.Max(width, height))
                    {
                        double scale = (double)maxEdge / Math.Max(width, height);
                        source = new TransformedBitmap(frame, new ScaleTransform(scale, scale));
                    }
                    var pixels = new CachedBitmap(source, forEdit?Native:BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                    pixels.Freeze();
                    return Oriented(pixels, orientation);
                }
                if (maxEdge > 0 && maxEdge <= 320)
                {
                    // Avoid decoding a multi-megapixel image for a filmstrip cell when
                    // the embedded thumbnail has sufficient resolution and the same crop.
                    try
                    {
                        var thumb = frame.Thumbnail;
                        if (thumb != null && Math.Max(thumb.PixelWidth, thumb.PixelHeight) == maxEdge
                            && Math.Abs((double)thumb.PixelWidth * height / (thumb.PixelHeight * width) - 1) < .02)
                        {
                            var copy = new CachedBitmap(thumb, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                            copy.Freeze();
                            return Oriented(copy, orientation);
                        }
                    }
                    catch (Exception e) { if (!IsMetadataError(e)) throw; }
                }

                stream.Position = 0;
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.StreamSource = stream;
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                if (maxEdge > 0 && maxEdge < Math.Max(width, height))
                {
                    if (width >= height) bitmap.DecodePixelWidth = maxEdge;
                    else bitmap.DecodePixelHeight = maxEdge;
                }
                bitmap.EndInit();
                bitmap.Freeze();
                return Oriented(bitmap, orientation);
            }
        }

        // A group edit only needs the MakerNote, never a bitmap or the full EXIF panel.
        internal static Recipe AsShot(string path)
        {
            using(var file=Open(path)) return FujiMetadata.Read(new PreviewStream(file));
        }

        public static PhotoInfo Metadata(string path)
        {
            using (var file = Open(path))
            {
                var stream = new PreviewStream(file);
                var info = new PhotoInfo();
                ReadMetadata(path, stream, Header(stream), info);
                return info;
            }
        }

        private static void ReadMetadata(string path, PreviewStream stream, BitmapFrame frame, PhotoInfo info)
        {
            var raw = stream.Raw;
            int width = raw.Width, height = raw.Height;
            if (stream.IsRaf) stream.RawDimensions(out width, out height);
            var data = Tags(frame);
            info.Camera = raw.Model.Length != 0 ? raw.Model : Text(data, Ifd, 272);
            if (info.Camera.Length == 0) info.Camera = stream.RafModel;
            info.Lens = raw.Lens.Length != 0 ? raw.Lens : Text(data, Exif, 42036);
            double f = raw.Aperture > 0 ? raw.Aperture : Fraction(data, 33437);
            double mm = raw.Focal > 0 ? raw.Focal : Fraction(data, 37386);
            double sec = raw.Seconds > 0 ? raw.Seconds : Fraction(data, 33434);
            if (f > 0) info.Aperture = "f/" + f.ToString("0.#", Inv);
            if (mm > 0) info.FocalValue = mm.ToString("0.#", Inv);
            if (sec > 0)
                info.ShutterValue = sec <= .5 ? "1/" + (1 / sec).ToString("0.#", Inv)
                    : sec.ToString("0.##", Inv);
            int iso = raw.Iso > 0 ? raw.Iso : Number(data, Exif, 34855);
            if (iso == 65535 || iso == 0) iso = Number(data, Exif, 34867);
            if (iso > 0)
            {
                info.IsoValue = iso;
                info.Iso = "ISO " + iso.ToString(Inv);
            }
            string date = raw.Date.Length != 0 ? raw.Date : Text(data, Exif, 36867);
            if (date.Length == 0) date = Text(data, Ifd, 306);
            DateTime ts;
            if (DateTime.TryParseExact(date, "yyyy:MM:dd HH:mm:ss", Inv, DateTimeStyles.None, out ts))
                info.TakenAt = ts;
            if (width == 0 || height == 0)
            {
                width = frame.PixelWidth;
                height = frame.PixelHeight;
            }
            int orientation = raw.Orientation != 0 ? raw.Orientation : Number(data, Ifd, 274);
            bool swap = orientation >= 5 && orientation <= 8;
            // The sensor dimensions can differ from the embedded JPEG.
            info.PreviewWidth = swap ? frame.PixelHeight : frame.PixelWidth;
            info.PreviewHeight = swap ? frame.PixelWidth : frame.PixelHeight;
            info.Width = swap ? height : width;
            info.Height = swap ? width : height;
            if (stream.RasterKind==null && !Frame.CullOnly(path)) info.AsShot=FujiMetadata.Read(stream);
        }

        private static FileStream Open(string path)
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 32768);
        }

        // BitmapCacheOption.None lets us query EXIF and dimensions without loading the pixels.
        private static BitmapFrame Header(PreviewStream stream)
        {
            stream.Position = 0;
            BitmapFrame frame;
            if (stream.RasterKind=="PNG")
                frame = new PngBitmapDecoder(stream, Native, BitmapCacheOption.None).Frames[0];
            else if (stream.RasterKind=="BMP")
                frame = new BmpBitmapDecoder(stream, Native, BitmapCacheOption.None).Frames[0];
            else if (stream.RasterKind=="TIF" || stream.RasterKind=="TIFF")
                frame = new TiffBitmapDecoder(stream, Native, BitmapCacheOption.None).Frames[0];
            else if (stream.CodecExtension == null)
                frame = new JpegBitmapDecoder(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            else
            {
                // Older cameras can omit the JPEG. Only use a Windows codec that
                // actually supports this RAW format, not a generic TIFF reader.
                try
                {
                    var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
                    if (!Array.Exists(decoder.CodecInfo.FileExtensions.Split(','),
                        ext => ext.Trim().Equals(stream.CodecExtension, StringComparison.OrdinalIgnoreCase)))
                        throw new NotSupportedException();
                    frame = decoder.Frames[0];
                }
                catch (Exception e)
                {
                    if (!IsMetadataError(e)) throw;
                    throw new InvalidDataException(L.T("Нет встроенного JPEG-превью. Windows не удалось открыть этот RAW-файл."), e);
                }
            }
            long pixels = (long)frame.PixelWidth * frame.PixelHeight;
            if (pixels <= 0 || pixels > 160000000)
                throw new InvalidDataException(L.T("Недопустимый размер изображения."));
            return frame;
        }

        internal static BitmapSource Oriented(BitmapSource source, int orientation)
        {
            Matrix m;
            switch (orientation)
            {
                case 2: m = new Matrix(-1, 0, 0, 1, 0, 0); break;
                case 3: m = new Matrix(-1, 0, 0, -1, 0, 0); break;
                case 4: m = new Matrix(1, 0, 0, -1, 0, 0); break;
                case 5: m = new Matrix(0, 1, 1, 0, 0, 0); break;
                case 6: m = new Matrix(0, 1, -1, 0, 0, 0); break;
                case 7: m = new Matrix(0, -1, -1, 0, 0, 0); break;
                case 8: m = new Matrix(0, -1, 1, 0, 0, 0); break;
                default: return source;
            }
            var output = new TransformedBitmap(source, new MatrixTransform(m));
            output.Freeze();
            return output;
        }

        internal static int Orientation(BitmapFrame frame) { return Number(Tags(frame), Ifd, 274); }

        // Malformed optional metadata must not break culling of a decodable JPEG.
        private static bool IsMetadataError(Exception e)
        {
            return e is NotSupportedException || e is ArgumentException || e is InvalidOperationException
                || e is System.Runtime.InteropServices.COMException || e is FormatException || e is IOException;
        }

        private static BitmapMetadata Tags(BitmapFrame frame)
        {
            try { return frame.Metadata as BitmapMetadata; }
            catch (Exception e) { if (!IsMetadataError(e)) throw; return null; }
        }

        private static object Query(BitmapMetadata data, string dir, int tag)
        {
            if (data == null) return null;
            try
            {
                // TIFF starts directly at IFD0. Only JPEG wraps the IFD in APP1.
                if(data.Format=="tiff" || data.Format=="tif") dir=dir.Substring("/app1".Length);
                return data.GetQuery(dir + "{ushort=" + tag + "}");
            }
            catch (Exception e) { if (!IsMetadataError(e)) throw; return null; }
        }

        private static string Text(BitmapMetadata data, string dir, int tag)
        {
            return (Query(data, dir, tag) as string ?? "").Trim('\0', ' ');
        }

        private static int Number(BitmapMetadata data, string dir, int tag)
        {
            object value = Query(data, dir, tag);
            if (value is ushort) return (ushort)value;
            if (value is uint && (uint)value <= Int32.MaxValue) return (int)(uint)value;
            if (value is ushort[] && ((ushort[])value).Length != 0) return ((ushort[])value)[0];
            return 0;
        }

        private static double Fraction(BitmapMetadata data, int tag)
        {
            object value = Query(data, Exif, tag);
            if (!(value is ulong)) return 0;
            ulong packed = (ulong)value;
            uint denominator = (uint)(packed >> 32);
            return denominator == 0 ? 0 : (double)(uint)packed / denominator;
        }

        // Give WIC a seekable window without copying the RAW or its JPEG.
        private sealed class PreviewStream : Stream
        {
            private readonly FileStream file;
            private readonly long start, length, metaStart, metaLength;
            internal readonly string RafModel = "";
            internal readonly bool IsRaf;
            internal readonly RawPreview Raw;
            internal readonly string CodecExtension;
            internal readonly string RasterKind;

            public PreviewStream(FileStream source)
            {
                file = source;
                RasterKind=Frame.OtherRaster(file.Name);
                if (RasterKind!=null || (file.ReadByte() == 0xff && file.ReadByte() == 0xd8))
                {
                    length = file.Length;
                }
                else if (Frame.CullOnly(file.Name))
                {
                    Raw = RawPreview.Read(file);
                    if (Raw.Length == 0) CodecExtension = Path.GetExtension(file.Name);
                    start = Raw.Start;
                    length = Raw.Length == 0 ? file.Length : Raw.Length;
                }
                else
                {
                    file.Position = 0;
                    var header = new BinaryReader(file).ReadBytes(100);
                    if (header.Length != 100 || Encoding.ASCII.GetString(header, 0, 16) != "FUJIFILMCCD-RAW ")
                        throw new InvalidDataException(L.T("Файл не является снимком RAF или JPEG."));
                    IsRaf = true;
                    RafModel = Encoding.ASCII.GetString(header, 28, 32).Trim('\0', ' ');
                    start = BigEndian(header, 84);
                    length = BigEndian(header, 88);
                    metaStart = BigEndian(header, 92);
                    metaLength = BigEndian(header, 96);
                    if (start < 100 || length < 4 || start + length > file.Length)
                        throw new InvalidDataException(L.T("В RAF отсутствует или повреждено превью."));
                    file.Position = start;
                    if (file.ReadByte() != 0xff || file.ReadByte() != 0xd8)
                        throw new InvalidDataException(L.T("В RAF не найдено JPEG-превью."));
                }
                if (Raw == null) Raw = new RawPreview();
                Position = 0;
            }

            private static long BigEndian(byte[] b, int i)
            {
                return ((long)b[i] << 24) | ((long)b[i + 1] << 16) | ((long)b[i + 2] << 8) | b[i + 3];
            }

            internal void RawDimensions(out int width, out int height)
            {
                width = height = 0;
                if (metaStart < 100 || metaLength < 12 || metaStart + metaLength > file.Length) return;
                file.Position = metaStart;
                var reader = new BinaryReader(file);
                var size = reader.ReadBytes(4);
                if (size.Length != 4) return;
                long entries = BigEndian(size, 0);
                if (entries > 1024) return;
                for (int i = 0; i < entries && file.Position + 4 <= metaStart + metaLength; i++)
                {
                    int id = file.ReadByte() * 256 + file.ReadByte();
                    int n = file.ReadByte() * 256 + file.ReadByte();
                    if (n < 0 || file.Position + n > metaStart + metaLength) return;
                    if ((id == 0x121 || id == 0x111) && n == 4)
                    {
                        int h = file.ReadByte() * 256 + file.ReadByte();
                        int w = file.ReadByte() * 256 + file.ReadByte();
                        if (w <= 0 || h <= 0) continue;
                        width = w;
                        height = h;
                        if (id == 0x121) return;
                    }
                    else file.Position += n;
                }
            }

            public override bool CanRead { get { return true; } }
            public override bool CanSeek { get { return true; } }
            public override bool CanWrite { get { return false; } }
            public override long Length { get { return length; } }
            public override long Position
            {
                get { return file.Position - start; }
                set
                {
                    if (value < 0 || value > long.MaxValue - start) throw new IOException(L.T("Недопустимое смещение."));
                    file.Position = start + value;
                }
            }
            public override long Seek(long offset, SeekOrigin origin)
            {
                Position = checked((origin == SeekOrigin.Begin ? 0 : origin == SeekOrigin.Current ? Position : length) + offset);
                return Position;
            }
            public override int Read(byte[] buffer, int offset, int count)
            {
                long left = length - Position;
                return left <= 0 ? 0 : file.Read(buffer, offset, (int)Math.Min(count, left));
            }
            public override void Flush() { }
            public override void SetLength(long value) { throw new NotSupportedException(); }
            public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
        }
    }
}
