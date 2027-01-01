using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        static string MatrixWarning
        {
            get { return L.T("Экспериментальная функция. Для чтения камера временно переключит режимы ББ. Не выключайте камеру и не отсоединяйте USB до завершения операции."); }
        }

        async void ChooseMatrices()
        {
            if(busy || !synced || State.Camera==null) return;
            var panel=new StackPanel {Margin=new Thickness(20)};
            var dialog=Dialog(L.T("Синхронизация ББ"),panel,464);
            dialog.Name="MatrixScope";
            var slots=Combo(); slots.Name="MatrixSlots";
            foreach(var name in BankNames()) slots.Items.Add(name);
            slots.Items.Add(L.T("Все C1–C7   ·   98 пар"));
            slots.SelectedIndex=Math.Max(0,cameraList.SelectedIndex);
            panel.Children.Add(Field(L.T("Банк камеры"),slots,112));
            var hint=Text(L.T("Сравните баланс белого с локальными копиями. Синхронизация не изменяет настройки открытого кадра."));
            hint.TextWrapping=TextWrapping.Wrap; hint.Margin=new Thickness(0,12,0,10); panel.Children.Add(hint);
            var note=Text(MatrixWarning,13,Gold);
            note.TextWrapping=TextWrapping.Wrap; panel.Children.Add(note);
            var row=new DockPanel {Margin=new Thickness(0,18,0,0)};
            var cancel=Btn(L.T("Отмена"),()=>dialog.Close()); cancel.IsCancel=true; cancel.Margin=new Thickness(8,0,0,0);
            Dock(row,cancel,System.Windows.Controls.Dock.Right);
            var read=Btn(L.T("Считать и сравнить"),delegate {dialog.DialogResult=true;});
            read.Name="ReadMatrices"; read.Style=(Style)Win.FindResource("accent");
            row.Children.Add(read); panel.Children.Add(row);
            if(dialog.ShowDialog()!=true || slots.SelectedIndex<0) return;
            await CompareMatrices(slots.SelectedIndex==7 ? Enumerable.Range(0,7).ToArray() : new[]{slots.SelectedIndex},null);
        }

        void MatrixProgress(string message)
        {
            Win.Dispatcher.Invoke(()=>Activity(message));
            if(stop) throw new OperationCanceledException(L.T("Остановлено"));
        }

        static Grid ComparisonRow(string label,string local,string camera,bool header=false,bool pair=false)
        {
            bool differs=!header && local!=camera;
            var row=new Grid {Background=differs?Ink("#302C29"):null,Margin=new Thickness(0,0,0,1)};
            foreach(int width in new[]{38,31,31})
                row.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(width,GridUnitType.Star)});
            int i=0;
            foreach(string value in new[]{label,local,camera})
            {
                var cell=Text(value,13,header?Muted:differs && i>0?Gold:Light);
                cell.Margin=new Thickness(9,4,4,4);
                cell.ToolTip=value;
                if(header) cell.FontWeight=FontWeights.SemiBold;
                if(pair && i>0) cell.FontFamily=new System.Windows.Media.FontFamily("Consolas");
                if(!header && i>0) cell.TextWrapping=TextWrapping.Wrap;
                Grid.SetColumn(cell,i++); row.Children.Add(cell);
            }
            return row;
        }

        static string ShiftText(Shift pair)
        {
            return "R "+Signed(pair.R).PadLeft(2)+"    B "+Signed(pair.B).PadLeft(2);
        }

        static string ModeText(int mode)
        {
            return mode==Recipe.Shot?L.T("Как снято"):Recipe.ModeNames[Array.IndexOf(Recipe.Modes,mode)];
        }

        // null cancels the comparison, false imports to the PC, true writes to USB.
        bool? PreviewMatrices(MatrixSync[] banks,string directSource)
        {
            bool includeSettings=directSource!=null;
            bool missingCopy=!includeSettings && banks.Any(b=>!HasLocalCopy(b.Number-1));
            var root=new DockPanel {Margin=new Thickness(18)};
            var dialog=Dialog(L.T("Сравнение баланса белого"),root,688);
            dialog.Name="MatrixPreview";
            dialog.SizeToContent=SizeToContent.Manual;
            dialog.Height=Math.Min(740,SystemParameters.WorkArea.Height*.94);
            string scope=banks.Length==1?"C"+banks[0].Number:"C1–C7";
            var header=new StackPanel();
            var title=Text(scope+"    ·    "+L.F("Различия в парах R/B   ·   {0} из {1}",banks.Sum(b=>b.DifferentPairs),banks.Length*Recipe.Modes.Length),16);
            title.FontWeight=FontWeights.SemiBold;
            header.Children.Add(title);
            var tabs=new UniformGrid {Rows=1,Columns=banks.Length,Margin=new Thickness(0,12,0,0)};
            if(banks.Length>1) header.Children.Add(tabs);
            var captions=new StackPanel {Margin=new Thickness(0,8,0,0)};
            header.Children.Add(captions);
            Dock(root,header,System.Windows.Controls.Dock.Top);
            var footer=new StackPanel {Margin=new Thickness(0,10,0,0)};
            var warning=Text("",13,Gold); warning.Name="ResetWarning"; warning.TextWrapping=TextWrapping.Wrap;
            warning.Margin=new Thickness(0,0,0,6); footer.Children.Add(warning);
            var note=Text("",13,Muted); note.TextWrapping=TextWrapping.Wrap;
            note.Margin=new Thickness(0,0,0,12); footer.Children.Add(note);
            var actions=new DockPanel();
            footer.Children.Add(actions);
            Dock(root,footer,System.Windows.Controls.Dock.Bottom);
            var rows=new StackPanel();
            var scroll=new ScrollViewer {Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            root.Children.Add(scroll);
            Action<MatrixSync> display=delegate(MatrixSync bank)
            {
                foreach(Button tab in tabs.Children) Highlight(tab,(int)tab.Tag==bank.Number);
                captions.Children.Clear(); rows.Children.Clear(); scroll.ScrollToTop();
                var local=bank.Local; var body=bank.Body;
                var sourceLabel=directSource??(HasLocalCopy(bank.Number-1)?L.F("ПК   ·   C{0}",bank.Number):L.T("Нет копии на ПК"));
                captions.Children.Add(ComparisonRow(L.T("Режим ББ"),sourceLabel,L.F("Камера   ·   C{0}",bank.Number),true));
                rows.Children.Add(ComparisonRow(L.T("Имя банка"),local.DisplayName,body.Name,!includeSettings));
                rows.Children.Add(ComparisonRow(L.T("Активный режим"),ModeText(local.WB),ModeText(body.WB)));
                rows.Children.Add(ComparisonRow(L.T("Температура"),local.Kelvin+" K",body.Kelvin+" K"));
                var labels=Recipe.ModeNames;
                for(int i=0;i<Recipe.Modes.Length;i++)
                {
                    int mode=Recipe.Modes[i];
                    rows.Children.Add(ComparisonRow(labels[i],ShiftText(local.Pair(mode)),ShiftText(body.Pair(mode)),pair:true));
                }
            };
            foreach(var bank in banks)
            {
                var button=Btn("C"+bank.Number+(bank.ChangesCamera || bank.Local.WB!=bank.Body.WB?"  •":""),()=>display(bank));
                button.Tag=bank.Number; button.Margin=new Thickness(2,0,2,0); tabs.Children.Add(button);
            }
            display(banks[0]);

            bool? write=null;
            var cancel=Btn(L.T("Отмена"),()=>dialog.Close()); cancel.IsCancel=true; cancel.Margin=new Thickness(8,0,0,0);
            Dock(actions,cancel,System.Windows.Controls.Dock.Right);
            var choose=new UniformGrid {Rows=1,Columns=2};
            var confirm=Btn("",delegate {dialog.DialogResult=true;});
            confirm.Name="ConfirmTransfer"; confirm.Style=(Style)Win.FindResource("accent");
            var back=new Button {Content=L.T("Назад")};
            back.Margin=new Thickness(8,0,0,0); Dock(actions,back,System.Windows.Controls.Dock.Right);
            var action=new Grid(); action.Children.Add(choose); action.Children.Add(confirm); actions.Children.Add(action);
            Action<bool?> show=delegate(bool? toCamera)
            {
                write=toCamera;
                bool deciding=!toCamera.HasValue;
                warning.Visibility=Visibility.Collapsed;
                choose.Visibility=deciding?Visibility.Visible:Visibility.Collapsed;
                confirm.Visibility=deciding?Visibility.Collapsed:Visibility.Visible;
                back.Visibility=deciding || includeSettings?Visibility.Collapsed:Visibility.Visible;
                if(deciding)
                {
                    note.Text=missingCopy?L.T("Сначала сохраните копии выбранных банков через «Камера → ПК»."):
                        L.F("Перенос затронет {0}. Изменятся только сдвиги ББ, температура и активный режим. Выберите направление.",scope);
                    return;
                }
                if(toCamera.Value)
                {
                    int resets=banks.Sum(b=>b.Local.Shifts.Count(p=>p.R==0 && p.B==0 &&
                        (b.Body.Pair(p.Mode).R!=0 || b.Body.Pair(p.Mode).B!=0)));
                    note.Text=includeSettings?L.F("В {0} будут записаны имя, параметры съёмки, все 14 пар ББ и температура.",scope):
                        L.F("Заменить баланс белого в камере для {0}? Имена и другие настройки сохранятся.",scope);
                    if(resets>0)
                    {
                        warning.Text=L.F("Сброс до R 0 и B 0   ·   {0} из {1} пар. При быстром чтении ПК получает только активную пару. Чтобы сохранить остальные, сначала перенесите их с камеры.",resets,banks.Length*Recipe.Modes.Length);
                        warning.Visibility=Visibility.Visible;
                    }
                    if(banks.Any(b=>b.Local.WB==Recipe.Shot)) note.Text+=" "+L.T("«Как снято» оставит активный режим камеры.");
                    confirm.Content=banks.Length==1?L.F("Записать в C{0} и проверить",banks[0].Number):L.T("Записать в C1–C7 и проверить");
                }
                else
                {
                    note.Text=L.F("Заменить все сдвиги ББ, температуру и активный режим в {0} на ПК данными камеры?",scope);
                    confirm.Content=L.F("Перенести в {0} на ПК",scope);
                }
                note.Text+=" "+L.T("Исходные значения сохранятся в data/backups.");
            };
            var read=Btn(L.T("Камера → ПК"),()=>show(false));
            read.Name="ToPC"; read.Margin=new Thickness(0,0,4,0); choose.Children.Add(read);
            var send=Btn(L.T("ПК → камера…"),()=>show(true));
            send.IsEnabled=!missingCopy && banks.Any(b=>b.ChangesCamera);
            send.Name="ToCamera"; send.Margin=new Thickness(4,0,0,0); choose.Children.Add(send);
            back.Click+=delegate {show(null);};
            show(includeSettings?(bool?)true:null);
            return dialog.ShowDialog()==true?write:null;
        }

        async Task CompareMatrices(int[] indices,Recipe fullRecipe,string directSource=null)
        {
            if(busy || !synced || State.Camera==null) return;
            int session=connectionChange;
            bool includeSettings=fullRecipe!=null;
            var locals=indices.Select(i=>(fullRecipe??State.Banks[i]).Copy()).ToArray();
            var expected=indices.Select(i=>MatrixSync.ActiveOnly(State.Camera[i])).ToArray();
            var stopCaption=B("Stop").Content;
            B("Stop").Content=L.T("Остановить после банка");
            Busy(true,indices.Length>1);
            try
            {
                var banks=await Task.Run(delegate
                {
                    // Even the comparison writes the mode selector. It must
                    // never run against a device swapped after the quick read.
                    using(var c=OpenCamera(writingBank:true))
                    {
                        var result=new MatrixSync[indices.Length];
                        for(int i=0;i<indices.Length;i++)
                        {
                            int number=indices[i]+1;
                            MatrixProgress(L.F("Чтение 14 пар ББ из C{0}…",number));
                            result[i]=new MatrixSync(number,locals[i],CameraBanks.ReadMatrix(c,number,expected[i]));
                        }
                        return result;
                    }
                });
                if(session!=connectionChange) return;
                // Reading the comparison has already verified the full bank. Reuse
                // it for selection even if the user declines to transfer anything.
                foreach(var bank in banks) CacheFullBank(bank.Number-1,bank.Body);
                Titles(); Dirty();
                if(stop) { Note(L.T("Остановлено")); return; }
                var direction=PreviewMatrices(banks,directSource);
                if(!direction.HasValue || session!=connectionChange) return;
                if(!direction.Value)
                {
                    // The local copies stay untouched until every bank was backed up.
                    foreach(var bank in banks)
                        if(Store.Encode(State.Banks[bank.Number-1])!=Store.Encode(bank.Local))
                            throw new InvalidOperationException(L.T("Банк изменился. Повторите чтение ББ."));
                    MatrixSync.Backup(banks,false);
                    foreach(var bank in banks)
                    {
                        int n=bank.Number-1;
                        State.Banks[n]=HasLocalCopy(n)?MatrixSync.WithBalance(bank.Local,bank.Body):bank.Body.Copy();
                        State.BankEdited[n]=true;
                    }
                    Titles(); Dirty();
                    if(Flush()) Note(L.F("Камера → ПК   ·   {0} пар ББ",banks.Length*Recipe.Modes.Length));
                    return;
                }

                var saved=await Task.Run(delegate
                {
                    using(var c=OpenCamera(writingBank:true))
                        return MatrixSync.Write(c,banks,includeSettings,MatrixProgress);
                });
                if(session!=connectionChange) return;
                for(int i=0;i<indices.Length;i++)
                    CacheFullBank(indices[i],saved[i]);
                RefreshCamera(); Titles(); Dirty();
                if(Flush()) Note(L.F("Камера подтвердила {0} пар ББ.",banks.Length*Recipe.Modes.Length));
            }
            catch(OperationCanceledException) { if(stop) Note(L.T("Остановлено")); }
            catch(Exception e)
            {
                if(session==connectionChange) CameraUnavailable();
                Error(L.F("{0}\nПеред следующей записью обновите банки кнопкой ↻.",e.Message));
            }
            finally { B("Stop").Content=stopCaption; Busy(false,false); }
        }
    }
}
