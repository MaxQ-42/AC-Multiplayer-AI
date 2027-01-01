#if QA
using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
partial class Dashboard {
    static void CheckBot(bool ok,string msg){if(!ok)throw new Exception("Roster: "+msg);}
    void TestRoster(){
        int checkedPlans=0;
        foreach(var id in RaceSettings.ids){
            var r=RaceSettings.Defaults(id);
            for(int mode=0;mode<3;mode++){
                r.aiFleet=mode;
                foreach(int n in new[]{1,2,3,20}){
                    r.ResizeHumans(n);
                    for(int k=0;k<=20;k++){
                        r.ResizeGrid(k);r.aiPaintOffset=37*k;
                        var plan=Garage.Resolve(id,r);
                        var again=Garage.Resolve(id,r);
                        CheckBot(again.Skins.SequenceEqual(plan.Skins)&&again.Models.SequenceEqual(plan.Models),"unstable");
                        CheckBot(plan.Slots.Distinct().Count()==r.Total&&plan.Slots.All(s=>s>=1&&s<=r.Total),"slot collision");
                        for(int j=0;j<r.Total;j++){
                            string model=plan.Models[j];
                            var paints=Garage.SkinsFor(model);
                            CheckBot(RaceSettings.Allowed(id,model)&&paints.Contains(plan.Skins[j]),"invalid choice");
                            if(j<n&&j<r.humanCount){
                                CheckBot(model==r.HumanModel(j)&&plan.Skins[j]==r.HumanSkin(j)&&plan.Slots[j]==r.HumanSlot(j),"human moved");continue;
                            }
                            if(mode==1)CheckBot(model==r.hostModel,"host mode");
                            if(mode==2)CheckBot(plan.Models.Take(r.humanCount).Contains(model),"rotating mode");
                            if(plan.Duplicate[j])CheckBot(paints.All(p=>plan.Uses(model,p,-1)>0),"available skin skipped");
                        }
                        checkedPlans++;
                    }
                }
            }
        }
        var testpath=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"roster-check.json");
        venue=5;settings=RaceSettings.Defaults(Id);settings.SetTrack(TrackData.Get("spa"));RefreshForm();
        count.Value=20;ShowPage(0);nextDrivers.PerformClick();CheckBot(pg==1,"AI shortcut");SelectBot(0);
        CheckBot(botPlan.Models.Distinct().Count()==4&&!botPlan.Duplicate.Any(x=>x),"LMP2 auto");
        CheckBot(botPlan.Skins.Where(x=>x.Contains("#")).Select(x=>x.Split('#')[1].Split(' ')[0]).Distinct().Count()==22,"LMP2 numbers");
        CheckBot(opponentList.CanScroll&&!nextDrivers.Visible,"single-page scroll");
        var router=new WheelRouter();
        var wmsg=Message.Create(opponentList.Handle,0x20a,(IntPtr)(-120<<16),IntPtr.Zero);
        WheelRouter.TestHit=opponentList.Handle;
        try{router.PreFilterMessage(ref wmsg);}finally{WheelRouter.TestHit=IntPtr.Zero;}
        CheckBot(opponentList.ScrollOffset>0,"wheel scroll ai list");
        SelectBot(19);
        CheckBot(botIndex==19&&botModel.Items.Count==5,"selection 20");
        string nominated=botPlan.Models[2],skin=botPlan.Skins[2];
        botModel.SelectedIndex=Array.IndexOf(ids,nominated)+1;
        botSkin.SelectedIndex=Array.IndexOf(botSkins,skin)+1;
        CheckBot(botPlan.Models[21]==nominated&&botPlan.Skins[21]==skin&&botPlan.Skins[2]!=skin&&!botPlan.Duplicate.Any(x=>x),"reserve late manual before auto");
        botOwnLevel.Checked=true;botSkill.Value=94;botAgg.Value=67;
        CheckBot(settings.strength[19]==94&&settings.aggression[19]==67,"set level");
        WheelTest(this);Snap("ai20custom");
        CheckBot(botPhoto.PreviewId==nominated+"|"+skin,"stale paint preview");
        shufflePaint.PerformClick();CheckBot(settings.aiPaintOffset>0&&botPlan.Skins[21]==skin,"preserve fixed paint");
        int savedOffset=settings.aiPaintOffset;
        unify.PerformClick();CheckBot(settings.Uniform()&&settings.aiSkins[19]==skin,"unify reset car");
        count.Value=0;CheckBot(!aiTable.Visible&&emptyAI.Visible,"empty");
        count.Value=20;SelectBot(19);
        CheckBot(botSkin.SelectedIndex>0&&settings.aiSkins[19]==skin,"restore hidden row");
        settings.SetHuman(0,settings.hostModel,settings.hostSkin,22);
        settings.SetHuman(1,settings.guestModel,settings.guestSkin,21);RefreshForm();
        CheckBot(botPlan.Slots[21]==20&&botPlan.Skins[21]==skin,"reorder");
        settings.Save(testpath);settings=RaceSettings.Read(testpath);settings.ForRoom(Id);RefreshForm();
        CheckBot(settings.aiModels[19]==nominated&&settings.aiSkins[19]==skin&&settings.aiPaintOffset==savedOffset,"save/load");
        SelectBot(0);botModel.SelectedIndex=Array.IndexOf(ids,nominated)+1;
        botSkin.SelectedIndex=Array.IndexOf(botSkins,skin)+1;
        CheckBot(botPlan.Duplicate[2]&&botPlan.Duplicate[21],"duplicate warning");
        autoBot.PerformClick();CheckBot(settings.aiModels[0]==null&&!botPlan.Duplicate[21],"per-bot auto");
        var guestPick=botPlan.Skins[2];var guestCar=botPlan.Models[2];
        settings.SetHuman(1,guestCar,guestPick,settings.guestSlot);RefreshForm();
        CheckBot(botPlan.Uses(guestCar,guestPick,1)==0&&botPlan.Skins[21]==skin,"guest change");
        autoFleet.SelectedIndex=1;CheckBot(botPlan.Models.Skip(2).Take(19).All(x=>x==settings.hostModel),"mode 1");
        autoFleet.SelectedIndex=2;CheckBot(botPlan.Models.Skip(2).Take(19).All(x=>x==settings.hostModel||x==settings.guestModel),"mode 2");
        botSkin.SelectedIndex=3;CheckBot(!string.IsNullOrEmpty(settings.aiModels[0])&&settings.aiSkins[0]==botSkins[2],"pin from skin");
        settings.ResetAICars();RefreshForm();CheckBot(!autoAll.Enabled&&autoFleet.SelectedIndex==0,"full reset");
        settings.aiModels[3]=settings.hostModel;settings.aiSkins[3]="../invalid";
        bool rejected=false;try{Garage.Resolve(Id,settings);}catch(InvalidDataException){rejected=true;}
        CheckBot(rejected,"bad paint");
        settings.aiModels[3]=RaceSettings.Touring[1];settings.aiSkins[3]=null;
        rejected=false;try{Garage.Resolve(Id,settings);}catch(InvalidDataException){rejected=true;}
        CheckBot(rejected,"wrong class");
        settings.ResetAICars();
        venue=3;settings=RaceSettings.Defaults(Id);settings.ResizeGrid(20);RefreshForm();
        CheckBot(botSkins.Length==2&&botPlan.Duplicate.Skip(2).All(x=>x)&&Math.Abs(botPlan.Skins.Count(x=>x=="16")-botPlan.Skins.Count(x=>x=="44"))<=1,"SF26");
        Snap("aiLimited");
        venue=4;settings=RaceSettings.Defaults(Id);settings.ResizeGrid(20);RefreshForm();
        CheckBot(botPlan.Models.Distinct().Count()==8&&botModel.Items.Count==9,"TCR mixed");
        Snap("aiTcr");SelectBot(0);ShowPage(6);dirty=false;
        File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"roster.txt"),"PASS "+checkedPlans+" automatic grids incl. capped slots. AI 20, skin lock, manual duplicates, guest picks, overflow, level isolation, save/load, invalid input, all 6 groups, all 3 modes.");
    }
}
#endif
