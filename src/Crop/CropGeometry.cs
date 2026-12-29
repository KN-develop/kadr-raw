using System;

namespace RawDesk
{
    internal static class CropGeometry
    {
        const double Minimum=12, Epsilon=1e-9;

        // A*x+B*y <= Limit. We use twice the centre's displacement from
        // the image centre, so a rectangle's support uses full dimensions.
        struct Edge
        {
            public readonly double A,B,Limit;
            public Edge(double a,double b,double limit) { A=a; B=b; Limit=limit; }
            public double Dot(double x,double y) { return A*x+B*y; }
            public double Span(double width,double height) { return Math.Abs(A)*width+Math.Abs(B)*height; }
        }

        static Edge[] Edges(Crop c,double w,double h)
        {
            // Screen bounds and both axes of the inverse fine rotation.
            // Quarter turns and flips have already been applied.
            double radians=c.Angle*Math.PI/180, cos=Math.Cos(radians), sin=Math.Sin(radians);
            if(Math.Abs(sin)<1e-12) sin=0; // Avoid an ill-conditioned duplicate of a screen edge.
            return new[] {
                new Edge(1,0,w),new Edge(-1,0,w),new Edge(0,1,h),new Edge(0,-1,h),
                new Edge(cos,sin,w),new Edge(-cos,-sin,w),new Edge(-sin,cos,h),new Edge(sin,-cos,h)
            };
        }

        static bool Finite(double x) { return !double.IsNaN(x) && !double.IsInfinity(x); }
        static bool Valid(Crop c,double w,double h)
        {
            return c!=null && w>0 && h>0 && Finite(w) && Finite(h) &&
                c.Turns>=0 && c.Turns<4 && Math.Abs(c.Angle)<=45 &&
                c.Width>0 && c.Height>0 && Finite(c.Width) && Finite(c.Height) && Finite(c.Left) && Finite(c.Top);
        }
        static double X(Crop c,double w) { return (2*c.Left+c.Width-1)*w; }
        static double Y(Crop c,double h) { return (2*c.Top+c.Height-1)*h; }
        static void SetCentre(Crop c,double w,double h,double x,double y)
        {
            // Roundoff at a touching edge must not create invalid XMP fractions.
            c.Left=Math.Max(0,Math.Min(1-c.Width,(1+x/w-c.Width)*.5));
            c.Top=Math.Max(0,Math.Min(1-c.Height,(1+y/h-c.Height)*.5));
        }
        internal static bool Contains(Crop c,double w,double h)
        {
            if(!Valid(c,w,h) || c.Left<0 || c.Top<0 || c.Left+c.Width>1 || c.Top+c.Height>1) return false;
            double x=X(c,w), y=Y(c,h);
            foreach(var edge in Edges(c,w,h))
                if(edge.Dot(x,y)+edge.Span(c.Width*w,c.Height*h)>edge.Limit+1e-7) return false;
            return true;
        }

        // Clamp the pointer to a convex polygon. The closest point outside
        // the interior lies on one of its edge segments (possibly at a vertex).
        static void Project(Edge[] edges,double targetX,double targetY,ref double x,ref double y)
        {
            bool inside=true;
            foreach(var p in edges)
                if(p.Dot(targetX,targetY)>p.Limit) { inside=false; break; }
            if(inside) { x=targetX; y=targetY; return; }
            double best=double.PositiveInfinity;
            foreach(var p in edges)
            {
                double norm=p.Dot(p.A,p.B);
                if(norm<1e-24) continue;
                double distance=(p.Dot(targetX,targetY)-p.Limit)/norm;
                double px=targetX-distance*p.A, py=targetY-distance*p.B;
                // Clip the line (px,py) + t * (-B,A) to every other half-plane.
                double low=double.NegativeInfinity, high=double.PositiveInfinity;
                foreach(var q in edges)
                {
                    double slope=q.Dot(-p.B,p.A), room=q.Limit-q.Dot(px,py);
                    if(slope>1e-12) high=Math.Min(high,room/slope);
                    else if(slope< -1e-12) low=Math.Max(low,room/slope);
                    else if(room< -Epsilon) { low=double.PositiveInfinity; break; }
                }
                if(low>high+Epsilon || double.IsPositiveInfinity(low)) continue;
                double t=Math.Max(low,Math.Min(0,high));
                px-=t*p.B; py+=t*p.A;
                double dx=px-targetX,dy=py-targetY,d=dx*dx+dy*dy;
                if(d<best) { best=d; x=px; y=py; }
            }
        }

        static void MoveCentre(Crop c,double w,double h,Edge[] edges,double targetX,double targetY)
        {
            for(int i=0;i<edges.Length;i++)
            {
                var p=edges[i];
                edges[i]=new Edge(p.A,p.B,Math.Max(0,p.Limit-p.Span(c.Width*w,c.Height*h)));
            }
            double x=0,y=0;
            Project(edges,targetX,targetY,ref x,ref y);
            SetCentre(c,w,h,x,y);
        }

        internal static void Fit(Crop c,double w,double h,double ratio)
        {
            if(!Valid(c,w,h) || !Finite(ratio) || ratio<0) return;
            double x=X(c,w),y=Y(c,h),width=c.Width*w,height=c.Height*h;
            if(ratio>0)
            {
                if(width/height>ratio) width=height*ratio;
                else height=width/ratio;
            }
            var edges=Edges(c,w,h);
            double scale=1, centredScale=1;
            foreach(var p in edges)
            {
                double span=p.Span(width,height);
                scale=Math.Min(scale,(p.Limit-p.Dot(x,y))/span);
                centredScale=Math.Min(centredScale,p.Limit/span);
            }
            // A previous centre can lie outside the image after rotating it.
            // Only in that case move it to the nearest feasible centre.
            bool move=scale<=1e-12;
            if(move) scale=centredScale;
            c.Width=Math.Min(1,width*scale/w); c.Height=Math.Min(1,height*scale/h);
            if(move) MoveCentre(c,w,h,edges,x,y);
            else SetCentre(c,w,h,x,y);
        }

        internal static void Move(Crop c,double w,double h,double dx,double dy)
        {
            if(!Contains(c,w,h) || !Finite(dx) || !Finite(dy)) return;
            MoveCentre(c,w,h,Edges(c,w,h),X(c,w)+2*dx,Y(c,h)+2*dy);
        }

        internal static void Resize(Crop c,double w,double h,int handleX,int handleY,
            double dx,double dy,double ratio,bool centered)
        {
            if(!Contains(c,w,h) || !Finite(dx) || !Finite(dy) || !Finite(ratio) || ratio<0 ||
                handleX< -1 || handleX>1 || handleY< -1 || handleY>1 || (handleX==0 && handleY==0)) return;
            double width=c.Width*w,height=c.Height*h;
            int sx=centered?0:handleX, sy=centered?0:handleY;
            double anchorX=X(c,w)-sx*width, anchorY=Y(c,h)-sy*height;
            double wantedW=width+handleX*dx*(centered?2:1),wantedH=height+handleY*dy*(centered?2:1);
            var edges=Edges(c,w,h);
            // Substituting centre = anchor + (sx*width, sy*height) turns
            // all image constraints into linear bounds on width and height.
            for(int i=0;i<edges.Length;i++)
            {
                var p=edges[i];
                double a=Math.Abs(p.A)+sx*p.A,b=Math.Abs(p.B)+sy*p.B;
                // Subtraction at an almost parallel boundary can lose precision;
                // the current rectangle is known to satisfy this constraint.
                double room=Math.Max(a*width+b*height,p.Limit-p.Dot(anchorX,anchorY));
                edges[i]=new Edge(a,b,room);
            }
            if(ratio>0)
            {
                // The locked aspect reduces both dimensions to a single scale.
                double u=Math.Min(1,ratio), v=Math.Min(1,1/ratio);
                double size=handleX==0?wantedH/v:handleY==0?wantedW/u:(u*wantedW+v*wantedH)/(u*u+v*v);
                size=Math.Max(Minimum/Math.Min(u,v),size);
                foreach(var p in edges)
                {
                    double rate=p.Dot(u,v);
                    if(rate>0) size=Math.Min(size,p.Limit/rate);
                }
                if(!(size>0)) return;
                width=size*u; height=size*v;
            }
            else
            {
                if(handleX!=0) wantedW=Math.Max(Minimum,wantedW);
                if(handleY!=0) wantedH=Math.Max(Minimum,wantedH);
                // Do not shrink an untouched side to make a drag fit.
                Array.Resize(ref edges,edges.Length+2);
                edges[edges.Length-2]=new Edge(-1,0,-Math.Min(width,wantedW));
                edges[edges.Length-1]=new Edge(0,-1,-Math.Min(height,wantedH));
                Project(edges,wantedW,wantedH,ref width,ref height);
            }
            c.Width=Math.Min(1,width/w); c.Height=Math.Min(1,height/h);
            SetCentre(c,w,h,anchorX+sx*width,anchorY+sy*height);
        }
    }
}
