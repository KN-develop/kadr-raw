using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace RawDesk
{
    internal static class FujiMetadataTests
    {
        const int Tiff=12, Note=Tiff+44, First=Note+14, Pair=66;

        static void Put(byte[] b,int at,int value,int size=4,bool big=false)
        {
            for(int i=0;i<size;i++) b[at+(big?size-i-1:i)]=(byte)(value>>(8*i));
        }
        static void Entry(byte[] b,int at,int id,int type,int count,int value,bool big=false)
        {
            Put(b,at,id,2,big); Put(b,at+2,type,2,big);
            Put(b,at+4,count,4,big); Put(b,at+8,value,4,big);
        }
        internal static byte[] Sample(bool big)
        {
            var b=new byte[Note+Pair+8];
            Put(b,0,unchecked((int)0xffd8ffe1),4,true);
            Put(b,4,b.Length-4,2,true);
            Encoding.ASCII.GetBytes("Exif\0\0").CopyTo(b,6);
            Put(b,Tiff,big?0x4d4d:0x4949,2);
            Put(b,Tiff+2,42,2,big); Put(b,Tiff+4,8,4,big);
            Put(b,Tiff+8,1,2,big);
            Entry(b,Tiff+10,0x8769,4,1,26,big);
            Put(b,Tiff+26,1,2,big);
            Entry(b,Tiff+28,0x927c,7,b.Length-Note,44,big);
            Encoding.ASCII.GetBytes("FUJIFILM").CopyTo(b,Note);
            Put(b,Note+8,12); Put(b,Note+12,4,2);
            Entry(b,First,0x1002,3,1,2);
            Entry(b,First+12,0x100a,9,2,Pair);
            Entry(b,First+24,0x1040,8,1,0xfff0);
            Entry(b,First+36,0x1041,9,1,16);
            Put(b,Note+Pair,40); Put(b,Note+Pair+4,-60);
            return b;
        }
        static void Expect(byte[] bytes,bool valid,string reason)
        {
            using(var jpeg=new MemoryStream(bytes,false))
            {
                var r=FujiMetadata.Read(jpeg);
                bool ok=valid
                    ? r.WB==0x8021 && r.Red==2 && r.Blue==-3 && r.Shadows==2 && r.Highlights==-2
                    : r.WB==Recipe.Shot && r.Shadows==Recipe.Shot && r.Highlights==Recipe.Shot;
                if(!ok || jpeg.Position!=0) throw new Exception("Fuji metadata: "+reason);
            }
        }
        internal static void Check()
        {
            var tags=new Dictionary<int,int[]> {
                {0x1001,new[]{0x82}},{0x1002,new[]{2}},{0x1003,new[]{0xe0}},{0x100a,new[]{40,-60}},
                {0x100e,new[]{0x2e0}},{0x100f,new[]{2000}},{0x1040,new[]{-16}},{0x1041,new[]{16}},
                {0x1045,new[]{1}},{0x1047,new[]{64}},{0x1048,new[]{64}},{0x104c,new[]{16}},
                {0x104e,new[]{64}},{0x1401,new[]{0}},{0x1403,new[]{400}}
            };
            var original=FujiSettings.Decode(tags); original.Check();
            if(original.Film!=1 || original.DynamicRange!=400 || original.Red!=2 || original.Blue!=-3 ||
                original.Color!=4 || original.Sharpness!=-1 || original.Noise!=-4 || original.Clarity!=2 ||
                original.Grain!=2 || original.GrainSize!=0 || original.Chrome!=2 || original.ChromeBlue!=2 ||
                original.Exposure!=0 || original.LensModulation!=1) throw new Exception("Source RAF processing values");
            var edited=original.Copy(); edited.Color=1; edited.Red=-5;
            var change=edited.ChangesFrom(original);
            if(original.Red!=2 || change.Red!=-5 || change.Blue!=-3 || change.Color!=1 ||
                change.Grain!=Recipe.Shot || change.Highlights!=Recipe.Shot || change.Film!=Recipe.Shot ||
                change.DynamicRange!=Recipe.Shot || change.Exposure!=Recipe.Shot) throw new Exception("Unwanted batch overrides");
            tags[0x1003]=new[]{0x501}; tags[0x1002]=new[]{0xff0}; tags[0x1005]=new[]{5200};
            tags[0x1049]=new[]{-5}; tags[0x104b]=new[]{6};
            var mono=FujiSettings.Decode(tags); mono.Check();
            if(mono.WB!=0x8007 || mono.Kelvin!=5200 || mono.Film!=14 || mono.MonoWC!=-5 ||
                mono.MonoMG!=6 || mono.Color!=Recipe.Shot) throw new Exception("Monochrome film or Kelvin");
            tags[0x1040]=new[]{int.MinValue}; tags[0x1005]=new[]{0}; tags[0x100e]=new[]{-42};
            var unknown=FujiSettings.Decode(tags); unknown.Check();
            if(unknown.WB!=Recipe.Shot || unknown.Noise!=Recipe.Shot || unknown.Shadows!=Recipe.Shot)
                throw new Exception("Unknown tag should defer to the camera");
            var good=Sample(false);
            Expect(good,true,"little endian");
            Expect(Sample(true),true,"outer big endian, Fuji little endian");
            var prefix=new byte[]{0xff,0xd8,0xff,0xe0,0,3,0,0xff,0xe1,0,8,1,2,3,4,5,6,0xff};
            Expect(prefix.Concat(good.Skip(2)).ToArray(),true,"APP0, non-Exif APP1 and fill byte");
            Expect(new byte[]{0xff,0xd8,0xff,0xda}.Concat(good.Skip(2)).ToArray(),false,"past SOS");
            for(int n=0;n<good.Length;n++) Expect(good.Take(n).ToArray(),false,"truncated "+n);
            foreach(int pos in new[]{Tiff+4,Tiff+18,Tiff+32,Tiff+36,Note+8,First+16,First+20})
            {
                var bad=Sample(false); Put(bad,pos,-1);
                Expect(bad,false,"oversized offset or count at "+pos);
            }
            var cut=Sample(false); Put(cut,4,cut.Length-5,2,true);
            Expect(cut,false,"read past APP1");
            cut=Sample(false); Put(cut,Tiff+32,cut.Length-Note-1);
            Expect(cut,false,"read past MakerNote");
            cut=Sample(false); Put(cut,First+20,12);
            Expect(cut,false,"array overlaps directory");
            cut=Sample(false); cut[Note]=0;
            Expect(cut,false,"other maker");
            Console.WriteLine("Fuji metadata OK: EXIF byte order, signed shifts, APP1 and MakerNote bounds.");
        }
    }
}
