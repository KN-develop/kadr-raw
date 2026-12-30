using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        enum WriteSource { WorkingBank, Library, Frame }
        bool cameraChecked, synced;
        ComboBox cameraList;
        Button applyCamera, saveCamera, refreshBanks, syncBalance;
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
            editor.Children.Add(row);
            var actions=new DockPanel{Margin=new Thickness(0,6,0,5)};
            applyCamera=Btn(L.T("Применить на ПК"),ApplyFromBody,L.T("Перенести выбранный пресет камеры в одноимённый рабочий банк на ПК"));
            applyCamera.Padding=new Thickness(6,5,6,5);
            applyCamera.Name="ApplyCamera"; applyCamera.Margin=new Thickness(0,0,6,0); Dock(actions,applyCamera);
            saveCamera=Btn(L.T("Записать банк…"),()=>SaveToBody(WriteSource.WorkingBank),L.T("Записать настройки рабочего банка ПК в выбранный банк камеры"));
            saveCamera.Name="SaveCamera"; actions.Children.Add(saveCamera);
            editor.Children.Add(actions);
            syncBalance=Btn(L.T("Синхронизация ББ…"),ChooseMatrices,L.T("Сравнить и перенести все 14 пар ББ одного банка или всех C1–C7"));
            syncBalance.Name="SyncBalance"; syncBalance.Margin=new Thickness(0,0,0,10);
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
            cameraList.Items.Clear();
            if(available) foreach(var caption in BankNames()) cameraList.Items.Add(caption);
            else cameraList.Items.Add(L.T("Прочитать банки через USB"));
            cameraList.SelectedIndex=available?State.Active:0;
            cameraList.IsEnabled=applyCamera.IsEnabled=available;
            saveCamera.IsEnabled=UsingBank && available && synced && !busy;
            syncBalance.IsEnabled=available && synced && !busy;
            bankSource.Text=synced?L.T("Считаны по USB"):available?L.T("Последняя копия"):L.T("Нажмите ↻");
        }

        // Reading the camera must never discard custom shifts or a user's working copy.
        internal void AcceptCamera(Recipe[] values)
        {
            string before=Store.Encode(Active);
            string empty=Store.Encode(new Recipe());
            for(int i=0;i<7;i++)
            {
                if(State.BankEdited[i]) continue;
                string local=Store.Encode(State.Banks[i]);
                string prior=State.Camera==null ? empty : Store.Encode(State.Camera[i]);
                if(local==prior) State.Banks[i]=values[i].Copy();
                else State.BankEdited[i]=true;
            }
            CacheCamera(values);
            Sync();
            if(before!=Store.Encode(Active)) SettingsChanged(false);
        }

        // Direct writes from a frame or the library leave the PC banks intact.
        void CacheCamera(Recipe[] values)
        {
            State.Camera=values.Select(MatrixSync.ActiveOnly).ToArray();
            synced=true;
            RefreshCamera(); Dirty();
        }

        async void LoadCamera(bool silent)
        {
            await ReadCamera(silent,directWrite:false);
        }
        async Task<bool> ReadCamera(bool silent,bool directWrite)
        {
            if(busy) return false;
            cameraChecked=true;
            Busy(true,false); Activity(L.T("Чтение C1–C7 с камеры…"));
            try
            {
                var values=await Task.Run(delegate
                {
                    using(var c=OpenCamera(automatic:silent)) return CameraBanks.ReadAll(c);
                });
                if(directWrite) CacheCamera(values);
                else AcceptCamera(values);
                if(!silent && !directWrite) Note(L.T("Прочитаны все семь банков камеры. Рабочие правки сохранены."));
                return true;
            }
            catch(OperationCanceledException) { SetUsbModel(null); }
            catch(Exception e)
            {
                synced=false; RefreshCamera(); SetUsbModel(null);
                if(silent) Note(L.T("Не удалось прочитать C1–C7. Нажмите «Проверить USB» для подробностей."));
                else Error(e.Message);
            }
            finally { Busy(false,false); }
            return false;
        }

        void ApplyFromBody()
        {
            int n=cameraList.SelectedIndex;
            if((busy && runningProof==null) || State.Camera==null || n<0) return;
            var target=State.Camera[n];
            if(State.BankEdited[n] && !IsSaved(State.Banks[n]) &&
                !Confirm(L.F("Загрузить «{0}» в C{1} на ПК? Локальные правки этого банка будут заменены. Сдвиги остальных режимов ББ сохранятся.",target.Name,n+1))) return;
            var copy=target.Copy();
            foreach(var pair in State.Banks[n].Shifts.Where(p=>p.Mode!=target.WB))
            {
                var to=copy.Pair(pair.Mode); to.R=pair.R; to.B=pair.B;
            }
            if(target.WB!=0x8007) copy.Kelvin=State.Banks[n].Kelvin;
            State.Banks[n]=copy;
            State.BankEdited[n]=Store.Encode(copy)!=Store.Encode(target);
            Switch(n); Note(L.F("Применён C{0}   ·   {1}",n+1,target.Name));
        }
        bool IsSaved(Recipe r)
        {
            string data=Store.Encode(r);
            return data==Store.Encode(new Recipe()) || State.Presets.Any(p=>p.Name==r.Name && Store.Encode(p)==data) ||
                (State.Camera!=null && State.Camera.Any(p=>p.Name==r.Name && Store.Encode(p)==data));
        }

        bool EditingFrame { get { return !UsingBank && current!=null && current.IsRaf; } }

        void UpdateFrameWrite()
        {
            writeFrame.Visibility=EditingFrame?Visibility.Visible:Visibility.Collapsed;
            writeFrame.IsEnabled=EditingFrame && !readingSettings && !busy;
        }

        async void SaveToBody(WriteSource origin)
        {
            if(busy || (origin==WriteSource.WorkingBank && !UsingBank) ||
                (origin==WriteSource.Library && selectedPreset==null) ||
                (origin==WriteSource.Frame && (!EditingFrame || readingSettings))) return;
            // Snapshot the complete editor settings before USB access. DevelopmentSettings()
            // would omit unchanged values that were read from the RAF.
            bool direct=origin!=WriteSource.WorkingBank;
            var frame=current;
            var draft=(origin==WriteSource.Library?selectedPreset:Active).Copy();
            if(!synced || State.Camera==null)
            {
                if(!direct || !await ReadCamera(silent:false,directWrite:true)) return;
                if(origin==WriteSource.Frame && (current!=frame || !EditingFrame)) return;
            }
            var p=new StackPanel{Margin=new Thickness(20)};
            var w=Dialog(L.T("Запись настроек в камеру"),p,464);
            w.Name="WriteBank";
            var source=Text(origin==WriteSource.Frame?L.F("Кадр   ·   {0}",frame.Name):
                origin==WriteSource.Library?L.F("Рецепт   ·   {0}",draft.DisplayPath):
                L.F("Записать настройки из рабочего C{0}",State.Active+1),16);
            source.Name="WriteSource"; source.ToolTip=origin==WriteSource.Frame?frame.FilePath:source.Text;
            p.Children.Add(source);
            if(direct)
            {
                var summary=Text(PresetSummary(draft,forCamera:true),13,Muted);
                summary.Margin=new Thickness(0,5,0,0); summary.TextWrapping=TextWrapping.Wrap;
                p.Children.Add(summary);
            }
            var slot=Combo(); slot.Name="WriteDestination";
            foreach(var item in BankNames()) slot.Items.Add(item);
            slot.SelectedIndex=cameraList.SelectedIndex<0 ? State.Active : cameraList.SelectedIndex;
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
            if(w.ShowDialog()!=true) return;
            int n=slot.SelectedIndex;
            draft.Name=name.Text.Trim();
            if(full.IsChecked==true) { await CompareMatrices(new[]{n},draft,origin); return; }
            var previous=State.Camera[n].Copy();
            string backup=Path.Combine(Store.Root,"backups",DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-C"+(n+1)+".kadr");
            Busy(true,false); Activity(L.F("Запись и проверка C{0}…",n+1));
            try
            {
                Store.Save(backup,new PresetFile{Format="KADR/1",Preset=previous});
                var savedBank=await Task.Run(delegate
                {
                    using(var c=OpenCamera(writingBank:true)) return CameraBanks.Save(c,n+1,draft,previous);
                });
                var all=State.Camera.Select(x=>x.Copy()).ToArray(); all[n]=savedBank;
                if(direct) CacheCamera(all);
                else AcceptCamera(all);
                cameraList.SelectedIndex=n;
                if(Flush()) Note(L.F("Камера подтвердила C{0}   ·   {1}",n+1,savedBank.Name));
            }
            catch(OperationCanceledException) { SetUsbModel(null); }
            catch(Exception e) { synced=false;RefreshCamera();SetUsbModel(null);Error(L.F("{0}\nПеред следующей записью обновите банки кнопкой ↻.",e.Message)); }
            finally { Busy(false,false); }
        }
    }
}
