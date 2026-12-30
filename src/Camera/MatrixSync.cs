using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RawDesk
{
    // Keep the full, freshly read snapshot separate from the quick USB cache.
    // A zero in a quick snapshot can mean "not read", so never use it for undo.
    internal sealed class MatrixSync
    {
        internal readonly int Number;
        internal readonly Recipe Local, Body;

        internal MatrixSync(int number,Recipe local,Recipe body)
        {
            Number=number;
            Local=local.Copy();
            Body=body.Copy();
        }

        internal static Recipe WithBalance(Recipe target,Recipe source)
        {
            var result=target.Copy();
            result.WB=source.WB;
            result.Kelvin=source.Kelvin;
            foreach(var pair in result.Shifts)
            {
                var value=source.Pair(pair.Mode);
                pair.R=value.R; pair.B=value.B;
            }
            return result;
        }

        // The existing one-pair writer compares its expected value with Read().
        internal static Recipe ActiveOnly(Recipe full)
        {
            var result=full.Copy();
            foreach(var pair in result.Shifts)
                if(pair.Mode!=result.WB) pair.R=pair.B=0;
            return result;
        }

        internal static bool MatchesQuick(Recipe full,Recipe quick)
        {
            var visible=ActiveOnly(full);
            if(quick.HiddenKelvin) visible.Kelvin=quick.Kelvin;
            return visible.Name==quick.Name && visible.SameAdjustments(quick);
        }

        internal int DifferentPairs
        {
            get { return Local.Shifts.Count(p=>p.R!=Body.Pair(p.Mode).R || p.B!=Body.Pair(p.Mode).B); }
        }

        internal bool ChangesCamera
        {
            get { return DifferentPairs!=0 || Local.Kelvin!=Body.Kelvin || (Local.WB!=Recipe.Shot && Local.WB!=Body.WB); }
        }

        internal static void Backup(MatrixSync[] banks,bool camera)
        {
            string prefix=DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+(camera?"-USB-":"-PC-");
            foreach(var bank in banks)
            {
                string path=Path.Combine(Store.Root,"backups",prefix+"C"+bank.Number+".kadr");
                var original=camera?bank.Body:bank.Local;
                Store.Save(path,new PresetFile {Format="KADR/1",Preset=original});
                if(Store.Encode(Store.Import(path))!=Store.Encode(original))
                    throw new IOException(L.F("Не удалось проверить резервную копию C{0}.",bank.Number));
            }
        }

        // A multi-bank operation only transfers WB. A complete shooting recipe
        // (including its name) is allowed solely through the single-bank dialog.
        internal static Recipe[] Write(IPtp camera,MatrixSync[] banks,bool includeSettings,Action<string> progress)
        {
            if(banks.Length==0 || (includeSettings && banks.Length!=1) ||
                banks.Select(b=>b.Number).Distinct().Count()!=banks.Length)
                throw new ArgumentException("banks");
            Backup(banks,true);
            var saved=new Recipe[banks.Length];
            var changed=new Stack<int>();
            try
            {
                for(int i=0;i<banks.Length;i++)
                {
                    var bank=banks[i];
                    progress(L.F("Запись и проверка C{0}…",bank.Number));
                    if(!includeSettings && !bank.ChangesCamera) { saved[i]=bank.Body; continue; }
                    var draft=includeSettings ? bank.Local :
                        WithBalance(new Recipe {Name=bank.Body.Name},bank.Local);
                    saved[i]=CameraBanks.SaveMatrix(camera,bank.Number,draft,bank.Body);
                    changed.Push(i);
                }
                // Later writes must not have affected previously verified slots.
                if(banks.Length>1)
                    for(int i=0;i<banks.Length;i++)
                    {
                        int number=banks[i].Number;
                        progress(L.F("Повторная проверка ББ в C{0}…",number));
                        if(Store.Encode(CameraBanks.ReadMatrix(camera,number))!=Store.Encode(saved[i]))
                            throw new IOException(L.F("После записи других банков изменился C{0}.",number));
                    }
                return saved;
            }
            catch(Exception failure)
            {
                if(changed.Count==0) throw;
                var errors=new List<string>();
                foreach(int i in changed)
                {
                    var bank=banks[i];
                    try
                    {
                        // Never overwrite an unexpected change while unwinding.
                        var undo=WithBalance(new Recipe {Name=bank.Body.Name},bank.Body);
                        var restored=CameraBanks.SaveMatrix(camera,bank.Number,undo,saved[i]);
                        if(Store.Encode(restored)!=Store.Encode(bank.Body))
                            throw new IOException(L.F("Не удалось проверить восстановление C{0}.",bank.Number));
                    }
                    catch(Exception e) { errors.Add("C"+bank.Number+" · "+e.Message); }
                }
                string status=errors.Count==0?L.T("Ранее записанные банки восстановлены."):
                    L.F("Полный откат не подтверждён. Проверьте камеру и копии в data/backups.\n{0}",string.Join("\n",errors));
                throw new IOException(failure.Message+"\n"+status,failure);
            }
        }
    }
}
