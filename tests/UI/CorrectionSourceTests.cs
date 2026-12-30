using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace RawDesk
{
    internal static class CorrectionSourceTests
    {
        static void Require(bool ok,string detail)
        {
            if(!ok) throw new Exception("Correction source: "+detail);
        }

        static Shell Open(string roll)
        {
            var shell=new Shell(Store.LoadWorkspace(),delegate { throw new Exception("Unexpected USB request"); });
            var win=shell.Win;
            win.ShowInTaskbar=false; win.ShowActivated=false;
            win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
            win.WindowState=WindowState.Normal; win.Width=1344; win.Height=904;
            win.Show();
            shell.Q<Button>("Convert").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            shell.OpenFolder(roll,"A.RAF");
            TestSuite.Wait(()=>shell.State.LastFile=="A.RAF" && shell.Q<Image>("Picture").Source!=null,"Missing A.RAF");
            return shell;
        }

        static ComboBox CameraList(Shell shell)
        {
            return shell.Q<StackPanel>("EditPane").Children.OfType<DockPanel>()
                .SelectMany(row=>row.Children.OfType<ComboBox>()).Single(b=>b.Name=="CameraList");
        }

        static ComboBox Setting(Shell shell,string label)
        {
            var row=shell.Q<StackPanel>("EditPane").Children.OfType<Grid>()
                .Single(grid=>grid.Children.OfType<TextBlock>().Any(t=>t.Text==label));
            return row.Children.OfType<ComboBox>().Single();
        }

        static void Exposure(Shell shell,int thirds)
        {
            Setting(shell,"Экспозиция, EV").SelectedIndex=thirds+7;
            Require(shell.Active.Exposure==thirds,"Exposure control did not edit the current frame");
        }

        static void Source(Shell shell,int bank,Recipe local,int thirds,bool modified=false)
        {
            Require(shell.ActiveCameraBank==bank && CameraList(shell).SelectedIndex==bank-1,
                "Camera link or highlight should point to "+bank);
            Require(shell.ActiveLocalPreset==local && shell.LocalPresetModified==modified,
                "Wrong local recipe or modification flag");
            Require(((string)CameraList(shell).Tag=="ActiveBank")==(bank!=0),"Wrong camera highlight");
            var browse=(Button)LogicalTreeHelper.FindLogicalNode(shell.Q<StackPanel>("EditPane"),"BrowsePresets");
            var color=((System.Windows.Media.SolidColorBrush)browse.Background).Color;
            Require((color.R==72 && color.G==57 && color.B==35)==(local!=null),"Wrong library highlight");
            var title=shell.Q<StackPanel>("EditPane").Children.OfType<TextBlock>().Single(t=>t.Name=="FrameRecipe").Text;
            if(local!=null)
                Require((title.IndexOf("изменен",StringComparison.OrdinalIgnoreCase)>=0)==modified,"Wrong title: "+title);
            Require(shell.Active.Exposure==thirds,"Changing the source replaced the frame's exposure");
        }

        static void CheckSaveFields(Shell shell,string name,string folder)
        {
            string actualName=null,actualFolder=null;
            shell.Win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate
            {
                var dialog=shell.Win.OwnedWindows.Cast<Window>().Single();
                var panel=(Panel)dialog.Content;
                actualName=panel.Children.OfType<TextBox>().Single().Text;
                actualFolder=panel.Children.OfType<Grid>().Single().Children.OfType<TextBox>().Single().Text;
                dialog.Close();
            }));
            var save=shell.Q<StackPanel>("EditPane").Children.OfType<DockPanel>()
                .SelectMany(p=>p.Children.OfType<Button>()).Single(b=>b.Content as string=="Сохранить как…");
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(actualName==name && actualFolder==folder,"Unexpected save defaults: "+actualFolder+"/"+actualName);
        }

        internal static void Check()
        {
            string previous=Store.Root;
            var root=Directory.CreateDirectory(Path.Combine("build","source-"+Guid.NewGuid().ToString("N")));
            Store.Root=root.FullName;
            Shell shell=null;
            try
            {
                string roll=root.CreateSubdirectory("roll").FullName;
                var jpeg=FujiMetadataTests.Sample(false).Concat(PreviewTests.Jpeg(0).Skip(2)).ToArray();
                var raf=PreviewTests.Raf(jpeg);
                File.WriteAllBytes(Path.Combine(roll,"A.RAF"),raf);
                File.WriteAllBytes(Path.Combine(roll,"B.RAF"),raf);

                // Identical adjustments, even the same leaf name, must not imply a source.
                var state=new Workspace();
                var camera=Enumerable.Range(1,7).Select(n=>new Recipe {Name="Film "+n,WB=2,Red=n,Blue=-1}).ToArray();
                var preset=camera[2].Copy();
                preset.Exposure=9;
                state.Add(preset);
                preset.Folder="Archive/Travel";
                state.Add(preset);
                Store.SaveWorkspace(state,true);
                shell=Open(roll);
                shell.AcceptCamera(camera);
                var local=shell.State.FindPreset(preset.Folder,preset.Name);
                Require(local!=null,"Missing nested local recipe");
                Source(shell,0,null,0);
                Exposure(shell,2);
                CameraList(shell).SelectedIndex=2;
                Source(shell,3,null,2);
                Exposure(shell,-2);
                Source(shell,3,null,-2);
                CheckSaveFields(shell,camera[2].Name,"");
                shell.SetPair(-5,7);
                Source(shell,0,null,-2);
                CheckSaveFields(shell,"","");
                shell.SetPair(3,-1);
                Source(shell,3,null,-2);
                var sharpness=Setting(shell,"Резкость");
                int initial=sharpness.SelectedIndex;
                sharpness.SelectedIndex=1;
                Source(shell,0,null,-2);
                sharpness.SelectedIndex=initial;
                Source(shell,3,null,-2);

                // The selected WB and its shifts match again, but an inactive pair still differs.
                var wb=shell.Q<StackPanel>("EditPane").Children.OfType<ComboBox>()
                    .Single(b=>b.Items.Count==Recipe.Modes.Length+1);
                int daylight=Array.IndexOf(Recipe.Modes,4)+1;
                wb.SelectedIndex=daylight; shell.SetPair(1,0); wb.SelectedIndex=1;
                Source(shell,0,null,-2);
                wb.SelectedIndex=daylight; shell.SetPair(0,0); wb.SelectedIndex=1;
                Source(shell,3,null,-2);

                shell.ApplyRecipe(local);
                Source(shell,0,local,-2);
                Exposure(shell,3);
                Source(shell,0,local,3);
                shell.SetPair(-5,7);
                Source(shell,0,local,3,true);
                TestSuite.Capture(shell,"modified-recipe");
                CheckSaveFields(shell,local.Name,local.Folder);
                Source(shell,0,local,3,true);
                Require(local.Red==3 && local.Exposure==9 && shell.State.Camera[2].Red==3,
                    "Editing a RAF or cancelling Save modified the original recipe");
                shell.SelectCard(1,ModifierKeys.None);
                TestSuite.Wait(()=>shell.Q<Image>("Picture").Source!=null,"Missing B.RAF");
                Source(shell,0,null,0);
                shell.ApplyCameraBank(2);
                Exposure(shell,-1);
                Source(shell,3,null,-1);
                shell.Win.Close();

                shell=Open(roll);
                local=shell.State.FindPreset(preset.Folder,preset.Name);
                Require(local!=null && shell.Active.Red==-5,"Lost local recipe or frame edits after restart");
                Source(shell,0,local,3,true);
                shell.SetPair(3,-1);
                Source(shell,0,local,3);
                CameraList(shell).SelectedIndex=2;
                Source(shell,3,null,3);
                shell.SelectCard(1,ModifierKeys.None);
                TestSuite.Wait(()=>shell.Q<Image>("Picture").Source!=null,"Missing restored B.RAF");
                Source(shell,3,null,-1);
                shell.Q<StackPanel>("EditPane").Children.OfType<Button>().Single(b=>b.Name=="ResetFrame")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Source(shell,0,null,0);
                // Save a new recipe and then update it on the other photo.
                shell.ApplyCameraBank(2);
                Exposure(shell,-3);
                var copy=shell.Active.Copy();
                copy.Name="New"; copy.Folder="Archive";
                shell.SaveLocalRecipe(copy,null);
                Source(shell,0,copy,-3);
                Require(copy.Exposure==Recipe.Shot && copy.LocalId!=null,"Photo EV leaked into new recipe");
                string savedId=copy.LocalId;
                shell.SelectCard(0,ModifierKeys.None);
                TestSuite.Wait(()=>shell.Q<Image>("Picture").Source!=null,"Missing first RAF");
                shell.ApplyRecipe(copy);
                shell.SetPair(4,3);
                var update=shell.Active.Copy();
                shell.SaveLocalRecipe(update,copy);
                Require(update.LocalId==savedId && update.Exposure==Recipe.Shot,"Replacement changed ID or EV");
                Source(shell,0,update,3);
                shell.SelectCard(1,ModifierKeys.None);
                TestSuite.Wait(()=>shell.Q<Image>("Picture").Source!=null,"Missing second RAF");
                Require(shell.Active.Red==3 && shell.Active.Blue==-1,"Editing another photo rewrote this one");
                Source(shell,0,update,-3,true);
                shell.ApplyRecipe(local);
                shell.SetPair(5,2);
                var imported=shell.Active.Copy();
                shell.SaveLocalRecipe(imported,local);
                Source(shell,0,imported,-3);
                Require(Store.LoadWorkspace().PresetById(local.LocalId).Exposure==9,
                    "Replacing an imported recipe lost its own EV");
                Console.WriteLine("Correction sources OK: C3, local recipe, EV, inactive shifts, undoing edits, save defaults and restart.");
            }
            finally
            {
                if(shell!=null && shell.Win.IsVisible) shell.Win.Close();
                TestSuite.Pump(100); Store.Root=previous;
                root.Delete(true);
            }
        }
    }
}
