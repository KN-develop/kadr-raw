using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace RawDesk
{
    internal static class CullingTests
    {
        static void Check(bool ok,string detail) { if(!ok) throw new Exception("Culling: "+detail); }
        static bool DeleteKey(Shell shell,bool down)
        {
            var e=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(shell.Win),
                Environment.TickCount,Key.Delete) { RoutedEvent=down?Keyboard.PreviewKeyDownEvent:Keyboard.PreviewKeyUpEvent };
            shell.Win.RaiseEvent(e);
            return e.Handled;
        }
        static void WaitForBatch(Shell shell)
        {
            Check(shell.Deleting,"Group deletion blocked the calling thread");
            TestSuite.Wait(()=>!shell.Deleting,"Background deletion");
            Check(!shell.Q<FrameworkElement>("Working").IsVisible && !shell.Q<Button>("Stop").IsVisible &&
                shell.Win.IsEnabled && shell.Win.OwnedWindows.Count==0,"Batch UI did not return to normal");
        }
        static void DeleteFromMenu(Shell shell,Frame target)
        {
            var strip=shell.Q<ListBox>("Strip");
            var selected=shell.SelectedFrames();
            strip.ScrollIntoView(target); strip.UpdateLayout();
            var card=(ListBoxItem)strip.ItemContainerGenerator.ContainerFromItem(target);
            var image=(Image)card.Template.FindName("thumbnail",card);
            foreach(var route in new[]{Mouse.PreviewMouseDownEvent,Mouse.PreviewMouseUpEvent})
                image.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Right)
                    {RoutedEvent=route});
            var menu=shell.correctionMenu;
            Check(menu!=null && menu.IsOpen && selected.SequenceEqual(shell.SelectedFrames()),
                "Right click changed the selection or failed to open the menu");
            var item=menu.Items.OfType<MenuItem>().Single(i=>i.Name=="DeletePhoto");
            Check(item.Name=="DeletePhoto" && item.IsEnabled,"Missing delete action");
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.IsOpen=false;
        }
        static void Delete(Shell shell,bool accept,bool key=false,bool skip=false,string[] names=null,Frame menuTarget=null)
        {
            var button=shell.Q<Button>("DeletePhoto");
            if(!key && menuTarget==null) Check(button.IsVisible && button.IsEnabled,"Delete unavailable");
            var name=menuTarget==null?shell.Q<TextBlock>("Filename").Text:menuTarget.Name;
            bool shown=false;
            shell.Win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate
            {
                var dialog=shell.Win.OwnedWindows.Cast<Window>().Single();
                var panel=(StackPanel)dialog.Content;
                if(names==null) Check(panel.Children.OfType<TextBlock>().Any(t=>t.Text==name),"Confirmation filename");
                else
                {
                    var filenames=(TextBlock)panel.Children.OfType<ScrollViewer>().Single().Content;
                    Check(filenames.Text==string.Join("\n",names),"Unexpected confirmation selection");
                }
                var checkbox=panel.Children.OfType<CheckBox>().Single();
                Check(checkbox.Name=="SkipDeleteConfirmation" && (string)checkbox.Content=="Больше не показывать" &&
                    checkbox.IsChecked==false,"Delete opt-out checkbox");
                checkbox.IsChecked=skip;
                var row=panel.Children.OfType<DockPanel>().Single();
                var confirm=row.Children.OfType<Button>().Single(b=>b.Name=="ConfirmDelete");
                Check(!confirm.IsDefault && row.Children.OfType<Button>().Any(b=>b.IsDefault && b.IsCancel),
                    "Deletion must not be the default");
                shown=true;
                if(accept) confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                else dialog.Close();
            }));
            if(menuTarget!=null) DeleteFromMenu(shell,menuTarget);
            else if(key) Check(DeleteKey(shell,true) && DeleteKey(shell,false),"Delete key ignored");
            else button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(shown,"Missing confirmation");
            if(accept && names!=null && names.Length>1) WaitForBatch(shell);
        }

        static void Settings(Shell shell,bool save)
        {
            bool shown=false;
            shell.Win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate
            {
                var dialog=shell.Win.OwnedWindows.Cast<Window>().Single();
                var panel=(StackPanel)dialog.Content;
                var box=(CheckBox)LogicalTreeHelper.FindLogicalNode(panel,"ConfirmDeletion");
                Check((string)box.Content=="Подтверждать удаление фотографий" && box.IsChecked==false,"Settings initial value");
                box.IsChecked=true;
                shown=true;
                if(save) panel.Children.OfType<DockPanel>().Single().Children.OfType<Button>().Single(b=>b.Name=="SaveSettings")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                else dialog.Close();
            }));
            shell.Q<Button>("Settings").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(shown && shell.State.SkipDeleteConfirmation!=save &&
                Store.Read<Workspace>(Store.Settings).SkipDeleteConfirmation!=save &&
                shell.Q<TextBlock>("DeleteCaption").Text.EndsWith("…")==save,"Settings persistence and delete caption");
        }

        static void ConsecutiveDeletes(Shell shell,string roll,List<string> requests,byte[] jpg)
        {
            string[] names={"A.JPG","B.JPG","C.JPG","D.JPG","E.JPG","F.JPG"};
            foreach(var name in names) File.WriteAllBytes(Path.Combine(roll,name),jpg);
            requests.Clear();
            shell.State.SkipDeleteConfirmation=true;
            shell.OpenFolder(roll,names[0]);
            var list=shell.Q<ListBox>("Strip");
            TestSuite.Wait(()=>shell.State.LastFile==names[0] && list.Items.Count==names.Length,"Keyboard deletion roll");
            Check(DeleteKey(shell,true),"Delete key down");
            shell.SelectCard(1,ModifierKeys.None);
            DeleteKey(shell,false);
            Check(requests.Count==0,"Deleted a different photo after a selection change");
            shell.SelectCard(0,ModifierKeys.None);
            DeleteKey(shell,true);
            shell.Win.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice,Environment.TickCount,shell.Win,list)
                { RoutedEvent=Keyboard.PreviewLostKeyboardFocusEvent });
            DeleteKey(shell,false);
            Check(requests.Count==0,"Deleted after keyboard focus left the viewer");

            for(int i=0;i<2;i++)
            {
                Check(DeleteKey(shell,true) && DeleteKey(shell,true) && requests.Count==i,
                    "Holding Delete started the recycle operation before key-up");
                Check(DeleteKey(shell,false) && requests.SequenceEqual(names.Take(i+1)) &&
                    list.SelectedItems.Count==1 && list.SelectedIndex==0 && shell.State.LastFile==names[i+1],
                    "A separate Delete press did not remove exactly one photo and select its neighbour");
            }
            shell.SelectCard(1,ModifierKeys.Shift);
            Check(DeleteKey(shell,true) && DeleteKey(shell,false),"Delete group keyboard event");
            WaitForBatch(shell);
            Check(requests.SequenceEqual(names.Take(4)) &&
                list.SelectedItems.Count==1 && shell.State.LastFile==names[4],"Delete group keyboard selection");
            shell.SelectCard(1,ModifierKeys.None);
            Check(DeleteKey(shell,true) && DeleteKey(shell,false) && requests.Last()==names[5] &&
                list.SelectedIndex==0 && shell.State.LastFile==names[4],"Delete last keyboard selection");
            Check(DeleteKey(shell,true) && DeleteKey(shell,false) && requests.Count==6 && requests.Last()==names[4] &&
                list.Items.Count==0 && list.SelectedIndex==-1 && !shell.Q<Button>("DeletePhoto").IsEnabled,"Delete final photo");
        }

        static void Batch(string root,byte[] jpg)
        {
            var roll=Directory.CreateDirectory(Path.Combine(root,"batch")).FullName;
            var moved=Directory.CreateDirectory(Path.Combine(root,"moved")).FullName;
            var names=new[]{"01.ArW","01.JPG","02.NEF","03.JPG","04.JPG","05.CR2","06.JPG","07.JPG"};
            foreach(var n in names) File.WriteAllBytes(Path.Combine(roll,n),n.EndsWith(".JPG")?jpg:RawPreviewTests.Sample(Path.GetExtension(n)));
            var requests=new List<string>();
            bool failOne=false;
            var shell=new Shell(new Workspace(),null,delegate(string path,IntPtr owner)
            {
                Check(Path.GetDirectoryName(path)==roll,"Outside test batch");
                var name=Path.GetFileName(path);
                requests.Add(name);
                if(name==names[2]) throw new NotSupportedException();
                if(name==names[3] && failOne) throw new IOException("Test read-only file");
                if(name==names[7]) return false;
                File.Move(path,Path.Combine(moved,name)); return true;
            });
            try
            {
                shell.Win.ShowActivated=false; shell.Win.ShowInTaskbar=false;
                shell.Win.WindowStartupLocation=WindowStartupLocation.Manual; shell.Win.Left=-16000; shell.Win.Top=-16000;
                shell.Win.WindowState=WindowState.Normal; shell.Win.Width=1344; shell.Win.Height=904;
                shell.Win.Show();
                var list=shell.Q<ListBox>("Strip");
                shell.OpenFolder(roll,null);
                TestSuite.Wait(()=>list.Items.Count==names.Length && shell.Q<Image>("Picture").Source!=null,"Test batch");
                shell.SelectCard(1,ModifierKeys.None);
                shell.SelectCard(3,ModifierKeys.Shift);
                shell.SelectCard(5,ModifierKeys.Control);
                shell.Mark(4); shell.Filter(4);
                Check(list.Items.Count==4,"Batch label or filter");
                shell.SelectCard(0,ModifierKeys.None); shell.SelectCard(3,ModifierKeys.Shift);
                shell.SelectCard(2,ModifierKeys.Control);
                var selected=new[]{names[1],names[2],names[5]};
                Delete(shell,false,false,true,selected);
                Check(requests.Count==0 && !shell.State.SkipDeleteConfirmation,"Cancelled skip choice persisted");
                Delete(shell,true,true,true,selected);
                Check(requests.SequenceEqual(selected) && shell.State.SkipDeleteConfirmation &&
                    Store.Read<Workspace>(Store.Settings).SkipDeleteConfirmation,"Batch order or persistence");
                Check(list.Items.Count==1 && ((Frame)list.SelectedItem).Name==names[3] &&
                    File.Exists(Path.Combine(roll,"Корзина Kadr RAW",names[2])) && File.Exists(Path.Combine(roll,names[0])),
                    "Batch removed unselected pair or lost filter");
                shell.Undo();
                Check(list.Items.Count==5 && ((Frame)list.SelectedItem).Name==names[3] &&
                    list.Items.Cast<Frame>().All(f=>f.Label==0),"Undo after partly deleted label group");

                // Skip confirmation, keep a rejected item and process the remainder.
                requests.Clear(); failOne=true;
                shell.SelectCard(0,ModifierKeys.None); shell.SelectCard(2,ModifierKeys.Shift);
                shell.Q<Button>("DeletePhoto").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitForBatch(shell);
                var details=shell.Q<TextBlock>("Status").ToolTip as string;
                Check(details!=null && details.Contains(names[3]) && details.Contains("Test read-only file"),
                    "Missing failed filename or error in the status bar");
                Check(requests.SequenceEqual(new[]{names[0],names[3],names[4]}) && list.Items.Count==3 &&
                    list.SelectedIndex==0 && ((Frame)list.SelectedItem).Name==names[3] && File.Exists(Path.Combine(roll,names[3])),
                    "Partial failure lost the rejected file or chose the wrong neighbour");
                Settings(shell,false);
                Settings(shell,true);
                failOne=false; requests.Clear();
                shell.SelectCard(0,ModifierKeys.None); shell.SelectCard(2,ModifierKeys.Control);
                var tail=new[]{names[3],names[7]};
                Delete(shell,true,false,false,tail);
                Check(requests.SequenceEqual(tail) && list.Items.Count==2 && ((Frame)list.SelectedItem).Name==names[6] &&
                    File.Exists(Path.Combine(roll,names[7])),"Cancellation after one successful move");
                roll=Directory.CreateDirectory(Path.Combine(root,"keyboard")).FullName;
                ConsecutiveDeletes(shell,roll,requests,jpg);
            }
            finally { shell.Win.Close(); TestSuite.Pump(100); }
        }

        static void StopBatch(string root,byte[] jpg)
        {
            var roll=Directory.CreateDirectory(Path.Combine(root,"stop")).FullName;
            var moved=Directory.CreateDirectory(Path.Combine(root,"stopped")).FullName;
            var names=Enumerable.Range(1,6).Select(i=>"DSCF"+i.ToString("0000")+".JPG").ToArray();
            foreach(var name in names) File.WriteAllBytes(Path.Combine(roll,name),jpg);
            Shell shell=null;
            Thread worker=null;
            Exception failure=null;
            int calls=0,startAt=0;
            shell=new Shell(new Workspace { SkipDeleteConfirmation=true },null,delegate(string path,IntPtr owner)
            {
                int step=calls++;
                try
                {
                    if(worker==null) worker=Thread.CurrentThread;
                    Check(Thread.CurrentThread==worker && !shell.Win.Dispatcher.CheckAccess() &&
                        worker.GetApartmentState()==ApartmentState.STA && owner==IntPtr.Zero,
                        "A batch must use one background STA without the main window as owner");
                    Check(path==Path.Combine(roll,names[step]),"Unexpected file in stop test");
                    // Inspect the UI between moves, without relying on timers or the speed of the drive.
                    shell.Win.Dispatcher.Invoke(new Action(delegate
                    {
                        var progress=shell.Q<ProgressBar>("OperationProgress");
                        var stop=shell.Q<Button>("Stop");
                        var strip=shell.Q<ListBox>("Strip");
                        Check(shell.Deleting && progress.IsVisible && !progress.IsIndeterminate &&
                            progress.Maximum==names.Length-startAt && progress.Value==step-startAt,"Incorrect per-file progress");
                        Check(strip.Items.Cast<Frame>().Select(f=>f.Name).SequenceEqual(names.Skip(step)),
                            "Filmstrip did not remove exactly the completed photos");
                        Check(stop.IsVisible && stop.IsEnabled && !shell.Q<Button>("DeletePhoto").IsEnabled &&
                            shell.Win.OwnedWindows.Count==0,"Missing stop button or unexpected batch dialog");
                        if(step==2)
                        {
                            TestSuite.Capture(shell,"delete-progress");
                            stop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        }
                    }));
                }
                catch(Exception e) { failure=e; return false; }
                File.Move(path,Path.Combine(moved,names[step]));
                return true;
            });
            try
            {
                var win=shell.Win;
                win.ShowActivated=false; win.ShowInTaskbar=false;
                win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
                win.WindowState=WindowState.Normal; win.Width=1344; win.Height=904;
                win.Show(); shell.OpenFolder(roll,null);
                var list=shell.Q<ListBox>("Strip");
                TestSuite.Wait(()=>list.Items.Count==names.Length && list.Items.Cast<Frame>().All(f=>f.Small!=null),"Stop test roll");
                bool activated=false;
                win.Activated+=delegate { activated=true; };
                shell.SelectCard(names.Length-1,ModifierKeys.Shift);
                shell.Q<Button>("DeletePhoto").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitForBatch(shell);
                if(failure!=null) throw failure;
                Check(calls==3 && list.Items.Cast<Frame>().Select(f=>f.Name).SequenceEqual(names.Skip(3)) &&
                    names.Take(3).All(n=>File.Exists(Path.Combine(moved,n))) &&
                    names.Skip(3).All(n=>File.Exists(Path.Combine(roll,n))) && shell.Q<Button>("DeletePhoto").IsEnabled,
                    "Stop should finish the current file and leave the rest in the strip");
                worker=null; startAt=calls;
                shell.Q<Button>("SelectAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                shell.Q<Button>("DeletePhoto").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitForBatch(shell);
                if(failure!=null) throw failure;
                Check(!activated && calls==names.Length && list.Items.Count==0 && shell.State.LastFile=="" &&
                    !shell.Q<Button>("DeletePhoto").IsEnabled && shell.Q<ProgressBar>("OperationProgress").IsIndeterminate,
                    "Finishing a batch activated the window, left stale cards or broke the shared progress bar");
            }
            finally { shell.Win.Close(); TestSuite.Pump(100); }
        }

        static void DeleteInDevelop(string root,byte[] jpg)
        {
            var roll=Directory.CreateDirectory(Path.Combine(root,"develop")).FullName;
            var moved=Directory.CreateDirectory(Path.Combine(root,"develop-trash")).FullName;
            var raw=Path.Combine(roll,"A.RAF");
            File.WriteAllBytes(raw,PreviewTests.Raf(jpg));
            foreach(var name in new[]{"A.JPG","A_1.JpEg","B.JPG"}) File.WriteAllBytes(Path.Combine(roll,name),jpg);
            var requests=new List<string>();
            var shell=new Shell(new Workspace {SkipDeleteConfirmation=true},null,delegate(string path,IntPtr owner)
            {
                Check(Path.GetDirectoryName(path)==roll,"Outside test folder");
                requests.Add(Path.GetFileName(path));
                File.Move(path,Path.Combine(moved,Path.GetFileName(path)));
                return true;
            });
            try
            {
                var win=shell.Win;
                win.ShowActivated=false; win.ShowInTaskbar=false;
                win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
                win.WindowState=WindowState.Normal; win.Width=1344; win.Height=904;
                win.Show();
                var list=shell.Q<ListBox>("Strip");
                var develop=shell.Q<Button>("Convert");
                var cull=shell.Q<Button>("Cull");
                develop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                shell.OpenFolder(roll,"A.RAF");
                TestSuite.Wait(()=>list.Items.Count==4 && shell.Q<Image>("Picture").Source!=null,"Develop deletion roll");
                var raf=(Frame)list.Items[0];
                DeleteKey(shell,true); DeleteKey(shell,false);
                Check(requests.Count==0 && raf.IsCurrent && File.Exists(raw),"Delete removed a RAF in Develop");
                shell.SelectCard(2,ModifierKeys.Shift);
                DeleteKey(shell,true);
                cull.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                DeleteKey(shell,false);
                Check(requests.Count==0 && !shell.Deleting,"Held Delete crossed modes");
                develop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var group=shell.SelectedFrames();
                Check(group.Length==3 && raf.IsCurrent,"Missing mixed selection with active RAF");
                var settings=shell.Active;

                var exported=Path.Combine(roll,"A_2.jpg");
                File.WriteAllBytes(exported,jpg);
                shell.IncludeResults(new[]{raf},new[]{exported});
                var copy=list.Items.Cast<Frame>().Single(f=>f.FilePath==exported);
                shell.State.SkipDeleteConfirmation=false;
                Delete(shell,false,menuTarget:copy);
                Check(requests.Count==0 && File.Exists(exported),"Cancelled context deletion moved a file");
                Delete(shell,true,menuTarget:copy);
                Check(requests.SequenceEqual(new[]{"A_2.jpg"}) && !File.Exists(exported) && group.SequenceEqual(shell.SelectedFrames()) &&
                    raf.IsCurrent && settings==shell.Active,"Deleting an unselected export affected the active RAF or group");

                var copies=new[]{"A.JPG","A_1.JpEg"};
                Check(shell.Q<TextBlock>("Keys").Text.Contains("Del  Удалить JPEG"),"Missing JPEG shortcut in mixed selection");
                Delete(shell,false,names:copies,menuTarget:group[1]);
                Check(requests.Count==1 && group.SequenceEqual(shell.SelectedFrames()),"Cancelled group menu changed the selection");
                Delete(shell,true,key:true,skip:true,names:copies);
                Check(requests.SequenceEqual(new[]{"A_2.jpg","A.JPG","A_1.JpEg"}) && list.Items.Count==2 &&
                    shell.SelectedFrames().Single()==raf && raf.IsCurrent && settings==shell.Active &&
                    raf.PairRaw==null && File.Exists(raw),"Mixed Delete did not preserve the RAF and unlink the JPEGs");

                // Another copy and an unrelated photo follow the current JPEG.
                // Deleting it should return to its edited RAF rather than either neighbour.
                shell.ApplyRecipe(new Recipe { WB=2,Red=4,Blue=-1 });
                var copiesToDelete=new[]{Path.Combine(roll,"A_4.jpg"),Path.Combine(roll,"A_5.jpeg")};
                foreach(var path in copiesToDelete) File.WriteAllBytes(path,jpg);
                shell.IncludeResults(new[]{raf,raf},copiesToDelete);
                shell.SelectCard(1,ModifierKeys.None);
                Check(DeleteKey(shell,true) && DeleteKey(shell,false) && requests.Last()=="A_4.jpg" &&
                    shell.SelectedFrames().Single()==raf && shell.State.LastFile==raf.Name &&
                    shell.Active.Red==4 && shell.Active.Blue==-1,"Delete failed to return to the edited source RAF");

                shell.Mark(3);
                shell.SelectCard(1,ModifierKeys.None);
                shell.Mark(3);
                shell.Filter(3);
                shell.Q<Button>("FilterJpeg").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(list.Items.Count==1 && shell.State.LastFile=="A_5.jpeg","Expected a filtered JPEG");
                DeleteFromMenu(shell,(Frame)list.Items[0]);
                Check(list.Items.Count==1 && shell.SelectedFrames().Single()==raf && raf.IsCurrent &&
                    shell.Active.Red==4 && raf.PairRaw==null,"Menu delete did not reveal the RAF or lost the color filter");
                shell.Filter(-1);
                shell.SelectCard(1,ModifierKeys.None);
                Check(DeleteKey(shell,true) && DeleteKey(shell,false) && requests.Last()=="B.JPG" &&
                    list.Items.Count==1 && raf.IsCurrent,"Single JPEG Delete did not select the remaining RAF");
                Check(!shell.Q<TextBlock>("Keys").Text.Contains("Del"),"Delete shortcut shown on a RAF");
                exported=Path.Combine(roll,"A_3.jpeg");
                File.WriteAllBytes(exported,jpg);
                shell.IncludeResults(new[]{raf},new[]{exported});
                list.UnselectAll();
                DeleteFromMenu(shell,(Frame)list.Items[1]);
                Check(requests.Last()=="A_3.jpeg" && list.SelectedIndex==-1 && list.Items.Count==1 &&
                    File.Exists(raw),"Unselected JPEG deletion selected or removed a neighbour");
                cull.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                DeleteFromMenu(shell,raf);
                Check(requests.Last()=="A.RAF" && list.Items.Count==0 && File.Exists(Path.Combine(moved,"A.RAF")),
                    "Cull menu could not move the RAW");
            }
            finally { shell.Win.Close(); TestSuite.Pump(100); }
        }

        internal static void Run()
        {
            var prior=Store.Root;
            var root=Path.GetFullPath(Path.Combine("build","culling-"+Guid.NewGuid().ToString("N")));
            var roll=Directory.CreateDirectory(Path.Combine(root,"roll")).FullName;
            Store.Root=root;
            int calls=0;
            string trash=Directory.CreateDirectory(Path.Combine(roll,"Корзина Kadr RAW")).FullName;
            string jpeg=Path.Combine(roll,"A.JPG"), raw=Path.Combine(roll,"A.RAF"), second=Path.Combine(roll,"B.RAF");
            var data=PreviewTests.Jpeg(1);
            File.WriteAllBytes(jpeg,data);
            File.WriteAllBytes(raw,PreviewTests.Raf(data));
            File.WriteAllBytes(second,PreviewTests.Raf(data));
            File.WriteAllText(Path.Combine(trash,"A.JPG"),"prior");
            var shell=new Shell(new Workspace(),null,delegate(string path,IntPtr owner)
            {
                calls++;
                Check(owner!=IntPtr.Zero && path.StartsWith(roll+@"\"),"Unexpected delete request");
                if(calls==1) return false; // Windows cancellation
                if(calls==2) throw new NotSupportedException(); // e.g. SD card
                File.Move(path,Path.Combine(root,Path.GetFileName(path)));
                return true;
            });
            try
            {
                var win=shell.Win;
                win.ShowActivated=false; win.ShowInTaskbar=false;
                win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
                win.WindowState=WindowState.Normal; win.Width=1344; win.Height=904;
                win.Show();
                var list=shell.Q<ListBox>("Strip");
                shell.OpenFolder(roll,null);
                TestSuite.Wait(()=>list.Items.Count==3 && shell.Q<Image>("Picture").Source!=null,"Test roll");
                var a=(Frame)list.Items[0]; var b=(Frame)list.Items[2];
                shell.Mark(2);
                list.SelectedIndex=1; shell.Mark(1); shell.Filter(1);
                Delete(shell,false);
                Check(calls==0 && File.Exists(jpeg),"Dialog cancellation");
                Delete(shell,true,true);
                Check(calls==1 && File.Exists(jpeg) && list.Items.Count==1,"Windows cancellation");
                Delete(shell,true);
                Check(!File.Exists(jpeg) && File.Exists(raw) && list.Items.Count==0 && !shell.Q<Button>("DeletePhoto").IsEnabled,
                    "Deleted wrong pair or empty filter not updated");
                Check(File.ReadAllText(Path.Combine(trash,"A.JPG"))=="prior" &&
                    File.ReadAllBytes(Path.Combine(trash,"A_1.JPG")).SequenceEqual(data),"Trash collision");
                shell.Undo();
                Check(list.Items.Count==2 && list.SelectedItem==a && a.Label==0,"Undo resurrected deleted frame");
                File.WriteAllBytes(jpeg,data);
                shell.IncludeResults(new[]{a},new[]{jpeg});
                Check(((Frame)list.Items[1]).Label==0,"Stale label");
                Delete(shell,true,true);
                Check(list.Items.Count==2 && !File.Exists(raw) && File.Exists(jpeg) &&
                    ((Frame)list.SelectedItem).FilePath==jpeg,"Did not keep JPEG or select neighbour");
                shell.Q<Button>("Convert").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(!shell.Q<Button>("ReturnRaw").IsVisible && !shell.Q<Button>("DeletePhoto").IsVisible,"Stale link to RAF");
                shell.Q<Button>("Cull").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                list.SelectedIndex=1;
                Check(list.SelectedItem==b,"Expected second raw");
                Delete(shell,true);
                Check(list.SelectedIndex==0 && list.Items.Count==1,"Delete last chose wrong neighbour");
                Delete(shell,true);
                Check(list.Items.Count==0 && shell.State.LastFile=="" && shell.Q<TextBlock>("Counter").Text=="0 / 0",
                    "Empty roll");
                shell.Win.Close(); TestSuite.Pump(100);
                Batch(root,data);
                StopBatch(root,data);
                DeleteInDevelop(root,data);
                Console.WriteLine("Culling OK: single and background batch deletion, progress, stop, opt-out, errors, local trash, labels, pairs and history.");
            }
            finally
            {
                if(shell.Win.IsVisible) shell.Win.Close();
                TestSuite.Pump(100);
                Store.Root=prior;
                TestSuite.DeleteTestDirectory(root);
            }
        }
    }
}
