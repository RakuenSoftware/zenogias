# SPDX-License-Identifier: AGPL-3.0-only
"""Original on-foot kind-2 Ether predispatch and recipient results, isolated method contexts only.

usage: retail_status_ether_cases.py disc1.bin output.json
No campaign card is read, written or promoted. Original 80094310 through its complete
recipient loop executes; stopping at 8009460c excludes unrelated post-dispatch work.
"""
import sys,struct,json
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parent))
import retail_ai_cases as A
from unicorn import UC_HOOK_CODE
from unicorn.mips_const import *
from oracle.containers import parts
from oracle.xenogears_disc import XenogearsDisc,unpack
s=A.Sandbox(sys.argv[1]);out=[];rows=[]
with XenogearsDisc(sys.argv[1]) as disc:
 banks=parts(disc.file(disc.dirs[12]+1))
 for character in range(11):
  data=unpack(banks[4+character])
  for at in range(0,len(data)-39,40):
   r=data[at:at+40]
   if struct.unpack_from('<H',r,10)[0]&0x100 and r[22]==2:rows.append(r)
assert len(rows)==35, f'Expected 35 original status Ether records, got {len(rows)}' 
for index,record in enumerate(rows):
 for loadout in [1,3]:
  for seed in [0,1,17]:
   for targets in [8,24]:
    s.cpu.mem_write(0,s.snapshot);s.w(A.ENT,bytes(0x6000));s.w(0x80100000,record)
    def n(a,v,f='I'):s.w(a,struct.pack('<'+f,v))
    n(0x800c3dfc,0x80100000);n(0x800c3e00,A.ENT);n(0x800c34b0,A.ENT);n(A.ENT+0x56,loadout,'B');n(A.ENT+0x5b,0,'B');n(A.ENT+0x5fac,targets,'H')
    s.w(A.ENT+0x5fa0,b'\xff'*11)
    state=[seed,0]
    def rand(c,a,z,u):
     state[0]=(state[0]*1103515245+12345)&0xffffffff;state[1]+=1;c.reg_write(UC_MIPS_REG_V0,(state[0]>>16)&32767);c.reg_write(UC_MIPS_REG_PC,c.reg_read(UC_MIPS_REG_RA))
    h=s.cpu.hook_add(UC_HOOK_CODE,rand,begin=0x8003fa38,end=0x8003fa38)
    s.cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);s.cpu.reg_write(UC_MIPS_REG_V1,0x80100000)
    s.cpu.emu_start(0x80094310,0x8009460c,count=100000)
    assert s.cpu.reg_read(UC_MIPS_REG_PC)==0x8009460c
    s.cpu.hook_del(h)
    def u(a,f='H'):return struct.unpack('<'+f,s.r(a,struct.calcsize('<'+f)))[0]
    out.append(dict(record=index,raw=record.hex(),loadout=loadout,seed=seed,targets=targets,finalseed=state[0],draws=state[1],failed=u(0x800d2dc4,'B'),message=u(A.ENT+0x5fc7,'B'),recipients=[dict(slot=t,status=[u(A.ENT+t*0x170+x) for x in [0x7c,0x80,0x84,0x88,0x8c]],timers=list(s.r(A.ENT+t*0x170+0x15d,13)),type=u(A.ENT+0x5fa0+t,'B')) for t in [3,4]]))
json.dump(out,open(sys.argv[2],'w'),indent=2)
print('NATIVE_STATUS_ETHER_CASES',len(out),'failed_cast_status_applied',sum(x['failed'] and any(any(t['status']) for t in x['recipients']) for x in out))
