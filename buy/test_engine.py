import datetime as dt
import json
from pathlib import Path
import tempfile
import unittest
import engine

class Tests(unittest.TestCase):
    def test_lua_never_executes(self):
        with self.assertRaises(ValueError): engine.variable(b'X = os.execute("evil")','X')
    def test_binary_escapes(self):
        self.assertEqual(engine.variable(b'X = "\\000\\255\\n\\\\\\\""','X'),b'\x00\xff\n\\"')
    def test_table_and_booleans(self):
        self.assertEqual(engine.variable(b'X = { ["k"] = true, "abc", [3]=0, }','X'),{'k':True,1:b'abc',3:0})
    def test_cbor_binary_map_keys(self):
        self.assertEqual(engine.unpack(b'\xa1\x41m\x19\x01\xf4'),{'m':500})
    def test_cbor_parts(self):
        self.assertEqual(engine.unpack({1:b'\xa1\x41a\x01',2:b'\xa1\x41b\x02','serialized':True}),{'a':1,'b':2})
    def test_cbor_truncated(self):
        with self.assertRaises(ValueError): engine.unpack(b'\xa1\x41m\x19\x01')
    def test_cbor_trailing(self):
        with self.assertRaises(ValueError): engine.unpack(b'\xa0junk')
    def test_money(self):
        self.assertEqual(engine.copper('1.2345',10000),12345)
        for x in ['NaN','Infinity','-1','0.001']:
            with self.assertRaises(ValueError): engine.copper(x)
    def test_filter_budget_dedup_and_sell_source(self):
        with tempfile.TemporaryDirectory() as temp:
            p=Path(temp); day=(dt.date.today()-dt.date(2020,1,1)).days
            scan=p/'Auctionator.lua'
            scan.write_text('AUCTIONATOR_PRICE_DATABASE = { ["PvP Alliance"] = {'+
                '["1"]={ ["m"]=100,["h"]={ ["%s"]=100}},'%day+
                '["gr:1:2"]={ ["m"]=100,["h"]={ ["%s"]=100}},'%day+
                '["2"]={ ["m"]=300,["h"]={ ["%s"]=300}},'%day+
                '["3"]={ ["m"]=1,["h"]={ ["%s"]=1}},'%(day-1)+
                '["4"]={ ["m"]=50,["h"]={ ["%s"]=50}} }}'%day)
            obs=p/'BuyVendorCache.lua';obs.write_text('BuyVendorDB = { ["product"]="wowf",["build"]="1.60.1",["realms"]={ ["PvP Alliance"]={ ["1"]={ ["name"]="Test",["sell"]=110},["2"]={ ["name"]="Other",["sell"]=1000},["4"]={ ["name"]="Unsellable",["sell"]=0} } } }')
            refs=p/'reference.json';refs.write_text(json.dumps({'source':'https://wuxianwow.com/data/items.json','items':{'4':{'id':4,'name':'Reference','sell':50000}}}))
            result=engine.analyze(scan,'PvP Alliance','0.02','10',refs,obs)
            self.assertEqual(len(result['rows']),1)
            row=result['rows'][0];self.assertEqual(row['key'],'1');self.assertEqual(row['profit'],10);self.assertEqual(row['budget_cap'],2)
            self.assertEqual(result['stale'],1)
            self.assertEqual(engine.analyze(scan,'PvP Alliance','0.02','11',refs,obs)['rows'],[])
            self.assertEqual(engine.analyze(scan,'PvP Alliance','0','0',refs,obs)['rows'],[])
            with self.assertRaises(ValueError):engine.analyze(scan,'wrong','1','1',refs,obs)
    def test_other_database_is_rejected(self):
        with tempfile.TemporaryDirectory() as temp:
            p=Path(temp)/'ref.json';p.write_text(json.dumps([{'itemId':1,'name':'Item','tooltipHtml':'Buy 99999 <div class="whtt-sellprice">Sell: <span class="moneysilver">2</span><span class="moneycopper">3</span></div>'}]))
            with self.assertRaises(ValueError): engine.reference_prices(p)
    def test_wuxian_names_sell_and_unique(self):
        with tempfile.TemporaryDirectory() as temp:
            p=Path(temp)/'ref.json';p.write_text(json.dumps({'source':'https://wuxianwow.com/data/items.json','items':{'1':{'id':1,'name':'束缚圣契','sell':10000,'uniq':'唯一'},'2':{'id':3,'name':'Wrong ID','sell':999}}}))
            result=engine.reference_prices(p)
            self.assertEqual(result['1']['name'],'束缚圣契');self.assertEqual(result['1']['sell'],10000)
            self.assertTrue(result['1']['unique']);self.assertNotIn('2',result)
    def test_wrong_game_build_rejected(self):
        with tempfile.TemporaryDirectory() as temp:
            p=Path(temp)/'cache.lua';p.write_text('BuyVendorDB = {["product"]="wow",["build"]="1.15.0",["realms"]={}}')
            with self.assertRaises(ValueError):engine.observed_prices(p,'PvP Alliance')
    def test_reference_optout_unique_cap_and_name(self):
        with tempfile.TemporaryDirectory() as temp:
            p=Path(temp);day=(dt.date.today()-dt.date(2020,1,1)).days
            scan=p/'scan.lua';scan.write_text('AUCTIONATOR_PRICE_DATABASE = {["PvP Alliance"]={["1"]={["m"]=100,["h"]={["%s"]=100}}}}'%day)
            ref=p/'ref.json';ref.write_text(json.dumps({'source':'https://wuxianwow.com/data/items.json','items':{'1':{'id':1,'name':'唯一物品','sell':200,'uniq':'唯一'}}}))
            missing=p/'missing.lua'
            self.assertEqual(engine.analyze(scan,'PvP Alliance','50','1',ref,missing,False)['rows'],[])
            row=engine.analyze(scan,'PvP Alliance','50','1',ref,missing)['rows'][0]
            self.assertEqual(row['budget_cap'],1);self.assertEqual(row['name'],'唯一物品')
            obs=p/'game.lua';obs.write_text('BuyVendorDB = {["product"]="wowf",["build"]="1.60.1",["realms"]={["PvP Alliance"]={["1"]={["name"]="Name",["sell"]=105}}}}')
            row=engine.analyze(scan,'PvP Alliance','50','1',ref,obs)['rows'][0]
            self.assertEqual(row['profit'],5);self.assertEqual(row['source'],'游戏API缓存');self.assertEqual(row['name'],'唯一物品')

if __name__=='__main__':unittest.main()
