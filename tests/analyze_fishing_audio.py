"""Offline research only. No game input. Requires numpy; never labels unknown audio as negative."""
import argparse,json,wave,hashlib
from pathlib import Path
import numpy as np
p=argparse.ArgumentParser()
p.add_argument('--wave',required=True);p.add_argument('--templates',required=True);p.add_argument('--output',required=True)
a=p.parse_args()
with wave.open(a.wave) as w:
    assert w.getframerate()==16000 and w.getnchannels()==1 and w.getsampwidth()==2
    x=np.frombuffer(w.readframes(w.getnframes()),dtype='<i2').astype(float)/32768
frames=np.lib.stride_tricks.sliding_window_view(x,320)[::160]
rms=np.sqrt(np.mean(frames**2,axis=1))
spectrum=np.abs(np.fft.rfft(frames*np.hamming(320),512))**2
edges=np.ceil(100*78**(np.arange(17)/16)*512/16000).astype(int)
features=np.stack([np.log10(np.maximum(1e-30,rms*rms*1e-10)+spectrum[:,edges[b]:edges[b+1]].mean(axis=1)) for b in range(16)],axis=1)
def match(f,t,smooth=5):
    if smooth>1:
        f=np.lib.stride_tricks.sliding_window_view(f,smooth,axis=0).mean(axis=2)
        t=np.lib.stride_tricks.sliding_window_view(t,smooth,axis=0).mean(axis=2)
    windows=np.lib.stride_tricks.sliding_window_view(f,len(t),axis=0).transpose(0,2,1)
    windows=windows-windows.mean(axis=1,keepdims=True)
    t=t-t.mean(axis=0,keepdims=True)
    return np.einsum('ntb,tb->n',windows,t)/np.maximum(1e-20,np.linalg.norm(windows,axis=(1,2))*np.linalg.norm(t))
def peaks(scores,gap=30,limit=8):
    values=scores.copy();out=[]
    for _ in range(limit):
        i=int(np.argmax(values))
        if values[i]<0:break
        out.append({'start_s':round(i*.01,3),'score':round(float(values[i]),5)})
        values[max(0,i-gap):i+gap+1]=-2
    return out
data=json.loads(Path(a.templates).read_text(encoding='utf-8-sig'))
old=[]
for t in data['templates']:
    if t['kind']!='bite':continue
    scores=match(features,np.array(t['values']).reshape(-1,16))
    old.append({'name':t['name'],'duration_s':(t['frames']-1)*.01+.02,'matches':peaks(scores)})
# Compare lengths with leave-overlap-out matching: no same-segment score allowed.
anchors=sorted(set(int(round(t['matches'][0]['start_s']*100)) for t in old))
comparisons=[]
for length in [12,30,50,80,100]:
    for anchor in anchors:
        start=max(0,min(len(features)-length,anchor-length//3))
        scores=match(features,features[start:start+length])
        scores[max(0,start-length):min(len(scores),start+length+1)]=-2
        comparisons.append({'frames':length,'duration_s':(length-1)*.01+.02,
          'reference_start_s':start*.01,'nonoverlap_matches':peaks(scores,gap=length,limit=3)})
result={'source_sha256':hashlib.sha256(Path(a.wave).read_bytes()).hexdigest(),
 'duration_s':len(x)/16000,'limitations':['No annotated cast/background negatives available.',
 'Non-overlap matches are exploratory, not confirmed independent bites.',
 'Template training self-matches are not accuracy measurements.'],
 'old_templates':old,'longer_context_comparison':comparisons}
out=Path(a.output);out.mkdir(parents=True,exist_ok=True)
(out/'analysis.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf8')
# Standalone overview: relative RMS and frequency-time map, no dB gate.
width,height=1100,480;parts=[f'<svg xmlns="http://www.w3.org/2000/svg" width="{width}" height="{height}"><rect width="100%" height="100%" fill="white"/>']
parts+=['<text x="40" y="22" font-size="16">Reference audio: relative energy and 16 frequency bands (not bite labels)</text>']
for i in range(0,len(features),2):
 for b in range(16):
    v=float(np.clip((features[i,b]+5)/6,0,1));parts.append(f'<rect x="{40+i/len(features)*1020:.2f}" y="{230+(15-b)*12}" width="2.2" height="12" fill="rgb({int(255*v)},40,{int(255*(1-v))})"/>')
pts=' '.join(f'{40+i/len(rms)*1020:.2f},{200-v/max(rms)*150:.2f}' for i,v in enumerate(rms))
parts.append(f'<polyline points="{pts}" fill="none" stroke="#1565c0" stroke-width="1"/>')
for sec in range(11):
 xx=40+sec/(len(x)/16000)*1020
 parts.append(f'<text x="{xx:.1f}" y="454" font-size="12">{sec}s</text>')
parts.append('</svg>');(out/'overview.svg').write_text(''.join(parts),encoding='utf8')
print(json.dumps({'duration':len(x)/16000,'old':old,'comparison':comparisons},ensure_ascii=False))
