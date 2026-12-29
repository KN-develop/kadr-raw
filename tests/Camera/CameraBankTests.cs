using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace RawDesk
{
    internal static class CameraBankTests
    {
        static void Assert(bool value,string label)
        {
            if(!value) throw new Exception("Camera banks: "+label);
        }
        static void Reject(Action operation,string label)
        {
            try { operation(); }
            catch(IOException) { return; }
            catch(InvalidDataException) { return; }
            catch(InvalidOperationException) { return; }
            throw new Exception("Camera banks: accepted "+label);
        }

        // A simulated camera. No discovery, COM calls or writes to real devices.
        internal sealed class Mock : IPtp
        {
            public string Model {get;set;}
            public string DeviceId {get;set;}
            public int Reads;
            public bool Disposed;
            public int Selected=4;
            public readonly string[] Names={"","First","","Third","Fourth","Fifth","Sixth","Seventh"};
            public readonly Dictionary<uint,int>[] Values=new Dictionary<uint,int>[8];
            public readonly Dictionary<int,int[]>[] Pairs=new Dictionary<int,int[]>[8];
            public List<uint> Writes=new List<uint>();
            public uint Fail,Ignore;
            public bool IgnoreSelect, FailNameRead, HideInactiveKelvin;
            public Action<uint> BeforeRead;
            public Action<uint,int> BeforeScalarWrite;
            public Mock()
            {
                Model="X-T30 II";
                for(int n=1;n<8;n++)
                {
                    int wb=n==1?0x8021:n==7?4:2;
                    Values[n]=new Dictionary<uint,int> {
                        {0xD190,n==1?65535:100},{0xD191,0},{0xD192,17},{0xD193,n==7?20:0},{0xD194,0},
                        {0xD195,7},{0xD196,2},{0xD197,2},{0xD199,wb},{0xD19C,10000},
                        {0xD19D,65526},{0xD19E,0},{0xD19F,10},{0xD1A0,0},
                        {0xD1A1,n==1?32768:16384},{0xD1A2,20},{0xD1A3,1}
                    };
                    Pairs[n]=Recipe.Modes.ToDictionary(mode=>mode,mode=>new[]{1,2});
                    Pairs[n][wb]=n==7?new[]{9,-9}:new[]{-3,-1};
                }
            }
            public void Dispose() { Disposed=true; }
            public void Command(ushort op,params uint[] args) { throw new Exception("unexpected command"); }
            public byte[] Read(ushort op,params uint[] args)
            {
                Reads++;
                Assert(op==0x1015,"read operation");
                uint code=args.Single();
                if(BeforeRead!=null) BeforeRead(code);
                var fields=Values[Selected];
                if(code==0xD18D)
                {
                    if(FailNameRead) return new byte[]{5,1};
                    string name=Names[Selected];
                    return new[]{(byte)(name.Length+1)}.Concat(Encoding.Unicode.GetBytes(name+"\0")).ToArray();
                }
                int value;
                if(code==0xD18C) value=Selected;
                else if(code==Kelvin && HideInactiveKelvin && fields[WB]!=0x8007) value=0;
                else if(code==0xD19A || code==0xD19B) value=Pairs[Selected][fields[0xD199]][code-0xD19A];
                else value=fields[code];
                return BitConverter.GetBytes(unchecked((ushort)value));
            }
            public void Write(ushort op,byte[] data,params uint[] args)
            {
                Assert(op==0x1016,"write operation");
                uint code=args.Single();
                if(code==0xD18C)
                {
                    if(Ignore==code) { Ignore=0; return; }
                    if(!IgnoreSelect) Selected=BitConverter.ToUInt16(data,0);
                    return;
                }
                Writes.Add(code);
                if(BeforeScalarWrite!=null && code!=0xD18D) BeforeScalarWrite(code,BitConverter.ToUInt16(data,0));
                if(code==Fail) { Fail=0; throw new IOException("injected failure"); }
                if(code==Ignore) { Ignore=0; return; }
                if(code==0xD18D)
                {
                    Assert(data.Length==data[0]*2+1 && data.Last()==0 && data[data.Length-2]==0,"name frame");
                    Names[Selected]=Encoding.Unicode.GetString(data,1,data.Length-3);
                    return;
                }
                Assert(data.Length==2,"scalar size");
                int v=BitConverter.ToUInt16(data,0);
                var fields=Values[Selected];
                var pair=Pairs[Selected][fields[0xD199]];
                if(code==0xD19A || code==0xD19B)
                {
                    pair[code-0xD19A]=BitConverter.ToInt16(data,0); return;
                }
                if(code==0xD19C)
                {
                    Assert(fields[0xD199]==0x8007,"temperature outside Kelvin mode");
                    pair[0]=pair[1]=0;
                }
                if(code==0xD195)
                {
                    Assert(v>=1 && v<=5,"non-writable grain value");
                    if(v==1) v=new[]{4,5,7}.Contains(fields[code])?7:6;
                }
                if(code==0xD190 || code==0xD19D || code==0xD19E)
                    Assert(fields[0xD191]==0,"priority gate");
                Assert(fields.ContainsKey(code) && code!=0xD1A3,"unsupported property");
                fields[code]=v;
            }
        }

        public static int Main() { Check(); return 0; }
        public static void Check()
        {
            var c=new Mock();
            var all=CameraBanks.ReadAll(c);
            Assert(c.Selected==4 && c.Writes.Count==0 && all.Length==7,"non-destructive scan");
            Assert(CameraBanks.ReadNames(c).SequenceEqual(all.Select(r=>r.Name)) && c.Selected==4,"names");
            Assert(all[1].Name=="C2" && all[3].Name=="Fourth","empty and nonempty names");
            Assert(all[0].WB==0x8021 && all[0].DynamicRange==Recipe.Shot && all[0].Noise==-4,"unsigned values");
            Assert(all[6].MonoWC==2 && all[6].Red==9 && all[6].Blue==-9,"axes and monochrome");
            Assert(all[3].Noise==-2 && all[3].Red==-3 && all[3].Blue==-1 && all[3].Highlights==-2 &&
                all[3].Color==1 && all[3].Clarity==2 && all[3].LensModulation==1 &&
                all[3].Grain==0 && all[3].GrainSize==1 && all[3].ChromeBlue==1,"scales");
            CameraBanks.Save(c,1,all[0].Copy(),all[0]);
            Assert(c.Writes.Count==0 && c.Selected==4,"no-op save");
            CameraBanks.Save(c,1,all[0].Copy(),all[0],true);
            Assert(c.Writes.SequenceEqual(new uint[]{0xD18D}),"explicit same-name hardware check");
            c.Writes.Clear();
            Recipe desired=all[1].Copy();
            desired.Name="Test 2"; desired.Film=11; desired.Highlights=1;
            desired.WB=0x8007; desired.Kelvin=5400; desired.Red=2; desired.Blue=-6;
            desired.Grain=1; desired.GrainSize=0; desired.Noise=2; desired.Clarity=-1;
            desired.Color=-2; desired.Chrome=2; desired.DynamicRange=200;
            desired.Pair(2).R=8;
            var saved=CameraBanks.Save(c,2,desired,all[1]);
            Assert(saved.Name==desired.Name && saved.WB==desired.WB && saved.Kelvin==5400 &&
                saved.Red==2 && saved.Blue==-6 && saved.Film==11 && saved.Highlights==1 && saved.Noise==2,"save");
            Assert(c.Pairs[2][2][0]==-3 && c.Pairs[2][2][1]==-1 && c.Pairs[1][0x8007][0]==1 &&
                c.Selected==4 && c.Values[2][0xD1A1]==0 && c.Values[2][0xD19D]==5,"isolation");
            Assert(c.Writes.IndexOf(0xD199)<c.Writes.IndexOf(0xD19C) &&
                c.Writes.IndexOf(0xD19C)<c.Writes.IndexOf(0xD19A),"Kelvin order");
            c.Writes.Clear();
            Reject(()=>CameraBanks.Save(c,2,desired,all[1]),"stale snapshot");
            Reject(()=>CameraBanks.Save(c,8,desired,all[1]),"bank number");
            Reject(()=>CameraBanks.ValidateName("Камера"),"unsupported name");
            Reject(()=>CameraBanks.ValidateName(new string('t',26)),"long name");
            Assert(c.Writes.Count==0 && c.Selected==4,"no writes for conflicts");
            c.IgnoreSelect=true;
            Reject(()=>CameraBanks.Save(c,2,desired,saved),"selection not acknowledged");
            Assert(c.Writes.Count==0,"wrong slot");
            c.IgnoreSelect=false; c.FailNameRead=true;
            Reject(()=>CameraBanks.ReadAll(c),"malformed name");
            Assert(c.Selected==4,"failed read must restore selector");

            foreach(uint failure in new uint[]{0xD192,0xD19C,0xD19B,0xD1A2,0xD18D})
            {
                c=new Mock {Fail=failure};
                Reject(()=>CameraBanks.Save(c,2,desired,all[1]),"partial transfer");
                Assert(c.Pairs[2][0x8007].SequenceEqual(new[]{1,2}) && c.Pairs[2][2].SequenceEqual(new[]{-3,-1}),
                    "restore both the target and original shifts");
                Assert(c.Selected==4 && c.Values[2][0xD195]==7 && c.Values[2][0xD19C]==10000 &&
                    Store.Encode(CameraBanks.Read(c,2))==Store.Encode(all[1]),"full rollback after "+failure.ToString("X4"));
            }
            c=new Mock {Ignore=0xD19B};
            Reject(()=>CameraBanks.Save(c,2,desired,all[1]),"ignored setting");
            Assert(c.Selected==4 && Store.Encode(CameraBanks.Read(c,2))==Store.Encode(all[1]),"ignored write rollback");
            c=new Mock(); c.Values[2][0xD191]=2;
            var priority=CameraBanks.Read(c,2);
            CameraBanks.Save(c,2,desired,priority);
            Assert(c.Writes.First()==0xD191,"disable priority before DR");
            Console.WriteLine("Camera banks OK: selector, names, ordered deltas, signed axes, stale state, readback and rollback.");
            MatrixRoundTrip();
            MatrixReadFailures();
            MatrixWriteFailures();
            MatrixSelectorFailures();
            Console.WriteLine("Camera WB matrices OK: 98 pairs, Kelvin, mode restoration, isolation, verification and rollback.");
        }

        const uint WB=0xD199, R=0xD19A, B=0xD19B, Kelvin=0xD19C;

        internal static Mock MatrixCamera()
        {
            var c=new Mock();
            // Distinct pairs across all seven banks, including both signed limits.
            int id=0;
            for(int n=1;n<=7;n++)
            {
                c.Values[n][Kelvin]=2500+100*n;
                foreach(int mode in Recipe.Modes)
                {
                    c.Pairs[n][mode]=new[]{id%19-9,3*(id/19)-9};
                    id++;
                }
            }
            c.Values[5][WB]=0x8007;
            return c;
        }

        // Check the simulated device directly, independently of the read and write codecs.
        static string DeviceState(Mock c,int except=0)
        {
            return Store.Encode(new {
                c.Selected,
                Banks=Enumerable.Range(1,7).Where(n=>n!=except).Select(n=>new {
                    Name=c.Names[n], Fields=c.Values[n].OrderBy(p=>p.Key).ToArray(),
                    Pairs=Recipe.Modes.Select(m=>c.Pairs[n][m]).ToArray()
                }).ToArray()
            });
        }

        static void CheckMatrix(Mock c,int bank,Recipe r)
        {
            Assert(r.WB==c.Values[bank][WB] && r.Kelvin==c.Values[bank][Kelvin],"WB and K in C"+bank);
            foreach(int mode in Recipe.Modes)
            {
                var pair=r.Pair(mode);
                Assert(c.Pairs[bank][mode].SequenceEqual(new[]{pair.R,pair.B}),"pair in C"+bank+" mode "+mode);
            }
        }

        static Recipe ChangedMatrix(Recipe original,int mode)
        {
            var r=original.Copy();
            r.WB=mode; r.Kelvin=6200; r.Name="Matrix"; r.Film=11; r.Clarity=-2;
            foreach(var pair in r.Shifts)
            {
                pair.R=pair.R==9?-9:pair.R+1;
                pair.B=pair.B==-9?9:pair.B-1;
            }
            return r;
        }

        static void MatrixRoundTrip()
        {
            var c=MatrixCamera();
            for(int n=1;n<=7;n++)
            {
                c.Writes.Clear();
                string before=DeviceState(c);
                var original=CameraBanks.ReadMatrix(c,n);
                CheckMatrix(c,n,original);
                Assert(c.Writes.All(code=>code==WB) && DeviceState(c)==before,"temporary mode changes only");
                var desired=ChangedMatrix(original,n==4?Recipe.Shot:n==6?0x8007:0x8006);
                var expected=desired.Copy();
                if(expected.WB==Recipe.Shot) expected.WB=original.WB;
                Array.Reverse(desired.Shifts); // Mode, not array position, identifies the pair.
                string others=DeviceState(c,n);
                var saved=CameraBanks.SaveMatrix(c,n,desired,original);
                CheckMatrix(c,n,expected);
                Assert(DeviceState(c,n)==others && Store.Encode(saved)==Store.Encode(expected) &&
                    Store.Encode(CameraBanks.ReadMatrix(c,n))==Store.Encode(expected),"full save and reread C"+n);
            }

            c.HideInactiveKelvin=true;
            var current=CameraBanks.ReadMatrix(c,2);
            CheckMatrix(c,2,current);
            c.Writes.Clear();
            CameraBanks.SaveMatrix(c,2,current.Copy(),current);
            Assert(c.Writes.All(code=>code==WB),"unchanged matrix avoids unnecessary writes");
            var temperature=current.Copy();
            temperature.Kelvin=4500;
            var full=CameraBanks.SaveMatrix(c,2,temperature,current);
            CheckMatrix(c,2,temperature); // K resets both axes even when the requested shifts are unchanged.
            var quick=MatrixSync.ActiveOnly(full);
            CheckMatrix(c,2,CameraBanks.ReadMatrix(c,2,quick));
            CameraBanks.Save(c,2,quick,quick);
            c.Values[2][Kelvin]=4800;
            Reject(()=>CameraBanks.SaveMatrix(c,2,temperature,full),"stale hidden temperature");
            c.Pairs[2][full.WB][0]=0;
            c.Writes.Clear();
            Reject(()=>CameraBanks.ReadMatrix(c,2,quick),"stale quick snapshot");
            Assert(c.Writes.Count==0,"switched modes after a quick conflict");
        }

        static void MatrixSelectorFailures()
        {
            foreach(bool persistent in new[]{false,true})
            {
                var c=MatrixCamera();
                var before=CameraBanks.ReadMatrix(c,2);
                var desired=ChangedMatrix(before,4);
                c.BeforeScalarWrite=(code,value)=>{
                    if(code!=R) return;
                    c.BeforeScalarWrite=null;
                    if(persistent) c.IgnoreSelect=true;
                    else c.Ignore=0xD18C;
                };
                if(persistent)
                {
                    Reject(()=>CameraBanks.SaveMatrix(c,2,desired,before),"failed selector restoration after verification");
                    Assert(c.Selected==2 && Store.Encode(CameraBanks.ReadMatrix(c,2))==Store.Encode(before),
                        "undo current bank even when the original selector cannot be restored");
                }
                else
                {
                    var actual=CameraBanks.SaveMatrix(c,2,desired,before);
                    Assert(c.Selected==4 && c.Ignore==0 && Store.Encode(actual)==Store.Encode(desired),
                        "retry lost selector write");
                }
            }
        }

        static void RejectScan(Mock c,string label)
        {
            string before=DeviceState(c);
            Reject(()=>CameraBanks.ReadMatrix(c,2),label);
            Assert(c.Writes.All(code=>code==WB) && DeviceState(c)==before,"scan cleanup after "+label);
        }

        static void MatrixReadFailures()
        {
            var c=MatrixCamera(); c.Ignore=WB;
            RejectScan(c,"ignored mode change");
            c=MatrixCamera(); c.Pairs[2][0x800A][0]=10;
            RejectScan(c,"invalid inactive shift");
            c=MatrixCamera(); c.Values[2][Kelvin]=0;
            RejectScan(c,"missing temperature");
            c=MatrixCamera();
            c.BeforeRead=code=>{
                if(code!=B || c.Values[2][WB]!=0x8008) return;
                c.BeforeRead=null;
                throw new IOException("lost read after mode change");
            };
            RejectScan(c,"interrupted scan");
            c=MatrixCamera();
            int initial=c.Values[2][WB];
            c.BeforeScalarWrite=(code,value)=>{
                if(code!=WB || value!=initial || c.Values[2][WB]==initial) return;
                c.BeforeScalarWrite=null; c.Fail=WB;
            };
            RejectScan(c,"failed first attempt to restore WB");
        }

        static void MatrixWriteFailures()
        {
            var c=MatrixCamera();
            var original=CameraBanks.ReadMatrix(c,2);
            var desired=ChangedMatrix(original,4);
            c.Pairs[2][0x8008][0]++;
            string changed=DeviceState(c);
            Reject(()=>CameraBanks.SaveMatrix(c,2,desired,original),"stale inactive pair");
            Assert(c.Writes.All(code=>code==WB) && DeviceState(c)==changed,"stale scan must not overwrite edits");
            c.Pairs[2][0x8008][0]--;
            string before=DeviceState(c);
            foreach(uint failure in new uint[]{R,B,Kelvin,0xD1A2,0xD18D})
            {
                c.Fail=failure;
                Reject(()=>CameraBanks.SaveMatrix(c,2,desired,original),"partial matrix write");
                Assert(c.Fail==0 && DeviceState(c)==before,"matrix rollback after "+failure.ToString("X4"));
            }
            c.Ignore=B;
            Reject(()=>CameraBanks.SaveMatrix(c,2,desired,original),"ignored shift");
            Assert(c.Ignore==0 && DeviceState(c)==before,"ignored shift rollback");

            // The camera acknowledges a new shift but loses it when switching away.
            const int hidden=0x8003;
            c.BeforeScalarWrite=(code,value)=>{
                if(code!=WB || value==hidden || c.Values[2][WB]!=hidden ||
                    c.Pairs[2][hidden][0]!=desired.Pair(hidden).R) return;
                c.BeforeScalarWrite=null;
                c.Pairs[2][hidden][0]=original.Pair(hidden).R;
            };
            Reject(()=>CameraBanks.SaveMatrix(c,2,desired,original),"late loss of an inactive shift");
            Assert(c.BeforeScalarWrite==null && DeviceState(c)==before,"verify again after switching modes");

            c=MatrixCamera();
            foreach(int mode in Recipe.Modes) c.Pairs[2][mode]=c.Pairs[2][2];
            original=CameraBanks.ReadMatrix(c,2);
            desired=ChangedMatrix(original,4);
            desired.Pair(hidden).R=7;
            before=DeviceState(c);
            Reject(()=>CameraBanks.SaveMatrix(c,2,desired,original),"shared shift across modes");
            Assert(DeviceState(c)==before,"restore shared shift and other settings");
        }
    }
}
