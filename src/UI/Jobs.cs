using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        bool busy;
        volatile bool stop;
        string destination;
        void StopAfterFrame()
        {
            stop=true;
            B("Stop").IsEnabled=false;
        }
        void Busy(bool on,bool batch)
        {
            busy=on; stop=false;
            Show("Working",on && runningProof==null);
            T("Status").ToolTip=null;
            if(on) Show("Notice",false);
            B("Stop").IsEnabled=true;
            Show("Stop",on && batch); Show("Keys",!on);
            UpdateBars();
        }
        internal async void ReadWB()
        {
            if(busy) return;
            int request=revision;
            var others=OtherSelectedRafs();
            Busy(true,false); T("Status").Text=L.T("Чтение сдвига ББ…");
            try
            {
                var source=await Task.Run(delegate
                {
                    using(var camera=OpenCamera()) return CameraWhiteBalance.Read(camera);
                });
                if(request!=revision || !edit) { Note(L.T("Кадр изменился. Повторите чтение ББ.")); return; }
                string label=Recipe.ModeNames[Array.IndexOf(Recipe.Modes,source.WB)];
                if(source.WB==0x8007) label+=" "+source.Kelvin+" K";
                string target=others.Length==0?L.T("настройки кадра"):L.F("настройки {0} RAF",others.Length+1);
                if(Confirm(L.F("Перенести ББ из {0} камеры в {1} на ПК?\n\n{2}   ·   R {3}   B {4}\n\nСдвиги других режимов останутся прежними.",
                    source.Name,target,label,Signed(source.Red),Signed(source.Blue))))
                {
                    if(!ChangeParameter(r=>r.TakeWhiteBalance(source),others)) return;
                    Sync(); Note(L.T("Сдвиг ББ перенесён с камеры"));
                }
            }
            catch(OperationCanceledException) { SetUsbModel(null); }
            catch(Exception e) { SetUsbModel(null); Error(e.Message); }
            finally { Busy(false,false); }
        }
        void Activity(string message)
        {
            T("Status").Text=message;
            T("Activity").Text=message;
        }
        void Probe() { LoadCamera(false); }

        readonly System.Collections.Generic.Dictionary<Frame,Frame> originByJpeg =
            new System.Collections.Generic.Dictionary<Frame,Frame>();
        static Frame SourceFor(Frame frame)
        {
            var source=frame==null || frame.IsRaw ? null : frame.PairRaw;
            return source!=null && source.IsRaf ? source : null;
        }
        void ReturnRaw()
        {
            var raw=SourceFor(current);
            if(raw==null) return;
            if(!visible.Contains(raw)) Filter(-1);
            Select(visible.IndexOf(raw));
        }
        // Keep the selection at completion, even if the user moved on during export.
        internal void IncludeResults(Frame[] input,string[] output)
        {
            if(output.Length==0 || !frames.Contains(input[0])) return;
            var selection=SelectedFrames();
            var byPath=frames.ToDictionary(f=>f.FilePath,StringComparer.OrdinalIgnoreCase);
            bool changed=false;
            for(int i=0;i<output.Length;i++)
            {
                string path=output[i];
                if(!string.Equals(Path.GetDirectoryName(path).TrimEnd('\\'),State.Folder.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)) continue;
                Frame jpeg;
                if(!byPath.TryGetValue(path,out jpeg))
                {
                    var file=new FileInfo(path);
                    if(!file.Exists) continue;
                    jpeg=new Frame{FilePath=path,Queue=input[i].Queue,Length=file.Length,
                        WriteUtcTicks=file.LastWriteTimeUtc.Ticks};
                    int label; marks.TryGetValue(jpeg.Name,out label);
                    jpeg.Label=label; jpegTotals[label]++;
                    byPath.Add(path,jpeg);
                }
                originByJpeg[jpeg]=input[i];
                changed=true;
            }
            if(!changed) return;
            frames=Frame.Ordered(byPath.Values,originByJpeg).ToList();
            Rebind(-1,selection);
        }

        bool ConfirmSeries(string folder,int count,int skipped,bool byFilter)
        {
            var p=new StackPanel{Margin=new Thickness(22)};
            var w=Dialog(L.T("Пакетная проявка"),p,459);
            var title=Text(byFilter?L.F("Проявить все RAF в ленте   ·   {0}",count):L.F("Проявить выделенные RAF   ·   {0}",count),17);
            title.FontWeight=FontWeights.SemiBold; p.Children.Add(title);
            var label=Text(L.T("У каждого RAF своя коррекция и экспозиция"),14,Gold);
            label.TextWrapping=TextWrapping.Wrap;
            label.Margin=new Thickness(0,8,0,10); p.Children.Add(label);
            int outside=count-strip.SelectedItems.Cast<Frame>().Count(f=>f.IsRaf);
            if(byFilter && outside>0)
            {
                var warning=Text(L.F("В том числе RAF вне выделения   ·   {0}",outside),13,Gold);
                warning.TextWrapping=TextWrapping.Wrap; warning.Margin=new Thickness(0,0,0,9); p.Children.Add(warning);
            }
            var details=Text((skipped>0?L.F("Файлов других форматов пропущено — {0}.",skipped)+" ":"")+
                L.T("Кадры без правок проявятся с исходными настройками. У каждого RAF своё кадрирование. Новые JPEG получат номер при совпадении имён. Динамический диапазон ограничен значением в исходном кадре."),13,Muted);
            details.TextWrapping=TextWrapping.Wrap; p.Children.Add(details);
            var path=Text(folder);path.Margin=new Thickness(0,12,0,18);path.TextWrapping=TextWrapping.Wrap;p.Children.Add(path);
            var row=new DockPanel();
            var cancel=Btn(L.T("Отмена"),()=>w.Close());cancel.IsCancel=true;cancel.Margin=new Thickness(7,0,0,0);Dock(row,cancel,System.Windows.Controls.Dock.Right);
            var start=Btn(L.T("Начать проявку"),delegate {w.DialogResult=true;});
            start.Name="BeginSeries";start.Style=(Style)Win.FindResource("accent");row.Children.Add(start);p.Children.Add(row);
            return w.ShowDialog()==true;
        }

        Recipe ExportSettings(Frame frame)
        {
            if(frame==current) return DevelopmentSettings();
            var saved=frameEdits.Read(frame);
            return saved==null?new Recipe():saved.Settings.ChangesFrom(saved.Original);
        }

        async void Export(bool byFilter,bool pick=false)
        {
            if(busy) { Note(L.T("Дождитесь завершения операции USB."));return; }
            if(!edit) return;
            var scope=byFilter?visible.ToArray():SelectedFrames();
            var input=scope.Where(f=>f.IsRaf).ToArray();
            bool batch=byFilter || scope.Length>1;
            if(input.Length==0) { Note(L.T("Для проявки выберите RAF, снятый подключённой камерой.")); return; }
            int jobFolder=folderRequest;
            string folder=Path.GetDirectoryName(input[0].FilePath);
            if(pick)
            {
                folder=FolderPicker.Choose(Win,L.T("Куда сохранить JPEG"),destination??State.Folder);
                if(folder==null) return;
                destination=folder;
            }
            if(batch && !ConfirmSeries(folder,input.Length,scope.Length-input.Length,byFilter)) return;
            if(busy || jobFolder!=folderRequest) return;
            // Freeze each RAF's settings, including edits still waiting for autosave,
            // before starting USB work or allowing navigation during export.
            var recipes=new Recipe[input.Length];
            for(int i=0;i<input.Length;i++)
            {
                try
                {
                    recipes[i]=ExportSettings(input[i]);
                    recipes[i].Check();
                }
                catch(Exception e)
                {
                    Error(input[i].Name+"\n"+L.T("Не удалось восстановить настройки кадра. ")+e.Message);
                    return;
                }
            }
            CancelQueuedProof();
            Busy(true,batch);
            var button=B(byFilter?"Batch":"Export");
            object previous=button.Content; button.Content=L.T("Проявка…");
            var results=new System.Collections.Generic.List<string>();
            Activity(L.T("Подключение к камере…"));
            string failure=null, limited="";
            int limitedCount=0;
            try
            {
                var progress=new Progress<string>(text=>{ if(busy) Activity(text); }) as IProgress<string>;
                await Task.Run(delegate
                {
                    using(var camera=OpenCamera())
                    {
                        for(int i=0;i<input.Length;i++)
                        {
                            if(stop) break;
                            var f=input[i];
                            string prefix=(results.Count+1)+" / "+input.Length+"   ·   "+f.Name+"   ·   ";
                            string last=Develop.Render(camera,f.FilePath,recipes[i],true,folder,message=>progress.Report(prefix+message),(wanted,actual)=>
                            {
                                limitedCount++;
                                limited="   ·   "+L.F("DR{0} → DR{1} по RAF",wanted,actual);
                            });
                            results.Add(last);
                        }
                    }
                });
            }
            catch(OperationCanceledException) { SetUsbModel(null); }
            catch(Exception e)
            {
                SetUsbModel(null);
                failure=e.Message;
            }
            finally
            {
                button.Content=previous;
                bool stopped=stop;
                Busy(false,false);
                IncludeResults(input,results.ToArray());
                if(results.Count>0)
                {
                    string result=(stopped?L.T("Остановлено")+"  ·  ":"")+L.F("Сохранено JPEG: {0} из {1}",results.Count,input.Length);
                    if(batch && limitedCount>0) result+="   ·   "+L.F("ДД по RAF у {0} кадр.",limitedCount);
                    string message=batch ? result : L.F("Сохранён {0}",results.Last())+limited;
                    T("Status").Text=message; T("Status").ToolTip=message;
                    Note(batch?result:L.F("Готово   ·   {0}",Path.GetFileName(results.Last()))+limited);
                }
            }
            if(failure!=null)
            {
                string file=results.Count<input.Length?input[results.Count].Name:"";
                Error((batch?L.F("Экспорт остановлен. Готово {0} из {1}.",results.Count,input.Length)+"\n":"")+file+"\n"+failure);
            }
        }
        void Help()
        {
            var p=new StackPanel {Margin=new Thickness(22,16,22,18)};
            var scroll=new ScrollViewer{Content=p,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxHeight=SystemParameters.WorkArea.Height*.88};
            var w=Dialog(L.T("Kadr RAW   ·   Справка"),scroll,590);
            var about=new DockPanel();
            var license=Btn(L.T("Лицензия MIT"),delegate { ShowLicense(w); });
            license.Name="ShowLicense";
            license.VerticalAlignment=VerticalAlignment.Center;
            Dock(about,license,System.Windows.Controls.Dock.Right);
            var updates=UpdatePanel(w,about,Updates.IsInstalled(),Updates.CheckAsync,InstallUpdateAsync,
                url=>System.Diagnostics.Process.Start(url));
            var product=new StackPanel{Margin=new Thickness(0,0,10,0)};
            product.Children.Add(Text("Kadr RAW   ·   "+AppInfo.Version,17,Gold));
            var tagline=Text(L.T("Сделано фотографами для фотографов."),13);
            tagline.TextWrapping=TextWrapping.Wrap;
            product.Children.Add(tagline);
            var copyright=Text(AppInfo.Copyright,13,Muted);
            copyright.TextWrapping=TextWrapping.Wrap;
            product.Children.Add(copyright);
            about.Children.Add(product);
            p.Children.Add(about);
            p.Children.Add(updates);
            p.Children.Add(SeparatorLine());
            var contact=Text(L.T("Предложения и сообщения об ошибках")+"   ",13);
            var email=new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(AppInfo.Email)) { Foreground=Gold };
            email.Click+=delegate
            {
                try { System.Diagnostics.Process.Start("mailto:"+AppInfo.Email); }
                catch(System.ComponentModel.Win32Exception) { MessageBox.Show(w,AppInfo.Email,"Kadr RAW"); }
            };
            contact.Inlines.Add(email);
            contact.TextWrapping=TextWrapping.Wrap;
            p.Children.Add(contact);
            p.Children.Add(SeparatorLine());
            Action<string,string> line=(key,text)=>
            {
                var v=Text(text); v.TextWrapping=TextWrapping.Wrap;
                p.Children.Add(Field(key,v,146));
            };
            line(L.T("Совместимость"),L.F("Работа по USB проверена на FUJIFILM {0}. С другими моделями FUJIFILM можно продолжить после предупреждения. Для отбора снимков и работы с рецептами камера не нужна.",CameraModel.Tested));
            line(L.T("Язык интерфейса"),L.T("Нажмите шестерёнку, выберите язык и нажмите «Сохранить». Перезапуск не нужен."));
            if(State.ExperimentalFeatures)
            {
                line("Ctrl+O",L.F("Открыть папку. Все режимы поддерживают RAF, JPEG, PNG, BMP и TIFF. В «Отборе» и «Редактировании» также доступны {0}.",Frame.CullFormats));
                line("F2  /  F3  /  F4",L.T("Отбор  /  Конвертация  /  Редактирование"));
                line(L.T("Редактирование"),L.T("Выберите инструмент справа. Точка отмечает изменённый раздел. Удерживайте глаз, чтобы увидеть снимок без его правок. Двойной щелчок по ползунку сбрасывает значение."));
                line("Ctrl+Z  /  Ctrl+Y",L.T("В «Редактировании» отменить или повторить коррекцию текущего кадра. Пробел показывает снимок без коррекции с сохранением геометрии."));
                line(L.T("Правки RAW"),L.T("Без камеры сохраняется JPEG из доступного превью. При проявке RAF камерой правки применяются к готовому JPEG."));
                line("Ctrl+Shift+C / V",L.T("В «Редактировании» скопировать фотокоррекции или вставить их в другие выделенные кадры. Геометрия сохранится. Для группового применения пресета выделите снимки и нажмите на пресет."));
            }
            else
            {
                line("Ctrl+O",L.F("Открыть папку. Оба режима поддерживают RAF, JPEG, PNG, BMP и TIFF. В «Отборе» также доступны {0}.",Frame.CullFormats));
                line("F2  /  F3",L.T("Отбор  /  Конвертация"));
            }
            line(L.T("Папки"),L.T("В «Отборе» стрелка раскрывает ветку, щелчок по имени открывает снимки."));
            line(L.T("Панели"),L.T("Тяните границы по бокам снимка для изменения ширины панелей. Разделитель над фильтрами меняет высоту блоков. Размеры сохраняются."));
            line(L.T("Размер миниатюр"),L.T("Тяните верхнюю границу ленты вверх или вниз. Программа запомнит высоту ленты после перезапуска."));
            line(L.T("Фильтры"),L.T("В «Отборе» фильтр RAW объединяет все поддерживаемые RAW-файлы. Выберите тип файла и одну или несколько меток. «Все» сбрасывает фильтры. При свёрнутой левой панели фильтры доступны сверху."));
            line(L.T("Связанные файлы"),L.T("Цепочка связывает RAW и JPEG с тем же именем, включая копии с _1, _2 и далее. Наведите указатель на карточку, чтобы увидеть имена. В «Отборе» включите «Отмечать связанные jpg», чтобы вместе с RAW ставить и снимать метку у всех его JPEG."));
            line("←  →   Home  End",L.T("Перейти между снимками"));
            line(L.T("Колесо над лентой"),L.T("Прокрутить миниатюры, сохранив текущий кадр и выделение."));
            line("Ctrl+C  /  Ctrl+V",L.T("Копировать выбранные файлы или вставить копии в открытую папку. При совпадении имён копии получают номер."));
            line(L.T("Правая кнопка мыши"),L.T("В меню миниатюры можно копировать и вставлять файлы. В «Конвертации» для RAF отдельно доступны настройки обработки, кадрирование и перспектива."));
            line("P",L.T("Исправить перспективу. Выберите автоматический режим или проведите 2–4 линии. Ручные настройки дополняют выравнивание."));
            line(L.T("Проверка RAF"),L.T("После проверки включите фильтр «Повреждённые RAF» в «Отборе». Он покажет только кадры со знаком «!»."));
            line("Ctrl+S",L.T("Для изображения с правками выберите «Создать копию» или «Заменить оригинал». Для RAW можно сохранить только копию."));
            line(L.T("Ctrl / Shift + щелчок"),L.T("Добавить или убрать файл / выделить диапазон. Ctrl+Shift добавляет диапазон. Shift со стрелками меняет границы."));
            line("Ctrl+A  /  Ctrl+D",L.T("Выделить все в ленте / снять выделение. Esc оставляет текущий кадр из группы."));
            line(L.T("Коррекция группы"),L.T("Выберите банк или рецепт для всех выделенных RAF. Каждый кадр сохранит свой EV. Ручная правка меняет только выбранный параметр. Превью обновляется у текущего RAF."));
            line("6   7   8   9   5",L.T("Красная, жёлтая, зелёная, синяя, фиолетовая. Работает и с Ctrl."));
            line("0  /  Ctrl+Z",L.T("Снять метки у выделенных файлов / отменить последнюю смену меток всей группы."));
            line("Delete",L.T("В «Отборе» переместить в корзину выделенные файлы, в «Конвертации» — только выделенные JPEG. Esc останавливает группу после текущего файла. Подтверждение можно вернуть в настройках (шестерёнка)."));
            line(L.T("Z  /  двойной щелчок"),L.T("100% превью RAW или выбранного JPEG. Колесо меняет масштаб, мышь перемещает кадр."));
            line("F11  /  Esc",L.T("На весь экран  /  Вернуться"));
            p.Children.Add(SeparatorLine());
            line("Ctrl+S",L.T("Сохранить текущие настройки как рецепт с 14 парами R/B. Для вложенных папок введите путь через /."));
            line(L.T("Кадр"),L.T("Откройте RAF и нажмите «Записать настройки кадра в камеру…». Выберите C1–C7, проверьте имя и подтвердите запись. Сохранять рецепт не нужно."));
            line(L.T("Локальные рецепты"),L.T("Щелчок по рецепту сразу применяет его к кадру. При правке рядом с именем появится «изменен». Экспокоррекция остаётся у кадра."));
            line("C1–C7",L.T("Выбор банка сразу применяет его к RAF. Если изменить настройки, кроме EV, подсветка снимается. «Вернуть настройки из файла» возвращает исходное превью."));
            line(L.T("Синхронизация ББ…"),L.T("После проверки USB сравните все 14 пар одного банка или 98 пар C1–C7. Выберите направление переноса. При чтении программа временно переключает режимы ББ."));
            line(L.T("Импорт и экспорт"),L.T("Импортируйте файлы .kadr или .fp1 и выберите рецепт в списке. FP1 хранит одну пару R/B. Через меню ••• можно сохранить в .kadr выбранный рецепт или текущие настройки."));
            line("Enter  /  Ctrl+E",L.T("Проявить выбранные RAF с коррекцией каждого кадра. «По фильтру» обрабатывает все RAF в ленте, включая кадры вне выделения."));
            line(L.T("Пробел"),L.T("Удерживайте для сравнения с оригиналом. Стрелка слева сворачивает гистограмму и данные кадра."));
            line("Shift+Enter",L.T("Обновить предпросмотр. Кнопка «Сбросить предпросмотр» над снимком возвращает исходное изображение."));
            line(L.T("Автопредпросмотр"),L.T("Камера обновляет превью после правок. При возврате к снимку с той же коррекцией и качеством программа открывает готовое превью из кэша даже без USB."));
            line(L.T("Кэш превью"),L.T("Превью сохраняются между запусками. В настройках можно изменить лимит на диске и очистить кэш. Shift+Enter запрашивает новое превью у камеры."));
            line(L.T("C  /  Кадрировать"),L.T("Настроить рамку снимка. Тяните за угол или сторону, Alt — от центра. Снаружи рамки мышь вращает снимок."));
            line("X  /  Alt+A  /  O",L.T("Поменять стороны рамки, зафиксировать пропорции или сменить сетку."));
            line("Enter  /  Esc",L.T("Применить геометрию или отменить изменения. Исходный снимок остаётся без изменений."));
            line(L.T("Папка данных"),L.F("Настройки, метки и рецепты хранятся в папке {0}. Для переноса закройте программу и скопируйте эту папку.",Store.Root));
            p.Children.Add(SeparatorLine());
            var note=Text(L.T("Для проявки закройте X RAW Studio. На камере выберите USB RAW CONV./BACKUP RESTORE, подключите камеру и нажмите «Проверить USB». Используйте RAF этой камеры. Для записи съёмочного банка нажмите «Записать в камеру…» и подтвердите имя и номер."),13,Muted);
            note.TextWrapping=TextWrapping.Wrap; p.Children.Add(note);
            if(w.ShowDialog()==true) FinishUpdate();
        }
        void ShowLicense(Window owner)
        {
            var panel=new DockPanel{Margin=new Thickness(20,16,20,16)};
            var w=Dialog(L.T("Kadr RAW   ·   Лицензия MIT"),panel,660);
            w.Owner=owner;
            var summary=Text(L.T("Вы можете бесплатно использовать Kadr RAW в личных и коммерческих целях, менять код и распространять копии. В копиях программы или её существенных частей сохраняйте уведомление об авторских правах и текст лицензии. Программа предоставляется без гарантий."),14);
            summary.TextWrapping=TextWrapping.Wrap;
            Dock(panel,summary,System.Windows.Controls.Dock.Top);
            Dock(panel,SeparatorLine(),System.Windows.Controls.Dock.Top);
            var close=Btn(L.T("Закрыть"),delegate {w.Close();});
            close.IsCancel=true; close.HorizontalAlignment=HorizontalAlignment.Right;
            close.Margin=new Thickness(0,12,0,0);
            Dock(panel,close,System.Windows.Controls.Dock.Bottom);
            var terms=new TextBox {
                Text=AppInfo.LicenseText(), IsReadOnly=true, TextWrapping=TextWrapping.Wrap,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto, VerticalContentAlignment=VerticalAlignment.Top,
                Foreground=Light, Background=w.Background, BorderThickness=new Thickness(0),
                Padding=new Thickness(0,0,10,0), FontSize=13, MaxHeight=Math.Min(560,SystemParameters.WorkArea.Height*.56)
            };
            panel.Children.Add(terms);
            w.ShowDialog();
        }
    }
}
