using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        // Keep a snapshot in this window. Later edits and recycled cards must
        // not change what will be pasted or touch the system clipboard.
        FrameEdits.Snapshot copiedAdjustments;
        string copiedFrom;
        internal ContextMenu correctionMenu;
        internal bool PastingAdjustments { get; private set; }

        void StripMenu(object sender,MouseButtonEventArgs e)
        {
            if(e.ChangedButton!=MouseButton.Right) return;
            var hit=e.OriginalSource as DependencyObject;
            var card=hit==null?null:ItemsControl.ContainerFromElement(strip,hit) as ListBoxItem;
            if(card==null) return;
            e.Handled=true;
            if(correctionMenu!=null) correctionMenu.IsOpen=false;
            var frame=strip.ItemContainerGenerator.ItemFromContainer(card) as Frame;
            if(frame==null || !frame.IsRaf) return;

            FrameEdits.Snapshot saved;
            try { saved=frameEdits.Read(frame); }
            catch(Exception ex) { Note(L.T("Не удалось восстановить настройки кадра. ")+ex.Message); return; }
            var selection=card.IsSelected?SelectedFrames():new[]{frame};
            var targets=selection
                .Where(f=>f.IsRaf && !string.Equals(f.FilePath,copiedFrom,StringComparison.OrdinalIgnoreCase)).ToArray();
            var menu=new ContextMenu { Style=(Style)Win.FindResource("adjustmentsMenu"),Tag=frame.Name,
                PlacementTarget=card,Placement=PlacementMode.MousePoint };
            var itemStyle=(Style)Win.FindResource("adjustmentsAction");
            var copy=new MenuItem {Name="CopyAdjustments",Header=L.T("Копировать настройки коррекции"),
                Icon="\uE8C8",Style=itemStyle,IsEnabled=saved!=null && saved.Settings.HasCorrections(saved.Original)};
            if(!copy.IsEnabled) copy.ToolTip=L.T("У этого RAF нет коррекций");
            ToolTipService.SetShowOnDisabled(copy,true);
            copy.Click+=delegate
            {
                if(!copy.IsEnabled) return;
                menu.IsOpen=false;
                copiedAdjustments=new FrameEdits.Snapshot {Settings=saved.Settings.Copy(),
                    Original=saved.Original==null?null:saved.Original.Copy(),PresetId=saved.PresetId,
                    CameraBank=FrameEdits.LinkedBank(saved.Settings,saved.BankOrigin,State.Camera)};
                copiedFrom=frame.FilePath;
                Note(L.F("Коррекция скопирована   ·   {0}",frame.Name));
            };
            var paste=new MenuItem {Name="PasteAdjustments",Icon="\uE77F",Style=itemStyle,
                Header=selection.Length>1 && targets.Length>0?L.F("Вставить настройки коррекции   ·   {0} RAF",targets.Length):
                    L.T("Вставить настройки коррекции"),
                IsEnabled=copiedAdjustments!=null && targets.Length!=0 && CanPasteAdjustments};
            paste.Click+=delegate
            {
                if(!paste.IsEnabled) return;
                menu.IsOpen=false;
                PasteAdjustments(targets);
            };
            menu.Items.Add(copy);
            menu.Items.Add(paste);
            menu.Closed+=delegate { if(correctionMenu==menu) correctionMenu=null; };
            correctionMenu=menu;
            menu.IsOpen=true;
        }

        bool CanPasteAdjustments { get { return !PastingAdjustments && !Cropping && (!busy || runningProof!=null); } }

        async void PasteAdjustments(Frame[] targets)
        {
            if(!CanPasteAdjustments || copiedAdjustments==null || targets.Length==0) return;
            var source=copiedAdjustments;
            int request=folderRequest;
            PastingAdjustments=true;
            try
            {
                // Prepare the whole selection before changing any frame. Only
                // relative edits require reading the destination's MakerNote.
                var prepared=await Task.Run(()=>targets.Select(target=>
                {
                    var file=new FileInfo(target.FilePath);
                    if(!file.Exists || file.Length!=target.Length || file.LastWriteTimeUtc.Ticks!=target.WriteUtcTicks)
                        throw new IOException(L.F("Файл изменился или недоступен. Откройте папку заново.   ·   {0}",target.Name));
                    var original=source.Original==null?null:Preview.Metadata(target.FilePath).AsShot;
                    var settings=source.Settings.CorrectionsOn(source.Original,original);
                    // Copying a photo's adjustments includes its EV, unlike selecting a recipe.
                    settings.Exposure=source.Settings.Exposure;
                    settings.Check();
                    return new { Target=target, Original=original, Settings=settings };
                }).ToArray());
                if(!Win.IsVisible || request!=folderRequest) return;
                if(Cropping || (busy && runningProof==null))
                {
                    Note(L.T("Завершите текущую операцию и повторите вставку."));
                    return;
                }
                int edited=targets.Select(frameEdits.Read).Count(s=>s!=null && s.Settings.HasCorrections(s.Original));
                if(edited>0 && !Confirm(L.F("Заменить существующие настройки коррекции? Кадров с правками — {0}. Кадрирование и метки сохранятся.",edited))) return;
                var preset=State.PresetById(source.PresetId);
                string presetId=preset==null?null:preset.LocalId;
                foreach(var item in prepared)
                {
                    if(item.Target==current) SetFrameCorrections(item.Settings,item.Original,source.CameraBank,presetId);
                    else frameEdits.Remember(item.Target,item.Settings,item.Original,source.CameraBank,presetId,State.Camera);
                }
                if(Flush()) Note(L.F("Коррекция применена   ·   {0} RAF",targets.Length));
            }
            catch(Exception ex) { Error(L.T("Не удалось вставить настройки коррекции. ")+ex.Message); }
            finally { PastingAdjustments=false; }
        }
    }
}
