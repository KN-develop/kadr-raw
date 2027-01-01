using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Linq;

namespace RawDesk
{
    internal static class GuideWorkflowTests
    {
        static void Check(bool success,string detail) { if(!success) throw new Exception("Guided UI: "+detail); }
        static void Press(Shell shell,string action)
        {
            var button=shell.Q<Button>(action);
            Check(button.IsVisible && button.IsEnabled,"Disabled "+action);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            shell.Win.UpdateLayout();
        }
        static void Drag(Shell shell,double x1,double y1,double x2,double y2,int expected)
        {
            var p=shell.GuideScreen(x1,y1);
            var q=shell.GuideScreen(x2,y2);
            shell.BeginGuideDrag(p);
            shell.CropMove(q);
            shell.FinishGuideDrag(q);
            Check(shell.Q<TextBlock>("LineCount").Text.Contains("— "+expected+" "),"Wrong guide count");
        }

        // The facade's own frame coordinates, mapped back to source pixels.
        static Point Wall(double u,double v)
        {
            double a=1+.055*u,b=.045-.16*u,c=-.07+.055*v,d=1-.16*v;
            double det=a*d-b*c;
            return new Point(.5+.5*(d*u-b*v)/det,.5+.5*(a*v-c*u)/det);
        }

        internal static void Run()
        {
            var before=Store.Root;
            Store.Root=Path.GetFullPath(Path.Combine("build","guided-"+Guid.NewGuid().ToString("N")));
            var roll=Directory.CreateDirectory(Path.Combine(Store.Root,"Roll"));
            string path=Path.Combine(roll.FullName,"A.RAF");
            Shell shell=null;
            try
            {
                var bytes=PreviewTests.Raf(PerspectiveWorkflowTests.Facade());
                File.WriteAllBytes(path,bytes);
                shell=new Shell(new Workspace());
                var win=shell.Win;
                win.ShowActivated=false; win.ShowInTaskbar=false;
                win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
                win.WindowState=WindowState.Normal; win.Width=1350; win.Height=930;
                win.Show(); shell.OpenFolder(roll.FullName,"A.RAF");
                TestSuite.Wait(()=>shell.Q<Image>("Picture").Source!=null,"Guide source");
                Press(shell,"Convert"); Press(shell,"PerspectiveButton"); Press(shell,"UprightGuided");
                var image=shell.Q<Image>("CropPicture");
                TestSuite.Wait(()=>image.Source!=null && image.ActualWidth>0,"Guide editor");
                var original=image.Source;
                var leftTop=Wall(-.64,-.51); var leftBottom=Wall(-.64,.57);
                var rightTop=Wall(.64,-.51); var rightBottom=Wall(.64,.57);
                Drag(shell,leftTop.X,leftTop.Y,leftBottom.X,leftBottom.Y,1);
                Press(shell,"CropApply");
                Check(!File.Exists(CropStore.PathFor(path)) && image.IsVisible,"A single guide saved an incomplete fit");
                Drag(shell,rightTop.X,rightTop.Y,rightBottom.X,rightBottom.Y,2);
                TestSuite.Wait(()=>image.Source!=original,"Live guided correction");
                Check(Math.Abs(shell.GuideScreen(leftTop.X,leftTop.Y).X-
                    shell.GuideScreen(leftBottom.X,leftBottom.Y).X)<.01,"Uncorrected vertical");
                // Add both remaining guides on the corrected pixels, then edit an endpoint.
                var tl=Wall(-.56,-.58); var tr=Wall(.56,-.58);
                var bl=Wall(-.56,.62); var br=Wall(.56,.62); var moved=Wall(-.48,.62);
                Drag(shell,tl.X,tl.Y,tr.X,tr.Y,3);
                Drag(shell,bl.X,bl.Y,br.X,br.Y,4);
                Drag(shell,bl.X,bl.Y,moved.X,moved.Y,4);
                TestSuite.Pump(120);
                TestSuite.Capture(shell,"perspective-guides");
                Press(shell,"CropApply");
                var crop=CropStore.Read(path);
                var p=crop.Perspective;
                Check(p.Mode==PerspectiveMode.Guided && p.Lines.Length==4 && !p.IsIdentity &&
                    p.Lines.Count(g=>g.Vertical)==2 && Math.Abs(p.Lines[3].Y2-moved.Y)<1e-6 &&
                    Math.Abs(p.P+.055)<1e-6 && Math.Abs(p.Q-.16)<1e-6,
                    "Lost guide on the corrected image");
                var copy=crop.Copy();
                copy.Perspective.Lines[0]=new GuideLine();
                Check(p.Lines[0].Valid,"Guide arrays shared across drafts");
                Press(shell,"PerspectiveButton"); Press(shell,"RemoveGuide"); Press(shell,"FramingTab");
                Press(shell,"CropRight"); Press(shell,"CropFlipX"); Press(shell,"CropApply");
                var rotated=CropStore.Read(path);
                var first=rotated.Perspective.Lines[0];
                Check(rotated.Turns==1 && rotated.FlipX && rotated.Perspective.Lines.Length==3 && !first.Vertical &&
                    Math.Abs(first.X1-leftTop.Y)<1e-6 && Math.Abs(first.Y1-leftTop.X)<1e-6,"Guide did not follow turn/flip");
                Press(shell,"CropButton"); Press(shell,"CropReset"); Press(shell,"CropApply");
                var reset=CropStore.Read(path);
                Check(!reset.HasFraming && reset.Perspective.Lines[0].Vertical &&
                    Math.Abs(reset.Perspective.A-p.A)<1e-6 && File.ReadAllBytes(path).SequenceEqual(bytes),
                    "Reset changed orientation, original or guide");
                Console.WriteLine("Guide workflow OK: endpoint edits, live warp, four guides, reset, rotate and mirror.");
            }
            finally
            {
                if(shell!=null) shell.Win.Close();
                var dir=Store.Root; Store.Root=before;
                TestSuite.DeleteTestDirectory(dir);
            }
        }
    }
}
