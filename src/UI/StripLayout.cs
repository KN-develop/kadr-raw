using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        const int MinStripHeight=100, MaxStripHeight=380, MinViewerHeight=270;
        int thumbnailEdge=240;
        bool resizingStrip, keepCurrentInView;

        void SetStripLayout()
        {
            var divider=Q<GridSplitter>("StripDivider");
            divider.DragStarted+=delegate
            {
                resizingStrip=true;
                var viewer=StripScroller(strip);
                keepCurrentInView=viewer!=null && index>=viewer.HorizontalOffset &&
                    index<viewer.HorizontalOffset+viewer.ViewportWidth;
            };
            divider.DragCompleted+=delegate(object sender,DragCompletedEventArgs e)
            {
                resizingStrip=false;
                if(e.Canceled || !divider.IsVisible) return;
                var row=Q<RowDefinition>("StripRow");
                State.StripHeight=(int)Math.Round(row.Height.Value);
                Dirty();
                if(keepCurrentInView && current!=null) strip.ScrollIntoView(current);
                UpdateThumbnailQuality();
            };
            SizeChangedEventHandler fit=delegate(object sender,SizeChangedEventArgs e)
            {
                if(e.HeightChanged) LimitStripHeight();
            };
            Q<Grid>("Root").SizeChanged+=fit;
            Q<Grid>("ContentArea").SizeChanged+=fit;
            strip.SizeChanged+=delegate(object sender,SizeChangedEventArgs e)
            {
                if(!e.HeightChanged || e.NewSize.Height<1) return;
                SizeStripCards(e.NewSize.Height);
                if(!resizingStrip) UpdateThumbnailQuality();
            };
            SizeStripCards(Math.Max(MinStripHeight,Math.Min(MaxStripHeight,State.StripHeight)));
        }

        void LimitStripHeight()
        {
            var root=Q<Grid>("Root");
            var rows=root.RowDefinitions;
            double available=root.ActualHeight-rows[0].ActualHeight-rows[1].ActualHeight-
                MinViewerHeight-Q<GridSplitter>("StripDivider").Height-rows[5].ActualHeight;
            // Constrain the rendered row only. A shorter window must not overwrite the preference.
            Q<RowDefinition>("StripRow").MaxHeight=Math.Max(MinStripHeight,Math.Min(MaxStripHeight,available));
        }

        void UpdateStripVisibility()
        {
            bool shown=!fullscreen && visible.Count>0;
            Show("StripDivider",shown);
            Show("StripFrame",shown);
            var row=Q<RowDefinition>("StripRow");
            row.MinHeight=shown?MinStripHeight:0;
            row.Height=new GridLength(shown?Math.Max(MinStripHeight,Math.Min(MaxStripHeight,State.StripHeight)):0);
            if(shown) LimitStripHeight();
        }

        void SizeStripCards(double height)
        {
            // Reserve the scroll bar even on short rolls, so filtering never changes card size.
            double cardHeight=Math.Max(65,Math.Floor(height-SystemParameters.HorizontalScrollBarHeight-4));
            // Keep space for the format and image number on compact cards. Above
            // the default size, grow the image area at 3:2 without scaling text.
            double cardWidth=Math.Round(cardHeight<114?cardHeight+23:(cardHeight-36)*1.5+20);
            strip.Resources["StripCardHeight"]=cardHeight;
            strip.Resources["StripCardWidth"]=cardWidth;
            strip.Tag=cardWidth<126?"Compact":null;
        }

        void UpdateThumbnailQuality()
        {
            double pixels=(double)strip.Resources["StripCardWidth"]*PixelRatio();
            thumbnailEdge=pixels<=240?240:pixels<=384?384:pixels<=512?512:768;
            if(visible.Count==0) return;
            var queue=visible[0].Queue;
            if(queue.Edge==thumbnailEdge) return;
            queue.Edge=thumbnailEdge;
            var viewer=StripScroller(strip);
            if(viewer==null) return;
            // With logical scrolling the offset is a card index, not a pixel coordinate.
            int first=(int)viewer.HorizontalOffset;
            int end=Math.Min(visible.Count,first+(int)Math.Ceiling(viewer.ViewportWidth)+1);
            for(int i=first;i<end;i++) queue.Ask(visible[i]);
        }
    }
}
