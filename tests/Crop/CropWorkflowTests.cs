using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace RawDesk
{
    internal static class CropWorkflowTests
    {
        static void Require(bool ok,string reason)
        {
            if(!ok) throw new Exception("Crop workflow: "+reason);
        }

        static void Click(Shell shell,string name)
        {
            var button=shell.Q<Button>(name);
            Require(button.IsVisible && button.IsEnabled,"Unavailable button "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            shell.Win.UpdateLayout();
        }

        static void Picture(Shell shell,string name,int width,int height)
        {
            TestSuite.Wait(delegate
            {
                var image=shell.Q<Image>("Picture").Source as BitmapSource;
                return shell.Q<TextBlock>("Filename").Text==name && image!=null &&
                    image.PixelWidth==width && image.PixelHeight==height &&
                    !shell.Q<Canvas>("CropSurface").IsVisible;
            },"Expected "+name+" preview "+width+" x "+height);
            Require(!shell.Q<FrameworkElement>("CropPanel").IsVisible &&
                !shell.Q<FrameworkElement>("CropActions").IsVisible,"Crop controls still open");
            // The test RAFs fit in a strip card at their native preview resolution.
            if(name.EndsWith(".RAF")) Thumbnail(shell,name,width,height);
            if(width==64 && height==64) CheckSquare(shell);
        }

        static void Thumbnail(Shell shell,string name,int width,int height)
        {
            var strip=shell.Q<ListBox>("Strip");
            var frame=strip.Items.Cast<Frame>().Single(f=>f.Name==name);
            TestSuite.Wait(delegate
            {
                var item=strip.ItemContainerGenerator.ContainerFromItem(frame) as ListBoxItem;
                if(item==null || item.Template==null) return false;
                var photo=item.Template.FindName("thumbnail",item) as Image;
                var image=photo==null?null:photo.Source as BitmapSource;
                return image!=null && photo.IsVisible && image.PixelWidth==width && image.PixelHeight==height;
            },"Expected "+name+" thumbnail "+width+" x "+height);
        }

        static void CheckSquare(Shell shell)
        {
            var root=shell.Q<Grid>("Root");
            var picture=shell.Q<Image>("Picture");
            root.UpdateLayout();
            Require(picture.IsVisible && picture.ActualWidth>0 && Math.Abs(picture.ActualWidth-picture.ActualHeight)<1,
                "Square bitmap stretched or hidden in viewer");
            var bitmap=new RenderTargetBitmap((int)root.ActualWidth,(int)root.ActualHeight,96,96,PixelFormats.Pbgra32);
            bitmap.Render(root);
            var pixel=new byte[4];
            for(int i=0;i<4;i++)
            {
                var point=picture.TranslatePoint(new Point(picture.ActualWidth*(.25+.5*(i%2)),
                    picture.ActualHeight*(.25+.5*(i/2))),root);
                bitmap.CopyPixels(new Int32Rect((int)point.X,(int)point.Y,1,1),pixel,4,0);
                Require(Math.Abs(pixel[0]-(20+70*i))<8 && pixel[3]==255,"Wrong rendered quadrant "+i);
            }
        }

        static void OpenCrop(Shell shell)
        {
            Click(shell,"CropButton");
            var surface=shell.Q<Canvas>("CropSurface");
            TestSuite.Wait(()=>surface.IsVisible && surface.ActualWidth>0 && surface.ActualHeight>0 &&
                shell.Q<Image>("CropPicture").Source!=null,"Missing crop image");
            Require(shell.Q<FrameworkElement>("CropPanel").IsVisible && shell.Q<FrameworkElement>("CropActions").IsVisible,
                "Missing crop settings or actions");
            var source=(BitmapSource)shell.Q<Image>("CropPicture").Source;
            Require(source.PixelWidth==96 && source.PixelHeight==64 && shell.Q<Canvas>("CropGuides").Children.Count>0,
                "Crop editor must reopen on the full frame with guides");
        }

        static void CheckCursors(Shell shell)
        {
            var surface=shell.Q<Canvas>("CropSurface");
            var picture=shell.Q<Image>("CropPicture");
            double left=Canvas.GetLeft(picture),top=Canvas.GetTop(picture);
            double x=surface.ActualWidth/2,y=surface.ActualHeight/2;
            double l=left-15,r=left+picture.Width+15,t=top-15,b=top+picture.Height+15;
            var positions=new[] {
                new Point(r,t),new Point(r,y),new Point(r,b),new Point(x,b),
                new Point(l,b),new Point(l,y),new Point(l,t),new Point(x,t)
            };
            for(int step=0;step<positions.Length;step++)
            {
                shell.CropMove(positions[step]);
                Require(surface.Cursor==Shell.CropRotateCursor(step),"Wrong rotation cursor at "+step*45+" degrees");
            }
            shell.CropMove(new Point(left-5,y));
            Require(surface.Cursor==Cursors.SizeWE,"Rotation cursor overlaps the resize handle");
            shell.CropMove(new Point(x,y));
            Require(surface.Cursor==Cursors.SizeAll,"Missing move cursor inside the frame");
            Click(shell,"CropStraighten");
            shell.CropMove(positions[5]);
            Require(surface.Cursor==Cursors.Cross,"Straightening must keep the crosshair outside the frame");
            Click(shell,"CropStraighten");
            shell.CropMove(positions[5]);
            Require(surface.Cursor==Shell.CropRotateCursor(5),"Rotation cursor did not return");
        }

        static void ExportBoth(Shell shell,string roll)
        {
            Click(shell,"SelectAll");
            Require(shell.SelectedFrames().Select(f=>f.Name).SequenceEqual(new[]{"A.RAF","B.RAF"}),"Batch selection");
            shell.ApplyRecipe(new Recipe { WB=2,Red=3,Blue=-6 });
            bool confirmed=false;
            shell.Win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate
            {
                var panel=(StackPanel)shell.Win.OwnedWindows.Cast<Window>().Single().Content;
                var start=panel.Children.OfType<DockPanel>().SelectMany(row=>row.Children.OfType<Button>())
                    .Single(b=>b.Name=="BeginSeries");
                confirmed=true;
                start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }));
            Click(shell,"Export");
            Require(confirmed,"Missing batch confirmation");
            var strip=shell.Q<ListBox>("Strip");
            TestSuite.Wait(()=>shell.Q<Button>("Connect").IsEnabled && strip.Items.Count==4,"Two exported JPEGs");
            Require(Preview.Metadata(Path.Combine(roll,"B.jpg")).Dimensions=="6240 × 4160","Crop leaked to full-size JPEG");
            Require(Preview.Metadata(Path.Combine(roll,"A.jpg")).Dimensions=="4160 × 4160","Square crop missing in batch");
            int jpeg=strip.Items.IndexOf(strip.Items.Cast<Frame>().Single(f=>f.Name=="A.jpg"));
            shell.SelectCard(jpeg,ModifierKeys.None);
            Picture(shell,"A.jpg",2560,2560);
            var crop=shell.Q<Button>("CropButton");
            Require(crop.IsVisible && crop.IsEnabled && shell.Q<Button>("PerspectiveButton").IsEnabled,
                "Local geometry unavailable on an exported JPEG");
            Click(shell,"ReturnRaw");
            Picture(shell,"A.RAF",64,64);
            Require(shell.Active.Red==3 && shell.Active.Blue==-6,"Returning to the cropped RAF lost its recipe");
        }

        internal static void Check()
        {
            string prior=Store.Root;
            string root=Path.GetFullPath(Path.Combine("build","crop-ui-"+Guid.NewGuid().ToString("N")));
            string roll=Directory.CreateDirectory(Path.Combine(root,"roll")).FullName;
            string a=Path.Combine(roll,"A.RAF"),b=Path.Combine(roll,"B.RAF");
            Store.Root=root;
            Shell shell=null;
            try
            {
                // Identical pixels and camera settings; only A receives a crop.
                var raf=PreviewTests.Raf(PreviewTests.Jpeg(1));
                Encoding.ASCII.GetBytes("X-T30 II\0").CopyTo(raf,28);
                BitConverter.GetBytes(raf.Length-512).Reverse().ToArray().CopyTo(raf,100);
                BitConverter.GetBytes(512).Reverse().ToArray().CopyTo(raf,104);
                File.WriteAllBytes(a,raf); File.WriteAllBytes(b,raf);
                var state=new Workspace();
                int writes=0,saves=0;
                shell=new Shell(state,()=>DevelopTests.ExportCamera(raf,roll,p=>writes++,(path,original)=>
                {
                    // This callback runs before simulated camera cleanup, for the
                    // single new file created by this request in either batch order.
                    bool square=Path.GetFileName(path)=="A.jpg";
                    Require(Preview.Metadata(path).Dimensions==(square?"4160 × 4160":"6240 × 4160"),
                        "Incorrect JPEG size before cleanup");
                    Require(File.ReadAllBytes(path).SequenceEqual(original)!=square,"Unnecessary or missing JPEG processing");
                    saves++;
                }));
                var win=shell.Win;
                win.ShowActivated=false; win.ShowInTaskbar=false;
                win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
                win.WindowState=WindowState.Normal; win.Width=1344; win.Height=904;
                win.Show(); shell.OpenFolder(roll,"A.RAF");
                Picture(shell,"A.RAF",96,64);
                Click(shell,"Convert");
                OpenCrop(shell);
                CheckCursors(shell);
                var aspect=shell.Q<ComboBox>("CropAspect");
                var angle=shell.Q<Slider>("CropAngle");
                Require(aspect.IsVisible && angle.IsVisible,"No aspect or angle control");
                Require(aspect.SelectedIndex==1,"New crop must lock the original ratio");
                Click(shell,"CropLock"); Require(aspect.SelectedIndex==0,"Unlock aspect");
                Click(shell,"CropLock"); Require(aspect.SelectedIndex==1,"Lock original ratio");
                aspect.SelectedIndex=3;
                Click(shell,"CropSwap"); Require(aspect.SelectedIndex==9,"Portrait swap");
                Click(shell,"CropRight"); Require(aspect.SelectedIndex==3,"Rotate crop");
                var surface=shell.Q<Canvas>("CropSurface");
                var upperLeft=new Point(surface.ActualWidth/2-20,surface.ActualHeight/2-20);
                InfoPanelTests.Marker(shell,upperLeft,160);
                Click(shell,"CropFlipX");
                InfoPanelTests.Marker(shell,upperLeft,20);
                InfoPanelTests.Marker(shell,new Point(1,1),-1);
                Click(shell,"CropReset");
                Require(aspect.SelectedIndex==1,"Reset must lock the original ratio");
                aspect.SelectedIndex=7; aspect.SelectedIndex=9;
                aspect.SelectedIndex=2;
                TestSuite.Capture(shell,"crop-square");
                Click(shell,"CropApply");
                Picture(shell,"A.RAF",64,64);
                var saved=CropStore.Read(a);
                Require(!saved.IsEmpty && Math.Abs(saved.Width*96-64)<.01 && Math.Abs(saved.Height-1)<.001,
                    "Square not saved against A.RAF");
                var before=File.ReadAllBytes(CropStore.PathFor(a));
                Click(shell,"Next"); Picture(shell,"B.RAF",96,64);
                Thumbnail(shell,"A.RAF",64,64);
                Require(CropStore.Read(b).IsEmpty,"Second file inherited A.RAF framing");
                Click(shell,"Prev"); Picture(shell,"A.RAF",64,64);
                OpenCrop(shell);
                Require(aspect.SelectedIndex==2,"Saved aspect not restored");
                aspect.SelectedIndex=3; angle.Value=7.5;
                Require(Math.Abs(angle.Value-7.5)<.01,"Angle control");
                TestSuite.Capture(shell,"crop-tilt");
                Click(shell,"CropCancel");
                Picture(shell,"A.RAF",64,64);
                Require(before.SequenceEqual(File.ReadAllBytes(CropStore.PathFor(a))) && writes==0,
                    "Cancelled edits changed the saved crop or used USB");
                ExportBoth(shell,roll);
                Require(writes==2 && saves==2,"Expected one camera profile and one JPEG per RAF");
                OpenCrop(shell);
                Click(shell,"CropReset"); Click(shell,"CropApply");
                Picture(shell,"A.RAF",96,64);
                OpenCrop(shell);
                Click(shell,"CropApply");
                Picture(shell,"A.RAF",96,64);
                InfoPanelTests.Marker(shell,upperLeft,20);
                Require(CropStore.Read(a).IsEmpty && File.ReadAllBytes(a).SequenceEqual(raf) &&
                    File.ReadAllBytes(b).SequenceEqual(raf),"Reset failed or changed RAF bytes");
                Require(Directory.GetFiles(roll,"*.xmp").Length==0,"Crop settings leaked into the photo folder");
                Console.WriteLine("Crop workflow OK: apply, per-RAF restore, cancel, mixed batch, return, reset, intact originals.");
            }
            finally
            {
                if(shell!=null) { shell.Win.Close(); TestSuite.Pump(100); }
                Store.Root=prior;
                Directory.Delete(root,true);
            }
        }
    }
}
