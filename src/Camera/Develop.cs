using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Media.Imaging;

namespace RawDesk
{
    // Upload and conversion use the same volatile buffer for the entire USB session.
    // Never use bank selectors here. The camera's C1-C7 remain untouched.
    internal static class Develop
    {
        private static readonly object Gate = new object();
        private const ushort GetValue = 0x1015, SetValue = 0x1016;
        private const uint Profile = 0xD185, Trigger = 0xD183;
        private const ushort GetHandles = 0x1007, GetInfo = 0x1008, GetObject = 0x1009, DeleteObject = 0x100B;
        private enum JpegSize { Full, FastPreview, Cropped }

        public static string Render(IPtp camera, string rafPath, Recipe settings, bool export,
                                    string outputDirectory, Action<string> progress, Action<int,int> limitedDR = null,
                                    bool fastPreview = false)
        {
            if (progress == null) progress = delegate { };
            lock (Gate)
            {
                bool testedModel = CameraModel.IsTested(camera.Model);
                settings = settings.Copy();
                settings.Check();
                // A proof stays uncropped so the viewer can apply or change the frame once.
                var crop=export?CropStore.Read(rafPath):null;
                string directory = Directory.CreateDirectory(outputDirectory).FullName;
                string stem = export ? Path.GetFileNameWithoutExtension(rafPath) : "preview-" + Guid.NewGuid().ToString("N");

                progress(L.T("Передача RAF в камеру…"));
                Upload(camera, rafPath);
                progress(L.T("Проверка настроек проявки…"));
                byte[] original;
                try { original = camera.Read(GetValue, Profile); }
                catch (PtpException ex)
                {
                    if (ex.Code != 0x2002) throw;
                    throw new IOException(L.F("Камера не приняла RAF. Проверьте целостность файла и модель камеры. {0}", ex.Message), ex);
                }
                // The camera must not raise DR beyond the source. Adapt a copy only,
                // and only when a caller is prepared to report the change to the user.
                if (limitedDR != null && settings.DynamicRange!=Recipe.Shot)
                {
                    int maximum=ProfileCodec.SourceDR(original, testedModel);
                    if (settings.DynamicRange>maximum)
                    {
                        limitedDR(settings.DynamicRange,maximum);
                        settings.DynamicRange=maximum;
                    }
                }
                byte[] written = ProfileCodec.Apply(original, settings, testedModel);
                camera.Write(SetValue, written, Profile);
                ProfileCodec.Verify(original, written, camera.Read(GetValue, Profile), testedModel);

                progress(export ? L.T("Проявка JPEG в камере…") : L.T("Пробная проявка в камере…"));
                // Include any stale results and any enumerated input in the baseline.
                var existing = Handles(camera);
                // D183=0 asks the X-T30 II for 3120 x 2080 while leaving D185 at L/Fine.
                var requested = !export && fastPreview ? JpegSize.FastPreview : JpegSize.Full;
                camera.Write(SetValue, new byte[] { requested == JpegSize.Full ? (byte)1 : (byte)0, 0 }, Trigger);
                uint handle = WaitForNewObject(camera, existing);
                string saved;
                byte[] info;
                try
                {
                    progress(L.T("Получение и проверка JPEG…"));
                    info = camera.Read(GetInfo, handle);
                    uint size = InspectInfo(info);
                    byte[] image = camera.Read(GetObject, handle);
                    VerifyJpeg(image, size, requested, testedModel);
                    if(crop!=null && crop.ChangesPixels)
                    {
                        progress(L.T("Применение правок…"));
                        image=CropRenderer.Jpeg(image,crop);
                        VerifyJpeg(image, (uint)image.Length, JpegSize.Cropped, testedModel);
                    }
                    saved = Save(directory, stem, image);
                }
                catch (Exception ex)
                {
                    throw new IOException(L.F("Результат 0x{0:X8} оставлен в камере. {1}", handle, ex.Message), ex);
                }
                // Do not retry a refused or inconclusive deletion. Keep a recoverable
                // local copy and stop the batch if our ownership is now uncertain.
                try
                {
                    if (!info.SequenceEqual(camera.Read(GetInfo, handle)))
                        throw new IOException(L.T("Камера изменила данные объекта."));
                    camera.Command(DeleteObject, handle);
                }
                catch (Exception ex)
                {
                    throw new IOException(L.F("JPEG сохранён в {0}. Очистка буфера камеры не подтверждена. {1}",
                        saved, ex.Message), ex);
                }
                return saved;
            }
        }

        private static long BigEndian(byte[] b, int i)
        {
            return ((long)b[i] << 24) | ((long)b[i + 1] << 16) | ((long)b[i + 2] << 8) | b[i + 3];
        }

        private static void Upload(IPtp camera, string path)
        {
            byte[] data;
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var reader = new BinaryReader(file))
            {
                byte[] header = reader.ReadBytes(108);
                if (header.Length < 108 || file.Length > 256 * 1024 * 1024 ||
                    Encoding.ASCII.GetString(header, 0, 16) != "FUJIFILMCCD-RAW ")
                    throw new InvalidDataException(L.T("Выберите исходный RAF с камеры FUJIFILM."));
                string model = Encoding.ASCII.GetString(header, 28, 32).TrimEnd('\0', ' ');
                if (CameraModel.Key(model).Length == 0 || model.Any(c => c < ' ' || c > '~' || c == '?'))
                    throw new InvalidDataException(L.T("Файл RAF неполный или повреждён."));
                // If Windows could not identify the model, the camera checks the RAF on upload.
                if (CameraModel.Key(camera.Model).Length != 0 && !CameraModel.Matches(camera.Model, model))
                    throw new InvalidDataException(L.F("Этот RAF снят другой моделью камеры. Выберите RAF для {0}.", camera.Model));
                // Reject incomplete preview, metadata or CFA data before transmitting anything.
                for (int i = 84; i <= 100; i += 8)
                {
                    long offset = BigEndian(header, i), length = BigEndian(header, i + 4);
                    if (offset < 108 || length < 4 || offset + length > file.Length)
                        throw new InvalidDataException(L.T("Файл RAF неполный или повреждён."));
                }
                file.Position = 0;
                data = reader.ReadBytes((int)file.Length);
                if (data.Length != file.Length) throw new IOException(L.T("Не удалось полностью прочесть RAF."));
            }
            // PTP ObjectInfo: fixed header, UTF-16LE filename with terminator,
            // then three empty strings for dates and keywords.
            byte[] name = Encoding.Unicode.GetBytes("FUP_FILE.dat\0");
            byte[] info = new byte[52 + 1 + name.Length + 3];
            BitConverter.GetBytes((ushort)0xF802).CopyTo(info, 4);
            BitConverter.GetBytes(data.Length).CopyTo(info, 8);
            info[52] = (byte)(name.Length / 2);
            name.CopyTo(info, 53);
            camera.Write(0x900C, info, 0, 0, 0);
            camera.Write(0x900D, data);
        }

        private static HashSet<uint> Handles(IPtp camera)
        {
            byte[] bytes = camera.Read(GetHandles, uint.MaxValue, 0, 0);
            if (bytes == null || bytes.Length < 4 || bytes.Length != 4L + BitConverter.ToUInt32(bytes, 0) * 4L)
                throw new InvalidDataException(L.T("Камера вернула неполный список объектов."));
            var result = new HashSet<uint>();
            for (int i = 4; i < bytes.Length; i += 4)
            {
                uint id = BitConverter.ToUInt32(bytes, i);
                if (id == 0 || id == uint.MaxValue || !result.Add(id))
                    throw new InvalidDataException(L.T("Недопустимый идентификатор в списке объектов камеры."));
            }
            return result;
        }

        private static uint WaitForNewObject(IPtp camera, HashSet<uint> existing)
        {
            var timer = Stopwatch.StartNew();
            while (timer.ElapsedMilliseconds < 30000)
            {
                Thread.Sleep(100);
                var added = Handles(camera);
                added.ExceptWith(existing);
                if (added.Count > 1)
                    throw new IOException(L.T("В камере появилось несколько новых объектов. Закройте другие программы для работы с камерой."));
                if (added.Count == 1) return added.Single();
            }
            throw new TimeoutException(L.T("Камера не вернула JPEG за 30 с. Дождитесь окончания обработки и переподключите камеру."));
        }

        private static uint InspectInfo(byte[] info)
        {
            if (info == null || info.Length < 56 || BitConverter.ToUInt16(info, 4) != 0x3801 ||
                BitConverter.ToUInt16(info, 6) != 0)
                throw new InvalidDataException(L.T("Ожидался временный JPEG камеры."));
            int position = 52;
            for (int i = 0; i < 4; i++)
            {
                if (position >= info.Length) throw new InvalidDataException(L.T("Неполное описание файла."));
                int n = info[position++] * 2;
                position += n;
                if (position > info.Length || (n > 0 && BitConverter.ToUInt16(info, position - 2) != 0))
                    throw new InvalidDataException(L.T("Ошибка в описании файла."));
                if (i == 0)
                {
                    string name = Encoding.Unicode.GetString(info, position - n, n).TrimEnd('\0');
                    if (!name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) &&
                        !name.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException(L.T("Камера вернула неожиданный тип файла."));
                }
            }
            uint size = BitConverter.ToUInt32(info, 8);
            if (position != info.Length || size < 4 || size > 100 * 1024 * 1024)
                throw new InvalidDataException(L.T("Неверная длина файла или его описания."));
            return size;
        }

        private static void VerifyJpeg(byte[] data, uint length, JpegSize size, bool testedModel)
        {
            if (data == null || length < 4 || data.Length != length || data[0] != 0xff || data[1] != 0xd8 ||
                data[data.Length - 2] != 0xff || data[data.Length - 1] != 0xd9)
                throw new InvalidDataException(L.T("Получен повреждённый или неполный JPEG."));
            // Decode in small bands. Keep the camera's actual bytes and EXIF intact.
            using (var stream = new MemoryStream(data, false))
            {
                var frame = new JpegBitmapDecoder(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
                int width = frame.PixelWidth, height = frame.PixelHeight;
                int longer = Math.Max(width, height), shorter = Math.Min(width, height);
                // Check both native camera sizes, allowing arbitrary dimensions after a local crop.
                // Other sensors may have a different aspect ratio, but reject thumbnail-sized results.
                int divisor = size == JpegSize.FastPreview ? 2 : 1;
                bool wrongSize = testedModel ? longer != 6240 / divisor || shorter != 4160 / divisor
                                             : longer < 2048 / divisor || shorter < 1024 / divisor;
                if (shorter <= 0 || longer > (testedModel ? 6240 : 16384) || (long)width * height > 160000000 ||
                    (size != JpegSize.Cropped && wrongSize))
                    throw new InvalidDataException(L.F("Неожиданный размер JPEG {0} × {1}.", width, height));
                int stride = (frame.Format.BitsPerPixel * width + 7) / 8;
                byte[] strip = new byte[stride * 256];
                for (int row = 0; row < height; row += 256)
                    frame.CopyPixels(new System.Windows.Int32Rect(0, row, width, Math.Min(256, height - row)), strip, stride, 0);
            }
        }

        private static string Save(string directory, string stem, byte[] image)
        {
            string part = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".part");
            bool created = false;
            try
            {
                using (var file = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    file.Write(image, 0, image.Length);
                    file.Flush(true);
                }
                for (int i = 0; ; i++)
                {
                    string path = Path.Combine(directory, stem + (i == 0 ? "" : "_" + i) + ".jpg");
                    if (File.Exists(path) || Directory.Exists(path)) continue;
                    try { File.Move(part, path); created = false; return path; }
                    catch (IOException) { if (!File.Exists(path) && !Directory.Exists(path)) throw; }
                }
            }
            finally { if (created) File.Delete(part); }
        }
    }
}
