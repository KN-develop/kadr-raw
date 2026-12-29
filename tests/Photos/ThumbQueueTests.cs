using System;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace RawDesk
{
    internal static class ThumbQueueTests
    {
        static void Check(bool ok,string detail) { if(!ok) throw new Exception("Thumbnails: "+detail); }
        internal static void Run()
        {
            string path=Path.Combine("build","thumb-"+Guid.NewGuid().ToString("N")+".jpg");
            try
            {
                var encoder=new JpegBitmapEncoder();
                var image=BitmapSource.Create(768,768,96,96,PixelFormats.Gray8,null,new byte[768*768],768);
                encoder.Frames.Add(BitmapFrame.Create(image));
                using(var file=File.Create(path)) encoder.Save(file);
                var queue=new ThumbQueue(Dispatcher.CurrentDispatcher);
                var frame=new Frame { FilePath=path,Queue=queue };
                int updates=0;
                frame.PropertyChanged+=delegate { updates++; };
                queue.Ask(frame);
                TestSuite.Wait(()=>frame.Small!=null,"First thumbnail");
                var original=frame.Small;
                Check(original.PixelWidth==240,"Default resolution");
                queue.Edge=384;
                Check(frame.Thumb==original,"Old thumbnail disappeared during resize");
                queue.Edge=512;
                queue.Ask(frame); queue.Ask(frame);
                TestSuite.Wait(()=>frame.Small.PixelWidth==512,"Upgrade while a smaller decode is running");
                Check(updates==3,"Duplicate or lost requests");
                queue.Edge=240;
                queue.Ask(frame);

                queue.Edge=768;
                var batch=Enumerable.Range(0,32).Select(i=>new Frame { FilePath=path,Queue=queue }).ToArray();
                int done=0;
                foreach(var item in batch)
                {
                    item.PropertyChanged+=delegate { done++; };
                    queue.Ask(item);
                }
                TestSuite.Wait(()=>done==batch.Length,"Large thumbnail cache");
                Check(updates==3 && frame.Small==null && batch.Count(f=>f.Small!=null)<batch.Length,
                    "Unnecessary downgrade or missing cache eviction");
                queue.Edge=240;
                queue.Ask(frame);
                TestSuite.Wait(()=>frame.Small!=null,"Reload after eviction");
                var reloaded=frame.Small;

                File.WriteAllBytes(path,PreviewTests.Jpeg(6));
                var tiny=new Frame { FilePath=path,Queue=queue };
                queue.Ask(tiny);
                TestSuite.Wait(()=>tiny.Small!=null,"Small original");
                File.Delete(path);
                queue.Edge=768;
                queue.Ask(tiny); queue.Ask(frame);
                TestSuite.Wait(()=>frame.Error,"Unavailable larger preview");
                Check(!tiny.Error && frame.Thumb==reloaded,"Retried native size or lost fallback preview");
                Console.WriteLine("Thumbnails OK: resizing, in-flight upgrades, cache eviction and fallback.");
            }
            finally { File.Delete(path); }
        }
    }
}
