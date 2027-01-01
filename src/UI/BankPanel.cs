using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        enum WriteSource { Library, Frame }
        bool cameraChecked, synced, selectingBank;
        // State.CameraMatrices also contains offline copies. Only this connection's
        // verified banks can skip the full scan while the camera is connected.
        readonly bool[] scanned=new bool[7];
        Action pendingBank;
        ComboBox cameraList;
        Button refreshBanks, syncBalance;
        TextBlock bankSource;
        void BankPanel()
        {
            var heading=new DockPanel{Margin=new Thickness(0,0,0,6)};
            bankSource=Text("",11,Muted);
            Dock(heading,bankSource,System.Windows.Controls.Dock.Right);
            var title=Text(L.T("БАНКИ КАМЕРЫ"),11,Muted); title.FontWeight=FontWeights.Bold; heading.Children.Add(title);
            editor.Children.Add(heading);
            var row=new DockPanel();
            refreshBanks=Btn("↻",Probe,L.T("Считать настройки C1–C7 с активной парой ББ каждого банка"));
            refreshBanks.FontSize=16;refreshBanks.Padding=new Thickness(8,1,8,2);refreshBanks.Margin=new Thickness(5,0,0,0);
            Dock(row,refreshBanks,System.Windows.Controls.Dock.Right);
            cameraList=Combo(); cameraList.Name="CameraList"; row.Children.Add(cameraList);
            cameraList.ToolTip=L.T("При первом выборе банка программа временно переключает режимы ББ и запоминает все 14 пар до отключения камеры. Во время чтения не отсоединяйте USB.");
            cameraList.SelectionChanged+=delegate
            {
                if(!selectingBank && cameraList.SelectedIndex>=0) ApplyCameraBank(cameraList.SelectedIndex);
            };
            // Re-selecting a highlighted bank from an older edit does not raise SelectionChanged.
            cameraList.PreviewMouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e)
            {
                if(!cameraList.IsDropDownOpen || selectingBank || cameraList.SelectedIndex<0) return;
                var item=ItemsControl.ContainerFromElement(cameraList,e.OriginalSource as DependencyObject) as ComboBoxItem;
                if(item==null || !item.IsSelected) return;
                int index=cameraList.SelectedIndex;
                e.Handled=true;
                cameraList.IsDropDownOpen=false;
                ApplyCameraBank(index);
            };
            editor.Children.Add(row);
            syncBalance=Btn(L.T("Синхронизация ББ…"),ChooseMatrices,L.T("Сравнить и перенести все 14 пар ББ одного банка или всех C1–C7"));
            syncBalance.Name="SyncBalance"; syncBalance.Margin=new Thickness(0,6,0,0);
            editor.Children.Add(syncBalance);
            RefreshCamera();
        }

        string[] BankNames()
        {
            return State.Camera.Select((r,i)=>"C"+(i+1)+"   ·   "+r.Name).ToArray();
        }
        void RefreshCamera()
        {
            bool available=State.Camera!=null;
            selectingBank=true;
            try
            {
                cameraList.Items.Clear();
                if(available) foreach(var caption in BankNames()) cameraList.Items.Add(caption);
                else cameraList.Items.Add(L.T("Прочитать банки через USB"));
            }
            finally { selectingBank=false; }
            ShowCameraSource(ActiveCameraBank);
            UpdateCameraApply();
            syncBalance.IsEnabled=available && synced && !busy;
            bankSource.Text=synced?L.T("Считаны по USB"):available?L.T("Последняя копия"):L.T("Нажмите ↻");
        }

        // A USB refresh updates the choices only. It never applies a recipe.
        internal void AcceptCamera(Recipe[] values,bool quick=false)
        {
            string source=approvedCamera==null?null:Store.KeyHash(approvedCamera);
            bool sameBody=source!=null && State.CameraSource==source && State.Camera!=null;
            var next=new Recipe[values.Length];
            for(int i=0;i<values.Length;i++)
            {
                bool keep=quick && sameBody && State.CameraMatrices[i] && MatrixSync.MatchesQuick(State.Camera[i],values[i]);
                next[i]=keep?State.Camera[i]:values[i].Copy();
                State.CameraMatrices[i]=!quick || keep;
                scanned[i]=!quick || (keep && trackingCamera && synced && scanned[i]);
            }
            State.Camera=next;
            State.CameraSource=source;
            refreshBeforeBank=false;
            synced=true;
            RefreshCamera(); Titles(); Dirty();
        }

        void CacheFullBank(int index,Recipe snapshot)
        {
            State.Camera[index]=snapshot.Copy();
            scanned[index]=State.CameraMatrices[index]=true;
        }

        void CacheQuickWrite(int index,Recipe saved)
        {
            // The camera verified the new active pair and left the other thirteen
            // alone. Preserve the existing scan's trust, never promote an offline copy.
            var result=saved.Copy();
            if(State.CameraMatrices[index])
            {
                var previous=State.Camera[index];
                result.Shifts=previous.Copy().Shifts;
                result.Red=saved.Red;
                result.Blue=saved.Blue;
                if(saved.HiddenKelvin) result.Kelvin=previous.Kelvin;
                result.HiddenKelvin=false;
            }
            State.Camera[index]=result;
        }

        async void LoadCamera(bool silent)
        {
            if(await ReadCamera(silent) && !silent) Note(L.T("Считаны банки C1–C7. Настройки кадра не изменились."));
        }
        async Task<bool> ReadCamera(bool silent)
        {
            if(busy) return false;
            cameraChecked=true;
            int session=connectionChange;
            Busy(true,false); Activity(L.T("Чтение C1–C7 с камеры…"));
            try
            {
                var values=await Task.Run(delegate
                {
                    using(var c=OpenCamera(automatic:silent)) return CameraBanks.ReadAll(c);
                });
                if(session!=connectionChange) return false;
                AcceptCamera(values,quick:true);
                return true;
            }
            catch(OperationCanceledException) { SetUsbModel(null); }
            catch(Exception e)
            {
                if(session!=connectionChange) return false;
                CameraUnavailable();
                if(silent) Note(L.T("Не удалось прочитать C1–C7. Нажмите «Проверить USB» для подробностей."));
                else Error(e.Message);
            }
            finally { Busy(false,false); }
            return false;
        }

        internal async void ApplyCameraBank(int n,Frame[] others=null)
        {
            if(!EditingFrame || (busy && runningProof==null) || State.Camera==null || n<0 || n>=State.Camera.Length) return;
            // Freeze the selection before waiting for a preview or a full USB read.
            if(others==null) others=OtherSelectedRafs();
            pendingBank=null;
            if(!refreshBeforeBank && (!synced || scanned[n]))
            {
                if(State.CameraMatrices[n]) ApplyRecipe(State.Camera[n],n+1,others);
                else
                {
                    ShowCameraSource(ActiveCameraBank);
                    Note(L.F("Для C{0} ещё нет полной матрицы ББ. Подключите камеру и нажмите ↻.",n+1));
                }
                return;
            }

            var frame=current;
            int request=revision;
            string preset=framePresetId;
            if(runningProof!=null)
            {
                // Never overlap two WPD sessions. The last choice wins during a preview.
                runningProof.Discard=true;
                pendingBank=delegate
                {
                    if(EditingFrame && current==frame && request==revision && preset==framePresetId) ApplyCameraBank(n,others);
                    else ShowCameraSource(ActiveCameraBank);
                };
                return;
            }
            if(refreshBeforeBank)
            {
                string previous=State.CameraSource;
                if(!await ReadCamera(silent:false) || !EditingFrame || current!=frame ||
                    request!=revision || preset!=framePresetId) { Titles(); return; }
                if(previous!=State.CameraSource)
                {
                    Note(L.T("Подключена другая камера. Выберите банк из обновлённого списка."));
                    return;
                }
            }
            int session=connectionChange;
            var expected=MatrixSync.ActiveOnly(State.Camera[n]);
            Busy(true,false);
            Activity(L.F("Чтение 14 пар ББ из C{0}… Не отсоединяйте USB.",n+1));
            try
            {
                var full=await Task.Run(delegate
                {
                    // This explicit selection temporarily changes the bank's WB selector.
                    using(var c=OpenCamera(writingBank:true)) return CameraBanks.ReadMatrix(c,n+1,expected);
                });
                if(session!=connectionChange) return;
                CacheFullBank(n,full);
                Dirty();
                if(!stop && EditingFrame && current==frame && request==revision && preset==framePresetId)
                    ApplyRecipe(full,n+1,others);
            }
            catch(OperationCanceledException) { SetUsbModel(null); }
            catch(Exception e)
            {
                if(session!=connectionChange) return;
                CameraUnavailable();
                Error(L.F("Не удалось применить C{0}. Настройки кадра не изменились. Обновите банки кнопкой ↻.\n{1}",n+1,e.Message));
            }
            finally { Busy(false,false); Titles(); }
        }
        // Reflect the applied source without treating a refresh as a new user choice.
        void ShowCameraSource(int bank)
        {
            selectingBank=true;
            try
            {
                cameraList.SelectedIndex=State.Camera==null?0:bank-1;
                cameraList.Tag=bank>0?"ActiveBank":State.Camera!=null?"ChooseBank":null;
            }
            finally { selectingBank=false; }
        }

        // Existing workspaces can contain unique recipes in the former PC slots.
        // Keep them available as copies without ever binding them to the editor.
        bool HasLocalCopy(int index)
        {
            return State.BankEdited[index] || Store.Encode(State.Banks[index])!=Store.Encode(new Recipe());
        }

        void LocalCopies()
        {
            var panel=new StackPanel {Margin=new Thickness(18)};
            var dialog=Dialog(L.T("Копии на ПК"),panel,450);
            var indices=Enumerable.Range(0,7).Where(HasLocalCopy).ToArray();
            if(indices.Length==0) return;
            var list=Combo(); list.Name="LocalCopies";
            foreach(int n in indices) list.Items.Add("C"+(n+1)+"   ·   "+State.Banks[n].DisplayName);
            panel.Children.Add(list);
            var summary=Text("",13,Muted);
            summary.TextWrapping=TextWrapping.Wrap; summary.Margin=new Thickness(0,10,0,16);
            panel.Children.Add(summary);
            list.SelectionChanged+=delegate
            {
                if(list.SelectedIndex>=0) summary.Text=PresetSummary(State.Banks[indices[list.SelectedIndex]]);
            };
            list.SelectedIndex=0;
            var actions=new DockPanel();
            var cancel=Btn(L.T("Отмена"),()=>dialog.Close()); cancel.IsCancel=true;
            Dock(actions,cancel,System.Windows.Controls.Dock.Right);
            var export=Btn(L.T("Экспорт в .kadr"),delegate
            {
                var copy=State.Banks[indices[list.SelectedIndex]].Copy();
                dialog.Close(); ExportPreset(copy);
            });
            export.Margin=new Thickness(8,0,8,0); Dock(actions,export,System.Windows.Controls.Dock.Right);
            var apply=Btn(L.T("Применить к кадру"),delegate {dialog.DialogResult=true;});
            apply.Name="ApplyLocalCopy"; apply.IsEnabled=EditingFrame;
            actions.Children.Add(apply); panel.Children.Add(actions);
            if(dialog.ShowDialog()==true && EditingFrame && list.SelectedIndex>=0)
                ApplyRecipe(State.Banks[indices[list.SelectedIndex]]);
        }

        bool EditingFrame { get { return edit && current!=null && current.IsRaf; } }

        void UpdateCameraApply()
        {
            cameraList.IsEnabled=EditingFrame && State.Camera!=null && (!busy || runningProof!=null);
        }

        void UpdateFrameWrite()
        {
            UpdateCameraApply();
            writeFrame.Visibility=EditingFrame?Visibility.Visible:Visibility.Collapsed;
            writeFrame.IsEnabled=EditingFrame && !readingSettings && !busy;
        }

        async void SaveToBody(WriteSource origin,Recipe picked=null)
        {
            if(busy || (origin==WriteSource.Library && picked==null && selectedPreset==null) ||
                (origin==WriteSource.Frame && (!EditingFrame || readingSettings))) return;
            // Snapshot the complete editor settings before USB access. DevelopmentSettings()
            // would omit unchanged values that were read from the RAF.
            var frame=current;
            var draft=(origin==WriteSource.Library?(picked??selectedPreset):Active).Copy();
            if(!synced || State.Camera==null)
            {
                if(!await ReadCamera(silent:false)) return;
                if(origin==WriteSource.Frame && (current!=frame || !EditingFrame)) return;
            }
            int session=connectionChange;
            var p=new StackPanel{Margin=new Thickness(20)};
            var w=Dialog(L.T("Запись настроек в камеру"),p,464);
            w.Name="WriteBank";
            var source=Text(origin==WriteSource.Frame?L.F("Кадр   ·   {0}",frame.Name):
                L.F("Рецепт   ·   {0}",draft.DisplayPath),16);
            source.Name="WriteSource"; source.ToolTip=origin==WriteSource.Frame?frame.FilePath:source.Text;
            p.Children.Add(source);
            var summary=Text(PresetSummary(draft,forCamera:true),13,Muted);
            summary.Margin=new Thickness(0,5,0,0); summary.TextWrapping=TextWrapping.Wrap;
            p.Children.Add(summary);
            var slot=Combo(); slot.Name="WriteDestination";
            foreach(var item in BankNames()) slot.Items.Add(item);
            slot.SelectedIndex=Math.Max(0,cameraList.SelectedIndex);
            var field=Field(L.T("Куда записать"),slot,127); field.Margin=new Thickness(0,14,0,5); p.Children.Add(field);
            // A frame has no bank name of its own. Library names may exceed camera limits.
            bool useBankName=origin==WriteSource.Frame || draft.Name==Recipe.DefaultName ||
                (origin==WriteSource.Library && !CameraBanks.ValidName(draft.Name));
            Func<string> bankName=delegate
            {
                string currentName=State.Camera[slot.SelectedIndex].Name;
                return CameraBanks.ValidName(currentName)?currentName:"C"+(slot.SelectedIndex+1);
            };
            var name=new TextBox{Name="WriteName",MaxLength=25,Text=useBankName?bankName():draft.Name};
            p.Children.Add(Field(L.T("Имя в камере"),name,127));
            var full=new CheckBox {Name="IncludeMatrix",Content=L.T("Все 14 пар ББ и температура"),Margin=new Thickness(0,12,0,0)};
            p.Children.Add(full);
            var warning=Text("",13,Muted);
            warning.TextWrapping=TextWrapping.Wrap; warning.Margin=new Thickness(0,10,0,12); p.Children.Add(warning);
            var validation=Text("",12,Gold); validation.TextWrapping=TextWrapping.Wrap;
            validation.Margin=new Thickness(0,0,0,10);p.Children.Add(validation);
            var row=new DockPanel();
            var cancel=Btn(L.T("Отмена"),()=>w.Close());cancel.IsCancel=true;cancel.Margin=new Thickness(7,0,0,0);Dock(row,cancel,System.Windows.Controls.Dock.Right);
            var commit=Btn(L.T("Записать"),delegate{w.DialogResult=true;}); commit.Name="CommitBank";
            commit.Style=(Style)Win.FindResource("accent");row.Children.Add(commit);p.Children.Add(row);
            Action changed=delegate
            {
                bool matrix=full.IsChecked==true;
                commit.Content=matrix?L.T("Считать и сравнить"):L.F("Записать в C{0} и проверить",slot.SelectedIndex+1);
                warning.Text=(matrix?MatrixWarning:L.T("Запишутся имя, параметры съёмки и только активная пара ББ. Остальные сдвиги останутся прежними."))+
                    " "+L.T("Экспозиция, коррекция объектива и параметры «Как снято» в камеру не записываются.");
                try
                {
                    CameraBanks.ValidateName(name.Text.Trim());
                    validation.Text=origin==WriteSource.Library && useBankName?L.T("Имя рецепта не подходит для камеры. Оставьте имя банка или введите своё."):
                        L.T("Имя до 25 символов. Латиница, цифры и знаки.");
                    commit.IsEnabled=slot.SelectedIndex>=0;
                }
                catch(Exception e) { validation.Text=e.Message; commit.IsEnabled=false; }
            };
            full.Click+=delegate {changed();};
            name.TextChanged+=delegate { useBankName=false; changed(); };
            slot.SelectionChanged+=delegate
            {
                if(useBankName && slot.SelectedIndex>=0)
                {
                    name.Text=bankName();
                    useBankName=true;
                }
                changed();
            };
            changed();
            if(w.ShowDialog()!=true || session!=connectionChange || !synced) return;
            int n=slot.SelectedIndex;
            draft.Name=name.Text.Trim();
            if(full.IsChecked==true)
            {
                await CompareMatrices(new[]{n},draft,origin==WriteSource.Frame?frame.Name:L.T("Локальные рецепты"));
                return;
            }
            var previous=State.Camera[n].Copy();
            string backup=Path.Combine(Store.Root,"backups",DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-C"+(n+1)+".kadr");
            Busy(true,false); Activity(L.F("Запись и проверка C{0}…",n+1));
            try
            {
                Store.Save(backup,new PresetFile{Format="KADR/1",Preset=previous});
                var savedBank=await Task.Run(delegate
                {
                    using(var c=OpenCamera(writingBank:true)) return CameraBanks.Save(c,n+1,draft,MatrixSync.ActiveOnly(previous));
                });
                if(session!=connectionChange) return;
                CacheQuickWrite(n,savedBank);
                RefreshCamera(); Titles(); Dirty();
                if(Flush()) Note(L.F("Камера подтвердила C{0}   ·   {1}",n+1,savedBank.Name));
            }
            catch(OperationCanceledException) { SetUsbModel(null); }
            catch(Exception e) { if(session==connectionChange) CameraUnavailable(); Error(L.F("{0}\nПеред следующей записью обновите банки кнопкой ↻.",e.Message)); }
            finally { Busy(false,false); }
        }
    }
}
