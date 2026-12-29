using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        static void Delete(Shell shell,bool accept,bool key=false,bool skip=false,string[] names=null)
        {
            var button=shell.Q<Button>("DeletePhoto");
            Check(button.IsVisible && button.IsEnabled,"Delete unavailable");
            var name=shell.Q<TextBlock>("Filename").Text;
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
            if(key) Check(DeleteKey(shell,true) && DeleteKey(shell,false),"Delete key ignored");
            else button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(shown,"Missing confirmation");
        }

        static void Settings(Shell shell,bool save)
        {
            bool shown=false;
            shell.Win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate
            {
                var dialog=shell.Win.OwnedWindows.Cast<Window>().Single();
                var panel=(StackPanel)dialog.Content;
                var box=panel.Children.OfType<CheckBox>().Single();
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
            Check(DeleteKey(shell,true) && DeleteKey(shell,false) && requests.SequenceEqual(names.Take(4)) &&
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
                bool error=false;
                shell.Win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate
                {
                    var dialog=shell.Win.OwnedWindows.Cast<Window>().Single();
                    var panel=(StackPanel)dialog.Content;
                    var details=(TextBlock)panel.Children.OfType<ScrollViewer>().Single().Content;
                    error=details.Text.Contains(names[3]) && details.Text.Contains("Test read-only file");
                    dialog.Close();
                }));
                shell.Q<Button>("DeletePhoto").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(error && requests.SequenceEqual(new[]{names[0],names[3],names[4]}) && list.Items.Count==3 &&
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
                shell.IncludeResults(new[]{a},new[]{jpeg},true);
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
                Console.WriteLine("Culling OK: single and batch deletion, opt-out and settings, partial errors, cancellation, local trash, labels, pairs and history.");
            }
            finally
            {
                if(shell.Win.IsVisible) shell.Win.Close();
                TestSuite.Pump(100);
                Store.Root=prior;
                Directory.Delete(root,true);
            }
        }
    }
}
