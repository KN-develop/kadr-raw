using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace RawDesk
{
    internal static class CropStore
    {
        static readonly XNamespace Xmp="adobe:ns:meta/", Rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#",
            Kadr="urn:kadrraw:crop/";
        const string Tool="Kadr RAW", Version="1";
        const int Limit=16*1024;
        static string Invalid { get { return L.T("Файл кадрирования повреждён или имеет неподдерживаемый формат."); } }

        const string Extension=".kadr.xmp";
        internal static string PathFor(string rawPath)
        {
            return Path.Combine(Store.Root,"crops",Store.PathKey(rawPath)+Extension);
        }

        static void Validate(Crop c)
        {
            // Positive predicates also reject NaN and infinity.
            if(c==null || !(c.Left>=0 && c.Left<1 && c.Top>=0 && c.Top<1 &&
                c.Width>0 && c.Height>0 && c.Left+c.Width<=1 && c.Top+c.Height<=1 &&
                c.Angle>=-45 && c.Angle<=45 && c.Turns>=0 && c.Turns<=3) ||
                c.Aspect==null || c.Aspect.Length>32)
                throw new InvalidDataException(L.T("Проверьте границы, угол и пропорции кадрирования."));
            try { XmlConvert.VerifyXmlChars(c.Aspect); }
            catch(XmlException e) { throw new InvalidDataException(L.T("Некорректное название пропорций."),e); }
        }

        static XElement Document(FileInfo raw,Crop c)
        {
            var data=new XElement(Rdf+"Description",
                new XAttribute(Rdf+"about",""),new XAttribute(XNamespace.Xmlns+"kadr",Kadr.NamespaceName),
                new XAttribute(Kadr+"Version",Version),
                new XAttribute(Kadr+"RawLength",raw.Length),new XAttribute(Kadr+"RawWriteUtcTicks",raw.LastWriteTimeUtc.Ticks),
                new XAttribute(Kadr+"Left",c.Left),new XAttribute(Kadr+"Top",c.Top),
                new XAttribute(Kadr+"Width",c.Width),new XAttribute(Kadr+"Height",c.Height),
                new XAttribute(Kadr+"Angle",c.Angle),new XAttribute(Kadr+"Turns",c.Turns),
                new XAttribute(Kadr+"FlipX",c.FlipX),new XAttribute(Kadr+"FlipY",c.FlipY),new XAttribute(Kadr+"Aspect",c.Aspect));
            return new XElement(Xmp+"xmpmeta",new XAttribute(XNamespace.Xmlns+"x",Xmp.NamespaceName),
                new XAttribute(Xmp+"xmptk",Tool),new XElement(Rdf+"RDF",new XAttribute(XNamespace.Xmlns+"rdf",Rdf.NamespaceName),data));
        }

        // Only accept the exact Kadr envelope. Unknown properties may belong
        // to another application or a future schema and must not be discarded.
        static XElement Only(XContainer parent,XName name,params XName[] attributes)
        {
            var element=parent.FirstNode as XElement;
            if(element==null || element.Name!=name || element.NextNode!=null ||
                element.Attributes().Count(a=>!a.IsNamespaceDeclaration)!=attributes.Length ||
                attributes.Any(a=>element.Attribute(a)==null)) throw new InvalidDataException(Invalid);
            return element;
        }

        static Crop Parse(FileStream stream,FileInfo raw)
        {
            if(stream.Length>Limit) throw new InvalidDataException(Invalid);
            try
            {
                XDocument doc;
                var settings=new XmlReaderSettings { XmlResolver=null,DtdProcessing=DtdProcessing.Prohibit,
                    IgnoreWhitespace=true,MaxCharactersInDocument=Limit };
                using(var reader=XmlReader.Create(stream,settings)) doc=XDocument.Load(reader);
                var meta=Only(doc,Xmp+"xmpmeta",Xmp+"xmptk");
                var rdf=Only(meta,Rdf+"RDF");
                var data=Only(rdf,Rdf+"Description",Rdf+"about",Kadr+"Version",Kadr+"RawLength",Kadr+"RawWriteUtcTicks",
                    Kadr+"Left",Kadr+"Top",Kadr+"Width",Kadr+"Height",Kadr+"Angle",Kadr+"Turns",Kadr+"FlipX",Kadr+"FlipY",Kadr+"Aspect");
                if(data.FirstNode!=null || (string)meta.Attribute(Xmp+"xmptk")!=Tool ||
                    (string)data.Attribute(Rdf+"about")!="" || (string)data.Attribute(Kadr+"Version")!=Version)
                    throw new InvalidDataException(Invalid);
                if(!raw.Exists || raw.Length!=(long)data.Attribute(Kadr+"RawLength") ||
                    raw.LastWriteTimeUtc.Ticks!=(long)data.Attribute(Kadr+"RawWriteUtcTicks"))
                    throw new InvalidDataException(L.F("Кадрирование относится к другой версии RAF. Проверьте файл {0}.",stream.Name));
                var crop=new Crop {
                    Left=(double)data.Attribute(Kadr+"Left"), Top=(double)data.Attribute(Kadr+"Top"),
                    Width=(double)data.Attribute(Kadr+"Width"), Height=(double)data.Attribute(Kadr+"Height"),
                    Angle=(double)data.Attribute(Kadr+"Angle"), Turns=(int)data.Attribute(Kadr+"Turns"),
                    FlipX=(bool)data.Attribute(Kadr+"FlipX"), FlipY=(bool)data.Attribute(Kadr+"FlipY"),
                    Aspect=(string)data.Attribute(Kadr+"Aspect")
                };
                Validate(crop);
                return crop;
            }
            catch(XmlException e) { throw new InvalidDataException(Invalid,e); }
            catch(FormatException e) { throw new InvalidDataException(Invalid,e); }
            catch(OverflowException e) { throw new InvalidDataException(Invalid,e); }
        }

        internal static Crop Read(string rawPath)
        {
            string path=PathFor(rawPath);
            if(!File.Exists(path))
            {
                path=rawPath+Extension;
                if(!File.Exists(path)) return new Crop();
            }
            // Let Save atomically replace the XMP while a thumbnail reads the previous version.
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
                return Parse(file,new FileInfo(rawPath));
        }

        internal static void Save(string rawPath,Crop crop)
        {
            Validate(crop);
            string path=PathFor(rawPath);
            bool exists=File.Exists(path);
            // An empty crop overrides a legacy sidecar without modifying the photo folder.
            string legacy=rawPath+Extension;
            bool hasLegacy=!exists && File.Exists(legacy);
            if(!exists && !hasLegacy && crop.IsEmpty) return;
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            bool created=false;
            // Keep the source stable while recording its identity. Move never
            // overwrites a file that has appeared since the initial existence test.
            using(var source=File.OpenRead(rawPath))
            try
            {
                var raw=new FileInfo(rawPath);
                if(hasLegacy)
                    using(var old=File.OpenRead(legacy)) Parse(old,raw);
                var doc=Document(raw,crop);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    created=true;
                    var options=new XmlWriterSettings { Encoding=new UTF8Encoding(false),OmitXmlDeclaration=true,Indent=true };
                    using(var writer=XmlWriter.Create(file,options)) doc.Save(writer);
                    file.Flush(true);
                }
                if(exists)
                {
                    if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0) throw new InvalidDataException(Invalid);
                    using(var old=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
                    {
                        Parse(old,raw);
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
