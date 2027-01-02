using System;
using System.IO;
using System.Linq;

// The online update supplies a preset only. Both cars and the DLC track
// are resolved from the driver's own installation.
internal static class DihaoPack {
    internal const string Id="geely_dihao_l";
    internal const string Track="ks_nordschleife-nordschleife";
    internal const string Road="geely_dihao_hip";
    internal const string Racing="geely_dihao_hip_gr";

    internal static GroupEntry Entry(){
        return new GroupEntry{id=Id,name="吉利帝豪 L · 纽北",defaultTrack=Track,
            cars=new[]{Racing,Road},builtIn=true};
    }

    // Use short names in both pickers so the model suffix stays visible.
    internal static void Label(Garage car){
        if(car.id==Road)car.name="吉利帝豪 L Hi·P";
        else if(car.id==Racing)car.name="吉利帝豪 L GeelyRacing";
        else return;
        car.tagsText+=" Geely Dihao L HiP Hi·P 帝豪L "+(car.id==Racing?"GR 性能版":"普通版");
    }

    internal static string[] PlayerCars(){
        return new[]{Racing,Road}.Where(id=>Garage.All.ContainsKey(id)&&Garage.SkinsFor(id).Length>0).ToArray();
    }

    internal static bool HasRacing {
        get{return Garage.All.ContainsKey(Racing)&&Garage.SkinsFor(Racing).Length>0;}
    }

    internal static void RequireRacing(){
        if(!HasRacing)
            throw new InvalidDataException("请安装吉利帝豪 L GeelyRacing 性能版及涂装（"+Racing+"）。");
    }

    internal static string[] Opponents(){
        RequireRacing();
        return new[]{Racing};
    }

    internal static RaceSettings BuildDefaults(){
        RequireRacing();
        if(TrackData.Find(Track)==null)
            throw new InvalidDataException("未找到纽北 20.832 公里布局，请检查 Nordschleife 赛道。");
        var r=new RaceSettings{trackKey=Track,humanCount=2,aiCount=15,
            hostModel=Racing,guestModel=Racing,hostSlot=17,guestSlot=16};
        r["Skill"]=90;r["Aggression"]=100;r["Laps"]=5;
        r["Mult"]=3;r["Hour"]=16;r["Rolling"]=0;
        for(int i=0;i<r.aiCount;i++)r.aiModels[i]=Racing;
        r.ForRoom(Id);
        r.Validate();
        return r;
    }
}
