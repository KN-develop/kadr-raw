using System;
using System.IO;
using System.Linq;
using System.Text;

namespace RawDesk
{
    // Synthetic profiles. Field addresses below intentionally use explicit byte
    // offsets rather than the codec's enum to catch one-cell layout mistakes.
    internal static class ProfileTests
    {
        static int checks;

        static void Check(bool success, string why)
        {
            if (!success) throw new Exception("D185: " + why);
            checks++;
        }

        static void Reject(Action action, string why)
        {
            try { action(); }
            catch (InvalidDataException) { checks++; return; }
            throw new Exception("D185: expected rejection: " + why);
        }

        static void Set(byte[] data, int offset, int value)
        {
            Buffer.BlockCopy(BitConverter.GetBytes(value), 0, data, offset, 4);
        }

        static int Get(byte[] data, int offset)
        {
            return BitConverter.ToInt32(data, offset);
        }

        internal static byte[] Frame(int bytes = 621, string code = "FF159508", int dr = 400)
        {
            byte[] data = new byte[bytes];
            data[0] = (byte)(bytes == 621 ? 28 : 29);
            data[2] = 8;
            Encoding.Unicode.GetBytes(code).CopyTo(data, 3);
            int[] values = {
                0, 2, 7, 8, 3, 0, dr, 0, 1, 4, 2, 1, 0, -2, 3, 5300,
                0, 0, -10, 0, 0x2000, 2, 2, 0, 1, 1, 0, 0, 2, 1
            };
            for (int i = 0; i < (bytes - 509) / 4; i++) Set(data, 509 + 4*i, values[i]);
            return data;
        }

        static void Headers()
        {
            foreach (int size in new[] {621,625,629})
            {
                byte[] original = Frame(size);
                byte[] written = ProfileCodec.Apply(original, new Recipe());
                Check(original.SequenceEqual(Frame(size)), "source mutated");
                Check(written.Length == 629 && written[0] == 29 && written[1] == 0 && written[2] == 9, "host header");
                Check(original.Skip(3).Take(506).SequenceEqual(written.Skip(3).Take(506)), "identifier preserved");
                Check(Get(written, 517) == 7 && Get(written, 521) == 7 &&
                      Get(written, 525) == 2 && Get(written, 597) == 1, "JPEG L 3:2 FINE sRGB");
                Check(original.Skip(553).Take(20).SequenceEqual(written.Skip(553).Take(20)), "as-shot WB preserved");
                Check(original.Skip(621).SequenceEqual(written.Skip(621).Take(size-621)), "tail preserved");
                Check(written.Skip(size).All(x => x == 0), "tail extension");
                var reread = written.Take(size).ToArray();
                reread[0] = original[0];
                reread[2] = 8;
                ProfileCodec.Verify(original, written, reread);
            }
            var otherHeader = Frame(625, "FA159508");
            var copy = ProfileCodec.Apply(otherHeader, new Recipe());
            ProfileCodec.Verify(otherHeader, copy, copy);
            Reject(() => ProfileCodec.Apply(Frame(621, "FF159502"), new Recipe()), "X-T30 vs X-T30 II");
            var otherModel = Frame(621, "FF159502");
            var converted = ProfileCodec.Apply(otherModel, new Recipe(), false);
            Check(ProfileCodec.SourceDR(otherModel, false) == 400, "other model DR");
            Check(Encoding.Unicode.GetString(converted, 3, 16) == "FF159502", "other model identifier preserved");
            ProfileCodec.Verify(otherModel, converted, converted, false);
            var changed = (byte[])converted.Clone();
            Encoding.Unicode.GetBytes("FA159508").CopyTo(changed, 3);
            Reject(() => ProfileCodec.Verify(otherModel, converted, changed, false), "other model ID changed on readback");
            Reject(() => ProfileCodec.Apply(Frame(621, "FF1595?!"), new Recipe(), false), "malformed ID on other model");
            Reject(() => ProfileCodec.Apply(otherModel.Take(620).ToArray(), new Recipe(), false), "other model short profile");
            Reject(() => ProfileCodec.Apply(Frame(621, "FF159502", 800), new Recipe(), false), "other model HDR");
            Reject(() => ProfileCodec.Apply(new byte[605], new Recipe()), "short profile");
            Reject(() => ProfileCodec.Apply(new byte[633], new Recipe()), "unknown expanded profile");
            Reject(() => ProfileCodec.Apply(Frame(621, "FF159508", 800), new Recipe()), "HDR");
            var bad = Frame();
            bad[0] = 23;
            Reject(() => ProfileCodec.Apply(bad, new Recipe()), "invalid count");
            bad = Frame();
            Set(bad, 541, 19);
            Reject(() => ProfileCodec.Apply(bad, new Recipe()), "unknown source simulation");
        }

        static void WhiteBalance()
        {
            var original = Frame();
            var recipe = new Recipe { Kelvin = 5940 };
            for (int i = 0; i < Recipe.Modes.Length; i++)
            {
                recipe.WB = Recipe.Modes[i];
                recipe.Red = i - 7;
                recipe.Blue = 9 - i;
            }
            for (int i = Recipe.Modes.Length - 1; i >= 0; i--)
            {
                recipe.WB = Recipe.Modes[i];
                byte[] expected = ProfileCodec.Apply(original, recipe);
                Check(Get(expected,553) == 2 && Get(expected,557) == Recipe.Modes[i], "WB source and mode");
                Check(Get(expected,561) == i-7 && Get(expected,565) == 9-i, "independent R/B");
                Check(Get(expected,569) == (recipe.WB == 0x8007 ? 5940 : 5300), "Kelvin isolation");
                ProfileCodec.Verify(original, expected, expected);
                byte[] mismatch = (byte[])expected.Clone();
                Set(mismatch,561,0);
                if (i == 7) Set(mismatch,565,-9);
                Reject(() => ProfileCodec.Verify(original, expected, mismatch), "WB mismatch");
            }
            recipe.WB = Recipe.Shot;
            var reset = ProfileCodec.Apply(original, recipe);
            Check(original.Skip(553).Take(20).SequenceEqual(reset.Skip(553).Take(20)), "restore original");
            Reject(() => ProfileCodec.Validate(new Recipe {WB = 111}), "unknown WB mode");
            Reject(() => ProfileCodec.Validate(new Recipe {WB = 4, Red = 10}), "red out of range");
            Reject(() => ProfileCodec.Validate(new Recipe {WB = 2, Blue = -10}), "blue out of range");
            Reject(() => ProfileCodec.Validate(new Recipe {WB = 0x8007, Kelvin = 5321}), "Kelvin grid");
        }

        static void Effects()
        {
            var original = Frame();
            Set(original, 537, 1);
            var settings = new Recipe {
                Film = 11, Exposure = 2, DynamicRange = 200, Highlights = -3, Shadows = 1,
                Color = 4, Sharpness = -2, Noise = -4, Clarity = 5, Grain = 2,
                GrainSize = 1, Chrome = 2, ChromeBlue = 1, LensModulation = 1,
                MonoWC = 10, MonoMG = -4
            };
            var data = ProfileCodec.Apply(original, settings);
            Check(Get(data,529) == 667 && Get(data,533) == 200 && Get(data,537) == 0, "DR, priority and EV");
            Check(Get(data,541) == 11 && Get(data,545) == 5 && Get(data,549) == 3, "film, grain, chrome");
            Check(Get(data,573) == -15 && Get(data,577) == 5, "half steps");
            Check(Get(data,581) == 40 && Get(data,585) == -20 && Get(data,589) == 0x8000, "color, sharpness and NR");
            Check(Get(data,593) == 1 && Get(data,609) == 3 - 1 && Get(data,617) == 50, "LMO, FX blue and clarity");
            Check(Get(data,601) == 0 && Get(data,613) == 0, "toning inactive on color");
            settings.Film = 15;
            settings.Exposure = -3;
            data = ProfileCodec.Apply(original, settings);
            Check(Get(data,601) == 100 && Get(data,613) == -40 && Get(data,581) == -10, "ACROS toning");
            Check(Get(data,529) == -1000, "minus one stop is not a sentinel on the wire");
            int[] ev = { -2000,-1667,-1333,-1000,-667,-333,0,333,667,1000,1333,1667,2000,2333,2667,3000 };
            for (int i = 0; i < ev.Length; i++)
                Check(Get(ProfileCodec.Apply(original, new Recipe {Exposure = i-6}),529) == ev[i], "EV rounding");
            int[] nr = {8,7,4,3,2,1,0,6,5};
            for (int i = 0; i < nr.Length; i++)
                Check(Get(ProfileCodec.Apply(original, new Recipe {Noise = i-4}),589) == (nr[i] << 12), "NR lookup");
            Check(Get(ProfileCodec.Apply(original, new Recipe {Grain = 2}),545) == 5, "preserve grain size");
            Check(Get(ProfileCodec.Apply(original, new Recipe {GrainSize = 0}),545) == 2, "preserve grain strength");
            data = ProfileCodec.Apply(original, new Recipe {Grain = 0});
            byte[] echo = (byte[])data.Clone();
            Set(echo,545,7);
            ProfileCodec.Verify(original, data, echo);
            Set(echo,545,2);
            Reject(() => ProfileCodec.Verify(original, data, echo), "incorrect grain echo");
            Reject(() => ProfileCodec.Apply(Frame(621,"FF159508",100), settings), "raising DR above RAF");
            Reject(() => ProfileCodec.Validate(new Recipe {Noise = 5}), "invalid NR");
            Reject(() => ProfileCodec.Validate(new Recipe {Exposure = -7}), "invalid EV");
            Reject(() => ProfileCodec.Validate(new Recipe {WideDR = 1}), "unverified priority encoding");
        }

        public static int Main()
        {
            Headers();
            WhiteBalance();
            Effects();
            Console.WriteLine("D185: {0} checks passed (synthetic profiles)", checks);
            return 0;
        }
    }
}
