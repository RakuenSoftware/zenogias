# SPDX-License-Identifier: AGPL-3.0-only
import os
import json,random,collections
exec(open('compare.py').read().split("rows=[]")[0])
START=0x200
def fills(seed):
    rng = random.Random(seed)
    yield 'zero', bytes(40)
    yield 'imm', bytes([0x00, 0x80] * 20)
    yield 'ff', bytes([0xff] * 40)
    for k in range(5): yield f'rand{k}', bytes(rng.randrange(256) for _ in range(40))
F=dict(fills(1))
table={}
for key,v in probe.items():
    ext=key.startswith('fe'); prefix=bytes([0xfe,int(key[2:],16)]) if ext else bytes([int(key,16)])
    small=collections.Counter(); targets=collections.Counter(); waits=0; fails=0
    for name,r in v['runs'].items():
        if not r['returned']: fails+=1; continue
        d=r['delta']; code=prefix+F[name]
        if d==(1 if ext else 0): waits+=1; continue
        if 0<d<48: small[d]+=1
        t=(START+d)&0xffff
        offs=[k for k in range(1,len(code)-1) if int.from_bytes(code[k:k+2],'little')==t]
        if not (0<d<48) or offs:
            for k in offs: targets[k]+=1
    st=static(int(v['handler'],16)); st={n+(1 if ext else 0) for n in st}
    nbig=sum(1 for r in v['runs'].values() if r['returned'] and not (0<=r['delta']-(1 if ext else 0)<48))
    target=[k for k,c in targets.items() if c>=nbig and nbig>0]
    table[key]=dict(handler=v['handler'],small=dict(small),waits=waits,fails=fails,target=target,static=sorted(st),noah=noah.get(key))
json.dump(table,open('merged.json','w'),indent=0)
for k,t in table.items():
    s=t['small']; best=max(s,key=s.get) if s else None
    if len(s)==1 and (not t['static'] or t['static']==[best]) and not t['fails']: continue
    print(k,t)
