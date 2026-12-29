using System;
using System.Collections.Generic;
using System.Linq;

namespace RawDesk
{
    internal static class PairingTests
    {
        static Frame File(string path) { return new Frame { FilePath=path }; }
        static void Check(bool ok,string detail) { if(!ok) throw new Exception("Pairing: "+detail); }

        internal static void Run()
        {
            var raw=File("DSCF001.RaF");
            var original=File("dscf001.JPEG");
            var copy=File("DSCF001_1.jpg");
            var second=File("DSCF001_2.JpEg");
            var other=File("DSCF001-edit.JPG");
            var roll=Frame.Ordered(new[]{copy,other,second,original,raw}).ToArray();
            Check(roll.SequenceEqual(new[]{raw,original,copy,second,other}),"Separate adjacent cards");
            Check(roll.Take(4).All(f=>f.PairRaw==raw),"Same source for original and numbered JPEGs");
            Check(roll.Skip(1).Take(3).All(f=>raw.PairHint.Contains(f.Name) && f.PairHint.Contains(raw.Name)),
                "Companion filenames in tooltips");
            Check(other.PairRaw==null && other.PairHint==null,"Unrelated filename");
            Frame.LinkVisible(roll.ToList());
            Check(raw.LinkRight && original.LinkLeft && original.LinkRight && copy.LinkLeft && copy.LinkRight &&
                second.LinkLeft && !second.LinkRight && !other.LinkLeft,"Multiple JPEG connectors");
            Frame.LinkVisible(new List<Frame>{copy,second,other});
            Check(!copy.LinkLeft && !copy.LinkRight && !second.LinkLeft,"Connecting JPEGs when RAF is hidden");

            var numbered=File("DSCF001_1.RAF");
            roll=Frame.Ordered(new[]{copy,raw,numbered,original}).ToArray();
            Check(copy.PairRaw==numbered && original.PairRaw==raw,"Prefer exact name");
            var origins=new Dictionary<Frame,Frame>{{copy,raw}};
            roll=Frame.Ordered(roll,origins).ToArray();
            Check(copy.PairRaw==raw && numbered.PairRaw==null && numbered.PairHint==null,"Known export origin");
            roll=Frame.Ordered(new[]{copy,numbered},origins).ToArray();
            Check(copy.PairRaw==numbered,"Ignore removed export origin");
            roll=Frame.Ordered(new[]{original,numbered}).ToArray();
            Check(roll.First()==numbered && original.PairRaw==numbered,"Suffix on RAF");
            roll=Frame.Ordered(new[]{original,numbered,File("DSCF001_2.raf")}).ToArray();
            Check(roll.All(f=>f.PairRaw==null && f.PairHint==null),"Ambiguous RAF or stale relationship");

            var sony=File("DSCF001.ArW");
            roll=Frame.Ordered(new[]{sony,raw,original,copy},origins).ToArray();
            Check(original.PairRaw==null && copy.PairRaw==raw && sony.PairRaw==null,
                "Only a known export can resolve two RAW formats with the same name");
            roll=Frame.Ordered(new[]{sony,original}).ToArray();
            Check(sony.IsRaw && !sony.IsRaf && original.PairRaw==sony && original.PairHint.Contains("ARW"),
                "Sony RAW pairing or tooltip");

            roll=Frame.Ordered(new[]{File("IMG_0001.raf"),File("IMG_0002.jpg"),File("IMG.JPG"),
                File("A_1.raf"),File("A_2.jpg"),File(@"one\B.RAF"),File(@"two\b.jpg")}).ToArray();
            Check(roll.All(f=>f.PairRaw==null),"Different frames or folders");

            var many=Enumerable.Range(1,3000).SelectMany(i=>new[]{File("X"+i+"_1.jpg"),File("X"+i+".RAF")});
            roll=Frame.Ordered(many).ToArray();
            Check(roll.Length==6000,"Large roll size");
            for(int i=0;i<roll.Length;i+=2)
                Check(roll[i].IsRaw && roll[i+1].PairRaw==roll[i] && roll[i+1].Stem==roll[i].Stem+"_1",
                    "Large roll grouping");
            Console.WriteLine("Pairing OK: names, suffixes, explicit origins, ambiguity, removal and 6000 files.");
        }
    }
}
