# SPDX-License-Identifier: AGPL-3.0-only
"""Export original kernel direction/replay and battle drawing assembly.
Usage: export_sprite_replay.py OUTPUT_DIRECTORY. No emulator instructions execute.
"""
import os,sys
from pathlib import Path
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from sandbox import Sandbox
from capstone import Cs,CS_ARCH_MIPS,CS_MODE_MIPS32,CS_MODE_LITTLE_ENDIAN
output=Path(sys.argv[1]);output.mkdir(parents=True,exist_ok=True)
box=Sandbox();m=Cs(CS_ARCH_MIPS,CS_MODE_MIPS32|CS_MODE_LITTLE_ENDIAN)
for name,start,end in [('direction-replay',0x800223b0,0x80022974),('draw-holds',0x800c11cc,0x800c13f0)]:
 (output/(name+'.asm')).write_text('\n'.join(f'{i.address:08x} {i.mnemonic} {i.op_str}' for i in m.disasm(box.read(start,end-start),start))+'\n')
print('ORIGINAL_REPLAY_DISASSEMBLY_EXPORTED')
