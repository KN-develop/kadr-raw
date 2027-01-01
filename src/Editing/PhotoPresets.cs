using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Microsoft.Win32;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        static string EditPresetFolder { get { return Path.Combine(Store.Root,"photo-presets"); } }
        readonly Dictionary<string,LightroomPreset> photoPresets=new Dictionary<string,LightroomPreset>();
        TextBox editPresetName;
        StackPanel editPresetList;
        TextBlock presetResult;
        bool presetsLoaded;

        void BuildEditPresets(StackPanel host)
        {
            host.Margin=new Thickness(14,11,14,12);
            var heading=Text(L.T("Пресеты"),15);
            heading.FontWeight=FontWeights.SemiBold;
            host.Children.Add(heading);
            var tools=new UniformGrid { Rows=1,Margin=new Thickness(0,12,0,8) };
            var import=Btn(L.T("Импорт"),ChooseEditPresets,L.T("Добавить пресеты Lightroom (.xmp, .lrtemplate, .zip)"));
            var export=Btn(L.T("Экспорт"),ChooseEditPresetExport,L.T("Экспортировать настройки снимка в XMP"));
            import.Name="ImportEditPresets";
            export.Name="ExportEditPreset";
            Win.RegisterName(import.Name,import);
            Win.RegisterName(export.Name,export);
            import.Margin=new Thickness(0,0,4,0);
            export.Margin=new Thickness(4,0,0,0);
            tools.Children.Add(import);
            tools.Children.Add(export);
            host.Children.Add(tools);
            var hint=Text(L.T("Импорт из XMP, LRTEMPLATE и ZIP. Экспорт настроек снимка в XMP без кадрирования и перспективы."),12,Muted);
            hint.TextWrapping=TextWrapping.Wrap;
            host.Children.Add(hint);
            var limited=Text(L.T("Размытие, цвет точки и ручная коррекция аберрации переносятся только между копиями Kadr RAW."),12,Gold);
            limited.TextWrapping=TextWrapping.Wrap;
            limited.Margin=new Thickness(0,6,0,0);
            host.Children.Add(limited);
            host.Children.Add(SeparatorLine());
            AdjustmentLabel(host,L.T("Название пресета"));
            editPresetName=new TextBox { MaxLength=100,Name="EditPresetName" };
            AutomationProperties.SetName(editPresetName,L.T("Название пресета"));
            Win.RegisterName(editPresetName.Name,editPresetName);
            host.Children.Add(editPresetName);
            var create=Btn(L.T("Сохранить пресет"),SaveEditPreset);
            create.Name="CreateEditPreset";
            Win.RegisterName(create.Name,create);
            create.Margin=new Thickness(0,7,0,0);
            host.Children.Add(create);
            presetResult=Text("",12,Gold);
            presetResult.Visibility=Visibility.Collapsed;
            presetResult.TextWrapping=TextWrapping.Wrap;
            presetResult.Margin=new Thickness(0,10,0,0);
            host.Children.Add(presetResult);
            host.Children.Add(SeparatorLine());
            AdjustmentLabel(host,L.T("Мои пресеты"));
            var scope=Text("",12,Gold);
            scope.Name="EditPresetScope";
            Win.RegisterName(scope.Name,scope);
            scope.TextWrapping=TextWrapping.Wrap;
            scope.Margin=new Thickness(0,0,0,6);
            host.Children.Add(scope);
            editPresetList=new StackPanel();
            host.Children.Add(editPresetList);
            presetsLoaded=false;
            editPresetName.PreviewKeyDown+=(s,e)=>
            {
                if(e.Key==Key.Enter && create.IsEnabled) { SaveEditPreset(); e.Handled=true; }
                if(e.Key==Key.Escape) { Keyboard.Focus(Win); e.Handled=true; }
            };
            bool? controlsEnabled=null;
            Action sync=delegate
            {
                if(activeTool!="Presets") return;
                int count=strip.SelectedItems.Count;
                scope.Visibility=count>1?Visibility.Visible:Visibility.Collapsed;
                scope.Text=L.F("Пресет применится ко всем выделенным кадрам ({0}).",count);
                import.IsEnabled=!busy;
                export.IsEnabled=CanAdjust && !CurrentEdits.IsEmpty;
                create.IsEnabled=export.IsEnabled && editPresetName.Text.Trim()!="";
                limited.Visibility=CurrentEdits.Changed("Blur") || CurrentEdits.Changed("Aberration") ||
                    CurrentEdits.Changed("PointLum") || CurrentEdits.Changed("PointShift") || CurrentEdits.Changed("PointSat")?
                    Visibility.Visible:Visibility.Collapsed;
                if(controlsEnabled==CanApplyEditPreset && editPresetList.IsEnabled==!busy) return;
                controlsEnabled=CanApplyEditPreset;
                editPresetList.IsEnabled=!busy;
                foreach(var row in editPresetList.Children.OfType<DockPanel>())
                {
                    row.Children[1].IsEnabled=CanApplyEditPreset;
                }
            };
            editPresetName.TextChanged+=delegate { sync(); };
            editRefresh.Add(sync);
            if(activeTool=="Presets") LoadEditPresets();
        }

        void PresetResult(string message,string[] ignored=null)
        {
            if(ignored!=null && ignored.Length!=0)
            {
                message+="\n"+L.F("Пропущено полей  ·  {0}",ignored.Length);
                message+="\n"+string.Join(", ",ignored.Take(3))+(ignored.Length>3?"…":"");
            }
            presetResult.Text=message;
            presetResult.ToolTip=ignored==null || ignored.Length==0?null:string.Join(", ",ignored);
            presetResult.Visibility=message==""?Visibility.Collapsed:Visibility.Visible;
        }

        void LoadEditPresets()
        {
            if(presetsLoaded) return;
            photoPresets.Clear();
            int bad=0;
            try
            {
                if(Directory.Exists(EditPresetFolder))
                    foreach(var path in Directory.EnumerateFiles(EditPresetFolder,"*.xmp"))
                    {
                        try { photoPresets[path]=LightroomPreset.Read(path); }
                        catch(Exception) { bad++; }
                    }
                presetsLoaded=true;
            }
            catch(Exception e) { PresetResult(e.Message); }
            if(bad>0) PresetResult(L.F("Не удалось прочитать пресетов  ·  {0}",bad));
            ShowPresetList();
        }

        void ShowPresetList()
        {
            editPresetList.Children.Clear();
            if(photoPresets.Count==0)
            {
                var empty=Text(L.T("Импортируйте пресеты или сохраните настройки текущего снимка."),12,Muted);
                empty.TextWrapping=TextWrapping.Wrap;
                editPresetList.Children.Add(empty);
            }
            foreach(var pair in photoPresets.OrderBy(p=>p.Value.Name,StringComparer.CurrentCultureIgnoreCase))
            {
                string path=pair.Key;
                var preset=pair.Value;
                var row=new DockPanel { Margin=new Thickness(0,2,0,2) };
                var delete=Btn("\uE74D",()=>RemoveEditPreset(path),L.T("Удалить из библиотеки"));
                delete.FontFamily=new System.Windows.Media.FontFamily("Segoe MDL2 Assets");
                delete.Style=(Style)Win.FindResource("flat");
                delete.Foreground=Muted;
                delete.Padding=new Thickness(7,4,7,4);
                AutomationProperties.SetName(delete,(string)delete.ToolTip);
                Dock(row,delete,System.Windows.Controls.Dock.Right);
                var apply=Btn("",()=>ApplyEditPreset(path),preset.Name);
                apply.Content=Text(preset.Name,13);
                apply.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                apply.IsEnabled=CanApplyEditPreset;
                AutomationProperties.SetName(apply,preset.Name);
                if(preset.Skipped.Length>0)
                    apply.ToolTip=preset.Name+"\n"+L.F("Пропущено полей  ·  {0}",preset.Skipped.Length)+"\n"+string.Join(", ",preset.Skipped);
                row.Children.Add(apply);
                editPresetList.Children.Add(row);
            }
        }

        static string StoreEditPreset(LightroomPreset preset,HashSet<string> names)
        {
            Directory.CreateDirectory(EditPresetFolder);
            string original=preset.Name;
            int cut=Math.Min(110,original.Length);
            if(cut>0 && char.IsHighSurrogate(original[cut-1])) cut--;
            for(int i=2;names.Contains(preset.Name);i++)
                preset.Name=original.Substring(0,cut)+" ("+i+")";
            // Never use an imported title as a path or modify the source file.
            string path=Path.Combine(EditPresetFolder,Guid.NewGuid().ToString("N")+".xmp");
            preset.Save(path);
            names.Add(preset.Name);
            return path;
        }

        HashSet<string> EditPresetNames()
        {
            return new HashSet<string>(photoPresets.Values.Select(p=>p.Name),StringComparer.CurrentCultureIgnoreCase);
        }

        void SaveEditPreset()
        {
            if(!CanAdjust || CurrentEdits.IsEmpty || string.IsNullOrWhiteSpace(editPresetName.Text)) return;
            try
            {
                LoadEditPresets();
                var preset=LightroomPreset.Capture(editPresetName.Text,CurrentEdits);
                photoPresets.Add(StoreEditPreset(preset,EditPresetNames()),preset);
                ShowPresetList();
                PresetResult(L.F("Сохранён пресет «{0}»",preset.Name));
                editPresetName.Clear();
                Keyboard.Focus(Win);
            }
            catch(Exception e) { PresetResult(e.Message); }
        }

        void RemoveEditPreset(string path)
        {
            var preset=photoPresets[path];
            if(!Confirm(L.F("Удалить пресет «{0}» из библиотеки Kadr RAW?",preset.Name))) return;
            try
            {
                File.Delete(path);
                photoPresets.Remove(path);
                ShowPresetList();
                PresetResult("");
            }
            catch(Exception e) { PresetResult(e.Message); }
        }

        async void ChooseEditPresets()
        {
            var dialog=new OpenFileDialog { Multiselect=true,Title=L.T("Импорт пресетов"),
                Filter="Lightroom|*.xmp;*.lrtemplate;*.zip|Lightroom XMP|*.xmp|Lightroom Classic|*.lrtemplate|ZIP|*.zip" };
            if(dialog.ShowDialog(Win)==true) await ImportEditPresets(dialog.FileNames);
        }

        internal async Task<int> ImportEditPresets(IEnumerable<string> paths)
        {
            if(busy) return 0;
            LoadEditPresets();
            var names=EditPresetNames();
            var imported=new Dictionary<string,LightroomPreset>();
            var errors=new List<string>();
            var skipped=new HashSet<string>();
            var sources=paths.ToArray();
            Busy(true,false);
            Activity(L.T("Импорт пресетов"));
            try
            {
                await Task.Run(delegate
                {
                    Action<string,Exception> problem=(name,e)=>errors.Add(name+"  ·  "+e.Message);
                    Action<LightroomPreset> add=preset=>
                    {
                        imported.Add(StoreEditPreset(preset,names),preset);
                        skipped.UnionWith(preset.Skipped);
                    };
                    foreach(string path in sources)
                    {
                        try
                        {
                            if(path.EndsWith(".zip",StringComparison.OrdinalIgnoreCase)) PresetPack.Read(path,add,problem);
                            else add(LightroomPreset.Read(path));
                        }
                        catch(Exception e) { problem(Path.GetFileName(path),e); }
                    }
                });
                foreach(var pair in imported) photoPresets[pair.Key]=pair.Value;
            }
            finally { Busy(false,false); }
            ShowPresetList();
            var message=L.F("Добавлено пресетов  ·  {0}",imported.Count);
            if(errors.Count>0) message+="\n"+string.Join("\n",errors.Take(3));
            PresetResult(message,skipped.Take(128).ToArray());
            return imported.Count;
        }

        internal void ApplyEditPreset(string path)
        {
            if(!CanApplyEditPreset) return;
            try
            {
                var preset=LightroomPreset.Read(path);
                var selection=SelectedFrames();
                if(selection.Length>1)
                {
                    ApplyToPhotos(selection,preset.Apply,L.F("Пресет «{0}»",preset.Name),preset.Skipped);
                    return;
                }
                RecordAdjustments(preset.Apply(CurrentEdits));
                PresetResult(L.F("Применён пресет «{0}»",preset.Name),preset.Skipped);
            }
            catch(Exception e) { PresetResult(e.Message); }
        }

        void ChooseEditPresetExport()
        {
            if(!CanAdjust || CurrentEdits.IsEmpty) return;
            string name=string.IsNullOrWhiteSpace(editPresetName.Text)?current.Stem+"-preset":editPresetName.Text.Trim();
            var dialog=new SaveFileDialog { Title=L.T("Экспорт пресета"),Filter="Lightroom XMP|*.xmp",DefaultExt=".xmp",
                OverwritePrompt=true,FileName=string.Join("_",name.Split(Path.GetInvalidFileNameChars())) };
            if(dialog.ShowDialog(Win)!=true) return;
            try
            {
                ExportEditPreset(dialog.FileName);
                PresetResult(L.F("Сохранён {0}",Path.GetFileName(dialog.FileName)));
            }
            catch(Exception e) { PresetResult(e.Message); }
        }

        internal void ExportEditPreset(string path)
        {
            if(!CanAdjust || CurrentEdits.IsEmpty) return;
            LightroomPreset.Capture(Path.GetFileNameWithoutExtension(path),CurrentEdits).Save(path,true);
        }
    }
}
