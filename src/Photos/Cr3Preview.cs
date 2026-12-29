using System;
using System.IO;
using System.Text;

namespace RawDesk
{
    internal sealed partial class RawPreview
    {
        // Canon CR3 uses ISO BMFF. Metadata boxes contain independent TIFFs,
        // while offsets in the track tables are absolute file positions.
        int boxesLeft = 512;
        bool readCmt1, readCmt2;

        static long Big32(byte[] data, int i)
        {
            return (long)data[i] << 24 | (long)data[i+1] << 16 | (long)data[i+2] << 8 | data[i+3];
        }

        static long Big64(byte[] data, int i)
        {
            return Big32(data, i) << 32 | Big32(data, i+4);
        }

        void ReadCr3Boxes(Stream file, long at, long end, int depth)
        {
            if (depth > 8) return;
            long offset = 0, length = 0;
            while (end - at >= 8 && boxesLeft-- > 0)
            {
                var header = Bytes(file, at, 8);
                if (header == null) break;
                string type = Encoding.ASCII.GetString(header, 4, 4);
                long size = Big32(header, 0), data = at + 8;
                if (size == 1)
                {
                    if (end - data < 8) break;
                    var extended = Bytes(file, data, 8);
                    if (extended == null) break;
                    size = Big64(extended, 0);
                    data += 8;
                }
                else if (size == 0) size = end - at;
                if (size < data - at || size > end - at) break;
                at += size;
                long bytes = at - data;
                switch (type)
                {
                    case "moov": case "trak": case "mdia": case "minf": case "stbl":
                        ReadCr3Boxes(file, data, at, depth+1);
                        break;
                    case "uuid":
                        if (bytes < 16) break;
                        var uuid = Bytes(file, data, 16);
                        if (uuid == null) break;
                        // Canon's preview UUID adds eight bytes before PRVW.
                        string id = BitConverter.ToString(uuid);
                        if (id == "85-C0-B6-87-82-0F-11-E0-81-11-F4-CE-46-2B-6A-48")
                            ReadCr3Boxes(file, data+16, at, depth+1);
                        else if (id == "EA-F4-2B-5E-1C-98-4B-88-B9-FB-B7-DC-40-6E-4D-16" && bytes >= 24)
                            ReadCr3Boxes(file, data+24, at, depth+1);
                        break;
                    case "CMT1": case "CMT2":
                        if (bytes < 8 || bytes > 1024*1024 || (type == "CMT1" ? readCmt1 : readCmt2)) break;
                        if (type == "CMT1") readCmt1 = true; else readCmt2 = true;
                        var tiff = Bytes(file, data, (int)bytes);
                        if (tiff != null) using (var block = new MemoryStream(tiff, false)) ReadTiff(block, this);
                        break;
                    case "THMB": case "PRVW":
                        if (bytes < 16) break;
                        var preview = Bytes(file, data, 16);
                        if (preview == null) break;
                        long jpegLength = Big32(preview, type == "THMB" ? 8 : 12);
                        if (jpegLength <= bytes - 16) Consider(file, data+16, jpegLength);
                        break;
                    case "stco": case "co64":
                        int count = type == "stco" ? 12 : 16;
                        if (bytes < count) break;
                        var chunks = Bytes(file, data, count);
                        if (chunks != null && Big32(chunks, 4) > 0)
                            offset = type == "stco" ? Big32(chunks, 8) : Big64(chunks, 8);
                        break;
                    case "stsz":
                        if (bytes < 12) break;
                        var sizes = Bytes(file, data, bytes < 16 ? 12 : 16);
                        if (sizes == null || Big32(sizes, 8) == 0) break;
                        length = Big32(sizes, 4);
                        if (length == 0 && sizes.Length >= 16) length = Big32(sizes, 12);
                        break;
                }
            }
            // Use the first sample of each track. Only a valid display JPEG
            // can outrank the camera's smaller PRVW and THMB images.
            if (offset > 0 && length > 0) Consider(file, offset, length);
        }
    }
}
