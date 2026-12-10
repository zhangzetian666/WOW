-- WF1: passive fishing social/UI observations only. Never sends chat or input.
local P=WoWProbe
local floor=math.floor
local count,sender=0,0
local registered=false
local damageCount,deathCount=0,0
local lastDamage=nil
local frame=CreateFrame("Frame")
local ok=pcall(frame.RegisterEvent,frame,"CHAT_MSG_WHISPER");registered=ok
local damageRegistered=pcall(frame.RegisterEvent,frame,"COMBAT_LOG_EVENT_UNFILTERED")
local deathRegistered=pcall(frame.RegisterEvent,frame,"PLAYER_DEAD")
local environmentKinds={DROWNING=4,FALLING=5,EXHAUSTION=6,LAVA=7,SLIME=8,FIRE=9}
function P.RecordFishingDamage(_,kind,_,source,sourceName,_,_,destination,_,_,_,...)
    if type(UnitGUID)~="function" or destination~=UnitGUID("player") then return end
    local a,b,c,d=...
    local category,amount=0,0
    if kind=="SWING_DAMAGE" then category,amount=1,a
    elseif kind=="RANGE_DAMAGE" then category,amount=2,d
    elseif kind=="SPELL_DAMAGE" or kind=="SPELL_PERIODIC_DAMAGE" then category,amount=3,d
    elseif kind=="ENVIRONMENTAL_DAMAGE" then category,amount=environmentKinds[a] or 10,b
    else return end
    if type(amount)~="number" or amount<0 or amount~=amount then return end
    local name=type(sourceName)=="string" and sourceName or ""
    local length=math.min(64,#name)
    -- Truncate at a UTF-8 boundary, never halfway through a Chinese character.
    if length<#name then while length>0 and string.byte(name,length+1)>=128 and string.byte(name,length+1)<192 do length=length-1 end end
    name=string.sub(name,1,length)
    local hash=type(source)=="string" and P.HashUTF8(source) or 0
    local now=GetTime();if type(now)~="number" then return end
    damageCount=(damageCount+1)%4294967296
    lastDamage={kind=category,amount=math.min(4294967295,floor(amount)),name=name,hash=hash or 0,time=now}
end
P.FishingEvent=function(_,event,...)
    local _,author=...
    if event=="CHAT_MSG_WHISPER" and type(author)=="string" and #author>0 then
        local valid,hash=pcall(P.HashUTF8,string.lower(author))
        if valid and hash then count=(count+1)%4294967296;sender=hash end
    elseif event=="PLAYER_DEAD" then deathCount=(deathCount+1)%4294967296
    elseif event=="COMBAT_LOG_EVENT_UNFILTERED" then
        local function record(...)
            if type(CombatLogGetCurrentEventInfo)=="function" then P.RecordFishingDamage(CombatLogGetCurrentEventInfo()) else P.RecordFishingDamage(...) end
        end
        pcall(record,...)
    end
end
frame:SetScript("OnEvent",function(...)pcall(P.FishingEvent,...)end)
function P.CreateFishingPanel()
    local panel=CreateFrame("Frame","WoWProbeFishingPanel",UIParent);P.fishingPanel=panel
    panel:SetWidth(256);panel:SetHeight(96);panel:SetFrameStrata("TOOLTIP");panel:EnableMouse(false);P.fishingCells={}
    for i=0,383 do local t=panel:CreateTexture(nil,"OVERLAY");t:SetWidth(8);t:SetHeight(8);t:SetPoint("TOPLEFT",panel,"TOPLEFT",(i%32)*8,-floor(i/32)*8);P.fishingCells[i+1]=t end
    if P.CreateFishingLootCells then P.CreateFishingLootCells(panel) end
    if P.CreateFishingMailCells then P.CreateFishingMailCells(panel) end
    if P.CreateFishingFlightCells then P.CreateFishingFlightCells(panel) end
end
function P.BuildFishingPacket(core)
    local p={};for i=1,128 do p[i]=0 end
    local function put(i,n)p[i+1]=n end
    local function u32(i,n)for j=0,3 do put(i+j,floor(n/256^j)%256)end end
    put(0,87);put(1,70);put(2,49);put(3,1);put(4,core[5]);put(5,core[6]);put(6,registered and 1 or 0);u32(8,count);u32(12,sender)
    local good,edit=pcall(function()return ChatEdit_GetActiveWindow and ChatEdit_GetActiveWindow()end)
    if good then
        local known,chatType,tellTarget=pcall(function()if edit and edit:IsShown() then return edit:GetAttribute("chatType"),edit:GetAttribute("tellTarget") end end)
        if known then
            put(7,1)
            if chatType=="SAY" then put(7,3)
            elseif chatType=="WHISPER" and type(tellTarget)=="string" then put(7,5);u32(16,P.HashUTF8(string.lower(tellTarget))) end
        end
    end
    local bagsKnown,bagsOpen=pcall(function()
        if type(IsBagOpen)=="function" then local v=IsBagOpen(0);return v==true or v==1 end
        if ContainerFrame1 and ContainerFrame1.IsShown then return ContainerFrame1:IsShown() end
        error("Bag visibility unavailable")
    end)
    if bagsKnown then put(20,bagsOpen and 3 or 1) end
    put(21,1)
    local known,flags=0,0
    local function boolean(fn,bit)
        local good,value=pcall(function()
            if type(fn)~="function" then error("unavailable") end
            local v=fn("player");if v==true or v==1 then return true end
            if v==false or v==nil or v==0 then return false end
            error("unknown boolean")
        end)
        if good then known=known+bit;if value then flags=flags+bit end end
    end
    boolean(IsSwimming,1);boolean(IsSubmerged,2);boolean(IsFalling,4)
    local good,breath,seconds=pcall(function()
        if type(GetMirrorTimerInfo)~="function" then error("unavailable") end
        for i=1,3 do local name=GetMirrorTimerInfo(i)
            if name=="BREATH" then
                local valid,value=pcall(function()
                    if type(GetMirrorTimerProgress)~="function" then error("unavailable progress") end
                    local v=GetMirrorTimerProgress("BREATH");if type(v)~="number" or v<0 or v~=v then error("unknown breath") end
                    return math.min(65534,floor(v/1000))
                end)
                return true,valid and value or 65535
            end
        end
        return false,65535
    end)
    put(24,255);put(25,255)
    if good then known=known+8;if breath then flags=flags+8 end;put(24,seconds%256);put(25,floor(seconds/256)) end
    if damageRegistered then known=known+16 end
    good,breath=pcall(function()
        if type(GetBindingAction)~="function" then error("unavailable") end
        local a,d=GetBindingAction("A"),GetBindingAction("D")
        if type(a)~="string" or type(d)~="string" then error("unknown bindings") end
        return a=="STRAFELEFT" and d=="STRAFERIGHT"
    end)
    if good then known=known+32;if breath then flags=flags+16 end end
    if deathRegistered then known=known+64 end
    put(22,known);put(23,flags);u32(26,damageCount);u32(41,deathCount);put(35,255);put(36,255)
    if lastDamage then
        local age=65535;local valid,value=pcall(function()return math.max(0,math.min(65534,floor(GetTime()-lastDamage.time)))end);if valid then age=value end
        put(30,lastDamage.kind);u32(31,lastDamage.amount);put(35,age%256);put(36,floor(age/256));u32(37,lastDamage.hash)
        put(45,#lastDamage.name);for i=1,#lastDamage.name do put(45+i,string.byte(lastDamage.name,i)) end
    end
    local a,b=0,0;for i=1,126 do a=(a+p[i])%255;b=(b+a)%255 end;put(126,a);put(127,b)
    return p
end
