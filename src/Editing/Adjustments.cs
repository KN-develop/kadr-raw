using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;

namespace RawDesk
{
    // Keep only deviations from the defaults in a frame's draft. The control
    // bounds and the accepted on-disk values come from the same definition.
    internal sealed class Adjustments
    {
        sealed class Range
        {
            public double Low,High,Initial;
        }

        static readonly Dictionary<string,Range> ranges=new Dictionary<string,Range>(StringComparer.Ordinal);
        readonly Dictionary<string,double> changes=new Dictionary<string,double>(StringComparer.Ordinal);
        internal Point[][] Curves=Enumerable.Range(0,4)
            .Select(i=>new[]{new Point(0,0),new Point(255,255)}).ToArray();

        static void Register(double low,double high,double initial,params string[] names)
        {
            foreach(var name in names) ranges.Add(name,new Range { Low=low,High=high,Initial=initial });
        }

        static Adjustments()
        {
            Register(-5,5,0,"Exposure");
            Register(-100,100,0,"Contrast","Highlights","Shadows","Whites","Blacks",
                "Temperature","Tint","Vibrance","Saturation","Texture","Clarity","Dehaze","Vignette",
                "Distortion","Aberration","ShadowTint","RedHue","RedSaturation","GreenHue","GreenSaturation",
                "BlueHue","BlueSaturation","PointShift","PointSat","PointLum","Balance");
            Register(0,100,0,"Grain","Masking","LuminanceNoise","ColorNoise","PurpleFringe","GreenFringe","Blur","Focus");
            Register(0,150,0,"Sharpen");
            Register(.5,3,1,"Radius");
            Register(0,100,25,"Detail");
            Register(0,360,0,"PointHue");
            Register(1,100,50,"PointRange");
            Register(0,100,50,"Blending");
            Register(-100,100,0,"ParametricShadows","ParametricDarks","ParametricLights","ParametricHighlights");
            Register(0,100,25,"ParametricShadowSplit");
            Register(0,100,50,"ParametricMidtoneSplit");
            Register(0,100,75,"ParametricHighlightSplit");
            for(int i=0;i<8;i++) Register(-100,100,0,"Hue"+i,"Sat"+i,"Lum"+i);
            for(int i=0;i<4;i++)
            {
                Register(0,360,0,"GradeHue"+i);
                Register(0,100,0,"GradeSat"+i);
                Register(-100,100,0,"GradeLum"+i);
            }
        }

        internal static IEnumerable<string> Keys { get { return ranges.Keys; } }
        internal static double Default(string key) { return ranges[key].Initial; }
        internal static double Min(string key) { return ranges[key].Low; }
        internal static double Max(string key) { return ranges[key].High; }
        internal bool Changed(string key) { return changes.ContainsKey(key); }
        internal double this[string key]
        {
            get
            {
                double value;
                return changes.TryGetValue(key,out value)?value:Default(key);
            }
            set
            {
                var range=ranges[key];
                if(!(value>=range.Low && value<=range.High)) throw new ArgumentOutOfRangeException(key);
                if(value==range.Initial) changes.Remove(key);
                else changes[key]=value;
            }
        }

        internal bool CurveChanged(int index)
        {
            var points=Curves[index];
            return points.Length!=2 || points[0].Y!=0 || points[1].Y!=255;
        }

        internal bool IsEmpty
        {
            get { return changes.Count==0 && !Enumerable.Range(0,4).Any(CurveChanged); }
        }

        // A picked hue, radius or mask can be saved before any effect is
        // applied. Such drafts should not force lossy JPEG recompression.
        internal bool ChangesPixels
        {
            get
            {
                foreach(string key in changes.Keys)
                    switch(key)
                    {
                        case "Radius": case "Detail": case "Masking": case "Focus":
                        case "PointHue": case "PointRange": case "Blending": case "Balance":
                        case "GradeHue0": case "GradeHue1": case "GradeHue2": case "GradeHue3":
                        case "ParametricShadowSplit": case "ParametricMidtoneSplit": case "ParametricHighlightSplit": break;
                        default: return true;
                    }
                return Curves.Any(points=>points.Any(point=>point.X!=point.Y));
            }
        }

        internal Adjustments Copy()
        {
            var result=new Adjustments();
            foreach(var pair in changes) result.changes.Add(pair.Key,pair.Value);
            for(int i=0;i<4;i++) result.Curves[i]=(Point[])Curves[i].Clone();
            return result;
        }

        internal bool Same(Adjustments other)
        {
            if(other==null || changes.Count!=other.changes.Count) return false;
            foreach(var pair in changes) if(other[pair.Key]!=pair.Value) return false;
            for(int i=0;i<4;i++) if(!Curves[i].SequenceEqual(other.Curves[i])) return false;
            return true;
        }

        // The four zones move their midpoints within their own boundaries.
        // Enforce a minimum width for rendering only, keeping even crossed or
        // coincident imported splits intact for the next export.
        internal Point[] ParametricCurve()
        {
            double[] levels={this["ParametricShadows"],this["ParametricDarks"],
                this["ParametricLights"],this["ParametricHighlights"]};
            if(levels.All(v=>v==0)) return null;
            double[] edges={0,this["ParametricShadowSplit"],this["ParametricMidtoneSplit"],
                this["ParametricHighlightSplit"],100};
            Array.Sort(edges);
            for(int i=1;i<=3;i++) edges[i]=Math.Max(edges[i-1]+1,Math.Min(96+i,edges[i]));
            var points=new Point[6];
            for(int i=0;i<4;i++)
            {
                double middle=(edges[i]+edges[i+1])*.5;
                double delta=(edges[i+1]-edges[i])*levels[i]*.004;
                points[i+1]=new Point(middle*2.55,(middle+delta)*2.55);
            }
            points[5]=new Point(255,255);
            return points;
        }

        // Piecewise cubic Hermite interpolation. At extrema the tangent
        // vanishes, so the curve never overshoots the neighbouring handles.
        static double Slope(Point[] points,int i)
        {
            var a=points[i]; var b=points[i+1];
            return (b.Y-a.Y)/(b.X-a.X);
        }
        static double Tangent(Point[] points,int i)
        {
            if(i==0) return Slope(points,0);
            if(i==points.Length-1) return Slope(points,i-1);
            double a=Slope(points,i-1),b=Slope(points,i);
            return a*b<=0?0:2*a*b/(a+b);
        }
        internal static double CurveValue(Point[] points,double x)
        {
            if(x<=0) return points[0].Y;
            int i=1;
            while(i<points.Length && x>points[i].X) i++;
            if(i==points.Length) return points[i-1].Y;
            var a=points[i-1]; var b=points[i];
            double width=b.X-a.X,t=(x-a.X)/width,u=1-t;
            return a.Y+(b.Y-a.Y)*t*t*(3-2*t)+width*t*u*(u*Tangent(points,i-1)-t*Tangent(points,i));
        }

        static void Validate(Point[] points)
        {
            if(points==null || points.Length<2 || points.Length>16 ||
                points[0].X!=0 || points[points.Length-1].X!=255) throw new InvalidDataException();
            for(int i=0;i<points.Length;i++)
                if(!(points[i].Y>=0 && points[i].Y<=255 && (i==0 || points[i].X>points[i-1].X)))
                    throw new InvalidDataException();
        }

        static string Number(double value) { return value.ToString("R",CultureInfo.InvariantCulture); }
        static double ReadNumber(string text)
        {
            double value;
            const NumberStyles style=NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint|NumberStyles.AllowExponent;
            if(!double.TryParse(text,style,CultureInfo.InvariantCulture,out value)) throw new InvalidDataException();
            return value;
        }

        internal string Serialize()
        {
            var fields=changes.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>p.Key+"="+Number(p.Value)).ToList();
            if(Curves==null || Curves.Length!=4) throw new InvalidDataException();
            for(int i=0;i<4;i++)
            {
                Validate(Curves[i]);
                if(CurveChanged(i)) fields.Add("Curve"+i+"="+string.Join(",",Curves[i].Select(p=>Number(p.X)+":"+Number(p.Y))));
            }
            return string.Join("|",fields);
        }

        internal static Adjustments Parse(string text)
        {
            if(text==null || text.Length>8192) throw new InvalidDataException();
            var result=new Adjustments();
            if(text=="") return result;
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var field in text.Split('|'))
            {
                var parts=field.Split('=');
                if(parts.Length!=2 || !seen.Add(parts[0])) throw new InvalidDataException();
                string key=parts[0];
                if(key.Length==6 && key.StartsWith("Curve",StringComparison.Ordinal) && key[5]>='0' && key[5]<='3')
                {
                    var pairs=parts[1].Split(',');
                    if(pairs.Length>16) throw new InvalidDataException();
                    var curve=pairs.Select(pair=>{
                        var xy=pair.Split(':');
                        if(xy.Length!=2) throw new InvalidDataException();
                        return new Point(ReadNumber(xy[0]),ReadNumber(xy[1]));
                    }).ToArray();
                    Validate(curve);
                    result.Curves[key[5]-'0']=curve;
                }
                else
                {
                    double value=ReadNumber(parts[1]);
                    if(!ranges.ContainsKey(key) || !(value>=Min(key) && value<=Max(key))) throw new InvalidDataException();
                    result[key]=value;
                }
            }
            return result;
        }
    }
}
