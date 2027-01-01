using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace RawDesk
{
    internal static class PresetPack
    {
        const int MiB=1024*1024,FileLimit=8*MiB,TotalLimit=64*MiB,ArchiveLimit=128*MiB,EntryLimit=2048;
        static readonly char[] InvalidName=Path.GetInvalidFileNameChars();

        static InvalidDataException TooLarge()
        {
            return new InvalidDataException(L.T("Набор пресетов слишком большой."));
        }

        static string PresetName(ZipArchiveEntry entry)
        {
            // Only a leaf name is ever handed to the preset reader. Reject
            // aliases, service files and non-regular entries on both platforms.
            int kind=(entry.ExternalAttributes>>16)&0xf000;
            const FileAttributes skip=FileAttributes.Directory|FileAttributes.ReparsePoint|FileAttributes.Hidden|FileAttributes.System;
            if((kind!=0 && kind!=0x8000) || ((FileAttributes)entry.ExternalAttributes&skip)!=0) return null;
            var parts=entry.FullName.Split('/','\\');
            foreach(var part in parts)
                if(part.Length==0 || part[0]=='.' || part.IndexOfAny(InvalidName)>=0 ||
                    part.Equals("__MACOSX",StringComparison.OrdinalIgnoreCase)) return null;
            string name=parts[parts.Length-1];
            if(name.EndsWith(".kadr.xmp",StringComparison.OrdinalIgnoreCase)) return null;
            return name.EndsWith(".xmp",StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".lrtemplate",StringComparison.OrdinalIgnoreCase)?name:null;
        }

        static LightroomPreset ReadOne(ZipArchiveEntry entry,string name)
        {
            if(entry.Length>FileLimit) throw new InvalidDataException(L.T("Слишком большой файл пресета."));
            // Do not trust the uncompressed length enough to CopyTo an
            // expandable buffer. Also reject truncated or overlong payloads.
            var bytes=new byte[checked((int)entry.Length)];
            using(var source=entry.Open())
            {
                int offset=0;
                while(offset<bytes.Length)
                {
                    int count=source.Read(bytes,offset,bytes.Length-offset);
                    if(count==0) throw new InvalidDataException();
                    offset+=count;
                }
                if(source.ReadByte()!=-1) throw new InvalidDataException();
            }
            using(var buffer=new MemoryStream(bytes,false)) return LightroomPreset.Read(buffer,name);
        }

        static bool ReadError(Exception e)
        {
            return e is IOException || e is InvalidDataException || e is NotSupportedException ||
                e is UnauthorizedAccessException || e is ArgumentException || e is OverflowException;
        }

        internal static void Read(string path,Action<LightroomPreset> add,Action<string,Exception> error)
        {
            try
            {
                using(var file=File.OpenRead(path))
                {
                    if(file.Length>ArchiveLimit) throw TooLarge();
                    using(var archive=new ZipArchive(file,ZipArchiveMode.Read))
                    {
                        if(archive.Entries.Count>EntryLimit) throw TooLarge();
                        // Validate package-wide limits before publishing any
                        // presets. Oversized individual files are never opened.
                        var candidates=new List<KeyValuePair<ZipArchiveEntry,string>>();
                        long total=0;
                        foreach(var entry in archive.Entries)
                        {
                            string name=PresetName(entry);
                            if(name==null) continue;
                            if(entry.Length<=FileLimit) total+=entry.Length;
                            if(total>TotalLimit) throw TooLarge();
                            candidates.Add(new KeyValuePair<ZipArchiveEntry,string>(entry,name));
                        }
                        if(candidates.Count==0)
                            throw new InvalidDataException(L.T("В ZIP-архиве нет пресетов XMP или LRTEMPLATE."));
                        foreach(var pair in candidates)
                        {
                            try { add(ReadOne(pair.Key,pair.Value)); }
                            catch(Exception e)
                            {
                                if(!ReadError(e)) throw;
                                error(pair.Value,e);
                            }
                        }
                    }
                }
            }
            catch(InvalidDataException) { throw; }
            catch(Exception e)
            {
                if(!ReadError(e)) throw;
                throw new InvalidDataException(L.T("Не удалось прочитать ZIP-архив с пресетами."),e);
            }
        }
    }
}
