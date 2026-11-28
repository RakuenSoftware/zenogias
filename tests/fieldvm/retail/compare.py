# SPDX-License-Identifier: AGPL-3.0-only
import os
import json,re,collections,struct
exec(open('fdis.py').read())
probe=json.load(open('probe_lengths.json'))
src=open(os.environ.get('NOAH_OPCODES','/home/virant/dev/wol/xeno/Noah/NoahLib/field/fieldDebugger/atelOpcodes.cpp')).read()
noah={}
for m in re.finditer(r'(m_opcode|m_extendedOpcode)\[(0x[0-9a-fA-F]+)\](.*?);',src,re.S):
    t,op,body=m.groups();size=1
    for a in re.finditer(r'\.addArgument(\w+)\((.*?)\)|\.addSignControlByte\(\)',body):
        kind=a.group(1) or 'Control'; size+=1 if kind in ['Byte','Character','PC','TriggerIndex','Control'] else 2
    key=('fe' if t=='m_extendedOpcode' else '')+f'{int(op,16):02x}'
    noah[key]=size+(1 if t=='m_extendedOpcode' else 0)
def static(addr):
    ins=list(md.disasm(blob(addr,600*4),addr));found=set();seenjr=False
    for k,i in enumerate(ins):
        if seenjr and i.mnemonic=='addiu' and i.op_str.startswith('$sp, $sp, -'):break
        if i.mnemonic=='jr' and i.op_str=='$ra':seenjr=True
        if i.mnemonic=='sh' and i.op_str.endswith('0xcc($v1)') or i.mnemonic=='sh' and '0xcc(' in i.op_str:
            reg=i.op_str.split(',')[0]
            for j in range(max(0,k-6),k+2):
                p=ins[j]
                if p.mnemonic=='addiu' and p.op_str.startswith(reg+', '+reg+', '):
                    n=int(p.op_str.split(', ')[2],0);found.add(n)
    return found
rows=[]
for key,v in probe.items():
    deltas=[r['delta'] for r in v['runs'].values() if r['returned']]
    ext=key.startswith('fe')
    small=collections.Counter(d for d in deltas if 0<d<48)
    st=static(int(v['handler'],16))
    st={n+(1 if ext else 0) for n in st}
    rows.append((key,v['handler'],dict(small),sorted(deltas),sorted(st),noah.get(key)))
json.dump([dict(op=r[0],handler=r[1],probe=r[2],static=r[4],noah=r[5]) for r in rows],open('compare.json','w'),indent=0)
for r in rows:
    best=max(r[2],key=r[2].get) if r[2] else None
    ok = best is not None and (r[5]==best) and (not r[4] or best in r[4])
    if not ok: print(r[0],r[1],'probe',r[2],'static',r[4],'noah',r[5], 'all',r[3][:4])
