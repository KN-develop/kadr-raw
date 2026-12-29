using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RawDesk
{
    internal static class FrameEditTests
    {
        static void Require(bool ok,string reason)
        {
            if(!ok) throw new Exception("Frame edits: "+reason);
        }
        static void Click(Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        static Shell Open(Workspace state,string folder)
        {
            var shell=new Shell(state);
            var win=shell.Win;
            win.ShowInTaskbar=false; win.ShowActivated=false;
            win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
            win.WindowState=WindowState.Normal; win.Show();
            Click(shell.Q<Button>("Convert"));
            Load(shell,folder);
            return shell;
        }
        static void Load(Shell shell,string folder)
        {
            shell.OpenFolder(folder,"A.RAF");
            TestSuite.Wait(()=>shell.State.Folder==folder && shell.Q<Image>("Picture").Source!=null,"Missing RAF");
        }
        internal static void Check()
        {
            var before=Store.Root;
            var root=Directory.CreateDirectory(Path.Combine("build","edits-"+Guid.NewGuid().ToString("N")));
            Store.Root=root.FullName;
            Shell shell=null;
            try
            {
                var roll=root.CreateSubdirectory("roll").FullName;
                var other=root.CreateSubdirectory("other").FullName;
                var a=Path.Combine(roll,"A.RAF");
                // Include actual shooting parameters so a relative edit and a
                // preset with matching values produce different USB profiles.
                var jpeg=FujiMetadataTests.Sample(false).Concat(PreviewTests.Jpeg(0).Skip(2)).ToArray();
                var raf=PreviewTests.Raf(jpeg);
                File.WriteAllBytes(a,raf);
                File.Copy(a,Path.Combine(roll,"B.RAF"));
                File.Copy(a,Path.Combine(other,"A.RAF"));
                var state=new Workspace();
                var preset=new Recipe {Name="Evening", Folder="Film", WB=2, Red=4, Blue=-6, Highlights=-2};
                preset.Pair(4).R=7;
                state.Add(preset);
                shell=Open(state,roll);
                var original=Store.Encode(shell.Active);
                Require(shell.Active.Red==2 && shell.Active.Highlights==-2,"Missing original settings");
                shell.SetPair(-5,7);
                var edited=Store.Encode(shell.Active);
                shell.SelectCard(1,ModifierKeys.None);
                var pane=shell.Q<StackPanel>("EditPane");
                Click(pane.Children.OfType<DockPanel>().SelectMany(row=>row.Children.OfType<Button>())
                    .Single(b=>b.Content as string=="Загрузить"));
                shell.SelectCard(0,ModifierKeys.None);
                Require(Store.Encode(shell.Active)==edited,"Lost the latest correction before autosave");
                shell.Win.Close();

                // The original library and working banks are no longer available.
                shell=Open(Store.LoadWorkspace(),roll);
                Require(shell.State.Presets.Count==0 && Store.Encode(shell.Active)==edited &&
                    shell.DevelopmentSettings().Highlights==Recipe.Shot && shell.DevelopmentSettings().Red==-5,
                    "Restart lost corrections or overrode unedited settings");
                shell.SelectCard(1,ModifierKeys.None);
                TestSuite.Wait(()=>shell.Q<Image>("Picture").Source!=null,"Missing second RAF");
                Require(Store.Encode(shell.Active)==Store.Encode(preset) && shell.DevelopmentSettings().Highlights==-2,
                    "Restart lost full preset, inactive shifts or explicit overrides");
                Click(shell.Q<StackPanel>("EditPane").Children.OfType<Button>()
                    .Single(b=>b.Content as string=="Вернуть настройки из файла"));
                shell.SelectCard(0,ModifierKeys.None);
                shell.SelectCard(1,ModifierKeys.None);
                TestSuite.Wait(()=>shell.Q<Image>("Picture").Source!=null,"Missing reset RAF");
                Require(Store.Encode(shell.Active)==original,"Pending reset restored a stale recipe");
                Click(shell.Q<Button>("CropButton"));
                shell.Win.UpdateLayout();
                Require(shell.Q<Canvas>("CropSurface").IsVisible,"Crop did not open before changing folders");
                Load(shell,other);
                Require(!shell.Q<Canvas>("CropSurface").IsVisible,"Changing folders left the previous crop open");
                Require(Store.Encode(shell.Active)==original,"Same filename in another folder inherited settings");
                Load(shell,roll);
                Require(Store.Encode(shell.Active)==edited,"Folder change lost corrections");
                shell.SelectCard(1,ModifierKeys.None);
                TestSuite.Wait(()=>shell.Q<Image>("Picture").Source!=null,"Missing reopened RAF");
                Require(Store.Encode(shell.Active)==original,"Reset did not persist");
                Load(shell,other);
                File.SetLastWriteTimeUtc(a,File.GetLastWriteTimeUtc(a).AddMinutes(1));
                Load(shell,roll);
                Require(Store.Encode(shell.Active)==original,"Replacement RAF inherited stale settings");
                shell.Switch(2);
                shell.AcceptCamera(Enumerable.Range(1,7).Select(n=>new Recipe {WB=2, Red=n}).ToArray());
                shell.SelectCard(1,ModifierKeys.None);
                shell.SelectCard(0,ModifierKeys.None);
                Require(shell.Active.Red==3 && shell.Active!=shell.State.Banks[2],"Lost an updated active bank");
                var saved=FrameEdits.PathFor(shell.SelectedFrames().Single());
                Load(shell,other);
                File.WriteAllText(saved,"{broken");
                Load(shell,roll);
                Require(Store.Encode(shell.Active)==original && File.ReadAllText(saved)=="{broken",
                    "A damaged recipe blocked the original or was silently overwritten");
                Require(Directory.GetFiles(roll).Length==2 && File.ReadAllBytes(a).SequenceEqual(raf),
                    "Recipe saving modified the photo folder");
                Console.WriteLine("Frame edits OK: rapid changes, restart, original values, preset, reset and file identity.");
            }
            finally
            {
                if(shell!=null && shell.Win.IsVisible) shell.Win.Close();
                Store.Root=before;
                root.Delete(true);
            }
        }
    }
}
