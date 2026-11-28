# SPDX-License-Identifier: AGPL-3.0-only
"""Original800bf9ec→8002dde4→LoadImage fixture. CD/heap/waits isolated; upload parser runs unchanged."""
import sys,struct,json,hashlib
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[3]))
from oracle.xenogears_disc import XenogearsDisc,unpack
from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
from unicorn.mips_const import *
P=lambda p:p&0x1fffffff
with XenogearsDisc(sys.argv[1]) as d:exe=d.executable();overlay=unpack(d.file(38));pictures=d.file(d.dirs[44]-1)
u=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);u.mem_map(0,0x200000)
u.mem_write(P(struct.unpack_from('<I',exe,0x18)[0]),exe[0x800:]);u.mem_write(P(0x8006faf0),overlay)
BUFFER=0x80100000;RET=0x801ff000;uploads=[];calls=[]
def read(p,n):return bytes(u.mem_read(P(p),n))
def hook(cpu,addr,size,user):
 a=[cpu.reg_read(r)&0xffffffff for r in [UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3]]
 result=0
 if addr==0x80028470:assert a[:2]==[44,0];calls.append(['directory',*a[:2]])
 elif addr==0x800288ec:assert a[0]==1;result=len(pictures)
 elif addr==0x80031bdc:assert a[:2]==[len(pictures),0];result=BUFFER
 elif addr==0x800295d8:assert a[0]==1 and a[1]==BUFFER;cpu.mem_write(P(BUFFER),pictures);calls.append(['read',a[0],len(pictures)])
 elif addr==0x80044894:
  x,y,w,h=struct.unpack('<4h',read(a[0],8));words=read(a[1],w*h*2);uploads.append(dict(x=x,y=y,width=w,height=h,words=words.hex()))
 elif addr==0x800320e8:assert a[0]==BUFFER;calls.append(['free',a[0]])
 else:calls.append(['wait',hex(addr)])
 cpu.reg_write(UC_MIPS_REG_V0,result);cpu.reg_write(UC_MIPS_REG_PC,cpu.reg_read(UC_MIPS_REG_RA))
for addr in[0x800b8354,0x80028470,0x800288ec,0x80031bdc,0x800295d8,0x800be790,0x800320e8,0x80044894]:u.hook_add(UC_HOOK_CODE,hook,begin=addr,end=addr)
u.mem_write(P(0x800c3621),b'\x01');u.reg_write(UC_MIPS_REG_SP,0x801ef000);u.reg_write(UC_MIPS_REG_RA,RET)
u.emu_start(0x800bf9ec,RET,count=2000000)
assert u.reg_read(UC_MIPS_REG_PC)==RET and read(0x800c3621,1)==b'\0'
assert len(uploads)==11
Path(sys.argv[2]).write_text(json.dumps(dict(source='800bf9ec→8002dde4→80044894',file_sha256=hashlib.sha256(pictures).hexdigest(),flag_after=0,uploads=uploads,calls=calls)))
print('NATIVE_RESIDENT_PICTURES uploads=%d bytes=%d flag_after=0 calls=%s'%(len(uploads),sum(len(i['words'])//2 for i in uploads),calls))
print('RECTS',[(r['x'],r['y'],r['width'],r['height'])for r in uploads])
