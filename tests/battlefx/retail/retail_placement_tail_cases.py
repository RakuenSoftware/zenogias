# SPDX-License-Identifier: AGPL-3.0-only
"""Original MIPS Gear result/placement oracle. Pass an output directory; uses existing retail sandbox.
No cards, campaign state, or runtime mutations.
"""
import sys,json,struct,os
from pathlib import Path
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
output=Path(sys.argv[1]);output.mkdir(parents=True,exist_ok=True)
from sandbox import Sandbox
from oracle.xenogears_disc import XenogearsDisc
from unicorn import UC_HOOK_MEM_WRITE
from unicorn.mips_const import *
b=Sandbox(); loader=XenogearsDisc(os.environ.get('XENO_DISC1','/home/virant/dev/wol/xeno/disc1.bin')).file(2615); rows=[]
reserved=[12,13,20,21,22,23,24,25]
for filled in [False,True]:
 for mounted in [False,True]:
  for seed in [0,0xa5]:
   b.reset();b.write(0x801e4000,loader);b.write(0x800c3eb0,bytes(11*28));b.write(0x8006f9e0,bytes(64))
   b.w32(0x8005949c,0x80150000)
   for off in range(0,0x200,2):b.w16(0x80150000+off,0x1200+off)
   for s in range(11):
    b.w8(0x800c3eb0+s*28+6,0x7f)
    for off in reserved:b.w8(0x800c3eb0+s*28+off,seed)
   for s in range(3,11):b.w8(0x8006f9e1+s,0x7f)
   if filled:b.w8(0x8006f9e1+9,2|(0x80 if mounted else 0));b.w8(0x8006f9f1+9,1)
   writes=[]
   def watch(cpu,access,address,size,value,user):
    at=address&0x1fffffff
    if 0xc3eb0<=at<0xc3fe4:writes.append({'pc':hex(cpu.reg_read(UC_MIPS_REG_PC)),'slot':(at-0xc3eb0)//28,'offset':(at-0xc3eb0)%28,'size':size,'value':value})
   h=b.cpu.hook_add(UC_HOOK_MEM_WRITE,watch);r=b.run(0x801e4160,limit=50000);b.cpu.hook_del(h)
   assert r['returned'] and r['error'] is None,r
   assert all(b.r8(0x800c3eb0+s*28+o)==seed for s in range(11) for o in reserved)
   p=0x800c3fac
   rows.append({'filled9':filled,'mounted9':mounted,'reservedSentinel':seed,'record9':b.read(p,28).hex(),'homeX':b.s16(p+14),'homeZ':b.s16(p+16),'homeY':b.s16(p+18),'writes':writes,'reservedUntouched':True,'run':r})
(output/'metadata-native.json').write_text(json.dumps({'scope':'Original complete801e4160 metadata initializer; declared route position table, no functions stubbed; reserved sentinel is unit provenance, not native initial value','reservedOffsets':reserved,'cases':rows},indent=2)+'\n')
print('ORIGINAL_METADATA_INITIALIZER_PASS cases='+str(len(rows))+' reserved untouched across all11 metadata owners')
