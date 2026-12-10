local e=setmetatable({},{__index=_G});e._G=e
local now,flying=0,false
local function frame(x,y,w,h)
 local f={shown=true};function f:IsShown()return self.shown end
 function f:GetRect()return x,y,w,h end;function f:GetWidth()return w end;function f:GetHeight()return h end
 function f:GetEffectiveScale()return 1 end;function f:RegisterEvent()end;function f:SetScript(k,v)self[k]=v end
 return f
end
local event;e.CreateFrame=function()event=frame();return event end
e.WoWProbe={HashUTF8=function(s)local h=5381;for i=1,#s do h=(h*33+s:byte(i))%4294967296 end;return h end};e.UIParent=frame(0,0,1920,1080)
e.GetCursorPosition=function()return 960,540 end;e.GetTime=function()return now end;e.UnitOnTaxi=function()return flying end
e.TaxiFrame=frame();e.NumTaxiNodes=function()return 2 end
e.TaxiNodeName=function(i)return i==1 and "奥伯丁，黑海岸" or "月光林地" end
e.TaxiNodeGetType=function(i)return i==1 and "REACHABLE" or "CURRENT" end
e.TaxiButton1=frame(360,760,24,24);e.TaxiButton2=frame(460,800,24,24)
e.GameTooltip=frame();e.GameTooltipTextLeft1={GetText=function()return "奥伯丁，黑海岸" end}
local load=assert(loadfile("addon/WoWProbe/FishingFlight.lua"));setfenv(load,e);load();event.OnEvent()
local passed=0;local function check(ok,name)assert(ok,name);passed=passed+1;print("PASS "..name)end
local function packet()return e.WoWProbe.BuildFishingFlightPacket({0,0,0,0,12,34})end
local p=packet();check(p[7]==1 and p[8]==1 and p[17]==1 and p[18]==1,"flight ground reachable geometry")
WoWProbeFishingFlightFixture=p
local getType=e.TaxiNodeGetType;e.TaxiNodeGetType=nil
check(packet()[17]==0,"missing node type API preserves packet without authorizing flight")
e.TaxiNodeGetType=function()error("restricted")end
check(packet()[17]==0,"node type API error preserves packet without authorizing flight")
e.TaxiNodeGetType=getType
flying=true;check(packet()[7]==2,"flight in air state");flying=false
e.UnitOnTaxi=function()error("unavailable")end;check(packet()[7]==0,"flight unavailable is not ground");e.UnitOnTaxi=function()return false end
now=.6;p=packet();check(p[11]==2 and p[17]==0,"flight node paging rejects current node")
now=200;p=packet();check(p[11]==1,"flight delayed frame advances one page")
e.TaxiButton1.shown=false;check(packet()[18]==0,"hidden node has no click geometry")
e.TaxiFrame.shown=false;p=packet();check(p[8]==0 and p[9]==0,"closed flight map has no nodes")
print("Flight Lua tests: "..passed.." passed")
