param([string]$OutDir=$PSScriptRoot)
$ErrorActionPreference = 'Stop'
# Original flat geometric vector artwork: Racing Speed + Interlocking Connect Link.
# Full-bleed transparent background (CM-style high-visibility taskbar silhouette).
Add-Type -AssemblyName System.Drawing
$src = @'
using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Collections.Generic;

public static class RacingLinkIcon {
    static Color C(int v) {return Color.FromArgb(255,(v>>16)&255,(v>>8)&255,v&255);}
    static PointF[] P(params float[] coords) {
        var pts=new PointF[coords.Length/2];
        for(int i=0;i<pts.Length;i++)pts[i]=new PointF(coords[i*2],coords[i*2+1]);
        return pts;
    }
    static void Paint(Graphics g,int n) {
        bool tiny=n<=24;
        g.PixelOffsetMode=PixelOffsetMode.HighQuality;
        g.CompositingQuality=CompositingQuality.HighQuality;
        // Full-bleed flat forward-slanting interlocking racing chain-link:
        // Upper-left Racing Red loop + Lower-right Pure White loop weaving cleanly through each other.
        float s=0.52f;
        Func<float,float,float> L=(c,y)=>c+s*(128f-y);
        float topY=tiny?10f:12f, botY=256f-topY;
        float midTop=tiny?68f:70f, midBot=256f-midTop;
        float thick=tiny?39f:38f;
        float gap=tiny?17f:15f;
        float cL1=tiny?38f:39f, cR1=tiny?173f:172f;
        float cL2=256f-cR1, cR2=256f-cL1;

        // 1. Upper-left vibrant Racing Red loop (passes OVER white on lower-left, UNDER white on upper-right)
        using(var br=new SolidBrush(C(0xff1822))){
            g.FillPolygon(br,P(
                L(cL1,midBot),      midBot,
                L(cL1,topY),        topY,
                L(cR1,topY),        topY,
                L(cR1,topY+thick),  topY+thick,
                L(cL1+thick,topY+thick), topY+thick,
                L(cL1+thick,midBot-thick), midBot-thick,
                L(cR1,midBot-thick), midBot-thick,
                L(cR1,midBot),      midBot
            ));
            // Lower-right return clasp of Red loop (clean negative-space gap below White's top bar)
            float redReturnTop=midTop+thick+gap;
            g.FillPolygon(br,P(
                L(cR1-thick,redReturnTop), redReturnTop,
                L(cR1,redReturnTop),       redReturnTop,
                L(cR1,midBot),             midBot,
                L(cR1-thick,midBot),       midBot
            ));
        }

        // 2. Lower-right Pure White loop (exact 180-deg symmetry, passes OVER red on upper-right, UNDER red on lower-left)
        using(var bw=new SolidBrush(C(0xffffff))){
            g.FillPolygon(bw,P(
                L(cR2,midTop),      midTop,
                L(cR2,botY),        botY,
                L(cL2,botY),        botY,
                L(cL2,botY-thick),  botY-thick,
                L(cR2-thick,botY-thick), botY-thick,
                L(cR2-thick,midTop+thick), midTop+thick,
                L(cL2,midTop+thick), midTop+thick,
                L(cL2,midTop),      midTop
            ));
            // Upper-left return clasp of White loop (clean negative-space gap above Red's bottom bar)
            float whiteReturnBot=midBot-thick-gap;
            g.FillPolygon(bw,P(
                L(cL2,midTop),             midTop,
                L(cL2+thick,midTop),       midTop,
                L(cL2+thick,whiteReturnBot), whiteReturnBot,
                L(cL2,whiteReturnBot),     whiteReturnBot
            ));
        }
    }
    static byte[] Render(int n){
        int f=n>=128?4:8,w=n*f;
        using(var canvas=new Bitmap(w,w,PixelFormat.Format32bppPArgb)){
            using(var g=Graphics.FromImage(canvas)){
                g.Clear(Color.Transparent);g.SmoothingMode=SmoothingMode.AntiAlias;
                g.ScaleTransform(w/256f,w/256f);Paint(g,n);
            }
            var data=canvas.LockBits(new Rectangle(0,0,w,w),ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
            var a=new byte[w*w*4];Marshal.Copy(data.Scan0,a,0,a.Length);canvas.UnlockBits(data);
            var res=new byte[n*n*4];
            for(int y=0;y<n;y++)for(int x=0;x<n;x++){
                int r=0,b=0,green=0,alpha=0;
                for(int i=0;i<f;i++)for(int j=0;j<f;j++){
                    int idx=4*((y*f+i)*w+x*f+j);
                    b+=a[idx];green+=a[idx+1];r+=a[idx+2];alpha+=a[idx+3];
                }
                int o=4*(y*n+x);
                if(alpha>0){
                    res[o]=(byte)Math.Min(255,(b*255+alpha/2)/alpha);
                    res[o+1]=(byte)Math.Min(255,(green*255+alpha/2)/alpha);
                    res[o+2]=(byte)Math.Min(255,(r*255+alpha/2)/alpha);
                    res[o+3]=(byte)((alpha+f*f/2)/(f*f));
                }
            }
            return res;
        }
    }
    static byte[] PNG(byte[] pixels,int n){
        using(var b=new Bitmap(n,n,PixelFormat.Format32bppArgb))
        using(var ms=new MemoryStream()){
            var data=b.LockBits(new Rectangle(0,0,n,n),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
            Marshal.Copy(pixels,0,data.Scan0,pixels.Length);b.UnlockBits(data);
            b.Save(ms,ImageFormat.Png);return ms.ToArray();
        }
    }
    static byte[] DIB(byte[] bytes,int n){
        int stride=((n+31)/32)*4;
        using(var stream=new MemoryStream())
        using(var w=new BinaryWriter(stream)){
            w.Write(40);w.Write(n);w.Write(2*n);w.Write((ushort)1);w.Write((ushort)32);
            w.Write(0);w.Write(bytes.Length);w.Write(0);w.Write(0);w.Write(0);w.Write(0);
            for(int y=n-1;y>=0;y--)w.Write(bytes,y*n*4,n*4);
            for(int y=n-1;y>=0;y--){
                var mask=new byte[stride];
                for(int x=0;x<n;x++)if(bytes[4*(y*n+x)+3]==0)mask[x/8]|=(byte)(128>>(x%8));
                w.Write(mask);
            }
            w.Flush();return stream.ToArray();
        }
    }
    public static void Make(string folder){
        var sizes=new int[]{16,24,32,48,64,128,256};
        var layers=new List<byte[]>();
        foreach(int n in sizes){
            var pixels=Render(n);
            if(n==256){
                var data=PNG(pixels,n);
                File.WriteAllBytes(Path.Combine(folder,"app.png"),data);layers.Add(data);
            }else layers.Add(DIB(pixels,n));
        }
        string dest=Path.Combine(folder,"app.ico");
        using(var w=new BinaryWriter(File.Create(dest))){
            w.Write((ushort)0);w.Write((ushort)1);w.Write((ushort)sizes.Length);
            int off=6+16*sizes.Length;
            for(int k=0;k<sizes.Length;k++){
                w.Write((byte)(sizes[k]%256));w.Write((byte)(sizes[k]%256));w.Write((ushort)0);
                w.Write((ushort)1);w.Write((ushort)32);w.Write(layers[k].Length);w.Write(off);
                off+=layers[k].Length;
            }
            foreach(var data in layers)w.Write(data);
        }
        foreach(int n in sizes){
            if(n==256){
                using(var mem=new MemoryStream(layers[layers.Count-1]))
                using(var b=Image.FromStream(mem))if(b.Width!=256||b.Height!=256)throw new InvalidDataException("Invalid PNG size");
                continue;
            }
            using(var ic=new Icon(dest,n,n))if(ic.Width!=n||ic.Height!=n)throw new InvalidDataException("Invalid icon size");
        }
    }
}
'@
if (-not ('RacingLinkIcon' -as [type])) {
    if($PSVersionTable.PSEdition -eq 'Core') {
        Add-Type -TypeDefinition $src -ReferencedAssemblies 'System.Drawing.Common','System.Drawing.Primitives','System.Collections','System.Runtime.InteropServices','System.Private.Windows.Core','System.Private.Windows.GdiPlus'
    } else {
        Add-Type -TypeDefinition $src -ReferencedAssemblies 'System.Drawing'
    }
}
[RacingLinkIcon]::Make([IO.Path]::GetFullPath($OutDir))
Get-FileHash -LiteralPath "$OutDir\app.ico","$OutDir\app.png"
