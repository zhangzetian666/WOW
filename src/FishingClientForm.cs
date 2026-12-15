using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using System.Threading.Tasks;
using System.Collections.Concurrent;
namespace WoWProbe
{
    public sealed partial class FishingClientForm:Form
    {
        FishingBackgroundWrites diskWrites;readonly ConcurrentQueue<string> uiLines=new ConcurrentQueue<string>();
        bool launching,closing,closeReady;int startGeneration;
        readonly string directory=AppDomain.CurrentDomain.BaseDirectory;FishingClientSettings settings;FishingClientRuntime runtime;FishingCatchMovement catchMovement;FishingRunTime cumulative;long nextTimeSave;readonly Label elapsedLabel=new Label{AutoSize=true};
        readonly Dictionary<string,NumericUpDown> numbers=new Dictionary<string,NumericUpDown>();readonly Dictionary<string,CheckBox> checks=new Dictionary<string,CheckBox>();
        readonly RichTextBox log=new RichTextBox{ReadOnly=true,DetectUrls=false,ScrollBars=RichTextBoxScrollBars.Vertical,Dock=DockStyle.Fill};readonly Label status=new Label{AutoSize=true},routeLabel=new Label{AutoSize=true},corpseLabel=new Label{AutoSize=true};
        readonly TextBox pointsLabel=new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Width=900,Height=160};
        readonly Button cancelRecording,cancelCorpseRecording;readonly Label regionStatus=new Label{AutoSize=true,MaximumSize=new Size(900,0),Margin=new Padding(4,6,4,8)};
        FishingExitSchedule exitSchedule;readonly TextBox exitFrom=new TextBox{Width=90},exitTo=new TextBox{Width=90};readonly Label exitClock=new Label{AutoSize=true};
        readonly TextBox destroyName=new TextBox{Width=320};readonly TextBox npc=new TextBox{Width=200};readonly TextBox clamKey=new TextBox{Width=140};
        readonly ComboBox reportHours=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=130};
        readonly TextBox reportPreview=new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Width=900,Height=280};FishingReportJournal workJournal;bool journalWarning;
        readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=300};readonly object logGate=new object();FishingRouteRecorder recorder;bool busy;DateTime nextRecord;string recordingWarning="";DateTime lastRecordingWarning;
        bool recordingMail;readonly Label mailLabel=new Label{AutoSize=true};readonly TextBox mailRecipient=new TextBox{Width=240},mailItems=new TextBox{Width=500,Height=140,Multiline=true,ScrollBars=ScrollBars.Vertical},mailKey=new TextBox{Width=80};Button cancelMailRecording;
        bool recordingCorpse;string DraftPath{get{return Path.Combine(directory,recordingFlight?"fishing-flight-recording.json":recordingMail?"fishing-mail-recording.json":recordingCorpse?"fishing-corpse-recording.json":"fishing-npc-recording.json");}}
        readonly FishingRestartSchedule restart=new FishingRestartSchedule();readonly Stopwatch restartClock=Stopwatch.StartNew();
        public FishingClientForm()
        {
            workJournal=new FishingReportJournal(directory);
            diskWrites=new FishingBackgroundWrites(e=>uiLines.Enqueue(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+" 文件保存失败："+e.Message));
            Text="独立钓鱼客户端 · FISHING 1.0.73";Font=new Font("Microsoft YaHei UI",10);Size=new Size(1050,820);MinimumSize=new Size(950,730);StartPosition=FormStartPosition.CenterScreen;
            settings=LoadSettings();var root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new Padding(12)};root.RowStyles.Add(new RowStyle(SizeType.Absolute,90));root.RowStyles.Add(new RowStyle(SizeType.Percent,70));root.RowStyles.Add(new RowStyle(SizeType.Percent,30));Controls.Add(root);
            var top=Row();top.Controls.Add(Button("开始钓鱼",StartFishing));top.Controls.Add(Button("停止 / F12",StopFishing));top.Controls.Add(Button("保存设置",Save));top.Controls.Add(Button("导入方案",Import));top.Controls.Add(Button("导出方案",Export));top.Controls.Add(Button("累计时长清零",ClearRunTime));top.Controls.Add(elapsedLabel);top.Controls.Add(status);root.Controls.Add(top,0,0);
            var tabs=new TabControl{Dock=DockStyle.Fill};root.Controls.Add(tabs,0,1);root.Controls.Add(log,0,2);
            var page=Page(tabs,"钓鱼与时间");Info(page,"保存真实钓点、面水朝向和浮标观察区域后开始。默认1抛竿、F收杆，游戏需开启自动拾取；F12随时停止。");
            Number(page,"cast","抛竿快捷键（数字）",1,9,settings.Fishing.Settings.CastKey-48,0);
            Pair(page,"castMin","castMax","每次抛竿前随机等待（秒）",settings.CastDelay,0,60,2);
            Pair(page,"reelMin","reelMax","鱼讯后随机收杆延迟（秒，最高1秒）",settings.ReelDelay,0,1,2);
            Number(page,"audioThreshold","纯声音触发阈值（关闭图像时生效）",.5m,.99m,settings.AudioThreshold,4);
            Check(page,"audio","声音识别（仅魔兽世界进程，不采集其他应用或麦克风）",settings.UseAudio);Check(page,"audioPrimary","声音主判：水花声音触发，临界声音结合浮标下沉辅助（推荐）",settings.AudioPrimary);Check(page,"visual","水花图像识别（静音可用，需要选择观察区域）",settings.UseVisual);
            Check(page,"random","启用钓点连线随机位置（按保存顺序循环，不勾选则固定在最近保存点）",settings.RandomSpots);Pair(page,"stayMin","stayMax","每个随机钓点驻留（分钟）",settings.StayInterval(),.1m,1440,1,true);
            Check(page,"bags","定时按B查看背包（与钓鱼独立，不暂停抛竿/收竿）",settings.PeekBags);Pair(page,"bagMin","bagMax","查看背包间隔（分钟）",settings.BagMinutes,.1m,1440,1,true);Number(page,"bagOpenSeconds","背包保持打开（秒）",.1m,3600,settings.BagOpenSeconds,1);
            Check(page,"timed","启用随机下线和重新上线",settings.TimedSessions);Pair(page,"onMin","onMax","每轮上线时长（小时）",settings.OnlineHours,.01m,24,2);Pair(page,"offMin","offMax","每次离线等待（小时）",settings.OfflineHours,.01m,24,2);
            Info(page,"背包查看与钓鱼独立；换点、普通聊天及定时下线等当前杆结束。意外断线自动核对：确定→重新连接→至少等5秒→角色界面回车→忽略插件弹窗→续钓。计划离线仍遵守等待时长。账号登录需要凭据时等待，不保存密码。");
            Check(page,"clockExit","启用指定时钟范围随机退出游戏（退出后不自动上线）",settings.ClockExitEnabled);
            var exitRow=Row();exitFrom.Text=settings.ClockExitFrom;exitTo.Text=settings.ClockExitTo;exitRow.Controls.Add(new Label{Text="退出时间范围（24小时制）",AutoSize=true});exitRow.Controls.Add(exitFrom);exitRow.Controls.Add(new Label{Text="至",AutoSize=true});exitRow.Controls.Add(exitTo);exitRow.Controls.Add(exitClock);page.Controls.Add(exitRow);
            Info(page,"例如08:20至08:30，也可输入8 20；每次手动开始抽取一次时点，自动重试沿用。当天已过则选次日；支持跨午夜。到点停止钓鱼，ESC点击退出游戏并等待退出，不执行自动上线。停止/F12取消本次计划。");
            page=Page(tabs,"定时按键");Check(page,"periodicKey","启用定时施放快捷键",settings.TimedKeyEnabled);
            Number(page,"periodicKeyValue","定时快捷键（数字0–9）",0,9,settings.TimedKey,0);Pair(page,"keyMin","keyMax","每次施放的随机间隔（分钟）",settings.KeyMinutes,.1m,1440,1);
            Info(page,"例如键8、间隔10至15分钟：每轮重新抽取执行时间。到期后等当前杆结束再按一次8，随后至少等待10秒且确认读条结束，再继续钓鱼并重新计时。等待期间不插入移动、抛竿、背包或聊天动作。");
            page=Page(tabs,"蚌壳按键");Check(page,"clamEnabled","拾取巨型蚌壳后自动按一次快捷键",settings.ClamKeyEnabled);
            Info(page,"仅识别本轮新拾取的巨型蚌壳；默认9，请在游戏将对应键设置为打开巨型蚌壳。需要配套插件的物品反馈，旧库存不触发。同一条拾取记录只按一次，物品数量不增加按键次数。");
            var clamRow=Row();clamRow.Controls.Add(new Label{Text="快捷键（字母、数字或F1–F11）",AutoSize=true});clamKey.Text=settings.ClamKey;clamRow.Controls.Add(clamKey);page.Controls.Add(clamRow);
            Pair(page,"clamDelayMin","clamDelayMax","识别后随机等待（秒）",settings.ClamDelay,0,60,2);Pair(page,"clamHoldMin","clamHoldMax","按键随机按住（秒）",settings.ClamHold,.06m,.6m,2);
            Info(page,"等待时间和按住时长每次独立抽取。当前杆、拾取窗口或施法未结束时顺延；按后至少等待2秒且读条/拾取结束再续钓。日志记录计划时间和实际时间，停止后不重放旧记录。");
            page=Page(tabs,"随机活动与按键");Check(page,"catchMove","启用随机间隔A/D左右平移，再按空格跳跃",settings.CatchMovementEnabled);
            Pair(page,"moveMin","moveMax","每轮活动间隔（分钟）",settings.MoveMinutes,.1m,1440,1);
            Pair(page,"moveHoldMin","moveHoldMax","A、D每次按住时长（秒，各自抽取）",settings.MoveHoldRange,.05m,3,2);
            Pair(page,"jumpCountMin","jumpCountMax","每轮跳跃次数（1–5次，含两端）",new FishingRange(settings.TimerJumpMin,settings.TimerJumpMax),1,5,0);
            Pair(page,"jumpHoldMin","jumpHoldMax","空格每次按住时长（秒）",settings.JumpHoldRange,.06m,.6m,2);
            Pair(page,"tapMin","tapMax","1/F/8/B/菜单/聊天等按住时长（秒）",settings.KeyHoldRange,.06m,.6m,2);
            Info(page,"例如间隔10–15分钟、A/D按住1–2秒：每轮重新抽取间隔，到期等当前杆及拾取结束，先A后D，按所设范围随机跳跃；A、D及每次空格分别随机抽取按住时长。按键松开日志记录实测时长，提前中断可能短于设定。移动、转向及跑尸按键围绕导航计算值作小幅随机调整，保持到点反馈校正。");
            Info(page,"默认关闭随机活动。A/D必须绑定左右平移；请在宽阔岸边测试，1–2秒会明显移动，左右独立抽时长不保证回到原位。完成后核对原钓点和面水方向。水中、下落、战斗、死亡、施法或状态未知时不发活动键，失焦释放并取消余下动作。插件0.5.20-fishing更新后需/reload。");
            page=Page(tabs,"恢复与重启");Check(page,"retry","异常暂停后自动重新开始钓鱼",settings.AutoRetry);Number(page,"retrySeconds","暂停后的重试间隔（秒）",1,3600,settings.RetrySeconds,0);
            Check(page,"returnFocus","失焦后无人操作达到上述秒数，自动切回游戏（需启用自动重试）",settings.ReturnFocusWhenIdle);
            Info(page,"游戏失焦立即松键；键鼠无人操作达到重试秒数且修饰键/鼠标键松开后，可自动切回游戏。你正在操作时不会抢焦点；切回并稳定0.5秒后恢复，不再额外等待重试秒数。日志记录失焦时的前台窗口。停止/F12和输入发送故障不自动重试。点击开始会先结束旧任务，再启动新任务。");
            page=Page(tabs,"钓点与售卖路线");var row=Row();row.Controls.Add(Button("保存坐标（追加钓点）",SaveSpot));row.Controls.Add(Button("删除最后一个钓点",RemoveLastSpot));page.Controls.Add(row);page.Controls.Add(pointsLabel);
            Info(page,"每次保存都会追加一个钓点并立即列出坐标和朝向，支持最多500点。保存时面朝水面；所有点同图，相邻连线应可通行。按保存顺序连接，末点自动连接首点，无需重复保存起点；每条线轮换一次算一圈。");
            row=Row();row.Controls.Add(Button("开始录制NPC路线",BeginRecording));row.Controls.Add(Button("结束并保存路线",EndRecording));cancelRecording=Button("取消本次录制",CancelRecording);cancelRecording.Enabled=false;row.Controls.Add(cancelRecording);row.Controls.Add(Button("继续上次录制",ResumeRecording));row.Controls.Add(Button("保存当前NPC",SaveNpc));page.Controls.Add(row);page.Controls.Add(routeLabel);
            row=Row();row.Controls.Add(new Label{AutoSize=true,Text="NPC名称"});row.Controls.Add(npc);page.Controls.Add(row);npc.Text=settings.Service.Vendor.Name;
            Check(page,"vendor","背包满后沿已录路线自动售卖并原路返回",settings.Service.Vendor.Enabled);Check(page,"repair","同一NPC顺便自动修理",settings.Service.Repair.Enabled);
            row=Row();row.Controls.Add(Button("导入打怪客户端的路线/标定",ImportService));page.Controls.Add(row);
            Number(page,"axis","地图横纵比例",.1m,10,settings.Fishing.Calibration.AxisScale,3);Number(page,"turn","转向速度（弧度/秒）",.1m,10,settings.Fishing.Calibration.TurnRadiansPerSecond,3);Number(page,"speed","前进速度标定（0–1地图单位/秒）",(decimal)NavigationCalibration.MinimumForwardSpeed,(decimal)NavigationCalibration.MaximumForwardSpeed,settings.Fishing.Calibration.ForwardUnitsPerSecond,4);numbers["speed"].Increment=.0001m;
            Info(page,"前进标定上限已提高到1.0000。0.01代表每秒移动1个地图坐标点；它用于估算按键时长，不改变游戏跑速，填得越大反而按得越短。请按当前地图实测位移÷前进时间填写，不要把游戏的7码/秒填成7。");
            Info(page,"录制开始后手动走到商人旁，客户端自动连续采样。结束录制只保存真实走过的路线。默认方向键↑前进、←/→转向。");
            page=Page(tabs,"自动邮寄");Check(page,"mailEnabled","游戏提示包满后自动邮寄（优先于摧毁及售卖）",settings.Mail.Enabled);
            row=Row();row.Controls.Add(Button("开始录制邮箱路线",()=>BeginRecording(false,true)));row.Controls.Add(Button("补记当前点（转弯处）",RecordMailCorner));row.Controls.Add(Button("结束并保存邮箱路线",EndRecording));cancelMailRecording=Button("取消本次录制",CancelRecording);row.Controls.Add(cancelMailRecording);row.Controls.Add(Button("继续上次邮箱录制",()=>ResumeRecording(false,true)));page.Controls.Add(row);page.Controls.Add(mailLabel);
            row=Row();row.Controls.Add(new Label{AutoSize=true,Text="收件人完整名称（空格原样保留）"});mailRecipient.Text=settings.Mail.Recipient;row.Controls.Add(mailRecipient);mailKey.Text=settings.Mail.InteractKey;row.Controls.Add(new Label{AutoSize=true,Text="打开邮箱：悬停后左键点击"});row.Controls.Add(Button("框选邮箱悬停位置",SelectMailHover));page.Controls.Add(row);
            Info(page,"需要邮寄的物品完整名称，每行一个。仅寄送名单内非绑定、非任务物品；不寄金币、不使用付款取信。");mailItems.Text=settings.Mail.Items;page.Controls.Add(mailItems);
            BuildFlightUi(page);row=Row();row.Controls.Add(Button("保存邮寄设置",Save));row.Controls.Add(Button("核对后解除邮寄待确认",ResetMail));page.Controls.Add(row);
            Info(page,"从钓鱼区录制可通行路线，抵达邮箱、面向邮箱并打开后结束。回到终点悬停保存的邮箱位置并左键点击，请先框选邮箱实体并保持终点镜头一致。更新配套WoWProbe后需/reload。邮箱、NPC及跑尸路线独立保存。每封最多12组，末批不足12组也发送；普通包及材料包复查完成后关闭邮箱返程，不收件。仅收到游戏包满错误才触发，零空格仍可钓鱼。发送结果不明时暂停，人工核对后解除，不重复发信。");
            page=Page(tabs,"包满摧毁");Check(page,"destroyEnabled","背包满后自动摧毁指定物品（优先于售卖）",settings.DestroyWhenFull);
            row=Row();row.Controls.Add(new Label{Text="物品完整名称",AutoSize=true});destroyName.Text=settings.DestroyItemName;row.Controls.Add(destroyName);row.Controls.Add(Button("保存摧毁设置",Save));page.Controls.Add(row);
            Number(page,"destroySlots","摧毁后确保空出的格子数",1,20,settings.DestroyFreeSlots,0);
            Check(page,"destroyRight","使用右键拖拽并右键触发弹窗（取消勾选改用左键拖出）",settings.DestroyRightDrag);
            Info(page,"仅游戏新反馈背包已满、无法拾取时触发；空格为0仍可继续堆叠钓鱼，启动前旧错误不触发。整组处理指定名称，不删除其他物品。名称必须与已记录的钓获完全一致；逐组核对ID、位置及摧毁弹窗，空格达到目标即停止。一次拖拽失败不重试；请手动处理残留光标/弹窗后解除待核对。左/右键方式需要在当前游戏验证，未确认弹窗不会点击是。");
            page.Controls.Add(Button("解除摧毁待核对",ResetDestroy));
            page=Page(tabs,"死亡跑尸");Check(page,"corpse","启用死亡后自动跑尸（需同地图有效路线，不影响保存钓点及钓鱼）",settings.AutoCorpse);row=Row();row.Controls.Add(Button("开始录制跑尸路线",()=>BeginRecording(true)));row.Controls.Add(Button("结束并保存跑尸路线",EndRecording));cancelCorpseRecording=Button("取消本次录制",CancelRecording);row.Controls.Add(cancelCorpseRecording);row.Controls.Add(Button("继续上次跑尸录制",()=>ResumeRecording(true)));row.Controls.Add(Button("导入打怪跑尸路线",ImportCorpse));page.Controls.Add(row);page.Controls.Add(corpseLabel);
            Info(page,"从灵魂医者附近开始，沿实际可通行路径走到钓鱼区后结束录制；存活和灵魂状态均可录制。死亡后先沿路线到终点，再精细靠近保存的死亡坐标；坐标在每轴约0.00305地图坐标点的小容差内，连续3次采样且至少停稳0.5秒后才点击复活。已记录死亡朝向时，复活前后均校准（角度容差约3.4度）；旧记录未记录朝向则不猜测。按钮提前出现不会提前复活，受阻不扩大误差。NPC与跑尸路线分别保存。");
            page=Page(tabs,"水花与聊天");row=Row();row.Controls.Add(Button("录制游戏声音60秒",()=>{if(runtime==null)throw new InvalidOperationException("请先开始钓鱼并启用声音识别。");runtime.StartAudioRecording();}));row.Controls.Add(Button("结束诊断录音",()=>{if(runtime!=null)runtime.StopAudioRecording();}));page.Controls.Add(row);row=Row();row.Controls.Add(Button("框选浮标出现的水面",SelectRegion));row.Controls.Add(Button("查看 / 修改识别区域",SelectRegion));page.Controls.Add(row);page.Controls.Add(regionStatus);Number(page,"splash","水花检测阈值（较高更保守）",1.5m,10,settings.SplashSensitivity,1);
            Check(page,"quadrants","启用田字格独立视觉阈值（按锁定的浮标所在区域选择）",settings.QuadrantThresholds);
            string[] quadrantNames={"A 左上","B 右上","C 左下","D 右下"};for(int i=0;i<4;i++)Number(page,"quadrant"+i,quadrantNames[i]+" 水花阈值",1.5m,10,settings.QuadrantSensitivity(i),1);
            Info(page,"选框按中线分为 A/B（上）及 C/D（下），分区模式须先锁定浮标，未锁定不把普通反光当作水花。阈值越高越保守。声画主判：声音至少0.700且0.8秒内有浮标下沉证据；声音≥0.800独立触发。关闭图像时使用上方手动声音阈值，默认0.6900；保存后下次开始生效。分区灵敏度建议4.8。声音匹配单次水花前段约0.51秒的频谱变化，不需等待整段录音或长尾结束。游戏音效须开启；仅采集当前游戏进程，无需虚拟声卡，需Windows 10内部版本20348或更新版本。");
            Info(page,"框选小范围水面，尽量只包含自己的浮标，避开聊天框、姓名板和岸边动画。声音和水花只提供鱼讯候选；看到拾取事件才计收获。不保存截图；仅手动点击诊断录音时保存最多60秒游戏声音。");
            Check(page,"chat","每完成全部钓点连线一圈，回车随机发一句普通说话",settings.ChatAtLap);Check(page,"whisper","自动回复新私信（首次电话回复，再次回复稍等）",settings.WhisperReply);
            Info(page,"普通说话：回车→随机话术→回车，不输入频道命令，不使用大脚。请先将游戏频道设为普通说话；发送前核对频道，其他频道本圈跳过。私信：已有WoWProbe识别新消息→R→固定回复→回车，核对收件人并去重；缺少反馈只暂缓私信，不阻止普通说话和钓鱼。配套插件0.5.20-fishing，更新后需/reload。");
            page=Page(tabs,"工作报告");row=Row();row.Controls.Add(new Label{Text="统计范围",AutoSize=true,Margin=new Padding(4,8,4,0)});foreach(int hours in new[]{3,6,8,12,24})reportHours.Items.Add(hours);reportHours.SelectedItem=6;row.Controls.Add(reportHours);row.Controls.Add(new Label{Text="小时",AutoSize=true,Margin=new Padding(4,8,4,0)});row.Controls.Add(Button("预览工作总结",PreviewWorkReport));row.Controls.Add(Button("导出工作总结",ExportWorkReport));page.Controls.Add(row);page.Controls.Add(reportPreview);
            Info(page,"按当前时间向前统计，导出Markdown报告。汇总抛竿/收竿、确认收获、鱼名和数量、背包查看、跑尸复活、上下线、断线、发言及实际坐标。旧日志没有物品明细，无法补算；新版需加载配套0.5.21-fishing插件后开始记录本人钓鱼拾取事件。缺失时段及未确认事项在报告里注明。停止、重启和累计清零不删除历史日志。");
            var timePath=Path.Combine(directory,"fishing-time.json");
            try{cumulative=new FishingRunTime(timePath,()=>restartClock.ElapsedMilliseconds,SaveTimeAsync);}catch(Exception ex){Write("累计时长读取失败："+ex.Message+"；原文件保留，使用内存计时，清零后可重新保存。");cumulative=new FishingRunTime(null,()=>restartClock.ElapsedMilliseconds);}
            elapsedLabel.Text="累计时长 "+cumulative.Display;
            timer.Tick+=Tick;timer.Start();FormClosing+=async delegate(object sender,FormClosingEventArgs e){
                if(closeReady)return;e.Cancel=true;if(closing)return;closing=true;startGeneration++;restart.Cancel();if(runtime!=null)runtime.Stop();cumulative.Stop();
                try{while(launching||(runtime!=null&&runtime.WorkerAlive))await Task.Delay(100);if(recorder!=null){var draft=recorder.Draft();var path=DraftPath;diskWrites.Enqueue(()=>draft.Save(path));}await diskWrites.Drain();closeReady=true;timer.Stop();Close();}
                catch(Exception ex){closing=false;Write("关闭未完成："+ex.Message);}
            };RefreshSummary();Write("独立钓鱼客户端已打开，配置文件独立于自动打怪客户端。");
        }
        FishingClientSettings LoadSettings()
        {
            var path=Path.Combine(directory,"fishing-settings.json");if(File.Exists(path))try{return FishingClientSettings.Load(path);}catch(Exception e){MessageBox.Show("配置未载入："+e.Message);}
            var p=new FishingClientSettings();p.Fishing.Movement=new RouteKeyBindings{Forward=38,Backward=40,TurnLeft=37,TurnRight=39,StrafeLeft=65,StrafeRight=68,Jump=32};p.Fishing.Calibration.AxisScale=1.5;p.Fishing.Calibration.TurnRadiansPerSecond=5.85;p.Fishing.Calibration.ForwardUnitsPerSecond=.008;return p;
        }
        static FlowLayoutPanel Row(){return new FlowLayoutPanel{AutoSize=true,WrapContents=true,Margin=new Padding(0,3,0,3)};}
        static FlowLayoutPanel Page(TabControl tabs,string title){var tab=new TabPage(title);tabs.TabPages.Add(tab);var page=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoScroll=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(10)};tab.Controls.Add(page);return page;}
        static void Info(Control page,string text){page.Controls.Add(new Label{Text=text,AutoSize=true,MaximumSize=new Size(900,0),Margin=new Padding(4,6,4,8)});}
        Button Button(string text,Action action){var b=new Button{Text=text,AutoSize=true,MinimumSize=new Size(105,32)};b.Click+=delegate{try{action();}catch(Exception e){Write(e.Message);MessageBox.Show(this,e.Message,"钓鱼客户端",MessageBoxButtons.OK,MessageBoxIcon.Information);}};return b;}
        void Check(Control page,string key,string title,bool value){var c=new CheckBox{Text=title,Checked=value,AutoSize=true,Margin=new Padding(4,6,4,6)};checks.Add(key,c);page.Controls.Add(c);}
        NumericUpDown N(string key,decimal min,decimal max,double value,int places){var n=new NumericUpDown{Minimum=min,Maximum=max,Value=Math.Max(min,Math.Min(max,(decimal)value)),DecimalPlaces=places,Increment=places==0?1m:places==1?.1m:places==4?.0001m:.01m,Width=100};numbers.Add(key,n);return n;}
        void Number(Control page,string key,string text,decimal min,decimal max,double value,int places){var row=Row();row.Controls.Add(new Label{AutoSize=true,Text=text,Width=350,Margin=new Padding(4,6,4,0)});row.Controls.Add(N(key,min,max,value,places));page.Controls.Add(row);}
        void Pair(Control page,string a,string b,string text,FishingRange range,decimal min,decimal max,int places,bool labels=false){var row=Row();row.Controls.Add(new Label{AutoSize=true,Text=text+(labels?"　最短":""),Margin=new Padding(4,6,4,0)});row.Controls.Add(N(a,min,max,range.Min,places));row.Controls.Add(new Label{Text=labels?"最长":"至",AutoSize=true,Margin=new Padding(6,6,6,0)});row.Controls.Add(N(b,min,max,range.Max,places));page.Controls.Add(row);}
        double V(string key){return (double)numbers[key].Value;}bool C(string key){return checks[key].Checked;}FishingRange Range(string a,string b){return new FishingRange(V(a),V(b));}
        void Apply()
        {
            settings.Fishing.Settings.CastKey=(ushort)(48+V("cast"));settings.CastDelay=Range("castMin","castMax");settings.ReelDelay=Range("reelMin","reelMax");settings.BagMinutes=Range("bagMin","bagMax");settings.OnlineHours=Range("onMin","onMax");settings.OfflineHours=Range("offMin","offMax");
            settings.RandomSpots=C("random");settings.StayRange=Range("stayMin","stayMax");settings.StayMinutes=settings.StayRange.Min;settings.PeekBags=C("bags");settings.TimedSessions=C("timed");settings.UseAudio=C("audio");settings.UseVisual=C("visual");settings.ChatAtLap=C("chat");settings.WhisperReply=C("whisper");settings.SplashSensitivity=V("splash");
            settings.AudioThreshold=V("audioThreshold");settings.AudioPrimary=C("audioPrimary");settings.QuadrantThresholds=C("quadrants");settings.SplashQuadrants=new[]{V("quadrant0"),V("quadrant1"),V("quadrant2"),V("quadrant3")};
            settings.AutoRetry=C("retry");settings.RetrySeconds=(int)V("retrySeconds");settings.ReturnFocusWhenIdle=C("returnFocus");
            settings.ClockExitEnabled=C("clockExit");settings.ClockExitFrom=exitFrom.Text.Trim();settings.ClockExitTo=exitTo.Text.Trim();
            settings.BagOpenSeconds=V("bagOpenSeconds");settings.DestroyWhenFull=C("destroyEnabled");settings.DestroyRightDrag=C("destroyRight");settings.DestroyItemName=destroyName.Text.Trim();settings.DestroyFreeSlots=(int)V("destroySlots");
            ApplyFlight();settings.AutoCorpse=C("corpse");settings.Mail.Enabled=C("mailEnabled");settings.Mail.Recipient=mailRecipient.Text;settings.Mail.Items=mailItems.Text;settings.Mail.InteractKey=mailKey.Text.Trim().ToUpperInvariant();
            settings.CatchMovementEnabled=C("catchMove");settings.MoveOnTimer=true;settings.TimerJumpMin=(int)V("jumpCountMin");settings.TimerJumpMax=(int)V("jumpCountMax");if(settings.TimerJumpMin>settings.TimerJumpMax)throw new FormatException("最少跳跃次数不能超过最多次数。");settings.MoveMinutes=Range("moveMin","moveMax");settings.MoveHoldRange=Range("moveHoldMin","moveHoldMax");settings.JumpHoldRange=Range("jumpHoldMin","jumpHoldMax");settings.KeyHoldRange=Range("tapMin","tapMax");
            settings.ClamKeyEnabled=C("clamEnabled");settings.ClamKey=clamKey.Text.Trim().ToUpperInvariant();settings.ClamDelay=Range("clamDelayMin","clamDelayMax");settings.ClamHold=Range("clamHoldMin","clamHoldMax");
            settings.TimedKeyEnabled=C("periodicKey");settings.TimedKey=(int)V("periodicKeyValue");settings.KeyMinutes=Range("keyMin","keyMax");
            var cal=settings.Fishing.Calibration;cal.AxisScale=V("axis");cal.TurnRadiansPerSecond=V("turn");cal.ForwardUnitsPerSecond=V("speed");cal.Confirmed=true;if(settings.Service.Vendor.Points.Count==0)settings.Service.Calibration=cal.Clone();settings.Service.Vendor.Enabled=C("vendor");settings.Service.Repair.Enabled=C("repair");settings.Service.Vendor.Name=npc.Text.Trim();settings.Service.Repair.Name=npc.Text.Trim();
        }
        void IdleRequired(){if(launching||closing)throw new InvalidOperationException("正在启动或关闭，请先等待操作完成。");if(runtime!=null&&runtime.WorkerAlive)throw new InvalidOperationException("请先停止钓鱼，再修改钓点或录制路线。");}
        void Save(){Apply();settings.Save(Path.Combine(directory,"fishing-settings.json"));Write("钓鱼设置已保存。");}
        OperationObservation Observe(bool focus)
        {if(focus){WindowState=FormWindowState.Minimized;GrindCli.FocusGameWindow();System.Threading.Thread.Sleep(150);}try{GrindCli.ReadRecordingPoint();return GrindCli.ReadOperations().Clone();}finally{if(focus){WindowState=FormWindowState.Normal;Activate();}}}
        void SetMap(FarmObservation f)
        {var c=settings.Fishing.Calibration;if(settings.Points.Count>0&&!MapIdentity.Matches(f.MapId,f.MapMode,f.Zone,c.MapId,c.MapMode,c.Zone))throw new InvalidOperationException("新钓点地图不同，请新建配置后录制。");c.MapId=f.MapId;c.MapMode=f.MapMode;c.Zone=f.Zone;c.Confirmed=true;settings.Service.Calibration=c.Clone();}
        void SaveSpot()
        {IdleRequired();Apply();var f=Observe(true).Farm;if(f.PlayerDead||f.PlayerGhost||f.InCombat)throw new InvalidOperationException("请在存活且脱战时保存钓点。");SetMap(f);FishingPointList.Append(settings,f);RefreshSummary();Save();Write("已追加钓点"+settings.Points.Count+"：("+(f.X*100).ToString("F3")+", "+(f.Y*100).ToString("F3")+") 朝向"+f.Facing.ToString("F3"));}
        void ResetMail(){IdleRequired();restart.Cancel();var o=Observe(true);if(!o.Fresh||!o.CursorKnown||!o.CursorEmpty||!o.ConfirmationKnown||o.ConfirmationVisible)throw new InvalidOperationException("请先手动处理邮箱附件和弹窗，清空鼠标物品。");if(MessageBox.Show(this,"请确认已核对上一封邮件是否发送、已清空发件箱附件。解除后只重新扫描当前背包，不重发原邮件。是否继续？","核对邮寄",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;var path=Path.Combine(directory,"fishing-mail-pending.json");if(File.Exists(path)){File.Copy(path,path+".reviewed",true);File.Delete(path);}Write("已解除邮寄待核对，下次开始从当前背包重新扫描。");}
        void ResetDestroy(){IdleRequired();restart.Cancel();var o=Observe(true);if(!o.Fresh||!o.CursorKnown||!o.CursorEmpty||!o.ConfirmationKnown||o.ConfirmationVisible)throw new InvalidOperationException("请先手动关闭弹窗并放回光标上的物品，再解除待核对。");string path=Path.Combine(directory,"fishing-destroy-pending.json");if(File.Exists(path)){File.Copy(path,path+".reviewed",true);File.Delete(path);}Write("摧毁待核对已解除；下次包满重新扫描，不重放旧操作。");}
        void RemoveLastSpot(){IdleRequired();if(settings.Points.Count==0)return;settings.Points.RemoveAt(settings.Points.Count-1);RefreshSummary();Save();}
        void BeginRecording()
        {BeginRecording(false);}
        void BeginRecording(bool corpse,bool mail=false,bool flight=false)
        {
            IdleRequired();if(recorder!=null)throw new InvalidOperationException("正在录制，请先结束本次录制；已录点不会被覆盖。");restart.Cancel();Apply();recordingCorpse=corpse;recordingMail=mail;recordingFlight=flight;
            WindowState=FormWindowState.Minimized;GrindCli.FocusGameWindow();System.Threading.Thread.Sleep(150);
            try{
                var f=Observe(false).Farm;if(!mail&&!flight)SetMap(f);var recordMap=(mail||flight)?RecordingMap(settings.Fishing.Calibration,f):settings.Fishing.Calibration;
                if(File.Exists(DraftPath))File.Copy(DraftPath,Path.ChangeExtension(DraftPath,"previous.json"),true);
                var next=new FishingRouteRecorder(recordMap,f,null,corpse);if(mail||flight)next.MinimumPointIntervalMs=6000;next.Draft().Save(DraftPath);recorder=next;nextRecord=DateTime.MinValue;recordingWarning="";
                Write(flight?"开始录制钓点至飞行NPC路线；拐弯处补点，打开航线图后结束。":mail?"开始录制邮箱路线，每6秒保存一点，请走到邮箱、面向并打开邮箱后结束。":corpse?"开始录制跑尸路线，已保存起点；沿可通行路径走到钓鱼区后结束。":"开始录制NPC路线，已自动保存起点；请手动走到商人旁再结束。");RefreshSummary();
            }catch{WindowState=FormWindowState.Normal;Activate();throw;}
        }
        void ResumeRecording()
        {ResumeRecording(false);}
        void ResumeRecording(bool corpse,bool mail=false,bool flight=false)
        {
            IdleRequired();if(recorder!=null)throw new InvalidOperationException("本次录制仍在进行，请先结束。");
            restart.Cancel();recordingCorpse=corpse;recordingMail=mail;recordingFlight=flight;if(!File.Exists(DraftPath))throw new InvalidOperationException("没有未完成的录制草稿。");
            var draft=FishingRecordingDraft.Load(DraftPath);var o=Observe(true);
            var next=FishingRouteRecorder.Resume(draft,o.Farm);if(mail||flight)next.MinimumPointIntervalMs=6000;if(!mail&&!flight)SetMap(o.Farm);recorder=next;nextRecord=DateTime.MinValue;recordingWarning="";
            WindowState=FormWindowState.Minimized;GrindCli.FocusGameWindow();Write("继续上次录制，已保留"+recorder.Count+"个点。");RefreshSummary();
        }
        void RecordMailCorner(){IdleRequired();if(recorder==null||!recordingMail)throw new InvalidOperationException("请先开始邮箱路线录制。");if(recorder.Observe(Observe(true).Farm,true))recorder.Draft().Save(DraftPath);RefreshSummary();Write("邮箱转弯点已补记；下个常规点在6秒后保存。");}
        void CancelRecording()
        {
            IdleRequired();if(recorder==null){Write("当前没有正在进行的录制。");return;}
            busy=true;
            try{
                // Discard only this active recording. Saved routes and the previous draft are separate files.
                if(File.Exists(DraftPath))File.Delete(DraftPath);
                recorder=null;recordingWarning="";nextRecord=DateTime.MaxValue;RefreshSummary();
                Write("已取消本次录制。已保存的钓点和NPC路线保留，可重新开始录制。");
            }finally{busy=false;}
        }
        void EndRecording()
        {
            IdleRequired();if(recorder==null)throw new InvalidOperationException("尚未开始录制。");busy=true;
            try{
                Apply();OperationObservation observed=null;
                var result=FishingRecordingFinalizer.Finish(recorder,()=>{observed=Observe(true);return observed.Farm;},DraftPath);
                if(!result.Complete){recorder=null;RefreshSummary();Write(result.Message);MessageBox.Show(this,result.Message,"录制已结束，草稿已保存");return;}
                var candidate=settings.Clone();if(recordingFlight){var cal=recorder.Calibration;var route=new RouteDocument{RouteId="fishing-flight-home",Name="钓点至飞行NPC",RouteType="vendor_return",AllowReverse=true,MapId=cal.MapId,MapMode=cal.MapMode,Zone=cal.Zone,Points=result.Points};route.Validate();SaveHomeFlight(candidate,route,observed.Farm);}else if(recordingMail){
                    // Recording stores the verified walked coordinates, not a mail transaction.
                    // Mail availability is checked again at runtime before any item input.
                    var cal=recorder.Calibration;candidate.Mail.Route=new RouteDocument{RouteId="fishing-mail",Name="邮箱往返路线",RouteType="vendor_return",AllowReverse=true,MapId=cal.MapId,MapMode=cal.MapMode,Zone=cal.Zone,Points=result.Points};candidate.Mail.Route.Points[candidate.Mail.Route.Points.Count-1].Tolerance=.0003;candidate.Mail.Route.Validate();candidate.Mail.RouteReduced=true;Write("邮箱路线按6秒间隔保存，结束点已补存；不再额外删点。");candidate.Mail.Facing=observed.Farm.Facing;candidate.Flight.MailCalibration=cal.Clone();
                }else if(recordingCorpse){candidate.CorpseRoute=FishingRecoveryRoutes.Create(recorder.Calibration,result.Points);candidate.AutoCorpse=true;}else candidate.Service=FishingRecordingFinalizer.Service(candidate.Service,recorder.Calibration,result.Points,observed.Farm,npc.Text.Trim(),C("repair"));
                candidate.Save(Path.Combine(directory,"fishing-settings.json"));settings=candidate;recorder=null;Populate();
                // Keep the persisted samples as a recoverable draft, even after a successful finish.
                Write((recordingFlight?"飞行NPC":recordingMail?"邮箱":recordingCorpse?"跑尸":"NPC")+"路线录制已结束并保存，共"+result.Points.Count+"个点。");
            }finally{busy=false;}
        }
        void SaveNpc(){IdleRequired();var f=Observe(true).Farm;if(!f.TargetExists||f.TargetIsPlayer||f.TargetCanAttack||f.TargetDead)throw new InvalidOperationException("请先选中售卖NPC。");npc.Text=f.TargetName;Save();}
        void RefreshSummary(){FlightSummary();cancelRecording.Enabled=cancelCorpseRecording.Enabled=cancelMailRecording.Enabled=recorder!=null;mailLabel.Text="邮箱路线："+(settings.Mail.Route==null?0:settings.Mail.Route.Points.Count)+"个点"+(recorder!=null&&recordingMail?"（录制中："+recorder.Count+"）":"");bool areaValid=settings.VisualRegion!=null&&settings.VisualRegion.Valid;regionStatus.Text=areaValid?"水面选区：已保存。可点击上方按钮查看绿色选框或重新框选。":"水面选区：尚未保存。请在图片上按住鼠标左键拖出绿色框，再点击保存选区。";regionStatus.ForeColor=areaValid?Color.DarkGreen:Color.Firebrick;pointsLabel.Text=FishingPointList.Describe(settings.Points);pointsLabel.SelectionStart=pointsLabel.TextLength;pointsLabel.ScrollToCaret();routeLabel.Text="NPC路线："+settings.Service.Vendor.Points.Count+"个点"+(recorder!=null&&!recordingCorpse&&!recordingMail&&!recordingFlight?"（录制中："+recorder.Count+"） 最后有效坐标："+recorder.Location:File.Exists(Path.Combine(directory,"fishing-npc-recording.json"))?"；有录制草稿，可继续补录":"");corpseLabel.Text="跑尸路线："+(settings.CorpseRoute==null?0:settings.CorpseRoute.Points.Count)+"个点"+(recorder!=null&&recordingCorpse?"（录制中："+recorder.Count+"） 最后有效坐标："+recorder.Location:File.Exists(Path.Combine(directory,"fishing-corpse-recording.json"))?"；有录制草稿，可继续补录":"");}
        void ImportCorpse(){IdleRequired();using(var d=new OpenFileDialog{Filter="跑尸路线 (*.json)|*.json"})if(d.ShowDialog(this)==DialogResult.OK){var r=RouteStore.Load(d.FileName);if(r.RouteType!="corpse_run")throw new InvalidOperationException("请选择打怪客户端的quick-corpse-route.json跑尸路线。");r.RouteId="recorded-ghost";var next=settings.Clone();next.CorpseRoute=r;next.AutoCorpse=true;next.Save(Path.Combine(directory,"fishing-settings.json"));settings=next;Populate();Write("已导入跑尸路线，共"+r.Points.Count+"个点。");}}
        Bitmap CaptureGame(){WindowState=FormWindowState.Minimized;try{GrindCli.FocusGameWindow();System.Threading.Thread.Sleep(200);GrindCli.ReadRecordingPoint();return GrindCli.FishingCapture();}finally{WindowState=FormWindowState.Normal;Activate();}}
        void SelectMailHover(){IdleRequired();using(var capture=CaptureGame())using(var select=new FishingRegionForm(capture,settings.Mail.HoverRegion)){select.Text="请框选场景中的邮箱实体，使中心落在邮箱上（先关闭邮箱窗口）";if(select.ShowDialog(this)==DialogResult.OK){settings.Mail.HoverRegion=select.SelectedRegion.Clone();Save();Write("邮箱悬停位置已保存；请保持终点镜头角度和缩放一致，变化后重新框选。");}}}
        void SelectRegion(){IdleRequired();using(var capture=CaptureGame())using(var select=new FishingRegionForm(capture,settings.VisualRegion)){if(select.ShowDialog(this)==DialogResult.OK){settings.VisualRegion=select.SelectedRegion.Clone();Save();RefreshSummary();Write("水面识别选区已保存，下次打开仍保留绿色选框。");}}}
        void ImportService(){IdleRequired();using(var dialog=new OpenFileDialog{Filter="路线配置 (*.json)|*.json"})if(dialog.ShowDialog(this)==DialogResult.OK){var p=QuickRoutePlan.Load(dialog.FileName);settings.Service=p.Clone();settings.Fishing.Calibration=p.Calibration.Clone();numbers["axis"].Value=(decimal)p.Calibration.AxisScale;numbers["speed"].Value=(decimal)p.Calibration.ForwardUnitsPerSecond;numbers["turn"].Value=(decimal)p.Calibration.TurnRadiansPerSecond;checks["vendor"].Checked=p.Vendor.Enabled;checks["repair"].Checked=p.Repair.Enabled;npc.Text=p.Vendor.Name;RefreshSummary();Save();}}
        void Import(){IdleRequired();using(var d=new OpenFileDialog{Filter="钓鱼方案 (*.json)|*.json"})if(d.ShowDialog(this)==DialogResult.OK){var p=FishingClientSettings.Load(d.FileName);settings=p;Populate();p.Save(Path.Combine(directory,"fishing-settings.json"));Write("已导入钓鱼方案，全部设置已立即载入。");}}
        void Populate()
        {
            SetNumber("cast",settings.Fishing.Settings.CastKey-48);SetRange("cast",settings.CastDelay);SetRange("reel",settings.ReelDelay);SetRange("bag",settings.BagMinutes);SetRange("on",settings.OnlineHours);SetRange("off",settings.OfflineHours);
            SetRange("stay",settings.StayInterval());SetNumber("splash",settings.SplashSensitivity);SetNumber("axis",settings.Fishing.Calibration.AxisScale);SetNumber("turn",settings.Fishing.Calibration.TurnRadiansPerSecond);SetNumber("speed",settings.Fishing.Calibration.ForwardUnitsPerSecond);
            SetNumber("audioThreshold",settings.AudioThreshold);checks["audioPrimary"].Checked=settings.AudioPrimary;checks["quadrants"].Checked=settings.QuadrantThresholds;for(int i=0;i<4;i++)SetNumber("quadrant"+i,settings.QuadrantSensitivity(i));
            checks["retry"].Checked=settings.AutoRetry;SetNumber("retrySeconds",settings.RetrySeconds);checks["returnFocus"].Checked=settings.ReturnFocusWhenIdle;
            checks["clockExit"].Checked=settings.ClockExitEnabled;exitFrom.Text=settings.ClockExitFrom;exitTo.Text=settings.ClockExitTo;
            SetNumber("bagOpenSeconds",settings.BagOpenSeconds);checks["destroyEnabled"].Checked=settings.DestroyWhenFull;checks["destroyRight"].Checked=settings.DestroyRightDrag;destroyName.Text=settings.DestroyItemName;SetNumber("destroySlots",settings.DestroyFreeSlots);
            PopulateFlight();checks["corpse"].Checked=settings.AutoCorpse;checks["mailEnabled"].Checked=settings.Mail.Enabled;mailRecipient.Text=settings.Mail.Recipient;mailItems.Text=settings.Mail.Items;mailKey.Text=settings.Mail.InteractKey;
            checks["catchMove"].Checked=settings.CatchMovementEnabled;SetRange("move",settings.MoveMinutes);SetRange("moveHold",settings.MoveHoldRange);SetRange("jumpCount",new FishingRange(settings.TimerJumpMin,settings.TimerJumpMax));SetRange("jumpHold",settings.JumpHoldRange);SetRange("tap",settings.KeyHoldRange);
            checks["clamEnabled"].Checked=settings.ClamKeyEnabled;clamKey.Text=settings.ClamKey;SetRange("clamDelay",settings.ClamDelay);SetRange("clamHold",settings.ClamHold);
            checks["periodicKey"].Checked=settings.TimedKeyEnabled;SetNumber("periodicKeyValue",settings.TimedKey);SetRange("key",settings.KeyMinutes);
            checks["audio"].Checked=settings.UseAudio;checks["visual"].Checked=settings.UseVisual;checks["random"].Checked=settings.RandomSpots;checks["bags"].Checked=settings.PeekBags;checks["timed"].Checked=settings.TimedSessions;checks["chat"].Checked=settings.ChatAtLap;checks["whisper"].Checked=settings.WhisperReply;checks["vendor"].Checked=settings.Service.Vendor.Enabled;checks["repair"].Checked=settings.Service.Repair.Enabled;npc.Text=settings.Service.Vendor.Name;RefreshSummary();
        }
        void SetNumber(string key,double value){var n=numbers[key];n.Value=Math.Max(n.Minimum,Math.Min(n.Maximum,(decimal)value));}
        void SetRange(string key,FishingRange range){SetNumber(key+"Min",range.Min);SetNumber(key+"Max",range.Max);}
        void Export(){Apply();using(var d=new SaveFileDialog{Filter="钓鱼方案 (*.json)|*.json",FileName="我的钓鱼方案.json"})if(d.ShowDialog(this)==DialogResult.OK)settings.Save(d.FileName);}
        string WorkReport()
        {var warnings=new List<string>();List<string> lines;lock(logGate)lines=FishingReportJournal.Read(directory,warnings);return FishingWorkReport.Build(lines,DateTime.Now,(int)reportHours.SelectedItem,warnings).Markdown();}
        void PreviewWorkReport(){reportPreview.Text=WorkReport();}
        void ExportWorkReport()
        {string folder=Path.Combine(directory,"reports");Directory.CreateDirectory(folder);using(var d=new SaveFileDialog{Filter="工作总结 (*.md)|*.md",DefaultExt="md",AddExtension=true,OverwritePrompt=true,InitialDirectory=folder,FileName="钓鱼工作总结-最近"+reportHours.SelectedItem+"小时-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".md"})if(d.ShowDialog(this)==DialogResult.OK){string report=WorkReport();File.WriteAllText(d.FileName,report,new System.Text.UTF8Encoding(true));reportPreview.Text=report;Write("工作总结已导出："+d.FileName);}}
        void StartFishing(){if(closing)return;startGeneration++;if(recorder!=null)throw new InvalidOperationException("请先结束路线录制。");restart.Cancel();if(runtime!=null)runtime.Stop();Apply();var choice=MessageBox.Show(this,"是否在目前坐标位置开始钓鱼？\n\n是：保存当前位置和朝向，覆盖原钓点后开始。\n否：走到已保存的历史钓点，调整朝向后开始。\n取消：暂不开始。","选择钓鱼起点",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question);if(choice==DialogResult.Cancel){exitSchedule=null;cumulative.Stop();return;}settings.CaptureSpotOnStart=choice==DialogResult.Yes;if(!settings.CaptureSpotOnStart)settings.Validate(true);cumulative.Start();Write("累计时长继续："+cumulative.Display+"，开始计时。");if(runtime!=null)runtime.Stop();restart.RequestStart();Write("已请求开始钓鱼：先释放旧任务按键，待旧线程退出后开始新一轮。");}
        void StopFishing(){testFlight=false;startGeneration++;exitSchedule=null;restart.Cancel();if(runtime!=null)runtime.Stop();cumulative.Stop();Write("累计时长暂停："+cumulative.Display);Write("已请求停止钓鱼，任务已结束，不会自动重连；点击开始恢复。");}
        void ClearRunTime(){var path=Path.Combine(directory,"fishing-time.json");diskWrites.Enqueue(()=>{if(File.Exists(path))File.Copy(path,path+".before-clear",true);});cumulative.Clear();elapsedLabel.Text="累计时长 00:00:00（下次开始计时）";Write("累计时长已清零，从下次点击开始钓鱼重新计时。");}
        void SaveTimeAsync(string path,string json){diskWrites.Enqueue(()=>RouteFiles.Save(path,json));}
        async void LaunchFishing(bool manual)
        {
            if(launching||closing)return;launching=true;int ticket=startGeneration;
            try{
                if(runtime!=null&&runtime.WorkerAlive)throw new InvalidOperationException("旧任务尚未退出。");
                var next=settings.Clone();
                if(manual&&next.CaptureSpotOnStart&&!testFlight&&!File.Exists(Path.Combine(directory,"fishing-flight-checkpoint.json"))){
                    status.Text="正在后台读取钓点；可点击停止取消";WindowState=FormWindowState.Minimized;GrindCli.FocusGameWindow();
                    var observed=await Task.Run(()=>{System.Threading.Thread.Sleep(150);GrindCli.ReadRecordingPoint();return GrindCli.ReadOperations().Clone();});
                    if(ticket!=startGeneration||closing)return;
                    next=FishingPointList.CaptureCurrent(next,observed.Farm);next.Validate(true);
                    var saved=next;await Task.Run(()=>{var path=Path.Combine(directory,"fishing-settings.json");if(File.Exists(path))File.Copy(path,path+".before-start",true);saved.Save(path);});
                    if(ticket!=startGeneration||closing)return;
                    settings=next;Populate();Write("开始前已自动保存当前钓点并覆盖旧坐标："+FishingPointList.Describe(settings.Points)+"；NPC及跑尸路线保留。");
                }else{await Task.Run(()=>next.Save(Path.Combine(directory,"fishing-settings.json")));if(ticket!=startGeneration||closing)return;}
                if(manual){exitSchedule=settings.ClockExitEnabled?new FishingExitSchedule(settings.ClockExitFrom,settings.ClockExitTo,DateTime.Now):null;if(exitSchedule!=null)Write("本轮定时退出："+exitSchedule.At.ToString("yyyy-MM-dd HH:mm:ss")+"，自动重试保持该时点，退出后不重新上线。");}
                if(manual||catchMovement==null)catchMovement=new FishingCatchMovement(settings,null,()=>restartClock.ElapsedMilliseconds);
                runtime=new FishingClientRuntime(settings,directory,Write,catchMovement,exitSchedule,testFlight);testFlight=false;if(manual)WindowState=FormWindowState.Minimized;runtime.Start(manual);
                Write(manual?"旧任务已退出，开始新一轮钓鱼。":"自动重试：重新核对游戏窗口和钓鱼状态。");
            }catch(Exception e){if(ticket==startGeneration&&!closing){restart.Cancel();Write("未开始："+e.Message);}}
            finally{launching=false;}
        }
        void Tick(object sender,EventArgs args)
        {
            if((Native.GetAsyncKeyState((int)Keys.F12)&0x8000)!=0&&restart.Armed)StopFishing();
            var paintBudget=Stopwatch.StartNew();bool appended=false;for(int n=0;n<8&&paintBudget.ElapsedMilliseconds<12;n++){string line;if(!uiLines.TryDequeue(out line))break;WriteUi(line);appended=true;}if(appended&&WindowState!=FormWindowState.Minimized&&log.Visible)log.ScrollToCaret();
            exitClock.Text="当前 "+DateTime.Now.ToString("HH:mm:ss")+(exitSchedule==null?"":"；计划 "+exitSchedule.At.ToString("MM-dd HH:mm:ss"));
            if(exitSchedule!=null&&exitSchedule.Handled)restart.Cancel();
            if(exitSchedule!=null&&exitSchedule.Due(DateTime.Now)&&!launching&&!closing&&restart.Armed&&runtime!=null&&!runtime.WorkerAlive){LaunchFishing(false);}
            if(recorder==null&&!launching&&!closing){long now=restartClock.ElapsedMilliseconds,oldDue=restart.DueAt;bool manual=restart.ManualPending;
                if(restart.Ready(now,runtime!=null&&runtime.WorkerAlive,runtime!=null&&runtime.Retryable,C("retry"),(int)V("retrySeconds")))LaunchFishing(manual);
                else if(oldDue<0&&restart.DueAt>=0)Write("本轮异常暂停；"+(int)V("retrySeconds")+"秒后自动重试，停止/F12可取消。");}
            if(!launching&&cumulative.Counting&&runtime!=null&&!runtime.WorkerAlive&&!runtime.Running&&!restart.ManualPending&&restart.DueAt<0)cumulative.Stop();
            elapsedLabel.Text="累计时长 "+cumulative.Display+(cumulative.Counting?"（计时中）":"（暂停）");
            if(cumulative.Counting&&restartClock.ElapsedMilliseconds>=nextTimeSave){cumulative.Save();nextTimeSave=restartClock.ElapsedMilliseconds+15000;}
            if(!launching&&runtime!=null)status.Text=(restart.ManualPending?"等待旧任务退出":restart.DueAt>=0?"重试倒计时 "+Math.Max(0,(restart.DueAt-restartClock.ElapsedMilliseconds+999)/1000)+"秒":runtime.Running?"运行中":"任务已结束，不会自动重连；点击开始恢复")+" 抛竿"+runtime.Casts+" / 收获"+runtime.Catches+" / 圈"+runtime.Laps;
            if(!closing&&!launching&&recorder!=null&&!busy&&DateTime.UtcNow>=nextRecord){busy=true;try{if(recorder.Observe(Observe(false).Farm,false))recorder.Draft().Save(DraftPath);recordingWarning="";RefreshSummary();}catch(Exception e){if(recordingWarning!=e.Message||DateTime.UtcNow-lastRecordingWarning>TimeSpan.FromSeconds(10)){Write("录制提示："+e.Message);recordingWarning=e.Message;lastRecordingWarning=DateTime.UtcNow;}}finally{nextRecord=DateTime.UtcNow.AddMilliseconds(400);busy=false;}}
        }
        void Write(string message)
        {
            string line=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+" "+message;
            diskWrites.Enqueue(()=>{lock(logGate){var path=Path.Combine(directory,"fishing-runtime.log");if(File.Exists(path)&&new FileInfo(path).Length>2*1024*1024){for(int i=4;i>=1;i--){string old=path+"."+i;if(File.Exists(old)){if(i==4)File.Delete(old);else File.Move(old,path+"."+(i+1));}}File.Move(path,path+".1");}File.AppendAllText(path,line+Environment.NewLine,System.Text.Encoding.UTF8);}
            lock(logGate)try{workJournal.Append(line);}catch(Exception ex){if(!journalWarning){journalWarning=true;File.AppendAllText(Path.Combine(directory,"fishing-runtime.log"),DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+" 工作摘要记录失败："+ex.Message+Environment.NewLine,System.Text.Encoding.UTF8);}}
            });
            uiLines.Enqueue(line);while(uiLines.Count>1000){string discarded;uiLines.TryDequeue(out discarded);}
        }
        void WriteUi(string line){if(IsDisposed)return;if(log.TextLength>30000)log.Clear();log.Select(log.TextLength,0);log.SelectionColor=FishingLogColors.For(line);log.AppendText(line+Environment.NewLine);log.SelectionColor=log.ForeColor;}
    }
    public sealed class FishingRegionForm:Form
    {
        readonly PictureBox picture=new PictureBox{Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.StretchImage};Point start,end;bool dragging;public FishingRegion SelectedRegion;
        public FishingRegionForm(Bitmap source,FishingRegion initial=null)
        {
            Text="框选浮标水面：按住左键拖出绿色框，再保存";Size=new Size(1000,730);StartPosition=FormStartPosition.CenterParent;
            SelectedRegion=initial!=null&&initial.Valid?initial.Clone():null;picture.Image=(Bitmap)source.Clone();Controls.Add(picture);
            var hint=new Label{Dock=DockStyle.Top,Height=52,Padding=new Padding(10,6,10,0),Text="图片是当前游戏画面。请按住鼠标左键拖出绿色矩形，只框自己的浮标附近水面；松开后点击下方保存。"};Controls.Add(hint);
            var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=48,Padding=new Padding(6)};Controls.Add(footer);
            var save=new Button{Text="保存选区",Width=110,Height=32,Enabled=SelectedRegion!=null};var cancel=new Button{Text="取消",Width=80,Height=32,DialogResult=DialogResult.Cancel};var selection=new Label{AutoSize=true,Padding=new Padding(8,7,0,0)};footer.Controls.Add(save);footer.Controls.Add(cancel);footer.Controls.Add(selection);CancelButton=cancel;
            Action update=()=>{bool valid=SelectedRegion!=null&&SelectedRegion.Valid;save.Enabled=valid;selection.Text=valid?"已有绿色选框，点击保存才会写入设置。":"尚无有效选框，请在图片上按住左键拖动（不要只单击）。";};update();
            save.Click+=delegate{if(SelectedRegion!=null&&SelectedRegion.Valid){DialogResult=DialogResult.OK;Close();}};
            picture.MouseDown+=delegate(object sender,MouseEventArgs e){if(e.Button!=MouseButtons.Left)return;start=end=e.Location;dragging=true;picture.Capture=true;};
            picture.MouseMove+=delegate(object sender,MouseEventArgs e){if(dragging){end=e.Location;picture.Invalidate();}};
            picture.MouseUp+=delegate(object sender,MouseEventArgs e){if(!dragging||e.Button!=MouseButtons.Left)return;end=e.Location;dragging=false;picture.Capture=false;SelectedRegion=FishingRegion.FromSelection(start,end,picture.ClientSize);update();picture.Invalidate();};
            picture.Paint+=delegate(object sender,PaintEventArgs e){Rectangle r=dragging?Rectangle.FromLTRB(Math.Min(start.X,end.X),Math.Min(start.Y,end.Y),Math.Max(start.X,end.X),Math.Max(start.Y,end.Y)):SelectedRegion!=null?new Rectangle((int)(SelectedRegion.X*picture.Width),(int)(SelectedRegion.Y*picture.Height),(int)(SelectedRegion.Width*picture.Width),(int)(SelectedRegion.Height*picture.Height)):Rectangle.Empty;if(r.Width>0&&r.Height>0)using(var pen=new Pen(Color.Lime,2)){e.Graphics.DrawRectangle(pen,r);e.Graphics.DrawLine(pen,r.Left+r.Width/2,r.Top,r.Left+r.Width/2,r.Bottom);e.Graphics.DrawLine(pen,r.Left,r.Top+r.Height/2,r.Right,r.Top+r.Height/2);for(int i=0;i<4;i++)e.Graphics.DrawString(((char)('A'+i)).ToString(),Font,Brushes.Lime,r.Left+(i%2)*r.Width/2+5,r.Top+(i/2)*r.Height/2+5);}};FormClosed+=delegate{picture.Image.Dispose();};
        }
    }

    static class FishingProgram
    {
        [STAThread]static int Main(string[] args){Native.SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);bool owner;using(var mutex=new System.Threading.Mutex(true,"WoWProbe-IndependentFishing",out owner)){if(!owner)return 0;try{Application.Run(new FishingClientForm());}finally{mutex.ReleaseMutex();}}return 0;}
    }
}
