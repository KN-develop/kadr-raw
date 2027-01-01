using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path=System.IO.Path;

namespace RawDesk
{
    internal static class EditingTests
    {
        static void Require(bool ok,string detail)
        {
            if(!ok) throw new Exception("Editing: "+detail);
        }

        static void Press(Shell s,string name)
        {
            var button=s.Q<Button>(name);
            Require(button!=null && button.IsVisible && button.IsEnabled,"Unavailable "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            s.Win.UpdateLayout();
        }

        static bool Marked(Shell s,string tool)
        {
            return s.Q<Ellipse>("Tool"+tool+"Mark").IsVisible;
        }

        static void Show(Shell s,string file)
        {
            var strip=s.Q<ListBox>("Strip");
            var frame=strip.Items.Cast<Frame>().Single(f=>f.Name==file);
            s.SelectCard(strip.Items.IndexOf(frame),ModifierKeys.None);
            TestSuite.Wait(()=>s.Q<Image>("Picture").Source!=null && s.Q<TextBlock>("Filename").Text==file,"Display "+file);
        }

        static void SendKey(Shell shell,Key key,bool down=true)
        {
            shell.Win.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(shell.Win),
                Environment.TickCount,key) { RoutedEvent=down?Keyboard.PreviewKeyDownEvent:Keyboard.PreviewKeyUpEvent });
        }

        static void Experimental(Shell shell,bool enabled,bool save=true)
        {
            bool before=shell.State.ExperimentalFeatures;
            bool shown=false;
            shell.Win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate
            {
                var dialog=shell.Win.OwnedWindows.Cast<Window>().Single();
                var option=(CheckBox)LogicalTreeHelper.FindLogicalNode(dialog,"ExperimentalFeatures");
                Require(option!=null && option.IsVisible && option.IsEnabled && option.IsChecked==before,
                    "Experimental features preference missing or out of sync");
                if(L.Language=="en") Require((string)option.Content=="Enable experimental features","Experimental features translation");
                option.IsChecked=enabled;
                shown=true;
                if(save) ((Button)LogicalTreeHelper.FindLogicalNode(dialog,"SaveSettings"))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                else dialog.Close();
            }));
            Press(shell,"Settings");
            bool expected=save?enabled:before;
            Require(shown && shell.State.ExperimentalFeatures==expected && Store.LoadWorkspace().ExperimentalFeatures==expected &&
                shell.Q<Button>("Editing").IsVisible==expected,"Experimental features persistence or button visibility");
        }

        internal static void Run()
        {
            string previous=Store.Root;
            Store.Root=Path.GetFullPath(Path.Combine("build","editing-ui-"+Guid.NewGuid().ToString("N")));
            string dir=Directory.CreateDirectory(Path.Combine(Store.Root,"Roll")).FullName;
            bool usb=false;
            var shell=new Shell(new Workspace { CheckRafOnOpen=false },delegate { usb=true; throw new Exception("Unexpected USB"); });
            try
            {
                var win=shell.Win;
                win.ShowActivated=false; win.ShowInTaskbar=false;
                win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
                win.WindowState=WindowState.Normal; win.Width=1360; win.Height=920;
                var original=PerspectiveWorkflowTests.Facade();
                var raw=PreviewTests.Raf(PreviewTests.Jpeg(6));
                string path=Path.Combine(dir,"City.JPG"),raf=Path.Combine(dir,"Other.RAF");
                File.WriteAllBytes(path,original);
                File.WriteAllBytes(raf,raw);
                File.WriteAllBytes(Path.Combine(dir,"Sky.NEF"),RawPreviewTests.Sample(".NEF"));
                win.Show();
                Require(!shell.State.ExperimentalFeatures && !shell.Q<Button>("Editing").IsVisible,"Editor must be opt-in");
                SendKey(shell,Key.F4);
                Require(!shell.Q<Border>("EditRail").IsVisible,"F4 opened the disabled editor");
                Experimental(shell,true,false);
                Experimental(shell,true);
                SendKey(shell,Key.F4);
                Require(!shell.Q<Button>("SaveImage").IsEnabled && shell.Q<Border>("EditRail").IsVisible,"Empty editor");
                shell.OpenFolder(dir,"City.JPG");
                var list=shell.Q<ListBox>("Strip");
                var picture=shell.Q<Image>("Picture");
                TestSuite.Wait(()=>picture.Source!=null && list.Items.Count==3,"Editor accepts all file types");
                var source=picture.Source;
                var frame=(Frame)list.SelectedItem;
                Require(shell.Q<Border>("InfoPanel").IsVisible && !shell.Q<Border>("ExportPanel").IsVisible &&
                    !shell.Q<Border>("DeletePanel").IsVisible && !Marked(shell,"Basic"),"Layout or unexpected edits");
                var exposure=shell.Q<Slider>("EditExposure");
                exposure.Value=-.45;
                TestSuite.Wait(()=>picture.Source!=source,"Exposure preview");
                Require(Marked(shell,"Basic") && shell.Q<Button>("SaveImage").IsEnabled,"Missing edit status");
                SendKey(shell,Key.Space);
                TestSuite.Wait(()=>picture.Source==source,"Compare before");
                SendKey(shell,Key.Space,false);
                TestSuite.Wait(()=>picture.Source!=source,"Compare after");
                Press(shell,"UndoAdjustment");
                Require(!Marked(shell,"Basic") && exposure.Value==0,"Undo");
                Press(shell,"RedoAdjustment");
                Require(Marked(shell,"Basic") && exposure.Value==-.45,"Redo");
                shell.Q<Slider>("EditVignette").Value=-36;
                Press(shell,"ResetLight");
                Require(Marked(shell,"Basic") && exposure.Value==0,"Reset affected another group");
                exposure.Value=-.45;
                shell.Q<Slider>("EditTemperature").Value=24;
                TestSuite.Pump(400);
                TestSuite.Capture(shell,"editing-light");
                Press(shell,"ToolCurves"); Press(shell,"CurveChannel1"); Press(shell,"CurveContrast");
                Require(Marked(shell,"Curves") && Marked(shell,"Basic"),"Independent curve marker");
                Press(shell,"ParametricCurve");
                shell.Q<Slider>("EditParametricLights").Value=22;
                Press(shell,"ParametricCurve");
                TestSuite.Pump(140); TestSuite.Capture(shell,"editing-curves");
                Press(shell,"ToolMixer"); Press(shell,"MixBand5");
                shell.Q<Slider>("EditHue5").Value=-25;
                Require(Marked(shell,"Mixer"),"HSL marker");
                Press(shell,"ToolGrading");
                Press(shell,"GradeZone3");
                shell.Q<Slider>("EditGradeLum3").Value=5;
                Press(shell,"GradeZone1");
                shell.Q<Slider>("EditGradeHue1").Value=28;
                shell.Q<Slider>("EditGradeSat1").Value=20;
                TestSuite.Pump(160); TestSuite.Capture(shell,"editing-grading");
                foreach(var name in new[]{"Details","Optics","Blur","Calibration"}) Press(shell,"Tool"+name);
                Press(shell,"ToolGeometry");
                shell.Q<ComboBox>("CropAspect").SelectedIndex=2;
                Press(shell,"PerspectiveTab");
                shell.Q<Slider>("PerspectiveVertical").Value=10;
                Press(shell,"CropApply");
                TestSuite.Wait(()=>((BitmapSource)picture.Source).PixelWidth==800,"Edited crop");
                Require(Marked(shell,"Geometry") && Marked(shell,"Basic") && Marked(shell,"Grading"),"Geometry erased edits");
                Press(shell,"ToolGeometry"); Press(shell,"CropReset"); Press(shell,"CropApply");
                var stored=CropStore.Read(frame);
                Require(!stored.HasFraming && stored.Perspective.Vertical==10 && stored.Edits["Hue5"]==-25 &&
                    stored.Edits.CurveChanged(1) && stored.Edits["Exposure"]==-.45 &&
                    stored.Edits["ParametricLights"]==22 && stored.Edits["GradeLum3"]==5,"Crop reset damaged edits");
                Press(shell,"ToolBasic");
                Show(shell,"Sky.NEF");
                Require(!Marked(shell,"Basic") && !Marked(shell,"Geometry") && !shell.Q<Button>("UndoAdjustment").IsEnabled,
                    "Edits leaked across frames");
                exposure.Value=1;
                Show(shell,"City.JPG");
                Require(exposure.Value==-.45 && Marked(shell,"Geometry"),"Frame restoration");
                Press(shell,"Convert");
                Require(list.Items.Count==2 && !shell.Q<Border>("EditRail").IsVisible,"Camera-only format filter");
                Press(shell,"Editing");
                Require(list.Items.Count==3 && Marked(shell,"Curves"),"Return from camera mode");
                Show(shell,"Sky.NEF");
                Require(exposure.Value==1 && Marked(shell,"Basic"),"NEF draft");
                Press(shell,"RevertImage");
                Require(!Marked(shell,"Basic") && exposure.Value==0,"Reset all");
                Show(shell,"Other.RAF");
                exposure.Value=-1;
                ImageSaveTests.Save(shell,"SaveImageCopy","Other-1.jpg",false);
                TestSuite.Wait(()=>shell.Q<TextBlock>("Filename").Text=="Other-1.jpg","RAF JPEG output");
                Require(CropStore.Read(raf).Edits["Exposure"]==-1 && File.ReadAllBytes(raf).SequenceEqual(raw) &&
                    File.ReadAllBytes(path).SequenceEqual(original) && !usb,"Changed original, lost RAF edits or contacted camera");
                shell.OpenFolder(dir,"City.JPG");
                TestSuite.Wait(()=>shell.Q<TextBlock>("Filename").Text=="City.JPG" && picture.Source!=null,"Reopen");
                Require(exposure.Value==-.45 && Marked(shell,"Mixer"),"Persistent draft");
                LanguageTests.SelectLanguage(shell,1);
                Require(shell.Q<Border>("EditRail").IsVisible && (string)shell.Q<Button>("Editing").ToolTip=="Edit · F4" &&
                    shell.Q<Slider>("EditExposure").Value==-.45 && Marked(shell,"Curves"),"Live translation");
                win.Width=960; win.Height=620;
                TestSuite.Pump(120); TestSuite.Capture(shell,"editing-compact");
                var root=shell.Q<Grid>("Root");
                var rail=shell.Q<Border>("EditRail");
                var last=shell.Q<Button>("ToolPresets");
                Require(rail.TranslatePoint(new Point(rail.ActualWidth,0),root).X<=root.ActualWidth+1 &&
                    last.TranslatePoint(new Point(0,last.ActualHeight),rail).Y<=rail.ActualHeight+1,"Clipped editing tools");
                Press(shell,"ToolGeometry"); Press(shell,"CropCancel"); Press(shell,"Cull");
                Require(!shell.Q<Border>("EditRail").IsVisible && shell.Q<Button>("CropButton").IsVisible,"Return to Cull");
                Press(shell,"Editing");
                Experimental(shell,false,false);
                Require(shell.Q<Border>("EditRail").IsVisible,"Cancelling settings closed the editor");
                shell.Q<Slider>("EditExposure").Value=.5;
                Experimental(shell,false);
                TestSuite.Wait(()=>!shell.Q<Border>("EditRail").IsVisible && shell.Q<StackPanel>("SelectPane").IsVisible,
                    "Disabling editing did not return to Cull");
                Require(CropStore.Read(frame).Edits["Exposure"]==.5,"Disabling editing did not save the draft");
                SendKey(shell,Key.F4);
                Require(!shell.Q<Border>("EditRail").IsVisible,"F4 reopened the disabled editor");
                Console.WriteLine("Editing UI OK: previews, compare, undo, section marks, geometry, formats, save and language.");
            }
            finally
            {
                shell.Win.Close(); TestSuite.Pump(100);
                string root=Store.Root; Store.Root=previous; L.Use("ru");
                TestSuite.DeleteTestDirectory(root);
            }
        }
    }
}
