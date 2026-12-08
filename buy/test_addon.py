"""Optional Lua 5.1 mock validation: python test_addon.py PATH_TO_LUPA_PARENT."""
from pathlib import Path
import sys
sys.path.insert(0,sys.argv[1])
from lupa.lua51 import LuaRuntime
lua=LuaRuntime(unpack_returned_tuples=True)
lua.execute('''
scripts={};SlashCmdList={};version="1.60.1";requests=0
function CreateFrame() frame={SetScript=function(_,k,v)scripts[k]=v end,RegisterEvent=function()end};return frame end
function GetBuildInfo()return version end
function time()return 123456 end
function print()end
C_Timer={After=function(_,fn)fn()end}
Auctionator={Database={db={["1"]={},["gr:1:2"]={},["2"]={},["3"]={}}},EventBus={Register=function(_,f,e) assert(#e==1) end},FullScan={Events={ScanComplete="done"}}}
AUCTIONATOR_PRICE_DATABASE={["PvP Alliance"]=Auctionator.Database.db}
C_Item={GetItemInfo=function(id)
 if id==3 then return nil end
 return "Item"..id,nil,nil,nil,nil,nil,nil,nil,nil,nil,(id==1 and 200 or 0)
end,RequestLoadItemDataByID=function() requests=requests+1 end}
''')
lua.execute((Path(__file__).parent/'addon/BuyVendorCache/BuyVendorCache.lua').read_text(encoding='utf8'))
lua.execute('''
scripts.OnEvent(frame,"PLAYER_LOGIN")
for i=1,20 do scripts.OnUpdate(frame,0.1)end
assert(BuyVendorDB.product=="wowf" and BuyVendorDB.build=="1.60.1")
assert(BuyVendorDB.realms["PvP Alliance"]["1"].sell==200)
assert(BuyVendorDB.realms["PvP Alliance"]["2"].sell==0)
assert(BuyVendorDB.realms["PvP Alliance"]["3"]==nil)
assert(requests==3)
BuyVendorDB=nil;version="1.15.0";SlashCmdList.BUYCACHE();assert(BuyVendorDB==nil)
''')
print('BUY addon Lua 5.1: cache, duplicate IDs, unsellable zero, missing items, retry bound, game version guard passed (mock APIs).')
