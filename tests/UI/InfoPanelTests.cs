using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;

namespace RawDesk
{
    internal static class InfoPanelTests
    {
        static void Require(bool ok,string reason)
        {
            if(!ok) throw new Exception("Info panel: "+reason);
        }
        static void Click(Shell shell,string name)
        {
            shell.Q<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            shell.Win.UpdateLayout();
        }
        static void Chart(Shell shell,string source)
        {
            var chart=shell.Q<Canvas>("InfoHistogram");
            Require(chart.IsVisible && chart.ActualWidth>128 &&
                chart.Children.OfType<Polygon>().Count(p=>p.Points.Count==130)==3,"Missing RGB curves");
            Require(shell.Q<TextBlock>("HistogramSource").Text==source,"Wrong histogram source for "+source);
            Require(shell.Q<TextBlock>("InfoIso").Text=="ISO 160" &&
                shell.Q<TextBlock>("InfoShutter").Text=="1/250 с","Missing shooting data");
        }
        internal static void Marker(Shell shell,Point position,int tone)
        {
            var chart=shell.Q<Canvas>("InfoHistogram");
            if(!chart.IsVisible) chart=shell.Q<Canvas>("Histogram");
            shell.SampleHistogram(position);
            var dot=chart.Children.OfType<Ellipse>().Single();
            if(tone<0) { Require(!dot.IsVisible,"Marker outside the photo"); return; }
            Require(dot.IsVisible && !dot.IsHitTestVisible,"Missing or interactive histogram marker");
            double x=Canvas.GetLeft(dot)+dot.Width/2,y=Canvas.GetTop(dot)+dot.Height/2;
            int bin=(int)Math.Round(x*127/chart.ActualWidth);
            Require(Math.Abs(bin-(tone>>1))<=1,"Wrong histogram bin for tone "+tone+": "+bin);
            double top=chart.Children.OfType<Polygon>().Min(p=>p.Points[bin+1].Y);
            Require(Math.Abs(y-Math.Max(dot.Height/2,Math.Min(chart.ActualHeight-dot.Height/2,top)))<.01,
                "Marker missed the RGB outline");
        }
        internal static void Check(Shell shell)
        {
            shell.Win.UpdateLayout();
            Chart(shell,"Превью RAF");
            var panel=shell.Q<Border>("InfoPanel");
            var stage=shell.Q<Grid>("Stage");
            var image=shell.Q<Image>("Picture");
            var quarter=new Point(image.ActualWidth/4,image.ActualHeight/4);
            Marker(shell,image.TranslatePoint(quarter,stage),90);
            Marker(shell,image.TranslatePoint(new Point(-1,-1),stage),-1);
            var width=stage.ActualWidth;
            Require(!shell.State.InfoCollapsed && panel.ActualWidth>180,"Default expanded state");
            Click(shell,"ToggleInfo");
            TestSuite.Pump(450);
            Require(Store.Read<Workspace>(Store.Settings).InfoCollapsed && panel.ActualWidth<48 &&
                stage.ActualWidth>width+120,"Collapsed state or available photo area");
            Click(shell,"Cull");
            Require(!panel.IsVisible && shell.Q<Canvas>("Histogram").IsVisible,"Cull layout");
            Click(shell,"Convert");
            Require(panel.IsVisible && !shell.Q<ScrollViewer>("InfoBody").IsVisible,"Collapsed after mode switch");
            Click(shell,"Next");
            TestSuite.Wait(()=>shell.Q<Image>("Picture").Source!=null,"Missing JPEG in info test");
            Click(shell,"ToggleInfo");
            Chart(shell,"JPEG");
            Click(shell,"Prev");
            TestSuite.Wait(()=>shell.Q<Image>("Picture").Source!=null,"Missing RAF in info test");
            Chart(shell,"Превью RAF");
        }
        internal static void CheckProof(Shell shell)
        {
            Chart(shell,"Предпросмотр");
            var image=shell.Q<Image>("Picture");
            Marker(shell,image.TranslatePoint(new Point(image.ActualWidth/4,image.ActualHeight/4),shell.Q<Grid>("Stage")),160);
            Require(shell.Q<StackPanel>("InfoDetails").Children.OfType<DockPanel>()
                .Any(row=>row.Children.OfType<TextBlock>().Any(t=>t.Text=="6240 × 4160")),
                "Camera proof replaced source dimensions");
        }
    }
}
