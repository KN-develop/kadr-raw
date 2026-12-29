using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace RawDesk
{
    internal static class Updates
    {
        const string Api = "https://api.github.com/repos/KN-develop/kadr-raw/releases/latest";
        internal const string ReleasesUrl = "https://github.com/KN-develop/kadr-raw/releases";
        internal const string Installer = "KadrRAW-Setup-x64.exe", Portable = "KadrRAW-Windows-x64.zip";
        const int MaxPackage = 32 * 1024 * 1024;
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\KadrRAW_is1";

        internal enum Edition { Zip, Personal, Machine }

        static string RegisteredPath(RegistryKey hive)
        {
            using (var key = hive.OpenSubKey(UninstallKey))
                return key == null ? null : key.GetValue("InstallLocation") as string;
        }

        internal static Edition Detect(string folder)
        {
            if (File.Exists(Path.Combine(folder, "KadrRAW.installed.ini"))) return Edition.Machine;
            string path = RegisteredPath(Registry.CurrentUser);
            return SameFolder(path,folder) ? Edition.Personal : Edition.Zip;
        }

        internal static bool SameFolder(string path, string folder)
        {
            return !string.IsNullOrEmpty(path) && string.Equals(path.TrimEnd('\\'), folder.TrimEnd('\\'),
                StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsInstalled()
        {
            try { return Detect(AppDomain.CurrentDomain.BaseDirectory) != Edition.Zip; }
            catch (UnauthorizedAccessException) { return false; }
            catch (System.Security.SecurityException) { return false; }
            catch (IOException) { return false; }
        }

        internal static void CheckRegistration(string directory, Edition edition)
        {
            if (Detect(directory)!=edition ||
                (edition==Edition.Machine)!=SameFolder(RegisteredPath(Registry.LocalMachine),directory) ||
                (edition==Edition.Zip && Directory.EnumerateFiles(directory,"unins*.dat").Any()))
                throw new InvalidOperationException(L.T("Путь установки изменился. Обновите программу вручную."));
        }

        internal static string PageUrl(Version version) { return ReleasesUrl + "/tag/v" + version; }

        // Only use the numeric tag and the expected asset's size and digest.
        // No release-supplied URLs, filenames or commands reach the shell.
        internal sealed class Release
        {
            public string tag_name { get; set; }
            public bool? draft { get; set; }
            public bool? prerelease { get; set; }
            public Asset[] assets { get; set; }
            internal Version Version;

            internal Asset Package(Edition edition)
            {
                string name = edition == Edition.Zip ? Portable : Installer;
                var candidates = assets == null ? new Asset[0] : assets.Where(a => a != null && a.name == name).ToArray();
                if (candidates.Length != 1 || candidates[0].state != "uploaded" ||
                    candidates[0].size <= 0 || candidates[0].size > MaxPackage ||
                    !Regex.IsMatch(candidates[0].digest ?? "", @"\Asha256:[0-9a-f]{64}\z"))
                    throw InvalidPackage();
                return candidates[0];
            }
        }

        internal sealed class Asset
        {
            public string name { get; set; }
            public string digest { get; set; }
            public string state { get; set; }
            public long size { get; set; }
        }

        internal static InvalidDataException InvalidPackage()
        {
            return new InvalidDataException(L.T("Не удалось подтвердить версию или целостность обновления."));
        }

        internal static Release Parse(string json)
        {
            var info = new JavaScriptSerializer { MaxJsonLength=524288, RecursionLimit=20 }.Deserialize<Release>(json);
            Version number;
            if (info == null || info.draft != false || info.prerelease != false ||
                !Regex.IsMatch(info.tag_name ?? "", @"\Av[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}\z") ||
                !Version.TryParse(info.tag_name.Substring(1), out number) || "v"+number != info.tag_name ||
                number.Major > 65535 || number.Minor > 65535 || number.Build > 65535)
                throw InvalidPackage();
            info.Version = number;
            return info;
        }

        internal static string Digest(Stream stream)
        {
            using (var hash = SHA256.Create())
                return "sha256:"+BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
        }

        internal static bool AllowedRedirect(Uri target)
        {
            return target != null && target.IsAbsoluteUri && target.Scheme == "https" && target.IsDefaultPort &&
                target.UserInfo == "" && (target.Host == "release-assets.githubusercontent.com" ||
                target.Host == "objects.githubusercontent.com" || target.Host == "github-releases.githubusercontent.com");
        }

        static async Task<byte[]> Fetch(string url, int limit, bool package, CancellationToken token)
        {
            using (var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect=false, UseCookies=false }))
            {
                client.Timeout=TimeSpan.FromSeconds(package ? 120 : 15);
                client.MaxResponseContentBufferSize=limit;
                client.DefaultRequestHeaders.UserAgent.ParseAdd("KadrRAW/"+AppInfo.Version);
                client.DefaultRequestHeaders.CacheControl=new System.Net.Http.Headers.CacheControlHeaderValue { NoCache=true };
                try
                {
                    using (var reply=await client.GetAsync(url,token).ConfigureAwait(false))
                    {
                        if (package && reply.StatusCode==HttpStatusCode.Found && AllowedRedirect(reply.Headers.Location))
                            using (var file=await client.GetAsync(reply.Headers.Location,token).ConfigureAwait(false))
                                return await file.EnsureSuccessStatusCode().Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                        return await reply.EnsureSuccessStatusCode().Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    }
                }
                catch (HttpRequestException) { throw new IOException(L.T("Нет ответа от GitHub. Проверьте подключение и повторите попытку.")); }
                catch (OperationCanceledException)
                {
                    token.ThrowIfCancellationRequested();
                    throw new IOException(L.T("Время ожидания ответа от GitHub истекло."));
                }
            }
        }

        static async Task<Release> Latest(CancellationToken token)
        {
            var bytes=await Fetch(Api,524288,false,token).ConfigureAwait(false);
            return Parse(Encoding.UTF8.GetString(bytes));
        }

        internal static async Task<Version> CheckAsync(CancellationToken token)
        {
            return (await Latest(token).ConfigureAwait(false)).Version;
        }

        internal static async Task<Asset> DownloadAsync(Version approved, Edition edition, string file, CancellationToken token)
        {
            var release=await Latest(token).ConfigureAwait(false);
            if (release.Version!=approved || approved<=new Version(AppInfo.Version))
                throw new InvalidOperationException(L.T("Версия выпуска изменилась. Проверьте обновления ещё раз."));
            var asset=release.Package(edition);
            var url=ReleasesUrl+"/download/v"+approved+"/"+asset.name;
            byte[] data=await Fetch(url,(int)asset.size,true,token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            using (var input=new MemoryStream(data,false))
                if (data.Length!=asset.size || Digest(input)!=asset.digest) throw InvalidPackage();
            using (var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                output.Write(data,0,data.Length);
            return asset;
        }
    }
}
