using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace RawDesk
{
    // Fuji custom settings, separate from the transient D185 conversion profile.
    // Wire reference: github.com/zgrimz/fujifilm-ptp-reference, docs 02–04.
    internal static class CameraBanks
    {
        const int Keep=Recipe.Shot, Temperature=0x8007;
        const uint Selector=0xD18C, Name=0xD18D, DR=0xD190, Priority=0xD191,
            Film=0xD192, WC=0xD193, MG=0xD194, Grain=0xD195, Chrome=0xD196,
            ChromeBlue=0xD197, WB=0xD199, R=0xD19A, B=0xD19B, Kelvin=0xD19C,
            Highlights=0xD19D, Shadows=0xD19E, Color=0xD19F, Sharpness=0xD1A0,
            NR=0xD1A1, Clarity=0xD1A2, Lens=0xD1A3;
        static readonly uint[] Fields={DR,Priority,Film,WC,MG,Grain,Chrome,ChromeBlue,
            WB,Kelvin,R,B,Highlights,Shadows,Color,Sharpness,NR,Clarity,Lens};
        static readonly int[] Noise={0x8000,0x7000,0x4000,0x3000,0x2000,0x1000,0,0x6000,0x5000};
        static readonly Encoding Utf16=new UnicodeEncoding(false,false,true);

        public static void ValidateName(string name)
        {
            if(string.IsNullOrWhiteSpace(name) || name.Length>25 || name.Any(c=>c<' ' || c>'~'))
                throw new InvalidDataException(L.T("Для имени в камере используйте 1–25 печатных символов ASCII (латиница, цифры, пробелы, знаки)."));
        }

        static string ReadName(IPtp camera)
        {
            var bytes=camera.Read(0x1015,Name);
            if(bytes==null || bytes.Length<1) throw new InvalidDataException(L.T("Нет ответа на запрос имени банка."));
            int count=bytes[0];
            if(count==0 && bytes.Length==1) return "";
            if(count==0 || bytes.Length<1+2*count || bytes.Skip(2*count-1).Any(b=>b!=0))
                throw new InvalidDataException(L.T("Некорректная строка имени банка камеры (0xD18D)."));
            string result=Utf16.GetString(bytes,1,2*(count-1)).TrimEnd('\0');
            if(result.Any(char.IsControl)) throw new InvalidDataException(L.T("Недопустимый символ в имени банка."));
            return result;
        }

        static byte[] NameBytes(string name)
        {
            var text=Utf16.GetBytes(name+"\0");
            return new[]{checked((byte)(text.Length/2))}.Concat(text).ToArray();
        }

        static int Value(IPtp camera,uint property)
        {
            var data=camera.Read(0x1015,property);
            if(data==null || data.Length!=2)
                throw new InvalidDataException(L.F("Неверная длина поля камеры 0x{0:X4}.",property));
            return BitConverter.ToUInt16(data,0);
        }

        static void Set(IPtp camera,uint property,int value)
        {
            camera.Write(0x1016,BitConverter.GetBytes(checked((ushort)value)),property);
        }

        static void CheckNumber(int number)
        {
            if(number<1 || number>7) throw new InvalidDataException(L.T("Камера должна вернуть номер банка от C1 до C7."));
        }

        static void CheckSelected(IPtp camera,int number)
        {
            if(Value(camera,Selector)!=number)
                throw new IOException(L.F("Камера не подтвердила выбор C{0}. Операция прервана.",number));
        }

        static void Select(IPtp camera,int number)
        {
            CheckNumber(number);
            if(Value(camera,Selector)!=number) Set(camera,Selector,number);
            CheckSelected(camera,number);
        }

        // D18C is a USB addressing register. Restore even when selection, data
        // transfer or verification failed, and never write with an unknown selector.
        static T Session<T>(IPtp camera,Func<T> action)
        {
            if(camera==null) throw new ArgumentNullException("camera");
            int initial=Value(camera,Selector);
            CheckNumber(initial);
            Exception failure=null;
            try { return action(); }
            catch(Exception e) { failure=e; throw; }
            finally
            {
                try { Select(camera,initial); }
                catch(Exception e)
                {
                    throw new IOException((failure==null?"":failure.Message+"\n")+
                        L.F("Не удалось восстановить адрес USB C{0}. {1}",initial,e.Message),e);
                }
            }
        }

        static string Caption(string name,int bank)
        {
            return string.IsNullOrWhiteSpace(name)?"C"+bank:name;
        }

        public static string[] ReadNames(IPtp camera)
        {
            return Session(camera,delegate
            {
                var names=new string[7];
                for(int n=1;n<=7;n++)
                {
                    Select(camera,n);
                    names[n-1]=Caption(ReadName(camera),n);
                    CheckSelected(camera,n);
                }
                return names;
            });
        }

        public static Recipe[] ReadAll(IPtp camera)
        {
            return Session(camera,delegate
            {
                var result=new Recipe[7];
                for(int n=1;n<=7;n++)
                {
                    Select(camera,n);
                    result[n-1]=Snapshot.Capture(camera,n).Decode();
                }
                return result;
            });
        }

        public static Recipe Read(IPtp camera,int number)
        {
            CheckNumber(number);
            return Session(camera,delegate
            {
                Select(camera,number);
                return Snapshot.Capture(camera,number).Decode();
            });
        }

        static bool Off(int g) { return g==1 || g==6 || g==7; }
        static bool Large(int g) { return g==4 || g==5 || g==7; }
        static bool Mono(int f) { return (f>=6 && f<=9) || (f>=12 && f<=15); }
        static int Wire(int signed) { return unchecked((ushort)signed); }

        sealed class Snapshot
        {
            public int Bank;
            public string Label;
            public Dictionary<uint,int> Raw=new Dictionary<uint,int>();
            public static Snapshot Capture(IPtp camera,int number)
            {
                CheckSelected(camera,number);
                var state=new Snapshot { Bank=number, Label=ReadName(camera) };
                foreach(uint code in Fields) state.Raw[code]=Value(camera,code);
                CheckSelected(camera,number);
                return state;
            }
            int Dial(uint code,int scale)
            {
                int n=unchecked((short)Raw[code]);
                if(n%scale!=0) throw new InvalidDataException(L.F("Неверный шаг 0x{0:X4} в C{1}.",code,Bank));
                return n/scale;
            }
            public Recipe Decode()
            {
                int grain=Raw[Grain], nr=Array.IndexOf(Noise,Raw[NR]);
                bool manual=Raw[Priority]==0;
                if(!Recipe.Modes.Contains(Raw[WB]) || nr<0 || grain<1 || grain>7)
                    throw new InvalidDataException(L.F("Неизвестный режим ББ, подавления шума или зерна в C{0}.",Bank));
                var r=new Recipe {Name=Caption(Label,Bank),Film=Raw[Film],WB=Raw[WB],
                    WideDR=manual?0:Keep,
                    DynamicRange=manual && Raw[DR]!=65535?Raw[DR]:Keep,
                    Highlights=manual?Dial(Highlights,5):Keep, Shadows=manual?Dial(Shadows,5):Keep,
                    Grain=Off(grain)?0:1+grain%2, GrainSize=Large(grain)?1:0,
                    Chrome=Raw[Chrome]-1, ChromeBlue=Raw[ChromeBlue]-1,
                    MonoWC=Dial(WC,10), MonoMG=Dial(MG,10), Color=Dial(Color,10),
                    Sharpness=Dial(Sharpness,10), Noise=nr-4, Clarity=Dial(Clarity,10),
                    LensModulation=Raw[Lens]==1?1:Raw[Lens]==2?0:Keep};
                r.Red=Dial(R,1); r.Blue=Dial(B,1);
                if(Raw[Kelvin]!=0 || r.WB==Temperature) r.Kelvin=Raw[Kelvin];
                r.Check();
                return r;
            }
            public void Verify(Snapshot actual)
            {
                if(Label!=actual.Label) throw new IOException(L.F("Камера не подтвердила имя C{0}.",Bank));
                foreach(uint code in Fields)
                    if(Raw[code]!=actual.Raw[code])
                        throw new IOException(L.F("В C{0} не совпало поле 0x{1:X4}. Ожидалось {2}, получено {3}.",
                            Bank,code,Raw[code],actual.Raw[code]));
            }
        }

        // Each successful Save persists one bank and only the active WB pair.
        // "As shot" settings, exposure, format and lens flags are left alone.
        public static Recipe Save(IPtp camera,int number,Recipe recipe,Recipe expected,bool writeNameEvenIfSame=false)
        {
            CheckNumber(number);
            if(expected==null) throw new InvalidOperationException(L.F("Сначала прочитайте C{0} из камеры.",number));
            if(recipe==null) throw new ArgumentNullException("recipe");
            recipe.Check(); expected.Check();
            if(recipe.Name!=expected.Name || writeNameEvenIfSame) ValidateName(recipe.Name);
            return Session(camera,delegate
            {
                Select(camera,number);
                Snapshot original=Snapshot.Capture(camera,number);
                var actual=original.Decode();
                if(Store.Encode(expected)!=Store.Encode(actual))
                    throw new IOException(L.F("Содержимое C{0} изменилось. Снова прочитайте пресеты камеры.",number));
                var edit=new Edit(camera,original);
                try { return edit.Apply(recipe,writeNameEvenIfSame); }
                catch(Exception e)
                {
                    if(!edit.Attempted) throw;
                    string result=edit.Rollback();
                    throw new IOException(L.F("Не удалось записать C{0}. {1}\n{2}",number,e.Message,result),e);
                }
            });
        }

        sealed class Edit
        {
            readonly IPtp camera;
            readonly Snapshot before, goal;
            readonly int number;
            readonly Stack<Action> undo=new Stack<Action>();
            public bool Attempted { get {return undo.Count!=0;} }

            public Edit(IPtp c,Snapshot snapshot)
            {
                camera=c; before=snapshot; number=before.Bank;
                goal=new Snapshot {Bank=number,Label=before.Label,Raw=new Dictionary<uint,int>(before.Raw)};
            }

            // Verify each dependent change before proceeding, then check the
            // entire block afterward in case a later write reset earlier values.
            int Put(uint code,int value)
            {
                CheckSelected(camera,number);
                Set(camera,code,value);
                int actual=Value(camera,code);
                if(actual!=value && !(code==Grain && value==1 && Off(actual)))
                    throw new IOException(L.F("Камера не подтвердила 0x{0:X4}. Задано {1}, прочитано {2}.",
                        code,value,actual));
                return actual;
            }
            void Ensure(uint code,int value)
            {
                if(Value(camera,code)!=value) Put(code,value);
            }
            void Change(uint code,int value)
            {
                int old=before.Raw[code];
                if(value==old) return;
                undo.Push(()=>Ensure(code,old));
                goal.Raw[code]=Put(code,value);
            }
            void Setting(uint code,int menu,int scale=1,int bias=0)
            {
                if(menu!=Keep) Change(code,Wire(menu*scale+bias));
            }
            void Rename(string text)
            {
                CheckSelected(camera,number);
                camera.Write(0x1016,NameBytes(text),Name);
                if(ReadName(camera)!=text) throw new IOException(L.F("Имя C{0} не подтверждено.",number));
            }

            void SetGrain(int target)
            {
                int current=Value(camera,Grain);
                if(target==current) return;
                if(!Off(target)) { Put(Grain,target); return; }
                // Off reads as 6/7 on modern bodies. Never send these as writes.
                if(target!=1 && Large(target)!=Large(current)) Put(Grain,Large(target)?5:2);
                Put(Grain,1);
            }
            void ApplyGrain(Recipe r)
            {
                if(r.Grain==Keep && r.GrainSize==Keep) return;
                int old=before.Raw[Grain];
                int strength=r.Grain==Keep?(Off(old)?0:1+old%2):r.Grain;
                bool large=r.GrainSize==Keep?Large(old):r.GrainSize==1;
                // With grain disabled the size control is inactive.
                if(strength==0 && Off(old)) return;
                int desired=strength==0?1:1+strength+(large?2:0);
                if(desired==old) return;
                undo.Push(()=>SetGrain(old));
                goal.Raw[Grain]=Put(Grain,desired);
            }

            void RestorePair(int mode,int red,int blue,int kelvin)
            {
                if(Value(camera,WB)!=mode) throw new IOException(L.T("Режим ББ изменился во время отката."));
                if(mode==Temperature) Ensure(Kelvin,kelvin);
                Ensure(R,red);
                Ensure(B,blue);
            }

            void ApplyBalance(Recipe r)
            {
                if(r.WB==Keep) return;
                int oldMode=before.Raw[WB];
                if(r.WB!=oldMode)
                {
                    undo.Push(delegate
                    {
                        Ensure(WB,oldMode);
                        RestorePair(oldMode,before.Raw[R],before.Raw[B],before.Raw[Kelvin]);
                    });
                    goal.Raw[WB]=Put(WB,r.WB);
                }
                // Shifts now address the target mode, not the original mode. Take
                // this snapshot *before* changing K, which may reset both axes.
                int targetR=Value(camera,R), targetB=Value(camera,B);
                int targetK=r.WB==Temperature?Value(camera,Kelvin):0;
                bool changeK=r.WB==Temperature && targetK!=r.Kelvin;
                if(changeK && (targetK<2500 || targetK>10000 || targetK%10!=0))
                    throw new IOException(L.T("Не удалось сохранить исходную температуру для отката."));
                goal.Raw[R]=Wire(r.Red); goal.Raw[B]=Wire(r.Blue);
                if(r.WB==Temperature) goal.Raw[Kelvin]=r.Kelvin;
                if(!changeK && targetR==goal.Raw[R] && targetB==goal.Raw[B]) return;
                undo.Push(()=>RestorePair(r.WB,targetR,targetB,targetK));
                if(changeK) Put(Kelvin,r.Kelvin);
                Ensure(R,goal.Raw[R]);
                Ensure(B,goal.Raw[B]);
            }

            public Recipe Apply(Recipe r,bool forceName)
            {
                if(r.WideDR==0 || r.DynamicRange!=Keep || r.Highlights!=Keep || r.Shadows!=Keep)
                    Change(Priority,0);
                Setting(DR,r.DynamicRange);
                Setting(Film,r.Film);
                int film=goal.Raw[Film];
                if(Mono(film))
                {
                    Setting(WC,r.MonoWC,10);
                    Setting(MG,r.MonoMG,10);
                }
                ApplyGrain(r);
                Setting(Chrome,r.Chrome,1,1);
                Setting(ChromeBlue,r.ChromeBlue,1,1);
                ApplyBalance(r);
                Setting(Highlights,r.Highlights,5);
                Setting(Shadows,r.Shadows,5);
                if(!Mono(film) && film!=10) Setting(Color,r.Color,10);
                Setting(Sharpness,r.Sharpness,10);
                if(r.Noise!=Keep) Change(NR,Noise[r.Noise+4]);
                Setting(Clarity,r.Clarity,10);
                if(forceName || r.Name!=Caption(before.Label,number))
                {
                    undo.Push(delegate { if(ReadName(camera)!=before.Label) Rename(before.Label); });
                    Rename(r.Name);
                    goal.Label=r.Name;
                }
                var saved=Snapshot.Capture(camera,number);
                goal.Verify(saved);
                return saved.Decode();
            }

            public string Rollback()
            {
                var errors=new List<string>();
                while(undo.Count>0)
                {
                    var restore=undo.Pop();
                    try { CheckSelected(camera,number); restore(); }
                    catch(Exception e) { errors.Add(e.Message); }
                }
                try { before.Verify(Snapshot.Capture(camera,number)); }
                catch(Exception e) { errors.Add(e.Message); }
                return errors.Count==0?L.T("Исходные значения проверены и восстановлены."):
                    L.F("Полный откат не подтверждён. Проверьте C{0} в камере. {1}",number,errors[0]);
            }
        }
    }
}
