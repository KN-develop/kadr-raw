using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace RawDesk
{
    internal static class StripHeightTests
    {
        static void Check(bool ok,string detail) { if(!ok) throw new Exception("Strip height: "+detail); }
        static Shell Open(Workspace state,string roll)
        {
            var shell=new Shell(state);
            var win=shell.Win;
            win.ShowActivated=false; win.ShowInTaskbar=false;
            win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
            win.WindowState=WindowState.Normal; win.Width=1344; win.Height=904;
            win.Show(); shell.OpenFolder(roll,state.LastFile);
            TestSuite.Wait(()=>shell.Q<ListBox>("Strip").Items.Count==12 && shell.Q<Image>("Picture").Source!=null,"Missing test roll");
            return shell;
        }
        static void Drag(Shell shell,double dy)
        {
            var grip=shell.Q<GridSplitter>("StripDivider");
            Check(grip.IsVisible && grip.IsEnabled && grip.ActualHeight>0,"Missing grip");
            var point=grip.TranslatePoint(new Point(grip.ActualWidth/2,grip.ActualHeight/2),shell.Win);
            var hit=shell.Win.InputHitTest(point) as DependencyObject;
            Check(hit==grip || (hit!=null && grip.IsAncestorOf(hit)),"Grip cannot receive pointer input");
            grip.RaiseEvent(new DragStartedEventArgs(0,0){RoutedEvent=Thumb.DragStartedEvent});
            grip.RaiseEvent(new DragDeltaEventArgs(0,dy){RoutedEvent=Thumb.DragDeltaEvent});
            shell.Win.UpdateLayout();
            grip.RaiseEvent(new DragCompletedEventArgs(0,dy,false){RoutedEvent=Thumb.DragCompletedEvent});
            shell.Win.UpdateLayout();
        }
        static double[] Measure(Shell shell)
        {
            var strip=shell.Q<ListBox>("Strip");
            shell.Win.UpdateLayout();
            TestSuite.Pump(40);
            TestSuite.Wait(()=>strip.IsVisible && strip.Items.Count>0 && ((Frame)strip.Items[0]).Small!=null,"Missing thumbnail");
            strip.UpdateLayout();
            var item=(ListBoxItem)strip.ItemContainerGenerator.ContainerFromIndex(0);
            var card=(Border)item.Template.FindName("card",item);
            var photo=(Image)item.Template.FindName("thumbnail",item);
            Check(photo.Source!=null && photo.IsVisible,"No image on first card");
            var box=card.TransformToAncestor(strip).TransformBounds(new Rect(card.RenderSize));
            var image=photo.TransformToAncestor(strip).TransformBounds(new Rect(photo.RenderSize));
            return new[]{shell.Q<Border>("StripFrame").ActualHeight,box.Width,box.Height,image.Width,image.Height};
        }
        static void Verify(Shell shell,double[] expected,string phase)
        {
            Check(Measure(shell).Zip(expected,(a,b)=>Math.Abs(a-b)<2).All(ok=>ok),"Size changed after "+phase);
        }
        internal static void Run()
        {
            string prior=Store.Root;
            string root=Path.GetFullPath(Path.Combine("build","strip-"+Guid.NewGuid().ToString("N")));
            string roll=Directory.CreateDirectory(Path.Combine(root,"Серия")).FullName;
            for(int i=1;i<=6;i++)
            {
                var jpeg=PreviewTests.Jpeg(i%2==1?1:6);
                string path=Path.Combine(roll,"DSCF"+i.ToString("0000"));
                File.WriteAllBytes(path+".RAF",PreviewTests.Raf(jpeg));
                File.WriteAllBytes(path+(i==1?"_1.JPG":".JPG"),jpeg);
            }
            Shell shell=null;
            Store.Root=root;
            try
            {
                shell=Open(new Workspace(),roll);
                shell.SelectCard(2,ModifierKeys.Control);
                var selection=shell.SelectedFrames();
                var before=Measure(shell);
                Drag(shell,-78);
                var large=Measure(shell);
                Check(large.Zip(before,(a,b)=>a>b+12).All(ok=>ok),"Dragging up did not enlarge the strip, cards and photos");
                Check(selection.Length==2 && shell.SelectedFrames().SequenceEqual(selection) && selection[1].IsCurrent,"Selection lost");
                TestSuite.Pump(120); TestSuite.Capture(shell,"strip-large");
                shell.Q<Button>("Convert").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Verify(shell,large,"switching modes");
                shell.Filter(1); shell.Win.UpdateLayout();
                Check(!shell.Q<GridSplitter>("StripDivider").IsVisible && !shell.Q<Border>("StripFrame").IsVisible,"Empty strip still visible");
                shell.Filter(-1); Verify(shell,large,"clearing filters");
                shell.Win.Close();
                shell=Open(Store.Read<Workspace>(Store.Settings),roll);
                Verify(shell,large,"restart");
                Drag(shell,110);
                Check(Measure(shell).Zip(large,(a,b)=>a<b-12).All(ok=>ok),"Dragging down did not shrink the thumbnails");
                TestSuite.Pump(120); TestSuite.Capture(shell,"strip-small");
                Drag(shell,-2000);
                var largest=Measure(shell);
                shell.Win.Height=700; TestSuite.Pump(60);
                shell.Win.Height=620; TestSuite.Pump(60);
                Check(Measure(shell)[0]<largest[0] && shell.Q<Grid>("ContentArea").ActualHeight>=269,
                    "Short window did not constrain the strip");
                var rootGrid=shell.Q<Grid>("Root");
                var status=shell.Q<Border>("StatusBar");
                Check(rootGrid.ActualHeight<=shell.Win.ActualHeight &&
                    status.TranslatePoint(new Point(),rootGrid).Y+status.ActualHeight<=rootGrid.ActualHeight+1,
                    "Strip pushed the status bar outside the window");
                shell.Win.Height=904; TestSuite.Pump(80);
                Verify(shell,largest,"restoring window height");
                Drag(shell,2000);
                var strip=shell.Q<ListBox>("Strip");
                shell.SelectCard(8,ModifierKeys.None);
                TestSuite.Pump(50);
                Drag(shell,-160);
                TestSuite.Pump(80);
                var active=(ListBoxItem)strip.ItemContainerGenerator.ContainerFromIndex(8);
                Check(active!=null && active.IsSelected && active.TranslatePoint(new Point(),strip).X<strip.ActualWidth,
                    "Current thumbnail scrolled out of view during enlargement");
                Console.WriteLine("Strip height OK: resizing, thumbnails, selection, modes, empty filter and restart.");
            }
            finally
            {
                if(shell!=null && shell.Win.IsVisible) shell.Win.Close();
                TestSuite.Pump(100); Store.Root=prior;
                Directory.Delete(root,true);
            }
        }
    }
}
