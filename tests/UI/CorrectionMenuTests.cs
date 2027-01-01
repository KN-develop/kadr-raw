using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace RawDesk
{
    internal static class CorrectionMenuTests
    {
        static void Require(bool ok,string detail)
        {
            if(!ok) throw new Exception("Correction menu: "+detail);
        }

        static Shell Open(Workspace state,string folder,string file)
        {
            var shell=new Shell(state,delegate { throw new Exception("Unexpected USB request"); });
            var win=shell.Win;
            win.ShowInTaskbar=false; win.ShowActivated=false;
            win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
            win.WindowState=WindowState.Normal; win.Width=1344; win.Height=904;
            win.Show(); shell.OpenFolder(folder,file);
            TestSuite.Wait(()=>state.LastFile==file && shell.Q<Image>("Picture").Source!=null,"Missing "+file);
            return shell;
        }

        static ContextMenu RightClick(Shell shell,Frame target,string part="thumbnail",bool deleteOnly=false)
        {
            var strip=shell.Q<ListBox>("Strip");
            var selection=shell.SelectedFrames();
            var current=selection.Single(f=>f.IsCurrent);
            strip.ScrollIntoView(target); strip.UpdateLayout();
            var card=(ListBoxItem)strip.ItemContainerGenerator.ContainerFromItem(target);
            var hit=(UIElement)card.Template.FindName(part,card);
            foreach(var route in new[]{Mouse.PreviewMouseDownEvent,Mouse.PreviewMouseUpEvent})
            {
                var click=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Right)
                    {RoutedEvent=route};
                hit.RaiseEvent(click);
                if(route==Mouse.PreviewMouseDownEvent) Require(click.Handled,"ListBox may change selection on right click");
            }
            Require(selection.SequenceEqual(shell.SelectedFrames()) && current.IsCurrent,
                "Right click changed the selection or current frame");
            var menu=shell.correctionMenu;
            Require(menu!=null && menu.IsOpen && menu.PlacementTarget==card && (string)menu.Tag==target.Name,
                "Missing menu or wrong target on "+target.Name);
            var commands=deleteOnly?new[]{"CopyFiles","PasteFiles","DeletePhoto"}:
                new[]{"CopyFiles","PasteFiles","CopyAdjustments","PasteAdjustments"};
            Require(menu.Items.Cast<MenuItem>().Select(item=>item.Name).SequenceEqual(commands),
                "Unexpected commands on "+target.Name);
            Require(menu.Style==shell.Win.FindResource("adjustmentsMenu") &&
                menu.Items.Cast<MenuItem>().All(item=>item.Style==shell.Win.FindResource("adjustmentsAction")),
                "Inconsistent filmstrip menu style on "+target.Name);
            if(deleteOnly)
            {
                var remove=Item(menu,"DeletePhoto");
                Require(remove.IsEnabled && (string)remove.Header=="Удалить","Wrong delete action on "+target.Name);
                menu.IsOpen=false;
            }
            return menu;
        }

        static MenuItem Item(ContextMenu menu,string name)
        {
            return menu.Items.OfType<MenuItem>().Single(i=>i.Name==name);
        }

        static T Find<T>(Window dialog,string name) where T:FrameworkElement
        {
            var control=LogicalTreeHelper.FindLogicalNode(dialog,name) as T;
            Require(control!=null,"Missing "+name);
            return control;
        }

        static void Click(Window dialog,string name)
        {
            var button=Find<Button>(dialog,name);
            Require(button.IsEnabled && button.IsVisible,"Unavailable "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(dialog.IsVisible) dialog.UpdateLayout();
        }

        static void Toggle(CheckBox box)
        {
            Require(box.IsEnabled && box.IsVisible,"Unavailable "+box.Name);
            box.IsChecked=box.IsChecked!=true;
            box.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        }

        static void Run(Shell shell,ContextMenu menu,string name,Action<Window> choose=null,bool cancel=false)
        {
            var item=Item(menu,name);
            Require(item.IsEnabled,"Disabled command "+name);
            bool paste=name=="PasteAdjustments",shown=false;
            Exception failure=null;
            if(paste) shell.Win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate
            {
                var dialog=shell.Win.OwnedWindows.Cast<Window>().Single();
                shown=true;
                try
                {
                    Require(!Find<CheckBox>(dialog,"PasteExposure").IsVisible,"Corrections initially expanded");
                    if(choose!=null) choose(dialog);
                    Click(dialog,cancel?"PasteCancel":"PasteApply");
                }
                catch(Exception e) { failure=e; if(dialog.IsVisible) dialog.Close(); }
            }));
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.IsOpen=false;
            TestSuite.Wait(()=>!shell.PastingAdjustments,"Pasting adjustments did not finish");
            if(failure!=null) throw failure;
            Require(shown==paste,"Unexpected or missing paste dialog");
        }

        static void CheckCrop(Shell shell,int width,int height)
        {
            var group=shell.SelectedFrames();
            TestSuite.Wait(delegate
            {
                var image=shell.Q<Image>("Picture").Source as BitmapSource;
                return image!=null && image.PixelWidth==width && image.PixelHeight==height &&
                    group.All(f=>f.Small!=null && f.Small.PixelWidth==width && f.Small.PixelHeight==height);
            },"Pasted crop missing in viewer or filmstrip");
        }

        static void PerspectivePaste(Shell shell,Frame source,Frame target)
        {
            var original=new Crop { Left=.125,Top=.25,Width=.5,Height=.5,Turns=1,FlipY=true,Angle=3,Aspect="" };
            original.Edits["Exposure"]=-.75;
            CropStore.Save(target.FilePath,original);
            var guides=new Perspective { Mode=PerspectiveMode.Guided, Vertical=22,Horizontal=-7,Rotate=1.5,
                Lines=new[]{new GuideLine(.125,.25,.25,.75,true)} };
            CropStore.Save(source.FilePath,new Crop { Perspective=guides });
            Run(shell,RightClick(shell,source),"CopyAdjustments");
            var combined=new Crop { Left=.25,Top=.125,Width=.5,Height=.5,Turns=2,FlipX=true,FlipY=true,Aspect="",
                Perspective=new Perspective { Mode=PerspectiveMode.Full,A=.125,Projection=15 } };
            combined.Edits["Temperature"]=30;
            CropStore.Save(source.FilePath,combined); // Must not change the copied snapshot.
            Run(shell,RightClick(shell,target),"PasteAdjustments",dialog=>
            {
                var perspective=Find<CheckBox>(dialog,"PastePerspective");
                Require(!Find<CheckBox>(dialog,"PasteCorrection").IsEnabled && !Find<CheckBox>(dialog,"PasteCrop").IsEnabled &&
                    perspective.IsEnabled && perspective.IsChecked==true,"Perspective-only source offered other settings");
                Toggle(perspective);
                Require(!Find<Button>(dialog,"PasteApply").IsEnabled,"Empty perspective paste enabled");
                Toggle(perspective);
            });
            CheckCrop(shell,32,48);
            var result=CropStore.Read(target.FilePath);
            Require(result.Edits.Same(original.Edits),"Perspective paste cleared destination photo edits");
            Require(result.Turns==1 && result.FlipY && !result.FlipX && result.Angle==3 && result.Left==.125 &&
                result.Top==.25 && result.Aspect=="" && result.Perspective.Lines.SequenceEqual(guides.Lines) &&
                result.Perspective.Vertical==22,"Perspective-only paste changed framing or displayed axes");

            Run(shell,RightClick(shell,source),"CopyAdjustments");
            Run(shell,RightClick(shell,target),"PasteAdjustments",dialog=>
            {
                Require(Find<CheckBox>(dialog,"PasteCrop").IsChecked==true &&
                    Find<CheckBox>(dialog,"PastePerspective").IsChecked==true,"Lost independent paste choices");
                Toggle(Find<CheckBox>(dialog,"PastePerspective"));
            });
            CheckCrop(shell,48,32);
            result=CropStore.Read(target.FilePath);
            Require(result.Edits.Same(original.Edits),"Crop paste replaced destination photo edits");
            var p=result.Perspective;
            // From one turn + flip Y to two turns + both flips, (x,y) becomes (1-y,1-x).
            Require(result.Turns==2 && result.FlipX && result.FlipY && result.Top==.125 && result.Angle==0 &&
                p.Mode==PerspectiveMode.Guided && p.Lines.Single().Equals(new GuideLine(.75,.875,.25,.75,false)) &&
                p.Horizontal==-22 && p.Vertical==7 && p.Rotate==-1.5,"Crop-only paste lost or misplaced destination guides");

            CropStore.Save(target.FilePath,new Crop());
            Run(shell,RightClick(shell,target),"PasteAdjustments",dialog=>
            {
                var perspective=Find<CheckBox>(dialog,"PastePerspective");
                Require(perspective.IsChecked==false && Find<CheckBox>(dialog,"PasteCrop").IsChecked==true,
                    "Crop and perspective checkboxes linked");
                Toggle(perspective);
            });
            result=CropStore.Read(target.FilePath);
            Require(result.Edits.IsEmpty,"Combined geometry paste also applied source photo edits");
            Require(result.Turns==2 && result.FlipX && result.FlipY && result.Width==.5 && result.Left==.25 &&
                result.Perspective.Mode==PerspectiveMode.Full && result.Perspective.A==.125 &&
                result.Perspective.Projection==15 && result.Perspective.Lines.Length==0 &&
                (Store.LoadWorkspace().PasteSelection & PasteFields.Perspective)!=0,"Combined paste or saved choice lost");
        }

        internal static void Check()
        {
            var previous=Store.Root;
            var root=Directory.CreateDirectory(Path.Combine("build","corrections-"+Guid.NewGuid().ToString("N")));
            var roll=root.CreateSubdirectory("roll").FullName;
            Store.Root=root.FullName;
            Shell shell=null;
            try
            {
                var jpeg=PreviewTests.Jpeg(0);
                var tagged=PreviewTests.Raf(FujiMetadataTests.Sample(false).Concat(jpeg.Skip(2)).ToArray());
                var plain=PreviewTests.Raf(jpeg);
                foreach(string name in new[]{"A","B","C","D","E","F","G"})
                    File.WriteAllBytes(Path.Combine(roll,name+".RAF"),name=="B"?plain:tagged);
                CropStore.Save(Path.Combine(roll,"E.RAF"),new Crop { Left=.125,Top=.125,Width=.5,Height=.75,Aspect="1:1" });
                CropStore.Save(Path.Combine(roll,"G.RAF"),new Crop { Turns=1 });
                File.WriteAllBytes(Path.Combine(roll,"A.JPG"),jpeg);
                File.WriteAllBytes(Path.Combine(roll,"Z.NEF"),RawPreviewTests.Sample(".NEF"));
                shell=Open(new Workspace(),roll,"A.RAF");
                var strip=shell.Q<ListBox>("Strip");
                var files=strip.Items.Cast<Frame>().ToDictionary(f=>f.Name);
                RightClick(shell,files["A.JPG"],deleteOnly:true);
                RightClick(shell,files["Z.NEF"],deleteOnly:true);
                RightClick(shell,files["A.RAF"],deleteOnly:true);
                shell.Q<Button>("Convert").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(!strip.Items.Contains(files["Z.NEF"]),"Cull-only RAW remained in Develop");
                RightClick(shell,files["A.JPG"],deleteOnly:true);
                var empty=RightClick(shell,files["A.RAF"]);
                Require(!Item(empty,"CopyAdjustments").IsEnabled && !Item(empty,"PasteAdjustments").IsEnabled,
                    "Clean RAF or empty clipboard enabled a command");
                empty.IsOpen=false;

                shell.SetPair(-5,7);
                var source=Store.Encode(shell.Active);
                // Start on the paste target. Extending the selection must keep it active.
                shell.SelectCard(strip.Items.IndexOf(files["C.RAF"]),ModifierKeys.None);
                shell.SelectCard(strip.Items.IndexOf(files["A.RAF"]),ModifierKeys.Shift);
                TestSuite.Wait(()=>shell.Q<Image>("Picture").Source!=null,"Missing current target");
                shell.Mark(3);
                var group=shell.SelectedFrames();
                Require(group.Length==4 && files["C.RAF"].IsCurrent,"Missing mixed selection");
                RightClick(shell,files["A.JPG"],"picked",deleteOnly:true);
                Run(shell,RightClick(shell,files["A.RAF"],"picked"),"CopyAdjustments");
                Run(shell,RightClick(shell,files["B.RAF"]),"PasteAdjustments",dialog=>
                {
                    Require(Find<CheckBox>(dialog,"PasteCorrection").IsChecked==true &&
                        !Find<CheckBox>(dialog,"PasteCrop").IsEnabled,"Wrong choices for an uncropped source");
                });
                var edits=new FrameEdits();
                var b=edits.Read(files["B.RAF"]);
                Require(b!=null && b.Original!=null && b.Original.Highlights==Recipe.Shot &&
                    b.Settings.Highlights==Recipe.Shot && b.Settings.Red==-5,"Manual paste replaced target metadata");
                Require(shell.Active.Red==-5 && shell.Active.Blue==7 && shell.Active.Highlights==-2 &&
                    shell.DevelopmentSettings().Highlights==Recipe.Shot,"Current RAF did not update");
                var a=edits.Read(files["A.RAF"]);
                Require(a!=null && Store.Encode(a.Settings)==source && edits.Read(files["A.JPG"])==null &&
                    group.SequenceEqual(shell.SelectedFrames()) && files["C.RAF"].IsCurrent &&
                    group.All(f=>f.Label==3),"Group paste changed the source, JPEG, selection or labels");

                // In Cull even an edited RAF has only Delete. Switching back to Develop
                // must retain the mixed selection and restore its RAF as the active photo.
                shell.SelectCard(strip.Items.IndexOf(files["D.RAF"]),ModifierKeys.None);
                TestSuite.Wait(()=>shell.Q<Image>("Picture").Source!=null,"Missing camera recipe source");
                shell.AcceptCamera(Enumerable.Range(1,7).Select(n=>new Recipe {Name="Film "+n,WB=2,Red=n,Highlights=-2}).ToArray());
                shell.ApplyCameraBank(2);
                var bank=Store.Encode(shell.Active);
                shell.Q<Button>("Cull").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                shell.SelectCard(strip.Items.IndexOf(files["F.RAF"]),ModifierKeys.None);
                shell.SelectCard(strip.Items.IndexOf(files["A.JPG"]),ModifierKeys.Control);
                Require(files["A.JPG"].IsCurrent,"Cull did not focus the JPEG");
                RightClick(shell,files["D.RAF"],deleteOnly:true);
                shell.Q<Button>("Convert").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(files["F.RAF"].IsCurrent && shell.SelectedFrames().Length==2,"Lost mixed selection on mode switch");
                Run(shell,RightClick(shell,files["D.RAF"]),"CopyAdjustments");
                Run(shell,RightClick(shell,files["E.RAF"]),"PasteAdjustments");
                var saved=edits.Read(files["E.RAF"]);
                Require(saved!=null && saved.CameraBank==3 && saved.Original==null &&
                    Store.Encode(saved.Settings)==bank,"Full bank was not copied");
                Require(files["F.RAF"].IsCurrent && shell.SelectedFrames().Length==2 &&
                    edits.Read(files["F.RAF"])==null,"Paste outside the selection affected the selection");
                shell.Win.Close();
                shell=Open(Store.LoadWorkspace(),roll,"E.RAF");
                shell.Q<Button>("Convert").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(Store.Encode(shell.Active)==bank && shell.DevelopmentSettings().Highlights==-2,
                    "Restart lost the bank or turned it into relative corrections");
                Require(shell.Q<ListBox>("Strip").Items.Cast<Frame>().Count(f=>f.Label==3)==4,"Lost saved labels");
                var local=new Recipe {Name="Amber",Folder="Travel",WB=2,Red=1,Blue=-1};
                shell.State.Presets.Add(local);
                shell.ApplyRecipe(local);
                shell.SetPair(-6,4);
                var exposure=shell.Q<StackPanel>("EditPane").Children.OfType<Grid>()
                    .Single(g=>g.Children.OfType<TextBlock>().Any(t=>t.Text=="Экспозиция, EV"));
                exposure.Children.OfType<ComboBox>().Single().SelectedIndex=10;
                files=shell.Q<ListBox>("Strip").Items.Cast<Frame>().ToDictionary(f=>f.Name);
                Run(shell,RightClick(shell,files["E.RAF"]),"CopyAdjustments");
                shell.SetPair(1,-1);
                Run(shell,RightClick(shell,files["F.RAF"]),"PasteAdjustments");
                saved=edits.Read(files["F.RAF"]);
                Require(saved.CameraBank==0 && saved.PresetId==local.LocalId && local.LocalId!=null &&
                    saved.Settings.Red==-6 && saved.Settings.Exposure==3,"Clipboard lost frozen EV, edits or source");
                shell.SelectCard(shell.Q<ListBox>("Strip").Items.IndexOf(files["F.RAF"]),ModifierKeys.None);
                Require(shell.ActiveLocalPreset==local && shell.LocalPresetModified && shell.Active.Exposure==3,
                    "Pasted recipe was not restored as a modified local recipe");
                Require(CropStore.Read(files["F.RAF"].FilePath).IsEmpty,"Default paste included a crop");

                // F and C already have different exposures. Keep both when pasting the saved snapshot.
                var active=files["F.RAF"];
                var other=files["C.RAF"];
                int previousEv=edits.Read(other).Settings.Exposure;
                exposure.Children.OfType<ComboBox>().Single().SelectedIndex=5;
                shell.SetPair(-3,4);
                shell.SelectCard(shell.Q<ListBox>("Strip").Items.IndexOf(other),ModifierKeys.Control);
                Run(shell,RightClick(shell,active),"PasteAdjustments",dialog=>
                {
                    TestSuite.CaptureDialog(dialog,"paste");
                    Toggle(Find<CheckBox>(dialog,"PasteCorrection"));
                    Require(!Find<Button>(dialog,"PasteApply").IsEnabled,"Empty paste allowed");
                    Toggle(Find<CheckBox>(dialog,"PasteCrop"));
                },cancel:true);
                Require(shell.Active.Red==-3 && CropStore.Read(active.FilePath).IsEmpty,"Cancel applied changes");
                Run(shell,RightClick(shell,active),"PasteAdjustments",dialog=>
                {
                    var all=Find<CheckBox>(dialog,"PasteCorrection");
                    var crop=Find<CheckBox>(dialog,"PasteCrop");
                    Require(all.IsChecked==true && crop.IsChecked==false,"Cancelled choices persisted");
                    Click(dialog,"PasteExpand");
                    Toggle(Find<CheckBox>(dialog,"PasteExposure"));
                    Toggle(crop);
                    Require(all.IsChecked==null,"Missing partial selection indicator");
                    TestSuite.CaptureDialog(dialog,"paste-partial");
                });
                CheckCrop(shell,48,48);
                var changed=edits.Read(other);
                Require(shell.Active.Red==-6 && shell.Active.Exposure==-2 && changed.Settings.Red==-6 &&
                    changed.Settings.Exposure==previousEv && CropStore.Read(other.FilePath).Left==.125,
                    "Partial paste lost per-photo EV, corrections or crop");

                shell.Win.Close();
                shell=Open(Store.LoadWorkspace(),roll,"F.RAF");
                shell.Q<Button>("Convert").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                files=shell.Q<ListBox>("Strip").Items.Cast<Frame>().ToDictionary(frame=>frame.Name);
                active=files["F.RAF"];
                Run(shell,RightClick(shell,files["E.RAF"]),"CopyAdjustments");
                Run(shell,RightClick(shell,active),"PasteAdjustments",dialog=>
                {
                    Click(dialog,"PasteExpand");
                    Require(Find<CheckBox>(dialog,"PasteCorrection").IsChecked==null &&
                        Find<CheckBox>(dialog,"PasteExposure").IsChecked==false &&
                        Find<CheckBox>(dialog,"PasteFilm").IsChecked==true &&
                        Find<CheckBox>(dialog,"PasteCrop").IsChecked==true,"Restart lost paste choices");
                },cancel:true);

                var before=Store.Encode(edits.Read(active));
                Run(shell,RightClick(shell,files["G.RAF"]),"CopyAdjustments");
                CropStore.Save(files["G.RAF"].FilePath,new Crop());
                Run(shell,RightClick(shell,active),"PasteAdjustments",dialog=>
                {
                    Require(!Find<CheckBox>(dialog,"PasteCorrection").IsEnabled &&
                        !Find<CheckBox>(dialog,"PastePerspective").IsEnabled &&
                        Find<CheckBox>(dialog,"PasteCrop").IsChecked==true,"Crop-only source unavailable");
                });
                CheckCrop(shell,64,96);
                Require(CropStore.Read(active.FilePath).Turns==1 && Store.Encode(edits.Read(active))==before,
                    "Crop-only paste lost the snapshot or changed corrections");
                PerspectivePaste(shell,files["G.RAF"],active);
                Require(Store.Encode(edits.Read(active))==before,"Perspective paste changed corrections");
                Console.WriteLine("Correction menu OK: selection, presets, partial paste, crop, perspective, cancel and restart.");
            }
            finally
            {
                if(shell!=null && shell.Win.IsVisible) shell.Win.Close();
                TestSuite.Pump(100); Store.Root=previous;
                TestSuite.DeleteTestDirectory(root.FullName);
            }
        }
    }
}
