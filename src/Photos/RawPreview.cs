using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace RawDesk
{
    // TIFF-based camera files keep their EXIF outside the embedded JPEG.
    // Only read the directories and JPEG headers, never the sensor data.
    internal sealed partial class RawPreview
    {
        internal long Start, Length;
        internal int Orientation, Width, Height, Iso;
        internal string Model = "", Lens = "", Date = "";
        internal double Aperture, Focal, Seconds;

        const int MaxDirectories = 32;
        bool little;
        long bestPixels;

        internal static RawPreview Read(Stream file)
        {
            var raw = ReadTiff(file);
            if (raw != null) return raw;
            var brand = Bytes(file, 4, 8);
            if (brand != null && Encoding.ASCII.GetString(brand) == "ftypcrx ")
            {
                raw = new RawPreview();
                raw.ReadCr3Boxes(file, 0, file.Length, 0);
                return raw;
            }

            // Some .RAW containers put a JPEG directly in a proprietary header.
            // Bound both the search and the number of candidate headers inspected.
            raw = new RawPreview();
            var block = new byte[65536];
            long limit = Math.Min(file.Length, 16 * 1024 * 1024);
            int candidates = 0;
            for (long pos = 0; pos < limit && candidates < 64;)
            {
                file.Position = pos;
                int count = file.Read(block, 0, (int)Math.Min(block.Length, limit - pos));
                if (count < 3) break;
                for (int i = 0; i < count - 2 && candidates < 64; i++)
                {
                    if (block[i] != 0xff || block[i+1] != 0xd8 || block[i+2] != 0xff) continue;
                    candidates++;
                    raw.Consider(file, pos + i, file.Length - pos - i);
                }
                pos += count - 2;
            }
            return raw;
        }

        static RawPreview ReadTiff(Stream file, RawPreview metadata = null)
        {
            var header = Bytes(file, 0, 8);
            if (header == null || header[0] != header[1] || (header[0] != 'I' && header[0] != 'M'))
                return null;
            var raw = metadata ?? new RawPreview();
            raw.little = header[0] == 'I';
            int magic = raw.Word(header, 2);
            if (magic != 42 && magic != 85) return null;

            var directories = new List<long>();
            Enqueue(directories, raw.Long(header, 4));
            for (int i = 0; i < directories.Count; i++)
                raw.Directory(file, directories, directories[i], i == 0 && magic == 85, metadata != null);
            // Some NEFs advertise only the tiny IFD0 thumbnail dimensions.
            // Let the caller use the selected JPEG's size in that case.
            if ((long)raw.Width * raw.Height < raw.bestPixels) raw.Width = raw.Height = 0;
            return raw;
        }

        // Offsets and counts are unsigned 32-bit values. Keep their sums in 64 bits.
        int Word(byte[] b, int i)
        {
            return little ? b[i] | b[i+1] << 8 : b[i] << 8 | b[i+1];
        }

        long Long(byte[] b, int i)
        {
            long first = Word(b, i), second = Word(b, i+2);
            return little ? first | second << 16 : first << 16 | second;
        }

        static byte[] Bytes(Stream file, long at, int count)
        {
            if (at < 0 || count > file.Length - at) return null;
            file.Seek(at, SeekOrigin.Begin);
            var data = new byte[count];
            for (int n = 0; n < count;)
            {
                int read = file.Read(data, n, count - n);
                if (read == 0) return null;
                n += read;
            }
            return data;
        }

        static void Enqueue(List<long> directories, long offset)
        {
            if (offset >= 8 && directories.Count < MaxDirectories && !directories.Contains(offset))
                directories.Add(offset);
        }

        void Directory(Stream file, List<long> directories, long at, bool panasonic, bool metadataOnly)
        {
            var size = Bytes(file, at, 2);
            if (size == null) return;
            int count = Word(size, 0);
            if (count > 512) return;
            var entries = Bytes(file, at + 2, count * 12 + 4);
            if (entries == null) return;

            long jpeg = 0, jpegSize = 0, strip = 0, stripSize = 0, blob = 0, blobSize = 0;
            int width = 0, height = 0;
            for (int i = 0; i < count * 12; i += 12)
            {
                int tag = Word(entries, i), type = Word(entries, i+2);
                long n = Long(entries, i+4), offset = Long(entries, i+8);
                if (tag == 46 && (type == 7 || type == 1) && n > 4) // Panasonic JpgFromRaw
                {
                    blob = offset;
                    blobSize = n;
                }
                else if (tag == 330 && (type == 4 || type == 13) && n > 1 && n <= MaxDirectories)
                {
                    var sub = Bytes(file, offset, (int)n * 4);
                    if (sub != null)
                        for (int p = 0; p < sub.Length; p += 4) Enqueue(directories, Long(sub, p));
                }
                else if (type == 2 && n > 0 && n <= 256 && (tag == 272 || tag == 306 || tag == 36867 || tag == 42036 || tag == 50708))
                {
                    var text = n <= 4 ? entries : Bytes(file, offset, (int)n);
                    if (text == null) continue;
                    string value = Encoding.ASCII.GetString(text, n <= 4 ? i+8 : 0, (int)n).Trim('\0', ' ');
                    if ((tag == 272 || tag == 50708) && Model.Length == 0) Model = value;
                    if (tag == 42036 && Lens.Length == 0) Lens = value;
                    if (tag == 36867 || (tag == 306 && Date.Length == 0)) Date = value;
                }
                else if (type == 5 && n == 1 && (tag == 33434 || tag == 33437 || tag == 37386))
                {
                    var ratio = Bytes(file, offset, 8);
                    if (ratio == null || Long(ratio, 4) == 0) continue;
                    double value = (double)Long(ratio, 0) / Long(ratio, 4);
                    if (tag == 33434) Seconds = value;
                    if (tag == 33437) Aperture = value;
                    if (tag == 37386) Focal = value;
                }
                else if (n == 1 && (type == 3 || type == 4 || type == 13))
                {
                    long value = type == 3 ? Word(entries, i+8) : offset;
                    switch (tag)
                    {
                        case 330: case 34665: Enqueue(directories, value); break; // SubIFD, ExifIFD
                        case 513: jpeg = value; break; // NEF JPEGInterchangeFormat
                        case 514: jpegSize = value; break;
                        case 273: case 324: strip = value; break; // Single JPEG strip or tile (CR2, DNG)
                        case 279: case 325: stripSize = value; break;
                        case 274: if (Orientation == 0 && value >= 1 && value <= 8) Orientation = (int)value; break;
                        case 256: case 40962: if (value <= 65535) width = (int)value; break;
                        case 257: case 40963: if (value <= 65535) height = (int)value; break;
                        case 2: if (panasonic && value <= 65535) width = (int)value; break;
                        case 3: if (panasonic && value <= 65535) height = (int)value; break;
                        case 23: if (panasonic && value < 65535) Iso = (int)value; break;
                        case 34855: if (value > 0 && value < 65535) Iso = (int)value; break;
                        case 34867: if (Iso == 0 && value <= int.MaxValue) Iso = (int)value; break;
                    }
                }
            }
            if ((long)width * height > (long)Width * Height)
            {
                Width = width;
                Height = height;
            }
            if (!metadataOnly)
            {
                Consider(file, jpeg, jpegSize);
                Consider(file, strip, stripSize);
                Consider(file, blob, blobSize);
            }
            Enqueue(directories, Long(entries, count * 12));
        }

        void Consider(Stream file, long at, long length)
        {
            if (at <= 0) return;
            long pixels = JpegPixels(file, at, length);
            if (pixels <= bestPixels) return;
            bestPixels = pixels;
            Start = at;
            Length = length;
        }

        // CR2 sensor strips can also start with FF D8, but use lossless JPEG
        // (SOF3). Rank only 8-bit display JPEGs by their actual frame size.
        static long JpegPixels(Stream file, long start, long length)
        {
            if (start < 0 || length < 24 || length > file.Length - start) return 0;
            long end = start + length, pixels = 0;
            file.Seek(start, SeekOrigin.Begin);
            if (file.ReadByte() != 0xff || file.ReadByte() != 0xd8) return 0;
            for (int i = 0; i < 128 && file.Position <= end - 4; i++)
            {
                if (file.ReadByte() != 0xff) return 0;
                int marker = file.ReadByte();
                if (marker == 0xff) { file.Seek(-1, SeekOrigin.Current); continue; }
                if (marker <= 0 || marker == 0xd8 || marker == 0xd9) return 0;
                int size = file.ReadByte() * 256 + file.ReadByte();
                long next = file.Position + size - 2;
                if (size < 2 || next > end) return 0;
                if (marker == 0xda) return size >= 8 && next < end ? pixels : 0;
                if (marker >= 0xc0 && marker <= 0xcf && marker != 0xc4 && marker != 0xcc)
                {
                    if (marker > 0xc2 || size < 11 || file.ReadByte() != 8) return 0;
                    int height = file.ReadByte() * 256 + file.ReadByte();
                    int width = file.ReadByte() * 256 + file.ReadByte();
                    int channels = file.ReadByte();
                    if (size != 8 + 3 * channels || (channels != 1 && channels != 3 && channels != 4)) return 0;
                    pixels = (long)width * height;
                    if (pixels <= 0 || pixels > 160000000) return 0;
                }
                file.Seek(next, SeekOrigin.Begin);
            }
            return 0;
        }
    }
}
