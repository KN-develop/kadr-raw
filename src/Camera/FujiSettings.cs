using System;
using System.Collections.Generic;

namespace RawDesk
{
    // Fuji MakerNote uses different codes from the USB conversion profile.
    // Reference: https://exiftool.sourceforge.net/TagNames/FujiFilm.html
    internal static class FujiSettings
    {
        static readonly Dictionary<int,int> Films = new Dictionary<int,int> {
            {0,1},{0x120,3},{0x200,2},{0x400,2},{0x500,5},{0x501,4},
            {0x600,11},{0x700,16},{0x800,17},{0x900,18}
        };
        static readonly Dictionary<int,int> Monochrome = new Dictionary<int,int> {
            {0x300,6},{0x301,8},{0x302,7},{0x303,9},{0x310,10},
            {0x500,12},{0x501,14},{0x502,13},{0x503,15}
        };
        static readonly Dictionary<int,int> Modes = new Dictionary<int,int> {
            {0,2},{1,0x8020},{2,0x8021},{0x100,4},{0x200,0x8006},
            {0x300,0x8001},{0x301,0x8002},{0x302,0x8003},{0x400,6},{0x600,8},
            {0xff0,0x8007},{0xf00,0x8008},{0xf01,0x8009},{0xf02,0x800a}
        };
        static readonly int[] Sharpness = {0,1,2,0x82,3,0x84,4,5,6};
        static readonly int[] Color = {0x4e0,0x4c0,0x400,0x180,0,0x80,0x100,0xc0,0xe0};
        static readonly int[] Noise = {0x2e0,0x2c0,0x200,0x280,0,0x180,0x100,0x1c0,0x1e0};

        static int Value(Dictionary<int,int[]> tags,int id)
        {
            int[] values;
            return tags.TryGetValue(id,out values) && values!=null && values.Length==1 ? values[0] : int.MinValue;
        }
        static int Step(int code,int scale,int low,int high)
        {
            if(code==int.MinValue || code%scale!=0) return Recipe.Shot;
            int step=code/scale;
            return step>=low && step<=high ? step : Recipe.Shot;
        }
        static int Level(int[] codes,int code)
        {
            int index=Array.IndexOf(codes,code);
            return index<0 ? Recipe.Shot : index-4;
        }
        internal static Recipe Decode(Dictionary<int,int[]> tags)
        {
            var result=new Recipe();
            int film, saturation=Value(tags,0x1003);
            if(Monochrome.TryGetValue(saturation,out film)) result.Film=film;
            else
            {
                if(Films.TryGetValue(Value(tags,0x1401),out film)) result.Film=film;
                result.Color=Level(Color,saturation);
            }
            int wb,kelvin=Step(Value(tags,0x1005),10,250,1000);
            if(kelvin!=Recipe.Shot) result.Kelvin=kelvin*10;
            if(Modes.TryGetValue(Value(tags,0x1002),out wb) && (wb!=0x8007 || kelvin!=Recipe.Shot))
            {
                result.WB=wb;
                int[] shift;
                if(tags.TryGetValue(0x100a,out shift) && shift!=null && shift.Length==2)
                {
                    int r=Step(shift[0],20,-9,9), b=Step(shift[1],20,-9,9);
                    if(r!=Recipe.Shot && b!=Recipe.Shot) { result.Red=r; result.Blue=b; }
                }
            }
            int dr=Value(tags,0x1403);
            if(dr!=100 && dr!=200 && dr!=400) dr=Value(tags,0x140b);
            if(dr==100 || dr==200 || dr==400) result.DynamicRange=dr;
            result.Highlights=Step(Value(tags,0x1041),-8,-4,8);
            result.Shadows=Step(Value(tags,0x1040),-8,-4,8);
            result.Sharpness=Level(Sharpness,Value(tags,0x1001));
            result.Noise=Level(Noise,Value(tags,0x100e));
            result.Clarity=Step(Value(tags,0x100f),1000,-5,5);
            result.Chrome=Step(Value(tags,0x1048),32,0,2);
            result.ChromeBlue=Step(Value(tags,0x104e),32,0,2);
            int grain=Value(tags,0x1047), size=Value(tags,0x104c);
            result.Grain=grain==16?1:grain==48?2:Step(grain,32,0,2);
            if(size==16 || size==32) result.GrainSize=size==16?0:1;
            else if(grain==16 || grain==48) result.GrainSize=0;
            result.LensModulation=Step(Value(tags,0x1045),1,0,1);
            result.MonoWC=Step(Value(tags,0x1049),1,-18,18);
            result.MonoMG=Step(Value(tags,0x104b),1,-18,18);
            // Exposure bias in EXIF has already affected capture. RAW push/pull starts at zero.
            if(tags.Count>0) result.Exposure=0;
            return result;
        }
    }
}
