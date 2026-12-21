using System;
using WoWProbe;
class QuickCorpseTests
{
    static int passed,failed;static void Check(bool b){if(!b)throw new Exception("Unexpected corpse behavior");}
    static FarmObservation O(){return new FarmObservation{Fresh=true,KnownCore=true,Health=100,TargetExists=true,TargetIdentityKnown=true,TargetToken=7,TargetDeadKnown=true,TargetDead=true,AttackabilityKnown=true,LootKnown=true,Lootable=true,LootEventsKnown=true,SkinKnown=true,Skinnable=true,SkinBindingKnown=true,SkinBindingCorrect=true,SkinSuccessKnown=true,CastEventsKnown=true,CastingKnown=true};}
    static void Test(string name,Action body){try{body();passed++;Console.WriteLine("PASS "+name);}catch(Exception ex){failed++;Console.WriteLine("FAIL "+name+": "+ex.Message);}}
    static int Main()
    {
        QuickCorpse.SettleDelayOverride=500;QuickCorpse.LootHoldOverride=80;QuickTimings.PressOverride=80;QuickTimings.LootToSkinOverride=600;
        Test("loot only checks current lootability and avoids second roadside interaction",()=>{
            var o=O();var c=new QuickCorpse(7,false,o,0,true);
            var cmd=c.Step(o,500);Check(cmd.Action==QuickAction.Loot&&cmd.RequireLootable);
            o.LootKnown=false;Check(c.Step(o,2100).Action==QuickAction.None);
            c=new QuickCorpse(7,false,o,0);Check(c.Step(o,500).Action==QuickAction.None);
        });
        Test("remaining attackers interrupt even a new corpse immediately and no skin retry occurs in combat",()=>{var o=O();o.InCombat=true;var c=new QuickCorpse(7,true,o,0);for(int t=0;t<3000;t+=100){Check(c.Step(o,t,true).Action==QuickAction.None&&c.Interrupted&&!c.Done);}o.InCombat=false;c.Resume(o,3000);Check(c.Step(o,3499).Action==QuickAction.None);Check(c.Step(o,3500).Action==QuickAction.Loot);});
        Test("selected looted corpse skins with key seven without chat command",()=>{var o=O();var c=new QuickCorpse(7,true,o,0);Check(c.Step(o,500).Action==QuickAction.Loot);o.LootOpened=o.LootClosed=1;o.Lootable=false;var skin=c.Step(o,1200);Check(skin.Action==QuickAction.Skin&&skin.Key==55&&skin.SelectName==null&&QuickCombat.Matches(skin,o)&&!QuickCombat.MatchesChatCommand(skin,o));o.InCombat=true;Check(!QuickCombat.Matches(skin,o));});
        Test("combat immediately interrupts active looting or skinning even before attacker selection or health loss",()=>{for(int phase=0;phase<2;phase++){var o=O();if(phase==1)o.Lootable=false;var c=new QuickCorpse(7,true,o,0);Check(c.Step(o,500).Action==(phase==0?QuickAction.Loot:QuickAction.Skin));o.InCombat=true;Check(c.Step(o,501).Action==QuickAction.None&&c.Interrupted&&!c.Done);o.InCombat=false;c.Resume(o,600);Check(c.Step(o,1099).Action==QuickAction.None);Check(c.Step(o,1100).Action==(phase==0?QuickAction.Loot:QuickAction.Skin));}});
        Test("loot open and close precede one skin action and a dedicated success event",()=>{var o=O();var c=new QuickCorpse(7,true,o,0);Check(c.Step(o,500).Action==QuickAction.Loot);o.LootOpened=o.LootClosed=1;o.Lootable=false;Check(c.Step(o,1200).Action==QuickAction.Skin&&c.Loots==1);o.SkinSuccess=1;o.TargetExists=false;Check(c.Step(o,1500).Action==QuickAction.None&&!c.Done);c.Step(o,2800);Check(c.Done&&c.Skins==1);c.Step(o,3000);Check(c.Skins==1);});
        Test("lootability dropping before window events never races a skin key",()=>{var o=O();var c=new QuickCorpse(7,true,o,0);Check(c.Step(o,500).Action==QuickAction.Loot);o.Lootable=false;Check(c.Step(o,670).Action==QuickAction.None&&c.Skins==0);o.LootOpened=o.LootClosed=1;Check(c.Step(o,900).Action==QuickAction.None);Check(c.Step(o,1200).Action==QuickAction.Skin);});
        Test("lost corpse is reselected once and another dead token cannot authorize loot",()=>{var o=O();o.TargetExists=false;var c=new QuickCorpse(7,true,o,0);Check(c.Step(o,500).Action==QuickAction.CorpseSelect);o.TargetExists=true;o.TargetToken=8;Check(c.Step(o,1500).Action==QuickAction.None);c.Step(o,3600);Check(c.Done&&c.Loots==0&&c.Skins==0);});
        Test("stale data or player death cancels corpse actions",()=>{for(int i=0;i<2;i++){var o=O();var c=new QuickCorpse(7,true,o,0);if(i==0)o.Fresh=false;else o.PlayerDead=true;Check(c.Step(o,3100).Action==QuickAction.None&&c.Done&&c.Skins==0);}});
        Test("verified new attacker pauses corpse immediately without discarding it",()=>{var o=O();var c=new QuickCorpse(7,true,o,0);o.InCombat=true;o.TargetToken=8;o.TargetDead=false;o.TargetCanAttack=true;Check(c.Step(o,600).Action==QuickAction.None&&c.Interrupted&&!c.Done&&c.Loots==0&&c.Skins==0);});
        Test("recorded post kill combat lag retains the corpse until target reselect loot and skin",()=>{var o=O();var c=new QuickCorpse(7,true,o,0);o.InCombat=true;o.TargetExists=false;Check(c.Step(o,600).Action==QuickAction.None&&!c.Done&&!c.Interrupted);Check(c.Step(o,1400).Action==QuickAction.None&&!c.Done);o.InCombat=false;Check(c.Step(o,1200).Action==QuickAction.None);Check(c.Step(o,1699).Action==QuickAction.None);Check(c.Step(o,1700).Action==QuickAction.CorpseSelect);o.TargetExists=true;Check(c.Step(o,2300).Action==QuickAction.Loot);o.LootOpened=o.LootClosed=1;o.Lootable=false;Check(c.Step(o,3000).Action==QuickAction.Skin);o.SkinSuccess=1;c.Step(o,4600);Check(c.Done&&c.Loots==1&&c.Skins==1);});
        Test("health loss and prolonged combat yield while a transient flag alone does not",()=>{for(int i=0;i<2;i++){var o=O();var c=new QuickCorpse(7,true,o,0);o.InCombat=true;c.Step(o,600);if(i==0)o.Health=95;c.Step(o,i==0?700:3200);Check(c.Interrupted&&!c.Done);}});
        Test("unconfirmed loot times out without skinning or success credit",()=>{var o=O();var c=new QuickCorpse(7,true,o,0);Check(c.Step(o,500).Action==QuickAction.Loot);c.Step(o,5600);Check(c.Done&&c.Loots==0&&c.Skins==0);});
        Test("non skinnable unknown skin and wrong bindings do not emit skin keys",()=>{for(int i=0;i<3;i++){var o=O();o.Lootable=false;if(i==0)o.Skinnable=false;if(i==1)o.SkinKnown=false;if(i==2)o.SkinBindingCorrect=false;var c=new QuickCorpse(7,true,o,0);Check(c.Step(o,500).Action==QuickAction.None&&c.Done&&c.Skins==0);}});
        Test("failed skinning or elapsed cast deadline never becomes success",()=>{for(int i=0;i<2;i++){var o=O();o.Lootable=false;var c=new QuickCorpse(7,true,o,0);Check(c.Step(o,500).Action==QuickAction.Skin);if(i==0)o.CastFailed=1;c.Step(o,i==0?600:8600);Check(c.Done&&c.Skins==0);}});
        Test("cleared target after loot is reselected separately for optional skinning",()=>{var o=O();var c=new QuickCorpse(7,true,o,0);c.Step(o,500);o.LootOpened=o.LootClosed=1;o.TargetExists=false;Check(c.Step(o,1000).Action==QuickAction.CorpseSelect&&c.Loots==1);o.TargetExists=true;o.Lootable=false;Check(c.Step(o,1500).Action==QuickAction.Skin);});
        Test("failed last target selection retries the full name but only the original token may be looted",()=>{var o=O();o.TargetName="山猪";o.TargetExists=false;var c=new QuickCorpse(7,true,o,0);Check(c.Step(o,600).Action==QuickAction.CorpseSelect);var retry=c.Step(o,1700);Check(retry.Action==QuickAction.CorpseSelect&&retry.SelectName=="山猪");o.TargetExists=true;o.TargetToken=8;Check(c.Step(o,2000).Action==QuickAction.None&&c.Loots==0);o.TargetToken=7;Check(c.Step(o,2300).Action==QuickAction.Loot);});
        Test("interaction skinning uses F after confirmed loot without a 7 binding",()=>{var o=O();o.SkinBindingKnown=o.SkinBindingCorrect=false;o.InteractBindingKnown=o.InteractBindingCorrect=true;var c=new QuickCorpse(7,true,o,0,false,"wolf",true,true);Check(c.Step(o,500).Action==QuickAction.Loot);o.LootOpened=o.LootClosed=1;o.Lootable=false;var skin=c.Step(o,1200);Check(skin.Action==QuickAction.Skin&&skin.Key==70&&QuickCombat.Matches(skin,o));o.InCombat=true;Check(!QuickCombat.Matches(skin,o));c.Step(o,1300);Check(c.Interrupted&&c.Skins==0);});
        Test("interaction skinning requires the live F binding and its own success event",()=>{var o=O();o.Lootable=false;o.SkinBindingKnown=o.SkinBindingCorrect=false;var c=new QuickCorpse(7,true,o,0,false,"wolf",true,true);Check(c.Step(o,500).Action==QuickAction.None&&c.Done&&c.Skins==0);o.InteractBindingKnown=o.InteractBindingCorrect=true;c=new QuickCorpse(7,true,o,0,false,"wolf",true,true);Check(c.Step(o,500).Key==70);c.Step(o,2200);Check(!c.Done&&c.Skins==0);o.SkinSuccess++;c.Step(o,2300);Check(c.Done&&c.Skins==1);});
        Test("hotkey reselect never retries a name or toggles F8 repeatedly",()=>{var o=O();o.TargetExists=false;var c=new QuickCorpse(7,true,o,0,false,"wolf",true,true);Check(c.Step(o,500).Action==QuickAction.CorpseSelect);Check(c.Step(o,1700).Action==QuickAction.None);c.Step(o,3600);Check(c.Done&&c.Loots==0&&c.Skins==0);});
        Test("hotkey resume carries no name fallback and diagnoses the configured reselect key",()=>{var o=O();o.TargetExists=false;var c=new QuickCorpse(7,true,o,0,false,"wolf",true,true,"F6");c.Resume(o,100);var first=c.Step(o,600);Check(first.Action==QuickAction.CorpseSelect&&first.SelectName==null);var done=c.Step(o,3700);Check(c.Done&&done.Report&&done.Reason.Contains("F6")&&c.Loots==0&&c.Skins==0);});
        Test("missed corpse interaction retries at intervals and completes from real window counters",()=>{var o=O();var c=new QuickCorpse(7,false,o,0,false,"wolf",false,true);Check(c.Step(o,500).Action==QuickAction.Loot);Check(c.Step(o,1900).Action==QuickAction.None);Check(c.Step(o,2000).Action==QuickAction.Loot);o.LootOpened++;Check(c.Step(o,3500).Action==QuickAction.None);o.LootClosed++;c.Step(o,3700);Check(c.Done&&c.Loots==1);});
        Test("loot retries stay bounded and never act on a changed target open window or combat",()=>{for(int i=0;i<6;i++){var o=O();var c=new QuickCorpse(7,false,o,0);c.Step(o,500);if(i==0)o.TargetToken++;if(i==1)o.InCombat=true;if(i==2)o.LootOpened++;if(i==3)o.Casting=true;if(i==4)o.Lootable=false;if(i==5)o.LootEventsKnown=false;Check(c.Step(o,2000).Action!=QuickAction.Loot&&c.Loots==0);}var x=O();var retry=new QuickCorpse(7,false,x,0);Check(retry.Step(x,500).Action==QuickAction.Loot);Check(retry.Step(x,2000).Action==QuickAction.Loot);Check(retry.Step(x,3500).Action==QuickAction.Loot);Check(retry.Step(x,5000).Action==QuickAction.None);retry.Step(x,5500);Check(retry.Done&&retry.Loots==0);});
        Test("loot settle delay and hold are randomized per corpse within bounded ranges",()=>{
            QuickCorpse.SettleDelayOverride=-1;QuickCorpse.LootHoldOverride=-1;
            try{
                int minDelay=Int32.MaxValue,maxDelay=0,minHold=Int32.MaxValue,maxHold=0;bool sawVariation=false;int prior=-1;
                for(int n=0;n<40;n++){
                    var o=O();var c=new QuickCorpse(7,false,o,0);
                    var loot=c.Step(o,1000);Check(loot.Action==QuickAction.Loot);
                    Check(loot.Hold>=60&&loot.Hold<=120);minHold=Math.Min(minHold,loot.Hold);maxHold=Math.Max(maxHold,loot.Hold);
                    var probe=O();var d=new QuickCorpse(7,false,probe,0);int at=-1;
                    for(int t=500;t<=800;t+=5){var cmd=d.Step(probe,t);if(cmd.Action==QuickAction.Loot){at=t;break;}}
                    Check(at>=500&&at<=780);minDelay=Math.Min(minDelay,at);maxDelay=Math.Max(maxDelay,at);
                    if(prior>=0&&at!=prior)sawVariation=true;prior=at;
                }
                Check(sawVariation&&maxHold>minHold&&maxDelay>=minDelay);
            }finally{QuickCorpse.SettleDelayOverride=500;QuickCorpse.LootHoldOverride=80;}
        });
        Test("skin command carries a bounded randomized hold drawn from the timing source",()=>{
            QuickTimings.PressOverride=-1;
            try{
                bool varied=false;int prior=-1;
                for(int n=0;n<40;n++){
                    var o=O();var c=new QuickCorpse(7,true,o,0);
                    Check(c.Step(o,500).Action==QuickAction.Loot);
                    o.LootOpened=o.LootClosed=1;o.Lootable=false;
                    QuickCommand skin=null;
                    for(int t=500;t<=1200;t+=10){var cmd=c.Step(o,t);if(cmd.Action==QuickAction.Skin){skin=cmd;break;}}
                    Check(skin!=null&&skin.Hold>=60&&skin.Hold<=120);
                    if(prior>=0&&skin.Hold!=prior)varied=true;prior=skin.Hold;
                }
                Check(varied);
            }finally{QuickTimings.PressOverride=80;}
        });
        Console.WriteLine("Quick corpse tests: "+passed+" passed, "+failed+" failed. Simulated observations only.");return failed==0?0:1;
    }
}
