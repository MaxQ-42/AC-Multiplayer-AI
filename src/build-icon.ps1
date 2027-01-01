param([string]$OutDir=$PSScriptRoot)
$ErrorActionPreference = 'Stop'
# Original vector artwork. Build locally with Windows PowerShell 5.1 or PowerShell 7.
Add-Type -AssemblyName System.Drawing
$src = @'
using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Collections.Generic;

public static class TwinLineIcon {
    static Color C(int v) {return Color.FromArgb(255,(v>>16)&255,(v>>8)&255,v&255);}
    static GraphicsPath Box(float a, float r) {
        float b=256-a, d=r*2;
        var p=new GraphicsPath();
        p.AddArc(a,a,d,d,180,90);p.AddArc(b-d,a,d,d,270,90);
        p.AddArc(b-d,b-d,d,d,0,90);p.AddArc(a,b-d,d,d,90,90);
        p.CloseFigure(); return p;
    }
    static void Paint(Graphics g,int n) {
        bool small=n<32;
        g.PixelOffsetMode=PixelOffsetMode.HighQuality;
        g.CompositingQuality=CompositingQuality.HighQuality;
        float inset=small?4f:8f;
        float radius=small?48f:52f;
        using(var p=Box(inset,radius))
        using(var b=new LinearGradientBrush(new PointF(0,inset),new PointF(0,256-inset),C(0x23252a),C(0x0c0d10))){
            g.FillPath(b,p);
        }
        using(var p=Box(inset+1.5f,radius-1.5f))
        using(var pen=new Pen(Color.FromArgb(small?72:56,255,255,255),small?4f:3f)){
            pen.LineJoin=LineJoin.Round;
            g.DrawPath(pen,p);
        }
        if(small){g.TranslateTransform(-6,-6);g.ScaleTransform(1.046875f,1.046875f);}
        // First ribbon. A tangent transition into a braking zone, followed by a narrow exit.
        using(var p=new GraphicsPath())
        using(var b=new LinearGradientBrush(new Point(128,56),new Point(128,200),C(0xda1b29),C(0x960c1d))){
            p.AddLine(23,197,65,128);
            p.AddBezier(65,128,74,113,81,105,102,101);
            p.AddLine(102,101,128,96);
            p.AddBezier(128,96,139,94,142,91,147,83);
            p.AddLine(147,83,163,57);
            p.AddLine(163,57,202,57);
            p.AddLine(202,57,174,103);
            p.AddBezier(174,103,166,116,158,123,140,126);
            p.AddLine(140,126,115,131);
            p.AddBezier(115,131,104,133,101,136,95,146);
            p.AddLine(95,146,64,197);
            p.CloseFigure();g.FillPath(b,p);
        }
        // Second ribbon is narrower, with the dark inter-line space kept visible at 16 px.
        using(var p=new GraphicsPath())
        using(var b=new LinearGradientBrush(new Point(128,56),new Point(128,200),C(0xc31424),C(0x780a18))){
            p.AddLine(79,197,106,152);
            p.AddBezier(106,152,109,146,112,144,121,142);
            p.AddLine(121,142,145,137);
            p.AddBezier(145,137,166,133,177,122,185,109);
            p.AddLine(185,109,217,57);p.AddLine(217,57,238,57);
            p.AddLine(238,57,199,121);
            p.AddBezier(199,121,189,138,176,150,152,155);
            p.AddLine(152,155,133,159);
            p.AddBezier(133,159,126,160,122,163,118,170);
            p.AddLine(118,170,102,197);
            p.CloseFigure();g.FillPath(b,p);
        }
        // White timing gates
        using(var b=new SolidBrush(C(0xf1f1f3))){
            float x=129, y=176;
            for(int k=0;k<3;k++){
                g.FillPolygon(b,new[]{new PointF(x,y+21),new PointF(x+13,y),new PointF(x+31,y),new PointF(x+18,y+21)});
                x+=26;
            }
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
                // Some WinForms Icon constructors do not treat the 0/0 size as 256.
                using(var mem=new MemoryStream(layers[layers.Count-1]))
                using(var b=Image.FromStream(mem))if(b.Width!=256||b.Height!=256)throw new InvalidDataException("Invalid PNG size");
                continue;
            }
            using(var ic=new Icon(dest,n,n))if(ic.Width!=n||ic.Height!=n)throw new InvalidDataException("Invalid icon size");
        }
    }
}
'@
if (-not ('TwinLineIcon' -as [type])) {
    if($PSVersionTable.PSEdition -eq 'Core') {
        Add-Type -TypeDefinition $src -ReferencedAssemblies 'System.Drawing.Common','System.Drawing.Primitives','System.Collections','System.Runtime.InteropServices','System.Private.Windows.Core','System.Private.Windows.GdiPlus'
    } else {
        Add-Type -TypeDefinition $src -ReferencedAssemblies 'System.Drawing'
    }
}
[TwinLineIcon]::Make([IO.Path]::GetFullPath($OutDir))
Get-FileHash -LiteralPath "$OutDir\app.ico","$OutDir\app.png"


