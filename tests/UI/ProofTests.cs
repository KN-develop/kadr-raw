using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace RawDesk
{
    // Pause each simulated D185 write until the UI has exercised the in-flight state.
    // The transport in DevelopTests rejects every operation outside the proof protocol.
    internal sealed class ProofTests
    {
        readonly AutoResetEvent resume=new AutoResetEvent(false);
        readonly ConcurrentQueue<int> profiles=new ConcurrentQueue<int>();
        readonly byte[] raf=PreviewTests.Raf(PreviewTests.Jpeg(1)), output=PreviewTests.Jpeg(6,6240,4160);
        readonly byte[] reduced=PreviewTests.Jpeg(6,3120,2080);
        int opens;
        volatile bool disconnected, expectFast;
        string exportFolder;
        CameraBankTests.Mock bankCamera;
        Shell shell;
        Image picture;
        Button connect;
        int Width { get { return picture.Source==null ? 0 : ((BitmapSource)picture.Source).PixelWidth; } }
        bool FullProof { get { return Width==4160 && ((BitmapSource)picture.Source).PixelHeight==6240; } }
        bool SmallProof { get { return Width==2080 && ((BitmapSource)picture.Source).PixelHeight==3120; } }

        static void Require(bool ok,string reason)
        {
            if(!ok) throw new Exception("Proof: "+reason);
        }
        IPtp Open()
        {
            Interlocked.Increment(ref opens);
            if(disconnected) throw new IOException("USB disconnected");
            if(bankCamera!=null) return bankCamera;
            if(exportFolder!=null) return DevelopTests.ExportCamera(raf,exportFolder);
            bool fast=expectFast;
            return DevelopTests.ProofCamera(raf,fast?reduced:output,Path.Combine(Store.Root,"proof"),data=>
            {
                profiles.Enqueue(BitConverter.ToInt32(data,561));
                Require(resume.WaitOne(30000),"Timed out waiting for the UI to resume the simulated transfer");
            },fastPreview:fast);
        }
        void Upload(int n,int red)
        {
            TestSuite.Wait(()=>!profiles.IsEmpty,"Missing proof request "+n);
            int actual;
            Require(opens==n && profiles.TryDequeue(out actual) && actual==red,"Wrong recipe or request count at "+n);
            Require(!connect.IsEnabled && shell.Q<StackPanel>("EditPane").IsEnabled,
                "Editing must stay available while USB is occupied");
        }
        void Finish()
        {
            var before=picture.Source;
            resume.Set();
            TestSuite.Wait(()=>connect.IsEnabled && (expectFast?SmallProof:FullProof) && picture.Source!=before,
                "Missing camera proof or incorrect dimensions");
        }
        void Space(bool down)
        {
            var e=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(shell.Win),
                Environment.TickCount,Key.Space) { RoutedEvent=down?Keyboard.PreviewKeyDownEvent:Keyboard.PreviewKeyUpEvent };
            shell.Q<CheckBox>("AutoProof").RaiseEvent(e);
            Require(e.Handled && shell.State.AutoProof,"Space ignored or changed the auto proof checkbox");
        }
        void FinishWhileComparing()
        {
            var stage=shell.Q<Grid>("Stage");
            stage.Width=20; stage.Height=18;
            Click("Actual"); stage.UpdateLayout();
            shell.Pan(-5,7);
            var before=picture.Source;
            var size=new Size(picture.Width,picture.Height);
            var offset=picture.RenderTransform.Value;
            Action sameView=()=>Require(size==new Size(picture.Width,picture.Height) &&
                picture.RenderTransform.Value==offset,"Zoom or pan jumped while comparing");
            Space(true);
            Require(Width==96,"Space must show the original during transfer");
            sameView();
            resume.Set();
            TestSuite.Wait(()=>connect.IsEnabled,"Held Space blocked proof");
            Require(Width==96 && shell.Q<TextBlock>("HistogramSource").Text=="Превью RAF",
                "Incoming proof interrupted comparison");
            sameView();
            Space(false);
            Require(FullProof && picture.Source!=before && shell.Q<TextBlock>("HistogramSource").Text=="Предпросмотр",
                "Space release did not restore the latest proof");
            sameView();
            stage.Width=stage.Height=double.NaN;
            Click("Fit"); stage.UpdateLayout();
        }
        void Click(Button button)
        {
            Require(button.IsEnabled && button.IsVisible,"Unavailable button "+button.Name+" "+button.Content);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        void Click(string name) { Click(shell.Q<Button>(name)); }
        void Thumbnail(int index,bool developed,bool cropped=false)
        {
            // Embedded RAFs are tiny landscapes, camera previews are large portraits.
            var strip=shell.Q<ListBox>("Strip");
            TestSuite.Wait(delegate
            {
                var card=strip.ItemContainerGenerator.ContainerFromIndex(index) as ListBoxItem;
                if(card==null || card.Template==null) return false;
                var photo=card.Template.FindName("thumbnail",card) as Image;
                var image=photo==null?null:photo.Source as BitmapSource;
                if(image==null || !photo.IsVisible) return false;
                if(!developed) return image.PixelWidth==(cropped?48:96) && image.PixelHeight==64;
                return image.PixelHeight>=240 && image.PixelHeight<=768 &&
                    Math.Abs(image.PixelWidth-image.PixelHeight*(cropped?1:2)/3.0)<2;
            },"Expected "+(cropped?"cropped ":"")+(developed?"proof":"embedded")+" thumbnail "+index);
        }
        void NoProof(int expected)
        {
            TestSuite.Wait(()=>connect.IsEnabled && Width==96,"Original preview missing");
            TestSuite.Pump(450);
            Require(Width==96 && opens==expected && profiles.IsEmpty,"Unexpected proof after cancellation or navigation");
        }
        void Restored(int expected,bool fast)
        {
            TestSuite.Wait(()=>opens!=expected || (fast?SmallProof:FullProof),"Missing cached preview on return");
            TestSuite.Pump(500); // Longer than the automatic preview delay.
            Require(opens==expected && profiles.IsEmpty && connect.IsEnabled && (fast?SmallProof:FullProof),
                "Returning to an unchanged RAF started a USB request or lost the cached preview");
            var source=shell.Q<TextBlock>("SourceText").Text;
            Require(source.StartsWith(fast?"Быстрое превью":"Предпросмотр") && source.Contains("Пробел для сравнения") &&
                shell.Q<Button>("ResetProof").IsVisible && shell.Q<TextBlock>("HistogramSource").Text=="Предпросмотр",
                "Restored preview has the wrong quality, status or histogram");
        }
        void Run(string roll)
        {
            // PreviewTests reserves the last 512 bytes after metadata for the CFA stub.
            Encoding.ASCII.GetBytes("X-T30 II\0").CopyTo(raf,28);
            BitConverter.GetBytes(raf.Length-512).Reverse().ToArray().CopyTo(raf,100);
            BitConverter.GetBytes(512).Reverse().ToArray().CopyTo(raf,104);
            File.WriteAllBytes(Path.Combine(roll,"DSCF0001.RAF"),raf);
            File.WriteAllBytes(Path.Combine(roll,"DSCF0002.RAF"),raf);
            File.WriteAllBytes(Path.Combine(roll,"DSCF0002.JPG"),PreviewTests.Jpeg(1));
            var workspace=new Workspace();
            workspace.Add(new Recipe { Name="Test preset",WB=2,Red=9,Blue=3 });
            workspace.Banks[0]=new Recipe { Name="Legacy",WB=2,Red=-7,Blue=-6 };
            shell=new Shell(workspace,Open);
            var win=shell.Win;
            win.ShowInTaskbar=false; win.ShowActivated=false;
            win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
            win.WindowState=WindowState.Normal; win.Width=1344; win.Height=904;
            picture=shell.Q<Image>("Picture"); connect=shell.Q<Button>("Connect");
            win.Show(); shell.OpenFolder(roll,null);
            TestSuite.Wait(()=>Width==96,"Proof test RAF");
            Click("Convert");
            var auto=shell.Q<CheckBox>("AutoProof");
            var fast=shell.Q<CheckBox>("FastProof");
            Require(!workspace.FastProof && fast.IsChecked==false && fast.IsVisible && fast.IsEnabled,
                "Fast preview must be visible and opt-in");
            Require(!workspace.AutoProof && auto.IsChecked==false && auto.IsEnabled,"Auto proof must be opt-in");
            var editor=shell.Q<StackPanel>("EditPane");
            var cameraList=editor.Children.OfType<DockPanel>().SelectMany(p=>p.Children.OfType<ComboBox>())
                .Single(b=>b.Name=="CameraList");
            var reset=editor.Children.OfType<Button>().Single(b=>b.Name=="ResetFrame");
            var original=Store.Encode(shell.Active);
            Require(shell.Active.Red==Recipe.Shot,"Initial RAF inherited a working bank");
            auto.IsChecked=true; NoProof(0);
            var camera=Enumerable.Range(1,7).Select(n=>new Recipe {Name="Film "+n,WB=2,Red=n,Blue=-n}).ToArray();
            camera[1].Red=-4;
            shell.AcceptCamera(camera);
            var pcBanks=Store.Encode(workspace.Banks);
            var cameraBanks=Store.Encode(workspace.Camera);
            NoProof(0);
            Require(cameraList.SelectedIndex==-1 && Store.Encode(shell.Active)==original,
                "Reading banks selected a recipe on a clean RAF");
            auto.IsChecked=false;
            cameraList.SelectedIndex=0;
            Require(shell.ActiveCameraBank==1 && shell.Active.Red==1 && shell.Active!=workspace.Camera[0],
                "Selecting C1 did not copy the camera recipe");
            Click("Proof"); Upload(1,1); Finish();
            Thumbnail(0,true);
            Thumbnail(1,false);
            Click("Next"); NoProof(1);
            Thumbnail(0,true);
            Click("Prev"); Restored(1,false);
            var first=picture.Source;
            cameraList.SelectedIndex=2;
            Require(picture.Source==first && shell.ActiveCameraBank==3 &&
                shell.Q<TextBlock>("SourceText").Text.Contains("Настройки изменены"),"Bank switch reset the manual proof");
            shell.SetPair(2,-6);
            TestSuite.Pump(450);
            Require(picture.Source==first && opens==1 && shell.ActiveCameraBank==0 && cameraList.SelectedIndex==-1,
                "A manual edit replaced the proof or kept the camera link");
            TestSuite.Capture(shell,"proof-edited");
            Click("Cull"); Click("Convert");
            Require(picture.Source==first,"Lost manual proof after mode switch");
            Click("ResetProof");
            Thumbnail(0,false);
            Require(Width==96 && shell.Active.Red==2,"Reset changed the recipe or kept the proof");
            auto.IsChecked=true;
            Click("Next"); NoProof(1);
            auto.IsChecked=false;
            Require(cameraList.SelectedIndex==-1 && Store.Encode(shell.Active)==original,
                "Another RAF inherited the first frame's edits");
            cameraList.SelectedIndex=0;
            Require(shell.Active.Red==1,"Editing the first frame changed camera C1");
            shell.SetPair(2,-5);
            Click("Prev"); NoProof(1);
            Require(shell.Active.Red==2 && shell.Active.Blue==-6,"Did not restore the first RAF with auto off");

            auto.IsChecked=true;
            TestSuite.Pump(120);
            Require(workspace.AutoProof && opens==1,"Auto proof bypassed debounce");
            Upload(2,2); FinishWhileComparing();
            InfoPanelTests.CheckProof(shell);
            Thumbnail(0,true);
            var second=picture.Source;
            TestSuite.Capture(shell,"proof");

            shell.SetPair(3,-6); TestSuite.Pump(190);
            shell.SetPair(4,-6); shell.SetPair(5,-6); TestSuite.Pump(210);
            Require(opens==2,"Debounce did not restart on the last edit");
            Upload(3,5);
            shell.SetPair(6,-6); shell.SetPair(7,-6);
            TestSuite.Pump(450);
            Require(opens==3 && picture.Source==second,"Parallel proof or old picture dropped");
            resume.Set();
            Upload(4,7);
            Require(picture.Source==second,"Obsolete proof displayed before latest one");
            FinishWhileComparing();

            var latest=picture.Source;
            shell.SetPair(8,-6); auto.IsChecked=false;
            TestSuite.Pump(450);
            Require(!workspace.AutoProof && opens==4 && picture.Source==latest,"Disabling auto left a request pending");
            auto.IsChecked=true; Click("Next"); Upload(5,2);
            Click("Cull"); Click("Convert"); Finish();
            Click("Cull"); Click("Convert"); TestSuite.Pump(450);
            Require(opens==5 && FullProof,"Mode switch repeated an in-flight or finished proof");
            Require(shell.Active.Red==2 && shell.Active.Blue==-5,"The second RAF lost its independent edits");
            Click("Next"); NoProof(5);
            Click("Prev"); Restored(5,false);
            Space(true);
            Require(Width==96 && shell.Q<TextBlock>("HistogramSource").Text=="Превью RAF",
                "Comparing a restored proof did not show the original");
            Space(false);
            Require(FullProof && shell.Q<TextBlock>("HistogramSource").Text=="Предпросмотр",
                "Releasing Space did not restore the cached preview and histogram");
            auto.IsChecked=false;
            fast.IsChecked=true;
            Click("Next"); NoProof(5);
            Thumbnail(1,false);
            Click("Prev"); NoProof(5); // Full resolution cannot satisfy a fast preview lookup.
            fast.IsChecked=false;
            Click(reset); NoProof(5);
            auto.IsChecked=true;
            Require(cameraList.SelectedIndex==-1 && Store.Encode(shell.Active)==original,
                "Restoring file settings retained the edited recipe");
            cameraList.SelectedIndex=1;
            Upload(6,-4); Finish();
            shell.SetPair(-3,2); Upload(7,-3);
            shell.SetPair(-2,2);
            Click("ResetProof"); resume.Set(); NoProof(7);
            Require(shell.Active.Red==-2,"Proof reset changed the current recipe during USB");

            Click("Proof"); Upload(8,-2);
            Click("Prev");
            Require(shell.Active.Red==8,"Wrong settings after leaving during USB");
            Click("Next");
            TestSuite.Pump(450);
            Require(opens==8 && Width==96 && shell.Active.Red==-2,"Missing restored settings or parallel proof during USB");
            resume.Set(); Upload(9,-2);
            Require(Width==96,"Obsolete USB completion displayed the old proof");
            Finish();
            shell.SetPair(-1,2); // Leave immediately, before the next automatic proof.
            Click("Next"); NoProof(9);
            Require(!shell.Q<Button>("Proof").IsEnabled,"Proof enabled on JPEG");
            Require(Store.Read<Workspace>(Store.Settings).AutoProof,"Auto proof setting not saved");
            Click("Cull"); Click("Prev"); NoProof(9);
            Click("Convert"); Upload(10,-1); Finish();
            Click("ResetProof");
            auto.IsChecked=false;
            Click("Next"); NoProof(10);
            Click("Prev"); NoProof(10); // Explicit reset must forget the prior result, even with unchanged settings.
            Require(Store.Encode(workspace.Banks)==pcBanks && Store.Encode(workspace.Camera)==cameraBanks,
                "Editing RAF files changed the PC or camera banks");
            camera[1].Red=6;
            shell.AcceptCamera(camera);
            NoProof(10); // A USB refresh is not a request to apply a recipe.
            Require(workspace.Camera[1].Red==6 && shell.Active.Red==-1 && cameraList.SelectedIndex==-1,
                "Camera refresh lost the RAF's private settings or selected a bank");
            Click(reset); NoProof(10);
            auto.IsChecked=true;
            cameraList.SelectedIndex=2;
            Upload(11,3); Finish();
            var bankProof=picture.Source;
            var preset=workspace.Presets.Single();
            shell.ApplyRecipe(preset);
            Require(picture.Source==bankProof,"Local recipe reset the displayed proof");
            Upload(12,9);
            Require(picture.Source==bankProof && shell.Q<TextBlock>("HistogramSource").Text=="Предпросмотр",
                "Local recipe dropped the image or histogram while developing");
            Finish();
            Require(shell.Active.Red==9 && shell.State.Camera[2].Red==3 &&
                shell.ActiveLocalPreset==preset && !shell.LocalPresetModified && cameraList.SelectedIndex==-1,
                "Local preset modified the camera snapshot or retained the bank link");
            var last=picture.Source;
            disconnected=true;
            shell.SetPair(1,1);
            TestSuite.Wait(()=>opens==13 && connect.IsEnabled && shell.Q<TextBlock>("Status").Text.Contains("USB disconnected"),
                "Missing non-modal auto preview error");
            Require(picture.Source==last,"Failure discarded the prior proof");
            var sync=(Button)LogicalTreeHelper.FindLogicalNode(editor,"SyncBalance");
            Require(!sync.IsEnabled,"Lost connection left a trusted camera snapshot");
            disconnected=false;
            shell.SetPair(2,1); Upload(14,2); Finish();
            Require(!sync.IsEnabled,"A successful proof alone verified the camera banks");
            shell.AcceptCamera(camera); // Simulate fresh bank data from the reconnected body.
            Require(sync.IsEnabled,"New bank snapshot did not restore sync");
            shell.SetPair(3,1); Upload(15,3);
            var retained=picture.Source;
            auto.IsChecked=false;
            resume.Set();
            TestSuite.Wait(()=>connect.IsEnabled,"Disabling auto during a transfer blocked USB");
            Require(picture.Source==retained,"Late automatic proof displayed after disabling auto");
            Require(!Directory.EnumerateFiles(Path.Combine(Store.Root,"proof")).Any(),"Temporary proof left behind");
            fast.IsChecked=true;
            TestSuite.Pump(450);
            Require(workspace.FastProof && picture.Source==retained && opens==15,
                "Quality toggle started a manual proof or cleared the last result");
            // Explicit full export after a retained preview must use the RAF and the latest settings.
            exportFolder=roll;
            var strip=shell.Q<ListBox>("Strip");
            var raw=(Frame)strip.SelectedItem;
            var recipe=shell.Active;
            Click("Export");
            TestSuite.Wait(()=>connect.IsEnabled && strip.Items.Count==4,"Full export did not add the new JPEG");
            Require(strip.SelectedItem==raw && raw.IsRaf && picture.Source==retained && shell.Active==recipe &&
                shell.Active.Red==3 && shell.Q<Button>("Export").IsEnabled && shell.Q<Button>("ResetProof").IsVisible,
                "Full export changed the active RAF, proof or recipe");
            Require(opens==16 && File.ReadAllBytes(Path.Combine(roll,"DSCF0002.JPG")).SequenceEqual(PreviewTests.Jpeg(1))
                && File.ReadAllBytes(Path.Combine(roll,"DSCF0002.RAF")).SequenceEqual(raf),"Overwritten paired file");
            strip.SelectedItem=strip.Items.Cast<Frame>().Single(f=>f.Name=="DSCF0002_1.jpg");
            TestSuite.Wait(()=>Width==2560,"Could not open the exported JPEG manually");
            Require(!shell.Q<Button>("ResetProof").IsVisible && !shell.Q<Button>("Proof").IsEnabled && !fast.IsEnabled,
                "Exported JPEG retained proof controls");
            Click("ReturnRaw"); NoProof(16);
            Require(shell.ActiveLocalPreset==preset && shell.LocalPresetModified && shell.Active.Red==3 &&
                preset.Red==9 && shell.ActiveCameraBank==0,"Returning from export lost the RAF's edited preset");

            exportFolder=null;
            expectFast=true;
            Click("Proof"); Upload(17,3); Finish();
            Require(shell.Q<TextBlock>("SourceText").Text.Contains("Быстрое превью") &&
                Store.Read<Workspace>(Store.Settings).FastProof,"Fast preview label or preference missing");
            strip.SelectedItem=strip.Items.Cast<Frame>().Single(f=>f.Name=="DSCF0002_1.jpg");
            TestSuite.Wait(()=>Width==2560,"Missing paired JPEG before returning to a fast preview");
            Click("ReturnRaw"); Restored(17,true);
            var manual=picture.Source;
            var beforeGroup=shell.Active;
            auto.IsChecked=true;
            shell.SelectCard(0,ModifierKeys.Control);
            Click("SelectAll");
            TestSuite.Pump(500);
            Require(opens==17 && picture.Source==manual && raw.IsCurrent && shell.Active==beforeGroup &&
                shell.ActiveLocalPreset==preset && shell.Active.Red==3 && shell.SelectedFrames().Length==4,
                "Extending a group changed the displayed RAF or requested another preview");
            cameraList.SelectedIndex=2;
            Require(picture.Source==manual,"Selecting a bank cleared the previous fast proof");
            Upload(18,3);
            shell.SelectCard(0,ModifierKeys.Control);
            shell.SelectCard(0,ModifierKeys.Control);
            Require(picture.Source==manual && shell.Q<TextBlock>("HistogramSource").Text=="Предпросмотр",
                "Bank proof was lost during automatic refresh");
            Finish();
            Thumbnail(1,true);
            TestSuite.Capture(shell,"fast-preview");
            var small=picture.Source;
            expectFast=false; fast.IsChecked=false;
            Upload(19,3);
            Require(picture.Source==small && shell.ActiveCameraBank==3,"Size change lost the proof or source");
            Finish();
            var large=picture.Source;
            expectFast=true; fast.IsChecked=true;
            Upload(20,3);
            shell.ApplyRecipe(preset);
            resume.Set(); Upload(21,9);
            Require(picture.Source==large,"Obsolete fast response replaced a valid proof during recipe switch");
            Finish();
            auto.IsChecked=false;
            shell.SelectCard(strip.Items.IndexOf(raw),ModifierKeys.None);

            // An in-flight proof owns the camera until its transfer and cleanup finish.
            var completed=picture.Source;
            var banks=CameraBankTests.MatrixCamera();
            banks.DeviceId="develop";
            shell.AcceptCamera(CameraBanks.ReadAll(banks),quick:true);
            Click("Proof"); Upload(22,9);
            bankCamera=banks;
            int reads=banks.Reads;
            cameraList.SelectedIndex=1;
            cameraList.SelectedIndex=6;
            // A RAF added while busy was not part of this bank command.
            shell.SelectCard(0,ModifierKeys.Control);
            Require(opens==22 && banks.Reads==reads && shell.ActiveLocalPreset==preset && picture.Source==completed,
                "Selecting a bank overlapped the preview or applied an incomplete matrix");
            resume.Set();
            TestSuite.Wait(()=>connect.IsEnabled && shell.ActiveCameraBank==7,"Queued bank was not applied after preview");
            Require(opens==23 && picture.Source==completed && shell.Active.SameAdjustments(CameraBanks.ReadMatrix(banks,7)) &&
                shell.ActiveLocalPreset==null && !workspace.CameraMatrices[1],"Expected just the last selected bank with every WB pair");
            shell.SelectCard(0,ModifierKeys.None);
            Require(shell.ActiveLocalPreset==preset && shell.Active.Red==9 && shell.ActiveCameraBank==0,
                "Changing selection during USB applied a late bank to an extra RAF or lost the group recipe");
            NoProof(23); // Same recipe as the second RAF's last proof, but a different source file.
            bankCamera=null;
            Click("Proof"); Upload(24,9); Finish();
            Thumbnail(0,true);
            Click("Next"); NoProof(24);
            Click("Prev"); Restored(24,true);
            Click("Next"); NoProof(24);
            shell.SelectCard(0,ModifierKeys.Control);
            var ev=editor.Children.OfType<Grid>()
                .Single(grid=>grid.Children.OfType<TextBlock>().Any(label=>label.Text=="Экспозиция, EV"))
                .Children.OfType<ComboBox>().Single();
            ev.SelectedIndex=9;
            Thumbnail(0,false);
            shell.SelectCard(0,ModifierKeys.None);
            Require(shell.Active.Exposure==2 && shell.ActiveLocalPreset==preset && !shell.LocalPresetModified,
                "Group EV did not reach the other RAF independently of its recipe");
            NoProof(24); // Exposure is excluded from recipe matching, but must invalidate a camera proof.

            auto.IsChecked=true;
            Upload(25,9); Finish();
            var file=shell.SelectedFrames().Single();
            string path=new ProofCache(Store.Root).PathFor(file,shell.DevelopmentSettings(),true);
            Require(File.Exists(path) && File.ReadAllBytes(path).SequenceEqual(reduced),
                "The saved preview must be the uncropped camera JPEG");
            disconnected=true;
            Reopen(roll,file.Name);
            Restored(25,true);
            Require(shell.Active.Exposure==2 && shell.State.AutoProof,"Incorrect saved EV or auto mode");
            shell.Q<CheckBox>("AutoProof").IsChecked=false;
            CropStore.Save(file.FilePath,new Crop { Left=.25,Width=.5 });
            Reopen(roll,"DSCF0002.RAF");
            Thumbnail(0,true,true); // Cold cache hit before selecting the edited photo, without USB.
            Click("Prev");
            TestSuite.Wait(()=>Width==1040,"Saved crop not applied to the cached preview after restart");
            Thumbnail(0,true,true);
            TestSuite.Pump(450);
            Require(opens==25 && shell.Q<TextBlock>("HistogramSource").Text=="Предпросмотр",
                "Restoring a cropped proof opened USB or lost the histogram");
            File.WriteAllText(path,"invalid cache");
            Reopen(roll,file.Name);
            TestSuite.Wait(()=>Width==48,"Corrupt cached preview did not fall back to the embedded image");
            Thumbnail(0,false,true);
            TestSuite.Pump(450);
            Require(opens==25 && shell.Active.Exposure==2 && !shell.Q<Button>("ResetProof").IsVisible,
                "Invalid cached JPEG disturbed manual mode or the saved correction");
            disconnected=false;
            shell.Q<CheckBox>("AutoProof").IsChecked=true;
            Upload(26,9); resume.Set();
            TestSuite.Wait(()=>connect.IsEnabled && Width==1040,"Could not rebuild a damaged preview");
            Thumbnail(0,true,true);
            Require(File.ReadAllBytes(path).SequenceEqual(reduced),"Corrupt JPEG still in cache");
            Click("ResetProof");
            Thumbnail(0,false,true);
            Require(!File.Exists(path) && File.Exists(file.FilePath) && File.Exists(CropStore.PathFor(file.FilePath)),
                "Reset removed the RAF or its crop, or retained its proof");
            shell.Q<CheckBox>("AutoProof").IsChecked=false;
            Click("Next"); NoProof(26);
            File.WriteAllBytes(path,reduced);
            Click("Prev");
            // Change the source while the cold read is queued on the UI dispatcher.
            File.SetLastWriteTimeUtc(file.FilePath,File.GetLastWriteTimeUtc(file.FilePath).AddMinutes(1));
            TestSuite.Wait(()=>!shell.Q<Button>("ResetProof").IsVisible && Width==48,
                "A late cache read replaced the embedded preview of a changed RAF");
            Require(opens==26,"Checking a stale cache unexpectedly started a camera request");
        }

        void Reopen(string roll,string name)
        {
            shell.Win.Close();
            shell=new Shell(Store.LoadWorkspace(),Open);
            var win=shell.Win;
            win.ShowInTaskbar=false; win.ShowActivated=false;
            win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
            win.WindowState=WindowState.Normal; win.Width=1344; win.Height=904;
            picture=shell.Q<Image>("Picture"); connect=shell.Q<Button>("Connect");
            win.Show();
            Click("Convert");
            shell.OpenFolder(roll,name);
            TestSuite.Wait(()=>picture.Source!=null,"Missing photo after restarting the editor");
        }

        internal static void Check()
        {
            var tests=new ProofTests();
            string prior=Store.Root;
            string root=Path.GetFullPath(Path.Combine("build","proof-"+Guid.NewGuid().ToString("N")));
            Store.Root=root;
            try
            {
                tests.Run(Directory.CreateDirectory(Path.Combine(root,"roll")).FullName);
                Console.WriteLine("Proof OK: full and fast previews, disk reuse, EV, restart offline, crop, corrupt cache, reset, auto, debounce, navigation, USB recovery, export.");
            }
            finally
            {
                tests.resume.Set();
                if(tests.shell!=null)
                {
                    tests.shell.Q<CheckBox>("AutoProof").IsChecked=false;
                    TestSuite.Wait(()=>tests.connect.IsEnabled,"Pending proof during cleanup");
                    tests.shell.Win.Close();
                }
                tests.resume.Dispose();
                Store.Root=prior;
                Directory.Delete(root,true);
            }
        }
    }
}
