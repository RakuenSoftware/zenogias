# SPDX-License-Identifier: AGPL-3.0-only
"""Run original kernel replay/direction cases. Usage: retail_replay_cases.py OUT.json.

Uses existing retail sandbox and user-owned disc. No function stubs execute: synthetic
programs use no frame-build calls, or BE whose frame already matches. These prove
S3 carry and owning Direction wait restoration; actual field108 rendering is separate.
The JSON wait field is raw u16 (+9e); compare typed signed Wait after ushort conversion.
"""
import sys,json,struct,os
from pathlib import Path
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from sandbox import Sandbox
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_S3
T,B,H=0x80180000,0x80190000,0x80190100
P=H+0x20
box=Sandbox();cases=[]
programs=[('first42',bytes.fromhex('4280'),1,1),('first7f',bytes.fromhex('7f80'),1,1),('carry35_42',bytes.fromhex('354280'),2,2),('carry30_7f40',bytes.fromhex('307f4080'),3,3),('be_overlap_first',bytes.fromhex('be004280'),3,1),('carry35_be_overlap',bytes.fromhex('35be004280'),4,2)]
for name,code,target,draws in programs:
 for entry in [0,17,0x7fff,0xffff1234]:
  for mode in ['replay','direction']:
   box.reset();rec=bytearray(0xb4);struct.pack_into('<I',rec,0x48,B);struct.pack_into('<I',rec,0x58,H);struct.pack_into('<I',rec,0x64,P if mode=='replay' else P+target);struct.pack_into('<H',rec,0x9e,0x9123);struct.pack_into('<I',rec,0xa8,0 if mode=='replay' else (1<<20)|(draws<<22));box.write(T,rec);bank=bytearray(0x400);struct.pack_into('<H',bank,0x102,0x1e);bank[0x120:0x120+len(code)]=code;box.write(B,bank)
   trace=[];foreign=[]
   def observe(pc,n):
    if pc==0x8002268c:trace.append({'cursor':box.r32(T+0x64)-B,'draws':box.r32(T+0xa8)>>22&63,'wait':box.r16(T+0x9e),'s3':box.cpu.reg_read(UC_MIPS_REG_S3)})
    if not 0x800223b0<=pc<0x80022974:foreign.append(hex(pc))
    return False
   regs={UC_MIPS_REG_A0:T,UC_MIPS_REG_S3:entry}
   if mode=='replay':regs.update({UC_MIPS_REG_A1:P+target,UC_MIPS_REG_A2:draws})
   else:regs[UC_MIPS_REG_A1]=0
   result=box.run(0x80022660 if mode=='replay' else 0x800223b0,regs=regs,stop=observe,limit=10000)
   assert result['error'] is None and result['returned'],(name,mode,result)
   assert not foreign,(name,mode,foreign)
   after=box.read(T,0xb4);cases.append({'name':name,'mode':mode,'entryS3':entry,'code':code.hex(),'bankCodeHex':bank.hex(),'headerOffset':0x100,'animationsAttached':True,'heading':0,'viewTableAfter':box.r32(T+0x54)-B if box.r32(T+0x54) else -1,'programOffset':0x120,'target':0x120+target,'targetDraws':draws,'before':rec.hex(),'after':after.hex(),'cursor':box.r32(T+0x64)-B,'wait':box.r16(T+0x9e),'draws':box.r32(T+0xa8)>>22&63,'trace':trace,'steps':result['steps'],'noFunctionStubsExecuted':True})
for name,*_ in programs:
 xs=[x for x in cases if x['name']==name and x['mode']=='direction'];assert len({x['after']for x in xs})==1 and all(x['wait']==0x9123 for x in xs),name
out={'kind':'ORIGINAL80022660_AND800223B0_NO_FUNCTION_STUBS','cases':cases,'directionInvariant':'Entire0xb4taskrecord identical across4entryS3sentinels perprogram; Waitrestoredto0x9123','source':'Bootexecutable unchanged; presentationframecalls deliberatelyavoided with30..3f/40..7f or BEframealready0; no actualfield108bank or GPUclaim'}
Path(sys.argv[1]).write_text(json.dumps(out,indent=2)+'\n');print('ORIGINAL_REPLAY_DIRECTION_PASS cases='+str(len(cases))+' directionGroups=6 allTaskBytesInvariantAcrossS3=true noFunctionStubsExecuted=true')
