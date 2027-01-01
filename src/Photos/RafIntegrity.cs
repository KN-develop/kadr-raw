using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace RawDesk
{
    internal enum RafStatus
    {
        Pending, NoIssues, HeaderOnly, InvalidHeader, Truncated, InvalidSamples, RepeatedBlock, ShiftedRows, Unreadable
    }

    // Independent of the embedded JPEG and of any proof cached by the viewer.
    internal static class RafIntegrity
    {
        internal static RafStatus Check(Frame frame,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                using(var file=new FileStream(frame.FilePath,FileMode.Open,FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete,4096,FileOptions.SequentialScan))
                using(var reader=new BinaryReader(file))
                {
                    if(file.Length!=frame.Length) return RafStatus.Unreadable;
                    var status=Inspect(reader,token);
                    // A file being copied or replaced during the check is inconclusive.
                    var info=new FileInfo(frame.FilePath);
                    return info.Exists && info.Length==frame.Length && info.LastWriteTimeUtc.Ticks==frame.WriteUtcTicks
                        ? status : RafStatus.Unreadable;
                }
            }
            catch(IOException) { return RafStatus.Unreadable; }
            catch(UnauthorizedAccessException) { return RafStatus.Unreadable; }
        }

        static long BigEndian(byte[] b,int at)
        {
            return (long)b[at]<<24 | (long)b[at+1]<<16 | (long)b[at+2]<<8 | b[at+3];
        }

        static RafStatus Inspect(BinaryReader reader,CancellationToken token)
        {
            var file=reader.BaseStream;
            var header=reader.ReadBytes(108);
            if(header.Length<108) return RafStatus.Truncated;
            if(Encoding.ASCII.GetString(header,0,16)!="FUJIFILMCCD-RAW ") return RafStatus.InvalidHeader;
            long jpeg=BigEndian(header,84);
            // Some layouts do not include the two fields at 100 and 104.
            for(int i=84;i<=(jpeg<108?92:100);i+=8)
            {
                long offset=BigEndian(header,i),length=BigEndian(header,i+4);
                if(i!=84 && offset==0 && length==0) continue;
                if(offset<100 || length<4) return RafStatus.InvalidHeader;
                if(offset+length>file.Length) return RafStatus.Truncated;
                for(int j=84;j<i;j+=8)
                {
                    long other=BigEndian(header,j);
                    if(other<offset+length && offset<other+BigEndian(header,j+4)) return RafStatus.InvalidHeader;
                }
            }
            file.Position=jpeg;
            if(reader.ReadByte()!=0xff || reader.ReadByte()!=0xd8) return RafStatus.InvalidHeader;
            if(jpeg<108) return RafStatus.HeaderOnly;
            long start=BigEndian(header,100),size=BigEndian(header,104);
            if(size<8) return RafStatus.HeaderOnly;
            file.Position=start;
            // Only interpret a recognised little-endian Fuji TIFF directory. Compressed,
            // packed or unknown data must never be treated as 16-bit pixel samples.
            if(reader.ReadUInt32()!=0x002a4949) return RafStatus.HeaderOnly;
            uint root=reader.ReadUInt32();
            if(root<8 || root+2L>size) return RafStatus.InvalidHeader;
            var pointer=Directory(reader,start,size,root);
            uint raw=Value(pointer,0xf000);
            if(raw==0) return RafStatus.HeaderOnly;
            if(raw<8 || raw+2L>size) return RafStatus.InvalidHeader;
            var tags=Directory(reader,start,size,raw);
            long offsetRaw=Value(tags,0xf007),lengthRaw=Value(tags,0xf008);
            if(offsetRaw==0 || lengthRaw==0) return RafStatus.HeaderOnly;
            if(offsetRaw+lengthRaw>size) return RafStatus.Truncated;
            uint width=Value(tags,0xf001),height=Value(tags,0xf002),bits=Value(tags,0xf003);
            if((bits!=14 && bits!=12) || width<256 || width>32768 || height<32 || height>32768 ||
                lengthRaw!=2L*width*height || lengthRaw>256L*1024*1024)
                return RafStatus.HeaderOnly;
            file.Position=start+offsetRaw;
            return Pixels(file,(int)width*2,(int)height,token);
        }

        static byte[] Directory(BinaryReader reader,long start,long size,long offset)
        {
            reader.BaseStream.Position=start+offset;
            int count=reader.ReadUInt16();
            if(count>256 || offset+2+count*12>size) return null;
            return reader.ReadBytes(count*12);
        }

        static uint Value(byte[] entries,int tag)
        {
            if(entries==null) return 0;
            for(int i=0;i+12<=entries.Length;i+=12)
            {
                if(BitConverter.ToUInt16(entries,i)!=tag) continue;
                int type=BitConverter.ToUInt16(entries,i+2);
                if((type==4 || (tag==0xf000 && type==13)) && BitConverter.ToUInt32(entries,i+4)==1)
                    return BitConverter.ToUInt32(entries,i+8);
            }
            return 0;
        }

        // A whole sector filled with FF cannot represent 12/14-bit samples.
        // Test a byte per half-sector first, then verify every byte of a candidate.
        static bool ErasedBlock(byte[] buffer,int at,int end)
        {
            for(int i=at;i+256<=end;i+=256)
            {
                if(buffer[i]!=255) continue;
                int j=i+1;
                while(j<i+256 && buffer[j]==255) j++;
                if(j==i+256) return true;
            }
            return false;
        }

        const int Block=4096;

        // A card can repeat earlier data without changing file length or sample
        // range. Ignore uniform padding and flat areas. A sparse fingerprint is
        // only a lookup key: require a byte-for-byte match of both full blocks.
        static bool Repeated(Stream file,byte[] data,int at,int end,Dictionary<ulong,long> seen)
        {
            for(int i=at;i+Block<=end;i+=Block)
            {
                ulong key=0,levels=0;
                int distinct=0;
                for(int j=i;j<i+Block;j+=64)
                {
                    ulong level=1UL<<(data[j]&63);
                    if((levels&level)==0) { levels|=level; distinct++; }
                    key=unchecked(key*1099511628211UL ^ data[j]);
                }
                if(distinct<16) continue;
                long earlier;
                if(!seen.TryGetValue(key,out earlier))
                {
                    seen.Add(key,file.Position-end+i);
                    continue;
                }
                long resume=file.Position;
                file.Position=earlier;
                var previous=new byte[Block];
                ReadFully(file,previous,0,Block);
                file.Position=resume;
                int match=0;
                while(match<Block && previous[match]==data[i+match]) match++;
                if(match==Block) return true;
            }
            return false;
        }

        static void ReadFully(Stream file,byte[] data,int at,int end)
        {
            while(at<end)
            {
                int n=file.Read(data,at,end-at);
                if(n==0) throw new EndOfStreamException();
                at+=n;
            }
        }

        static RafStatus Pixels(Stream file,int stride,int height,CancellationToken token)
        {
            // Learn the camera's right margin from consecutive rows. A displaced
            // block moves that same zero strip into the image at a fixed column.
            // Ignore black rows, static borders and isolated runs of zeros.
            const int chunk=65536;
            var data=new byte[chunk+stride];
            int remaining=stride*height,carry=0;
            var seen=new Dictionary<ulong,long>(remaining/Block);
            bool hasSamples=false;
            int margin=0,stable=0,previous=-1,shifted=0;
            while(remaining>0)
            {
                token.ThrowIfCancellationRequested();
                int length=carry+Math.Min(remaining,chunk);
                ReadFully(file,data,carry,length);
                remaining-=length-carry;
                if(ErasedBlock(data,carry,length)) return RafStatus.InvalidSamples;
                if(Repeated(file,data,carry,length,seen)) return RafStatus.RepeatedBlock;
                int at=0;
                for(;at+stride<=length;at+=stride)
                {
                    int end=at+stride,edge=end;
                    while(edge>at && data[edge-1]==0 && data[edge-2]==0) edge-=2;
                    if(edge>at) hasSamples=true;
                    if(stable<16)
                    {
                        if(margin!=end-edge) { margin=end-edge; stable=0; }
                        if(margin>=64 && margin<=stride/4) stable++;
                        continue;
                    }
                    if(edge!=end) { shifted=0; continue; }
                    int column=InteriorMargin(data,at,end,margin);
                    shifted=column<0?0:column==previous?shifted+1:1;
                    if(shifted>=8) return RafStatus.ShiftedRows;
                    previous=column;
                }
                carry=length-at;
                if(carry>0) Buffer.BlockCopy(data,at,data,0,carry);
            }
            return hasSamples?RafStatus.NoIssues:RafStatus.InvalidSamples;
        }

        static int InteriorMargin(byte[] data,int at,int end,int margin)
        {
            int zero=0;
            for(int i=at;i<end;i+=2)
            {
                if(data[i]==0 && data[i+1]==0) zero+=2;
                else
                {
                    if(zero==margin && i-zero>at) return i-zero-at;
                    zero=0;
                }
            }
            return -1;
        }
    }
}
