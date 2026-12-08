using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly:System.Reflection.AssemblyVersion("1.0.0.0")]
[assembly:System.Reflection.AssemblyFileVersion("1.0.0.0")]
namespace BuyClient {
    static class Program {
        [STAThread] static void Main(){Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Application.Run(new MainForm());}
    }
    public sealed class Settings {
        public string scan="",realm="PvP Alliance",gold="50",minimum="10";
        public bool reference=true;
    }
    public sealed class Row {
        public string id,key,name,source;public decimal buy,sell,profit,roi;public long budget_cap;
    }
    public sealed class Analysis {
        public string realm,saved,price_date;public decimal budget,minimum;
        public int total_records,latest_items,covered,missing,stale;public string[] warnings;public Row[] rows;
    }
    public sealed class Response {public bool ok;public string error;public Analysis result;}
    public sealed class MainForm:Form {
        readonly string root=AppDomain.CurrentDomain.BaseDirectory;
        readonly TextBox scan=new TextBox{Width=640},realm=new TextBox{Width=140};
        readonly NumericUpDown gold=new NumericUpDown{Maximum=100000000,DecimalPlaces=4,Width=130,Value=50},minimum=new NumericUpDown{Maximum=100000000,Width=110,Value=10};
        readonly CheckBox reference=new CheckBox{Text="包括外部参考卖价（购买前须核对）",AutoSize=true,Checked=true};
        readonly Button run=new Button{Text="生成套利清单",AutoSize=true},refresh=new Button{Text="更新中文名及参考价",AutoSize=true};
        readonly TextBox details=new TextBox{Multiline=true,ReadOnly=true,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Vertical};
        readonly DataGridView grid=new DataGridView{Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,AutoGenerateColumns=false,SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false,RowHeadersVisible=false};
        readonly ComboBox order=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=120};
        readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=64*1024*1024};
        Analysis current;bool busy;
        string Data {get{return Path.Combine(root,"data");}}
        public MainForm(){
            Text="BUY 拍卖行套利分析器 1.0.0";Font=new Font("Microsoft YaHei UI",10);Width=1180;Height=760;MinimumSize=new Size(950,600);StartPosition=FormStartPosition.CenterScreen;
            Directory.CreateDirectory(Data);
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=4,ColumnCount=1,Padding=new Padding(10)};
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,90));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,45));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,155));Controls.Add(layout);
            var top=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoScroll=true};top.Controls.Add(new Label{Text="Auctionator.lua",AutoSize=true});top.Controls.Add(scan);
            var browse=new Button{Text="选择文件",AutoSize=true};browse.Click+=delegate{using(var d=new OpenFileDialog{Filter="Auctionator.lua|Auctionator.lua|Lua文件|*.lua"})if(d.ShowDialog()==DialogResult.OK)scan.Text=d.FileName;};top.Controls.Add(browse);top.SetFlowBreak(browse,true);
            top.Controls.Add(new Label{Text="服务器",AutoSize=true});top.Controls.Add(realm);top.Controls.Add(new Label{Text="持有金币（金）",AutoSize=true});top.Controls.Add(gold);top.Controls.Add(new Label{Text="最低利润（铜/件）",AutoSize=true});top.Controls.Add(minimum);top.Controls.Add(reference);layout.Controls.Add(top,0,0);
            var bar=new FlowLayoutPanel{Dock=DockStyle.Fill};bar.Controls.Add(run);bar.Controls.Add(refresh);order.Items.AddRange(new object[]{"单件利润优先","利润率优先","买价从低到高"});order.SelectedIndex=0;bar.Controls.Add(order);
            var copy=new Button{Text="复制选中名称",AutoSize=true};copy.Click+=delegate{if(grid.CurrentRow!=null)Clipboard.SetText(Convert.ToString(grid.CurrentRow.Cells[0].Value));};bar.Controls.Add(copy);
            var export=new Button{Text="导出清单 CSV",AutoSize=true};export.Click+=delegate{Export();};bar.Controls.Add(export);layout.Controls.Add(bar,0,1);
            foreach(var col in new[]{"物品名称","物品ID","最低买价","NPC卖价","单件利润","利润率","预算件数上限*","卖价依据"})grid.Columns.Add(new DataGridViewTextBoxColumn{HeaderText=col,Width=col=="物品名称"?220:col=="卖价依据"?180:100,SortMode=DataGridViewColumnSortMode.NotSortable});
            grid.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.AutoSize;grid.RowTemplate.Height=28;grid.BackgroundColor=Color.White;grid.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(244,247,250);
            layout.Controls.Add(grid,0,2);layout.Controls.Add(details,0,3);
            run.Click+=async delegate{await Execute(false);};refresh.Click+=async delegate{await Execute(true);};order.SelectedIndexChanged+=delegate{Render();};
            FormClosing+=delegate(object s,FormClosingEventArgs e){if(busy){e.Cancel=true;MessageBox.Show(this,"正在分析或下载，请等待完成再关闭。");}};
            LoadSettings();details.Text="完整扫描 → /reload → 生成套利清单。\r\n首次使用点击“更新中文名及参考价”（来源：无限图鉴 wuxianwow.com），或安装 BuyVendorCache 插件取得游戏API卖价。\r\n只读取文件，不自动购买或操作游戏。*各行预算独立计算，不可相加；无最低价库存证明。";
        }
        void LoadSettings(){try{var path=Path.Combine(Data,"settings.json");if(File.Exists(path)){var s=json.Deserialize<Settings>(File.ReadAllText(path));scan.Text=s.scan;realm.Text=s.realm;gold.Value=decimal.Parse(s.gold,CultureInfo.InvariantCulture);minimum.Value=decimal.Parse(s.minimum,CultureInfo.InvariantCulture);reference.Checked=s.reference;}else{realm.Text="PvP Alliance";var basePath=@"E:\World of Warcraft\_forever_\WTF\Account";if(Directory.Exists(basePath)){var files=Directory.GetDirectories(basePath).Select(x=>Path.Combine(x,"SavedVariables","Auctionator.lua")).Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc);scan.Text=files.FirstOrDefault()??"";}}}catch(Exception e){details.Text="设置读取失败："+e.Message;}}
        void SaveSettings(){File.WriteAllText(Path.Combine(Data,"settings.json"),json.Serialize(new Settings{scan=scan.Text,realm=realm.Text.Trim(),gold=gold.Value.ToString(CultureInfo.InvariantCulture),minimum=minimum.Value.ToString(CultureInfo.InvariantCulture),reference=reference.Checked}),Encoding.UTF8);}
        async Task Execute(bool update){
            if(busy)return;
            if(!update&&!File.Exists(scan.Text)){MessageBox.Show(this,"请选择当前账号 SavedVariables 中的 Auctionator.lua。");return;}
            busy=true;run.Enabled=refresh.Enabled=false;current=null;grid.Rows.Clear();var watch=Stopwatch.StartNew();
            details.Text=update?"正在下载无限服参考数据，界面可正常响应……":"正在读取最新本地扫描并计算……";
            try{
                SaveSettings();var request=new Dictionary<string,object>();request["action"]=update?"refresh":"analyze";request["reference"]=Path.Combine(Data,"reference.json");
                if(!update){request["scan"]=scan.Text;request["realm"]=realm.Text.Trim();request["gold"]=gold.Value.ToString(CultureInfo.InvariantCulture);request["minimum"]=minimum.Value.ToString(CultureInfo.InvariantCulture);request["observed"]=Path.Combine(Path.GetDirectoryName(scan.Text),"BuyVendorCache.lua");request["allow_reference"]=reference.Checked;}
                var id=Guid.NewGuid().ToString("N");var req=Path.Combine(Data,id+"-request.json");var output=Path.Combine(Data,id+"-result.json");File.WriteAllText(req,json.Serialize(request),Encoding.UTF8);
                string result;
                try{result=await Task.Run(()=>{
                    var info=new ProcessStartInfo(Path.Combine(root,"python","python.exe"),"\""+Path.Combine(root,"engine.py")+"\" --request \""+req+"\" --output \""+output+"\""){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=root};
                    using(var p=Process.Start(info)){if(!p.WaitForExit(update?120000:60000)){p.Kill();throw new TimeoutException("处理超时，请检查文件或网络后重试。");}if(p.ExitCode!=0)throw new Exception("分析进程异常退出："+p.ExitCode);}
                    return File.ReadAllText(output,Encoding.UTF8);
                });}finally{if(File.Exists(req))File.Delete(req);if(File.Exists(output))File.Delete(output);}
                var raw=json.Deserialize<Dictionary<string,object>>(result);if(!(bool)raw["ok"])throw new Exception(Convert.ToString(raw["error"]));
                if(update){details.Text="无限图鉴中文名称及参考卖价已更新。请点击“生成套利清单”。价格仅作参考，最终以游戏出售提示为准。";return;}
                current=json.Deserialize<Response>(result).result;Render();File.WriteAllText(Path.Combine(Data,"last-analysis.json"),result,Encoding.UTF8);
                details.Text=string.Format("读取完成：{0:F2}秒；{1}；文件保存 {2}；最近价格日期 {3}\r\n最近日期物品 {4}，有卖价 {5}，缺少卖价 {6}；符合预算和利润条件 {7} 项。\r\n",watch.Elapsed.TotalSeconds,current.realm,current.saved,current.price_date,current.latest_items,current.covered,current.missing,current.rows.Length)+string.Join("\r\n",current.warnings);
            }catch(Exception e){details.Text="未生成清单："+e.Message+"\r\n旧清单已清除，避免误当作本轮结果。";}finally{busy=false;run.Enabled=refresh.Enabled=true;}
        }
        static string Money(decimal copper){return string.Format("{0}金{1}银{2}铜",decimal.Floor(copper/10000),decimal.Floor(copper/100)%100,copper%100);}
        IEnumerable<Row> Sorted(){if(current==null)return new Row[0];if(order.SelectedIndex==1)return current.rows.OrderByDescending(r=>r.roi);if(order.SelectedIndex==2)return current.rows.OrderBy(r=>r.buy);return current.rows.OrderByDescending(r=>r.profit);}
        void Render(){grid.Rows.Clear();foreach(var r in Sorted())grid.Rows.Add(r.name,r.id,Money(r.buy),Money(r.sell),Money(r.profit),r.roi.ToString("F2")+"%",r.budget_cap,r.source);}
        static string Cell(string x){if(x.Length>0&&"=+-@".IndexOf(x[0])>=0)x="'"+x;return "\""+x.Replace("\"","\"\"")+"\"";}
        void Export(){if(current==null){MessageBox.Show(this,"请先生成清单。");return;}using(var d=new SaveFileDialog{Filter="CSV清单|*.csv",FileName="BUY-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".csv"})if(d.ShowDialog()==DialogResult.OK){try{var lines=new List<string>{"物品名称,物品ID,买价铜,NPC卖价铜,单件利润铜,利润率百分比,独立预算上限非库存,依据,服务器,文件保存时间,价格日期"};foreach(var r in Sorted())lines.Add(string.Join(",",new[]{r.name,r.id,r.buy.ToString(CultureInfo.InvariantCulture),r.sell.ToString(CultureInfo.InvariantCulture),r.profit.ToString(CultureInfo.InvariantCulture),r.roi.ToString(CultureInfo.InvariantCulture),r.budget_cap.ToString(),r.source,current.realm,current.saved,current.price_date}.Select(Cell)));File.WriteAllLines(d.FileName,lines,Encoding.UTF8);}catch(Exception e){MessageBox.Show(this,e.Message);}}}
    }
}
