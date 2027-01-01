using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        static Brush AdjustmentTrack(string key)
        {
            string[] colors;
            if(key=="Temperature") colors=new[]{"#617BFF","#BFBFC1","#FFCE59"};
            else if(key=="Tint" || key=="ShadowTint") colors=new[]{"#52C382","#BFBFC1","#DC68BD"};
            else if(key=="Saturation" || key=="Vibrance" || key.StartsWith("GradeSat") || key=="PointSat")
                colors=new[]{"#656870","#9EADC1","#62C7A7","#EBCD60","#F66A4B"};
            else if(key=="PointHue" || key.StartsWith("GradeHue"))
                colors=new[]{"#EF6767","#F5DA50","#67EB79","#59DCD5","#5966E4","#EB60D8","#EF6767"};
            else if(key=="RedHue") colors=new[]{"#DB4FBF","#EF5252","#F8A446"};
            else if(key=="BlueHue") colors=new[]{"#43CCC9","#657CFF","#A851EE"};
            else if(key=="GreenHue") colors=new[]{"#DBDF42","#54C841","#66CBCE"};
            else if(key=="RedSaturation" || key=="GreenSaturation" || key=="BlueSaturation")
                colors=new[]{"#73767E",key=="RedSaturation"?"#EE5A55":key=="GreenSaturation"?"#6BC759":"#598DFF"};
            else colors=new[]{"#5C6069","#D1D4DB"};
            var track=new LinearGradientBrush { StartPoint=new Point(0,.5),EndPoint=new Point(1,.5) };
            for(int i=0;i<colors.Length;i++)
                track.GradientStops.Add(new GradientStop(((SolidColorBrush)Ink(colors[i])).Color,i/(colors.Length-1.0)));
            track.Freeze();
            return track;
        }

        void EditSlider(StackPanel host,string key,string title)
        {
            sectionKeys.Add(key);
            int digits=key=="Exposure"?2:key=="Radius"?1:0;
            double step=digits==0?1:digits==1?.1:.01;
            string tip=L.T("Двойной щелчок возвращает исходное значение.");
            var label=Text(title,12);
            label.TextWrapping=TextWrapping.Wrap;
            label.ToolTip=tip;
            var number=new TextBox { Name="Edit"+key+"Value",TextAlignment=TextAlignment.Center,MaxLength=7,
                Width=52,Height=22,FontSize=12,Padding=new Thickness(2,0,2,0),Margin=new Thickness(5,0,0,0),
                BorderBrush=Ink("#42444B"),Background=Ink("#1C1D21") };
            var row=new DockPanel { Margin=new Thickness(0,3,0,0) };
            Dock(row,number,System.Windows.Controls.Dock.Right);
            row.Children.Add(label);
            var slider=new Slider { Name="Edit"+key,Minimum=Adjustments.Min(key),Maximum=Adjustments.Max(key),
                SmallChange=step,LargeChange=step*10,TickFrequency=step,ToolTip=tip,
                Style=(Style)Win.FindResource("editSlider"),Background=AdjustmentTrack(key),Margin=new Thickness(-5,0,-5,2) };
            AutomationProperties.SetName(slider,title);
            AutomationProperties.SetName(number,title);
            Win.RegisterName(slider.Name,slider);
            Win.RegisterName(number.Name,number);
            host.Children.Add(row);
            host.Children.Add(slider);
            Func<string> format=()=>CurrentEdits[key].ToString(digits==2?"0.00":digits==1?"0.0":"0",CultureInfo.CurrentCulture);
            editRefresh.Add(delegate
            {
                double value=CurrentEdits[key];
                if(slider.Value!=value) slider.Value=value;
                if(!number.IsKeyboardFocused) number.Text=format();
                slider.Foreground=number.Foreground=CurrentEdits.Changed(key)?Gold:Light;
            });
            slider.ValueChanged+=delegate
            {
                if(!syncingAdjustments) ChangeEdits(a=>a[key]=Math.Round(slider.Value,digits));
            };
            MouseButtonEventHandler reset=(sender,e)=>
            {
                if(e.ClickCount!=2) return;
                ChangeEdits(a=>a[key]=Adjustments.Default(key));
                e.Handled=true;
            };
            label.MouseLeftButtonDown+=reset;
            slider.PreviewMouseLeftButtonDown+=reset;

            Frame target=null;
            number.GotKeyboardFocus+=delegate { target=current; number.SelectAll(); };
            number.LostKeyboardFocus+=delegate
            {
                if(target!=null && target==current)
                {
                    double value;
                    if(DecimalValue(number.Text,out value) && value>=slider.Minimum && value<=slider.Maximum)
                        ChangeEdits(a=>a[key]=Math.Round(value,digits));
                    else Note(L.F("Введите значение от {0} до {1}.",slider.Minimum,slider.Maximum));
                }
                target=null;
                number.Text=format();
            };
            number.PreviewKeyDown+=(s,e)=>
            {
                if(e.Key!=Key.Enter && e.Key!=Key.Escape) return;
                if(e.Key==Key.Escape) target=null;
                e.Handled=true;
                Keyboard.Focus(Win);
            };
        }

        static void AdjustmentLabel(StackPanel host,string label)
        {
            var title=Text(label,12,Muted);
            title.FontWeight=FontWeights.SemiBold;
            title.Margin=new Thickness(0,9,0,5);
            host.Children.Add(title);
        }

        void BuildLight(StackPanel host)
        {
            EditSlider(host,"Exposure",L.T("Экспозиция"));
            EditSlider(host,"Contrast",L.T("Контрастность"));
            EditSlider(host,"Highlights",L.T("Светлые области"));
            EditSlider(host,"Shadows",L.T("Тени"));
            EditSlider(host,"Whites",L.T("Белые"));
            EditSlider(host,"Blacks",L.T("Чёрные"));
        }

        void BuildColor(StackPanel host)
        {
            var row=new DockPanel { Margin=new Thickness(0,2,0,6) };
            var pick=Btn("\uEF3C",()=>PickEditColor(Neutralize),L.T("Указать нейтральный серый на снимке"));
            pick.Name="WhitePointPicker";
            Win.RegisterName(pick.Name,pick);
            pick.FontFamily=new FontFamily("Segoe MDL2 Assets");
            pick.FontSize=16;
            pick.Padding=new Thickness(6,3,6,3);
            AutomationProperties.SetName(pick,(string)pick.ToolTip);
            Dock(row,pick,System.Windows.Controls.Dock.Right);
            var presets=new ComboBox { Name="EditWhiteBalance",MinHeight=27,Margin=new Thickness(6,0,6,0),
                FontSize=12,Width=106,ItemsSource=new[]{L.T("Как снято"),L.T("Дневной"),L.T("Облачно"),L.T("Тень"),
                    L.T("Лампа"),L.T("Вручную")} };
            Win.RegisterName(presets.Name,presets);
            AutomationProperties.SetName(presets,L.T("Баланс белого"));
            Dock(row,presets,System.Windows.Controls.Dock.Right);
            var balance=Text(L.T("Баланс белого"),12);
            balance.TextWrapping=TextWrapping.Wrap;
            row.Children.Add(balance);
            host.Children.Add(row);
            int[] temp={0,6,16,30,-32},tint={0,0,2,4,5};
            presets.SelectionChanged+=delegate
            {
                int i=presets.SelectedIndex;
                if(syncingAdjustments || i<0 || i>=temp.Length) return;
                ChangeEdits(a=> { a["Temperature"]=temp[i]; a["Tint"]=tint[i]; });
            };
            editRefresh.Add(delegate
            {
                int i=0;
                for(;i<temp.Length;i++) if(CurrentEdits["Temperature"]==temp[i] && CurrentEdits["Tint"]==tint[i]) break;
                presets.SelectedIndex=i;
            });
            EditSlider(host,"Temperature",L.T("Температура"));
            EditSlider(host,"Tint",L.T("Оттенок"));
            EditSlider(host,"Vibrance",L.T("Красочность"));
            EditSlider(host,"Saturation",L.T("Насыщенность"));
        }

        void BuildEffects(StackPanel host)
        {
            EditSlider(host,"Texture",L.T("Текстура"));
            EditSlider(host,"Clarity",L.T("Чёткость"));
            EditSlider(host,"Dehaze",L.T("Удаление дымки"));
            EditSlider(host,"Vignette",L.T("Виньетка"));
            EditSlider(host,"Grain",L.T("Зерно"));
        }

        void BuildDetails(StackPanel host)
        {
            EditSlider(host,"Sharpen",L.T("Резкость"));
            EditSlider(host,"Radius",L.T("Радиус"));
            EditSlider(host,"Detail",L.T("Детали"));
            EditSlider(host,"Masking",L.T("Маскирование"));
            AdjustmentLabel(host,L.T("Уменьшение шума"));
            EditSlider(host,"LuminanceNoise",L.T("Яркостный шум"));
            EditSlider(host,"ColorNoise",L.T("Цветовой шум"));
            var actual=Btn(L.T("Проверить при 100%"),()=>Zoom(1));
            actual.Margin=new Thickness(0,12,0,4);
            host.Children.Add(actual);
        }

        void BuildOptics(StackPanel host)
        {
            EditSlider(host,"Distortion",L.T("Искажение"));
            EditSlider(host,"Aberration",L.T("Хроматическая аберрация"));
            AdjustmentLabel(host,L.T("Убрать кайму"));
            EditSlider(host,"PurpleFringe",L.T("Лиловая"));
            EditSlider(host,"GreenFringe",L.T("Зелёная"));
        }

        void BuildBlur(StackPanel host)
        {
            EditSlider(host,"Blur",L.T("Степень размытия"));
            EditSlider(host,"Focus",L.T("Радиус резкой области"));
            var hint=Text(L.T("При нулевом радиусе размывается весь кадр. Увеличьте радиус, чтобы сохранить резкость в центре."),12,Muted);
            hint.TextWrapping=TextWrapping.Wrap;
            hint.Margin=new Thickness(0,8,0,4);
            host.Children.Add(hint);
        }

        void BuildCalibration(StackPanel host)
        {
            EditSlider(host,"ShadowTint",L.T("Оттенок теней"));
            foreach(string channel in new[]{"Red","Green","Blue"})
            {
                AdjustmentLabel(host,channel=="Red"?L.T("Основной красный"):channel=="Green"?L.T("Основной зелёный"):L.T("Основной синий"));
                EditSlider(host,channel+"Hue",L.T("Цветовой тон"));
                EditSlider(host,channel+"Saturation",L.T("Насыщенность"));
            }
        }
    }
}
