using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RawDesk
{
    internal static class ImageClipboardTests
    {
        sealed class MemoryClipboard : IImageClipboard
        {
            public IDataObject Data;
            public int Reads,Writes;
            public IDataObject Read() { Reads++; return Data; }
            public void Write(IDataObject data) { Writes++; Data=data; }
            public string[] Files { get { return (string[])Data.GetData(DataFormats.FileDrop,false); } }
        }

        static void Check(bool ok,string detail)
        {
            if(!ok) throw new Exception("Image clipboard: "+detail);
        }

        static ContextMenu RightClick(Shell shell,UIElement target)
        {
            var args=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Right)
                { RoutedEvent=Mouse.PreviewMouseUpEvent };
            target.RaiseEvent(args);
            Check(args.Handled && shell.correctionMenu!=null && shell.correctionMenu.IsOpen,"Missing menu");
            return shell.correctionMenu;
        }

        static void Click(ContextMenu menu,string name)
        {
            var item=menu.Items.OfType<MenuItem>().Single(i=>i.Name==name);
            Check(item.IsEnabled,"Disabled "+name);
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(!menu.IsOpen,"Menu left open");
        }

        internal static void Run()
        {
            string prior=Store.Root;
            var root=Directory.CreateDirectory(Path.Combine("build","clipboard-"+Guid.NewGuid().ToString("N")));
            Store.Root=root.FullName;
            Shell shell=null;
            try
            {
                var roll=root.CreateSubdirectory("roll").FullName;
                var empty=root.CreateSubdirectory("empty").FullName;
                var raw=Path.Combine(roll,"Пара.RAF");
                var jpg=Path.Combine(roll,"Пара.JPG");
                var other=Path.Combine(roll,"Фото.JPG");
                File.WriteAllBytes(jpg,PreviewTests.Jpeg(1));
                File.WriteAllBytes(raw,PreviewTests.Raf(File.ReadAllBytes(jpg)));
                File.WriteAllBytes(other,PreviewTests.Jpeg(6));
                CropStore.Save(raw,new Crop { Width=.5, Perspective=new Perspective { Vertical=8 } });
                var clipboard=new MemoryClipboard();
                shell=new Shell(new Workspace(),delegate { throw new Exception("Unexpected USB request"); })
                    { ImageClipboard=clipboard };
                var win=shell.Win;
                win.ShowActivated=false; win.ShowInTaskbar=false;
                win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
                win.WindowState=WindowState.Normal; win.Width=1344; win.Height=904;
                win.Show();
                var toolbar=shell.Q<Button>("PasteImages");
                var strip=shell.Q<ListBox>("Strip");
                var picture=shell.Q<Image>("Picture");
                Check(!toolbar.IsEnabled,"Paste without a destination");
                shell.OpenFolder(roll,Path.GetFileName(raw));
                TestSuite.Wait(()=>strip.Items.Count==3 && toolbar.IsEnabled && picture.Source!=null,"Clipboard test roll");
                var frames=strip.Items.Cast<Frame>().ToArray();
                shell.SelectCard(Array.FindIndex(frames,f=>f.FilePath==jpg),ModifierKeys.Control);
                TestSuite.Wait(()=>picture.Source!=null,"Selected photograph");
                var selection=shell.SelectedFrames();
                Check(selection.Length==2,"Pair selection");
                var menu=RightClick(shell,picture);
                Check(clipboard.Reads==0 && clipboard.Writes==0,"Menu queried clipboard");
                Click(menu,"CopyFiles");
                Check(clipboard.Files.SequenceEqual(new[]{raw,jpg}) &&
                    clipboard.Data.GetFormats(false).SequenceEqual(new[]{DataFormats.FileDrop}),"Expected only original files");

                strip.UpdateLayout();
                var card=(ListBoxItem)strip.ItemContainerGenerator.ContainerFromItem(frames.Single(f=>f.FilePath==other));
                Click(RightClick(shell,card),"CopyFiles");
                Check(clipboard.Files.SequenceEqual(new[]{other}) && selection.SequenceEqual(shell.SelectedFrames()),
                    "Off-selection copy changed selection or included other files");
                Check(!shell.FileShortcut(Key.C,ModifierKeys.None,false) && shell.FileShortcut(Key.C,ModifierKeys.Control,false)
                    && clipboard.Writes==3 && clipboard.Files.SequenceEqual(new[]{raw,jpg}),"Ctrl+C");
                shell.OpenFolder(empty,null);
                TestSuite.Wait(()=>shell.State.Folder==empty && strip.Items.Count==0 && toolbar.IsEnabled,"Empty destination");
                menu=RightClick(shell,shell.Q<StackPanel>("Landing"));
                Check(!menu.Items.Cast<MenuItem>().Single(i=>i.Name=="CopyFiles").IsEnabled && clipboard.Reads==0,
                    "Empty folder copy or premature clipboard read");
                Click(menu,"PasteFiles");
                TestSuite.Wait(()=>strip.Items.Count==2 && toolbar.IsEnabled,"Paste into empty folder");
                Check(File.ReadAllBytes(raw).SequenceEqual(File.ReadAllBytes(Path.Combine(empty,Path.GetFileName(raw)))) &&
                    File.ReadAllBytes(jpg).SequenceEqual(File.ReadAllBytes(Path.Combine(empty,Path.GetFileName(jpg)))) &&
                    Directory.GetFiles(empty).Length==2,"Paste re-rendered an original or created sidecars");
                Check(shell.FileShortcut(Key.V,ModifierKeys.Control,true) && clipboard.Reads==1,"Held Ctrl+V repeated");
                Check(shell.FileShortcut(Key.V,ModifierKeys.Control,false) && clipboard.Reads==2,"Ctrl+V");
                TestSuite.Wait(()=>strip.Items.Count==4 && toolbar.IsEnabled,"Duplicate paste");
                Check(File.Exists(Path.Combine(empty,"Пара_1.RAF")) && File.Exists(Path.Combine(empty,"Пара_1.JPG")),
                    "Name collision replaced originals");
                clipboard.Data=new DataObject(DataFormats.Text,other);
                toolbar.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(clipboard.Reads==3 && strip.Items.Count==4 && Directory.GetFiles(empty).Length==4,
                    "Text treated as a file");
                clipboard.Data=new DataObject(DataFormats.FileDrop,new[]{other,Path.Combine(roll,"missing.jpg")});
                toolbar.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                TestSuite.Wait(()=>strip.Items.Count==5 && toolbar.IsEnabled,"Mixed paste");
                Check((shell.Q<TextBlock>("Status").ToolTip as string??"").Contains("missing.jpg") &&
                    File.Exists(other) && File.Exists(Path.Combine(empty,Path.GetFileName(other))),"Missing partial failure or original");
                Console.WriteLine("File clipboard OK: original files, context menus, shortcuts, empty folder and partial failure.");
            }
            finally
            {
                if(shell!=null) shell.Win.Close();
                TestSuite.Pump(100);
                Store.Root=prior;
                TestSuite.DeleteTestDirectory(root.FullName);
            }
        }
    }
}
