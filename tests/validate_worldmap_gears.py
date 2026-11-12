"""Run the map's party, Gear and Yggdrasil tasks as the retail program runs them and export every frame for the typed
owners (runtime/worldmap/WorldMapShip.cs WorldMapGear / WorldMapGearFollower / WorldMapShip, WorldMapEncounters.Control.cs),
checked by tests/domain --worldmap-gears=.

The sandbox is validate_worldmap_travel.Retail over configuration 2 (chunk table, metadata, exit groups, the landmark search
empty, NCLIP computed) with the mover's own altitude calls put back: the terrain height 80093978 runs as retail code, its
coprocessor routines computed as the cutscene oracle computes them (Cutscene.gte), so every task's height +0x2c is the
retail one (the Gear's step is tested against the parked Yggdrasil's cylinder at that height, 8008cb44). The landmark
instances are the record's placements (Cutscene.place). The fixed task list 0x80099e8c entries 1..7 (player 8008a2c8 /
8008a72c, party members 8008b2bc / 8008bb40 / 8008b644, Gears 8008c530 / 8008d3f0 / 8008dd6c with 8008c844 / 8008d678,
Yggdrasil 8008e190 / 8008e76c) are put in task slots 1..7 of a cleared list ([8009be24]) and the retail runner 80097800 runs
them frame after frame (status 0 init, then update), with the pad words written as the frame loop writes them.
Stand-ins, each for a part with no effect on the exported words:
  * the sprite calls of the executable: 80024524 (create) returns a cleared model record of its own (+0x48 set, so the
    animation start takes its normal path), 800245d8 (animation start) stores its animation index at +0xaf as its own
    store 800246d0 does (the tasks read +0xaf back to decide whether to start an animation; the index is exported),
    80022000 (a model word) returns;
  * the effect emitter start 80089160 and group stop 800894c8 (effects; drawn by the effect lane) and the minimap marker
    ring 80074794 are recorded and return;
  * the encounter step 8007528c is counted and returns (converted as WorldMapEncounters.Step); the timer reset 80075228
    is recorded and returns (WorldMapEncounters.Reset);
  * the map loop's L2+R2 toggle runs as retail code from 80071594 (the copy to +0x183c, the seating 800715dc..80071680
    and 80075d4c) to 8007168c; its gate 800714c8..80071590 is WorldMapEncounters.FootToggle / AdvanceControl's.
Cases:
  * foot: an on-foot arrival (travel mode 1, flags 0x0001) with slot 0's and 1's Gears parked on the map (variable words
    21 / 24 = 0x400 and their places) and slot 2's left in a field (word 27 = 101): the Gear inits (8008c364 table
    800707ac) and the parked branch 8008cca4 / 8008d88c (pose 3); the leader walks (the shared trail 8009cec4 advances,
    8008aa8c); L2+R2 seats the party (80075d4c); the Gear drives and the party Gears stand on the shared trail;
  * reboard: a Gear arrival (travel mode 2, flags 0x0001, every slot in its Gear) beside the parked sand cruiser
    (type 1); the Gear drives to the hull until its cylinder test (8008c040 against the ship's 8008eb54 registration)
    hits, circle asks to re-board (80090d84 -> 8008c9cc), Gear phases 8..12 and party Gear phases 8..10 walk in, the ship
    counts the arrivals (message 4, 8008e7b8) and rises (state 0xc, 8008f6ec) into state 3.
"""
import argparse
import json
import struct
import sys
from pathlib import Path

from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_S1,UC_MIPS_REG_SP,UC_MIPS_REG_V0,UC_MIPS_REG_V1

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.xenogears_disc import XenogearsDisc
from tests.validate_worldmap_encounters import STATE,RETURN
from tests.validate_worldmap_travel import Retail,HELD,PRESSED,CAMERA,JAL_ALTITUDE
from tests.validate_worldmap_cutscenes import Cutscene,GTE,LANDMARKS,INSTANCES

LIST=0x801d0000
TASKS,RUN,FIXED_LIST=0x8009be24,0x80097800,0x80099e8c
TRAVEL_MODE,PLACE,PARTY_HEADING,MATRICES,CONFIGURATION,PARTY_COUNT=0x8009be10,0x8009c5ac,0x8009c584,0x8009c620,0x8009c610,0x8009c170
FLAGS,YGGDRASIL,GEAR_COPY,SAVED=STATE+0x1834,STATE+0x182c,STATE+0x183c,STATE+0x1820
IDS,IN_GEAR,WORDS,CHARACTERS=0x8006f368,0x8006f8e5,0x8006ef8e,0x8006d940
TRAIL,CURSOR,POSITION,POSITION_HEADING=0x8009cec4,0x8009d154,0x8009d55c,0x8009d52c
CYLINDERS,COUNT,HIT,OWNER=0x8009be6c,0x8009bd04,0x8009d738,0x8009bd60
ALTITUDE_CALLS=(0x800954c0,0x80095538,0x8008bfac)
MODELS=0x801c8000+0x54*INSTANCES   # the stand-in sprite records (0x100 bytes each), after the landmark instances
LOGGED={0x80089160:'emitter start',0x800894c8:'emitter group stop',0x80074794:'minimap marker',0x80075228:'encounter timer reset'}
ENCOUNTER_STEP=0x8007528c
TOGGLE,TOGGLE_END=0x80071594,0x8007168c


def s16(value):return value-0x10000 if value&0x8000 else value


class Tasks:
    def __init__(self,disc,configuration=2):
        self.oracle=oracle=Retail(disc,configuration);self.box=box=oracle.box;self.package=oracle.package
        for call in ALTITUDE_CALLS:box.write(call,struct.pack('<I',JAL_ALTITUDE))
        self.steps=0;self.log=[];self.models=0
        cpu=box.cpu
        def back(value=0):cpu.reg_write(UC_MIPS_REG_V0,value&0xffffffff);cpu.reg_write(UC_MIPS_REG_PC,cpu.reg_read(UC_MIPS_REG_RA))
        def encounter(c,address,size,data):self.steps+=1;back()
        def create(c,address,size,data):
            model=MODELS+self.models*0x100;self.models+=1;box.write(model,bytes(0x100));box.word(model+0x48,1);box.write(model+0xaf,b'\xff');back(model)
        def animate(c,address,size,data):
            model,index=cpu.reg_read(UC_MIPS_REG_A0),cpu.reg_read(UC_MIPS_REG_A1)&0xff;box.write(model+0xaf,bytes([index]));back()
        def logged(c,address,size,data):self.log.append([address,s16(cpu.reg_read(UC_MIPS_REG_A0)&0xffff)]);back()
        cpu.hook_add(UC_HOOK_CODE,encounter,begin=ENCOUNTER_STEP,end=ENCOUNTER_STEP)
        cpu.hook_add(UC_HOOK_CODE,create,begin=0x80024524,end=0x80024524)
        cpu.hook_add(UC_HOOK_CODE,animate,begin=0x800245d8,end=0x800245d8)
        cpu.hook_add(UC_HOOK_CODE,lambda c,a,s,d:back(),begin=0x80022000,end=0x80022000)
        for address in LOGGED:cpu.hook_add(UC_HOOK_CODE,logged,begin=address,end=address)
        cut=Cutscene.__new__(Cutscene);cut.box=box;cut.cpu=cpu;cut.program=box.program;cut.saved={};cut.log=[]
        cpu.hook_add(UC_HOOK_CODE,cut.gte,begin=min(GTE),end=max(GTE))
        box.word(MATRICES,LANDMARKS);box.write(LANDMARKS,bytes(0x54*INSTANCES));cut.place(disc,configuration)
        box.word(TASKS,LIST);box.write(LIST,bytes(0x2000));box.word(CONFIGURATION,configuration)
        box.word(COUNT,0);box.write(CYLINDERS,bytes(32*0x18));box.write(HIT,b'\0');box.write(OWNER,b'\0')
        for slot in range(1,8):
            init,update=struct.unpack('<2I',box.read(FIXED_LIST+slot*8,8));box.word(LIST+slot*0x80+0x18,init);box.word(LIST+slot*0x80+0x1c,update)

    def ground(self,x,z):return self.box.call(0x80093978,x,z)

    def campaign(self,ids,in_gear,words,flags,yggdrasil,travel_mode,place,heading,gears):
        """The campaign words the tasks read: party ids, in-Gear bytes, variable words 21..29 (field, x, z), the travel flags,
        the saved Yggdrasil place, the travel mode and the arrival place (80073448's words); each character's record +0
        (its Gear, 0xff none)."""
        box=self.box
        for slot in range(3):
            box.write(IDS+slot,bytes([ids[slot]]));box.write(IN_GEAR+slot,bytes([in_gear[slot]]))
            box.write(WORDS+slot*6,struct.pack('<3H',*words[slot]))
        for character,gear in gears.items():box.write(CHARACTERS+character*0xa4,bytes([gear]))
        box.half(FLAGS,flags);box.write(YGGDRASIL,struct.pack('<4H',*yggdrasil));box.word(TRAVEL_MODE,travel_mode)
        box.word(PLACE,place[0]);box.word(PLACE+8,place[1]);box.half(PARTY_HEADING,heading);box.half(CAMERA,0)
        box.word(PARTY_COUNT,sum(1 for value in ids if value!=0xff))

    def frame(self,held=0,pressed=0):
        box=self.box;box.half(HELD,held);box.half(PRESSED,pressed);box.word(0x8009d804,0)
        self.log=[];steps=self.steps;box.call(RUN);return self.snapshot(held,pressed,self.steps-steps)

    def toggle(self):
        """80071594..80071688: the in-Gear bytes copied to +0x183c.., the slots with a Gear seated, 80075d4c."""
        cpu=self.box.cpu;cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_S1,IN_GEAR);cpu.reg_write(UC_MIPS_REG_V1,0)
        cpu.emu_start(TOGGLE,TOGGLE_END,count=200000)
        if cpu.reg_read(UC_MIPS_REG_PC)!=TOGGLE_END:raise AssertionError('The L2+R2 fragment did not end.')

    def snapshot(self,held,pressed,steps):
        box=self.box
        def u(address,fmt):return struct.unpack(fmt,box.read(address,struct.calcsize(fmt)))
        tasks=[]
        for slot in range(1,8):
            r=LIST+slot*0x80;model=u(r+0x4c,'<I')[0]
            phase,timer,hidden=u(r+0x20,'<3h');x,y,z=u(r+0x28,'<3i');heading=u(r+0x48,'<H')[0]
            tasks.append([u(r,'<h')[0],phase,timer,hidden,x,y,z,heading,box.read(model+0xaf,1)[0] if model else -1,u(r+0x58,'<i')[0],u(r+0x74,'<i')[0],u(r+4,'<h')[0]])
        trail=[list(struct.unpack_from('<3i4xH',box.read(TRAIL+i*0x14,0x14),0)) for i in range(32)]
        return dict(held=held,pressed=pressed,steps=steps,tasks=tasks,trail=[[t[0],t[2],t[3]] for t in trail],cursor=box.half(CURSOR),
            travel_mode=box.word(TRAVEL_MODE),flags=box.half(FLAGS)&0xffff,in_gear=list(box.read(IN_GEAR,3)),copy=list(u(GEAR_COPY,'<3H')),
            words=[list(u(WORDS+slot*6,'<3H')) for slot in range(3)],saved=list(u(SAVED,'<6H')),yggdrasil=list(u(YGGDRASIL,'<4H')),
            position=list(u(POSITION,'<3i')),position_heading=u(POSITION_HEADING,'<H')[0],count=box.half(COUNT),hit=box.read(HIT,1)[0],owner=box.read(OWNER,1)[0],
            cylinders=[list(struct.unpack_from('<h2x4ih2x',box.read(CYLINDERS+i*0x18,0x18))) for i in range(4)],calls=self.log)


def walkable(package,x,z,radius=0x80):
    return all(package.terrain_type(x+dx*4096,z+dz*4096) not in (2,4) for dx in range(-radius,radius+1,16) for dz in range(-radius,radius+1,16))


def foot(disc):
    t=Tasks(disc);package=t.package;box=t.box
    # Bart's desert south of Bledavik (the travel oracle's drive ends near 21900, 14700): the party arrives on foot.
    x,z=21800,14800
    assert walkable(package,x<<12,z<<12),('The on-foot arrival is not on open ground',x,z)
    ids=(0,1,2)    # Fei, Elly, Citan: each with a Gear (character record +0)
    words=((0x400,x+0x30,z-0x20),(0x400,x-0x40,z+0x10),(101,7,9))
    t.campaign(ids,(0,0,0),words,0x0001,(21600,0,14600,0x400),1,(x<<12,z<<12),0x200,{0:0,1:1,2:2})
    for slot,heading in enumerate((0x123,0x456,0x789)):box.half(SAVED+6+slot*2,heading)
    frames=[t.frame()]
    script=[(0x1000,0)]*24+[(0x2000,0)]*12+[(0,0)]*3
    for held,pressed in script:frames.append(t.frame(held,pressed))
    t.toggle();toggled=t.snapshot(0,0,0)
    after=[]
    for held,pressed in [(0x8000,0)]*40+[(0x4000,0)]*10:after.append(t.frame(held,pressed))
    print(f'XENO_WORLDMAP_GEARS case=foot frames={len(frames)} walk_cursor={frames[-1]["cursor"]} gears_init={[(r[3],r[4]>>12,r[6]>>12,r[8]) for r in frames[0]["tasks"][3:6]]} '
          f'toggle_in_gear={toggled["in_gear"]} copy={toggled["copy"]} travel_mode={toggled["travel_mode"]} words={toggled["words"]} after={after[-1]["tasks"][3][4]>>12},{after[-1]["tasks"][3][6]>>12}',flush=True)
    return dict(name='foot',ids=list(ids),words=[list(w) for w in words],flags=0x0001,yggdrasil=[21600,0,14600,0x400],travel_mode=1,place=[x<<12,z<<12],heading=0x200,
                gear_headings=[0x123,0x456,0x789],frames=frames,toggled=toggled,after=after)


def reboard(disc):
    t=Tasks(disc);package=t.package;box=t.box
    # The sand cruiser parked on the desert; the party arrives in its Gears 0xa0 units south of it.
    sx,sz=21900,14700;x,z=sx,sz+0xa0
    assert walkable(package,x<<12,z<<12) and walkable(package,sx<<12,sz<<12),('The re-board ground is not open',sx,sz)
    ids=(0,1,2);words=((0x400,x,z),(0x400,x,z),(0x400,x,z))
    t.campaign(ids,(1,1,1),words,0x0001,(sx,0,sz,0x300),2,(x<<12,z<<12),0x800,{0:0,1:1,2:2})
    frames=[t.frame()]
    for _ in range(300):
        row=t.frame(0x1000,0);frames.append(row)
        if row['hit']:break
    else:raise AssertionError('The Gear never reached the parked hull.')
    frames.append(t.frame(0,0x20))
    for _ in range(600):
        row=t.frame(0,0);frames.append(row)
        if row['tasks'][6][1]==3:break
    else:raise AssertionError('The Yggdrasil did not rise into state 3.')
    for held in [0x1000]*6:frames.append(t.frame(held,0))
    phases=sorted({row['tasks'][3][1] for row in frames});follower=sorted({row['tasks'][4][1] for row in frames})
    print(f'XENO_WORLDMAP_GEARS case=reboard frames={len(frames)} gear_phases={phases} follower_phases={follower} flags={frames[-1]["flags"]:#06x} travel_mode={frames[-1]["travel_mode"]} '
          f'in_gear={frames[-1]["in_gear"]} ship=({frames[-1]["tasks"][6][4]>>12},{frames[-1]["tasks"][6][6]>>12}) ship_state={frames[-1]["tasks"][6][1]}',flush=True)
    return dict(name='reboard',ids=list(ids),words=[list(w) for w in words],flags=0x0001,yggdrasil=[sx,0,sz,0x300],travel_mode=2,place=[x<<12,z<<12],heading=0x800,
                gear_headings=[0,0,0],frames=frames)


def main():
    repository=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',type=Path,nargs='?',default=repository/'disc1.bin')
    parser.add_argument('--export-cases',type=Path)
    args=parser.parse_args()
    with XenogearsDisc(args.disc) as disc:
        cases=[foot(disc),reboard(disc)]
    if args.export_cases:args.export_cases.write_text(json.dumps(dict(configuration=2,cases=cases),separators=(',',':'))+'\n')
    print(f'XENO_WORLDMAP_GEARS_ORACLE cases={len(cases)} frames={sum(len(c["frames"])+len(c.get("after",[])) for c in cases)}',flush=True)


if __name__=='__main__':main()
