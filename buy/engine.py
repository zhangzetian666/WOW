"""Read-only Auctionator analysis. Never execute SavedVariables as Lua."""
import argparse
import datetime as dt
from decimal import Decimal, InvalidOperation
import json
import re
import struct
from pathlib import Path
import urllib.request


class LuaData:
    def __init__(self, data):
        self.data, self.i = data, 0

    def skip(self):
        while self.i < len(self.data):
            if self.data[self.i:self.i+2] == b'--':
                end = self.data.find(b'\n', self.i)
                self.i = len(self.data) if end < 0 else end + 1
            elif self.data[self.i] in b' \r\n\t;':
                self.i += 1
            else:
                break

    def consume(self, value):
        self.skip()
        if self.data[self.i:self.i+len(value)] != value:
            raise ValueError('Lua data format error at byte %d' % self.i)
        self.i += len(value)

    def value(self, depth=0):
        if depth > 40:
            raise ValueError('Nested data exceeds limit')
        self.skip()
        ch = self.data[self.i:self.i+1]
        if ch in (b'"', b"'"):
            self.i += 1
            out = bytearray()
            while self.i < len(self.data):
                c = self.data[self.i:self.i+1]; self.i += 1
                if c == ch:
                    return bytes(out)
                if c == b'\\':
                    c = self.data[self.i:self.i+1]; self.i += 1
                    if c.isdigit():
                        n = c
                        while len(n) < 3 and self.data[self.i:self.i+1].isdigit():
                            n += self.data[self.i:self.i+1]; self.i += 1
                        out.append(int(n)); continue
                    c = {b'n':b'\n', b'r':b'\r', b't':b'\t', b'a':b'\a', b'b':b'\b', b'f':b'\f', b'v':b'\v'}.get(c,c)
                out.extend(c)
            raise ValueError('Unclosed string')
        if ch == b'{':
            self.i += 1; result = {}; index = 1
            while True:
                self.skip()
                if self.data[self.i:self.i+1] == b'}':
                    self.i += 1; return result
                if self.data[self.i:self.i+1] == b'[':
                    self.i += 1; key = self.value(depth+1); self.consume(b']'); self.consume(b'=')
                    value = self.value(depth+1)
                else:
                    key = index; index += 1; value = self.value(depth+1)
                if isinstance(key, bytes): key = key.decode('utf8')
                result[key] = value
                self.skip()
                if self.data[self.i:self.i+1] in (b',', b';'): self.i += 1
        for token, value in [(b'true', True),(b'false', False),(b'nil', None)]:
            if self.data[self.i:self.i+len(token)] == token:
                self.i += len(token); return value
        match = re.match(rb'-?\d+(?:\.\d+)?', self.data[self.i:])
        if match:
            token = match.group(); self.i += len(token)
            return float(token) if b'.' in token else int(token)
        raise ValueError('Unsupported Lua expression at byte %d (data only)' % self.i)


def variable(data, name):
    m = re.search(rb'(?m)^'+name.encode()+rb'\s*=', data)
    if not m: raise ValueError('Missing '+name)
    reader = LuaData(data); reader.i = m.end()
    return reader.value()


class CBOR:
    def __init__(self, data): self.data, self.i = data, 0
    def take(self, n):
        if n < 0 or self.i+n > len(self.data): raise ValueError('Truncated CBOR')
        result = self.data[self.i:self.i+n]; self.i += n; return result
    def read(self, depth=0):
        if depth > 40: raise ValueError('CBOR nesting exceeds limit')
        head = self.take(1)[0]; kind, extra = head >> 5, head & 31
        if extra < 24: n = extra
        elif extra in (24,25,26,27): n = int.from_bytes(self.take(1 << (extra-24)), 'big')
        else: raise ValueError('Unsupported CBOR encoding')
        if kind == 0: return n
        if kind == 1: return -1-n
        if kind == 2: return self.take(n)
        if kind == 3: return self.take(n).decode('utf8')
        if kind in (4,5) and n > 1000000: raise ValueError('CBOR collection exceeds limit')
        if kind == 4: return {i+1:self.read(depth+1) for i in range(n)}
        if kind == 5:
            result = {}
            for _ in range(n):
                key = self.read(depth+1)
                if isinstance(key, bytes): key = key.decode('utf8')
                result[key] = self.read(depth+1)
            return result
        if kind == 6: return self.read(depth+1)
        if kind == 7 and extra in (20,21,22): return {20:False,21:True,22:None}[extra]
        if kind == 7 and extra == 27: return struct.unpack('>d',n.to_bytes(8,'big'))[0]
        raise ValueError('Unsupported CBOR type')


def unpack(raw):
    if isinstance(raw, bytes):
        reader = CBOR(raw); value = reader.read()
        if reader.i != len(raw): raise ValueError('Trailing CBOR data')
        return unpack(value)
    if not isinstance(raw,dict): raise ValueError('Invalid price database')
    if raw.get('serialized') or 1 in raw:
        result = {}; index = 1
        while index in raw:
            result.update(unpack(raw[index])); index += 1
        return result
    return raw


def load_scan(path, realm):
    path = Path(path)
    if path.stat().st_size > 128*1024*1024: raise ValueError('扫描文件超过128MB，请清理旧记录')
    before = path.stat(); data = path.read_bytes(); after = path.stat()
    if before.st_mtime_ns != after.st_mtime_ns or before.st_size != after.st_size:
        raise ValueError('扫描文件正在更新，请等待 /reload 完成后重试')
    root = variable(data, 'AUCTIONATOR_PRICE_DATABASE')
    realms = [k for k in root if isinstance(k,str) and not k.startswith('__')]
    if realm not in root: raise ValueError('未找到服务器；可选：'+', '.join(realms))
    rows = unpack(root[realm]); prices = {}
    for key, value in rows.items():
        if isinstance(value,bytes): value = unpack(value)
        if not isinstance(value,dict): continue
        if isinstance(key,bytes): key = key.decode('utf8')
        if not isinstance(key,str) or not re.fullmatch(r'(?:gr:)?\d+(?::\d+)?',key): continue
        history = value.get('h',{})
        if not isinstance(history,dict): continue
        days = [int(x) for x in history if str(x).isdigit()]
        price = value.get('m')
        if days and isinstance(price,(int,float)) and not isinstance(price,bool) and price > 0:
            prices[key] = dict(price=price, day=max(days))
    return prices, after.st_mtime, realms


def copper(text, multiplier=1):
    try: value = Decimal(str(text))*multiplier
    except InvalidOperation: raise ValueError('请输入有效数字')
    if not value.is_finite() or value < 0 or value != value.to_integral_value() or value > 10**12:
        raise ValueError('金额必须非负且精确到铜，不能超过一亿金币')
    return int(value)


def reference_prices(path):
    if not Path(path).exists(): return {}
    result = {}
    payload = json.loads(Path(path).read_text(encoding='utf-8-sig'))
    if isinstance(payload,dict) and payload.get('source')=='https://wuxianwow.com/data/items.json' and isinstance(payload.get('items'),dict):
        for key,item in payload['items'].items():
            if not isinstance(item,dict) or str(item.get('id'))!=key: continue
            sell=item.get('sell')
            if isinstance(sell,int) and not isinstance(sell,bool) and sell>=0 and item.get('name'):
                result[key]=dict(name=item['name'],sell=sell,source='无限图鉴参考，购买前核对',unique=bool(item.get('uniq')))
        return result
    raise ValueError('卖价缓存不是无限图鉴专用数据，请点击“更新中文名及参考价”；不使用其他版本参考价')


def observed_prices(path, realm):
    if not Path(path).exists(): return {}
    root = variable(Path(path).read_bytes(),'BuyVendorDB')
    if root.get('product') != b'wowf' or not root.get('build',b'').startswith(b'1.60.'):
        raise ValueError('游戏卖价缓存缺少无限服版本证明，请在无限服重新采集 /buycache 再 /reload')
    servers = root.get('realms',{})
    entries = servers.get(realm,{})
    result = {}
    for key, item in entries.items():
        if not isinstance(item,dict): continue
        sell = item.get('sell'); name = item.get('name',b'')
        if isinstance(sell,(int,float)) and sell >= 0:
            result[str(key)] = dict(name=name.decode('utf8') if isinstance(name,bytes) else name,
                sell=sell,source='游戏API缓存',seen=item.get('seen',0))
    return result


def analyze(scan, realm, gold, minimum, reference, observed, allow_reference=True):
    budget, minimum = copper(gold,10000), copper(minimum)
    prices, saved, realms = load_scan(scan,realm)
    refs = reference_prices(reference)
    actual = observed_prices(observed,realm)
    latest = max((x['day'] for x in prices.values()),default=None)
    today = (dt.date.today()-dt.date(2020,1,1)).days
    result = []; missing = stale = covered = 0; best = {}
    for key,p in prices.items():
        if p['day'] != latest: stale += 1; continue
        ident = key.split(':')[1] if key.startswith('gr:') else key
        # Random suffixes are collapsed by item ID; quantities are never summed.
        if ident not in best or p['price'] < best[ident]['price'] or (p['price']==best[ident]['price'] and key==ident):
            best[ident] = dict(p,key=key)
    for ident,p in best.items():
        # Base-ID game API price is explicit; variants only matched exactly, never inferred.
        vendor = actual.get(p['key']) or (actual.get(ident) if p['key']==ident else None)
        if actual.get(ident,{}).get('sell')==0: vendor=actual[ident]
        if vendor is None and allow_reference: vendor = refs.get(ident)
        if vendor is None: missing += 1; continue
        covered += 1; price = p['price']; gain = vendor['sell']-price
        if gain <= 0 or gain < minimum or price > budget: continue
        name=vendor['name']
        if not re.search('[\u4e00-\u9fff]',name) and ident in refs: name=refs[ident]['name']
        cap=int(budget//price)
        if refs.get(ident,{}).get('unique'): cap=min(cap,1)
        result.append(dict(id=ident,key=p['key'],name=name,buy=price,sell=vendor['sell'],
            profit=gain,roi=round(gain/price*100,4),budget_cap=cap,
            source=vendor['source'],day=p['day'],vendor_seen=vendor.get('seen',0)))
    result.sort(key=lambda r:(-r['profit'],-r['roi'],r['id']))
    warnings = ['数量和各价格档位未保存，预算上限不是可买库存；各行独立使用同一预算，不能合计购买。',
        '仅使用数据库最近一天见过的物品；同一天旧挂单仍可能混入，购买前必须重新搜索。',
        '外部参考卖价不是本机NPC成交确认；随机词缀已按物品ID去重，购买时核对具体物品。']
    if latest != today: warnings.append('警告：数据库最近价格日期不是今天，请完整扫描并 /reload。')
    if not actual: warnings.append('尚未读取到配套插件的游戏卖价；当前只能提供参考候选。')
    return dict(version='1.0.0',realm=realm,saved=dt.datetime.fromtimestamp(saved).isoformat(timespec='seconds'),
        price_date=str(dt.date(2020,1,1)+dt.timedelta(days=latest)) if latest is not None else '无',
        budget=budget,minimum=minimum,total_records=len(prices),latest_items=len(best),covered=covered,
        missing=missing,stale=stale,warnings=warnings,rows=result)


def refresh(path):
    url='https://wuxianwow.com/data/items.json'
    request=urllib.request.Request(url,headers={'User-Agent':'WoWBuy/1.0 (+https://github.com/zhangzetian666/WOW/tree/BUY)','Accept':'application/json'})
    with urllib.request.urlopen(request, timeout=60) as response: data=response.read(40*1024*1024+1)
    if len(data)>40*1024*1024: raise ValueError('参考数据过大')
    parsed=json.loads(data)
    if not isinstance(parsed,dict) or not parsed or not any(isinstance(v,dict) and v.get('id') and v.get('name') and 'sell' in v for v in parsed.values()): raise ValueError('无限图鉴参考数据格式错误')
    target=Path(path);target.parent.mkdir(parents=True,exist_ok=True)
    temp=target.with_suffix('.tmp');temp.write_text(json.dumps(dict(source=url,downloaded=dt.datetime.now().isoformat(timespec='seconds'),items=parsed),ensure_ascii=False),encoding='utf8');temp.replace(target)
    return dict(message='无限图鉴中文名称及参考卖价已更新；仍需游戏内核对。',items=len(parsed))


def main():
    parser=argparse.ArgumentParser();parser.add_argument('--request',required=True);parser.add_argument('--output',required=True)
    args=parser.parse_args()
    try:
        request=json.loads(Path(args.request).read_text(encoding='utf-8-sig'))
        if request.pop('action','analyze')=='refresh': result=refresh(request['reference'])
        else: result=analyze(**request)
        output=dict(ok=True,result=result)
    except Exception as error: output=dict(ok=False,error=str(error))
    Path(args.output).write_text(json.dumps(output,ensure_ascii=False,allow_nan=False),encoding='utf8')


if __name__=='__main__': main()
