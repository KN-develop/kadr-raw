using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        static string RollTrash { get { return L.T("Корзина Kadr RAW"); } }
        bool deleting;
        internal bool Deleting { get { return deleting; } }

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
            var checkOptions=new bool?[] { null,true,false };
            var checkRaf=Combo();
            checkRaf.Name="CheckRafOnOpen";
            checkRaf.Items.Add(L.T("Спрашивать"));
            checkRaf.Items.Add(L.T("Проверять"));
            checkRaf.Items.Add(L.T("Не проверять"));
            checkRaf.SelectedIndex=Array.IndexOf(checkOptions,State.CheckRafOnOpen);
            var checkRow=Field(L.T("Проверка RAF при открытии папки"),checkRaf,232);
            checkRow.Margin=new Thickness(0,14,0,0); panel.Children.Add(checkRow);
            var experimental=new CheckBox { Name="ExperimentalFeatures", Content=L.T("Включить экспериментальные функции"),
                IsChecked=State.ExperimentalFeatures, Margin=new Thickness(0,12,0,0),
                IsEnabled=!busy && !ApplyingPhotoEdits && !readingImageSave && !(Editing && Cropping) };
            panel.Children.Add(experimental);
            panel.Children.Add(SeparatorLine());
            panel.Children.Add(Text(L.T("Удаление фотографий"),17));
            var confirm=new CheckBox { Name="ConfirmDeletion", Content=L.T("Подтверждать удаление фотографий"),
                IsChecked=!State.SkipDeleteConfirmation, Margin=new Thickness(0,14,0,6) };
            panel.Children.Add(confirm);
            var hint=Text(L.T("Без подтверждения файлы сразу перемещаются в корзину. В «Конвертации» можно удалить только JPEG."),13,Muted);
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
            bool? checkOnOpen=checkOptions[checkRaf.SelectedIndex];
            int gbLimit=sizes[limit.SelectedIndex];
            bool limitChanged=State.ProofCacheGB!=gbLimit;
            bool enable=experimental.IsChecked==true;
            if(!limitChanged && State.ExperimentalFeatures==enable && State.CheckRafOnOpen==checkOnOpen &&
                State.SkipDeleteConfirmation==(confirm.IsChecked!=true) && next==L.Language) return;
            if(!enable && Editing)
            {
                Mode(WorkspaceMode.Cull);
                if(Editing) return; // Could not save pending adjustments.
            }
            State.ExperimentalFeatures=enable;
            Show("Editing",enable);
            State.CheckRafOnOpen=checkOnOpen;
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
                var count=Text(files.Any(f=>f.IsRaster && !f.IsJpeg)?
                    L.F("Выбрано файлов  ·  {0}      RAW  ·  {1}      JPG+  ·  {2}",files.Length,raw,files.Length-raw):
                    L.F("Выбрано файлов  ·  {0}      RAW  ·  {1}      JPEG  ·  {2}",files.Length,raw,files.Length-raw),14,Gold);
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

        void RemoveFromRoll(HashSet<Frame> removed,int first,Frame[] retain)
        {
            // Capture the displayed JPEG's source before rebuilding the pairs.
            // Deleting another card from its context menu should not move focus.
            var source=edit && removed.Contains(current)?SourceFor(current):null;
            if(source!=null && frames.Contains(source))
            {
                if(!MatchesType(source)) fileFilter=FileFilter.All;
                if(!MatchesLabel(source.Label)) labelFilter.Clear();
                retain=new[]{source};
            }
            foreach(var key in originByJpeg.Where(p=>removed.Contains(p.Key) || removed.Contains(p.Value)).Select(p=>p.Key).ToArray())
                originByJpeg.Remove(key);
            ForgetHistory(removed);
            frames=Frame.Ordered(frames,originByJpeg).ToList();
            Rebind(first,retain);
            if(visible.Count==0 || (current==null && removed.Any(f=>f.Name==State.LastFile))) State.LastFile="";
            Dirty(true);
        }

        void RemoveCard(Frame file)
        {
            rafScan.Forget(file);
            if(file.IsRaf) rafCount--;
            // Removing through WPF's view updates the bound list and its recycled
            // containers in place. Rebuild pairing and select a neighbour only once.
            int position=visible.IndexOf(file);
            binding=true;
            try { ((IEditableCollectionView)strip.Items).RemoveAt(position); }
            finally { binding=false; }
            if(visible!=frames) frames.Remove(file);
            CountFrame(file,-1);
            marks.Remove(file.Name);
            if(position<index) index--;
            else if(position==index) index=-1;
            T("Counter").Text=(index<0?"—":(index+1).ToString())+" / "+visible.Count;
            UpdateFilters();
        }

        void DeleteProgress(Frame[] files,int processed)
        {
            Q<ProgressBar>("OperationProgress").Value=processed;
            string progress=L.F("Перемещение в корзину  ·  {0} из {1}",processed,files.Length);
            T("Activity").Text=progress;
            T("Status").Text=processed<files.Length?progress+"    ·    "+files[processed].Name:progress;
            if(processed<files.Length && !fullscreen) strip.ScrollIntoView(files[processed]);
            int count=strip.SelectedItems.Count;
            string selection=L.F("Выбрано {0}",count);
            B("SelectionSummary").Content=B("FullscreenSelection").Content=selection;
            T("DeleteCaption").Text=L.T("Удалить в корзину")+" ("+count+")";
        }

        // Shell file operations require STA. A single worker owns all native
        // calls in a batch, leaving the dispatcher free to paint and accept Stop.
        static Task RunDeletion(Action move)
        {
            var finished=new TaskCompletionSource<bool>();
            var worker=new Thread(delegate()
            {
                try { move(); finished.SetResult(true); }
                catch(Exception e) { finished.SetException(e); }
            }) { IsBackground=true };
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
            return finished.Task;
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

        bool CanDeletePhotos { get { return !busy && !deleting && !readingFolder && !Cropping && !PastingAdjustments; } }

        Frame[] DeleteTargets(Frame[] selection)
        {
            return edit?selection.Where(f=>f.IsJpeg).ToArray():selection;
        }

        void DeletePhoto()
        {
            DeletePhotos(DeleteTargets(SelectedFrames()));
        }

        async void DeletePhotos(Frame[] files)
        {
            if(!CanDeletePhotos || files.Length==0 || (edit && files.Any(f=>!f.IsJpeg))) return;
            if(!CommitAdjustments()) return;
            bool develop=edit;
            var selection=SelectedFrames();
            int first=visible.IndexOf(files[0]);
            if(first<0 || !ConfirmDelete(files) || edit!=develop || !CanDeletePhotos ||
                !selection.SequenceEqual(SelectedFrames()) || !visible.Contains(files[0])) return;
            // Preserve a selected RAF in Develop and the existing selection when
            // the context menu targets a card outside it.
            var retain=selection.Except(files).ToArray();
            bool batch=files.Length>1;
            var removed=new HashSet<Frame>();
            var errors=new List<string>();
            int localCount=0;
            string localName=null;
            var owner=batch?IntPtr.Zero:new WindowInteropHelper(Win).Handle;
            var ui=Win.Dispatcher;
            Action move=delegate
            {
                for(int i=0;i<files.Length;i++)
                {
                    if(batch && stop) break;
                    var file=files[i];
                    try
                    {
                        // A queued file may have been replaced while earlier moves ran.
                        var info=new FileInfo(file.FilePath);
                        if(!info.Exists || (file.WriteUtcTicks!=0 &&
                            (info.Length!=file.Length || info.LastWriteTimeUtc.Ticks!=file.WriteUtcTicks)))
                            throw new IOException(L.F("Файл изменился или недоступен. Откройте папку заново.   ·   {0}",file.Name));
                        try { if(!recycleFile(file.FilePath,owner)) break; }
                        catch(NotSupportedException)
                        {
                            localName=MoveToRollTrash(file);
                            localCount++;
                        }
                        removed.Add(file);
                    }
                    catch(Exception e) { errors.Add(file.Name+"  ·  "+e.Message); }
                    if(batch)
                    {
                        // Publish the result before moving the next file. Background
                        // priority lets pending input and layout work run first.
                        ui.Invoke(DispatcherPriority.Background,new Action(delegate
                        {
                            if(removed.Contains(file)) RemoveCard(file);
                            DeleteProgress(files,i+1);
                        }));
                    }
                }
                if(removed.Count>0) proofCache.Forget(removed);
            };

            var bar=Q<ProgressBar>("OperationProgress");
            deleting=true;
            try
            {
                if(batch)
                {
                    bar.IsIndeterminate=false; bar.Maximum=files.Length;
                    Show("BatchShield",true); Show("StatusBar",true);
                    Busy(true,true);
                    DeleteProgress(files,0);
                    await RunDeletion(move);
                }
                else
                {
                    move();
                    if(removed.Count!=0) RemoveCard(files[0]);
                }
            }
            catch(Exception e) { errors.Add(e.Message); }
            finally
            {
                deleting=false;
                if(batch)
                {
                    Show("BatchShield",false); Show("StatusBar",!fullscreen);
                    bar.Value=0; bar.IsIndeterminate=true;
                    Busy(false,false);
                }
            }
            if(removed.Count>0) RemoveFromRoll(removed,selection.Length==0?-1:first,retain);
            if(removed.Count>0) DisplayRafCheck();
            string message=L.F("Перемещено в корзину  ·  {0} из {1}",removed.Count,files.Length);
            if(localCount>0) message+="     «"+RollTrash+"»  ·  "+localCount;
            if(errors.Count>0)
            {
                if(!batch) { ShowDeleteErrors(message,errors); return; }
                message+="    ·    "+L.T("Не удалось переместить  ·  ")+errors.Count;
                T("Status").Text=message;
                T("Status").ToolTip=string.Join("\n",errors);
            }
            if(files.Length==1 && removed.Count==1)
                message=localCount==0?L.F("В корзине Windows   ·   {0}",files[0].Name):L.F("Перемещено в «{0}»   ·   {1}",RollTrash,localName);
            if(removed.Count>0 || batch) Note(message);
        }
    }
}
