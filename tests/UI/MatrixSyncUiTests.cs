using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace RawDesk
{
    internal sealed class MatrixSyncUiTests
    {
        readonly CameraBankTests.Mock camera=new CameraBankTests.Mock {
            DeviceId=@"\\?\usb#vid_04cb&pid_02ed#test-body#{6ac27878-a6fa-4155-ba85-f98f491d4f33}"
        };
        Workspace state=new Workspace();
        Shell shell;
        StackPanel editor;
        Button connect;

        static void Check(bool ok,string detail)
        {
            if(!ok) throw new Exception("WB sync UI: "+detail);
        }

        static T Find<T>(FrameworkElement root,string name) where T:FrameworkElement
        {
            var control=LogicalTreeHelper.FindLogicalNode(root,name) as T;
            Check(control!=null,"missing "+name);
            return control;
        }

        static void Click(Button button)
        {
            Check(button.IsVisible && button.IsEnabled,"unavailable "+button.Name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        // The first dialog opens synchronously. The comparison opens later,
        // after the background read, in another nested dispatcher loop.
        void Drive(Button start,params Action<Window>[] steps)
        {
            int step=0;
            Exception failure=null;
            var owner=new WindowInteropHelper(shell.Win).Handle;
            var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(20)};
            timer.Tick+=delegate
            {
                var dialog=shell.Win.OwnedWindows.Cast<Window>().FirstOrDefault(w=>w.IsVisible);
                if(dialog==null)
                {
                    if(CameraConsentTests.CloseError(owner)) failure=new Exception("Unexpected camera error during "+start.Name);
                    return;
                }
                try
                {
                    Check(step<steps.Length,"unexpected dialog "+dialog.Name);
                    steps[step++](dialog);
                }
                catch(Exception e) { failure=e; if(dialog.IsVisible) dialog.Close(); }
            };
            timer.Start();
            try
            {
                Click(start);
                TestSuite.Wait(()=>connect.IsEnabled,"USB busy after "+start.Name);
            }
            finally { timer.Stop(); }
            if(failure!=null) throw failure;
            Check(step==steps.Length && camera.Selected==4,"incomplete dialog flow or changed selector after "+start.Name);
        }

        void Refresh()
        {
            var previous=state.Camera;
            camera.Writes.Clear();
            Drive(connect);
            Check(state.Camera!=previous && camera.Writes.Count==0,"quick refresh switched WB modes or failed");
        }

        void Sync(string direction,bool all=false,bool cancel=false)
        {
            Drive(Find<Button>(editor,"SyncBalance"),scope=>
            {
                Check(scope.Name=="MatrixScope","missing bank selection");
                var slots=Find<ComboBox>(scope,"MatrixSlots");
                Check(slots.Items.Count==8 && slots.SelectedIndex==state.Active,"default bank or all-banks option");
                if(all) slots.SelectedIndex=7;
                Click(Find<Button>(scope,"ReadMatrices"));
            },preview=>
            {
                Check(preview.Name=="MatrixPreview","missing WB comparison");
                if(all) TestSuite.CaptureDialog(preview,"matrix-sync");
                Click(Find<Button>(preview,direction));
                var confirm=Find<Button>(preview,"ConfirmTransfer");
                Check(preview.IsVisible && confirm.IsVisible && confirm.IsEnabled,"direction skipped confirmation");
                if(cancel)
                {
                    Check(Find<TextBlock>(preview,"ResetWarning").IsVisible,"missing warning about clearing unknown pairs");
                    preview.Close();
                }
                else Click(confirm);
            });
        }

        void CheckBalance(int number,Recipe recipe)
        {
            var fields=camera.Values[number];
            Check(recipe.WB==fields[0xD199] && recipe.Kelvin==fields[0xD19C],"mode or temperature C"+number);
            foreach(int mode in Recipe.Modes)
            {
                var shift=recipe.Pair(mode);
                var expected=camera.Pairs[number][mode];
                Check(shift.R==expected[0] && shift.B==expected[1],"C"+number+" WB "+mode);
            }
        }

        void SelectBank(int number)
        {
            var list=Find<ComboBox>(editor,"CameraList");
            Check(list.IsEnabled && list.SelectedIndex!=number-1,"cannot select C"+number);
            list.SelectedIndex=number-1;
            TestSuite.Wait(()=>connect.IsEnabled,"USB busy after selecting C"+number);
            Check(shell.ActiveCameraBank==number && list.SelectedIndex==number-1 && camera.Selected==4,
                "wrong bank link or USB address after selecting C"+number);
            CheckBalance(number,shell.Active);
            CheckBalance(number,state.Camera[number-1]);
        }

        void SelectHighlightedBank(int number)
        {
            var list=Find<ComboBox>(editor,"CameraList");
            Check(list.SelectedIndex==number-1,"quick refresh lost the bank highlight");
            list.IsDropDownOpen=true;
            list.UpdateLayout();
            TestSuite.Pump(50);
            var item=(ComboBoxItem)list.ItemContainerGenerator.ContainerFromIndex(number-1);
            Check(item!=null && item.IsSelected,"missing highlighted bank");
            item.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left)
                {RoutedEvent=Mouse.PreviewMouseDownEvent});
            TestSuite.Wait(()=>connect.IsEnabled,"busy after re-selecting C"+number);
            Check(!list.IsDropDownOpen && shell.ActiveCameraBank==number && camera.Selected==4,
                "re-selecting the same bank lost its link");
            CheckBalance(number,shell.Active);
        }

        void OpenEditor()
        {
            shell=new Shell(state,()=>camera);
            var win=shell.Win;
            win.ShowInTaskbar=false; win.ShowActivated=false;
            win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
            win.WindowState=WindowState.Normal; win.Width=1344; win.Height=904;
            win.Show();
            editor=shell.Q<StackPanel>("EditPane");
            connect=shell.Q<Button>("Connect");
            Click(shell.Q<Button>("Convert"));
        }

        void DirectLibrary()
        {
            var preset=new Recipe {Name="Вечер",Folder="Плёнка",Film=11,WB=4,Red=7,Blue=-5,Kelvin=4900};
            preset.Pair(2).R=-8;
            state.Presets.Add(new Recipe {Name="Вечер",Film=1});
            state.Presets.Add(preset);
            OpenEditor();
            var frame=Store.Encode(shell.Active);
            var banks=Store.Encode(state.Banks);
            var library=Store.Encode(state.Presets);
            var writePreset=Find<Button>(editor,"WritePreset");
            Check(!Find<ComboBox>(editor,"CameraList").IsEnabled && state.Camera==null,"unexpected bank without a RAF");
            // The picker must use the highlighted leaf, including on the first USB read.
            Drive(Find<Button>(editor,"BrowsePresets"),picker=>
            {
                var search=Find<TextBox>(picker,"PresetSearch");
                var send=Find<Button>(picker,"WriteSelectedPreset");
                search.Text="unmatched";
                Check(!send.IsEnabled,"empty search kept a stale recipe");
                search.Text=preset.Folder;
                TestSuite.CaptureDialog(picker,"recipe-picker");
                Click(send);
            },write=>
            {
                Check(Find<TextBlock>(write,"WriteSource").Text.Contains(preset.DisplayPath),"wrong recipe source");
                var slots=Find<ComboBox>(write,"WriteDestination");
                Check(slots.Items.Count==7,"missing destination banks");
                slots.SelectedIndex=2;
                var name=Find<TextBox>(write,"WriteName");
                Check(name.Text=="Third","unsupported name should preserve the target bank name");
                TestSuite.CaptureDialog(write,"recipe-to-camera");
                name.Text="Тест";
                Check(!Find<Button>(write,"CommitBank").IsEnabled,"invalid name allowed");
                write.Close();
            });
            Check(camera.Reads>0 && camera.Writes.Count==0 && Store.Encode(state.Banks)==banks,
                "first read or cancellation changed banks");
            Drive(Find<Button>(editor,"SyncBalance"),scope=>Click(Find<Button>(scope,"ReadMatrices")),preview=>
            {
                Check(!Find<Button>(preview,"ToCamera").IsEnabled && Find<Button>(preview,"ToPC").IsEnabled,
                    "empty PC copy must not overwrite WB in the camera");
                preview.Close();
            });
            Drive(writePreset,write=>
            {
                Find<ComboBox>(write,"WriteDestination").SelectedIndex=2;
                Find<TextBox>(write,"WriteName").Text="Sunset";
                Click(Find<Button>(write,"CommitBank"));
            });
            Check(camera.Names[3]=="Sunset" && camera.Values[3][0xD192]==preset.Film &&
                camera.Pairs[3][4][0]==7 && camera.Pairs[3][2][0]==-3 && state.Camera[2].Name=="Sunset",
                "wrong bank, recipe or inactive pair on direct write");
            Check(state.Active==0 && Store.Encode(shell.Active)==frame && Store.Encode(state.Banks)==banks &&
                Store.Encode(state.Presets)==library && !state.BankEdited.Any(x=>x),"direct write changed PC state");
            var backup=Store.Import(Directory.GetFiles(Path.Combine(Store.Root,"backups"),"*-C3.kadr").Single());
            Check(backup.Name=="Third","wrong backup for direct write");
            // A direct library write must not become the frame's active recipe.
            Drive(writePreset,write=>
            {
                Find<ComboBox>(write,"WriteDestination").SelectedIndex=0;
                Find<TextBox>(write,"WriteName").Text="Evening";
                var full=Find<CheckBox>(write,"IncludeMatrix");
                full.IsChecked=true; full.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                Click(Find<Button>(write,"CommitBank"));
            },preview=>
            {
                Check(preview.Name=="MatrixPreview" && camera.Names[1]=="First","missing comparison");
                Click(Find<Button>(preview,"ConfirmTransfer"));
            });
            CheckBalance(1,preset);
            Check(camera.Names[1]=="Evening" && camera.Values[1][0xD192]==preset.Film &&
                Store.Encode(state.Banks)==banks && Store.Encode(state.Presets)==library && state.Active==0,
                "full library write used or replaced the working bank");
        }

        void DirectFrame()
        {
            var roll=Directory.CreateDirectory(Path.Combine(Store.Root,"roll")).FullName;
            var jpeg=FujiMetadataTests.Sample(false).Concat(PreviewTests.Jpeg(0).Skip(2)).ToArray();
            File.WriteAllBytes(Path.Combine(roll,"A.RAF"),PreviewTests.Raf(jpeg));
            File.WriteAllBytes(Path.Combine(roll,"A.JPG"),PreviewTests.Jpeg(1));
            camera.Values[5][0xD19D]=10;
            OpenEditor();
            var send=Find<Button>(editor,"WriteFrame");
            Check(!send.IsVisible && !send.IsEnabled,"frame write available without a RAF");
            var banks=Store.Encode(state.Banks);
            shell.OpenFolder(roll,"A.RAF");
            TestSuite.Wait(()=>send.IsVisible && send.IsEnabled && shell.Q<Image>("Picture").Source!=null,
                "frame write did not become available after reading the RAF");
            shell.SetPair(-5,7);
            Check(shell.Active.Highlights==-2 && shell.DevelopmentSettings().Highlights==Recipe.Shot,
                "expected unchanged highlights from RAF metadata");
            var edited=Store.Encode(shell.Active);
            TestSuite.Capture(shell,"frame-write-panel");
            Drive(send,write=>
            {
                Check(Find<TextBlock>(write,"WriteSource").Text.Contains("A.RAF"),"missing source filename");
                Check(Find<CheckBox>(write,"IncludeMatrix").IsChecked==false,"unexpected full WB write");
                Find<ComboBox>(write,"WriteDestination").SelectedIndex=4;
                Check(Find<TextBox>(write,"WriteName").Text=="Fifth","wrong destination name");
                TestSuite.CaptureDialog(write,"frame-to-camera");
                write.Close();
            });
            Check(camera.Reads>0 && camera.Writes.Count==0 && !Directory.Exists(Path.Combine(Store.Root,"backups")),
                "cancelling the first frame write changed camera settings");
            Drive(send,write=>
            {
                Find<ComboBox>(write,"WriteDestination").SelectedIndex=4;
                Find<TextBox>(write,"WriteName").Text="My frame";
                Click(Find<Button>(write,"CommitBank"));
            });
            Check(camera.Names[5]=="My frame" && state.Camera[4].Name=="My frame" &&
                state.Camera[4].Highlights==-2 && state.Camera[4].Shadows==2 &&
                state.Camera[4].Red==-5 && state.Camera[4].Blue==7 && camera.Pairs[5][2][0]==-3,
                "frame write lost original settings, edited shifts or an inactive pair");
            var backup=Store.Import(Directory.GetFiles(Path.Combine(Store.Root,"backups"),"*-C5.kadr").Single());
            Check(backup.Name=="Fifth" && backup.Highlights==2,"wrong backup for frame write");
            Check(state.Presets.Count==0 && !File.Exists(Store.Library) && Store.Encode(shell.Active)==edited &&
                Store.Encode(state.Banks)==banks,"frame write created a recipe or changed local settings");

            var other=Path.Combine(Store.Root,"other.kadr");
            Store.Save(other,new PresetFile {Format="KADR/1",Preset=new Recipe {Name="Other",WB=4,Red=1}});
            shell.ImportPresets(new[]{other});
            Drive(send,write=>
            {
                Find<ComboBox>(write,"WriteDestination").SelectedIndex=5;
                var full=Find<CheckBox>(write,"IncludeMatrix");
                full.IsChecked=true; full.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                Click(Find<Button>(write,"CommitBank"));
            },preview=>
            {
                Check(preview.Name=="MatrixPreview" && camera.Names[6]=="Sixth","missing frame comparison");
                Click(Find<Button>(preview,"ConfirmTransfer"));
            });
            CheckBalance(6,shell.Active);
            Check(camera.Names[6]=="Sixth" && Store.Encode(shell.Active)==edited && Store.Encode(state.Banks)==banks &&
                state.Presets.Count==1 && state.Presets[0].Name=="Other","frame write used or changed the library");
            shell.SelectCard(1,System.Windows.Input.ModifierKeys.None);
            Check(!send.IsVisible && !send.IsEnabled,"frame write available on JPEG");
            shell.SelectCard(0,System.Windows.Input.ModifierKeys.None);
            TestSuite.Wait(()=>send.IsVisible && send.IsEnabled,"frame write unavailable on returning to RAF");
            Click(Find<Button>(editor,"ResetFrame"));
            camera.Writes.Clear();
            SelectBank(3);
            Check(send.IsVisible && shell.Active.Name=="Third" && shell.Active!=state.Camera[2] &&
                Store.Encode(state.Banks)==banks && camera.Writes.All(code=>code==0xD199),
                "camera to RAF changed the PC copies or wrote bank values");
            TestSuite.Capture(shell,"camera-to-frame");
            Click(Find<Button>(editor,"ResetFrame"));
            Check(Find<TextBlock>(editor,"FrameRecipe").Text.Contains("Оригинал") &&
                shell.Active.Name==Recipe.DefaultName,"reset retained camera recipe");
            TestSuite.Capture(shell,"original-frame");
        }

        void BankMatrixToFrame()
        {
            var roll=Directory.CreateDirectory(Path.Combine(Store.Root,"matrix-roll")).FullName;
            var raf=PreviewTests.Raf(PreviewTests.Jpeg(1));
            File.WriteAllBytes(Path.Combine(roll,"A.RAF"),raf);
            File.WriteAllBytes(Path.Combine(roll,"B.RAF"),raf);
            shell.OpenFolder(roll,"A.RAF");
            var send=Find<Button>(editor,"WriteFrame");
            TestSuite.Wait(()=>state.Folder==roll && send.IsEnabled && shell.Q<Image>("Picture").Source!=null,
                "missing RAF for C7");
            camera.HideInactiveKelvin=true;
            camera.Values[7][0xD19C]=6230;
            for(int i=0;i<Recipe.Modes.Length;i++) camera.Pairs[7][Recipe.Modes[i]]=new[]{i-8,8-i};
            var banks=Store.Encode(state.Banks);
            Refresh();
            var wrongBank=false;
            camera.BeforeScalarWrite=(code,value)=> { if(camera.Selected!=7) wrongBank=true; };
            shell.Active.Exposure=-2;
            // Simulate an existing 0.9.5 frame linked to the active pair only.
            shell.ApplyRecipe(state.Camera[6],7);
            Check(shell.Active.Pair(2).R==0,"a quick read already populated an inactive pair");
            shell.SelectCard(1,System.Windows.Input.ModifierKeys.Control);
            SelectHighlightedBank(7);
            Check(shell.Active.Exposure==-2 && shell.Active.WB==4 && shell.Active.Kelvin==6230 &&
                shell.Active.Name=="Seventh" && !wrongBank && Store.Encode(state.Banks)==banks &&
                camera.Writes.Count>0 && camera.Writes.All(code=>code==0xD199),
                "C7 selection lost EV, changed WB mode, or touched other bank settings");
            camera.BeforeScalarWrite=null;
            int reads=camera.Reads;
            camera.Writes.Clear();
            var reset=Find<Button>(editor,"ResetFrame");
            shell.SelectCard(1,System.Windows.Input.ModifierKeys.None);
            Check(shell.ActiveCameraBank==7 && shell.Active.Exposure!=-2 && !wrongBank,
                "Selecting C7 did not apply to the other RAF independently");
            CheckBalance(7,shell.Active);
            Click(reset);
            shell.SelectCard(0,System.Windows.Input.ModifierKeys.None);
            Check(shell.ActiveCameraBank==7 && shell.Active.Exposure==-2,"Lost C7 or EV on the first frame");
            Click(reset);
            SelectBank(7);
            Check(camera.Reads==reads && camera.Writes.Count==0,"returning to the first RAF rescanned C7");

            // Each bank gets its own full scan. An unchanged quick refresh in
            // the same connection must not invalidate either one.
            shell.CameraDeviceChanged("unrelated-device",false);
            SelectBank(4);
            Check(camera.Reads>reads && camera.Writes.Count>0 && camera.Writes.All(code=>code==0xD199),
                "first C4 selection did not load its matrix");
            reads=camera.Reads;
            Refresh();
            Check(camera.Reads>reads,"manual refresh skipped the quick read");
            reads=camera.Reads;
            SelectHighlightedBank(4);
            SelectBank(7);
            SelectBank(4);
            Check(camera.Reads==reads && camera.Writes.Count==0,"unchanged refresh invalidated cached C4 or C7");

            camera.Pairs[4][2][0]=5;
            Refresh();
            reads=camera.Reads;
            SelectBank(7);
            Check(camera.Reads==reads && camera.Writes.Count==0,"changed C4 invalidated C7");
            SelectBank(4);
            Check(shell.Active.Red==5 && camera.Reads>reads && camera.Writes.Count>0 &&
                camera.Writes.All(code=>code==0xD199),"changed C4 reused its old matrix");
            SelectBank(7);

            // The very same body may return with a different inactive shift.
            // Verify that the next selection refreshes the list and scans C7.
            reads=camera.Reads;
            camera.Writes.Clear();
            shell.CameraDeviceChanged(camera.DeviceId.ToUpperInvariant(),false);
            camera.Pairs[7][2][0]=6;
            camera.Names[2]="Reconnected";
            shell.CameraDeviceChanged(camera.DeviceId,true);
            Check(shell.Active.Pair(2).R==-8 && camera.Reads==reads && camera.Writes.Count==0,
                "reconnecting edited the RAF or started a USB operation before selection");
            Click(reset);
            camera.BeforeScalarWrite=(code,value)=> { if(camera.Selected!=7) wrongBank=true; };
            SelectBank(7);
            Check(state.Camera[1].Name=="Reconnected" && shell.Active.Pair(2).R==6 && !wrongBank &&
                camera.Reads>reads && camera.Writes.Count>0 && camera.Writes.All(code=>code==0xD199),
                "reconnecting did not refresh the list and rescan C7");
            reads=camera.Reads;
            camera.Writes.Clear();
            SelectHighlightedBank(7);
            Check(camera.Reads==reads && camera.Writes.Count==0,"reconnected C7 was not cached");
            camera.BeforeScalarWrite=null;

            // The one-pair writer must compare against the quick view of the
            // fully cached bank, preserving the other thirteen pairs.
            shell.SetPair(-8,9);
            Drive(send,write=>
            {
                Find<ComboBox>(write,"WriteDestination").SelectedIndex=6;
                Click(Find<Button>(write,"CommitBank"));
            });
            Check(camera.Pairs[7][4][0]==-8 && camera.Pairs[7][4][1]==9 && camera.Pairs[7][2][0]==6,
                "quick write after full C7 selection lost the active or inactive pair");
            Check(camera.Reads>reads && camera.Writes.Contains(0xD19A) && camera.Writes.Contains(0xD19B) &&
                !camera.Writes.Contains(0xD199),"one-pair write skipped verification or scanned all modes");
            CheckBalance(7,state.Camera[6]);
            Check(state.CameraMatrices[6] && shell.ActiveCameraBank==7,"quick write dropped the cached C7 matrix or link");
            reads=camera.Reads;
            camera.Writes.Clear();
            Click(reset);
            SelectBank(7);
            Check(camera.Reads==reads && camera.Writes.Count==0,"verified single-pair write invalidated C7");

            // The USB reply belongs to A. Moving to B before it completes must
            // never assign A's selected bank to B.
            Refresh();
            Find<ComboBox>(editor,"CameraList").SelectedIndex=1;
            shell.SelectCard(1,System.Windows.Input.ModifierKeys.None);
            TestSuite.Wait(()=>connect.IsEnabled && send.IsEnabled && state.LastFile=="B.RAF",
                "changing RAF during a bank scan failed");
            Check(shell.ActiveCameraBank==0 && shell.Active.Name==Recipe.DefaultName &&
                camera.Selected==4 && Store.Encode(state.Banks)==banks,"late bank selection changed another RAF");

            // A successful reply queued just before unplugging cannot mark a bank
            // as scanned in the next connection or apply it to the current photo.
            camera.BeforeScalarWrite=(code,value)=>
            {
                camera.BeforeScalarWrite=null;
                shell.Win.Dispatcher.Invoke(delegate
                {
                    shell.CameraDeviceChanged(camera.DeviceId,false);
                    shell.CameraDeviceChanged(camera.DeviceId,true);
                });
            };
            Find<ComboBox>(editor,"CameraList").SelectedIndex=0;
            TestSuite.Wait(()=>connect.IsEnabled,"bank selection after unplugging");
            Check(camera.BeforeScalarWrite==null && shell.ActiveCameraBank==0 && !state.CameraMatrices[0] &&
                !Find<Button>(editor,"SyncBalance").IsEnabled,"stale reply crossed the USB connection boundary");

            shell.Win.Close();
            state=Store.LoadWorkspace();
            OpenEditor();
            shell.OpenFolder(roll,"B.RAF");
            TestSuite.Wait(()=>state.LastFile=="B.RAF" && shell.Q<Image>("Picture").Source!=null,"missing offline RAF");
            int beforeOffline=camera.Reads;
            SelectBank(7);
            Check(shell.Active.Kelvin==6230 && shell.Active.Pair(2).R==6,"offline matrix lost after restart");
            var offline=Store.Encode(shell.Active);
            Find<ComboBox>(editor,"CameraList").SelectedIndex=0;
            Check(camera.Reads==beforeOffline && Store.Encode(shell.Active)==offline && shell.ActiveCameraBank==7 &&
                Find<ComboBox>(editor,"CameraList").SelectedIndex==6,"incomplete offline bank replaced the frame");

            camera.DeviceId="another-body";
            Refresh();
            Check(!state.CameraMatrices.Any(x=>x) && Store.Encode(shell.Active)==offline,
                "carried another camera's inactive shifts across devices or changed the photo");
        }

        void Exercise()
        {
            for(int n=1;n<=7;n++)
            {
                camera.Values[n][0xD19C]=4000+n*100;
                for(int i=0;i<Recipe.Modes.Length;i++)
                    camera.Pairs[n][Recipe.Modes[i]]=new[]{(n+i)%19-9,(n+3*i)%19-9};
            }
            state.Banks[0]=new Recipe {Name="PC recipe",Film=11,WB=4,Red=4,Blue=-5};
            OpenEditor();
            Refresh();
            shell.Active.WB=2;
            shell.SetPair(4,-9);
            var frame=Store.Encode(shell.Active);
            var original=Store.Encode(state.Banks);
            var backups=Path.Combine(Store.Root,"backups");
            Sync("ToCamera",cancel:true);
            Check(state.CameraMatrices[0],"verified comparison did not update the camera snapshot");
            CheckBalance(1,state.Camera[0]);
            Check(Store.Encode(state.Banks)==original && camera.Values[1][0xD199]==0x8021 &&
                camera.Writes.Count>0 && camera.Writes.All(code=>code==0xD199),"cancel changed a bank");
            Check(!Directory.Exists(backups) || !Directory.EnumerateFiles(backups).Any(),"backup before confirmation");

            Sync("ToPC",all:true);
            Check(Store.Encode(shell.Active)==frame,"WB import discarded the current frame edits");
            for(int n=1;n<=7;n++) CheckBalance(n,state.Banks[n-1]);
            Check(state.Banks[0].Name=="PC recipe" && state.Banks[0].Film==11 &&
                camera.Writes.All(code=>code==0xD199),"import replaced other fields or wrote camera settings");
            Check(Directory.GetFiles(backups,"*.kadr").Length==7 &&
                Store.Encode(Store.LoadWorkspace().Banks)==Store.Encode(state.Banks),"missing PC backups or saved shifts");

            state.Banks[0].Red=7;
            state.Banks[0].Blue=-8;
            var edited=Store.Encode(state.Banks);
            Refresh();
            Check(Store.Encode(state.Banks)==edited,"quick refresh discarded local edits or inactive shifts");

            bool outside=false;
            camera.BeforeScalarWrite=(code,value)=> { if(camera.Selected!=1) outside=true; };
            var local=state.Banks[0];
            local.Kelvin=6200; local.Pair(4).R=-7;
            Sync("ToCamera");
            CheckBalance(1,local);
            Check(camera.Names[1]=="First" && camera.Values[1][0xD192]==17 && !outside,"WB-only write leaked into other fields or banks");
            var backup=Store.Import(Directory.GetFiles(backups,"*-USB-C1.kadr").Single());
            Check(backup.Name=="First" && backup.Kelvin==4100 && backup.Pair(4).R==-5,"missing original C1 matrix");

            local.Pair(4).B=8; local.Kelvin=4800;
            var roll=Directory.CreateDirectory(Path.Combine(Store.Root,"roll")).FullName;
            File.WriteAllBytes(Path.Combine(roll,"A.RAF"),PreviewTests.Raf(PreviewTests.Jpeg(1)));
            shell.OpenFolder(roll,"A.RAF");
            TestSuite.Wait(()=>shell.Q<Image>("Picture").Source!=null,"Missing RAF for local copy");
            Drive(Find<Button>(editor,"PresetMenu"),menu=>Click(Find<Button>(menu,"ShowLocalCopies")),copies=>
            {
                Find<ComboBox>(copies,"LocalCopies").SelectedIndex=0;
                Click(Find<Button>(copies,"ApplyLocalCopy"));
            });
            Check(shell.Active!=local && Store.Encode(shell.Active)==Store.Encode(local),"local copy not applied independently");
            Drive(Find<Button>(editor,"WriteFrame"),write=>
            {
                Check(write.Name=="WriteBank","missing bank write dialog");
                Find<TextBox>(write,"WriteName").Text=local.Name;
                var full=Find<CheckBox>(write,"IncludeMatrix");
                Check(full.IsChecked==false && full.IsEnabled,"full write must be opt-in");
                full.IsChecked=true;
                full.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                Click(Find<Button>(write,"CommitBank"));
            },preview=>
            {
                Check(preview.Name=="MatrixPreview" && camera.Names[1]=="First","wrote before comparison");
                Click(Find<Button>(preview,"ConfirmTransfer"));
            });
            CheckBalance(1,local);
            Check(camera.Names[1]==local.Name && camera.Values[1][0xD192]==local.Film && !outside,
                "full recipe write omitted settings or touched another bank");
        }

        internal static void Run()
        {
            var prior=Store.Root;
            var dir=Directory.CreateDirectory(Path.Combine("build","matrix-ui-"+Guid.NewGuid().ToString("N")));
            var test=new MatrixSyncUiTests();
            Store.Root=dir.FullName;
            try
            {
                test.Exercise();
                test.shell.Win.Close();
                Store.Root=dir.CreateSubdirectory("library").FullName;
                test=new MatrixSyncUiTests();
                test.DirectLibrary();
                test.shell.Win.Close();
                Store.Root=dir.CreateSubdirectory("frame").FullName;
                test=new MatrixSyncUiTests();
                test.DirectFrame();
                test.BankMatrixToFrame();
                Console.WriteLine("WB sync UI OK: cancel, 98 pairs, full C7 matrix, refresh, navigation, library and current RAF writes.");
            }
            finally
            {
                if(test.shell!=null) test.shell.Win.Close();
                Store.Root=prior;
                dir.Delete(true);
            }
        }
    }
}
