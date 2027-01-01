using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Windows.Shapes;
using Path=System.IO.Path;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        internal readonly Window Win;
        internal readonly Workspace State;
        readonly Func<IPtp> openCamera;
        readonly Func<string,IntPtr,bool> recycleFile;
        readonly DispatcherTimer toast = new DispatcherTimer { Interval=TimeSpan.FromSeconds(3) };
        readonly DispatcherTimer saving = new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(350) };
        internal T Q<T>(string name) where T:class { return (T)Win.FindName(name); }
        Button B(string name) { return Q<Button>(name); }
        TextBlock T(string name) { return Q<TextBlock>(name); }
        void Show(string name,bool visible) { Q<UIElement>(name).Visibility = visible ? Visibility.Visible : Visibility.Collapsed; }
        void Click(string name, Action callback) { B(name).Click += delegate { callback(); }; }
        internal static Brush Ink(string hex)
        {
            var b=(SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            b.Freeze();
            return b;
        }
        static readonly Brush Gold=Ink("#FFB448"), Muted=Ink("#A8ACB5"), Light=Ink("#ECEEF1"), Mid=Ink("#303238");
        static TextBlock Text(string text,double size=13, Brush fg=null)
        {
            return new TextBlock { Text=text, Foreground=fg??Light,FontSize=size,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis };
        }
        static void Dock(DockPanel p, UIElement element,Dock side=System.Windows.Controls.Dock.Left)
        {
            DockPanel.SetDock(element,side); p.Children.Add(element);
        }
        static Button Btn(string caption,Action action,string tip=null)
        {
            var b=new Button{Content=caption};
            b.Click+=delegate { action(); };
            if(tip!=null) b.ToolTip=tip;
            return b;
        }
        static void Highlight(Button b,bool active)
        {
            b.Background=active?Ink("#483923"):Brushes.Transparent;
            b.Foreground=active?Gold:Muted;
            b.BorderBrush=active?Ink("#826332"):Brushes.Transparent;
        }
        void Note(string message)
        {
            T("NoticeText").Text=message; Show("Notice",true);
            toast.Stop(); toast.Start();
        }
        void Error(string text) { MessageBox.Show(Win,text,"Kadr RAW",MessageBoxButton.OK,MessageBoxImage.Warning); }
        bool Confirm(string question) { return MessageBox.Show(Win,question,"Kadr RAW",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes; }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr handle,int attribute,ref int value,int size);
        static void Dark(Window window)
        {
            window.SourceInitialized+=delegate
            {
                int dark=1;
                DwmSetWindowAttribute(new WindowInteropHelper(window).Handle,20,ref dark,4);
            };
        }

        [STAThread]
        public static void Main(string[] args)
        {
            L.Use(L.SystemLanguage);
            if(UpdateJob.HandleStartup(args)) return;
            bool created;
            using(var mutex=new Mutex(true,@"Local\KadrRawDesktop",out created))
            {
                if(!created) { MessageBox.Show(L.T("Kadr RAW уже открыт.")); return; }
                try { Store.EnsureWritable(); }
                catch(Exception e)
                {
                    MessageBox.Show(L.F("Не удалось записать данные в папку {0}. Проверьте права на запись и свободное место на диске.",Store.Root)
                        +"\n\n"+e.Message,"Kadr RAW",MessageBoxButton.OK,MessageBoxImage.Warning);
                    return;
                }
                var app=new Application();
                try
                {
                    bool firstRun=!File.Exists(Store.Settings);
                    var state=Store.LoadWorkspace(ReviewLegacyPresets);
                    if(firstRun) state.Language=L.SystemLanguage;
                    var shell=new Shell(state);
                    app.DispatcherUnhandledException+=delegate(object sender,DispatcherUnhandledExceptionEventArgs ev)
                    {
                        shell.Error(ev.Exception.GetBaseException().Message); ev.Handled=true;
                    };
                    shell.Win.ContentRendered+=delegate { shell.First(args.Length==2 && args[0]=="--after-update" ? new string[0] : args); };
                    app.Run(shell.Win);
                }
                catch(Exception e)
                {
                    MessageBox.Show(e.Message+"\n"+e.GetBaseException().Message+"\n\n"+L.F("Настройки хранятся в {0}",Store.Root),"Kadr RAW");
                }
            }
        }
        static void ReviewLegacyPresets(Workspace state)
        {
            var old=Store.LegacyCollection(state);
            if(old==null) return;
            var answer=MessageBox.Show(L.F("Перенести в «Локальные рецепты» все {0} рецептов из прежней поставки?",old.Length)+"\n\n"+
                L.T("Если выбрать «Нет», в библиотеке останутся только ваши рецепты. Рабочие банки сохранятся в любом случае. ")+
                L.F("Копия прежних настроек и библиотеки сохранена в папке\n{0}",Store.Root),
                L.T("Kadr RAW   ·   Перенос библиотеки"),MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No);
            if(answer==MessageBoxResult.No) state.Presets.RemoveAll(p=>old.Contains(p));
        }

        bool started;
        internal void First(string[] args)
        {
            if(started) return;
            started=true;
            if(args.Length>0) OpenPath(args[0]);
            else if(Directory.Exists(State.Folder)) OpenFolder(State.Folder,State.LastFile);
        }
        internal Shell(Workspace state,Func<IPtp> openCamera=null,Func<string,IntPtr,bool> recycleFile=null)
        {
            State=state;
            this.openCamera=openCamera??FujiTransport.Open;
            this.recycleFile=recycleFile??RecycleBin.Move;
            L.Use(state.Language);
            Win=L.LoadWindow();
            rafScan=new RafScanQueue(Win.Dispatcher);
            Win.Closed+=delegate { folderRequest++; rafScan.Stop(); };
            Dark(Win);
            if(openCamera==null)
                Win.SourceInitialized+=delegate { trackingCamera=CameraNotifications.Listen(Win,CameraDeviceChanged); };
            RestoreWindowLayout();
            toast.Tick+=delegate { toast.Stop(); Show("Notice",false); };
            saving.Tick+=delegate { Flush(); };
            Win.Closing+=delegate(object s,System.ComponentModel.CancelEventArgs e)
            {
                if(deleting) { e.Cancel=true; StopAfterFrame(); return; }
                CancelQueuedProof();
                if(busy) { stop=true; e.Cancel=true; Note(L.T("Дождитесь завершения текущей операции.")); return; }
                RememberWindowLayout();
                if (!Flush() && (pendingUpdate!=null || !Confirm(L.T("Закрыть без сохранения последних изменений?")))) e.Cancel=true;
            };
            Win.PreviewKeyDown+=OnKey;
            Win.PreviewKeyUp+=delegate(object s,KeyEventArgs e)
            {
                if(e.Key==Key.Space && comparing) { Compare(false); e.Handled=true; }
                if(e.Key==Key.Delete && deleteOnRelease)
                {
                    deleteOnRelease=false;
                    e.Handled=true;
                    if(Keyboard.Modifiers==ModifierKeys.None) DeletePhoto();
                }
            };
            Win.PreviewLostKeyboardFocus+=delegate { deleteOnRelease=false; };
            Win.Activated+=delegate { if(fullscreen && current==null) Fullscreen(); };
            Win.Deactivated+=delegate { deleteOnRelease=false; Compare(false); };
            Win.DragOver+=delegate(object s,DragEventArgs e) { e.Effects=!deleting && e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None; e.Handled=true; };
            Win.Drop+=delegate(object s,DragEventArgs e)
            {
                if(deleting) return;
                var files=e.Data.GetData(DataFormats.FileDrop) as string[];
                if(files!=null && files.Length>0) OpenPath(files[0]);
            };
            cache=new ImageCache(Win.Dispatcher) { Ready=Display };
            SetupProofDelay();
            InitializeControls();
            Mode(WorkspaceMode.Cull); Filter(-1);
        }

        void InitializeControls()
        {
            Click("Help",Help);
            Click("Settings",ShowSettings);
            Click("Open",Choose);
            Click("PasteImages",PasteImages);
            Click("Start",delegate { if(current==null && visible.Count>0) Select(0); else if(current==null && HasFilters) Filter(-1); else Choose(); });
            Click("Cull",delegate { Mode(WorkspaceMode.Cull); });
            Click("Convert",delegate { Mode(WorkspaceMode.Convert); });
            Show("Editing",State.ExperimentalFeatures);
            Click("Editing",delegate { Mode(WorkspaceMode.Editing); });
            Click("Prev",delegate { Move(-1); }); Click("Next",delegate { Move(1); });
            Click("Fit",delegate { Zoom(0); }); Click("Actual",delegate { Zoom(1); }); Click("Fullscreen",Fullscreen);
            Click("DeletePhoto",DeletePhoto);
            Click("CheckIntegrity",StartRafCheck);
            Click("EndRafCheck",CancelRafCheck);
            DisplayRafCheck();
            SetProofControls();
            Click("Export",delegate { Export(false); });
            Click("Batch",delegate { Export(true); }); Click("Connect",Probe);
            Click("OtherFolder",delegate { Export(false,true); });
            Click("ReturnRaw",ReturnRaw);
            Click("Stop",StopAfterFrame);
            var advance=Q<CheckBox>("Advance"); advance.IsChecked=State.Advance;
            advance.Click+=delegate { State.Advance=advance.IsChecked==true; Dirty(); };
            var linked=Q<CheckBox>("MarkLinkedJpegs"); linked.IsChecked=State.MarkLinkedJpegs;
            linked.Click+=delegate { State.MarkLinkedJpegs=linked.IsChecked==true; Dirty(); };
            strip=Q<ListBox>("Strip"); picture=Q<Image>("Picture"); stage=Q<Grid>("Stage");
            SetSelectionControls();
            SetViewer(); SetCropControls(); MakeFilters(); SetPanelLayout(); SetFolderPanel(); MakeLabels(); MakeEditor();
            SetAdjustmentControls();
        }

        bool stateDirty, marksDirty, presetsDirty;
        void Dirty(bool marks=false,bool presets=false)
        {
            stateDirty=true; marksDirty|=marks; presetsDirty|=presets;
            ScheduleSave();
        }
        void ScheduleSave()
        {
            if (!saving.IsEnabled) saving.Start();
        }
        bool Flush()
        {
            saving.Stop();
            try
            {
                FlushAdjustments();
                frameEdits.Flush();
                if(marksDirty && !string.IsNullOrEmpty(State.Folder))
                {
                    Store.Save(Store.Labels(State.Folder),marks);
                    marksDirty=false;
                }
                if(stateDirty)
                {
                    Store.SaveWorkspace(State,presetsDirty);
                    stateDirty=presetsDirty=false;
                }
                return true;
            }
            catch(Exception e) { Error(L.T("Не удалось сохранить изменения.\n")+e.Message); return false; }
        }

        List<Frame> frames=new List<Frame>(), visible=new List<Frame>();
        Frame[] hiddenRaws;
        Dictionary<string,int> marks=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        int index=-1, folderRequest;
        enum WorkspaceMode { Cull, Convert, Editing }
        WorkspaceMode mode;
        // The camera recipe editor is specific to Convert.
        bool edit { get { return mode==WorkspaceMode.Convert; } }
        bool Editing { get { return mode==WorkspaceMode.Editing; } }
        bool binding,readingFolder;
        Frame current;
        readonly List<Button> tags=new List<Button>();
        readonly List<TextBlock> metadata=new List<TextBlock>();
        ImageCache cache;
        readonly RafScanQueue rafScan;
        ListBox strip;
        void OpenPath(string path)
        {
            if(Directory.Exists(path)) OpenFolder(path,null);
            else if(File.Exists(path) && Frame.Supports(path)) OpenFolder(Path.GetDirectoryName(Path.GetFullPath(path)),Path.GetFileName(path));
            else Note(L.F("Откройте папку или снимок ({0}, JPEG, PNG, BMP, TIFF).",Frame.RawFormats));
        }
        void Choose()
        {
            var path=FolderPicker.Choose(Win,L.T("Папка со снимками"),State.Folder);
            if(path!=null) OpenFolder(path,null);
        }
        internal async void OpenFolder(string folder, string target)
        {
            if(deleting || ApplyingPhotoEdits) return;
            if (!Flush()) { SyncFolderTree(); return; }
            if(edit && target!=null && Frame.CullOnly(target)) Mode(WorkspaceMode.Cull);
            treeRequest++;
            int request=++folderRequest;
            CancelRafCheck();
            readingFolder=true;
            B("CheckIntegrity").IsEnabled=false;
            B("PasteImages").IsEnabled=false;
            B("DeletePhoto").IsEnabled=false;
            T("PathTitle").Text=L.T("Чтение папки…");
            try
            {
                string dir=Path.GetFullPath(folder);
                var thumbs=new ThumbQueue(Win.Dispatcher,frameEdits,proofCache,rafScan) { Edge=thumbnailEdge };
                var list=await Task.Run(()=>Frame.List(dir,thumbs));
                if(request!=folderRequest) return;
                thumbs.FastProof=State.FastProof;
                thumbs.LocalPreview=Editing;
                if(!Flush()) { T("PathTitle").Text=State.Folder; SyncFolderTree(); return; }
                var labelPath=Store.Labels(dir);
                var loaded=File.Exists(labelPath)?new Dictionary<string,int>(Store.Read<Dictionary<string,int>>(labelPath),StringComparer.OrdinalIgnoreCase):
                    new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
                if (loaded.Values.Any(x=>x<0 || x>5)) throw new InvalidDataException(L.T("Файл меток повреждён."));
                marks=loaded;
                State.Folder=dir; frames=list; hiddenRaws=null; originByJpeg.Clear();
                rafCount=frames.Count(f=>f.IsRaf);
                foreach(var f in frames) marks.TryGetValue(f.Name,out f.Label);
                if(edit) SwitchRollMode();
                CountLabels();
                T("PathTitle").Text=dir; T("PathTitle").ToolTip=dir;
                Win.Title=(new DirectoryInfo(dir)).Name+"   ·   Kadr RAW";
                history.Clear();
                // DisplaySelection closes the crop editor while the previous frame is still valid.
                var wanted=frames.FirstOrDefault(f=>string.Equals(f.Name,target,StringComparison.OrdinalIgnoreCase));
                ClearFilters(); Rebind(Math.Max(0,frames.IndexOf(wanted))); Dirty();
                SyncFolderTree();
            }
            catch(Exception e)
            {
                if(request!=folderRequest) return;
                T("PathTitle").Text=State.Folder;
                SyncFolderTree();
                Error(L.T("Не удалось открыть папку.\n")+e.Message);
                return;
            }
            finally
            {
                if(request==folderRequest) { readingFolder=false; UpdateSelectionActions(); DisplayRafCheck(); }
            }
            if(rafCount>0 && Win.IsVisible && (State.CheckRafOnOpen ?? (started && AskRafCheck()))
                && request==folderRequest) StartRafCheck();
        }
        // Keep the same frames, labels and undo history. Rebuild pairs only when
        // the set of possible RAW companions changes (e.g. A.NEF and A.RAF).
        bool SwitchRollMode()
        {
            if(edit) hiddenRaws=frames.Where(f=>f.IsCullOnly).ToArray();
            if(hiddenRaws==null || hiddenRaws.Length==0) return false;
            var files=edit?frames.Where(InMode):frames.Concat(hiddenRaws);
            frames=Frame.Ordered(files,originByJpeg).ToList();
            if(!edit) hiddenRaws=null;
            return true;
        }
        static Ellipse Circle(int label)
        {
            return new Ellipse{Width=11,Height=11,Fill=label==0?Brushes.Transparent:Ink(Frame.Colors[label]),
                Stroke=label==0?Muted:Brushes.Transparent,StrokeThickness=1,VerticalAlignment=VerticalAlignment.Center};
        }
        void MakeLabels()
        {
            for(int i=1;i<=6;i++)
            {
                int k=i%6;
                var row=new DockPanel();
                var key=Text(Frame.Keys[k].ToString(),11,Muted); key.HorizontalAlignment=HorizontalAlignment.Center;
                Dock(row,new Border{Background=Ink("#18191C"),CornerRadius=new CornerRadius(3),Child=key,Width=22,Height=19},System.Windows.Controls.Dock.Right);
                Dock(row,Circle(k));
                var label=Text(Frame.Names[k]); label.Margin=new Thickness(11,0,0,0); row.Children.Add(label);
                var b=Btn("",()=>Mark(k));
                b.Content=row; b.Padding=new Thickness(8,4,8,4); b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                b.Margin=new Thickness(0,0,0,2); tags.Add(b);
                Q<StackPanel>("Tags").Children.Add(b);
            }
            foreach(string name in new[]{L.T("Камера"),L.T("Объектив"),L.T("Размер"),L.T("Снято")})
            {
                var p=new DockPanel { Margin=new Thickness(0,4,0,4) };
                var key=Text(name,12,Muted); key.Width=80; Dock(p,key);
                var val=Text("—",12); val.TextAlignment=TextAlignment.Right; metadata.Add(val); p.Children.Add(val);
                Q<StackPanel>("Metadata").Children.Add(p);
                AddInfoRow(name,val);
            }
            SetInfoPanel();
        }
        // One history entry per user action, even when the original labels differ.
        sealed class LabelEdit
        {
            public Tuple<Frame,int>[] Changes;
            // Automatically labeled JPEGs should never become selected by Undo.
            public Frame[] Selection;
        }
        readonly Stack<LabelEdit> history=new Stack<LabelEdit>();
        void ForgetHistory(HashSet<Frame> removed)
        {
            var keep=history.Reverse().ToArray();
            history.Clear();
            foreach(var group in keep)
            {
                group.Changes=group.Changes.Where(x=>!removed.Contains(x.Item1)).ToArray();
                if(group.Changes.Length==0) continue;
                group.Selection=group.Selection.Where(f=>!removed.Contains(f)).ToArray();
                history.Push(group);
            }
        }
        void ChangeLabel(Frame frame,int label)
        {
            if(InMode(frame))
            {
                var totals=Totals(frame);
                totals[frame.Label]--; totals[label]++;
                if(damagedFiles.Contains(frame)) { damagedTotals[frame.Label]--; damagedTotals[label]++; }
            }
            frame.Mark(label);
            if(label==0) marks.Remove(frame.Name); else marks[frame.Name]=label;
            Dirty(true);
        }
        internal void Undo()
        {
            if(history.Count==0) { Note(L.T("Нет изменений меток для отмены.")); return; }
            var action=history.Pop();
            var last=action.Changes;
            foreach(var item in last) ChangeLabel(item.Item1,item.Item2);
            var restored=action.Selection.Where(MatchesType).ToArray();
            if(restored.Any(f=>!MatchesLabel(f.Label))) labelFilter.Clear();
            if(restored.Length>0) Rebind(0,restored);
            else if(labelFilter.Count>0) Rebind(index,SelectedFrames());
            else UpdateBars();
            Note(last.Length==1?L.F("Метка восстановлена   ·   {0}",last[0].Item1.Name):L.F("Восстановлены метки у {0} файлов",last.Length));
        }
        internal void Mark(int label)
        {
            if(current==null) return;
            var selection=SelectedFrames();
            IEnumerable<Frame> targets=selection;
            if(!edit && State.MarkLinkedJpegs)
                targets=selection.Union(selection.Where(f=>f.LinkedJpegs!=null).SelectMany(f=>f.LinkedJpegs));
            var changes=targets.Where(f=>f.Label!=label).Select(f=>Tuple.Create(f,f.Label)).ToArray();
            bool reveal=labelFilter.Count>0 && changes.Any(x=>MatchesType(x.Item1) && !MatchesLabel(x.Item2));
            if(changes.Length>0)
            {
                history.Push(new LabelEdit { Changes=changes,Selection=selection });
                foreach(var item in changes) ChangeLabel(item.Item1,label);
            }
            if(fullscreen || selection.Length>1) Note(Frame.Names[label]+"   ·   "+(selection.Length>1?L.F("Выбрано {0}",selection.Length):current.Name));
            if(!MatchesLabel(label))
            {
                Rebind(visible.IndexOf(selection[0]));
            }
            else
            {
                if(reveal) Rebind(index,selection);
                if(State.Advance && selection.Length==1 && index+1<visible.Count) Move(1);
                else if(!reveal) UpdateBars();
            }
        }
        void Move(int d) { if(visible.Count!=0) Select(Math.Max(0,Math.Min(visible.Count-1,index+d))); }
        void UpdateBars()
        {
            rafScan.Select(current);
            UpdateFilters();
            for(int i=0;i<6;i++)
            {
                Highlight(tags[i],current!=null && current.Label==(i+1)%6 && strip.SelectedItems.Cast<Frame>().All(f=>f.Label==current.Label));
                tags[i].IsEnabled=current!=null;
            }
            T("Counter").Text=(index+1)+" / "+visible.Count;
            T("Filename").Text=current==null?"":current.Name;
            Q<Ellipse>("CurrentDot").Fill=current==null?Brushes.Transparent:current.Dot;
            B("Prev").IsEnabled=index>0; B("Next").IsEnabled=index>=0 && index<visible.Count-1;
            B("Fit").IsEnabled=B("Actual").IsEnabled=B("Fullscreen").IsEnabled=current!=null && !Cropping;
            UpdateCropButton();
            UpdateSelectionActions();
            refreshBanks.IsEnabled=!busy;
            syncBalance.IsEnabled=!busy && State.Camera!=null && synced;
            UpdateFrameWrite();
            writePreset.IsEnabled=selectedPreset!=null && !busy;
            B("Connect").IsEnabled=!busy;
            if(!busy) T("Status").Text=edit?(current!=null && current.IsRaster?
                current.PreviewTitle+"   ·   "+current.Name:"JPEG Fine   ·   L 3:2   ·   sRGB     /     "+L.T("Камера FUJIFILM по USB")):
                L.T("Отбор без камеры")+(frames.Count>0?"    ·    "+L.F("С меткой  {0} из {1}",frames.Count-rawTotals[0]-jpegTotals[0],frames.Count):"");
            if(!busy && Editing)
                T("Status").Text=strip.SelectedItems.Count>1?L.T("Пресеты действуют на выделение, ползунки — на текущий кадр"):
                    current!=null && current.IsRaw?L.T("Редактирование превью RAW   ·   Сохранение в JPEG"):L.T("Редактирование без камеры");
            else if(!busy && strip.SelectedItems.Count>1 && (!edit || (current!=null && current.IsRaf)))
                T("Status").Text=edit?L.T("Коррекция применяется только к выделенным RAF"):L.T("Метки и удаление применяются ко всем выделенным файлам");
        }
        static string EditorKeys { get { return L.T("Enter  Проявить      Shift+Enter  Предпросмотр      Пробел  Сравнить      C  Кадрировать"); } }
        static string CullKeys { get { return L.T("← →  Кадры      6–9, 5  Метки      0  Снять      Del  В корзину      F1  Справка"); } }
        void Mode(WorkspaceMode next,bool restoring=false)
        {
            if(next==WorkspaceMode.Editing && !State.ExperimentalFeatures) return;
            if(Editing && !CommitAdjustments()) return;
            deleteOnRelease=false;
            if(correctionMenu!=null) correctionMenu.IsOpen=false;
            CancelEditPicker();
            Compare(false);
            CloseCrop();
            bool wasEditing=Editing,wasConverting=edit;
            mode=next;
            if(wasEditing!=Editing && frames.Count>0)
            {
                frames[0].Queue.LocalPreview=Editing;
                foreach(var frame in frames) if(frame.IsRaf) frame.Queue.Invalidate(frame);
            }
            bool changed=edit!=wasConverting;
            SetRawFilterTitle();
            bool emptyRoll=frames.Count==0;
            bool clearDamage=edit && fileFilter==FileFilter.Damaged;
            if(clearDamage) fileFilter=FileFilter.All;
            if(changed && (SwitchRollMode() || clearDamage))
            {
                CountLabels();
                var keep=SelectedFrames();
                if(!edit && keep.Length==0) keep=frames.Where(f=>f.IsCullOnly && f.Name==State.LastFile).ToArray();
                Rebind(emptyRoll || clearDamage?0:-1,keep);
            }
            else if(current==null) ShowEmptyViewer();
            if(edit && changed)
            {
                if(!EnsureCurrentRaf()) OpenFrameEditor();
            }
            else if(edit) Sync();
            Show("SelectPane",!edit && !Editing); Show("DeletePanel",!edit && !Editing);
            Show("EditPane",edit); Show("ExportPanel",edit);
            Show("OptionsScroll",!Editing);
            Show("EditRail",Editing);
            if(Editing) EnsureAdjustmentTools();
            UpdatePanels();
            Q<ScrollViewer>("OptionsScroll").ScrollToHome();
            foreach(var name in new[]{"Cull","Convert","Editing"})
            {
                bool selected=name==mode.ToString();
                B(name).Background=selected?Ink("#3C3E44"):Brushes.Transparent;
                B(name).Foreground=selected?Gold:Muted;
            }
            if(!edit) T("Keys").Text=CullKeys;
            if(!edit) CancelQueuedProof();
            UpdateBars();
            if(wasEditing!=Editing) { zoomOwner=null; RefreshImage(); }
            if(!restoring && edit && started && !cameraChecked && !busy && (current==null || current.IsRaf)) LoadCamera(true);
        }
    }
}
