using System;
using System.IO;
using System.Windows;

namespace RawDesk
{
    // The editor and renderer share one map. Guide points use fractions of the
    // frame, whereas Sample works directly with zero-based pixel centres.
    internal sealed class PerspectiveMap
    {
        readonly double w,h,cx,cy,xx,xy,yx,yy,zx,zy,zoom,radial;

        internal PerspectiveMap(Perspective p,double width,double height,double extentX=0,double extentY=0)
        {
            if(p==null || !p.Valid || !(width>0 && height>0))
                throw new InvalidDataException(L.T("Проверьте границы и угол кадрирования."));
            w=width; h=height;
            double shiftX=w*p.OffsetX/200,shiftY=h*p.OffsetY/200;
            cx=(w-1)*.5+shiftX; cy=(h-1)*.5+shiftY;

            // Undo clockwise rotation in physical pixels, then undo the aspect
            // change. The fitted homography acts on [-1,1] along each axis.
            double angle=p.Rotate*Math.PI/180,cos=Math.Cos(angle),sin=Math.Sin(angle);
            double aspect=Math.Exp(Math.Log(2)*p.Aspect/200);
            double ax=2*cos/(w*aspect),ay=2*sin/(w*aspect);
            double bx=-2*sin*aspect/h,by=2*cos*aspect/h;
            double det=1-p.A*p.B;
            xx=(ax-p.A*bx)/det; xy=(ay-p.A*by)/det;
            yx=(bx-p.B*ax)/det; yy=(by-p.B*ay)/det;
            // A second perspective correction after auto alignment changes
            // only the denominator. Positive values narrow the right/bottom.
            zx=p.P*xx+p.Q*yx+.004*(p.Horizontal*ax+p.Vertical*bx);
            zy=p.P*xy+p.Q*yy+.004*(p.Horizontal*ay+p.Vertical*by);

            // Inverse radial expansion compresses wide-angle edges, up to 40%
            // at the original corner radius. Zoom and pan follow projection.
            double k=.004*p.Projection*4/(w*w+h*h);
            zoom=p.Scale*.01;
            if(p.Constrain)
            {
                // A sample lies inside the source iff
                // (max(|u|,|v|)+z)*(1+k*r²/zoom²) <= zoom. Both factors
                // attain their individual maxima at corners of the canvas.
                // Bounding them separately covers even curved edges after pan.
                double rx=Math.Max(w*.5,extentX),ry=Math.Max(h*.5,extentY);
                double limit=0;
                for(int i=-1;i<=1;i+=2)
                for(int j=-1;j<=1;j+=2)
                {
                    double x=i*rx-shiftX,y=j*ry-shiftY;
                    double span=Math.Max(Math.Abs(xx*x+xy*y),Math.Abs(yx*x+yy*y));
                    limit=Math.Max(limit,span+zx*x+zy*y);
                }
                zoom=Math.Max(zoom,limit);
                double curve=k*((rx+Math.Abs(shiftX))*(rx+Math.Abs(shiftX))+
                                (ry+Math.Abs(shiftY))*(ry+Math.Abs(shiftY)));
                if(limit*(1+curve/(zoom*zoom))>zoom)
                {
                    double low=zoom,high=limit*(1+curve/(zoom*zoom));
                    for(int i=0;i<40;i++)
                    {
                        double mid=(low+high)*.5;
                        if(limit*(1+curve/(mid*mid))>mid) low=mid;
                        else high=mid;
                    }
                    zoom=high;
                }
            }
            radial=k/(zoom*zoom);
        }

        internal bool Sample(double x,double y,out double sx,out double sy)
        {
            x-=cx; y-=cy;
            double factor=1+radial*(x*x+y*y);
            double u=(xx*x+xy*y)*factor,v=(yx*x+yy*y)*factor;
            double d=zoom-(zx*x+zy*y)*factor;
            double edge=d*(1+1e-12);
            if(!(d>0 && Math.Abs(u)<=edge && Math.Abs(v)<=edge))
            {
                sx=sy=0;
                return false;
            }
            double inverse=.5/d;
            sx=(u*inverse+.5)*w-.5;
            sy=(v*inverse+.5)*h-.5;
            return true;
        }

        static bool Inside(Point point)
        {
            return point.X>=0 && point.X<=1 && point.Y>=0 && point.Y<=1;
        }

        // Keep guides touching an exact edge editable across resolutions.
        static double Fraction(double value)
        {
            if(value<0 && value> -1e-10) return 0;
            if(value>1 && value<1+1e-10) return 1;
            return value;
        }

        internal bool Inverse(Point output,out Point source)
        {
            double x,y;
            source=new Point();
            if(!Inside(output) || !Sample(output.X*w-.5,output.Y*h-.5,out x,out y)) return false;
            source=new Point(Fraction((x+.5)/w),Fraction((y+.5)/h));
            return true;
        }

        internal bool Forward(Point source,out Point output)
        {
            output=new Point();
            if(!Inside(source)) return false;
            double u=2*source.X-1,v=2*source.Y-1,det=xx*yy-xy*yx;
            double x=(yy*u-xy*v)/det,y=(xx*v-yx*u)/det;
            double d=1+zx*x+zy*y;
            if(d<=0) return false;
            double scale=zoom/d;
            if(radial!=0)
            {
                // Only guide endpoints need this cubic inverse. It is
                // monotonic and bracketed by the undistorted radius.
                double low=0,high=scale,k=radial*(x*x+y*y);
                for(int i=0;i<48;i++)
                {
                    double mid=(low+high)*.5;
                    if(mid*(1+k*mid*mid)<scale) low=mid;
                    else high=mid;
                }
                scale=(low+high)*.5;
            }
            output=new Point(Fraction((x*scale+cx+.5)/w),Fraction((y*scale+cy+.5)/h));
            return Inside(output);
        }
    }
}
