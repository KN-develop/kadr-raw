using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;

namespace RawDesk
{
    internal static class PortableUpdate
    {
        const string Exe = "KadrRAW.exe";
        const int MiB = 1024 * 1024;
        // Install the executable last, after all documentation has been replaced.
        static readonly string[] Names = { "README.md", "README.en.md", "LICENSE.txt", Exe };

        static InvalidDataException BadFolder()
        {
            return new InvalidDataException(L.T("Проверьте папку переносной версии Kadr RAW."));
        }

        static void CheckFolder(string path)
        {
            for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
                if ((dir.Attributes & FileAttributes.ReparsePoint) != 0) throw BadFolder();
        }

        static bool RegularFile(string path)
        {
            try
            {
                if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                    throw BadFolder();
                return true;
            }
            catch (FileNotFoundException) { return false; }
        }

        internal static void Validate(string archive, Version version)
        {
            ProcessArchive(archive, version, null);
        }

        internal static void Apply(string archive, Version version, string appDirectory)
        {
            string app = Path.GetFullPath(appDirectory);
            CheckFolder(app);
            if (RegularFile(Path.Combine(app, "KadrRAW.installed.ini")) || !RegularFile(Path.Combine(app, Exe)))
                throw BadFolder();
            ProcessArchive(archive, version, app);
        }

        static void Extract(ZipArchive zip, string name, string prefix, List<string> staged)
        {
            var entry = zip.GetEntry(name);
            if (entry == null || entry.FullName != name || entry.Length < 1 ||
                entry.Length > (name == Exe ? 24 : 2) * MiB) throw Updates.InvalidPackage();
            // Accept regular files only, whether created by a Unix or a Windows archiver.
            int kind = (entry.ExternalAttributes >> 16) & 0xf000;
            if ((kind != 0 && kind != 0x8000) ||
                ((FileAttributes)entry.ExternalAttributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                throw Updates.InvalidPackage();
            using (var input = entry.Open())
            using (var output = new FileStream(prefix + name, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                staged.Add(prefix + name);
                var buffer = new byte[65536];
                int n;
                while ((n = input.Read(buffer, 0, buffer.Length)) != 0)
                {
                    if (output.Position + n > entry.Length) throw Updates.InvalidPackage();
                    output.Write(buffer, 0, n);
                }
                if (output.Position != entry.Length) throw Updates.InvalidPackage();
            }
        }

        // Both passes inspect the exact files they extract. Stage on the destination
        // volume so replacement and rollback never copy across drives.
        static void ProcessArchive(string archive, Version version, string app)
        {
            archive = Path.GetFullPath(archive);
            string folder = Path.GetDirectoryName(archive);
            CheckFolder(folder);
            if (!RegularFile(archive) || version == null || version.Build < 0 || version.Revision != -1)
                throw Updates.InvalidPackage();
            string prefix = Path.Combine(app ?? folder, ".kadr-" + Guid.NewGuid().ToString("N") + "-");
            var staged = new List<string>();
            try
            {
                using (var stream = File.OpenRead(archive))
                {
                    if (stream.Length > 32 * MiB) throw Updates.InvalidPackage();
                    using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                    {
                        if (zip.Entries.Count != Names.Length) throw Updates.InvalidPackage();
                        foreach (string name in Names) Extract(zip, name, prefix, staged);
                    }
                }
                if (FileVersionInfo.GetVersionInfo(prefix + Exe).FileVersion != version + ".0") throw Updates.InvalidPackage();
                if (app != null) Install(app, prefix);
            }
            finally { foreach (string file in staged) CleanUp(file); }
        }

        static void Install(string app, string prefix)
        {
            var undo = new Stack<Action>();
            var backups = new List<string>();
            try
            {
                foreach (string name in Names)
                {
                    string target = Path.Combine(app, name), temp = prefix + name;
                    if (RegularFile(target))
                    {
                        string backup = temp + ".bak";
                        File.Replace(temp, target, backup, true);
                        backups.Add(backup);
                        undo.Push(() => File.Replace(backup, target, null, true));
                    }
                    else
                    {
                        File.Move(temp, target);
                        undo.Push(() => File.Move(target, temp));
                    }
                }
            }
            catch (Exception failure)
            {
                // Continue restoring independent files even if one rollback fails.
                // Keep any unrestored backups available for manual recovery.
                var errors = new List<Exception> { failure };
                foreach (Action restore in undo)
                    try { restore(); } catch (Exception error) { errors.Add(error); }
                if (errors.Count > 1) throw new AggregateException(errors);
                throw;
            }
            foreach (string file in backups) CleanUp(file);
        }

        static void CleanUp(string file)
        {
            try { File.Delete(file); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
