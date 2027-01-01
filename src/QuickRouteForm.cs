using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
namespace WoWProbe
{
    public sealed class QuickRouteEditor:UserControl
    {
        readonly TextBox routeName=new TextBox{Text="我的打怪路线",Width=150},mapId=new TextBox{Width=75},zone=new TextBox{Width=120};
        readonly NumericUpDown mode=N(1,3,1,0),corridor=N(.05m,2,.5m,2),tolerance=N(.01m,.5m,.1m,2),axis=N(.1m,10,1.5m,3),offset=N(-6.2832m,6.2832m,0,4),turn=N(.1m,10,5.85m,3),speed=N(.0001m,.2m,.008m,4);
        readonly NumericUpDown chase=N(.05m,5,2,2);
        readonly TextBox openingKeys=new TextBox{Text="242223",Width=160},loopKeys=new TextBox{Text="2",Width=160};
        readonly TextBox[] extraSkillRows=new[]{new TextBox{Width=160},new TextBox{Width=160},new TextBox{Width=160},new TextBox{Width=160}};
        readonly CheckBox randomRoutes=new CheckBox{Text="启用随机路线：巡航20条、NPC10条、跑尸5条变体",AutoSize=true,Checked=true};
        readonly CheckBox timedBreaks=new CheckBox{Text="定时下线休息：2小时加随机时长，休息13/15/18分钟后上线",AutoSize=true,Checked=true};
        readonly CheckBox stayOffline=new CheckBox{Text="到点退出后保持离线（不自动重新上线）",AutoSize=true,Checked=true};
        readonly NumericUpDown routeVariation=N(.01m,.2m,.06m,2);int variationSeed=20261123;
        readonly ComboBox patrolMode=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=135};
        readonly ComboBox combatStyle=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=160};
        readonly CheckBox petFirst=new CheckBox{Text="复活先E、Q并静候11秒，再吃喝（不勾选先吃喝）；最后按8继续巡航",AutoSize=true};readonly CheckBox revivePet=new CheckBox{Text="宠物恢复：脱战复活宝宝等11秒；角色复活顺序见下方",AutoSize=true};
        readonly CheckBox revivePetWithCommand=new CheckBox{Text="复活宠物使用 /cast 复活宠物（仅循环宠物恢复；角色复活固定按E/Q/8）",Checked=false,AutoSize=true};
        readonly TextBox revivePetKey=new TextBox{Text="Q",Width=65},summonPetKey=new TextBox{Text="E",Width=65};
        readonly CheckBox aura=new CheckBox{Text="自动补强击光环",AutoSize=true};
        readonly TextBox auraKey=new TextBox{Width=65};
        readonly CheckBox hunterMode=new CheckBox{Text="猎人：复活后按8雄鹰守护；角色掉血或宝宝遭近身攻击时1、2循环",AutoSize=true};
        readonly CheckBox rogueVanish=new CheckBox{Text="盗贼恢复：进食后Q潜行；低于15%按6消失，成功脱战后保持潜行回血",Checked=true,AutoSize=true};
        readonly TextBox forbiddenTargets=new TextBox{Width=480,MaxLength=2000};
        readonly CheckBox attackHostile=new CheckBox{Text="主动攻击红名怪（不勾选只主动打黄名怪）",AutoSize=true};
        readonly CheckBox noChatCombat=new CheckBox{Text="战斗、拾取、剥皮使用快捷键，不开聊天框（先绑定以下按键）",AutoSize=true,Checked=true};
        public readonly CheckBox SkinningToggle=new CheckBox{Text="启用自动剥皮",AutoSize=true};
        readonly CheckBox skinWithInteract=new CheckBox{Text="使用F交互剥皮（取消勾选则按7剥皮）",AutoSize=true,Checked=true};
        readonly TextBox startAttackKey=new TextBox{Text="1",Width=65},lastTargetKey=new TextBox{Text="F8",Width=65},stopAttackKey=new TextBox{Text="F9",Width=65};
        readonly NumericUpDown skillSeconds=N(.1m,5,.75m,2),skillSecondsMax=N(.1m,5,.75m,2);
        readonly NumericUpDown onlineHoursMin=N(.01m,24,2,2),onlineHoursMax=N(.01m,24,4,2),offlineHoursMin=N(.01m,24,.22m,2),offlineHoursMax=N(.01m,24,.3m,2);
        readonly CheckBox clockExitEnabled=new CheckBox{Text="启用按时钟范围随机退出游戏（到点取消任务并退出，不自动上线）",AutoSize=true};
        readonly TextBox clockExitFrom=new TextBox{Text="08:20",Width=70},clockExitTo=new TextBox{Text="08:30",Width=70};
        readonly CheckBox vendorEnabled=new CheckBox{Text="背包满后自动前往售卖NPC并返回",AutoSize=true};readonly NumericUpDown vendorX=N(0,100,0,3),vendorY=N(0,100,0,3);readonly TextBox vendorName=new TextBox{Width=170};
        readonly CheckBox repairEnabled=new CheckBox{Text="任一装备耐久≤15%自动前往修理NPC并返回",AutoSize=true};readonly NumericUpDown repairX=N(0,100,0,3),repairY=N(0,100,0,3);readonly TextBox repairName=new TextBox{Width=170};
        readonly NumericUpDown manaBelow=N(0,99,0,0),manaResume=N(1,100,80,0);readonly NumericUpDown restBelow=N(30,95,80,0);readonly TextBox drinkKey=new TextBox{Text="",MaxLength=3,Width=70};
        readonly ComboBox sign=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=85};
        readonly CheckBox confirmed=new CheckBox{Text="本机地图与移动参数已核对",AutoSize=true};
        readonly DataGridView grid=new DataGridView();readonly RouteCanvas canvas=new RouteCanvas{Dock=DockStyle.Fill};
        readonly Label info=new Label{AutoSize=true};
        readonly Func<FarmObservation> readCurrent;
        readonly string recordingPath;
        readonly TabControl tabs=new TabControl{Dock=DockStyle.Fill};
        readonly QuickServiceRoutePanel vendorRoute,repairRoute;
        readonly CheckBox useSecond=new CheckBox{AutoSize=true,Text="启用第二条跑尸路线（按幽魂起点自动选择）"};
        readonly QuickServiceRoutePanel secondPanel;
        QuickVendorSettings secondSettings=new QuickVendorSettings();
        RouteDocument secondDocument;
        readonly QuickServiceRoutePanel corpseRoute;QuickVendorSettings corpseSettings=new QuickVendorSettings();
        string CorpsePath {get{return Path.Combine(Path.GetDirectoryName(recordingPath),"quick-corpse-route.json");}}
        public event Action ServiceRecordingChanged;
        public bool RecordingServiceRoute {get{return vendorRoute!=null&&vendorRoute.IsRecording||repairRoute!=null&&repairRoute.IsRecording||corpseRoute!=null&&corpseRoute.IsRecording||secondPanel!=null&&secondPanel.IsRecording;}}
        public QuickRouteEditor()
            :this(null,Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"quick-patrol-recording.json")){}
        public QuickRouteEditor(Func<FarmObservation> reader,string path)
        {
            readCurrent=reader;recordingPath=path;
            Dock=DockStyle.Fill;
            vendorRoute=CreateServicePanel(false);repairRoute=CreateServicePanel(true);
            secondPanel=new QuickServiceRoutePanel(()=>ReadCurrent(true),()=>readCurrent!=null?readCurrent():GrindCli.ReadTelemetry(),ReadEditor,()=>secondSettings.Clone(),s=>{secondSettings=s.Clone();secondPanel.Bind(s);},SaveSecond,UpdateRecordingState,()=>vendorRoute.IsRecording||repairRoute.IsRecording||corpseRoute.IsRecording,readCurrent==null,true);
            corpseRoute=new QuickServiceRoutePanel(()=>ReadCurrent(true),()=>readCurrent!=null?readCurrent():GrindCli.ReadTelemetry(),ReadEditor,()=>corpseSettings.Clone(),s=>{corpseSettings=s.Clone();corpseRoute.Bind(s);},SaveCorpseRoute,UpdateRecordingState,()=>secondPanel.IsRecording||vendorRoute.IsRecording||repairRoute.IsRecording,readCurrent==null,true);
            Controls.Add(tabs);
            skinWithInteract.Enabled=false;SkinningToggle.CheckedChanged+=delegate{skinWithInteract.Enabled=SkinningToggle.Checked;};
            var routeTab=new TabPage("固定巡航点");var settingsTab=new TabPage("本机地图与移动参数");tabs.TabPages.Add(routeTab);tabs.TabPages.Add(settingsTab);
            var skillTab=new TabPage("技能设置");tabs.TabPages.Add(skillTab);var skillPanel=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(10)};skillTab.Controls.Add(skillPanel);skillPanel.AutoScroll=true;combatStyle.Items.AddRange(new object[]{"近战英雄","远程英雄"});combatStyle.SelectedIndex=0;var styleRow=Row();styleRow.AutoSize=true;L(styleRow,"战斗类型");styleRow.Controls.Add(combatStyle);skillPanel.Controls.Add(styleRow);skillPanel.Controls.Add(new Label{AutoSize=true,MaximumSize=new Size(760,0),Text="近战：靠近并确认普攻接触后放技能。远程：选敌后直接按技能行施放，不等待近战命中；不使用盗贼潜行/消失/终结技补2逻辑。"});skillPanel.Controls.Add(hunterMode);
            var auraRow=Row();auraRow.AutoSize=true;auraRow.Controls.Add(aura);L(auraRow,"快捷键（单键）");auraRow.Controls.Add(auraKey);skillPanel.Controls.Add(auraRow);
            skillPanel.Controls.Add(revivePet);skillPanel.Controls.Add(petFirst);var petRow=Row();petRow.AutoSize=true;L(petRow,"循环召唤宠物（单键）");petRow.Controls.Add(summonPetKey);L(petRow,"循环复活宠物（单键）");petRow.Controls.Add(revivePetKey);skillPanel.Controls.Add(petRow);skillPanel.Controls.Add(revivePetWithCommand);revivePetKey.Enabled=!revivePetWithCommand.Checked;revivePetWithCommand.CheckedChanged+=delegate{revivePetKey.Enabled=!revivePetWithCommand.Checked;};skillPanel.Controls.Add(rogueVanish);skillPanel.Controls.Add(attackHostile);
            var excludeRow=Row();excludeRow.AutoSize=true;L(excludeRow,"禁止攻击目标");excludeRow.Controls.Add(forbiddenTargets);skillPanel.Controls.Add(excludeRow);
            skillPanel.Controls.Add(new Label{AutoSize=true,Text="填写完整怪物名称，多个用逗号分隔。留空关闭。不主动攻击名单内的怪物，确认它攻击你或你的宠物时允许反击。"});
            skillPanel.Controls.Add(noChatCombat);skillPanel.Controls.Add(skinWithInteract);var hotkeys=Row();hotkeys.AutoSize=true;L(hotkeys,"开始攻击（单键）");hotkeys.Controls.Add(startAttackKey);L(hotkeys,"选上一个目标（单键）");hotkeys.Controls.Add(lastTargetKey);L(hotkeys,"停止攻击（单键）");hotkeys.Controls.Add(stopAttackKey);skillPanel.Controls.Add(hotkeys);skillPanel.Controls.Add(new Label{AutoSize=true,MaximumSize=new Size(760,0),Text="游戏内准备：开始攻击键绑定 /startattack 宏，停止攻击键绑定 /stopattack 宏；上一个目标键（默认F8）必须绑定游戏的“选中上一个目标”，不是“上一个敌人目标”。只绑定F无法找回已清除的尸体目标。运行时只按键，不输入聊天。选怪Tab、交互拾取F；剥皮可选择F交互或7技能键。宏仅需在游戏宏界面设置一次。"});
            tabs.TabPages.Add(ServiceTab(false));
            var restTab=new TabPage("恢复设置");tabs.TabPages.Add(restTab);var restPanel=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(10)};restTab.Controls.Add(restPanel);var restRow=Row();restRow.AutoSize=true;L(restRow,"脱战血量低于（%）");restRow.Controls.Add(restBelow);L(restRow,"回蓝快捷键（饮水或食物）");restRow.Controls.Add(drinkKey);restPanel.Controls.Add(restRow);
            var manaRow=Row();manaRow.AutoSize=true;L(manaRow,"脱战蓝量低于（%，0关闭）");manaRow.Controls.Add(manaBelow);L(manaRow,"恢复至（%）");manaRow.Controls.Add(manaResume);restPanel.Controls.Add(manaRow);restPanel.Controls.Add(new Label{AutoSize=true,MaximumSize=new Size(780,0),Text="启用宠物恢复时，角色复活等满血，固定E、Q、等待11秒、8雄鹰守护后继续。\n自动吃喝已启用。把食物放在主动作条第12格（=键）。\n低蓝时按回蓝键，达到目标即可继续。若同时触发回血，还需等满血。\n回蓝键支持数字、字母、-、= 或 F1–F11。非蓝量职业不触发。\n吃喝期间受到攻击优先反击，脱战后重新恢复。食物耗尽时原地自然回血；有食物但60秒未恢复会提示重试。"});
            tabs.TabPages.Add(ServiceTab(true));
            var corpseTab=new TabPage("跑尸路线");var corpsePanel=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(10),AutoScroll=true};corpseTab.Controls.Add(corpsePanel);corpsePanel.Controls.Add(new Label{AutoSize=true,MaximumSize=new Size(760,0),Text="在墓地点击开始录制，绕过障碍走到打怪区后点击结束录制即可保存；存活或灵魂状态均可，中途复活不影响录制。\n录制期间不会自动移动。死亡后沿此路线跑尸，不与灵魂医者复活。保存方案会包含本地图的跑尸路线，载入后自动恢复。"});corpsePanel.Controls.Add(new Label{Text="路线一（默认）",AutoSize=true});corpsePanel.Controls.Add(corpseRoute);corpsePanel.Controls.Add(useSecond);corpsePanel.Controls.Add(secondPanel);tabs.TabPages.Add(corpseTab);
            if(File.Exists(CorpsePath)){try{var r=RouteStore.Load(CorpsePath);if(r.RouteType=="corpse_run"){corpseSettings=new QuickVendorSettings{Enabled=true,RouteComplete=true,Points=r.Points,X=r.Points[r.Points.Count-1].X,Y=r.Points[r.Points.Count-1].Y};corpseRoute.Bind(corpseSettings);}}catch(Exception ex){corpsePanel.Controls.Add(new Label{AutoSize=true,Text="旧跑尸路线未载入："+ex.Message});}}
            for(int i=0;i<5;i++){var row=Row();row.AutoSize=true;L(row,"技能行"+(i+1)+"（按键顺序）");row.Controls.Add(i==0?openingKeys:extraSkillRows[i-1]);skillPanel.Controls.Add(row);}
            var sk2=Row();sk2.AutoSize=true;L(sk2,"技能间隔下限（秒）");sk2.Controls.Add(skillSeconds);L(sk2,"上限（秒）");sk2.Controls.Add(skillSecondsMax);skillPanel.Controls.Add(sk2);
            skillPanel.Controls.Add(new Label{AutoSize=true,Text="每只新怪随机选择一条非空行，本次战斗循环执行该行；日志显示行号。\n支持0–9、-、=；至少填写一行。终结技4/5失败仍先补2。"});
            var variationTab=new TabPage("随机路线与休息");var variationPanel=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(10),AutoScroll=true};variationTab.Controls.Add(variationPanel);tabs.TabPages.Add(variationTab);variationPanel.Controls.Add(randomRoutes);var variationRow=Row();variationRow.AutoSize=true;L(variationRow,"路线最大偏移（坐标点）");variationRow.Controls.Add(routeVariation);variationPanel.Controls.Add(variationRow);variationPanel.Controls.Add(timedBreaks);var breakRow=Row();breakRow.AutoSize=true;L(breakRow,"在线时长（小时）");breakRow.Controls.Add(onlineHoursMin);L(breakRow,"至");breakRow.Controls.Add(onlineHoursMax);L(breakRow,"离线休息（小时）");breakRow.Controls.Add(offlineHoursMin);L(breakRow,"至");breakRow.Controls.Add(offlineHoursMax);variationPanel.Controls.Add(breakRow);variationPanel.Controls.Add(new Label{AutoSize=true,MaximumSize=new Size(760,0),Text="定时休息：在线与离线时长都在各自范围内随机抽取，每轮重新抽；在线时长包含售卖、修理和跑尸。确认角色菜单后才开始离线计时。在线范围 0.01–24 小时、离线 0.01–24 小时。\n需要Windows文字识别组件；无法确认菜单时等待并记录，不盲目回车。停止/F12取消自动运行。"});variationPanel.Controls.Add(stayOffline);variationPanel.Controls.Add(clockExitEnabled);var clockRow=Row();clockRow.AutoSize=true;L(clockRow,"退出时间范围（本地24小时制）");clockRow.Controls.Add(clockExitFrom);L(clockRow,"至");clockRow.Controls.Add(clockExitTo);variationPanel.Controls.Add(clockRow);variationPanel.Controls.Add(new Label{AutoSize=true,MaximumSize=new Size(760,0),Text="定时退出：手动开始时在本机时间范围内抽取一次并记录日期时分秒；已过当日范围则安排次日，跨午夜有效。自动重试沿用计划；运行中改设置需重新开始。到点取消当前任务并释放按键，ESC菜单双帧识别后点击“退出游戏”，等待游戏自行结束；不强杀进程、不自动上线。停止/F12取消计划。"});variationPanel.Controls.Add(B("生成并保存随机路线",ExportVariants));variationPanel.Controls.Add(new Label{AutoSize=true,MaximumSize=new Size(760,0),Text="原路线保留；变体保留起终点和原转角，仅在路段内添加邻近点。附近坐标仍需实测通行性。\n巡航顺序由固定巡航点页设置；NPC返程沿去程路线逐点倒序走；跑尸每次选择。"});

            var root=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=4,ColumnCount=1};root.RowStyles.Add(new RowStyle(SizeType.Absolute,34));root.RowStyles.Add(new RowStyle(SizeType.Absolute,35));root.RowStyles.Add(new RowStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.Absolute,32));routeTab.Controls.Add(root);
            var names=Row();root.Controls.Add(names,0,0);L(names,"名称");names.Controls.Add(routeName);L(names,"允许偏离（坐标点）");names.Controls.Add(corridor);L(names,"到点误差");names.Controls.Add(tolerance);
            L(names,"巡航模式");patrolMode.Items.AddRange(new object[]{"随机选点","按顺序循环"});patrolMode.SelectedIndex=0;names.Controls.Add(patrolMode);
            patrolMode.SelectedIndexChanged+=delegate{Preview();};
            var buttons=Row();root.Controls.Add(buttons,0,1);buttons.AutoScroll=true;buttons.WrapContents=false;buttons.Controls.Add(B("新建巡航路线",NewRoute));buttons.Controls.Add(B("已有巡航路线",LoadSavedRoute));buttons.Controls.Add(B("保存当前巡航点",CapturePoint));buttons.Controls.Add(B("闭合到起点",CloseLoop));buttons.Controls.Add(B("删除所选点",Delete));buttons.Controls.Add(B("载入方案",LoadPlanFile));buttons.Controls.Add(B("保存方案",Save));
            var center=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=1,ColumnCount=2};center.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,48));center.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,52));root.Controls.Add(center,0,2);
            grid.Dock=DockStyle.Fill;grid.RowHeadersVisible=false;grid.AllowUserToAddRows=true;grid.AllowUserToDeleteRows=true;grid.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;grid.BackgroundColor=Color.White;
            grid.Columns.Add("Point","点");grid.Columns[0].ReadOnly=true;grid.Columns[0].FillWeight=40;grid.Columns.Add("X","X（0–100）");grid.Columns.Add("Y","Y（0–100）");center.Controls.Add(grid,0,0);center.Controls.Add(canvas,1,0);
            info.Text="手填坐标或逐点追加；例如A→B→C→D→A。路点之间请沿可通行道路设置。";root.Controls.Add(info,0,3);
            var settings=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(8)};settingsTab.Controls.Add(settings);
            var map=Row();map.AutoSize=true;L(map,"地图ID");map.Controls.Add(mapId);L(map,"模式");map.Controls.Add(mode);L(map,"区域");map.Controls.Add(zone);map.Controls.Add(B("读取当前地图",ReadMap));settings.Controls.Add(map);
            var first=Row();first.AutoSize=true;L(first,"横纵比");first.Controls.Add(axis);L(first,"朝向方向");sign.Items.AddRange(new object[]{"-1","+1"});sign.SelectedIndex=0;first.Controls.Add(sign);L(first,"朝向偏移");first.Controls.Add(offset);settings.Controls.Add(first);
            var second=Row();second.AutoSize=true;L(second,"转速 rad/s");second.Controls.Add(turn);L(second,"移动速度");second.Controls.Add(speed);second.Controls.Add(B("导入标定",ImportCalibration));settings.Controls.Add(second);settings.Controls.Add(confirmed);
            var combat=Row();combat.AutoSize=true;L(combat,"离线追怪范围（坐标点）");combat.Controls.Add(chase);settings.Controls.Add(combat);
            settings.Controls.Add(new Label{AutoSize=true,MaximumSize=new Size(800,0),Text="坐标使用地图显示的0–100。新电脑需核对插件、地图、方向键与移动参数。\n随机模式按两近一远选点。顺序模式沿录制顺序循环，末点回到起点，请确保闭合路段可通行。发现附近黄名怪可离开路线接近、击杀，之后返回巡航。\n主动接近最多12秒且受追怪范围限制。受到攻击优先还击，脱战后再恢复、返回巡航；路段间请避开障碍。"});
            grid.CellEndEdit+=delegate{Preview();};grid.RowsRemoved+=delegate{Preview();};corridor.ValueChanged+=delegate{Preview();};tolerance.ValueChanged+=delegate{Preview();};
            foreach(var number in new[]{axis,offset,turn,speed,mode})number.ValueChanged+=delegate{confirmed.Checked=false;Preview();};sign.SelectedIndexChanged+=delegate{confirmed.Checked=false;};mapId.TextChanged+=delegate{confirmed.Checked=false;};zone.TextChanged+=delegate{confirmed.Checked=false;};
        }
        static NumericUpDown N(decimal min,decimal max,decimal value,int digits){return new NumericUpDown{Minimum=min,Maximum=max,Value=value,DecimalPlaces=digits,Increment=digits>2?.0001m:digits==0?1:.01m,Width=90};}
        static decimal Clamp(NumericUpDown control,decimal value){return value<control.Minimum?control.Minimum:value>control.Maximum?control.Maximum:value;}
        static FlowLayoutPanel Row(){return new FlowLayoutPanel{AutoSize=false,Height=32,Dock=DockStyle.Top,WrapContents=false};}
        static void L(Control parent,string s){parent.Controls.Add(new Label{Text=s,AutoSize=true,Margin=new Padding(5,7,3,0)});}
        static Button B(string s,Action run){var b=new Button{Text=s,AutoSize=true,Margin=new Padding(2)};b.Click+=delegate{try{run();}catch(Exception e){MessageBox.Show(e.Message,"未执行",MessageBoxButtons.OK,MessageBoxIcon.Information);}};return b;}
        QuickVendorSettings ServiceSettings(bool repair)
        {var s=new QuickVendorSettings{Enabled=(repair?repairEnabled:vendorEnabled).Checked,X=(double)(repair?repairX:vendorX).Value/100,Y=(double)(repair?repairY:vendorY).Value/100,Name=(repair?repairName:vendorName).Text.Trim()};(repair?repairRoute:vendorRoute).ApplyTo(s);return s;}
        void ApplyService(bool repair,QuickVendorSettings s)
        {(repair?repairEnabled:vendorEnabled).Checked=s.Enabled;(repair?repairX:vendorX).Value=(decimal)s.X*100;(repair?repairY:vendorY).Value=(decimal)s.Y*100;(repair?repairName:vendorName).Text=s.Name;(repair?repairRoute:vendorRoute).Bind(s);}
        QuickServiceRoutePanel CreateServicePanel(bool repair)
        {return new QuickServiceRoutePanel(Current,()=>readCurrent!=null?readCurrent():GrindCli.ReadTelemetry(),ReadEditor,()=>ServiceSettings(repair),s=>{ApplyService(repair,s);if(s.RouteComplete)ApplyService(!repair,s.Clone());},()=>{QuickRoutePlan.SaveRecording(recordingPath,ReadEditor());AutoExport();},UpdateRecordingState,()=>repair?vendorRoute!=null&&vendorRoute.IsRecording:repairRoute!=null&&repairRoute.IsRecording,readCurrent==null);}
        void UpdateRecordingState()
        {
            bool active=RecordingServiceRoute;foreach(TabPage page in tabs.TabPages)page.Enabled=!active||page.Text=="自动售卖"&&vendorRoute.IsRecording||page.Text=="自动修理"&&repairRoute.IsRecording||page.Text=="跑尸路线"&&(corpseRoute.IsRecording||secondPanel.IsRecording);useSecond.Enabled=!active;
            vendorEnabled.Enabled=repairEnabled.Enabled=!active;
            if(!active){Preview();AutoExport();}if(ServiceRecordingChanged!=null)ServiceRecordingChanged();
        }
        TabPage ServiceTab(bool repair)
        {
            var page=new TabPage(repair?"自动修理":"自动售卖");var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(8)};page.Controls.Add(panel);panel.Controls.Add(repair?repairEnabled:vendorEnabled);
            var row=Row();row.AutoSize=true;L(row,"NPC终点X");var x=repair?repairX:vendorX;var y=repair?repairY:vendorY;x.Enabled=y.Enabled=false;row.Controls.Add(x);L(row,"Y");row.Controls.Add(y);L(row,"NPC名称（可选）");row.Controls.Add(repair?repairName:vendorName);panel.Controls.Add(row);panel.Controls.Add(repair?repairRoute:vendorRoute);
            panel.Controls.Add(new Label{AutoSize=true,MaximumSize=new Size(760,0),Text="售卖和维修共用NPC路线，录制一次即可，结束时自动同步两页。\n可从当前地图任意位置开始，绕过障碍走到NPC旁结束。包满后先前往录制起点，再沿整条路线去NPC。\n到NPC旁按F打开商店，等待客户端自动售卖和修理完成，沿原路返回。"+(repair?"\n任一装备耐久≤15%即触发修理，确认耐久恢复满。":"\n包满脱战后触发售卖，仍需客户端已有自动清包功能，以实际空位增加确认。")});return page;
        }
        public void EnableAutoVendor(){vendorEnabled.Checked=true;}
        public void EnableAutoRepair(){repairEnabled.Checked=true;}
        public QuickRoutePlan ReadPlan(bool live)
        {if(RecordingServiceRoute)throw new InvalidOperationException("请先结束NPC路线录制，再开始打怪或执行售卖修理。");if(useSecond.Checked&&(secondDocument==null||!File.Exists(CorpsePath)))throw new InvalidOperationException("请先录制两条跑尸路线或取消勾选。");var p=ReadEditor();p.Validate(live);return p;}
        QuickRoutePlan ReadEditor()
        {
            grid.EndEdit();uint id;if(!UInt32.TryParse(mapId.Text,out id)||id==0)throw new FormatException("请先读取或输入地图ID。");
            var r=new RouteDocument{RouteId="manual-farm",Name=routeName.Text.Trim(),RouteType="farm",Loop=true,MapId=id,MapMode=(int)mode.Value,Zone=zone.Text.Trim()};
            foreach(DataGridViewRow row in grid.Rows)
            {
                if(row.IsNewRow)continue;double x,y;
                if(!Double.TryParse(Convert.ToString(row.Cells[1].Value),NumberStyles.Float,CultureInfo.InvariantCulture,out x)||!Double.TryParse(Convert.ToString(row.Cells[2].Value),NumberStyles.Float,CultureInfo.InvariantCulture,out y)||!NavigationMath.InRange(x,0,100)||!NavigationMath.InRange(y,0,100))throw new FormatException("第"+(row.Index+1)+"点必须输入0–100的X、Y坐标。");
                r.Points.Add(new Waypoint{X=x/100,Y=y/100,Tolerance=(double)tolerance.Value/100});
            }
            var p=new QuickRoutePlan{SkillRows=new[]{openingKeys.Text,extraSkillRows[0].Text,extraSkillRows[1].Text,extraSkillRows[2].Text,extraSkillRows[3].Text},OrderedPatrol=patrolMode.SelectedIndex==1,RandomRoutes=randomRoutes.Checked,TimedBreaks=timedBreaks.Checked,StayOfflineAfterLogout=stayOffline.Checked,RouteVariation=(double)routeVariation.Value/100,RandomRouteSeed=variationSeed,MaintainTrueshot=aura.Checked,TrueshotKey=auraKey.Text.Trim(),HunterMode=hunterMode.Checked,SecondCorpseRoute=secondDocument,UseSecondCorpse=useSecond.Checked&&secondDocument!=null,PetFirst=petFirst.Checked,RevivePetAfterDeath=revivePet.Checked,RevivePetWithCommand=revivePetWithCommand.Checked,RevivePetKey=revivePetKey.Text.Trim(),SummonPetKey=summonPetKey.Text.Trim(),UseRogueVanish=rogueVanish.Checked,RangedCombat=combatStyle.SelectedIndex==1,AttackHostile=attackHostile.Checked,ForbiddenTargets=forbiddenTargets.Text.Trim(),NoChatCombat=noChatCombat.Checked,SkinningEnabled=SkinningToggle.Checked,SkinWithInteract=skinWithInteract.Checked,StartAttackKey=startAttackKey.Text.Trim(),LastTargetKey=lastTargetKey.Text.Trim(),StopAttackKey=stopAttackKey.Text.Trim(),Route=r,CorridorWidth=(double)corridor.Value/100,CombatRadius=(double)chase.Value/100,OpeningKeys=QuickCombat.CleanKeys(openingKeys.Text,true),LoopKeys=QuickCombat.CleanKeys(loopKeys.Text,false),SkillIntervalMs=(int)(skillSeconds.Value*1000),SkillIntervalMaxMs=(int)(skillSecondsMax.Value*1000),OnlineHoursMin=(double)onlineHoursMin.Value,OnlineHoursMax=(double)onlineHoursMax.Value,OfflineHoursMin=(double)offlineHoursMin.Value,OfflineHoursMax=(double)offlineHoursMax.Value,ClockExitEnabled=clockExitEnabled.Checked,ClockExitFrom=clockExitFrom.Text.Trim(),ClockExitTo=clockExitTo.Text.Trim(),ManaBelowPercent=(int)manaBelow.Value,ManaResumePercent=(int)manaResume.Value,RestBelowPercent=(int)restBelow.Value,DrinkKey=drinkKey.Text,Calibration=new NavigationCalibration{MapId=id,MapMode=r.MapMode,Zone=r.Zone,AxisScale=(double)axis.Value,FacingSign=sign.SelectedIndex==0?-1:1,FacingOffset=(double)offset.Value,TurnRadiansPerSecond=(double)turn.Value,ForwardUnitsPerSecond=(double)speed.Value,Confirmed=confirmed.Checked}};
            p.Vendor=ServiceSettings(false);p.Repair=ServiceSettings(true);
            if(p.Vendor.RouteComplete&&!p.Repair.RouteComplete){p.Repair=p.Vendor.Clone();}
            else if(p.Repair.RouteComplete&&!p.Vendor.RouteComplete){p.Vendor=p.Repair.Clone();}
            return p;
        }
        public void Bind(QuickRoutePlan p)
        {
            if(RecordingServiceRoute)throw new InvalidOperationException("请先结束录制，再载入其他方案。");
            vendorRoute.Bind(p.Vendor);repairRoute.Bind(p.Repair);
            routeName.Text=p.Route.Name;mapId.Text=p.Route.MapId.ToString();mode.Value=p.Route.MapMode;zone.Text=p.Route.Zone;
            corridor.Value=(decimal)p.CorridorWidth*100;if(p.Route.Points.Count>0)tolerance.Value=(decimal)p.Route.Points[0].Tolerance*100;
            chase.Value=(decimal)p.CombatRadius*100;
            openingKeys.Text=p.SkillRows==null?(String.IsNullOrWhiteSpace(p.OpeningKeys)?p.LoopKeys:p.OpeningKeys):p.SkillRows[0];for(int i=0;i<4;i++)extraSkillRows[i].Text=p.SkillRows==null?"":p.SkillRows[i+1];patrolMode.SelectedIndex=p.OrderedPatrol?1:0;randomRoutes.Checked=p.RandomRoutes;timedBreaks.Checked=p.TimedBreaks;stayOffline.Checked=p.StayOfflineAfterLogout;routeVariation.Value=(decimal)p.RouteVariation*100;variationSeed=p.RandomRouteSeed;loopKeys.Text=p.LoopKeys;skillSeconds.Value=(decimal)p.SkillIntervalMs/1000;skillSecondsMax.Value=(decimal)p.SkillIntervalMaxEffective/1000;
            onlineHoursMin.Value=Clamp(onlineHoursMin,(decimal)p.OnlineHoursMin);onlineHoursMax.Value=Clamp(onlineHoursMax,(decimal)p.OnlineHoursMax);offlineHoursMin.Value=Clamp(offlineHoursMin,(decimal)p.OfflineHoursMin);offlineHoursMax.Value=Clamp(offlineHoursMax,(decimal)p.OfflineHoursMax);clockExitEnabled.Checked=p.ClockExitEnabled;clockExitFrom.Text=p.ClockExitFrom;clockExitTo.Text=p.ClockExitTo;
            manaBelow.Value=p.ManaBelowPercent;manaResume.Value=p.ManaResumePercent;restBelow.Value=p.RestBelowPercent;drinkKey.Text=p.DrinkKey;
            combatStyle.SelectedIndex=p.RangedCombat?1:0;aura.Checked=p.MaintainTrueshot;auraKey.Text=p.TrueshotKey??"";hunterMode.Checked=p.HunterMode;BindSecond(p);petFirst.Checked=p.PetFirst;revivePet.Checked=p.RevivePetAfterDeath;revivePetWithCommand.Checked=p.RevivePetWithCommand;revivePetKey.Text=p.RevivePetKey;summonPetKey.Text=p.SummonPetKey;rogueVanish.Checked=p.UseRogueVanish;attackHostile.Checked=p.AttackHostile;forbiddenTargets.Text=p.ForbiddenTargets??"";noChatCombat.Checked=p.NoChatCombat;SkinningToggle.Checked=p.SkinningEnabled;skinWithInteract.Checked=p.SkinWithInteract;startAttackKey.Text=p.StartAttackKey;lastTargetKey.Text=p.LastTargetKey;stopAttackKey.Text=p.StopAttackKey;
            vendorEnabled.Checked=p.Vendor.Enabled;vendorX.Value=(decimal)p.Vendor.X*100;vendorY.Value=(decimal)p.Vendor.Y*100;vendorName.Text=p.Vendor.Name;
            repairEnabled.Checked=p.Repair.Enabled;repairX.Value=(decimal)p.Repair.X*100;repairY.Value=(decimal)p.Repair.Y*100;repairName.Text=p.Repair.Name;
            axis.Value=(decimal)p.Calibration.AxisScale;offset.Value=(decimal)p.Calibration.FacingOffset;turn.Value=(decimal)p.Calibration.TurnRadiansPerSecond;speed.Value=(decimal)p.Calibration.ForwardUnitsPerSecond;sign.SelectedIndex=p.Calibration.FacingSign==-1?0:1;
            grid.Rows.Clear();foreach(var point in p.Route.Points)grid.Rows.Add("",(point.X*100).ToString("F3",CultureInfo.InvariantCulture),(point.Y*100).ToString("F3",CultureInfo.InvariantCulture));confirmed.Checked=false;Preview();
        }
        void ExportAvailable(QuickRoutePlan p)
        {
            if(!p.RandomRoutes)return;string dir=Path.Combine(Path.GetDirectoryName(recordingPath),"random-routes");
            if(p.Route.Points.Count>2){var a=p.Route.Points[0];var z=p.Route.Points[p.Route.Points.Count-1];if(a.X==z.X&&a.Y==z.Y)QuickRouteVariants.Export(dir,"patrol",QuickRouteVariants.For(p,p.Route,20));}
            var service=p.Vendor.RouteComplete?p.Vendor:p.Repair;if(service.RouteComplete)QuickRouteVariants.Export(dir,"npc",QuickRouteVariants.For(p,QuickRouteVariants.Service(p,service),10));
            if(File.Exists(CorpsePath)){var r=RouteStore.Load(CorpsePath);if(MapIdentity.Matches(r.MapId,r.MapMode,r.Zone,p.Route.MapId,p.Route.MapMode,p.Route.Zone))QuickRouteVariants.Export(dir,"corpse",QuickRouteVariants.For(p,r,5));}
            info.Text="随机路线已保存到："+dir;
        }
        void ExportVariants(){var p=ReadPlan(false);p.RandomRoutes=true;ExportAvailable(p);}
        void AutoExport(){if(RecordingServiceRoute)return;try{ExportAvailable(ReadEditor());}catch(Exception ex){info.Text="原路线已保存；随机路线生成失败："+ex.Message;}}

        void Preview()
        {
            int count=0;foreach(DataGridViewRow row in grid.Rows)if(!row.IsNewRow)row.Cells[0].Value=count<26?((char)('A'+count++)).ToString():"P"+(++count);
            try{var p=ReadPlan(false);grid.Rows[grid.Rows.Count-2].Cells[0].Value="A";canvas.Route=p.Route;canvas.AxisScale=p.Calibration.AxisScale;info.Text="已配置"+(p.Route.Points.Count-1)+"个巡航点并回到A；"+(p.OrderedPatrol?"按录制顺序循环，请确保末点到A可通行。":"随机选目的地，沿录制路线逐点行走。");}catch{canvas.Route=null;info.Text="手填0–100坐标，至少两个不同点；最后一个点回到A。";}canvas.Invalidate();
        }
        void BindSecond(QuickRoutePlan p)
        {
            secondDocument=p.SecondCorpseRoute;
            useSecond.Checked=p.UseSecondCorpse;
            secondSettings=new QuickVendorSettings();
            if(secondDocument!=null){
                var points=secondDocument.Clone().Points;var end=points[points.Count-1];
                secondSettings=new QuickVendorSettings{Enabled=true,RouteComplete=true,Points=points,X=end.X,Y=end.Y};
            }
            secondPanel.Bind(secondSettings);
        }
        void SaveSecond()
        {
            if(!secondSettings.RouteComplete)return;
            var p=ReadEditor();
            var doc=new RouteDocument{RouteId="recorded-ghost",Name="墓地二到打怪区",RouteType="corpse_run",MapId=p.Route.MapId,MapMode=p.Route.MapMode,Zone=p.Route.Zone};
            foreach(var point in secondSettings.Points)doc.Points.Add(point.Clone());
            doc.Validate();p.SecondCorpseRoute=doc;p.UseSecondCorpse=useSecond.Checked;
            QuickRoutePlan.SaveRecording(recordingPath,p);
            secondDocument=doc;
        }
        void SaveCorpseRoute(){if(!corpseSettings.RouteComplete)return;var p=ReadEditor();var r=new RouteDocument{RouteId="recorded-ghost",Name="墓地到打怪区",RouteType="corpse_run",MapId=p.Route.MapId,MapMode=p.Route.MapMode,Zone=p.Route.Zone};foreach(var w in corpseSettings.Points)r.Points.Add(w.Clone());RouteStore.Save(CorpsePath,r);AutoExport();}
        FarmObservation Current(){return ReadCurrent(false);}
        FarmObservation ReadCurrent(bool ghost)
        {
            FarmObservation o;
            if(readCurrent!=null)o=readCurrent();
            else
            {
                var form=FindForm();bool visible=form!=null&&form.Visible;
                try{if(visible)form.Hide();GrindCli.FocusGameWindow();o=GrindCli.ReadRecordingPoint();}
                finally{if(visible&&!form.IsDisposed){form.Show();form.Activate();}}
            }
            if(o==null||!o.Fresh||!o.KnownCore||o.ReadFailures!=0||(ghost?o.PlayerDead&&!o.PlayerGhost:o.PlayerDead||o.PlayerGhost)||o.InCombat||!NavigationMath.InRange(o.X,0,1)||!NavigationMath.InRange(o.Y,0,1))throw new InvalidOperationException(ghost?"请在存活或灵魂状态、脱战时录制跑尸路线。":"未读到新鲜、存活且脱战的角色坐标，未保存巡航点。");return o;
        }
        void ReadMap(){var o=Current();if(grid.Rows.Count>1&&mapId.Text!=""&&(mapId.Text!=o.MapId.ToString()||(int)mode.Value!=o.MapMode||(o.MapMode==3&&zone.Text!=o.Zone)))throw new InvalidOperationException("当前地图与已有路点不同，请先另存或清空原路点。");mapId.Text=o.MapId.ToString();mode.Value=o.MapMode;zone.Text=o.Zone;}
        void NewRoute()
        {
            if(RecordingServiceRoute)throw new InvalidOperationException("请先结束当前路线录制。");
            var o=Current();QuickRoutePlan p;string archived="";
            if(grid.Rows.Count>1)
            {
                p=ReadEditor();string directory=Path.Combine(Path.GetDirectoryName(recordingPath),"patrol-routes");Directory.CreateDirectory(directory);
                archived=Path.Combine(directory,"巡航-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,6)+".json");
                QuickRoutePlan.SaveRecording(archived,p);
            }
            else p=new QuickRoutePlan{RandomRoutes=true,TimedBreaks=true};
            bool sameMap=p.MapMatches(o);
            p.Route=new RouteDocument{RouteId="manual-farm",Name="新巡航路线 "+DateTime.Now.ToString("MM-dd HH:mm"),RouteType="farm",Loop=true,MapId=o.MapId,MapMode=o.MapMode,Zone=o.Zone};
            p.Calibration.MapId=o.MapId;p.Calibration.MapMode=o.MapMode;p.Calibration.Zone=o.Zone;p.Calibration.Confirmed=false;
            if(!sameMap){p.SecondCorpseRoute=null;p.UseSecondCorpse=false;p.Vendor=new QuickVendorSettings();p.Repair=new QuickVendorSettings();}
            p.Route.Points.Add(new Waypoint{X=Math.Round(o.X*100,3)/100,Y=Math.Round(o.Y*100,3)/100,Tolerance=(double)tolerance.Value/100});
            QuickRoutePlan.SaveRecording(recordingPath,p);Bind(p);
            info.Text="已新建路线并保存当前位置为A。继续走到B、C保存，最后闭合到起点。"+(archived.Length>0?"旧路线已保留，可点“已有巡航路线”切换。":"");
        }
        void CapturePoint()
        {
            var o=Current();if(mapId.Text==""){mapId.Text=o.MapId.ToString();mode.Value=o.MapMode;zone.Text=o.Zone;}if(mapId.Text!=o.MapId.ToString()||(int)mode.Value!=o.MapMode||(o.MapMode==3&&zone.Text!=o.Zone))throw new InvalidOperationException("当前地图与方案不同，不能混录。");
            var p=ReadEditor();if(p.Route.Points.Count>2){var a=p.Route.Points[0];var z=p.Route.Points[p.Route.Points.Count-1];if(a.X==z.X&&a.Y==z.Y)p.Route.Points.RemoveAt(p.Route.Points.Count-1);}
            p.Route.Points.Add(new Waypoint{X=Math.Round(o.X*100,3)/100,Y=Math.Round(o.Y*100,3)/100,Tolerance=(double)tolerance.Value/100});
            QuickRoutePlan.SaveRecording(recordingPath,p);bool wasConfirmed=confirmed.Checked;Bind(p);confirmed.Checked=wasConfirmed;info.Text="已保存巡航点"+grid.Rows[grid.Rows.Count-2].Cells[0].Value+"；走到下一处后再次点击。草稿已写入本机。";
        }
        void CloseLoop(){grid.EndEdit();if(grid.Rows.Count<3)throw new InvalidOperationException("请先输入至少两个不同点。");var a=grid.Rows[0];var b=grid.Rows[grid.Rows.Count-2];if(Convert.ToString(a.Cells[1].Value)!=Convert.ToString(b.Cells[1].Value)||Convert.ToString(a.Cells[2].Value)!=Convert.ToString(b.Cells[2].Value))grid.Rows.Add("A",a.Cells[1].Value,a.Cells[2].Value);var p=ReadPlan(false);QuickRoutePlan.SaveRecording(recordingPath,p);Preview();AutoExport();}
        void Delete()
        {
            var rows=new System.Collections.Generic.List<DataGridViewRow>();
            foreach(DataGridViewRow r in grid.SelectedRows)if(!r.IsNewRow&&!rows.Contains(r))rows.Add(r);
            foreach(DataGridViewCell c in grid.SelectedCells)if(c.OwningRow!=null&&!c.OwningRow.IsNewRow&&!rows.Contains(c.OwningRow))rows.Add(c.OwningRow);
            if(rows.Count==0)throw new InvalidOperationException("请先点击表格中要删除的点，再点“删除所选点”。");
            foreach(var r in rows)grid.Rows.Remove(r);
            QuickRoutePlan.SaveRecording(recordingPath,ReadEditor());Preview();
        }
        public void ImportPlan(string path)
        {
            if(RecordingServiceRoute)throw new InvalidOperationException("请先结束或取消录制。");
            var p=QuickRoutePlan.Import(path);
            var c=p.CorpseRoute;
            p.CorpseRoute=null;
            Bind(p);
            if(c!=null){
                if(File.Exists(CorpsePath))File.Copy(CorpsePath,CorpsePath+".bak",true);
                RouteStore.Save(CorpsePath,c);
                var end=c.Points[c.Points.Count-1];
                corpseSettings=new QuickVendorSettings{Enabled=true,RouteComplete=true,Points=c.Points,X=end.X,Y=end.Y};
                corpseRoute.Bind(corpseSettings);
            }
            QuickRoutePlan.SaveRecording(recordingPath,p);
            info.Text=p.SecondCorpseRoute!=null&&c!=null?"已载入两条跑尸路线，分别为 "+c.Points.Count+" 和 "+p.SecondCorpseRoute.Points.Count+" 点。":c==null?"已载入方案。文件不含跑尸路线，本机跑尸文件未更改。":"已载入方案，包含跑尸路线 "+c.Points.Count+" 点。";
        }
        void LoadSavedRoute(){string directory=Path.Combine(Path.GetDirectoryName(recordingPath),"patrol-routes");Directory.CreateDirectory(directory);using(var d=new OpenFileDialog{Filter="已保存巡航路线|*.json",InitialDirectory=directory})if(d.ShowDialog()==DialogResult.OK){ImportPlan(d.FileName);}}
        void LoadPlanFile(){using(var d=new OpenFileDialog{Filter="巡航方案、旧路线或录点草稿|*.json"})if(d.ShowDialog()==DialogResult.OK){ImportPlan(d.FileName);}}
        void Save(){var p=ReadPlan(false);using(var d=new SaveFileDialog{Filter="巡航方案|*.json",FileName="我的完整巡航方案.json"})if(d.ShowDialog()==DialogResult.OK){int n=QuickRoutePlan.SavePortable(d.FileName,p,CorpsePath);AutoExport();info.Text=p.SecondCorpseRoute!=null&&n>0?"已保存两条跑尸路线，分别为 "+n+" 和 "+p.SecondCorpseRoute.Points.Count+" 点。":n==0?"已保存方案，当前没有跑尸路线。":"已保存单文件方案，包含跑尸路线 "+n+" 点。";}}
        void ImportRoute(){LoadPlanFile();}
        void ImportCalibration(){using(var d=new OpenFileDialog{Filter="地图标定|*.json"})if(d.ShowDialog()==DialogResult.OK){if(new FileInfo(d.FileName).Length>65536)throw new FormatException("标定文件过大。");var c=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<NavigationCalibration>(File.ReadAllText(d.FileName));c.Validate();var p=ReadPlan(false);if(!MapIdentity.Matches(c.MapId,c.MapMode,c.Zone,p.Route.MapId,p.Route.MapMode,p.Route.Zone))throw new FormatException("标定与路线地图不同。");p.Calibration=c;Bind(p);}}
    }
}
