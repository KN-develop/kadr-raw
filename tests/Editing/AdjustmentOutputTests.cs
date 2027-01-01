using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace RawDesk
{
    internal static class AdjustmentOutputTests
    {
        static void Check(bool success,string detail)
        {
            if(!success) throw new Exception("Photo edits: "+detail);
        }

        static Frame FileFrame(string path)
        {
            var file=new FileInfo(path);
            return new Frame { FilePath=path,Length=file.Length,WriteUtcTicks=file.LastWriteTimeUtc.Ticks };
        }

        static void Reject(Action action)
        {
            try { action(); }
            catch(InvalidDataException) { return; }
            throw new Exception("Invalid photo edits accepted");
        }

        static void Storage(string folder)
        {
            string path=Path.Combine(folder,"Edited.RAF");
            File.WriteAllBytes(path,PreviewTests.Raf(PreviewTests.Jpeg(6)));
            var frame=FileFrame(path);
            var crop=new Crop();
            crop.Edits["Exposure"]=-1.25;
            crop.Edits.Curves[2]=new[]{new Point(0,0),new Point(60.5,50),new Point(255,255)};
            var clone=crop.Copy();
            clone.Edits["Exposure"]=2;
            clone.Edits.Curves[2][1]=new Point(70,80);
            Check(!crop.IsEmpty && crop.ChangesPixels && crop.Edits["Exposure"]==-1.25 &&
                crop.Edits.Curves[2][1].X==60.5,"Mutable settings shared between drafts");
            CropStore.Save(frame,crop);
            Check(CropStore.Read(frame).Edits.Same(crop.Edits),"Adjustments without framing");
            crop.Width=.5;
            crop.Perspective.Rotate=2;
            CropStore.Save(frame,crop);
            var loaded=CropStore.Read(path);
            Check(loaded.Width==.5 && loaded.Perspective.Rotate==2 && loaded.Edits.Same(crop.Edits),
                "Adjustments with perspective and framing");

            var sidecar=CropStore.PathFor(path);
            string valid=File.ReadAllText(sidecar);
            foreach(var bad in new[] {
                valid.Replace("kadr:Version=\"3\"","kadr:Version=\"2\""),
                valid.Replace("Exposure=","Unknown="), valid.Replace("Exposure=","Exposure=1|Exposure="),
                valid.Replace("kadr:Values=","kadr:Other=\"1\" kadr:Values="),
                valid.Replace("</kadr:Perspective>","</kadr:Perspective><kadr:Extra/>") })
            {
                Check(valid!=bad,"Invalid test fixture");
                File.WriteAllText(sidecar,bad);
                Reject(()=>CropStore.Read(frame));
                Reject(()=>CropStore.Save(frame,new Crop()));
                Check(File.ReadAllText(sidecar)==bad,"Overwrote unrecognized data");
            }
            File.WriteAllText(sidecar,valid);
            CropStore.Save(frame,new Crop());
            Check(CropStore.Read(frame).IsEmpty,"Clearing adjustments");
        }

        static int Sample(BitmapSource image)
        {
            var pixels=new byte[3];
            var rgb=new FormatConvertedBitmap(image,PixelFormats.Bgr24,null,0);
            rgb.CopyPixels(new Int32Rect(image.PixelWidth/4,image.PixelHeight/4,1,1),pixels,3,0);
            return pixels[1];
        }

        static void Export(string path)
        {
            var frame=FileFrame(path);
            var original=File.ReadAllBytes(path);
            var crop=new Crop();
            crop.Edits["Exposure"]=-1;
            CropStore.Save(frame,crop);
            var draft=CropStore.Read(frame);
            Check(draft.Edits.Same(crop.Edits),"Draft "+frame.Name);
            var source=Preview.Decode(path,0);
            var preview=CropRenderer.Apply(source,draft);
            int expected=Sample(preview);
            Check(expected<Sample(source)-8 && Math.Abs(Sample(Preview.Thumbnail(frame,200))-expected)<4,
                "Viewer or thumbnail missing a correction "+frame.Name);
            string copy=EditedImage.Save(frame,draft,false,allowRafPreview:true);
            var saved=Preview.Decode(copy,0);
            Check(saved.PixelWidth==preview.PixelWidth && saved.PixelHeight==preview.PixelHeight &&
                Math.Abs(Sample(saved)-expected)<5,"Preview/export mismatch "+frame.Name);
            if(frame.IsRaw)
            {
                Check(Path.GetExtension(copy)==".jpg" && !EditedImage.CanReplace(frame,crop),"RAW options");
                bool refused=false;
                try { EditedImage.Save(frame,draft,true,allowRafPreview:true); }
                catch(NotSupportedException) { refused=true; }
                Check(refused,"RAW replacement allowed");
            }
            Check(File.ReadAllBytes(path).SequenceEqual(original),"Changed original "+frame.Name);
        }

        static void Formats(string folder)
        {
            foreach(string ext in new[]{"RAF","NEF","CR2","CR3","ARW","SR2","SRF","DNG","RAW","JPG","JPEG"})
            {
                string path=Path.Combine(folder,ext+"."+ext);
                byte[] jpeg=PreviewTests.Jpeg(6);
                File.WriteAllBytes(path,ext=="RAF"?PreviewTests.Raf(jpeg):ext=="JPG" || ext=="JPEG"?jpeg:
                    RawPreviewTests.Sample("."+ext));
                Export(path);
            }
            var image=BitmapSource.Create(48,32,96,96,PixelFormats.Bgr24,null,
                Enumerable.Repeat((byte)120,48*32*3).ToArray(),48*3);
            foreach(string ext in new[]{"PNG","BMP","TIF","TIFF"})
            {
                string path=Path.Combine(folder,ext+"."+ext);
                BitmapEncoder encoder;
                if(ext=="PNG") encoder=new PngBitmapEncoder();
                else if(ext=="BMP") encoder=new BmpBitmapEncoder();
                else encoder=new TiffBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                using(var file=File.Create(path)) encoder.Save(file);
                Export(path);
            }
            string deep=Path.Combine(folder,"Gray16.png");
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(48,32,96,96,PixelFormats.Gray16,null,new ushort[48*32],96)));
            using(var file=File.Create(deep)) png.Save(file);
            var crop=new Crop();
            crop.Edits["Exposure"]=1;
            Check(!EditedImage.CanReplace(FileFrame(deep),crop),"Depth loss on replacement");

            byte[] data=PreviewTests.Jpeg(6);
            var inactive=new Crop();
            inactive.Edits["Radius"]=1.5;
            Check(!inactive.IsEmpty && !inactive.ChangesPixels && CropRenderer.Jpeg(data,inactive)==data,
                "Inactive parameter forced JPEG recompression");
            var geometry=new Crop { Width=.5,Turns=1 };
            geometry.Perspective.Vertical=15;
            var combined=geometry.Copy();
            combined.Edits["Vignette"]=-80;
            var expected=AdjustmentRenderer.Apply(CropRenderer.Apply(image,geometry),combined.Edits);
            Check(Sample(expected)==Sample(CropRenderer.Apply(image,combined)),"Vignette applied before geometry");
        }

        static void ThumbnailSource(string folder)
        {
            string path=Path.Combine(folder,"Proof.RAF"),jpeg=Path.Combine(folder,"proof-temp.jpg");
            File.WriteAllBytes(path,PreviewTests.Raf(PreviewTests.Jpeg(6)));
            File.WriteAllBytes(jpeg,PreviewTests.Jpeg(1,48,32));
            var frame=FileFrame(path);
            var cache=new ProofCache(Store.Root);
            var queue=new ThumbQueue(Dispatcher.CurrentDispatcher,null,cache);
            frame.Queue=queue;
            frame.ActiveProof=Preview.Decode(jpeg,0);
            Check(cache.Save(frame,cache.PathFor(frame,new Recipe(),false),jpeg),"Saving a test camera proof");
            int updates=0;
            frame.PropertyChanged+=delegate
            {
                if(frame.ThumbEdge==0) queue.Ask(frame);
                else updates++;
            };
            queue.Ask(frame);
            // The first proof is still being decoded, or waiting on the UI thread.
            queue.LocalPreview=true;
            queue.Invalidate(frame);
            TestSuite.Wait(()=>updates>=1,"Switching to the embedded RAF preview");
            Check(updates==1 && frame.Small.PixelWidth==64,"Published an obsolete camera thumbnail");
            frame.ActiveProof=null;
            queue.Invalidate(frame);
            TestSuite.Wait(()=>updates>=2,"Ignoring cached proof in Editing");
            Check(updates==2 && frame.Small.PixelWidth==64,"Local edit displayed a cached camera result");
            queue.LocalPreview=false;
            queue.Invalidate(frame);
            TestSuite.Wait(()=>updates>=3,"Restoring the camera thumbnail");
            Check(updates==3 && frame.Small.PixelWidth==48,"Cached proof lost after leaving Editing");
        }

        internal static void Run()
        {
            string previous=Store.Root;
            var root=Directory.CreateDirectory(Path.Combine("build","edit-output-"+Guid.NewGuid().ToString("N")));
            try
            {
                Store.Root=Path.Combine(root.FullName,"data");
                Storage(root.FullName);
                Formats(root.FullName);
                ThumbnailSource(root.FullName);
                Console.WriteLine("Photo edits OK: XMP, drafts, thumbnails and export for all supported file types.");
            }
            finally { Store.Root=previous; TestSuite.DeleteTestDirectory(root.FullName); }
        }
    }
}
