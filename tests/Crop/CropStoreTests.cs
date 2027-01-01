using System;
using System.IO;
using System.Linq;

namespace RawDesk
{
    internal static class CropStoreTests
    {
        static void Require(bool ok,string reason)
        {
            if(!ok) throw new Exception("Crop store: "+reason);
        }
        static void Reject(Action action,string reason)
        {
            try { action(); }
            catch(InvalidDataException) { return; }
            throw new Exception("Crop store accepted "+reason);
        }
        static void Protected(string raw,string reason)
        {
            string path=CropStore.PathFor(raw);
            byte[] original=File.ReadAllBytes(path);
            Reject(()=>CropStore.Read(raw),reason);
            Reject(()=>CropStore.Save(raw,new Crop()),"overwriting "+reason);
            Require(original.SequenceEqual(File.ReadAllBytes(path)),"damaged "+reason);
        }

        static void PerspectiveRoundTrip(string raw,string path)
        {
            // An unchanged transform can still have a setting worth keeping.
            var crop=new Crop();
            crop.Perspective.Constrain=false;
            CropStore.Save(raw,crop);
            var read=CropStore.Read(raw);
            Require(read.Perspective.IsIdentity && !read.Perspective.Constrain &&
                read.Perspective.Lines.Length==0,"perspective-only settings not restored");

            crop.Width=.75; crop.Left=.125; crop.Aspect="3:2"; crop.Angle=3;
            var p=crop.Perspective;
            p.Mode=PerspectiveMode.Guided;
            p.A=1.0/7; p.B=-.19; p.P=1.0/17; p.Q=-.017;
            p.Vertical=20; p.Horizontal=-9; p.Rotate=2.75; p.Aspect=-13; p.Scale=126;
            p.OffsetX=-6; p.OffsetY=8; p.Projection=31;
            p.Lines=new[] {
                new GuideLine(.25,0,.125,1,true), new GuideLine(0,.375,1,.5,false),
                new GuideLine(2.0/3,.875,.7,.125,true), new GuideLine(1,.75,0,.875,false)
            };
            CropStore.Save(raw,crop);
            string valid=File.ReadAllText(path);
            read=CropStore.Read(raw);
            var q=read.Perspective;
            Require(valid.Contains("kadr:Version=\"2\"") && read.Width==crop.Width && read.Left==crop.Left &&
                read.Aspect==crop.Aspect && read.Angle==crop.Angle && q.Mode==p.Mode &&
                q.A==p.A && q.B==p.B && q.P==p.P && q.Q==p.Q && q.Vertical==p.Vertical &&
                q.Horizontal==p.Horizontal && q.Rotate==p.Rotate && q.Aspect==p.Aspect && q.Scale==p.Scale &&
                q.OffsetX==p.OffsetX && q.OffsetY==p.OffsetY && q.Projection==p.Projection &&
                q.Constrain==p.Constrain && q.Lines.SequenceEqual(p.Lines),"v2 crop, fitted map and ordered guides");

            foreach(var bad in new[] {
                new Perspective { P=double.NaN }, new Perspective { Rotate=11 },
                new Perspective { Lines=new[]{new GuideLine(0,.1,1,.1,true)} }
            }) Reject(()=>CropStore.Save(raw,new Crop { Perspective=bad }),"invalid perspective");
            Require(File.ReadAllText(path)==valid,"invalid perspective changed a valid file");
            foreach(var bad in new[] {
                valid.Replace("kadr:Version=\"2\"","kadr:Version=\"1\""),
                valid.Replace("kadr:Version=\"2\"","kadr:Version=\"3\""),
                valid.Replace("Guided","Unknown"),valid.Replace("Guided","5"),
                valid.Replace("kadr:Rotate=\"2.75\"","kadr:Rotate=\"NaN\""),
                valid.Replace("kadr:Scale=","kadr:FutureScale="),
                valid.Replace("kadr:X1=\"0.25\"","kadr:X1=\"1.25\""),
                valid.Replace("kadr:X2=","kadr:Unknown=\"0\" kadr:X2="),
                valid.Replace("</rdf:Seq>","<kadr:Extra/></rdf:Seq>")
            })
            {
                Require(bad!=valid,"fixture did not modify the perspective");
                File.WriteAllText(path,bad);
                Protected(raw,"unrecognized or invalid perspective");
            }
            File.WriteAllText(path,valid);
        }

        static void Run(string root)
        {
            string raw=Path.Combine(root,"снимок №1.RAF"),path=CropStore.PathFor(raw);
            string adobe=Path.ChangeExtension(raw,".xmp");
            File.WriteAllText(raw,"raw");
            File.WriteAllText(adobe,"existing XMP");
            Require(Path.GetDirectoryName(path)==Path.Combine(Store.Root,"crops") &&
                path==CropStore.PathFor(raw.ToUpperInvariant()) && CropStore.Read(raw).IsEmpty,"portable crop path");
            CropStore.Save(raw,new Crop());
            Require(!File.Exists(path),"reset created a file");
            PerspectiveRoundTrip(raw,path);

            var crop=new Crop { Left=.125,Top=.2,Width=.625,Height=.8,Angle=-45,Turns=3,
                FlipX=true,FlipY=true,Aspect="3:2 & «свой»" };
            CropStore.Save(raw,crop);
            var read=CropStore.Read(raw);
            Require(File.ReadAllText(path).Contains("kadr:Version=\"1\"") && read.Perspective.IsDefault,
                "ordinary crop did not revert to v1");
            Require(read.Left==crop.Left && read.Top==crop.Top && read.Width==crop.Width &&
                read.Height==crop.Height && read.Angle==-45 && read.Turns==3 &&
                read.FlipX && read.FlipY && read.Aspect==crop.Aspect,"round trip");
            crop.Angle=45; crop.FlipX=false; crop.Aspect="";
            CropStore.Save(raw,crop);
            read=CropStore.Read(raw);
            Require(read.Angle==45 && !read.FlipX && read.FlipY,"atomic replace");
            Require(read.Aspect=="","saved free aspect was locked on load");
            string valid=File.ReadAllText(path);
            foreach(var bad in new[] {
                new Crop{Left=double.NaN}, new Crop{Height=double.PositiveInfinity},
                new Crop{Angle=double.NegativeInfinity}, new Crop{Width=0}, new Crop{Height=-1},
                new Crop{Top=.25,Height=.8}, new Crop{Left=.5,Width=.6}, new Crop{Turns=-1},
                new Crop{Turns=4}, new Crop{Angle=-45.1}, new Crop{Angle=46}, new Crop{Aspect=new string('x',33)}
            }) Reject(()=>CropStore.Save(raw,bad),"invalid crop");
            Require(File.ReadAllText(path)==valid,"invalid save changed a valid file");

            string[] malformed={
                "<xmp/>","<broken",new string('x',20000),"<!DOCTYPE x:xmpmeta [<!ENTITY v '1'>]>"+valid,
                valid.Replace("kadr:Version=\"1\"","kadr:Version=\"2\""),
                valid.Replace("kadr:Version=","kadr:Extra=\"foreign\" kadr:Version="),
                valid.Replace("kadr:Left=\"0.125\"","kadr:Left=\"NaN\""),
                valid.Replace("kadr:Height=\"0.8\"","kadr:Height=\"1.1\""),
                valid.Replace("kadr:Turns=\"3\"","kadr:Turns=\"999999999999\"")
            };
            foreach(string text in malformed)
            {
                Require(text!=valid,"fixture did not modify the XMP");
                File.WriteAllText(path,text);
                Protected(raw,"unrecognized or invalid XMP");
            }
            File.WriteAllText(path,valid);
            DateTime stamp=File.GetLastWriteTimeUtc(raw);
            File.SetLastWriteTimeUtc(raw,stamp.AddMinutes(-2));
            Protected(raw,"timestamp changed");
            File.WriteAllText(raw,"new raw");
            File.SetLastWriteTimeUtc(raw,stamp);
            Protected(raw,"length changed");
            File.WriteAllText(raw,"raw");
            File.SetLastWriteTimeUtc(raw,stamp);
            CropStore.Save(raw,new Crop());
            Require(CropStore.Read(raw).IsEmpty,"reset");
            Require(File.ReadAllText(raw)=="raw" && File.ReadAllText(adobe)=="existing XMP","source or Adobe XMP changed");
            Require(Directory.GetFiles(root).Length==2 && Directory.GetFiles(Path.GetDirectoryName(path)).Length==1,
                "unexpected sidecar or temporary file");

            var other=Path.Combine(Directory.CreateDirectory(Path.Combine(root,"other")).FullName,Path.GetFileName(raw));
            File.Copy(raw,other);
            File.SetLastWriteTimeUtc(other,stamp);
            CropStore.Save(other,crop);
            Require(CropStore.PathFor(other)!=path && !CropStore.Read(other).IsEmpty && CropStore.Read(raw).IsEmpty,
                "same filename in another folder shared the crop");

            string legacy=other+".kadr.xmp",local=CropStore.PathFor(other);
            File.Move(local,legacy);
            var original=File.ReadAllBytes(legacy);
            Require(CropStore.Read(other).Angle==45 && !File.Exists(local),"legacy read changed storage");
            CropStore.Save(other,new Crop());
            Require(File.Exists(local) && CropStore.Read(other).IsEmpty,"reset did not override legacy XMP");
            crop.Angle=15;
            CropStore.Save(other,crop);
            Require(CropStore.Read(other).Angle==15 && original.SequenceEqual(File.ReadAllBytes(legacy)),
                "legacy XMP modified or preferred over portable crop");
            File.WriteAllText(local,"<broken");
            Protected(other,"damaged local crop with valid legacy XMP");
            File.Delete(local);
            File.SetLastWriteTimeUtc(other,stamp.AddMinutes(-2));
            Reject(()=>CropStore.Read(other),"legacy XMP for another version of the RAF");
            Reject(()=>CropStore.Save(other,new Crop()),"reset of a mismatched legacy XMP");
            Require(!File.Exists(local) && original.SequenceEqual(File.ReadAllBytes(legacy)),"damaged mismatched legacy XMP");
        }

        internal static void Check()
        {
            string root=Directory.CreateDirectory(Path.Combine("build","crops-"+Guid.NewGuid().ToString("N"))).FullName;
            string prior=Store.Root;
            try
            {
                Store.Root=Path.Combine(root,"app","data");
                Run(Directory.CreateDirectory(Path.Combine(root,"photos")).FullName);
                Console.WriteLine("Crop store OK: portable XMP, legacy fallback, reset, folder isolation, identity and safe replace.");
            }
            finally
            {
                Store.Root=prior;
                TestSuite.DeleteTestDirectory(root);
            }
        }
    }
}
