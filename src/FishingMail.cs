using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Web.Script.Serialization;
namespace WoWProbe
{
    public sealed class FishingMailSettings
    {
        public bool Enabled;public string Recipient="",Items="",InteractKey="F";
        public RouteDocument Route;public double Facing;public FishingRegion HoverRegion;
        public bool RouteReduced;
        public HashSet<uint> Names(){var result=new HashSet<uint>();foreach(string s in (Items??"").Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)){string n=s.Trim();if(n.Length>0)result.Add(TargetCatalog.HashName(n));}return result;}
        public void Validate(bool ready,NavigationCalibration cal)
        {
            if(Recipient==null||Items==null||Recipient.Length>100||Items.Length>16000)throw new FormatException("邮寄设置无效。");
            // Legacy InteractKey is retained for configuration compatibility only.
            if(!Enabled||!ready)return;
            if(String.IsNullOrWhiteSpace(Recipient)||Recipient.IndexOfAny(new[]{'\r','\n','\t','/','|'})>=0)throw new FormatException("请填写准确的邮寄收件人名称（允许空格，可含-服务器）。");
            if(Names().Count==0)throw new FormatException("请填写邮寄物品完整名称，每行一个。");
            if(Route==null)throw new FormatException("请先录制邮箱路线。");Route.Validate();
            if(!MapIdentity.Matches(Route.MapId,Route.MapMode,Route.Zone,cal.MapId,cal.MapMode,cal.Zone))throw new FormatException("邮箱路线与当前钓点地图不一致。");
            if(!NavigationMath.InRange(Facing,0,Math.PI*2))throw new FormatException("邮箱终点朝向无效。");
        }
    }
    public static class FishingMailboxSearch
    {
        public static bool Matches(FishingMailFrame m,Point p){return m.MailboxHoverKnown&&m.MailboxHovered&&Math.Abs(m.HoverPoint.X-p.X)<=4&&Math.Abs(m.HoverPoint.Y-p.Y)<=4;}
        public static IEnumerable<Point> Points(Size size,FishingRegion r){
            var seen=new HashSet<Point>();var center=new Point((int)((r.X+r.Width/2)*size.Width),(int)((r.Y+r.Height/2)*size.Height));
            for(int ring=0;ring<=2;ring++)for(int y=-ring;y<=ring;y++)for(int x=-ring;x<=ring;x++){
                var p=new Point(center.X+x*24,center.Y+y*24);if(p.X>0&&p.Y>0&&p.X<size.Width&&p.Y<size.Height&&seen.Add(p))yield return p;
            }
            for(double y=.28;y<=.80;y+=.065)for(double x=.22;x<=.82;x+=.045){var p=new Point((int)(x*size.Width),(int)(y*size.Height));if(seen.Add(p))yield return p;}
        }
    }
    public sealed class FishingMailFrame
    {
        public bool MailboxHoverKnown,MailboxHovered;public Point HoverPoint;
        public int Focus,Sequence,Count,Total,Page,Bag,Slot,Quantity;public uint Success,Failed,Recipient,Money,Name,Item,Revision,Sum;
        public bool Open,Send,UnsafeInbox,SafeItem,RecipientFocused,SendStateKnown,SendEnabled;public uint HoveredItem;public int Cod,ItemStatus;public Rectangle ItemRect;public Rectangle[] Buttons=new Rectangle[6];
        static int U16(byte[] b,int i){return b[i]+256*b[i+1];}static uint U32(byte[] b,int i){return (uint)U16(b,i)|((uint)U16(b,i+2)<<16);}
        static Rectangle Rect(byte[] b,int i,Size size){return new Rectangle((int)(U16(b,i)*size.Width/65535.0),(int)(U16(b,i+2)*size.Height/65535.0),(int)(U16(b,i+4)*size.Width/65535.0),(int)(U16(b,i+6)*size.Height/65535.0));}
        public static FishingMailFrame Decode(byte[] b,Size size)
        {
            if(b==null||b.Length!=128||b[0]!=87||b[1]!=77||b[2]!=49||b[3]!=1)throw new FormatException("WM1邮箱反馈未加载。");
            int a=0,c=0;for(int i=0;i<126;i++){a=(a+b[i])%255;c=(c+a)%255;}if(a!=b[126]||c!=b[127]||b[7]>12||U16(b,26)>200||U16(b,28)>U16(b,26))throw new FormatException("WM1邮箱反馈校验失败。");
            var f=new FishingMailFrame{Sequence=U16(b,4),Open=(b[6]&1)!=0,Send=(b[6]&2)!=0,Count=b[7],Success=U32(b,8),Failed=U32(b,12),Recipient=U32(b,16),Money=U32(b,20),Cod=b[24],UnsafeInbox=b[25]!=0,Total=U16(b,26),Page=U16(b,28),Name=U32(b,30),Item=U32(b,34),Quantity=U16(b,38),Bag=b[40],Slot=b[41],SafeItem=b[42]==1,ItemRect=b[43]==1?Rect(b,44,size):Rectangle.Empty,Revision=U32(b,52),Sum=U32(b,120)};
            f.Focus=b[117];f.MailboxHoverKnown=b[111]==1;f.MailboxHovered=b[112]==1;f.HoverPoint=new Point((int)(U16(b,113)*size.Width/65535.0),(int)(U16(b,115)*size.Height/65535.0));f.SendStateKnown=b[109]==1;f.SendEnabled=b[110]==1;f.ItemStatus=b[42];f.HoveredItem=U32(b,104);f.RecipientFocused=b[108]==1;for(int i=0;i<6;i++)f.Buttons[i]=Rect(b,56+i*8,size);return f;
        }
        public bool Eligible(HashSet<uint> names){return Item>0&&Quantity>0&&SafeItem&&names.Contains(Name);}
        public void CheckEnvelope(string recipient,int count,uint sum){if(!Open||!Send||Recipient!=TargetCatalog.HashName(recipient)||Money!=0||Cod!=0||Count!=count||Sum!=sum)throw new InvalidOperationException("邮寄收件人、附件或金额发生变化；未发送，请核对。");}
    }
    public static class FishingMailReadiness
    {
        public static bool Temporary(OperationObservation o)
        {
            var f=o.Farm;
            return (!o.Fresh||!f.Fresh||!f.KnownCore||!f.ChatOpenKnown||!o.CursorKnown||!o.ConfirmationKnown)&&!f.PlayerDead&&!f.PlayerGhost&&!f.InCombat&&!f.Casting&&!f.Channeling&&!f.ChatOpen&&!(o.CursorKnown&&!o.CursorEmpty)&&!o.ConfirmationVisible;
        }
        public static string Blocked(OperationObservation o)
        {
            var f=o.Farm;
            if(f.PlayerDead||f.PlayerGhost)return "角色死亡或幽魂";
            if(f.InCombat)return "角色进入战斗";
            if(f.Casting||f.Channeling)return "角色正在施法";
            if(f.ChatOpen)return "聊天框正在输入";
            if(o.CursorKnown&&!o.CursorEmpty)return "鼠标正在携带物品";
            if(o.ConfirmationVisible)return "存在确认弹窗";
            if(!o.Fresh||!f.Fresh||!f.KnownCore)return "角色核心状态未知或过期";
            if(!f.ChatOpenKnown||!o.CursorKnown||!o.ConfirmationKnown)return "聊天、光标或弹窗状态尚不可读";
            return null;
        }
    }
    public sealed class FishingMailCheckpoint
    {
        public string Phase="Go";public int Index;public RouteDocument Route;public FishingPoint ReturnPoint;public FishingMailSettings Settings;public bool RouteReduced;public bool RecoveryNavigation;
        public void Save(string path){RouteFiles.Save(path,new JavaScriptSerializer{MaxJsonLength=RouteFiles.MaxBytes}.Serialize(this));}
        public static FishingMailCheckpoint Load(string path){var c=new JavaScriptSerializer{MaxJsonLength=RouteFiles.MaxBytes}.Deserialize<FishingMailCheckpoint>(File.ReadAllText(path));if(c==null||c.Route==null||c.ReturnPoint==null||c.Settings==null||(c.Phase!="Go"&&c.Phase!="Mail"&&c.Phase!="Back")||c.Index<0||c.Index>c.Route.Points.Count)throw new FormatException("邮箱任务断点无效。");c.Route.Validate();return c;}
        public static FishingMailCheckpoint Create(FishingMailSettings s,FishingPoint point){return new FishingMailCheckpoint{Settings=s,Route=s.Route.Clone(),ReturnPoint=point,RouteReduced=s.RouteReduced};}
    }
    public static partial class GrindCli
    {
        internal static FishingMailFrame FishingMail()
        {
            if(!located)throw new InvalidOperationException("请加载新版WoWProbe插件并/reload，邮箱反馈尚不可读。");
            var area=new Rectangle(firstCenter.X-cell/2,firstCenter.Y-cell/2+44*cell,32*cell,12*cell);
            if(!client.Contains(area))throw new InvalidOperationException("邮箱反馈面板超出游戏窗口。");
            try{using(var bitmap=Native.Capture(area))return FishingMailFrame.Decode(PixelCodec.Decode(bitmap,cell/2,cell/2,cell),Native.ClientBounds(target).Size);}catch(FormatException e){throw new InvalidOperationException("邮箱反馈不可读，请更新WoWProbe后/reload。"+e.Message);}
        }
    }
    public sealed partial class FishingNativeHost
    {
        FishingMailFrame MailRead()
        {
            long until=clock()+2500;bool reported=false;
            while(true){
                Destination();var o=Read();var f=o.Farm;
                string blocked=FishingMailReadiness.Blocked(o);
                if(blocked!=null){
                    if(FishingMailReadiness.Temporary(o)&&clock()<until){if(!reported){report("邮箱反馈短暂不可读，保留本批已处理格子，最多等待2.5秒；恢复后继续。");reported=true;}Idle(80);continue;}
                    throw new InvalidOperationException("邮箱操作暂停："+blocked);
                }
                var m=GrindCli.FishingMail();
                if(((o.Sequence-m.Sequence+65536)%65536)<=2)return m;
                if(clock()>=until)throw new InvalidOperationException("邮箱反馈过期，未点击；本批记录保留。");Idle(40);
            }
        }

        void MailClick(Rectangle rect,bool right,FishingMailFrame item=null)
        {
            Destination();var bounds=Native.ClientBounds(Window);if(rect.Width<2||rect.Height<2||!new Rectangle(Point.Empty,bounds.Size).Contains(rect))throw new InvalidOperationException("未定位邮箱按钮或背包物品格；请保持窗口可见。");
            if(Backend.IsKeyAlreadyDown(1)||Backend.IsKeyAlreadyDown(2))throw new InvalidOperationException("用户正在使用鼠标。");
            Native.MoveMouse(new Point(bounds.X+rect.X+rect.Width/2,bounds.Y+rect.Y+rect.Height/2));Destination();
            if(item!=null){var verify=MailWait(m=>m.HoveredItem==item.Item,2000,"鼠标悬停物品与选定物品不符，未右键。");if(verify.Revision!=item.Revision||verify.Count!=item.Count||verify.Sum!=item.Sum||!verify.Open||!verify.Send)throw new InvalidOperationException("背包或附件变化，未右键。");}
            if(bounds!=Native.ClientBounds(Window))throw new InvalidOperationException("窗口位置变化，未点击。");
            int hold=Timing.Tap();Backend.Plan(right?(ushort)2:(ushort)1,hold);try{Mouse(right,false);WaitMenuHold(hold);}finally{Mouse(right,true);}Idle(200);
        }
        FishingMailFrame MailWait(Func<FishingMailFrame,bool> test,int milliseconds,string error)
        {long until=clock()+milliseconds;do{var m=MailRead();if(test(m))return m;Idle(80);}while(clock()<until);throw new InvalidOperationException(error);}
        void MailRecipient(string name)
        {
            var m=MailRead();MailClick(m.Buttons[2],false);Destination();
            MailWait(x=>x.RecipientFocused,2000,"收件人输入框未获得焦点。");
            try{Backend.KeyDown(17);Backend.KeyDown(65);System.Threading.Thread.Sleep(60);}finally{Backend.KeyUp(65);Backend.KeyUp(17);}Idle(100);
            foreach(char c in name){Destination();if(!MailRead().RecipientFocused)throw new InvalidOperationException("收件人输入框失去焦点，停止输入。");Native.SendUnicodeChar(c,Timing.Tap(),WaitMenuHold,null);}
            // Tab ends name completion without submitting the message.
            MenuKey(9);MailWait(x=>x.Recipient==TargetCatalog.HashName(name),3000,"收件人输入未核对成功，未发送。");
        }
        void OpenMailbox(FishingMailSettings settings)
        {
            Destination();var r=settings.HoverRegion;
            if(r==null||!r.Valid)throw new InvalidOperationException("请先框选邮箱实体的鼠标点击位置。");
            if(MailRead().Open)return;
            if(!MailRead().MailboxHoverKnown)throw new InvalidOperationException("邮箱定位需要更新配套WoWProbe并/reload；未盲点旧屏幕位置。");
            var o=Read();var cal=map.Clone();cal.MapId=o.Farm.MapId;cal.MapMode=o.Farm.MapMode;cal.Zone=o.Farm.Zone;
            var bounds=Native.ClientBounds(Window);
            Native.MoveMouse(new Point(bounds.X+bounds.Width/2,bounds.Y+bounds.Height/2));
            MouseLookInput.Run(1,0,()=>{Destination();if(FishingMailReadiness.Blocked(Read())!=null)throw new InvalidOperationException("邮箱视角调整条件改变。");},()=>Backend.IsKeyAlreadyDown(1)||Backend.IsKeyAlreadyDown(2)||!ModifiersReleased,()=>Mouse(true,false),()=>Mouse(true,true),Native.MoveMouseRelative,Idle);
            foreach(double offset in new double[]{0,.45,-.45,.9,-.9}){
                double facing=(settings.Facing+offset+Math.PI*2)%(Math.PI*2);long until=clock()+6000;
                while(true){var cmd=FishingArrivalFacing.Next(Read().Farm,new FishingPoint{Facing=facing},cal,mailMovement);if(cmd.Action==FishingAction.None)break;if(clock()>=until)throw new InvalidOperationException("邮箱朝向校正未完成，保留任务。");TimedPulse(Guard(x=>!x.Farm.Casting&&!x.Farm.Channeling,false,cal),cmd.Key,cmd.HoldMilliseconds);Idle(100);}
                report("邮箱：校正视角后悬停寻找邮箱，偏转="+offset.ToString("F2")+"弧度；核对名称后才点击。");
                foreach(Point local in FishingMailboxSearch.Points(bounds.Size,r)){
                    Destination();if(bounds!=Native.ClientBounds(Window))throw new InvalidOperationException("寻找邮箱时窗口变化。");
                    var point=new Point(bounds.X+local.X,bounds.Y+local.Y);Native.MoveMouse(point);Idle(160);
                    var m=MailRead();if(m.Open)return;if(!FishingMailboxSearch.Matches(m,local))continue;
                    Idle(160);var next=MailRead();if(next.Sequence==m.Sequence||!FishingMailboxSearch.Matches(next,local))continue;
                    int hold=Timing.Tap();Backend.Plan(1,hold);
                    Guard(x=>!x.Farm.Casting&&!x.Farm.Channeling,false,cal).Click(point,false,q=>Native.ClientBounds(Window)==bounds&&FishingMailboxSearch.Matches(MailRead(),local),Native.MoveMouse,(right,up)=>Mouse(right,up),hold);
                    long opened=clock()+2500;do{Idle(100);if(MailRead().Open){report("邮箱：悬停名称核对并左键打开成功。");return;}}while(clock()<opened);
                    report("邮箱：点击后尚未打开，继续定位。");
                }
            }
            throw new InvalidOperationException("本轮视角搜索未找到可打开的邮箱，保留任务；请检查终点距离、镜头俯仰和缩放。");
        }

        public void MailItems(FishingMailSettings settings,string directory)
        {
            new FishingMailDelivery{Read=MailRead,Click=MailClick,Recipient=MailRecipient,Report=report,Key=MenuKey,Reopen=()=>OpenMailbox(settings),Delay=Idle,Clock=clock}.Run(settings,directory);
        }
    }
    public sealed class FishingMailDelivery
    {
        public static bool Uncertain(string path){if(!File.Exists(path))return false;try{return !System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(path),@"\A本批附件尚未发送：收件人=.+ 组数=(?:[1-9]|1[0-2]) 校验=\d+\z");}catch(IOException){return true;}}
        public Func<FishingMailFrame> Read;
        public Action<Rectangle,bool,FishingMailFrame> Click;
        public Action<string> Recipient,Report;
        public Action<ushort> Key;public Action Reopen;
        public Action<int> Delay;
        public Func<long> Clock;
        FishingMailFrame MailRead(){return Read();}
        void MailClick(Rectangle r,bool right,FishingMailFrame item=null){Click(r,right,item);}
        void MailRecipient(string s){Recipient(s);}
        void MenuKey(ushort k){Key(k);}
        void OpenMailbox(){if(Reopen==null)throw new InvalidOperationException("未配置邮箱鼠标点击操作。");Reopen();}
        void Idle(int ms){Delay(ms);}
        long clock(){return Clock();}
        void report(string s){Report(s);}
        FishingMailFrame MailWait(Func<FishingMailFrame,bool> test,int ms,string error)
        {long end=clock()+ms;do{var m=Read();if(test(m))return m;Idle(80);}while(clock()<end);throw new InvalidOperationException(error);}
        public void Run(FishingMailSettings settings,string directory)
        {
            string pending=Path.Combine(directory,"fishing-mail-pending.json");bool reconcile=File.Exists(pending);
            var names=settings.Names();var first=MailRead();
            if(!first.Open){OpenMailbox();first=MailWait(m=>m.Open,5000,"左键点击后未确认邮箱打开，请检查保存的邮箱位置和终点镜头。");}
            MailClick(first.Buttons[0],false);var current=MailWait(m=>m.Open&&m.Send,3000,"未进入发件箱。");
            if(current.Focus==0)throw new InvalidOperationException("请更新 WoWProbe 并 /reload 后再邮寄，旧插件无法核对材料包及输入焦点。");
            if(reconcile){
                report("发现上次邮寄待核对记录：重新打开邮箱，将未发送附件退回背包后重新扫描，不按旧记录直接重发。");
                if(current.Count>0){MailClick(current.Buttons[5],false);MailWait(m=>!m.Open,5000,"等待邮箱关闭以撤回未发送附件。");
                OpenMailbox();current=MailWait(m=>m.Open,5000,"邮箱重新打开尚未确认，保留待核对记录。");
                MailClick(current.Buttons[0],false);current=MailWait(m=>m.Open&&m.Send&&m.Count==0,5000,"发件箱尚未清空，保留记录，不重复添加。");}
                File.Copy(pending,pending+".reconciled",true);File.Delete(pending);report("发件箱已确认清空；上次发送结果不计成功，按当前背包重新处理。");
            }
            if(current.Count!=0)throw new InvalidOperationException("发件箱已有未经脚本确认的附件，未发送。");
            MailRecipient(settings.Recipient);current=MailRead();current.CheckEnvelope(settings.Recipient,0,0);report("收件人已填写并核对："+settings.Recipient+"；开始扫描指定物品。");long nextProgress=clock()+5000;int count=0,sent=0,emptyPasses=0;uint sum=0;var seen=new HashSet<int>();var skipped=new HashSet<string>();var attached=new HashSet<string>();var waiting=new Dictionary<string,long>();uint revision=0;long deadline=clock()+Math.Max(60000,current.Total*1200);bool openedBags=false;
            while(true)
            {
                current=MailRead();if(!current.Open||!current.Send)throw new InvalidOperationException("邮箱已关闭或切换页面。");
                if(current.Count!=count||current.Sum!=sum)throw new InvalidOperationException("附件发生非预期变化，未发送。");
                if(current.Revision!=revision){revision=current.Revision;seen.Clear();emptyPasses=0;deadline=clock()+Math.Max(60000,current.Total*1200);}
                if(current.Total<1)throw new InvalidOperationException("背包数据不可读。");
                if(current.Page>0)seen.Add(current.Page);if(clock()>=nextProgress){report("邮寄扫描：已读取"+seen.Count+"/"+current.Total+"个物品页（新版插件跳过空格）；附件="+count+"/12；本页物品ID="+current.Item+"；名称匹配="+names.Contains(current.Name)+"；格子坐标="+(!current.ItemRect.IsEmpty));nextProgress=clock()+5000;}
                if(current.Item>0&&current.Name==0)throw new InvalidOperationException("背包物品名称尚未读取完整，请等待物品缓存后重试。");
                                string itemKey=current.Bag+":"+current.Slot+":"+current.Item+":"+current.Quantity;
                bool alreadyAttached=attached.Contains(itemKey);
                if(current.Item>0&&names.Contains(current.Name)&&!current.SafeItem&&!alreadyAttached){
                    if(current.ItemStatus==2){if(skipped.Add(itemKey))report("跳过不可邮寄的绑定/任务物品：ID="+current.Item+" 数量="+current.Quantity);}
                    else{long since;if(!waiting.TryGetValue(itemKey,out since)){since=clock();waiting[itemKey]=since;report("物品暂时锁定或状态未知，等待重读：袋="+current.Bag+" 格="+current.Slot+" ID="+current.Item);}
                        if(clock()-since>=20000)throw new InvalidOperationException("指定物品等待20秒仍未确认可邮寄；已装入附件保留，请核对。ID="+current.Item);
                        seen.Remove(current.Page);Idle(100);continue;
                    }
                }
                if(current.SafeItem)waiting.Remove(itemKey);
                if(current.Eligible(names)&&!alreadyAttached)
                {
                    if(current.ItemRect.IsEmpty){if(!openedBags){
                        var focus=MailRead();
                        focus.CheckEnvelope(settings.Recipient,count,sum);
                        if(focus.Focus==2){
                            MenuKey(27);
                            MailWait(m=>m.Open&&m.Send&&m.Focus==1,2000,"邮件输入框未退出，未按 B。");
                        }
                        focus=MailRead();
                        focus.CheckEnvelope(settings.Recipient,count,sum);
                        if(focus.Focus!=1)throw new InvalidOperationException("输入焦点未释放，未按 B。");
                        MenuKey(66);openedBags=true;Idle(300);}var wanted=current;current=MailWait(m=>m.Bag==wanted.Bag&&m.Slot==wanted.Slot&&m.Item==wanted.Item&&m.Quantity==wanted.Quantity&&!m.ItemRect.IsEmpty&&m.Eligible(names),Math.Max(30000,wanted.Total*1200),"指定物品已找到，但背包插件未提供可核对的格子坐标；未盲点。");}
                    uint nextSum=unchecked(sum+current.Item*(uint)current.Quantity);int nextCount=count+1;var item=current;
                    RouteFiles.Save(pending,"装入附件待核对：袋="+item.Bag+" 格="+item.Slot+" 物品="+item.Item+" 数量="+item.Quantity);
                    MailClick(item.ItemRect,true,item);
                    current=MailWait(m=>m.Count==nextCount&&m.Sum==nextSum,5000,"右键附件未确认；保留待核对记录，不重复点击。");
                    emptyPasses=0;attached.Add(itemKey);count=nextCount;sum=nextSum;RouteFiles.Save(pending,"本批附件尚未发送：收件人="+settings.Recipient+" 组数="+count+" 校验="+sum);if(current.Revision!=revision)seen.Clear();revision=current.Revision;deadline=clock()+Math.Max(60000,current.Total*1200);report("邮寄装入：物品ID="+item.Item+" 数量="+item.Quantity+" 附件="+count+"/12；已标记本批处理过的背包格，继续未检查格子。");
                }
                bool exhausted=seen.Count>=current.Total;
                if(count==12||exhausted&&count>0)
                {
                    MailRecipient(settings.Recipient);current=MailRead();current.CheckEnvelope(settings.Recipient,count,sum);uint success=current.Success,failed=current.Failed;
                    RouteFiles.Save(pending,new JavaScriptSerializer().Serialize(new{Recipient=settings.Recipient,Count=count,Sum=sum,Success=success,At=DateTime.Now}));
                    report("发送前检查：附件="+count+"/12；背包扫描完成="+exhausted+"；按钮状态已知="+current.SendStateKnown+"；可点击="+current.SendEnabled);if(current.SendStateKnown&&!current.SendEnabled)throw new InvalidOperationException("发送按钮仍不可用，保留附件并等待下次重新核对收件人与邮件主题。");MailClick(current.Buttons[3],false);
                    current=MailWait(m=>m.Success!=success&&m.Count==0||m.Failed!=failed,15000,"发送结果未确认；保留待核对记录，不自动重发。");
                    if(current.Failed!=failed)throw new InvalidOperationException("游戏反馈邮件发送失败，请核对收件人、邮资与物品。");
                    File.Delete(pending);sent++;report("邮寄成功：第"+sent+"封，收件人="+settings.Recipient+"，附件="+count+"组。");count=0;sum=0;seen.Clear();attached.Clear();waiting.Clear();revision=current.Revision;deadline=clock()+Math.Max(60000,current.Total*1200);MailRecipient(settings.Recipient);MailRead().CheckEnvelope(settings.Recipient,0,0);emptyPasses=0;nextProgress=clock();report("第"+(sent+1)+"批：重新扫描整个背包，仍有指定物品就继续装入；收件人已核对："+settings.Recipient);continue;
                }
                if(exhausted){emptyPasses++;if(emptyPasses>=2)break;seen.Clear();deadline=clock()+Math.Max(60000,current.Total*1200);report("本轮未发现剩余可邮寄指定物品，再完整复查普通包和材料包后返程。");}
                if(clock()>deadline)throw new InvalidOperationException("背包分页扫描未完成，请检查插件反馈。");Idle(50);
            }
            current=MailRead();
            current.CheckEnvelope(settings.Recipient,0,0);
            if(current.Revision!=revision)throw new InvalidOperationException("返程前背包发生变化，需要重新核对。");
            MailClick(current.Buttons[5],false);
            MailWait(m=>!m.Open,3000,"邮箱窗口尚未关闭。");
            report("邮寄完成，共发送"+sent+"封，已关闭邮箱，开始返程。");
        }
    }
}
