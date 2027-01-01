using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace RawDesk
{
    internal static class PresetPickerTests
    {
        static void Require(bool ok,string message)
        {
            if(!ok) throw new Exception("Preset folders: "+message);
        }

        static void Click(Button button)
        {
            Require(button.IsEnabled,"Disabled button "+button.Content);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        static void NextDialog(Shell shell,Action<Panel> action)
        {
            shell.Win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate
            {
                var dialog=shell.Win.OwnedWindows.Cast<Window>().Single();
                try { action((Panel)dialog.Content); }
                finally { if(dialog.IsVisible) dialog.Close(); }
            }));
        }

        static Button Default(Panel p)
        {
            return p.Children.OfType<DockPanel>().Single().Children.OfType<Button>().Single(b=>b.IsDefault);
        }

        static void CheckChoice(Shell shell,Recipe expected)
        {
            var browse=(Button)LogicalTreeHelper.FindLogicalNode(shell.Q<StackPanel>("EditPane"),"BrowsePresets");
            Require(((string)browse.ToolTip).EndsWith(expected.DisplayPath),"Wrong recipe displayed in the editor");
            string settings=Store.Encode(shell.Active);
            NextDialog(shell,p=>
            {
                var tree=p.Children.OfType<TreeView>().Single();
                var selected=tree.SelectedItem as TreeViewItem;
                Require(selected!=null && selected.Tag==expected && selected.IsVisible,
                    "The picker did not open on the last applied recipe");
                double top=selected.TranslatePoint(new Point(),tree).Y;
                Require(top>=0 && top<tree.ActualHeight,"Remembered recipe was outside the visible tree");
                var search=p.Children.OfType<Grid>().Single().Children.OfType<TextBox>().Single();
                search.Text="unmatched";
                search.Text="";
                Require(((TreeViewItem)tree.SelectedItem).Tag==expected,"Clearing the search lost the selection");
            });
            Click(browse);
            Require(Store.Encode(shell.Active)==settings,"Opening or cancelling the picker edited the photo");
        }

        internal static void Check()
        {
            var before=Store.Root;
            string tempRoot=Path.GetFullPath(Path.Combine("build","folders-"+Guid.NewGuid().ToString("N")));
            Store.Root=tempRoot;
            var state=Store.LoadWorkspace();
            state.CheckRafOnOpen=false;
            var shell=new Shell(state);
            var win=shell.Win;
            try
            {
                var dir=Directory.CreateDirectory(Path.Combine(Store.Root,"roll")).FullName;
                File.WriteAllBytes(Path.Combine(dir,"1.RAF"),PreviewTests.Raf(PreviewTests.Jpeg(1)));
                File.Copy(Path.Combine(dir,"1.RAF"),Path.Combine(dir,"2.RAF"));
                File.Copy(Path.Combine(dir,"1.RAF"),Path.Combine(dir,"3.RAF"));
                var first=Path.Combine(dir,"first.kadr");
                var second=Path.Combine(dir,"second.kadr");
                Store.Save(first,new PresetFile {Format="KADR/1",Preset=new Recipe {Name="Утро", WB=2, Red=1}});
                Store.Save(second,new PresetFile {Format="KADR/1",Preset=new Recipe {Name="Утро", Folder="Портреты/Лето", WB=2, Red=3, Notes="ISO 640"}});
                win.ShowInTaskbar=false; win.ShowActivated=false;
                win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
                win.WindowState=WindowState.Normal; win.Show();
                // Enter the editor before the startup callback so this test never opens USB.
                Click(shell.Q<Button>("Convert"));
                shell.First(new[]{dir});
                TestSuite.Wait(()=>shell.Q<Image>("Picture").Source!=null,"Missing test frame");
                var actions=shell.Q<StackPanel>("EditPane").Children.OfType<DockPanel>()
                    .SelectMany(p=>p.Children.OfType<Button>()).ToArray();
                var browse=actions.Single(b=>b.Name=="BrowsePresets");
                Require(state.Presets.Count==0 && !browse.IsVisible && !File.Exists(Store.Library),"unsolicited first-run recipes");
                Require(actions.Single(b=>(b.Content as string)=="Импорт").IsEnabled &&
                        actions.Single(b=>(b.Content as string)=="Сохранить как…").IsEnabled,"empty library actions unavailable");
                string original=Store.Encode(shell.Active);
                shell.ImportPresets(new[]{first,second});
                Require(browse.IsVisible && Store.LoadWorkspace().Presets.Count==2,"manual import");
                Require(Store.Encode(shell.Active)==original,"import applied a recipe automatically");
                NextDialog(shell,p=>
                {
                    var tree=p.Children.OfType<TreeView>().Single();
                    var target=tree.Items.OfType<TreeViewItem>().Single(t=>t.Tag==state.Presets[0]);
                    target.IsSelected=true;
                });
                Click(browse);
                Require(shell.ActiveLocalPreset==state.Presets[0] && shell.Active.Red==1,
                    "Selecting a leaf did not apply it immediately");
                shell.SelectCard(1,ModifierKeys.None);
                TestSuite.Wait(()=>shell.Q<Image>("Picture").Source!=null,"Missing second RAF");
                Require(shell.ActiveLocalPreset==null,"Selecting an unedited photo applied the remembered recipe");
                NextDialog(shell,p=>
                {
                    var search=p.Children.OfType<Grid>().Single().Children.OfType<TextBox>().Single();
                    var tree=p.Children.OfType<TreeView>().Single();
                    Require(tree.Items.Count==2,"folder and root leaf");
                    search.Text="nothing here";
                    Require(tree.Items.Count==0 && !Default(p).IsEnabled,"empty search retains a choice");
                    search.Text="лето утро";
                    Require(shell.ActiveLocalPreset==null,"Searching applied the first result");
                    var group=(TreeViewItem)tree.Items[0];
                    var sub=(TreeViewItem)group.Items[0];
                    Require(group.IsExpanded && sub.IsExpanded && sub.Items.Count==1,"nested search results");
                    Require(((TreeViewItem)tree.SelectedItem).Tag==state.Presets[1],"search selected wrong leaf");
                    Require(p.Children.OfType<TextBlock>().Any(t=>t.Text=="ISO 640" && t.IsVisible),"missing notes");
                    Require(p.Children.OfType<TextBlock>().Any(t=>t.Text.Contains("R +3") && t.Text.Contains("B 0")),"missing WB preview");
                    Click(Default(p));
                });
                Click(browse);
                Require(shell.Active.Red==3 && shell.Active.Folder==state.Presets[1].Folder &&
                    shell.Active!=state.Presets[1],"expected a private copy of the nested recipe on the RAF");
                shell.SelectCard(0,ModifierKeys.None);
                CheckChoice(shell,state.Presets[1]);
                Require(state.LastPresetId==state.Presets[1].LocalId,"Explicit selection was not remembered");
                Require(shell.ActiveLocalPreset==state.Presets[0] && shell.Active.Red==1,
                    "Remembering a recipe replaced another RAF's source");
                shell.SelectCard(1,ModifierKeys.None);
                NextDialog(shell,p=>
                {
                    p.Children.OfType<Grid>().Single().Children.OfType<TextBox>().Single().Text=" Мои / Плёнка / Цвет ";
                    Click(Default(p));
                });
                Click(actions.Single(b=>(b.Content as string)=="Сохранить как…"));
                Require(state.Presets.Count==3 && state.Presets[2].Folder=="Мои/Плёнка/Цвет","save in new folder");
                Require(shell.ActiveLocalPreset==state.Presets[2] && !shell.LocalPresetModified,
                    "Save as did not select the new recipe");
                shell.SetPair(-5,2);
                var id=shell.ActiveLocalPreset.LocalId;
                NextDialog(shell,p=>
                {
                    NextDialog(shell,edit=>
                    {
                        var folder=edit.Children.OfType<Grid>().Single().Children.OfType<TextBox>().Single();
                        folder.Text="";
                        Require(!Default(edit).IsEnabled,"move onto existing preset");
                        edit.Children.OfType<TextBox>().Single().Text="Личный";
                        var tree=edit.Children.OfType<TreeView>().Single();
                        var root=(TreeViewItem)tree.Items[0];
                        root.Items.OfType<TreeViewItem>().Single(i=>(string)i.Tag=="Мои").IsSelected=true;
                        Require(folder.Text=="Мои","choose existing folder");
                        Click(Default(edit));
                    });
                    Click(p.Children.OfType<Button>().Single(b=>(b.Content as string)=="Переименовать или переместить…"));
                });
                Click(actions.Single(b=>(b.Content as string)=="•••"));
                var saved=Store.LoadWorkspace();
                Require(saved.FindPreset("Мои","Личный").Red==3 && saved.FindPreset("","Утро").Red==1 &&
                    saved.FindPreset("Мои/Плёнка/Цвет","Утро")==null,"move changed wrong preset");
                Require(shell.Active.Name=="Личный" && shell.Active.Folder=="Мои" && shell.Active.Red==-5 &&
                    shell.ActiveLocalPreset.LocalId==id && shell.LocalPresetModified &&
                    saved.PresetById(id).Name=="Личный","moving a recipe lost its modified frame or link");
                for(int i=0;i<32;i++) state.Add(new Recipe {Folder="Archive",Name="Other "+i});
                Store.SaveWorkspace(state,true);
                shell.SelectCard(0,ModifierKeys.None);
                win.Close();
                state=Store.LoadWorkspace();
                shell=new Shell(state);
                win=shell.Win;
                win.ShowInTaskbar=false; win.ShowActivated=false;
                win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
                win.WindowState=WindowState.Normal; win.Show();
                Click(shell.Q<Button>("Convert"));
                shell.First(new string[0]);
                TestSuite.Wait(()=>shell.Q<Image>("Picture").Source!=null,"Missing restored photo");
                Require(shell.ActiveLocalPreset==state.Presets[0] && state.LastPresetId==id,"Lost frame or library choice on restart");
                CheckChoice(shell,state.PresetById(id));
                shell.SelectCard(2,ModifierKeys.None);
                TestSuite.Wait(()=>shell.Q<Image>("Picture").Source!=null,"Missing unedited photo");
                CheckChoice(shell,state.PresetById(id));
                Require(shell.ActiveLocalPreset==null && Store.Encode(shell.Active)==original,"Remembered recipe applied itself");
                var load=shell.Q<StackPanel>("EditPane").Children.OfType<DockPanel>()
                    .SelectMany(p=>p.Children.OfType<Button>()).Single(b=>(b.Content as string)=="Загрузить");
                Click(load);
                Require(shell.ActiveLocalPreset==state.PresetById(id) && shell.Active.Red==3,"Load used the wrong recipe");
                Console.WriteLine("Preset folders OK: nested search, notes, save, move, collision and reload.");
            }
            finally
            {
                win.Close();
                Store.Root=before;
                TestSuite.DeleteTestDirectory(tempRoot);
            }
        }
    }
}
