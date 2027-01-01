using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace RawDesk
{
    internal static class PerspectiveWorkflowTests
    {
        static void Check(bool success,string detail)
        {
            if(!success) throw new Exception("Perspective workflow: "+detail);
        }

        // Generate the photograph independently of PerspectiveMap. The windows
        // and cornices share vanishing points, with the roof tilted clockwise.
        internal static byte[] Facade()
        {
            const int w=2400,h=1600;
            var rgb=new int[w*h];
            for(int j=0;j<h;j++)
            for(int i=0;i<w;i++)
            {
                double x=(2*i+1.0)/w-1,y=(2*j+1.0)/h-1,d=1-.055*x+.16*y;
                double u=(x+.045*y)/d,v=(y-.07*x)/d;
                int shade=(int)(27*(1+y));
                int color=0x508EB4+shade*0x020101;
                if(v>.72) color=v<.74?0x615044:0xD5C2A8;
                if(v>=-.68 && v<.72 && Math.Abs(u)<.66)
                {
                    color=0xF5D6A9;
                    double column=(u+.64)/.16,row=(v+.58)/.30;
                    double a=column-Math.Floor(column),b=row-Math.Floor(row);
                    if(v<-.64) color=0xFFE7BF;
                    else if(v<-.58) color=0xBA6546;
                    else if(v>.65) color=0x81453A;
                    else if(column>=0 && column<8 && row<4)
                    {
                        color=b<.06?0xFFEBC4:b<.16?0xBA6145:0xEA9061;
                        if(a>.06 && a<.94 && b>.17 && b<.96)
                        {
                            color=0x8B4838;
                            if(a>.15 && b>.23)
                            {
                                color=b<.27 || a<.20?0x183341:0x346378;
                                if(a>.23 && b>.35) color=(i/420+j/512)%3==1?0x7197A2:0x507D8E;
                                if(Math.Abs(a-.54)<.018 || Math.Abs(b-.46)<.018) color=0x222E38;
                                if(b>.74 && (b<.77 || a*12%1<.14)) color=0x222E38;
                            }
                        }
                        if(a<.055 || a>.94 || b>.96) color=0xFFE5BC;
                    }
                }
                rgb[j*w+i]=color;
            }
            var image=BitmapSource.Create(w,h,96,96,PixelFormats.Bgr32,null,rgb,w*4);
            var encoder=new JpegBitmapEncoder { QualityLevel=96 };
            using(var sample=new MemoryStream(PreviewTests.Jpeg(1)))
            {
                var meta=new JpegBitmapDecoder(sample,BitmapCreateOptions.None,BitmapCacheOption.OnLoad).Frames[0].Metadata;
                var scaled=new TransformedBitmap(image,new ScaleTransform(.5,.5));
                encoder.Frames.Add(BitmapFrame.Create(scaled,null,(BitmapMetadata)meta.Clone(),null));
            }
            using(var stream=new MemoryStream()) { encoder.Save(stream); return stream.ToArray(); }
        }

        static void Click(Shell shell,string name)
        {
            var button=shell.Q<Button>(name);
            Check(button.IsVisible && button.IsEnabled,"Unavailable button "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            shell.Win.UpdateLayout();
        }
        static void Toggle(Shell shell,string name,bool value)
        {
            var box=shell.Q<CheckBox>(name);
            Check(box.IsEnabled && box.IsVisible && box.IsChecked!=value,"Unexpected "+name+" state");
            box.IsChecked=value;
            box.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        }
        static BitmapSource View(Shell shell,string name)
        {
            return (BitmapSource)shell.Q<Image>(name).Source;
        }
        static byte[] Pixels(BitmapSource image)
        {
            if(image.Format!=PixelFormats.Bgr24) image=new FormatConvertedBitmap(image,PixelFormats.Bgr24,null,0);
            var bytes=new byte[image.PixelWidth*image.PixelHeight*3];
            image.CopyPixels(bytes,image.PixelWidth*3,0);
            return bytes;
        }
        static void Expect(Func<BitmapSource> read,BitmapSource expected,string detail)
        {
            var target=Pixels(expected);
            BitmapSource last=null;
            bool matches=false;
            TestSuite.Wait(delegate
            {
                var image=read();
                if(image==null || image.PixelWidth!=expected.PixelWidth || image.PixelHeight!=expected.PixelHeight) return false;
                if(last!=image)
                {
                    last=image;
                    var actual=Pixels(image);
                    matches=true;
                    for(int i=0;i<actual.Length;i++)
                        if(actual[i]!=target[i]) { matches=false; break; }
                }
                return matches;
            },detail);
        }

        static void Align(Shell shell,PerspectiveMode mode)
        {
            var old=View(shell,"CropPicture");
            Click(shell,"Upright"+mode);
            TestSuite.Wait(()=>shell.Q<Button>("CropApply").IsEnabled,"Still detecting edges");
            Check(!shell.Q<TextBlock>("AlignmentStatus").IsVisible,"Failed to align the facade in "+mode);
            TestSuite.Wait(()=>View(shell,"CropPicture")!=old,"No new preview for "+mode);
        }

        static void English(Shell shell)
        {
            shell.Win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate
            {
                var dialog=shell.Win.OwnedWindows.Cast<Window>().Single();
                var panel=(StackPanel)dialog.Content;
                ((ComboBox)LogicalTreeHelper.FindLogicalNode(panel,"InterfaceLanguage")).SelectedIndex=1;
                var save=(Button)LogicalTreeHelper.FindLogicalNode(panel,"SaveSettings");
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }));
            Click(shell,"Settings");
            TestSuite.Pump(40);
            Check(L.Language=="en" && shell.Q<StackPanel>("PerspectiveTools").IsVisible &&
                (string)shell.Q<Button>("CropApply").Content=="Apply","Live language change closed the panel");
        }

        static void Edit(Shell shell,string a,string b)
        {
            var picture=shell.Q<Image>("Picture");
            TestSuite.Wait(()=>picture.Source!=null,"Missing original preview");
            var original=(BitmapSource)picture.Source;
            var frame=(Frame)shell.Q<ListBox>("Strip").SelectedItem;
            TestSuite.Wait(()=>frame.Small!=null,"Missing original thumbnail");
            var thumb=frame.Small;
            Click(shell,"Convert");
            Click(shell,"PerspectiveButton");
            Check(shell.Q<StackPanel>("PerspectiveTools").IsVisible && !shell.Q<StackPanel>("FramingTools").IsVisible &&
                shell.Q<CheckBox>("ConstrainPerspective").IsChecked==true,"Wrong tab or default");
            Expect(()=>View(shell,"CropPicture"),original,"Unexpected initial warp");
            TestSuite.Capture(shell,"perspective-before");
            Align(shell,PerspectiveMode.Auto);
            var auto=View(shell,"CropPicture");
            Align(shell,PerspectiveMode.Full);
            var corrected=View(shell,"CropPicture");
            Check(!Pixels(corrected).SequenceEqual(Pixels(auto)) && !Pixels(auto).SequenceEqual(Pixels(original)),
                "Auto and Full did not produce distinct corrections");
            TestSuite.Capture(shell,"perspective-full");
            Click(shell,"CropApply");
            var saved=CropStore.Read(a);
            Check(!saved.HasFraming && saved.Perspective.Mode==PerspectiveMode.Full &&
                Math.Abs(saved.Perspective.Q-.16)<.03,"Full correction missing from XMP");
            Expect(()=>View(shell,"Picture"),corrected,"Applied picture differs from preview");
            Expect(()=>frame.Small,CropRenderer.Warp(thumb,saved.Perspective),"Stale RAF thumbnail");

            Click(shell,"PerspectiveButton");
            Expect(()=>View(shell,"CropPicture"),corrected,"Saved perspective missing on reopen");
            Click(shell,"UprightOff");
            Toggle(shell,"ConstrainPerspective",false);
            // A fast sequence must finish on the last requested transformation.
            string[] names={"Vertical","Horizontal","Rotate","Aspect","Scale","OffsetX","OffsetY","Projection"};
            double[] values={37,-13,-2.5,6,92,3,-2,5};
            for(int i=0;i<names.Length;i++)
            {
                var slider=shell.Q<Slider>("Perspective"+names[i]);
                Check(slider.IsVisible && slider.IsEnabled,"Unavailable slider "+names[i]);
                slider.Value=values[i];
                Check(shell.Q<TextBox>(slider.Name+"Value").Text==values[i].ToString("0.##"),"Stale numeric field "+names[i]);
            }
            var manual=new Perspective { Vertical=37,Horizontal=-13,Rotate=-2.5,Aspect=6,Scale=92,
                OffsetX=3,OffsetY=-2,Projection=5,Constrain=false };
            var expected=CropRenderer.Warp(original,manual);
            Expect(()=>View(shell,"CropPicture"),expected,"Manual preview");
            Toggle(shell,"PerspectiveBefore",true);
            Expect(()=>View(shell,"CropPicture"),original,"Before comparison");
            Toggle(shell,"PerspectiveBefore",false);
            Expect(()=>View(shell,"CropPicture"),expected,"After comparison");
            English(shell);
            Expect(()=>View(shell,"CropPicture"),expected,"Language switch lost manual corrections");
            Check(shell.Q<TextBox>("PerspectiveRotateValue").Text=="-2.5","English rotation decimal");
            TestSuite.Capture(shell,"perspective-manual-en");
            Click(shell,"CropApply");
            Expect(()=>View(shell,"Picture"),expected,"Manual preview and result disagree");
            var stored=CropStore.Read(a);
            Check(!stored.Perspective.Constrain && stored.Perspective.Mode==PerspectiveMode.Off &&
                stored.Perspective.Projection==manual.Projection && !stored.HasFraming,"Unexpected manual XMP");
            var xmp=File.ReadAllBytes(CropStore.PathFor(a));
            Click(shell,"Next");
            Expect(()=>View(shell,"Picture"),original,"Correction leaked to the next RAF");
            Check(CropStore.Read(b).IsEmpty && !frame.IsCurrent,"Wrong selection or cross-frame save");
            Click(shell,"Prev");
            Expect(()=>View(shell,"Picture"),expected,"Lost manual correction on return");
            Click(shell,"PerspectiveButton");
            for(int i=0;i<names.Length;i++)
                Check(shell.Q<Slider>("Perspective"+names[i]).Value==values[i],"Lost slider "+names[i]);
            Click(shell,"PerspectiveReset");
            Expect(()=>View(shell,"CropPicture"),original,"Reset did not restore original preview");
            Click(shell,"CropCancel");
            Expect(()=>View(shell,"Picture"),expected,"Cancelled reset leaked into viewer");
            Check(xmp.SequenceEqual(File.ReadAllBytes(CropStore.PathFor(a))),"Cancel changed XMP");

            Click(shell,"CropButton");
            shell.Q<ComboBox>("CropAspect").SelectedIndex=2;
            Click(shell,"CropApply");
            var square=CropStore.Read(a);
            Check(square.Aspect=="1:1" && square.Perspective.Scale==manual.Scale,"Framing discarded perspective");
            Expect(()=>View(shell,"Picture"),CropRenderer.Apply(original,square),"Square with perspective");
            Click(shell,"PerspectiveButton");
            Click(shell,"PerspectiveReset");
            Click(shell,"CropApply");
            square.Perspective=new Perspective();
            Expect(()=>View(shell,"Picture"),CropRenderer.Apply(original,square),"Reset also changed framing");
            Check(CropStore.Read(a).Perspective.IsDefault,"Reset was not saved");
            Click(shell,"CropButton");
            Click(shell,"CropReset");
            Click(shell,"CropApply");
            Expect(()=>View(shell,"Picture"),original,"Original viewer after reset");
            Expect(()=>frame.Small,thumb,"Original thumbnail after reset");
        }

        internal static void Run()
        {
            string prior=Store.Root,language=L.Language;
            var root=Directory.CreateDirectory(Path.Combine("build","perspective-"+Guid.NewGuid().ToString("N")));
            Store.Root=root.FullName;
            Shell shell=null;
            try
            {
                string roll=root.CreateSubdirectory("Architecture").FullName;
                string a=Path.Combine(roll,"DSCF1201.RAF"),b=Path.Combine(roll,"DSCF1202.RAF");
                var raf=PreviewTests.Raf(Facade());
                File.WriteAllBytes(a,raf); File.WriteAllBytes(b,raf);
                shell=new Shell(new Workspace { Language="ru" },()=>{ throw new Exception("Unexpected camera request"); });
                var w=shell.Win;
                w.ShowActivated=false; w.ShowInTaskbar=false;
                w.WindowStartupLocation=WindowStartupLocation.Manual; w.Left=-16000; w.Top=-16000;
                w.WindowState=WindowState.Normal; w.Width=1440; w.Height=980;
                w.Show();
                shell.OpenFolder(roll,Path.GetFileName(a));
                Edit(shell,a,b);
                Check(File.ReadAllBytes(a).SequenceEqual(raf) && File.ReadAllBytes(b).SequenceEqual(raf) &&
                    Directory.GetFiles(roll).Length==2,"Changed the photo folder");
                Console.WriteLine("Perspective workflow OK: Auto, Full, sliders, comparison, language, selection, XMP, thumbnails and reset.");
            }
            finally
            {
                if(shell!=null) { shell.Win.Close(); TestSuite.Pump(100); }
                Store.Root=prior; L.Use(language);
                TestSuite.DeleteTestDirectory(root.FullName);
            }
        }
    }
}
