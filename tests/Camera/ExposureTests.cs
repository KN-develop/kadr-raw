using System;
using System.Linq;
using System.Windows.Controls;

namespace RawDesk
{
    internal static class ExposureTests
    {
        internal static void Check(Shell shell)
        {
            var row=shell.Q<StackPanel>("EditPane").Children.OfType<Grid>()
                .Single(grid=>grid.Children.OfType<TextBlock>().Any(t=>t.Text=="Экспозиция, EV"));
            var box=row.Children.OfType<ComboBox>().Single();
            string[] labels={
                "Как снято","−2","−1 2/3","−1 1/3","−1","−2/3","−1/3","0",
                "+1/3","+2/3","+1","+1 1/3","+1 2/3","+2","+2 1/3","+2 2/3","+3"
            };
            if(!box.Items.Cast<string>().SequenceEqual(labels)) throw new Exception("EV labels or range");
            int original=box.SelectedIndex;
            for(int i=labels.Length-1;i>=0;i--)
            {
                box.SelectedIndex=i;
                if(shell.Active.Exposure!=(i==0?Recipe.Shot:i-7))
                    throw new Exception("Incorrect exposure in thirds for "+labels[i]);
            }
            box.SelectedIndex=original;
        }
    }
}
