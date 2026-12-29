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
        public string Dimensions { get; set; }
        public int PreviewWidth { get; set; }
        public int PreviewHeight { get; set; }
        public Recipe AsShot = new Recipe();

        public PhotoInfo()
        {
            Camera = Lens = Aperture = Iso = Dimensions = "";
        }
    }

    internal static class Preview
    {
        private const string Ifd = "/app1/ifd/";
        private const string Exif = Ifd + "exif/";
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // maxEdge == 0 requests the full embedded JPEG, never an interpolation of the CFA.
        public static BitmapSource Decode(string path, int maxEdge)
        {
            if (maxEdge < 0) throw new ArgumentOutOfRangeException("maxEdge");
            using (var file = Open(path))
            {
                var jpeg = new JpegStream(file);
                var frame = Header(jpeg);
                int orientation = Orientation(frame);
                int width = frame.PixelWidth, height = frame.PixelHeight;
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

                jpeg.Position = 0;
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.StreamSource = jpeg;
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

        public static PhotoInfo Metadata(string path)
        {
            using (var file = Open(path))
            {
                var jpeg = new JpegStream(file);
                int width, height;
                jpeg.RawDimensions(out width, out height);
                var frame = Header(jpeg);
                var info = new PhotoInfo();
                var data = Tags(frame);
                info.Camera = Text(data, Ifd, 272);
                if (info.Camera.Length == 0) info.Camera = jpeg.Model;
                info.Lens = Text(data, Exif, 42036);
                double f = Fraction(data, 33437), mm = Fraction(data, 37386), sec = Fraction(data, 33434);
                if (f > 0) info.Aperture = "f/" + f.ToString("0.#", Inv);
                if (mm > 0) info.FocalValue = mm.ToString("0.#", Inv);
                if (sec > 0)
                    info.ShutterValue = sec <= .5 ? "1/" + (1 / sec).ToString("0.#", Inv)
                        : sec.ToString("0.##", Inv);
                int iso = Number(data, Exif, 34855);
                if (iso == 65535 || iso == 0) iso = Number(data, Exif, 34867);
                if (iso > 0)
                {
                    info.IsoValue = iso;
                    info.Iso = "ISO " + iso.ToString(Inv);
                }
                string date = Text(data, Exif, 36867);
                if (date.Length == 0) date = Text(data, Ifd, 306);
                DateTime ts;
                if (DateTime.TryParseExact(date, "yyyy:MM:dd HH:mm:ss", Inv, DateTimeStyles.None, out ts))
                    info.TakenAt = ts;
                if (width == 0 || height == 0)
                {
                    width = frame.PixelWidth;
                    height = frame.PixelHeight;
                }
                int orientation = Number(data, Ifd, 274);
                bool swap = orientation >= 5 && orientation <= 8;
                // The RAF sensor dimensions can differ from its embedded JPEG.
                info.PreviewWidth = swap ? frame.PixelHeight : frame.PixelWidth;
                info.PreviewHeight = swap ? frame.PixelWidth : frame.PixelHeight;
                info.Dimensions = (swap ? height : width) + " × " + (swap ? width : height);
                jpeg.Position=0;
                info.AsShot=FujiMetadata.Read(jpeg);
                return info;
            }
        }

        private static FileStream Open(string path)
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 32768);
        }

        // BitmapCacheOption.None lets us query EXIF and dimensions without loading the pixels.
        private static BitmapFrame Header(JpegStream stream)
        {
            stream.Position = 0;
            var frame = new JpegBitmapDecoder(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            long pixels = (long)frame.PixelWidth * frame.PixelHeight;
            if (pixels <= 0 || pixels > 160000000)
                throw new InvalidDataException(L.T("Недопустимый размер JPEG."));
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
            try { return data.GetQuery(dir + "{ushort=" + tag + "}"); }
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

        // RAF uses a big-endian directory. Give WIC a seekable window rather than
        // copying the entire RAF (or even its JPEG) into a managed byte array.
        private sealed class JpegStream : Stream
        {
            private readonly FileStream file;
            private readonly long start, length, metaStart, metaLength;
            internal readonly string Model = "";

            public JpegStream(FileStream source)
            {
                file = source;
                if (file.ReadByte() == 0xff && file.ReadByte() == 0xd8)
                {
                    length = file.Length;
                }
                else
                {
                    file.Position = 0;
                    var header = new BinaryReader(file).ReadBytes(100);
                    if (header.Length != 100 || Encoding.ASCII.GetString(header, 0, 16) != "FUJIFILMCCD-RAW ")
                        throw new InvalidDataException(L.T("Файл не является снимком RAF или JPEG."));
                    Model = Encoding.ASCII.GetString(header, 28, 32).Trim('\0', ' ');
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
