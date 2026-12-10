using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
namespace WoWProbe
{
    public sealed partial class FishingClientForm
    {
        bool recordingFlight,testFlight;readonly TextBox flightOut=new TextBox{Width=220},flightIn=new TextBox{Width=220};readonly Label flightLabel=new Label{AutoSize=true};
        void BuildFlightUi(FlowLayoutPanel page)
        {
            Check(page,"flight","启用跨地图飞行邮寄",settings.Flight.Enabled);
            var row=Row();row.Controls.Add(new Label{Text="去程航点完整名称",AutoSize=true});flightOut.Text=settings.Flight.Outbound;row.Controls.Add(flightOut);row.Controls.Add(new Label{Text="回程航点完整名称",AutoSize=true});flightIn.Text=settings.Flight.Inbound;row.Controls.Add(flightIn);page.Controls.Add(row);
            row=Row();row.Controls.Add(Button("录制钓点至飞行NPC",()=>BeginRecording(false,false,true)));row.Controls.Add(Button("继续飞行路线草稿",()=>ResumeRecording(false,false,true)));row.Controls.Add(Button("补记飞行路线拐点",()=>{IdleRequired();if(recorder==null||!recordingFlight)throw new InvalidOperationException("请先开始飞行路线录制。");recorder.Observe(Observe(true).Farm,true);recorder.Draft().Save(DraftPath);RefreshSummary();}));row.Controls.Add(Button("打开航线图后结束录制",EndRecording));row.Controls.Add(Button("取消本次飞行路线录制",CancelRecording));page.Controls.Add(row);
            row=Row();row.Controls.Add(Button("保存奥伯丁返程飞行NPC",SaveReturnFlightNpc));row.Controls.Add(Button("立即测试飞行邮寄",TestFlight));page.Controls.Add(row);page.Controls.Add(flightLabel);
            Info(page,"先保存月光林地钓点；录制钓点→飞行NPC，左键打开航线图后结束。飞到奥伯丁，左键打开返程航线图并保存返程NPC，再录制落地点→邮箱路线。两段路线均可逆行，拐弯处请补点。立即测试无需包满，会真实扣飞行费、邮费并邮寄名单内物品。插件更新后 /reload。NPC点击位置记录于打开航线图时，镜头改变后请重新标定。");
            FlightSummary();
        }
        void ApplyFlight(){settings.Flight.Enabled=C("flight");settings.Flight.Outbound=flightOut.Text.Trim();settings.Flight.Inbound=flightIn.Text.Trim();}
        void PopulateFlight(){checks["flight"].Checked=settings.Flight.Enabled;flightOut.Text=settings.Flight.Outbound;flightIn.Text=settings.Flight.Inbound;FlightSummary();}
        void FlightSummary(){flightLabel.Text="钓点→飞行NPC："+(settings.Flight.HomeRoute==null?0:settings.Flight.HomeRoute.Points.Count)+"点；返程NPC："+(settings.Flight.MailNpc!=null&&settings.Flight.MailNpc.Valid?"已保存":"未保存")+(recordingFlight&&recorder!=null?"；录制中 "+recorder.Count+"点":"");}
        static NavigationCalibration RecordingMap(NavigationCalibration source,FarmObservation f){var c=source.Clone();c.MapId=f.MapId;c.MapMode=f.MapMode;c.Zone=f.Zone;c.Confirmed=true;return c;}
        void SaveReturnFlightNpc()
        {
            IdleRequired();Apply();var o=Observe(true);var t=GrindCli.FishingFlight();if(t.State!=1)throw new InvalidOperationException("请落地后打开返程航线图。");settings.Flight.MailNpc=t.NpcRegion();settings.Flight.MailFacing=o.Farm.Facing;settings.Flight.MailCalibration=RecordingMap(settings.Fishing.Calibration,o.Farm);settings.Save(Path.Combine(directory,"fishing-settings.json"));FlightSummary();Write("返程飞行NPC点击位置、朝向及地图已保存。");
        }
        void TestFlight()
        {
            IdleRequired();if(recorder!=null)throw new InvalidOperationException("请先结束录制。");Apply();if(!settings.Flight.Enabled)throw new InvalidOperationException("请勾选启用跨地图飞行邮寄。");settings.Flight.Validate(settings.Mail);settings.Mail.Validate(true,settings.Flight.MailCalibration);settings.Validate(true);
            settings.CaptureSpotOnStart=false;settings.Save(Path.Combine(directory,"fishing-settings.json"));startGeneration++;restart.Cancel();testFlight=true;cumulative.Start();restart.RequestStart();Write("手动测试飞行邮寄：不要求背包满，真实邮寄指定物品；按最新路线开始新测试，旧路线进度归档；未发送附件仍核对处理。");
        }
        void SaveHomeFlight(FishingClientSettings candidate,RouteDocument route,FarmObservation f)
        {
            var t=GrindCli.FishingFlight();if(!t.Open||t.State!=1)throw new InvalidOperationException("请左键打开飞行NPC航线图后再结束录制。");
            candidate.Flight.HomeRoute=route;candidate.Flight.HomeCalibration=recorder.Calibration;candidate.Flight.HomeNpc=t.NpcRegion();candidate.Flight.HomeFacing=f.Facing;
        }
    }
}
