# SPDX-License-Identifier: AGPL-3.0-only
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
  * the effect emitter start 80089160 and group stop 800894c8 (effects; drawn by the effect lane) and the ground-shadow
    ring 80074794 (the ground shadows: kind, x >> 12, z >> 12) are recorded and return;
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
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_S1,UC_MIPS_REG_S2,UC_MIPS_REG_S3,UC_MIPS_REG_S4,UC_MIPS_REG_S5,UC_MIPS_REG_SP,UC_MIPS_REG_V0,UC_MIPS_REG_V1

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc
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
LOGGED={0x80089160:'emitter start',0x800894c8:'emitter group stop',0x80074794:'ground shadow',0x80075228:'encounter timer reset',0x8003a89c:'music volume',
        0x800767d4:'music switch (a0 the piece buffer, a1 its file index; 8008f6dc [8009c888] b+7, 8008f760 [8009c884] b+5)'}
MUSIC={0x8009c888:7,0x8009c884:5}   # the record's music buffers (80072090..80072178: b+5 [8009c884], b+7 [8009c888])
YAW,PITCH_ROLL,DISTANCE,SCREEN_Y=0x8009bd3a,0x8009bd38,0x8009d3f0,0x8009be0c
PARTS=(0x54,0xa8,0xfc)   # +0 of landmark instances 1..3 ([8009c620] + 0x54 * n): the draw skips a set instance
ENCOUNTER_STEP=0x8007528c
TOGGLE,TOGGLE_END=0x80071594,0x8007168c


def s16(value):return value-0x10000 if value&0x8000 else value


class Tasks:
    def __init__(self,disc,configuration=2,camera=False):
        self.oracle=oracle=Retail(disc,configuration);self.box=box=oracle.box;self.package=oracle.package
        for call in ALTITUDE_CALLS:box.write(call,struct.pack('<I',JAL_ALTITUDE))
        self.steps=0;self.log=[];self.models=0;self.unmodelled=0
        cpu=box.cpu
        def back(value=0):cpu.reg_write(UC_MIPS_REG_V0,value&0xffffffff);cpu.reg_write(UC_MIPS_REG_PC,cpu.reg_read(UC_MIPS_REG_RA))
        def encounter(c,address,size,data):self.steps+=1;back()
        def create(c,address,size,data):
            model=MODELS+self.models*0x100;self.models+=1;box.write(model,bytes(0x100));box.word(model+0x48,1);box.write(model+0xaf,b'\xff');back(model)
        def animate(c,address,size,data):
            # A task its init ended (8008c364 -> 8008c400) has no sprite (+0x4c = 0): 800245d8 then reads the word at address 0x48
            # (800245ec), in the COP0 debug-break vector 0x40..0x5f that neither the kernel nor any executable / map / field /
            # battle code writes; zero there stores 0 at word 0x64 and returns (800245fc). The BIOS reset leaves its value, which
            # no disc file holds: the call is counted (unmodelled=) and takes that zero branch.
            model,index=cpu.reg_read(UC_MIPS_REG_A0),cpu.reg_read(UC_MIPS_REG_A1)&0xff
            if model:box.write(model+0xaf,bytes([index]))
            else:self.unmodelled+=1
            back()
        def logged(c,address,size,data):
            a0,a1,a2=(cpu.reg_read(r) for r in (UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2))
            if address==0x80089160:
                # The start's place (a1, three halfwords) and angles (a2, when given), as the cutscene oracle logs them.
                place=struct.unpack('<3h',box.read(a1,6)) if a1 else (0,0,0);angles=struct.unpack('<3h',box.read(a2,6)) if a2 else ()
                self.log.append([address,s16(a0&0xffff),int(a1!=0),*place,a2&0xffffffff,*angles])
            elif address==0x800767d4:self.log.append([address,{box.word(buffer)&0xffffffff:index for buffer,index in MUSIC.items()}[a0&0xffffffff]])
            elif address==0x8003a89c:self.log.append([address,a1&0xffff,a2&0xffff])
            elif address==0x80074794:self.log.append([address,s16(a0&0xffff),*(s16((v>>12)&0xffff) for v in struct.unpack('<i4xi',box.read(a1,12)))])
            else:self.log.append([address,s16(a0&0xffff)])
            back()
        cpu.hook_add(UC_HOOK_CODE,encounter,begin=ENCOUNTER_STEP,end=ENCOUNTER_STEP)
        cpu.hook_add(UC_HOOK_CODE,create,begin=0x80024524,end=0x80024524)
        cpu.hook_add(UC_HOOK_CODE,animate,begin=0x800245d8,end=0x800245d8)
        cpu.hook_add(UC_HOOK_CODE,lambda c,a,s,d:back(),begin=0x80022000,end=0x80022000)
        for address in LOGGED:cpu.hook_add(UC_HOOK_CODE,logged,begin=address,end=address)
        cut=Cutscene.__new__(Cutscene);cut.box=box;cut.cpu=cpu;cut.program=box.program;cut.saved={};cut.log=[]
        cpu.hook_add(UC_HOOK_CODE,cut.gte,begin=min(GTE),end=max(GTE))
        box.word(MATRICES,LANDMARKS);box.write(LANDMARKS,bytes(0x54*INSTANCES));cut.place(disc,configuration)
        self.place=lambda:cut.place(disc,configuration)
        box.word(TASKS,LIST);box.write(LIST,bytes(0x2000));box.word(CONFIGURATION,configuration)
        box.word(COUNT,0);box.write(CYLINDERS,bytes(32*0x18));box.write(HIT,b'\0');box.write(OWNER,b'\0')
        # With the camera: slots 8 (the hull's turning parts), 9 and 10 (the camera tasks) and 11 (the screen offset) as well, which
        # the Yggdrasil task messages (8008e7d4, 8008ea4c..8008ea68, 8008ebe8, 8008f768..8008f784) and slot 9 answers (800917ac).
        self.camera=camera
        for slot in range(1,12 if camera else 8):
            init,update=struct.unpack('<2I',box.read(FIXED_LIST+slot*8,8));box.word(LIST+slot*0x80+0x18,init);box.word(LIST+slot*0x80+0x1c,update)
        # 80072bc8..80072bd8: the set-up keeps H 0x100 at 8009bcdc (the camera's distance choice 80091ff8 reads it).
        if camera:box.word(0x8009bcdc,0x100)
        # The music buffers the set-up loaded (80072110 / 80072178): distinct stand-in addresses.
        box.word(0x8009c884,0x801c0000);box.word(0x8009c888,0x801c4000)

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
        if len(place)>2:box.word(PLACE+4,place[2])   # 8009c5b0: the arrival's height (8008e388, travel mode 7)
        box.word(PARTY_COUNT,sum(1 for value in ids if value!=0xff))

    standin=None   # (owner, x, y, z, radius, height): an object task's cylinder registered before each frame (8008bfd4)

    def register(self,owner,x,y,z,radius,height):
        """8008bfd4(owner, place, radius, height) as an object task's update calls it (80088de4 / 80088e68 / 80088f1c)."""
        box=self.box;place=LIST+0x1f00;box.write(place,struct.pack('<3i',x,y,z))
        box.cpu.reg_write(UC_MIPS_REG_A2,radius);box.cpu.reg_write(UC_MIPS_REG_A3,height);box.call(0x8008bfd4,owner,place)

    def frame(self,held=0,pressed=0):
        box=self.box;box.half(HELD,held);box.half(PRESSED,pressed);box.word(0x8009d804,0)
        # The object tasks run after the movers (slots 15..): their cylinder is in the list the next leader frame tests.
        if self.standin:self.register(*self.standin)
        self.log=[];steps=self.steps;box.call(RUN);return self.snapshot(held,pressed,self.steps-steps)

    def resume(self):
        """The set-up's battle-return branch (80072784..80072800, 8009c894 = 1 after 8007565c restored the task list): each
        fixed slot 1..7 gets its resume routine through 800976fc (status 0, +0x18 = routine), read here from the lui/addiu
        pairs of the branch; the next runner pass runs them instead of the updates. The landmark instances are placed again first
        (8007244c, as on every set-up)."""
        box=self.box;self.log=[]
        # 8007565c: the arrival place 8009c5ac.. is restored from the party's place 8009d55c.. saved at the battle (80075460).
        for offset in (0,4,8):box.word(PLACE+offset,box.word(POSITION+offset))
        # 8007244c: both arrival branches of the set-up place the landmark instances again (80084580: placement matrices, +0 and
        # +0x50 cleared, the record's hidden instance), before the resume routines run.
        self.place()
        for at in range(0x80072794,0x80072814 if self.camera else 0x80072804,0x10):
            hi,lo,_,slot=struct.unpack('<4I',box.read(at,16))
            assert hi>>16==0x3c04 and lo>>16==0x2484 and slot>>16==0x2405,('Unexpected resume registration',hex(at))
            routine=((hi&0xffff)<<16)+((lo&0xffff)^0x8000)-0x8000;slot&=0xffff
            box.call(0x800976fc,routine,slot)

    def toggle(self):
        """80071594..80071688: the in-Gear bytes copied to +0x183c.., the slots with a Gear seated, 80075d4c."""
        self.log=[];cpu=self.box.cpu;cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_S1,IN_GEAR);cpu.reg_write(UC_MIPS_REG_V1,0)
        cpu.emu_start(TOGGLE,TOGGLE_END,count=200000)
        if cpu.reg_read(UC_MIPS_REG_PC)!=TOGGLE_END:raise AssertionError('The L2+R2 fragment did not end.')

    def regroup(self,slots,battle=False):
        """The in-Gear bytes copied to +0x183c.. (the menu's opening 800758fc..80075918, or 80071814..80071858 as a battle is
        chosen); the Gear option 801e27f0 for each slot in turn (a mounted member gets off, one whose character has a Gear,
        record +0 not 0xff, gets on: only +0x22b1 + slot is written); then 80075d4c (the menu's return 80075d2c, or the battle
        return's 8007242c after 8007565c, followed by the resume registration)."""
        box=self.box;self.log=[]
        for slot in range(3):box.half(GEAR_COPY+2*slot,box.read(IN_GEAR+slot,1)[0])
        for slot in slots:
            if box.read(IN_GEAR+slot,1)[0]:box.write(IN_GEAR+slot,b'\x00')
            elif box.read(CHARACTERS+box.read(IDS+slot,1)[0]*0xa4,1)[0]!=0xff:box.write(IN_GEAR+slot,b'\x01')
        box.call(0x80075d4c)
        if battle:self.resume()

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
            cylinders=[list(struct.unpack_from('<h2x4ih2x',box.read(CYLINDERS+i*0x18,0x18))) for i in range(4)],calls=self.log,
            parts=[s16(box.half(LANDMARKS+offset)&0xffff) for offset in PARTS],status=[u(LIST+slot*0x80,'<h')[0] for slot in range(1,8)],
            **(self.camera_words() if self.camera else {}))

    def camera_words(self):
        """The camera record the flight shares with slots 9 and 10: pitch, yaw, roll 8009bd38, the distance 8009d3f0, the screen
        offset 8009be0c (slot 11), slots 9 and 10's state and message, slot 8's state and angles, and the ship's flight words
        +0x58 heading, +0x5c turn rate, +0x60 speed, +0x64, +0x68 landing ground, +0x6c pitch state, +0x70 pitch, +0x78, +0x7c."""
        box=self.box
        def u(address,fmt):return list(struct.unpack(fmt,box.read(address,struct.calcsize(fmt))))
        ship=LIST+7*0x80
        slot11=LIST+11*0x80
        return dict(camera=u(PITCH_ROLL,'<3h')+[box.word(DISTANCE),box.word(SCREEN_Y)],
            screen=[box.word(SCREEN_Y),box.half(slot11),box.half(slot11+0x20),box.half(slot11+4)]+u(slot11+0x50,'<i'),parts_draw=self.parts_draw(),
            camera_tasks=[box.half(LIST+9*0x80+0x20),box.half(LIST+9*0x80+4),box.half(LIST+10*0x80+0x20),box.half(LIST+10*0x80+4),box.half(LIST+8*0x80+0x20),box.half(LIST+11*0x80+0x20)]+u(LIST+10*0x80+0x50,'<3i')+u(LIST+10*0x80+0x60,'<i')+u(LIST+9*0x80+0x28,'<3i'),
            flight=u(ship+0x58,'<6i')+u(ship+0x70,'<i')+u(ship+0x78,'<2i'),spin=[box.half(LIST+8*0x80+0x20),box.half(LIST+8*0x80+4)]+u(LIST+8*0x80+0x50,'<4i'))

    def parts_draw(self):
        """Slot 8's instances as the draw task's landmark draw 800848f4 composes them: instance 0's matrix +0x20 and place +8..+0x10
        (80090620..80090660 every Yggdrasil frame), instances 2 and 3's matrices (800909e8 / 800909f4, RotMatrix 8004abbc of
        (0, +0x50 / +0x54, instance +0x1c)), their places and parents (+0x50, 800848b4), and the composed matrix the draw's chain
        loop 800849ac..80084bac leaves at 1f8000f0 (rotation) / 1f800104 (translation: the instance's (x, y, -z) through each
        parent, 80084a54..80084ba8 on the GTE model) for instances 2 and 3 -- that code run as retail code, the scratch pad and
        the landmark words restored after it (the oracle's draw task is not run). A hidden instance (+0 set) is not drawn: null."""
        box=self.box;cpu=box.cpu
        def own(index):
            at=LANDMARKS+index*0x54
            return dict(hidden=s16(box.half(at)&0xffff),matrix=list(struct.unpack('<9h',box.read(at+0x20,18))),place=list(struct.unpack('<3i',box.read(at+8,12))),
                        parent=((box.word(at+0x50)&0xffffffff)-LANDMARKS)//0x54 if box.word(at+0x50) else -1)
        rows=dict(instances={str(index):own(index) for index in (0,2,3)},composed={})
        if not hasattr(self,'cop2'):
            sys.path.insert(0,str(Path(__file__).resolve().parent))
            from psx_gte import Gte
            self.cop2=Gte();self.cop2_code=box.read(0x80084a7c,0x80084ba0-0x80084a7c)
            self.cop2.patch(cpu,0x80084a7c,0x80084ba0);self.cop2_patched=box.read(0x80084a7c,0x80084ba0-0x80084a7c);box.write(0x80084a7c,self.cop2_code)
        scratch=box.read(0x1f800000,0x400);landmarks=box.read(LANDMARKS,0x54*8)
        box.write(0x80084a7c,self.cop2_patched)
        hook=cpu.hook_add(UC_HOOK_CODE,lambda c,a,s,d:self.cop2.step(c,a),begin=0x80084a7c,end=0x80084b9c)
        try:
            for index in (2,3):
                if box.half(LANDMARKS+index*0x54)&0xffff:rows['composed'][str(index)]=None;continue
                regs={UC_MIPS_REG_S1:0x1f800000,UC_MIPS_REG_S3:0x1f8000f0,UC_MIPS_REG_S5:0x1f8000f2,UC_MIPS_REG_S2:index*0x54,UC_MIPS_REG_S4:index,UC_MIPS_REG_SP:0x801fe000}
                for reg,value in regs.items():cpu.reg_write(reg,value)
                cpu.emu_start(0x800849ac,0x80084bb0,count=5000)
                if cpu.reg_read(UC_MIPS_REG_PC)!=0x80084bb0:raise AssertionError('The landmark draw\'s chain loop did not end at 80084bb0.')
                rows['composed'][str(index)]=list(struct.unpack('<9h',box.read(0x1f8000f0,18)))+list(struct.unpack('<3i',box.read(0x1f800104,12)))
        finally:
            cpu.hook_del(hook);box.write(0x80084a7c,self.cop2_code);box.write(0x1f800000,scratch);box.write(LANDMARKS,landmarks)
        return rows

    def script(self,steps):
        """Run a list of steps: (held, pressed) a frame; 'toggle' the L2+R2 fragment after the frame before it (the loop serves
        it after the tasks, 800714c8); each step's snapshot is the state after it."""
        rows=[]
        for step in steps:
            if step=='toggle':self.toggle();row=self.snapshot(0,0,0);row['kind']='toggle'
            elif step=='resume':self.resume();row=self.snapshot(0,0,0);row['kind']='resume'
            elif isinstance(step,tuple) and step[0] in ('menu','battle'):
                self.regroup(step[1],step[0]=='battle');row=self.snapshot(0,0,0);row['kind']=step[0];row['slots']=list(step[1])
            elif isinstance(step,tuple) and step[0]=='message':
                # 80097770(task, message), as a sender would call it before this frame.
                taken=self.box.call(0x80097770,step[1],step[2]);row=self.frame(0,0);row['kind']='message';row['message']=[step[1],step[2],taken]
            else:row=self.frame(*step);row['kind']='frame'
            rows.append(row)
        return rows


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


def case(t,name,ids,in_gear,words,flags,yggdrasil,travel_mode,place,heading,gears,gear_headings,steps,checks,standin=None):
    """A scripted case: the campaign words, the init frame, then the steps; checks(rows) asserts what the case is for."""
    t.campaign(ids,in_gear,words,flags,yggdrasil,travel_mode,place,heading,gears);t.standin=standin
    for slot,value in enumerate(gear_headings):t.box.half(SAVED+6+slot*2,value)
    rows=[t.frame()];rows[0]['kind']='init';rows+=t.script(steps)
    summary=checks(rows)
    print(f'XENO_WORLDMAP_GEARS case={name} steps={len(rows)} {summary}',flush=True)
    return dict(name=name,ids=list(ids),in_gear=list(in_gear),gears={str(k):v for k,v in gears.items()},words=[list(w) for w in words],flags=flags,yggdrasil=list(yggdrasil),
                travel_mode=travel_mode,place=list(place[:2]),**({'place_y':place[2]} if len(place)>2 else {}),heading=heading,gear_headings=list(gear_headings),steps=rows,camera=int(t.camera),
                **({'standin':list(standin)} if standin else {}))


def phases(rows,task):return sorted({row['tasks'][task-1][1] for row in rows})


def foot_vacant(disc):
    """Party slot 2 empty (id 0xff): L2+R2 seats it as well, because 800715dc reads character 0xff's record +0, the byte
    at 8006d940 + 0xff * 0xa4 = 80077c9c inside the map program (not 0xff): its in-Gear byte becomes 1 and 80075d4c gives
    it variable word 27 = 0x400; the travel mode counts present slots only (80075e04). A second L2+R2 clears all three."""
    t=Tasks(disc);x,z=21800,14800
    def checks(rows):
        seat=[row for row in rows if row['kind']=='toggle']
        assert seat[0]['in_gear']==[1,1,1] and seat[0]['words'][2][0]==0x400 and seat[0]['travel_mode']==2,seat[0]
        assert seat[1]['in_gear']==[0,0,0] and seat[1]['copy']==[1,1,1] and seat[1]['travel_mode']==1,seat[1]
        assert rows[0]['status'][2]==3 and rows[0]['status'][5]==3,('The empty slot\'s tasks 3 and 6 end at their inits',rows[0]['status'])
        return f'vacant_in_gear={seat[0]["in_gear"][2]} vacant_word={seat[0]["words"][2][0]:#x} dismount_copy={seat[1]["copy"]}'
    steps=[(0x1000,0)]*20+[(3,0),'toggle']+[(0x8000,0)]*12+[(3,0),'toggle']+[(0x4000,0)]*30+[(0,0)]*2
    return case(t,'foot_vacant',(0,1,0xff),(0,0,0),((0x400,x+0x30,z-0x20),(0x400,x-0x40,z+0x10),(0,0,0)),0x0001,(21600,0,14600,0x400),1,(x<<12,z<<12),0x200,{0:0,1:1},(0x123,0x456,0x789),steps,checks)


def foot_gearless(disc):
    """The leader's character has no Gear (record +0 = 0xff) and its Gear was left in a field: task 4 ends at its init;
    L2+R2 seats slots 1 and 2 only (800715dc..80071680 leave slot 0's byte 0), travel mode 2 (80075e48..80075e70); the leader
    walks on and the party Gears ride the trail (8008d794) while their members are hidden on the Gears (8008b830)."""
    t=Tasks(disc);x,z=21800,14800
    def checks(rows):
        seat=[row for row in rows if row['kind']=='toggle'][0]
        assert seat['in_gear']==[0,1,1] and seat['travel_mode']==2 and rows[0]['status'][3]==3,(seat['in_gear'],seat['travel_mode'],rows[0]['status'])
        assert rows[-1]['tasks'][1][3]==1 and rows[-1]['tasks'][4][3]==0,rows[-1]['tasks']
        return f'in_gear={seat["in_gear"]} travel_mode={seat["travel_mode"]} member_phases={phases(rows,2)} gear_phases={phases(rows,5)}'
    steps=[(0x1000,0)]*20+[(3,0),'toggle']+[(0x2000,0)]*30+[(0,0)]*3
    return case(t,'foot_gearless',(0,1,2),(0,0,0),((101,0,0),(0x400,x-0x40,z+0x10),(0x400,x+0x30,z+0x30)),0x0001,(21600,0,14600,0x400),1,(x<<12,z<<12),0x200,{0:0xff,1:1,2:2},(0x123,0x456,0x789),steps,checks)


def foot_by_hull(disc):
    """The party walks beside the parked sand cruiser: the hull's update runs while the party walks (8008eb30: +0x2c =
    ground - 0x1000, cylinder 8008eb54 after the leader's 8008ab60 empties the list), so the first Gear frame after L2+R2
    reads the leader's last on-foot test (8008a9f8, radius 0x10) and circle re-boards at once (80090d84); the rise ends with
    landmark instances 1..3 hidden (8008f71c..8008f728)."""
    t=Tasks(disc);sx,sz=21900,14700;x,z=sx,sz+0x58
    def checks(rows):
        seat=[index for index,row in enumerate(rows) if row['kind']=='toggle'][0]
        assert rows[seat]['hit']!=0 and rows[seat]['count']==1,('The leader on foot left no hit on the hull',rows[seat]['hit'],rows[seat]['count'])
        assert rows[seat+1]['tasks'][3][1]==8,('Circle on the first Gear frame did not re-board',rows[seat+1]['tasks'][3])
        assert rows[-1]['tasks'][6][1]==3 and rows[-1]['parts']==[1,1,1],(rows[-1]['tasks'][6],rows[-1]['parts'])
        return f'first_gear_phase={rows[seat+1]["tasks"][3][1]} ship_state={rows[-1]["tasks"][6][1]} parts={rows[-1]["parts"]} flags={rows[-1]["flags"]:#06x}'
    steps=[(0x1000,0)]*3+[(3,0),'toggle',(0,0x20)]+[(0,0)]*140
    return case(t,'foot_by_hull',(0,1,2),(0,0,0),((0x400,x+0x20,z+0x40),(0x400,x-0x30,z+0x50),(0x400,x+0x50,z+0x60)),0x0001,(sx,0,sz,0x300),1,(x<<12,z<<12),0x800,{0:0,1:1,2:2},(0x123,0x456,0x789),steps,checks)


def foot_hull_camera(disc):
    """The leader walks round the parked sand cruiser with the camera tasks and slots 8 and 11 running (camera=True): the
    hull's task updates while the leader is the mover (8008eb30, then 800905e8 -> 80090620..80090660 stores instance 0's place
    every frame; its matrix stays the init's RotMatrixYXZ, 8008e43c), and the draw composes instances 2 and 3 on it at rest."""
    t=Tasks(disc,camera=True);sx,sz=21900,14700;x,z=sx,sz+0xa0
    def checks(rows):
        assert all(row['tasks'][6][1] in (0,1) for row in rows[1:]) and all(row['parts_draw']['composed']['2'] for row in rows[1:]),('The parked hull or its parts',rows[-1]['tasks'][6])
        return f'ship_state={rows[-1]["tasks"][6][1]} leader=({rows[-1]["tasks"][0][4]>>12},{rows[-1]["tasks"][0][6]>>12}) hull_place={rows[-1]["parts_draw"]["instances"]["0"]["place"]}'
    steps=[(0x2000,0)]*30+[(0x1000,0)]*20+[(0x8000,0)]*30+[(0,0)]*4
    return case(t,'foot_hull_camera',(0,1,2),(0,0,0),((0x400,x+0x30,z+0x40),(0x400,x-0x30,z+0x50),(0x400,x+0x50,z+0x60)),0x0001,(sx,0,sz,0x300),1,(x<<12,z<<12),0x800,{0:0,1:1,2:2},(0x123,0x456,0x789),steps,checks)


def reboard_foot(disc):
    """Party slot 1 walks (in-Gear byte 0, its Gear parked on the map) while the leader and slot 2 ride: the re-board's
    phase 8 (8008cd5c) sends the walker (task 2) message 1 with the hull as its +6 and its parked Gear (task 5) message 8;
    the walker walks in (8008b8bc..8008b964) and reports to the ship, the Gear vanishes (8008da7c..8008db54, effect group 6)
    and follows the ship (8008d8bc)."""
    t=Tasks(disc);sx,sz=21900,14700;x,z=sx,sz+0xa0
    def checks(rows):
        assert 9 in phases(rows,2) and 0x19 in phases(rows,5) and rows[-1]['tasks'][6][1]==3,(phases(rows,2),phases(rows,5),rows[-1]['tasks'][6])
        return f'member_phases={phases(rows,2)} parked_gear_phases={phases(rows,5)} riders={max(row["tasks"][6][10] for row in rows)} ship_state={rows[-1]["tasks"][6][1]}'
    words=((0x400,x,z),(0x400,x-0x60,z+0x20),(0x400,x,z))
    probe=Tasks(disc);probe.campaign((0,1,2),(1,0,1),words,0x0001,(sx,0,sz,0x300),2,(x<<12,z<<12),0x800,{0:0,1:1,2:2});steps=[]
    for _ in range(300):
        steps.append((0x1000,0))
        if probe.frame(0x1000,0)['hit']:break
    else:raise AssertionError('The Gear never reached the parked hull.')
    steps+=[(0,0x20)]+[(0,0)]*160+[(0x1000,0)]*4
    return case(t,'reboard_foot',(0,1,2),(1,0,1),words,0x0001,(sx,0,sz,0x300),2,(x<<12,z<<12),0x800,{0:0,1:1,2:2},(0,0x456,0),steps,checks)


def reboard_type(disc,kind):
    """Re-boarding a Yggdrasil of type 3 or 4 (travel flags & 0x1fff). The last rider (8008e7b8) sets flag 0x4000 and the
    in-Gear bytes (8008ea9c..8008ead8) for every type; type 3 (8008e9d4) also fades the music (8003a89c), starts emitter
    group 0x3d / 0x3e at the hull, messages tasks 9..11, enters phase 8 with travel mode 7 and waits 0x3c frames (status 2);
    phase 8 (8008f690) lifts the hull 0x8000 a frame to -0x1e0000 and waits for message 0xb. Type 4 has no branch: the hull
    stays parked in phase 1."""
    t=Tasks(disc);sx,sz=21900,14700;x,z=sx,sz+0xa0
    probe=Tasks(disc);probe.campaign((0,1,2),(1,1,1),((0x400,x,z),)*3,kind,(sx,0,sz,0x300),2,(x<<12,z<<12),0x800,{0:0,1:1,2:2})
    approach=0
    for _ in range(300):
        approach+=1
        if probe.frame(0x1000,0)['hit']:break
    else:raise AssertionError('The Gear never reached the parked hull.')
    def checks(rows):
        boarded=[index for index,row in enumerate(rows) if row['flags']&0x4000][0]
        assert rows[boarded]['in_gear']==[1,1,1],rows[boarded]
        if kind==3:assert rows[boarded]['travel_mode']==7 and rows[boarded]['tasks'][6][1]==8 and rows[boarded]['status'][6]==2,(rows[boarded]['travel_mode'],rows[boarded]['tasks'][6],rows[boarded]['status'])
        else:assert rows[-1]['tasks'][6][1] in (0,1) and rows[-1]['travel_mode']==2,(rows[-1]['tasks'][6],rows[-1]['travel_mode'])
        return f'board_step={boarded} travel_mode={rows[-1]["travel_mode"]} ship_phase={rows[-1]["tasks"][6][1]} ship_y={rows[-1]["tasks"][6][5]} status={rows[-1]["status"][6]} count={rows[-1]["count"]}'
    steps=[(0x1000,0)]*approach+[(0,0x20)]+[(0,0)]*(130 if kind==3 else 60)
    return case(t,f'reboard_type{kind}',(0,1,2),(1,1,1),((0x400,x,z),)*3,kind,(sx,0,sz,0x300),2,(x<<12,z<<12),0x800,{0:0,1:1,2:2},(0,0,0),steps,checks)


def disembark(disc):
    """An aboard arrival (travel mode 4, flags 0x4001: 8008e2b0 state 3, 8008e5d8 instances 1..3 hidden; tasks 2/3 phase 3
    hidden, 8008b448; Gears phase 2): cross disembarks (8008eec4), the hull sinks (state 0x14, 8008f8d0), hands the party to
    its Gears (8008f918..8008f980: members message 3, Gears message 3) and shows instances 1..3 again (8008f9b0..8008f9b8);
    the Gears walk out (0x30..0x32) and drive."""
    t=Tasks(disc);x,z=21900,14700
    def checks(rows):
        assert rows[0]['parts']==[1,1,1] and rows[-1]['parts']==[0,0,0] and rows[-1]['tasks'][6][1]==1,(rows[0]['parts'],rows[-1]['parts'],rows[-1]['tasks'][6])
        return f'parts={rows[0]["parts"]}->{rows[-1]["parts"]} gear_phases={phases(rows,4)} member_phases={phases(rows,2)} in_gear={rows[-1]["in_gear"]}'
    steps=[(0,0)]*2+[(0,0x40)]+[(0,0)]*150+[(0x1000,0)]*20
    return case(t,'disembark',(0,1,2),(0,0,0),((0x400,x,z),)*3,0x4001,(x,0,z,0x300),4,(x<<12,z<<12),0x300,{0:0,1:1,2:2},(0,0,0),steps,checks)


def battle_return(disc):
    """The map resumes after a battle: the fixed slots run their resume routines once (members 8008b498 / 8008bd1c recreate
    their sprite at animation 0; the ship 8008e4f4 only places its instance and hides or shows instances 1..3 by travel mode,
    without moving) and then their updates again."""
    t=Tasks(disc);x,z=21800,14800
    def checks(rows):
        at=[index for index,row in enumerate(rows) if row['kind']=='resume'][0]
        assert rows[at+1]['tasks'][1][8]==0 and rows[at]['tasks'][1][8]==1,(rows[at]['tasks'][1],rows[at+1]['tasks'][1])
        return f'resume_step={at} member_pose={rows[at]["tasks"][1][8]}->{rows[at+1]["tasks"][1][8]} ship_y={rows[at+1]["tasks"][6][5]}'
    steps=[(0x1000,0)]*24+['resume']+[(0x1000,0)]*6
    return case(t,'battle_return',(0,1,2),(0,0,0),((0x400,x+0x30,z-0x20),(0x400,x-0x40,z+0x10),(101,7,9)),0x0001,(21600,0,14600,0x400),1,(x<<12,z<<12),0x200,{0:0,1:1,2:2},(0x123,0x456,0x789),steps,checks)


def battle_return_aboard(disc):
    """The same aboard the driving sand cruiser (travel mode 4): the ship's resume frame does not move it."""
    t=Tasks(disc);x,z=21900,14700
    def checks(rows):
        at=[index for index,row in enumerate(rows) if row['kind']=='resume'][0]
        assert rows[at+1]['tasks'][6][4:7]==rows[at]['tasks'][6][4:7] and rows[at+2]['tasks'][6][4:7]!=rows[at+1]['tasks'][6][4:7],(rows[at]['tasks'][6],rows[at+1]['tasks'][6],rows[at+2]['tasks'][6])
        return f'resume_step={at} ship_still={rows[at+1]["tasks"][6][4]>>12},{rows[at+1]["tasks"][6][6]>>12} parts={rows[at+1]["parts"]}'
    steps=[(0x1000,0)]*12+['resume']+[(0x1000,0)]*6
    return case(t,'battle_return_aboard',(0,1,2),(0,0,0),((0x400,x,z),)*3,0x4001,(x,0,z,0x300),4,(x<<12,z<<12),0x300,{0:0,1:1,2:2},(0,0,0),steps,checks)


def _hull_walk(disc,ids,words,gears,headings=(0x123,0x456,0x789)):
    """Steps for an on-foot party south of the parked sand cruiser: up into the hull's cylinder (8008a9f8 against 8008eb54:
    hit 2, owner 7; 8009b180[5] = 1 lets the leader's step through, so the hull never blocks a walker), three steps on inside
    it, then circle (80090a84 returns 3: phase 8)."""
    sx,sz=21900,14700;x,z=sx,sz+0x70
    probe=Tasks(disc);probe.campaign(ids,(0,0,0),words(x,z),0x0001,(sx,0,sz,0x300),1,(x<<12,z<<12),0x800,gears)
    for slot,value in enumerate(headings):probe.box.half(SAVED+6+slot*2,value)
    probe.frame();steps=[]
    for _ in range(200):
        steps.append((0x1000,0))
        if probe.frame(0x1000,0)['hit']==2:break
    else:raise AssertionError('The leader never reached the hull.')
    return (sx,sz,x,z),steps+[(0x1000,0)]*3+[(0,0x20)]+[(0,0)]*170


def foot_reboard(disc,name,ids,gears,word0,word2):
    """Circle on foot at the parked hull (8008a874 -> phase 8): the leader walks into the hull's cylinder, which lets it through
    (hit 2, owner 7: 8009b180[5] = 1), then the re-board: slots 1 and 2 walk in (members message 1, 8008ac1c / 8008ac9c)
    and their Gear tasks get message 8 (8008ac34 / 8008acb4), the leader's own Gear task too (8008ad04); a Gear task its init
    ended (8008c400: hidden, place 0, no sprite) is revived by the message (80097770: status 1) and vanishes like the others
    (8008da7c: character 7 skips the effect; the others start group task + 1 at the origin); the leader walks in
    (8008ad24..8008ae3c) and the ship counts three riders and rises (8008e7b8, 8008f6ec)."""
    t=Tasks(disc)
    def words(x,z):return ((word0,x+0x20,z+0x40),(0x400,x-0x30,z+0x50),(word2,x+0x50,z+0x60))
    (sx,sz,x,z),steps=_hull_walk(disc,ids,words,gears)
    def checks(rows):
        circle=[i for i,row in enumerate(rows) if row['pressed']==0x20][0]
        through=rows[circle-1]['tasks'][0][4:7:2]!=rows[circle-2]['tasks'][0][4:7:2]
        assert through and rows[circle-1]['hit']==2 and rows[circle-1]['owner']==7,(rows[circle-1]['hit'],rows[circle-1]['owner'])
        assert rows[circle]['tasks'][0][1]==8 and 0xe in phases(rows,1) and rows[-1]['tasks'][6][1]==3,(rows[circle]['tasks'][0],phases(rows,1),rows[-1]['tasks'][6])
        revived=[slot for slot in range(3) if rows[0]['status'][3+slot]==3 and rows[-1]['status'][3+slot]==1]
        return f'leader_phases={phases(rows,1)} inside_hull_at={rows[circle-1]["tasks"][0][4]>>12},{rows[circle-1]["tasks"][0][6]>>12} revived={revived} gear_phases={phases(rows,4)},{phases(rows,6)} riders={max(row["tasks"][6][10] for row in rows)} ship_state={rows[-1]["tasks"][6][1]} unmodelled={t.unmodelled}'
    return case(t,name,ids,(0,0,0),words(x,z),0x0001,(sx,0,sz,0x300),1,(x<<12,z<<12),0x800,gears,(0x123,0x456,0x789),steps,checks)


def member_messages(disc):
    """Messages 2 and 5 to the members (sent in retail only by the leader Gear's phase 0x20, 8008d0f8, and the player task's
    phases 0x2c / 0x2d, 8008b1ec / 8008b228, a chain no pad read starts: they are sent here through 80097770 itself): the
    Gearless leader walks, L2+R2 seats slots 1 and 2; message 2 steps member 2 out of its Gear 0x30 units along the Gear's saved
    heading (8008b96c..8008babc) and clears slot 1's in-Gear byte (8008ba48: phase 0x40), whose Gear then parks (8008d88c);
    message 5 walks member 3 to the leader (8008ba60..8008babc) and reports there with message 6 (8008bae4). The case ends on
    the report: task 1 counts it in +0x58, which only its phase 0x2a sets (8008b0c0)."""
    t=Tasks(disc);x,z=21800,14800
    t.campaign((0,1,2),(0,0,0),((101,0,0),(0x400,x-0x40,z+0x10),(0x400,x+0x30,z+0x30)),0x0001,(21600,0,14600,0x400),1,(x<<12,z<<12),0x200,{0:0xff,1:1,2:2})
    for slot,value in enumerate((0x123,0x456,0x789)):t.box.half(SAVED+6+slot*2,value)
    steps=[(0x1000,0)]*20+[(3,0),'toggle']+[(0x2000,0)]*10+[('message',2,2)]+[(0,0)]*20+[('message',3,5)]
    rows=[t.frame()];rows[0]['kind']='init';rows+=t.script(steps)
    for _ in range(200):
        if rows[-1]['tasks'][2][1]==0:break
        rows+=t.script([(0,0)]);steps.append((0,0))
    else:raise AssertionError('Member 3 never reported to the leader.')
    t2=Tasks(disc)
    def checks(rows):
        assert 0x40 in phases(rows,2) and 0x31 in phases(rows,3) and rows[-1]['tasks'][2][1]==0 and rows[-1]['in_gear'][1]==0,(phases(rows,2),phases(rows,3),rows[-1]['in_gear'])
        return f'member2_phases={phases(rows,2)} member3_phases={phases(rows,3)} in_gear={rows[-1]["in_gear"]} gear5_pose={rows[-1]["tasks"][4][8]}'
    return case(t2,'member_messages',(0,1,2),(0,0,0),((101,0,0),(0x400,x-0x40,z+0x10),(0x400,x+0x30,z+0x30)),0x0001,(21600,0,14600,0x400),1,(x<<12,z<<12),0x200,{0:0xff,1:1,2:2},(0x123,0x456,0x789),steps,checks)


def guest_toggle(disc,byte):
    """The field guest (id 11) in party slot 2: 800715dc reads 8006d940 + 11 * 0xa4 = 8006e04c, campaign +0xa18: past the
    eleven character records (+0x26c + 0xa4 * id), byte +0xa0 of Gear record 0 (+0x978). Not 0xff: L2+R2 seats the guest's slot, 8008c364 kept its Gear task hidden at the origin
    and 80075d4c boards it from the guest's member; 0xff: the guest's Gear task ended at its init and the slot stays on foot."""
    t=Tasks(disc);x,z=21800,14800
    def checks(rows):
        seat=[row for row in rows if row['kind']=='toggle'][0]
        assert seat['in_gear'][2]==(0 if byte==0xff else 1) and (rows[0]['status'][5]==3)==(byte==0xff),(seat['in_gear'],rows[0]['status'])
        return f'guest_byte={byte:#x} in_gear={seat["in_gear"]} travel_mode={seat["travel_mode"]} guest_gear_status={rows[0]["status"][5]}'
    steps=[(0x1000,0)]*20+[(3,0),'toggle']+[(0x2000,0)]*20+[(0,0)]*2
    return case(t,f'guest_toggle_{byte:02x}',(0,1,11),(0,0,0),((0x400,x+0x30,z-0x20),(0x400,x-0x40,z+0x10),(0,0,0)),0x0001,(21600,0,14600,0x400),1,(x<<12,z<<12),0x200,{0:0,1:1,11:byte},(0x123,0x456,0x789),steps,checks)


def battle_return_gears(disc):
    """The resume while the party drives its Gears (travel mode 2): 8008c6ec / 8008d520 / 8008de9c run 8008c364 again, which
    stands every riding Gear task at 8009c5ac, the party's place 8007565c restored, with a new sprite at animation 0; the
    party Gears are back on their trail records at their next update."""
    t=Tasks(disc);x,z=21800,14800
    def checks(rows):
        at=[index for index,row in enumerate(rows) if row['kind']=='resume'][0]
        moved=rows[at+1]['tasks'][4][4:7:2]==[rows[at]['position'][0],rows[at]['position'][2]]
        assert moved and rows[at+2]['tasks'][4][4:7:2]!=rows[at+1]['tasks'][4][4:7:2],(rows[at]['position'],rows[at+1]['tasks'][4],rows[at+2]['tasks'][4])
        return f'resume_step={at} follower_at_party={moved} poses={[rows[at+1]["tasks"][3+slot][8] for slot in range(3)]}'
    steps=[(0x1000,0)]*16+['resume']+[(0x1000,0)]*6
    return case(t,'battle_return_gears',(0,1,2),(1,1,1),((0x400,x,z),)*3,0x0001,(21600,0,14600,0x400),2,(x<<12,z<<12),0x200,{0:0,1:1,2:2},(0,0,0),steps,checks)


def menu_leave_member(disc):
    """The party drives its Gears (travel mode 2); the map menu's Gear option takes slot 1 out of its Gear: 80075d4c stands
    member task 2 at Gear task 5's place with its +0x58; the leader's Gear drives on, member 2 walks the shared trail
    (8008b730) while Gear 5 stands parked (8008d88c, pose 3) and slot 2's Gear rides; a second menu boards slot 1 again
    (Gear 5 at member 2's place, shown), then slot 0 alone leaves (the leader walks, both party Gears ride the trail)."""
    t=Tasks(disc);x,z=21800,14800
    def checks(rows):
        menus=[i for i,row in enumerate(rows) if row['kind']=='menu']
        first=rows[menus[0]];assert first['in_gear']==[1,0,1] and first['copy']==[1,1,1] and first['travel_mode']==2,(first['in_gear'],first['copy'],first['travel_mode'])
        assert first['tasks'][1][4:7:2]==first['tasks'][4][4:7:2] and first['tasks'][1][9]==first['tasks'][4][9],(first['tasks'][1],first['tasks'][4])
        assert rows[menus[0]+20]['tasks'][1][3]==0 and rows[menus[0]+20]['tasks'][4][8]==3,(rows[menus[0]+20]['tasks'][1],rows[menus[0]+20]['tasks'][4])
        last=rows[menus[2]];assert last['in_gear']==[0,1,1] and last['travel_mode']==2,last['in_gear']
        assert rows[-1]['tasks'][0][3]==0 and rows[-1]['tasks'][0][4:7:2]!=last['tasks'][0][4:7:2],(rows[-1]['tasks'][0],last['tasks'][0])
        return f'menus={menus} in_gear={[rows[i]["in_gear"] for i in menus]} member2_phases={phases(rows,2)} gear5_phases={phases(rows,5)} leader_end=({rows[-1]["tasks"][0][4]>>12},{rows[-1]["tasks"][0][6]>>12})'
    steps=[(0x1000,0)]*16+[('menu',(1,))]+[(0x1000,0)]*24+[(0x2000,0)]*10+[('menu',(1,))]+[(0x8000,0)]*20+[('menu',(0,))]+[(0x4000,0)]*30+[(0,0)]*3
    return case(t,'menu_leave_member',(0,1,2),(1,1,1),((0x400,x,z),)*3,0x0001,(21600,0,14600,0x400),2,(x<<12,z<<12),0x200,{0:0,1:1,2:2},(0,0,0),steps,checks)


def menu_board_leader(disc):
    """The party walks (travel mode 1, slot 2's Gear left in a field: word 27 = 101, task 6 hidden at the origin); the map
    menu boards slot 0 alone: word 21 = 0x400, Gear task 4 shown at task 1's place, travel mode 2; the leader's Gear drives
    while members 2 and 3 walk its trail. A second menu boards slot 2, whose Gear stood in a field: word 27 = 0x400 and the
    hidden task 6 is shown at member 3's place and rides. L2+R2 while riding then clears every byte (80071594..800715d8)."""
    t=Tasks(disc);x,z=21800,14800
    def checks(rows):
        menus=[i for i,row in enumerate(rows) if row['kind']=='menu']
        first=rows[menus[0]];assert first['in_gear']==[1,0,0] and first['words'][0][0]==0x400 and first['travel_mode']==2 and first['tasks'][3][3]==0,(first['in_gear'],first['words'],first['tasks'][3])
        second=rows[menus[1]];assert second['in_gear']==[1,0,1] and second['words'][2][0]==0x400 and second['tasks'][5][3]==0 and second['tasks'][5][4:7:2]==second['tasks'][2][4:7:2],(second['in_gear'],second['words'],second['tasks'][5],second['tasks'][2])
        toggle=[row for row in rows if row['kind']=='toggle'][0]
        assert toggle['in_gear']==[0,0,0] and toggle['copy']==[1,0,1] and toggle['travel_mode']==1,(toggle['in_gear'],toggle['copy'])
        return f'menus={menus} in_gear={[rows[i]["in_gear"] for i in menus]} gear4_phases={phases(rows,4)} member3_phases={phases(rows,3)} dismount_copy={toggle["copy"]}'
    steps=[(0x1000,0)]*20+[('menu',(0,))]+[(0x1000,0)]*20+[(0x2000,0)]*10+[('menu',(2,))]+[(0x8000,0)]*20+[(3,0),'toggle']+[(0x4000,0)]*30+[(0,0)]*3
    return case(t,'menu_board_leader',(0,1,2),(0,0,0),((0x400,x+0x30,z-0x20),(0x400,x-0x40,z+0x10),(101,7,9)),0x0001,(21600,0,14600,0x400),1,(x<<12,z<<12),0x200,{0:0,1:1,2:2},(0x123,0x456,0x789),steps,checks)


def menu_board_member(disc):
    """The party walks; the map menu boards slot 1 alone (the leader keeps walking, Gear 5 rides the trail, travel mode 2) and
    in one menu then takes slot 1 out and boards slot 2 (two changed bytes, each regrouped). L2+R2 on foot with a member riding
    seats every slot with a Gear (the leader's Gear boards at task 1's place); a battle that the party leaves with slot 1 out
    of its Gear regroups at its return (80071814 copy, 80075d4c, the resume routines)."""
    t=Tasks(disc);x,z=21800,14800
    def checks(rows):
        menus=[i for i,row in enumerate(rows) if row['kind']=='menu']
        assert rows[menus[0]]['in_gear']==[0,1,0] and rows[menus[0]]['travel_mode']==2,rows[menus[0]]['in_gear']
        assert rows[menus[1]]['in_gear']==[0,0,1] and rows[menus[1]]['copy']==[0,1,0],(rows[menus[1]]['in_gear'],rows[menus[1]]['copy'])
        seat=[row for row in rows if row['kind']=='toggle'][0];assert seat['in_gear']==[1,1,1] and seat['copy']==[0,0,1],(seat['in_gear'],seat['copy'])
        battle=[row for row in rows if row['kind']=='battle'][0];assert battle['in_gear']==[1,0,1] and battle['copy']==[1,1,1],(battle['in_gear'],battle['copy'])
        return f'menus={menus} in_gear={[rows[i]["in_gear"] for i in menus]} seat={seat["in_gear"]} battle={battle["in_gear"]} member2_phases={phases(rows,2)} gear6_phases={phases(rows,6)}'
    steps=([(0x1000,0)]*20+[('menu',(1,))]+[(0x1000,0)]*20+[(0x2000,0)]*10+[('menu',(1,2))]+[(0x8000,0)]*20+[(3,0),'toggle']+[(0x4000,0)]*16
           +[('battle',(1,))]+[(0x4000,0)]*20+[(0x2000,0)]*10+[(0,0)]*3)
    return case(t,'menu_board_member',(0,1,2),(0,0,0),((0x400,x+0x30,z-0x20),(0x400,x-0x40,z+0x10),(0x400,x+0x50,z+0x60)),0x0001,(21600,0,14600,0x400),1,(x<<12,z<<12),0x200,{0:0,1:1,2:2},(0x123,0x456,0x789),steps,checks)
def leader_messages(disc):
    """Messages 2 and 6 to the player task (sent in retail only by the leader Gear's phase 0x21, 8008d158, and the members'
    phase 0x32, 8008bae4, a chain no pad read starts: 80090c68 returns 0, 1 or 3, never the 4 of 8008c9a4; message 2 is sent
    here through 80097770 itself): the party walks with its Gears parked; message 2 puts the leader at slot 0's saved Gear
    (8008af5c) and walks it 0x30 units out (8008b034), clears slot 0's in-Gear byte, sets +0x58 = 1 and fills the trail
    (8008b0ac), waits for slots 1 and 2 on foot (8008b14c), calls members 2 and 3 with message 5 (8008b1d8 / 8008b214); each
    walks to the leader and reports with message 6, which counts +0x58 up to the party count: phase 0, travel mode 1, the
    cylinder list emptied (8008a7b4..8008a7e0); the leader walks again."""
    t=Tasks(disc);x,z=21800,14800
    def checks(rows):
        lead=phases(rows,1)
        assert {0x29,0x2a,0x2c,0x2d,0x40}<=set(lead) and 0 in lead and rows[-1]['tasks'][0][1] in (0,1) and rows[-1]['travel_mode']==1,(lead,rows[-1]['tasks'][0],rows[-1]['travel_mode'])
        return f'leader_phases={lead} count={max(row["tasks"][0][9] for row in rows)} member_phases={phases(rows,2)},{phases(rows,3)} travel_mode={rows[-1]["travel_mode"]}'
    words=((0x400,x+0x30,z-0x20),(0x400,x-0x40,z+0x10),(0x400,x+0x50,z+0x40))
    probe=Tasks(disc);probe.campaign((0,1,2),(0,0,0),words,0x0001,(21600,0,14600,0x400),1,(x<<12,z<<12),0x200,{0:0,1:1,2:2})
    for slot,value in enumerate((0x123,0x456,0x789)):probe.box.half(SAVED+6+slot*2,value)
    steps=[(0x1000,0)]*16+[('message',1,2)];rows=[probe.frame()]+probe.script(steps)
    for _ in range(300):
        rows+=probe.script([(0,0)]);steps.append((0,0))
        if rows[-1]['tasks'][0][1]==0:break
    else:raise AssertionError('The members never gathered at the leader.',phases(rows,1))
    steps+=[(0x2000,0)]*12
    return case(t,'leader_messages',(0,1,2),(0,0,0),words,0x0001,(21600,0,14600,0x400),1,(x<<12,z<<12),0x200,{0:0,1:1,2:2},(0x123,0x456,0x789),steps,checks)


def gear_messages(disc):
    """Message 2 to the riding party Gears (sent in retail only by the leader Gear's phase 0x20, 8008d0f8, which no pad read
    reaches; sent here through 80097770): each party Gear stops (8008db58), hands its member message 2 (8008db7c: the member's
    +6 is the Gear task) and returns to phase 0 (8008dbb0); the member steps out of the Gear's saved place (8008b96c) and leaves
    it (in-Gear byte 0, 8008ba48), and the Gear parks (8008d88c)."""
    t=Tasks(disc);x,z=21800,14800
    def checks(rows):
        assert {0x21,0x22,0}<=set(phases(rows,5)) and rows[-1]['in_gear']==[1,0,0] and 0x40 in phases(rows,2),(phases(rows,5),rows[-1]['in_gear'],phases(rows,2))
        return f'gear_phases={phases(rows,5)},{phases(rows,6)} member_phases={phases(rows,2)} in_gear={rows[-1]["in_gear"]} parked_poses={[rows[-1]["tasks"][s][8] for s in (4,5)]}'
    steps=[(0x1000,0)]*20+[('message',5,2),('message',6,2)]+[(0,0)]*40+[(0x1000,0)]*8
    return case(t,'gear_messages',(0,1,2),(1,1,1),((0x400,x,z),)*3,0x0001,(21600,0,14600,0x400),2,(x<<12,z<<12),0x200,{0:0,1:1,2:2},(0x123,0x456,0x789),steps,checks)


def walk_to_gears(disc):
    """Circle on foot at a cylinder whose owner is not the hull (an object task's, registered by 8008bfd4 each frame; here the
    standing cylinder's sizes 0x10c / 0x1a6 of 80088e68 under slot 15): 8008a894 names task 4 in 8009bd60 and phase 0x10 sends
    the members to their Gear tasks (8008ae44 / 8008ae84: message 1, +6 = 5 / 6); phase 0x12 fills the trail at slot 0's saved
    Gear (8008aec4) and the leader walks into task 4 (8008ad24..8008ae3c) and reports (message 4: 8008c8c4, slot 0 in, phase
    0x10); the members report to their Gears (message 4: 8008d704, the slot in, phase 0x40); task 4 calls the party Gears
    (message 5, 8008cfc0 / 8008cfec), which drive to it (8008d99c..8008da40) and report (message 7, 8008da60) until the count
    reaches the party count (8008c8e8..8008c91c: phase 1, travel mode 2); then the party drives."""
    t=Tasks(disc);x,z=21800,14800
    words=((0x400,x+0x30,z-0x20),(0x400,x-0x40,z+0x10),(0x400,x+0x50,z+0x40))
    cx,cz=x,z-0x160;standin=(15,cx<<12,t.ground(cx<<12,cz<<12),cz<<12,0x10c,0x1a6)
    probe=Tasks(disc);probe.campaign((0,1,2),(0,0,0),words,0x0001,(21600,0,14600,0x400),1,(x<<12,z<<12),0x200,{0:0,1:1,2:2});probe.standin=standin
    for slot,value in enumerate((0x123,0x456,0x789)):probe.box.half(SAVED+6+slot*2,value)
    probe.frame();steps=[]
    for _ in range(200):
        steps.append((0x1000,0))
        row=probe.frame(0x1000,0)
        if row['hit'] and row['owner']==15:break
    else:raise AssertionError('The leader never reached the stand-in cylinder.')
    steps+=[(0,0x20)]+[(0,0)]*260+[(0x1000,0)]*12
    def checks(rows):
        circle=[i for i,row in enumerate(rows) if row['pressed']==0x20][0]
        assert rows[circle]['tasks'][0][1]==0x10 and rows[circle]['owner']==4,(rows[circle]['tasks'][0],rows[circle]['owner'])
        assert rows[-1]['travel_mode']==2 and rows[-1]['in_gear']==[1,1,1] and {0x10,0x11,0x12}<=set(phases(rows,4)),(rows[-1]['travel_mode'],rows[-1]['in_gear'],phases(rows,4))
        return f'leader_phases={phases(rows,1)} gear_phases={phases(rows,4)} party_gear_phases={phases(rows,5)},{phases(rows,6)} member_phases={phases(rows,2)} travel_mode={rows[-1]["travel_mode"]} in_gear={rows[-1]["in_gear"]}'
    return case(t,'walk_to_gears',(0,1,2),(0,0,0),words,0x0001,(21600,0,14600,0x400),1,(x<<12,z<<12),0x200,{0:0,1:1,2:2},(0x123,0x456,0x789),steps,checks,standin)


SHIP_GROUPS=(0,1,2,3,4,0x3c,0x3d,0x3e,0x3f)


def ship_calls(rows):return [call for row in rows for call in row['calls'] if call[0] in (0x80089160,0x800894c8) and call[1] in SHIP_GROUPS]


def fly_launch(disc):
    """The type-3 re-board with the camera tasks running (slots 8..11): the last rider (8008e9d4) fades the music, starts group
    0x3d / 0x3e at the hull and sends slots 9..11 message 9; the world camera turns to the hull's heading (800914d0 state 2) and
    answers 0xb (800917ac); at -0x1e0000 the ship takes it, plays the flight piece (800767d4 [8009c888]) and flies (phase 2,
    80090fb4 / 80095cd4): square speeds up, the pad turns and banks it (8009bd3a / 8009bd3c), up and down pitch it; released it
    slows to rest and levels, and cross lands it (phase 0x10, 8008f72c) back on the desert, where the Gears walk out."""
    t=Tasks(disc,camera=True);sx,sz=21900,14700;x,z=sx,sz+0xa0
    probe=Tasks(disc,camera=True);probe.campaign((0,1,2),(1,1,1),((0x400,x,z),)*3,3,(sx,0,sz,0x300),2,(x<<12,z<<12),0,{0:0,1:1,2:2})
    approach=0
    for _ in range(300):
        approach+=1
        if probe.frame(0x1000,0)['hit']:break
    else:raise AssertionError('The Gear never reached the parked hull.')
    def checks(rows):
        phases_=[row['tasks'][6][1] for row in rows]
        assert 2 in phases_ and 0x10 in phases_ and phases_[-1]==1,(sorted(set(phases_)),[(i,r["tasks"][6][1],r["tasks"][6][4]>>12,r["tasks"][6][6]>>12,t.package.terrain_type(r["tasks"][6][4],r["tasks"][6][6])) for i,r in enumerate(rows) if r["pressed"] or i%25==0])
        calls=[c[0] for row in rows for c in row['calls']]
        assert 0x800767d4 in calls and 0x8003a89c in calls,'no music calls'
        return f'phases={sorted(set(phases_))} flight_frames={phases_.count(2)} ship_calls={len(ship_calls(rows))} yaws={len({row["camera"][1] for row in rows})} rolls={sorted({row["camera"][2] for row in rows})[:3]}..'
    flight=[(0x80,0)]*10+[(0x2080,0)]*8+[(0x8084,0)]*10+[(0x1000,0)]*12+[(0x4000,0)]*12+[(0x82,0)]*24+[(0,0)]*50
    steps=[(0x1000,0)]*approach+[(0,0x20)]+[(0,0)]*170+flight+[(0,0x40)]+[(0,0)]*90+[(0x1000,0)]*12
    return case(t,'fly_launch',(0,1,2),(1,1,1),((0x400,x,z),)*3,3,(sx,0,sz,0x300),2,(x<<12,z<<12),0,{0:0,1:1,2:2},(0,0,0),steps,checks)


def fly(disc):
    """A travel-mode-7 arrival (flags 0x4003: 8008e358 phase 2 at the arrival place with its height 8009c5b0) low over the sea west
    of the desert, flying east onto the land with the camera tasks running: the dust (8008ed90..8008ee64: group 0x3f over terrain
    2, 0x3c over 3, within 0x5ffff of the ground with a speed), the floor (80095e04..80095e48) when it dives, the turns, the
    reverse, then at rest cross lands it (8008eb84..8008ec4c, 8008f72c: dust 0x3d / 0x3e once, the map piece, the party to its
    Gears) and the Gears walk out."""
    t=Tasks(disc,camera=True);x,z=18700,14700
    assert t.package.terrain_type(x<<12,z<<12)==2,('The arrival is not over the sea',t.package.terrain_type(x<<12,z<<12))
    y=t.ground(x<<12,z<<12)-0x50000
    def checks(rows):
        starts={c[1] for c in ship_calls(rows) if c[0]==0x80089160}
        assert {0x3c,0x3f}<=starts and ({0x3d,0x3e}&starts),starts
        assert rows[-1]['tasks'][6][1]==1 and 0x10 in {row['tasks'][6][1] for row in rows},rows[-1]['tasks'][6]
        return f'starts={sorted(starts)} lowest={max(row["tasks"][6][5] for row in rows)} end=({rows[-1]["tasks"][6][4]>>12},{rows[-1]["tasks"][6][6]>>12}) travel_mode={rows[-1]["travel_mode"]}'
    steps=[(0x80,0)]*50+[(0x1080,0)]*16+[(0x80,0)]*20+[(0x4080,0)]*16+[(0x2080,0)]*14+[(0x0088,0)]*10+[(0x82,0)]*16+[(0,0)]*40+[(0,0x40)]+[(0,0)]*24+['resume']+[(0,0)]*36+[(0x4000,0)]*10
    return case(t,'fly',(0,1,2),(0,0,0),((0x400,x,z),)*3,0x4003,(x,0,z,0x400),7,(x<<12,z<<12,y),0x400,{0:0,1:1,2:2},(0,0,0),steps,checks)


def main():
    repository=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',type=Path,nargs='?',default=repository/'disc1.bin')
    parser.add_argument('--export-cases',type=Path)
    parser.add_argument('--only',help='comma-separated case functions to run (default all)')
    args=parser.parse_args()
    with XenogearsDisc(args.disc) as disc:
        runs=[lambda:foot(disc),lambda:reboard(disc),lambda:foot_vacant(disc),lambda:foot_gearless(disc),lambda:foot_by_hull(disc),lambda:reboard_foot(disc),lambda:reboard_type(disc,3),
              lambda:reboard_type(disc,4),lambda:disembark(disc),lambda:battle_return(disc),lambda:battle_return_aboard(disc),
              lambda:foot_reboard(disc,'foot_reboard',(0,1,7),{0:0,1:1,7:0xff},0x400,101),lambda:foot_reboard(disc,'foot_reboard_gearless',(0,1,2),{0:0xff,1:1,2:0xff},101,101),
              lambda:member_messages(disc),lambda:guest_toggle(disc,0x34),lambda:guest_toggle(disc,0xff),lambda:battle_return_gears(disc),lambda:fly_launch(disc),lambda:fly(disc),
              lambda:leader_messages(disc),lambda:gear_messages(disc),lambda:walk_to_gears(disc),lambda:foot_hull_camera(disc),
              lambda:menu_leave_member(disc),lambda:menu_board_leader(disc),lambda:menu_board_member(disc)]
        names=['foot','reboard','foot_vacant','foot_gearless','foot_by_hull','reboard_foot','reboard_type3','reboard_type4','disembark','battle_return','battle_return_aboard',
               'foot_reboard','foot_reboard_gearless','member_messages','guest_toggle_34','guest_toggle_ff','battle_return_gears','fly_launch','fly',
               'leader_messages','gear_messages','walk_to_gears','foot_hull_camera','menu_leave_member','menu_board_leader','menu_board_member']
        only=set(args.only.split(',')) if args.only else None
        cases=[run() for name,run in zip(names,runs) if only is None or name in only]
    if args.export_cases:args.export_cases.write_text(json.dumps(dict(configuration=2,cases=cases),separators=(',',':'))+'\n')
    print(f'XENO_WORLDMAP_GEARS_ORACLE cases={len(cases)} frames={sum(len(c.get("frames",[]))+len(c.get("after",[]))+len(c.get("steps",[])) for c in cases)}',flush=True)


if __name__=='__main__':main()
