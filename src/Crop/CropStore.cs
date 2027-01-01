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
        const string Tool="Kadr RAW", CropVersion="1", PerspectiveVersion="2", EditVersion="3";
        const int Limit=16*1024;
        static string Invalid { get { return L.T("Файл правок повреждён или имеет неподдерживаемый формат."); } }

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
                c.Aspect==null || c.Aspect.Length>32 || c.Perspective==null || !c.Perspective.Valid || c.Edits==null)
                throw new InvalidDataException(L.T("Проверьте границы, угол и пропорции кадрирования."));
            try { XmlConvert.VerifyXmlChars(c.Aspect); }
            catch(XmlException e) { throw new InvalidDataException(L.T("Некорректное название пропорций."),e); }
        }

        static XElement PerspectiveData(Perspective p)
        {
            // XML's double conversion is culture-independent and round-trips the
            // solved coefficients. An RDF sequence keeps the user's guide order.
            var lines=new XElement(Rdf+"Seq",p.Lines.Select(line=>new XElement(Rdf+"li",
                new XAttribute(Kadr+"X1",line.X1),new XAttribute(Kadr+"Y1",line.Y1),
                new XAttribute(Kadr+"X2",line.X2),new XAttribute(Kadr+"Y2",line.Y2),
                new XAttribute(Kadr+"Vertical",line.Vertical))));
            return new XElement(Kadr+"Perspective",new XElement(Rdf+"Description",
                new XAttribute(Kadr+"Mode",p.Mode.ToString()),
                new XAttribute(Kadr+"A",p.A),new XAttribute(Kadr+"B",p.B),
                new XAttribute(Kadr+"P",p.P),new XAttribute(Kadr+"Q",p.Q),
                new XAttribute(Kadr+"Vertical",p.Vertical),new XAttribute(Kadr+"Horizontal",p.Horizontal),
                new XAttribute(Kadr+"Rotate",p.Rotate),new XAttribute(Kadr+"Aspect",p.Aspect),
                new XAttribute(Kadr+"Scale",p.Scale),new XAttribute(Kadr+"OffsetX",p.OffsetX),
                new XAttribute(Kadr+"OffsetY",p.OffsetY),new XAttribute(Kadr+"Projection",p.Projection),
                new XAttribute(Kadr+"Constrain",p.Constrain),new XElement(Kadr+"Lines",lines)));
        }

        static XElement Document(FileInfo raw,Crop c)
        {
            bool perspective=!c.Perspective.IsDefault;
            string values=c.Edits.Serialize();
            // Geometry-only files remain readable by earlier Kadr versions.
            string version=values.Length!=0?EditVersion:perspective?PerspectiveVersion:CropVersion;
            var data=new XElement(Rdf+"Description",
                new XAttribute(Rdf+"about",""),new XAttribute(XNamespace.Xmlns+"kadr",Kadr.NamespaceName),
                new XAttribute(Kadr+"Version",version),
                new XAttribute(Kadr+"RawLength",raw.Length),new XAttribute(Kadr+"RawWriteUtcTicks",raw.LastWriteTimeUtc.Ticks),
                new XAttribute(Kadr+"Left",c.Left),new XAttribute(Kadr+"Top",c.Top),
                new XAttribute(Kadr+"Width",c.Width),new XAttribute(Kadr+"Height",c.Height),
                new XAttribute(Kadr+"Angle",c.Angle),new XAttribute(Kadr+"Turns",c.Turns),
                new XAttribute(Kadr+"FlipX",c.FlipX),new XAttribute(Kadr+"FlipY",c.FlipY),new XAttribute(Kadr+"Aspect",c.Aspect));
            if(version==EditVersion) data.Add(new XElement(Kadr+"Adjustments",new XAttribute(Kadr+"Values",values)));
            if(perspective) data.Add(PerspectiveData(c.Perspective));
            return new XElement(Xmp+"xmpmeta",new XAttribute(XNamespace.Xmlns+"x",Xmp.NamespaceName),
                new XAttribute(Xmp+"xmptk",Tool),new XElement(Rdf+"RDF",new XAttribute(XNamespace.Xmlns+"rdf",Rdf.NamespaceName),data));
        }

        // Only accept the exact Kadr envelope. Unknown properties may belong
        // to another application or a future schema and must not be discarded.
        static XElement Exact(XNode node,XName name,params XName[] attributes)
        {
            var element=node as XElement;
            if(element==null || element.Name!=name ||
                element.Attributes().Count(a=>!a.IsNamespaceDeclaration)!=attributes.Length ||
                attributes.Any(a=>element.Attribute(a)==null)) throw new InvalidDataException(Invalid);
            return element;
        }

        static XElement Only(XContainer parent,XName name,params XName[] attributes)
        {
            var element=Exact(parent.FirstNode,name,attributes);
            if(element.NextNode!=null) throw new InvalidDataException(Invalid);
            return element;
        }

        static GuideLine ReadLine(XNode node)
        {
            var line=Exact(node,Rdf+"li",Kadr+"X1",Kadr+"Y1",Kadr+"X2",Kadr+"Y2",Kadr+"Vertical");
            if(line.FirstNode!=null) throw new InvalidDataException(Invalid);
            return new GuideLine((double)line.Attribute(Kadr+"X1"),(double)line.Attribute(Kadr+"Y1"),
                (double)line.Attribute(Kadr+"X2"),(double)line.Attribute(Kadr+"Y2"),(bool)line.Attribute(Kadr+"Vertical"));
        }

        static void ReadPerspective(XNode node,Perspective p)
        {
            var element=Exact(node,Kadr+"Perspective");
            if(element.NextNode!=null) throw new InvalidDataException(Invalid);
            var item=Only(element,Rdf+"Description",
                Kadr+"Mode",Kadr+"A",Kadr+"B",Kadr+"P",Kadr+"Q",Kadr+"Vertical",Kadr+"Horizontal",
                Kadr+"Rotate",Kadr+"Aspect",Kadr+"Scale",Kadr+"OffsetX",Kadr+"OffsetY",Kadr+"Projection",Kadr+"Constrain");
            string mode=(string)item.Attribute(Kadr+"Mode");
            if(!Enum.TryParse(mode,out p.Mode) || Enum.GetName(typeof(PerspectiveMode),p.Mode)!=mode)
                throw new InvalidDataException(Invalid);
            p.A=(double)item.Attribute(Kadr+"A"); p.B=(double)item.Attribute(Kadr+"B");
            p.P=(double)item.Attribute(Kadr+"P"); p.Q=(double)item.Attribute(Kadr+"Q");
            p.Vertical=(double)item.Attribute(Kadr+"Vertical"); p.Horizontal=(double)item.Attribute(Kadr+"Horizontal");
            p.Rotate=(double)item.Attribute(Kadr+"Rotate"); p.Aspect=(double)item.Attribute(Kadr+"Aspect");
            p.Scale=(double)item.Attribute(Kadr+"Scale"); p.OffsetX=(double)item.Attribute(Kadr+"OffsetX");
            p.OffsetY=(double)item.Attribute(Kadr+"OffsetY"); p.Projection=(double)item.Attribute(Kadr+"Projection");
            p.Constrain=(bool)item.Attribute(Kadr+"Constrain");
            p.Lines=Only(Only(item,Kadr+"Lines"),Rdf+"Seq").Nodes().Select(ReadLine).ToArray();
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
                string version=(string)data.Attribute(Kadr+"Version");
                if((string)meta.Attribute(Xmp+"xmptk")!=Tool || (string)data.Attribute(Rdf+"about")!="" ||
                    (version!=EditVersion && version!=PerspectiveVersion && (version!=CropVersion || data.FirstNode!=null)))
                    throw new InvalidDataException(Invalid);
                if(!raw.Exists || raw.Length!=(long)data.Attribute(Kadr+"RawLength") ||
                    raw.LastWriteTimeUtc.Ticks!=(long)data.Attribute(Kadr+"RawWriteUtcTicks"))
                    throw new InvalidDataException(L.F("Правки относятся к другой версии снимка. Проверьте файл {0}.",stream.Name));
                var crop=new Crop {
                    Left=(double)data.Attribute(Kadr+"Left"), Top=(double)data.Attribute(Kadr+"Top"),
                    Width=(double)data.Attribute(Kadr+"Width"), Height=(double)data.Attribute(Kadr+"Height"),
                    Angle=(double)data.Attribute(Kadr+"Angle"), Turns=(int)data.Attribute(Kadr+"Turns"),
                    FlipX=(bool)data.Attribute(Kadr+"FlipX"), FlipY=(bool)data.Attribute(Kadr+"FlipY"),
                    Aspect=(string)data.Attribute(Kadr+"Aspect")
                };
                var child=data.FirstNode;
                if(version==EditVersion)
                {
                    var values=Exact(child,Kadr+"Adjustments",Kadr+"Values");
                    if(values.FirstNode!=null) throw new InvalidDataException(Invalid);
                    try { crop.Edits=Adjustments.Parse((string)values.Attribute(Kadr+"Values")); }
                    catch(InvalidDataException e) { throw new InvalidDataException(Invalid,e); }
                    if(crop.Edits.IsEmpty) throw new InvalidDataException(Invalid);
                    child=values.NextNode;
                }
                if(version==PerspectiveVersion || child!=null) ReadPerspective(child,crop.Perspective);
                Validate(crop);
                return crop;
            }
            catch(XmlException e) { throw new InvalidDataException(Invalid,e); }
            catch(FormatException e) { throw new InvalidDataException(Invalid,e); }
            catch(OverflowException e) { throw new InvalidDataException(Invalid,e); }
        }

        // An applied edit to a regular image is a local draft until the user
        // explicitly saves pixels. A replacement has a different file identity
        // and must never inherit the old transform, even after a crash.
        static string DraftPath(Frame frame)
        {
            return Path.Combine(Store.Root,"image-edits",FrameEdits.FileKey(frame)+Extension);
        }

        internal static Crop Read(Frame frame)
        {
            if(frame.IsRaf) return Read(frame.FilePath);
            string path=DraftPath(frame);
            if(!File.Exists(path)) return new Crop();
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
                return Parse(file,new FileInfo(frame.FilePath));
        }

        internal static void ClearDraft(Frame frame)
        {
            if(frame.IsRaf) throw new InvalidOperationException();
            string path=DraftPath(frame);
            if(File.Exists(path) && (File.GetAttributes(path)&FileAttributes.ReparsePoint)==0) File.Delete(path);
        }

        internal static void Save(Frame frame,Crop crop)
        {
            var file=new FileInfo(frame.FilePath);
            if(!file.Exists || file.Length!=frame.Length || file.LastWriteTimeUtc.Ticks!=frame.WriteUtcTicks)
                throw new IOException(L.F("Файл изменился или недоступен. Откройте папку заново.   ·   {0}",frame.Name));
            if(frame.IsRaf) Save(frame.FilePath,crop);
            else if(crop.IsEmpty) ClearDraft(frame);
            else Save(frame.FilePath,crop,DraftPath(frame));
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

        internal static void Save(string rawPath,Crop crop,string draftPath=null)
        {
            Validate(crop);
            string path=draftPath??PathFor(rawPath);
            bool exists=File.Exists(path);
            // An empty crop overrides a legacy sidecar without modifying the photo folder.
            string legacy=rawPath+Extension;
            bool hasLegacy=draftPath==null && !exists && File.Exists(legacy);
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
                    if(file.Length>Limit) throw new InvalidDataException(Invalid);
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
