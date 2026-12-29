using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        readonly HashSet<int> labelFilter=new HashSet<int>();
        bool? rawFilter;
        bool HasFilters { get { return rawFilter.HasValue || labelFilter.Count>0; } }
        bool MatchesLabel(int label) { return labelFilter.Count==0 || labelFilter.Contains(label); }
        bool InMode(Frame frame) { return !edit || !frame.IsCullOnly; }
        bool MatchesType(Frame frame) { return InMode(frame) && (!rawFilter.HasValue || frame.IsRaw==rawFilter.Value); }
        void ClearFilters()
        {
            labelFilter.Clear();
            rawFilter=null;
        }
        internal void Filter(int label)
        {
            if(label<0) ClearFilters();
            else if(!labelFilter.Add(label)) labelFilter.Remove(label);
            Rebind(0,SelectedFrames());
        }
        void FilterType(bool raw)
        {
            rawFilter=rawFilter==raw ? (bool?)null : raw;
            Rebind(0,SelectedFrames());
        }

        // Keep counts by type and label so navigation never scans the roll for totals.
        readonly int[] rawTotals=new int[Frame.Names.Length], jpegTotals=new int[Frame.Names.Length];
        int[] Totals(Frame frame) { return frame.IsRaw?rawTotals:jpegTotals; }
        void CountLabels()
        {
            Array.Clear(rawTotals,0,rawTotals.Length);
            Array.Clear(jpegTotals,0,jpegTotals.Length);
            foreach(var frame in frames) Totals(frame)[frame.Label]++;
        }
        Action<bool,int> showAll, showRaw, showJpeg;
        TextBlock rawTitle;
        readonly Action<bool,int>[] showLabel=new Action<bool,int>[Frame.Names.Length];
        Action<bool> placeLabelButtons;

        Action<bool,int> AddFilter(string name,string title,string tip,Action click,int label=-1)
        {
            var button=Btn("",click,tip);
            button.Name=name;
            Win.RegisterName(name,button);
            button.Padding=new Thickness(5,3,5,3);
            AutomationProperties.SetName(button,tip);
            var row=new DockPanel();
            var count=Text("0",12,Muted);
            count.Margin=new Thickness(5,0,0,0);
            Dock(row,count,System.Windows.Controls.Dock.Right);
            if(label>=0) Dock(row,Circle(label));
            var caption=Text(title,12);
            if(name=="FilterRaf") rawTitle=caption;
            if(label>=0)
            {
                caption.Margin=new Thickness(6,0,0,0);
                placeLabelButtons+=delegate(bool sidebar)
                {
                    button.HorizontalContentAlignment=sidebar?HorizontalAlignment.Stretch:HorizontalAlignment.Center;
                    row.LastChildFill=sidebar;
                    caption.Visibility=sidebar?Visibility.Visible:Visibility.Collapsed;
                };
            }
            row.Children.Add(caption);
            button.Content=row;
            Q<UniformGrid>(label<0?"TypeFilters":"LabelFilters").Children.Add(button);
            return delegate(bool active,int number)
            {
                Highlight(button,active);
                caption.Foreground=active?Gold:Light;
                count.Foreground=active?Gold:Muted;
                count.Text=number.ToString();
            };
        }
        void MakeFilters()
        {
            showAll=AddFilter("FilterAll",L.T("Все"),L.T("Сбросить все фильтры"),()=>Filter(-1));
            showRaw=AddFilter("FilterRaf","RAW","",()=>FilterType(true));
            showJpeg=AddFilter("FilterJpeg","JPEG",L.T("Только JPG и JPEG · повторный щелчок снимает фильтр типа"),()=>FilterType(false));
            for(int i=0;i<Frame.Names.Length;i++)
            {
                int label=i;
                showLabel[i]=AddFilter("FilterLabel"+i,Frame.Names[i],Frame.Names[i]+L.T(" · можно выбрать несколько меток"),()=>Filter(label),i);
            }
        }
        void SetRawFilterTitle()
        {
            rawTitle.Text=edit?"RAF":"RAW";
            string tip=edit?L.T("Только RAF · повторный щелчок снимает фильтр типа"):
                L.F("{0} · повторный щелчок снимает фильтр типа",Frame.RawFormats);
            var button=B("FilterRaf");
            button.ToolTip=tip;
            AutomationProperties.SetName(button,tip);
        }
        // Keep the same filters accessible when the left panel is collapsed.
        void PlaceFilters(bool sidebar)
        {
            var filters=Q<StackPanel>("Filters");
            var host=Q<Border>(sidebar?"PanelFilters":"ToolbarFilters");
            if(filters.Parent!=host)
            {
                ((Border)filters.Parent).Child=null;
                host.Child=filters;
            }
            filters.Orientation=sidebar?Orientation.Vertical:Orientation.Horizontal;
            var separator=Q<Border>("FilterSeparator");
            separator.Margin=sidebar?new Thickness(7,5,7,5):new Thickness(7,0,7,0);
            separator.Height=sidebar?1:18;
            separator.Width=sidebar?double.NaN:1;
            Q<UniformGrid>("LabelFilters").Columns=sidebar?2:6;
            placeLabelButtons(sidebar);
        }
        void UpdateFilters()
        {
            // Each group shows the available counts under the other group's filter.
            int raw=0, jpeg=0;
            for(int i=0;i<showLabel.Length;i++)
            {
                if(MatchesLabel(i)) { raw+=rawTotals[i]; jpeg+=jpegTotals[i]; }
                int count=(rawFilter==false?0:rawTotals[i])+(rawFilter==true?0:jpegTotals[i]);
                showLabel[i](labelFilter.Contains(i),count);
            }
            showAll(!HasFilters,frames.Count);
            showRaw(rawFilter==true,raw);
            showJpeg(rawFilter==false,jpeg);
            B("Batch").IsEnabled=edit && !busy && rawFilter!=false && raw>0;
            T("FilterResult").Text=L.F("{0} из {1}",visible.Count,frames.Count);
            T("FilterResult").Foreground=HasFilters?Gold:Muted;
        }
    }
}
