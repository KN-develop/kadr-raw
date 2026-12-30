using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RawDesk
{
    // Exercises the production D185 codec and WIC decoder without opening a device.
    internal static class DevelopTests
    {
        private static void Check(bool success, string reason)
        {
            if (!success) throw new Exception("Develop: " + reason);
        }

        private static byte[] Jpeg(int width, int height)
        {
            var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray8, null,
                new byte[width * height], width);
            var encoder = new JpegBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using (var stream = new MemoryStream())
            {
                encoder.Save(stream);
                return stream.ToArray();
            }
        }

        private static byte[] Raf(string model)
        {
            byte[] data = new byte[1024];
            Encoding.ASCII.GetBytes("FUJIFILMCCD-RAW ").CopyTo(data, 0);
            Encoding.ASCII.GetBytes(model).CopyTo(data, 28);
            // Three big-endian offset-length pairs for preview, metadata and CFA.
            for (int i = 0; i < 3; i++)
            {
                data[86 + i * 8] = (byte)(i + 1);
                data[90 + i * 8] = 1;
            }
            return data;
        }

        private static byte[] Frame(string code)
        {
            byte[] data = new byte[621];
            data[0] = 28;
            data[2] = 8;
            Encoding.Unicode.GetBytes(code).CopyTo(data, 3);
            new[] { 0, 2, 7, 7, 2, 0, 100, 0, 1, 1, 1, 1 }
                .SelectMany(n => BitConverter.GetBytes(n)).ToArray().CopyTo(data, 509);
            return data;
        }

        private static byte[] Handles(params uint[] ids)
        {
            return BitConverter.GetBytes(ids.Length).Concat(ids.SelectMany(id => BitConverter.GetBytes(id))).ToArray();
        }

        private enum Fault { None, Malformed, Duplicate, Reserved, Multiple, BadInfo, BadLength, BadPhoto,
            ProfileMismatch, Refused, Changed, TriggerError, SaveError }

        internal static IPtp ProofCamera(byte[] source, byte[] output, string folder, Action<byte[]> profileWritten,
            bool fastPreview=false)
        {
            return new Camera { Source=source, Output=output, DirectoryPath=folder, ProfileWritten=profileWritten,
                FastPreview=fastPreview };
        }

        internal static IPtp ExportCamera(byte[] source, string folder, Action<byte[]> profileWritten=null,
            Action<string,byte[]> saved=null)
        {
            return new Camera { Source=source, Output=Jpeg(6240,4160),
                DirectoryPath=folder, ProfileWritten=profileWritten??delegate { }, Saved=saved };
        }

        private sealed class Camera : IPtp
        {
            public string Name = "X-T30 II", ProfileCode = "FF159508";
            public string Model { get { return Name; } }
            public string DeviceId { get { return "develop"; } }
            public byte[] Source, Output;
            public Action<byte[]> ProfileWritten;
            public Action<string,byte[]> Saved;
            private string[] before;
            public string DirectoryPath;
            public bool FastPreview;
            public Fault Error;
            public int Starts, Deletes, Uploads, Downloads;
            private int infoReads, polls, profileReads;
            private byte[] profile;

            public void Write(ushort op, byte[] data, params uint[] args)
            {
                if (op == 0x900C)
                {
                    if(Saved!=null) before=Directory.GetFiles(DirectoryPath,"*.jpg");
                    if(Deletes==1 && ProfileWritten!=null)
                        Starts=Deletes=Uploads=Downloads=infoReads=polls=profileReads=0;
                    Check(++Uploads == 1 && args.SequenceEqual(new uint[] { 0, 0, 0 }), "RAF upload params");
                    Check(data.Length == 82 && BitConverter.ToUInt16(data, 4) == 0xF802 &&
                        BitConverter.ToInt32(data, 8) == Source.Length, "RAF ObjectInfo");
                    Check(data[52] == 13 && Encoding.Unicode.GetString(data, 53, 26) == "FUP_FILE.dat\0" &&
                        data.Skip(79).All(b => b == 0), "upload name");
                }
                else if (op == 0x900D)
                    Check(Uploads == 1 && args.Length == 0 && Source.SequenceEqual(data), "RAF unchanged");
                else if (op == 0x1016 && args.Single() == 0xD185)
                {
                    Check(profileReads == 1 && BitConverter.ToInt32(data, 557) == 2, "WB mode");
                    if (ProfileWritten != null) ProfileWritten(data);
                    else Check(BitConverter.ToInt32(data, 561) == 3 && BitConverter.ToInt32(data, 565) == -6, "WB pair");
                    profile = (byte[])data.Clone();
                    if (Error == Fault.ProfileMismatch) profile[561] = 0;
                }
                else
                {
                    Check(op == 0x1016 && args.Single() == 0xD183 && polls == 1 && profileReads == 2,
                        "trigger after verification and baseline");
                    Check(++Starts == 1 && data.Length == 2 && BitConverter.ToUInt16(data,0) == (FastPreview ? 0 : 1),
                        FastPreview ? "expected reduced preview trigger" : "expected full-resolution trigger");
                    if (Error == Fault.TriggerError) throw new PtpException(op, 0x2019);
                }
            }

            public byte[] Read(ushort op, params uint[] args)
            {
                if (op == 0x1015)
                {
                    Check(args.Single() == 0xD185 && Uploads == 1, "profile read");
                    return ++profileReads == 1 ? Frame(ProfileCode) : profile;
                }
                if (op == 0x1007)
                {
                    Check(args.SequenceEqual(new[] { uint.MaxValue, 0U, 0U }), "handle params");
                    polls++;
                    if (Error == Fault.Malformed) return new byte[] { 1, 0, 0, 0 };
                    if (Error == Fault.Duplicate) return Handles(1, 1);
                    if (Error == Fault.Reserved) return Handles(uint.MaxValue);
                    if (polls == 1 || (polls == 2 && Error == Fault.None)) return Handles(2, 9);
                    if (Error == Fault.Multiple) return Handles(2, 9, 10, 11);
                    return Handles(2, 10, 9);
                }
                Check(args.Single() == 10 && Starts == 1, "stale handle selected");
                if (op == 0x1008)
                {
                    byte[] data = new byte[82];
                    BitConverter.GetBytes(0x10000001).CopyTo(data, 0);
                    data[4] = 1;
                    data[5] = 0x38;
                    BitConverter.GetBytes(Output.Length).CopyTo(data, 8);
                    data[52] = 13;
                    Encoding.Unicode.GetBytes("DSCF0001.jpg\0").CopyTo(data, 53);
                    if (Error == Fault.BadInfo) data[52] = 255;
                    if (Error == Fault.BadLength) data[8] ^= 1;
                    if (++infoReads > 1 && Error == Fault.Changed) data[53] = 65;
                    return data;
                }
                Check(op == 0x1009 && infoReads == 1 && ++Downloads == 1, "download after ObjectInfo");
                if (Error == Fault.BadPhoto) return new byte[Output.Length];
                if (Error == Fault.SaveError) Directory.Delete(DirectoryPath);
                return Output;
            }

            public void Command(ushort op, params uint[] args)
            {
                Check(op == 0x100B && args.Single() == 10 && ++Deletes == 1 && Downloads == 1, "cleanup ownership");
                var files=Directory.GetFiles(DirectoryPath,"*.jpg");
                if(Saved!=null)
                {
                    var added=files.Except(before,StringComparer.OrdinalIgnoreCase).ToArray();
                    Check(added.Length==1,"expected one new JPEG before cleanup");
                    Saved(added[0],Output);
                }
                else Check(files.Any(p => File.ReadAllBytes(p).SequenceEqual(Output)),"cleanup attempted before durable save");
                if (Error == Fault.Refused) throw new PtpException(op, 0x2002);
            }

            public void Dispose() { }
        }

        private static void OtherModels(string root, string input, Recipe recipe, byte[] preview)
        {
            string output = Path.Combine(root, "other");
            byte[] raf = Raf("X-T5");
            File.WriteAllBytes(input, raf);
            var mismatch = new Camera { Name = "X-T50" };
            try { Develop.Render(mismatch, input, recipe, true, output, null); throw new Exception("Different model RAF accepted"); }
            catch (InvalidDataException) { Check(mismatch.Uploads == 0, "other model RAF preflight"); }

            var camera = new Camera { Name = "FUJIFILM X-T5", ProfileCode = "FF123456", Source = raf,
                Output = Jpeg(7728, 5152), DirectoryPath = output };
            int limit = 0;
            string path = Develop.Render(camera, input, recipe, true, output, null, (wanted, actual) => limit = actual);
            Check(limit == 100 && camera.Deletes == 1 && File.ReadAllBytes(path).SequenceEqual(camera.Output),
                "other model full-size output and profile");

            var unknown = new Camera { Name = "", ProfileCode = "FA123456", Source = raf, Output = camera.Output, DirectoryPath = output };
            Develop.Render(unknown, input, recipe, false, output, null, delegate { });
            Check(unknown.Uploads == 1 && unknown.Deletes == 1, "Windows model unavailable");

            var small = new Camera { Name = "X-T5", Source = raf, Output = preview, DirectoryPath = output };
            try { Develop.Render(small, input, recipe, true, output, null, delegate { }); throw new Exception("Thumbnail exported"); }
            catch (IOException) { Check(small.Downloads == 1 && small.Deletes == 0, "keep invalid export on device"); }

            File.WriteAllBytes(input, Raf(""));
            var missing = new Camera { Name = "" };
            try { Develop.Render(missing, input, recipe, true, output, null); throw new Exception("Missing RAF model accepted"); }
            catch (InvalidDataException) { Check(missing.Uploads == 0, "validate RAF even without Windows model"); }

            byte[] testedRaf = Raf("X-T30 II");
            File.WriteAllBytes(input, testedRaf);
            var tested = new Camera { Source = testedRaf, Output = camera.Output, DirectoryPath = output };
            try { Develop.Render(tested, input, recipe, true, output, null, delegate { }); throw new Exception("Wrong tested size accepted"); }
            catch (IOException) { Check(tested.Downloads == 1 && tested.Deletes == 0, "tested sensor size must match"); }
        }

        private static void Run(string root)
        {
            byte[] full = Jpeg(6240, 4160), preview = Jpeg(120, 80);
            string input = Path.Combine(root, "DSCF0012.RAF");
            string output = Path.Combine(root, "export");
            string existing = Path.Combine(output, "DSCF0012.jpg");
            byte[] raf = Raf("X-T30 II");
            var recipe = new Recipe { WB = 2, Red = 3, Blue = -6 };
            foreach (byte[] bad in new[] { Raf("X-T30"), Raf("X-T30 III"), Raf(""), raf.Take(800).ToArray(), new byte[108] })
            {
                File.WriteAllBytes(input, bad);
                var invalid = new Camera();
                try { Develop.Render(invalid, input, recipe, true, output, null); throw new Exception("Invalid RAF accepted"); }
                catch (InvalidDataException) { Check(invalid.Uploads == 0, "preflight"); }
            }
            File.WriteAllBytes(input, raf);
            Directory.CreateDirectory(output);
            File.WriteAllText(existing, "original");
            var camera = new Camera { Source = raf, Output = full, DirectoryPath = output };
            string path = Develop.Render(camera, input, recipe, true, output, null);
            Check(camera.Deletes == 1 && File.ReadAllBytes(path).SequenceEqual(full), "full result");
            Check(Path.GetFileName(path) == "DSCF0012_1.jpg" && File.ReadAllText(existing) == "original", "collision");
            var reduced = Jpeg(3120,2080);
            camera = new Camera { Source = raf, Output = reduced, DirectoryPath = output };
            try { Develop.Render(camera, input, recipe, false, output, null); throw new Exception("Reduced proof accepted"); }
            catch(IOException) { Check(camera.Downloads==1 && camera.Deletes==0,"keep invalid proof on device"); }
            camera = new Camera { Source = raf, Output = full, DirectoryPath = output };
            string temp = Develop.Render(camera, input, recipe, false, output, null);
            Check(camera.Deletes == 1 && Path.GetFileName(temp).StartsWith("preview-") &&
                File.ReadAllBytes(temp).SequenceEqual(full), "full quality temporary preview");

            camera = new Camera { Source = raf, Output = reduced, DirectoryPath = output, FastPreview = true };
            string fast = Develop.Render(camera, input, recipe, false, output, null, fastPreview:true);
            Check(camera.Deletes == 1 && Path.GetFileName(fast).StartsWith("preview-") &&
                File.ReadAllBytes(fast).SequenceEqual(reduced), "reduced temporary preview");
            camera = new Camera { Source = raf, Output = preview, DirectoryPath = output, FastPreview = true };
            try { Develop.Render(camera, input, recipe, false, output, null, fastPreview:true); throw new Exception("Thumbnail accepted as preview"); }
            catch(IOException) { Check(camera.Downloads==1 && camera.Deletes==0,"keep invalid fast preview on device"); }
            camera = new Camera { Source = raf, Output = full, DirectoryPath = output };
            string exported = Develop.Render(camera, input, recipe, true, output, null, fastPreview:true);
            Check(camera.Deletes == 1 && Path.GetFileName(exported)=="DSCF0012_2.jpg" &&
                File.ReadAllBytes(exported).SequenceEqual(full), "preview setting affected export");
            Check(File.ReadAllBytes(input).SequenceEqual(raf), "source unchanged");

            var highDR=recipe.Copy(); highDR.DynamicRange=400;
            var limitedCamera=new Camera{Source=raf,Output=full,DirectoryPath=output};
            int inFile=0;
            Develop.Render(limitedCamera,input,highDR,false,output,null,(wanted,actual)=>inFile=actual);
            Check(inFile==100 && highDR.DynamicRange==400,"Limit DR without altering recipe");

            foreach (Fault fault in Enum.GetValues(typeof(Fault)))
            {
                if (fault == Fault.None) continue;
                string destination = Path.Combine(root, fault.ToString());
                camera = new Camera { Source = raf, Output = full, DirectoryPath = destination, Error = fault };
                try
                {
                    Develop.Render(camera, input, recipe, false, destination, null);
                    throw new Exception("Expected error for " + fault);
                }
                catch (InvalidDataException) { }
                catch (IOException) { }
                bool preflight = fault == Fault.ProfileMismatch || fault == Fault.Malformed ||
                    fault == Fault.Duplicate || fault == Fault.Reserved;
                Check(camera.Starts == (preflight ? 0 : 1), "trigger guard " + fault);
                Check(camera.Deletes == (fault == Fault.Refused ? 1 : 0), "unsafe cleanup " + fault);
                bool saved = fault == Fault.Refused || fault == Fault.Changed;
                int count = Directory.Exists(destination) ? Directory.GetFiles(destination).Length : 0;
                Check(count == (saved ? 1 : 0), "saved result handling " + fault);
            }
            OtherModels(root, input, highDR, preview);
        }

        [STAThread]
        public static int Main()
        {
            string root = Directory.CreateDirectory(Path.Combine("build", "develop-" + Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                Run(root);
                Console.WriteLine("Develop OK: RAF/model, D185, full and fast previews, export, stale handles, JPEG, collisions, cleanup and failure cases.");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally
            {
                foreach (string file in Directory.GetFiles(root)) File.Delete(file);
                foreach (string dir in Directory.GetDirectories(root))
                {
                    foreach (string file in Directory.GetFiles(dir)) File.Delete(file);
                    Directory.Delete(dir);
                }
                Directory.Delete(root);
            }
        }
    }
}
