# SPDX-License-Identifier: AGPL-3.0-only
import os
import json
m=json.load(open('merged.json'))
out={}
for k,t in m.items():
    ext=k.startswith('fe'); s=t['small']; st=t['static']
    total=sum(s.values())
    best=max(s,key=s.get) if s else None
    p=dict(handler=t['handler'])
    if t['target']:
        p['target']=t['target'][0]
    if best is not None and (len(s)==1 and total>=5):
        p['length']=int(best); p['source']='sandbox'
    elif best is not None and len(s)>1:
        p['length']=None; p['source']='dynamic'; p['observed']=sorted(map(int,s))
    elif len([x for x in st if x>(1 if ext else 0)])==1:
        p['length']=[x for x in st if x>(1 if ext else 0)][0]; p['source']='static'
    elif t['noah']:
        p['length']=t['noah']; p['source']='noah'
    else:
        p['length']=None; p['source']='unknown'
    p['waits']=t['waits']; p['fails']=t['fails']
    out[k]=p
json.dump(out,open('proposal.json','w'),indent=0)
import collections
print(collections.Counter(p['source'] for p in out.values()))
for k,p in out.items():
    if p['source'] in ('unknown','dynamic','noah') or 'target' in p: print(k,p)
