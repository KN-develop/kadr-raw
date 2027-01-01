using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RawDesk
{
    // Work on the entire upright source, before applying the crop, fine
    // rotation or perspective. Axis coordinates run from -1 to 1.
    internal static class Upright
    {
        // x=C+D*y for a vertical edge, y=C+D*x for a horizontal edge.
        struct Line
        {
            public double C,D,Weight,Span;
        }

        // Parallel after correction iff D=Offset+Convergence*C.
        struct Family
        {
            public bool Found;
            public double Offset,Convergence;
        }

        static bool FitGuides(List<Line> lines,out Family fit)
        {
            fit=new Family();
            if(lines.Count==0) return true;
            if(lines.Count>2) return false;
            if(lines.Count==2)
            {
                double gap=lines[1].C-lines[0].C;
                if(Math.Abs(gap)<.02) return false;
                fit.Convergence=(lines[1].D-lines[0].D)/gap;
            }
            fit.Offset=lines[0].D-fit.Convergence*lines[0].C;
            fit.Found=true;
            return true;
        }

        internal static bool Guided(GuideLine[] lines,double width,double height,Perspective target)
        {
            if(lines==null || lines.Length<2 || lines.Length>4 || !(width>0 && height>0) ||
                double.IsInfinity(width) || double.IsInfinity(height)) return false;
            var vertical=new List<Line>();
            var horizontal=new List<Line>();
            foreach(var g in lines)
            {
                if(!g.Valid) return false;
                double x=g.X1*2-1, y=g.Y1*2-1,dx=2*(g.X2-g.X1),dy=2*(g.Y2-g.Y1);
                if(Math.Abs(g.Vertical?dy:dx)<.02) return false;
                double d=g.Vertical?dx/dy:dy/dx;
                (g.Vertical?vertical:horizontal).Add(new Line { C=g.Vertical?x-d*y:y-d*x,D=d });
            }
            Family v,h;
            return FitGuides(vertical,out v) && FitGuides(horizontal,out h) &&
                Apply(v,h,width/height,PerspectiveMode.Guided,target);
        }

        static bool Apply(Family v,Family h,double aspect,PerspectiveMode mode,Perspective target)
        {
            if(target==null || (!v.Found && !h.Found)) return false;
            if(mode==PerspectiveMode.Level)
            {
                if(!h.Found) return false;
                v=new Family();
                h.Convergence=0;
            }
            if(mode==PerspectiveMode.Vertical)
            {
                if(!v.Found) return false;
                h.Convergence=0;
            }
            // With a single family, use a physical rotation for the missing
            // slope. The x and y units have different sizes on a non-square image.
            double a=v.Found?-v.Offset:h.Offset/(aspect*aspect);
            double b=h.Found?-h.Offset:v.Offset*aspect*aspect;
            if(mode==PerspectiveMode.Auto)
            {
                // Keep the roll angle but soften shear and the stretching
                // caused by strong convergence at the far side of the scene.
                double shear=.5*(a*aspect+b/aspect);
                a-=.45*shear/aspect;
                b-=.45*shear*aspect;
                double factor=.85/(1+.4*(Math.Abs(v.Convergence)+Math.Abs(h.Convergence)));
                v.Convergence*=factor;
                h.Convergence*=factor;
            }
            // V=Q-A*P and H=P-B*Q, so solve both directions together.
            double det=1-a*b;
            if(!(Math.Abs(a)<=2 && Math.Abs(b)<=2 && det>=.15)) return false;
            double p=(h.Convergence+b*v.Convergence)/det;
            double q=(v.Convergence+a*h.Convergence)/det;
            if(!(Math.Abs(p)+Math.Abs(q)<=.88)) return false;
            target.A=a; target.B=b; target.P=p; target.Q=q;
            return true;
        }

        internal static bool Detect(BitmapSource source,PerspectiveMode mode,Perspective target)
        {
            if(source==null || target==null || (mode!=PerspectiveMode.Auto && mode!=PerspectiveMode.Level &&
                mode!=PerspectiveMode.Vertical && mode!=PerspectiveMode.Full)) return false;
            double aspect=(double)source.PixelWidth/source.PixelHeight;
            double scale=640.0/Math.Max(source.PixelWidth,source.PixelHeight);
            if(scale<1) source=new TransformedBitmap(source,new ScaleTransform(scale,scale));
            int width=source.PixelWidth,height=source.PixelHeight;
            if(width<64 || height<64) return false;
            if(source.Format!=PixelFormats.Gray8)
                source=new FormatConvertedBitmap(source,PixelFormats.Gray8,null,0);
            // Suppress grain and staircase artefacts before estimating normals.
            var raw=new byte[width*height];
            source.CopyPixels(raw,width,0);
            var pixels=new byte[raw.Length];
            for(int y=1;y<height-1;y++)
            for(int x=1;x<width-1;x++)
            {
                int i=y*width+x;
                pixels[i]=(byte)((4*raw[i]+2*(raw[i-1]+raw[i+1]+raw[i-width]+raw[i+width])+
                    raw[i-width-1]+raw[i-width+1]+raw[i+width-1]+raw[i+width+1]+8)/16);
            }
            var h=Estimate(pixels,width,height,1,width);
            // Transpose the strides to reuse the same detector on vertical lines.
            var v=mode==PerspectiveMode.Level?new Family():Estimate(pixels,height,width,width,1);
            return Apply(v,h,aspect,mode,target);
        }

        struct Edge
        {
            public int Strength;
            public float Slope,Offset;
        }

        // Sobel derivative in the direction across the line.
        static int Gradient(byte[] data,int i,int along,int across)
        {
            return 2*(data[i+across]-data[i-across])+
                data[i+across+along]-data[i-across+along]+data[i+across-along]-data[i-across-along];
        }

        // Gradient-limited Hough transform. An edge votes only for nearby
        // slopes. Refinement below checks for a continuous physical segment.
        static Family Estimate(byte[] data,int length,int size,int along,int across)
        {
            const double limit=.58, tolerance=.32;
            double step=3.0/length,centre=(length-1)*.5;
            int steps=(int)(limit/step), pad=(int)(length*limit*.5)+3, bins=size+2*pad;
            var votes=new int[(2*steps+1)*bins];
            var edges=new Edge[length*size];
            for(int u=2;u<length-2;u++)
            for(int v=2;v<size-2;v++)
            {
                int i=u*along+v*across;
                int g=Gradient(data,i,along,across),m=Math.Abs(g);
                if(m<32) continue;
                int left=Math.Abs(Gradient(data,i-across,along,across));
                int right=Math.Abs(Gradient(data,i+across,along,across));
                if(m<left || m<=right) continue;
                double slope=-(double)Gradient(data,i,across,along)/g;
                if(Math.Abs(slope)>limit+tolerance) continue;
                // Parabolic peak position avoids half-pixel bias on flat edges.
                double offset=.5*(right-left)/(2*m-left-right);
                edges[u*size+v]=new Edge { Strength=g,Slope=(float)slope,Offset=(float)offset };
                int first=Math.Max(-steps,(int)Math.Ceiling((slope-tolerance)/step));
                int last=Math.Min(steps,(int)Math.Floor((slope+tolerance)/step));
                double dx=(u-centre)*step;
                int weight=1+Math.Min(3,m/160);
                for(int s=first;s<=last;s++)
                    votes[(s+steps)*bins+(int)(pad+v+offset+.5-dx*s)]+=weight;
            }
            var peaks=new List<int>();
            for(int i=1;i<votes.Length-1;i++)
            {
                int n=votes[i];
                if(n<Math.Max(12,length*.09) || n<=votes[i-1] || n<votes[i+1]) continue;
                if((i>=bins && votes[i-bins]>n) || (i+bins<votes.Length && votes[i+bins]>n)) continue;
                peaks.Add(i);
            }
            peaks.Sort((a,b)=>votes[b].CompareTo(votes[a]));
            var lines=new List<Line>();
            for(int i=0;i<Math.Min(peaks.Count,180) && lines.Count<40;i++)
            {
                int index=peaks[i];
                double c=index%bins-pad,d=(index/bins-steps)*step;
                for(int sign=-1;sign<=1;sign+=2)
                {
                    var line=Refine(edges,length,size,c,d,sign);
                    if(line.Weight==0) continue;
                    // Coalesce peaks from the same stroke and its opposite edge.
                    int old=lines.FindIndex(l=>Math.Abs(l.C-line.C)<.045 &&
                        Math.Abs(l.D-line.D)*size/length<.025);
                    if(old<0) lines.Add(line);
                    else if(line.Weight>lines[old].Weight) lines[old]=line;
                }
            }
            return Consensus(lines,.016*length/size);
        }

        struct Segment
        {
            public int First,Last,Count;
            public double X,Y,XX,XY,Strength;
            public void Add(int u,double v,int strength)
            {
                if(Count==0) First=u;
                Last=u; Count++;
                X+=u; Y+=v; XX+=u*u; XY+=u*v;
                Strength+=Math.Min(512,strength);
            }
            public void Fit(int length,int size,ref Line best)
            {
                int span=Last-First+1;
                if(span<Math.Max(32,length*.21) || Count<Math.Max(23,span*.68)) return;
                double weight=.6*Count+Strength/512;
                if(weight<=best.Weight) return;
                double slope=(Count*XY-X*Y)/(Count*XX-X*X);
                double centre=Y/Count+slope*((length-1)*.5-X/Count);
                best=new Line { C=(2*centre+1)/size-1,D=slope*length/size,
                    Weight=weight,Span=(double)span/length };
            }
        }

        static Line Refine(Edge[] edges,int length,int size,double c,double d,int sign)
        {
            var best=new Line();
            var segment=new Segment();
            for(int u=2;u<length-2;u++)
            {
                double v0=c+d*(u-(length-1)*.5);
                int at=(int)(v0+.5), strength=0;
                double match=0,distance=2.4;
                for(int v=Math.Max(2,at-2);v<=Math.Min(size-3,at+2);v++)
                {
                    var edge=edges[u*size+v];
                    if(edge.Strength*sign<=0 || Math.Abs(edge.Slope-d)>.34 || Math.Abs(v+edge.Offset-v0)>=distance) continue;
                    distance=Math.Abs(v+edge.Offset-v0);
                    match=v+edge.Offset; strength=edge.Strength*sign;
                }
                if(strength==0) continue;
                if(u-segment.Last>Math.Max(6,length/50))
                {
                    segment.Fit(length,size,ref best);
                    segment=new Segment();
                }
                segment.Add(u,match,strength);
            }
            segment.Fit(length,size,ref best);
            return best;
        }

        // Fit a common vanishing direction to long, separated edges. Test
        // parallel models too, so near-coincident lines cannot amplify noise.
        static Family Consensus(List<Line> lines,double tolerance)
        {
            var best=new Family();
            double largest=0,total=0;
            foreach(var line in lines) total+=line.Weight;
            for(int i=0;i<lines.Count;i++)
            for(int j=i;j<lines.Count;j++)
            {
                var a=lines[i]; var b=lines[j];
                if(i!=j && Math.Abs(a.C-b.C)<.28) continue;
                double k=i==j?0:(a.D-b.D)/(a.C-b.C);
                if(Math.Abs(k)>.8) continue;
                double intercept=a.D-a.C*k;
                double score=0,weight=0,x=0,y=0,xx=0,xy=0,span=0;
                int count=0;
                foreach(var line in lines)
                {
                    double error=(line.D-intercept-line.C*k)/tolerance;
                    if(Math.Abs(error)>=1) continue;
                    double w=line.Weight;
                    score+=w*(1-error*error);
                    weight+=w; count++;
                    x+=w*line.C; y+=w*line.D;
                    xx+=w*line.C*line.C; xy+=w*line.C*line.D;
                    span=Math.Max(span,line.Span);
                }
                if(weight<.42*total || (count==1 && span<.42)) continue;
                if(i!=j) score*=.94;
                if(score<=largest) continue;
                largest=score;
                if(i!=j) k=(weight*xy-x*y)/(weight*xx-x*x);
                best=new Family { Found=true,Offset=(y-k*x)/weight,Convergence=k };
            }
            return best;
        }
    }
}
