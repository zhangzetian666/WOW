-- WP1 read-only diagnostics. Lua 5.1: no bit libraries or protected action calls.
WoWProbe = {}
local P = WoWProbe
local floor, pi = math.floor, math.pi
local U16, U32 = 65535, 4294967296
P.sequence, P.elapsed = 0, 0
P.merchantOpen, P.lootOpen = false, false
P.merchantKnown, P.lootKnown = false, false
P.rangeSlot = 1
P.counters = { lootOpened=0, lootClosed=0, castSuccess=0, castFailed=0, skinSuccess=0 }

local function finite(n)
    if type(n) ~= "number" then return false end
    -- Forever client: secret number values throw on comparison. pcall catches
    -- the engine-level error and treats the value as invalid instead of crashing.
    local ok, result = pcall(function()
        return n == n and n > -math.huge and n < math.huge
    end)
    return ok and result == true, not ok
end
local function integer(n, max)
    return finite(n) and n >= 0 and n <= max and floor(n) == n
end
local function rawTime()
    if type(GetTime) == "function" then
        local ok, n = pcall(GetTime)
        if ok and finite(n) then return n, true end
    end
    return 0, false
end
local function errorRecord(name, message)
    if type(WoWProbeDB) ~= "table" then return end
    local errors = WoWProbeDB.errors
    local item = errors[name] or { count = 0 }
    item.count = item.count + 1
    item.message = string.sub(tostring(message), 1, 300)
    item.lastTime = rawTime()
    errors[name] = item
end
local function call(name, fn, ...)
    if type(fn) ~= "function" then errorRecord(name, "API unavailable"); return false end
    local ok, a, b, c, d = pcall(fn, ...)
    if not ok then errorRecord(name, a); return false end
    return true, a, b, c, d
end
local function invalid(name, message)
    errorRecord(name, message or "API returned an unavailable or invalid value")
end
local function binding(name, value) WoWProbeDB.bindings[name] = value end
local function percent(current, maximum)
    if not finite(current) or not finite(maximum) or maximum <= 0 or current < 0 or current > maximum then return nil end
    return floor(current / maximum * 100 + 0.5)
end
local function readPercent(name, currentAPI, maxAPI, unit)
    local a, current = call(name, currentAPI, unit)
    local b, maximum = call(name .. "Max", maxAPI, unit)
    if a and b then
        local currentOK, currentRestricted = finite(current)
        local maximumOK, maximumRestricted = finite(maximum)
        if (not currentOK and not currentRestricted) or (not maximumOK and not maximumRestricted) then
            invalid(name); return nil, false
        end
        if (currentOK and current < 0) or (maximumOK and maximum <= 0) then
            invalid(name); return nil, false
        end
        -- Only a trapped numeric comparison is classified as restricted.
        -- Missing/throwing APIs and ordinary invalid numbers still fail their
        -- category, even when another field happens to be restricted.
        if currentRestricted or maximumRestricted then return nil, true end
        local result = percent(current, maximum)
        if result ~= nil then return result, false end
        invalid(name)
    end
    return nil, false
end
local function boolean(name, fn, ...)
    local ok, result = call(name, fn, ...)
    if not ok then return false, false end
    -- WoW 3.x uses 1/nil in some boolean APIs; nil means false, not failure.
    return result and true or false, true
end
local function windowState(name, frame, eventKnown, eventValue)
    if eventKnown then return eventValue, true end
    if frame then return boolean(name .. ".IsShown", frame.IsShown, frame) end
    invalid(name, "State not observed: frame unavailable and no open/close event received")
    return false, false
end
local function coordinates(x, y, legacy)
    return finite(x) and finite(y) and x >= 0 and x <= 1 and y >= 0 and y <= 1
        and not (legacy and x == 0 and y == 0)
end
local function vectorXY(label, v)
    if type(v) ~= "table" and type(v) ~= "userdata" then invalid(label); return nil end
    if type(v.GetXY) == "function" then
        local ok, x, y = call(label .. ".GetXY", v.GetXY, v)
        if ok then return x, y end
    else return v.x, v.y end
end

function P.UTF8Truncate(s, maximum)
    if type(s) ~= "string" then return "" end
    local i, finish = 1, 0
    while i <= #s and i <= maximum do
        local b, count = string.byte(s, i), nil
        if b == 0 then break
        elseif b < 128 then count = 1
        elseif b >= 194 and b <= 223 then count = 2
        elseif b >= 224 and b <= 239 then count = 3
        elseif b >= 240 and b <= 244 then count = 4
        else break end
        if i + count - 1 > #s or i + count - 1 > maximum then break end
        local valid = true
        for j = 1, count - 1 do
            local c = string.byte(s, i + j)
            if c < 128 or c > 191 then valid = false end
        end
        local second = string.byte(s, i + 1)
        if count == 3 and ((b == 224 and second < 160) or (b == 237 and second > 159)) then valid = false end
        if count == 4 and ((b == 240 and second < 144) or (b == 244 and second > 143)) then valid = false end
        if not valid then break end
        finish = i + count - 1; i = finish + 1
    end
    return string.sub(s, 1, finish)
end

local function bags()
    local container = type(C_Container) == "table" and C_Container or nil
    local free = container and container.GetContainerNumFreeSlots or GetContainerNumFreeSlots
    local slots = container and container.GetContainerNumSlots or GetContainerNumSlots
    local item = container and container.GetContainerItemInfo or GetContainerItemInfo
    local prefix = container and "C_Container." or ""
    local last = integer(NUM_TOTAL_EQUIPPED_BAG_SLOTS, 10) and NUM_TOTAL_EQUIPPED_BAG_SLOTS
        or (integer(NUM_BAG_SLOTS, 10) and NUM_BAG_SLOTS or 4)
    if type(Enum) == "table" and type(Enum.BagIndex) == "table" and integer(Enum.BagIndex.ReagentBag, 10) then
        last = math.max(last, Enum.BagIndex.ReagentBag)
    end
    local total = 0
    if type(free) == "function" then
        binding("bags", prefix .. "GetContainerNumFreeSlots")
        for bag = 0, last do
            local ok, n = call(prefix .. "GetContainerNumFreeSlots", free, bag)
            if not ok or not integer(n, 65534) then if ok then invalid("bags") end; return nil end
            total = total + n
        end
    else
        binding("bags", prefix .. "GetContainerNumSlots/GetContainerItemInfo scan")
        if type(slots) ~= "function" or type(item) ~= "function" then invalid("bags", "No free-slot API or safe scan APIs"); return nil end
        for bag = 0, last do
            local ok, n = call(prefix .. "GetContainerNumSlots", slots, bag)
            if not ok or not integer(n, 1000) then if ok then invalid("bags") end; return nil end
            for slot = 1, n do
                local success, info = call(prefix .. "GetContainerItemInfo", item, bag, slot)
                if not success then return nil end
                -- Legacy returns an item texture; modern returns a table. nil is an empty slot.
                if info == nil then total = total + 1 end
            end
        end
    end
    if not integer(total, 65534) then invalid("bags"); return nil end
    return total
end

local function mapState(ghost)
    local m = { mode = 0, id = 0, failed = false }
    local modern = type(C_Map) == "table" and type(C_Map.GetBestMapForUnit) == "function"
        and type(C_Map.GetPlayerMapPosition) == "function"
    if modern then
        binding("map", "C_Map.GetBestMapForUnit/GetPlayerMapPosition")
        local ok, id = call("C_Map.GetBestMapForUnit", C_Map.GetBestMapForUnit, "player")
        if not ok or not integer(id, U32 - 1) or id == 0 then
            if ok then invalid("map", "No current player map identity") end; m.failed = true; return m
        end
        m.id, m.mode = id, 1
        local success, v = call("C_Map.GetPlayerMapPosition", C_Map.GetPlayerMapPosition, id, "player")
        if success then m.x, m.y = vectorXY("C_Map.GetPlayerMapPosition", v) end
        if not coordinates(m.x, m.y) then m.x, m.y, m.failed = nil, nil, true; invalid("map.position") end
        if ghost then
            local death = type(C_DeathInfo) == "table" and C_DeathInfo.GetCorpseMapPosition
            local corpseOK, corpse = call("C_DeathInfo.GetCorpseMapPosition", death, id)
            if corpseOK then m.cx, m.cy = vectorXY("C_DeathInfo.GetCorpseMapPosition", corpse) end
            if not coordinates(m.cx, m.cy, true) then m.cx, m.cy, m.failed = nil, nil, true end
        end
        return m
    end
    binding("map", "legacy current-zone map (only while WorldMapFrame is hidden)")
    local frame = WorldMapFrame
    local visibleOK, visible = call("WorldMapFrame.IsShown", frame and frame.IsShown, frame)
    if not visibleOK or visible then
        invalid("map", "Legacy map unavailable while world map is open or visibility is unknown")
        m.failed = true; return m
    end
    local refreshed = call("SetMapToCurrentZone", SetMapToCurrentZone)
    if not refreshed then m.failed = true; return m end
    if type(GetCurrentMapAreaID) == "function" then
        local ok, id = call("GetCurrentMapAreaID", GetCurrentMapAreaID)
        if ok and integer(id, U32 - 1) and id > 0 then m.id, m.mode = id, 2
        else if ok then invalid("GetCurrentMapAreaID") end; m.failed = true; return m end
    else
        local a, continent = call("GetCurrentMapContinent", GetCurrentMapContinent)
        local b, zone = call("GetCurrentMapZone", GetCurrentMapZone)
        if a and b and integer(continent, 429495) and continent > 0 and integer(zone, 9999) and zone > 0 then
            m.id, m.mode = continent * 10000 + zone, 3
        else invalid("map", "No legacy map identity"); m.failed = true; return m end
    end
    local ok, x, y = call("GetPlayerMapPosition", GetPlayerMapPosition, "player")
    if ok and coordinates(x, y, true) then m.x, m.y = x, y
    else m.failed = true; if ok then invalid("map.position", "Zero/invalid legacy map position") end end
    if ghost then
        local corpseOK, cx, cy = call("GetCorpseMapPosition", GetCorpseMapPosition)
        if corpseOK and coordinates(cx, cy, true) then m.cx, m.cy = cx, cy
        else m.failed = true; if corpseOK then invalid("map.corpse") end end
    end
    return m
end

local function readClient()
    local ok, version, build, date, interface = call("GetBuildInfo", GetBuildInfo)
    local b, i = tonumber(build), tonumber(interface)
    WoWProbeDB.client = {
        version = ok and type(version) == "string" and version or "",
        build = integer(b, U32 - 1) and b or 0,
        date = ok and type(date) == "string" and date or "",
        interface = integer(i, U32 - 1) and i or 0,
        candidate = "3.3.5 / Interface 30300; actual client is capability detected",
        gameVerified = false,
    }
end
local function captureBindings()
    local keys = {}
    for _, action in ipairs({"MOVEFORWARD", "MOVEBACKWARD", "TURNLEFT", "TURNRIGHT", "STRAFELEFT", "STRAFERIGHT", "TARGETNEARESTENEMY", "JUMP", "INTERACTTARGET", "ACTIONBUTTON1", "ACTIONBUTTON2", "ACTIONBUTTON3", "ACTIONBUTTON4", "ACTIONBUTTON5", "ACTIONBUTTON8", "ACTIONBUTTON9"}) do
        local ok, first, second = call("GetBindingKey", GetBindingKey, action)
        keys[action] = ok and { first = first or "", second = second or "" } or { unavailable = true }
    end
    WoWProbeDB.keyBindings = keys
end
local function captureAPIs()
    local inventory = {}
    for _, path in ipairs({"GetBuildInfo", "GetTime", "UnitHealth", "UnitHealthMax", "UnitPower", "UnitPowerMax", "UnitMana", "UnitManaMax", "UnitPowerType", "UnitExists", "UnitName", "UnitReaction", "UnitIsDead", "UnitIsGhost", "UnitAffectingCombat", "GetPlayerFacing", "GetRealZoneText", "GetZoneText", "GetBindingKey", "GetContainerNumFreeSlots", "GetContainerNumSlots", "GetContainerItemInfo", "C_Container.GetContainerNumFreeSlots", "C_Container.GetContainerNumSlots", "C_Container.GetContainerItemInfo", "SetMapToCurrentZone", "GetCurrentMapAreaID", "GetCurrentMapContinent", "GetCurrentMapZone", "GetPlayerMapPosition", "GetCorpseMapPosition", "C_Map.GetBestMapForUnit", "C_Map.GetPlayerMapPosition", "C_DeathInfo.GetCorpseMapPosition"}) do
        local value = _G
        for part in string.gmatch(path, "[^.]+") do value = type(value) == "table" and value[part] or nil end
        inventory[path] = type(value) == "function"
    end
    for _,path in ipairs({"UnitGUID","UnitCanAttack","UnitIsPlayer","IsActionInRange","HasAction","GetActionCooldown",
        "IsUsableAction","UnitCastingInfo","UnitChannelInfo","CanLootUnit","GetSpellInfo","C_Spell.GetSpellName",
        "GetActionButtonForID","ActionButton_CalculateAction","ActionButton_GetPagedID","SetPortraitTexture"}) do
        local value=_G
        for part in string.gmatch(path,"[^.]+") do value=type(value)=="table" and value[part] or nil end
        inventory[path]=type(value)=="function"
    end
    WoWProbeDB.apiAvailability = inventory
    if P.CaptureOperationsAPIs then P.CaptureOperationsAPIs() end
    WoWProbeDB.eventRegistration = P.eventRegistration or {}
    for event, reason in pairs(P.registrationErrors or {}) do errorRecord("event." .. event, reason) end
    binding("health", "UnitHealth/UnitHealthMax")
    binding("target", "UnitExists/UnitName/UnitHealth/UnitHealthMax/UnitReaction")
    binding("facing", "GetPlayerFacing")
end

function P.BuildPacket()
    local p = {}; for i = 1, 128 do p[i] = 0 end
    local function put(offset, value) p[offset + 1] = value end
    local function u16(offset, value)
        value = value or U16; put(offset, value % 256); put(offset + 1, floor(value / 256) % 256)
    end
    local function u32(offset, value)
        value = value or 0; u16(offset, value % 65536); u16(offset + 2, floor(value / 65536))
    end
    local function norm(offset, value) u16(offset, value and floor(value * 65534 + 0.5)) end
    local failures, flags, caps, knownFlags = 0, 0, 0, 0
    local function failed(mask) if floor(failures / mask) % 2 == 0 then failures = failures + mask end end
    local function section(name, mask, fn)
        local ok, a, b, c = pcall(fn)
        if not ok then invalid(name, a); if mask then failed(mask) end; return nil end
        return a, b, c
    end
    local dead, deadOK = boolean("UnitIsDead", UnitIsDead, "player")
    local ghost, ghostOK = boolean("UnitIsGhost", UnitIsGhost, "player")
    local combat, combatOK = boolean("UnitAffectingCombat", UnitAffectingCombat, "player")
    if dead then flags = flags + 1 end; if ghost then flags = flags + 2 end; if combat then flags = flags + 4 end
    if deadOK then knownFlags = knownFlags + 1 else failed(1) end
    if ghostOK then knownFlags = knownFlags + 2 else failed(1) end
    if combatOK then knownFlags = knownFlags + 4 else failed(1) end
    local merchant, merchantOK = windowState("MerchantFrame", MerchantFrame, P.merchantKnown, P.merchantOpen)
    local loot, lootOK = windowState("LootFrame", LootFrame, P.lootKnown, P.lootOpen)
    if merchantOK then knownFlags = knownFlags + 32; if merchant then flags = flags + 32 end end
    if lootOK then knownFlags = knownFlags + 64; if loot then flags = flags + 64 end end
    local now, clockKnown = rawTime()
    local bagFullKnown = P.eventRegistration and P.eventRegistration.UI_ERROR_MESSAGE == true and type(ERR_INV_FULL) == "string" and clockKnown
    if bagFullKnown then
        knownFlags = knownFlags + 128
        if P.bagFullUntil and now < P.bagFullUntil then flags = flags + 128 end
    else invalid("bagFull", "UI_ERROR_MESSAGE observation, ERR_INV_FULL or plugin clock unavailable"); failed(4) end

    local health, healthRestricted = section("health", 1, function() return readPercent("UnitHealth", UnitHealth, UnitHealthMax, "player") end)
    if health ~= nil then caps = caps + 4 elseif not healthRestricted then failed(1) end
    put(8, health or 255)
    local power, powerType, powerRestricted = section("power", 1, function()
        local name, current, maximum
        if type(UnitPower) == "function" and type(UnitPowerMax) == "function" then
            name, current, maximum = "UnitPower", UnitPower, UnitPowerMax
            binding("power", "UnitPower/UnitPowerMax")
        else
            name, current, maximum = "UnitMana", UnitMana, UnitManaMax
            binding("power", "UnitMana/UnitManaMax")
        end
        local ok, kind = call("UnitPowerType", UnitPowerType, "player")
        if not ok or not integer(kind, 254) then kind = 255 end
        local value, restricted = readPercent(name, current, maximum, "player")
        return value, kind, restricted
    end)
    if power ~= nil then caps = caps + 8 elseif not powerRestricted then failed(1) end
    put(9, power or 255); put(11, powerType or 255)

    local target = section("target", 2, function()
        local result = { health = 255, reaction = 255, name = "" }
        local exists, known = boolean("UnitExists", UnitExists, "target")
        if not known then failed(2); return result end
        knownFlags = knownFlags + 8
        if not exists then knownFlags = knownFlags + 16; return result end
        flags = flags + 8
        local targetDead, knownDead = boolean("UnitIsDead", UnitIsDead, "target")
        if targetDead then
            flags = flags + 16
            local good,guid=pcall(UnitGUID,"target")
            if good and P.RecordTargetDeath then P.RecordTargetDeath(P.HashUTF8(guid)) end
        end
        if knownDead then knownFlags = knownFlags + 16 else failed(2) end
        local h, restricted = readPercent("UnitHealth", UnitHealth, UnitHealthMax, "target")
        if h ~= nil then result.health = h elseif not restricted then failed(2) end
        local ok, name = call("UnitName", UnitName, "target")
        if ok and type(name) == "string" and #name > 0 then
            result.name = P.UTF8Truncate(name, 32)
            if #result.name == 0 then invalid("UnitName", "Name contains no valid UTF8 prefix"); failed(2) end
        else if ok then invalid("UnitName") end; failed(2) end
        local reactionOK, reaction = call("UnitReaction", UnitReaction, "player", "target")
        if reactionOK and integer(reaction, 8) then result.reaction = reaction end
        return result
    end) or { health = 255, reaction = 255, name = "" }
    -- Commit capability only after the whole target section returned safely.
    if #target.name > 0 then caps = caps + 32 end
    put(10, target.health); put(123, target.reaction)

    local facing = section("facing", nil, function()
        local ok, angle = call("GetPlayerFacing", GetPlayerFacing)
        if ok and finite(angle) and angle >= 0 and angle <= 2 * pi then return angle end
        if ok then invalid("GetPlayerFacing") end
    end)
    if facing ~= nil then caps = caps + 2 end
    norm(16, facing and facing / (2 * pi))
    local free = section("bags", 4, bags)
    if free ~= nil then caps = caps + 16 else failed(4) end; u16(18, free)
    local map = section("map", 8, function() return mapState(ghost) end) or { id = 0, mode = 0, failed = true }
    if map.x ~= nil then caps = caps + 1 end; if map.mode ~= 0 then caps = caps + 64 end
    if map.cx ~= nil then caps = caps + 128 end; if map.failed then failed(8) end
    norm(12, map.x); norm(14, map.y); u32(20, map.id); norm(24, map.cx); norm(26, map.cy); put(122, map.mode)

    local zone = section("zone", 8, function()
        local fn, name = GetRealZoneText, "GetRealZoneText"
        if type(fn) ~= "function" then fn, name = GetZoneText, "GetZoneText" end
        local ok, value = call(name, fn)
        if ok and type(value) == "string" then return P.UTF8Truncate(value, 32) end
        return ""
    end) or ""
    local function text(offset, value, max)
        value = P.UTF8Truncate(value, max)
        for i = 1, #value do put(offset + i - 1, string.byte(value, i)) end
        return #value
    end
    put(40, text(42, target.name, 32)); put(41, text(74, zone, 32))
    local client = WoWProbeDB.client
    text(106, client.version, 16); u32(28, client.build); u32(32, client.interface)
    u32(36, floor(rawTime() * 1000) % U32)
    put(0, 87); put(1, 80); put(2, 49); put(3, 1); u16(4, P.sequence)
    put(6, flags); put(7, caps); put(124, failures); put(125, knownFlags)
    local a, b = 0, 0
    for i = 1, 126 do a = (a + p[i]) % 255; b = (b + a) % 255 end
    put(126, a); put(127, b)
    WoWProbeDB.capabilities = { position = map.x ~= nil, facing = facing ~= nil, health = health ~= nil,
        power = power ~= nil, bags = free ~= nil, targetName = #target.name > 0, mapIdentity = map.mode ~= 0, corpse = map.cx ~= nil }
    WoWProbeDB.lastPacket = { sequence = P.sequence, flags = flags, knownFlags = knownFlags, capabilities = caps, readFailures = failures,
        mapId = map.id, mapMode = map.mode, health = health or 255, power = power or 255, powerType = powerType or 255,
        freeSlots = free or U16, targetName = target.name, zone = zone, pluginSeconds = rawTime() }
    return p
end

-- WC3 uses only public, passive APIs. In particular legacy GetPlayerMapPosition
-- is a PLAYER API and must never be used to invent enemy coordinates.
local function strictBool(value, nilFalse)
    if value == true or value == 1 then return true, true end
    if value == false or value == 0 or (value == nil and nilFalse) then return false, true end
    return false, false
end
local function combatBool(name, fn, ...)
    local ok,value=call(name,fn,...)
    if not ok then return nil end
    local result,known=strictBool(value,true)
    if known then return result end
    invalid(name,"Invalid boolean result");return nil
end
local function completeString(value)
    return type(value)=="string" and #value>0 and P.UTF8Truncate(value,#value)==value
end
function P.HashUTF8(value)
    if not completeString(value) then return nil end
    local h=5381
    for i=1,#value do h=(h*33+string.byte(value,i))%U32 end
    return h==0 and 1 or h
end
local function actionSlot(index)
    -- .action is the effective slot maintained by Blizzard's ActionButton code,
    -- including page/bonus bars. Do not assume physical key n means slot n.
    local button
    if type(GetActionButtonForID)=="function" then
        local ok,b=call("GetActionButtonForID",GetActionButtonForID,index)
        if not ok then return nil end
        button=b
    else button=_G["ActionButton"..index] end
    if not button then return nil end
    if integer(button.action,65534) and button.action>0 then return button.action end
    local fn=ActionButton_CalculateAction or ActionButton_GetPagedID
    if type(fn)=="function" then
        local ok,slot=call("ActionButton effective slot",fn,button)
        if ok and integer(slot,65534) and slot>0 then return slot end
    end
    return nil
end
local function actionState(slot)
    if not slot then return nil end
    local present=combatBool("HasAction",HasAction,slot)
    if present==nil then return nil end
    if not present then return false,false end
    local ok,start,duration,enabled=call("GetActionCooldown",GetActionCooldown,slot)
    if not ok or not finite(start) or start<0 or not finite(duration) or duration<0 then return nil end
    local enabledValue,enabledKnown=strictBool(enabled,false)
    local usableOK,usable=call("IsUsableAction",IsUsableAction,slot)
    local usableValue,usableKnown=strictBool(usable,true)
    local now,clockKnown=rawTime()
    if not enabledKnown or not usableOK or not usableKnown or not clockKnown then return nil end
    return enabledValue and (duration==0 or start+duration<=now),usableValue
end
local function castState(name,fn)
    if type(fn)~="function" then invalid(name,"API unavailable");return nil end
    local values={pcall(fn,"player")}
    if not values[1] then invalid(name,values[2]);return nil end
    if values[2]==nil then return false,0 end
    if not completeString(values[2]) then return nil end
    -- Modern: name,text,texture,startMS,endMS. Legacy adds rank before displayName.
    local start,finish
    if finite(values[5]) and finite(values[6]) then start,finish=values[5],values[6]
    elseif finite(values[6]) and finite(values[7]) then start,finish=values[6],values[7] end
    if not start or start<0 or not finish or finish<start or finish<=0 then return nil end
    return true,floor(finish)%U32
end
local function skinName()
    local fn=type(C_Spell)=="table" and C_Spell.GetSpellName or GetSpellInfo
    local ok,name=call("Skinning localized spell name",fn,8613)
    if ok and completeString(name) then return name end
end
local function skinState()
    local label=completeString(UNIT_SKINNABLE_LEATHER) and UNIT_SKINNABLE_LEATHER or UNIT_SKINNABLE
    if not completeString(label) then return nil end
    if type(C_TooltipInfo)=="table" and type(C_TooltipInfo.GetUnit)=="function" then
        local ok,data=pcall(C_TooltipInfo.GetUnit,"target")
        if not ok or type(data)~="table" or type(data.lines)~="table" or #data.lines==0 then return nil end
        for _,line in ipairs(data.lines) do
            local text=line.leftText
            if text~=nil and type(text)~="string" then return nil end
            if text then
                text=string.gsub(string.gsub(text,"|c%x%x%x%x%x%x%x%x",""),"|r","")
                if text==label or string.find(text,label,1,true)==1 then return true end
            end
        end
        return false
    end
    local tip=P.skinTooltip
    if not tip then
        local ok,frame=call("Create skin tooltip",CreateFrame,"GameTooltip","WoWProbeSkinTooltip",UIParent,"GameTooltipTemplate")
        if not ok then return nil end
        tip=frame;P.skinTooltip=frame
    end
    for _,name in ipairs({"SetOwner","ClearLines","SetUnit","NumLines","GetName","Hide"}) do
        if type(tip[name])~="function" then return nil end
    end
    tip:SetOwner(UIParent,"ANCHOR_NONE");tip:ClearLines()
    local set=tip:SetUnit("target")
    if set==false then tip:Hide();return nil end
    local count,name=tip:NumLines(),tip:GetName()
    if not integer(count,100) or count==0 or type(name)~="string" then tip:Hide();return nil end
    local found=false
    for i=1,count do
        local line=_G[name.."TextLeft"..i]
        if not line or type(line.GetText)~="function" then tip:Hide();return nil end
        local text=line:GetText()
        if text~=nil and type(text)~="string" then tip:Hide();return nil end
        if text==label then found=true end
    end
    tip:Hide();return found
end
local function portraitState()
    local frame,texture=P.portraitPanel,P.portraitTexture
    if frame then frame:Hide() end
    if not frame or not texture or type(SetPortraitTexture)~="function" or type(texture.GetTexture)~="function" then return nil end
    local r=WoWProbeDB.renderer
    if not r or not r.valid or WoWProbeDB.visible==false or r.physicalWidth<896 or r.physicalHeight<72 then return nil end
    -- A dedicated passive reference avoids the default TargetFrame portrait,
    -- which can be covered by the WC3 grid. Clear first so a failed/no-op API
    -- never leaves the previous target's image marked as a current portrait.
    texture:SetTexture(nil)
    SetPortraitTexture(texture,"target")
    local source=texture:GetTexture()
    if not ((type(source)=="string" and #source>0) or (finite(source) and source>0)) then return nil end
    frame:Show()
    -- ScalePanel anchors these UI units to exact physical client pixels.
    return {832,8,64,64}
end
function P.ReadTrueshot()
    if WoWProbeDB and WoWProbeDB.disableTrueshot then return 0 end
    if type(UnitClass)~="function" then return 0 end
    local _,class=UnitClass("player")
    if class~="HUNTER" then return 0 end
    local modern=C_UnitAuras and C_UnitAuras.GetAuraDataByIndex
    if not modern and type(UnitBuff)~="function" then return 0 end
    for i=1,40 do
        local name,id
        if modern then
            local data=modern("player",i,"HELPFUL")
            if not data then return 4 end
            name,id=data.name,data.spellId
        else
            name=UnitBuff("player",i)
            if name==nil then return 4 end
        end
        if type(name)~="string" or name=="" then return 0 end
        if name=="强击光环" or name=="強擊光環" or name=="Trueshot Aura" or id==19506 or id==20905 or id==20906 then return 12 end
    end
    return 4
end
function P.BuildCombatPacket(core)
    local p={};for i=1,128 do p[i]=0 end
    local function put(offset,value) p[offset+1]=value end
    local function u16(offset,value) value=value or U16;put(offset,value%256);put(offset+1,floor(value/256)%256) end
    local function u32(offset,value) value=value or 0;u16(offset,value%65536);u16(offset+2,floor(value/65536)) end
    local function norm(offset,value) u16(offset,value and floor(value*65534+0.5)) end
    local function section(name,fn)
        local ok,a,b,c,d=pcall(fn)
        if ok then return a,b,c,d end
        invalid("combat."..name,a);return nil
    end
    core=core or P.BuildPacket()
    local function has(n,mask) return floor(n/mask)%2==1 end
    local caps,flags,extra=0,0,0
    local exists=has(core[126],8) and has(core[7],8)
    if not exists and P.portraitPanel then P.portraitPanel:Hide() end
    put(0,87);put(1,67);put(2,51);put(3,P.riposteEnabled and 8 or 7);u16(4,core[5]+core[6]*256)
    put(16,P.rangeSlot);norm(12,nil);norm(14,nil)
    if exists then
        local guid,token=section("identity",function()
            local ok,value=call("UnitGUID",UnitGUID,"target")
            if ok then return value,P.HashUTF8(value) end
        end)
        P.trackedTargetToken=token
        if token then caps=caps+1;u32(8,token) end
        local nameHash=section("fullName",function()
            local ok,name=call("UnitName (full)",UnitName,"target")
            if ok then return P.HashUTF8(name) end
        end)
        if nameHash then extra=extra+4;u32(44,nameHash) end
        local attack,player=section("attack",function()
            local a=combatBool("UnitCanAttack",UnitCanAttack,"player","target")
            local b=combatBool("UnitIsPlayer",UnitIsPlayer,"target")
            if b==false and type(UnitPlayerControlled)=="function" then
                b=combatBool("UnitPlayerControlled",UnitPlayerControlled,"target")
            end
            if type(guid)=="string" and (guid:match("^Player%-") or guid:match("^Pet%-")) then b=true end
            if a~=nil and b~=nil then return a,b end
        end)
        if attack~=nil then caps=caps+2;if attack then flags=flags+1 end;if player then flags=flags+2 end end
        local ownership=0
        local denied=section("targetClaim",function()
            if type(UnitIsTapDenied)=="function" then return combatBool("UnitIsTapDenied",UnitIsTapDenied,"target") end
            if type(UnitIsTapped)=="function" and type(UnitIsTappedByPlayer)=="function" then
                local tapped=combatBool("UnitIsTapped",UnitIsTapped,"target")
                local mine=combatBool("UnitIsTappedByPlayer",UnitIsTappedByPlayer,"target")
                if tapped~=nil and mine~=nil then return tapped and not mine end
            end
        end)
        if denied~=nil then ownership=ownership+1;if denied then ownership=ownership+2 end end
        local fighting=section("targetCombat",function()if type(UnitAffectingCombat)=="function" then return combatBool("UnitAffectingCombat(target)",UnitAffectingCombat,"target") end end)
        if fighting~=nil then ownership=ownership+4;if fighting then ownership=ownership+8 end end
        local victim=section("targetVictim",function()if type(UnitIsUnit)=="function" then return combatBool("UnitIsUnit(targettarget,player)",UnitIsUnit,"targettarget","player") end end)
        if victim~=nil then ownership=ownership+16;if victim then ownership=ownership+32 end end
        -- A non-player victim can be another player; identify our own pet explicitly.
        local petVictim=section("targetPetVictim",function()if type(UnitIsUnit)=="function" then return combatBool("UnitIsUnit(targettarget,pet)",UnitIsUnit,"targettarget","pet") end end)
        if petVictim~=nil and not (victim and petVictim) then ownership=ownership+64;if petVictim then ownership=ownership+128 end end
        put(79,ownership)
        local range=section("range",function()
            local slot=actionSlot(P.rangeSlot)
            if slot then
                local ok,value=call("IsActionInRange",IsActionInRange,slot,"target")
                if ok then local result,known=strictBool(value,false);if known then return result end end
            end
            -- WC3 range belongs to the selected action. Interaction proximity
            -- cannot prove that a melee or ranged skill can actually hit.
            -- Restricted action range remains unknown; /dist and /rez expose
            -- interaction proximity separately without changing that meaning.
            return nil
        end)
        if range~=nil then caps=caps+4;if range then flags=flags+4 end end
        local x,y=section("targetPosition",function()
            if core[123]~=1 or not has(core[8],64) or not has(core[8],1) or type(C_Map)~="table" then return nil end
            local ok,id=call("C_Map.GetBestMapForUnit(target)",C_Map.GetBestMapForUnit,"target")
            local playerMap=core[21]+core[22]*256+core[23]*65536+core[24]*16777216
            if not ok or not integer(id,U32-1) or id==0 or id~=playerMap then return nil end
            local success,v=call("C_Map.GetPlayerMapPosition(target)",C_Map.GetPlayerMapPosition,id,"target")
            if success then local a,b=vectorXY("targetPosition",v);if coordinates(a,b) then return a,b end end
        end)
        if x~=nil then caps=caps+8;norm(12,x);norm(14,y) end
        local loot=section("loot",function()
            if not token then return nil end
            local ok,hasLoot,canLoot=call("CanLootUnit",CanLootUnit,guid)
            if not ok then return nil end
            -- MayReturnNothing means unavailable, unlike legacy nil-false predicates.
            local a,ak=strictBool(hasLoot,false);local b,bk=strictBool(canLoot,false)
            if ak and bk then return a and b end
        end)
        if loot~=nil then caps=caps+16;if loot then flags=flags+8 end end
        local skin=section("skinTooltip",skinState)
        if skin~=nil then caps=caps+32;if skin then flags=flags+16 end end
        -- Only readable identity is reported. Never measure restricted nameplate frames.
        local hovered=section("targetHover",function()
            if not token or type(UnitIsUnit)~="function" then return nil end
            local value=UnitIsUnit("mouseover","target")
            if value==true or value==1 then return true end
            if value==false or value==0 then return false end
        end)
        if hovered~=nil then put(125,hovered and 3 or 1) end
        local rect=section("portrait",portraitState)
        if rect then extra=extra+1;for i=1,4 do u16(46+i*2,rect[i]) end end
    end
    local cast,channel,finish=section("cast",function()
        local a,ae=castState("UnitCastingInfo",UnitCastingInfo)
        local b,be=castState("UnitChannelInfo",UnitChannelInfo)
        if a~=nil and b~=nil and not (a and b) then return a,b,a and ae or (b and be or 0) end
    end)
    if cast~=nil then caps=caps+64;if cast then flags=flags+32 end;if channel then flags=flags+64 end;u32(20,finish) end
    local known,ready,usable=0,0,0
    local rangeKnown,inRange,repeatKnown,repeating,ranged,melee=0,0,0,0,0,0
    for i=1,4 do
        local slot=actionSlot(i);local bit=2^(i-1)
        if slot then
            if exists then
                local value=section("actionRange"..i,function()
                    local ok,v=call("IsActionInRange",IsActionInRange,slot,"target")
                    if ok then local b,k=strictBool(v,false);if k then return b end end
                end)
                if value~=nil then rangeKnown=rangeKnown+bit;if value then inRange=inRange+bit end end
            end
            local active=section("autoRepeat"..i,function()
                if type(IsAutoRepeatAction)=="function" then return combatBool("IsAutoRepeatAction",IsAutoRepeatAction,slot) end
            end)
            if active~=nil then repeatKnown=repeatKnown+bit;if active then repeating=repeating+bit end end
            local kind=section("actionDistanceType"..i,function()
                local ok,action,id=call("GetActionInfo",GetActionInfo,slot)
                if not ok or action~="spell" then return nil end
                if id==6603 then return "melee" end
                if id==75 or id==5019 then return "ranged" end
                local maxRange
                if type(C_Spell)=="table" and type(C_Spell.GetSpellInfo)=="function" then
                    local success,info=pcall(C_Spell.GetSpellInfo,id);if success and type(info)=="table" then maxRange=info.maxRange end
                elseif type(GetSpellInfo)=="function" then
                    local success,name,rank,icon,time,minRange,maximum=pcall(GetSpellInfo,id);if success then maxRange=maximum end
                end
                if finite(maxRange) and maxRange>0 then return maxRange<=5 and "melee" or "ranged" end
            end)
            if kind=="ranged" then ranged=ranged+bit elseif kind=="melee" then melee=melee+bit end
        end
        local r,u=section("action"..i,function() return actionState(actionSlot(i)) end)
        if r~=nil then local mask=2^(i-1);known=known+mask;if r then ready=ready+mask end;if u then usable=usable+mask end end
    end
    put(121,rangeKnown+16*inRange);put(122,repeatKnown+16*repeating);put(123,ranged);put(124,melee)
    -- WC3 v4 adds key 7 range and keys 5/6/7 cooldown/usability, including GCD.
    -- All action queries use the effective slot on the current action page.
    local extraKnown,extraRange=0,0
    for i=5,7 do
        local slot=actionSlot(i)
        local bit=2^(i-1)
        local r,u=section("action"..i,function() return actionState(slot) end)
        if r~=nil then known=known+bit;if r then ready=ready+bit end;if u then usable=usable+bit end end
        if exists and slot then
            local value=section("actionRange"..i,function()
                local ok,v=call("IsActionInRange",IsActionInRange,slot,"target")
                if ok then local b,k=strictBool(v,false);if k then return b end end
            end)
            if value~=nil then extraKnown=extraKnown+bit;if value then extraRange=extraRange+bit end end
        end
    end
    -- WC3 v8: bit 128 is reserved for verified Riposte on main button 10/key 0.
    -- Wrong spell, macro, binding or unknown API state must never enable priority input.
    local rr,ru,rk,ri=section("riposte",function()
        if not P.riposteEnabled then return nil end
        local slot=actionSlot(10)
        if not slot then return nil end
        local ok,kind,id=call("GetActionInfo(10)",GetActionInfo,slot)
        local keyOK,k1,k2=call("GetBindingKey(ACTIONBUTTON10)",GetBindingKey,"ACTIONBUTTON10")
        if not ok or kind~="spell" or not keyOK or (k1~="0" and k2~="0") then return nil end
        local nameFn=type(C_Spell)=="table" and C_Spell.GetSpellName or GetSpellInfo
        local nameOK,name=call("Riposte name",nameFn,id)
        if not nameOK or (name~="还击" and name~="Riposte" and name~="還擊") then return nil end
        local r,u=actionState(slot)
        if r==nil then return nil end
        local rangeOK,value=call("IsActionInRange(10)",IsActionInRange,slot,"target")
        local inRange,rangeKnown=strictBool(value,false)
        return r,u,exists and rangeOK and rangeKnown,exists and rangeOK and rangeKnown and inRange
    end)
    if rr~=nil then known=known+128;if rr then ready=ready+128 end;if ru then usable=usable+128 end end
    if rk then extraKnown=extraKnown+128;if ri then extraRange=extraRange+128 end end
    if known~=0 then caps=caps+128 end
    put(17,known);put(18,ready);put(19,usable)
    put(123,ranged+extraKnown);put(124,melee+extraRange)
    local rangeNow,rangeClock=rawTime()
    if exists and P.trackedTargetToken and rangeClock and P.rangeErrorToken==P.trackedTargetToken and P.rangeErrorUntil and rangeNow<P.rangeErrorUntil then
        put(125,p[126]+4)
    end
    if exists and rangeClock and P.facingToken and P.facingToken==P.trackedTargetToken and rangeNow<P.facingUntil then
        put(3,9);put(125,p[126]+64)
    end
    -- WC3 v6 also distinguishes a dead, currently absent pet from a dismissed pet.
    local petFlags=section("petState",function()
        local present=combatBool("UnitExists(pet)",UnitExists,"pet")
        if present==nil then return nil end
        local dead=combatBool("UnitIsDead(pet)",UnitIsDead,"pet")
        if not present then
            local now,known=rawTime()
            return (dead==true or known and P.petDeadUntil and now<P.petDeadUntil) and 40 or 8
        end
        if dead==nil then return nil end
        if not dead then P.petDeadUntil=nil end
        return dead and 56 or 24
    end)
    if petFlags then put(125,p[126]+petFlags) end
    local events=P.eventRegistration or {};local counters=P.counters
    if events.UNIT_FLAGS and events.UNIT_HEALTH then
        extra=extra+32;u32(57,P.lastDeathToken or 0);u32(61,P.targetDeaths or 0)
    end
    if events.LOOT_OPENED and events.LOOT_CLOSED then extra=extra+8;u32(24,counters.lootOpened);u32(28,counters.lootClosed) end
    if events.UNIT_SPELLCAST_SUCCEEDED and events.UNIT_SPELLCAST_FAILED and events.UNIT_SPELLCAST_INTERRUPTED then
        extra=extra+16;u32(32,counters.castSuccess);u32(36,counters.castFailed)
    end
    local localized=section("skinName",skinName)
    if events.UNIT_SPELLCAST_SUCCEEDED and localized then extra=extra+2;u32(40,counters.skinSuccess) end
    if type(ChatEdit_GetActiveWindow)=="function" or ChatFrame1EditBox then
        local ok,open=pcall(function()
            local edit=type(ChatEdit_GetActiveWindow)=="function" and ChatEdit_GetActiveWindow() or nil
            if edit and edit:IsShown() and edit:HasFocus() then return true end
            for i=1,NUM_CHAT_WINDOWS or 10 do
                local candidate=_G["ChatFrame"..i.."EditBox"]
                if candidate and candidate:IsShown() and candidate:HasFocus() then return true end
            end
            return false
        end)
        if ok and type(open)=="boolean" then put(65,open and 3 or 1) end
    end
    if events.CHAT_MSG_COMBAT_XP_GAIN and type(COMBATLOG_XPGAIN_FIRSTPERSON)=="string" then
        u32(66,P.killCreditNameHash or 0);u32(70,P.killCredits or 0);put(74,1)
    end
    section("quickBindings",function()
        local ok,kind,id=call("GetActionInfo(7)",GetActionInfo,7)
        local keyOK,key=call("GetBindingKey(ACTIONBUTTON7)",GetBindingKey,"ACTIONBUTTON7")
        if ok and keyOK then
            local spellOK,name=call("Skin action spell name",type(C_Spell)=="table" and C_Spell.GetSpellName or GetSpellInfo,id)
            local correct=kind=="spell" and spellOK and name==localized and key=="7"
            put(75,correct and 3 or 1)
        end
        local itemOK,itemKind,item=call("GetActionInfo(12)",GetActionInfo,12)
        if itemOK and itemKind=="item" then
            local countOK,count=call("Food item count",type(C_Item)=="table" and C_Item.GetItemCount or GetItemCount,item)
            if countOK and integer(count,U16-1) then put(76,1);u16(77,count) end
        elseif itemOK then put(76,1);u16(77,0) end
    end)
    if type(P.ReadGoodsGossip)=="function" then
        local ok,gossip,rect=pcall(P.ReadGoodsGossip)
        if ok then put(80,gossip or 0);if gossip==7 and rect then for i=1,4 do u16(79+i*2,rect[i]) end end end
    end
    if type(P.ReadDurability)=="function" then local ok,flags,value=pcall(P.ReadDurability);if ok then put(89,flags or 0);u16(90,value or 0) end end
    if type(P.ReadRepairState)=="function" then local ok,flags,rect,cost,money=pcall(P.ReadRepairState);if ok then put(92,flags or 0);if rect then for i=1,4 do u16(91+i*2,rect[i]) end end;u32(101,cost or 0);u32(105,money or 0) end end
    if P.eventRegistration and P.eventRegistration.COMBAT_LOG_EVENT_UNFILTERED then
        put(109,1);u32(110,P.meleeHitToken or 0);u32(114,P.meleeHits or 0)
    end
    if type(IsStealthed)=="function" then local ok,value=pcall(IsStealthed);if ok and type(value)=="boolean" then put(118,value and 3 or 1) end end
    local auraOK,auraFlags=pcall(P.ReadTrueshot)
    if auraOK then put(118,(p[119] or 0)+auraFlags) end
    local petOK,attacked=pcall(function()
        return UnitAffectingCombat("pet") and UnitIsUnit("pettargettarget","pet")
            and not UnitIsPlayer("pettarget") and UnitCanAttack("player","pettarget")
    end)
    if petOK and attacked==true then put(118,(p[119] or 0)+32) end
    local safe,protected=pcall(function()
        if not UnitExists("pettarget") or not UnitCanAttack("player","pettarget") then return false end
        return UnitIsPlayer("pettarget") or (type(UnitPlayerControlled)=="function" and UnitPlayerControlled("pettarget"))
    end)
    if safe and protected then put(118,(p[119] or 0)+64) end
    if exists and rangeClock and P.closeToken and P.closeToken==P.trackedTargetToken and rangeNow<P.closeUntil then
        put(118,(p[119] or 0)+16)
    end
    -- Query the current character each frame; another character's saved bindings are not evidence.
    if type(GetBindingKey)=="function" then
        local ok,first,second=pcall(GetBindingKey,"INTERACTTARGET")
        if ok and (first==nil or type(first)=="string") and (second==nil or type(second)=="string") then
            put(119,(first=="F" or second=="F") and 3 or 1)
        end
    end
    if type(GetCVar)=="function" then
        local ok,value=pcall(GetCVar,"autoInteract")
        if ok and (value=="0" or value=="1") then put(120,value=="1" and 3 or 1) end
    end
    put(6,caps);put(7,flags);put(56,extra)
    local a,b=0,0;for i=1,126 do a=(a+p[i])%255;b=(b+a)%255 end;put(126,a);put(127,b)
    WoWProbeDB.lastCombatPacket={sequence=p[5]+p[6]*256,capabilities=caps,flags=flags,extraKnown=extra,
        rangeSlot=P.rangeSlot,targetToken=p[9]+p[10]*256+p[11]*65536+p[12]*16777216,
        knownActions=known,readyActions=ready,usableActions=usable}
    return p
end
function P.BuildPackets()
    local core=P.BuildPacket();return core,P.BuildCombatPacket(core),P.BuildOperationsPacket and P.BuildOperationsPacket(core) or nil
end

function P.ScalePanel()
    P.rendererReady = false
    if not P.panel then return false end
    WoWProbeDB.renderer = {valid = false}
    local width, height, source
    if type(GetPhysicalScreenSize) == "function" then
        local success, w, h = call("GetPhysicalScreenSize", GetPhysicalScreenSize)
        if success then width, height, source = w, h, "GetPhysicalScreenSize" end
    else
        local success, resolution = call("GetCVar(gxResolution)", GetCVar, "gxResolution")
        if success and type(resolution) == "string" then
            local w, h = string.match(resolution, "^%s*(%d+)%s*[xX]%s*(%d+)%s*$")
            width, height, source = tonumber(w), tonumber(h), "GetCVar(gxResolution)"
        end
    end
    local ok, parentScale = call("UIParent.GetEffectiveScale", UIParent and UIParent.GetEffectiveScale, UIParent)
    if ok and finite(parentScale) and parentScale > 0 and integer(width, 100000) and width > 0 and integer(height, 100000) and height > 0 then
        -- Blizzard PixelUtil: physicalPixels = uiUnits * effectiveScale / (768 / physicalHeight).
        local pixelScale = 768 / height
        P.panel:SetScale(pixelScale / parentScale)
        P.panel:ClearAllPoints(); P.panel:SetPoint("TOPLEFT", UIParent, "TOPLEFT", 8, -8)
        if P.combatPanel then
            P.combatPanel:SetScale(pixelScale / parentScale)
            P.combatPanel:ClearAllPoints();P.combatPanel:SetPoint("TOPLEFT",UIParent,"TOPLEFT",280,-8)
        end
        if P.portraitPanel then
            P.portraitPanel:SetScale(pixelScale/parentScale)
            P.portraitPanel:ClearAllPoints();P.portraitPanel:SetPoint("TOPLEFT",UIParent,"TOPLEFT",832,-8)
        end
        if P.operationsPanel then
            P.operationsPanel:SetScale(pixelScale/parentScale);P.operationsPanel:ClearAllPoints();P.operationsPanel:SetPoint("TOPLEFT",UIParent,"TOPLEFT",552,-8)
            if width<808 or WoWProbeDB.visible==false then P.operationsPanel:Hide() else P.operationsPanel:Show() end
        end
        WoWProbeDB.renderer = {valid = true, effectiveScale = pixelScale, parentScale = parentScale,
            physicalWidth = width, physicalHeight = height, resolutionSource = source,
            cellPixels = 8, widthPixels = 256, heightPixels = 96}
        P.rendererReady = true
        return true
    end
    invalid("renderer", "Cannot establish physical screen dimensions and pixel scale")
    P.panel:Hide()
    if P.combatPanel then P.combatPanel:Hide() end
    if P.portraitPanel then P.portraitPanel:Hide() end
    if P.operationsPanel then P.operationsPanel:Hide() end
    return false
end
local function createPanel()
    local panel = CreateFrame("Frame", "WoWProbePanel", UIParent)
    P.panel = panel
    panel:SetWidth(256); panel:SetHeight(96); panel:SetFrameStrata("TOOLTIP"); panel:EnableMouse(false)
    P.cells = {}
    for i = 0, 383 do
        local t = panel:CreateTexture(nil, "OVERLAY")
        t:SetWidth(8); t:SetHeight(8)
        t:SetPoint("TOPLEFT", panel, "TOPLEFT", (i % 32) * 8, -floor(i / 32) * 8)
        P.cells[i + 1] = t
    end
    P.label = panel:CreateFontString(nil, "OVERLAY", "GameFontNormalSmall")
    P.label:SetPoint("TOPLEFT", panel, "TOPLEFT", 0, -100)
    P.label:SetText("WoWProbe WP1 | read-only | /wowprobe info")
    local combat=CreateFrame("Frame","WoWProbeCombatPanel",UIParent)
    P.combatPanel=combat
    combat:SetWidth(256);combat:SetHeight(96);combat:SetFrameStrata("TOOLTIP");combat:EnableMouse(false)
    P.combatCells={}
    for i=0,383 do
        local t=combat:CreateTexture(nil,"OVERLAY");t:SetWidth(8);t:SetHeight(8)
        t:SetPoint("TOPLEFT",combat,"TOPLEFT",(i%32)*8,-floor(i/32)*8);P.combatCells[i+1]=t
    end
    local label=combat:CreateFontString(nil,"OVERLAY","GameFontNormalSmall")
    label:SetPoint("TOPLEFT",combat,"TOPLEFT",0,-100);label:SetText("WoWProbe WC3 | read-only | /wowprobe range 1..4")
    local reference=CreateFrame("Frame","WoWProbePortraitReference",UIParent)
    P.portraitPanel=reference;reference:SetWidth(64);reference:SetHeight(64);reference:SetFrameStrata("TOOLTIP");reference:EnableMouse(false)
    local texture=reference:CreateTexture(nil,"ARTWORK");texture:SetWidth(64);texture:SetHeight(64)
    texture:SetPoint("TOPLEFT",reference,"TOPLEFT",0,0);P.portraitTexture=texture;reference:Hide()
    if P.CreateOperationsPanel then P.CreateOperationsPanel() end
    -- Native StatusBars can render restricted values without Lua inspecting or
    -- doing arithmetic on them. These optional gauges are visual observations;
    -- WP1 keeps its original unknown value and capability bits.
    P.vitalBars={}
    for i=1,2 do
        local bar=CreateFrame("StatusBar",nil,panel)
        if type(bar.SetMinMaxValues)=="function" and type(bar.SetValue)=="function" then
            bar:SetPoint("TOPLEFT",panel,"TOPLEFT",2,-(120+(i-1)*18))
            bar:SetWidth(200);bar:SetHeight(10);bar:SetFrameStrata("TOOLTIP");bar:EnableMouse(false)
            bar:SetStatusBarTexture("Interface\\Buttons\\WHITE8X8")
            bar:SetStatusBarColor(i==1 and 0 or 0,i==1 and 1 or 0,i==1 and 0 or 1,1)
            local bg=bar:CreateTexture(nil,"BACKGROUND");bg:SetAllPoints(bar);bg:SetColorTexture(.125,.125,.125,1)
            for side=0,1 do
                local marker=bar:CreateTexture(nil,"OVERLAY");marker:SetWidth(2);marker:SetHeight(10)
                marker:SetPoint("TOPLEFT",bar,"TOPLEFT",side==0 and -2 or 200,0)
                marker:SetColorTexture(side==0 and 1 or 0,side==0 and 0 or 1,1,1)
            end
            P.vitalBars[i]=bar
        end
    end
    local ready = P.ScalePanel()
    if WoWProbeDB.visible == false or not ready then panel:Hide() else panel:Show() end
    if WoWProbeDB.visible == false or not ready then combat:Hide() else combat:Show() end
    if P.operationsPanel and (WoWProbeDB.visible==false or not ready) then P.operationsPanel:Hide() end
end
function P.RenderPacket(packet, cells)
    cells=cells or P.cells
    for i = 1, 128 do
        local byte = packet[i]
        for n = 0, 2 do
            local r = floor(byte / (2 ^ (n * 3))) % 2
            local g = floor(byte / (2 ^ (n * 3 + 1))) % 2
            local b = n == 2 and 0 or floor(byte / (2 ^ (n * 3 + 2))) % 2
            local cell = cells[(i - 1) * 3 + n + 1]
            if type(cell.SetColorTexture) == "function" then cell:SetColorTexture(r, g, b, 1)
            else cell:SetTexture(r, g, b, 1) end
        end
    end
end
local function update()
    if not P.rendererReady and not P.ScalePanel() then return false end
    if P.vitalBars then
        for i,bar in pairs(P.vitalBars) do
            local good=pcall(function()
                if i==1 then bar:SetMinMaxValues(0,UnitHealthMax("player"));bar:SetValue(UnitHealth("player"))
                else bar:SetMinMaxValues(0,UnitPowerMax("player"));bar:SetValue(UnitPower("player")) end
            end)
            if good and WoWProbeDB.visible~=false then bar:Show() else bar:Hide() end
        end
    end
    local ok, packet = pcall(P.BuildPacket)
    if ok then
        local rendered, reason = pcall(P.RenderPacket, packet)
        if not rendered then
            errorRecord("renderer",reason);if P.panel then P.panel:Hide() end;if P.combatPanel then P.combatPanel:Hide() end
            if P.portraitPanel then P.portraitPanel:Hide() end
            if P.operationsPanel then P.operationsPanel:Hide() end
            return false
        end
        -- Failure of the optional extension must not break old WP1 readers.
        local built,combat=pcall(P.BuildCombatPacket,packet)
        if built then
            local good,why=pcall(P.RenderPacket,combat,P.combatCells)
            if not good then errorRecord("combat.renderer",why);if P.combatPanel then P.combatPanel:Hide() end
            elseif P.combatPanel and WoWProbeDB.visible~=false then P.combatPanel:Show() end
        else errorRecord("combat.packet",combat);if P.combatPanel then P.combatPanel:Hide() end end
        if P.BuildOperationsPacket then
            local built,operations=pcall(P.BuildOperationsPacket,packet)
            if built then
                local good,why=pcall(P.RenderPacket,operations,P.operationsCells)
                if not good then errorRecord("operations.renderer",why);if P.operationsPanel then P.operationsPanel:Hide() end
                elseif P.operationsPanel and WoWProbeDB.visible~=false and WoWProbeDB.renderer.physicalWidth>=808 then P.operationsPanel:Show() end
            else errorRecord("operations.packet",operations);if P.operationsPanel then P.operationsPanel:Hide() end end
        end
        return true
    else
        -- A partially updated grid must never remain a seemingly live packet.
        errorRecord("packet", packet); if P.panel then P.panel:Hide() end
        if P.combatPanel then P.combatPanel:Hide() end
        if P.portraitPanel then P.portraitPanel:Hide() end
        if P.operationsPanel then P.operationsPanel:Hide() end
        return false
    end
end
function P.Tick(_, elapsed)
    if not P.initialized or not finite(elapsed) or elapsed < 0 then return end
    P.elapsed = P.elapsed + elapsed
    local steps = floor((P.elapsed + 0.00000001) / 0.2)
    if steps > 0 then
        P.elapsed = P.elapsed - steps * 0.2
        P.sequence = (P.sequence + steps) % 65536
        update()
    end
end
local function printLine(text)
    if DEFAULT_CHAT_FRAME and type(DEFAULT_CHAT_FRAME.AddMessage) == "function" then
        pcall(DEFAULT_CHAT_FRAME.AddMessage, DEFAULT_CHAT_FRAME, "|cffffffffWoWProbe:|r " .. text)
    end
end
function P.ResetDiagnostics()
    local visible = type(WoWProbeDB) == "table" and WoWProbeDB.visible ~= false
    WoWProbeDB = { schema = 1, addonVersion = "0.5.18", visible = visible, rangeSlot=P.rangeSlot, errors = {}, bindings = {}, capabilities = {} }
    readClient(); captureBindings(); captureAPIs(); if P.panel then P.ScalePanel() end
end
function P.Command(command)
    if command=="aura off" or command=="aura on" then
        WoWProbeDB=WoWProbeDB or {}
        WoWProbeDB.disableTrueshot=command=="aura off"
        printLine(command);return
    end
    local argument=string.match(command or "","^%s*%S+%s+(%S+)%s*$")
    command = string.lower(string.match(command or "", "^%s*(%S*)") or "")
    if command == "riposte" then
        if argument~="on" and argument~="off" then printLine("Usage: /wowprobe riposte on|off");return end
        P.riposteEnabled=argument=="on"
        update();printLine(P.riposteEnabled and "Riposte telemetry enabled (WC3 v8)." or "Riposte telemetry disabled (WC3 v7 compatibility).")
    elseif command == "hide" then
        WoWProbeDB.visible = false;if P.panel then P.panel:Hide() end;if P.combatPanel then P.combatPanel:Hide() end
        if P.portraitPanel then P.portraitPanel:Hide() end
        if P.operationsPanel then P.operationsPanel:Hide() end
    elseif command == "show" then
        WoWProbeDB.visible = true; P.ScalePanel(); if update() and P.panel then P.panel:Show() end
    elseif command == "reset" then
        P.ResetDiagnostics(); update(); printLine("Diagnostic report reset; saved on logout or /reload.")
    elseif command == "range" then
        local slot=tonumber(argument)
        if integer(slot,4) and slot>=1 then P.rangeSlot=slot;WoWProbeDB.rangeSlot=slot;update()
        else printLine("Range slot must be 1..4: /wowprobe range 2") end
    elseif command == "errors" then
        local errors = type(WoWProbeDB) == "table" and WoWProbeDB.errors or nil
        if type(errors) ~= "table" then printLine("errors: none recorded")
        else
            local any = false
            for key, item in pairs(errors) do
                any = true
                if type(item) == "table" then
                    printLine(string.format("ERR %s count=%s last=%s msg=%s", tostring(key), tostring(item.count), tostring(item.lastTime), tostring(item.message)))
                else
                    printLine("ERR " .. tostring(key) .. " = " .. tostring(item))
                end
            end
            if not any then printLine("errors: none recorded") end
        end
    elseif command == "info" then
        captureBindings(); update()
        local c, last = WoWProbeDB.client, WoWProbeDB.lastPacket or {}
        printLine(string.format("client %s build %d interface %d; packet WP1 seq %d; capabilities %d; known flags %d; failures %d; map mode %d.",
            c.version, c.build, c.interface, P.sequence, last.capabilities or 0, last.knownFlags or 0, last.readFailures or 0, last.mapMode or 0))
        printLine("SavedVariables: WoWProbeDB (build, detected APIs, key bindings, errors). Real game verification is still required.")
    elseif command == "actions" then
        -- Read-only bar 1 dump: slot -> spell/item/macro name (Midnight C_Spell API first).
        local lines = {}
        local spellName = function(id)
            if C_Spell and C_Spell.GetSpellInfo then
                local ok, info = pcall(C_Spell.GetSpellInfo, id)
                if ok and type(info) == "table" then return info.name end
                if ok and type(info) == "string" then return info end
                return nil
            end
            local ok, name = pcall(GetSpellInfo, id)
            return ok and name or nil
        end
        local itemName = function(id)
            if C_Spell and C_Spell.GetItemInfo then
                local ok, name = pcall(C_Spell.GetItemInfo, id)
                if ok then return name end
            end
            local ok2, name2 = pcall(GetItemInfo, id)
            return ok2 and name2 or nil
        end
        for slot=1,12 do
            local ok, t, id = pcall(GetActionInfo, slot)
            if ok and id then
                if t == "spell" then
                    lines[#lines+1] = string.format("slot %d: spell id=%s name=%s", slot, tostring(id), tostring(spellName(id)))
                elseif t == "item" then
                    lines[#lines+1] = string.format("slot %d: item id=%s name=%s", slot, tostring(id), tostring(itemName(id)))
                elseif t == "macro" then
                    local okm, txt = pcall(GetActionText, slot)
                    lines[#lines+1] = string.format("slot %d: macro %s", slot, tostring(okm and txt or "?"))
                else
                    lines[#lines+1] = string.format("slot %d: type=%s id=%s", slot, tostring(t), tostring(id))
                end
            end
        end
        WoWProbeDB.actionsDump = lines
        if #lines == 0 then printLine("No actions found on bar 1 slots 1-12.") end
        for i=1,#lines do printLine(lines[i]) end
    elseif command == "rez" then
        -- A passive snapshot, including on legacy clients without C_Timer.
        -- Targeting, interaction and gossip selection belong to the explicitly
        -- armed external runner, never to this telemetry AddOn.
        local core,combat,operations = P.BuildPackets()
        local function has(n,mask) return floor(n/mask)%2==1 end
        local function word(packet,offset) return packet[offset+1]+packet[offset+2]*256 end
        local function state(value,known) if not known then return "unknown" end return value and "true" or "false" end
        local knownFlags,flags=core[126],core[7]
        local caps=operations and word(operations,6) or 0
        local operationFlags=operations and word(operations,8) or 0
        local near,nearKnown=false,false
        local ok,value=call("CheckInteractDistance(3)",CheckInteractDistance,"target",3)
        if ok then
            local readable,result,known=pcall(strictBool,value,false)
            if readable then near,nearKnown=result,known end
        end
        local report={dead_known=has(knownFlags,1),dead=has(flags,1),ghost_known=has(knownFlags,2),ghost=has(flags,2),
            target_known=has(knownFlags,8),target_exists=has(flags,8),target_name=WoWProbeDB.lastPacket.targetName,
            interaction_known=nearKnown,interaction_near=near,
            release_known=has(caps,1),release_visible=has(operationFlags,1),release_enabled=has(operationFlags,2),
            resurrect_known=has(caps,2),resurrect_visible=has(operationFlags,4),resurrect_enabled=has(operationFlags,8)}
        WoWProbeDB.rezDiagnostics=report
        printLine("rez (read-only): dead="..state(report.dead,report.dead_known).." ghost="..state(report.ghost,report.ghost_known)..
            " target="..state(report.target_exists,report.target_known).." name="..tostring(report.target_name))
        printLine("interaction proximity="..state(near,nearKnown).."; this is not the selected skill range.")
        printLine("release visible="..state(report.release_visible,report.release_known).." enabled="..state(report.release_enabled,report.release_known)..
            "; resurrect visible="..state(report.resurrect_visible,report.resurrect_known).." enabled="..state(report.resurrect_enabled,report.resurrect_known))
    elseif command == "dist" then
        -- One-shot read-only probe of every distance/identity API on the current target.
        -- Used to find a feedback channel the tainted client still exposes.
        local function probe(label, fn, ...)
            local ok, a = pcall(fn, ...)
            printLine(label .. " ok=" .. tostring(ok) .. " val=" .. tostring(a))
        end
        local okName, name = pcall(UnitName, "target")
        local slot = actionSlot(P.rangeSlot)
        printLine("dist: target=" .. tostring(okName and name) .. " exists=" .. tostring(UnitExists and UnitExists("target")) ..
            " rangeSlot=" .. tostring(P.rangeSlot) .. " actionSlot=" .. tostring(slot))
        probe("IsActionInRange", function() if slot then return IsActionInRange(slot, "target") end return "no slot" end)
        probe("CheckInteractDistance(3)", CheckInteractDistance, "target", 3)
        probe("CheckInteractDistance(2)", CheckInteractDistance, "target", 2)
        probe("CheckInteractDistance(1)", CheckInteractDistance, "target", 1)
        probe("UnitInRange", UnitInRange, "target")
        probe("UnitCanAttack", UnitCanAttack, "player", "target")
        probe("UnitLevel", UnitLevel, "target")
        probe("UnitHealth", UnitHealth, "target")
        probe("UnitHealthMax", UnitHealthMax, "target")
        probe("GetActionInfo(1)", GetActionInfo, 1)
    else printLine("Commands: /wowprobe show | hide | info | reset | range 1..4 | errors | actions | dist | rez. Read-only status; no actions or key bindings are changed.") end
end
function P.Initialize()
    if P.initialized then return end
    local visible = type(WoWProbeDB) ~= "table" or WoWProbeDB.visible ~= false
    local old = type(WoWProbeDB) == "table" and WoWProbeDB or {}
    local previous = { client = old.client, errors = old.errors, lastPacket = old.lastPacket,
        bindings = old.bindings, keyBindings = old.keyBindings, apiAvailability = old.apiAvailability }
    WoWProbeDB = old; WoWProbeDB.visible = visible
    if integer(old.rangeSlot,4) and old.rangeSlot>=1 then P.rangeSlot=old.rangeSlot end
    WoWProbeDB.previousSession = previous
    WoWProbeDB.schema, WoWProbeDB.addonVersion = 1, "0.5.18"
    WoWProbeDB.errors, WoWProbeDB.bindings, WoWProbeDB.capabilities = {}, {}, {}
    readClient(); captureBindings(); captureAPIs()
    local ok, reason = pcall(createPanel)
    if not ok then errorRecord("renderer", reason); printLine("Panel could not be created; inspect WoWProbeDB.errors.") end
    P.initialized = true
    update()
end
function P.RecordTargetDeath(token)
    if token and token~=0 and token~=P.lastDeathToken then
        P.lastDeathToken=token;P.targetDeaths=((P.targetDeaths or 0)+1)%U32
        if P.targetDeaths==0 then P.targetDeaths=1 end
    end
end
function P.RecordKillCredit(message)
    if type(message)~="string" then return end
    WoWProbeDB.lastCombatXPMessage=message
    local format=COMBATLOG_XPGAIN_FIRSTPERSON
    if type(format)~="string" then return end
    local a,b=string.find(format,"%%s")
    if not a then return end
    local separator=string.match(string.sub(format,b+1),"^(.-)%%d")
    if not separator or separator=="" then return end
    local function escape(value)return (string.gsub(value,"([%(%)%.%%%+%-%*%?%[%]%^%$])","%%%1")) end
    local name=string.match(message,"^"..escape(string.sub(format,1,a-1)).."(.-)"..escape(separator).."%d")
    if not name or name=="" then return end
    P.killCreditNameHash=P.HashUTF8(name);P.killCredits=((P.killCredits or 0)+1)%U32
    if P.killCredits==0 then P.killCredits=1 end
end
function P.OnEvent(_, event, ...)
    if event == "ADDON_LOADED" then
        if (...) == "WoWProbe" then P.Initialize() end
        return
    end
    if not P.initialized then return end
    if event=="COMBAT_LOG_EVENT_UNFILTERED" then
        local function recordSwing(_,kind,_,source,_,_,_,destination)
            if kind~="SWING_DAMAGE" or source~=UnitGUID("player") or destination~=UnitGUID("target") then return end
            local token=P.HashUTF8(destination)
            if not token or token==0 then return end
            P.meleeHitToken=token;P.meleeHits=((P.meleeHits or 0)+1)%U32
            if P.meleeHits==0 then P.meleeHits=1 end
        end
        if type(CombatLogGetCurrentEventInfo)=="function" then recordSwing(CombatLogGetCurrentEventInfo()) else recordSwing(...) end
    end
    if event=="CHAT_MSG_COMBAT_XP_GAIN" then P.RecordKillCredit((...)) end
    if event=="UNIT_FLAGS" or event=="UNIT_HEALTH" then
        local unit=(...)
        local ok,dead=pcall(UnitIsDead,unit)
        local safe,value=pcall(function()return ok and dead==true end)
        if safe and value then
            local good,guid=pcall(UnitGUID,unit)
            local hashed=good and P.HashUTF8(guid)
            if hashed and (unit=="target" or hashed==P.trackedTargetToken) then P.RecordTargetDeath(hashed) end
        end
    end
    if P.OperationsEvent then P.OperationsEvent(event,...) end
    if event == "MERCHANT_SHOW" then P.merchantOpen, P.merchantKnown = true, true
    elseif event == "MERCHANT_CLOSED" then P.merchantOpen, P.merchantKnown = false, true
    elseif event == "LOOT_OPENED" then P.lootOpen, P.lootKnown = true, true;P.counters.lootOpened=(P.counters.lootOpened+1)%U32
    elseif event == "LOOT_CLOSED" then P.lootOpen, P.lootKnown = false, true;P.counters.lootClosed=(P.counters.lootClosed+1)%U32
    elseif event == "UNIT_SPELLCAST_SUCCEEDED" then
        local unit,second,third,fourth,fifth=...
        if unit=="player" then
            P.counters.castSuccess=(P.counters.castSuccess+1)%U32
            local localized=skinName()
            local id=type(third)=="number" and third or fifth
            local name=type(third)=="string" and second or nil
            if integer(id,U32-1) then
                local fn=type(C_Spell)=="table" and C_Spell.GetSpellName or GetSpellInfo
                local ok,value=call("Succeeded spell name",fn,id)
                if ok then name=value end
            end
            if localized and name==localized then P.counters.skinSuccess=(P.counters.skinSuccess+1)%U32 end
        end
    elseif event == "UNIT_SPELLCAST_FAILED" or event=="UNIT_SPELLCAST_INTERRUPTED" then
        if (...)=="player" then P.counters.castFailed=(P.counters.castFailed+1)%U32 end
    elseif event == "UI_ERROR_MESSAGE" then
        local first, second = ...
        local message = type(second) == "string" and second or first
        local deadPet=type(message)=="string" and (message==SPELL_FAILED_PET_DEAD or message==ERR_PET_SPELL_DEAD or message=="你的宠物已经死亡。" or message=="你的宠物已经死亡" or message=="你的宠物已死亡。" or message=="你的宠物已死亡" or message=="Your pet is dead.")
        if deadPet then local now,known=rawTime();if known then P.petDeadUntil=now+120 end end
        if type(ERR_INV_FULL) == "string" and message == ERR_INV_FULL then P.bagFullUntil = rawTime() + 5 end
        local tooFar=type(message)=="string" and (message==SPELL_FAILED_OUT_OF_RANGE or message==ERR_OUT_OF_RANGE or message==ERR_SPELL_OUT_OF_RANGE or message=="距离太远。" or message=="距离太远" or message=="距离不足。" or message=="距离不足")
        if type(message)=="string" and (message==SPELL_FAILED_UNIT_NOT_INFRONT or message==ERR_BADATTACKFACING or message==SPELL_FAILED_NOT_INFRONT or message:find("面朝错误",1,true) or message:find("面向错误",1,true) or message:find("必须面向目标",1,true) or message:find("你面对的方向不对",1,true)) then
            local now,known=rawTime();local ok,guid=call("UnitGUID",UnitGUID,"target")
            if known and ok and guid then P.facingToken=P.HashUTF8(guid);P.facingUntil=now+0.65 end
        end
        if type(message)=="string" and (message==SPELL_FAILED_TOO_CLOSE or message==ERR_TOO_CLOSE or message:find("目标过于接近",1,true) or message:find("目标太近",1,true) or message:find("目标过近",1,true)) then
            local now,known=rawTime();local ok,guid=call("UnitGUID",UnitGUID,"target")
            if known and ok and guid then P.closeToken=P.HashUTF8(guid);P.closeUntil=now+2 end
        end
        if tooFar then
            local now,clockKnown=rawTime();local ok,guid=call("UnitGUID",UnitGUID,"target");local token=ok and P.HashUTF8(guid)
            if clockKnown and token then P.rangeErrorToken=token;P.rangeErrorUntil=now+2 end
        end
    elseif event == "UPDATE_BINDINGS" then captureBindings()
    elseif event == "UI_SCALE_CHANGED" or event == "DISPLAY_SIZE_CHANGED" then P.ScalePanel()
    elseif event == "PLAYER_ENTERING_WORLD" then
        P.merchantOpen, P.lootOpen, P.bagFullUntil = false, false, nil
        P.closeToken=nil;P.facingToken=nil
        P.rangeErrorUntil,P.rangeErrorToken,P.petDeadUntil=nil,nil,nil
        P.merchantKnown, P.lootKnown = false, false
        P.ScalePanel()
    elseif event == "PLAYER_LOGOUT" then captureBindings(); update() end
end

SLASH_WOWPROBE1 = "/wowprobe"
SlashCmdList["WOWPROBE"] = P.Command
-- This driver remains visible when the data panel is hidden, preserving its heartbeat.
local driver = CreateFrame("Frame")
P.driver = driver
driver:SetScript("OnEvent", function(...) local ok, reason = pcall(P.OnEvent, ...); if not ok then errorRecord("event", reason) end end)
driver:SetScript("OnUpdate", P.Tick)
for _, event in ipairs({"ADDON_LOADED", "PLAYER_ENTERING_WORLD", "PLAYER_LOGOUT", "UPDATE_BINDINGS", "UI_SCALE_CHANGED", "DISPLAY_SIZE_CHANGED", "MERCHANT_SHOW", "MERCHANT_CLOSED", "LOOT_OPENED", "LOOT_CLOSED", "UI_ERROR_MESSAGE", "UNIT_SPELLCAST_SUCCEEDED", "UNIT_SPELLCAST_FAILED", "UNIT_SPELLCAST_INTERRUPTED", "BAG_UPDATE", "ITEM_LOCK_CHANGED", "UNIT_FLAGS", "UNIT_HEALTH", "CHAT_MSG_COMBAT_XP_GAIN"}) do
    local ok, reason = pcall(driver.RegisterEvent, driver, event)
    P.eventRegistration = P.eventRegistration or {}; P.eventRegistration[event] = ok
    if not ok then P.registrationErrors = P.registrationErrors or {}; P.registrationErrors[event] = tostring(reason) end
end
do
    local ok,reason=pcall(driver.RegisterEvent,driver,"COMBAT_LOG_EVENT_UNFILTERED")
    P.eventRegistration.COMBAT_LOG_EVENT_UNFILTERED=ok
    if not ok then P.registrationErrors=P.registrationErrors or {};P.registrationErrors.COMBAT_LOG_EVENT_UNFILTERED=tostring(reason) end
end
