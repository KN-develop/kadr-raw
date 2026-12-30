using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace RawDesk
{
    // This roll contains one RAF/JPEG pair, two standalone RAFs and one JPEG.
    // Confirm which frames reached the camera and were written by the real export path.
    internal static class SelectionTests
    {
        static void Check(bool ok,string detail) { if(!ok) throw new Exception("Selection: "+detail); }
        static void Press(Shell s,string name)
        {
            var b=s.Q<Button>(name);
            Check(b.IsEnabled && b.IsVisible,"Unavailable button "+name);
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        static void Group(Shell s,params string[] names)
        {
            var selected=s.SelectedFrames();
            Check(selected.Select(x=>x.Name).SequenceEqual(names),"Unexpected selection "+string.Join(",",selected.Select(x=>x.Name)));
            Check(selected.Count(f=>f.IsCurrent)==Math.Min(1,names.Length),"Missing or multiple active frames");
            Check(s.Q<ListBox>("Strip").SelectedItems.Count==names.Length,"Stale WPF selection");
        }
        static ComboBox Setting(Shell shell,string title)
        {
            return shell.Q<StackPanel>("EditPane").Children.OfType<Grid>()
                .Single(grid=>grid.Children.OfType<TextBlock>().Any(label=>label.Text==title))
                .Children.OfType<ComboBox>().Single();
        }
        static void ToggleCard(Shell s,int index)
        {
            var list=s.Q<ListBox>("Strip");
            list.UpdateLayout();
            var card=(ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(index);
            var checkbox=(Border)card.Template.FindName("picked",card);
            var click=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left)
                { RoutedEvent=Mouse.PreviewMouseDownEvent };
            if(card.IsSelected) ((UIElement)checkbox.Child).RaiseEvent(click);
            else checkbox.RaiseEvent(click);
            Check(click.Handled,"Checkbox click missed");
        }
        static void CheckWheel(Shell shell)
        {
            var list=shell.Q<ListBox>("Strip");
            var preview=shell.Q<Image>("Picture").Source;
            list.Width=320; // Make the five-card roll wider than its viewport.
            list.UpdateLayout();
            double offset=0;
            ScrollChangedEventHandler track=delegate(object sender,ScrollChangedEventArgs e) { offset=e.HorizontalOffset; };
            list.AddHandler(ScrollViewer.ScrollChangedEvent,track);
            foreach(int delta in new[]{-120,120})
            {
                var wheel=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,delta)
                    { RoutedEvent=Mouse.PreviewMouseWheelEvent };
                var card=(ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(1);
                card.RaiseEvent(wheel);
                Check(wheel.Handled,"Unhandled wheel over thumbnail");
                TestSuite.Wait(()=>delta<0 ? offset>0 : offset==0,"Filmstrip wheel direction");
                Group(shell,"A.RAF");
                Check(shell.Q<Image>("Picture").Source==preview,"Wheel replaced the active preview");
            }
            list.RemoveHandler(ScrollViewer.ScrollChangedEvent,track);
            list.ClearValue(FrameworkElement.WidthProperty);
            list.UpdateLayout();
        }
        static void Confirm(Shell s,bool all,bool start,int count)
        {
            bool shown=false;
            s.Win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate
            {
                var dialog=s.Win.OwnedWindows.Cast<Window>().Single();
                var panel=(StackPanel)dialog.Content;
                var title=panel.Children.OfType<TextBlock>().First().Text;
                Check(title.Contains(all?"все RAF":"выделенные RAF") && title.EndsWith(" "+count),"Wrong export scope");
                int outside=count-s.SelectedFrames().Count(f=>f.IsRaw);
                var warning=panel.Children.OfType<TextBlock>().SingleOrDefault(t=>t.Text.Contains("вне выделения"));
                Check(outside>0 ? warning!=null && warning.Text.EndsWith(" "+outside) : warning==null,
                    "Incorrect warning for unselected files");
                shown=true;
                if(start) panel.Children.OfType<DockPanel>().Single().Children.OfType<Button>()
                    .Single(b=>b.Name=="BeginSeries").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                else dialog.Close();
            }));
            Press(s,all?"Batch":"Export");
            Check(shown,"No confirmation for batch");
        }
        internal static void Run()
        {
            string prior=Store.Root;
            string root=Path.GetFullPath(Path.Combine("build","select-"+Guid.NewGuid().ToString("N")));
            string roll=Directory.CreateDirectory(Path.Combine(root,"roll")).FullName;
            Store.Root=root;
            var jpeg=PreviewTests.Jpeg(1);
            var raf=PreviewTests.Raf(jpeg);
            Encoding.ASCII.GetBytes("X-T30 II\0").CopyTo(raf,28);
            BitConverter.GetBytes(raf.Length-512).Reverse().ToArray().CopyTo(raf,100);
            BitConverter.GetBytes(512).Reverse().ToArray().CopyTo(raf,104);
            string[] names={"A.RAF","A.JPG","B.RAF","C.RAF","D.JPG"};
            foreach(var name in names) File.WriteAllBytes(Path.Combine(roll,name),name.EndsWith(".RAF")?raf:jpeg);
            var profiles=new List<int>();
            var exposure=new List<int>();
            var sharpness=new List<int>();
            var state=new Workspace{Advance=true};
            Func<IPtp> open=()=>DevelopTests.ExportCamera(raf,roll,p=>
            {
                profiles.Add(BitConverter.ToInt32(p,561));
                exposure.Add(BitConverter.ToInt32(p,529));
                sharpness.Add(BitConverter.ToInt32(p,585));
            });
            var shell=new Shell(state,open);
            var win=shell.Win;
            try
            {
                win.ShowActivated=false; win.ShowInTaskbar=false;
                win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
                win.WindowState=WindowState.Normal; win.Width=1280; win.Height=840;
                win.Show();
                shell.OpenFolder(roll,null);
                var list=shell.Q<ListBox>("Strip");
                TestSuite.Wait(()=>list.Items.Count==5 && shell.Q<Image>("Picture").Source!=null,"Test roll");
                CheckWheel(shell);
                var a=(Frame)list.Items[0]; var b=(Frame)list.Items[2];
                ToggleCard(shell,2); Group(shell,"A.RAF","B.RAF");
                ToggleCard(shell,2); Group(shell,"A.RAF");
                shell.Mark(1); shell.SelectCard(2,ModifierKeys.None); shell.Mark(2);
                shell.SelectCard(0,ModifierKeys.None); shell.SelectCard(2,ModifierKeys.Control);
                Group(shell,"A.RAF","B.RAF");
                shell.SelectCard(4,ModifierKeys.Control|ModifierKeys.Shift);
                Group(shell,"A.RAF","B.RAF","C.RAF","D.JPG");
                shell.SelectCard(3,ModifierKeys.Shift);
                Group(shell,"B.RAF","C.RAF");
                shell.SelectCard(2,ModifierKeys.Control); Group(shell,"C.RAF");
                shell.SelectCard(3,ModifierKeys.Control); Group(shell);
                Check(!shell.Q<Button>("DeletePhoto").IsEnabled,"Delete enabled without selection");
                Press(shell,"SelectAll"); Group(shell,names);
                Press(shell,"Fullscreen"); win.UpdateLayout();
                Check(!shell.Q<GridSplitter>("LeftDivider").IsVisible && !shell.Q<GridSplitter>("RightDivider").IsVisible &&
                    Math.Abs(shell.Q<Grid>("ContentArea").ActualWidth-shell.Q<Grid>("Center").ActualWidth)<2,
                    "Sidebars left space in fullscreen");
                Check(!shell.Q<GridSplitter>("StripDivider").IsVisible &&
                    Math.Abs(shell.Q<Grid>("ContentArea").ActualHeight-shell.Q<Grid>("Root").ActualHeight)<2,
                    "Filmstrip left space in fullscreen");
                Check(shell.Q<Button>("FullscreenSelection").IsVisible &&
                    shell.Q<Button>("FullscreenSelection").Content.ToString().Contains("Выбрано 5"),"No fullscreen batch warning");
                Press(shell,"FullscreenSelection"); Group(shell,"A.RAF");
                Check(!shell.Q<Button>("FullscreenSelection").IsVisible,"Stale fullscreen group");
                win.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(win),Environment.TickCount,Key.Escape)
                    { RoutedEvent=Keyboard.PreviewKeyDownEvent });
                win.UpdateLayout();
                Press(shell,"SelectAll"); Press(shell,"SelectionSummary"); Group(shell,"A.RAF");
                shell.SelectCard(2,ModifierKeys.Control);
                shell.Mark(3); Group(shell,"A.RAF","B.RAF");
                Check(a.Label==3 && b.Label==3,"Group mark with advance");
                shell.Filter(3); Group(shell,"A.RAF","B.RAF");
                shell.Undo(); Group(shell,"A.RAF","B.RAF");
                Check(a.Label==1 && b.Label==2 && list.Items.Count==5,"Undo different original labels");
                shell.SelectCard(2,ModifierKeys.None); shell.SelectCard(0,ModifierKeys.Shift);
                TestSuite.Wait(()=>shell.Q<Image>("Picture").Source!=null,"Selection proof");
                TestSuite.Capture(shell,"multi-cull");
                shell.SelectCard(0,ModifierKeys.None);
                shell.SelectCard(1,ModifierKeys.Control);
                Check(((Frame)list.Items[1]).IsCurrent,"Cull should follow the last Ctrl click");
                Press(shell,"Convert"); Group(shell,"A.RAF","A.JPG");
                Check(a.IsCurrent,"Entering Develop kept a JPEG active alongside a RAF");
                shell.SelectCard(0,ModifierKeys.Control); Group(shell,"A.JPG");
                Check(!shell.Q<Button>("Proof").IsEnabled,"No active RAF after removing it");
                shell.SelectCard(2,ModifierKeys.Control); Group(shell,"A.JPG","B.RAF");
                Check(b.IsCurrent && shell.Q<Button>("Proof").IsEnabled,"Adding a RAF kept a JPEG active");
                shell.SelectCard(1,ModifierKeys.Control);
                shell.SelectCard(2,ModifierKeys.Control); Group(shell);
                shell.SelectCard(0,ModifierKeys.Control); Group(shell,"A.RAF");
                TestSuite.Wait(()=>shell.Q<Image>("Picture").Source!=null,"Missing preview after an empty selection");
                var previous=shell.Q<Image>("Picture").Source;
                var activeRecipe=shell.Active;
                shell.SelectCard(3,ModifierKeys.Shift); Group(shell,"A.RAF","A.JPG","B.RAF","C.RAF");
                shell.SelectCard(2,ModifierKeys.Shift); Group(shell,"A.RAF","A.JPG","B.RAF");
                ToggleCard(shell,1); Group(shell,"A.RAF","B.RAF");
                ToggleCard(shell,1);
                Check(a.IsCurrent && shell.Active==activeRecipe && shell.Q<Image>("Picture").Source==previous &&
                    shell.Q<Button>("Proof").IsEnabled && shell.Q<Button>("Export").IsEnabled,
                    "Extending a selection replaced the active RAF, its preview or editor");
                TestSuite.Capture(shell,"multi-develop");
                Confirm(shell,true,false,3);
                Confirm(shell,false,false,2);
                Press(shell,"SelectAll"); Group(shell,names);
                Check(a.IsCurrent && shell.Active==activeRecipe,"Select all changed the active RAF");
                Confirm(shell,true,false,3);
                shell.SelectCard(0,ModifierKeys.None); shell.SelectCard(2,ModifierKeys.Shift);
                shell.SelectCard(1,ModifierKeys.Control); shell.SelectCard(1,ModifierKeys.Control);
                Group(shell,"A.RAF","A.JPG","B.RAF");
                Check(a.IsCurrent && shell.Q<Image>("Picture").Source==previous,"Ctrl click replaced the active RAF");
                // Preserve per-photo EV, including changes that have not yet been flushed.
                var ev=Setting(shell,"Экспозиция, EV");
                ev.SelectedIndex=9;
                shell.SelectCard(2,ModifierKeys.None);
                Check(shell.Active.Exposure==2,"The explicit group EV edit did not reach B");
                ev.SelectedIndex=6;
                shell.SelectCard(0,ModifierKeys.None);
                shell.SelectCard(2,ModifierKeys.Shift);
                var recipe=new Recipe { Name="Portrait",WB=2, Red=4, Blue=-1, Sharpness=2,Exposure=7 };
                recipe.Pair(4).R=8;
                state.Presets.Add(recipe);
                shell.ApplyRecipe(recipe);
                Check(shell.Active!=recipe && shell.Active.Red==4 && shell.Active.Exposure==2,
                    "Mixed selection did not take a copy of the recipe");
                shell.SelectCard(2,ModifierKeys.None);
                Check(shell.ActiveLocalPreset==recipe && !shell.LocalPresetModified && shell.Active.Red==4 &&
                    shell.Active.Exposure==-1 && shell.Active.Pair(4).R==8,"B did not inherit the local recipe and keep its EV");
                shell.SetPair(2,7);
                shell.SelectCard(0,ModifierKeys.None);
                Check(shell.Active.Red==4 && shell.Active.Blue==-1 && !shell.LocalPresetModified,
                    "Editing B rewrote A");
                shell.SelectCard(2,ModifierKeys.Shift);
                Setting(shell,"Резкость").SelectedIndex=8; // +3 on each RAF
                Check(shell.Active.Sharpness==3 && shell.LocalPresetModified && recipe.Sharpness==2,
                    "Group edit changed the library or skipped the active RAF");
                Check(profiles.Count==0 && Directory.GetFiles(roll).Length==5,"Cancelled export");
                Confirm(shell,false,true,2);
                TestSuite.Wait(()=>shell.Q<Button>("Connect").IsEnabled && list.Items.Count==7,"Batch outputs");
                Group(shell,"A.RAF","A.JPG","B.RAF");
                Check(shell.Q<TextBlock>("Filename").Text=="A.RAF" && profiles.SequenceEqual(new[]{4,2}) &&
                    exposure.SequenceEqual(new[]{667,-333}) && sharpness.SequenceEqual(new[]{30,30}),
                    "Batch ignored per-frame EV, white balance or group sharpness");
                Check(File.Exists(Path.Combine(roll,"A_1.jpg")) && File.Exists(Path.Combine(roll,"B.jpg")) &&
                    !File.Exists(Path.Combine(roll,"C.jpg")) && File.ReadAllBytes(Path.Combine(roll,"A.JPG")).SequenceEqual(jpeg),
                    "Batch scope or collision");
                var edits=new FrameEdits();
                TestSuite.Wait(()=>{var saved=edits.Read(b);return saved!=null && saved.Settings.Sharpness==3;},"B was not saved");
                var savedB=edits.Read(b);
                Check(savedB!=null && savedB.PresetId==recipe.LocalId && savedB.Settings.Blue==7 &&
                    savedB.Settings.Sharpness==3 && savedB.Settings.Exposure==-1 &&
                    !list.Items.Cast<Frame>().Where(f=>f!=a && f!=b).Any(f=>edits.Read(f)!=null),
                    "Batch changed an unselected RAF, JPEG or the wrong parameter");
                shell.Filter(1); Group(shell,"A.RAF"); shell.Filter(-1); Group(shell,"A.RAF");
                win.Close(); TestSuite.Pump(50);
                shell=new Shell(Store.LoadWorkspace(),open);
                win=shell.Win;
                win.ShowActivated=false; win.ShowInTaskbar=false;
                win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
                win.WindowState=WindowState.Normal; win.Width=1280; win.Height=840;
                win.Show();
                Press(shell,"Convert");
                shell.OpenFolder(roll,"B.RAF");
                list=shell.Q<ListBox>("Strip");
                TestSuite.Wait(()=>shell.Q<Image>("Picture").Source!=null,"Missing B after restart");
                Check(shell.ActiveLocalPreset!=null && shell.ActiveLocalPreset.LocalId==recipe.LocalId &&
                    shell.LocalPresetModified && shell.Active.Exposure==-1 && shell.Active.Red==2 && shell.Active.Blue==7 &&
                    shell.Active.Sharpness==3,"Lost individual adjustments after restart");
                int c=list.Items.IndexOf(list.Items.Cast<Frame>().Single(f=>f.Name=="C.RAF"));
                shell.SelectCard(c,ModifierKeys.None);
                TestSuite.Wait(()=>shell.Q<Image>("Picture").Source!=null,"Missing C after restart");
                Check(shell.ActiveLocalPreset==null && shell.Active.Red==Recipe.Shot,"Unselected C inherited group edits");
                shell.ApplyRecipe(new Recipe {WB=2,Red=-5,Blue=-1});
                Setting(shell,"Экспозиция, EV").SelectedIndex=10;
                profiles.Clear(); exposure.Clear();
                Confirm(shell,true,true,3);
                TestSuite.Wait(()=>shell.Q<Button>("Connect").IsEnabled && list.Items.Count==10,"Filtered export");
                Check(profiles.SequenceEqual(new[]{4,2,-5}) && exposure.SequenceEqual(new[]{667,-333,1000}),
                    "Filtered export replaced individual adjustments with the active frame");
                Group(shell,"C.RAF");
                int second=list.Items.IndexOf(list.Items.Cast<Frame>().Single(f=>f.Name=="B.RAF"));
                shell.SelectCard(second,ModifierKeys.Control);
                shell.SetPair(-3,-1);
                shell.SelectCard(second,ModifierKeys.None);
                Check(shell.Active.Red==-3 && shell.Active.Blue==7 && shell.Active.Exposure==-1,
                    "Editing only R replaced B or EV");
                shell.SetPair(0,0);
                int third=list.Items.IndexOf(list.Items.Cast<Frame>().Single(f=>f.Name=="C.RAF"));
                shell.SelectCard(third,ModifierKeys.Control);
                shell.SetPair(0,0,reset:true);
                shell.SelectCard(third,ModifierKeys.None);
                Check(shell.Active.Red==0 && shell.Active.Blue==0 && shell.Active.Exposure==3,
                    "Reset with an already neutral active photo failed to clear both axes in the group");
                Console.WriteLine("Selection OK: stable RAF focus, mixed groups, manual changes, independent EV, restart, selected and filtered exports.");
            }
            finally
            {
                win.Close(); TestSuite.Pump(100); Store.Root=prior;
                Directory.Delete(root,true);
            }
        }
    }
}
