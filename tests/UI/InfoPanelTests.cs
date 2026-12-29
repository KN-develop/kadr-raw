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
        internal static void Check(Shell shell)
        {
            shell.Win.UpdateLayout();
            Chart(shell,"Превью RAF");
            var panel=shell.Q<Border>("InfoPanel");
            var stage=shell.Q<Grid>("Stage");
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
            Require(shell.Q<StackPanel>("InfoDetails").Children.OfType<DockPanel>()
                .Any(row=>row.Children.OfType<TextBlock>().Any(t=>t.Text=="6240 × 4160")),
                "Camera proof replaced source dimensions");
        }
    }
}
