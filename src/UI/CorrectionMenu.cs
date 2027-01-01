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
        Crop copiedCrop;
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
            if(frame==null || deleting) return;
            var menu=new ContextMenu { Style=(Style)Win.FindResource("adjustmentsMenu"),Tag=frame.Name,
                PlacementTarget=card,Placement=PlacementMode.MousePoint };
            var itemStyle=(Style)Win.FindResource("adjustmentsAction");
            var selection=card.IsSelected?SelectedFrames():new[]{frame};
            if(!edit || frame.IsJpeg)
            {
                var files=DeleteTargets(selection);
                bool develop=edit;
                bool selected=card.IsSelected;
                if(files.Length>1) menu.Tag=edit?L.F("Выбрано JPEG  ·  {0}",files.Length):L.F("Выбрано {0}",files.Length);
                var remove=new MenuItem { Name="DeletePhoto",Header=L.T("Удалить"),Icon="\uE74D",
                    Style=itemStyle,Foreground=Ink("#F6BCB8"),IsEnabled=CanDeletePhotos };
                remove.Click+=delegate
                {
                    menu.IsOpen=false;
                    if(!remove.IsEnabled || edit!=develop || !visible.Contains(frame)) return;
                    if(selected && !selection.SequenceEqual(SelectedFrames())) return;
                    DeletePhotos(files);
                };
                menu.Items.Add(remove);
            }
            else if(frame.IsRaf) AddCorrectionActions(menu,itemStyle,frame,selection);
            if(menu.Items.Count==0) return;
            menu.Closed+=delegate { if(correctionMenu==menu) correctionMenu=null; };
            correctionMenu=menu;
            menu.IsOpen=true;
        }

        void AddCorrectionActions(ContextMenu menu,Style itemStyle,Frame frame,Frame[] selection)
        {
            FrameEdits.Snapshot saved;
            try { saved=frameEdits.Read(frame); }
            catch(Exception ex) { Note(L.T("Не удалось восстановить настройки кадра. ")+ex.Message); return; }
            if(saved!=null && !saved.Settings.HasCorrections(saved.Original)) saved=null;
            Crop crop=null;
            try { crop=CropStore.Read(frame.FilePath); }
            catch(Exception ex) { Note(L.T("Кадрирование недоступно. ")+ex.Message); }
            if(crop!=null && crop.IsEmpty) crop=null;
            var targets=selection
                .Where(f=>f.IsRaf && !string.Equals(f.FilePath,copiedFrom,StringComparison.OrdinalIgnoreCase)).ToArray();
            var copy=new MenuItem {Name="CopyAdjustments",Header=L.T("Копировать настройки"),
                Icon="\uE8C8",Style=itemStyle,IsEnabled=saved!=null || crop!=null};
            if(!copy.IsEnabled) copy.ToolTip=L.T("У этого RAF нет коррекции или кадрирования");
            ToolTipService.SetShowOnDisabled(copy,true);
            copy.Click+=delegate
            {
                if(!copy.IsEnabled) return;
                menu.IsOpen=false;
                copiedCrop=crop==null?null:crop.Copy();
                copiedAdjustments=saved==null?null:new FrameEdits.Snapshot {Settings=saved.Settings.Copy(),
                    Original=saved.Original==null?null:saved.Original.Copy(),PresetId=saved.PresetId,
                    CameraBank=FrameEdits.LinkedBank(saved.Settings,saved.BankOrigin,State.Camera)};
                copiedFrom=frame.FilePath;
                Note(L.F("Настройки скопированы   ·   {0}",frame.Name));
            };
            var paste=new MenuItem {Name="PasteAdjustments",Icon="\uE77F",Style=itemStyle,
                Header=selection.Length>1 && targets.Length>0?L.F("Вставить настройки…   ·   {0} RAF",targets.Length):
                    L.T("Вставить настройки…"),
                IsEnabled=(copiedAdjustments!=null || copiedCrop!=null) && targets.Length!=0 && CanPasteAdjustments};
            paste.Click+=delegate
            {
                if(!paste.IsEnabled || !CanPasteAdjustments) return;
                menu.IsOpen=false;
                PasteDialog(targets);
            };
            menu.Items.Add(copy);
            menu.Items.Add(paste);
        }

        bool CanPasteAdjustments { get { return !PastingAdjustments && !Cropping && (!busy || runningProof!=null); } }

        sealed class PasteTarget
        {
            public Frame Frame;
            public Crop Crop;
            public FrameEdits.Snapshot Edits;
        }

        internal static Crop CropForTarget(Crop source,PhotoInfo info)
        {
            var crop=source.Copy();
            bool turn=crop.Turns%2!=0;
            double w=turn?info.PreviewHeight:info.PreviewWidth,h=turn?info.PreviewWidth:info.PreviewHeight;
            // Preserve normalized coordinates exactly unless a different orientation or
            // aspect needs a smaller rectangle to keep the chosen ratio or angle.
            double ratio=Ratio(crop.Aspect);
            if((ratio>0 && Math.Abs(crop.Width*w/(crop.Height*h)-ratio)>.00001) || !CropGeometry.Contains(crop,w,h))
            {
                CropGeometry.Fit(crop,w,h,ratio);
                if(!CropGeometry.Contains(crop,w,h)) throw new InvalidDataException(L.T("Рамка выходит за границы кадра."));
            }
            return crop;
        }

        static PasteTarget PreparePaste(Frame frame,FrameEdits.Snapshot source,Crop crop,PasteFields fields)
        {
            var file=new FileInfo(frame.FilePath);
            if(!file.Exists || file.Length!=frame.Length || file.LastWriteTimeUtc.Ticks!=frame.WriteUtcTicks)
                throw new IOException(L.F("Файл изменился или недоступен. Откройте папку заново.   ·   {0}",frame.Name));
            var item=new PasteTarget { Frame=frame };
            PhotoInfo info=null;
            if((fields & PasteFields.Crop)!=0)
            {
                CropStore.Read(frame.FilePath); // Refuse to overwrite a damaged or mismatched XMP.
                info=Preview.Metadata(frame.FilePath);
                item.Crop=CropForTarget(crop,info);
            }
            if((fields & PasteFields.Correction)!=0)
            {
                var previous=FrameEdits.ReadSaved(frame);
                bool needOriginal=source.Original!=null || (previous==null && (fields & PasteFields.Correction)!=PasteFields.Correction);
                var original=!needOriginal?null:info!=null?info.AsShot:Preview.AsShot(frame.FilePath);
                item.Edits=CorrectionPaste.Merge(source,previous,original,fields);
                item.Edits.Settings.Check();
            }
            return item;
        }

        async Task<bool> PasteAdjustments(Frame[] targets,PasteFields fields)
        {
            // Flush pending changes first so the worker sees the same settings as the editor.
            if(!Flush()) return false;
            int request=folderRequest;
            var prepared=await Task.Run(()=>targets.Select(target=>
                PreparePaste(target,copiedAdjustments,copiedCrop,fields)).ToArray());
            if(!Win.IsVisible || request!=folderRequest || Cropping || (busy && runningProof==null))
            {
                Note(L.T("Завершите текущую операцию и повторите вставку."));
                return false;
            }
            if((fields & PasteFields.Crop)!=0)
            {
                int saved=0;
                try
                {
                    await Task.Run(delegate
                    {
                        foreach(var item in prepared)
                        {
                            CropStore.Save(item.Frame.FilePath,item.Crop);
                            saved++;
                        }
                    });
                }
                finally
                {
                    // Even a mid-batch disk error must not leave the visible cache out of sync.
                    for(int i=0;i<saved;i++) ShowSavedCrop(prepared[i].Frame,prepared[i].Crop);
                }
            }
            foreach(var item in prepared)
            {
                var changes=item.Edits;
                if(changes==null) continue;
                var preset=State.PresetById(changes.PresetId);
                string presetId=preset==null?null:preset.LocalId;
                if(item.Frame==current) SetFrameCorrections(changes.Settings,changes.Original,changes.BankOrigin,presetId);
                else frameEdits.Remember(item.Frame,changes.Settings,changes.Original,changes.BankOrigin,presetId,State.Camera);
            }
            return true;
        }
    }
}
