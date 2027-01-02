using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

// Per launch and per distinct vehicle. The local replay directory, CM history
// and player telemetry are intentionally not inputs to this algorithm.
internal static class DrivingGuide {
    static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    static double Read(string text,string section,string key,double fallback,double min,double max){
        var s=Regex.Match(text,@"(?ims)^[ \t]*\["+Regex.Escape(section)+@"\][^\r\n]*\r?\n(.*?)(?=^[ \t]*\[|\z)");
        if(!s.Success)return fallback;
        var m=Regex.Match(s.Groups[1].Value,@"(?im)^[ \t]*"+Regex.Escape(key)+@"[ \t]*=[ \t]*([-+.\d]+)(?=[ \t\r\n;/#]|\z)");
        double x;
        return m.Success&&double.TryParse(m.Groups[1].Value,NumberStyles.Float,Inv,out x)&&x>=min&&x<=max?x:fallback;
    }
    static void Model(StringBuilder sb,string model){
        var input=RacePackage.DriverInputs(model);
        var a=input[0];var d=input[1];var t=input[2];
        var up=Read(a,"GEARS","UP",0,1800,24000);
        var brake=Read(a,"PEDALS","BRAKE_HINT",-1,.45,1.35);
        var trail=Read(a,"PEDALS","TRAIL_HINT",.75,0,1.5);
        var aero=Read(a,"PHYSICS_HINTS","AERO_HINT",1,.2,1.5);
        // Gearbox times are milliseconds, gas cut hints are seconds. A
        // zero-duration gearbox and a single-speed drive need no extra lift.
        var gearbox=Read(d,"GEARBOX","CHANGE_UP_TIME",-1,0,1000);
        var cut=Read(a,"GEARS","GAS_CUTOFF_TIME",0,0,.6);
        if(gearbox>=0)cut=gearbox*.001;
        else if(cut<=.001){
            cut=Read(d,"AUTO_SHIFTER","GAS_CUTOFF_TIME",0,0,.6);
            if(cut<=.001)cut=Read(d,"GEARBOX","AUTO_CUTOFF_TIME",0,0,600)*.001;
        }
        if(Read(d,"GEARS","COUNT",0,0,16)==1)cut=0;
        cut=Math.Min(.45,cut);
        var lateral=Read(t,"FRONT","DY_REF",Read(t,"FRONT","DY0",0,.65,3.5),.65,3.5);
        var drive=Regex.Match(d,@"(?im)^[ \t]*TYPE[ \t]*=[ \t]*(FWD|RWD|AWD2?)\b").Groups[1].Value.ToUpperInvariant();
        if(brake<0&&up==0&&lateral==0&&cut==0)return;
        // Never import ULTRA_GRIP, power or aero coefficients.
        sb.AppendFormat(Inv,"D|{0}|{1:0.####}|{2:0.####}|{3:0.####}|{4:0.####}|{5:0}|{6:0.####}|{7}\n",
                        model,brake<0?.95:brake,trail,aero,lateral,up,cut,drive);
    }
    static void Track(StringBuilder sb,TrackData track){
        var root=track.DirectoryOn(Visibility.GameDir());
        var path=new FileInfo(Path.Combine(root,"data","ai_hints.ini"));
        if(!path.Exists||path.Length>524288)return;
        string text=File.ReadAllText(path.FullName);
        int n=0;
        foreach(Match m in Regex.Matches(text,@"(?ims)^[ \t]*\[(BRAKEHINT|HINT|DANGER)_\d+\][^\r\n]*\r?\n(.*?)(?=^[ \t]*\[|\z)")){
            string section="[x]\n"+m.Groups[2].Value;
            double from=Read(section,"x","START",-1,0,1),to=Read(section,"x","END",-1,0,1);
            string kind=m.Groups[1].Value.ToUpperInvariant();
            double gain=kind=="DANGER"?1:Read(section,"x","VALUE",-1,.1,2);
            if(from<0||to<0||Math.Abs(from-to)<.000001||gain<0)continue;
            sb.AppendFormat(Inv,"H|{0}|{1:0.######}|{2:0.######}|{3:0.####}\n",kind,from,to,gain);
            if(++n==256)break;
        }
    }
    internal static byte[] Build(RaceSettings race,string[] models){
        var guide=new StringBuilder();
        if(race.aiCount>0&&race["DriverGuide"]!=0&&!race.Course.Special){
            foreach(string id in models.Distinct(StringComparer.OrdinalIgnoreCase)){
                if(!ModCatalog.ValidFolderId(id))continue;
                int before=guide.Length;
                try{Model(guide,id);}catch(Exception){guide.Length=before;}
                if(guide.Length==before){
                    // A missing driver INI need not invalidate the other cars.
                    // Use the server's existing, validated physical profile.
                    string car=Path.Combine(Visibility.GameDir()??"","content","cars",id);
                    if(File.Exists(Path.Combine(car,"data.acd"))||File.Exists(Path.Combine(car,"data","car.ini")))
                        guide.Append("P|").Append(id).Append('\n');
                }
            }
            try{Track(guide,race.Course);}catch(Exception){/* optional track data */}
        }
        return Encoding.UTF8.GetBytes(guide.ToString());
    }
}
