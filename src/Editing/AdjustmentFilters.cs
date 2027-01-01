using System;
using System.Threading.Tasks;

namespace RawDesk
{
    internal static partial class AdjustmentRenderer
    {
        sealed class Filters
        {
            readonly int w,h,c,stride;
            readonly double cx,cy,radiusSquared;
            byte[] scratch;
            internal byte[] Pixels;

            internal Filters(int width,int height,int channels,byte[] pixels)
            {
                w=width; h=height; c=channels; stride=w*c;
                cx=(w-1)*.5; cy=(h-1)*.5;
                radiusSquared=Math.Max(1,cx*cx+cy*cy);
                Pixels=pixels;
            }

            void Begin()
            {
                if(scratch==null) scratch=new byte[Pixels.Length];
            }

            void End()
            {
                var previous=Pixels;
                Pixels=scratch;
                scratch=previous;
            }

            // Inverse radial distortion. Keep the whole output inside the
            // photograph. Opposite shifts of red and blue compensate for
            // lateral chromatic aberration independently of barrel correction.
            internal void Optics(Adjustments e)
            {
                double k=e["Distortion"]*.003,aberration=e["Aberration"]*.00012;
                if(k==0 && aberration==0) return;
                Begin();
                double zoom=1+Math.Max(0,k);
                Parallel.For(0,h,y=>
                {
                    double dy=y-cy;
                    for(int x=0,i=y*stride;x<w;x++,i+=c)
                    {
                        double dx=x-cx,radial=(dx*dx+dy*dy)/radiusSquared;
                        double scale=(1+k*radial)/zoom,shift=aberration*radial;
                        byte alpha;
                        scratch[i+1]=Sample(cx+dx*scale,cy+dy*scale,1,out alpha);
                        if(c==4) scratch[i+3]=alpha;
                        scratch[i]=Sample(cx+dx*(scale-shift),cy+dy*(scale-shift),0,out alpha);
                        scratch[i+2]=Sample(cx+dx*(scale+shift),cy+dy*(scale+shift),2,out alpha);
                    }
                });
                End();
            }

            byte Sample(double x,double y,int channel,out byte alpha)
            {
                x=Math.Max(0,Math.Min(w-1,x)); y=Math.Max(0,Math.Min(h-1,y));
                int ix=(int)x,iy=(int)y,i=iy*stride+ix*c,j=ix==w-1?i:i+c,step=iy==h-1?0:stride;
                double fx=x-ix,fy=y-iy;
                double a=(1-fx)*(1-fy),b=fx*(1-fy),d=(1-fx)*fy,f=fx*fy,total=1;
                alpha=255;
                if(c==4)
                {
                    // Interpolate premultiplied samples, then unpremultiply.
                    a*=Pixels[i+3]; b*=Pixels[j+3]; d*=Pixels[i+step+3]; f*=Pixels[j+step+3];
                    total=a+b+d+f;
                    alpha=Byte(total);
                    if(alpha==0) return 0;
                }
                i+=channel; j+=channel;
                return Byte((a*Pixels[i]+b*Pixels[j]+d*Pixels[i+step]+f*Pixels[j+step])/total);
            }

            enum Pass { Detail, Texture, Clarity, Blur }
            double sharpen,detail,masking,lumNoise,colorNoise,purple,green,focus;

            internal void Detail(Adjustments e)
            {
                // Scale the neighbourhood with the image so the preview and
                // the full-resolution render use comparable areas of the frame.
                double size=Math.Max(w,h)/3000.0;
                sharpen=e["Sharpen"]*.01*(.7+.3*e["Radius"]);
                detail=e["Detail"]*.01;
                masking=e["Masking"]*.55;
                lumNoise=e["LuminanceNoise"]*.01;
                colorNoise=e["ColorNoise"]*.01;
                purple=e["PurpleFringe"]*.01; green=e["GreenFringe"]*.01;
                if(sharpen+lumNoise+colorNoise+purple+green>0)
                    Filter(Pass.Detail,(sharpen>0?e["Radius"]:1.5)*size,1);
                if(e.Changed("Texture")) Filter(Pass.Texture,5*size,e["Texture"]*.01);
                if(e.Changed("Clarity")) Filter(Pass.Clarity,32*size,e["Clarity"]*.008);
            }

            internal void Blur(Adjustments e)
            {
                if(!e.Changed("Blur")) return;
                focus=e["Focus"]*.01;
                double strength=e["Blur"]*.01;
                double radius=Math.Min(88,strength*Math.Max(w,h)*.014);
                // Two boxes approximate a soft kernel. Blend the smallest
                // radii continuously down to the original at zero strength.
                double blend=Math.Min(1,Math.Max(strength,radius));
                Filter(Pass.Blur,radius,blend);
                Filter(Pass.Blur,radius*.8,blend);
            }

            // Vertical sums followed by a horizontal sliding window. No
            // kernel-sized loop per pixel and no full-frame float buffers.
            // Weight by opacity to keep invisible RGB out of visible edges.
            void Accumulate(int[] sums,int y,int sign)
            {
                int i=y*stride;
                for(int column=0;column<sums.Length;column+=4,i+=c)
                {
                    int weight=c==4?sign*Pixels[i+3]:sign;
                    sums[column]+=weight*Pixels[i];
                    sums[column+1]+=weight*Pixels[i+1];
                    sums[column+2]+=weight*Pixels[i+2];
                    sums[column+3]+=weight;
                }
            }

            void Filter(Pass pass,double requested,double amount)
            {
                // A 177x177 window of 255*255 still fits a signed int.
                int radius=(int)Math.Max(1,Math.Min(88,Math.Round(requested)));
                Begin();
                int bands=Math.Min(Environment.ProcessorCount,1+(h-1)/Math.Max(64,radius*3));
                Parallel.For(0,bands,band=>
                {
                    var sums=new int[checked(w*4)];
                    int first=band*h/bands,last=(band+1)*h/bands;
                    for(int y=Math.Max(0,first-radius);y<Math.Min(h,first+radius);y++) Accumulate(sums,y,1);
                    for(int y=first;y<last;y++)
                    {
                        if(y>first && y>radius) Accumulate(sums,y-radius-1,-1);
                        if(y+radius<h) Accumulate(sums,y+radius,1);
                        int bs=0,gs=0,rs=0,weight=0;
                        for(int x=-radius,i=y*stride;x<w;x++)
                        {
                            int left=(x-radius-1)*4,right=(x+radius)*4;
                            if(left>=0)
                            {
                                bs-=sums[left]; gs-=sums[left+1]; rs-=sums[left+2]; weight-=sums[left+3];
                            }
                            if(right<sums.Length)
                            {
                                bs+=sums[right]; gs+=sums[right+1]; rs+=sums[right+2]; weight+=sums[right+3];
                            }
                            if(x<0) continue;
                            if(c==4) scratch[i+3]=Pixels[i+3];
                            double b=Pixels[i],g=Pixels[i+1],r=Pixels[i+2],inv=weight==0?0:1.0/weight;
                            double db=b-bs*inv,dg=g-gs*inv,dr=r-rs*inv;
                            if(pass==Pass.Blur)
                            {
                                double blend=amount;
                                if(focus>0)
                                {
                                    double dx=x-cx,dy=y-cy;
                                    blend*=Smooth((Math.Sqrt((dx*dx+dy*dy)/radiusSquared)-focus+.1)/.2);
                                }
                                b-=db*blend; g-=dg*blend; r-=dr*blend;
                            }
                            else
                            {
                                double dl=.213*dr+.715*dg+.072*db;
                                if(pass==Pass.Detail) Enhance(ref r,ref g,ref b,dr,dg,db,dl);
                                else
                                {
                                    // Limit broad halos along hard edges.
                                    double delta=amount*dl/(1+Math.Abs(dl)/(pass==Pass.Clarity?42:90));
                                    b+=delta; g+=delta; r+=delta;
                                }
                            }
                            scratch[i]=Byte(b); scratch[i+1]=Byte(g); scratch[i+2]=Byte(r);
                            i+=c;
                        }
                    }
                });
                End();
            }

            void Enhance(ref double r,ref double g,ref double b,double dr,double dg,double db,double dl)
            {
                double edge=Math.Abs(dl);
                // Luma and chroma noise have independent, edge-aware weights.
                double lum=-lumNoise*dl/(1+edge/28);
                double color=colorNoise/(1+(Math.Abs(dr-dl)+Math.Abs(dg-dl)+Math.Abs(db-dl))/180);
                if(sharpen>0)
                {
                    double mask=masking==0?1:Smooth((edge-masking)/12);
                    lum+=dl*sharpen*mask*(detail+(1-detail)*edge/(edge+8));
                }
                double fringe=0,level=.213*r+.715*g+.072*b;
                if(purple>0 || green>0)
                {
                    double strength=purple*Unit((Math.Min(r,b)-g)/45)+green*Unit((g-Math.Max(r,b))/45);
                    fringe=strength*Unit((edge+Math.Abs(dr-dg)+Math.Abs(db-dg))/45);
                }
                r+=lum-color*(dr-dl)-fringe*(r-level);
                g+=lum-color*(dg-dl)-fringe*(g-level);
                b+=lum-color*(db-dl)-fringe*(b-level);
            }
        }
    }
}
