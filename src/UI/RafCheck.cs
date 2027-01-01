using System;
using System.Windows;
using System.Windows.Controls;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        int rafCount;
        bool checkingRafs,showRafResults;

        bool AskRafCheck()
        {
            var panel=new StackPanel { Margin=new Thickness(22,16,22,18) };
            var dialog=Dialog(L.T("Проверка RAF"),panel,450);
            dialog.Name="RafCheckPrompt";
            panel.Children.Add(Text(L.T("Проверить целостность файлов?"),17));
            var explanation=Text(L.F("Файлов RAF в папке — {0}. Проверка пройдёт в фоне. Снимки с признаками повреждения будут отмечены в ленте.",rafCount),13,Muted);
            explanation.TextWrapping=TextWrapping.Wrap;
            explanation.Margin=new Thickness(0,10,0,16);
            panel.Children.Add(explanation);
            var remember=new CheckBox { Name="RememberRafCheck", Content=L.T("Не спрашивать снова"),
                ToolTip=L.T("Изменить выбор можно в настройках."), Margin=new Thickness(0,0,0,18) };
            panel.Children.Add(remember);
            var buttons=new DockPanel { HorizontalAlignment=HorizontalAlignment.Right };
            // Only an explicit Yes or No can become a preference. Escape and
            // the title-bar close button dismiss this prompt for one folder.
            bool? answer=null;
            var yes=Btn(L.T("Да"),delegate { answer=true; dialog.Close(); });
            yes.Name="RafCheckYes"; yes.MinWidth=100; yes.IsDefault=true;
            yes.Style=(Style)Win.FindResource("accent");
            var no=Btn(L.T("Нет"),delegate { answer=false; dialog.Close(); });
            no.Name="RafCheckNo"; no.MinWidth=100; no.Margin=new Thickness(8,0,0,0);
            dialog.PreviewKeyDown+=delegate(object sender,System.Windows.Input.KeyEventArgs e)
            {
                if(e.Key==System.Windows.Input.Key.Escape) { e.Handled=true; dialog.Close(); }
            };
            buttons.Children.Add(yes); buttons.Children.Add(no);
            panel.Children.Add(buttons);
            dialog.ShowDialog();
            if(answer.HasValue && remember.IsChecked==true)
            {
                State.CheckRafOnOpen=answer;
                Dirty(); Flush();
            }
            return answer==true;
        }

        void StartRafCheck()
        {
            if(readingFolder || deleting || checkingRafs || rafCount==0) return;
            checkingRafs=true;
            showRafResults=false;
            UpdateFilters();
            rafScan.Start(frames,current,IntegrityChecked,delegate
            {
                checkingRafs=false;
                showRafResults=true;
                UpdateFilters();
                DisplayRafCheck();
            });
            // Bound cards with cached thumbnails may not ask the queue again.
            var scroller=StripScroller(strip);
            if(scroller!=null)
            {
                int first=(int)scroller.HorizontalOffset;
                int end=Math.Min(visible.Count,first+(int)Math.Ceiling(scroller.ViewportWidth)+1);
                for(int n=end-1;n>=first;n--) rafScan.Prioritize(visible[n]);
            }
            DisplayRafCheck();
        }

        void CancelRafCheck()
        {
            rafScan.Stop();
            checkingRafs=showRafResults=false;
            UpdateFilters();
            DisplayRafCheck();
        }

        void DisplayRafCheck()
        {
            B("CheckIntegrity").IsEnabled=rafCount>0 && !checkingRafs && !readingFolder;
            Show("RafCheckPanel",rafCount>0 && (checkingRafs || showRafResults));
            if(rafCount==0 || (!checkingRafs && !showRafResults)) return;
            var bar=Q<ProgressBar>("RafCheckProgress");
            Show("RafCheckProgress",checkingRafs);
            B("EndRafCheck").Content=checkingRafs?L.T("Отменить проверку"):L.T("Закрыть");
            var label=T("RafCheckText");
            if(checkingRafs)
            {
                bar.Maximum=rafCount;
                bar.Value=rafCount-rafScan.Remaining;
                label.Text=L.F("Проверка RAF  ·  {0} из {1}",bar.Value,rafCount);
                label.Foreground=Light;
                return;
            }
            // Count the files still in this folder, including those hidden by filters.
            int damaged=0,unreadable=0,partial=0;
            foreach(var frame in frames)
            {
                if(frame.Integrity==RafStatus.HeaderOnly) partial++;
                else if(frame.Integrity==RafStatus.Unreadable) unreadable++;
                else if(frame.SuspectRaf) damaged++;
            }
            label.Text=L.F("Проверено RAF — {0}  ·  С признаками повреждения — {1}",rafCount-unreadable,damaged);
            if(damaged>0) label.Text+=L.T("  ·  Отмечены в ленте знаком «!»");
            if(unreadable>0) label.Text+=L.F("  ·  Не удалось прочитать — {0} (знак «?»)",unreadable);
            if(partial>0) label.Text+=L.F("  ·  Только заголовок — {0}",partial);
            label.Foreground=damaged+unreadable>0?Gold:Light;
        }
    }
}
