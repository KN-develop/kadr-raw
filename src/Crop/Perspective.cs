using System;

namespace RawDesk
{
    internal enum PerspectiveMode { Off, Auto, Level, Vertical, Full, Guided }

    // Endpoints are fractions of the upright, uncropped photograph after turns
    // and flips. They do not depend on preview resolution or manual adjustments.
    internal struct GuideLine
    {
        public double X1,Y1,X2,Y2;
        public bool Vertical;
        public GuideLine(double x1,double y1,double x2,double y2,bool vertical)
        {
            X1=x1; Y1=y1; X2=x2; Y2=y2; Vertical=vertical;
        }
        public bool Valid
        {
            get
            {
                return X1>=0 && X1<=1 && X2>=0 && X2<=1 && Y1>=0 && Y1<=1 && Y2>=0 && Y2<=1 &&
                    (Vertical?Y1!=Y2:X1!=X2);
            }
        }
    }

    internal sealed class Perspective
    {
        public PerspectiveMode Mode;
        // The fitted map is saved with the guides. Opening a proof or exporting
        // at a different resolution must never trigger another line detection.
        public double A,B,P,Q;
        public double Vertical,Horizontal,Rotate,Aspect,Scale=100,OffsetX,OffsetY,Projection;
        public bool Constrain=true;
        public GuideLine[] Lines=new GuideLine[0];
        public bool Valid
        {
            get
            {
                if(!(Mode>=PerspectiveMode.Off && Mode<=PerspectiveMode.Guided &&
                    Math.Abs(A)<=2 && Math.Abs(B)<=2 && 1-A*B>=.15 && Math.Abs(P)+Math.Abs(Q)<=.88 &&
                    Math.Abs(Vertical)<=100 && Math.Abs(Horizontal)<=100 && Math.Abs(Rotate)<=10 &&
                    Math.Abs(Aspect)<=100 && Scale>=50 && Scale<=150 && Math.Abs(OffsetX)<=100 &&
                    Math.Abs(OffsetY)<=100 && Projection>=0 && Projection<=100) ||
                    Lines==null || Lines.Length>4) return false;
                int vertical=0;
                foreach(var line in Lines)
                {
                    if(!line.Valid) return false;
                    if(line.Vertical) vertical++;
                }
                return vertical<=2 && Lines.Length-vertical<=2;
            }
        }
        public bool IsIdentity
        {
            get { return A==0 && B==0 && P==0 && Q==0 && Vertical==0 && Horizontal==0 &&
                Rotate==0 && Aspect==0 && Scale==100 && OffsetX==0 && OffsetY==0 && Projection==0; }
        }
        public bool IsDefault
        {
            get { return IsIdentity && Mode==PerspectiveMode.Off && Constrain && Lines.Length==0; }
        }
        internal Perspective Copy()
        {
            var copy=(Perspective)MemberwiseClone();
            if(Lines.Length!=0) copy.Lines=(GuideLine[])Lines.Clone();
            return copy;
        }
        internal void ClearAlignment()
        {
            A=B=P=Q=0;
            Mode=PerspectiveMode.Off;
            Lines=new GuideLine[0];
        }
        // Conjugate the correction by the same rotation/reflection as the photo.
        // This keeps the corrected edges and guide endpoints on the same features.
        internal void Turn(bool right)
        {
            double sign=right?1:-1;
            double old=A; A=-B; B=-old;
            old=P; P=-sign*Q; Q=sign*old;
            old=Horizontal; Horizontal=-sign*Vertical; Vertical=sign*old;
            old=OffsetX; OffsetX=-sign*OffsetY; OffsetY=sign*old;
            Aspect=-Aspect;
            for(int i=0;i<Lines.Length;i++)
            {
                var l=Lines[i];
                Lines[i]=right?new GuideLine(1-l.Y1,l.X1,1-l.Y2,l.X2,!l.Vertical):
                    new GuideLine(l.Y1,1-l.X1,l.Y2,1-l.X2,!l.Vertical);
            }
        }
        internal void Mirror(bool horizontal)
        {
            A=-A; B=-B; Rotate=-Rotate;
            if(horizontal) { P=-P; Horizontal=-Horizontal; OffsetX=-OffsetX; }
            else { Q=-Q; Vertical=-Vertical; OffsetY=-OffsetY; }
            for(int i=0;i<Lines.Length;i++)
            {
                var l=Lines[i];
                Lines[i]=horizontal?new GuideLine(1-l.X1,l.Y1,1-l.X2,l.Y2,l.Vertical):
                    new GuideLine(l.X1,1-l.Y1,l.X2,1-l.Y2,l.Vertical);
            }
        }
    }
}
