# SPDX-License-Identifier: AGPL-3.0-only
"""Run the Yggdrasil task's under-sea and scripted sequences as the retail program runs them and export every frame for the
typed owners (runtime/worldmap/WorldMapShip.Dock.cs, WorldMapYggdrasil.Sea.cs), checked by tests/domain
--worldmap-ship-sequences=.

The sandbox is validate_worldmap_gears.Tasks with the camera (configuration 2; task slots 1..11 of the fixed list 0x80099e8c run
by the retail runner 80097800, the mover's altitude calls put back). The party is aboard (travel flags 0x4002, Yggdrasil type 2:
80073300 gives travel mode 5) and arrives at sea; the arrival mode 8009c5a8 is the case's. The draw task (slot 14) is not run:
its draw clock 8009c5bc is advanced 0x40 after every frame as 80071b44 does (the sea surface 80093a5c reads it; the wave phase
8009c618 is the set-up's 0x400, 80097c44), and its 800983a0 does not overwrite the scratch angles 1f8000a0, so the dock's and
the surfacing's dust (8008f2dc / 8008fc38, which read them unwritten) see the ship's own last write. Recorded and returned, as
validate_worldmap_gears logs them: 80089160 / 800894c8 (emitters), 8003a89c / 800767d4 (music); and here 80039e60 (a sound
start, a0 & 0xffff) with the record's sound set [8006259c] a stand-in whose identifier +0x14 is 0x1234.
Cases:
  * surface: arrival mode 2 (8008e474 -> state 0x24): hidden at 0x30000 the hull moves to (0x4937, 0x21e2) (8008fac4 /
    8008fbc8), shows instance 0 and starts the dust (group 2) at the ground + 0x18000 (8008fc38), rises 0x2000 a frame (0x26,
    8008fc5c), stops it (8008fc78) and drives (state 3, then 4 at sea) under the pad;
  * dock: arrival mode 1 inside configuration 2's dock record (group 2, kind 2: field 96 entry 0): a step, then circle in state
    4 (8008f29c -> 8008f2a4): the dust starts (8008f2dc), the hull sinks to 0x30000 (0x20), stops it (8008f9f4), hides
    instances 0..3, moves to (0x4b40, 0x1c00) (0x21) and ends in state 0x40 with 8009d554 = 8009d7cc = 0 (0x22, 8008faac);
  * sail: arrival mode 4 (state 0x30..0x32 over the waypoints 8009b1d4 at the sea surface, message 0x10 to slot 9 at the
    second, field 0x120 entry 6 after 0x40 frames at the seventh: 8008ff44..80090214);
  * depart: arrival mode 3 (states 0x28..0x2a over the waypoints 8009b1ac, 8008fc90..8008ff38) from the desert; depart_flying the
    same in travel mode 7 (type 3, its parts shown and spinning);
  * dive: arrival mode 5 (states 0x34..0x39: message 0x11 to slot 10 then 9, the dust 0x3f, the sound 0x38, group 0x2b, the
    fader, field 0x1f0 entry 0: 8009021c..800905bc).
Every row carries validate_worldmap_gears' snapshot plus the leave words (8009bbc4, 8006f94e, 8006f954, 8009d554, 8009d7cc,
the exit record 8009d7d8 and its field / entry), landmark instance 0's +0 and the ship's +0x22 / +0x68 / +0x7c.
"""
import argparse
import json
import struct
import sys
from pathlib import Path

from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_PC,UC_MIPS_REG_RA

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc
from tests.validate_worldmap_gears import Tasks,LIST,LANDMARKS,s16
from tests.validate_worldmap_cutscenes import Cutscene
from tests.validate_worldmap_sea_objects import Objects,PROGRESS,WORDS

ARRIVAL_MODE,LEAVE,FIELD,ENTRY,ENABLED,EXIT_CODE,EXIT_RECORD=0x8009c5a8,0x8009bbc4,0x8006f94e,0x8006f954,0x8009d554,0x8009d7cc,0x8009d7d8
CLOCK,PHASE,SOUND_SET,SOUND_STAND_IN=0x8009c5bc,0x8009c618,0x8006259c,0x801cfe00
SHIP=LIST+7*0x80


class Sequence:
    def __init__(self,disc,mode,configuration=2,progress=None):
        self.t=t=Tasks(disc,configuration,camera=True);box=t.box;cpu=box.cpu
        self.objects=None
        if progress is not None:
            # The configuration's object list in slots 15.. (validate_worldmap_sea_objects.Objects), which the runner passes after
            # slots 1..11 as retail does; the story progress and the object words +0x1844.. cleared.
            box.cpu.mem_map(0x200000,0x400000)
            cut=Cutscene.__new__(Cutscene);cut.box=box;cut.cpu=cpu;cut.program=box.program;cut.saved={};cut.log=[];cut.disc=disc;cut.place(disc,configuration)
            self.objects=Objects(box,cut,configuration);box.half(PROGRESS,progress);box.write(WORDS,bytes(20))
        def sound(c,address,size,data):
            t.log.append([address,cpu.reg_read(UC_MIPS_REG_A0)&0xffff]);cpu.reg_write(UC_MIPS_REG_PC,cpu.reg_read(UC_MIPS_REG_RA))
        cpu.hook_add(UC_HOOK_CODE,sound,begin=0x80039e60,end=0x80039e60)
        box.word(SOUND_SET,SOUND_STAND_IN);box.write(SOUND_STAND_IN,bytes(0x20));box.half(SOUND_STAND_IN+0x14,0x1234)
        box.word(CLOCK,0);box.word(PHASE,0x400);box.word(ARRIVAL_MODE,mode)
        self.mode=mode

    def frame(self,held=0,pressed=0):
        t=self.t;box=t.box
        row=t.frame(held,pressed)
        box.word(CLOCK,box.word(CLOCK)+0x40)
        record=box.word(EXIT_RECORD)&0xffffffff
        row.update(leave=[box.word(LEAVE),box.half(FIELD)&0xffff,box.half(ENTRY)&0xffff,box.word(ENABLED),box.word(EXIT_CODE)],
                   exit=[s16(box.half(record+8)&0xffff),s16(box.half(record+10)&0xffff)] if record else [],
                   object_states=self.objects.states() if self.objects else [],hull=s16(box.half(LANDMARKS)&0xffff),ship_words=[s16(box.half(SHIP+0x22)&0xffff),box.word(SHIP+0x68),box.word(SHIP+0x7c)])
        return row


def run(disc,name,mode,x,z,heading,script,until,configuration=2,progress=None,flags=0x4002,travel_mode=5,lift=None):
    """The aboard arrival at (x, z), then the script's pad steps, then idle frames until until(row) (at most 3000). lift: travel
    mode 7's arrival height 8009c5b0 as the ground there plus lift (8008e388)."""
    s=Sequence(disc,mode,configuration,progress);t=s.t
    place=(x<<12,z<<12) if lift is None else (x<<12,z<<12,t.ground(x<<12,z<<12)+lift)
    t.campaign((0,1,2),(0,0,0),((0x400,x,z),)*3,flags,(x,0,z,heading),travel_mode,place,heading,{0:0,1:1,2:2})
    rows=[s.frame()];rows[0]['kind']='init'
    for held,pressed in script:row=s.frame(held,pressed);row['kind']='frame';rows.append(row)
    for _ in range(3000):
        if until(rows[-1]):break
        row=s.frame();row['kind']='frame';rows.append(row)
    else:raise AssertionError(f'{name}: the sequence did not end ({rows[-1]["tasks"][6]}).')
    states=[]
    for row in rows:
        if not states or states[-1]!=row['tasks'][6][1]:states.append(row['tasks'][6][1])
    calls=sorted({(c[0],c[1]) for row in rows for c in row['calls'] if c[0] in (0x80089160,0x800894c8,0x80039e60)})
    print(f'XENO_WORLDMAP_SHIP_SEQUENCE case={name} arrival_mode={mode} frames={len(rows)} states={",".join(f"{v:x}" for v in states)} '
          f'end=({rows[-1]["tasks"][6][4]>>12},{rows[-1]["tasks"][6][6]>>12}) leave={rows[-1]["leave"]} exit={rows[-1]["exit"]} hull={sorted({r["hull"] for r in rows})} '
          f'calls={",".join(f"{a:x}:{g:x}" for a,g in calls)} objects={[hex(p[1]) for p in s.objects.pairs] if s.objects else []}',flush=True)
    return dict(name=name,configuration=configuration,**({'progress':progress} if progress is not None else {}),arrival_mode=mode,ids=[0,1,2],in_gear=[0,0,0],gears={'0':0,'1':1,'2':2},words=[[0x400,x,z]]*3,flags=flags,yggdrasil=[x,0,z,heading],
                travel_mode=travel_mode,place=list(place[:2]),**({'place_y':place[2]} if len(place)>2 else {}),heading=heading,gear_headings=[0,0,0],camera=1,steps=rows)


def main():
    repository=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',type=Path,nargs='?',default=repository/'disc1.bin')
    parser.add_argument('--export-cases',type=Path)
    parser.add_argument('--only',help='comma-separated case names (surface, dock, dock_objects, sail, depart, depart_flying, dive)')
    args=parser.parse_args();only=set(args.only.split(',')) if args.only else None
    def ship(row):return row['tasks'][6]
    cases=[]
    with XenogearsDisc(args.disc) as disc:
        if only is None or 'surface' in only:
            # Surfaced, then a few frames under the pad (up, then nothing).
            done=[]
            def surfaced(row):
                if ship(row)[1] in (3,4):done.append(1)
                return len(done)>=40
            cases.append(run(disc,'surface',2,0x4937-0x100,0x21e2+0x100,0x400,[],lambda row:surfaced(row)))
        if only is None or 'dock' in only:
            # Configuration 2's dock record (18634, 8127, 229 x 277; field 96 entry 0): a step up into it, circle, the sequence.
            ended=[]
            def docked(row):
                if ship(row)[1]==0x40:ended.append(1)
                return len(ended)>=4
            cases.append(run(disc,'dock',1,18634+110,8127+150,0,[(0x1000,0),(0,0),(0,0x20)],docked))
        if only is None or 'dock_objects' in only:
            # Configuration 4's dock record (the same place) with its object tasks running after slots 1..11 (the Thames sails
            # from story progress 0xcd): the dust's angles at 1f8000a0 are the last object write of the frame before.
            ended=[]
            def docked4(row):
                if ship(row)[1]==0x40:ended.append(1)
                return len(ended)>=4
            cases.append(run(disc,'dock_objects',1,18634+110,8127+150,0,[(0x1000,0),(0,0),(0,0x20)],docked4,4,0x100))
        if only is None or 'sail' in only:
            cases.append(run(disc,'sail',4,8951-0x40,19484+0x40,0x400,[],lambda row:row['leave'][0]==1))
        if only is None or 'depart' in only:
            # Arrival mode 3 (8008e474 -> state 0x28): the scripted departure over configuration 2's waypoints 8009b1ac (0x28, 0x29),
            # the wait 0x2a and its field, the hull's instance 0 written by 8008fe90..8008fed4 and 80090620 every frame.
            cases.append(run(disc,'depart',3,21900,14700,0x400,[],lambda row:row['leave'][0]==1 or row['tasks'][6][1]==0x40))
        if only is None or 'depart_flying' in only:
            # The same departure flying (Yggdrasil type 3, travel mode 7, 8008e358: the arrival's height 0x50000 above the
            # ground): instances 1..3 stay shown and slot 8 starts at full spin (800906e0), so the draw composes 2 and 3.
            cases.append(run(disc,'depart_flying',3,21900,14700,0x400,[],lambda row:row['leave'][0]==1,flags=0x4003,travel_mode=7,lift=-0x50000))
        if only is None or 'dive' in only:
            cases.append(run(disc,'dive',5,9000,19000,0x400,[],lambda row:row['leave'][0]==1))
    if args.export_cases:args.export_cases.write_text(json.dumps(dict(configuration=2,cases=cases),separators=(',',':'))+'\n')
    print(f'XENO_WORLDMAP_SHIP_SEQUENCES_ORACLE cases={len(cases)} frames={sum(len(c["steps"]) for c in cases)}',flush=True)


if __name__=='__main__':main()
