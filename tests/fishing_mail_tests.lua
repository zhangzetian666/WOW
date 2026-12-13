-- Isolated actual Lua 5.1 read-only mail packet tests, no game actions.
local function frame(name,x,y,w,h)
    local f={children={},shown=true,name=name,x=x or 0,y=y or 0,w=w or 100,h=h or 30}
    function f:IsShown()return self.shown end
    function f:GetRect()return self.x,self.y,self.w,self.h end
    function f:GetEffectiveScale()return 1 end
    function f:GetWidth()return self.w end
    function f:GetHeight()return self.h end
    function f:GetChildren()return unpack(self.children)end
    function f:GetName()return self.name end
    function f:GetText()return self.text end
    function f:GetID()return self.id end
    function f:GetParent()return self.parent end
    function f:GetObjectType()return "Button"end
    function f:RegisterEvent(e)end
    function f:SetScript(k,v)self[k]=v end
    return f
end
local e=setmetatable({},{__index=_G});e._G=e
local event
e.CreateFrame=function()event=frame();return event end
e.UIParent=frame("UIParent",0,0,1920,1080)
e.MailFrame=frame("MailFrame");e.SendMailFrame=frame("SendMailFrame")
e.MailFrameTab1=frame("InboxTab");e.MailFrameTab2=frame("SendTab")
e.SendMailNameEditBox=frame("Name",200,700);e.SendMailNameEditBox.text="收件测试"
e.SendMailMailButton=frame("Send",200,200);e.MailFrameCloseButton=frame("Close")
local open=frame("Open",100,300);open.text="全部打开";e.MailFrame.children={open}
local bag=frame("Pig_Bag",1000,200);local item=frame("Item",1010,400,36,36);item.id=1;item.icon={};item.parent=bag
function bag:GetBagID()return 0 end
bag.children={item};e.UIParent.children={bag}
local now=0;e.GetTime=function()return now end
local attached=0;e.GetSendMailItem=function(i)if i<=attached then return "鱼",6289,123,20,1 end end
e.GetSendMailMoney=function()return 0 end;e.GetSendMailCOD=function()return 0 end
e.GetInboxNumItems=function()return 0 end;e.GetInboxHeaderInfo=function()return nil,nil,nil,nil,0,0 end
e.GameTooltip={IsShown=function()return true end,GetItem=function()return "鱼","|Hitem:6289|h[鱼]|h"end}
e.GetCurrentKeyBoardFocus=function()return e.SendMailNameEditBox end
local bound=false;local quest=false;local second=false;local empty=false;local quantity=20
e.C_Container={GetContainerNumSlots=function(b)return b==0 and 2 or 0 end,GetContainerItemInfo=function(b,s)if not empty and (s==1 or second) then return {itemID=6289,stackCount=quantity,isLocked=false,isBound=bound,hyperlink="|Hitem:6289|h[鱼]|h"}end end,GetContainerItemQuestInfo=function()return {isQuestItem=quest,questID=0}end}
e.WoWProbe={operationsState={revision=7},HashUTF8=function(s)if type(s)~="string" or #s==0 then return nil end;local h=5381;for i=1,#s do h=(h*33+s:byte(i))%4294967296 end;return h==0 and 1 or h end}
local chunk=assert(loadfile("addon/WoWProbe/FishingMail.lua"));setfenv(chunk,e);chunk()
local core={0,0,0,0,42,0};local function packet()return e.WoWProbe.BuildFishingMailPacket(core)end
local function word(p,i)return p[i+1]+256*p[i+2]end
local function dw(p,i)return word(p,i)+65536*word(p,i+2)end
local passed=0;local function check(value,label)assert(value,label);passed=passed+1 end
local p=packet();check(p[7]==3,"send view");check(word(p,26)==1 and word(p,28)==1,"paging");check(dw(p,34)==6289 and word(p,38)==20,"identity");check(p[43]==1 and p[44]==1,"safe item geometry");check(dw(p,104)==6289 and p[109]==1,"hover and focus");check(word(p,88)>0,"bottom open-all button")
attached=12;p=packet();check(p[8]==12 and dw(p,120)==6289*20*12,"12 attachments use fourth API return count")
event.OnEvent(event,"MAIL_SEND_SUCCESS");event.OnEvent(event,"MAIL_FAILED");p=packet();check(dw(p,8)==1 and dw(p,12)==1,"send event confirmations")
bound=true;check(packet()[43]==2,"bound excluded");bound=false;quest=true;check(packet()[43]==2,"quest excluded");quest=false
empty=true;now=.51;p=packet();check(word(p,26)==1 and dw(p,34)==0,"empty inventory sentinel readable");empty=false;now=0
e.MailFrame.shown=false;p=packet();check(p[7]==0 and word(p,26)==0,"closed mailbox avoids inventory scanning");e.MailFrame.shown=true
attached=0;e.SendMailNameEditBox.text="";p=packet();check(p[7]==3 and dw(p,16)==0,"empty recipient does not freeze mailbox feedback")
e.SendMailFrame.shown=false;p=packet();check(p[7]==1 and dw(p,16)==0,"inbox with empty recipient remains readable")
e.SendMailFrame.shown=true;e.SendMailNameEditBox.text="收件测试";WoWProbeFishingMailFixture=packet()
local a,b=0,0;for i=1,126 do a=(a+WoWProbeFishingMailFixture[i])%255;b=(b+a)%255 end
check(WoWProbeFishingMailFixture[127]==a and WoWProbeFishingMailFixture[128]==b,"checksum")
local forbidden=frame("Forbidden")
function forbidden:GetName()error("Attempt to access forbidden object")end
e.UIParent.children={forbidden,bag};p=packet();check(p[7]==3 and p[44]==1,"forbidden unrelated root does not break mail or valid bag geometry")
local protected=frame("ForbiddenBag")
function protected:IsForbidden()return true end
function protected:GetName()error("must not read forbidden frame name")end
e.UIParent.children={protected,bag};check(packet()[44]==1,"known forbidden roots skipped before GetName")
local broken=frame("ItemBad");function broken:GetID()error("restricted bag child")end
bag.children={item,broken};p=packet();check(p[7]==3 and p[44]==0,"unreadable bag child withholds geometry but preserves mailbox state")
bag.children={item};e.UIParent.children={bag}
second=true;now=0;packet();local visited={}
for i=0,30 do now=i*0.2;local sample=packet();visited[word(sample,28)]=true end
check(visited[1] and visited[2],"five hertz render visits odd and even pages")
now=100;local before=word(packet(),28);now=1000;local after=word(packet(),28)
check(after==before%2+1,"long frame gap advances one page without skipping")
second=false;quantity=14;now=1001;p=packet();check(word(p,26)==1 and word(p,38)==14,"stack of fourteen occupies one inventory page");local oldRevision=dw(p,52);quantity=13;p=packet();check(dw(p,52)~=oldRevision,"quantity changes invalidate scan even before BAG_UPDATE");empty=true;p=packet();check(word(p,26)==1 and dw(p,34)==0 and dw(p,52)~=oldRevision,"last stack removal produces fresh empty sentinel");

empty=false;p=packet();local beforeLock=dw(p,52);e.WoWProbe.operationsState.revision=999;check(dw(packet(),52)==beforeLock,"attachment lock events preserve occupied page coverage");

e.GameTooltipTextLeft1={GetText=function()return "邮箱"end}
e.GetCursorPosition=function()return 960,540 end
e.UnitExists=function()return false end
p=packet();check(p[112]==1 and p[113]==1 and math.abs(word(p,113)-32767)<=1,"mailbox tooltip and cursor coordinates exported")
e.UnitExists=function()return true end
check(packet()[113]==0,"unit tooltip cannot identify a world mailbox")
e.UnitExists=function()return false end
e.GameTooltipTextLeft1.GetText=function()return "电鳗"end
check(packet()[113]==0,"item tooltip cannot identify a mailbox")

e.SendMailSubjectEditBox={}
e.GetCurrentKeyBoardFocus=function()return e.SendMailSubjectEditBox end
check(packet()[118]==2,"subject focused")
e.GetCurrentKeyBoardFocus=function()return nil end
check(packet()[118]==1,"keyboard clear")
e.Enum={BagIndex={ReagentBag=5}}
e.C_Container.GetContainerNumSlots=function(b) return (b==0 or b==5) and 1 or 0 end
function bag:GetBagID()return 5 end
p=packet();check(word(p,26)==2 and p[41]==0,"both bags scanned")
now=now+1;p=packet();check(p[41]==5 and p[44]==1 and dw(p,34)==6289,"material bag geometry")
e.NUM_TOTAL_EQUIPPED_BAG_SLOTS=5
check(word(packet(),26)==2,"no duplicate material bag")
print("Mail Lua tests: "..passed.."/"..passed.." passed")
