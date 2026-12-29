using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace RawDesk
{
    internal static class FilterTests
    {
        static void Check(bool ok,string detail) { if(!ok) throw new Exception("Filters: "+detail); }
        static void Press(Shell shell,string name)
        {
            var button=shell.Q<Button>(name);
            Check(button.IsEnabled && button.IsVisible,"Unavailable button "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        static void Card(ListBox list,int index,string companion,bool left=false,bool right=false)
        {
            list.UpdateLayout();
            var card=(ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(index);
            Func<string,Border> part=name=>(Border)card.Template.FindName(name,card);
            Check(part("pair").IsVisible==(companion!=null),"Link badge "+index);
            if(companion!=null) Check(part("card").ToolTip.ToString().Contains(companion),"Companion missing from tooltip");
            Check(part("leftLink").IsVisible==left && part("rightLink").IsVisible==right,"Wrong connectors on "+index);
        }
        static string Count(Shell shell,string name)
        {
            return ((DockPanel)shell.Q<Button>(name).Content).Children.OfType<TextBlock>().First().Text;
        }
        static void Visible(ListBox list,params string[] names)
        {
            var actual=list.Items.Cast<Frame>().Select(f=>f.Name).ToArray();
            Check(actual.SequenceEqual(names),"Expected "+string.Join(",",names)+" but saw "+string.Join(",",actual));
        }
        internal static void Run()
        {
            string prior=Store.Root;
            string root=Path.GetFullPath(Path.Combine("build","filters-"+Guid.NewGuid().ToString("N")));
            string roll=Directory.CreateDirectory(Path.Combine(root,"roll")).FullName;
            string[] names={"A.RAF","A_1.JpEg","B.RAF","B.JPG","C.RAF"};
            var jpeg=PreviewTests.Jpeg(1);
            foreach(var name in names) File.WriteAllBytes(Path.Combine(roll,name),name.EndsWith(".RAF")?PreviewTests.Raf(jpeg):jpeg);
            Store.Root=root;
            var shell=new Shell(new Workspace());
            var win=shell.Win;
            try
            {
                Store.Save(Store.Labels(roll),new Dictionary<string,int>{{"A.RAF",1},{"B.RAF",3},{"B.JPG",1}});
                win.ShowActivated=false; win.ShowInTaskbar=false;
                win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
                win.WindowState=WindowState.Normal; win.Width=1344; win.Height=904;
                win.Show();
                var list=shell.Q<ListBox>("Strip");
                shell.OpenFolder(roll,null);
                TestSuite.Wait(()=>list.Items.Count==names.Length && shell.Q<Image>("Picture").Source!=null,"Filter test roll");
                Card(list,0,names[1],right:true);
                Card(list,1,names[0],left:true);
                Card(list,4,null);

                Press(shell,"SelectAll");
                Press(shell,"FilterLabel1"); Visible(list,"A.RAF","B.JPG");
                Card(list,0,names[1]); Card(list,1,names[2]);
                Press(shell,"FilterLabel3"); Visible(list,"A.RAF","B.RAF","B.JPG");
                Card(list,1,names[3],right:true);
                Check(Count(shell,"FilterRaf")=="2" && Count(shell,"FilterJpeg")=="1","Counts under label filter");
                Press(shell,"FilterLabel3"); Visible(list,"A.RAF","B.JPG");
                Press(shell,"FilterLabel0"); Visible(list,"A.RAF","A_1.JpEg","B.JPG","C.RAF");
                Press(shell,"FilterJpeg"); Visible(list,"A_1.JpEg","B.JPG");
                Check(Count(shell,"FilterLabel0")=="1" && Count(shell,"FilterLabel3")=="0" &&
                    shell.Q<TextBlock>("FilterResult").Text=="2 из 5","Counts under JPEG filter");
                Check(shell.SelectedFrames().Single().Name=="B.JPG","Lost selection or selected newly visible files");
                TestSuite.Wait(()=>list.Items.Cast<Frame>().All(f=>f.Small!=null),"Filtered strip");
                TestSuite.Capture(shell,"filters");
                Press(shell,"Convert"); Visible(list,"A_1.JpEg","B.JPG");
                Check(!shell.Q<Button>("Batch").IsEnabled,"Batch available with JPEG filter");
                list.SelectedIndex=0;
                Press(shell,"ReturnRaw");
                Check(shell.SelectedFrames().Single().Name=="A.RAF","Missing filtered RAF for numbered JPEG");
                Press(shell,"Cull");

                Press(shell,"FilterLabel3");
                Press(shell,"FilterAll"); Visible(list,names);
                Press(shell,"FilterJpeg"); Press(shell,"FilterRaf"); Visible(list,"A.RAF","B.RAF","C.RAF");
                Press(shell,"FilterLabel1"); Visible(list,"A.RAF");
                shell.Mark(2); Visible(list);
                Check(list.SelectedItems.Count==0 && !shell.Q<Button>("DeletePhoto").IsEnabled,"Hidden selection");
                shell.Undo(); Visible(list,"A.RAF");
                Press(shell,"FilterRaf"); Visible(list,"A.RAF","B.JPG");
                Press(shell,"FilterLabel1"); Visible(list,names);
                Press(shell,"FilterRaf"); Press(shell,"FilterLabel0"); Visible(list,"C.RAF");
                shell.Mark(3); Visible(list);
                Check(Count(shell,"FilterLabel0")=="0" && Count(shell,"FilterJpeg")=="1","Counts after relabelling");
                Press(shell,"Start"); Visible(list,names);
                Console.WriteLine("Filters OK: multiple labels, RAF/JPEG, selection, modes, return to RAF, undo and reset.");
            }
            finally
            {
                win.Close(); TestSuite.Pump(100); Store.Root=prior;
                Directory.Delete(root,true);
            }
        }
    }
}
