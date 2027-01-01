using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace RawDesk
{
    internal static class RafCheckTests
    {
        static void Check(bool success,string detail)
        {
            if(!success) throw new Exception("RAF check UI: "+detail);
        }

        static void Click(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }

        static Shell Open()
        {
            var shell=new Shell(Store.LoadWorkspace());
            var win=shell.Win;
            win.ShowInTaskbar=false; win.ShowActivated=false;
            win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
            win.WindowState=WindowState.Normal; win.Width=1080; win.Height=745;
            win.Show();
            return shell;
        }

        static void Load(Shell shell,string folder,bool first,bool expectPrompt,bool? answer=null,bool remember=false)
        {
            var list=shell.Q<ListBox>("Strip");
            object before=list.ItemsSource;
            int prompts=0;
            var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(20) };
            timer.Tick+=delegate
            {
                var dialog=shell.Win.OwnedWindows.Cast<Window>().FirstOrDefault(w=>w.IsVisible && w.Name=="RafCheckPrompt");
                if(dialog==null) return;
                prompts++;
                var panel=(StackPanel)dialog.Content;
                var box=panel.Children.OfType<CheckBox>().Single();
                Check(box.IsChecked==false && (string)box.Content=="Не спрашивать снова","Remember choice default");
                box.IsChecked=remember;
                if(!answer.HasValue) { dialog.Close(); return; }
                TestSuite.CaptureDialog(dialog,"raf-check-prompt");
                var buttons=panel.Children.OfType<DockPanel>().Single().Children.OfType<Button>();
                Click(buttons.Single(b=>b.Name==(answer.Value?"RafCheckYes":"RafCheckNo")));
            };
            timer.Start();
            try
            {
                if(first) shell.First(new[]{folder});
                else shell.OpenFolder(folder,null);
                TestSuite.Wait(()=>list.ItemsSource!=before && list.Items.Count>0,"Open RAF test roll");
                Check(prompts==(expectPrompt?1:0),"Unexpected prompt count");
            }
            finally { timer.Stop(); }
        }

        static void Results(Shell shell)
        {
            TestSuite.Wait(()=>shell.Q<DockPanel>("RafCheckPanel").IsVisible &&
                !shell.Q<ProgressBar>("RafCheckProgress").IsVisible,"Missing RAF check results");
            var text=shell.Q<TextBlock>("RafCheckText").Text;
            Check(text.Contains("Проверено RAF — 3") && text.Contains("повреждения — 1") &&
                text.Contains("в ленте") && text.Contains("заголовок — 1"),"Incorrect report: "+text);
        }

        static string Count(Button filter)
        {
            return ((DockPanel)filter.Content).Children.OfType<TextBlock>().First().Text;
        }

        static void DamageFilter(string otherFolder)
        {
            string dir=Directory.CreateDirectory(Path.Combine(Store.Root,"filtered")).FullName;
            var jpeg=PreviewTests.Jpeg(1);
            File.WriteAllBytes(Path.Combine(dir,"A.RAF"),RafIntegrityTests.Sample(true));
            File.WriteAllBytes(Path.Combine(dir,"A.JPG"),jpeg);
            File.WriteAllBytes(Path.Combine(dir,"B.RAF"),new byte[16]);
            File.WriteAllBytes(Path.Combine(dir,"C.RAF"),RafIntegrityTests.Sample(false));
            File.WriteAllBytes(Path.Combine(dir,"D.NEF"),RawPreviewTests.Sample(".NEF"));
            string png=Path.Combine(dir,"E.png");
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(Preview.Decode(Path.Combine(dir,"A.JPG"),96)));
            using(var output=File.Create(png)) encoder.Save(output);
            var shell=new Shell(new Workspace { CheckRafOnOpen=false,SkipDeleteConfirmation=true },
                recycleFile:delegate(string path,IntPtr owner)
                {
                    if(!string.Equals(path,Path.Combine(dir,"B.RAF"),StringComparison.OrdinalIgnoreCase))
                        throw new Exception("Unexpected deletion "+path);
                    File.Move(path,Path.Combine(Store.Root,"moved.raf"));
                    return true;
                });
            try
            {
                var win=shell.Win;
                win.ShowInTaskbar=false; win.ShowActivated=false;
                win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
                win.WindowState=WindowState.Normal; win.Width=1080; win.Height=745;
                win.Show();
                Load(shell,dir,false,false);
                var list=shell.Q<ListBox>("Strip");
                var button=shell.Q<Button>("FilterDamaged");
                var images=shell.Q<Button>("FilterJpeg");
                var run=shell.Q<Button>("CheckIntegrity");
                Check(!button.IsVisible && list.Items.Count==6,"Damage filter shown before checking");
                Click(images);
                Check(list.Items.Count==2 && images.ToolTip.ToString().Contains("PNG") &&
                    ((DockPanel)images.Content).Children.OfType<TextBlock>().Last().Text=="JPG+","Raster type filter");
                Click(run);
                TestSuite.Wait(()=>run.IsEnabled && button.IsVisible,"No damage filter after check");
                Click(shell.Q<Button>("EndRafCheck"));
                Check(button.IsVisible && button.IsEnabled && Count(button)=="2","Closing report lost filter");
                Click(button);
                Check(list.Items.Count==2 && list.Items.Cast<Frame>().All(f=>f.IsRaf && f.SuspectRaf) &&
                    Count(shell.Q<Button>("FilterLabel0"))=="2","Type scope or label counts");
                shell.Mark(1);
                Click(shell.Q<Button>("FilterLabel1"));
                Check(Count(button)=="1" && list.Items.Count==1,"Combined label and damage filters");
                shell.Mark(2);
                Check(list.Items.Count==0 && Count(button)=="0","Relabel did not refresh damaged count");
                shell.Undo();
                Check(list.Items.Count==1 && Count(button)=="1","Undo lost damage filter");
                Click(shell.Q<Button>("FilterAll"));
                Check(list.Items.Count==6 && Count(button)=="2","Clear filters");
                Click(shell.Q<Button>("ToggleFolders"));
                win.UpdateLayout();
                Check(button.IsVisible && shell.Q<Border>("Toolbar").IsAncestorOf(button),"No compact filter");
                Click(button);
                Click(shell.Q<Button>("Convert"));
                Check(!button.IsVisible && list.Items.Count>2,"Damage filter leaked into Develop");
                Click(shell.Q<Button>("Cull"));
                Check(button.IsVisible && Count(button)=="2" && list.Items.Count==6,"Lost results on mode transition");
                Click(button);
                var first=(Frame)list.Items[0];
                File.SetLastWriteTimeUtc(first.FilePath,DateTime.UtcNow.AddMinutes(-4));
                Click(run);
                TestSuite.Wait(()=>run.IsEnabled && first.Integrity==RafStatus.Unreadable,"Recheck not finished");
                Check(list.Items.Count==1 && Count(button)=="1" && shell.SelectedFrames().Single().Name=="B.RAF",
                    "Read error remained in damage results");
                Click(shell.Q<Button>("DeletePhoto"));
                Check(list.Items.Count==0 && Count(button)=="0" && button.IsEnabled,"Stale count after deleting last match");
                Click(button);
                Check(list.Items.Count==5 && !button.IsEnabled,"Could not leave empty damage filter");
                Load(shell,otherFolder,false,false);
                Check(!button.IsVisible && images.ToolTip.ToString().IndexOf("PNG",StringComparison.Ordinal)<0,
                    "Old filters followed the new folder");
            }
            finally { shell.Win.Close(); }
        }

        internal static void Run()
        {
            string prior=Store.Root;
            Store.Root=Path.GetFullPath(Path.Combine("build","check-"+Guid.NewGuid().ToString("N")));
            var roll=Directory.CreateDirectory(Path.Combine(Store.Root,"roll")).FullName;
            var jpeg=Directory.CreateDirectory(Path.Combine(Store.Root,"jpeg")).FullName;
            Shell shell=null;
            try
            {
                var jpg=PreviewTests.Jpeg(1);
                File.WriteAllBytes(Path.Combine(jpeg,"A.JPG"),jpg);
                File.WriteAllBytes(Path.Combine(roll,"A.RAF"),RafIntegrityTests.Sample(true));
                File.WriteAllBytes(Path.Combine(roll,"A.JPG"),jpg);
                File.WriteAllBytes(Path.Combine(roll,"B.RAF"),RafIntegrityTests.Sample(false));
                File.WriteAllBytes(Path.Combine(roll,"C.RAF"),PreviewTests.Raf(jpg));
                shell=Open();
                Load(shell,jpeg,true,false);
                Check(!shell.Q<Button>("CheckIntegrity").IsEnabled,"No RAFs in JPEG folder");
                Load(shell,roll,false,true,null,true);
                Check(!shell.State.CheckRafOnOpen.HasValue,"Window close persisted the choice");
                Load(shell,roll,false,true,false,true);
                Check(Store.LoadWorkspace().CheckRafOnOpen==false,"Forgot No");
                shell.Win.Close();
                shell=Open();
                Load(shell,roll,true,false);
                var list=shell.Q<ListBox>("Strip");
                var files=list.Items.Cast<Frame>().ToArray();
                var run=shell.Q<Button>("CheckIntegrity");
                Check(run.IsVisible && run.IsEnabled && !shell.Q<DockPanel>("RafCheckPanel").IsVisible,"No did not skip");
                Click(run);
                var progress=shell.Q<ProgressBar>("RafCheckProgress");
                Check(progress.IsVisible && !progress.IsIndeterminate && progress.Maximum==3 && !run.IsEnabled,"Progress");
                TestSuite.Capture(shell,"raf-check-progress");
                Click(shell.Q<Button>("EndRafCheck"));
                Check(run.IsEnabled && files.All(f=>f.Integrity==RafStatus.Pending),"Cancellation before first read");
                Click(shell.Q<Button>("FilterJpeg"));
                Click(run);
                Results(shell);
                Check(list.Items.Count==1 && files[1].IntegritySign==null && files[0].IntegritySign=="!" &&
                    files[2].Integrity==RafStatus.NoIssues && files[3].Integrity==RafStatus.HeaderOnly,"Filter changed scope");
                Check(Store.LoadWorkspace().CheckRafOnOpen==false,"Manual run changed preference");
                Click(shell.Q<Button>("FilterAll"));
                list.SelectedIndex=0;
                TestSuite.Wait(()=>shell.Q<Border>("RafWarning").IsVisible && files[0].Small!=null &&
                    shell.Q<Image>("Picture").Source!=null,"Missing RAF warning");
                list.UpdateLayout();
                var item=(ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
                Check(((Border)item.Template.FindName("rafBadge",item)).IsVisible &&
                    ((TextBlock)item.Template.FindName("rafSign",item)).Text=="!","Missing card badge");
                TestSuite.Capture(shell,"raf-check-results");
                list.SelectedIndex=1;
                TestSuite.Wait(()=>!shell.Q<Border>("RafWarning").IsVisible,"Warning leaked to sibling JPEG");
                File.SetLastWriteTimeUtc(files[0].FilePath,DateTime.UtcNow.AddMinutes(-5));
                Click(run);
                TestSuite.Wait(()=>run.IsEnabled && files[0].IntegritySign=="?","Changed RAF mistaken for damaged");
                string report=shell.Q<TextBlock>("RafCheckText").Text;
                Check(report.Contains("повреждения — 0") && report.Contains("прочитать — 1"),"Unreadable count: "+report);
                shell.Win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate
                {
                    var panel=(StackPanel)shell.Win.OwnedWindows.Cast<Window>().Single().Content;
                    var choice=(ComboBox)LogicalTreeHelper.FindLogicalNode(panel,"CheckRafOnOpen");
                    Check(choice.SelectedIndex==2,"Settings lost preference");
                    choice.SelectedIndex=0;
                    Click((Button)LogicalTreeHelper.FindLogicalNode(panel,"SaveSettings"));
                }));
                Click(shell.Q<Button>("Settings"));
                Load(shell,roll,false,true,true,false);
                Results(shell);
                Check(!shell.State.CheckRafOnOpen.HasValue,"Unchecked choice remembered");
                Load(shell,roll,false,true,true,true);
                Results(shell);
                Check(Store.LoadWorkspace().CheckRafOnOpen==true,"Forgot Yes");
                shell.Win.Close();
                shell=Open();
                Load(shell,roll,true,false);
                Results(shell);
                shell.Win.Close();
                shell=null;
                DamageFilter(jpeg);
                Console.WriteLine("RAF check UI OK: folder prompt, both choices, restart, manual check, filters, progress and warnings.");
            }
            finally
            {
                if(shell!=null) shell.Win.Close();
                string path=Store.Root;
                Store.Root=prior;
                TestSuite.DeleteTestDirectory(path);
            }
        }
    }
}
