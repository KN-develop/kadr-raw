using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace RawDesk
{
    internal static class PanelWidthTests
    {
        static void Check(bool ok,string detail) { if(!ok) throw new Exception("Panel width: "+detail); }
        static Shell Open(Workspace state)
        {
            var shell=new Shell(state);
            var win=shell.Win;
            win.ShowActivated=false; win.ShowInTaskbar=false;
            win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
            win.WindowState=WindowState.Normal; win.Width=1440; win.Height=900;
            win.Show(); win.UpdateLayout();
            SetWidth(shell,1440);
            return shell;
        }
        static void SetWidth(Shell shell,double width)
        {
            // Some Windows runners cap the native window at the virtual desktop width.
            // Exercise the same logical layout and hit-test both real splitters there.
            shell.Win.Width=width;
            shell.Win.UpdateLayout();
            var root=shell.Q<Grid>("Root");
            double contentWidth=width-16;
            double scale=Math.Min(1,(shell.Win.ActualWidth-32)/contentWidth);
            root.Width=contentWidth;
            root.LayoutTransform=new ScaleTransform(scale,scale);
            shell.Win.UpdateLayout();
        }
        static void Press(Shell shell,string name)
        {
            shell.Q<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            shell.Win.UpdateLayout();
        }
        static void Drag(Shell shell,string name,double dx)
        {
            var grip=shell.Q<GridSplitter>(name);
            Check(grip.IsVisible && grip.IsEnabled && grip.ActualWidth>0,"Unavailable "+name);
            var point=grip.TranslatePoint(new Point(grip.ActualWidth/2,grip.ActualHeight/2),shell.Win);
            var hit=shell.Win.InputHitTest(point) as DependencyObject;
            Check(hit==grip || (hit!=null && grip.IsAncestorOf(hit)),"Splitter does not receive pointer input");
            grip.RaiseEvent(new DragStartedEventArgs(0,0){RoutedEvent=Thumb.DragStartedEvent});
            grip.RaiseEvent(new DragDeltaEventArgs(dx,0){RoutedEvent=Thumb.DragDeltaEvent});
            shell.Win.UpdateLayout();
            grip.RaiseEvent(new DragCompletedEventArgs(dx,0,false){RoutedEvent=Thumb.DragCompletedEvent});
            shell.Win.UpdateLayout();
        }
        static double Width(Shell shell,string name) { return shell.Q<Border>(name).ActualWidth; }
        static void CheckPreviewBar(Shell shell,bool narrow)
        {
            var bar=shell.Q<Border>("ViewerBar");
            var fast=shell.Q<CheckBox>("FastProof");
            var tools=shell.Q<StackPanel>("ZoomTools");
            var toggle=fast.TranslatePoint(new Point(),bar);
            var zoom=tools.TranslatePoint(new Point(),bar);
            Check(fast.IsVisible && fast.ActualWidth>=fast.DesiredSize.Width-fast.Margin.Left-fast.Margin.Right-1 &&
                toggle.X>=0 && toggle.X+fast.ActualWidth<=zoom.X+1 && zoom.X+tools.ActualWidth<=bar.ActualWidth+1,
                "Fast preview clipped or overlapped zoom controls");
            Check(Grid.GetRow(fast)==(narrow?1:0) && Grid.GetRow(tools)==Grid.GetRow(fast),
                "Wrong fast preview bar layout");
        }
        static void Verify(Shell shell,string panel,double left,double right)
        {
            Check(shell.Q<Border>(panel).IsVisible && Math.Abs(Width(shell,panel)-left)<2 &&
                Math.Abs(Width(shell,"Inspector")-right)<2,"Unexpected widths for "+panel+" and inspector");
        }
        internal static void Run()
        {
            string prior=Store.Root;
            string root=Directory.CreateDirectory(Path.Combine("build","widths-"+Guid.NewGuid().ToString("N"))).FullName;
            Store.Root=root;
            Shell shell=null;
            try
            {
                shell=Open(new Workspace());
                Check(!shell.Q<CheckBox>("FastProof").IsVisible,"Preview quality shown in culling mode");
                double initialLeft=Width(shell,"FolderPanel"), initialRight=Width(shell,"Inspector");
                Drag(shell,"LeftDivider",84); Drag(shell,"RightDivider",-92);
                double left=Width(shell,"FolderPanel"), right=Width(shell,"Inspector");
                Check(left>initialLeft+40 && right>initialRight+40,
                    string.Format("Dragging failed: {0}/{1} -> {2}/{3}, window {4}, layout {5}",
                        initialLeft,initialRight,left,right,shell.Win.ActualWidth,shell.Q<Grid>("Root").ActualWidth));
                Press(shell,"ToggleFolders");
                Check(Width(shell,"FolderPanel")<left/2,"Folders did not collapse");
                Press(shell,"ToggleFolders"); Verify(shell,"FolderPanel",left,right);
                Press(shell,"Convert"); Verify(shell,"InfoPanel",left,right);
                CheckPreviewBar(shell,false);
                Drag(shell,"LeftDivider",-12); Drag(shell,"RightDivider",16);
                left-=12; right-=16;
                Verify(shell,"InfoPanel",left,right);
                Press(shell,"ToggleInfo");
                Check(Width(shell,"InfoPanel")<left/2,"Info did not collapse");
                Press(shell,"ToggleInfo"); Verify(shell,"InfoPanel",left,right);
                Press(shell,"Cull"); Verify(shell,"FolderPanel",left,right);
                SetWidth(shell,960); TestSuite.Pump(80);
                Check(shell.Q<Grid>("Stage").ActualWidth>=260,"Narrow window squeezed the photo out");
                SetWidth(shell,1440); TestSuite.Pump(80);
                Verify(shell,"FolderPanel",left,right);
                shell.Win.Close();
                shell=Open(Store.Read<Workspace>(Store.Settings));
                Verify(shell,"FolderPanel",left,right);
                Press(shell,"Convert"); Verify(shell,"InfoPanel",left,right);
                Drag(shell,"LeftDivider",2000);
                Check(shell.Q<Grid>("Stage").ActualWidth>=350,"Left divider covered viewer");
                CheckPreviewBar(shell,true);
                Drag(shell,"LeftDivider",-2000);
                Drag(shell,"RightDivider",-2000);
                Check(shell.Q<Grid>("Stage").ActualWidth>=350,"Right divider covered viewer");
                Console.WriteLine("Panel widths OK: both splitters, modes, collapse, narrow window and restart.");
            }
            finally
            {
                if(shell!=null && shell.Win.IsVisible) shell.Win.Close();
                Store.Root=prior;
                TestSuite.DeleteTestDirectory(root);
            }
        }
    }
}
