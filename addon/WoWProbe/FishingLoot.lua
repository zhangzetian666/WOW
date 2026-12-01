-- Passive, bounded replay of personal fishing loot. No protected action or chat output.
local P=WoWProbe
local frame=CreateFrame("Frame")
local ready=true
for _,event in ipairs({"UNIT_SPELLCAST_CHANNEL_START","UNIT_SPELLCAST_INTERRUPTED","UNIT_SPELLCAST_FAILED","LOOT_OPENED","LOOT_CLOSED","CHAT_MSG_LOOT"}) do
    if not pcall(frame.RegisterEvent,frame,event) then ready=false end
end
local fishingAt,lootAt=-1000,-1000
local function store()
    if type(WoWProbeDB)~="table" then return nil end
    if type(WoWProbeDB.fishingLootHistory)~="table" then WoWProbeDB.fishingLootHistory={} end
    return WoWProbeDB.fishingLootHistory
end
local function pattern(format)
    if type(format)~="string" then return nil end
    return "^"..format:gsub("([%(%)%.%%%+%-%*%?%[%]%^%$])","%%%1"):gsub("%%%%s","(.+)"):gsub("%%%%d","(%%d+)").."$"
end
function P.FishingLootEvent(_,event,...)
    local message=...
    local now=GetTime()
    if event=="UNIT_SPELLCAST_CHANNEL_START" and message=="player" then
        local name=UnitChannelInfo and UnitChannelInfo("player")
        local expected=GetSpellInfo and GetSpellInfo(7620)
        if not expected and C_Spell and C_Spell.GetSpellName then expected=C_Spell.GetSpellName(7620) end
        if type(name)=="string" and type(expected)=="string" and name==expected then fishingAt=now else fishingAt=-1000 end
    elseif (event=="UNIT_SPELLCAST_INTERRUPTED" or event=="UNIT_SPELLCAST_FAILED") and message=="player" then
        fishingAt,lootAt=-1000,-1000
    elseif event=="LOOT_OPENED" then
        lootAt=now-fishingAt>=0 and now-fishingAt<=35 and now or -1000
        fishingAt=-1000
    elseif event=="CHAT_MSG_LOOT" and now-lootAt>=0 and now-lootAt<=5 and type(message)=="string" then
        local link,quantity
        local multiple=pattern(LOOT_ITEM_SELF_MULTIPLE)
        if multiple then link,quantity=message:match(multiple) end
        if not link then local single=pattern(LOOT_ITEM_SELF);if single then link=message:match(single);quantity=1 end end
        if not link then return end
        local id=tonumber(link:match("|Hitem:(%d+)"));local name=link:match("|h%[(.-)%]|h");quantity=tonumber(quantity)
        local stamp=GetServerTime and GetServerTime() or time and time()
        local guid=UnitGUID and UnitGUID("player")
        if not id or id<1 or not name or #name==0 or not quantity or quantity<1 or quantity>1000000 or not stamp or type(guid)~="string" then return end
        local history=store();if not history then return end
        local serial=(tonumber(WoWProbeDB.fishingLootSerial) or 0)+1;if serial>=4294967296 then serial=1 end
        WoWProbeDB.fishingLootSerial=serial
        local length=math.min(88,#name)
        if length<#name then while length>0 and name:byte(length+1)>=128 and name:byte(length+1)<192 do length=length-1 end end
        history[#history+1]={serial=serial,stamp=stamp,player=P.HashUTF8(guid),id=id,quantity=quantity,name=name:sub(1,length)}
        while #history>64 do table.remove(history,1) end
    end
end
frame:SetScript("OnEvent",function(...)pcall(P.FishingLootEvent,...)end)
function P.CreateFishingLootCells(panel)
    panel:SetHeight(192);P.fishingLootCells={}
    for i=0,383 do local t=panel:CreateTexture(nil,"OVERLAY");t:SetWidth(8);t:SetHeight(8);t:SetPoint("TOPLEFT",panel,"TOPLEFT",(i%32)*8,-96-math.floor(i/32)*8);P.fishingLootCells[i+1]=t end
end
function P.BuildFishingLootPacket(core)
    local p={};for i=1,128 do p[i]=0 end
    local function put(i,n)p[i+1]=n end
    local function u32(i,n)for j=0,3 do put(i+j,math.floor(n/256^j)%256)end end
    put(0,87);put(1,76);put(2,49);put(3,1);put(4,core[5]);put(5,core[6]);put(6,ready and 1 or 0)
    local history=store() or {};put(7,math.min(64,#history))
    if #history>0 then
        local event=history[math.floor(GetTime())%#history+1]
        u32(8,event.serial);u32(12,event.stamp);u32(16,event.player);u32(20,event.id);u32(24,event.quantity);put(28,#event.name)
        for i=1,#event.name do put(28+i,event.name:byte(i)) end
        u32(118,history[1].serial);u32(122,history[#history].serial)
    end
    local a,b=0,0;for i=1,126 do a=(a+p[i])%255;b=(b+a)%255 end;put(126,a);put(127,b);return p
end
