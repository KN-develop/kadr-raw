using System;
using System.IO;

namespace RawDesk
{
    internal static class LegacyPresetTests
    {
        static void Check(bool valid,string reason)
        {
            if(!valid) throw new Exception("Legacy preset: "+reason);
        }

        static string Preset(string settings)
        {
            return "t = { value = { settings = { "+settings+" } } }";
        }

        static void Reject(string text)
        {
            try { LegacyPreset.Read(text); }
            catch(InvalidDataException) { return; }
            throw new Exception("Invalid legacy preset accepted: "+text.Substring(0,Math.Min(120,text.Length)));
        }

        internal static void Run()
        {
            string data="\ufeff-- develop preset\r\ns = {\n"+
                "title = 'My \\'portrait\\' -- { }', type=\"Develop\", version = 0,\n"+
                "--[=[ value = { settings = { Exposure2012=5 } } ]=]\n"+
                "value = { uuid = 'example', settings = {\n"+
                "Exposure2012 = -1.25, SharpenRadius = 9e-1, ConvertToGrayscale = false,\n"+
                "['EnableDetail'] = true; CameraProfile = \"a \\\"profile\\\" \\\\ b\",\n"+
                "ToneCurvePV2012 = { 0, 0, -- middle\n128, 150, 255, 255, },\n"+
                "ToneCurvePV2012Red = {0, 5, 255, 246},\n"+
                "ToneCurvePV2012Green = {0, 0, 255, 255}, ToneCurvePV2012Blue = {0, 1, 255, 254},\n"+
                "GradientBasedCorrections = { { LocalExposure2012 = 2, CorrectionMasks = { { What='Gradient' } } } },\n"+
                "FutureOption = 'unknown', }, }, }; -- ignored tail";
            var map=LegacyPreset.Read(data);
            Check(map.Count==12 && map["Name"]=="My 'portrait' -- { }" &&
                map["Exposure2012"]=="-1.25" && map["SharpenRadius"]=="9e-1" &&
                map["ConvertToGrayscale"]=="false" && map["EnableDetail"]=="true" &&
                map["CameraProfile"]=="a \"profile\" \\ b","scalars or metadata leakage");
            Check(map["ToneCurvePV2012"]=="0, 0, 128, 150, 255, 255" &&
                map["ToneCurvePV2012Blue"]=="0, 1, 255, 254" && map["ToneCurvePV2012Red"]=="0, 5, 255, 246" &&
                map["ToneCurvePV2012Green"]=="0, 0, 255, 255","curve coordinates");
            Check(map.ContainsKey("GradientBasedCorrections") && map["FutureOption"]=="unknown" &&
                !map.ContainsKey("LocalExposure2012"),"unsupported settings were lost or applied globally");
            Check(LegacyPreset.Read(Preset("Contrast = -5, ToneCurve={0,0,255,255}"))["Contrast"]=="-5",
                "older process version");
            Check(LegacyPreset.Read("s={value={settings={Name='inside',Contrast=3}},title='outer'}")["Name"]=="inside",
                "replaced explicit preset name with title");

            foreach(string text in new[]{null,"","-- only a comment","t={ settings={Clarity=1} }",
                "t={ type='Export', value={settings={Saturation=1}} }","t={value={settings=3}}","s={title='empty'}",
                "t={value={settings={Hue=1},settings={Hue=2}}}",Preset(""),Preset("Exposure=1")+"\0",
                "return "+Preset("Contrast=1"),Preset("Contrast=1")+"; print(0)",
                "t={ title=getTitle(),value={settings={Contrast=1}} }","--[[ "+Preset("Contrast=1"),
                Preset("Contrast=1, Future="+new string('{',64)+new string('}',64))}) Reject(text);
            foreach(string field in new[]{"Exposure=1, Exposure=-1","Exposure=1, ['Exposure']=2","Contrast=0/0",
                "Saturation=1e9999","Exposure=NaN","Color=2+3","Sharpness=fn()","Exposure=1, Mystery={fn()}",
                "Unknown={a=function() return 2 end}","ToneCurvePV2012={0,1,255}","ToneCurvePV2012Blue={0,2,'a',5}",
                "ToneCurvePV2012=makeCurve()","Temperature=1.2.3","Saturation=true Contrast=5","A='unterminated"})
                Reject(Preset(field));
            Console.WriteLine("Legacy develop presets OK: scalars, tone curves, nested settings and invalid input.");
        }
    }
}
