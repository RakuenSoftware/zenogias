# SPDX-License-Identifier: AGPL-3.0-only
"""Original Disc1 field sprite-page upload oracle (asset-only, no world/cards).

usage: retail_field_sprite_page_cases.py disc1.bin OUTPUT_DIRECTORY [field ...]
Defaults to original164/165/171 signed-count regression assets. Runs the original
outer loader80070f3c..80070f98 and inner80022a70 unchanged. Only external libGPU
queue dispatcher80022a0c is replaced with a recorded upload boundary. Rectangles,
payload SHA256 and poison-filled VRAM hashes can be checked by the typed
--field-sprite-page-native fixture; no game/campaign progress is produced.
"""
import sys,struct,json,hashlib
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[2]))
from oracle.xenogears_disc import XenogearsDisc,unpack
from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE,UC_HOOK_MEM_READ
from unicorn.mips_const import *
out=Path(sys.argv[2]);out.mkdir(parents=True,exist_ok=True);results=[]
fields=[int(value) for value in sys.argv[3:]] or [164,165,171]
with XenogearsDisc(sys.argv[1]) as disc:
 if disc.identifier!='DS01_XENOGEARS':raise ValueError('This oracle uses the verified Disc1 loader addresses.')
 exe=disc.executable();load,size=struct.unpack_from('<II',exe,24);overlay=unpack(disc.file(36))
 for field in fields:
  raw=disc.field(field);p=unpack(raw[struct.unpack_from('<I',raw,0x140)[0]:]);cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
  cpu.mem_write(load&0x1fffffff,exe[2048:2048+size]);cpu.mem_write(0x6faf0,overlay);cpu.mem_write(0x100000,p);cpu.mem_write(0xb1f78,raw[:0x10c])
  # Only external libGPU dispatcher replaced: original parser and both signed loops run unchanged.
  cpu.mem_write(0x22a0c,struct.pack('<2I',0x03e00008,0));cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_GP,0x801f0000);cpu.reg_write(UC_MIPS_REG_S1,0x80100000);cpu.reg_write(UC_MIPS_REG_S4,0x80100000)
  vram=bytearray(b'\xcd'*(1024*512*2));before=hashlib.sha256(vram).hexdigest();calls=[];negative_reads=[]
  count=struct.unpack_from('<i',p)[0];negative=[]
  for slot in range(count):
   off=struct.unpack_from('<i',p,4+slot*4)[0]
   if struct.unpack_from('<i',p,off)[0]<0:negative.append((0x100000+off+4,0x100000+off+8))
  def read(uc,access,address,size,value,data):
   if any(a<=(address&0x1fffffff)<b for a,b in negative):negative_reads.append(hex(address))
  def code(uc,address,size,data):
   if address==0x80070f98:uc.emu_stop();return
   if address!=0x80022a0c:return
   gp=uc.reg_read(UC_MIPS_REG_GP);rp,dp=struct.unpack('<2I',uc.mem_read((gp+0x180)&0x1fffffff,8));x,y,w,h=struct.unpack('<4h',uc.mem_read(rp&0x1fffffff,8));pixels=bytes(uc.mem_read(dp&0x1fffffff,w*h*2));calls.append(dict(rect=[x,y,w,h],payload_sha256=hashlib.sha256(pixels).hexdigest()))
   for row in range(h):vram[((y+row)*1024+x)*2:((y+row)*1024+x+w)*2]=pixels[row*w*2:(row+1)*w*2]
  cpu.hook_add(UC_HOOK_CODE,code);cpu.hook_add(UC_HOOK_MEM_READ,read);cpu.emu_start(0x80070f3c,0x80070f98,count=100000)
  result=dict(field=field,returned=cpu.reg_read(UC_MIPS_REG_PC)==0x80070f98,uploads=len(calls),calls=calls,negative_offset_reads=negative_reads,vram_before=before,vram_after=hashlib.sha256(vram).hexdigest(),method_only=True)
  assert result['returned'] and not negative_reads
  if field==165:assert len(calls)==0 and result['vram_before']==result['vram_after']
  if field==164:assert len(calls)==3
  if field==171:assert len(calls)==5
  results.append(result)
(out/'native.json').write_text(json.dumps(results,indent=2));print('FIELD_SPRITE_NATIVE PASS fields='+','.join(map(str,fields))+' uploads='+','.join(str(row['uploads']) for row in results)+' negative_offset_reads=0 original_outer_and_inner_loops=true GPU_boundary_only_stub=true')
