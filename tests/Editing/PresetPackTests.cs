using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace RawDesk
{
    internal static class PresetPackTests
    {
        const string Modern=@"<rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#'>
            <rdf:Description xmlns:crs='http://ns.adobe.com/camera-raw-settings/1.0/' crs:Exposure2012='1.25'/>
            </rdf:RDF>";
        const string Old="s={type='Develop',value={settings={Saturation=-51}}}";

        static void Check(bool success,string detail)
        {
            if(!success) throw new Exception("Preset pack: "+detail);
        }

        static void Write(string path,Action<ZipArchive> fill)
        {
            using(var output=File.Create(path))
            using(var archive=new ZipArchive(output,ZipArchiveMode.Create)) fill(archive);
        }

        static ZipArchiveEntry Entry(ZipArchive zip,string name,string text)
        {
            var entry=zip.CreateEntry(name);
            using(var writer=new StreamWriter(entry.Open(),new UTF8Encoding(false))) writer.Write(text);
            return entry;
        }

        static void Padding(ZipArchive zip,string name,bool extra)
        {
            using(var output=zip.CreateEntry(name,CompressionLevel.Fastest).Open())
            {
                var zero=new byte[65536];
                for(int i=0;i<128;i++) output.Write(zero,0,zero.Length);
                if(extra) output.WriteByte(0);
            }
        }

        static void Reject(string path)
        {
            int calls=0;
            try { PresetPack.Read(path,p=>calls++,(name,e)=>calls++); }
            catch(InvalidDataException)
            {
                Check(calls==0,"partially imported an invalid archive");
                return;
            }
            throw new Exception("Unexpectedly accepted a malformed, empty or oversized preset pack");
        }

        static void Mixed(string path)
        {
            Write(path,zip=>
            {
                Entry(zip,"Bundle/Daytime/Light.XMP",Modern);
                Entry(zip,"Bundle/Daytime/Broken.xmp","<unclosed>");
                Padding(zip,"Bundle/Large.xmp",true);
                Entry(zip,@"Bundle\Portraits\Evening.LRTEMPLATE",Old);
                Entry(zip,"__MACOSX/Daytime/Light.xmp",Modern);
                Entry(zip,"Bundle/.cache/Hidden.xmp",Modern);
                Entry(zip,"Bundle/._Light.xmp",Modern);
                Entry(zip,"Bundle/Sidecar.kadr.xmp",Modern);
                Entry(zip,"../Outside.xmp",Modern);
                Entry(zip,"Bundle/Link.xmp",Modern).ExternalAttributes=unchecked((int)0xa1ff0000);
                Entry(zip,"Bundle/Hidden.xmp",Modern).ExternalAttributes=(int)FileAttributes.Hidden;
                zip.CreateEntry("Folder.xmp/");
                zip.CreateEntry("Bundle/Directory.xmp").ExternalAttributes=(int)FileAttributes.Directory;
                Entry(zip,"Other.zip",Modern);
                Entry(zip,"README.txt","examples");
            });
            byte[] original=File.ReadAllBytes(path);
            var imported=new List<LightroomPreset>();
            var errors=new List<string>();
            PresetPack.Read(path,imported.Add,(name,e)=>errors.Add(name));
            Check(imported.Count==2 && imported[0].Name=="Light" && imported[1].Name=="Evening" &&
                imported[0].Apply(new Adjustments())["Exposure"]==1.25 &&
                imported[1].Apply(new Adjustments())["Saturation"]==-51,"nested presets or fallback names");
            Check(errors.SequenceEqual(new[]{"Broken.xmp","Large.xmp"}),"per-file errors or ignored entries");
            var folder=Path.GetDirectoryName(path);
            Check(Directory.GetFileSystemEntries(folder).Length==1 && File.ReadAllBytes(path).SequenceEqual(original),
                "archive was written or extracted");
        }

        internal static void Run()
        {
            var folder=Directory.CreateDirectory(Path.Combine("build","preset-pack-"+Guid.NewGuid().ToString("N")));
            try
            {
                string path=Path.Combine(folder.FullName,"library.zip");
                Mixed(path);
                File.WriteAllText(path,"not a zip");
                Reject(path);
                Write(path,zip=>{ Entry(zip,"__MACOSX/Private.xmp",Modern); zip.CreateEntry("Nested.zip"); });
                Reject(path);
                Write(path,zip=>
                {
                    Entry(zip,"First.xmp",Modern);
                    for(int i=0;i<2048;i++) zip.CreateEntry(i+".txt");
                });
                Reject(path);
                Write(path,zip=>
                {
                    Entry(zip,"First.xmp",Modern);
                    for(int i=0;i<8;i++) Padding(zip,i+".xmp",false);
                });
                Reject(path);
                Console.WriteLine("Preset packs OK: XMP and legacy folders, service files, errors, byte and entry limits.");
            }
            finally { TestSuite.DeleteTestDirectory(folder.FullName); }
        }
    }
}
