using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        TreeView folderTree;
        TreeViewItem activeFolder;
        readonly Dictionary<TreeViewItem,Task> branches=new Dictionary<TreeViewItem,Task>();
        bool syncingTree;
        int treeRequest;

        void SetFolderPanel()
        {
            folderTree=Q<TreeView>("FolderTree");
            Click("ToggleFolders",delegate
            {
                State.FoldersCollapsed=!State.FoldersCollapsed;
                UpdatePanels();
                Dirty();
            });
            Click("RefreshFolders",ReloadFolders);
            folderTree.AddHandler(Button.ClickEvent,new RoutedEventHandler(FolderClick));
            folderTree.SelectedItemChanged+=delegate
            {
                var item=folderTree.SelectedItem as TreeViewItem;
                if(syncingTree || item==null || item.Tag==null) return;
                OpenFolder((string)item.Tag,null);
            };
            ReloadFolders();
        }

        void UpdateFolderPanel()
        {
            bool collapsed=State.FoldersCollapsed;
            Show("FolderPanel",!edit && !Editing && !fullscreen);
            Show("FolderTree",!collapsed);
            Show("FolderTitle",!collapsed);
            Show("RefreshFolders",!collapsed);
            T("FolderArrow").Text=collapsed?"\uE76C":"\uE76B";
            B("ToggleFolders").ToolTip=collapsed?L.T("Показать папки и фильтры"):L.T("Свернуть папки и фильтры");
            if(!edit && !Editing && !collapsed && !fullscreen) SyncFolderTree();
        }

        void FolderClick(object sender,RoutedEventArgs e)
        {
            var button=e.OriginalSource as Button;
            var item=button==null?null:button.TemplatedParent as TreeViewItem;
            if(item==null || item.Tag==null) return;
            e.Handled=true;
            if(button.Name=="openFolder")
            {
                if(item.IsSelected) item.IsExpanded=true;
                else item.IsSelected=true;
                return;
            }
            // WPF can promote the selection to a collapsing ancestor. Browsing
            // the branches should never replace the photos in the filmstrip.
            syncingTree=true;
            try
            {
                bool selected=item.IsSelected;
                item.IsExpanded=!item.IsExpanded;
                if(!selected && item.IsSelected) item.IsSelected=false;
                if(item.IsExpanded && activeFolder!=null && activeFolder.IsDescendantOf(item))
                    activeFolder.IsSelected=true;
            }
            finally { syncingTree=false; }
        }
        TreeViewItem FolderNode(string path)
        {
            var dir=new DirectoryInfo(path);
            var item=new TreeViewItem { Tag=dir.FullName, Header=dir.Name };
            item.Items.Add(L.T("Загрузка…"));
            item.Expanded+=delegate(object sender,RoutedEventArgs e)
            {
                if(e.OriginalSource==item) ExpandBranch(item);
            };
            return item;
        }
        Task ExpandBranch(TreeViewItem item)
        {
            Task task;
            if(!branches.TryGetValue(item,out task))
            {
                task=ReadBranch(item);
                branches.Add(item,task);
            }
            return task;
        }
        async Task ReadBranch(TreeViewItem item)
        {
            string path=(string)item.Tag;
            try
            {
                // Only enumerate the immediate children of expanded folders.
                var children=await Task.Run(()=>new DirectoryInfo(path).EnumerateDirectories()
                    .Where(d=>(d.Attributes&(FileAttributes.Hidden|FileAttributes.System))==0)
                    .OrderBy(d=>d.Name,StringComparer.CurrentCultureIgnoreCase).Select(d=>d.FullName).ToArray());
                if(item.Parent==null) return;
                item.Items.Clear();
                foreach(string child in children) item.Items.Add(FolderNode(child));
            }
            catch(Exception e)
            {
                item.Items.Clear();
                item.Items.Add(new TreeViewItem { Header=L.T("Папка недоступна"), ToolTip=e.Message, IsEnabled=false });
            }
        }
        internal static string DriveHeader(string root,string label)
        {
            return string.IsNullOrWhiteSpace(label) ? root : root.TrimEnd('\\')+"  "+label;
        }

        void AddDrive(string root)
        {
            var item=FolderNode(root);
            folderTree.Items.Add(item);
            // A disconnected network drive can take a long time to answer. Show
            // all roots immediately and update their captions independently.
            Task.Run(delegate
            {
                string label;
                try { label=new DriveInfo(root).VolumeLabel; }
                catch(IOException) { return; }
                catch(UnauthorizedAccessException) { return; }
                catch(System.Security.SecurityException) { return; }
                item.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if(item.Parent==folderTree) item.Header=DriveHeader(root,label);
                }));
            });
        }

        void ReloadFolders()
        {
            branches.Clear();
            activeFolder=null;
            folderTree.Items.Clear();
            try
            {
                foreach(string drive in Directory.GetLogicalDrives()) AddDrive(drive);
            }
            catch(IOException e) { Note(e.Message); }
            SyncFolderTree();
        }

        // A folder may also be opened from the system picker, a dropped file,
        // or the last session. Follow its ancestors without navigating again.
        async void SyncFolderTree()
        {
            int request=++treeRequest;
            if(!Win.IsLoaded || edit || Editing || fullscreen || State.FoldersCollapsed || string.IsNullOrEmpty(State.Folder)) return;
            var path=new Stack<string>();
            for(var dir=new DirectoryInfo(State.Folder);dir!=null;dir=dir.Parent) path.Push(dir.FullName);
            ItemsControl parent=folderTree;
            while(path.Count>0)
            {
                string part=path.Pop();
                var item=parent.Items.OfType<TreeViewItem>().FirstOrDefault(n=>
                    string.Equals(n.Tag as string,part,StringComparison.OrdinalIgnoreCase));
                if(item==null)
                {
                    // A network share, a hidden folder or a newly created directory.
                    item=FolderNode(part);
                    parent.Items.Add(item);
                }
                item.IsExpanded=true;
                await ExpandBranch(item);
                if(request!=treeRequest) return;
                parent=item;
            }
            activeFolder=(TreeViewItem)parent;
            syncingTree=true;
            try { activeFolder.IsSelected=true; }
            finally { syncingTree=false; }
            // Wait for layout before revealing the header and the first few subfolders.
            await Dispatcher.Yield(DispatcherPriority.Loaded);
            if(request!=treeRequest || !folderTree.IsVisible || folderTree.ActualHeight<18) return;
            activeFolder.BringIntoView(new Rect(0,0,Math.Min(170,activeFolder.ActualWidth),
                Math.Min(135,Math.Min(activeFolder.ActualHeight,folderTree.ActualHeight-18))));
        }
    }
}
