using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Collections.Generic;

// Crisp offline vector-drawn country flags for racing nations (anti-aliased, DPI-safe, cached).
internal static class Flags {
    static readonly object sync=new object();
    static readonly Dictionary<string,Bitmap> cache=new Dictionary<string,Bitmap>(StringComparer.OrdinalIgnoreCase);

    internal static void ClearCache(){
        lock(sync){
            foreach(var b in cache.Values)if(b!=null)try{b.Dispose();}catch{}
            cache.Clear();
        }
    }

    internal static Bitmap Get(string countryNorm,int w=22,int h=15){
        string key=(countryNorm??"").Trim()+"|"+w+"x"+h;
        lock(sync){
            Bitmap cached;
            if(cache.TryGetValue(key,out cached))return cached;
        }
        var bmp=Render(countryNorm??"",w,h);
        lock(sync){
            if(cache.Count>160){
                foreach(var b in cache.Values)if(b!=null)try{b.Dispose();}catch{}
                cache.Clear();
            }
            cache[key]=bmp;
        }
        return bmp;
    }

    static Color C(int r,int g,int b){return Color.FromArgb(r,g,b);}

    static Bitmap Render(string country,int w,int h){
        var bmp=new Bitmap(w,h,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using(var g=Graphics.FromImage(bmp)){
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            var rect=new RectangleF(0.5f,0.5f,w-1f,h-1f);
            using(var clip=Theme.Round(rect,2.5f)){
                var state=g.Save();
                g.SetClip(clip);
                DrawFlagBody(g,country.ToLowerInvariant(),w,h);
                g.Restore(state);
                using(var border=new Pen(Color.FromArgb(72,255,255,255),1f))g.DrawPath(border,clip);
            }
        }
        return bmp;
    }

    static void HStripes(Graphics g,int w,int h,params Color[] cols){
        float sh=(float)h/cols.Length;
        for(int i=0;i<cols.Length;i++)using(var b=new SolidBrush(cols[i]))g.FillRectangle(b,0,i*sh,w,sh+0.6f);
    }
    static void VStripes(Graphics g,int w,int h,params Color[] cols){
        float sw=(float)w/cols.Length;
        for(int i=0;i<cols.Length;i++)using(var b=new SolidBrush(cols[i]))g.FillRectangle(b,i*sw,0,sw+0.6f,h);
    }
    static void Fill(Graphics g,int w,int h,Color c){using(var b=new SolidBrush(c))g.FillRectangle(b,0,0,w,h);}
    static void UnionJack(Graphics g,float x,float y,float w,float h){
        using(var b=new SolidBrush(C(1,33,105)))g.FillRectangle(b,x,y,w,h);
        using(var pw=new Pen(Color.White,Math.Max(1.6f,h*0.18f))){
            g.DrawLine(pw,x,y,x+w,y+h);g.DrawLine(pw,x+w,y,x,y+h);
        }
        using(var pr=new Pen(C(200,16,46),Math.Max(0.9f,h*0.09f))){
            g.DrawLine(pr,x,y,x+w,y+h);g.DrawLine(pr,x+w,y,x,y+h);
        }
        using(var b=new SolidBrush(Color.White)){
            g.FillRectangle(b,x+w*0.38f,y,w*0.24f,h);
            g.FillRectangle(b,x,y+h*0.35f,w,h*0.30f);
        }
        using(var b=new SolidBrush(C(200,16,46))){
            g.FillRectangle(b,x+w*0.43f,y,w*0.14f,h);
            g.FillRectangle(b,x,y+h*0.41f,w,h*0.18f);
        }
    }
    static void Star(Graphics g,float cx,float cy,float r,Color col){
        var pts=new PointF[10];
        for(int i=0;i<10;i++){
            double a=-Math.PI/2+i*Math.PI/5;
            float rad=(i%2==0)?r:r*0.42f;
            pts[i]=new PointF(cx+(float)(Math.Cos(a)*rad),cy+(float)(Math.Sin(a)*rad));
        }
        using(var b=new SolidBrush(col))g.FillPolygon(b,pts);
    }

    static void DrawFlagBody(Graphics g,string c,int w,int h){
        switch(c){
            case "china":
                Fill(g,w,h,C(222,41,16));
                Star(g,w*0.22f,h*0.30f,h*0.18f,C(255,222,0));
                foreach(var pt in new[]{new PointF(0.39f,0.14f),new PointF(0.45f,0.26f),new PointF(0.45f,0.41f),new PointF(0.39f,0.52f)})
                    Star(g,w*pt.X,h*pt.Y,h*0.07f,C(255,222,0));
                break;
            case "japan":
                Fill(g,w,h,C(246,246,246));
                using(var b=new SolidBrush(C(188,0,45))){
                    float r=h*0.31f;g.FillEllipse(b,w/2f-r,h/2f-r,r*2,r*2);
                }
                break;
            case "italy": VStripes(g,w,h,C(0,146,70),C(245,245,245),C(206,43,55)); break;
            case "germany": HStripes(g,w,h,C(20,20,22),C(221,0,0),C(255,206,0)); break;
            case "france": VStripes(g,w,h,C(0,38,84),C(245,245,245),C(206,17,38)); break;
            case "belgium": VStripes(g,w,h,C(22,22,24),C(250,224,66),C(237,41,57)); break;
            case "netherlands": HStripes(g,w,h,C(174,28,40),C(245,245,245),C(33,70,139)); break;
            case "austria": HStripes(g,w,h,C(200,16,46),C(245,245,245),C(200,16,46)); break;
            case "spain":
                Fill(g,w,h,C(170,21,27));
                using(var b=new SolidBrush(C(241,191,0)))g.FillRectangle(b,0,h*0.25f,w,h*0.50f);
                using(var b=new SolidBrush(C(170,21,27)))g.FillEllipse(b,w*0.22f,h*0.36f,h*0.24f,h*0.28f);
                break;
            case "great britain": UnionJack(g,0,0,w,h); break;
            case "usa":
                for(int i=0;i<7;i++)using(var b=new SolidBrush(i%2==0?C(178,34,52):C(245,245,245)))g.FillRectangle(b,0,i*(h/7f),w,h/7f+0.6f);
                using(var b=new SolidBrush(C(60,59,110)))g.FillRectangle(b,0,0,w*0.46f,h*0.56f);
                using(var b=new SolidBrush(Color.White))
                    for(int r=0;r<3;r++)for(int k=0;k<4;k++)g.FillRectangle(b,w*(0.06f+k*0.10f),h*(0.10f+r*0.16f),1.3f,1.3f);
                break;
            case "canada":
                Fill(g,w,h,C(216,6,33));
                using(var b=new SolidBrush(C(245,245,245)))g.FillRectangle(b,w*0.25f,0,w*0.50f,h);
                Star(g,w*0.50f,h*0.50f,h*0.26f,C(216,6,33));
                break;
            case "australia":
                Fill(g,w,h,C(0,0,139));
                UnionJack(g,0,0,w*0.52f,h*0.52f);
                Star(g,w*0.26f,h*0.76f,h*0.12f,Color.White);
                foreach(var pt in new[]{new PointF(0.75f,0.22f),new PointF(0.86f,0.44f),new PointF(0.67f,0.48f),new PointF(0.75f,0.78f)})
                    Star(g,w*pt.X,h*pt.Y,h*0.08f,Color.White);
                break;
            case "new zealand":
                Fill(g,w,h,C(0,36,125));
                UnionJack(g,0,0,w*0.52f,h*0.52f);
                foreach(var pt in new[]{new PointF(0.75f,0.24f),new PointF(0.86f,0.46f),new PointF(0.66f,0.50f),new PointF(0.75f,0.78f)})
                    Star(g,w*pt.X,h*pt.Y,h*0.08f,C(204,20,43));
                break;
            case "brazil":
                Fill(g,w,h,C(0,155,58));
                using(var b=new SolidBrush(C(254,223,0)))
                    g.FillPolygon(b,new[]{new PointF(w/2f,h*0.12f),new PointF(w*0.88f,h/2f),new PointF(w/2f,h*0.88f),new PointF(w*0.12f,h/2f)});
                using(var b=new SolidBrush(C(0,39,118))){float r=h*0.24f;g.FillEllipse(b,w/2f-r,h/2f-r,r*2,r*2);}
                break;
            case "bahrain":
                Fill(g,w,h,C(206,17,38));
                using(var b=new SolidBrush(C(245,245,245))){
                    var pts=new List<PointF>{new PointF(0,0),new PointF(w*0.30f,0)};
                    for(int i=0;i<5;i++){pts.Add(new PointF(w*0.42f,(i+0.5f)*h/5f));pts.Add(new PointF(w*0.30f,(i+1)*h/5f));}
                    pts.Add(new PointF(0,h));
                    g.FillPolygon(b,pts.ToArray());
                }
                break;
            case "qatar":
                Fill(g,w,h,C(141,27,61));
                using(var b=new SolidBrush(C(245,245,245))){
                    var pts=new List<PointF>{new PointF(0,0),new PointF(w*0.28f,0)};
                    for(int i=0;i<6;i++){pts.Add(new PointF(w*0.38f,(i+0.5f)*h/6f));pts.Add(new PointF(w*0.28f,(i+1)*h/6f));}
                    pts.Add(new PointF(0,h));
                    g.FillPolygon(b,pts.ToArray());
                }
                break;
            case "saudi arabia":
                Fill(g,w,h,C(0,108,53));
                using(var p=new Pen(Color.White,1.4f)){g.DrawLine(p,w*0.22f,h*0.40f,w*0.78f,h*0.40f);g.DrawLine(p,w*0.25f,h*0.64f,w*0.75f,h*0.64f);}
                break;
            case "uae":
                HStripes(g,w,h,C(0,115,47),C(245,245,245),C(20,20,22));
                using(var b=new SolidBrush(C(255,0,0)))g.FillRectangle(b,0,0,w*0.26f,h);
                break;
            case "singapore":
                HStripes(g,w,h,C(239,51,64),C(245,245,245));
                using(var b=new SolidBrush(Color.White))g.FillEllipse(b,w*0.12f,h*0.10f,h*0.34f,h*0.34f);
                using(var b=new SolidBrush(C(239,51,64)))g.FillEllipse(b,w*0.17f,h*0.10f,h*0.32f,h*0.34f);
                break;
            case "monaco": case "indonesia": HStripes(g,w,h,C(206,17,38),C(245,245,245)); break;
            case "poland": HStripes(g,w,h,C(245,245,245),C(220,20,60)); break;
            case "mexico":
                VStripes(g,w,h,C(0,104,71),C(245,245,245),C(206,17,38));
                using(var b=new SolidBrush(C(138,90,43)))g.FillEllipse(b,w*0.42f,h*0.36f,w*0.16f,h*0.28f);
                break;
            case "switzerland":
                Fill(g,w,h,C(213,43,30));
                using(var b=new SolidBrush(Color.White)){
                    g.FillRectangle(b,w*0.42f,h*0.20f,w*0.16f,h*0.60f);
                    g.FillRectangle(b,w*0.28f,h*0.40f,w*0.44f,h*0.20f);
                }
                break;
            case "sweden":
                Fill(g,w,h,C(0,106,167));
                using(var b=new SolidBrush(C(254,204,2))){g.FillRectangle(b,w*0.30f,0,w*0.14f,h);g.FillRectangle(b,0,h*0.40f,w,h*0.20f);}
                break;
            case "denmark":
                Fill(g,w,h,C(198,12,48));
                using(var b=new SolidBrush(Color.White)){g.FillRectangle(b,w*0.30f,0,w*0.13f,h);g.FillRectangle(b,0,h*0.42f,w,h*0.16f);}
                break;
            case "finland":
                Fill(g,w,h,C(245,245,245));
                using(var b=new SolidBrush(C(0,53,128))){g.FillRectangle(b,w*0.28f,0,w*0.16f,h);g.FillRectangle(b,0,h*0.38f,w,h*0.24f);}
                break;
            case "norway":
                Fill(g,w,h,C(186,12,47));
                using(var b=new SolidBrush(Color.White)){g.FillRectangle(b,w*0.27f,0,w*0.20f,h);g.FillRectangle(b,0,h*0.35f,w,h*0.30f);}
                using(var b=new SolidBrush(C(0,32,91))){g.FillRectangle(b,w*0.31f,0,w*0.12f,h);g.FillRectangle(b,0,h*0.42f,w,h*0.16f);}
                break;
            case "south korea":
                Fill(g,w,h,C(245,245,245));
                using(var b=new SolidBrush(C(205,46,58)))g.FillPie(b,w*0.33f,h*0.23f,h*0.54f,h*0.54f,180,180);
                using(var b=new SolidBrush(C(0,71,160)))g.FillPie(b,w*0.33f,h*0.23f,h*0.54f,h*0.54f,0,180);
                using(var p=new Pen(C(30,30,32),1.1f)){
                    g.DrawLine(p,w*0.14f,h*0.28f,w*0.24f,h*0.16f);g.DrawLine(p,w*0.76f,h*0.16f,w*0.86f,h*0.28f);
                    g.DrawLine(p,w*0.14f,h*0.72f,w*0.24f,h*0.84f);g.DrawLine(p,w*0.76f,h*0.84f,w*0.86f,h*0.72f);
                }
                break;
            case "malaysia":
                for(int i=0;i<7;i++)using(var b=new SolidBrush(i%2==0?C(204,0,1):C(245,245,245)))g.FillRectangle(b,0,i*(h/7f),w,h/7f+0.6f);
                using(var b=new SolidBrush(C(1,0,102)))g.FillRectangle(b,0,0,w*0.50f,h*0.58f);
                Star(g,w*0.25f,h*0.29f,h*0.15f,C(255,204,0));
                break;
            case "portugal":
                Fill(g,w,h,C(255,0,0));
                using(var b=new SolidBrush(C(0,102,0)))g.FillRectangle(b,0,0,w*0.40f,h);
                using(var b=new SolidBrush(C(255,204,0)))g.FillEllipse(b,w*0.32f,h*0.32f,h*0.36f,h*0.36f);
                break;
            case "hungary": HStripes(g,w,h,C(205,42,62),C(245,245,245),C(67,111,77)); break;
            case "azerbaijan":
                HStripes(g,w,h,C(0,181,226),C(239,51,64),C(80,158,47));
                Star(g,w*0.52f,h*0.50f,h*0.14f,Color.White);
                break;
            case "czech republic":
                HStripes(g,w,h,C(245,245,245),C(215,20,26));
                using(var b=new SolidBrush(C(17,69,126)))g.FillPolygon(b,new[]{new PointF(0,0),new PointF(w*0.48f,h/2f),new PointF(0,h)});
                break;
            case "greece":
                for(int i=0;i<7;i++)using(var b=new SolidBrush(i%2==0?C(13,94,175):C(245,245,245)))g.FillRectangle(b,0,i*(h/7f),w,h/7f+0.6f);
                using(var b=new SolidBrush(C(13,94,175)))g.FillRectangle(b,0,0,w*0.42f,h*0.56f);
                using(var b=new SolidBrush(Color.White)){g.FillRectangle(b,w*0.17f,0,w*0.08f,h*0.56f);g.FillRectangle(b,0,h*0.23f,w*0.42f,h*0.10f);}
                break;
            case "ireland": VStripes(g,w,h,C(22,155,98),C(245,245,245),C(255,136,62)); break;
            case "argentina":
                HStripes(g,w,h,C(116,172,223),C(245,245,245),C(116,172,223));
                using(var b=new SolidBrush(C(246,180,14)))g.FillEllipse(b,w*0.43f,h*0.37f,h*0.26f,h*0.26f);
                break;
            case "russia": HStripes(g,w,h,C(245,245,245),C(0,57,166),C(213,43,30)); break;
            case "turkey":
                Fill(g,w,h,C(227,10,23));
                using(var b=new SolidBrush(Color.White))g.FillEllipse(b,w*0.25f,h*0.23f,h*0.54f,h*0.54f);
                using(var b=new SolidBrush(C(227,10,23)))g.FillEllipse(b,w*0.32f,h*0.27f,h*0.46f,h*0.46f);
                Star(g,w*0.64f,h*0.50f,h*0.14f,Color.White);
                break;
            case "india":
                HStripes(g,w,h,C(255,153,51),C(245,245,245),C(19,136,8));
                using(var p=new Pen(C(0,0,128),1.2f))g.DrawEllipse(p,w*0.42f,h*0.37f,h*0.26f,h*0.26f);
                break;
            case "thailand":
                HStripes(g,w,h,C(165,25,49),C(245,245,245),C(45,42,74),C(45,42,74),C(245,245,245),C(165,25,49));
                break;
            case "south africa":
                HStripes(g,w,h,C(224,60,49),C(0,20,137));
                using(var p=new Pen(Color.White,h*0.28f)){g.DrawLine(p,0,0,w*0.44f,h/2f);g.DrawLine(p,0,h,w*0.44f,h/2f);g.DrawLine(p,w*0.44f,h/2f,w,h/2f);}
                using(var p=new Pen(C(0,119,73),h*0.18f)){g.DrawLine(p,0,0,w*0.44f,h/2f);g.DrawLine(p,0,h,w*0.44f,h/2f);g.DrawLine(p,w*0.44f,h/2f,w,h/2f);}
                using(var b=new SolidBrush(C(20,20,22)))g.FillPolygon(b,new[]{new PointF(0,h*0.18f),new PointF(w*0.26f,h/2f),new PointF(0,h*0.82f)});
                break;
            default:
                // Minimal dark globe badge for "All" / unknown regions
                Fill(g,w,h,C(36,42,54));
                using(var p=new Pen(C(146,162,190),1.1f)){
                    float r=h*0.36f,cx=w/2f,cy=h/2f;
                    g.DrawEllipse(p,cx-r,cy-r,r*2,r*2);
                    g.DrawEllipse(p,cx-r*0.48f,cy-r,r*0.96f,r*2);
                    g.DrawLine(p,cx-r,cy,cx+r,cy);
                }
                break;
        }
    }
}
