# SPDX-License-Identifier: AGPL-3.0-only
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

from unicorn import UC_HOOK_CODE,UC_HOOK_MEM_WRITE
from unicorn.mips_const import UC_MIPS_REG_PC,UC_MIPS_REG_RA

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc
from tests.validate_worldmap_encounters import STATE,METADATA
from tests.validate_worldmap_travel import Retail,HELD,PRESSED,CAMERA,SHOWN,MESSAGE
from tests.validate_worldmap_cutscenes import Cutscene,GTE,LOGGED,LANDMARKS,INSTANCES
from tests.validate_worldmap_gears import Tasks,walkable,ALTITUDE_CALLS
from tests.validate_worldmap_travel import JAL_ALTITUDE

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


class Objects:
    """The configuration's object list in task slots 15.. of the list at LIST, over the record's landmark instances (each with
    its model block and two packet buffers), and the runner's pass over those slots."""
    def __init__(self,box,cut,configuration):
        self.box=box;self.cut=cut;count=self.count=cut.count
        # The models section (metadata section 1) as [8009cd48]; per instance its block and two packet buffers.
        self.models=METADATA+struct.unpack_from('<i',box.read(METADATA+8,4))[0];box.word(MODELS,self.models);self.buffers=[];at=BUFFERS
        for index in range(count):
            base=LANDMARKS+index*0x54;block=self.models+0x10+(box.half(base+2)&0xffff)*0x38;size=(box.half(block+4)&0xffff)*0x28
            self.buffers.append((at,size));at+=2*size
            if at>BUFFERS+0x400000:raise AssertionError('The packet buffers do not fit.')
        self.fill()
        self.pairs=[];table=box.word(OBJECTS+configuration*4)&0xffffffff
        while True:
            init,update=struct.unpack('<2I',box.read(table+len(self.pairs)*8,8))
            if init==0:break
            self.pairs.append((init,update))
        self.slots=list(range(FIRST,FIRST+len(self.pairs)))
        for slot,(init,update) in zip(self.slots,self.pairs):
            record=LIST+slot*0x80;box.word(record+0x18,init);box.word(record+0x1c,update)

    def fill(self):
        """Each instance's model block (+0x40) and packet buffers (+0x48 filled with a known pattern, +0x4c cleared), as the
        landmark placement 80084580 gives every instance fresh ones."""
        box=self.box
        for index,(at,size) in enumerate(self.buffers):
            base=LANDMARKS+index*0x54;block=self.models+0x10+(box.half(base+2)&0xffff)*0x38
            box.word(base+0x40,block);box.word(base+0x48,at);box.word(base+0x4c,at+size);box.write(at,pattern(index,size));box.write(at+size,bytes(size))

    def run_pass(self,oracle):
        """The runner 80097800 over the object slots: state 0 calls +0x18, state 1 +0x1c, the return is the state; others
        wait. Returns the calls each slot made."""
        box=self.box;calls={}
        for slot in self.slots:
            record=LIST+slot*0x80;state=box.half(record)
            if state not in(0,1):continue
            self.cut.log=[];box.half(record,oracle.run(box.word(record+(0x18 if state==0 else 0x1c))&0xffffffff,slot))
            if self.cut.log:calls[str(slot)]=self.cut.log
        return calls

    def states(self):return [self.box.half(LIST+slot*0x80) for slot in self.slots]

    def instance(self,index):
        raw=self.box.read(LANDMARKS+index*0x54,0x54);parent=struct.unpack_from('<I',raw,0x50)[0]
        return [struct.unpack_from('<h',raw,0)[0],*struct.unpack_from('<9h',raw,0x20),*struct.unpack_from('<3i',raw,8),(parent-LANDMARKS)//0x54 if parent else -1]

    def snapshot(self,full):
        box=self.box
        def u(address,fmt):return struct.unpack(fmt,box.read(address,struct.calcsize(fmt)))
        records=[box.read(LIST+slot*0x80,0x80) for slot in self.slots]
        instances=[self.instance(index) for index in range(SHIP_INSTANCES,self.count)]
        cylinders=[list(struct.unpack_from('<h2x4ih2x',box.read(CYLINDERS+i*0x18,0x18))) for i in range(32)]
        row=dict(slots=digest([v for r in records for v in struct.unpack('<32i',r)]),instances=digest([v for i in instances for v in i]),
            headings=[s16(v) for v in u(HEADINGS,'<128H')][0::2],count=box.half(COUNT),cylinders=cylinders,
            words=list(u(WORDS,'<10H')),hit=box.read(HIT,1)[0],owner=box.read(OWNER,1)[0],states=self.states())
        if full:row.update(slot_records=[r.hex() for r in records],instance_list=instances)
        return row

    def packets(self):return [hashlib.sha256(self.box.read(a,2*n)).hexdigest()[:16] for a,n in self.buffers]

    def only_thames_calls(self,name,calls):
        for slot,log in calls.items():
            if self.pairs[int(slot)-FIRST][0]!=0x80087c6c:raise AssertionError(f'{name}: slot {slot} ({self.pairs[int(slot)-FIRST][0]:x}) made calls {log}.')


def sandbox(disc,configuration):
    """validate_worldmap_travel.Retail over the configuration with the instances placed, a cleared task list and the objects."""
    oracle=Retail(disc,configuration);box=oracle.box
    box.cpu.mem_map(0x200000,0x400000)
    steps=[0]
    def encounter(cpu,address,size,data):
        steps[0]+=1;cpu.reg_write(UC_MIPS_REG_PC,cpu.reg_read(UC_MIPS_REG_RA))
    box.cpu.hook_add(UC_HOOK_CODE,encounter,begin=ENCOUNTER_STEP,end=ENCOUNTER_STEP)
    cut=Cutscene.__new__(Cutscene);cut.box=box;cut.cpu=box.cpu;cut.program=box.program;cut.saved={};cut.log=[];cut.disc=disc
    box.cpu.hook_add(UC_HOOK_CODE,cut.gte,begin=min(GTE),end=max(GTE))
    for address in LOGGED:box.cpu.hook_add(UC_HOOK_CODE,cut.gte,begin=address,end=address)
    # Whether any routine the sandbox ran has written 1f8000aa (the y of the scratch place 1f8000a8): the ship's spray start at
    # 8008f258 reads it when its frame did not write the place (no velocity).
    def scratch(uc,access,address,size,value,data):
        if address<=0x1f8000aa<address+size:cut.scratch_y=True
    cut.scratch_y=False;box.cpu.hook_add(UC_HOOK_MEM_WRITE,scratch,begin=0x1f8000a8,end=0x1f8000ab)
    box.word(MATRICES,LANDMARKS);box.write(LANDMARKS,bytes(0x54*INSTANCES));cut.place(disc,configuration)
    box.word(TASKS,LIST);box.write(LIST,bytes(0x2000));box.word(CONFIGURATION,configuration)
    objects=Objects(box,cut,configuration)
    box.word(COUNT,0);box.write(CYLINDERS,bytes(32*0x18));box.write(HIT,b'\0');box.write(OWNER,b'\0')
    box.word(CLOCK,0);box.word(PHASE,0x400)
    return oracle,box,cut,objects,steps


def campaign(box,progress,placed,drifted,flags=0x4002,travel_mode=5):
    """Story progress, the travel flags and mode, the saved Yggdrasil cleared, the Thames and drifting object words."""
    box.half(PROGRESS,progress);box.half(FLAGS,flags);box.word(TRAVEL_MODE,travel_mode);box.write(SAVED,bytes(8))
    box.write(WORDS,struct.pack('<4H',*placed)+struct.pack('<6H',*drifted))


def anchor_place(box,package,objects,anchor,offset,script):
    """The ship's start at sea at the offset from the anchor (the Thames's place, or an instance's): the nearest sea cell."""
    if anchor=='thames':
        record=LIST+objects.slots[[p[0] for p in objects.pairs].index(0x80087c6c)]*0x80;ax,az=box.word(record+0x28)>>12,box.word(record+0x30)>>12
    else:
        ax,az=box.word(LANDMARKS+anchor*0x54+8),box.word(LANDMARKS+anchor*0x54+0x10)
    if offset is None:
        # The nearest sea cell on the eight rays from the anchor (0x80 units out and on), the pad held toward the anchor.
        for distance in range(0x80,0x1000,0x20):
            found=next(((ax+dx*distance,az+dz*distance,pad) for dx,dz,pad in RAYS if package.terrain_type((ax+dx*distance)<<12,(az+dz*distance)<<12)==2),None)
            if found:break
        else:raise AssertionError(f'No sea near the anchor {anchor}.')
        x,z,pad=found;script=[(pad,0)]*script+[(0,0)]*10
    else:
        x,z=ax+offset[0],az+offset[1]
        for step in range(64):
            if package.terrain_type(x<<12,z<<12)==2:break
            x+=-16 if offset[0]<0 else 16
        else:raise AssertionError(f'No sea near the anchor {anchor}.')
    return ax,az,x,z,script


def run(disc,configuration,name,progress,placed,anchor,offset,script,drifted=(0,0,0,0,0,0),battle=None):
    """A ship at sea beside the objects. battle=(frame, after): after that many frames the map leaves for a battle and comes
    back (see battle_return), then the script's rest runs (it is cut to the frame count before plus after)."""
    oracle,box,cut,objects,steps=sandbox(disc,configuration);package=oracle.package;slots,pairs=objects.slots,objects.pairs
    # --scratch-y: 1f8000aa as the module before the map left it (no map write; the write hook does not see the host's store).
    if SCRATCH_Y is not None:box.half(0x1f8000aa,SCRATCH_Y&0xffff)
    campaign(box,progress,placed,drifted)
    # The first runner pass: the objects' inits read no word the ship's init writes (instances 0..3, its slot), so they run first.
    init_calls=objects.run_pass(oracle)
    ax,az,x,z,script=anchor_place(box,package,objects,anchor,offset,script)
    box.word(PLACE,x<<12);box.word(PLACE+8,z<<12);box.half(PARTY_HEADING,0x400);box.half(CAMERA,0)
    ship=LIST+SHIP*0x80;box.word(ship+0x18,0x8008e190);box.word(ship+0x1c,0x8008e76c)
    box.half(ship,oracle.run(0x8008e190,SHIP))
    def u(address,fmt):return struct.unpack(fmt,box.read(address,struct.calcsize(fmt)))
    start=dict(x=u(ship+0x28,'<i')[0],z=u(ship+0x30,'<i')[0],y=u(ship+0x2c,'<i')[0],heading=u(ship+0x48,'<H')[0],state=u(ship+0x20,'<h')[0],saved=list(u(SAVED,'<4H')))
    states=objects.states()
    initial=dict(objects.snapshot(True),packets=objects.packets(),calls={str(k):v for k,v in {s:init_calls.get(str(s),[]) for s in slots}.items()})
    frames=[];returned=None
    if battle:script=script[:battle[0]+battle[1]]
    for index,(held,pressed) in enumerate(script):
        if battle and index==battle[0]:
            returned=battle_return(box,cut,objects,configuration);returned['packets']=objects.packets()
        box.half(HELD,held);box.half(PRESSED,pressed);box.word(0x8009d804,0);box.word(CLOCK,index*0x40)
        before=steps[0];cut.log=[]
        # The ship's slot as the runner passes it: after the return its resume init (8008e4f4) runs in place of the update.
        resumed=box.half(ship)==0;scratch_y=int(cut.scratch_y)
        box.half(ship,oracle.run(box.word(ship+(0x18 if resumed else 0x1c))&0xffffffff,SHIP));ship_calls=cut.log
        # The same pass runs slots 12 and 13's resume inits after slot 7: 80092be4 and 80092df8 store the shown name 8009bd24 and
        # the message 8009ce68 = -1 (80092bf8..80092c00, 80092e18..80092e20, retail code here) before they reopen the windows.
        if resumed:
            for begin,until in ((0x80092bf8,0x80092c04),(0x80092e18,0x80092e24)):box.cpu.emu_start(begin,until,count=10)
        calls=objects.run_pass(oracle);objects.only_thames_calls(name,calls)
        state=u(ship+0x20,'<h')[0]
        row=dict(held=held,pressed=pressed,x=u(ship+0x28,'<i')[0],z=u(ship+0x30,'<i')[0],y=u(ship+0x2c,'<i')[0],heading=u(ship+0x48,'<H')[0],state=state,
            shown=box.half(SHOWN),message=box.half(MESSAGE),exit_record=box.word(EXIT_RECORD)&0xffffffff,stepped=steps[0]-before,
            saved=list(u(SAVED,'<4H')),ship_calls=ship_calls,calls=calls,ship_resumed=int(resumed),scratch_y_written=scratch_y,**objects.snapshot(index<3 or battle is not None and battle[0]<=index<battle[0]+3))
        frames.append(row)
        if state not in (3,4):break
    final_packets=objects.packets()
    if not battle and final_packets!=initial['packets']:raise AssertionError(f'{name}: an update rewrote packets.')
    hits=sum(1 for f in frames if f['hit']);exits=sum(1 for f in frames if f['exit_record'] in (0x8009b6c4,0x8009b6d4))
    owners=sorted({f['owner'] for f in frames if f['hit']})
    print(f'XENO_WORLDMAP_SEA_OBJECTS case={name} configuration={configuration} progress={progress:#x} tasks={",".join(f"{i:x}" for i,_ in pairs)} states={states}->{frames[-1]["states"]} anchor={anchor}@({ax},{az}) ship=({x},{z}) frames={len(frames)} hits={hits} owners={owners} object_exit_frames={exits} end=({frames[-1]["x"]>>12},{frames[-1]["z"]>>12}) heights={len({f["y"] for f in frames})}'
          +(f' battle_at={battle[0]} resumed={returned["resumed"]} states_after_return={frames[battle[0]]["states"]}'
             f' left_count={frames[battle[0]-1]["count"]} left_headings={sum(1 for h in frames[battle[0]-1]["headings"] if h)}'
             f' returned_count={returned["count"]} returned_headings={sum(1 for h in returned["headings"] if h)}'
             f' after_return_count={frames[battle[0]]["count"]} after_return_headings={sum(1 for h in frames[battle[0]]["headings"] if h)} cleared_words={len(returned["cleared"])}' if battle else ''),flush=True)
    case=dict(name=name,kind='sea',configuration=configuration,progress=progress,placed=list(placed),drifted=list(drifted),pairs=[list(p) for p in pairs],
        buffers=[n for _,n in objects.buffers],start=start,initial=initial,frames=frames,final_packets=final_packets)
    if battle:case.update(kind='battle',battle_frame=battle[0],returned=returned)
    if SCRATCH_Y is not None:case['scratch_seed']=SCRATCH_Y
    return case


# 1f8000aa at the map's entry, as the previous module left it (None: the sandbox's own scratch pad). The field's last writer is
# the model-surface collision's RotTrans (8004a54c's swc2 at 8004a564, called by 80083288 at 8008377c with its block at
# 1f800080: IR3 of the last primitive's corner 2, sign-extended into 1f8000a8, so 1f8000aa = 0 or -1); a field without a
# model-surface actor leaves the module before's value. The module runner 80019acc, the loader and the battle write none.
SCRATCH_Y=None


MODULES,BSS_CLEAR=0x8001808c,0x80019560
# The map bss words the sandbox holds that the map's set-up writes on the return (the routines that write them are not run here):
# (address, size, writer).
KEPT=((0x8009c184,0x400,'the chunk table: 80097cb8 at 80072548 clears it, 80097dc0 fills it'),(0x8009d160,4,'80071cbc (80071b9c)'),
      (0x8009d2b4,4,'80071cb4 (80071b9c)'),(0x8009c610,4,'80071bf8 (80071b9c)'),(0x8009d73c,0x40,'80073614 (80073530)'),(0x8009bd00,4,'80073640 (80073530)'),
      (0x8009cd48,4,'800735a4 (80073530)'),(0x8009c620,4,'80084640 (80084580)'),(0x8009c840,4,'800847ec (80084580)'),(0x8009be24,4,'80097684 (8009766c)'),
      (0x8009be10,4,'80075e70 (80075d4c)'),(0x8009c584,2,'80070fe0 (the entry, from the arrival words)'),(0x8009c618,4,'80097d40 (80097cb8)'))
SAVE,RESTORE,CLEAR_LIST,RESUME_SETUP,RESUME_END,RESUMED=0x80075460,0x8007565c,0x800976c8,0x80072784,0x8007290c,0x8009c894


def battle_return(box,cut,objects,configuration):
    """The map leaves for a battle and comes back, as retail code: 80075460 saves the task list (the battle exit 8007299c with
    8009d7cc = 1); the set-up with 8009c894 = 1 clears the new list (800976c8), restores it (8007565c, 800723f8 -> 80072424),
    places the record's instances again (80084580 at 8007244c: Cutscene.place, fresh packet buffers) and registers the resume
    inits (80072784..8007290c, the branch 800726d4 takes for 8009c894 = 1). Not run: 80075d4c (the party and Gear tasks of slots
    1..6, which hold nothing here) and the rest of the set-up (terrain, effects, sound).
    Between the two the battle runs as game module 2, and the map comes back as module 3 through the module runner 80019acc,
    which clears the module's bss before its entry 80070cfc (80019b4c..80019b64: record 8001808c + 3*16 {entry, +4 start,
    +8 end, +0xc clear}; 80019560 zeroes start+4..end). 80019560 runs here as retail code over the whole range; then the words
    the sandbox stands in for (KEPT: the loaders and set-up routines the sandbox does not run, each with its writer) are put
    back. Every other word of the range is zero, as retail finds it (the cylinder list 8009be6c, its count 8009bd04, the last
    test's hit 8009d738 / owner 8009bd60 and the Thames's headings 8009cd68 among them: their writers 8008bfd4 / 8008c040 /
    8008ab60 / 8008ec44 and the Thames's 80087ee8 / 80088200 are task code); the words the clear zeroed are returned
    (cleared)."""
    box.call(SAVE)
    record=MODULES+3*16;start,end,clears=box.word(record+4)&0xffffffff,box.word(record+8)&0xffffffff,box.word(record+12)
    assert (box.word(record)&0xffffffff,clears)==(0x80070cfc,1) and box.word(0x80019b64)&0xffffffff==0x0c006558,('Unverified map module record / clear',hex(start),hex(end))
    for address,size in ((CYLINDERS,32*0x18),(COUNT,2),(HIT,1),(OWNER,1),(HEADINGS,32*8)):
        assert start+4<=address and address+size<=end+4,('Not in the cleared bss',hex(address))
    before=box.read(start+4,end-start);kept=[(address,box.read(address,size)) for address,size,_ in KEPT]
    box.call(BSS_CLEAR,start,end)
    for address,data in kept:box.write(address,data)
    after=box.read(start+4,end-start)
    cleared=[[start+4+at,struct.unpack_from('<I',before,at)[0]] for at in range(0,end-start,4) if before[at:at+4]!=after[at:at+4]]
    box.call(CLEAR_LIST)
    box.write(LANDMARKS,bytes(0x54*INSTANCES));cut.place(cut.disc,configuration);objects.fill()
    box.call(RESTORE);box.word(RESUMED,1);box.call(RESUME_SETUP,until=RESUME_END)
    resumed=[[slot,box.word(LIST+slot*0x80+0x18)&0xffffffff] for slot in objects.slots if box.half(LIST+slot*0x80)==0]
    return dict(resumed=resumed,ship_init=box.word(LIST+SHIP*0x80+0x18)&0xffffffff,cleared=cleared,**objects.snapshot(True))


ARRIVAL_MODE,LEAVING=0x8009c5a8,0x8006f954


def departure(disc,configuration,name,progress,anchor,limit=None):
    """The scripted departure (arrival mode 3: 8008e474 -> state 0x28 over the waypoints 8009b1ac, 0x2a waits and names its
    field) beside the objects: the ship's init 8008e190 in travel mode 5 (flags 0x4002) at the arrival place (8009c5ac /
    8009c5b4, heading 8009c584), then per frame its update and the object slots, until 8008ff14 writes the arrival word."""
    oracle,box,cut,objects,steps=sandbox(disc,configuration);package=oracle.package
    # The move 8008bec8 stands the ship on the ground (8008bfac); the sandbox's removed altitude calls are put back.
    for call in ALTITUDE_CALLS:box.write(call,struct.pack('<I',JAL_ALTITUDE))
    campaign(box,progress,(0,0,0,0),(0,0,0,0,0,0))
    init_calls=objects.run_pass(oracle)
    ax,az,x,z,_=anchor_place(box,package,objects,anchor,(-0x140,0),[])
    heading=0x400;box.word(PLACE,x<<12);box.word(PLACE+8,z<<12);box.half(PARTY_HEADING,heading);box.half(CAMERA,0);box.word(ARRIVAL_MODE,3);box.half(LEAVING,0)
    ship=LIST+SHIP*0x80;box.word(ship+0x18,0x8008e190);box.word(ship+0x1c,0x8008e76c)
    box.half(ship,oracle.run(0x8008e190,SHIP))
    def u(address,fmt):return struct.unpack(fmt,box.read(address,struct.calcsize(fmt)))
    start=dict(x=x,z=z,heading=heading,state=u(ship+0x20,'<h')[0],saved=list(u(SAVED,'<4H')))
    initial=dict(objects.snapshot(True),packets=objects.packets(),calls={})
    frames=[]
    for index in range(limit or 4000):
        box.half(HELD,0);box.half(PRESSED,0);box.word(0x8009d804,0);box.word(CLOCK,index*0x40)
        cut.log=[];box.half(ship,oracle.run(0x8008e76c,SHIP));ship_calls=cut.log
        calls=objects.run_pass(oracle);objects.only_thames_calls(name,calls)
        done=box.half(LEAVING)==1
        frames.append(dict(x=u(ship+0x28,'<i')[0],z=u(ship+0x30,'<i')[0],y=u(ship+0x2c,'<i')[0],heading=u(ship+0x48,'<H')[0],state=u(ship+0x20,'<h')[0],
            saved=list(u(SAVED,'<4H')),done=int(done),calls=calls,ship_calls=ship_calls,**objects.snapshot(index<3)))
        if done:break
    else:
        # A limited case stops while the ship still flies (the waypoints 8009b1ac are configuration 2's).
        if not limit:raise AssertionError(f'{name}: the departure never named its field.')
    if objects.packets()!=initial['packets']:raise AssertionError(f'{name}: an update rewrote packets.')
    print(f'XENO_WORLDMAP_SEA_OBJECTS case={name} kind=departure configuration={configuration} progress={progress:#x} tasks={",".join(f"{i:x}" for i,_ in objects.pairs)} '
          f'start=({x},{z}) frames={len(frames)} states={initial["states"]}->{frames[-1]["states"]} end=({frames[-1]["x"]>>12},{frames[-1]["z"]>>12}) saved_y={sorted({s16(f["saved"][1]) for f in frames})[:4]} '
          f'thames_speed_changes={len({f["slots"] for f in frames})}',flush=True)
    return dict(name=name,kind='departure',configuration=configuration,progress=progress,placed=[0,0,0,0],drifted=[0]*6,pairs=[list(p) for p in objects.pairs],
        buffers=[n for _,n in objects.buffers],start=start,initial=initial,frames=frames,final_packets=objects.packets())


def open_ground(package,configuration):
    """A parked hull's place on open ground with open ground 0xa0 units south of it (validate_worldmap_gears.walkable): the
    desert of validate_worldmap_gears.reboard when the configuration has it, else the first such place on desert (type 3)."""
    def desert(x,z):return all(package.terrain_type((x+dx)<<12,(z+dz)<<12)==3 for dx in range(-0x80,0x81,0x20) for dz in range(-0x80,0x121,0x20))
    if desert(21900,14700):return 21900,14700
    for z in range(0x400,0x7c00,0x100):
        for x in range(0x400,0x7c00,0x100):
            if desert(x,z):return x,z
    raise AssertionError(f'Configuration {configuration} has no open ground for the re-board.')


def reboard(disc,configuration,name,progress):
    """The re-board of validate_worldmap_gears.reboard beside the objects: the tasks 1..7 of the fixed list and the object list
    in slots 15.., all passed by the retail runner 80097800 each frame. The party arrives in its Gears south of the parked sand
    cruiser (flags 0x0001, travel mode 2), drives into its cylinder, re-boards on circle, the ship rises (state 0xc, the count
    8009bd04 cleared at 8008ea94) into state 3, then drives a few frames and stands."""
    t=Tasks(disc,configuration);box=t.box;package=t.package;box.cpu.mem_map(0x200000,0x400000)
    # The placements again (Tasks placed them the same way) for their count.
    cut=Cutscene.__new__(Cutscene);cut.box=box;cut.cpu=box.cpu;cut.program=box.program;cut.saved={};cut.log=[];cut.disc=disc;cut.place(disc,configuration)
    objects=Objects(box,cut,configuration)
    box.half(PROGRESS,progress);box.write(WORDS,bytes(20));box.word(CLOCK,0);box.word(PHASE,0x400)
    sx,sz=open_ground(package,configuration);x,z=sx,sz+0xa0
    ids=(0,1,2);words=((0x400,x,z),(0x400,x,z),(0x400,x,z))
    t.campaign(ids,(1,1,1),words,0x0001,(sx,0,sz,0x300),2,(x<<12,z<<12),0x800,{0:0,1:1,2:2})
    rows=[]
    def frame(held=0,pressed=0):
        row=t.frame(held,pressed);row['objects']=objects.snapshot(len(rows)<3);rows.append(row);return row
    frame()
    initial_packets=objects.packets()
    for _ in range(300):
        if frame(0x1000)['hit']:break
    else:raise AssertionError(f'{name}: the Gear never reached the parked hull.')
    frame(0,0x20)
    for _ in range(600):
        if frame()['tasks'][6][1]==3:break
    else:raise AssertionError(f'{name}: the Yggdrasil did not rise into state 3.')
    rise=len(rows)
    for held in [0x1000]*6+[0]*30:frame(held)
    if objects.packets()!=initial_packets:raise AssertionError(f'{name}: an update rewrote packets.')
    print(f'XENO_WORLDMAP_SEA_OBJECTS case={name} kind=reboard configuration={configuration} progress={progress:#x} tasks={",".join(f"{i:x}" for i,_ in objects.pairs)} hull=({sx},{sz}) '
          f'frames={len(rows)} risen_at={rise} states={rows[0]["objects"]["states"]}->{rows[-1]["objects"]["states"]} ship_state={rows[-1]["tasks"][6][1]} flags={rows[-1]["flags"]:#06x} counts={sorted({r["count"] for r in rows})}',flush=True)
    return dict(name=name,kind='reboard',configuration=configuration,progress=progress,pairs=[list(p) for p in objects.pairs],buffers=[n for _,n in objects.buffers],
        ids=list(ids),words=[list(w) for w in words],flags=0x0001,yggdrasil=[sx,0,sz,0x300],travel_mode=2,place=[x<<12,z<<12],heading=0x800,gear_headings=[0,0,0],
        initial_packets=initial_packets,frames=rows,final_packets=objects.packets())


def main():
    repository=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',type=Path,nargs='?',default=repository/'disc1.bin')
    parser.add_argument('--export-cases',type=Path)
    parser.add_argument('--configurations',default='0,3,4,5,6,7,8')
    parser.add_argument('--kinds',default='sea,battle,departure,reboard',help='case kinds to run (sea: the ship at sea; battle: a battle return; departure: the scripted departure; reboard: the Gears re-board)')
    parser.add_argument('--scratch-y',type=int,help='1f8000aa as the previous module left it (the field\'s surface collision leaves 0 or -1)')
    args=parser.parse_args();kinds=set(args.kinds.split(','))
    global SCRATCH_Y;SCRATCH_Y=args.scratch_y
    # Pad words (800712d0's layout): 0x2000 right, 0x8000 left, 0x1000 up, 0x4000 down, 0x20 circle.
    ram=[(0x2000,0)]*45+[(0,0)]*20+[(0,0x20)]+[(0,0)]*4
    sail=[(0,0)]*150+[(0x8000,0)]*30+[(0,0)]*60
    cases=[];configurations=[int(value) for value in args.configurations.split(',')]
    idle=[(0,0)]*80
    with XenogearsDisc(args.disc) as disc:
        for configuration in configurations if 'sea' in kinds else ():
            thames=3<=configuration<=7
            # Story progress from 0xcd: the Thames sails its route (first placing: route point 0); before, it lies still.
            if thames:
                cases.append(run(disc,configuration,f'c{configuration}-ram',0xcd,(0,0,0,0),'thames',(-0x140,0),ram))
                cases.append(run(disc,configuration,f'c{configuration}-sail',0x100,(0,0,0,0),'thames',(0x600,0x600),sail))
            if configuration>=4:
                # The standing cylinder of instance 43 (80088ea0 / 80088f1c), sailed at from the nearest sea.
                cases.append(run(disc,configuration,f'c{configuration}-tower',0x100,(0,0,0,0),43,None,90))
        if 4 in configurations and 'sea' in kinds:
            cases.append(run(disc,4,'c4-docked',0x40,(0,0,0,0),'thames',(-0x140,0),ram))
            cases.append(run(disc,4,'c4-resumed',0x100,(15000,16000,3,1),'thames',(-0x140,0),ram,(0x1234,30000,0x5678,32700,1,0)))
            # Story progress 0x99: the story object (80088b40 / 80088d00) stands and runs.
            cases.append(run(disc,4,'c4-story',0x99,(0,0,0,0),'thames',(-0x140,0),ram))
        for configuration,instance in ((6,67),(7,79),(8,64)):
            if configuration in configurations and 'sea' in kinds:cases.append(run(disc,configuration,f'c{configuration}-buoy',0x100,(0,0,0,0),instance,None,90))
        if 8 in configurations and 'sea' in kinds:cases.append(run(disc,8,'c8-fixed',0x100,(0,0,0,0),0x4b,None,90))
        # Configuration 0's one object (80087710 / 80087734, the turned pair of instances 12 and 14).
        if 0 in configurations and 'sea' in kinds:cases.append(run(disc,0,'c0-turned',0x10,(0,0,0,0),12,None,90))
        # A battle return after 40 frames, 40 frames after it: the set-up's resume inits (80072844..80072908) per configuration.
        for configuration,progress,anchor,offset,script in ((3,0x100,'thames',(-0x140,0),idle),(4,0x100,'thames',(-0x140,0),idle),(4,0x99,'thames',(-0x140,0),idle),
                                                           (6,0x100,'thames',(-0x140,0),idle),(8,0x100,0x4b,None,70),(0,0x10,12,None,70)):
            if configuration in configurations and 'battle' in kinds:
                cases.append(run(disc,configuration,f'c{configuration}-battle-{progress:x}',progress,(0,0,0,0),anchor,offset,script,battle=(40,40)))
        for configuration,progress,limit in ((3,0x100,None),(4,0x99,600)):
            if configuration in configurations and 'departure' in kinds:cases.append(departure(disc,configuration,f'c{configuration}-departure-{progress:x}',progress,'thames',limit))
        for configuration,progress in ((4,0x100),(6,0x100)):
            if configuration in configurations and 'reboard' in kinds:cases.append(reboard(disc,configuration,f'c{configuration}-reboard',progress))
    routines=sorted({f'{p[0]:x}/{p[1]:x}' for case in cases for p in case['pairs']})
    print(f'XENO_WORLDMAP_SEA_OBJECTS_ORACLE cases={len(cases)} frames={sum(len(c["frames"]) for c in cases)} configurations={args.configurations} routines={",".join(routines)},8008bfd4,8008c040,8008e078,80093978,80093a5c,8008e034',flush=True)
    if args.export_cases:args.export_cases.write_text(json.dumps(cases,separators=(',',':'))+'\n')


if __name__=='__main__':main()
