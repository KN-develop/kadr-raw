using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;

namespace RawDesk
{
    internal static class UpdatePanelTests
    {
        static void Check(bool ok,string detail) { if(!ok) throw new Exception("Updates: "+detail); }
        static void Click(Button b) { b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }

        static void Scenario(bool installed)
        {
            L.Use(installed?"en":"ru");
            var current=new Version(AppInfo.Version);
            var next=new Version(current.Major,current.Minor,current.Build+1);
            var probe=new TaskCompletionSource<Version>();
            var download=new TaskCompletionSource<bool>();
            int checks=0, installs=0;
            Version target=null;
            string opened=null;
            var token=CancellationToken.None;
            var w=new Window { ShowInTaskbar=false, ShowActivated=false, Width=590, Height=260,
                WindowStartupLocation=WindowStartupLocation.Manual, Left=-16000, Top=-16000 };
            var header=new DockPanel();
            var panel=Shell.UpdatePanel(w,header,installed,delegate
            {
                checks++;
                return checks==1?probe.Task:Task.FromResult(checks==2?current:next);
            },(version,cancel)=>
            {
                token=cancel; target=version;
                return ++installs==1?download.Task:Task.FromResult(true);
            },url=>opened=url);
            w.Content=new StackPanel { Children={header,panel} };
            var check=header.Children.OfType<Button>().Single();
            var status=panel.Children.OfType<TextBlock>().Single();
            var actions=panel.Children.OfType<WrapPanel>().Single();
            var apply=actions.Children.OfType<Button>().Single();
            var notes=actions.Children.OfType<TextBlock>().Single().Inlines.OfType<Hyperlink>().Single();

            Exception failure=null;
            w.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate
            {
                try
                {
                    Check(checks==0 && !panel.IsVisible,"Opening Help started a check");
                    Click(check); Click(check);
                    Check(checks==1 && !check.IsEnabled && !actions.IsVisible,"Overlapping checks");
                    probe.SetException(new InvalidOperationException("offline"));
                    TestSuite.Wait(()=>check.IsEnabled,"No retry after failed check");
                    Check(status.Text.Contains("offline") && !apply.IsVisible,"Failed check offered an update");
                    Click(check);
                    Check(!actions.IsVisible && status.Text.Contains("Kadr RAW"),"Current version offered an update");
                    Click(check);
                    Check(apply.IsVisible && status.Text.Contains(next.ToString()) && installs==0 && opened==null,
                        "Update must wait for consent");
                    Check(installed?status.Text.Contains("administrator"):(string)apply.Content=="Обновить",
                        "Wrong edition or language");
                    notes.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
                    Check(opened==Updates.PageUrl(next) && installs==0,"Release notes started an update");
                    Click(apply); Click(apply); Click(check);
                    Check(installs==1 && target==next && checks==3 && !check.IsEnabled,"Overlapping or wrong update");
                    if(installed) { w.Close(); return; }
                    download.SetException(new InvalidOperationException("invalid file"));
                    TestSuite.Wait(()=>check.IsEnabled,"Update retry unavailable");
                    Check(status.Text.Contains("invalid file") && apply.IsVisible,"Missing download error");
                    Click(apply);
                }
                catch(Exception e) { failure=e; }
                finally { if(w.IsVisible) w.Close(); }
            }));
            bool accepted=w.ShowDialog()==true;
            if(failure!=null) throw failure;
            if(installed)
            {
                Check(!accepted && token.IsCancellationRequested,"Closing Help did not cancel the download");
                download.SetResult(true);
                TestSuite.Pump(10);
                Check(w.DialogResult!=true,"Late response reopened a cancelled update");
            }
            else Check(accepted && installs==2,"Successful retry did not close Help for restart");
        }

        internal static void Run()
        {
            string language=L.Language;
            try { Scenario(true); Scenario(false); }
            finally { L.Use(language); }
            Console.WriteLine("Update panel OK: manual checks, retry, release notes, consent, cancellation and restart.");
        }
    }
}
