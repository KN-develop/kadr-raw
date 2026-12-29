using System;
using System.IO;
using System.Linq;
using Mock = RawDesk.CameraBankTests.Mock;

namespace RawDesk
{
    internal static class MatrixSyncTests
    {
        static void Assert(bool ok,string reason)
        {
            if(!ok) throw new Exception("Matrix sync: "+reason);
        }

        static void Reject(Action action,string reason)
        {
            try { action(); }
            catch(IOException) { return; }
            throw new Exception("Matrix sync accepted "+reason);
        }

        static MatrixSync Plan(Mock camera,int n)
        {
            var body=CameraBanks.ReadMatrix(camera,n);
            var local=body.Copy();
            local.Name="Local "+n; local.Folder="Recipes"; local.Notes="PC only"; local.Film=3;
            switch(n)
            {
                case 1: local.Pair(4).R=8; break; // Just one inactive pair.
                case 2: local.Kelvin=6300; break;
                case 3: local.WB=Recipe.Shot; break; // Keep mode, same matrix.
                case 4: local.WB=4; break;
                default: local.Kelvin=5800; local.WB=Recipe.Shot; local.Pair(8).B=7; break;
            }
            return new MatrixSync(n,local,body);
        }

        static void Backups(MatrixSync[] plans,bool usb)
        {
            string dir=Path.Combine(Store.Root,"backups");
            foreach(var p in plans)
            {
                var match=Directory.GetFiles(dir,"*"+(usb?"-USB-":"-PC-")+"C"+p.Number+".kadr").Single();
                Assert(Store.Encode(Store.Import(match))==Store.Encode(usb?p.Body:p.Local),"backup C"+p.Number);
            }
        }

        static void Batch()
        {
            var c=CameraBankTests.MatrixCamera();
            var plans=Enumerable.Range(1,7).Select(n=>Plan(c,n)).ToArray();
            Assert(plans[0].DifferentPairs==1 && plans[1].DifferentPairs==0 &&
                plans.Single(p=>!p.ChangesCamera).Number==3,"pair, temperature, mode and keep differences");
            MatrixSync.Backup(plans,false);
            Backups(plans,false);
            bool checkedBackups=false;
            int step=0;
            c.BeforeScalarWrite=(code,value)=>{
                if(!checkedBackups) { Backups(plans,true); checkedBackups=true; }
                if(c.Selected==3) Assert(step>plans.Length && code==0xD199,"unchanged C3 needs only final verification");
            };
            var saved=MatrixSync.Write(c,plans,false,delegate { step++; });
            Assert(checkedBackups && saved.Length==7,"all backups exist before the first write");
            for(int i=0;i<plans.Length;i++)
            {
                var plan=plans[i];
                var expected=plan.Body.Copy();
                expected.Kelvin=plan.Local.Kelvin; expected.Shifts=plan.Local.Copy().Shifts;
                if(plan.Local.WB!=Recipe.Shot) expected.WB=plan.Local.WB;
                Assert(Store.Encode(expected)==Store.Encode(saved[i]) &&
                    Store.Encode(expected)==Store.Encode(CameraBanks.ReadMatrix(c,plan.Number)),
                    "WB only, original shooting settings in C"+plan.Number);
                Assert(Store.Encode(MatrixSync.ActiveOnly(saved[i]))==Store.Encode(CameraBanks.Read(c,plan.Number)),
                    "quick cache C"+plan.Number);
                var restored=MatrixSync.WithBalance(plan.Local,plan.Body);
                Assert(restored.Name==plan.Local.Name && restored.Folder==plan.Local.Folder &&
                    restored.Notes==plan.Local.Notes && restored.Film==3 && restored.WB==plan.Body.WB &&
                    restored.Kelvin==plan.Body.Kelvin && Store.Encode(restored.Shifts)==Store.Encode(plan.Body.Shifts),
                    "import preserves local recipe C"+plan.Number);
            }
        }

        static void Single()
        {
            var c=CameraBankTests.MatrixCamera();
            var p=Plan(c,1);
            var saved=MatrixSync.Write(c,new[]{p},true,delegate {}).Single();
            Assert(saved.Film==p.Local.Film && saved.Name==p.Local.Name && saved.Pair(4).R==8,
                "explicit single-bank save includes shooting settings");
        }

        static void BackupFailure()
        {
            var c=CameraBankTests.MatrixCamera();
            var plans=new[]{Plan(c,1),Plan(c,2)};
            File.WriteAllText(Path.Combine(Store.Root,"backups"),"cannot create backup folder");
            c.Writes.Clear();
            Reject(()=>MatrixSync.Write(c,plans,false,delegate {}),"missing backup");
            Assert(c.Writes.Count==0,"camera touched after backup failure");
        }

        static void InterruptedBatch(Action<Mock> interrupt,bool externalEdit)
        {
            var c=CameraBankTests.MatrixCamera();
            var plans=new[]{Plan(c,1),Plan(c,2)};
            int calls=0;
            bool committed=false;
            Reject(()=>MatrixSync.Write(c,plans,false,delegate {
                if(++calls!=2) return;
                committed=c.Pairs[1][4][0]==8;
                interrupt(c);
            }),"interrupted batch");
            Assert(committed && c.Selected==4,"first change committed and selector restored");
            var first=plans[0].Body.Copy();
            if(externalEdit)
            {
                // A concurrent edit makes it unsafe to roll C1 back to the old snapshot.
                first.Pair(4).R=8; first.Pair(6).B=9;
            }
            Assert(Store.Encode(CameraBanks.ReadMatrix(c,1))==Store.Encode(first) &&
                Store.Encode(CameraBanks.ReadMatrix(c,2))==Store.Encode(plans[1].Body),
                "restore unchanged banks and leave concurrent edits intact");
            Backups(plans,true);
        }

        internal static void Check()
        {
            string prior=Store.Root;
            foreach(var run in new Action[] {
                Batch, Single, BackupFailure,
                ()=>InterruptedBatch(c=>c.Fail=0xD19C,false),
                ()=>InterruptedBatch(c=>{throw new IOException("stopped between banks");},false),
                ()=>InterruptedBatch(c=>c.Pairs[1][6][1]=9,true)
            })
            {
                var dir=Directory.CreateDirectory(Path.Combine("build","matrix-"+Guid.NewGuid().ToString("N")));
                Store.Root=dir.FullName;
                try { run(); }
                finally { Store.Root=prior; dir.Delete(true); }
            }
            Console.WriteLine("Matrix sync OK: PC and USB backups, selective transfers, batch verification and rollback.");
        }
    }
}
