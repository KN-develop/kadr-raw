using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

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
        static void LinkedLabels(Shell shell,ListBox list,string root)
        {
            string roll=Directory.CreateDirectory(Path.Combine(root,"linked")).FullName;
            string[] names={"DSCF3953.raf","DSCF3953.jpg","DSCF3953_1.JPG","DSCF3953_2.jpeg","Next.NEF","Next.JPG"};
            var jpeg=PreviewTests.Jpeg(1);
            foreach(var name in names) File.WriteAllBytes(Path.Combine(roll,name),
                name==names[0]?PreviewTests.Raf(jpeg):name==names[4]?RawPreviewTests.Sample(".NEF"):jpeg);
            shell.OpenFolder(roll,names[0]);
            TestSuite.Wait(()=>shell.State.LastFile==names[0] && list.Items.Count==names.Length,"Linked label roll");
            Visible(list,names);
            var files=list.Items.Cast<Frame>().ToArray();
            var linked=shell.Q<CheckBox>("MarkLinkedJpegs");
            Check(linked.IsVisible && linked.IsChecked==false,"Linked labels should be opt-in");
            shell.Mark(1);
            list.SelectedIndex=1; shell.Mark(2);
            list.SelectedIndex=0;
            Press(shell,"FilterLabel1"); Visible(list,names[0]);
            linked.IsChecked=true; linked.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            shell.Mark(1); // The RAW already has this label. Reveal the previously hidden JPEGs.
            Visible(list,names.Take(4).ToArray());
            Check(Count(shell,"FilterJpeg")=="3" && shell.SelectedFrames().Single()==files[0],
                "Label filter or selection did not update after labeling companions");
            shell.Undo(); Visible(list,names[0]);
            Check(files[1].Label==2 && files[2].Label==0 && files[3].Label==0,
                "Undo did not restore individual JPEG labels");
            Press(shell,"FilterAll");
            list.SelectedIndex=1; shell.Mark(4);
            Check(files[0].Label==1 && files[2].Label==0,"A JPEG changed its source or sibling");
            list.SelectedIndex=0;
            shell.State.Advance=true; shell.Mark(3); shell.State.Advance=false;
            Check(list.SelectedIndex==1 && files.Take(4).All(f=>f.Label==3),"Linked labels broke auto-advance");
            shell.Undo();
            Check(shell.SelectedFrames().Single()==files[0] && files[1].Label==4,"Undo selected linked JPEGs");
            Press(shell,"FilterRaf");
            Press(shell,"SelectAll"); shell.Mark(5);
            Check(files.All(f=>f.Label==5) && Count(shell,"FilterLabel5")=="2","Hidden JPEGs or non-RAF links skipped");
            Press(shell,"FilterAll");
            shell.SelectCard(0,ModifierKeys.None); shell.SelectCard(1,ModifierKeys.Control);
            shell.Mark(0);
            Check(files.Take(4).All(f=>f.Label==0) && Count(shell,"FilterLabel0")=="4" &&
                shell.SelectedFrames().Length==2,"Clear label counted a selected JPEG twice");
            shell.Undo();
            Check(files.All(f=>f.Label==5) && shell.SelectedFrames().Length==2,"Mixed selection undo");
            Press(shell,"Convert");
            Check(!linked.IsVisible,"Cull option shown in Develop");
            shell.SelectCard(0,ModifierKeys.None); shell.Mark(2);
            Check(files[0].Label==2 && files[1].Label==5,"Linked labels affected Develop");
            Press(shell,"Cull");
            shell.OpenFolder(roll,names[1]);
            TestSuite.Wait(()=>shell.State.LastFile==names[1] && list.Items[0]!=files[0],"Reopen labeled roll");
            Check(Store.LoadWorkspace().MarkLinkedJpegs && list.Items.Cast<Frame>().Skip(1).All(f=>f.Label==5),
                "Labels or linked option were not saved");
        }
        static void MixedRoll(Shell shell,ListBox list,string root)
        {
            string roll=Directory.CreateDirectory(Path.Combine(root,"mixed")).FullName;
            string[] names={"A.Cr2","B.NEF","B.JPG","C.raw","D.RAF","D1.CR3","D2.DnG","E.ArW","F.sr2","G.SRF"};
            var jpeg=PreviewTests.Jpeg(1);
            foreach(var name in names)
                File.WriteAllBytes(Path.Combine(roll,name),name=="B.JPG"?jpeg:
                    name=="D.RAF"?PreviewTests.Raf(jpeg):RawPreviewTests.Sample(Path.GetExtension(name)));
            shell.OpenFolder(roll,"b.nef");
            TestSuite.Wait(()=>shell.State.LastFile=="B.NEF" && shell.Q<Image>("Picture").Source!=null &&
                list.Items.Cast<Frame>().Take(4).All(f=>f.Small!=null),"Mixed roll and thumbnails");
            Visible(list,names);
            Check(list.SelectedIndex==1 && shell.Q<TextBlock>("SourceText").Text=="Превью NEF","Target NEF preview");
            Card(list,1,"B.JPG",right:true); Card(list,2,"B.NEF",left:true);
            var rawButton=(DockPanel)shell.Q<Button>("FilterRaf").Content;
            Check(rawButton.Children.OfType<TextBlock>().Last().Text=="RAW" && Count(shell,"FilterRaf")=="9" &&
                Count(shell,"FilterJpeg")=="1","Mixed RAW filter title and counts");
            shell.Mark(4);
            Press(shell,"FilterRaf"); Visible(list,"A.Cr2","B.NEF","C.raw","D.RAF","D1.CR3","D2.DnG","E.ArW","F.sr2","G.SRF");
            Press(shell,"FilterLabel4"); Visible(list,"B.NEF");
            Press(shell,"FilterAll");
            Press(shell,"Convert"); Visible(list,"B.JPG","D.RAF");
            Check(Count(shell,"FilterRaf")=="1" && Count(shell,"FilterLabel4")=="0","Hidden RAW in conversion counts");
            list.SelectedIndex=0;
            Check(!shell.Q<Button>("ReturnRaw").IsVisible && !shell.Q<Button>("Export").IsEnabled,
                "NEF companion offered RAF actions");
            Press(shell,"Cull"); Visible(list,names);
            Press(shell,"FilterLabel4"); Visible(list,"B.NEF");
            shell.OpenFolder(roll,"C.raw");
            TestSuite.Wait(()=>shell.State.LastFile=="C.raw" && shell.Q<Image>("Picture").Source!=null,"Reopen targeting RAW");
            Check(((Frame)list.Items[1]).Label==4 && ((Frame)list.Items[2]).Label==0,"Independent NEF label after reopen");
            for(int i=5;i<names.Length;i++)
            {
                list.SelectedIndex=i;
                TestSuite.Wait(()=>shell.Q<Image>("Picture").Source!=null,"RAW preview "+names[i]);
                string kind=Path.GetExtension(names[i]).Substring(1).ToUpperInvariant();
                Check(shell.Q<TextBlock>("SourceText").Text=="Превью "+kind,"RAW preview title "+kind);
            }
            shell.Mark(3);
            Press(shell,"Convert");
            shell.Undo();
            Check(Count(shell,"FilterLabel0")=="2" && Count(shell,"FilterLabel3")=="0","Undo counted a hidden SRF");
            Press(shell,"Cull");
            Check(((Frame)list.Items[names.Length-1]).Label==0 && Count(shell,"FilterLabel0")=="9","Undo lost across modes");

            var sony=Directory.CreateDirectory(Path.Combine(root,"sony")).FullName;
            File.WriteAllBytes(Path.Combine(sony,"Photo.ARW"),RawPreviewTests.Sample(".arw"));
            Press(shell,"Convert");
            shell.OpenFolder(sony,null);
            TestSuite.Wait(()=>shell.State.Folder==sony && list.Items.Count==0,"Sony folder in Develop");
            Check(!shell.Q<Button>("Batch").IsEnabled && shell.Q<TextBlock>("Hint").Text.Contains("F2"),
                "Only culling files in Develop");
            Press(shell,"Cull");
            TestSuite.Wait(()=>shell.State.LastFile=="Photo.ARW" && shell.Q<Image>("Picture").Source!=null,"Sony folder in Cull");
            Press(shell,"Convert");
            shell.OpenFolder(roll,"E.ArW");
            TestSuite.Wait(()=>shell.State.LastFile=="E.ArW" && shell.Q<Image>("Picture").Source!=null,"Open ARW from Develop");
            Check(shell.Q<Button>("DeletePhoto").IsEnabled && !shell.Q<Button>("Export").IsEnabled,
                "Direct ARW target did not switch to Cull");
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
                MixedRoll(shell,list,root);
                LinkedLabels(shell,list,root);
                Console.WriteLine("Filters OK: multiple labels, linked JPEGs, mixed RAW/JPEG, selection, modes, return to RAF, undo and reset.");
            }
            finally
            {
                win.Close(); TestSuite.Pump(100); Store.Root=prior;
                TestSuite.DeleteTestDirectory(root);
            }
        }
    }
}
