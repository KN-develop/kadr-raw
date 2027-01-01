using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        bool LeftCollapsed { get { return edit || Editing?State.InfoCollapsed:State.FoldersCollapsed; } }

        void SetPanelLayout()
        {
            SetStripLayout();
            var rows=Q<Grid>("LeftPanel").RowDefinitions;
            double share=State.FolderShare;
            if(!(share>0 && share<1)) share=0.6;
            rows[0].Height=new GridLength(share,GridUnitType.Star);
            rows[2].Height=new GridLength(1-share,GridUnitType.Star);
            Q<GridSplitter>("FolderDivider").DragCompleted+=delegate
            {
                State.FolderShare=rows[0].Height.Value/(rows[0].Height.Value+rows[2].Height.Value);
                Dirty();
            };
            Q<GridSplitter>("LeftDivider").DragCompleted+=SavePanelWidth;
            Q<GridSplitter>("RightDivider").DragCompleted+=SavePanelWidth;
            // Fixed side columns can make ContentArea wider than its viewport.
            Q<Grid>("Root").SizeChanged+=delegate(object sender,SizeChangedEventArgs e)
            {
                if(e.WidthChanged) FitPanelWidths();
            };
            Q<Border>("ViewerBar").SizeChanged+=delegate(object sender,SizeChangedEventArgs e)
            {
                if(e.WidthChanged) ArrangeViewerBar();
            };
        }

        void ArrangeViewerBar()
        {
            double width=Q<Border>("ViewerBar").ActualWidth;
            bool camera=edit && (current==null || current.IsRaf);
            bool twoRows=camera && width<580;
            var fast=Q<CheckBox>("FastProof");
            Show("FastProof",camera);
            Grid.SetColumnSpan(Q<DockPanel>("FrameCaption"),twoRows?3:1);
            Grid.SetColumn(fast,twoRows?0:1);
            Grid.SetRow(fast,twoRows?1:0);
            Grid.SetRow(Q<StackPanel>("ZoomTools"),twoRows?1:0);
            foreach(string name in new[]{"Prev","Next","Fit","Actual","Fullscreen"})
                B(name).Padding=width<440?new Thickness(4,5,4,5):new Thickness(10,5,10,5);
        }

        void SavePanelWidth(object sender,DragCompletedEventArgs e)
        {
            if(e.Canceled || fullscreen || e.HorizontalChange==0) return;
            var columns=Q<Grid>("ContentArea").ColumnDefinitions;
            // Commit the layout as displayed, including after a drag in a narrow window.
            if(!LeftCollapsed)
                State.LeftPanelWidth=(int)Math.Round(columns[0].Width.Value);
            State.RightPanelWidth=(int)Math.Round(columns[4].Width.Value);
            FitPanelWidths();
            Dirty();
        }

        void FitPanelWidths()
        {
            var area=Q<Grid>("ContentArea");
            var columns=area.ColumnDefinitions;
            var left=columns[0];
            var right=columns[4];
            left.MinWidth=fullscreen?0:LeftCollapsed?38:208;
            right.MinWidth=fullscreen?0:Editing?324:278;
            if(fullscreen)
            {
                left.Width=right.Width=new GridLength(0);
                return;
            }

            // Only a drag changes the saved sizes. Fit both panels into a smaller
            // window by reducing the space above their minimum widths proportionally.
            double gaps=Q<GridSplitter>("RightDivider").Width+(LeftCollapsed?0:Q<GridSplitter>("LeftDivider").Width);
            double space=Math.Max(0,Q<Grid>("Root").ActualWidth-gaps-columns[2].MinWidth-left.MinWidth-right.MinWidth);
            double extraLeft=LeftCollapsed?0:Math.Max(0,State.LeftPanelWidth-left.MinWidth);
            double extraRight=Math.Max(0,State.RightPanelWidth-right.MinWidth);
            double scale=extraLeft+extraRight>space?space/(extraLeft+extraRight):1;
            left.MaxWidth=left.MinWidth+space-extraRight*scale;
            right.MaxWidth=right.MinWidth+space-extraLeft*scale;
            left.Width=new GridLength(left.MinWidth+extraLeft*scale);
            right.Width=new GridLength(right.MinWidth+extraRight*scale);
        }

        void UpdatePanels()
        {
            ArrangeViewerBar();
            Show("LeftPanel",!fullscreen);
            Show("LeftDivider",!fullscreen && !LeftCollapsed);
            Show("RightDivider",!fullscreen);
            Show("Inspector",!fullscreen);
            Show("FolderDivider",!LeftCollapsed);
            Show("FilterBlock",!LeftCollapsed);
            PlaceFilters(!LeftCollapsed);
            FitPanelWidths();
            UpdateFolderPanel();
            UpdateInfoPanel();
        }
    }
}
