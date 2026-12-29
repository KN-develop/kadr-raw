using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace RawDesk
{
    // The running EXE cannot replace itself. A temporary copy waits on a private
    // pipe for a successful window close, then waits for the process to exit.
    internal sealed class UpdateJob : IDisposable
    {
        const string Helper = "KadrRAW.Update.exe";
        const string Prefix = "KadrRAW-update-";
        readonly string folder = Path.Combine(Path.GetTempPath(), Prefix + Guid.NewGuid().ToString("N"));
        Process worker;
        bool committed;

        static string PackageName(Updates.Edition edition)
        {
            return edition==Updates.Edition.Zip ? Updates.Portable : Updates.Installer;
        }

        static void CheckVersion(string path, Version version)
        {
            var actual=FileVersionInfo.GetVersionInfo(path);
            if (new Version(actual.FileMajorPart,actual.FileMinorPart,actual.FileBuildPart)!=version ||
                actual.FilePrivatePart!=0) throw Updates.InvalidPackage();
        }

        internal static void Verify(string file, Version version, string digest, Updates.Edition edition)
        {
            using (var stream=File.OpenRead(file))
            {
                if (Updates.Digest(stream)!=digest) throw Updates.InvalidPackage();
                if (edition==Updates.Edition.Zip) PortableUpdate.Validate(file,version);
                else CheckVersion(file,version);
            }
        }

        internal async Task Prepare(Version version, CancellationToken token,
            Func<Version,Updates.Edition,string,CancellationToken,Task<Updates.Asset>> download)
        {
            string app=AppDomain.CurrentDomain.BaseDirectory;
            var edition=Updates.Detect(app);
            Updates.CheckRegistration(app,edition);
            Directory.CreateDirectory(folder);
            string file=Path.Combine(folder,PackageName(edition));
            var package=await download(version,edition,file,token).ConfigureAwait(false);
            Verify(file,version,package.digest,edition);
            token.ThrowIfCancellationRequested();
            string helper=Path.Combine(folder,Helper);
            File.Copy(Path.Combine(app,"KadrRAW.exe"),helper);
            worker=Process.Start(new ProcessStartInfo(helper,"--apply-update") {
                WorkingDirectory=folder, UseShellExecute=false, CreateNoWindow=true,
                RedirectStandardInput=true, RedirectStandardOutput=true
            });
            var output=new BinaryWriter(worker.StandardInput.BaseStream);
            using (var process=Process.GetCurrentProcess()) output.Write(process.Id);
            output.Write(L.Language);
            output.Write(version.ToString());
            output.Write((int)edition);
            output.Write(package.digest);
            output.Flush();
            var ready=Task.Run(()=>worker.StandardOutput.BaseStream.ReadByte());
            if (await Task.WhenAny(ready,Task.Delay(15000,token)).ConfigureAwait(false)!=ready || ready.Result!=1)
            {
                token.ThrowIfCancellationRequested();
                throw new IOException(L.T("Не удалось запустить помощник обновления."));
            }
        }

        internal void Commit()
        {
            var pipe=worker.StandardInput.BaseStream;
            pipe.WriteByte(1);
            pipe.Flush();
            committed=true;
        }

        public void Dispose()
        {
            if (worker!=null)
            {
                worker.StandardInput.Close();
                worker.Dispose();
            }
            if (!committed) Task.Run(()=>Clean(folder));
        }

        static void Clean(string dir)
        {
            for (int attempt=0;attempt<12;attempt++)
            {
                try
                {
                    if (!Directory.Exists(dir) || (File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0) return;
                    foreach (var name in new[]{Helper,Updates.Installer,Updates.Portable}) File.Delete(Path.Combine(dir,name));
                    Directory.Delete(dir);
                    return;
                }
                catch (IOException) { Thread.Sleep(150); }
                catch (UnauthorizedAccessException) { Thread.Sleep(150); }
            }
        }

        internal static bool HandleStartup(string[] args)
        {
            if (args.Length==1 && args[0]=="--apply-update")
            {
                RunWorker();
                return true;
            }
            Guid id;
            if (args.Length==2 && args[0]=="--after-update" && Guid.TryParseExact(args[1],"N",out id))
                Task.Run(()=>Clean(Path.Combine(Path.GetTempPath(),Prefix+id.ToString("N"))));
            return false;
        }

        static void RunWorker()
        {
            string dir=AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            string name=Path.GetFileName(dir);
            Guid id;
            if (!name.StartsWith(Prefix,StringComparison.Ordinal) ||
                !Guid.TryParseExact(name.Substring(Prefix.Length),"N",out id) ||
                !Updates.SameFolder(Path.GetDirectoryName(dir),Path.GetTempPath()) ||
                !Console.IsInputRedirected || !Console.IsOutputRedirected) return;

            string original=null;
            bool restart=false;
            try
            {
                var input=new BinaryReader(Console.OpenStandardInput());
                using (var parent=Process.GetProcessById(input.ReadInt32()))
                {
                    // Derive the target from the live parent, never a supplied path.
                    original=parent.MainModule.FileName;
                    if (!string.Equals(Path.GetFileName(original),"KadrRAW.exe",StringComparison.OrdinalIgnoreCase)) return;
                    using (var old=File.OpenRead(original))
                    using (var self=File.OpenRead(Path.Combine(dir,Helper)))
                        if (Updates.Digest(old)!=Updates.Digest(self)) return;
                    L.Use(input.ReadString());
                    var version=new Version(input.ReadString());
                    var edition=(Updates.Edition)input.ReadInt32();
                    string digest=input.ReadString();
                    if (version<=new Version(AppInfo.Version) || version.Build<0 || version.Revision!=-1) return;
                    string app=Path.GetDirectoryName(original);
                    Updates.CheckRegistration(app,edition);
                    var ready=Console.OpenStandardOutput();
                    ready.WriteByte(1);
                    ready.Flush();
                    if (input.BaseStream.ReadByte()!=1 || !parent.WaitForExit(30000)) return;
                    restart=true;
                    Updates.CheckRegistration(app,edition);
                    CheckVersion(original,new Version(AppInfo.Version));
                    string file=Path.Combine(dir,PackageName(edition));
                    // Hold a read-only handle through verification and use.
                    using (var locked=File.OpenRead(file))
                    {
                        if (Updates.Digest(locked)!=digest) throw Updates.InvalidPackage();
                        if (edition==Updates.Edition.Zip) PortableUpdate.Apply(file,version,app);
                        else
                        {
                            CheckVersion(file,version);
                            string mode=edition==Updates.Edition.Machine ? "/ALLUSERS" : "/CURRENTUSER";
                            using (var setup=Process.Start(new ProcessStartInfo(file,
                                mode+" /SP- /SILENT /SUPPRESSMSGBOXES /NORESTART") { UseShellExecute=true, WorkingDirectory=dir }))
                            {
                                setup.WaitForExit();
                                if (setup.ExitCode!=0) throw new IOException(L.F("Установщик вернул код {0}.",setup.ExitCode));
                            }
                        }
                    }
                    CheckVersion(original,version);
                }
            }
            catch (Exception error)
            {
                if (restart) MessageBox.Show(L.T("Обновление не завершено.")+"\n"+error.Message,
                    "Kadr RAW",MessageBoxButton.OK,MessageBoxImage.Warning);
            }
            if (restart)
            {
                try
                {
                    Process.Start(new ProcessStartInfo(original,"--after-update "+id.ToString("N")) {
                        UseShellExecute=false, WorkingDirectory=Path.GetDirectoryName(original)
                    });
                }
                catch (Exception error) { MessageBox.Show(error.Message,"Kadr RAW"); }
            }
        }
    }

    internal sealed partial class Shell
    {
        UpdateJob pendingUpdate;
        void CheckUpdateReady()
        {
            if (busy || deleting || Cropping)
                throw new InvalidOperationException(L.T("Завершите текущую операцию или кадрирование и повторите обновление."));
        }

        async Task InstallUpdateAsync(Version version,CancellationToken token)
        {
            CheckUpdateReady();
            var job=new UpdateJob();
            try
            {
                await job.Prepare(version,token,Updates.DownloadAsync);
                token.ThrowIfCancellationRequested();
                CheckUpdateReady();
                if (!Flush()) throw new IOException(L.T("Обновление отменено, так как не удалось сохранить изменения."));
                pendingUpdate=job;
            }
            catch { job.Dispose(); throw; }
        }

        void FinishUpdate()
        {
            if (pendingUpdate==null) return;
            try
            {
                bool closed=false;
                Win.Closed+=delegate { closed=true; };
                Win.Close();
                if (closed) pendingUpdate.Commit();
            }
            finally { pendingUpdate.Dispose(); pendingUpdate=null; }
        }
    }
}
