# SPDX-License-Identifier: AGPL-3.0-only
"""Run the Yggdrasil task as the retail program runs it at sea (configuration 4, travel mode 5, Yggdrasil type 2) and
export every frame for the typed owner (runtime/worldmap/WorldMapShip.cs), checked by tests/domain --worldmap-sea=<file>.

The sandbox of validate_worldmap_travel.py (configuration 4 loaded: chunk table, metadata, exit groups; the mover's own
altitude calls removed, the landmark search empty, NCLIP computed) runs the task's own init 8008e190 (travel mode 5 ->
8008e2b0: state 3 at the arrival place) and then its update 8008e76c frame after frame with the pad words 8009cd4c /
8009bd10 written as the frame loop writes them: state 3 (8008ee78, on terrain 3) and state 4 (8008f274, at sea) with
their pad read 80090e14, turn, mover 80095414 and retry, exit test 80094238 (group 2), cylinder test 8008c040 (no task
registers a cylinder here: 8009bd04 = 0), the moving objects' exits 8008e078 and the saved cells 8008e034. The ground
80093978 and the sea surface 80093a5c run as retail code: the surface reads the wave phase 8009c618 (0x400, the set-up's
terrain window start 80097cb8) and the draw clock 8009c5bc, which the draw task (slot 14, after the ship) advances by 0x40
each frame, so the ship's n-th update reads n * 0x40. Stand-ins:
  * the effects 80089160 / 800894c8 (spray, wake) return: they only start and stop particle emitters;
  * the encounter step 8007528c is counted and returns (its timers are proven by validate_worldmap_encounters.py).
"""
import argparse
import json
import struct
import sys
from pathlib import Path

from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_PC,UC_MIPS_REG_RA

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc
from tests.validate_worldmap_encounters import STATE
from tests.validate_worldmap_travel import Retail,HELD,PRESSED,CAMERA,SHOWN,MESSAGE,RECORD
from tests.validate_worldmap_cutscenes import Cutscene,GTE

LIST=0x801d0000
SLOT=7
TASKS,TRAVEL_MODE,PLACE,PARTY_HEADING,MATRICES=0x8009be24,0x8009be10,0x8009c5ac,0x8009c584,0x8009c620
FLAGS,SAVED=STATE+0x1834,STATE+0x182c
STUBS={0x80089160:'effect start',0x800894c8:'effect stop'}
CLOCK,PHASE=0x8009c5bc,0x8009c618
ENCOUNTER_STEP=0x8007528c


def main():
    repository=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',type=Path,nargs='?',default=repository/'disc1.bin')
    parser.add_argument('--export-cases',type=Path)
    args=parser.parse_args()
    with XenogearsDisc(args.disc) as disc:
        oracle=Retail(disc,4);box=oracle.box;package=oracle.package
        for address in STUBS:box.write(address,struct.pack('<2I',0x03e00008,0x00001021))
        # The coprocessor routines the ground and the sea surface reach (OuterProduct0, VectorNormal), computed as the cutscene
        # oracle computes them.
        cut=Cutscene.__new__(Cutscene);cut.box=box;cut.cpu=box.cpu;cut.program=box.program;cut.saved={};cut.log=[]
        box.cpu.hook_add(UC_HOOK_CODE,cut.gte,begin=min(GTE),end=max(GTE))
        steps=[0]
        def encounter(cpu,address,size,data):
            steps[0]+=1;cpu.reg_write(UC_MIPS_REG_PC,cpu.reg_read(UC_MIPS_REG_RA))
        box.cpu.hook_add(UC_HOOK_CODE,encounter,begin=ENCOUNTER_STEP,end=ENCOUNTER_STEP)
        box.word(TASKS,LIST);box.write(LIST,bytes(0x2000));box.word(MATRICES,0x801c6000)
        # Sea cells beside the sand (terrain 3) of this map, to cross between states 3 and 4.
        def terrain(x,z):return package.terrain_type(x<<12,z<<12)
        coast=None
        for z in range(64,32700,128):
            for x in range(64,32700,128):
                if terrain(x,z)==2 and terrain(x+128,z)==3 and terrain(x-256,z)==2:coast=(x-256,z);break
            if coast:break
        assert coast,'No sea cell beside the sand in configuration 4.'
        cases=[]
        scripts={
            # East onto the sand, back west to sea, then a loop at sea.
            'coast':[(0x2000,0)]*40+[(0x8000,0)]*60+[(0x1000,0)]*30+[(0x4000,0x40)]*2+[(0x4000,0)]*30+[(0x2000|0x1000,0)]*25+[(0,0x20)]+[(0,0)]*10,
            'open_sea':[(0x1000,0)]*80+[(0x8000,0)]*40+[(0,0)]*5+[(0x4000,0)]*60+[(0x2000,0x40)]+[(0x2000,0)]*30,
        }
        for name,script in scripts.items():
            box.write(LIST,bytes(0x2000));steps[0]=0
            x,z=coast if name=='coast' else (package.entries[[e['id'] for e in package.entries].index(18)]['x'],package.entries[[e['id'] for e in package.entries].index(18)]['z'])
            box.half(FLAGS,0x4002);box.word(TRAVEL_MODE,5);box.write(SAVED,bytes(8))
            box.word(PLACE,x<<12);box.word(PLACE+8,z<<12);box.half(PARTY_HEADING,0x400);box.half(CAMERA,0)
            box.word(LIST+SLOT*0x80+0x18,0x8008e190);box.word(LIST+SLOT*0x80+0x1c,0x8008e76c)
            box.word(CLOCK,0);box.word(PHASE,0x400)
            box.call(0x8008e190,SLOT)
            record=box.read(LIST+SLOT*0x80,0x80)
            start=dict(x=struct.unpack_from('<i',record,0x28)[0],z=struct.unpack_from('<i',record,0x30)[0],heading=struct.unpack_from('<H',record,0x48)[0],state=struct.unpack_from('<h',record,0x20)[0],speed=struct.unpack_from('<h',record,0x4a)[0],
                y=struct.unpack_from('<i',record,0x2c)[0],saved=list(struct.unpack('<4H',box.read(SAVED,8))))
            frames=[];states=set()
            for index,(held,pressed) in enumerate(script):
                box.half(HELD,held);box.half(PRESSED,pressed);box.word(0x8009d804,0);box.word(CLOCK,index*0x40)
                before=steps[0];box.call(0x8008e76c,SLOT)
                record=box.read(LIST+SLOT*0x80,0x80)
                state=struct.unpack_from('<h',record,0x20)[0];states.add(state)
                frames.append(dict(held=held,pressed=pressed,x=struct.unpack_from('<i',record,0x28)[0],z=struct.unpack_from('<i',record,0x30)[0],heading=struct.unpack_from('<H',record,0x48)[0],
                    state=state,y=struct.unpack_from('<i',record,0x2c)[0],spray=struct.unpack_from('<h',record,0x22)[0],shown=box.half(SHOWN),message=box.half(MESSAGE),stepped=steps[0]-before,
                    saved=list(struct.unpack('<4H',box.read(SAVED,8))),bridge=box.word(0x8009d804)))
                if state not in (3,4):break
            cases.append(dict(name=name,start=start,frames=frames))
            print(f'XENO_WORLDMAP_SEA case={name} start=({start["x"]>>12},{start["z"]>>12}) y={start["y"]:#x} heights={len(set(f["y"] for f in frames))} state={start["state"]} speed={start["speed"]} frames={len(frames)} states={sorted(states)} transitions={sum(1 for a,b in zip(frames,frames[1:]) if a["state"]!=b["state"])} encounter_steps={sum(f["stepped"] for f in frames)} end=({frames[-1]["x"]>>12},{frames[-1]["z"]>>12})',flush=True)
        print(f'XENO_WORLDMAP_SEA_ORACLE cases={len(cases)} frames={sum(len(c["frames"]) for c in cases)} configuration=4 travel_mode=5 type=2 routines=8008e190,8008e76c,8008ee78,8008f274,80093978,80093a5c,8008e034',flush=True)
        if args.export_cases:args.export_cases.write_text(json.dumps(dict(configuration=4,travel_mode=5,type=2,cases=cases),separators=(',',':'))+'\n')


if __name__=='__main__':main()
