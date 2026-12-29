using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace RawDesk
{
    internal static class WindowLayoutTests
    {
        static void Check(bool ok,string detail)
        {
            if(!ok) throw new Exception("Window restore: "+detail);
        }

        static Shell Open()
        {
            var shell=new Shell(Store.LoadWorkspace());
            var win=shell.Win;
            // WPF rejects a maximized window if ShowActivated is false.
            win.ShowActivated=win.WindowState==WindowState.Maximized;
            win.ShowInTaskbar=false;
            win.Opacity=0;
            win.Show();
            TestSuite.Pump(50);
            return shell;
        }

        static void CheckBounds(Rect actual, Rect expected)
        {
            Check(Math.Abs(actual.Left-expected.Left)<2 && Math.Abs(actual.Top-expected.Top)<2 &&
                  Math.Abs(actual.Width-expected.Width)<2 && Math.Abs(actual.Height-expected.Height)<2,
                  "expected "+expected+", got "+actual);
        }

        internal static void Run()
        {
            string original=Store.Root;
            var temp=Directory.CreateDirectory(Path.Combine("build","window-"+Guid.NewGuid().ToString("N")));
            Store.Root=temp.FullName;
            Shell shell=null;
            try
            {
                shell=Open();
                var area=SystemParameters.WorkArea;
                var w=shell.Win;
                w.WindowState=WindowState.Normal;
                w.Width=Math.Min(1100,area.Width);
                w.Height=Math.Min(720,area.Height);
                w.Left=area.Left+Math.Min(40,area.Width-w.Width);
                w.Top=area.Top+Math.Min(30,area.Height-w.Height);
                TestSuite.Pump(60);
                var normal=w.RestoreBounds;
                w.Close();
                shell=Open();
                Check(shell.Win.WindowState==WindowState.Normal,"normal window maximized on restart");
                CheckBounds(shell.Win.RestoreBounds,normal);
                shell.Win.WindowState=WindowState.Maximized;
                TestSuite.Pump(50);
                shell.Win.Close();
                shell=Open();
                Check(shell.Win.WindowState==WindowState.Maximized,"lost maximized state");
                shell.Win.WindowState=WindowState.Normal;
                TestSuite.Pump(50);
                CheckBounds(shell.Win.RestoreBounds,normal);
                shell.Win.WindowState=WindowState.Minimized;
                TestSuite.Pump(50);
                shell.Win.Close();
                shell=Open();
                Check(shell.Win.WindowState==WindowState.Normal,"reopened minimized");
                CheckBounds(shell.Win.RestoreBounds,normal);
                File.WriteAllBytes(Path.Combine(temp.FullName,"A.jpg"),PreviewTests.Jpeg(1));
                shell.OpenFolder(temp.FullName,"A.jpg");
                TestSuite.Wait(()=>shell.Q<Image>("Picture").Source!=null,"missing F11 fixture");
                shell.Q<Button>("Fullscreen").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(shell.Win.WindowStyle==WindowStyle.None,"F11 mode not entered");
                shell.Win.Close();
                shell=Open();
                Check(shell.Win.WindowState==WindowState.Normal && shell.Win.WindowStyle!=WindowStyle.None,
                    "temporary fullscreen persisted");
                CheckBounds(shell.Win.RestoreBounds,normal);
                shell.Win.Close();

                var state=Store.LoadWorkspace();
                state.MainWindow=new WindowLayout { Left=-80000, Top=-80000, Width=40000, Height=40000 };
                shell=new Shell(state);
                w=shell.Win;
                var target=state.MainWindow.WorkArea(w);
                Check(target.Contains(new Rect(w.Left,w.Top,w.Width,w.Height)),"off-screen after monitor change");
                Check(!File.Exists(Store.Library),"window changes saved a recipe library");
                Console.WriteLine("Window layout OK: resize, position, maximize, minimize, F11, restart and missing monitor.");
            }
            finally
            {
                if(shell!=null && shell.Win.IsVisible) shell.Win.Close();
                Store.Root=original;
                temp.Delete(true);
            }
        }
    }
}
