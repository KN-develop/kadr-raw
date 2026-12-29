using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        internal static StackPanel UpdatePanel(Window dialog,DockPanel header,bool installed,
            Func<CancellationToken,Task<Version>> check,Func<Version,CancellationToken,Task> install,Action<string> open)
        {
            var probe=new Button { Name="CheckUpdates", Content=L.T("Проверить обновления"),
                VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(0,0,8,0), Focusable=true };
            Dock(header,probe,System.Windows.Controls.Dock.Right);
            var panel=new StackPanel { Margin=new Thickness(0,12,0,0), Visibility=Visibility.Collapsed };
            var status=Text("",13);
            status.TextWrapping=TextWrapping.Wrap;
            panel.Children.Add(status);
            var actions=new WrapPanel { Margin=new Thickness(0,8,0,0) };
            var apply=new Button { Name="InstallUpdate", Content=L.T("Обновить"), Focusable=true,
                Margin=new Thickness(0,0,12,0), Foreground=Gold };
            actions.Children.Add(apply);
            var caption=new Run();
            var notes=new Hyperlink(caption) { Foreground=Gold };
            actions.Children.Add(new TextBlock(notes) { VerticalAlignment=VerticalAlignment.Center });
            panel.Children.Add(actions);

            var lifetime=new CancellationTokenSource();
            var token=lifetime.Token;
            dialog.Closed+=delegate
            {
                if(dialog.DialogResult!=true) lifetime.Cancel();
                lifetime.Dispose();
            };
            Version available=null;
            notes.Click+=delegate
            {
                string url=available==null?Updates.ReleasesUrl:Updates.PageUrl(available);
                try { open(url); }
                catch(System.ComponentModel.Win32Exception) { MessageBox.Show(dialog,url,"Kadr RAW"); }
            };
            RoutedEventHandler run=async delegate(object sender,RoutedEventArgs e)
            {
                bool updating=sender==apply;
                if(token.IsCancellationRequested || !probe.IsEnabled || (updating && available==null)) return;
                probe.IsEnabled=false;
                panel.Visibility=Visibility.Visible;
                actions.Visibility=Visibility.Collapsed;
                try
                {
                    if(updating)
                    {
                        status.Text=L.T("Загрузка и проверка обновления… Чтобы отменить, закройте справку.");
                        await install(available,token);
                        if(!token.IsCancellationRequested) dialog.DialogResult=true;
                        return;
                    }
                    available=null;
                    status.Text=L.T("Проверяем обновления…");
                    var latest=await check(token);
                    if(token.IsCancellationRequested) return;
                    if(latest<=new Version(AppInfo.Version))
                    {
                        status.Text=L.T("У вас актуальная версия Kadr RAW.");
                        return;
                    }
                    available=latest;
                    status.Text=L.F("Доступна версия {0}. Нажмите «Обновить», чтобы скачать и проверить её. Kadr RAW закроется и запустится снова.",latest);
                    if(installed) status.Text+=" "+L.T("Windows может запросить права администратора.");
                }
                catch(Exception error)
                {
                    if(token.IsCancellationRequested) return;
                    status.Text=(updating?L.F("Не удалось обновить Kadr RAW до версии {0}.",available):
                        L.T("Не удалось проверить обновления. Попробуйте ещё раз."))+"\n"+error.Message;
                }
                finally { if(!token.IsCancellationRequested) probe.IsEnabled=true; }
                apply.Visibility=available==null?Visibility.Collapsed:Visibility.Visible;
                caption.Text=available==null?L.T("Выпуски на GitHub"):L.T("Описание выпуска");
                actions.Visibility=Visibility.Visible;
            };
            probe.Click+=run;
            apply.Click+=run;
            return panel;
        }
    }
}
