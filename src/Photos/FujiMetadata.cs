using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace RawDesk
{
    internal static class FujiMetadata
    {
        internal static Recipe Read(Stream jpeg)
        {
            if(jpeg==null || !jpeg.CanRead || !jpeg.CanSeek) return new Recipe();
            try
            {
                jpeg.Position=0;
                var exif=Exif(jpeg);
                var tags=exif==null?null:MakerNote(exif);
                if(tags!=null && tags.Count>0) return FujiSettings.Decode(tags);
            }
            catch(IOException) { }
            catch(InvalidDataException) { }
            finally { jpeg.Position=0; }
            return new Recipe();
        }

        // The RAF stream exposes only its JPEG. Skip unrelated segments (including
        // XMP) without allocating them, and never search inside compressed pixels.
        static byte[] Exif(Stream jpeg)
        {
            using(var reader=new BinaryReader(jpeg,Encoding.ASCII,true))
            {
                if(reader.ReadByte()!=0xff || reader.ReadByte()!=0xd8) return null;
                while(jpeg.Position<jpeg.Length)
                {
                    if(reader.ReadByte()!=0xff) return null;
                    int marker;
                    do { marker=reader.ReadByte(); } while(marker==0xff);
                    if(marker==0 || marker==0xda || marker==0xd9 || marker==0xd8) return null;
                    if(marker==1 || (marker>=0xd0 && marker<=0xd7)) continue;
                    int size=reader.ReadByte()*256+reader.ReadByte()-2;
                    if(size<0 || size>jpeg.Length-jpeg.Position) return null;
                    if(marker==0xe1 && size>=6)
                    {
                        size-=6;
                        if(Encoding.ASCII.GetString(reader.ReadBytes(6))=="Exif\0\0")
                        {
                            var data=reader.ReadBytes(size);
                            return data.Length==size?data:null;
                        }
                    }
                    jpeg.Position+=size;
                }
                return null;
            }
        }

        static int Word(byte[] b,int at,bool little=true)
        {
            return little?b[at] | b[at+1]<<8:b[at]<<8 | b[at+1];
        }
        static int Long(byte[] b,int at,bool little=true)
        {
            int first=Word(b,at,little),second=Word(b,at+2,little);
            return little?first | second<<16:first<<16 | second;
        }
        static int Entries(byte[] b,int start,bool little)
        {
            // Count, twelve bytes per entry, then the next-IFD pointer.
            if(start<8 || start>b.Length-6) return -1;
            int count=Word(b,start,little);
            return count<=(b.Length-start-6)/12?count:-1;
        }
        static int Find(byte[] b,int start,bool little,int tag)
        {
            int count=Entries(b,start,little);
            for(int i=0;i<count;i++)
            {
                int p=start+2+12*i;
                if(Word(b,p,little)==tag) return p;
            }
            return -1;
        }

        static Dictionary<int,int[]> MakerNote(byte[] tiff)
        {
            if(tiff.Length<8) return null;
            bool little=Word(tiff,0)==0x4949;
            if((!little && Word(tiff,0)!=0x4d4d) || Word(tiff,2,little)!=42) return null;
            int exif=Find(tiff,Long(tiff,4,little),little,0x8769);
            if(exif<0 || Word(tiff,exif+2,little)!=4 || Long(tiff,exif+4,little)!=1) return null;
            int tag=Find(tiff,Long(tiff,exif+8,little),little,0x927c);
            if(tag<0 || Word(tiff,tag+2,little)!=7) return null;
            int size=Long(tiff,tag+4,little),offset=Long(tiff,tag+8,little);
            if(size<18 || offset<8 || offset>tiff.Length-size || Encoding.ASCII.GetString(tiff,offset,8)!="FUJIFILM")
                return null;

            // Fuji offsets are relative to the signature and always little-endian,
            // independent of the outer TIFF. Keep the directory inside its own tag.
            var note=new byte[size];
            Buffer.BlockCopy(tiff,offset,note,0,size);
            int start=Long(note,8),count=Entries(note,start,true);
            if(start<12 || count<0) return null;
            int dataStart=start+6+count*12,remaining=size;
            var tags=new Dictionary<int,int[]>();
            for(int i=0;i<count;i++)
            {
                int p=start+2+i*12,id=Word(note,p),type=Word(note,p+2);
                int width=type==1 || type==6?1:type==3 || type==8?2:type==4 || type==9?4:0;
                if(width==0) continue;
                int n=Long(note,p+4);
                // Bound cumulative allocations even if many tags alias one payload.
                if(n<=0 || n>remaining/width || tags.ContainsKey(id)) return null;
                int bytes=n*width,at=p+8;
                remaining-=bytes;
                if(bytes>4)
                {
                    at=Long(note,p+8);
                    if(at<dataStart || at>size-bytes) return null;
                }
                var values=new int[n];
                for(int k=0;k<n;k++,at+=width)
                {
                    int v=width==4?Long(note,at):width==2?Word(note,at):note[at];
                    values[k]=type==6?unchecked((sbyte)v):type==8?unchecked((short)v):v;
                }
                tags.Add(id,values);
            }
            return tags;
        }
    }
}
