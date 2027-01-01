using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        static UniformGrid CorrectionChoices(PasteFields selected)
        {
            var list=new UniformGrid { Columns=2, Margin=new Thickness(23,5,0,9) };
            Action<PasteFields,string> add=(field,label)=>list.Children.Add(new CheckBox {
                Name="Paste"+field, Content=label, Tag=field, IsChecked=(selected & field)!=0, MinHeight=28
            });
            add(PasteFields.Exposure,L.T("Экспозиция, EV"));
            add(PasteFields.Clarity,L.T("Чёткость"));
            add(PasteFields.Film,L.T("Плёнка"));
            add(PasteFields.Grain,L.T("Зерно"));
            add(PasteFields.WhiteBalance,L.T("Баланс белого"));
            add(PasteFields.GrainSize,L.T("Размер зерна"));
            add(PasteFields.DynamicRange,L.T("Диапазон"));
            add(PasteFields.Chrome,"Color Chrome");
            add(PasteFields.Highlights,L.T("Света"));
            add(PasteFields.ChromeBlue,"Chrome FX Blue");
            add(PasteFields.Shadows,L.T("Тени"));
            add(PasteFields.LensModulation,L.T("Коррекция объектива"));
            add(PasteFields.Color,L.T("Цвет"));
            add(PasteFields.MonoWC,L.T("Монохром WC"));
            add(PasteFields.Sharpness,L.T("Резкость"));
            add(PasteFields.MonoMG,L.T("Монохром MG"));
            add(PasteFields.Noise,L.T("Подавление шума"));
            return list;
        }

        static CheckBox GeometryChoice(StackPanel panel,PasteFields field,string title,PasteFields available,PasteFields selected)
        {
            var choice=new CheckBox { Name="Paste"+field, Content=title, IsEnabled=(available & field)!=0,
                IsChecked=(selected & field)!=0, FontWeight=FontWeights.SemiBold, MinHeight=32 };
            var row=new DockPanel();
            Dock(row,choice);
            if(!choice.IsEnabled) row.Children.Add(new TextBlock { Text=L.T("Нет в исходном кадре"),
                Foreground=Muted, FontSize=12, HorizontalAlignment=HorizontalAlignment.Right, VerticalAlignment=VerticalAlignment.Center });
            panel.Children.Add(row);
            return choice;
        }

        void PasteDialog(Frame[] targets)
        {
            var available=copiedAdjustments==null?0:PasteFields.Correction;
            if(copiedCrop!=null && copiedCrop.HasFraming) available|=PasteFields.Crop;
            if(copiedCrop!=null && !copiedCrop.Perspective.IsDefault) available|=PasteFields.Perspective;
            var selected=State.PasteSelection & available;
            if(selected==0) selected=available;
            var panel=new StackPanel { Margin=new Thickness(22,16,22,18) };
            var dialog=Dialog(L.T("Вставить настройки"),panel,492);
            var destination=targets.Length==1?targets[0].Name:targets.Length+" RAF";
            var route=Text(Path.GetFileName(copiedFrom)+"   →   "+destination,15,Gold);
            route.ToolTip=route.Text;
            panel.Children.Add(route);
            panel.Children.Add(SeparatorLine());

            var group=new CheckBox { Name="PasteCorrection", Content=L.T("Коррекция"),
                FontWeight=FontWeights.SemiBold, IsEnabled=copiedAdjustments!=null, VerticalAlignment=VerticalAlignment.Center };
            var row=new DockPanel();
            var fields=CorrectionChoices(selected);
            var scroll=new ScrollViewer { Content=fields, Visibility=Visibility.Collapsed,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto, MaxHeight=Math.Max(96,SystemParameters.WorkArea.Height-332) };
            var expand=new Button { Name="PasteExpand", Style=(Style)Win.FindResource("flat"), IsEnabled=group.IsEnabled,
                Focusable=true, HorizontalContentAlignment=HorizontalAlignment.Right, Padding=new Thickness(6,3,4,3),
                ToolTip=L.T("Выбрать параметры коррекции") };
            var summary=new StackPanel { Orientation=Orientation.Horizontal };
            var count=Text("",12,Muted);
            var arrow=new TextBlock { Text="\uE76C", Style=(Style)Win.FindResource("icon"), FontSize=11, Margin=new Thickness(10,0,0,0) };
            summary.Children.Add(count); summary.Children.Add(arrow);
            expand.Content=summary;
            expand.Click+=delegate
            {
                bool open=scroll.Visibility!=Visibility.Visible;
                scroll.Visibility=open?Visibility.Visible:Visibility.Collapsed;
                arrow.Text=open?"\uE70D":"\uE76C";
            };
            // Keep the footer accessible when expanding on short screens.
            dialog.SizeChanged+=(s,e)=>
            {
                if(e.HeightChanged && e.PreviousSize.Height>0)
                    dialog.Top+=(e.PreviousSize.Height-e.NewSize.Height)/2;
            };
            Dock(row,group); row.Children.Add(expand);
            panel.Children.Add(row); panel.Children.Add(scroll);
            var crop=GeometryChoice(panel,PasteFields.Crop,L.T("Кадрирование"),available,selected);
            var perspective=GeometryChoice(panel,PasteFields.Perspective,L.T("Перспектива"),available,selected);
            panel.Children.Add(SeparatorLine());
            var hint=Text(L.T("Выбранные параметры заменят текущие значения."),12,Muted);
            hint.TextWrapping=TextWrapping.Wrap; hint.Margin=new Thickness(0,0,0,14);
            panel.Children.Add(hint);
            var actions=new DockPanel();
            var cancel=Btn(L.T("Отмена"),()=>dialog.Close());
            cancel.Name="PasteCancel"; cancel.IsCancel=true; cancel.Focusable=true; cancel.Margin=new Thickness(8,0,0,0);
            Dock(actions,cancel,System.Windows.Controls.Dock.Right);
            var apply=new Button { Name="PasteApply", Content=L.T("Вставить"), IsDefault=true, Focusable=true,
                Style=(Style)Win.FindResource("accent") };
            actions.Children.Add(apply); panel.Children.Add(actions);

            var boxes=fields.Children.Cast<CheckBox>().ToArray();
            Action update=delegate
            {
                selected=crop.IsChecked==true?PasteFields.Crop:0;
                if(perspective.IsChecked==true) selected|=PasteFields.Perspective;
                int n=0;
                foreach(var box in boxes)
                    if(box.IsChecked==true) { selected|=(PasteFields)box.Tag; n++; }
                group.IsChecked=n==0?false:n==boxes.Length?true:(bool?)null;
                count.Text=group.IsEnabled?L.F("{0} из {1}",n,boxes.Length):L.T("Нет в исходном кадре");
                apply.IsEnabled=selected!=0;
            };
            group.Click+=delegate
            {
                foreach(var box in boxes) box.IsChecked=group.IsChecked==true;
                update();
            };
            foreach(var box in boxes) box.Click+=delegate { update(); };
            crop.Click+=delegate { update(); };
            perspective.Click+=delegate { update(); };
            update();

            bool savingPaste=false;
            dialog.Closing+=(s,e)=>e.Cancel=savingPaste;
            apply.Click+=async delegate
            {
                if(savingPaste || selected==0) return;
                savingPaste=true;
                panel.IsEnabled=false; dialog.Cursor=Cursors.Wait;
                apply.Content=L.T("Обработка…");
                try
                {
                    if(await PasteAdjustments(targets,selected))
                    {
                        // Disabled options belong to a different source. Keep their previous choices.
                        State.PasteSelection=(State.PasteSelection & ~available) | selected;
                        Dirty();
                        if(Flush()) Note(L.F("Настройки применены   ·   {0} RAF",targets.Length));
                    }
                }
                catch(Exception ex) { Error(L.T("Не удалось вставить настройки. ")+ex.Message); }
                finally { savingPaste=false; dialog.Close(); }
            };
            PastingAdjustments=true;
            try { dialog.ShowDialog(); }
            finally { PastingAdjustments=false; }
        }
    }
}
