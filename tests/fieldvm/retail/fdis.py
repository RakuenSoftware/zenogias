# SPDX-License-Identifier: AGPL-3.0-only
import struct,sys,collections
import os;ROOT=os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)) if '__file__' in dir() else '.','../../..'));sys.path.insert(0,ROOT)
from capstone import Cs,CS_ARCH_MIPS,CS_MODE_MIPS32,CS_MODE_LITTLE_ENDIAN
from oracle.xenogears_disc import XenogearsDisc,unpack
base,table=0x8006faf0,0x800ae2a0
with XenogearsDisc(os.environ.get('XENO_DISC1','/home/virant/dev/wol/xeno/disc1.bin')) as disc:
    ov=unpack(disc.file(36)); exe=disc.executable()
load,size=struct.unpack_from('<II',exe,24)
def word(a):
    if base<=a<base+len(ov): return struct.unpack_from('<I',ov,a-base)[0]
    return struct.unpack_from('<I',exe,2048+a-load)[0]
def blob(a,n):
    if base<=a<base+len(ov): return ov[a-base:a-base+n]
    return exe[2048+a-load:2048+a-load+n]
md=Cs(CS_ARCH_MIPS,CS_MODE_MIPS32|CS_MODE_LITTLE_ENDIAN)
def dis(a,n=60):
    for i in md.disasm(blob(a,n*4),a): print(f'{i.address:08x} {i.mnemonic} {i.op_str}')
handlers=[word(table+i*4) for i in range(256)]
exhandlers=None
