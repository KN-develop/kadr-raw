using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Shapes;
using Microsoft.Win32;
using Path=System.IO.Path;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        // Camera banks and saved recipes are sources, never live editor state.
        readonly FrameEdits frameEdits=new FrameEdits();
        Recipe frameRecipe=new Recipe(), frameOriginal;
        int bankOrigin;
        string framePresetId;
        bool readingSettings, frameEdited;
        internal Recipe Active { get { return frameRecipe; } }
        internal int ActiveCameraBank
        {
            get { return FrameEdits.LinkedBank(Active,bankOrigin,State.Camera); }
        }
        internal Recipe ActiveLocalPreset { get { return State.PresetById(framePresetId); } }
        internal bool LocalPresetModified
        {
            get { var localPreset=ActiveLocalPreset; return localPreset!=null && !Active.SameAdjustments(localPreset); }
        }
        internal Recipe DevelopmentSettings() { return Active.ChangesFrom(frameOriginal); }
        StackPanel editor;
        readonly List<Action> sync=new List<Action>();
        Recipe selectedPreset;
        Button browsePresets,writePreset,writeFrame;
        TextBlock presetName, presetFolder, emptyLibrary;
        DockPanel presetRow;
        TextBlock frameTitle,wbCount;
        Button load,resetSettings;
        Canvas mesh;
        Border pin;
        StackPanel shifts;
        Grid tempRow;
        TextBlock rText,bText;
        bool updating;
        int revision;
        static string Signed(double n) { return n>0?"+"+n.ToString("0.##"):n.ToString("0.##"); }
        static string ExposureLabel(int thirds)
        {
            if(thirds==0) return "0";
            int whole=Math.Abs(thirds)/3, part=Math.Abs(thirds)%3;
            string sign=thirds<0?"−":"+";
            if(part==0) return sign+whole;
            return sign+(whole==0?"":whole+" ")+part+"/3";
        }
        static UIElement SeparatorLine()
        {
            return new Border{Height=1,Background=Ink("#393B40"),Margin=new Thickness(0,14,0,13)};
        }
        void Section(string title)
        {
            editor.Children.Add(SeparatorLine());
            var t=Text(title,11,Muted); t.FontWeight=FontWeights.Bold; t.Margin=new Thickness(0,0,0,7); editor.Children.Add(t);
        }
        static Grid Field(string title,UIElement control,double width=141)
        {
            var row=new Grid {Margin=new Thickness(0,3,0,3)};
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(width)});
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(Text(title,13,Ink("#CDD0D6")));
            Grid.SetColumn(control,1); row.Children.Add(control);
            return row;
        }
        static ComboBox Combo()
        {
            var box=new ComboBox { IsTextSearchEnabled=true };
            box.PreviewMouseWheel+=delegate(object sender,MouseWheelEventArgs e)
            {
                if(box.IsDropDownOpen) return;
                e.Handled=true;
                var parent=VisualTreeHelper.GetParent(box) as UIElement;
                if(parent!=null) parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice,e.Timestamp,e.Delta) { RoutedEvent=UIElement.MouseWheelEvent });
            };
            // Return keyboard input to the photo window after choosing a setting.
            box.DropDownClosed+=delegate
            {
                var window=Window.GetWindow(box);
                if(window!=null && window.IsActive) Keyboard.Focus(window);
            };
            return box;
        }
        ComboBox Choice(string title,Func<Recipe,int> get,Action<Recipe,int> set,string[] labels,int[] codes=null,bool source=true)
        {
            int[] values=codes??Enumerable.Range(0,labels.Length).ToArray();
            var box=Combo();
            if(source) { values=new[]{Recipe.Shot}.Concat(values).ToArray(); box.Items.Add(L.T("Как снято")); }
            foreach(string l in labels) box.Items.Add(l);
            if(title==null) editor.Children.Add(box);
            else editor.Children.Add(Field(title,box));
            sync.Add(delegate { box.SelectedIndex=Array.IndexOf(values,get(Active)); });
            box.SelectionChanged+=delegate
            {
                if(updating || box.SelectedIndex<0) return;
                int value=values[box.SelectedIndex];
                ChangeParameter(r=>set(r,value));
                RefreshWB();
            };
            return box;
        }
        void Range(string title,Func<Recipe,int> get,Action<Recipe,int> set,int low,int high,double factor=1)
        {
            int[] steps=Enumerable.Range(low,high-low+1).ToArray();
            Choice(title,get,set,steps.Select(v=>Signed(v*factor)).ToArray(),steps);
        }
        void MakeEditor()
        {
            sync.Clear();
            editor=Q<StackPanel>("EditPane");
            BankPanel();
            Q<Border>("Inspector").SizeChanged+=delegate(object sender,SizeChangedEventArgs e)
            {
                if(!e.WidthChanged) return;
                bool compact=e.NewSize.Width<308;
                editor.Margin=compact?new Thickness(8,15,8,22):new Thickness(16,15,16,22);
                syncBalance.FontSize=e.NewSize.Width<324?12:13;
                syncBalance.Content=compact?L.T("Сверить ББ…"):L.T("Синхронизация ББ…");
            };
            Section(L.T("АКТИВНАЯ КОРРЕКЦИЯ"));
            frameTitle=Text("",14);
            frameTitle.Name="FrameRecipe";
            frameTitle.TextWrapping=TextWrapping.Wrap;
            frameTitle.FontWeight=FontWeights.SemiBold; frameTitle.Margin=new Thickness(1,0,0,8);
            editor.Children.Add(frameTitle);
            resetSettings=Btn(L.T("Вернуть настройки из файла"),ResetFrame);
            resetSettings.Name="ResetFrame";
            resetSettings.Margin=new Thickness(0,0,0,6);
            editor.Children.Add(resetSettings);
            writeFrame=Btn(L.T("Записать настройки кадра в камеру…"),()=>SaveToBody(WriteSource.Frame),
                L.T("Записать текущие настройки RAF в C1–C7 без сохранения рецепта"));
            writeFrame.Name="WriteFrame";
            writeFrame.Padding=new Thickness(4,5,4,5);
            writeFrame.Margin=new Thickness(0,0,0,9);
            editor.Children.Add(writeFrame);
            var localTitle=Text(L.T("ЛОКАЛЬНЫЕ РЕЦЕПТЫ"),11,Muted);
            localTitle.FontWeight=FontWeights.Bold; localTitle.Margin=new Thickness(0,3,0,5);
            editor.Children.Add(localTitle);
            emptyLibrary=Text(L.T("Сохраните текущие настройки или импортируйте рецепт из .kadr или .fp1."),13);
            emptyLibrary.TextWrapping=TextWrapping.Wrap;
            editor.Children.Add(emptyLibrary);
            presetRow=new DockPanel();
            load=Btn(L.T("Загрузить"),LoadNamed,L.T("Применить к кадру"));
            load.Margin=new Thickness(6,0,0,0); Dock(presetRow,load,System.Windows.Controls.Dock.Right);
            browsePresets=Btn("",BrowsePresets);
            browsePresets.Name="BrowsePresets";
            browsePresets.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var caption=new DockPanel();
            Dock(caption,new System.Windows.Shapes.Path { Stroke=Gold, StrokeThickness=1.2,
                Data=Geometry.Parse("M0,1 L5,1 7,3 14,3 14,12 0,12 Z M0,5 L14,5"), VerticalAlignment=VerticalAlignment.Center });
            Dock(caption,Text("›",16,Muted),System.Windows.Controls.Dock.Right);
            var labels=new StackPanel{Margin=new Thickness(8,0,6,0)};
            presetFolder=Text("",11,Muted); presetName=Text("");
            labels.Children.Add(presetFolder); labels.Children.Add(presetName);
            caption.Children.Add(labels); browsePresets.Content=caption;
            presetRow.Children.Add(browsePresets); editor.Children.Add(presetRow);
            writePreset=Btn(L.T("Записать в камеру…"),()=>SaveToBody(WriteSource.Library),
                L.T("Записать выбранный рецепт прямо в один из банков C1–C7"));
            writePreset.Name="WritePreset";
            writePreset.Margin=new Thickness(0,7,0,0);
            editor.Children.Add(writePreset);
            var actions=new DockPanel {Margin=new Thickness(0,7,0,0)};
            var more=Btn("•••",PresetMenu,L.T("Экспорт и управление рецептами"));
            more.Name="PresetMenu";
            more.Margin=new Thickness(6,0,0,0);
            Dock(actions,more,System.Windows.Controls.Dock.Right);
            var imp=Btn(L.T("Импорт"),Import,L.T("Выбрать файлы Kadr RAW (.kadr) или X RAW Studio (.fp1)"));
            imp.Margin=new Thickness(6,0,0,0); Dock(actions,imp,System.Windows.Controls.Dock.Right);
            actions.Children.Add(Btn(L.T("Сохранить как…"),SaveNamed,L.T("Сохранить текущие настройки как рецепт · Ctrl+S")));
            editor.Children.Add(actions);
            Section(L.T("БАЛАНС БЕЛОГО"));
            Choice(null,x=>x.WB,(x,v)=>x.WB=v,Recipe.ModeNames,Recipe.Modes);
            var kelvin=Combo();
            for(int k=2500;k<=10000;k+=10) kelvin.Items.Add(k+" K");
            tempRow=Field(L.T("Температура"),kelvin);
            sync.Add(delegate {kelvin.SelectedIndex=(Active.Kelvin-2500)/10;});
            kelvin.SelectionChanged+=delegate
            {
                if(updating || kelvin.SelectedIndex<0) return;
                int value=2500+kelvin.SelectedIndex*10;
                ChangeParameter(r=>r.Kelvin=value);
            };
            editor.Children.Add(tempRow);
            shifts=new StackPanel { Orientation=Orientation.Horizontal, Margin=new Thickness(0,10,0,4)};
            mesh=new Canvas { Width=133,Height=133, Cursor=Cursors.Cross,ToolTip=L.T("По горизонтали R, по вертикали B. Перетащите точку.") };
            for(int y=0;y<19;y++) for(int x=0;x<19;x++)
            {
                int r=x-9,b=9-y;
                var cell=new Rectangle { Width=6.5,Height=6.5,
                    Fill=new SolidColorBrush(Color.FromRgb((byte)(101+r*9-b*2),(byte)(110-4*(r+b)),(byte)(108+10*b-r*2))) };
                Canvas.SetLeft(cell,x*7); Canvas.SetTop(cell,y*7); mesh.Children.Add(cell);
            }
            foreach(bool horiz in new[]{true,false})
                mesh.Children.Add(new Line {X1=horiz?0:66.5,X2=horiz?133:66.5,Y1=horiz?66.5:0,Y2=horiz?66.5:133,Stroke=Ink("#88FFFFFF")});
            pin=new Border {Width=12,Height=12,BorderBrush=Brushes.Black,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(8),
                Child=new Border{BorderBrush=Brushes.White,BorderThickness=new Thickness(2),CornerRadius=new CornerRadius(7)},IsHitTestVisible=false};
            mesh.Children.Add(pin);
            mesh.MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e) { mesh.CaptureMouse(); Pick(e.GetPosition(mesh)); };
            mesh.MouseMove+=delegate(object sender,MouseEventArgs e) { if(mesh.IsMouseCaptured) Pick(e.GetPosition(mesh)); };
            mesh.MouseLeftButtonUp+=delegate { mesh.ReleaseMouseCapture(); };
            shifts.Children.Add(mesh);
            var axes=new StackPanel{Margin=new Thickness(13,0,0,0),VerticalAlignment=VerticalAlignment.Center};
            rText=Text("0",14); bText=Text("0",14);
            axes.Children.Add(Axis("R",rText,d=>SetPair(Active.Red+d,Active.Blue)));
            axes.Children.Add(Axis("B",bText,d=>SetPair(Active.Red,Active.Blue+d)));
            var clear=Btn(L.T("Сбросить R и B"),()=>SetPair(0,0,reset:true)); clear.FontSize=12; clear.Margin=new Thickness(0,6,0,0);
            axes.Children.Add(clear); shifts.Children.Add(axes);
            editor.Children.Add(new Viewbox { Child=shifts, StretchDirection=StretchDirection.DownOnly,
                HorizontalAlignment=HorizontalAlignment.Left });
            var matrix=Btn("",Matrix); matrix.Background=Brushes.Transparent; matrix.Padding=new Thickness(2,3,2,3);
            wbCount=Text("",12,Gold); matrix.Content=wbCount; matrix.HorizontalContentAlignment=HorizontalAlignment.Left;
            editor.Children.Add(matrix);
            Section(L.T("ПЛЁНКА И ЭКСПОЗИЦИЯ"));
            Choice(null,x=>x.Film,(x,v)=>x.Film=v,Recipe.FilmNames,Enumerable.Range(1,18).ToArray());
            int[] thirds=Enumerable.Range(-6,16).ToArray();
            Choice(L.T("Экспозиция, EV"),x=>x.Exposure,(x,v)=>x.Exposure=v,thirds.Select(ExposureLabel).ToArray(),thirds);
            Choice(L.T("Диапазон"),x=>x.DynamicRange,(x,v)=>x.DynamicRange=v,new[]{"DR100","DR200","DR400"},new[]{100,200,400}).ToolTip=L.T("При проявке диапазон ограничен значением в исходном RAF.");
            Range(L.T("Света"),x=>x.Highlights,(x,v)=>x.Highlights=v,-4,8,.5);
            Range(L.T("Тени"),x=>x.Shadows,(x,v)=>x.Shadows=v,-4,8,.5);
            Range(L.T("Цвет"),x=>x.Color,(x,v)=>x.Color=v,-4,4);
            Range(L.T("Резкость"),x=>x.Sharpness,(x,v)=>x.Sharpness=v,-4,4);
            Range(L.T("Подавление шума"),x=>x.Noise,(x,v)=>x.Noise=v,-4,4);
            Range(L.T("Чёткость"),x=>x.Clarity,(x,v)=>x.Clarity=v,-5,5);
            Section(L.T("ЭФФЕКТЫ"));
            var strength=new[]{L.T("Выкл."),L.T("Слабый"),L.T("Сильный")};
            Choice(L.T("Зерно"),x=>x.Grain,(x,v)=>x.Grain=v,strength);
            Choice(L.T("Размер зерна"),x=>x.GrainSize,(x,v)=>x.GrainSize=v,new[]{L.T("Мелкое"),L.T("Крупное")});
            Choice("Color Chrome",x=>x.Chrome,(x,v)=>x.Chrome=v,strength);
            Choice("Chrome FX Blue",x=>x.ChromeBlue,(x,v)=>x.ChromeBlue=v,strength);
            Choice(L.T("Корр. объектива"),x=>x.LensModulation,(x,v)=>x.LensModulation=v,new[]{L.T("Выкл."),L.T("Вкл.")});
            Range(L.T("Монохром WC"),x=>x.MonoWC,(x,v)=>x.MonoWC=v,-18,18);
            Range(L.T("Монохром MG"),x=>x.MonoMG,(x,v)=>x.MonoMG=v,-18,18);
            RefreshSaved(selectedPreset); Sync();
        }
        static StackPanel Axis(string key,TextBlock output,Action<int> change)
        {
            var p=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,3,0,3)};
            if(key!="")
            {
                var t=Text(key,13,key=="R"?Ink("#F3857B"):Ink("#81AFFF")); t.Width=19; t.FontWeight=FontWeights.Bold; p.Children.Add(t);
            }
            foreach(int n in new[]{-1,1})
            {
                int delta=n;
                var b=Btn(n>0?"+":"−",()=>change(delta)); b.Width=28; b.Padding=new Thickness(0); b.FontSize=15;
                p.Children.Add(b);
                if(n==-1) {output.TextAlignment=TextAlignment.Center;output.Width=35;p.Children.Add(output);}
            }
            return p;
        }
        void ReadFileSettings()
        {
            readingSettings=current!=null && local==null;
            frameEdited=false;
            bankOrigin=0;
            framePresetId=null;
            frameOriginal=local==null?new Recipe():local.Info.AsShot;
            frameRecipe=frameOriginal.Copy();
        }
        void ResetFrame()
        {
            if(frameEdited && EditingFrame)
            {
                frameEdits.Reset(current);
                ScheduleSave();
            }
            revision++;
            ClearProof(forget:true);
            ReadFileSettings();
            Sync();
            RefreshImage();
            Show("Notice",false);
        }
        void OpenFrameEditor()
        {
            if(EditingFrame && !frameEdited)
            {
                try
                {
                    var saved=frameEdits.Read(current);
                    if(saved!=null)
                    {
                        frameRecipe=saved.Settings.Copy();
                        frameOriginal=saved.Original;
                        SetSource(saved.BankOrigin,saved.PresetId);
                        frameEdited=true;
                        readingSettings=false;
                    }
                }
                catch(Exception e) { Note(L.T("Не удалось восстановить настройки кадра. ")+e.Message); }
            }
            Sync();
            if(EditingFrame) RestoreFrameProof();
        }
        void RememberFrameSettings()
        {
            if(current==null || !current.IsRaf || !frameEdited) return;
            frameEdits.Remember(current,Active,frameOriginal,bankOrigin,framePresetId,State.Camera);
            ScheduleSave();
        }
        Frame[] OtherSelectedRafs()
        {
            if(!EditingFrame || strip.SelectedItems.Count<2) return new Frame[0];
            return strip.SelectedItems.Cast<Frame>().Where(f=>f!=current && f.IsRaf).ToArray();
        }

        bool ChangeOtherFrames(Frame[] others,Action<FrameEdits.Snapshot> change)
        {
            // Prepare the entire group before changing any frame. Only the displayed
            // RAF goes through Edit(), which owns the preview and the save timer.
            if(others.Length==0) return true;
            var drafts=new FrameEdits.Snapshot[others.Length];
            for(int i=0;i<others.Length;i++)
            {
                try
                {
                    var draft=frameEdits.Draft(others[i]);
                    change(draft);
                    draft.Settings.Check();
                    drafts[i]=draft;
                }
                catch(Exception e)
                {
                    Sync();
                    Error(others[i].Name+"\n"+L.T("Не удалось применить коррекцию к выделенным RAF. ")+e.Message);
                    return false;
                }
            }
            for(int i=0;i<others.Length;i++)
            {
                var draft=drafts[i];
                frameEdits.Remember(others[i],draft.Settings,draft.Original,draft.BankOrigin,draft.PresetId,State.Camera);
            }
            return true;
        }

        bool ChangeParameter(Action<Recipe> change,Frame[] others=null)
        {
            if(!ChangeOtherFrames(others??OtherSelectedRafs(),d=>change(d.Settings))) return false;
            change(Active);
            Edit();
            return true;
        }

        void Edit()
        {
            CancelProofRead();
            readingSettings=false;
            frameEdited=true;
            revision++;
            RememberFrameSettings();
            QueueProof();
            Titles();
        }
        void Titles()
        {
            UpdateFrameWrite();
            int bank=ActiveCameraBank;
            var preset=ActiveLocalPreset;
            ShowCameraSource(bank);
            ShowPresetSource(preset);
            frameTitle.Foreground=frameEdited?Gold:Light;
            if(readingSettings) frameTitle.Text=L.T("Чтение параметров…");
            else if(bank!=0) frameTitle.Text="C"+bank+"   ·   "+State.Camera[bank-1].Name;
            else if(preset!=null) frameTitle.Text=PresetCaption(preset);
            else if(frameEdited) frameTitle.Text=L.T("Свои настройки");
            else frameTitle.Text=EditingFrame?L.F("Оригинал   ·   {0}",current.Name):L.T("Выберите RAF");
            frameTitle.ToolTip=preset==null?frameTitle.Text:preset.DisplayPath;
            resetSettings.Visibility=frameEdited?Visibility.Visible:Visibility.Collapsed;
        }
        void Sync()
        {
            updating=true;
            try
            {
                foreach(var apply in sync) apply();
                Titles(); RefreshWB();
            }
            finally {updating=false;}
        }
        internal void ApplyRecipe(Recipe recipe,int cameraBank=0,Frame[] others=null)
        {
            string id=null;
            if(cameraBank==0 && State.Presets.Contains(recipe))
            {
                bool needsId=recipe.LocalId==null;
                id=State.PresetId(recipe);
                if(needsId)
                {
                    // Persist the legacy library's IDs before saving any references to them.
                    Dirty(presets:true);
                    if(!Flush()) return;
                }
            }
            if(!ChangeOtherFrames(others??OtherSelectedRafs(),draft=>
            {
                int exposure=draft.Settings.Exposure;
                draft.Settings=recipe.Copy();
                draft.Settings.Exposure=exposure;
                draft.Original=null;
                draft.CameraBank=cameraBank;
                draft.PreviousBank=0;
                draft.PresetId=id;
            })) return;
            var settings=recipe.Copy();
            settings.Exposure=Active.Exposure;
            RememberAppliedPreset(id);
            SetFrameCorrections(settings,null,cameraBank,id);
        }

        // The library choice belongs to the user. Restoring a RAF's source or
        // pasting settings must not replace the last explicitly applied recipe.
        void RememberAppliedPreset(string id)
        {
            if(id==null || State.LastPresetId==id) return;
            State.LastPresetId=id;
            Dirty();
        }

        void SetSource(int cameraBank,string presetId)
        {
            bankOrigin=cameraBank;
            var preset=cameraBank==0?State.PresetById(presetId):null;
            framePresetId=preset==null?null:preset.LocalId;
            if(preset!=null)
            {
                // Follow a moved recipe's identity, never its changed rendering settings.
                frameRecipe.Name=preset.Name;
                frameRecipe.Folder=preset.Folder;
                RefreshSaved();
            }
        }

        void SetFrameCorrections(Recipe recipe,Recipe original,int cameraBank,string presetId)
        {
            // Keep the last finished image and histogram until the replacement is ready.
            if(runningProof!=null) runningProof.Discard=true;
            frameRecipe=recipe;
            SetSource(cameraBank,presetId);
            frameOriginal=original;
            Edit(); Sync();
        }
        void RefreshWB()
        {
            var r=Active;
            tempRow.Visibility=r.WB==0x8007?Visibility.Visible:Visibility.Collapsed;
            shifts.Visibility=r.WB==Recipe.Shot?Visibility.Collapsed:Visibility.Visible;
            wbCount.Text=L.F("Все режимы ББ   ·   {0} из 14 со сдвигом   ›",r.Shifts.Count(s=>s.R!=0 || s.B!=0));
            if(r.WB==Recipe.Shot) return;
            rText.Text=Signed(r.Red); bText.Text=Signed(r.Blue);
            Canvas.SetLeft(pin,66.5+7*r.Red-6); Canvas.SetTop(pin,66.5-7*r.Blue-6);
        }
        static int Clamp(int x) { return Math.Min(9,Math.Max(-9,x)); }
        void Pick(Point p) { SetPair((int)Math.Floor(p.X/7)-9,9-(int)Math.Floor(p.Y/7)); }
        internal void SetPair(int r,int b,bool reset=false)
        {
            if(Active.WB==Recipe.Shot) return;
            int mode=Active.WB,red=Clamp(r),blue=Clamp(b);
            bool changeRed=Active.Red!=red,changeBlue=Active.Blue!=blue;
            Action<Recipe> update=recipe=>
            {
                var pair=recipe.Pair(recipe.WB==Recipe.Shot?mode:recipe.WB);
                if(reset || changeRed) pair.R=red;
                if(reset || changeBlue) pair.B=blue;
            };
            if(!changeRed && !changeBlue)
            {
                // Reset both axes on the other photos even if this one is already at zero.
                if(reset && strip.SelectedItems.Count>1 && ChangeOtherFrames(OtherSelectedRafs(),d=>update(d.Settings)))
                    ScheduleSave();
                return;
            }
            ChangeParameter(update);
            RefreshWB();
        }
        void RefreshSaved(Recipe fallback=null)
        {
            SelectSavedPreset(State.PresetById(State.LastPresetId)??ActiveLocalPreset??fallback??State.Presets.FirstOrDefault());
        }
        void SelectSavedPreset(Recipe selected)
        {
            selectedPreset=selected;
            emptyLibrary.Visibility=selectedPreset==null ? Visibility.Visible : Visibility.Collapsed;
            presetRow.Visibility=selectedPreset==null ? Visibility.Collapsed : Visibility.Visible;
            writePreset.Visibility=presetRow.Visibility;
            writePreset.IsEnabled=selectedPreset!=null && !busy;
            load.IsEnabled=browsePresets.IsEnabled=selectedPreset!=null;
            string path=selectedPreset==null ? "" : selectedPreset.Folder;
            presetFolder.Text=path.Length>23 && path.Contains("/") ? "… / "+path.Substring(path.LastIndexOf('/')+1) : path;
            presetFolder.Visibility=presetFolder.Text=="" ? Visibility.Collapsed : Visibility.Visible;
            browsePresets.ToolTip=selectedPreset==null ? null : L.F("Выбрать рецепт\n{0}",selectedPreset.DisplayPath);
            ShowPresetSource(ActiveLocalPreset);
        }
        string PresetCaption(Recipe preset)
        {
            return preset==ActiveLocalPreset && LocalPresetModified ? L.F("{0}   ·   изменен",preset.Name) : preset.Name;
        }
        void ShowPresetSource(Recipe preset)
        {
            bool linked=preset!=null && selectedPreset==preset;
            Highlight(browsePresets,linked);
            presetName.Foreground=linked?Gold:Light;
            presetName.Text=selectedPreset==null?"":PresetCaption(selectedPreset);
        }
        void LoadNamed()
        {
            if(selectedPreset!=null) ApplyRecipe(selectedPreset);
        }
        void SaveNamed()
        {
            var source=Active.Copy();
            var localPreset=ActiveLocalPreset;
            int bank=ActiveCameraBank;
            source.Name=localPreset!=null?localPreset.Name:bank!=0?State.Camera[bank-1].Name:"";
            source.Folder=localPreset==null?"":localPreset.Folder;
            var copy=EditPresetPath(source,false);
            if(copy==null) return;
            var existing=localPreset!=null && localPreset.Name==copy.Name && localPreset.Folder==copy.Folder?
                localPreset:State.FindPreset(copy.Folder,copy.Name);
            if(existing!=null && !Confirm(L.F("Обновить рецепт «{0}» вместе со всеми сдвигами ББ?",copy.DisplayPath))) return;
            SaveLocalRecipe(copy,existing);
        }

        internal void SaveLocalRecipe(Recipe copy,Recipe existing)
        {
            // Exposure belongs to the photo. Keep any value in a pre-existing library file.
            copy.Exposure=existing==null?Recipe.Shot:existing.Exposure;
            if(existing==null) State.Presets.Add(copy);
            else
            {
                copy.LocalId=State.PresetId(existing);
                State.Presets[State.Presets.IndexOf(existing)]=copy;
            }
            var id=State.PresetId(copy);
            Dirty(presets:true);
            if(!Flush()) return;
            readingSettings=false;
            frameOriginal=null;
            frameEdited=true;
            RememberAppliedPreset(id);
            SetSource(0,id);
            RememberFrameSettings();
            Titles();
            if(Flush()) Note(L.F("Рецепт «{0}» сохранён",copy.DisplayPath));
        }
        void Import()
        {
            var dialog=new OpenFileDialog{Title=L.T("Импортировать рецепты"),Filter=L.T("Kadr RAW и X RAW Studio")+"|*.kadr;*.fp1|Kadr RAW|*.kadr|X RAW Studio|*.fp1",Multiselect=true};
            if(dialog.ShowDialog(Win)==true) ImportPresets(dialog.FileNames);
        }
        internal void ImportPresets(IEnumerable<string> paths)
        {
            int n=0; var errors=new List<string>(); bool fp=false;
            foreach(string path in paths)
            {
                try { State.Add(Store.Import(path)); n++; fp|=path.EndsWith(".fp1",StringComparison.OrdinalIgnoreCase); }
                catch(Exception e) { errors.Add(Path.GetFileName(path)+": "+e.Message); }
            }
            if(n>0) { RefreshSaved(State.Presets.Last()); Dirty(presets:true); if(Flush()) Note(L.F("Добавлено в библиотеку: {0}. Выберите рецепт в списке.",n)); }
            if(fp) MessageBox.Show(Win,L.T("Из FP1 перенесены настройки проявки и сдвиг активного ББ. Для остальных режимов начальные R и B равны нулю. Используются ручные тона, без приоритета ДД. DR Auto берётся из RAF.\n\nВыберите рецепт в списке, чтобы применить его к кадру."),L.T("Импорт X RAW Studio"));
            if(errors.Count>0) Error(string.Join("\n",errors.Take(8)));
        }
        void ExportPreset(Recipe recipe)
        {
            Directory.CreateDirectory(Store.Exports);
            var dialog=new SaveFileDialog { Title=L.T("Сохранить рецепт"),Filter=L.T("Рецепт Kadr RAW")+"|*.kadr",DefaultExt=".kadr",
                InitialDirectory=Store.Exports,
                FileName=string.Join("_",recipe.DisplayName.Split(Path.GetInvalidFileNameChars())) };
            if(dialog.ShowDialog(Win)!=true) return;
            if(!dialog.FileName.EndsWith(".kadr",StringComparison.OrdinalIgnoreCase)) { Error(L.T("Используйте расширение .kadr."));return; }
            Store.Save(dialog.FileName,new PresetFile{Format="KADR/1",Preset=recipe.Copy()}); Note(L.T("Рецепт экспортирован"));
        }
        void PresetMenu()
        {
            var p=new StackPanel{Margin=new Thickness(18)};
            var w=Dialog(L.T("Рецепты и текущие настройки"),p,408);
            var source=selectedPreset;
            if(source!=null) AddPresetActions(w,p,source);
            if(Enumerable.Range(0,7).Any(HasLocalCopy))
            {
                var copies=Btn(L.T("Копии на ПК…"),delegate { w.DialogResult=true; });
                copies.Name="ShowLocalCopies";
                copies.Margin=new Thickness(0,0,0,12); p.Children.Add(copies);
            }
            var title=Text(L.T("Текущие настройки"),13,Gold); title.Margin=new Thickness(0,0,0,12); p.Children.Add(title);
            p.Children.Add(Btn(L.T("Экспортировать настройки в .kadr"),delegate {w.Close(); ExportPreset(Active);}));
            var read=Btn(L.T("Считать текущий ББ камеры по USB"),delegate {w.Close();ReadWB();});
            read.IsEnabled=!busy; read.Margin=new Thickness(0,8,0,0);p.Children.Add(read);
            if(w.ShowDialog()==true) LocalCopies();
        }
        void AddPresetActions(Window w,StackPanel p,Recipe source)
        {
            var path=Text(source.DisplayPath,13,Gold);
            path.Margin=new Thickness(0,0,0,12); path.ToolTip=path.Text; p.Children.Add(path);
            var move=Btn(L.T("Переименовать или переместить…"),delegate { w.Close(); MovePreset(source); });
            move.Margin=new Thickness(0,0,0,8); p.Children.Add(move);
            var merge=Btn(L.T("Взять только ББ из выбранного рецепта"),delegate
            {
                w.Close();
                if(source.WB==Recipe.Shot) return;
                var previous=Active.Pair(source.WB);
                if((previous.R!=0 || previous.B!=0) && (source.Red!=previous.R || source.Blue!=previous.B) &&
                    !Confirm(L.F("Заменить сдвиг «{0}» на R {1} и B {2}?",Recipe.ModeNames[Array.IndexOf(Recipe.Modes,source.WB)],Signed(source.Red),Signed(source.Blue)))) return;
                if(!ChangeParameter(r=>r.TakeWhiteBalance(source))) return;
                Sync();
                Note(L.F("Перенесён только ББ из «{0}»",source.Name));
            });
            merge.IsEnabled=source.WB!=Recipe.Shot;
            merge.Margin=new Thickness(0,0,0,8); p.Children.Add(merge);
            p.Children.Add(Btn(L.T("Экспортировать выбранный рецепт в .kadr"),delegate {w.Close(); ExportPreset(source);}));
            var remove=Btn(L.T("Удалить из библиотеки…"),delegate
            {
                w.Close();
                if(!Confirm(L.F("Удалить «{0}» из библиотеки? Текущие банки не изменятся.",source.DisplayPath))) return;
                if(source==ActiveLocalPreset)
                {
                    framePresetId=null;
                    RememberFrameSettings();
                }
                State.Presets.Remove(source);
                if(State.LastPresetId==source.LocalId) State.LastPresetId=null;
                RefreshSaved(State.Presets.FirstOrDefault(r=>string.Equals(r.Folder,source.Folder,StringComparison.OrdinalIgnoreCase)));
                Titles(); Dirty(presets:true); Flush();
            });
            remove.Margin=new Thickness(0,8,0,0);p.Children.Add(remove);
            p.Children.Add(SeparatorLine());
        }
        void Matrix()
        {
            var copy=Active.Copy();
            var panel=new DockPanel{Margin=new Thickness(19)};
            var w=Dialog(L.F("{0}   ·   Сдвиги баланса белого",L.T("Кадр")),panel,488);
            w.SizeToContent=SizeToContent.Manual; w.Height=Math.Min(700,SystemParameters.WorkArea.Height*.94);
            var footer=new DockPanel{Margin=new Thickness(0,14,0,0)};
            var cancel=Btn(L.T("Отмена"),()=>w.Close()); cancel.IsCancel=true; cancel.Margin=new Thickness(8,0,0,0);
            Dock(footer,cancel,System.Windows.Controls.Dock.Right);
            int count=OtherSelectedRafs().Length+1;
            var done=Btn(count>1?L.F("Применить к {0} RAF",count):L.T("Применить к кадру"),delegate {w.DialogResult=true;});
            done.Style=(Style)Win.FindResource("accent");footer.Children.Add(done);
            Dock(panel,footer,System.Windows.Controls.Dock.Bottom);
            var rows=new StackPanel();
            for(int i=0;i<Recipe.Modes.Length;i++)
            {
                var pair=copy.Pair(Recipe.Modes[i]);
                var row=new DockPanel {Margin=new Thickness(0,2,0,2)};
                var r=Text(Signed(pair.R)); var b=Text(Signed(pair.B));
                var blue=Axis("B",b,d=>{ pair.B=Clamp(pair.B+d); b.Text=Signed(pair.B);});
                blue.Margin=new Thickness(13,3,0,3); Dock(row,blue,System.Windows.Controls.Dock.Right);
                Dock(row,Axis("R",r,d=>{pair.R=Clamp(pair.R+d); r.Text=Signed(pair.R);}),System.Windows.Controls.Dock.Right);
                row.Children.Add(Text(Recipe.ModeNames[i],13,copy.WB==pair.Mode?Gold:Light));
                rows.Children.Add(row);
            }
            panel.Children.Add(new ScrollViewer{Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            if(w.ShowDialog()!=true) return;
            var before=Active.Copy();
            if(before.SameAdjustments(copy)) return;
            ChangeParameter(recipe=>
            {
                foreach(var pair in copy.Shifts)
                {
                    var old=before.Pair(pair.Mode);
                    var target=recipe.Pair(pair.Mode);
                    if(pair.R!=old.R) target.R=pair.R;
                    if(pair.B!=old.B) target.B=pair.B;
                }
            });
            Sync();
        }
        Window Dialog(string title,UIElement content,double width)
        {
            var w=new Window{Owner=Win,Title=title,Content=content,Width=width,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,
                ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Ink("#222327"),Foreground=Light,
                Language=Win.Language,FontFamily=Win.FontFamily,FontSize=13,UseLayoutRounding=true};
            w.Resources.MergedDictionaries.Add(Win.Resources);
            Dark(w); return w;
        }
    }
}
