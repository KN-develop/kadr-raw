using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RawDesk
{
    // Synthetic images only. No user photographs, software installations or camera required.
    internal static class PreviewTests
    {
        private static void Check(bool success, string description)
        {
            if (!success) throw new Exception("Preview: " + description);
        }

        internal static byte[] Jpeg(int orientation,int width=96,int height=64)
        {
            byte[] pattern = new byte[width * height];
            for (int i = 0; i < pattern.Length; i++)
                pattern[i] = (byte)(20 + 70 * ((i % width) / (width/2) + 2 * (i / (pattern.Length/2))));
            var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray8, null, pattern, width);
            var encoder = new JpegBitmapEncoder { QualityLevel = 95 };
            BitmapMetadata meta = null;
            if (orientation > 0)
            {
                meta = new BitmapMetadata("jpg");
                const string ifd = "/app1/ifd/", exif = ifd + "exif/";
                meta.SetQuery(ifd + "{ushort=274}", (ushort)orientation);
                meta.SetQuery(ifd + "{ushort=272}", "X-T30 II");
                meta.SetQuery(exif + "{ushort=42036}", "XF23mmF2 R WR");
                meta.SetQuery(exif + "{ushort=33437}", (10UL << 32) | 28UL);
                meta.SetQuery(exif + "{ushort=33434}", (250UL << 32) | 1UL);
                meta.SetQuery(exif + "{ushort=37386}", (1UL << 32) | 23UL);
                meta.SetQuery(exif + "{ushort=34855}", (ushort)160);
                meta.SetQuery(exif + "{ushort=36867}", "2026:12:28 14:25:00");
            }
            encoder.Frames.Add(BitmapFrame.Create(source, null, meta, null));
            using (var buffer = new MemoryStream())
            {
                encoder.Save(buffer);
                return buffer.ToArray();
            }
        }

        private static void Put32(byte[] data, int at, uint n)
        {
            for (int i = 3; i >= 0; i--, n >>= 8) data[at + i] = (byte)n;
        }

        internal static byte[] Raf(byte[] jpeg)
        {
            const int start = 1024;
            var meta = new byte[] { 0,0,0,1, 1,0x21,0,4, 0x10,0x40,0x18,0x60 };
            var output = new byte[start + jpeg.Length + meta.Length + 512];
            Encoding.ASCII.GetBytes("FUJIFILMCCD-RAW ").CopyTo(output, 0);
            Encoding.ASCII.GetBytes("RAF model").CopyTo(output, 28);
            Put32(output, 84, start);
            Put32(output, 88, (uint)jpeg.Length);
            Put32(output, 92, (uint)(start + jpeg.Length));
            Put32(output, 96, (uint)meta.Length);
            jpeg.CopyTo(output, start);
            meta.CopyTo(output, start + jpeg.Length);
            return output;
        }

        private static string Quadrants(BitmapSource bitmap)
        {
            var gray = new FormatConvertedBitmap(bitmap, PixelFormats.Gray8, null, 0);
            int w = gray.PixelWidth, h = gray.PixelHeight;
            byte[] bytes = new byte[w * h];
            gray.CopyPixels(bytes, w, 0);
            string result = "";
            foreach (int y in new[] { h / 4, h * 3 / 4 })
                foreach (int x in new[] { w / 4, w * 3 / 4 })
                    result += (char)('A' + (bytes[y * w + x] + 15) / 70);
            return result;
        }

        private static void Reject(string path, byte[] bad)
        {
            File.WriteAllBytes(path, bad);
            try { Preview.Decode(path, 40); }
            catch (InvalidDataException) { return; }
            throw new Exception("Damaged RAF accepted");
        }

        private static void Run(string path)
        {
            string[] corners = { "", "ABCD", "BADC", "DCBA", "CDAB", "ACBD", "CADB", "DBCA", "BDAC" };
            for (int o = 1; o <= 8; o++)
            {
                byte[] jpg = Jpeg(o);
                foreach (bool raf in new[] { false, true })
                {
                    var data = raf ? Raf(jpg) : jpg;
                    File.WriteAllBytes(path, data);
                    var info = Preview.Metadata(path);
                    Check(info.Camera == "X-T30 II" && info.Lens == "XF23mmF2 R WR", "camera and lens");
                    Check(info.Aperture == "f/2.8" && info.Focal == "23 мм" && info.Shutter == "1/250 с", "rational tags");
                    Check(info.IsoValue == 160 && info.Iso == "ISO 160", "ISO");
                    Check(info.Date == "28.12.2026 14:25:00", "date");
                    string dimensions = raf ? (o < 5 ? "6240 × 4160" : "4160 × 6240") : (o < 5 ? "96 × 64" : "64 × 96");
                    Check(info.Dimensions == dimensions, "dimensions: " + info.Dimensions);
                    foreach (int limit in new[] { 0, 48, 512 })
                    {
                        BitmapSource image = Task.Run(() => Preview.Decode(path, limit)).Result;
                        Check(image.IsFrozen, "must be usable across threads");
                        Check(Math.Max(image.PixelWidth, image.PixelHeight) == (limit == 48 ? 48 : 96), "maxEdge");
                        Check((image.PixelWidth < image.PixelHeight) == (o >= 5), "orientation dimensions");
                        string actual = Quadrants(image);
                        Check(actual == corners[o], "orientation " + o + ": " + actual);
                    }
                    Check(data.SequenceEqual(File.ReadAllBytes(path)), "source unchanged");
                }
            }
            var noExif = Raf(Jpeg(0));
            Put32(noExif, 92, uint.MaxValue);
            File.WriteAllBytes(path, noExif);
            PhotoInfo fallback = Preview.Metadata(path);
            Check(fallback.Dimensions == "96 × 64" && fallback.Camera == "RAF model" && fallback.Iso == "", "fallback");
            Check(Preview.Decode(path, 0).PixelWidth == 96, "no EXIF");
            Reject(path, new byte[90]);
            Reject(path, new byte[200]);
            foreach (int pos in new[] { 84, 88 })
                foreach (uint value in new uint[] { 0, 3, 0x80000000, uint.MaxValue })
                {
                    var bad = (byte[])noExif.Clone();
                    Put32(bad, pos, value);
                    Reject(path, bad);
                }
            noExif[1024] = 0;
            Reject(path, noExif);
        }

        [STAThread]
        public static int Main()
        {
            string root = Directory.CreateDirectory("build").FullName;
            string path = Path.Combine(root, Guid.NewGuid().ToString("N") + ".raf");
            try
            {
                Run(path);
                Console.WriteLine("Preview OK: RAF/JPEG, 8 orientations, EXIF, background decode, bounds, unchanged originals.");
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
            finally { File.Delete(path); }
        }
    }
}
