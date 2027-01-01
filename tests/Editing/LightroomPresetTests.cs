using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Xml.Linq;
using Path=System.IO.Path;

namespace RawDesk
{
    internal static class LightroomPresetTests
    {
        // Independent, partial fixtures. An explicit zero must override an
        // existing adjustment, whereas an omitted property must preserve it.
        const string Xmp=@"<x:xmpmeta xmlns:x='adobe:ns:meta/'>
  <rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#'>
    <rdf:Description rdf:about='' xmlns:crs='http://ns.adobe.com/camera-raw-settings/1.0/'
      crs:PresetType='Normal' crs:Exposure2012='+0.65' crs:Contrast2012='0'
      crs:TextureFoo='12' crs:CropLeft='0.5' crs:PerspectiveVertical='-20'>
      <crs:Name><rdf:Alt><rdf:li xml:lang='x-default'>Тёплый свет</rdf:li></rdf:Alt></crs:Name>
      <crs:HueAdjustmentBlue>+24</crs:HueAdjustmentBlue>
      <crs:Look><rdf:Description crs:Exposure2012='-3'/></crs:Look>
      <crs:ToneCurvePV2012Red><rdf:Seq>
        <rdf:li>0, 0</rdf:li><rdf:li>95, 119</rdf:li><rdf:li>255, 255</rdf:li>
      </rdf:Seq></crs:ToneCurvePV2012Red>
    </rdf:Description>
  </rdf:RDF>
</x:xmpmeta>";
        const string Legacy=@"t = {
  title = ""Evening"", type = ""Develop"",
  value = { settings = {
    Exposure2012 = -1.25, Highlights2012 = -15, ToneCurvePV2012 = { 0, 3, 255, 241, },
  }, },
}";

        static void Check(bool success,string detail)
        {
            if(!success) throw new Exception("Lightroom presets: "+detail);
        }

        static void Press(Shell shell,string name)
        {
            var button=shell.Q<Button>(name);
            Check(button!=null && button.IsEnabled && button.IsVisible,"Unavailable "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            shell.Win.UpdateLayout();
        }

        static void CheckFiles(string modern,string legacy,string invalid)
        {
            var original=new Adjustments();
            original["Contrast"]=17;
            original["Saturation"]=-33;
            original.Curves[3]=new[]{new Point(0,7),new Point(255,251)};
            var preset=LightroomPreset.Read(modern);
            var result=preset.Apply(original);
            Check(preset.Name=="Тёплый свет" && preset.Skipped.Contains("TextureFoo"),"Name or skipped XMP field");
            Check(result["Exposure"]==.65 && result["Contrast"]==0 && result["Hue5"]==24 &&
                result["Texture"]==0 && result["Saturation"]==-33,"Partial XMP, decimal point or explicit zero");
            Check(result.Curves[1].Length==3 && result.Curves[1][1]==new Point(95,119) &&
                result.Curves[3].SequenceEqual(original.Curves[3]) && original["Contrast"]==17 &&
                !original.CurveChanged(1),"Merging a curve changed the source or a different channel");
            CheckDisabledSections(Path.ChangeExtension(modern,"disabled.xmp"));
            string bw=Path.ChangeExtension(modern,"bw.xmp");
            File.WriteAllText(bw,Xmp.Replace("crs:TextureFoo='12'",@"crs:GrayMixerBlue='+36'
                crs:ParametricLights='-15' crs:ColorGradeGlobalHue='120' crs:ColorGradeGlobalSat='21'")
                .Replace("crs:Exposure2012='-3'","crs:Name='B&amp;W 01'").Replace("ToneCurvePV2012Red","ToneCurveRed"));
            var mono=LightroomPreset.Read(bw).Apply(original);
            Check(mono["Saturation"]==-100 && mono["Lum5"]==36 && mono["ParametricLights"]==-15 &&
                mono.CurveChanged(1) && mono["GradeHue3"]==120 && mono["GradeSat3"]==21,"Monochrome or global color grading");
            var old=LightroomPreset.Read(legacy).Apply(new Adjustments());
            Check(old["Exposure"]==-1.25 && old["Highlights"]==-15 && old.Curves[0][1].Y==241,
                "Legacy settings or point curve");
            foreach(var text in new[]{"<x>", "<!DOCTYPE x [<!ENTITY name 'test'>]>"+Xmp,
                Xmp.Replace("crs:HueAdjustmentBlue","crs:Exposure2012"),Xmp.Replace("PresetType='Normal'","PresetType='Look'")})
            {
                File.WriteAllText(invalid,text);
                try { LightroomPreset.Read(invalid); }
                catch(InvalidDataException) { continue; }
                throw new Exception("Accepted invalid XMP or a profile as a develop preset");
            }

            var all=new Adjustments();
            foreach(string key in Adjustments.Keys) all[key]=Adjustments.Max(key)*.75;
            for(int c=0;c<all.Curves.Length;c++)
                all.Curves[c]=new[]{new Point(0,c),new Point(121,132+c),new Point(255,255)};
            string path=Path.Combine(Path.GetDirectoryName(modern),"all.xmp");
            LightroomPreset.Capture("Полный & RGB",all).Save(path);
            var saved=LightroomPreset.Read(path);
            Check(saved.Name=="Полный & RGB" && saved.Apply(new Adjustments()).Same(all),
                "Incomplete preset mapping, escaping or unit conversion");
            CheckOverwrite(path,saved);
        }

        static void CheckDisabledSections(string path)
        {
            File.WriteAllText(path,Xmp.Replace("crs:PresetType='Normal'",@"crs:PresetType='Normal'
              crs:EnableToneCurve='False' crs:EnableDetail='false' crs:Sharpness='99'
              crs:WhiteBalance='As Shot' crs:Temperature='3200' crs:Tint='+15'"));
            var original=new Adjustments();
            original["Exposure"]=-1.5;
            original["Sharpen"]=42;
            original["Temperature"]=10;
            original["Tint"]=-6;
            var curve=new[]{new Point(0,7),new Point(143,161),new Point(255,251)};
            original.Curves[1]=(Point[])curve.Clone();
            var result=LightroomPreset.Read(path).Apply(original);
            Check(result["Exposure"]==.65 && result["Sharpen"]==42 && result.Curves[1].SequenceEqual(curve),
                "Disabled sections replaced existing values or suppressed an enabled adjustment");
            Check(result["Temperature"]==0 && result["Tint"]==0,
                "As Shot ignored in favor of stale temperature and tint");
        }

        static void CheckOverwrite(string path,LightroomPreset saved)
        {
            var replacement=new Adjustments();
            replacement["Exposure"]=-.35;
            LightroomPreset.Capture("Replacement",replacement).Save(path,true);
            var reloaded=LightroomPreset.Read(path);
            Check(reloaded.Name=="Replacement" && reloaded.Apply(new Adjustments()).Same(replacement),
                "Cannot replace a previously exported Lightroom preset");
            // A photo sidecar can contain valid adjustments. The presence
            // of Camera Raw settings alone must never authorize replacement.
            foreach(var item in new[]{
                new { Path=Path.ChangeExtension(path,"kadr.xmp"),Text="existing draft" },
                new { Path=path,Text="<unrelated/>" },
                new { Path=path,Text=Xmp.Replace("crs:PresetType='Normal'","") },
                new { Path=path,Text=Xmp.Replace("PresetType='Normal'","PresetType='Look'") }})
            {
                File.WriteAllText(item.Path,item.Text);
                bool refused=false;
                try { saved.Save(item.Path,true); }
                catch(InvalidDataException) { refused=true; }
                Check(refused && File.ReadAllText(item.Path)==item.Text,"Overwrote XMP that is not a develop preset");
            }
        }

        static void CheckExport(string path,Adjustments expected)
        {
            // Also verify the actual Adobe namespace and RDF sequence, so a
            // Kadr-only round trip cannot conceal an incompatible writer.
            XNamespace crs="http://ns.adobe.com/camera-raw-settings/1.0/";
            XNamespace rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#";
            var doc=XDocument.Load(path);
            var description=doc.Descendants(rdf+"Description").First();
            var exposure=(string)description.Attribute(crs+"Exposure2012")??(string)description.Element(crs+"Exposure2012");
            Check(exposure!=null && exposure.Contains("0.65") &&
                doc.Descendants(crs+"ToneCurvePV2012Red").Elements(rdf+"Seq").Elements(rdf+"li").Count()==3,
                "Exported Camera Raw fields");
            Check(!doc.Descendants().Attributes(crs+"CropLeft").Any() && !doc.Descendants(crs+"CropLeft").Any(),
                "Leaked crop into preset");
            Check(LightroomPreset.Read(path).Apply(new Adjustments()).Same(expected),
                "Round trip lost adjustments or Kadr-specific options");
        }

        static void Workflow(Shell shell,string root,string modern,string legacy)
        {
            string dir=Directory.CreateDirectory(Path.Combine(root,"roll")).FullName;
            string rawPath=Path.Combine(dir,"First.RAF"),jpegPath=Path.Combine(dir,"Second.JPG");
            var jpeg=PreviewTests.Jpeg(1);
            var raw=PreviewTests.Raf(jpeg);
            File.WriteAllBytes(rawPath,raw);
            File.WriteAllBytes(jpegPath,jpeg);
            var crop=new Crop { Left=.125,Width=.75 };
            crop.Perspective.Vertical=8;
            crop.Edits["Contrast"]=17;
            crop.Edits["Saturation"]=-33;
            crop.Edits["Blur"]=25;
            crop.Edits["Aberration"]=-5;
            crop.Edits["PointHue"]=35;
            crop.Edits["PointShift"]=-10;
            CropStore.Save(rawPath,crop);
            var picture=shell.Q<Image>("Picture");
            var strip=shell.Q<ListBox>("Strip");
            Press(shell,"Editing");
            shell.OpenFolder(dir,"First.RAF");
            TestSuite.Wait(()=>strip.Items.Count==2 && picture.Source!=null && ((BitmapSource)picture.Source).PixelWidth==72,
                "Cropped RAF in editor");
            var before=picture.Source;
            Press(shell,"EditPresets");
            foreach(string name in new[]{"ImportEditPresets","ExportEditPreset"})
                Check(shell.Q<Button>(name).IsVisible && shell.Q<Button>(name).IsEnabled,"Preset panel "+name);
            var import=shell.ImportEditPresets(new[]{modern,Path.Combine(root,"invalid.xmp"),legacy});
            TestSuite.Wait(()=>import.IsCompleted,"Importing Lightroom presets");
            Check(import.Result==2,"Mixed import aborted at an invalid preset");
            string library=Path.Combine(Store.Root,"photo-presets");
            var stored=Directory.GetFiles(library,"*.xmp");
            Check(stored.Length==2 && shell.State.Presets.Count==0 && !shell.Q<Button>("UndoAdjustment").IsEnabled &&
                shell.Q<Slider>("EditContrast").Value==17,"Import changed photo or recipe library");
            var local=stored.Single(p=>LightroomPreset.Read(p).Name=="Тёплый свет");
            Check(LightroomPreset.Read(local).Skipped.Contains("TextureFoo"),"Library lost skipped fields");
            shell.ApplyEditPreset(local);
            TestSuite.Wait(()=>picture.Source!=before,"Preset preview");
            Check(shell.Q<Slider>("EditExposure").Value==.65 && shell.Q<Slider>("EditContrast").Value==0 &&
                shell.Q<Slider>("EditHue5").Value==24 && shell.Q<Slider>("EditSaturation").Value==-33 &&
                shell.Q<Ellipse>("ToolMixerMark").IsVisible && shell.Q<Ellipse>("ToolCurvesMark").IsVisible,
                "Imported values or tool indicators");
            Press(shell,"UndoAdjustment");
            Check(shell.Q<Slider>("EditContrast").Value==17 && shell.Q<Slider>("EditHue5").Value==0 &&
                !shell.Q<Ellipse>("ToolCurvesMark").IsVisible && !shell.Q<Button>("UndoAdjustment").IsEnabled,
                "Preset did not undo as one step");
            Press(shell,"RedoAdjustment");
            string exported=Path.Combine(root,"Свет & цвет.xmp");
            shell.ExportEditPreset(exported);
            var expected=LightroomPreset.Read(modern).Apply(crop.Edits);
            CheckExport(exported,expected);
            var nameField=shell.Q<TextBox>("EditPresetName");
            nameField.Text="Тёплый свет";
            Press(shell,"CreateEditPreset");
            var added=Directory.GetFiles(library,"*.xmp").Except(stored).Single();
            var duplicate=LightroomPreset.Read(added);
            Check(nameField.Text=="" && duplicate.Name!="Тёплый свет" && duplicate.Apply(new Adjustments()).Same(expected)
                && LightroomPreset.Read(local).Name=="Тёплый свет","Saving a matching title replaced an imported preset");
            TestSuite.Capture(shell,"editing-presets");

            var second=strip.Items.Cast<Frame>().Single(f=>f.IsJpeg);
            shell.SelectCard(strip.Items.IndexOf(second),ModifierKeys.None);
            TestSuite.Wait(()=>second.IsCurrent && picture.Source!=null,"Second preset target");
            Check(!shell.Q<Button>("ExportEditPreset").IsEnabled,"Export enabled for an unedited photo");
            var saved=CropStore.Read(rawPath);
            Check(saved.Left==.125 && saved.Width==.75 && saved.Perspective.Vertical==8 &&
                saved.Edits.Same(expected) && CropStore.Read(second).IsEmpty,"Preset altered geometry or another photo");
            shell.ApplyEditPreset(stored.Single(p=>p!=local));
            Check(shell.Q<Slider>("EditExposure").Value==-1.25 && shell.Q<Slider>("EditHighlights").Value==-15,
                "Legacy import did not produce a usable XMP");
            Press(shell,"UndoAdjustment");
            shell.ApplyEditPreset(exported);
            Press(shell,"Cull");
            saved=CropStore.Read(second);
            Check(!saved.HasFraming && saved.Perspective.IsDefault && saved.Edits.Same(expected),
                "Exported preset did not transfer to a JPEG independently of the RAF geometry");
            Check(File.ReadAllBytes(rawPath).SequenceEqual(raw) && File.ReadAllBytes(jpegPath).SequenceEqual(jpeg) &&
                File.ReadAllText(modern)==Xmp && File.ReadAllText(legacy)==Legacy,"Modified source files");
        }

        internal static void Run()
        {
            string previous=Store.Root;
            string root=Directory.CreateDirectory(Path.Combine("build","lr-presets-"+Guid.NewGuid().ToString("N"))).FullName;
            Shell shell=null;
            bool usb=false;
            try
            {
                Store.Root=Path.Combine(root,"data");
                string modern=Path.Combine(root,"partial.xmp"),legacy=Path.Combine(root,"old.lrtemplate");
                File.WriteAllText(modern,Xmp);
                File.WriteAllText(legacy,Legacy);
                CheckFiles(modern,legacy,Path.Combine(root,"invalid.xmp"));
                shell=new Shell(new Workspace { CheckRafOnOpen=false,ExperimentalFeatures=true },delegate { usb=true; throw new Exception("Unexpected USB"); });
                var win=shell.Win;
                win.ShowActivated=false; win.ShowInTaskbar=false;
                win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
                win.WindowState=WindowState.Normal; win.Width=1360; win.Height=920;
                win.Show();
                Workflow(shell,root,modern,legacy);
                Check(!usb,"Preset operation contacted the camera");
                Console.WriteLine("Lightroom presets OK: import, library, partial edits, undo, XMP export and reuse.");
            }
            finally
            {
                if(shell!=null) { shell.Win.Close(); TestSuite.Pump(100); }
                Store.Root=previous;
                TestSuite.DeleteTestDirectory(root);
            }
        }
    }
}
