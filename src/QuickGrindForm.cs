using System;
using System.Drawing;
using System.Threading;
using System.IO;
using System.Windows.Forms;
namespace WoWProbe
{
    public sealed class QuickGrindForm:Form
    {
        readonly QuickHunterState hunterState=new QuickHunterState();
        readonly LootMeter sessionLoot=new LootMeter();readonly QuickKillCounter killCounter=new QuickKillCounter();
        readonly Label killTotal=new Label{Text="窗口累计击杀：0",AutoSize=true};
        readonly Button start=new Button{Text="开始自动打怪",AutoSize=true};
        readonly Button stop=new Button{Text="停止",AutoSize=true,Enabled=false};
        readonly Button vendor=new Button{Text="自动售卖",AutoSize=true};
        readonly Button resetStage=new Button{Text="重置所属阶段",AutoSize=true};
        readonly Button repair=new Button{Text="自动修理",AutoSize=true};
        readonly TextBox log=new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill};
        readonly Label cadence=new Label{Text="技能与间隔见上方“技能设置”",AutoSize=true};
        CheckBox skinning {get{return routeEditor.SkinningToggle;}}
        readonly QuickRouteEditor routeEditor=new QuickRouteEditor();
        readonly CheckBox autoResume=new CheckBox{Text="异常每30秒重试；人为中断空闲恢复",AutoSize=true,Checked=true};
        readonly NumericUpDown idleSeconds=new NumericUpDown{Minimum=5,Maximum=3600,Value=30,Width=70};
        readonly QuickIdleResume resume=new QuickIdleResume();
        readonly System.Windows.Forms.Timer resumeTimer=new System.Windows.Forms.Timer{Interval=1000};
        readonly System.Diagnostics.Stopwatch resumeClock=System.Diagnostics.Stopwatch.StartNew();
        bool resumeVendor,resumeRepair;QuickBreakSchedule breakSchedule;QuickClockExit clockExit;
        readonly string breakPath=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"quick-session.json");
        readonly string clockExitPath=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"quick-clock-exit.json");
        volatile bool cancelled;bool closeWhenStopped;Thread worker;
        readonly bool passivePreview;
        protected override bool ShowWithoutActivation {get{return passivePreview;}}
        public QuickGrindForm(bool autoStart,bool passivePreview=false)
        {
            this.passivePreview=passivePreview;
            Text="固定路线自动打怪 · 随机路线与定时休息版 0.8.138";Size=new Size(1080,820);MinimumSize=new Size(960,700);Font=new Font("Microsoft YaHei UI",10);StartPosition=FormStartPosition.CenterScreen;
            if(passivePreview){StartPosition=FormStartPosition.Manual;Location=new Point(-20000,-20000);}
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=4,ColumnCount=1,Padding=new Padding(12)};
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,70));layout.RowStyles.Add(new RowStyle(SizeType.Percent,70));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,112));layout.RowStyles.Add(new RowStyle(SizeType.Percent,30));Controls.Add(layout);
            layout.Controls.Add(new Label{Text="售卖和修理共用一条录制路线；包满售卖、任一装备耐久≤15%修理，按选择的NPC返程路线返回。\n先找附近怪物，无怪再走巡航点；脱战后拾取剥皮和吃喝，受到攻击优先反击。\n随机路线和定时休息可在设置页配置。死亡点自动记录，幽魂回尸体旁复活后恢复；保持游戏前台，F12急停。",Dock=DockStyle.Fill},0,0);
            layout.Controls.Add(routeEditor,0,1);
            var row=new FlowLayoutPanel{Dock=DockStyle.Fill};row.Controls.Add(start);row.Controls.Add(stop);row.Controls.Add(vendor);row.Controls.Add(repair);row.Controls.Add(resetStage);
            resetStage.Click+=delegate{
                if(worker!=null||routeEditor.RecordingServiceRoute)return;
                resume.Cancel();stop.Enabled=false;resumeVendor=resumeRepair=false;
                try{
                    QuickVendorCheckpoint.ResetStage(QuickVendorCheckpoint.LocalPath);
                    Append("已重置所属阶段。下次开始自动打怪直接巡航，不恢复NPC行程；已录路线和设置保留。");
                }catch(Exception ex){Append("重置失败："+ex.Message);}
            };row.Controls.Add(cadence);row.Controls.Add(skinning);layout.Controls.Add(row,0,2);layout.Controls.Add(log,0,3);
            row.Controls.Add(killTotal);row.Controls.Add(autoResume);row.Controls.Add(idleSeconds);row.Controls.Add(new Label{Text="秒后恢复；停止/F12取消自动恢复",AutoSize=true});
            start.Click+=delegate{BeginRun();};vendor.Click+=delegate{BeginRun(true);};repair.Click+=delegate{BeginRun(false,true);};stop.Click+=delegate{CancelClockExitPlan();resume.Cancel();cancelled=true;stop.Enabled=false;};
            autoResume.CheckedChanged+=delegate{if(!autoResume.Checked){resume.Cancel();if(worker==null)stop.Enabled=false;}};
            resumeTimer.Tick+=delegate{if(passivePreview||worker!=null||closeWhenStopped)return;if((Native.GetAsyncKeyState((int)Keys.F12)&0x8000)!=0){CancelClockExitPlan();resume.Cancel();stop.Enabled=false;return;}if(autoResume.Checked&&!routeEditor.RecordingServiceRoute&&resume.Ready(resumeClock.ElapsedMilliseconds,Native.IdleMilliseconds(),(int)idleSeconds.Value)){resume.Cancel();Append("自动监测：重新识别游戏窗口；死亡/幽魂跑尸，存活恢复后打怪。");BeginRun(resumeVendor,resumeRepair);}};
            if(!passivePreview)resumeTimer.Start();FormClosed+=delegate{resumeTimer.Stop();resumeTimer.Dispose();};
            routeEditor.ServiceRecordingChanged+=delegate{if(worker==null||!worker.IsAlive)start.Enabled=vendor.Enabled=repair.Enabled=resetStage.Enabled=!routeEditor.RecordingServiceRoute;};
            FormClosing+=delegate(object sender,FormClosingEventArgs e){if(worker!=null&&worker.IsAlive){closeWhenStopped=true;cancelled=true;e.Cancel=true;Append("正在停止，释放按键后关闭窗口。");}};
            Shown+=delegate{string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"quick-patrol.json"),draft=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"quick-patrol-recording.json");try{if(File.Exists(draft)&&( !File.Exists(path)||File.GetLastWriteTimeUtc(draft)>=File.GetLastWriteTimeUtc(path))){routeEditor.Bind(QuickRoutePlan.LoadRecording(draft));Append("已恢复上次录点草稿；可以继续保存当前巡航点，闭合后再开始。");}else if(File.Exists(path)){routeEditor.Bind(QuickRoutePlan.Load(path));Append(autoStart?"已载入本机上次巡航方案；已准备按当前路线自动开始。":"已载入本机上次方案；可录制路线或手动点击开始。");}else Append("走到A点点击“保存当前巡航点”，再走到B、C、D依次保存，最后闭合到起点。");}catch(Exception e){Append("方案未载入："+e.Message);return;}if(autoStart&&!passivePreview&&(File.Exists(path)||File.Exists(draft)))BeginInvoke((Action)(()=>{if(IsDisposed||closeWhenStopped||cancelled||(Native.GetAsyncKeyState((int)Keys.F12)&0x8000)!=0)return;Append("自动启动：读取已保存方案，倒计时后开始运行。");BeginRun();}));};
        }
        void CancelClockExitPlan(){if(clockExit==null||clockExit.Done)return;clockExit.Cancel();try{clockExit.Save(clockExitPath);}catch{}Append("定时退出计划已取消。");}
        void Append(string message){if(IsDisposed||message.StartsWith("KeyDown")||message.StartsWith("KeyUp"))return;if(InvokeRequired){BeginInvoke((Action)(()=>Append(message)));return;}if(message.StartsWith("拾取估值")){Text="练级 0.8.138 · "+message;return;}killTotal.Text="窗口累计击杀："+killCounter.Total;if(log.TextLength>70000)log.Text=log.Text.Substring(log.TextLength-40000);log.AppendText(DateTime.Now.ToString("HH:mm:ss")+" "+message+Environment.NewLine);}
        void BeginRun(bool vendorFirst=false,bool repairFirst=false)
        {
            if(worker!=null&&worker.IsAlive)return;
            resume.Cancel();resumeVendor=vendorFirst;resumeRepair=repairFirst;
            QuickRoutePlan plan;try{if(vendorFirst)routeEditor.EnableAutoVendor();if(repairFirst)routeEditor.EnableAutoRepair();plan=routeEditor.ReadPlan(false);plan.Calibration.Confirmed=true;QuickRoutePlan.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"quick-patrol.json"),plan);if(plan.TimedBreaks&&breakSchedule==null)breakSchedule=QuickBreakSchedule.Load(breakPath);if(breakSchedule!=null)breakSchedule.StayOfflineAfterLogout=plan.StayOfflineAfterLogout;}catch(Exception e){Append("未开始："+e.Message);return;}
            QuickClockExit exit=null;
            if(plan.ClockExitEnabled)
            {
                try{exit=QuickClockExit.Load(clockExitPath);exit.Enabled=true;exit.From=plan.ClockExitFrom;exit.To=plan.ClockExitTo;if(exit.Done)exit.Cancel();exit.Plan(DateTime.Now,false);exit.Save(clockExitPath);clockExit=exit;Append(exit.Summary);}
                catch(Exception e){Append("定时退出未启用："+e.Message);exit=null;clockExit=null;}
            }
            else clockExit=null;
            cancelled=false;start.Enabled=vendor.Enabled=repair.Enabled=resetStage.Enabled=cadence.Enabled=skinning.Enabled=routeEditor.Enabled=false;stop.Enabled=true;int interval=plan.SkillIntervalMs;bool useSkin=skinning.Checked;
            worker=new Thread(()=>{string failure=null;try{var schedule=plan.TimedBreaks?breakSchedule:null;if(schedule!=null){schedule.Configure(plan);schedule.Activate(QuickBreakSchedule.ClockNow);}do{GrindCli.FocusGameWindow();if(schedule!=null&&schedule.Phase!="Online")GrindCli.ResumeScheduledBreak(schedule,plan,()=>cancelled,Append,breakPath,exit);if(cancelled||(exit!=null&&exit.Done))break;GrindCli.RunQuick(0,interval,()=>cancelled,Append,useSkin,plan,vendorFirst,repairFirst,killCounter,schedule,hunterState,exit,sessionLoot);vendorFirst=repairFirst=false;}while(!cancelled&&(exit==null||!exit.Done)&&schedule!=null&&schedule.Phase!="Online");}catch(Exception ex){failure=ex.Message;if(failure.IndexOf("Emergency",StringComparison.OrdinalIgnoreCase)>=0)CancelClockExitPlan();Append("中断："+ex.Message);}finally{if(breakSchedule!=null){breakSchedule.Pause(QuickBreakSchedule.ClockNow);try{breakSchedule.Save(breakPath,true);}catch(Exception ex){Append("休息计时保存失败："+ex.Message);}}if(exit!=null&&exit.Done)try{exit.Save(clockExitPath);}catch{}if(!IsDisposed)BeginInvoke((Action)(()=>{worker=null;start.Enabled=vendor.Enabled=repair.Enabled=resetStage.Enabled=cadence.Enabled=skinning.Enabled=routeEditor.Enabled=true;bool exited=exit!=null&&exit.Done;if(!cancelled&&!closeWhenStopped&&!exited&&autoResume.Checked)resume.Interrupted(failure,resumeClock.ElapsedMilliseconds);stop.Enabled=resume.Pending;if(resume.Pending)Append("已进入自动监测，30秒后重试；人为操作中断需空闲"+idleSeconds.Value+"秒。停止/F12取消。");if(closeWhenStopped)Close();}));}});worker.IsBackground=true;worker.Start();
        }
    }
}

