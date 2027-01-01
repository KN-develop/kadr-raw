using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        readonly Dictionary<Frame,Crop> pendingAdjustments=new Dictionary<Frame,Crop>();
        // A slider stores one snapshot. A group action remembers exactly the
        // frames it changed, even when their previous adjustments differed.
        sealed class AdjustmentStep
        {
            public Adjustments Single;
            public Dictionary<Frame,Adjustments> Group;
            public int Count { get { return Group==null?1:Group.Count; } }
        }
        readonly List<AdjustmentStep> editUndo=new List<AdjustmentStep>(),editRedo=new List<AdjustmentStep>();
        readonly Adjustments neutralEdits=new Adjustments();
        bool editGesture;
        Action<Color> editPicker;
        Adjustments previewEdits;

        Adjustments CurrentEdits { get { return local==null?neutralEdits:local.Crop.Edits; } }
        bool CanAdjust
        {
            get { return Editing && !Cropping && current!=null && local!=null && local.Image!=null &&
                local.CropError==null && !readingImageSave && !PastingAdjustments && (!busy || runningProof!=null); }
        }

        // Edits are immutable once published. Render jobs and undo entries can
        // keep their snapshots while a slider changes the active frame.
        void ChangeEdits(Action<Adjustments> update)
        {
            if(!CanAdjust) return;
            var next=CurrentEdits.Copy();
            update(next);
            RecordAdjustments(next,Mouse.LeftButton==MouseButtonState.Pressed);
        }

        void RecordAdjustments(Adjustments next,bool dragging=false)
        {
            if(CurrentEdits.Same(next)) return;
            if(!editGesture || !dragging) RememberAdjustment(new AdjustmentStep { Single=CurrentEdits });
            editGesture=dragging;
            SetAdjustments(next);
        }

        void RememberAdjustment(AdjustmentStep step)
        {
            editRedo.Clear();
            editUndo.Add(step);
            // Keep at least the last operation, including very large rolls.
            int total=editUndo.Sum(s=>s.Count);
            while(editUndo.Count>1 && (editUndo.Count>100 || total>10000))
            {
                total-=editUndo[0].Count;
                editUndo.RemoveAt(0);
            }
        }

        void SetAdjustments(Adjustments edits)
        {
            var next=local.Crop.Copy();
            next.Edits=edits;
            local.Crop=next;
            pendingAdjustments[current]=next;
            current.ShowDraft(next.ChangesPixels);
            ScheduleSave();
            cropCache.Clear();
            UpdateCropButton();
            RefreshImage();
        }

        bool CanRestoreAdjustment(List<AdjustmentStep> steps)
        {
            return steps.Count!=0 && (steps.Last().Group==null?CanAdjust:CanTransferEdits);
        }
        async void UndoAdjustment(bool redo)
        {
            var from=redo?editRedo:editUndo;
            var to=redo?editUndo:editRedo;
            if(!CanRestoreAdjustment(from)) return;
            editGesture=false;
            var prior=from[from.Count-1];
            if(prior.Group!=null)
            {
                var result=await WritePhotoEdits(prior.Group.Keys.ToArray(),(frame,old)=>prior.Group[frame],
                    redo?L.T("Повтор правок"):L.T("Отмена правок"),false);
                if(result==null) return;
                // Keep failed targets on this stack, so the operation can be
                // retried without re-applying it to the successful targets.
                if(result.Errors.Count==0) from.RemoveAt(from.Count-1);
                else foreach(var frame in result.Previous.Keys) prior.Group.Remove(frame);
                if(result.Previous.Count!=0) to.Add(new AdjustmentStep { Group=result.Previous });
                FinishPhotoEdits(result);
                return;
            }
            to.Add(new AdjustmentStep { Single=CurrentEdits });
            from.RemoveAt(from.Count-1);
            SetAdjustments(prior.Single);
        }

        void ClearAdjustmentHistory()
        {
            editUndo.Clear();
            editRedo.Clear();
            editGesture=false;
        }

        // Reuse the workspace save interval. Never write a sidecar, decode a
        // thumbnail or re-open the file for every intermediate slider value.
        void FlushAdjustments()
        {
            foreach(var pair in pendingAdjustments.ToArray())
            {
                CropStore.Save(pair.Key,pair.Value);
                pendingAdjustments.Remove(pair.Key);
                pair.Key.Queue.Invalidate(pair.Key);
            }
        }

        bool CommitAdjustments()
        {
            return pendingAdjustments.Count==0 || Flush();
        }

        void LeaveAdjustmentFrame()
        {
            CancelEditPicker();
            if(presetResult!=null) PresetResult("");
            ClearAdjustmentHistory();
            previewEdits=null;
            comparing=false;
            CommitAdjustments();
        }

        void PickEditColor(Action<Color> callback)
        {
            if(!CanAdjust) return;
            if(editPicker!=null) { CancelEditPicker(); return; }
            editPicker=callback;
            stage.Cursor=Cursors.Cross;
            Note(L.T("Щёлкните по снимку для выбора цвета. Esc — отмена."));
        }

        void CancelEditPicker()
        {
            if(editPicker==null) return;
            editPicker=null;
            stage.Cursor=zoom>0?Cursors.Hand:Cursors.Arrow;
            Show("Notice",false);
        }

        // Use the actual displayed pixels. The image's local coordinates
        // already include the viewport translation and the current zoom.
        void SampleEditColor(Point point)
        {
            var source=picture.Source as BitmapSource;
            if(source==null || point.X<0 || point.Y<0 || point.X>=picture.ActualWidth || point.Y>=picture.ActualHeight) return;
            int x=(int)(point.X*source.PixelWidth/picture.ActualWidth);
            int y=(int)(point.Y*source.PixelHeight/picture.ActualHeight);
            var pixel=new byte[3];
            if(source.Format!=PixelFormats.Bgr24) source=new FormatConvertedBitmap(source,PixelFormats.Bgr24,null,0);
            source.CopyPixels(new Int32Rect(x,y,1,1),pixel,3,0);
            var pick=editPicker;
            CancelEditPicker();
            if(CanAdjust && pick!=null) pick(Color.FromRgb(pixel[2],pixel[1],pixel[0]));
        }

        void Neutralize(Color sample)
        {
            // Invert the channel gains of the temperature and tint controls.
            double r=Math.Max(1.0,sample.R),g=Math.Max(1.0,sample.G),b=Math.Max(1.0,sample.B);
            ChangeEdits(next=>
            {
                double warmth=Math.Log(b/r,2)/.012;
                double tint=Math.Log(g/Math.Sqrt(r*b),2)/.006;
                next["Temperature"]=Math.Round(Math.Max(-100,Math.Min(100,next["Temperature"]+warmth)));
                next["Tint"]=Math.Round(Math.Max(-100,Math.Min(100,next["Tint"]+tint)));
            });
        }
    }
}
