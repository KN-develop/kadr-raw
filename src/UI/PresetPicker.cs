using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        static TreeView LibraryTree(double height=double.NaN)
        {
            var tree=new TreeView { Height=height, Background=Ink("#191A1D"), BorderBrush=Ink("#41444B"),
                Padding=new Thickness(5), Margin=new Thickness(0,8,0,10) };
            tree.Resources[SystemColors.HighlightBrushKey]=Ink("#68491D");
            tree.Resources[SystemColors.InactiveSelectionHighlightBrushKey]=Ink("#483923");
            tree.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey]=Light;
            return tree;
        }

        static TreeViewItem LibraryNode(string label,object value)
        {
            bool folder=value is string;
            return new TreeViewItem { Header=label, Tag=value, Foreground=folder ? Gold : Light,
                FontWeight=folder ? FontWeights.SemiBold : FontWeights.Normal, Padding=new Thickness(5,4,8,4) };
        }

        // Build folders from the matching leaves. A folder vanishes when its last
        // recipe moves away. The exact Recipe reference identifies a selected leaf.
        TreeViewItem FillPresetTree(TreeView tree,Recipe selected,string query,bool foldersOnly)
        {
            tree.Items.Clear();
            var terms=query.Split(new[]{' ','/','\\'},StringSplitOptions.RemoveEmptyEntries);
            var matches=State.Presets.Where(r=>terms.All(t=>r.DisplayPath.IndexOf(t,StringComparison.OrdinalIgnoreCase)>=0))
                .OrderBy(r=>r.Folder,StringComparer.OrdinalIgnoreCase).ThenBy(r=>r.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
            var folders=new Dictionary<string,ItemsControl>(StringComparer.OrdinalIgnoreCase);
            folders[""]=tree;
            if(foldersOnly)
            {
                var root=LibraryNode(L.T("Корень библиотеки"),"");
                tree.Items.Add(root);
                folders[""]=root;
                root.IsExpanded=true;
            }
            var linked=ActiveLocalPreset;
            foreach(var recipe in matches)
            {
                if(folders.ContainsKey(recipe.Folder)) continue;
                string path="";
                foreach(string part in recipe.Folder.Split('/'))
                {
                    var parent=folders[path];
                    path=path=="" ? part : path+"/"+part;
                    if(folders.ContainsKey(path)) continue;
                    var item=LibraryNode(part,path);
                    parent.Items.Add(item);
                    folders[path]=item;
                    item.IsExpanded=foldersOnly || query!="" || parent==tree;
                }
            }
            if(foldersOnly) return folders.ContainsKey(selected.Folder) ? (TreeViewItem)folders[selected.Folder] : null;
            TreeViewItem first=null, current=null;
            foreach(var recipe in matches)
            {
                var item=LibraryNode(recipe.Name,recipe);
                if(recipe==linked)
                {
                    item.Header="✓  "+PresetCaption(recipe);
                    item.Foreground=Gold;
                    item.FontWeight=FontWeights.SemiBold;
                }
                folders[recipe.Folder].Items.Add(item);
                if(first==null) first=item;
                if(recipe==selected) current=item;
            }
            var choice=current??first;
            if(choice!=null)
                for(var parent=choice.Parent as TreeViewItem;parent!=null;parent=parent.Parent as TreeViewItem)
                    parent.IsExpanded=true;
            return choice;
        }

        static string PresetSummary(Recipe recipe,bool forCamera=false)
        {
            if(recipe==null) return "";
            string film=recipe.Film==Recipe.Shot ? (forCamera?L.T("Плёнка банка"):L.T("Плёнка из RAF")) : Recipe.FilmNames[recipe.Film-1];
            if(recipe.WB==Recipe.Shot) return forCamera?L.F("{0}   ·   ББ банка",film):L.F("{0}   ·   ББ из RAF",film);
            string wb=recipe.WB==0x8007 ? recipe.Kelvin+" K" : Recipe.ModeNames[Array.IndexOf(Recipe.Modes,recipe.WB)];
            return film+"   ·   "+wb+"   ·   R "+Signed(recipe.Red)+"   B "+Signed(recipe.Blue);
        }

        void BrowsePresets()
        {
            var p=new DockPanel{Margin=new Thickness(18)};
            var w=Dialog(L.T("Локальные рецепты"),p,536);
            w.SizeToContent=SizeToContent.Manual;
            w.Height=Math.Min(638,SystemParameters.WorkArea.Height*.94);
            var search=new TextBox{Name="PresetSearch",Height=32};
            Dock(p,Field(L.T("Поиск"),search,56),System.Windows.Controls.Dock.Top);
            var tree=LibraryTree();
            tree.Name="PresetTree";
            var buttons=new DockPanel();
            var cancel=Btn(L.T("Отмена"),()=>w.Close()); cancel.IsCancel=true; Dock(buttons,cancel,System.Windows.Controls.Dock.Right);
            bool apply=false,write=false,filtering=false;
            var choose=Btn(L.T("Выбрать"),delegate { w.DialogResult=true; },L.T("Выбрать рецепт без применения к кадру"));
            if(EditingFrame) choose.Visibility=Visibility.Collapsed;
            choose.Margin=new Thickness(8,0,8,0); Dock(buttons,choose,System.Windows.Controls.Dock.Right);
            var send=Btn(L.T("Записать в камеру…"),delegate { write=true; w.DialogResult=true; },
                L.T("Записать выбранный рецепт прямо в один из банков C1–C7"));
            send.Name="WriteSelectedPreset";
            var sendHost=new Border {Child=send,Margin=new Thickness(8,0,0,0)};
            sendHost.SetBinding(UIElement.IsEnabledProperty,new System.Windows.Data.Binding("IsEnabled"){Source=writePreset});
            Dock(buttons,sendHost,System.Windows.Controls.Dock.Right);
            var loadNow=Btn(L.T("Загрузить"),delegate { apply=true; w.DialogResult=true; });
            loadNow.Style=(Style)Win.FindResource("accent"); loadNow.IsDefault=true;
            buttons.Children.Add(loadNow); Dock(p,buttons,System.Windows.Controls.Dock.Bottom);
            var notes=Text("",13,Muted); notes.Margin=new Thickness(0,0,0,12);
            notes.TextWrapping=TextWrapping.Wrap; notes.MaxHeight=80;
            Dock(p,notes,System.Windows.Controls.Dock.Bottom);
            var settings=Text("",13); settings.Margin=new Thickness(0,0,0,8);
            settings.TextWrapping=TextWrapping.Wrap;
            Dock(p,settings,System.Windows.Controls.Dock.Bottom);
            var path=Text("",13,Gold); path.Margin=new Thickness(0,0,0,8);
            Dock(p,path,System.Windows.Controls.Dock.Bottom);
            p.Children.Add(tree);
            Recipe target=null;
            tree.SelectedItemChanged+=delegate
            {
                var item=tree.SelectedItem as TreeViewItem;
                target=item==null ? null : item.Tag as Recipe;
                path.Text=target!=null ? target.DisplayPath : L.T("Выберите рецепт в папке");
                path.ToolTip=target==null || string.IsNullOrWhiteSpace(target.SourceUrl) ? path.Text : path.Text+"\n"+target.SourceUrl;
                settings.Text=PresetSummary(target);
                settings.Visibility=target==null ? Visibility.Collapsed : Visibility.Visible;
                notes.Text=target==null ? null : target.Notes;
                notes.ToolTip=notes.Text;
                notes.Visibility=string.IsNullOrWhiteSpace(notes.Text) ? Visibility.Collapsed : Visibility.Visible;
                choose.IsEnabled=loadNow.IsEnabled=send.IsEnabled=target!=null;
                if(!filtering && target!=null && EditingFrame)
                {
                    apply=true;
                    w.DialogResult=true;
                }
            };
            // Clicking the already highlighted search result does not raise SelectedItemChanged.
            tree.PreviewMouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e)
            {
                var item=tree.SelectedItem as TreeViewItem;
                if(target==null || item==null || !item.IsMouseOver || (!EditingFrame && e.ClickCount!=2)) return;
                e.Handled=true; apply=true; w.DialogResult=true;
            };
            Action filter=delegate
            {
                filtering=true;
                try
                {
                    var item=FillPresetTree(tree,selectedPreset,search.Text.Trim(),false);
                    if(item==null)
                    {
                        target=null;
                        choose.IsEnabled=loadNow.IsEnabled=send.IsEnabled=false;
                        path.Text=L.T("Ничего не найдено"); path.ToolTip=null; return;
                    }
                    item.IsSelected=true;
                    item.BringIntoView();
                }
                finally { filtering=false; }
            };
            search.TextChanged+=delegate {filter();};
            w.ContentRendered+=delegate {filter();search.Focus();};
            if(w.ShowDialog()!=true || target==null) return;
            if(write) { RefreshSaved(target); SaveToBody(WriteSource.Library,target); }
            else if(apply) ApplyRecipe(target);
            else SelectSavedPreset(target);
        }

        Recipe EditPresetPath(Recipe source,bool move)
        {
            var p=new StackPanel{Margin=new Thickness(22)};
            var w=Dialog(move ? L.T("Переименовать или переместить") : L.T("Сохранить рецепт"),p,478);
            p.Children.Add(Text(L.T("Название рецепта"),15));
            var name=new TextBox { Text=source.Name,
                MaxLength=90, Margin=new Thickness(0,8,0,10), Height=32 };
            p.Children.Add(name);
            var folder=new TextBox { Text=source.Folder, Height=32, MaxLength=512 };
            p.Children.Add(Field(L.T("Папка"),folder,56));
            bool hasFolders=State.Presets.Any(r=>r.Folder!="");
            var hint=Text(hasFolders ?
                L.T("Выберите папку или введите путь через /, например Портреты / Студия. Оставьте поле пустым для сохранения в корне.") :
                L.T("Введите путь через /, например Портреты / Студия. Оставьте поле пустым для сохранения в корне."),12,Muted);
            hint.TextWrapping=TextWrapping.Wrap; hint.Margin=new Thickness(0,4,0,hasFolders ? 0 : 14); p.Children.Add(hint);
            if(hasFolders)
            {
                var tree=LibraryTree(Math.Max(80,Math.Min(166,SystemParameters.WorkArea.Height*.88-313)));
                p.Children.Add(tree);
                var item=FillPresetTree(tree,source,"",true);
                tree.SelectedItemChanged+=delegate
                {
                    var node=tree.SelectedItem as TreeViewItem;
                    if(node!=null) folder.Text=(string)node.Tag;
                };
                folder.TextChanged+=delegate
                {
                    var node=tree.SelectedItem as TreeViewItem;
                    if(node!=null && (string)node.Tag!=folder.Text) node.IsSelected=false;
                };
                if(item!=null) w.ContentRendered+=delegate {item.IsSelected=true;item.BringIntoView();};
            }
            var warning=Text("",12,Gold); warning.Margin=new Thickness(0,0,0,9); warning.TextWrapping=TextWrapping.Wrap;
            p.Children.Add(warning);
            var buttons=new DockPanel();
            var cancel=Btn(L.T("Отмена"),()=>w.Close()); cancel.Margin=new Thickness(8,0,0,0); Dock(buttons,cancel,System.Windows.Controls.Dock.Right);
            var ok=Btn(move ? L.T("Применить") : L.T("Сохранить рецепт"),delegate {w.DialogResult=true;});
            ok.Style=(Style)Win.FindResource("accent"); ok.IsDefault=true; cancel.IsCancel=true; buttons.Children.Add(ok);
            p.Children.Add(buttons);
            var copy=source.Copy();
            Action validate=delegate
            {
                copy.Name=name.Text.Trim();
                try
                {
                    copy.Folder=Recipe.NormalizeFolder(folder.Text);
                    var other=State.FindPreset(copy.Folder,copy.Name);
                    warning.Text=move && other!=null && other!=source ? L.T("В этой папке уже есть рецепт с таким именем.") : "";
                }
                catch(InvalidDataException e) {warning.Text=e.Message;}
                warning.Visibility=warning.Text=="" ? Visibility.Collapsed : Visibility.Visible;
                ok.IsEnabled=copy.Name!="" && warning.Text=="" &&
                    (!move || copy.Folder!=source.Folder || copy.Name!=source.Name);
            };
            name.TextChanged+=delegate {validate();}; folder.TextChanged+=delegate {validate();}; validate();
            w.ContentRendered+=delegate {name.Focus();name.SelectAll();};
            return w.ShowDialog()==true ? copy : null;
        }

        void MovePreset(Recipe source)
        {
            if(source==null) return;
            var copy=EditPresetPath(source,true);
            if(copy==null) return;
            if(source==ActiveLocalPreset)
            {
                frameRecipe.Folder=copy.Folder; frameRecipe.Name=copy.Name;
                RememberFrameSettings();
            }
            source.Folder=copy.Folder; source.Name=copy.Name;
            SelectSavedPreset(source); Titles(); Dirty(presets:true);
            if(Flush()) Note(L.F("Рецепт сохранён в «{0}»",source.DisplayPath));
        }
    }
}
