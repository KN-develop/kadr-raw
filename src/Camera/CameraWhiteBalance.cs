using System;
using System.IO;
using System.Linq;

namespace RawDesk
{
    // Read the bank currently addressed by PTP. This never selects a different
    // slot or changes the body's white balance to inspect its other shifts.
    internal static class CameraWhiteBalance
    {
        static int Value(IPtp camera,uint property,bool signed=false)
        {
            byte[] data=camera.Read(0x1015,property);
            if(data==null || data.Length!=2)
                throw new InvalidDataException(L.F("Неизвестный формат ББ камеры, поле 0x{0:X4}.",property));
            if(signed) return BitConverter.ToInt16(data,0);
            return BitConverter.ToUInt16(data,0);
        }

        public static Recipe Read(IPtp camera)
        {
            int bank=Value(camera,0xD18C), mode=Value(camera,0xD199);
            if(bank<1 || bank>7 || !Recipe.Modes.Contains(mode))
                throw new InvalidDataException(L.T("Камера не сообщила режим ББ для C1–C7."));
            var result=new Recipe {Name="C"+bank,WB=mode};
            if(mode==0x8007) result.Kelvin=Value(camera,0xD19C);
            result.Red=Value(camera,0xD19A,true);
            result.Blue=Value(camera,0xD19B,true);
            if(bank!=Value(camera,0xD18C) || mode!=Value(camera,0xD199))
                throw new IOException(L.T("Во время чтения изменились настройки камеры. Повторите операцию."));
            result.Check();
            return result;
        }
    }
}
