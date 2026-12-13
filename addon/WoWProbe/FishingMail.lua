-- Read-only mailbox and bag geometry. All actions remain physical desktop input.
local P=WoWProbe
local success,failed=0,0
local pageIndex,pageAt,pageTotal=1,nil,0
local inventorySignature,inventoryEpoch=nil,0
local events=CreateFrame("Frame")
events:RegisterEvent("MAIL_SEND_SUCCESS");events:RegisterEvent("MAIL_FAILED")
events:SetScript("OnEvent",function(_,e) if e=="MAIL_SEND_SUCCESS" then success=(success+1)%4294967296 else failed=(failed+1)%4294967296 end end)
local function visible(f) return f and f.IsShown and f:IsShown() end
local function rect(f)
    if not visible(f) or not f.GetRect then return nil end
    local x,y,w,h=f:GetRect();local scale=f:GetEffectiveScale()/UIParent:GetEffectiveScale()
    local sw,sh=UIParent:GetWidth(),UIParent:GetHeight()
    if not x or not y or not w or not h or w<=0 or h<=0 then return nil end
    x,y,w,h=x*scale,y*scale,w*scale,h*scale
    if x<0 or y<0 or x+w>sw or y+h>sh then return nil end
    return {math.floor(x/sw*65535),math.floor((sh-y-h)/sh*65535),math.floor(w/sw*65535),math.floor(h/sh*65535)}
end
local function bagrect(bag,slot)
    -- Stock and combined-bag addons: identify actual bag/slot, never infer icon order.
    local result,ambiguous
    local function visit(f,depth)
        if not visible(f) or depth>7 or f.IsForbidden and f:IsForbidden() then return end
        local id=f.GetID and f:GetID()
        local parent=f.GetParent and f:GetParent()
        local b=f.GetBagID and f:GetBagID() or f.bagID or f.bag
        if b==nil and parent then b=parent.GetBagID and parent:GetBagID() or parent.bagID or parent.bag or parent.GetID and parent:GetID() end
        if id==slot and b==bag and (f.icon or f.Icon or f.iconTexture or f.GetObjectType and f:GetObjectType()=="ItemButton") then
            local r=rect(f);if r then if result then ambiguous=true;return else result=r end end
        end
        if f.GetChildren then for _,c in ipairs({f:GetChildren()}) do local ok=pcall(visit,c,depth+1);if not ok then ambiguous=true end end end
    end
    for _,f in ipairs({UIParent:GetChildren()}) do
        local ok,n=pcall(function() if f.IsForbidden and f:IsForbidden() then return nil end;return f.GetName and f:GetName() end)
        if ok and type(n)=="string" and (n:find("Container") or n:find("Bag") or n:find("Bagnon") or n:find("Combuctor") or n:find("Inventorian")) then
            local scanned=pcall(visit,f,0);if not scanned then ambiguous=true end
        end
    end
    return not ambiguous and result or nil
end
local function findAll()
    local found
    local function visit(f,depth)
        if not visible(f) or depth>6 then return end
        local t=f.GetText and f:GetText()
        if t=="全部打开" or t=="Open All" then found=f end
        if f.GetChildren then for _,c in ipairs({f:GetChildren()}) do visit(c,depth+1) end end
    end
    visit(MailFrame,0);return found
end
function P.CreateFishingMailCells(panel)
    panel:SetHeight(288);P.fishingMailCells={}
    for i=0,383 do local t=panel:CreateTexture(nil,"OVERLAY");t:SetWidth(8);t:SetHeight(8);t:SetPoint("TOPLEFT",panel,"TOPLEFT",(i%32)*8,-192-math.floor(i/32)*8);P.fishingMailCells[i+1]=t end
end
function P.BuildFishingMailPacket(core)
    local p={};for i=1,128 do p[i]=0 end
    local function put(i,n)p[i+1]=n end
    local function u16(i,n)put(i,n%256);put(i+1,math.floor(n/256)%256)end
    local function u32(i,n)u16(i,n%65536);u16(i+2,math.floor(n/65536))end
    local function rectangle(i,f)local r=rect(f);if r then for j=1,4 do u16(i+(j-1)*2,r[j])end end end
    put(0,87);put(1,77);put(2,49);put(3,1);put(4,core[5]);put(5,core[6])
    local shown=visible(MailFrame);put(6,shown and (visible(SendMailFrame) and 3 or 1) or 0)
    -- World mailbox tooltip, paired with cursor coordinates to reject stale hovers.
    put(111,1)
    local tip=GameTooltipTextLeft1
    local text=visible(GameTooltip) and tip and tip.GetText and tip:GetText()
    if type(text)=="string" then text=text:gsub("|c%x%x%x%x%x%x%x%x", ""):gsub("|r", "") end
    if (text=="邮箱" or text=="郵箱" or text=="Mailbox") and not (UnitExists and UnitExists("mouseover")) then put(112,1) end
    if GetCursorPosition then
        local x,y=GetCursorPosition();local scale=UIParent:GetEffectiveScale()
        if x and y and scale>0 then
            u16(113,math.max(0,math.min(65535,math.floor(x/scale/UIParent:GetWidth()*65535))))
            u16(115,math.max(0,math.min(65535,math.floor((1-y/scale/UIParent:GetHeight())*65535))))
        end
    end
    u32(8,success);u32(12,failed)
    if shown then
        local attachments,sum=0,0
        for i=1,12 do local name,id,_,count=GetSendMailItem(i);if name then attachments=attachments+1;if id and count then sum=(sum+id*count)%4294967296 else sum=4294967295 end end end
        put(7,attachments);u32(120,sum)
        -- An empty recipient is normal while recording or viewing the inbox.
        -- HashUTF8 deliberately returns nil for empty strings; encode unknown as zero.
        u32(16,P.HashUTF8(SendMailNameEditBox and SendMailNameEditBox:GetText() or "") or 0)
        local money=GetSendMailMoney and GetSendMailMoney();local cod=GetSendMailCOD and GetSendMailCOD()
        u32(20,type(money)=="number" and money or 4294967295);put(24,type(cod)~="number" and 2 or cod>0 and 1 or 0)
        local unsafe=false;local n=GetInboxNumItems and GetInboxNumItems()
        if type(n)~="number" then unsafe=true else for i=1,n do local _,_,_,_,_,codAmount=GetInboxHeaderInfo(i);if type(codAmount)~="number" or codAmount>0 then unsafe=true end end end
        put(25,unsafe and 1 or 0)
        local buttons={MailFrameTab2,MailFrameTab1,SendMailNameEditBox,SendMailMailButton,findAll(),MailFrameCloseButton or MailFrame.CloseButton}
        for i=1,6 do rectangle(56+(i-1)*8,buttons[i]) end
        local enabledOk,enabled=pcall(function()return SendMailMailButton:IsEnabled()end);put(109,enabledOk and 1 or 0);put(110,enabledOk and (enabled==true or enabled==1) and 1 or 0)
        local link;if visible(GameTooltip) and GameTooltip.GetItem then local _,value=GameTooltip:GetItem();link=value end
        local hovered=link and tonumber(link:match("item:(%d+)"));u32(104,hovered or 0)
        if GetCurrentKeyBoardFocus then
            local focus=GetCurrentKeyBoardFocus()
            put(108,focus and focus==SendMailNameEditBox and 1 or 0)
            -- 0 unknown, 1 clear, 2 mail edit box, 3 unrelated input
            local mailEdit=focus==SendMailNameEditBox or focus==SendMailSubjectEditBox or focus==SendMailBodyEditBox
            put(117,not focus and 1 or mailEdit and 2 or 3)
        end
    end
    local c=C_Container or {};local slots=c.GetContainerNumSlots or GetContainerNumSlots;local info=c.GetContainerItemInfo or GetContainerItemInfo
    -- Scan occupied slots only. Keep unknown non-nil data: it must not be
    -- mistaken for an empty bag. A sentinel represents a verified empty bag.
    local all,signature={},{}
    if shown then
        local last=NUM_TOTAL_EQUIPPED_BAG_SLOTS or NUM_BAG_SLOTS or 4
        if type(last)~="number" or last<4 or last>10 then last=4 end
        local reagent=Enum and Enum.BagIndex and Enum.BagIndex.ReagentBag
        local bags={}
        for i=0,last do bags[#bags+1]=i end
        if type(reagent)=="number" and reagent>last and reagent<=10 then bags[#bags+1]=reagent end
        for _,bag in ipairs(bags) do for slot=1,slots(bag) do
        local item=info(bag,slot)
        if item~=nil then
            all[#all+1]={bag,slot,item}
            signature[#signature+1]=bag..":"..slot..":"..(type(item)=="table" and tostring(item.itemID)..":"..tostring(item.stackCount) or "unknown")
        end
    end end
    if #all==0 then all[1]={0,0} end end
    local key=table.concat(signature,";")
    -- Attachment locks do not change page identity. Only actual inventory changes reset coverage.
    if inventorySignature~=key then
        inventorySignature=key;inventoryEpoch=(inventoryEpoch+1)%4294967296
        pageAt=nil
    end
    u16(26,#all)
    if #all>0 then
        local now=GetTime()
        if pageAt==nil or pageTotal~=#all or now<pageAt then pageIndex,pageAt,pageTotal=1,now,#all
        elseif now-pageAt>=0.5 then pageIndex=pageIndex%#all+1;pageAt=now end
        local index=pageIndex;u16(28,index)
        local bag,slot=unpack(all[index]);put(40,bag);put(41,slot)
        local item=all[index][3];local id,count,locked,bound,link
        if type(item)=="table" then id,count,locked,bound,link=item.itemID,item.stackCount,item.isLocked,item.isBound,item.hyperlink end
        if id then
            u32(34,id);u16(38,count or 0)
            local name=link and link:match("|h%[(.-)%]|h");if name then u32(30,P.HashUTF8(name))end
            local q=c.GetContainerItemQuestInfo and c.GetContainerItemQuestInfo(bag,slot)
            local safe=bound==false and locked==false and type(q)=="table" and q.isQuestItem==false and (q.questID==nil or q.questID==0)
            put(42,safe and 1 or (bound==true or type(q)=="table" and (q.isQuestItem==true or type(q.questID)=="number" and q.questID>0)) and 2 or 0)
            local r=bagrect(bag,slot);if r then put(43,1);for j=1,4 do u16(44+(j-1)*2,r[j])end end
        end
    end
    u32(52,inventoryEpoch)
    local a,b=0,0;for i=1,126 do a=(a+p[i])%255;b=(b+a)%255 end;put(126,a);put(127,b);return p
end
