using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        static string RollTrash { get { return L.T("Корзина Kadr RAW"); } }
        bool deleting;

        void SetSkipDeleteConfirmation(bool skip)
        {
            if(State.SkipDeleteConfirmation==skip) return;
            State.SkipDeleteConfirmation=skip;
            UpdateBars(); Dirty(); Flush();
        }

        void ShowSettings()
        {
            var panel=new StackPanel { Margin=new Thickness(22,16,22,18) };
            var dialog=Dialog(L.T("Настройки"),panel,438);
            panel.Children.Add(Text(L.T("Язык интерфейса"),17));
            var language=Combo();
            language.Name="InterfaceLanguage";
            language.Items.Add("Русский"); language.Items.Add("English");
            language.SelectedIndex=L.Language=="en"?1:0;
            language.Margin=new Thickness(0,10,0,0);
            language.IsEnabled=!busy;
            panel.Children.Add(language);
            if(busy)
            {
                var wait=Text(L.T("Сменить язык и очистить кэш можно после завершения операции USB."),13,Muted);
                wait.TextWrapping=TextWrapping.Wrap;
                panel.Children.Add(wait);
            }
            panel.Children.Add(SeparatorLine());
            panel.Children.Add(Text(L.T("Отбор"),17));
            var confirm=new CheckBox { Name="ConfirmDeletion", Content=L.T("Подтверждать удаление фотографий"),
                IsChecked=!State.SkipDeleteConfirmation, Margin=new Thickness(0,14,0,6) };
            panel.Children.Add(confirm);
            var hint=Text(L.T("Без подтверждения клавиша Delete и кнопка удаления сразу перемещают все выделенные файлы в корзину."),13,Muted);
            hint.TextWrapping=TextWrapping.Wrap; panel.Children.Add(hint);
            panel.Children.Add(SeparatorLine());
            panel.Children.Add(Text(L.T("Кэш превью"),17));
            var sizes=Workspace.ProofCacheSizes;
            var limit=Combo();
            limit.Name="ProofCacheGB";
            foreach(int gb in sizes) limit.Items.Add(L.F("{0} ГБ",gb));
            limit.SelectedIndex=Array.IndexOf(sizes,State.ProofCacheGB);
            if(limit.SelectedIndex<0) limit.SelectedIndex=Array.IndexOf(sizes,2);
            var clear=Btn(L.T("Очистить кэш…"),delegate
            {
                if(busy) return;
                var answer=MessageBox.Show(dialog,
                    L.T("Удалить все превью из кэша?\n\nИсходные RAF, правки и экспортированные JPEG сохранятся. Текущее превью останется на экране."),
                    L.T("Кэш превью"),MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No);
                if(answer==MessageBoxResult.Yes && !busy) ClearProofCache();
            });
            clear.Name="ClearProofCache"; clear.IsEnabled=!busy; clear.Margin=new Thickness(8,0,0,0);
            var cacheControls=new DockPanel();
            Dock(cacheControls,clear,System.Windows.Controls.Dock.Right);
            cacheControls.Children.Add(limit);
            var cacheRow=Field(L.T("Лимит на диске"),cacheControls,116);
            cacheRow.Margin=new Thickness(0,10,0,6); panel.Children.Add(cacheRow);
            var cacheHint=Text(L.T("Если коррекция не менялась, готовое превью открывается из кэша без повторной проявки."),13,Muted);
            cacheHint.TextWrapping=TextWrapping.Wrap; cacheHint.Margin=new Thickness(0,0,0,16); panel.Children.Add(cacheHint);
            var buttons=new DockPanel();
            var cancel=Btn(L.T("Отмена"),()=>dialog.Close());
            cancel.IsCancel=true; cancel.Margin=new Thickness(8,0,0,0);
            Dock(buttons,cancel,System.Windows.Controls.Dock.Right);
            var save=Btn(L.T("Сохранить"),delegate { dialog.DialogResult=true; });
            save.Name="SaveSettings"; save.IsDefault=true; save.Style=(Style)Win.FindResource("accent");
            buttons.Children.Add(save); panel.Children.Add(buttons);
            if(dialog.ShowDialog()!=true) return;
            string next=language.SelectedIndex==1?"en":"ru";
            int gbLimit=sizes[limit.SelectedIndex];
            bool limitChanged=State.ProofCacheGB!=gbLimit;
            if(!limitChanged && State.SkipDeleteConfirmation==(confirm.IsChecked!=true) && next==L.Language) return;
            State.SkipDeleteConfirmation=confirm.IsChecked!=true;
            State.Language=next;
            State.ProofCacheGB=gbLimit;
            Dirty();
            bool saved=Flush();
            if(saved && limitChanged) TrimProofCache();
            if(saved && next!=L.Language) ChangeLanguage(next);
            else UpdateBars();
        }

        bool ConfirmDelete(Frame[] files)
        {
            if(State.SkipDeleteConfirmation) return true;
            var file=files[0];
            bool one=files.Length==1;
            var panel=new StackPanel { Margin=new Thickness(22) };
            var dialog=Dialog(one?L.T("Удаление снимка"):L.T("Удаление снимков"),panel,468);
            panel.Children.Add(Text(one?L.T("Переместить файл в корзину?"):L.T("Переместить выбранные файлы в корзину?"),17));
            if(!one)
            {
                int raw=files.Count(f=>f.IsRaw);
                var count=Text(L.F("Выбрано файлов  ·  {0}      RAW  ·  {1}      JPEG  ·  {2}",files.Length,raw,files.Length-raw),14,Gold);
                count.Margin=new Thickness(0,12,0,0); panel.Children.Add(count);
            }
            var names=Text(string.Join("\n",files.Select(f=>f.Name)),one?15:13,one?Gold:Light);
            names.Margin=new Thickness(0,10,0,4); names.TextWrapping=TextWrapping.Wrap;
            if(one) panel.Children.Add(names);
            else panel.Children.Add(new ScrollViewer { Content=names, MaxHeight=112, VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
            var folder=Text(Path.GetDirectoryName(file.FilePath),12,Muted);
            folder.TextWrapping=TextWrapping.Wrap; panel.Children.Add(folder);
            var hint=Text((one && file.PairRaw!=null?L.F("Парный {0} останется на месте. ",file.IsRaw?"JPEG":file.PairRaw.Kind):"")+
                L.F("Если корзина Windows недоступна, файлы попадут в подпапку «{0}» в этой же папке.",RollTrash),13);
            hint.TextWrapping=TextWrapping.Wrap; hint.Margin=new Thickness(0,14,0,12); panel.Children.Add(hint);
            var skip=new CheckBox { Name="SkipDeleteConfirmation", Content=L.T("Больше не показывать"),
                ToolTip=L.T("Вернуть подтверждение удаления можно в настройках."), Margin=new Thickness(0,0,0,18) };
            panel.Children.Add(skip);
            var buttons=new DockPanel();
            var cancel=Btn(L.T("Отмена"),()=>dialog.Close());
            cancel.IsCancel=true; cancel.IsDefault=true; cancel.Margin=new Thickness(8,0,0,0);
            Dock(buttons,cancel,System.Windows.Controls.Dock.Right);
            var remove=Btn(L.T("В корзину"),delegate { dialog.DialogResult=true; });
            remove.Name="ConfirmDelete"; remove.Foreground=Ink("#FFBCB7");
            buttons.Children.Add(remove); panel.Children.Add(buttons);
            if(dialog.ShowDialog()!=true) return false;
            if(skip.IsChecked==true) SetSkipDeleteConfirmation(true);
            return true;
        }

        // Removable media may not have a Windows Recycle Bin. Move within
        // the same folder tree and never replace a previously removed photo.
        static string MoveToRollTrash(Frame file)
        {
            var parent=new DirectoryInfo(Path.GetDirectoryName(file.FilePath));
            if(string.Equals(parent.Name,"Корзина Kadr RAW",StringComparison.OrdinalIgnoreCase) ||
                string.Equals(parent.Name,"Kadr RAW Trash",StringComparison.OrdinalIgnoreCase))
                throw new IOException(L.F("Снимок уже находится в папке «{0}».",parent.Name));
            var dir=parent.CreateSubdirectory(RollTrash);
            if(((dir.Attributes|File.GetAttributes(file.FilePath))&FileAttributes.ReparsePoint)!=0)
                throw new IOException(L.T("Перенос через ссылку недоступен."));
            string path=Path.Combine(dir.FullName,file.Name);
            for(int i=1; File.Exists(path) || Directory.Exists(path); i++)
                path=Path.Combine(dir.FullName,file.Stem+"_"+i+Path.GetExtension(file.Name));
            File.Move(file.FilePath,path);
            return Path.GetFileName(path);
        }

        void RemoveFromRoll(HashSet<Frame> removed,int first)
        {
            proofCache.Forget(removed);
            foreach(var file in removed)
            {
                Totals(file)[file.Label]--;
                marks.Remove(file.Name);
            }
            foreach(var key in originByJpeg.Where(p=>removed.Contains(p.Key) || removed.Contains(p.Value)).Select(p=>p.Key).ToArray())
                originByJpeg.Remove(key);
            ForgetHistory(removed);
            frames=Frame.Ordered(frames.Where(f=>!removed.Contains(f)),originByJpeg).ToList();
            Rebind(first);
            if(visible.Count==0) State.LastFile="";
            Dirty(true);
        }

        void ShowDeleteErrors(string summary,List<string> errors)
        {
            var panel=new StackPanel { Margin=new Thickness(22) };
            var dialog=Dialog(L.T("Ошибка перемещения в корзину"),panel,476);
            panel.Children.Add(Text(L.T("Не удалось переместить  ·  ")+errors.Count,17));
            var status=Text(summary,13,Muted);
            status.Margin=new Thickness(0,8,0,14); status.TextWrapping=TextWrapping.Wrap;
            panel.Children.Add(status);
            var details=Text(string.Join("\n\n",errors));
            details.TextWrapping=TextWrapping.Wrap;
            panel.Children.Add(new ScrollViewer { Content=details, MaxHeight=190, VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
            var close=Btn(L.T("Закрыть"),()=>dialog.Close());
            close.Margin=new Thickness(0,18,0,0); close.IsCancel=true; close.IsDefault=true;
            panel.Children.Add(close);
            dialog.ShowDialog();
        }

        void DeletePhoto()
        {
            if(edit || busy || deleting || current==null) return;
            var files=SelectedFrames();
            if(files.Length==0) return;
            int first=visible.IndexOf(files[0]);
            if(first<0 || !ConfirmDelete(files) || edit || busy || !files.SequenceEqual(SelectedFrames())) return;
            var roll=frames;
            var removed=new HashSet<Frame>();
            var errors=new List<string>();
            int localCount=0;
            string localName=null;
            var owner=new WindowInteropHelper(Win).Handle;
            deleting=true;
            try
            {
                foreach(var file in files)
                {
                    if(frames!=roll || edit || busy) break;
                    try
                    {
                        try { if(!recycleFile(file.FilePath,owner)) break; }
                        catch(NotSupportedException)
                        {
                            localName=MoveToRollTrash(file);
                            localCount++;
                        }
                        removed.Add(file);
                    }
                    catch(Exception e) { errors.Add(file.Name+"  ·  "+e.Message); }
                }
            }
            finally { deleting=false; }
            if(removed.Count>0 && frames==roll) RemoveFromRoll(removed,first);
            string message=L.F("Перемещено в корзину  ·  {0} из {1}",removed.Count,files.Length);
            if(localCount>0) message+="     «"+RollTrash+"»  ·  "+localCount;
            if(errors.Count>0) { ShowDeleteErrors(message,errors); return; }
            if(files.Length==1 && removed.Count==1)
                message=localCount==0?L.F("В корзине Windows   ·   {0}",files[0].Name):L.F("Перемещено в «{0}»   ·   {1}",RollTrash,localName);
            if(removed.Count>0) Note(message);
        }
    }
}
