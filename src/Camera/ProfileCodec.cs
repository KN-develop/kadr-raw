using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace RawDesk
{
    // PTP 0xD185 is the conversion profile of the currently uploaded RAF.
    // This codec never builds or writes camera custom settings (0xD18C...).
    // Wire references: github.com/zgrimz/fujifilm-ptp-reference/blob/main/docs/
    // 03-encodings.md and 06-conversion-profile.md, plus the X-T30 II FP1 IOPCode.
    internal static class ProfileCodec
    {
        private const int Keep = Recipe.Shot;
        private const int KelvinMode = 0x8007;
        private const int Table = 0x1FD;
        private const int HostLength = Table + 30 * 4;

        private enum Cell
        {
            Shooting = 1, Format = 2, Size = 3, Quality = 4, Exposure = 5,
            DR = 6, Priority = 7, Film = 8, Grain = 9, Chrome = 10,
            WBSource = 11, WBMode = 12, Red = 13, Blue = 14, Kelvin = 15,
            Highlights = 16, Shadows = 17, Color = 18, Sharpness = 19,
            Noise = 20, Lens = 21, ColorSpace = 22, MonoWC = 23,
            ChromeBlue = 25, MonoMG = 26, Clarity = 27
        }

        private static readonly int[] NoiseCodes = {
            0x8000, 0x7000, 0x4000, 0x3000, 0x2000, 0x1000, 0, 0x6000, 0x5000
        };

        private static int Read(byte[] data, Cell field)
        {
            return BitConverter.ToInt32(data, Table + 4 * (int)field);
        }

        private static void Put(byte[] data, Cell field, int wireValue)
        {
            Buffer.BlockCopy(BitConverter.GetBytes(wireValue), 0, data, Table + 4 * (int)field, 4);
        }

        private static void Patch(byte[] data, Cell field, int menuValue, int scale = 1, int bias = 0)
        {
            // Test the sentinel before scaling. For example, −1 EV encodes as −1000.
            if (menuValue != Keep)
                Put(data, field, menuValue * scale + bias);
        }

        private static bool IsDR(int dr)
        {
            return dr == 100 || dr == 200 || dr == 400;
        }

        private static string CheckProfile(byte[] data, bool testedModel)
        {
            if (data == null || (data.Length != 621 && data.Length != 625 && data.Length != HostLength))
                throw new InvalidDataException(L.F("Профиль D185 неизвестного размера: {0} байт.",
                    data == null ? 0 : data.Length));

            int count = BitConverter.ToUInt16(data, 0);
            int cells = (data.Length - Table) / 4;
            // Native profiles may report their actual cell count. Host uploads report
            // the highest index; some firmware retains this value on the next read.
            if ((count != cells && count != 29) || (data[2] != 8 && data[2] != 9) ||
                data[19] != 0 || data[20] != 0)
                throw new InvalidDataException(L.F("Неизвестный заголовок D185. Число параметров: {0}, размер: {1} байт.",
                    count, data.Length));

            string id = Encoding.Unicode.GetString(data, 3, 16);
            // Other bodies supply their own code. Keep the camera's identifier intact
            // and require the very same one on readback before firing the trigger.
            if (testedModel ? id != "FF159508" && id != "FA159508" : !Regex.IsMatch(id, @"\AF[0-9A-F]{7}\z"))
                throw new InvalidDataException(L.F("Неизвестный код профиля D185 «{0}».", id));

            int film = Read(data, Cell.Film);
            int dr = Read(data, Cell.DR);
            if (!IsDR(dr) || film < 1 || film > 18)
                throw new InvalidDataException(L.F("Неизвестный формат D185 или HDR. DR: {0}, код плёнки: {1}. Конвертация остановлена.",
                    dr, film));
            return id;
        }

        private static void Range(string field, int value, int min, int max)
        {
            if (value != Keep && (value < min || value > max))
                throw new InvalidDataException(L.F("Недопустимое значение «{0}»: {1}. Допустимо от {2} до {3}.",
                    field, value, min, max));
        }

        public static void Validate(Recipe settings)
        {
            if (settings == null) throw new ArgumentNullException("settings");
            Recipe s = settings;
            Range(L.T("Плёнка"), s.Film, 1, 18);
            if (s.WB != Keep)
            {
                if (Array.IndexOf(Recipe.Modes, s.WB) < 0)
                    throw new InvalidDataException(L.F("Неизвестный режим баланса белого: {0}.", s.WB));
                Range(L.T("Сдвиг R"), s.Red, -9, 9);
                Range(L.T("Сдвиг B"), s.Blue, -9, 9);
            }
            if (s.Kelvin != Keep && (s.Kelvin < 2500 || s.Kelvin > 10000 || s.Kelvin % 10 != 0))
                throw new InvalidDataException(L.T("Укажите температуру от 2500 до 10000 K с шагом 10 K."));
            if (s.WB == KelvinMode && s.Kelvin == Keep)
                throw new InvalidDataException(L.T("Для этого режима ББ требуется цветовая температура."));
            if (s.DynamicRange != Keep && !IsDR(s.DynamicRange))
                throw new InvalidDataException(L.T("Укажите DR100, DR200, DR400 или значение из RAF."));
            if (s.WideDR != Keep && s.WideDR != 0)
                throw new InvalidDataException(L.T("Для приоритета ДД выберите «Выкл.» или значение из RAF."));
            Range(L.T("Экспозиция, трети EV"), s.Exposure, -6, 9);
            Range(L.T("Света, полушаги"), s.Highlights, -4, 8);
            Range(L.T("Тени, полушаги"), s.Shadows, -4, 8);
            Range(L.T("Цвет"), s.Color, -4, 4);
            Range(L.T("Резкость"), s.Sharpness, -4, 4);
            Range(L.T("Подавление шума"), s.Noise, -4, 4);
            Range(L.T("Чёткость"), s.Clarity, -5, 5);
            Range(L.T("Зерно"), s.Grain, 0, 2);
            Range(L.T("Размер зерна"), s.GrainSize, 0, 1);
            Range("Color Chrome", s.Chrome, 0, 2);
            Range("Color Chrome FX Blue", s.ChromeBlue, 0, 2);
            Range(L.T("Тонирование WC"), s.MonoWC, -18, 18);
            Range(L.T("Тонирование MG"), s.MonoMG, -18, 18);
            Range(L.T("Коррекция объектива"), s.LensModulation, 0, 1);
        }

        private static bool GrainOff(int value)
        {
            return value == 1 || value == 6 || value == 7;
        }

        private static void PatchGrain(byte[] data, Recipe s)
        {
            if (s.Grain == Keep && s.GrainSize == Keep) return;
            int old = Read(data, Cell.Grain);
            if (s.Grain == Keep && GrainOff(old)) return;
            if (s.Grain == 0)
            {
                Put(data, Cell.Grain, 1);
                return;
            }
            if (s.Grain == Keep && (old < 2 || old > 5))
                throw new InvalidDataException(L.T("Код зерна в RAF неизвестен. Укажите силу зерна вручную."));
            int strength = s.Grain == Keep ? 1 + (old % 2) : s.Grain;
            bool large = s.GrainSize == Keep ? (old == 4 || old == 5 || old == 7) : s.GrainSize == 1;
            Put(data, Cell.Grain, 1 + strength + (large ? 2 : 0));
        }

        public static int SourceDR(byte[] original, bool testedModel = true)
        {
            CheckProfile(original, testedModel);
            return Read(original, Cell.DR);
        }

        public static byte[] Apply(byte[] original, Recipe settings, bool testedModel = true)
        {
            Validate(settings);
            CheckProfile(original, testedModel);
            Recipe s = settings;
            int dr = Read(original, Cell.DR);
            if (s.DynamicRange != Keep && s.DynamicRange > dr)
                throw new InvalidDataException(L.F("В RAF записан DR{0}. Выберите исходный или меньший ДД вместо DR{1}.",
                    dr, s.DynamicRange));

            // Keep the entire camera header and unknown fields. Extend shorter
            // native tables with zeros for the two unused host tail slots.
            byte[] data = new byte[HostLength];
            Buffer.BlockCopy(original, 0, data, 0, original.Length);
            data[0] = 29;
            data[1] = 0;
            data[2] = 9;
            Put(data, Cell.Shooting, 2);
            Put(data, Cell.Format, 7);   // JPEG
            Put(data, Cell.Size, 7);     // L 3:2
            Put(data, Cell.Quality, 2);  // FINE
            Put(data, Cell.ColorSpace, 1); // sRGB
            if (s.Exposure != Keep)
                Put(data, Cell.Exposure, (int)Math.Round(s.Exposure * 1000.0 / 3.0));
            Patch(data, Cell.DR, s.DynamicRange);
            // Manual tones or DR require Priority off; firmware owns these
            // controls while Priority is active. Otherwise preserve the RAF.
            if (s.DynamicRange != Keep || s.Highlights != Keep || s.Shadows != Keep || s.WideDR == 0)
                Put(data, Cell.Priority, 0);
            Patch(data, Cell.Film, s.Film);
            PatchGrain(data, s);
            Patch(data, Cell.Chrome, s.Chrome, 1, 1);
            if (s.WB != Keep)
            {
                Put(data, Cell.WBSource, 2);
                Put(data, Cell.WBMode, s.WB);
                if (s.WB == KelvinMode) Put(data, Cell.Kelvin, s.Kelvin);
                Patch(data, Cell.Red, s.Red);
                Patch(data, Cell.Blue, s.Blue);
            }
            Patch(data, Cell.Highlights, s.Highlights, 5);
            Patch(data, Cell.Shadows, s.Shadows, 5);
            int film = Read(data, Cell.Film);
            if ((film >= 6 && film <= 9) || (film >= 12 && film <= 15))
            {
                Patch(data, Cell.MonoWC, s.MonoWC, 10);
                Patch(data, Cell.MonoMG, s.MonoMG, 10);
            }
            else if (film != 10)
                Patch(data, Cell.Color, s.Color, 10);
            Patch(data, Cell.Sharpness, s.Sharpness, 10);
            if (s.Noise != Keep) Put(data, Cell.Noise, NoiseCodes[s.Noise + 4]);
            Patch(data, Cell.Lens, s.LensModulation, -1, 2);
            Patch(data, Cell.ChromeBlue, s.ChromeBlue, 1, 1);
            Patch(data, Cell.Clarity, s.Clarity, 10);
            return data;
        }

        // Run after SetDevicePropValue, before the conversion trigger. Ignore the
        // unimplemented tail, which can disappear again on the camera read.
        public static void Verify(byte[] original, byte[] written, byte[] reread, bool testedModel = true)
        {
            string id = CheckProfile(original, testedModel);
            if (CheckProfile(written, testedModel) != id || CheckProfile(reread, testedModel) != id || written.Length != HostLength)
                throw new InvalidDataException(L.T("Камера вернула другой тип профиля D185."));
            foreach (Cell field in Enum.GetValues(typeof(Cell)))
            {
                int expected = Read(written, field);
                int actual = Read(reread, field);
                // Check the whole effective WB, even if a particular axis already
                // had the desired value before switching to another WB mode.
                bool required = field == Cell.Film || field == Cell.DR ||
                    field == Cell.WBSource || field == Cell.WBMode ||
                    field == Cell.Red || field == Cell.Blue ||
                    (field == Cell.Kelvin && Read(written, Cell.WBMode) == KelvinMode);
                if (!required && expected == Read(original, field)) continue;
                if (expected == actual) continue;
                if (field == Cell.Grain && GrainOff(expected) && GrainOff(actual)) continue;
                throw new InvalidDataException(
                    L.F("Камера не подтвердила параметр {0} (D185, поле {1}). Задано {2}, прочитано {3}. Конвертация остановлена.",
                        field, (int)field, expected, actual));
            }
        }
    }
}
