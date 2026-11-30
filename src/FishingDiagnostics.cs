using System;
using System.Globalization;
using System.Text;
namespace WoWProbe
{
    // Optional WF1 extension. Missing/restricted game APIs remain unknown.
    public sealed class FishingEnvironment
    {
        public bool Available,SwimmingKnown,Swimming,SubmergedKnown,Submerged,FallingKnown,Falling,BreathKnown,BreathActive,DamageAvailable,BindingsKnown,BindingsCorrect,DeathEventsKnown;
        public int BreathSeconds=65535,DamageKind,DamageAgeSeconds=65535;public uint DamageCount,DamageAmount,SourceHash,DeathCount;public string Source="";
        static uint U32(byte[] b,int i){return (uint)b[i]|(uint)b[i+1]<<8|(uint)b[i+2]<<16|(uint)b[i+3]<<24;}
        public static FishingEnvironment Decode(byte[] b)
        {
            var e=new FishingEnvironment();
            if(b[21]==0){for(int i=22;i<126;i++)if(b[i]!=0)throw new FormatException("WF1旧版保留位无效。");return e;}
            if(b[21]!=1||b[22]>127||b[23]>31||b[30]>10||b[45]>64)throw new FormatException("WF1环境字段无效。");
            for(int i=46+b[45];i<126;i++)if(b[i]!=0)throw new FormatException("WF1环境保留位无效。");
            e.Available=true;e.SwimmingKnown=(b[22]&1)!=0;e.SubmergedKnown=(b[22]&2)!=0;e.FallingKnown=(b[22]&4)!=0;e.BreathKnown=(b[22]&8)!=0;e.DamageAvailable=(b[22]&16)!=0;e.BindingsKnown=(b[22]&32)!=0;e.DeathEventsKnown=(b[22]&64)!=0;
            e.Swimming=(b[23]&1)!=0;e.Submerged=(b[23]&2)!=0;e.Falling=(b[23]&4)!=0;e.BreathActive=(b[23]&8)!=0;e.BindingsCorrect=(b[23]&16)!=0;
            if(e.Swimming&&!e.SwimmingKnown||e.Submerged&&!e.SubmergedKnown||e.Falling&&!e.FallingKnown||e.BreathActive&&!e.BreathKnown||e.BindingsCorrect&&!e.BindingsKnown)throw new FormatException("WF1环境已知标志不一致。");
            e.BreathSeconds=b[24]+256*b[25];e.DamageCount=U32(b,26);e.DamageKind=b[30];e.DamageAmount=U32(b,31);e.DamageAgeSeconds=b[35]+256*b[36];e.SourceHash=U32(b,37);e.DeathCount=U32(b,41);
            try{e.Source=new UTF8Encoding(false,true).GetString(b,46,b[45]).Replace('\r',' ').Replace('\n',' ').Replace('\t',' ');}catch(DecoderFallbackException){throw new FormatException("WF1伤害来源文字无效。");}return e;
        }
        public string DamageLabel{get{return new[]{"未知","近战伤害","远程伤害","法术伤害","溺水伤害","坠落伤害","疲劳伤害","熔岩伤害","黏液伤害","火焰伤害","其他环境伤害"}[DamageKind];}}
        static string Flag(bool known,bool value){return !known?"未知":value?"是":"否";}
        public string WaterSummary(){return "游泳="+Flag(SwimmingKnown,Swimming)+" 潜水="+Flag(SubmergedKnown,Submerged)+" 下落="+Flag(FallingKnown,Falling)+" 呼吸="+(!BreathKnown?"未知":!BreathActive?"未显示":BreathSeconds==65535?"显示/剩余未知":BreathSeconds+"秒")+" 伤害事件监听="+(DamageAvailable?"已注册（内容可能受限）":"未知/受限");}
        public string StateKey(){return Available+":"+SwimmingKnown+":"+Swimming+":"+SubmergedKnown+":"+Submerged+":"+FallingKnown+":"+Falling+":"+BreathKnown+":"+BreathActive+":"+DamageAvailable;}
    }
    public sealed class FishingDiagnosticJournal
    {
        readonly Action<string> log;FarmObservation previous;string state;long snapshotAt=-100000,moveAt=-100000,damageAt=-100000;double x,y;uint damage,death,whispers;bool haveDamage,haveWhispers;string damageText="";
        long unreadableAt=-1;string screen;
        public FishingDiagnosticJournal(Action<string> log){this.log=log;}
        public static bool Valid(OperationObservation o){return o!=null&&o.Farm!=null&&o.Fresh&&o.Farm.Fresh&&o.Farm.KnownCore&&o.Farm.ReadFailures==0;}
        public static string Position(FarmObservation f){return String.Format(CultureInfo.InvariantCulture,"实际地图={0}/{1} 区域={2} 实际坐标=({3:F4},{4:F4}) 朝向={5:F3} 血量={6}",f.MapId,f.MapMode,(f.Zone??"").Replace('\n',' '),f.X*100,f.Y*100,f.Facing,f.Health<=100?f.Health+"%":"未知");}
        public void Observe(OperationObservation o,FishingEnvironment env,long now,string phase)
        {
            if(!Valid(o))return;var f=o.Farm;env=env??new FishingEnvironment();
            if(unreadableAt>=0){log("状态读取恢复：中断持续="+((now-unreadableAt)/1000.0).ToString("0.0",CultureInfo.InvariantCulture)+"秒；"+Position(f));unreadableAt=-1;}
            string next=f.InCombat+":"+f.PlayerDead+":"+f.PlayerGhost+":"+f.MapId+":"+f.MapMode+":"+env.StateKey();
            bool changed=state!=next;bool hurt=previous!=null&&previous.Health<=100&&f.Health<=100&&f.Health<previous.Health;
            bool moved=previous!=null&&NavigationMath.Distance(f.X-x,f.Y-y,1)>.0001;
            if(env.Available){
                if(env.DamageCount!=0&&(!haveDamage||damage!=env.DamageCount)){
                    damage=env.DamageCount;haveDamage=true;damageAt=now-env.DamageAgeSeconds*1000L;
                    damageText=env.DamageLabel+" 来源="+(env.Source.Length==0?"未知":env.Source)+" 来源标识="+env.SourceHash+" 伤害="+env.DamageAmount+" 事件="+env.DamageCount;
                    log("伤害事件（采样到的最近一条）："+damageText+" 距今="+env.DamageAgeSeconds+"秒；"+Position(f));
                }
                if(env.DeathEventsKnown&&env.DeathCount!=death){death=env.DeathCount;log("插件死亡事件累计="+death+"；"+Position(f)+"（这是采样位置，可能已变化）");}
            }
            if(changed||hurt||now-snapshotAt>=10000||moved&&now-moveAt>=1000){
                log("状态记录：阶段="+phase+" "+Position(f)+" 战斗="+f.InCombat+" 死亡="+f.PlayerDead+" 幽魂="+f.PlayerGhost+"；"+env.WaterSummary());snapshotAt=now;if(moved){moveAt=now;x=f.X;y=f.Y;}
            }
            if(f.PlayerDead&&(previous==null||!previous.PlayerDead)){
                log("死亡观察："+Position(f)+"；"+env.WaterSummary()+"；最近存活采样="+(previous!=null&&!previous.PlayerDead&&!previous.PlayerGhost?Position(previous):"未知")+"；最近伤害="+(now-damageAt<=15000?damageText:"无近期可用记录")+"。最近伤害不等同于已确认致死原因。");
            }
            if(previous==null){x=f.X;y=f.Y;}previous=o.Clone().Farm;state=next;
        }
        public void ReadFailed(string reason,long now)
        {if(unreadableAt>=0)return;unreadableAt=now;log("首次状态读取中断："+reason+"；最后有效采样="+(previous==null?"无":Position(previous))+"。读不到状态不等同于服务器掉线。");}
        public void Login(FishingLoginFrame frame,string phase)
        {
            string value=FishingLoginScreen.Disconnected(frame.Lines)?"服务器断线弹窗":FishingLoginScreen.Reconnect(frame.Lines)?"重新连接页面":FishingLoginScreen.Login(frame.Lines)?"账号登录页面":QuickMenuText.HasContext(frame.Lines,true)&&QuickMenuText.Find(frame.Lines,true)!=null?"角色选择页面":frame.World?(frame.ReadyWorld?"游戏内/已就绪":"游戏内/尚未就绪"):"未识别/加载中";
            if(value==screen)return;screen=value;log("连接画面变化："+value+"；当前流程="+phase+"。本条时间是首次识别该画面的时刻。");
        }
        public void Whisper(FishingSocialObservation info)
        {
            if(info==null||!info.Known)return;
            if(!haveWhispers){haveWhispers=true;whispers=info.WhisperCount;log("私信监测基线：本次插件会话累计="+whispers+"；基线不作为新私信或回复成功。");return;}
            if(info.WhisperCount==whispers)return;
            if(info.WhisperCount<whispers)log("私信计数已重置：当前="+info.WhisperCount+"；按新插件会话核对。");
            else log("收到新私信反馈：新增="+(info.WhisperCount-whispers)+" 累计="+info.WhisperCount+" 最近发送者标识="+info.SenderHash+"；尚未确认回复，不保存正文。");
            whispers=info.WhisperCount;
        }
    }
}
