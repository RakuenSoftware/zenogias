# SPDX-License-Identifier: AGPL-3.0-only
"""Original MIPS Gear result/placement oracle. Pass an output directory; uses existing retail sandbox.
No cards, campaign state, or runtime mutations.
"""
import sys,json,os
from pathlib import Path
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
output=Path(sys.argv[1]);output.mkdir(parents=True,exist_ok=True)
from sandbox import Sandbox,BASE,OVERLAY
from capstone import *
b=Sandbox();m=Cs(CS_ARCH_MIPS,CS_MODE_MIPS32|CS_MODE_LITTLE_ENDIAN)
m.skipdata=True;a=list(m.disasm(OVERLAY,BASE));out=[]
for k,i in enumerate(a):
 w=int.from_bytes(i.bytes,'little');imm=w&65535
 if 0x3eb0<=imm<0x3fe4 and (w>>26) not in (2,3,4,5,6,7):
  out.append('\n'.join(f'{x.address:08x} {x.mnemonic} {x.op_str}'for x in a[max(0,k-3):k+4]))
(output/'metadata-references.asm').write_text('\n\n'.join(out)+'\n');print('references',len(out))
