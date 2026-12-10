-- Read-only flight telemetry; the client performs physical mouse input.
local P=WoWProbe
local page,at,total=1,nil,0
local openX,openY=0,0
local function nameHash(name)return P.HashUTF8((name or ""):gsub("，",","):gsub("%s","")) or 0 end
local frame=CreateFrame("Frame")
frame:RegisterEvent("TAXIMAP_OPENED")
frame:SetScript("OnEvent",function()
    local x,y=GetCursorPosition();local scale=UIParent:GetEffectiveScale()
    openX=x/(UIParent:GetWidth()*scale);openY=1-y/(UIParent:GetHeight()*scale)
end)
local function shown(f)return f and f.IsShown and f:IsShown()end
local function rect(f)
    if not shown(f) or not f.GetRect then return nil end
    local x,y,w,h=f:GetRect();if not x or not w or w<=0 or h<=0 then return nil end
    local scale=f:GetEffectiveScale()/UIParent:GetEffectiveScale();local sw,sh=UIParent:GetWidth(),UIParent:GetHeight()
    return {x*scale/sw,1-(y+h)*scale/sh,w*scale/sw,h*scale/sh}
end
function P.CreateFishingFlightCells(panel)
    panel:SetHeight(384);P.fishingFlightCells={}
    for i=0,383 do local t=panel:CreateTexture(nil,"OVERLAY");t:SetWidth(8);t:SetHeight(8);t:SetPoint("TOPLEFT",panel,"TOPLEFT",(i%32)*8,-288-math.floor(i/32)*8);P.fishingFlightCells[i+1]=t end
end
function P.BuildFishingFlightPacket(core)
    local p={};for i=1,128 do p[i]=0 end
    local function byte(i,n)p[i+1]=n end
    local function word(i,n)n=math.floor(n);byte(i,n%256);byte(i+1,math.floor(n/256)%256)end
    local function hash(i,n)word(i,n%65536);word(i+2,math.floor(n/65536))end
    byte(0,87);byte(1,84);byte(2,49);byte(3,1);byte(4,core[5]);byte(5,core[6])
    local ok,flying=pcall(UnitOnTaxi,"player")
    byte(6,ok and (flying and 2 or 1) or 0)
    local open=shown(TaxiFrame);byte(7,open and 1 or 0)
    if openX>0 and openX<1 and openY>0 and openY<1 then word(24,openX*65535);word(26,openY*65535)end
    local count=open and NumTaxiNodes and NumTaxiNodes() or 0;word(8,count)
    if count>0 then
        local now=GetTime();if total~=count or not at or now<at then page,at,total=1,now,count elseif now-at>=.5 then page=page%count+1;at=now end
        word(10,page);hash(12,nameHash(TaxiNodeName(page)))
        local typeOk,nodeType=pcall(TaxiNodeGetType,page)
        byte(16,typeOk and nodeType=="REACHABLE" and 1 or 0)
        local r=rect(_G["TaxiButton"..page])
        if r then byte(17,1);for i=1,4 do word(28+(i-1)*2,math.max(0,math.min(65535,r[i]*65535)))end end
        -- Hover identity is checked independently before a physical click.
        if shown(GameTooltip) then
            for i=1,10 do local line=_G["GameTooltipTextLeft"..i];local text=line and line:GetText()
                if text==TaxiNodeName(page) then hash(18,nameHash(text));break end
            end
        end
    end
    local a,b=0,0;for i=1,126 do a=(a+p[i])%255;b=(b+a)%255 end;byte(126,a);byte(127,b);return p
end
