-- Read-only: never buys, sells, or sends input. No protected operations.
local frame = CreateFrame("Frame")
local pending, realmKey, active = {}, nil, false
local function collect()
    if active or not Auctionator or not Auctionator.Database or not Auctionator.Database.db then return end
    local version=GetBuildInfo()
    if type(version)~="string" or not version:match("^1%.60%.") then print("BUY：不是已支持的无限服1.60客户端，不导出卖价。");return end
    local db = Auctionator.Database.db
    for realm, data in pairs(AUCTIONATOR_PRICE_DATABASE or {}) do
        if data == db then realmKey = realm; break end
    end
    if not realmKey then return end
    BuyVendorDB = BuyVendorDB or {version=1,realms={}}
    BuyVendorDB.product="wowf"
    BuyVendorDB.build=version
    BuyVendorDB.realms = BuyVendorDB.realms or {}
    BuyVendorDB.realms[realmKey] = BuyVendorDB.realms[realmKey] or {}
    local seen = {}
    for key in pairs(db) do
        local id = tonumber(tostring(key):match("^(%d+)$")) or tonumber(tostring(key):match("^gr:(%d+):"))
        if id and not seen[id] then pending[#pending+1]={id=id,tries=0}; seen[id]=true end
    end
    active = #pending>0
end
local elapsed=0
frame:SetScript("OnUpdate",function(_, delta)
    elapsed=elapsed+delta
    if elapsed<0.05 or not active then return end
    elapsed=0
    for _=1,20 do
        local entry=table.remove(pending)
        if not entry then active=false;print("BUY：游戏卖价缓存完成，请 /reload 后生成清单。");return end
        local getInfo=(C_Item and C_Item.GetItemInfo) or GetItemInfo
        local name,_,_,_,_,_,_,_,_,_,sell=getInfo(entry.id)
        if name and type(sell)=="number" then
            BuyVendorDB.realms[realmKey][tostring(entry.id)]={name=name,sell=sell,seen=time()}
        elseif entry.tries<3 then
            entry.tries=entry.tries+1
            if C_Item and C_Item.RequestLoadItemDataByID then C_Item.RequestLoadItemDataByID(entry.id) end
            table.insert(pending,1,entry)
        end
    end
end)
frame:RegisterEvent("PLAYER_LOGIN")
frame:RegisterEvent("AUCTION_HOUSE_CLOSED")
function frame:ReceiveEvent() collect() end
frame:SetScript("OnEvent",function(_,event)
    if event=="PLAYER_LOGIN" then
        C_Timer.After(5,function()
            if Auctionator and Auctionator.EventBus then
                local events={}
                if Auctionator.FullScan then events[#events+1]=Auctionator.FullScan.Events.ScanComplete end
                if Auctionator.IncrementalScan then events[#events+1]=Auctionator.IncrementalScan.Events.ScanComplete end
                if #events>0 then Auctionator.EventBus:Register(frame,events) end
            end
            collect()
        end)
    else collect() end
end)
SLASH_BUYCACHE1="/buycache"
SlashCmdList.BUYCACHE=collect
