using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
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
        int opens;
        volatile bool disconnected;
        string exportFolder;
        Shell shell;
        Image picture;
        Button connect;
        int Width { get { return picture.Source==null ? 0 : ((BitmapSource)picture.Source).PixelWidth; } }
        bool FullProof { get { return Width==4160 && ((BitmapSource)picture.Source).PixelHeight==6240; } }

        static void Require(bool ok,string reason)
        {
            if(!ok) throw new Exception("Proof: "+reason);
        }
        IPtp Open()
        {
            Interlocked.Increment(ref opens);
            if(disconnected) throw new IOException("USB disconnected");
            if(exportFolder!=null) return DevelopTests.ExportCamera(raf,exportFolder);
            return DevelopTests.ProofCamera(raf,output,Path.Combine(Store.Root,"proof"),data=>
            {
                profiles.Enqueue(BitConverter.ToInt32(data,561));
                Require(resume.WaitOne(30000),"Timed out waiting for the UI to resume the simulated transfer");
            });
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
            TestSuite.Wait(()=>connect.IsEnabled && FullProof && picture.Source!=before,"Missing full-resolution camera proof");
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
        static void BankColors(Button[] banks,int selected,string phase)
        {
            Require(banks.Length==7,"Expected C1–C7");
            for(int i=0;i<banks.Length;i++)
            {
                bool active=i+1==selected; // Zero means no button is highlighted.
                var fg=banks[i].Foreground as SolidColorBrush;
                var bg=banks[i].Background as SolidColorBrush;
                Require(fg!=null && fg.Color==(active?Color.FromRgb(255,180,72):Color.FromRgb(168,172,181)) &&
                    bg!=null && (active?bg.Color==Color.FromRgb(72,57,35):bg.Color.A==0),
                    "Wrong C"+(i+1)+" highlight "+phase);
            }
        }
        void NoProof(int expected)
        {
            TestSuite.Wait(()=>connect.IsEnabled && Width==96,"Original preview missing");
            TestSuite.Pump(450);
            Require(Width==96 && opens==expected && profiles.IsEmpty,"Unexpected proof after cancellation or navigation");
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
            workspace.Banks[0]=new Recipe{ WB=2, Red=1, Blue=-6 };
            workspace.Banks[1]=new Recipe{ WB=2, Red=-4, Blue=2 };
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
            Require(!workspace.AutoProof && auto.IsChecked==false && auto.IsEnabled,"Auto proof must be opt-in");
            var banks=shell.Q<StackPanel>("EditPane").Children.OfType<UniformGrid>().Single().Children.OfType<Button>().ToArray();

            BankColors(banks,0,"on first opening a RAF without MakerNote");
            Require(shell.Active.Red==Recipe.Shot,"Initial RAF inherited a working bank");
            Click(banks[0]); BankColors(banks,1,"before first proof");
            Click("Proof"); Upload(1,1); Finish();
            var first=picture.Source;
            shell.SetPair(2,-6);
            TestSuite.Pump(450);
            Require(picture.Source==first && opens==1,"Manual proof changed after editing");
            TestSuite.Capture(shell,"proof-edited");
            Click(banks[1]); BankColors(banks,2,"after choosing C2");
            Click(banks[0]); BankColors(banks,1,"after choosing C1");
            Click("Cull"); Click("Convert");
            Require(picture.Source==first,"Lost proof after bank or mode switch");
            Click("ResetProof");
            BankColors(banks,0,"after proof reset");
            Require(Width==96 && shell.Active.Red==2,"Reset changed the recipe or kept the proof");
            Click(banks[0]); BankColors(banks,1,"after reselecting C1");
            auto.IsChecked=true;
            Click("Next"); NoProof(1); BankColors(banks,0,"on an untouched RAF");
            auto.IsChecked=false;
            Require(workspace.Banks[0].Red==2 && shell.Active.Red==Recipe.Shot,"C1 lost or applied to another RAF");
            Click(banks[0]); BankColors(banks,1,"after choosing the same bank on another RAF");
            Require(shell.Active.Red==2,"Explicit C1 selection did not restore local settings");
            Click("Prev"); NoProof(1); BankColors(banks,0,"on returning to the first RAF");
            Require(shell.Active.Red==2 && shell.Active!=workspace.Banks[0],"Did not restore a private copy of C1 with auto off");
            Click(banks[0]);

            auto.IsChecked=true;
            TestSuite.Pump(120);
            Require(workspace.AutoProof && opens==1,"Auto proof bypassed debounce");
            Upload(2,2); FinishWhileComparing();
            InfoPanelTests.CheckProof(shell);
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
            BankColors(banks,0,"after navigation with auto proof");
            Require(workspace.Banks[0].Red==8 && shell.Active.Red==2,"Later C1 edits changed the second RAF's saved settings");
            Click(banks[1]); Upload(6,-4); Finish();
            BankColors(banks,2,"after automatic proof");
            shell.SetPair(-3,2); Upload(7,-3);
            shell.SetPair(-2,2);
            Click("ResetProof"); resume.Set(); NoProof(7);
            BankColors(banks,0,"after resetting during USB");
            Require(shell.Active.Red==-2,"Proof reset changed the current recipe during USB");

            Click(banks[1]); Click("Proof"); Upload(8,-2);
            BankColors(banks,2,"while USB is busy");
            Click("Prev"); BankColors(banks,0,"after leaving during USB");
            Require(workspace.Banks[1].Red==-2 && shell.Active.Red==8,"Wrong settings after leaving during USB");
            Click("Next"); BankColors(banks,0,"on returning before USB finishes");
            TestSuite.Pump(450);
            Require(opens==8 && Width==96 && shell.Active.Red==-2,"Missing restored settings or parallel proof during USB");
            resume.Set(); Upload(9,-2);
            BankColors(banks,0,"after obsolete USB completion");
            Require(Width==96,"Obsolete USB completion displayed the old proof");
            Finish();
            shell.SetPair(-1,2); // Leave immediately, before the next automatic proof.
            Click("Next"); NoProof(9);
            BankColors(banks,0,"on JPEG");
            Require(!shell.Q<Button>("Proof").IsEnabled,"Proof enabled on JPEG");
            Require(Store.Read<Workspace>(Store.Settings).AutoProof,"Auto proof setting not saved");
            Click("Cull"); Click("Prev"); NoProof(9);
            Click("Convert"); Upload(10,-1); Finish();
            Click("ResetProof");
            var camera=Enumerable.Range(1,7).Select(n=>new Recipe {Name="Film "+n,WB=2,Red=n,Blue=-n}).ToArray();
            shell.AcceptCamera(camera);
            NoProof(10); // A USB refresh is not a request to apply a recipe.
            BankColors(banks,0,"after reading camera banks");
            Require(workspace.Banks[1].Red==-2 && shell.Active.Red==-1,"Private RAF edit leaked into C2 or was lost on camera refresh");
            var panes=shell.Q<StackPanel>("EditPane").Children.OfType<DockPanel>().ToArray();
            var actions=panes.SelectMany(p=>p.Children.OfType<Button>()).ToArray();
            panes.SelectMany(p=>p.Children.OfType<ComboBox>()).Single(b=>b.Name=="CameraList").SelectedIndex=2;
            Click(actions.Single(b=>b.Name=="ApplyCamera")); Upload(11,3); Finish();
            BankColors(banks,3,"after explicitly applying camera C3");
            Click(actions.Single(b=>b.Content as string=="Загрузить")); Upload(12,9); Finish();
            Require(shell.Active.Red==9 && shell.State.Camera[2].Red==3,"Local preset modified the camera snapshot");
            var last=picture.Source;
            disconnected=true;
            shell.SetPair(1,1);
            TestSuite.Wait(()=>opens==13 && connect.IsEnabled && shell.Q<TextBlock>("Status").Text.Contains("USB disconnected"),
                "Missing non-modal auto preview error");
            Require(picture.Source==last,"Failure discarded the prior proof");
            disconnected=false;
            shell.SetPair(2,1); Upload(14,2); Finish();
            shell.SetPair(3,1); Upload(15,3);
            var retained=picture.Source;
            auto.IsChecked=false;
            resume.Set();
            TestSuite.Wait(()=>connect.IsEnabled,"Disabling auto during a transfer blocked USB");
            Require(picture.Source==retained,"Late automatic proof displayed after disabling auto");
            Require(!Directory.EnumerateFiles(Path.Combine(Store.Root,"proof")).Any(),"Temporary proof left behind");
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
            Require(!shell.Q<Button>("ResetProof").IsVisible && !shell.Q<Button>("Proof").IsEnabled,
                "Exported JPEG retained proof controls");
            Click("ReturnRaw"); NoProof(16);
            BankColors(banks,0,"after returning from an exported JPEG");
            Require(shell.Active.Name=="Test preset" && shell.Active.Red==3,"Returning from export lost the RAF's edited preset");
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
                Console.WriteLine("Proof OK: manual, reset, auto, debounce, per-RAF settings, bank and preset, navigation, USB recovery, export.");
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
