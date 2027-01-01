using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RawDesk
{
    internal static class PhotoCopiesTests
    {
        static void Check(bool ok,string detail) { if(!ok) throw new Exception("Photo copies: "+detail); }

        static void Files(string root)
        {
            string source=Directory.CreateDirectory(Path.Combine(root,"from")).FullName;
            string folder=Directory.CreateDirectory(Path.Combine(root,"to")).FullName;
            string raw=Path.Combine(source,"A.RaF"),jpeg=Path.Combine(source,"A.JPG");
            var data=new byte[330001];
            new Random(12).NextBytes(data);
            File.WriteAllBytes(raw,data);
            File.SetLastWriteTimeUtc(raw,new DateTime(2025,2,14,9,10,12,DateTimeKind.Utc));
            File.WriteAllBytes(jpeg,PreviewTests.Jpeg(6));
            string other=Path.Combine(source,"C.xmp");
            File.WriteAllText(other,"settings");
            string directory=Directory.CreateDirectory(Path.Combine(source,"B.NEF")).FullName;
            string existing=Path.Combine(folder,"A.RaF");
            File.WriteAllText(existing,"untouched");
            Directory.CreateDirectory(Path.Combine(folder,"A_1.JPG"));
            string missing=Path.Combine(source,"missing.CR3");
            var result=PhotoCopies.Save(folder,new[]{missing,raw,other,directory,jpeg,raw});
            Check(result.Skipped==3 && result.Errors.Length==1 && result.Errors[0].Contains(missing) &&
                result.Files.Select(Path.GetFileName).SequenceEqual(new[]{"A_2.RaF","A_2.JPG"}),
                "Unsupported items, missing file or shared pair suffix");
            Check(File.ReadAllText(existing)=="untouched" && File.ReadAllBytes(raw).SequenceEqual(data) &&
                File.ReadAllBytes(result.Files[0]).SequenceEqual(data) &&
                File.GetLastWriteTimeUtc(raw)==File.GetLastWriteTimeUtc(result.Files[0]) &&
                File.ReadAllBytes(jpeg).SequenceEqual(File.ReadAllBytes(result.Files[1])) &&
                Directory.GetFiles(folder).Length==3,"Overwritten, re-encoded, moved or partial file");
            bool stop=false;
            var same=PhotoCopies.Save(source,new[]{raw,jpeg},name=>stop=true,()=>stop);
            Check(same.Files.Single()==Path.Combine(source,"A_1.RaF") && File.Exists(raw) &&
                !File.Exists(Path.Combine(source,"A_1.JPG")),"Same folder or stop between files");
            using(File.Open(raw,FileMode.Open,FileAccess.Read,FileShare.None))
            {
                var blocked=PhotoCopies.Save(folder,new[]{raw});
                Check(blocked.Files.Length==0 && blocked.Errors.Length==1 && Directory.GetFiles(folder).Length==3,
                    "Sharing violation produced a partial copy");
            }
            Check(!PhotoCopies.Supported(null) && !PhotoCopies.Supported("relative.jpg") &&
                !PhotoCopies.Supported(raw+":stream.JPG") && !PhotoCopies.Supported(other),"Unsafe or unsupported path");
            foreach(var kind in Frame.RawFormats.Split(','))
                Check(PhotoCopies.Supported(Path.Combine(source,"photo."+kind.Trim())),"Missing format "+kind);
        }

        static void Click(Shell shell,string name)
        {
            shell.Q<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        static void Roll(string root)
        {
            string source=Directory.CreateDirectory(Path.Combine(root,"input")).FullName;
            string folder=Directory.CreateDirectory(Path.Combine(root,"roll")).FullName;
            string raw=Path.Combine(source,"Pair.RAF"),jpg=Path.Combine(source,"Pair.JPG");
            string nef=Path.Combine(source,"Other.NEF");
            File.WriteAllBytes(jpg,PreviewTests.Jpeg(1));
            File.WriteAllBytes(raw,PreviewTests.Raf(File.ReadAllBytes(jpg)));
            File.WriteAllBytes(nef,RawPreviewTests.Sample(".NEF"));
            var shell=new Shell(new Workspace { CheckRafOnOpen=false,Advance=false });
            try
            {
                var window=shell.Win;
                window.ShowInTaskbar=false; window.ShowActivated=false;
                window.WindowStartupLocation=WindowStartupLocation.Manual; window.Left=-16000; window.Top=-16000;
                // Small runner desktops default to maximized windows, which WPF
                // cannot show without activating. Match the other offscreen tests.
                window.WindowState=WindowState.Normal; window.Width=1200; window.Height=780;
                window.Show();
                var list=shell.Q<ListBox>("Strip");
                shell.OpenFolder(folder,null);
                TestSuite.Wait(()=>shell.State.Folder==folder,"Empty destination folder");
                var pair=PhotoCopies.Save(folder,new[]{raw,jpg}).Files;
                shell.IncludeCopies(pair);
                var original=shell.SelectedFrames();
                Check(original.Length==2 && original[0].IsRaf && original[1].PairRaw==original[0] &&
                    original[0].Queue!=null && original[0].Length==new FileInfo(raw).Length &&
                    original[0].WriteUtcTicks==File.GetLastWriteTimeUtc(pair[0]).Ticks,"Initial metadata and pairing");
                TestSuite.Wait(()=>original[0].Small!=null,"First thumbnail in empty folder");
                shell.SelectCard(0,ModifierKeys.None);
                shell.Mark(3);
                shell.Filter(3);
                Click(shell,"FilterRaf");
                Check(list.Items.Count==1,"Setup filters");
                Click(shell,"CheckIntegrity");
                shell.IncludeCopies(PhotoCopies.Save(folder,pair).Files);
                var copied=shell.SelectedFrames();
                Check(list.Items.Count==4 && list.Items.Contains(original[0]) && original[0].Label==3 &&
                    copied.Length==2 && copied.All(f=>f.Label==0) && copied[1].PairRaw==copied[0] &&
                    copied[0].Integrity==RafStatus.Pending && !shell.Q<DockPanel>("RafCheckPanel").IsVisible,
                    "Selection, labels, filters or stale check");
                Click(shell,"CheckIntegrity");
                Check(shell.Q<ProgressBar>("RafCheckProgress").Maximum==2,"Stale RAF total");
                Click(shell,"EndRafCheck");
                shell.IncludeCopies(PhotoCopies.Save(folder,new[]{nef}).Files);
                Click(shell,"Convert");
                Check(list.Items.Count==4,"Cull-only format remained visible in Develop");
                shell.IncludeCopies(PhotoCopies.Save(folder,new[]{nef}).Files);
                Check(list.Items.Count==6 && shell.SelectedFrames().Single().Name=="Other_1.NEF",
                    "Lost hidden frame or failed to reveal pasted RAW");
            }
            finally { shell.Win.Close(); TestSuite.Pump(100); }
        }

        internal static void Run()
        {
            string prior=Store.Root;
            string root=Directory.CreateDirectory(Path.Combine("build","copies-"+Guid.NewGuid().ToString("N"))).FullName;
            Store.Root=root;
            try
            {
                Files(root); Roll(root);
                Console.WriteLine("Photo copies OK: originals, name conflicts, interruptions, empty and filtered rolls.");
            }
            finally { Store.Root=prior; TestSuite.DeleteTestDirectory(root); }
        }
    }
}
