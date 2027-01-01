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
        enum FileFilter { All,Raw,Raster,Damaged }
        FileFilter fileFilter;
        bool HasFilters { get { return fileFilter!=FileFilter.All || labelFilter.Count>0; } }
        bool MatchesLabel(int label) { return labelFilter.Count==0 || labelFilter.Contains(label); }
        bool InMode(Frame frame) { return !edit || !frame.IsCullOnly; }
        bool MatchesType(Frame frame)
        {
            if(!InMode(frame)) return false;
            switch(fileFilter)
            {
                case FileFilter.Raw: return frame.IsRaw;
                case FileFilter.Raster: return frame.IsRaster;
                case FileFilter.Damaged: return frame.IsRaf && frame.SuspectRaf;
                default: return true;
            }
        }
        void ClearFilters()
        {
            labelFilter.Clear();
            fileFilter=FileFilter.All;
        }
        internal void Filter(int label)
        {
            if(label<0) ClearFilters();
            else if(!labelFilter.Add(label)) labelFilter.Remove(label);
            Rebind(0,SelectedFrames());
        }
        void FilterType(FileFilter type)
        {
            fileFilter=fileFilter==type?FileFilter.All:type;
            Rebind(0,SelectedFrames());
        }

        // Keep counts by type and label so navigation never scans the roll for totals.
        readonly int[] rawTotals=new int[Frame.Names.Length], jpegTotals=new int[Frame.Names.Length];
        readonly int[] damagedTotals=new int[Frame.Names.Length];
        readonly HashSet<Frame> damagedFiles=new HashSet<Frame>();
        bool hasCheckedRafs;
        int nonJpegImages;
        int[] Totals(Frame frame) { return frame.IsRaw?rawTotals:jpegTotals; }
        bool TrackDamage(Frame frame,bool damaged)
        {
            bool changed=damaged?damagedFiles.Add(frame):damagedFiles.Remove(frame);
            if(changed) damagedTotals[frame.Label]+=damaged?1:-1;
            return changed;
        }
        void CountFrame(Frame frame,int delta)
        {
            Totals(frame)[frame.Label]+=delta;
            if(frame.IsRaster && !frame.IsJpeg) nonJpegImages+=delta;
            if(!frame.IsRaf) return;
            if(delta>0 && frame.Integrity!=RafStatus.Pending) hasCheckedRafs=true;
            TrackDamage(frame,delta>0 && frame.SuspectRaf);
        }
        void CountLabels()
        {
            Array.Clear(rawTotals,0,rawTotals.Length);
            Array.Clear(jpegTotals,0,jpegTotals.Length);
            Array.Clear(damagedTotals,0,damagedTotals.Length);
            damagedFiles.Clear();
            hasCheckedRafs=false;
            nonJpegImages=0;
            foreach(var frame in frames) CountFrame(frame,1);
        }
        void IntegrityChecked(Frame frame)
        {
            // A recheck can change a previous warning into a clean result
            // or a read error. Only changed membership needs a new binding.
            hasCheckedRafs=true;
            bool changed=TrackDamage(frame,frame.SuspectRaf);
            if(changed && fileFilter==FileFilter.Damaged && !deleting)
            {
                // A read error can remove the open photo on recheck. Keep
                // the user's in-progress crop if the photo no longer matches.
                if(Cropping && frame==current && !frame.SuspectRaf) fileFilter=FileFilter.All;
                Rebind(Math.Max(0,index),SelectedFrames());
            }
            DisplayRafCheck();
        }
        Action<bool,int> showAll,showRaw,showJpeg,showDamaged;
        TextBlock rawTitle,rasterTitle;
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
            if(name=="FilterJpeg") rasterTitle=caption;
            if(name=="FilterDamaged")
            {
                var sign=Text("!",12,Ink("#17181B"));
                sign.FontWeight=FontWeights.Bold;
                sign.HorizontalAlignment=HorizontalAlignment.Center;
                Dock(row,new Border { Child=sign,Background=Ink("#FF947E"),CornerRadius=new CornerRadius(3),
                    Width=16,Height=16,Margin=new Thickness(0,0,6,0) });
                placeLabelButtons+=delegate(bool sidebar)
                {
                    caption.Text=sidebar?title:"RAF";
                    button.Margin=sidebar?new Thickness(0,4,0,0):new Thickness(4,0,0,0);
                };
            }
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
            if(name=="FilterDamaged") Q<StackPanel>("Filters").Children.Insert(1,button);
            else Q<UniformGrid>(label<0?"TypeFilters":"LabelFilters").Children.Add(button);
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
            showRaw=AddFilter("FilterRaf","RAW","",()=>FilterType(FileFilter.Raw));
            showJpeg=AddFilter("FilterJpeg","JPEG",L.T("Только JPG и JPEG · повторный щелчок снимает фильтр типа"),()=>FilterType(FileFilter.Raster));
            showDamaged=AddFilter("FilterDamaged",L.T("Повреждённые RAF"),
                L.T("Только RAF с признаками повреждения («!») · повторный щелчок снимает фильтр типа"),
                ()=>FilterType(FileFilter.Damaged));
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
            string title=nonJpegImages>0?"JPG+":"JPEG";
            if(rasterTitle.Text!=title)
            {
                rasterTitle.Text=title;
                var button=B("FilterJpeg");
                string tip=nonJpegImages>0?L.T("JPG, JPEG, PNG, BMP, TIF и TIFF · повторный щелчок снимает фильтр типа"):
                    L.T("Только JPG и JPEG · повторный щелчок снимает фильтр типа");
                button.ToolTip=tip;
                AutomationProperties.SetName(button,tip);
            }
            // Each group shows the available counts under the other group's filter.
            int raw=0,jpeg=0,damaged=0;
            bool warnings=fileFilter==FileFilter.Damaged;
            for(int i=0;i<showLabel.Length;i++)
            {
                if(MatchesLabel(i)) { raw+=rawTotals[i]; jpeg+=jpegTotals[i]; damaged+=damagedTotals[i]; }
                int count=warnings?damagedTotals[i]:(fileFilter==FileFilter.Raster?0:rawTotals[i])+
                    (fileFilter==FileFilter.Raw?0:jpegTotals[i]);
                showLabel[i](labelFilter.Contains(i),count);
            }
            showAll(!HasFilters,frames.Count);
            showRaw(fileFilter==FileFilter.Raw,raw);
            showJpeg(fileFilter==FileFilter.Raster,jpeg);
            showDamaged(warnings,damaged);
            Show("FilterDamaged",!edit && (warnings || (rafCount>0 && hasCheckedRafs && !checkingRafs)));
            B("FilterDamaged").IsEnabled=warnings || damagedFiles.Count>0;
            B("Batch").IsEnabled=edit && !busy && fileFilter!=FileFilter.Raster && raw>0;
            T("FilterResult").Text=L.F("{0} из {1}",visible.Count,frames.Count);
            T("FilterResult").Foreground=HasFilters?Gold:Muted;
        }
    }
}
