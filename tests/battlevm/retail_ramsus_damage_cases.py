# SPDX-License-Identifier: AGPL-3.0-only
"""Original earned-card damage calculation and Ramsus reaction; isolated fixtures, never a campaign.
Usage: retail_ramsus_damage_cases.py disc1.bin fixture-output-directory
Export fixtures with XenoDomainContracts --ramsus-damage-export first. All original
calculation, post-hit and reaction instructions execute without a function/RNG stub.
"""
import json,struct,sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parent))
import retail_ai_cases as A
from unicorn.mips_const import *
image=sys.argv[1];O=Path(sys.argv[2]);box=A.Sandbox(image)
metadata=json.loads((O/'fixture.json').read_text());card=(O/metadata.get('record_file','earned26-record.raw')).read_bytes();tests=json.loads((O/'typed.json').read_text());records={r['record']:bytes.fromhex(r['raw']) for r in json.loads((O/'records.json').read_text())}
with A.XenogearsDisc(image) as disc: file=disc.file(disc.dirs[13]+90)
tables=struct.unpack_from('<8H',file);table=tables[1];start=table+struct.unpack_from('<H',file,table+4)[0];limit=min([x for x in tables if x>table]+[len(file)]);reaction=file[start:limit]
ENT=A.ENT;ATK=0x80100000;out=[]
def n(a,v,f='I'):box.w(a,struct.pack('<'+f,v&((1<<(8*struct.calcsize('<'+f)))-1)))
def u(a,f='I'):return struct.unpack('<'+f,box.r(a,struct.calcsize('<'+f)))[0]
def call(a,arg=0):
 box.cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);box.cpu.reg_write(UC_MIPS_REG_RA,A.RETURN);box.cpu.reg_write(UC_MIPS_REG_A0,arg)
 box.cpu.emu_start(a,A.RETURN,count=500000)
 assert box.cpu.reg_read(UC_MIPS_REG_PC)==A.RETURN,hex(box.cpu.reg_read(UC_MIPS_REG_PC))
for c in tests:
 box.w(0,box.snapshot);box.w(0x8006d634,card);box.w(ENT,bytes(0x6000));raw=card[0x26c+3*0xa4:0x26c+4*0xa4];box.w(ENT,raw)
 n(0x800c34b0,ENT);box.w(0x800d2d24,bytes([3]+[127]*10));box.w(A.MOUNT,bytes(96));call(0x80097d5c)
 # Exact original enemy data plus its source CountRow1 initialization, isolated method context.
 for slot,typ in [(3,0),(4,1),(5,2),(6,3)]:
  box.w(ENT+slot*0x170,file[0x32+typ*0x170:0x32+(typ+1)*0x170]);n(A.FILLED+slot,1,'B')
 n(ENT+4*0x170+0x4c,350,'H');n(ENT+4*0x170+0x4e,400,'H');n(ENT+4*0x170+0x56,9,'B');n(A.FILLED,1,'B')
 raw=records[c['record']];box.w(ATK,raw);n(0x800c3dfc,ATK);n(0x800c3e00,ENT);n(0x800c3e34,ENT+4*0x170);n(0x800c3e04,0,'B');n(0x800c3e50,4,'B')
 n(0x800d2d6c,ENT+0xa4);n(0x800d2dc8,ENT+4*0x170+0xa4);n(0x800c3d3c,ENT+0x148);n(ENT+0x5fc2,c['record'],'B')
 n(ENT+0x5fac,16,'H');box.w(A.DAMAGE_TYPE,b'\xff'*11);box.w(A.DAMAGE,bytes(44));n(A.SEED,c['seed'])
 box.cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);box.cpu.reg_write(UC_MIPS_REG_V1,ATK);box.cpu.emu_start(0x80094310,0x8009460c,count=500000)
 assert box.cpu.reg_read(UC_MIPS_REG_PC)==0x8009460c
 calc=dict(kind=u(A.DAMAGE_TYPE+4,'b'),amount=u(A.DAMAGE+16),seed=u(A.SEED))
 # The real on-foot input's physical reaction (80079ab0), not used by Ether PlayerTechnique.
 if c['record']!=23:
  mem=A.AIMEM+64;box.w(mem,bytes(64));n(mem+8,A.PROGRAM);n(mem+0x30+1,255 if c['stance'] else 0,'B');n(mem+0x20+14,1,'H');box.w(A.PROGRAM,reaction+bytes(64))
  box.w(0x800c3d18+4,bytes([1,1,1,0]));n(0x800c3eac,0x801b0000);box.w(A.CTX,bytes(0x100));n(A.FORCED,255,'B')
  box.w(0x800d2ca4,raw[32:36]);n(0x800d2caa,c['record'],'B');call(0x80079ab0,4)
 result=dict(record=c['record'],seed=c['seed'],stance=c['stance'],kind=u(A.DAMAGE_TYPE+4,'b'),amount=u(A.DAMAGE+16),finalseed=u(A.SEED),native_before_reaction=calc,
             actor_stats=[u(ENT+x,'B')for x in [0x58,0x59,0x5a,0x5b,0x5c,0x5e,0x5f]],weapon=u(ENT+4,'B'),target_stats=[u(ENT+4*0x170+x,'B')for x in [0x58,0x59,0x5a,0x5b,0x5c,0x5e,0x5f]])
 result['match']=all(result[k]==c[k]for k in ['kind','amount','finalseed']) and result['weapon']==c['actor']['PowerTrait0'];out.append(result)
 if not result['match']:print('MISMATCH',result,'typed',c['kind'],c['amount'],c['finalseed'],flush=True)
(O/'native.json').write_text(json.dumps(out,indent=2));print('RAMSUS_DAMAGE_NATIVE',len(out),'matches',sum(x['match']for x in out),'method_only=true')
for rec in records:
 for stance in [False,True]:
  rows=[x for x in out if x['record']==rec and x['stance']==stance];print('SUMMARY',rec,stance,[(x['seed'],x['kind'],x['amount'])for x in rows])
assert all(x['match']for x in out)
