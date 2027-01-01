using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace RawDesk
{
    internal static class ImageSaveTests
    {
        static void Check(bool success,string detail)
        {
            if(!success) throw new Exception("Save image UI: "+detail);
        }

        static void Press(Shell shell,string name)
        {
            var button=shell.Q<Button>(name);
            Check(button.IsVisible && button.IsEnabled,"Missing action "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            shell.Win.UpdateLayout();
        }

        static Frame Picture(Shell shell,string name,int width,int height,bool pending)
        {
            var strip=shell.Q<ListBox>("Strip");
            TestSuite.Wait(delegate
            {
                var image=shell.Q<Image>("Picture").Source as BitmapSource;
                var current=strip.SelectedItem as Frame;
                return image!=null && current!=null && current.Name==name && image.PixelWidth==width &&
                    image.PixelHeight==height && shell.Q<Button>("SaveImage").IsVisible==pending &&
                    current.HasImageDraft==pending;
            },"Expected "+name+" "+width+" × "+height+" pending="+pending);
            return (Frame)strip.SelectedItem;
        }

        internal static void Save(Shell shell,string action,string filename,bool mayReplace)
        {
            bool shown=false;
            string error=null;
            var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(30) };
            timer.Tick+=delegate
            {
                var dialog=shell.Win.OwnedWindows.Cast<Window>().FirstOrDefault(w=>w.IsVisible && w.Name=="SaveImageDialog");
                if(dialog==null) return;
                var panel=(StackPanel)dialog.Content;
                if(shown)
                {
                    if(panel.Children.OfType<ProgressBar>().Single().IsVisible) return;
                    error=panel.Children.OfType<TextBlock>().Last().Text;
                    dialog.Close();
                    return;
                }
                shown=true;
                var copy=(Button)LogicalTreeHelper.FindLogicalNode(panel,"SaveImageCopy");
                var replace=(Button)LogicalTreeHelper.FindLogicalNode(panel,"ReplaceImage");
                var target=(TextBlock)LogicalTreeHelper.FindLogicalNode(panel,"CopyFilename");
                Check(copy.IsDefault && !replace.IsDefault && replace.IsVisible==mayReplace &&
                    replace.IsEnabled==mayReplace && target.Text==filename,"Unsafe choice or suggested name");
                TestSuite.CaptureDialog(dialog,mayReplace?"save-image-choice":"save-raw-copy");
                ((Button)LogicalTreeHelper.FindLogicalNode(panel,action)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };
            timer.Start();
            try
            {
                Press(shell,"SaveImage");
                TestSuite.Wait(()=>shown && shell.Win.OwnedWindows.Count==0,"Image save dialog");
                Check(error==null,"Write error "+error);
            }
            finally { timer.Stop(); }
        }
        internal static void Run()
        {
            string prior=Store.Root;
            Store.Root=Path.GetFullPath(Path.Combine("build","image-ui-"+Guid.NewGuid().ToString("N")));
            string roll=Directory.CreateDirectory(Path.Combine(Store.Root,"Roll")).FullName;
            var shell=new Shell(new Workspace { CheckRafOnOpen=false },delegate {throw new Exception("Unexpected USB");});
            try
            {
                var original=PerspectiveWorkflowTests.Facade();
                var preview=RawPreviewTests.Sample(".NEF");
                string path=Path.Combine(roll,"Дом.JPG"),nefp=Path.Combine(roll,"Tower.NEF");
                string taken=Path.Combine(roll,"Дом-1.JPG");
                File.WriteAllBytes(path,original);
                File.WriteAllBytes(taken,PreviewTests.Jpeg(1));
                File.WriteAllBytes(nefp,preview);
                var win=shell.Win;
                win.ShowActivated=false; win.ShowInTaskbar=false;
                win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
                win.WindowState=WindowState.Normal; win.Width=1360; win.Height=920;
                win.Show(); shell.OpenFolder(roll,"Дом.JPG");
                var source=Picture(shell,"Дом.JPG",1200,800,false);
                Press(shell,"CropButton");
                shell.Q<ComboBox>("CropAspect").SelectedIndex=2;
                Press(shell,"PerspectiveTab");
                shell.Q<Slider>("PerspectiveVertical").Value=32;
                Press(shell,"CropApply");
                Picture(shell,"Дом.JPG",800,800,true);
                TestSuite.Wait(()=>source.Small!=null && source.Small.PixelHeight==source.Small.PixelWidth,"Edited thumbnail");
                Check(File.ReadAllBytes(path).SequenceEqual(original) && Directory.GetFiles(roll).Length==3,
                    "Apply touched the originals");
                TestSuite.Capture(shell,"image-edit-cull");
                Save(shell,"CancelImageSave","Дом-2.JPG",true);
                Check(File.ReadAllBytes(path).SequenceEqual(original) && !File.Exists(Path.Combine(roll,"Дом-2.JPG")) &&
                    CropStore.Read(source).Perspective.Vertical==32,"Cancel wrote a file or lost draft");
                shell.OpenFolder(roll,"Дом.JPG");
                TestSuite.Wait(()=>shell.Q<ListBox>("Strip").SelectedItem!=source,"Reopened roll");
                source=Picture(shell,"Дом.JPG",800,800,true);
                Save(shell,"SaveImageCopy","Дом-2.JPG",true);
                Picture(shell,"Дом-2.JPG",800,800,false);
                Check(File.ReadAllBytes(path).SequenceEqual(original) && Preview.Decode(taken,0).PixelWidth==96 &&
                    CropStore.Read(source).IsEmpty && Directory.GetFiles(roll).Length==4,"Copy or restored source");

                var list=shell.Q<ListBox>("Strip");
                shell.SelectCard(list.Items.IndexOf(source),ModifierKeys.None);
                Picture(shell,"Дом.JPG",1200,800,false);
                shell.Mark(3);
                Press(shell,"Convert");
                Press(shell,"PerspectiveButton");
                shell.Q<Slider>("PerspectiveHorizontal").Value=20;
                Press(shell,"CropApply");
                Picture(shell,"Дом.JPG",1200,800,true);
                Press(shell,"RevertImage");
                Picture(shell,"Дом.JPG",1200,800,false);
                Check(File.ReadAllBytes(path).SequenceEqual(original),"Discard changed original");
                Press(shell,"CropButton"); Press(shell,"CropRight"); Press(shell,"CropApply");
                Picture(shell,"Дом.JPG",800,1200,true);
                TestSuite.Capture(shell,"image-edit-develop");
                Save(shell,"ReplaceImage","Дом-3.JPG",true);
                var saved=Picture(shell,"Дом.JPG",800,1200,false);
                Check(saved==source && saved.Label==3 && saved.Length==new FileInfo(path).Length &&
                    !File.ReadAllBytes(path).SequenceEqual(original) && Preview.Decode(path,0).PixelWidth==800 &&
                    CropStore.Read(saved).IsEmpty && Directory.GetFiles(roll).Length==4,"Replacement or stale edit");
                Press(shell,"Cull");
                shell.SelectCard(list.Items.IndexOf(list.Items.Cast<Frame>().Single(f=>f.FilePath==nefp)),ModifierKeys.None);
                Picture(shell,"Tower.NEF",64,96,false);
                Press(shell,"CropButton"); shell.Q<ComboBox>("CropAspect").SelectedIndex=2; Press(shell,"CropApply");
                Picture(shell,"Tower.NEF",64,64,true);
                Save(shell,"SaveImageCopy","Tower-1.jpg",false);
                Picture(shell,"Tower-1.jpg",64,64,false);
                Check(File.ReadAllBytes(nefp).SequenceEqual(preview),"RAW was modified");
                Console.WriteLine("Image save UI OK: cull, develop, persistent drafts, cancel, discard, numbered copy, replace and preview-only RAW.");
            }
            finally
            {
                shell.Win.Close(); TestSuite.Pump(100);
                string root=Store.Root; Store.Root=prior;
                TestSuite.DeleteTestDirectory(root);
            }
        }
    }
}
