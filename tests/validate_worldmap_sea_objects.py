"""Run the map's object tasks as the retail program runs them beside the Yggdrasil at sea and export every frame for the
typed owners (runtime/worldmap/WorldMapSeaObjects*.cs, WorldMapShip.cs), checked by tests/domain --worldmap-sea-objects=.

Per configuration the object list 8009a034[configuration] (registered by the playable set-up at 8007272c..8007277c after
the fixed list 0x80099e8c, so the objects take task slots 15, 16, ...) is registered whole, every routine pair it names:
  * the sandbox of validate_worldmap_travel.py loads the configuration (chunk table, metadata, exit groups; the mover's own
    altitude calls removed, the landmark search empty, NCLIP computed); the landmark instances are the record's placements
    (80084580, as tests/validate_worldmap_cutscenes.Cutscene.place fills them), each with its model block (+0x40 = the
    models section [8009cd48] + 0x10 + model * 0x38) and two packet buffers (+0x48, +0x4c, the block's +4 halfword times 0x28
    bytes: the first filled with a known pattern, the second cleared) so the packet writer 80087904 runs on them; the
    coprocessor routines the tasks reach (VectorNormal, OuterProduct0/12, MulMatrix0, SquareRoot0) are computed as the
    cutscene oracle computes them;
  * the runner 80097800 is followed: the first pass calls each object's init (state 0) and the Yggdrasil task's init
    (slot 7, 8008e190 / 8008e76c, travel mode 5, type 2); each later frame calls the ship's update, then every object update
    whose state is 1, each return written to the slot's state (+0). The pad words are written as the frame loop writes them.
    The ground 80093978 and the sea surface 80093a5c run as retail code with the wave phase 8009c618 = 0x400 and the draw
    clock 8009c5bc = 0x40 * frame (the draw task, slot 14, advances it after the ship); the effect emitter calls are recorded.
Exported per frame: the ship (place, height +0x2c, heading, state, shown name, message, exit record 8009d7d8, encounter
step, the saved cells +0x182c..+0x1832), the cylinder test's result (8009d738, 8009bd60), the cylinder list 8009be6c and its
count 8009bd04, a digest of every object slot (0x80 bytes each), a digest of the landmark instances from 4 on (+0 shown flag,
+0x20 rotation, +8 place, +0x50 parent; instances 0..3 are the Yggdrasil task's: 8008e33c / 8008f9b0 / 8008e3f0 / 80090630),
the Thames's heading history 8009cd68, the campaign words +0x1844..+0x1856 and the emitter calls per slot; after the init and
on the last frame the packet buffers' digests. The first frames carry every slot and instance in full.
"""
import argparse
import hashlib
import json
import struct
import sys
from pathlib import Path

from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_PC,UC_MIPS_REG_RA

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.xenogears_disc import XenogearsDisc
from tests.validate_worldmap_encounters import STATE,METADATA
from tests.validate_worldmap_travel import Retail,HELD,PRESSED,CAMERA,SHOWN,MESSAGE
from tests.validate_worldmap_cutscenes import Cutscene,GTE,LOGGED,LANDMARKS,INSTANCES

LIST=0x801d0000
SHIP,FIRST=7,15
TASKS,TRAVEL_MODE,PLACE,PARTY_HEADING,MATRICES,CONFIGURATION=0x8009be24,0x8009be10,0x8009c5ac,0x8009c584,0x8009c620,0x8009c610
FLAGS,SAVED,WORDS,PROGRESS=STATE+0x1834,STATE+0x182c,STATE+0x1844,0x8006ef64
CYLINDERS,COUNT,HIT,OWNER,EXIT_RECORD,HEADINGS=0x8009be6c,0x8009bd04,0x8009d738,0x8009bd60,0x8009d7d8,0x8009cd68
OBJECTS,THAMES_TABLE,MODELS=0x8009a034,0x8009b674,0x8009cd48
CLOCK,PHASE=0x8009c5bc,0x8009c618
ENCOUNTER_STEP=0x8007528c
BUFFERS=0x80200000          # extra memory for the instances' packet buffers
SHIP_INSTANCES=4
# Rays from an anchor {dx, dz, the pad word that drives back toward it}: 0x2000 right (+x), 0x8000 left, 0x1000 up (-z), 0x4000 down.
RAYS=((-1,0,0x2000),(1,0,0x8000),(0,1,0x1000),(0,-1,0x4000),(-1,1,0x3000),(1,1,0x9000),(-1,-1,0x6000),(1,-1,0xc000))


def s16(value):return value-0x10000 if value&0x8000 else value


def digest(values):return hashlib.sha256(struct.pack(f'<{len(values)}i',*values)).hexdigest()[:16]


def pattern(index,size):return bytes((k*13+index*29+7)&0xff for k in range(size))


def run(disc,configuration,name,progress,placed,anchor,offset,script,drifted=(0,0,0,0,0,0)):
    oracle=Retail(disc,configuration);box=oracle.box;package=oracle.package
    box.cpu.mem_map(0x200000,0x400000)
    steps=[0]
    def encounter(cpu,address,size,data):
        steps[0]+=1;cpu.reg_write(UC_MIPS_REG_PC,cpu.reg_read(UC_MIPS_REG_RA))
    box.cpu.hook_add(UC_HOOK_CODE,encounter,begin=ENCOUNTER_STEP,end=ENCOUNTER_STEP)
    cut=Cutscene.__new__(Cutscene);cut.box=box;cut.cpu=box.cpu;cut.program=box.program;cut.saved={};cut.log=[]
    box.cpu.hook_add(UC_HOOK_CODE,cut.gte,begin=min(GTE),end=max(GTE))
    for address in LOGGED:box.cpu.hook_add(UC_HOOK_CODE,cut.gte,begin=address,end=address)
    box.word(MATRICES,LANDMARKS);box.write(LANDMARKS,bytes(0x54*INSTANCES));cut.place(disc,configuration);count=cut.count
    # The models section (metadata section 1) as [8009cd48]; per instance its block and two packet buffers.
    models=METADATA+struct.unpack_from('<i',box.read(METADATA+8,4))[0];box.word(MODELS,models);buffers=[];at=BUFFERS
    for index in range(count):
        base=LANDMARKS+index*0x54;block=models+0x10+(box.half(base+2)&0xffff)*0x38;size=(box.half(block+4)&0xffff)*0x28
        box.word(base+0x40,block);box.word(base+0x48,at);box.word(base+0x4c,at+size);box.write(at,pattern(index,size));box.write(at+size,bytes(size))
        buffers.append((at,size));at+=2*size
        if at>BUFFERS+0x400000:raise AssertionError('The packet buffers do not fit.')
    box.word(TASKS,LIST);box.write(LIST,bytes(0x2000));box.word(CONFIGURATION,configuration)
    pairs=[];table=box.word(OBJECTS+configuration*4)&0xffffffff
    while True:
        init,update=struct.unpack('<2I',box.read(table+len(pairs)*8,8))
        if init==0:break
        pairs.append((init,update))
    slots=list(range(FIRST,FIRST+len(pairs)))
    # Campaign words: story progress, aboard type 2, the Thames and drifting object words.
    box.half(PROGRESS,progress);box.half(FLAGS,0x4002);box.word(TRAVEL_MODE,5);box.write(SAVED,bytes(8))
    box.write(WORDS,struct.pack('<4H',*placed)+struct.pack('<6H',*drifted))
    box.word(COUNT,0);box.write(CYLINDERS,bytes(32*0x18));box.write(HIT,b'\0');box.write(OWNER,b'\0')
    box.word(CLOCK,0);box.word(PHASE,0x400)
    # The first runner pass: the objects' inits read no word the ship's init writes (instances 0..3, its slot), so they run first.
    init_calls={}
    for slot,(init,update) in zip(slots,pairs):
        record=LIST+slot*0x80;box.word(record+0x18,init);box.word(record+0x1c,update)
        cut.log=[];state=oracle.run(init,slot);box.half(record,state);init_calls[slot]=cut.log
    # The ship starts at sea at the offset from the anchor (the Thames's place, or an instance's): the nearest sea cell along x.
    if anchor=='thames':
        record=LIST+slots[[p[0] for p in pairs].index(0x80087c6c)]*0x80;ax,az=box.word(record+0x28)>>12,box.word(record+0x30)>>12
    else:
        ax,az=box.word(LANDMARKS+anchor*0x54+8),box.word(LANDMARKS+anchor*0x54+0x10)
    if offset is None:
        # The nearest sea cell on the eight rays from the anchor (0x80 units out and on), the pad held toward the anchor.
        for distance in range(0x80,0x1000,0x20):
            found=next(((ax+dx*distance,az+dz*distance,pad) for dx,dz,pad in RAYS if package.terrain_type((ax+dx*distance)<<12,(az+dz*distance)<<12)==2),None)
            if found:break
        else:raise AssertionError(f'No sea near the anchor {anchor} of configuration {configuration}.')
        x,z,pad=found;script=[(pad,0)]*script+[(0,0)]*10
    else:
        x,z=ax+offset[0],az+offset[1]
        for step in range(64):
            if package.terrain_type(x<<12,z<<12)==2:break
            x+=-16 if offset[0]<0 else 16
        else:raise AssertionError(f'No sea near the anchor {anchor} of configuration {configuration}.')
    box.word(PLACE,x<<12);box.word(PLACE+8,z<<12);box.half(PARTY_HEADING,0x400);box.half(CAMERA,0)
    ship=LIST+SHIP*0x80;box.word(ship+0x18,0x8008e190);box.word(ship+0x1c,0x8008e76c)
    box.half(ship,oracle.run(0x8008e190,SHIP))
    def u(address,fmt):return struct.unpack(fmt,box.read(address,struct.calcsize(fmt)))
    start=dict(x=u(ship+0x28,'<i')[0],z=u(ship+0x30,'<i')[0],y=u(ship+0x2c,'<i')[0],heading=u(ship+0x48,'<H')[0],state=u(ship+0x20,'<h')[0],saved=list(u(SAVED,'<4H')))
    def instance(index):
        raw=box.read(LANDMARKS+index*0x54,0x54);parent=struct.unpack_from('<I',raw,0x50)[0]
        return [struct.unpack_from('<h',raw,0)[0],*struct.unpack_from('<9h',raw,0x20),*struct.unpack_from('<3i',raw,8),(parent-LANDMARKS)//0x54 if parent else -1]
    def snapshot(full):
        records=[box.read(LIST+slot*0x80,0x80) for slot in slots]
        instances=[instance(index) for index in range(SHIP_INSTANCES,count)]
        cylinders=[list(struct.unpack_from('<h2x4ih2x',box.read(CYLINDERS+i*0x18,0x18))) for i in range(32)]
        row=dict(slots=digest([v for r in records for v in struct.unpack('<32i',r)]),instances=digest([v for i in instances for v in i]),
            headings=[s16(v) for v in u(HEADINGS,'<128H')][0::2],count=box.half(COUNT),cylinders=cylinders,
            words=list(u(WORDS,'<10H')),hit=box.read(HIT,1)[0],owner=box.read(OWNER,1)[0])
        if full:row.update(slot_records=[r.hex() for r in records],instance_list=instances)
        return row
    def packets():return [hashlib.sha256(box.read(a,2*n)).hexdigest()[:16] for a,n in buffers]
    states=[box.half(LIST+slot*0x80) for slot in slots]
    initial=dict(snapshot(True),states=states,packets=packets(),calls={str(k):v for k,v in init_calls.items()})
    frames=[];last_states=states
    for index,(held,pressed) in enumerate(script):
        box.half(HELD,held);box.half(PRESSED,pressed);box.word(0x8009d804,0);box.word(CLOCK,index*0x40)
        before=steps[0];cut.log=[]
        box.half(ship,oracle.run(0x8008e76c,SHIP));ship_calls=cut.log;calls={}
        for slot,(init,update) in zip(slots,pairs):
            record=LIST+slot*0x80
            if box.half(record)!=1:continue
            cut.log=[];box.half(record,oracle.run(update,slot))
            if cut.log:calls[str(slot)]=cut.log
        for slot,log in calls.items():
            if pairs[int(slot)-FIRST][0]!=0x80087c6c:raise AssertionError(f'{name}: slot {slot} ({pairs[int(slot)-FIRST][0]:x}) made calls {log}.')
        state=u(ship+0x20,'<h')[0]
        row=dict(held=held,pressed=pressed,x=u(ship+0x28,'<i')[0],z=u(ship+0x30,'<i')[0],y=u(ship+0x2c,'<i')[0],heading=u(ship+0x48,'<H')[0],state=state,
            shown=box.half(SHOWN),message=box.half(MESSAGE),exit_record=box.word(EXIT_RECORD)&0xffffffff,stepped=steps[0]-before,
            saved=list(u(SAVED,'<4H')),ship_calls=ship_calls,calls=calls,states=[box.half(LIST+slot*0x80) for slot in slots],**snapshot(index<3))
        frames.append(row)
        if state not in (3,4):break
    final_packets=packets()
    if final_packets!=initial['packets']:raise AssertionError(f'{name}: an update rewrote packets.')
    hits=sum(1 for f in frames if f['hit']);exits=sum(1 for f in frames if f['exit_record'] in (0x8009b6c4,0x8009b6d4))
    owners=sorted({f['owner'] for f in frames if f['hit']})
    print(f'XENO_WORLDMAP_SEA_OBJECTS case={name} configuration={configuration} progress={progress:#x} tasks={",".join(f"{i:x}" for i,_ in pairs)} states={states}->{frames[-1]["states"]} anchor={anchor}@({ax},{az}) ship=({x},{z}) frames={len(frames)} hits={hits} owners={owners} object_exit_frames={exits} end=({frames[-1]["x"]>>12},{frames[-1]["z"]>>12}) heights={len({f["y"] for f in frames})}',flush=True)
    return dict(name=name,configuration=configuration,progress=progress,placed=list(placed),drifted=list(drifted),pairs=[list(p) for p in pairs],
        buffers=[n for _,n in buffers],start=start,initial=initial,frames=frames,final_packets=final_packets)


def main():
    repository=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',type=Path,nargs='?',default=repository/'disc1.bin')
    parser.add_argument('--export-cases',type=Path)
    parser.add_argument('--configurations',default='0,3,4,5,6,7,8')
    args=parser.parse_args()
    # Pad words (800712d0's layout): 0x2000 right, 0x8000 left, 0x1000 up, 0x4000 down, 0x20 circle.
    ram=[(0x2000,0)]*45+[(0,0)]*20+[(0,0x20)]+[(0,0)]*4
    sail=[(0,0)]*150+[(0x8000,0)]*30+[(0,0)]*60
    cases=[];configurations=[int(value) for value in args.configurations.split(',')]
    with XenogearsDisc(args.disc) as disc:
        for configuration in configurations:
            thames=3<=configuration<=7
            # Story progress from 0xcd: the Thames sails its route (first placing: route point 0); before, it lies still.
            if thames:
                cases.append(run(disc,configuration,f'c{configuration}-ram',0xcd,(0,0,0,0),'thames',(-0x140,0),ram))
                cases.append(run(disc,configuration,f'c{configuration}-sail',0x100,(0,0,0,0),'thames',(0x600,0x600),sail))
            if configuration>=4:
                # The standing cylinder of instance 43 (80088ea0 / 80088f1c), sailed at from the nearest sea.
                cases.append(run(disc,configuration,f'c{configuration}-tower',0x100,(0,0,0,0),43,None,90))
        if 4 in configurations:
            cases.append(run(disc,4,'c4-docked',0x40,(0,0,0,0),'thames',(-0x140,0),ram))
            cases.append(run(disc,4,'c4-resumed',0x100,(15000,16000,3,1),'thames',(-0x140,0),ram,(0x1234,30000,0x5678,32700,1,0)))
            # Story progress 0x99: the story object (80088b40 / 80088d00) stands and runs.
            cases.append(run(disc,4,'c4-story',0x99,(0,0,0,0),'thames',(-0x140,0),ram))
        for configuration,instance in ((6,67),(7,79),(8,64)):
            if configuration in configurations:cases.append(run(disc,configuration,f'c{configuration}-buoy',0x100,(0,0,0,0),instance,None,90))
        if 8 in configurations:cases.append(run(disc,8,'c8-fixed',0x100,(0,0,0,0),0x4b,None,90))
        # Configuration 0's one object (80087710 / 80087734, the turned pair of instances 12 and 14).
        if 0 in configurations:cases.append(run(disc,0,'c0-turned',0x10,(0,0,0,0),12,None,90))
    routines=sorted({f'{p[0]:x}/{p[1]:x}' for case in cases for p in case['pairs']})
    print(f'XENO_WORLDMAP_SEA_OBJECTS_ORACLE cases={len(cases)} frames={sum(len(c["frames"]) for c in cases)} configurations={args.configurations} routines={",".join(routines)},8008bfd4,8008c040,8008e078,80093978,80093a5c,8008e034',flush=True)
    if args.export_cases:args.export_cases.write_text(json.dumps(cases,separators=(',',':'))+'\n')


if __name__=='__main__':main()
