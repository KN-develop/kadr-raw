using System;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace RawDesk
{
    internal static class PortableUpdateTests
    {
        static readonly string BuildExe = Path.Combine("build", "KadrRAW.exe");

        static void Check(bool success, string reason)
        {
            if (!success) throw new Exception("Portable update: " + reason);
        }

        static void Package(string path, params string[] docs)
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                zip.CreateEntryFromFile(BuildExe, "KadrRAW.exe");
                foreach (string name in docs)
                    using (var writer = new StreamWriter(zip.CreateEntry(name).Open()))
                        writer.Write("new " + name);
            }
        }

        static void Reject(Action action)
        {
            try { action(); }
            catch (InvalidDataException) { return; }
            throw new Exception("Unsafe portable update accepted");
        }

        internal static void Run()
        {
            var root = Directory.CreateDirectory(Path.Combine("build", "update-" + Guid.NewGuid().ToString("N")));
            try
            {
                var version = new Version(AppInfo.Version);
                string path = Path.Combine(root.FullName, "portable.zip");
                string app = Directory.CreateDirectory(Path.Combine(root.FullName, "Kadr RAW")).FullName;
                string exe = Path.Combine(app, "KadrRAW.exe"), readme = Path.Combine(app, "README.md");
                string english = Path.Combine(app, "README.en.md"), license = Path.Combine(app, "LICENSE.txt");
                string data = Directory.CreateDirectory(Path.Combine(app, "data")).FullName;
                string settings = Path.Combine(data, "workspace.json"), other = Path.Combine(app, "notes.txt");
                File.WriteAllText(settings, "user settings");
                File.WriteAllText(other, "keep me");
                File.WriteAllText(exe, "old exe");
                File.WriteAllText(readme, "old readme");
                File.WriteAllText(license, "old license");
                foreach (string name in new[] { "../README.md", "data/workspace.json", "docs\\README.md",
                    "readme.md", "README.en.md", "README.md:extra" })
                {
                    Package(path, name, "README.en.md", "LICENSE.txt");
                    Reject(() => PortableUpdate.Validate(path, version));
                    File.Delete(path);
                }
                Package(path, "README.md", "README.en.md", "LICENSE.txt", "extra.txt");
                Reject(() => PortableUpdate.Apply(path, version, app));
                File.Delete(path);
                Package(path, "README.md", "README.en.md", "LICENSE.txt");
                using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
                    zip.GetEntry("README.md").ExternalAttributes = unchecked((int)0xa1ff0000); // Unix symlink
                Reject(() => PortableUpdate.Validate(path, version));
                File.Delete(path);

                Package(path, "README.md", "README.en.md", "LICENSE.txt");
                using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
                using (var output = zip.GetEntry("LICENSE.txt").Open())
                    output.SetLength(2 * 1024 * 1024 + 1);
                Reject(() => PortableUpdate.Validate(path, version));
                File.Delete(path);

                Package(path, "README.md", "README.en.md", "LICENSE.txt");
                PortableUpdate.Validate(path, version);
                Reject(() => PortableUpdate.Validate(path, new Version(99, 99, 99)));
                Reject(() => PortableUpdate.Apply(path, new Version(99, 99, 99), app));
                string marker = Path.Combine(app, "KadrRAW.installed.ini");
                File.WriteAllText(marker, "installed");
                Reject(() => PortableUpdate.Apply(path, version, app));
                Check(File.ReadAllText(marker) == "installed", "installer marker changed");
                File.Delete(marker);

                // The EXE is replaced last. The earlier steps must restore both
                // overwritten files and the original absence of the English manual.
                using (File.Open(exe, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    try { PortableUpdate.Apply(path, version, app); throw new Exception("Locked update accepted"); }
                    catch (IOException) { }
                }
                Check(File.ReadAllText(exe) == "old exe" && File.ReadAllText(readme) == "old readme" &&
                    !File.Exists(english) && File.ReadAllText(license) == "old license" &&
                    Directory.GetFiles(app).Length == 4, "incomplete rollback");

                PortableUpdate.Apply(path, version, app);
                Check(File.ReadAllBytes(exe).SequenceEqual(File.ReadAllBytes(BuildExe)), "wrong executable");
                foreach (string file in new[] { readme, english, license })
                    Check(File.ReadAllText(file) == "new " + Path.GetFileName(file), "wrong document");
                Check(File.ReadAllText(other) == "keep me" && File.ReadAllText(settings) == "user settings" &&
                    Directory.GetFiles(data).Length == 1, "user files changed");
                Check(Directory.GetFiles(app).Length == 5 && Directory.GetFiles(root.FullName).Length == 1,
                    "staging files left behind");
                Console.WriteLine("Portable update OK: ZIP validation, replacement, rollback and user files.");
            }
            finally { TestSuite.DeleteTestDirectory(root.FullName); }
        }
    }
}
