using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace RawDesk
{
    internal static class TestSuite
    {
        internal static void DeleteTestDirectory(string path)
        {
            // Windows can keep a just-deleted file pending until the last reader closes it.
            for(int attempt=0;;attempt++)
            {
                try { Directory.Delete(path,true); return; }
                catch(IOException e)
                {
                    int error=e.HResult & 0xffff;
                    if((error!=32 && error!=145) || attempt>=5) throw;
                    Thread.Sleep(60);
                }
            }
        }

        internal static void Pump(int ms)
        {
            var frame=new DispatcherFrame();
            var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(ms)};
            timer.Tick+=delegate {timer.Stop();frame.Continue=false;};
            timer.Start(); Dispatcher.PushFrame(frame);
        }
        internal static void Wait(Func<bool> ready,string message)
        {
            var sw=Stopwatch.StartNew();
            while(!ready() && sw.ElapsedMilliseconds<20000) Pump(20);
            Check(ready(),message+" (waited "+sw.ElapsedMilliseconds+" ms)");
        }
        static void Check(bool success,string detail) { if(!success) throw new Exception(detail); }
        // Exercise hit testing on the rendered item template (image, name or
        // badge). Raising the routed event locally never moves the user's mouse.
        static void ClickCard(Shell shell,int index,double x=.5,double y=.36)
        {
            var list=shell.Q<ListBox>("Strip");
            list.ScrollIntoView(list.Items[index]);
            list.UpdateLayout(); Pump(30);
            var card=list.ItemContainerGenerator.ContainerFromIndex(index) as ListBoxItem;
            Check(card!=null,"Missing virtualized card "+index);
            var location=card.TranslatePoint(new Point(card.ActualWidth*x,card.ActualHeight*y),list);
            var target=list.InputHitTest(location);
            Check(target!=null && ItemsControl.ContainerFromElement(list,(DependencyObject)target)==card,
                  "Hit outside selected card "+index);
            var down=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left)
                { RoutedEvent=Mouse.PreviewMouseDownEvent };
            target.RaiseEvent(down);
            Check(down.Handled && list.SelectedIndex==index,"Left button failed to select card "+index);
            Check(shell.Q<TextBlock>("Filename").Text==((Frame)list.Items[index]).Name,"Displayed filename after click");
            Wait(()=>shell.Q<Image>("Picture").Source!=null,"Missing preview after click "+index);
        }
        static void CheckOutputStrip(Shell shell,string dir)
        {
            var list=shell.Q<ListBox>("Strip");
            var raw=(Frame)list.Items[0];
            var original=(Frame)list.Items[1];
            var count=list.Items.Count;
            ClickCard(shell,0);
            var result=Path.Combine(dir,"DSCF0001_1.jpg");
            File.WriteAllBytes(result,PreviewTests.Jpeg(6));
            shell.IncludeResults(new[]{raw},new[]{result});
            Check(list.Items.Count==count+1 && list.Items[1]==original && ((Frame)list.Items[2]).FilePath==result,
                  "New output failed to appear separately beside existing pair");
            Check(list.SelectedItem==raw && shell.State.LastFile==raw.Name && shell.Q<Button>("Export").IsEnabled,
                  "Export changed the active RAF");
            ClickCard(shell,2);
            Check(!shell.Q<StackPanel>("EditPane").IsEnabled && shell.Q<Button>("ReturnRaw").IsVisible,
                  "New JPEG should allow returning to RAF without editing");
            shell.Q<Button>("ReturnRaw").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(list.SelectedItem==raw && shell.Q<Button>("Export").IsEnabled,"Return to source RAF");
            shell.Filter(3);
            var selected=(Frame)list.SelectedItem;
            var second=Path.Combine(dir,"DSCF0002_1.jpg");
            File.WriteAllBytes(second,PreviewTests.Jpeg(1));
            shell.IncludeResults(new[]{selected},new[]{second});
            Check(list.Items.Count==1 && list.SelectedItem==selected,"Export changed selection or label filter");
            shell.Filter(-1);
            Check(list.Items.Count==count+2 && list.Items.Cast<Frame>().Any(f=>f.FilePath==second),
                  "Batch result missing after clearing filter");
            var late=Path.Combine(dir,"DSCF0001_2.jpg");
            File.WriteAllBytes(late,PreviewTests.Jpeg(1));
            shell.IncludeResults(new[]{raw},new[]{late});
            Check(list.Items.Count==count+3 && list.SelectedItem==selected && shell.State.LastFile==selected.Name,
                  "A late export changed the frame selected during processing");
            shell.OpenFolder(dir,original.Name);
            Wait(()=>shell.State.LastFile==original.Name && shell.Q<Image>("Picture").Source!=null,"Reopen targeting JPEG");
            var jpeg=(Frame)list.SelectedItem;
            Check(jpeg.Name==original.Name && !jpeg.IsRaw && jpeg.Label==1 && !shell.Q<Button>("Export").IsEnabled,
                  "Requested JPEG resolved to RAF or lost its label");
            shell.Q<Button>("ReturnRaw").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((Frame)list.SelectedItem).Name==raw.Name,"Reopened pair failed to return to RAF");
        }
        internal static void Capture(Shell app,string name)
        {
            var grid=app.Q<Grid>("Root");
            grid.UpdateLayout();
            var bitmap=new RenderTargetBitmap((int)grid.ActualWidth,(int)grid.ActualHeight,96,96,PixelFormats.Pbgra32);
            bitmap.Render(grid);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using(var file=File.Create("build/"+name+".png")) encoder.Save(file);
        }
        internal static void CaptureDialog(Window dlg,string name)
        {
            dlg.UpdateLayout();
            var root=(FrameworkElement)dlg.Content;
            var bitmap=new RenderTargetBitmap((int)(root.ActualWidth+root.Margin.Left+root.Margin.Right),(int)(root.ActualHeight+root.Margin.Top+root.Margin.Bottom),96,96,PixelFormats.Pbgra32);
            bitmap.Render(root);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using(var file=File.Create("build/"+name+".png")) encoder.Save(file);
        }
        static void CheckLicense(Window help)
        {
            var panel=(StackPanel)((ScrollViewer)help.Content).Content;
            var about=panel.Children.OfType<DockPanel>().Single();
            var product=about.Children.OfType<StackPanel>().Single();
            Check(product.Children.OfType<TextBlock>().Any(t=>t.Text==AppInfo.Copyright),"Missing copyright in Help");
            bool shown=false;
            help.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate
            {
                var license=help.OwnedWindows.Cast<Window>().Single();
                var terms=((DockPanel)license.Content).Children.OfType<TextBox>().Single();
                var text=File.ReadAllText("LICENSE.txt");
                Check(terms.IsReadOnly && terms.Text.Replace("\r\n","\n")==text.Replace("\r\n","\n") &&
                    text.Contains(AppInfo.Copyright) && text.StartsWith("MIT License") && text.Contains("modify, merge"),
                    "Missing or stale license text");
                CaptureDialog(license,"license");
                shown=true;
                license.Close();
            }));
            about.Children.OfType<Button>().Single(b=>b.Name=="ShowLicense").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(shown,"License dialog did not open");
        }
        internal static void CheckDialog(Shell shell,string method,string name)
        {
            bool shown=false;
            shell.Win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate
            {
                var dlg=shell.Win.OwnedWindows.Cast<Window>().FirstOrDefault();
                if (dlg==null) return;
                CaptureDialog(dlg,name);
                if(method=="Help") CheckLicense(dlg);
                shown=true;
                if(method=="SaveNamed")
                {
                    var fields=(StackPanel)dlg.Content;
                    fields.Children.OfType<TextBox>().Single().Text="Тест · 14 режимов";
                    var ok=fields.Children.OfType<DockPanel>().Single().Children.OfType<Button>().Single(b=>b.IsDefault);
                    Check(ok.IsEnabled,"Preset save button is disabled");
                    ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                else dlg.Close();
            }));
            typeof(Shell).GetMethod(method,System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(shell,null);
            Check(shown,"Dialog "+name);
        }
        static void Ui()
        {
            Store.Root=Path.GetFullPath("build/settings-"+Guid.NewGuid().ToString("N"));
            string dir=Directory.CreateDirectory(Path.Combine(Store.Root,"TestRoll")).FullName;
            for(int i=1;i<=21;i++)
            {
                var jpg=PreviewTests.Jpeg(i%2+1);
                var stem=Path.Combine(dir,"DSCF"+i.ToString("0000"));
                File.WriteAllBytes(stem+".RAF",PreviewTests.Raf(jpg));
                // Different orientation makes accidental substitution of the
                // sibling JPEG for its RAF visible, including at 100% zoom.
                if(i==1) File.WriteAllBytes(stem+".JPG",PreviewTests.Jpeg(6));
                if(i==2) File.WriteAllBytes(stem+".jPeG",PreviewTests.Jpeg(8));
            }
            var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            RafScanQueueTests.Run();
            RafCheckTests.Run();
            PhotoCopiesTests.Run();
            ImageClipboardTests.Run();
            ImageSaveTests.Run();
            EditingTests.Run();
            LightroomPresetTests.Run();
            BatchEditingTests.Run();
            WindowLayoutTests.Run();
            LanguageTests.Run();
            UpdatePanelTests.Run();
            CameraConsentTests.Run();
            MatrixSyncUiTests.Run();
            var shell=new Shell(new Workspace());
            var w=shell.Win;
            w.ShowInTaskbar=false;
            w.WindowStartupLocation=WindowStartupLocation.Manual; w.Left=-16000; w.Top=-16000;
            w.WindowState=WindowState.Normal;w.Width=1344;w.Height=904;
            w.ShowActivated=false; w.Show(); Pump(100);
            Capture(shell,"landing");
            shell.OpenFolder(dir,null);
            Wait(()=>shell.Q<Image>("Picture").Source!=null,"Missing preview");
            var list=shell.Q<ListBox>("Strip");
            Check(list.Items.Count==23,"Missing separate JPEG cards");
            Check(list.Items.Cast<Frame>().Take(4).Select(f=>f.Name).SequenceEqual(
                new[]{"DSCF0001.RAF","DSCF0001.JPG","DSCF0002.RAF","DSCF0002.jPeG"}),"Same-stem order");
            shell.Mark(3);
            ClickCard(shell,1);
            Check(((BitmapSource)shell.Q<Image>("Picture").Source).PixelWidth==64,"JPEG preview orientation");
            shell.Mark(1);
            Check(((Frame)list.Items[0]).Label==3 && ((Frame)list.Items[1]).Label==1,"Pair label independence");
            ClickCard(shell,2,.4,.87); shell.Mark(3);
            ClickCard(shell,3,.8,.87);
            ClickCard(shell,0);
            shell.Q<Button>("Actual").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(120);
            Check(((BitmapSource)shell.Q<Image>("Picture").Source).PixelWidth==96 &&
                shell.Q<TextBlock>("SourceText").Text=="Превью RAF","RAF 100% substituted the companion JPEG");
            PanTests.Check(shell);
            shell.Q<Button>("Fit").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ClickCard(shell,list.Items.Count-1);
            ClickCard(shell,0);
            for(int i=3;i<list.Items.Count;i++) list.SelectedIndex=i;
            list.SelectedIndex=0;
            Wait(()=>shell.Q<Image>("Picture").Source!=null,"Superseded preview");
            Wait(()=>list.Items.Cast<Frame>().Take(9).All(f=>f.Small!=null),"Visible thumbnails");
            Pump(150);
            Capture(shell,"cull");
            shell.Filter(3); Check(list.Items.Count==2,"Filter");
            shell.Mark(0); Check(list.Items.Count==1 && list.SelectedIndex==0,"Filter with label removal");
            shell.Undo(); Check(list.Items.Count==2,"Undo filtered label");
            shell.Mark(0);
            shell.Filter(-1);
            shell.Q<Button>("Convert").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ClickCard(shell,1);
            Check(!shell.Q<StackPanel>("EditPane").IsEnabled && !shell.Q<Button>("Export").IsEnabled &&
                  !shell.Q<Button>("Proof").IsEnabled,"Editing enabled on a JPEG");
            ClickCard(shell,0);
            Check(shell.Q<StackPanel>("EditPane").IsEnabled && shell.Q<Button>("Export").IsEnabled &&
                  shell.Q<Button>("Proof").IsEnabled,"Editing unavailable on RAF after JPEG click");
            var first=(Frame)list.Items[0];
            var second=(Frame)list.Items[2];
            var third=(Frame)list.Items[4];
            shell.AcceptCamera(Enumerable.Range(1,7).Select(n=>new Recipe {Name="Camera "+n,WB=2,Red=n}).ToArray());
            string camera=Store.Encode(shell.State.Camera);
            shell.ApplyCameraBank(0);
            Check(shell.Active.Red==1 && shell.Active!=shell.State.Camera[0],"Camera settings were not copied to the RAF");
            ExposureTests.Check(shell);
            InfoPanelTests.Check(shell);
            var wb=shell.Q<StackPanel>("EditPane").Children.OfType<ComboBox>().First();
            wb.SelectedIndex=1; shell.SetPair(4,-5); wb.SelectedIndex=4; shell.SetPair(-2,6); wb.SelectedIndex=1;
            Check(shell.Active.Blue==-5 && shell.Active.Red==4,"Previous mode did not restore");
            ClickCard(shell,2);
            shell.ApplyCameraBank(3);
            Check(shell.Active.Red==4 && shell.Active.Blue==0,"Second RAF inherited first RAF edits");
            shell.SetPair(-1,-1);
            ClickCard(shell,0);
            Check(shell.Active.Blue==-5 && shell.Active.Red==4 && shell.Active.Pair(4).B==6,"Previous RAF did not restore");
            Check(Store.Encode(shell.State.Camera)==camera,"Frame edits changed the camera snapshot");
            var source=new Recipe { WB=0x8001, Red=-3, Blue=-2, Film=16 };
            var merged=shell.Active.Copy(); merged.TakeWhiteBalance(source);
            Check(merged.WB==0x8001 && merged.Red==-3 && merged.Blue==-2 && merged.Film==Recipe.Shot &&
                merged.Pair(2).B==-5 && merged.Pair(4).B==6,"Merge one WB into the frame settings");
            wb.IsDropDownOpen=true;
            Pump(80);
            Check(wb.ItemContainerGenerator.ContainerFromIndex(1)!=null,"WB selection popup");
            wb.IsDropDownOpen=false;
            Pump(120); Capture(shell,"develop");
            CheckDialog(shell,"Matrix","matrix");
            CheckDialog(shell,"SaveNamed","named");
            Check(shell.State.Presets.Count==1 && shell.State.Presets[0].Name=="Тест · 14 режимов","Named save");
            ClickCard(shell,4);
            var load=shell.Q<StackPanel>("EditPane").Children.OfType<DockPanel>()
                .SelectMany(p=>p.Children.OfType<Button>()).Single(b=>(b.Content as string)=="Загрузить");
            Check(load.IsEnabled,"Preset load is disabled");
            load.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(shell.Active.Blue==-5 && shell.Active.Red==4 && shell.Active.Pair(4).B==6,"Named load");
            shell.SetPair(1,2);
            Check(shell.State.Presets[0].Blue==-5,"Edit changed the named snapshot");
            ClickCard(shell,0);
            Check(shell.Active.Red==4 && shell.Active.Blue==-5,"Editing a loaded preset affected the original RAF");
            CheckOutputStrip(shell,dir);
            CheckDialog(shell,"PresetMenu","menu");
            CheckDialog(shell,"Help","help");
            w.Width=990;w.Height=683;
            shell.Q<ScrollViewer>("OptionsScroll").ScrollToBottom();
            Pump(100); Capture(shell,"compact");
            w.Close(); Pump(50);
            var settings=Store.LoadWorkspace();
            var edits=new FrameEdits();
            var restored=edits.Read(first);
            var other=edits.Read(second);
            var loaded=edits.Read(third);
            Check(restored!=null && restored.Settings.Red==4 && restored.Settings.Blue==-5 && restored.Settings.Pair(4).B==6 &&
                other!=null && other.Settings.Blue==-1 && loaded!=null && loaded.Settings.Blue==2,"Per-RAF autosave failed");
            Check(Store.Encode(settings.Camera)==camera,"Camera snapshot changed on restart");
            Check(settings.Presets.Count==1 && settings.Presets[0].Pair(4).B==6 && settings.Presets[0].Blue==-5,
                "Named preset lost on restart");
            var labels=Store.Read<System.Collections.Generic.Dictionary<string,int>>(Store.Labels(dir));
            Check(labels.Count==2 && labels["DSCF0001.JPG"]==1 && labels["DSCF0002.RAF"]==3,"Independent labels failed");
            foreach(string path in Directory.GetFiles(dir)) File.Delete(path);
            Directory.Delete(dir);
            File.Delete(Store.Labels(dir));Directory.Delete(Path.Combine(Store.Root,"labels"));
            Directory.Delete(Path.Combine(Store.Root,"edits"),true);
            File.Delete(Store.Settings);File.Delete(Store.Settings+".bak");
            File.Delete(Store.Library);File.Delete(Store.Library+".bak");Directory.Delete(Store.Root);
            Console.WriteLine("UI OK: left clicks, recycled cards, separate RAF/JPEG, zoom, labels, JPEG lock, WB switch, named save/load and restart.");
            PresetPickerTests.Check();
            FrameEditTests.Check();
            CorrectionMenuTests.Check();
            CorrectionSourceTests.Check();
            ProofCacheTests.Run();
            ProofTests.Check();
            CullingTests.Run();
            SelectionTests.Run();
            FilterTests.Run();
            FolderPanelTests.Run();
            PanelWidthTests.Run();
            StripHeightTests.Run();
            ThumbQueueTests.Run();
            CropWorkflowTests.Check();
            GuideWorkflowTests.Run();
            PerspectiveWorkflowTests.Run();
            app.Shutdown();
        }
        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                // Baseline captions and EXIF units are Russian, including on English runners.
                L.Use("ru");
                if(args.Length==1 && args[0]=="--ui-only") { Ui();return 0; }
                PortableTests.Run();
                ReleaseTests.Run();
                PortableUpdateTests.Run();
                if(PreviewTests.Main()!=0 || ProfileTests.Main()!=0 || ModelTests.Main()!=0 ||
                    TransportTests.Main()!=0 || DevelopTests.Main()!=0) return 1;
            RawPreviewTests.Check();
            RasterTests.Run();
            EditedImageTests.Run();
            AdjustmentRendererTests.Run();
            LegacyPresetTests.Run();
            PresetPackTests.Run();
            AdjustmentOutputTests.Run();
            RafIntegrityTests.Run();
            PairingTests.Run();
            LibraryTests.Check();
            LanguageCoverageTests.Check();
            WhiteBalanceTests.Check(); CameraBankTests.Check(); MatrixSyncTests.Check(); FujiMetadataTests.Check();
            CropStoreTests.Check(); CropGeometryTests.Check(); CropRendererTests.Check();
            UprightTests.Run(); PerspectiveRendererTests.Run();
            Ui();return 0;
            }
            catch(Exception e) { Console.Error.WriteLine(e);return 1; }
        }
    }
}
