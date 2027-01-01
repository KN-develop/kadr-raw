using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        // Extending a range can move its end independently of the displayed RAF.
        int selectionAnchor=-1, selectionEnd=-1;

        // ListBox owns the selection, including virtualized items. The frame
        // displayed in the viewer can be any member, not just SelectedItem.
        internal Frame[] SelectedFrames()
        {
            if(strip.SelectedItems.Count<=1) return strip.SelectedItems.Cast<Frame>().ToArray();
            var set=new HashSet<Frame>(strip.SelectedItems.Cast<Frame>());
            return visible.Where(set.Contains).ToArray();
        }

        void SetSelectionControls()
        {
            Click("SelectAll",SelectAllVisible);
            Click("SelectionSummary",delegate { Select(index); });
            Click("FullscreenSelection",delegate { Select(index); });
            strip.SelectionChanged+=delegate(object sender,SelectionChangedEventArgs e)
            {
                if(binding) return;
                var active=e.AddedItems.Cast<Frame>().LastOrDefault() ??
                    (strip.SelectedItems.Contains(current)?current:strip.SelectedItem as Frame);
                selectionAnchor=visible.IndexOf(active);
                DisplayGroup(selectionAnchor,true,true);
            };
            Q<Border>("StripFrame").PreviewMouseWheel+=delegate(object sender,MouseWheelEventArgs e)
            {
                var scroller=StripScroller(strip);
                if(scroller!=null)
                {
                    if(e.Delta>0) scroller.LineLeft();
                    else if(e.Delta<0) scroller.LineRight();
                }
                e.Handled=true;
            };
        }
        static ScrollViewer StripScroller(DependencyObject root)
        {
            var viewer=root as ScrollViewer;
            if(viewer!=null) return viewer;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            {
                var child=StripScroller(VisualTreeHelper.GetChild(root,i));
                if(child!=null) return child;
            }
            return null;
        }

        void Select(int pos)
        {
            selectionAnchor=pos;
            SetSelection(pos,null);
        }
        void SelectAllVisible()
        {
            if(visible.Count==0) return;
            selectionAnchor=index<0?0:index;
            SetSelection(selectionAnchor,visible,gesture:true);
        }
        internal void SelectCard(int pos,ModifierKeys modifiers)
        {
            if(pos<0 || pos>=visible.Count) return;
            bool ctrl=(modifiers&ModifierKeys.Control)!=0;
            if((modifiers&ModifierKeys.Shift)!=0)
            {
                if(selectionAnchor<0) selectionAnchor=0;
                int first=Math.Min(selectionAnchor,pos);
                var range=visible.GetRange(first,Math.Abs(selectionAnchor-pos)+1);
                if(ctrl) range.AddRange(strip.SelectedItems.Cast<Frame>());
                SetSelection(pos,range,gesture:true);
            }
            else if(ctrl)
            {
                selectionAnchor=pos;
                var next=new HashSet<Frame>(strip.SelectedItems.Cast<Frame>());
                if(!next.Add(visible[pos]))
                {
                    next.Remove(visible[pos]);
                    if(current!=visible[pos]) pos=index;
                    else
                    {
                        int after=visible.FindIndex(pos,next.Contains);
                        pos=after>=0?after:visible.FindLastIndex(pos,next.Contains);
                    }
                }
                SetSelection(pos,next,pos!=index,gesture:true);
            }
            else Select(pos);
        }
        void SetSelection(int pos,IEnumerable<Frame> group,bool scroll=true,bool gesture=false)
        {
            binding=true;
            try
            {
                if(group==null)
                {
                    if(strip.SelectedItems.Count>1 || pos<0) strip.UnselectAll();
                    if(pos>=0) strip.SelectedIndex=pos;
                }
                else
                {
                    var wanted=new HashSet<Frame>(group);
                    if(wanted.Count==visible.Count) strip.SelectAll();
                    else
                    {
                        foreach(var old in strip.SelectedItems.Cast<Frame>().ToArray())
                            if(!wanted.Remove(old)) strip.SelectedItems.Remove(old);
                        foreach(var item in wanted) strip.SelectedItems.Add(item);
                    }
                }
            }
            finally { binding=false; }
            DisplayGroup(pos,scroll,gesture);
        }

        int GroupFocus(int pos)
        {
            if(!edit || pos<0 || strip.SelectedItems.Count<2) return pos;
            var target=visible[pos];
            var active=current!=null && strip.SelectedItems.Contains(current)?current:target;
            if(!active.IsRaf)
                active=target.IsRaf?target:strip.SelectedItems.Cast<Frame>().FirstOrDefault(f=>f.IsRaf)??active;
            if(active==target) return pos;
            if(index>=0 && index<visible.Count && visible[index]==active) return index;
            return visible.IndexOf(active);
        }

        bool EnsureCurrentRaf()
        {
            int focus=GroupFocus(index);
            if(focus==index) return false;
            selectionAnchor=selectionEnd=focus;
            DisplaySelection(focus);
            return true;
        }

        void DisplayGroup(int pos,bool scroll,bool gesture)
        {
            selectionEnd=pos;
            int focus=GroupFocus(pos);
            if(scroll && pos>=0) strip.ScrollIntoView(visible[pos]);
            if(edit && gesture && focus>=0 && focus==index && visible[focus]==current)
            {
                // Only the selection changed. Leave image loading, zoom and USB preview alone.
                deleteOnRelease=false;
                UpdateBars();
                return;
            }
            DisplaySelection(focus,false);
        }

        void Rebind(int pos,Frame[] retain=null)
        {
            visible=HasFilters ? frames.Where(f=>MatchesType(f) && MatchesLabel(f.Label)).ToList() : frames;
            Frame.LinkVisible(visible);
            binding=true;
            try { strip.ItemsSource=null; strip.ItemsSource=visible; }
            finally { binding=false; }
            UpdateStripVisibility();
            if(retain!=null && retain.Length>0)
            {
                var set=new HashSet<Frame>(retain);
                var kept=visible.Where(set.Contains).ToArray();
                if(kept.Length>0)
                {
                    selectionAnchor=visible.IndexOf(kept.Contains(current)?current:kept[0]);
                    SetSelection(selectionAnchor,kept);
                    return;
                }
            }
            Select(Math.Min(pos,visible.Count-1));
        }

        void UpdateSelectionActions()
        {
            B("PasteImages").IsEnabled=CanPasteImages;
            int count=strip.SelectedItems.Count;
            if(Editing) UpdatePhotoTransfer(count);
            int raws=strip.SelectedItems.Cast<Frame>().Count(f=>f.IsRaf);
            bool many=count>1;
            B("SelectAll").IsEnabled=visible.Count>0 && count<visible.Count;
            Show("SelectionSummary",many);
            B("SelectionSummary").Content=L.F("Выбрано {0}",count)+(edit?"   ·   RAF "+raws:"")+"   ×";
            Show("FullscreenSelection",fullscreen && many);
            B("FullscreenSelection").Content=B("SelectionSummary").Content;
            T("DeleteCaption").Text=L.T("Удалить в корзину")+(many?" ("+count+")":"")+(State.SkipDeleteConfirmation?"":"…");
            B("DeletePhoto").IsEnabled=!edit && !busy && !readingFolder && count>0;
            var canEdit=current==null || raws>0;
            editor.IsEnabled=canEdit && (!busy || runningProof!=null);
            editor.Opacity=canEdit?1:0.42;
            Q<CheckBox>("AutoProof").IsEnabled=canEdit;
            Q<CheckBox>("FastProof").IsEnabled=canEdit && !Cropping;
            if(edit && !Cropping)
            {
                string keys=current!=null && current.IsRaster?
                    L.T("C  Кадрирование      P  Перспектива      Ctrl+S  Сохранить"):EditorKeys;
                T("Keys").Text=count>raws && strip.SelectedItems.Cast<Frame>().Any(f=>f.IsJpeg)?
                    keys+"      "+L.T("Del  Удалить JPEG"):keys;
            }
            Show("ReturnRaw",edit && !many && SourceFor(current)!=null);
            B("Proof").IsEnabled=!busy && current!=null && current.IsRaf;
            B("OtherFolder").IsEnabled=B("Export").IsEnabled=!busy && raws>0;
            if(!busy)
            {
                B("Export").Content=many?L.F("Проявить выбранные RAF ({0})",raws):L.T("Проявить в JPEG рядом");
                B("Export").ToolTip=many?L.T("Сохранить JPEG рядом только с выбранными RAF · Enter"):L.T("Сохранить рядом с RAF без перезаписи · Enter");
                B("OtherFolder").ToolTip=many?L.T("Проявить выбранные RAF в другую папку…"):L.T("Проявить в другую папку…");
            }
        }
    }
}
