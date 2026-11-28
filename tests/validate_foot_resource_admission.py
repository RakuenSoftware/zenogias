# SPDX-License-Identifier: AGPL-3.0-only
"""Execute original party HP/EP bonus admission and both original return handlers.
Usage: python3 tests/validate_foot_resource_admission.py disc1.bin
All memory changes are isolated in the native oracle; no game save is read or written.
"""
import sys,struct,hashlib
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parent/'battlevm'))
from retail_ai_cases import Sandbox
from oracle.xenogears_disc import XenogearsDisc, unpack
from unicorn.mips_const import UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC
s=Sandbox(sys.argv[1]);ent=0x800ccce8;save=0x8006d634
with XenogearsDisc(sys.argv[1]) as d:
 result=d.file(d.dirs[16]+2);battle=unpack(d.file(38))
assert hashlib.sha256(battle).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
assert hashlib.sha256(result+bytes(26624-len(result))).hexdigest()=='c0ae90d4db9f81edfe4b856ac234308614c12dd3a9dd7212be92cb4c5b9d14e8'
def call(entry):
 s.cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);s.cpu.reg_write(UC_MIPS_REG_RA,0x80001000);s.cpu.emu_start(entry,0x80001000,count=200000);assert s.cpu.reg_read(UC_MIPS_REG_PC)==0x80001000
cases=[]
for name,res,bp,be,damage in [('baseline',(51,170,24,25),0,0,0),('unit5percent',(51,170,24,25),1,1,0),('half',(51,170,24,25),10,10,0),('zero_hp',(0,170,0,25),1,1,0),('full',(170,170,25,25),10,10,0),('damage_over_grant',(51,170,24,25),10,10,100),('caps',(900,999,90,99),10,10,0),('wrap',(65530,65535,65530,65535),255,255,0),('fraction',(1,19,1,19),1,1,0),('hp_only',(51,170,24,25),1,0,0),('ep_only',(51,170,24,25),0,1,0),('wrap_below_caps',(62500,62500,62500,62500),1,1,0)]:
 for victory in [False,True]:
  s.w(0,s.snapshot);s.w(ent,bytes(0x3000));s.w(save,bytes(9048));raw=bytearray(0xa4);struct.pack_into('<4H',raw,0x4c,*res);raw[0x30]=bp;raw[0x31]=be;raw[0x56]=3;raw[0xa0]=255;raw[0x5a]=10;s.w(ent,raw);s.w(save+0x26c+3*0xa4,raw);s.w(0x800c34b0,struct.pack('<I',ent));s.w(0x800d2d24,bytes([3]+[127]*10));call(0x80097d5c)
  admitted=struct.unpack('<4H',s.r(ent+0x4c,8));expected=[min(cap,(value+maximum*bonus//20)&65535) for value,maximum,bonus,cap in zip(res,[res[1],res[1],res[3],res[3]],[bp,bp,be,be],[999,999,99,99])];assert list(admitted)==expected,(name,admitted,expected)
  assert s.r(save+0x26c+3*0xa4,0xa4)==raw
  changed=list(admitted);changed[0]=max(0,changed[0]-damage);changed[2]=max(0,changed[2]-damage);s.w(ent+0x4c,struct.pack('<4H',*changed))
  if victory:
   s.w(0x801de000,result);s.w(0x801e44c4,struct.pack('<2I',save,ent));s.w(0x800d2d24,bytes([3,255,255]));call(0x801e2888)
  else:call(0x8009be0c)
  returned=struct.unpack('<4H',s.r(save+0x26c+3*0xa4+0x4c,8));expectedreturn=(min(changed[0],res[1]),res[1],min(changed[2],res[3]),res[3]);assert returned==expectedreturn,(name,returned,expectedreturn)
  cases.append(dict(name=name,victory=victory,before=res,bonus30=bp,bonus31=be,admitted=admitted,damage=damage,returned=returned))
print('XENO_FOOT_RESOURCE_ADMISSION_SOURCE_PASS cases='+str(len(cases))+' original_returns=2 divisor=20 wrap16_before_caps=999/99 native_calls_stubbed=0')
