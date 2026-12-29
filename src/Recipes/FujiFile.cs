using System;
using System.IO;
using System.Xml;
using System.Xml.Linq;
using System.Globalization;
using System.Text.RegularExpressions;

namespace RawDesk
{
    // FP1 contains one active white balance and one shift. Never infer the other 13.
    internal static class FujiFile
    {
        static readonly string[] Films = { "Provia", "Velvia", "Astia", "NEGAhi", "NEGAStd", "BW", "BYe", "BR", "BG", "Sepia",
            "Classic", "Acros", "AcrosYe", "AcrosR", "AcrosG", "Eterna", "ClassicNEGA", "BleachBypass" };
        static readonly string[] Modes = { "Auto","Auto_White","Auto_Ambience","Daylight","Shade","FLight1","FLight2","FLight3",
            "Incand","UWater","Temperature","Custom1","Custom2","Custom3" };
        static string Text(XElement g, string key) { return ((string)g.Element(key) ?? "").Trim(); }
        static int Value(XElement g, string key, int fallback = Recipe.Shot, int scale = 1)
        {
            string s = Text(g,key);
            if (s == "") return fallback;
            decimal d;
            if (decimal.TryParse(s.TrimEnd('K').Replace(',','.'),NumberStyles.Number,CultureInfo.InvariantCulture,out d)
                && d*scale == decimal.Truncate(d*scale)) return checked((int)(d*scale));
            throw new InvalidDataException(L.F("Недопустимое значение FP1 для {0} — «{1}».",key,s));
        }
        static int Index(XElement g, string key, params string[] list)
        {
            string s = Text(g,key);
            if (s == "") return Recipe.Shot;
            int idx = Array.FindIndex(list, x => string.Equals(s,x,StringComparison.OrdinalIgnoreCase));
            if (idx == -1) throw new InvalidDataException(L.F("Значение FP1 для {0} не поддерживается — «{1}».",key,s));
            return idx;
        }
        static int Bias(string s)
        {
            if (s == "") return Recipe.Shot;
            var match = Regex.Match(s,@"^([MP+\-]?)([0-9])(?:[P.,]([0-9]{1,2}))?$");
            if (!match.Success) throw new InvalidDataException(L.F("Недопустимое значение FP1 для {0} — «{1}».","ExposureBias",s));
            double f = double.Parse(match.Groups[2].Value+"."+match.Groups[3].Value,CultureInfo.InvariantCulture);
            return (int)Math.Round(f*3) * (s.StartsWith("M") || s.StartsWith("-") ? -1 : 1);
        }

        public static Recipe Read(string path)
        {
            XDocument doc;
            using (var rd = XmlReader.Create(path, new XmlReaderSettings { XmlResolver=null,
                DtdProcessing=DtdProcessing.Prohibit, MaxCharactersInDocument=512*1024 })) doc=XDocument.Load(rd);
            var g = doc.Root == null ? null : doc.Root.Element("PropertyGroup");
            if (g == null || doc.Root.Name != "ConversionProfile")
                throw new InvalidDataException(L.T("Файл не содержит ConversionProfile."));
            var r = new Recipe { Name = ((string)g.Attribute("label") ?? "").Trim() };
            if (r.Name == "") r.Name=Path.GetFileNameWithoutExtension(path);
            int film = Index(g,"FilmSimulation",Films);
            if (film >= 0) r.Film = film + 1;
            if (Text(g,"WBShootCond") != "ON")
            {
                int wb=Index(g,"WhiteBalance",Modes);
                if (wb>=0)
                {
                    r.WB=Recipe.Modes[wb];
                    r.Red=Value(g,"WBShiftR",0);
                    r.Blue=Value(g,"WBShiftB",0);
                }
            }
            int temp = Value(g,"WBColorTemp",0);
            if (temp>0) r.Kelvin=temp;
            r.Exposure=Bias(Text(g,"ExposureBias"));
            if (!Text(g,"DynamicRange").Equals("Auto",StringComparison.OrdinalIgnoreCase))
                r.DynamicRange=Value(g,"DynamicRange");
            // Prefer the explicit manual curve to an ambiguous D-Range Priority mode.
            r.WideDR=0;
            r.Highlights=Value(g,"HighlightTone",Recipe.Shot,2);
            r.Shadows=Value(g,"ShadowTone",Recipe.Shot,2);
            r.Color=Value(g,"Color");
            r.Sharpness=Value(g,"Sharpness");
            r.Noise=Value(g,"NoisReduction");
            r.Clarity=Value(g,"Clarity");
            r.MonoWC=Value(g,"BlackImageTone");
            r.MonoMG=Value(g,"MonochromaticColor_RG");
            r.Grain=Index(g,"GrainEffect","OFF","WEAK","STRONG");
            r.GrainSize=Index(g,"GrainEffectSize","SMALL","LARGE");
            r.Chrome=Index(g,"ChromeEffect","OFF","WEAK","STRONG");
            r.ChromeBlue=Index(g,"ColorChromeBlue","OFF","WEAK","STRONG");
            r.LensModulation=Index(g,"LensModulationOpt","OFF","ON");
            r.Check();
            return r;
        }
    }
}
