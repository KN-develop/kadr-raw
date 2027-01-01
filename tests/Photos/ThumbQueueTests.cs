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
        static void CroppedRaf()
        {
            string prior=Store.Root;
            string root=Directory.CreateDirectory(Path.Combine("build","thumb-"+Guid.NewGuid().ToString("N"))).FullName;
            Store.Root=root;
            try
            {
                string path=Path.Combine(root,"Test.RAF");
                File.WriteAllBytes(path,PreviewTests.Raf(PreviewTests.Jpeg(6,1536,1024)));
                // EXIF rotation, another quarter turn and a flip put the brightest quadrant at top right.
                CropStore.Save(path,new Crop { Turns=1,FlipX=true,Left=.625,Top=.125,Width=.25,Height=.25,Angle=5 });
                var queue=new ThumbQueue(Dispatcher.CurrentDispatcher);
                var frame=new Frame { FilePath=path,Queue=queue };
                int updates=0;
                frame.PropertyChanged+=delegate
                {
                    // Simulate the visible card asking for its source on invalidation.
                    if(frame.ThumbEdge==0) queue.Ask(frame);
                    else updates++;
                };
                queue.Ask(frame);
                TestSuite.Wait(()=>updates==1,"Saved crop before the RAF is selected");
                Check(frame.Small!=null && frame.Small.PixelWidth==240 && frame.Small.PixelHeight==160,
                    "Tight crop lost resolution or orientation");
                var pixel=new byte[3];
                frame.Small.CopyPixels(new System.Windows.Int32Rect(120,80,1,1),pixel,3,0);
                Check(Math.Abs(pixel[0]-230)<8,"Wrong crop region after rotation and flip");
                queue.Edge=384;
                queue.Ask(frame);
                TestSuite.Wait(()=>updates==2,"Resize cropped thumbnail");
                Check(frame.Small.PixelWidth==384 && frame.Small.PixelHeight==256,"Crop blocked a resolution upgrade");

                queue.Edge=512;
                queue.Ask(frame);
                CropStore.Save(path,new Crop());
                queue.Invalidate(frame);
                TestSuite.Wait(()=>updates>=3,"Reset while resizing");
                Check(updates==3 && frame.Small.PixelHeight==512 && frame.Small.PixelWidth<512,
                    "Superseded thumbnail published after reset");
                File.WriteAllText(CropStore.PathFor(path),"<broken");
                queue.Invalidate(frame);
                TestSuite.Wait(()=>updates==4,"Damaged crop fallback");
                Check(!frame.Error && frame.Small.PixelHeight==512,"Damaged crop hid a readable RAF");
            }
            finally { Store.Root=prior; Directory.Delete(root,true); }
        }

        internal static void Run()
        {
            CroppedRaf();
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
