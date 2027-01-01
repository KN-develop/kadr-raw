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
        public Perspective Perspective=new Perspective();
        internal Adjustments Edits=new Adjustments();
        public bool HasFraming
        {
            get { return Left!=0 || Top!=0 || Width!=1 || Height!=1 || Angle!=0 || Turns!=0 || FlipX || FlipY; }
        }
        public bool IsEmpty { get { return !HasFraming && Perspective.IsDefault && Edits.IsEmpty; } }
        public bool ChangesPixels { get { return HasFraming || !Perspective.IsIdentity || Edits.ChangesPixels; } }
        public Crop Copy()
        {
            var copy=(Crop)MemberwiseClone();
            copy.Perspective=Perspective.Copy();
            copy.Edits=Edits.Copy();
            return copy;
        }
    }
}
