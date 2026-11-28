# SPDX-License-Identifier: AGPL-3.0-only
"""Original on-foot damage calculation over an earned card's party and a disc formation; isolated fixtures, never a campaign.
Usage: retail_foot_damage_cases.py disc1.bin fixture-output-directory
Export the fixtures with XenoDomainContracts --foot-damage-export first (FootDamageParity.cs). The party records come
from the card (record +26ch + id*a4h) and become battle entities through the original 80097d5c; the enemies are the
formation's records of the enemy set file (directory 13 file set*2, +32h + type*170h). Each case runs the original
calculation 80094310..8009460c without a function or RNG stub (as retail_ramsus_damage_cases.py does) and compares the
target's result kind (800d2c88 + slot), amount (800d2c54 + slot*4) and the final seed (8005a1fc).
"""
import json,struct,sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parent))
import retail_ai_cases as A
from unicorn.mips_const import *
image=sys.argv[1];O=Path(sys.argv[2]);box=A.Sandbox(image)
fixture=json.loads((O/'fixture.json').read_text());card=(O/fixture['record_file']).read_bytes();tests=json.loads((O/'typed.json').read_text())
records={k:bytes.fromhex(v) for k,v in json.loads((O/'records.json').read_text()).items()}
with A.XenogearsDisc(image) as disc: file=disc.file(disc.dirs[13]+fixture['enemy_set']*2)
ENT=A.ENT;ATK=0x80100000;out=[]
def n(a,v,f='I'):box.w(a,struct.pack('<'+f,v&((1<<(8*struct.calcsize('<'+f)))-1)))
def u(a,f='I'):return struct.unpack('<'+f,box.r(a,struct.calcsize('<'+f)))[0]
def call(a,arg=0):
 box.cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);box.cpu.reg_write(UC_MIPS_REG_RA,A.RETURN);box.cpu.reg_write(UC_MIPS_REG_A0,arg)
 box.cpu.emu_start(a,A.RETURN,count=500000)
 assert box.cpu.reg_read(UC_MIPS_REG_PC)==A.RETURN,hex(box.cpu.reg_read(UC_MIPS_REG_PC))
party=fixture['party'];enemies=fixture['enemies']
def setup():
 box.w(0,box.snapshot);box.w(0x8006d634,card);box.w(ENT,bytes(0x6000))
 for slot,cid in enumerate(party):box.w(ENT+slot*0x170,card[0x26c+cid*0xa4:0x26c+(cid+1)*0xa4]);n(A.FILLED+slot,1,'B')
 n(0x800c34b0,ENT);box.w(0x800d2d24,bytes(party+[127]*(11-len(party))));box.w(A.MOUNT,bytes(96));call(0x80097d5c)
 for e in enemies:
  typ=e['type'];box.w(ENT+e['slot']*0x170,file[0x32+typ*0x170:0x32+(typ+1)*0x170]);n(A.FILLED+e['slot'],1,'B')
stats=None
for c in tests:
 if 'error' in c:print('TYPED_ERROR',c,flush=True);continue
 setup()
 if stats is None:
  stats=[dict(slot=s,attack=u(ENT+s*0x170+0x58,'B'),defence=u(ENT+s*0x170+0x59,'B'),armour=u(ENT+s*0x170+0x2d,'B'),hp=u(ENT+s*0x170+0x4c,'H'),hit=u(ENT+s*0x170+0x5e,'B'),evade=u(ENT+s*0x170+0x5f,'B'),power=u(ENT+s*0x170+0x4,'B')) for s in list(range(len(party)))+[e['slot'] for e in enemies]]
  print('RETAIL_ENTITIES',stats,flush=True)
 a,t=c['actor'],c['target'];raw=records[f"{a}:{c['record']}"]
 # Status variants (FootDamageParity): the attacker's / target's +84h word set on the entity before the calculation.
 if c.get('actor84'):n(ENT+a*0x170+0x84,c['actor84'],'H')
 if c.get('target84'):n(ENT+t*0x170+0x84,c['target84'],'H')
 box.w(ATK,raw);n(0x800c3dfc,ATK);n(0x800c3e00,ENT+a*0x170);n(0x800c3e34,ENT+t*0x170);n(0x800c3e04,a,'B');n(0x800c3e50,t,'B')
 n(0x800d2d6c,ENT+a*0x170+0xa4);n(0x800d2dc8,ENT+t*0x170+0xa4);n(0x800c3d3c,ENT+a*0x170+0x148);n(0x800d2caa,c['record'],'B')
 n(0x800d2c94,1<<t,'H');box.w(A.DAMAGE_TYPE,b'\xff'*11);box.w(A.DAMAGE,bytes(44));n(A.SEED,c['seed'])
 box.cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);box.cpu.reg_write(UC_MIPS_REG_V1,ATK);box.cpu.emu_start(0x80094310,0x8009460c,count=500000)
 assert box.cpu.reg_read(UC_MIPS_REG_PC)==0x8009460c
 r=dict(actor=a,record=c['record'],target=t,seed=c['seed'],actor84=c.get('actor84',0),target84=c.get('target84',0),kind=u(A.DAMAGE_TYPE+t,'b'),amount=u(A.DAMAGE+4*t),finalseed=u(A.SEED))
 r['match']=all(r[k]==c[k] for k in ['kind','amount','finalseed']);r['typed']=(c['kind'],c['amount'],c['finalseed']);out.append(r)
 if not r['match']:print('MISMATCH',r,flush=True)
(O/'native.json').write_text(json.dumps(out,indent=1))
print('FOOT_DAMAGE_NATIVE',len(out),'matches',sum(x['match'] for x in out),'method_only=true')
groups={}
for x in out:groups.setdefault((x['actor'],x['record'],x['target']),[]).append(x)
bits={}
for x in out:
 for side in ('actor84','target84'):
  if x[side]:k=(side,x[side]);m,n_=bits.get(k,(0,0));bits[k]=(m+x['match'],n_+1)
for (side,bit),(m,n_) in sorted(bits.items()):print('STATUS_BIT',side,hex(bit),'matches',m,'of',n_)
for (a,rec,t),rows in sorted(groups.items()):print('SUMMARY actor',a,'record',rec,'target',t,'retail',[(x['kind'],x['amount']) for x in rows],'typed',[x['typed'][:2] for x in rows])
