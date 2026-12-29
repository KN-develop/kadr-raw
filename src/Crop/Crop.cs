namespace RawDesk
{
    // Fractions of the upright frame after quarter turns. The fine rotation
    // pivots around its centre, keeping this coordinate system unchanged.
    internal sealed class Crop
    {
        public double Left,Top,Width=1,Height=1,Angle;
        public int Turns;
        public bool FlipX,FlipY;
        public string Aspect="original";
        public bool IsEmpty
        {
            get { return Left==0 && Top==0 && Width==1 && Height==1 && Angle==0 &&
                Turns==0 && !FlipX && !FlipY; }
        }
        public Crop Copy() { return (Crop)MemberwiseClone(); }
    }
}
