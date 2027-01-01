using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace RawDesk
{
    internal static class LanguageTests
    {
        static void Check(bool success,string detail)
        {
            if(!success) throw new Exception("Localization: "+detail);
        }
        static void Click(Shell shell,string name)
        {
            shell.Q<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        internal static void SelectLanguage(Shell shell,int index,bool save=true)
        {
            bool shown=false;
            shell.Win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate
            {
                var dialog=shell.Win.OwnedWindows.Cast<Window>().Single();
                var panel=(StackPanel)dialog.Content;
                var choice=panel.Children.OfType<ComboBox>().Single(b=>b.Name=="InterfaceLanguage");
                Check(choice.IsEnabled && (string)choice.Items[1]=="English","Language unavailable");
                var cache=(ComboBox)LogicalTreeHelper.FindLogicalNode(panel,"ProofCacheGB");
                var clear=(Button)LogicalTreeHelper.FindLogicalNode(panel,"ClearProofCache");
                Check(cache.Items.Count==5 && (string)cache.SelectedItem==L.F("{0} ГБ",shell.State.ProofCacheGB) &&
                    clear.IsEnabled,"Preview cache controls");
                if(L.Language=="ru" && shell.State.ProofCacheGB==2)
                {
                    TestSuite.CaptureDialog(dialog,"preview-cache-options");
                    cache.SelectedIndex=2;
                }
                shown=true;
                choice.SelectedIndex=index;
                if(save) panel.Children.OfType<DockPanel>().Single().Children.OfType<Button>().Single(b=>b.Name=="SaveSettings")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                else dialog.Close();
            }));
            Click(shell,"Settings");
            Check(shown,"Settings dialog missing");
            TestSuite.Pump(80);
        }
        static Shell Open(Workspace state)
        {
            var shell=new Shell(state);
            var w=shell.Win;
            w.ShowActivated=false; w.ShowInTaskbar=false;
            w.WindowStartupLocation=WindowStartupLocation.Manual; w.Left=-16000; w.Top=-16000;
            w.WindowState=WindowState.Normal; w.Width=1300; w.Height=880;
            w.Show(); TestSuite.Pump(60);
            return shell;
        }
        internal static void Run()
        {
            string prior=Store.Root;
            var dir=Directory.CreateDirectory(Path.Combine("build","lang-"+Guid.NewGuid().ToString("N")));
            Store.Root=dir.FullName;
            Shell s=null;
            try
            {
                var roll=dir.CreateSubdirectory("roll");
                foreach(string file in new[]{"Фото.RAF","Фото.JPG","Второй.RAF"})
                {
                    var jpg=PreviewTests.Jpeg(1);
                    File.WriteAllBytes(Path.Combine(roll.FullName,file),file.EndsWith(".RAF")?PreviewTests.Raf(jpg):jpg);
                }
                s=Open(new Workspace());
                SelectLanguage(s,1,false);
                Check(L.Language=="ru" && s.State.Language=="ru" && s.State.ProofCacheGB==2,"Cancel changed settings");
                SelectLanguage(s,1);
                Check(s.Q<TextBlock>("Invite").Text=="Open a photo folder" && (string)s.Q<Button>("Start").Content=="Choose folder","Landing page");
                Check(s.Q<TextBlock>("FolderTitle").Text=="FOLDERS" && (string)s.Q<Button>("Help").ToolTip=="Help and license · F1","Static XAML");
                Check(Store.LoadWorkspace().Language=="en" && !File.Exists(Store.Library),"Language persistence or unwanted recipe file");
                s.OpenFolder(roll.FullName,"Фото.RAF");
                TestSuite.Wait(()=>s.Q<Image>("Picture").Source!=null,"Photo unavailable");
                Check(s.Q<TextBlock>("Filename").Text=="Фото.RAF","User filename translated");
                var strip=s.Q<ListBox>("Strip");
                var active=(Frame)strip.SelectedItem;
                Check(active.PairHint.StartsWith("Paired JPEGs") && active.CardHint.Contains("individual photos"),"Pair hints");
                Click(s,"FilterRaf");
                s.SelectCard(0,ModifierKeys.Control);
                Click(s,"Convert");
                TestSuite.Wait(()=>s.Q<Image>("Picture").Source!=null,"Selected image");
                var selection=s.SelectedFrames();
                Check(selection.Length==2,"Initial selection");
                var edited=selection.Single(f=>f.IsCurrent);
                var original=File.ReadAllBytes(edited.FilePath);
                s.AcceptCamera(Enumerable.Range(1,7).Select(n=>new Recipe {Name="Camera "+n,WB=2,Red=n}).ToArray());
                string camera=Store.Encode(s.State.Camera);
                s.ApplyCameraBank(2);
                Check(s.Active.Red==3 && s.Active!=s.State.Camera[2],"Camera bank was not copied to the current photo");
                var editor=s.Q<StackPanel>("EditPane");
                var wb=editor.Children.OfType<ComboBox>().First();
                Check((string)wb.Items[0]=="As shot" && (string)wb.Items[1]=="Auto","White balance choices");
                wb.SelectedIndex=1; s.SetPair(4,-2);
                string before=Store.Encode(s.Active);
                Check((string)s.Q<Button>("Export").Content=="Develop selected RAFs (2)","Dynamic export caption");
                TestSuite.Capture(s,"develop-en");
                SelectLanguage(s,0);
                Check(L.Language=="ru" && s.SelectedFrames().SequenceEqual(selection) && edited.IsCurrent &&
                    Store.Encode(s.Active)==before && Store.Encode(s.State.Camera)==camera,"Selection, frame edits or camera changed");
                Check(active.PairHint.StartsWith("Связанные") && s.Q<TextBlock>("FolderTitle").Text=="ПАПКИ","Incomplete language change");
                Click(s,"CropButton");
                s.Q<ComboBox>("CropAspect").SelectedIndex=2;
                SelectLanguage(s,1);
                Check(s.Q<Canvas>("CropSurface").IsVisible && s.Q<ComboBox>("CropAspect").SelectedIndex==2,"Uncommitted crop lost");
                Check((string)s.Q<Button>("CropApply").Content=="Apply","Crop buttons");
                Check(Store.Encode(s.Active)==before && edited.IsCurrent,"Language change while cropping lost the frame edits");
                Click(s,"CropCancel");
                s.Win.Close();
                s=Open(Store.LoadWorkspace());
                Check(s.State.Language=="en" && s.State.ProofCacheGB==5 &&
                    s.Q<TextBlock>("FolderTitle").Text=="FOLDERS","Restart language or cache size");
                var saved=new FrameEdits().Read(edited);
                Check(saved!=null && Store.Encode(saved.Settings)==before && Store.Encode(s.State.Camera)==camera &&
                    File.ReadAllBytes(edited.FilePath).SequenceEqual(original),"Saved frame edits, camera bank or RAF changed on restart");
                TestSuite.CheckDialog(s,"Help","help-en");
                SelectLanguage(s,0);
                Console.WriteLine("Languages OK: live RU/EN switch, cancel, restart, filenames, labels, selection, RAF edits, camera, crop and help.");
            }
            finally
            {
                if(s!=null && s.Win.IsVisible) s.Win.Close();
                L.Use("ru");
                Store.Root=prior;
                dir.Delete(true);
            }
        }
    }
}
