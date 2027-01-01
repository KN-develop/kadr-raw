using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        int[][] proofHistogram;

        void SetInfoPanel()
        {
            Click("ToggleInfo",delegate
            {
                State.InfoCollapsed=!State.InfoCollapsed;
                UpdatePanels();
                Dirty();
            });
            Q<Canvas>("InfoHistogram").SizeChanged+=delegate { DrawHistogram(); };
            Q<ScrollViewer>("InfoBody").SizeChanged+=delegate(object sender,SizeChangedEventArgs e)
            {
                if(!e.HeightChanged) return;
                bool compact=e.NewSize.Height<365;
                Q<Border>("InfoChart").Height=Math.Round(Math.Max(64,Math.Min(132,e.NewSize.Height*.22)));
                Q<Border>("InfoSeparator").Margin=compact?new Thickness(0,6,0,6):new Thickness(0,13,0,12);
                Q<FrameworkElement>("InfoExposure").Margin=compact?new Thickness(0,3,0,2):new Thickness(0,8,0,8);
                foreach(FrameworkElement row in Q<StackPanel>("InfoDetails").Children)
                    row.Margin=compact?new Thickness(0,2,0,2):new Thickness(0,4,0,4);
            };
        }

        void AddInfoRow(string caption,TextBlock source)
        {
            var row=new DockPanel { Margin=new Thickness(0,4,0,4) };
            var key=Text(caption,12,Muted);
            key.Margin=new Thickness(0,0,6,0);
            key.VerticalAlignment=VerticalAlignment.Top;
            Dock(row,key);
            var value=Text("",12);
            value.TextAlignment=TextAlignment.Right;
            value.TextWrapping=TextWrapping.Wrap;
            value.SetBinding(TextBlock.TextProperty,new Binding("Text"){Source=source});
            row.Children.Add(value);
            Q<StackPanel>("InfoDetails").Children.Add(row);
        }

        void UpdateInfoPanel()
        {
            bool collapsed=State.InfoCollapsed;
            Show("InfoPanel",(edit || Editing) && !fullscreen);
            Show("InfoBody",!collapsed);
            Show("InfoTitle",!collapsed);
            T("InfoArrow").Text=collapsed?"\uE76C":"\uE76B";
            B("ToggleInfo").ToolTip=collapsed?L.T("Показать гистограмму, параметры съёмки и фильтры"):L.T("Свернуть гистограмму, параметры съёмки и фильтры");
            DrawHistogram();
        }

        void SetInfoValue(string name,string value)
        {
            var field=T(name);
            field.Text=string.IsNullOrEmpty(value)?"—":value;
            field.ToolTip=value;
        }
    }
}
