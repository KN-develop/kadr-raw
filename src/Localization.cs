using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Xml.Linq;

namespace RawDesk
{
    // Russian is the source language. Only interface strings go through this
    // catalogue. User names, file paths and camera data are format arguments.
    internal static class L
    {
        static readonly Dictionary<string,string> english = ReadEnglish();
        internal static string Language { get; private set; }
        internal static readonly string SystemLanguage=CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="en" ? "en" : "ru";

        static Dictionary<string,string> ReadEnglish()
        {
            using (var stream=typeof(L).Assembly.GetManifestResourceStream("Languages.en.json"))
            using (var reader=new StreamReader(stream))
                return new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(reader.ReadToEnd());
        }
        internal static void Use(string language)
        {
            Language=language=="en" ? "en" : "ru";
            var culture=CultureInfo.GetCultureInfo(Language=="en" ? "en-US" : "ru-RU");
            Thread.CurrentThread.CurrentUICulture=CultureInfo.DefaultThreadCurrentUICulture=culture;
            Thread.CurrentThread.CurrentCulture=CultureInfo.DefaultThreadCurrentCulture=culture;
        }
        internal static string T(string source)
        {
            string value;
            return Language=="en" && english.TryGetValue(source,out value) ? value : source;
        }
        internal static string F(string source,params object[] values)
        {
            return string.Format(CultureInfo.CurrentCulture,T(source),values);
        }

        // Translate before WPF creates the template instances. This includes
        // menu hints, accessibility names and virtualized filmstrip cards.
        internal static Window LoadWindow()
        {
            using (var stream=typeof(L).Assembly.GetManifestResourceStream("Shell.xaml"))
            {
                var doc=XDocument.Load(stream);
                doc.Root.SetAttributeValue(XNamespace.Xml+"lang",CultureInfo.CurrentUICulture.Name);
                if(Language=="en")
                    foreach(var attribute in doc.Descendants().Attributes())
                    {
                        string name=attribute.Name.LocalName;
                        if(name=="Text" || name=="Content" || name=="ToolTip" || name=="Value" || name=="AutomationProperties.Name")
                            attribute.Value=T(attribute.Value);
                    }
                using(var reader=doc.CreateReader()) return (Window)XamlReader.Load(reader);
            }
        }
    }

    internal sealed partial class Shell
    {
        // Keep the live window, current edit, selection, proof and undo history.
        // Recreate only the controls, including virtualized XAML templates.
        void ChangeLanguage(string language)
        {
            double scroll=Q<ScrollViewer>("OptionsScroll").VerticalOffset;
            int grid=gridMode.SelectedIndex, camera=cameraList.SelectedIndex;
            var selected=SelectedFrames();
            var crop=draft;
            bool line=straighten;
            L.Use(language);
            var view=L.LoadWindow();
            var content=view.Content;
            view.Content=null;
            Win.Language=view.Language;
            Win.Resources=view.Resources;
            NameScope.SetNameScope(Win,NameScope.GetNameScope(view));
            Win.Content=content;
            view.Close();
            draft=null;
            tags.Clear(); metadata.Clear(); placeLabelButtons=null;
            InitializeControls();
            if(State.Camera!=null) cameraList.SelectedIndex=camera;
            if(synced) T("Usb").Text=FujiTransport.SupportedModel+"   ·   USB";
            if(!string.IsNullOrEmpty(State.Folder))
            {
                T("PathTitle").Text=State.Folder;
                T("PathTitle").ToolTip=State.Folder;
            }
            binding=true;
            try { strip.ItemsSource=visible; }
            finally { binding=false; }
            UpdateStripVisibility();
            if(current!=null) SetSelection(index,selected);
            else ShowEmptyViewer();
            Mode(edit,true);
            DisplayInfo();
            RefreshImage();
            if(current!=null && local!=null && local.Image==null && proof==null)
                Display(current,local);
            if(crop!=null)
            {
                OpenCrop();
                draft=crop;
                gridMode.SelectedIndex=grid;
                SetStraighten(line);
                SyncCrop();
            }
            Q<ScrollViewer>("OptionsScroll").ScrollToVerticalOffset(scroll);
        }
    }
}
