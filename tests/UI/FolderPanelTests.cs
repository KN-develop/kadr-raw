using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace RawDesk
{
    internal static class FolderPanelTests
    {
        static void Check(bool ok,string detail) { if(!ok) throw new Exception("Folders: "+detail); }
        static void Press(Shell shell,string name)
        {
            var button=shell.Q<Button>(name);
            Check(button.IsEnabled && button.IsVisible,"Unavailable button "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            shell.Win.UpdateLayout();
        }
        static TreeViewItem Find(ItemsControl parent,string path)
        {
            foreach(var item in parent.Items.OfType<TreeViewItem>())
            {
                if(string.Equals(item.Tag as string,path,StringComparison.OrdinalIgnoreCase)) return item;
                if(!item.IsExpanded) continue;
                var match=Find(item,path);
                if(match!=null) return match;
            }
            return null;
        }
        static void WaitForFolder(Shell shell,string path,params string[] files)
        {
            var tree=shell.Q<TreeView>("FolderTree");
            var strip=shell.Q<ListBox>("Strip");
            TestSuite.Wait(()=>shell.State.Folder==path && tree.SelectedItem!=null && tree.SelectedItem==Find(tree,path) &&
                strip.Items.Cast<Frame>().Select(f=>f.Name).SequenceEqual(files),"Tree and filmstrip out of sync for "+path);
        }
        static void CheckDrive(TreeView tree,string path)
        {
            string root=Path.GetPathRoot(path);
            if(root.StartsWith(@"\\")) return;
            var drive=new DriveInfo(root);
            if(drive.DriveType!=DriveType.Fixed) return;
            var item=Find(tree,root);
            Check(item!=null,"Missing drive root "+root);
            string expected=Shell.DriveHeader(root,drive.VolumeLabel);
            TestSuite.Wait(()=>(string)item.Header==expected,"Wrong drive caption for "+root);
            Check((string)item.Tag==root && (string)Find(tree,path).Header==Path.GetFileName(path),
                "Volume label changed a folder name or navigation path");
        }
        static void ClickRow(TreeView tree,string path,string button)
        {
            var item=Find(tree,path);
            item.BringIntoView();
            TestSuite.Pump(80);
            Check(item.Template!=null,"Missing template for "+path);
            var part=(Button)item.Template.FindName(button,item);
            Check(part.IsVisible,"Folder row not available");
            part.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        static void Resize(Shell shell,GridSplitter divider)
        {
            var body=shell.Q<Grid>("LeftPanel");
            var rows=body.RowDefinitions;
            double before=rows[0].ActualHeight, bottom=rows[2].ActualHeight;
            divider.RaiseEvent(new DragStartedEventArgs(0,0){RoutedEvent=Thumb.DragStartedEvent});
            divider.RaiseEvent(new DragDeltaEventArgs(0,32){RoutedEvent=Thumb.DragDeltaEvent});
            body.UpdateLayout();
            divider.RaiseEvent(new DragCompletedEventArgs(0,32,false){RoutedEvent=Thumb.DragCompletedEvent});
            Check(rows[0].ActualHeight>before+28 && rows[2].ActualHeight<bottom-28,"Divider did not resize both tools");
            TestSuite.Pump(450);
            Check(Math.Abs(Store.Read<Workspace>(Store.Settings).FolderShare-rows[0].ActualHeight/
                (rows[0].ActualHeight+rows[2].ActualHeight))<0.005,"Folder panel height not saved");
        }
        internal static void Run()
        {
            Check(Shell.DriveHeader(@"D:\","Мои фото")=="D:  Мои фото","Missing volume label");
            Check(Shell.DriveHeader(@"E:\","")==@"E:\" && Shell.DriveHeader(@"E:\","   ")==@"E:\",
                "Unlabelled drive should keep its path");
            string prior=Store.Root;
            string root=Path.GetFullPath(Path.Combine("build","tree-"+Guid.NewGuid().ToString("N")));
            string roll=Directory.CreateDirectory(Path.Combine(root,"Прогулка")).FullName;
            string evening=Directory.CreateDirectory(Path.Combine(roll,"Вечер")).FullName;
            string empty=Directory.CreateDirectory(Path.Combine(evening,"Портреты")).FullName;
            Directory.CreateDirectory(Path.Combine(roll,"Утро"));
            var jpeg=PreviewTests.Jpeg(1);
            File.WriteAllBytes(Path.Combine(roll,"DSCF0001.RAF"),PreviewTests.Raf(jpeg));
            File.WriteAllBytes(Path.Combine(roll,"DSCF0001_1.JPG"),jpeg);
            File.WriteAllBytes(Path.Combine(evening,"DSCF0002.JPG"),jpeg);
            Store.Root=root;
            var shell=new Shell(new Workspace());
            var win=shell.Win;
            try
            {
                win.ShowActivated=false; win.ShowInTaskbar=false;
                win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
                win.WindowState=WindowState.Normal; win.Width=1344; win.Height=904;
                win.Show();
                var panel=shell.Q<Border>("FolderPanel");
                var sidebar=shell.Q<Grid>("LeftPanel");
                var tree=shell.Q<TreeView>("FolderTree");
                var filters=shell.Q<StackPanel>("Filters");
                var divider=shell.Q<GridSplitter>("FolderDivider");
                shell.OpenFolder(roll,"DSCF0001_1.JPG");
                WaitForFolder(shell,roll,"DSCF0001.RAF","DSCF0001_1.JPG");
                CheckDrive(tree,roll);
                TestSuite.Wait(()=>Find(tree,evening)!=null,"Missing child folder");
                Check(panel.IsVisible && tree.IsVisible && filters.IsVisible && sidebar.IsAncestorOf(filters) &&
                    divider.IsVisible,"Missing folder tree, filters or divider in culling");
                ClickRow(tree,evening,"expandFolder");
                TestSuite.Wait(()=>Find(tree,empty)!=null,"Expanding a branch did not load subfolders");
                Check(tree.SelectedItem==Find(tree,roll) && shell.State.Folder==roll &&
                    shell.SelectedFrames().Single().Name=="DSCF0001_1.JPG","Expanding a branch changed the active photo");

                ClickRow(tree,evening,"openFolder");
                WaitForFolder(shell,evening,"DSCF0002.JPG");
                TestSuite.Wait(()=>Find(tree,empty)!=null,"Missing nested folder after navigation");
                Find(tree,empty).IsSelected=true;
                WaitForFolder(shell,empty);
                Check(!shell.Q<Button>("DeletePhoto").IsEnabled && tree.IsVisible,"Empty folder navigation");
                ClickRow(tree,evening,"expandFolder");
                TestSuite.Pump(60);
                Check(!Find(tree,evening).IsExpanded && shell.State.Folder==empty,"Collapsing a parent changed folders");
                ClickRow(tree,evening,"expandFolder");
                WaitForFolder(shell,empty);
                Find(tree,roll).IsSelected=true;
                WaitForFolder(shell,roll,"DSCF0001.RAF","DSCF0001_1.JPG");

                string added=Directory.CreateDirectory(Path.Combine(roll,"Печать")).FullName;
                Press(shell,"RefreshFolders");
                TestSuite.Wait(()=>Find(tree,added)!=null && shell.Q<Image>("Picture").Source!=null,"Missing new folder after refresh");
                WaitForFolder(shell,roll,"DSCF0001.RAF","DSCF0001_1.JPG");
                CheckDrive(tree,roll);
                Resize(shell,divider);
                TestSuite.Wait(()=>shell.Q<ListBox>("Strip").Items.Cast<Frame>().All(f=>f.Small!=null),"Folder strip thumbnails");
                TestSuite.Capture(shell,"folders");
                var active=(TreeViewItem)tree.SelectedItem;
                var y=active.TranslatePoint(new Point(),tree).Y;
                Check(active.IsVisible && y>=-1 && y+26<=tree.ActualHeight,"Current folder outside tree viewport at "+y);
                double expanded=panel.ActualWidth;
                Press(shell,"ToggleFolders");
                Check(shell.State.FoldersCollapsed && !tree.IsVisible && panel.ActualWidth<expanded &&
                    filters.IsVisible && shell.Q<Border>("Toolbar").IsAncestorOf(filters),"Failed to collapse folders");
                Press(shell,"ToggleFolders");
                Check(!shell.State.FoldersCollapsed && tree.IsVisible,"Failed to expand folders");
                Press(shell,"Convert");
                var info=shell.Q<Border>("InfoPanel");
                Check(!panel.IsVisible && info.IsVisible && filters.IsVisible && sidebar.IsAncestorOf(filters) &&
                    filters.TranslatePoint(new Point(),sidebar).Y>=info.ActualHeight,"Filters below conversion info");
                Press(shell,"FilterJpeg");
                WaitForFolder(shell,roll,"DSCF0001_1.JPG");
                Press(shell,"ToggleInfo");
                Check(shell.Q<Border>("Toolbar").IsAncestorOf(filters) && filters.IsVisible,"No filters with info collapsed");
                Press(shell,"ToggleInfo");
                Check(sidebar.IsAncestorOf(filters) && filters.IsVisible,"Filters not restored with info");
                Press(shell,"Cull");
                Check(tree.IsVisible && filters.IsVisible && sidebar.IsAncestorOf(filters),"Culling layout not restored");
                WaitForFolder(shell,roll,"DSCF0001_1.JPG");
                Press(shell,"FilterAll");
                WaitForFolder(shell,roll,"DSCF0001.RAF","DSCF0001_1.JPG");
                Console.WriteLine("Folders OK: volume labels, path sync, expansion, selection, empty folder, refresh, collapse, filters and modes.");
            }
            finally
            {
                win.Close(); TestSuite.Pump(100); Store.Root=prior;
                Directory.Delete(root,true);
            }
        }
    }
}
