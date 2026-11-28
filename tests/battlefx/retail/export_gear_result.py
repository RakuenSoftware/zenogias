# SPDX-License-Identifier: AGPL-3.0-only
"""Original MIPS Gear result/placement oracle. Pass an output directory; uses existing retail sandbox.
No cards, campaign state, or runtime mutations.
"""
import sys,json,struct,os
from pathlib import Path
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
output=Path(sys.argv[1]);output.mkdir(parents=True,exist_ok=True)
from sandbox import Sandbox,word
from oracle.xenogears_disc import XenogearsDisc
from capstone import Cs,CS_ARCH_MIPS,CS_MODE_MIPS32,CS_MODE_LITTLE_ENDIAN
box=Sandbox();box.write(0x801e4000,XenogearsDisc(os.environ.get('XENO_DISC1','/home/virant/dev/wol/xeno/disc1.bin')).file(2615));m=Cs(CS_ARCH_MIPS,CS_MODE_MIPS32|CS_MODE_LITTLE_ENDIAN)
for n,a,b in [('driver-init',0x800bed30,0x800bee90),('result-pass',0x800b12d0,0x800b1390),('gear-result-op',0x800acaa0,0x800acbcc),('timeline-sound',0x800ae93c,0x800aeae0),('attack-choice',0x80081194,0x800813a0),('approach-setup',0x800877e0,0x80087af0),('driver-start',0x800b89fc,0x800b8c40),('record-driver',0x800bf0b4,0x800bf410),('loader-metadata',0x801e4000,0x801e5630)]:
 (output/(n+'.asm')).write_text('\n'.join(f'{i.address:08x} {i.mnemonic} {i.op_str}'for i in m.disasm(box.read(a,b-a),a))+'\n')
print('ORIGINAL_RESULT_SOURCE_EXPORTED index360c='+hex(box.r32(0x800c360c))+' prefix='+box.read(0x800c3fb8,16).hex())
