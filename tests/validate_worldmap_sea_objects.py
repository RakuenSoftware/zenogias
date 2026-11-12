"""Run the map's sea objects as the retail program runs them beside the Yggdrasil at sea and export every frame for the
typed owners (runtime/worldmap/WorldMapSeaObjects.cs, WorldMapShip.cs), checked by tests/domain --worldmap-sea-objects=.

Per configuration whose object list (8009a034[configuration], registered by the playable set-up at 8007272c..8007277c
after the fixed list 0x80099e8c, so the objects take task slots 15, 16, ...) names the Thames (80087c6c / 80087fd0):
  * the sandbox of validate_worldmap_travel.py loads the configuration (chunk table, metadata, exit groups; the mover's own
    altitude calls removed, the landmark search empty, NCLIP computed); the landmark instances are the record's placements
    (80084580, as tests/validate_worldmap_cutscenes.Cutscene.place fills them); the coprocessor routines the objects reach
    (VectorNormal, OuterProduct0/12, MulMatrix0, SquareRoot0, ApplyMatrix) are computed as the cutscene oracle computes them;
  * the Yggdrasil task (slot 7, 8008e190 / 8008e76c, travel mode 5, type 2) and the Thames (slot 15) run frame after frame
    in the runner's slot order with the pad words written as the frame loop writes them. The terrain height 80093978 runs
    as retail code (the Thames stands on it); the sea surface 80093a5c returns 0 as in validate_worldmap_sea.py (it only
    writes the hull's height, and every cylinder test at sea is checked here to hold for any wave of the surface's
    +-32 units: the span is never within 0x20 units of the summed heights); the effect emitter calls are recorded.
Exported per frame: the ship (place, heading, state, shown name, message, the exit record pointer 8009d7d8), the cylinder
test's result (8009d738, 8009bd60), the cylinder list 8009be6c and its count 8009bd04, the Thames's task slot (0x80 bytes),
its landmark instance (rotation, place, parent), the heading history 8009cd68, the campaign words +0x1844..+0x184a and the
emitter calls.
"""
import argparse
import json
import struct
import sys
from pathlib import Path

from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_PC,UC_MIPS_REG_RA

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.xenogears_disc import XenogearsDisc
from tests.validate_worldmap_encounters import STATE
from tests.validate_worldmap_travel import Retail,HELD,PRESSED,CAMERA,SHOWN,MESSAGE
from tests.validate_worldmap_cutscenes import Cutscene,GTE,LOGGED,LANDMARKS,INSTANCES

LIST=0x801d0000
SHIP,THAMES,DRIFT=7,15,16
TASKS,TRAVEL_MODE,PLACE,PARTY_HEADING,MATRICES,CONFIGURATION=0x8009be24,0x8009be10,0x8009c5ac,0x8009c584,0x8009c620,0x8009c610
FLAGS,SAVED,THAMES_WORDS,PROGRESS=STATE+0x1834,STATE+0x182c,STATE+0x1844,0x8006ef64
CYLINDERS,COUNT,HIT,OWNER,EXIT_RECORD,HEADINGS=0x8009be6c,0x8009bd04,0x8009d738,0x8009bd60,0x8009d7d8,0x8009cd68
OBJECTS,FIXED_LIST=0x8009a034,0x80099e8c
INSTANCE_TABLE,DRIFT_TABLE,DRIFT_WORDS=0x8009b674,0x8009b688,STATE+0x184c
SEA=0x80093a5c
ENCOUNTER_STEP=0x8007528c


def s16(value):return value-0x10000 if value&0x8000 else value


def run(disc,configuration,name,progress,placed,offset,script,drifted=(0,0,0,0,0,0)):
    oracle=Retail(disc,configuration);box=oracle.box;package=oracle.package
    box.write(SEA,struct.pack('<2I',0x03e00008,0x00001021))
    steps=[0]
    def encounter(cpu,address,size,data):
        steps[0]+=1;cpu.reg_write(UC_MIPS_REG_PC,cpu.reg_read(UC_MIPS_REG_RA))
    box.cpu.hook_add(UC_HOOK_CODE,encounter,begin=ENCOUNTER_STEP,end=ENCOUNTER_STEP)
    cut=Cutscene.__new__(Cutscene);cut.box=box;cut.cpu=box.cpu;cut.program=box.program;cut.saved={};cut.log=[]
    box.cpu.hook_add(UC_HOOK_CODE,cut.gte,begin=min(GTE),end=max(GTE))
    for address in LOGGED:box.cpu.hook_add(UC_HOOK_CODE,cut.gte,begin=address,end=address)
    box.word(MATRICES,LANDMARKS);box.write(LANDMARKS,bytes(0x54*INSTANCES));cut.place(disc,configuration)
    box.word(TASKS,LIST);box.write(LIST,bytes(0x2000));box.word(CONFIGURATION,configuration)
    pairs=box.word(OBJECTS+configuration*4)&0xffffffff
    if struct.unpack('<4I',box.read(pairs,16))!=(0x80087c6c,0x80087fd0,0x80088570,0x80088720):raise AssertionError(f'Configuration {configuration} lists no Thames and drifting object first.')
    drift_instance=box.half(DRIFT_TABLE+configuration*2)&0xffff
    instance=box.half(INSTANCE_TABLE+configuration*2)&0xffff
    # Campaign words: story progress, aboard type 2, the Thames words (+0x184a placed or not).
    box.half(PROGRESS,progress);box.half(FLAGS,0x4002);box.word(TRAVEL_MODE,5);box.write(SAVED,bytes(8))
    box.write(THAMES_WORDS,struct.pack('<4H',*placed));box.write(DRIFT_WORDS,struct.pack('<6H',*drifted))
    box.word(COUNT,0);box.write(CYLINDERS,bytes(32*0x18));box.write(HIT,b'\0');box.write(OWNER,b'\0')
    # The Thames's init (slot 15) reads only the campaign words, the ship's init (slot 7) nothing of the Thames: their order is free.
    record=LIST+THAMES*0x80;box.word(record+0x18,0x80087c6c);box.word(record+0x1c,0x80087fd0)
    cut.log=[];oracle.run(0x80087c6c,THAMES);init_calls=cut.log;cut.log=[]
    drift=LIST+DRIFT*0x80;box.word(drift+0x18,0x80088570);box.word(drift+0x1c,0x80088720);oracle.run(0x80088570,DRIFT)
    tx,tz=box.word(record+0x28)>>12,box.word(record+0x30)>>12
    # The ship starts at sea at the offset from the Thames (the nearest sea cell along x).
    x,z=tx+offset[0],tz+offset[1]
    for step in range(64):
        if package.terrain_type(x<<12,z<<12)==2:break
        x+=-16 if offset[0]<0 else 16
    else:raise AssertionError(f'No sea near the Thames of configuration {configuration}.')
    box.word(PLACE,x<<12);box.word(PLACE+8,z<<12);box.half(PARTY_HEADING,0x400);box.half(CAMERA,0)
    ship=LIST+SHIP*0x80;box.word(ship+0x18,0x8008e190);box.word(ship+0x1c,0x8008e76c)
    oracle.run(0x8008e190,SHIP)
    def u(address,fmt):return struct.unpack(fmt,box.read(address,struct.calcsize(fmt)))
    start=dict(x=u(ship+0x28,'<i')[0],z=u(ship+0x30,'<i')[0],heading=u(ship+0x48,'<H')[0],state=u(ship+0x20,'<h')[0])
    def snapshot():
        thames=box.read(record,0x80);inst=box.read(LANDMARKS+instance*0x54,0x54);parent=u(LANDMARKS+instance*0x54+0x50,'<I')[0]
        return dict(thames=thames.hex(),instance=list(struct.unpack_from('<9h',inst,0x20))+list(struct.unpack_from('<3i',inst,8)),
            parents=[(u(LANDMARKS+i*0x54+0x50,'<I')[0]-LANDMARKS)//0x54 if u(LANDMARKS+i*0x54+0x50,'<I')[0] else -1 for i in range(instance-4,instance+1)],
            headings=[s16(v) for v in u(HEADINGS,'<128H')][0::2],count=box.half(COUNT),
            cylinders=[list(struct.unpack_from('<h2x4i h2x',box.read(CYLINDERS+i*0x18,0x18))) for i in range(32)],
            words=list(u(THAMES_WORDS,'<4H')),hit=box.read(HIT,1)[0],owner=box.read(OWNER,1)[0],
            drift=box.read(drift,0x80).hex(),drift_words=list(u(DRIFT_WORDS,'<6H')),
            drift_instances=[list(struct.unpack_from('<9h',box.read(LANDMARKS+i*0x54,0x54),0x20))+list(struct.unpack_from('<3i',box.read(LANDMARKS+i*0x54,0x54),8))
                +[(u(LANDMARKS+i*0x54+0x50,'<I')[0]-LANDMARKS)//0x54 if u(LANDMARKS+i*0x54+0x50,'<I')[0] else -1] for i in range(drift_instance,drift_instance+14)])
    initial=snapshot();frames=[];margins=[]
    for held,pressed in script:
        box.half(HELD,held);box.half(PRESSED,pressed);box.word(0x8009d804,0)
        before=steps[0];cut.log=[]
        oracle.run(0x8008e76c,SHIP);ship_calls=cut.log;cut.log=[]
        oracle.run(0x80087fd0,THAMES);thames_calls=cut.log;cut.log=[]
        oracle.run(0x80088720,DRIFT);drift_calls=cut.log;cut.log=[]
        if drift_calls:raise AssertionError(f'{name}: the drifting object made calls {drift_calls}.')
        state=u(ship+0x20,'<h')[0]
        row=dict(held=held,pressed=pressed,x=u(ship+0x28,'<i')[0],z=u(ship+0x30,'<i')[0],heading=u(ship+0x48,'<H')[0],state=state,
            shown=box.half(SHOWN),message=box.half(MESSAGE),exit_record=box.word(EXIT_RECORD)&0xffffffff,stepped=steps[0]-before,
            saved=list(u(SAVED,'<4H')),ship_calls=ship_calls,calls=thames_calls,**snapshot())
        frames.append(row)
        # The sea surface stand-in cannot change a test: every registered cylinder's span from the hull at sea (0x18000)
        # stays more than 0x20 units from the summed heights (0x20 + the cylinder's).
        if state==4:
            for owner,cx,cy,cz,height,radius in row['cylinders'][:row['count']]:
                span=(cy-(0x18000-(0x20<<12)) if 0x18000<cy else 0x18000-(cy-(height<<12)))>>12
                margins.append(abs(span-(0x20+height)))
        if state not in (3,4):break
    if margins and min(margins)<=0x20:raise AssertionError(f'{name}: a cylinder test at sea lies within {min(margins)} units of its height limit; the sea surface stand-in is not sound.')
    hits=sum(1 for f in frames if f['hit']);exits=sum(1 for f in frames if f['exit_record'] in (0x8009b6c4,0x8009b6d4))
    print(f'XENO_WORLDMAP_SEA_OBJECTS case={name} configuration={configuration} progress={progress:#x} instance={instance} thames=({tx},{tz}) ship=({x},{z}) frames={len(frames)} hits={hits} object_exit_frames={exits} end=({frames[-1]["x"]>>12},{frames[-1]["z"]>>12}) thames_end=({struct.unpack_from("<i",bytes.fromhex(frames[-1]["thames"]),0x28)[0]>>12},{struct.unpack_from("<i",bytes.fromhex(frames[-1]["thames"]),0x30)[0]>>12}) margin={min(margins) if margins else -1}',flush=True)
    return dict(name=name,configuration=configuration,progress=progress,placed=list(placed),drifted=list(drifted),instance=instance,drift_instance=drift_instance,start=start,init_calls=init_calls,initial=initial,frames=frames)


def main():
    repository=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',type=Path,nargs='?',default=repository/'disc1.bin')
    parser.add_argument('--export-cases',type=Path)
    parser.add_argument('--configurations',default='3,4,5,6,7')
    args=parser.parse_args()
    # Pad words (800712d0's layout): 0x2000 right, 0x8000 left, 0x1000 up, 0x4000 down, 0x20 circle.
    ram=[(0x2000,0)]*45+[(0,0)]*20+[(0,0x20)]+[(0,0)]*4
    sail=[(0,0)]*150+[(0x8000,0)]*30+[(0,0)]*60
    cases=[]
    with XenogearsDisc(args.disc) as disc:
        for configuration in (int(value) for value in args.configurations.split(',')):
            # Story progress from 0xcd: the Thames sails its route (first placing: route point 0); before, it lies still.
            cases.append(run(disc,configuration,f'c{configuration}-ram',0xcd,(0,0,0,0),(-0x140,0),ram))
            cases.append(run(disc,configuration,f'c{configuration}-sail',0x100,(0,0,0,0),(0x600,0x600),sail))
        cases.append(run(disc,4,'c4-docked',0x40,(0,0,0,0),(-0x140,0),ram))
        cases.append(run(disc,4,'c4-resumed',0x100,(15000,16000,3,1),(-0x140,0),ram,(0x1234,30000,0x5678,32700,1,0)))
    print(f'XENO_WORLDMAP_SEA_OBJECTS_ORACLE cases={len(cases)} frames={sum(len(c["frames"]) for c in cases)} configurations={args.configurations} routines=80087c6c,80087fd0,80088570,80088720,8008bfd4,8008c040,8008e078',flush=True)
    if args.export_cases:args.export_cases.write_text(json.dumps(cases,separators=(',',':'))+'\n')


if __name__=='__main__':main()
