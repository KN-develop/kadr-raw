using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Xml;
using System.Xml.Linq;

namespace RawDesk
{
    // A develop preset is a sparse set of instructions. An explicit zero
    // resets a control, while an omitted control keeps the photo's own value.
    internal sealed class LightroomPreset
    {
        static readonly XNamespace Xmp="adobe:ns:meta/",Rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#",
            Crs="http://ns.adobe.com/camera-raw-settings/1.0/",Kadr="urn:kadrraw:photo-preset/1.0/";
        static readonly string[] Curves={"ToneCurvePV2012","ToneCurvePV2012Red","ToneCurvePV2012Green","ToneCurvePV2012Blue"};
        static readonly string[] Colors={"Red","Orange","Yellow","Green","Aqua","Blue","Purple","Magenta"};
        static readonly string[] Local={"PointHue","PointRange","PointShift","PointSat","PointLum","Blur","Focus","Aberration"};
        static readonly Dictionary<string,string> Fields=Mappings();
        static readonly HashSet<string> Metadata=new HashSet<string>(new[]{
            "PresetType","Cluster","UUID","Version","ProcessVersion","Name","ShortName","SortName","Group","Description",
            "Copyright","ContactInfo","HasSettings","RequiresRGBTables","CameraModelRestriction","SupportsAmount","SupportsAmount2",
            "SupportsColor","SupportsMonochrome","SupportsHighDynamicRange","SupportsNormalDynamicRange","SupportsSceneReferred",
            "SupportsOutputReferred","ToneCurveName2012","ToneCurveName","AlreadyApplied","OverrideLookVignette"
        });
        static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
        const int Limit=8*1024*1024;
        readonly Dictionary<string,double> values=new Dictionary<string,double>();
        readonly Point[][] curves=new Point[4][];
        internal string Name;
        internal string[] Skipped=new string[0];

        static Dictionary<string,string> Mappings()
        {
            var fields=new Dictionary<string,string> {
                {"Exposure2012","Exposure"},{"Contrast2012","Contrast"},{"Highlights2012","Highlights"},
                {"Shadows2012","Shadows"},{"Whites2012","Whites"},{"Blacks2012","Blacks"},
                {"IncrementalTemperature","Temperature"},{"IncrementalTint","Tint"},{"Vibrance","Vibrance"},
                {"Saturation","Saturation"},{"Texture","Texture"},{"Clarity2012","Clarity"},{"Dehaze","Dehaze"},
                {"PostCropVignetteAmount","Vignette"},{"GrainAmount","Grain"},{"Sharpness","Sharpen"},
                {"SharpenRadius","Radius"},{"SharpenDetail","Detail"},{"SharpenEdgeMasking","Masking"},
                {"LuminanceSmoothing","LuminanceNoise"},{"ColorNoiseReduction","ColorNoise"},
                {"LensManualDistortionAmount","Distortion"},{"DefringePurpleAmount","PurpleFringe"},
                {"DefringeGreenAmount","GreenFringe"},{"ShadowTint","ShadowTint"},
                {"SplitToningShadowHue","GradeHue0"},{"SplitToningShadowSaturation","GradeSat0"},
                {"ColorGradeShadowLum","GradeLum0"},{"ColorGradeMidtoneHue","GradeHue1"},
                {"ColorGradeMidtoneSat","GradeSat1"},{"ColorGradeMidtoneLum","GradeLum1"},
                {"SplitToningHighlightHue","GradeHue2"},{"SplitToningHighlightSaturation","GradeSat2"},
                {"ColorGradeHighlightLum","GradeLum2"},{"ColorGradeBlending","Blending"},{"SplitToningBalance","Balance"},
                {"ColorGradeGlobalHue","GradeHue3"},{"ColorGradeGlobalSat","GradeSat3"},{"ColorGradeGlobalLum","GradeLum3"}
            };
            foreach(string region in new[]{"Shadows","Darks","Lights","Highlights","ShadowSplit","MidtoneSplit","HighlightSplit"})
                fields.Add("Parametric"+region,"Parametric"+region);
            foreach(string channel in new[]{"Red","Green","Blue"})
                foreach(string suffix in new[]{"Hue","Saturation"}) fields.Add(channel+suffix,channel+suffix);
            for(int i=0;i<Colors.Length;i++)
            {
                fields.Add("HueAdjustment"+Colors[i],"Hue"+i);
                fields.Add("SaturationAdjustment"+Colors[i],"Sat"+i);
                fields.Add("LuminanceAdjustment"+Colors[i],"Lum"+i);
            }
            return fields;
        }

        internal static LightroomPreset Capture(string name,Adjustments edits)
        {
            var preset=new LightroomPreset { Name=Title(name) };
            foreach(var key in Adjustments.Keys) preset.values.Add(key,edits[key]);
            for(int i=0;i<4;i++) preset.curves[i]=(Point[])edits.Curves[i].Clone();
            return preset;
        }

        internal Adjustments Apply(Adjustments original)
        {
            var result=original.Copy();
            foreach(var pair in values) result[pair.Key]=pair.Value;
            for(int i=0;i<4;i++) if(curves[i]!=null) result.Curves[i]=(Point[])curves[i].Clone();
            return result;
        }

        static string Title(string value)
        {
            string name=new string(value.Trim().Where(c=>!char.IsControl(c)).Take(128).ToArray());
            if(name.Length>0 && char.IsHighSurrogate(name[name.Length-1])) name=name.Substring(0,name.Length-1);
            return name.Length==0?"Kadr RAW":name;
        }

        static bool Number(string raw,out double value)
        {
            return double.TryParse(raw,NumberStyles.Float,Invariant,out value) && !double.IsInfinity(value) && !double.IsNaN(value);
        }

        static Point[] ReadCurve(string raw)
        {
            var parts=raw.Split(new[]{',',' ','\r','\n','\t'},StringSplitOptions.RemoveEmptyEntries);
            if(parts.Length<4 || parts.Length>512 || parts.Length%2!=0) return null;
            var points=new List<Point>();
            for(int i=0;i<parts.Length;i+=2)
            {
                double x,y;
                if(!Number(parts[i],out x) || !Number(parts[i+1],out y) || x<0 || x>255 || y<0 || y>255 ||
                    (i>0 && x<=points.Last().X)) return null;
                points.Add(new Point(x,y));
            }
            if(points[0].X>0) points.Insert(0,new Point(0,points[0].Y));
            if(points.Last().X<255) points.Add(new Point(255,points.Last().Y));
            // Fit a dense lookup curve into the editor by removing the
            // interior sample with the least deviation from its neighbours.
            while(points.Count>16)
            {
                int index=1;
                double best=double.MaxValue;
                for(int i=1;i<points.Count-1;i++)
                {
                    Point a=points[i-1],p=points[i],b=points[i+1];
                    double delta=Math.Abs(p.Y-a.Y-(p.X-a.X)*(b.Y-a.Y)/(b.X-a.X));
                    if(delta<best) { best=delta; index=i; }
                }
                points.RemoveAt(index);
            }
            return points.ToArray();
        }

        static void Alias(Dictionary<string,string> fields,string alias,string canonical)
        {
            string value;
            if(!fields.TryGetValue(alias,out value)) return;
            fields.Remove(alias);
            if(!fields.ContainsKey(canonical)) fields.Add(canonical,value);
        }

        static double UnitScale(string key)
        {
            return key=="PurpleFringe" || key=="GreenFringe"?5:1;
        }

        static void ExcludeDisabled(Dictionary<string,string> fields,string flag,params string[] prefixes)
        {
            string value;
            if(!fields.TryGetValue(flag,out value) || !(value=="0" || value.Equals("false",StringComparison.OrdinalIgnoreCase))) return;
            foreach(var name in fields.Keys.Where(k=>prefixes.Any(p=>k.StartsWith(p,StringComparison.Ordinal))).ToArray())
                fields.Remove(name);
        }

        void Decode(Dictionary<string,string> fields,HashSet<string> skipped)
        {
            // Disabled panels can still contain the last slider values.
            ExcludeDisabled(fields,"EnableToneCurve","ToneCurve","Parametric");
            ExcludeDisabled(fields,"EnableDetail","Sharpen","Sharpness","LuminanceSmoothing","LuminanceNoise","ColorNoise");
            ExcludeDisabled(fields,"EnableEffects","Grain","PostCropVignette");
            ExcludeDisabled(fields,"EnableColorAdjustments","HueAdjustment","SaturationAdjustment","LuminanceAdjustment");
            ExcludeDisabled(fields,"EnableSplitToning","ColorGrade","SplitToning");
            ExcludeDisabled(fields,"EnableColorGrading","ColorGrade","SplitToning");
            ExcludeDisabled(fields,"EnableCalibration","RedHue","RedSaturation","GreenHue","GreenSaturation","BlueHue","BlueSaturation","ShadowTint");
            ExcludeDisabled(fields,"EnableLensCorrections","Defringe","Lens","Vignette","AutoLateralCA");
            Alias(fields,"Exposure","Exposure2012");
            Alias(fields,"Contrast","Contrast2012");
            Alias(fields,"Clarity","Clarity2012");
            Alias(fields,"ToneCurve","ToneCurvePV2012");
            foreach(string channel in new[]{"Red","Green","Blue"})
                Alias(fields,"ToneCurve"+channel,"ToneCurvePV2012"+channel);
            Alias(fields,"VignetteAmount","PostCropVignetteAmount");
            Alias(fields,"ColorGradeShadowHue","SplitToningShadowHue");
            Alias(fields,"ColorGradeShadowSat","SplitToningShadowSaturation");
            Alias(fields,"ColorGradeHighlightHue","SplitToningHighlightHue");
            Alias(fields,"ColorGradeHighlightSat","SplitToningHighlightSaturation");
            Alias(fields,"ColorGradeBalance","SplitToningBalance");
            string wb;
            if(fields.TryGetValue("WhiteBalance",out wb))
            {
                if(wb=="As Shot")
                {
                    fields.Remove("Temperature"); fields.Remove("Tint");
                    values["Temperature"]=0; values["Tint"]=0;
                }
                else if(wb!="Custom") skipped.Add("WhiteBalance");
            }
            // Absolute RAW white balance has no camera-independent equivalent
            // on a baked preview. Use an approximate shift around daylight.
            string raw;
            double temp;
            if(!fields.ContainsKey("IncrementalTemperature") && fields.TryGetValue("Temperature",out raw))
            {
                if(Number(raw,out temp) && temp>=1500 && temp<=50000)
                    fields["IncrementalTemperature"]=Math.Round(70*Math.Log(temp/5500,2)).ToString(Invariant);
                else skipped.Add("Temperature");
            }
            fields.Remove("Temperature");
            Alias(fields,"Tint","IncrementalTint");
            // Use the luminance bands before desaturation to approximate
            // Lightroom's black and white mixer on the available RGB image.
            bool monochrome=fields.TryGetValue("ConvertToGrayscale",out raw) &&
                (raw=="1" || raw.Equals("true",StringComparison.OrdinalIgnoreCase));
            if(monochrome)
            {
                fields["Saturation"]="-100";
                foreach(string color in Colors)
                    if(fields.TryGetValue("GrayMixer"+color,out raw)) fields["LuminanceAdjustment"+color]=raw;
            }
            foreach(var pair in fields)
            {
                string name=pair.Key,key;
                if(Metadata.Contains(name) || name=="WhiteBalance" || name=="ConvertToGrayscale" ||
                    name.StartsWith("GrayMixer",StringComparison.Ordinal)) continue;
                int channel=Array.IndexOf(Curves,name);
                if(channel>=0)
                {
                    curves[channel]=ReadCurve(pair.Value);
                    if(curves[channel]==null) skipped.Add(name);
                    continue;
                }
                if(Fields.TryGetValue(name,out key))
                {
                    double number;
                    if(!Number(pair.Value,out number)) { skipped.Add(name); continue; }
                    values[key]=Math.Max(Adjustments.Min(key),Math.Min(Adjustments.Max(key),number*UnitScale(key)));
                    continue;
                }
                if(name.StartsWith("Enable",StringComparison.Ordinal) && (pair.Value=="1" || pair.Value.Equals("true",StringComparison.OrdinalIgnoreCase))) continue;
                if(pair.Value!="" && pair.Value!="0" && !pair.Value.Equals("false",StringComparison.OrdinalIgnoreCase)) skipped.Add(name);
            }
            if(!fields.Keys.Any(k=>k.StartsWith("ColorGrade",StringComparison.Ordinal)) &&
                (values.ContainsKey("GradeSat0") || values.ContainsKey("GradeSat2"))) values["Blending"]=100;
            if(values.Count==0 && curves.All(p=>p==null)) throw new InvalidDataException(L.T("В пресете нет поддерживаемых настроек."));
            Skipped=skipped.OrderBy(k=>k,StringComparer.Ordinal).ToArray();
        }

        static string PropertyValue(XElement node)
        {
            var sequence=node.Element(Rdf+"Seq");
            if(sequence!=null) return string.Join(", ",sequence.Elements(Rdf+"li").Select(i=>i.Value));
            var alt=node.Element(Rdf+"Alt");
            if(alt==null) return node.HasElements?"{}":node.Value;
            var labels=alt.Elements(Rdf+"li");
            var item=labels.FirstOrDefault(e=>(string)e.Attribute(XNamespace.Xml+"lang")=="x-default")??labels.FirstOrDefault();
            return item==null?"":item.Value;
        }

        static void Property(Dictionary<string,string> fields,string name,string value)
        {
            if(fields.ContainsKey(name) || fields.Count>=1024 || name.Length>128) throw new InvalidDataException();
            fields.Add(name,value.Trim());
        }

        internal static LightroomPreset Read(string path)
        {
            using(var file=File.OpenRead(path)) return Read(file,path);
        }

        internal static LightroomPreset Read(Stream file,string path,bool requirePreset=false)
        {
            if(file.Length>Limit) throw new InvalidDataException(L.T("Слишком большой файл пресета."));
            string name=Path.GetFileNameWithoutExtension(path);
            var result=new LightroomPreset();
            var skipped=new HashSet<string>();
            var fields=new Dictionary<string,string>();
            if(Path.GetExtension(path).Equals(".lrtemplate",StringComparison.OrdinalIgnoreCase))
            {
                using(var reader=new StreamReader(file,Encoding.UTF8,true,4096,true)) fields=LegacyPreset.Read(reader.ReadToEnd());
            }
            else
            {
                var options=new XmlReaderSettings { XmlResolver=null,DtdProcessing=DtdProcessing.Prohibit,
                    MaxCharactersInDocument=Limit,IgnoreWhitespace=true };
                XDocument doc;
                try { using(var reader=XmlReader.Create(file,options)) doc=XDocument.Load(reader); }
                catch(XmlException e) { throw new InvalidDataException(L.T("Не удалось прочитать XMP."),e); }
                var root=doc.Root;
                var rdf=root.Name==Rdf+"RDF"?root:root.Element(Rdf+"RDF");
                if(rdf==null) throw new InvalidDataException();
                bool monochromeLook=false;
                // A nested Look, mask or profile can have its own description.
                // Never treat its values as top-level global adjustments.
                foreach(var item in rdf.Elements(Rdf+"Description"))
                {
                    foreach(var a in item.Attributes().Where(a=>a.Name.Namespace==Crs))
                        Property(fields,a.Name.LocalName,a.Value);
                    foreach(var e in item.Elements().Where(e=>e.Name.Namespace==Crs))
                        Property(fields,e.Name.LocalName,PropertyValue(e));
                    var look=item.Elements(Crs+"Look").Elements(Rdf+"Description").FirstOrDefault();
                    if(look!=null && ((string)look.Attribute(Crs+"Name")??"").StartsWith("B&W ",StringComparison.Ordinal))
                        monochromeLook=true;
                    foreach(var key in Local)
                    {
                        double value;
                        var setting=item.Attribute(Kadr+key);
                        if(setting==null) continue;
                        if(!Number(setting.Value,out value) || value<Adjustments.Min(key) || value>Adjustments.Max(key))
                            throw new InvalidDataException();
                        result.values[key]=value;
                    }
                    var ignored=item.Attribute(Kadr+"Skipped");
                    if(ignored!=null && ignored.Value.Length<=16384) skipped.UnionWith(ignored.Value.Split(' ').Take(128));
                }
                if(monochromeLook && !fields.ContainsKey("ConvertToGrayscale")) fields.Add("ConvertToGrayscale","True");
            }
            string title,type;
            if(fields.TryGetValue("PresetType",out type)?type!="Normal":requirePreset)
                throw new InvalidDataException(L.T("Выберите пресет обработки Lightroom."));
            if(fields.TryGetValue("Name",out title) && !string.IsNullOrWhiteSpace(title)) name=title;
            result.Name=Title(name);
            result.Decode(fields,skipped);
            return result;
        }

        XElement Document()
        {
            var item=new XElement(Rdf+"Description",new XAttribute(Rdf+"about",""),
                new XAttribute(XNamespace.Xmlns+"crs",Crs.NamespaceName),new XAttribute(XNamespace.Xmlns+"kadr",Kadr.NamespaceName),
                new XAttribute(Crs+"PresetType","Normal"),new XAttribute(Crs+"UUID",Guid.NewGuid().ToString("N").ToUpperInvariant()),
                new XAttribute(Crs+"Version","15.0"),new XAttribute(Crs+"ProcessVersion","11.0"),
                new XAttribute(Crs+"HasSettings","True"),new XAttribute(Crs+"SupportsAmount","False"));
            foreach(string support in new[]{"Color","Monochrome","HighDynamicRange","NormalDynamicRange","SceneReferred","OutputReferred"})
                item.Add(new XAttribute(Crs+("Supports"+support),"True"));
            if(values.ContainsKey("Temperature") && values.ContainsKey("Tint"))
                item.Add(new XAttribute(Crs+"WhiteBalance",values["Temperature"]==0 && values["Tint"]==0?"As Shot":"Custom"));
            foreach(var field in Fields)
            {
                double value;
                if(values.TryGetValue(field.Value,out value))
                    item.Add(new XAttribute(Crs+field.Key,(value/UnitScale(field.Value)).ToString("0.####",Invariant)));
            }
            foreach(string key in Local) if(values.ContainsKey(key)) item.Add(new XAttribute(Kadr+key,values[key]));
            if(Skipped.Length>0) item.Add(new XAttribute(Kadr+"Skipped",string.Join(" ",Skipped.Take(128))));
            if(curves.Any(p=>p!=null)) item.Add(new XAttribute(Crs+"ToneCurveName2012","Custom"));
            item.Add(new XElement(Crs+"Name",new XElement(Rdf+"Alt",new XElement(Rdf+"li",
                new XAttribute(XNamespace.Xml+"lang","x-default"),Name))));
            for(int i=0;i<curves.Length;i++)
            {
                if(curves[i]==null) continue;
                var seq=new XElement(Rdf+"Seq",curves[i].Select(p=>new XElement(Rdf+"li",
                    p.X.ToString(Invariant)+", "+p.Y.ToString(Invariant))));
                item.Add(new XElement(Crs+Curves[i],seq));
            }
            return new XElement(Xmp+"xmpmeta",new XAttribute(XNamespace.Xmlns+"x",Xmp.NamespaceName),
                new XElement(Rdf+"RDF",new XAttribute(XNamespace.Xmlns+"rdf",Rdf.NamespaceName),item));
        }

        internal void Save(string path,bool overwrite=false)
        {
            if(!Path.GetExtension(path).Equals(".xmp",StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".kadr.xmp",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(L.T("Выберите имя с расширением .xmp для пресета."));
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            bool created=false;
            try
            {
                var document=Document();
                using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    created=true;
                    using(var writer=XmlWriter.Create(output,new XmlWriterSettings { Encoding=new UTF8Encoding(false),
                        Indent=true,OmitXmlDeclaration=true })) document.Save(writer);
                    output.Flush(true);
                }
                // Lightroom stores original photo metadata in XMP files too.
                // Only replace an existing, recognisable develop preset.
                if(overwrite && File.Exists(path))
                {
                    using(var prior=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
                    {
                        try
                        {
                            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0) throw new InvalidDataException();
                            Read(prior,path,true);
                        }
                        catch(InvalidDataException e)
                        {
                            throw new InvalidDataException(L.T("Этот XMP не распознан как пресет. Выберите другое имя, чтобы сохранить исходный файл."),e);
                        }
                        File.Replace(temp,path,null,true);
                    }
                }
                else File.Move(temp,path);
                created=false;
            }
            finally { if(created) File.Delete(temp); }
        }
    }
}
