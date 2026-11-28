# SPDX-License-Identifier: AGPL-3.0-only
"""Original MIPS Gear result/placement oracle. Pass an output directory; uses existing retail sandbox.
No cards, campaign state, or runtime mutations.
"""
import sys,json,struct,os
from pathlib import Path
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
output=Path(sys.argv[1]);output.mkdir(parents=True,exist_ok=True)
from sandbox import Sandbox
from unicorn import UC_HOOK_MEM_READ
from unicorn.mips_const import *
b=Sandbox();cpu=b.cpu
entry=0x8001808c+2*16;words=struct.unpack('<4I',b.read(entry,16));prefix=0x800c3fb8
b.write(prefix,b'\xa5'*0x30);b.write(0x800c3fe8,b'\x5a'*0x900);b.write(0x8006ef64,b'\x97'*0x20)
cpu.reg_write(UC_MIPS_REG_S1,entry);cpu.reg_write(UC_MIPS_REG_SP,0x801ff000);cpu.emu_start(0x80019b4c,0x80019b6c,count=2000000)
assert cpu.reg_read(UC_MIPS_REG_PC)==0x80019b6c and b.read(prefix,0x30)==bytes(0x30) and b.read(0x800c3fe8,0x900)==bytes(0x900) and b.read(0x8006ef64,0x20)==b'\x97'*0x20
clear={'moduleWords':[hex(x)for x in words],'prefixBefore':'a5'*0x30,'prefixAfter':b.read(prefix,0x30).hex(),'recordsAfterZero':True,'canonicalSentinelUnchanged':True,'functionStubs':0}
cases=[]
for index in [0,1,2,32]:
 for slot in [0,1,3,10,11,12,13]:
  for value in [0,1,2,3,4,5,6,0xff]:
   for mask in [0,1,2,4,8,0xff]:
    b.reset();address=0x800c4000+(index-1)*0x48+slot;b.w32(0x800c360c,index);b.w8(address,value);reads=[]
    def read(uc,access,at,size,unused,data):
     if (at&0x1fffffff)==(address&0x1fffffff):reads.append({'address':hex(at),'size':size,'value':int.from_bytes(uc.mem_read(at,size),'little')})
    h=cpu.hook_add(UC_HOOK_MEM_READ,read);r=b.run(0x800b12d0,regs={UC_MIPS_REG_A0:slot,UC_MIPS_REG_A1:mask},limit=1000);cpu.hook_del(h)
    actual=cpu.reg_read(UC_MIPS_REG_V0);bit={0:1,1:1,2:8,3:8,4:4,5:2}.get(value);expected=int((mask&0xff)==0 or bit is not None and(mask&bit)==0)
    assert r['returned']and r['error'] is None and actual==expected and len(reads)==1 and reads[0]['size']==1,(index,slot,value,mask,r,reads,actual,expected)
    cases.append({'index':index,'slot':slot,'address':hex(address),'value':value,'mask':mask,'result':actual,'readEvenWhenMaskZero':mask==0,'read':reads[0]})
# Original BED80 instruction, after a preceding consumed row, resets the cursor only. It does not clear the metadata prefix.
b.reset();b.w32(0x800c360c,7);b.write(prefix,bytes(range(0x30)));cpu.reg_write(UC_MIPS_REG_V1,0x800c0000);cpu.emu_start(0x800bed80,0x800bed84,count=1);assert b.r32(0x800c360c)==0 and b.read(prefix,0x30)==bytes(range(0x30))
reset={'beforeIndex':7,'afterIndex':0,'prefixBytesUnchanged':True,'nativePc':'800bed80','nextPc':hex(cpu.reg_read(UC_MIPS_REG_PC))}
out={'kind':'ORIGINAL_GEAR_RESULT_ADDRESS_AND_MODULE_CLEAR','scope':'RAMunit originalinstructions; no game/cards/resources/outcome','clear':clear,'driverReset':reset,'cases':cases,'counterMeaning':'0 reads placementmetadata9+c prefix;1 reads record0;2 readsrecord1;32 readsrecord31','maskZero':'Everycaseincludingmask0performsoriginalresultbyte readbeforemaskpredicate','metadataOwnership':'Prefixstartscombatant9+c at800c3fb8; physicalplacementmetadata population/writers are a separatesourceaudit, notzero-defaultpermission'}
(output/'gear-result-native.json').write_text(json.dumps(out,indent=2)+'\n');print('ORIGINAL_GEAR_RESULT_PASS cases='+str(len(cases))+' BSSprefixClear=true driverReset7to0=true maskZeroStillReads=true stubs=0')
