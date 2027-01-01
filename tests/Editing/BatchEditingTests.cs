using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path=System.IO.Path;

namespace RawDesk
{
    internal static class BatchEditingTests
    {
        sealed class ClipboardProbe : IImageClipboard
        {
            public bool Used;
            public IDataObject Read() { Used=true; return null; }
            public void Write(IDataObject data) { Used=true; }
        }

        static void Check(bool success,string detail)
        {
            if(!success) throw new Exception("Batch editing: "+detail);
        }

        static void Press(Shell shell,string name)
        {
            var button=shell.Q<Button>(name);
            Check(button!=null && button.IsEnabled && button.IsVisible,"Unavailable "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            TestSuite.Wait(()=>!shell.ApplyingPhotoEdits,name);
            shell.Win.UpdateLayout();
        }

        static void Select(Shell shell,Frame frame,bool add)
        {
            var strip=shell.Q<ListBox>("Strip");
            shell.SelectCard(strip.Items.IndexOf(frame),add?ModifierKeys.Control:ModifierKeys.None);
            TestSuite.Wait(()=>frame.IsCurrent && shell.Q<Image>("Picture").Source!=null,"Display "+frame.Name);
        }

        static int Sample(BitmapSource image)
        {
            if(image==null) return -1;
            var rgb=new FormatConvertedBitmap(image,PixelFormats.Bgr24,null,0);
            var bytes=new byte[3];
            rgb.CopyPixels(new Int32Rect(image.PixelWidth*3/4,image.PixelHeight/4,1,1),bytes,3,0);
            return bytes[1];
        }

        static void CheckPasted(Shell shell,Frame[] frames,Adjustments copied,bool applied)
        {
            var source=CropStore.Read(frames[0]);
            var raf=CropStore.Read(frames[1]);
            var nef=CropStore.Read(frames[2]);
            var jpeg=CropStore.Read(frames[3]);
            Check(source.Edits["Exposure"]==1.5 && !source.Edits.CurveChanged(1),"Paste modified its selected source");
            Check(raf.Left==.125 && raf.Width==.75 && raf.Perspective.Vertical==12 &&
                nef.Perspective.IsDefault && !nef.HasFraming && jpeg.Perspective.IsDefault && !jpeg.HasFraming,
                "Paste or undo transferred geometry");
            if(applied)
                Check(new[]{raf,nef,jpeg}.All(c=>c.Edits.Same(copied)),"Missing snapshot, stale curve or unreset controls");
            else
                Check(raf.Edits["Saturation"]==31 && !raf.Edits.Changed("Exposure") && !raf.Edits.CurveChanged(1) &&
                    nef.IsEmpty && jpeg.IsEmpty,"Undo did not restore individual edits");
            Check(frames[3].IsCurrent && shell.SelectedFrames().SequenceEqual(frames.Take(4)) &&
                shell.Q<Ellipse>("ToolCurvesMark").IsVisible==applied &&
                shell.Q<Ellipse>("ToolBasicMark").IsVisible==applied,"Source, selection or markers after paste");
            int expected=Sample(CropRenderer.Apply(Preview.Decode(frames[3].FilePath,0),jpeg));
            TestSuite.Wait(delegate
            {
                var image=shell.Q<Image>("Picture").Source as BitmapSource;
                return image!=null && frames[3].Small!=null && frames[3].HasImageDraft==applied &&
                    Math.Abs(Sample(image)-expected)<3 && Math.Abs(Sample(frames[3].Small)-expected)<3;
            },"Updated preview, filmstrip and draft mark");
        }

        static void Preset(Shell shell,Frame[] frames,string folder)
        {
            // A sparse preset resets one existing value and sets another.
            // Other controls, pending local edits and geometry belong to each target.
            shell.Q<Slider>("EditVibrance").Value=17;
            string path=Path.Combine(folder,"partial.xmp");
            File.WriteAllText(path,@"<rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#'>
                <rdf:Description xmlns:crs='http://ns.adobe.com/camera-raw-settings/1.0/'
                    crs:PresetType='Normal' crs:Exposure2012='0' crs:HueAdjustmentBlue='-23'/>
                </rdf:RDF>");
            var selected=frames.Take(4).ToArray();
            var expected=selected.Select(f=>CropStore.Read(f).Edits).ToArray();
            expected[3]["Vibrance"]=17;
            Press(shell,"EditPresets");
            var import=shell.ImportEditPresets(new[]{path});
            TestSuite.Wait(()=>import.IsCompleted,"Import for group preset");
            Check(import.Result==1 && shell.SelectedFrames().SequenceEqual(selected),"Import changed selection");
            var stored=Directory.GetFiles(Path.Combine(Store.Root,"photo-presets"),"*.xmp").Single();
            TestSuite.Capture(shell,"editing-batch");
            shell.ApplyEditPreset(stored);
            TestSuite.Wait(()=>!shell.ApplyingPhotoEdits,"Group preset");
            foreach(string action in new[]{"","UndoAdjustment","RedoAdjustment"})
            {
                if(action!="") Press(shell,action);
                bool applied=action!="UndoAdjustment";
                for(int i=0;i<selected.Length;i++)
                {
                    var target=expected[i].Copy();
                    if(applied) { target["Exposure"]=0; target["Hue5"]=-23; }
                    Check(CropStore.Read(selected[i]).Edits.Same(target),"Preset merge or "+action+" for "+selected[i].Name);
                }
                Check(frames[3].IsCurrent && shell.SelectedFrames().SequenceEqual(selected) &&
                    shell.Q<Ellipse>("ToolMixerMark").IsVisible==applied &&
                    shell.Q<Slider>("EditVibrance").Value==17,"Preset affected selection or lost pending edits");
            }
            var raf=CropStore.Read(frames[1]);
            Check(raf.Perspective.Vertical==12 && raf.Width==.75 && raf.Left==.125,"Preset replaced RAF geometry");
            Select(shell,frames[1],false);
            Check(shell.Q<Slider>("EditSaturation").Value==31 && shell.Q<Slider>("EditHue5").Value==-23 &&
                shell.Q<Ellipse>("ToolGeometryMark").IsVisible,"Returning to a prefetched target showed stale edits");
        }

        static void MenuAction(Shell shell,Frame frame,string name)
        {
            var strip=shell.Q<ListBox>("Strip");
            strip.ScrollIntoView(frame);
            strip.UpdateLayout();
            var card=strip.ItemContainerGenerator.ContainerFromItem(frame) as ListBoxItem;
            Check(card!=null && !card.IsSelected,"Expected an off-selection thumbnail");
            var args=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Right)
                { RoutedEvent=Mouse.PreviewMouseUpEvent };
            card.RaiseEvent(args);
            var menu=shell.correctionMenu;
            Check(args.Handled && menu!=null && menu.IsOpen,"Missing editing menu");
            var item=menu.Items.OfType<MenuItem>().Single(i=>i.Name==name);
            Check(item.IsEnabled,"Disabled menu item "+name);
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            TestSuite.Wait(()=>!shell.ApplyingPhotoEdits,name);
            Check(!menu.IsOpen,"Editing menu remained open");
        }

        static void Shortcuts(Shell shell,Frame[] frames)
        {
            const ModifierKeys keys=ModifierKeys.Control|ModifierKeys.Shift;
            Select(shell,frames[0],false);
            Select(shell,frames[3],true);
            var selection=shell.SelectedFrames();
            var first=CropStore.Read(frames[0]).Edits;
            var raw=CropStore.Read(frames[1]).Edits;
            var other=CropStore.Read(frames[2]).Edits;
            var active=CropStore.Read(frames[3]).Edits;
            Check(shell.FileShortcut(Key.C,keys,false),"Ctrl+Shift+C ignored");
            MenuAction(shell,frames[2],"PastePhotoEdits");
            Check(CropStore.Read(frames[2]).Edits.Same(active) && CropStore.Read(frames[0]).Edits.Same(first) &&
                shell.SelectedFrames().SequenceEqual(selection) && frames[3].IsCurrent,"Menu paste must target only the clicked card");
            Press(shell,"UndoAdjustment");
            Check(CropStore.Read(frames[2]).Edits.Same(other),"Undo of off-selection paste");

            MenuAction(shell,frames[1],"CopyPhotoEdits");
            Check(frames[3].IsCurrent && shell.SelectedFrames().SequenceEqual(selection),"Menu copy changed selection");
            Check(shell.FileShortcut(Key.V,keys,true) && !shell.ApplyingPhotoEdits &&
                CropStore.Read(frames[0]).Edits.Same(first) && CropStore.Read(frames[3]).Edits.Same(active),
                "Ctrl+Shift+V repeated while held");
            Check(shell.FileShortcut(Key.V,keys,false),"Ctrl+Shift+V ignored");
            TestSuite.Wait(()=>!shell.ApplyingPhotoEdits,"Paste from unselected RAF");
            Check(selection.All(frame=>CropStore.Read(frame).Edits.Same(raw)) &&
                CropStore.Read(frames[1]).Edits.Same(raw) && CropStore.Read(frames[2]).Edits.Same(other) &&
                shell.SelectedFrames().SequenceEqual(selection) && frames[3].IsCurrent &&
                shell.Q<Slider>("EditSaturation").Value==31 && !shell.Q<Ellipse>("ToolGeometryMark").IsVisible,
                "Shortcut paste lost the clicked source or changed geometry, selection or other frames");
        }

        static void PartialFailure(Shell shell,Frame[] frames,string folder)
        {
            Select(shell,frames[1],false);
            Select(shell,frames[2],true);
            var before=CropStore.Read(frames[2]).Edits;
            string path=Path.Combine(folder,"bright.xmp");
            var bright=new Adjustments();
            bright["Exposure"]=2;
            LightroomPreset.Capture("Bright",bright).Save(path);
            // A damaged draft should not be overwritten, and must not keep
            // the next selected photo from being updated or undone.
            string sidecar=CropStore.PathFor(frames[1].FilePath);
            File.WriteAllText(sidecar,"unknown future edit");
            shell.ApplyEditPreset(path);
            TestSuite.Wait(()=>!shell.ApplyingPhotoEdits,"Partially applied preset");
            var detail=shell.Q<TextBlock>("Status").ToolTip as string;
            Check(detail!=null && detail.Contains(frames[1].Name) && CropStore.Read(frames[2]).Edits.Same(bright),
                "Missing error report or skipped usable file");
            Press(shell,"UndoAdjustment");
            Check(File.ReadAllText(sidecar)=="unknown future edit" && CropStore.Read(frames[2]).Edits.Same(before) &&
                shell.Q<TextBlock>("Status").ToolTip==null,"Undo retried a failed target or changed its draft");
        }

        internal static void Run()
        {
            string previous=Store.Root;
            var root=Directory.CreateDirectory(Path.Combine("build","batch-edits-"+Guid.NewGuid().ToString("N")));
            var clipboard=new ClipboardProbe();
            Shell shell=null;
            bool usb=false;
            try
            {
                Store.Root=Path.Combine(root.FullName,"data");
                var dir=root.CreateSubdirectory("roll").FullName;
                string[] files={"A.JPG","B.RAF","C.NEF","D.JPG","E.JPG"};
                var jpeg=PreviewTests.Jpeg(1);
                var bytes=new[]{jpeg,PreviewTests.Raf(PreviewTests.Jpeg(6)),RawPreviewTests.Sample(".NEF"),jpeg,jpeg};
                for(int i=0;i<files.Length;i++) File.WriteAllBytes(Path.Combine(dir,files[i]),bytes[i]);
                var original=new Crop { Left=.125,Width=.75 };
                original.Perspective.Vertical=12;
                original.Edits["Saturation"]=31;
                CropStore.Save(Path.Combine(dir,"B.RAF"),original);
                shell=new Shell(new Workspace { CheckRafOnOpen=false,ExperimentalFeatures=true },delegate { usb=true; throw new Exception("Unexpected USB"); })
                    { ImageClipboard=clipboard };
                var win=shell.Win;
                win.ShowActivated=false; win.ShowInTaskbar=false;
                win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
                win.WindowState=WindowState.Normal; win.Width=1360; win.Height=920;
                win.Show();
                Press(shell,"Editing");
                shell.OpenFolder(dir,files[0]);
                var strip=shell.Q<ListBox>("Strip");
                TestSuite.Wait(()=>strip.Items.Count==files.Length && shell.Q<Image>("Picture").Source!=null,"Batch editing roll");
                var frames=strip.Items.Cast<Frame>().ToArray();
                Check(frames.Select(f=>f.Name).SequenceEqual(files) && !shell.Q<Button>("PastePhotoEdits").IsEnabled,
                    "Initial selection or paste enabled without a copy");
                var exposure=shell.Q<Slider>("EditExposure");
                Press(shell,"ToolCurves"); Press(shell,"CurveChannel1"); Press(shell,"CurveContrast");
                TestSuite.Wait(()=>CropStore.Read(frames[0]).Edits.CurveChanged(1),"Source curve draft");
                var copied=CropStore.Read(frames[0]).Edits;
                Press(shell,"ToolBasic");
                exposure.Value=copied["Exposure"]=-1; // Copy before the next autosave.
                Press(shell,"CopyPhotoEdits");
                // Change the source after copying, then include it in the selection.
                Press(shell,"ToolCurves"); Press(shell,"CurveLinear"); Press(shell,"ToolBasic");
                exposure.Value=1.5;
                foreach(var frame in frames.Skip(1).Take(3)) Select(shell,frame,true);
                Press(shell,"PastePhotoEdits");
                CheckPasted(shell,frames,copied,true);
                Press(shell,"UndoAdjustment");
                CheckPasted(shell,frames,copied,false);
                Press(shell,"RedoAdjustment");
                CheckPasted(shell,frames,copied,true);
                Press(shell,"UndoAdjustment");
                CheckPasted(shell,frames,copied,false);
                Preset(shell,frames,root.FullName);
                Shortcuts(shell,frames);
                PartialFailure(shell,frames,root.FullName);
                Check(CropStore.Read(frames[4]).IsEmpty && !clipboard.Used && !usb &&
                    Directory.GetFiles(dir).Length==frames.Length,"Unselected photo, clipboard, USB or original folder affected");
                for(int i=0;i<frames.Length;i++)
                    Check(File.ReadAllBytes(frames[i].FilePath).SequenceEqual(bytes[i]),"Changed "+frames[i].Name);
                Console.WriteLine("Batch editing OK: mixed formats, copied snapshot, sparse presets, group undo and redo.");
            }
            finally
            {
                if(shell!=null) { shell.Win.Close(); TestSuite.Pump(100); }
                Store.Root=previous;
                TestSuite.DeleteTestDirectory(root.FullName);
            }
        }
    }
}
