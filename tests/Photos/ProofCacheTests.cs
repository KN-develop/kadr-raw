using System;
using System.IO;
using System.Linq;

namespace RawDesk
{
    internal static class ProofCacheTests
    {
        static void Check(bool ok,string detail)
        {
            if(!ok) throw new Exception("Proof cache: "+detail);
        }

        static Frame FrameAt(string path)
        {
            var file=new FileInfo(path);
            return new Frame {FilePath=file.FullName,Length=file.Length,WriteUtcTicks=file.LastWriteTimeUtc.Ticks};
        }

        internal static void Run()
        {
            var root=Directory.CreateDirectory(Path.Combine("build","preview-cache-"+Guid.NewGuid().ToString("N")));
            try
            {
                var cache=new ProofCache(root.FullName);
                var jpeg=PreviewTests.Jpeg(1);
                var file=Path.Combine(root.FullName,"one.RAF");
                var other=Path.Combine(root.CreateSubdirectory("other").FullName,"one.RAF");
                File.WriteAllBytes(file,PreviewTests.Raf(jpeg));
                File.Copy(file,other);
                var a=FrameAt(file); var b=FrameAt(other);
                var settings=new Recipe {Name="Film",WB=2,Red=3,Blue=-1,Exposure=2};
                var full=cache.PathFor(a,settings,false);
                var fast=cache.PathFor(a,settings,true);
                var another=cache.PathFor(b,settings,false);
                Check(full!=fast && full!=another,"size or full path ignored");
                var updated=settings.Copy();
                updated.Name="Renamed"; updated.Folder="Archive"; updated.Notes="New notes";
                Check(cache.PathFor(a,updated,false)==full,"metadata invalidated a valid picture");
                updated.Exposure++;
                Check(cache.PathFor(a,updated,false)!=full,"EV missing from key");
                updated.Exposure--; updated.Pair(4).R=1;
                Check(cache.PathFor(a,updated,false)!=full,"missing an inactive WB pair");
                updated.Pair(4).R=0; updated.Sharpness=1;
                var changed=cache.PathFor(a,updated,false);
                Check(changed!=full,"manual adjustments missing from key");
                var temp=Path.Combine(root.FullName,"tmp.jpg");
                Action<Frame,string> save=(frame,path)=>
                {
                    File.WriteAllBytes(temp,jpeg);
                    Check(cache.Save(frame,path,temp) && cache.Available(frame,path) && !File.Exists(temp),
                        "could not retain the camera JPEG");
                };
                save(a,full); save(a,fast); save(b,another);
                var keep=Path.Combine(Path.GetDirectoryName(full),"personal.jpg");
                File.Copy(full,keep);
                save(a,changed);
                Check(cache.Trim(long.MaxValue,changed) && !File.Exists(full) && File.Exists(fast) &&
                    File.Exists(another),"a replacement removed the wrong size or RAF");
                var past=DateTime.UtcNow.AddDays(-2);
                File.SetLastWriteTimeUtc(another,past);
                File.SetLastWriteTimeUtc(fast,past.AddHours(1));
                cache.Touch(another);
                Check(cache.Trim(jpeg.LongLength*2) && !File.Exists(fast) && File.Exists(another) &&
                    File.Exists(changed),"oldest unused preview did not expire first");
                save(a,fast);
                Check(cache.Forget(new[]{a}) && !File.Exists(fast) && !File.Exists(changed) &&
                    File.Exists(another),"reset must forget both qualities for just one frame");
                File.SetLastWriteTimeUtc(other,past);
                Check(!cache.Available(b,another) && cache.PathFor(FrameAt(other),settings,false)!=another,
                    "replaced RAF matched an old proof");
                Check(cache.Trim(0) && !File.Exists(another) && File.ReadAllBytes(keep).SequenceEqual(jpeg)
                    && File.Exists(file) && File.Exists(other),"clear touched unrelated files");
                Console.WriteLine("Proof cache OK: file identity, settings, quality, replacement, LRU limit, reset and clear.");
            }
            finally { TestSuite.DeleteTestDirectory(root.FullName); }
        }
    }
}
