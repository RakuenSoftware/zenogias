# SPDX-License-Identifier: AGPL-3.0-only
"""Run the world-map cutscene modes (arrival modes 8..18) as the retail program runs them and record their task state.

The world-map program (private FAT file 37, loaded at 0x8006faf0) and the boot executable run in an offline MIPS sandbox
(tests/validate_worldmap_encounters.Sandbox). For one mode:
  * the mode table 0x8009a058 names its set-up routine (the table's second word); the routine runs with every call it
    makes replaced by a return of 0 except the task registration 80097718 and the task-list allocation 8009766c (which
    gets a fixed list and runs the clear 800976c8). Its own stores (camera angles, fader step, focus place, frame hook)
    and its task list are the retail ones;
  * then, frame after frame, the pad words 8009cd4c (held) and 8009bd10 (pressed) are written as the frame loop 800712d0
    writes them, and the task runner 80097800 runs every registered task. Drawing, GPU, CD and sound calls are replaced
    by returns (listed in STUBS with their role); the geometry kernels that use the coprocessor (ApplyMatrixLV 8004947c,
    ApplyMatrixSV 80049cec) are computed here with the coprocessor's arithmetic (runtime BattlingMath.Apply/ApplyShort);
    the CPU RotMatrix 8004a92c and 8003f738 run as retail code;
  * the frame loop's own exit test (800719bc: the loop ends when 8009d554 is 0) and its exit code 8009d7cc are read
    after each frame; the mode's free routine (the table's third word) then runs with its calls stubbed and the
    destination it writes (+0x231a field, +0x231c heading, +0x2320 entry, 8009bbc4 keep flag) is recorded.
--export-cases writes, per mode and pad script, every frame's task slots and the shared words for the typed owner's
contract (tests/domain: --worldmap-cutscenes=).
"""
import argparse
import json
import struct
import sys
from pathlib import Path

from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_V0,UC_MIPS_REG_T4,UC_MIPS_REG_ZERO,UC_MIPS_REG_S0,UC_MIPS_REG_S3

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc
from tests.validate_worldmap_encounters import CHUNKS as CHUNK_TABLE,RETURN,SEED,STATE,TERRAIN,Sandbox
from tests.validate_worldmap_package import RetailMap

MODES=0x8009a058
TASKS=0x8009be24             # [8009be24]: the 64 task slots of 0x80 bytes (8009766c)
REGISTER,ALLOCATE,CLEAR,RUN=0x80097718,0x8009766c,0x800976c8,0x80097800
LIST=0x801d0000
HELD,PRESSED=0x8009cd4c,0x8009bd10
ENABLED,EXIT_CODE,KEEP=0x8009d554,0x8009d7cc,0x8009bbc4
POSITION=0x8009d55c           # the place the camera follows (x, y, z)
ANGLES,CAMERA,FOCUS,TARGET=0x8009bd38,0x8009bd40,0x8009c5ac,0x8009be28
FADE_STEP,FADE_COLOUR,FADING,DISTANCE,HOOK,CLOCK=0x8009d3cc,0x8009cca4,0x8009c178,0x8009d3f0,0x8009cd40,0x8009c5bc
MINIMAP_HIDDEN=STATE+0x1842
DESTINATION=STATE+0x231a     # +0x231a field, +0x231c heading, +0x2320 entry
SCRATCH_PAD=0x1f800000
CLOUDS=True   # --no-clouds keeps 800863e0 / 80086798 stubbed
MINIMAP_BUILD=0x80073e30   # the minimap's packet build (the playable set-up's 80072464)
# Calls a task makes that only draw or talk to the GPU, CD or sound unit, with the role each has (wm.asm, exe.asm).
STUBS={
    0x80085cdc:'sprite draw',0x8008615c:'sprite draw',0x800747dc:'object draw',
    0x800848f4:'landmark draw',0x800980d4:'terrain window keep (chunk requests)',0x800981c8:'sea draw',0x80096130:'sea draw',0x80098cc0:'sea draw',
    0x800983a0:'horizon draw',0x8009932c:'ordering-table link',0x80073b04:'shadow draw',0x800737ec:'shadow draw',
    0x80086798:'particle draw (calls the frame hook 8009cd40)',0x800740b8:'minimap draw',0x8004a14c:'GTE: SetBackColor',
    0x80043e20:'GPU: draw-mode packet',0x80043bfc:'GPU: tile packet',
    0x8004a12c:'GTE: SetGeomOffset',
}
# Both view builders run as retail code: form 0 (80097440, the angles) and form 1 (80097244: the look-at of the camera record
# into 8009c808, which the camera-path task reads back). The particles' draw 80089c78 runs as retail code too: its
# coprocessor instructions are emulated (see Gte), the packets it links are recorded (see Cutscene.packets).
# Calls that are recorded with their arguments and then return 0: the sound unit (kernel) and the effect emitter start.
LOGGED={
    0x80039e60:'sound: start (a0 = channel << 16 | sound)',0x8003a3b8:'sound: fade (a0, volume a1, frames a2)',
    0x8003a2e4:'sound: volume (a0, a1)',
    0x80039e18:'sound: start without a channel (a0 = channel << 16 | sound; 8003b644 with 0x600c, unlike 80039e60 which first asks 8003a65c for a voice)',
    0x80089160:'effect emitter start (a0 group, a1 -> place, a2)',
    0x800721e4:"the record's sound-effect set load (map file b+6 into [8006259c])",0x80038428:'sound: register a set (a0 = [8006259c])',
    0x800894c8:'effect emitter group stop (a0 group: clears bit 0x80 of its eight emitters)',
    0x80089514:'effect emitter group release (a0 group: clears +4 of the live effects the group started, list [8009bdf4])',
    0x8003a89c:'sound: music volume (a0 = the music handle [80062528], volume a1 over a2 frames)',
    0x80037fd8:'sound: load a bank (a0 = the map file b+4 buffer [8009c88c]; the handle goes to 8006258c)',
    0x80039a80:'sound: play the opened music (a0 = the handle [80062528], volume a1, a2)',
}
GTE={0x8004947c:'ApplyMatrixLV',0x80049cec:'ApplyMatrixSV',0x80048d7c:'VectorNormal',0x8004a480:'OuterProduct12',0x8004a4d8:'OuterProduct0',
     0x8004920c:'MulMatrix0',0x80048c4c:'SquareRoot0'}
LANDMARKS=0x801c8000         # [8009c620]: the map's landmark instances (0x54 bytes each)
INSTANCES=128
PLACE=0x80084580             # the set-up's landmark instance init (filled here from the record's placements, see place())
VIEW,WINDOW,WINDOW_START=0x8009c808,0x8009bbb4,0x80097bc0
# The kernel heap (80031bdc allocate a0 bytes, 800320e8 release): the sandbox has no initialised heap, so allocations are
# served from a cleared arena in order (a task's buffers are its own; their addresses are not compared).
# The map's effect emitters: [8009bcc0] points at the record metadata's section +0x18 (0x200 emitters of 0x54 bytes,
# 800769b4..800769d0 / 800735c8..800735e4); [8009bdf4] at the 0x100 particles of 0x4c bytes 80088f64 allocates. Every set-up
# calls 80088f64 (cleared emitter words, particles allocated) and 8008901c (the two packet buffers [8009be1c] / [8009be20] of
# 0x100 POLY_FT4, 80089028..80089100), which run as retail code here; the draw tasks' 80089748 (spawn and move) and 80089c78
# (the draw) run too. The emitter calls 80089160 / 800894c8 / 80089514 are logged and then run.
EMITTERS,PARTICLES,EFFECTS_INIT,PACKETS_INIT=0x8009bcc0,0x8009bdf4,0x80088f64,0x8008901c
# The draw buffers 8009bc40 / 8009bcb8 ([8009be3c] alternates between them each frame): +0x70 their ordering tables. The
# sandbox gives each a table of 0x100 slots (the draw's slots are SZ3 >> 4 < 0xc0).
ORDERING_TABLES=(0x801cc000,0x801cc400)
# GTE state the map program sets outside the routines run here: H = 0x100 (SetGeomScreen 8004a14c with 0x100,
# 80072bc8..80072bd8, also stored at 8009bcdc), the offset x 0xa0 and y [8009be0c] (SetGeomOffset 8004a12c, 8007199c).
PROJECTION,OFFSET_X,CENTRE_Y=0x100,0xa0,0x8009be0c
DRAW,DRAWN=0x80089c78,0x8008a224
# Kernel helpers without hardware access the task routines reach, which run as retail code even where a set-up's own call to
# them is stubbed: memcpy 8003f968 (the packet writers copy the first buffer into the second), GetTPage 80043a1c, GetClut
# 80043a58.
PURE={0x8003f968,0x80043a1c,0x80043a58}
EMITTER_CALLS=(0x80089160,0x800894c8,0x80089514)
ALLOCATE_HEAP,RELEASE_HEAP,ARENA,ARENA_END=0x80031bdc,0x800320e8,0x801d4000,0x801f0000


def s16(value):return value-0x10000 if value&0x8000 else value


def split(value):
    """BattlingMath.Split: sign-and-magnitude parts above and below bit 15."""
    if value>=0:return s16(value>>15&0xffff),value&0x7fff
    magnitude=-value;return s16(-(magnitude>>15)&0xffff),-(magnitude&0x7fff)


def wrap(value):
    value&=0xffffffff
    return value-0x100000000 if value&0x80000000 else value


def trunc_shift(value):
    """The coprocessor's 44-bit MAC shifted right by 12 (arithmetic)."""
    return value>>12


def _unr():
    return [max(0,(0x40000//(index+0x100)+1)//2-0x101) for index in range(0x101)]
UNR=_unr()


class Gte:
    """The coprocessor instructions of the particles' draw 80089c78 (the hardware's arithmetic): the routine's control and
    data loads (ctc2 of the rotation and translation, lwc2 of the vectors) are replaced by nops and each command reads its
    operands from the memory those loads read: MVMVA 4a486012 (sf=1, rotation x V0, no translation) at 80089fa4 with the
    view copy 1f800028 and the vector 1f800020; RTPT 4a280030 at 8008a04c and RTPS 4a180001 at 8008a09c with the matrix
    1f800048 (rotation +0, translation +0x14) and the corners 1f800000 / +8 / +0x10 and +0x18. cfc2 $31 (FLAG) writes t4;
    each swc2 stores its register (MAC1..3 25..27, SXY0..2 12..14, SZ3 19) at its base register plus offset. RTPS: MAC =
    (TR << 12 + R.V) >> 12, IR1/IR2 saturated to s16, SZ3 clamped to 0..0xffff, the unsigned Newton-Raphson division
    (table UNR) of H by SZ3 (0x1ffff with the overflow flag when H >= 2 SZ3), SX/SY clamped to -0x400..0x3ff; FLAG bit 31
    summarises bits 30..23 and 18..13 (the depth cue MAC0/IR0 is not computed)."""
    COMMANDS={0x80089fa4:'mvmva',0x8008a04c:'rtpt',0x8008a09c:'rtps'}
    FLAG_READS=(0x8008a054,0x8008a0a0)

    def __init__(self,box,cpu):
        self.box=box;self.cpu=cpu;self.mac=[0,0,0];self.sxy=[(0,0)]*3;self.sz=0;self.flag=0
        program=box.program
        for pc in range(DRAW,0x8008a2c8,4):
            word=struct.unpack_from('<I',program,pc-0x8006faf0)[0];op=word>>26
            if op in(0x12,0x32,0x3a):
                box.write(pc,bytes(4))
                if op==0x12 and word>>21&0x1f==6:continue          # ctc2
                if op==0x32:continue                                 # lwc2
                cpu.hook_add(UC_HOOK_CODE,self.step,begin=pc,end=pc,user_data=word)

    def half(self,address,count):return struct.unpack('<%dh'%count,self.box.read(address,2*count))

    def project(self,rotation,translation,vector):
        flag=0;mac=[]
        for row in range(3):
            total=translation[row]*0x1000+sum(rotation[row*3+k]*vector[k] for k in range(3))
            if total>=1<<43:flag|=1<<(30-row)
            elif total<-(1<<43):flag|=1<<(27-row)
            mac.append(wrap(total>>12))
        if not -0x8000<=mac[0]<=0x7fff:flag|=1<<24
        if not -0x8000<=mac[1]<=0x7fff:flag|=1<<23
        ir1=max(-0x8000,min(0x7fff,mac[0]));ir2=max(-0x8000,min(0x7fff,mac[1]))
        if not 0<=mac[2]<=0xffff:flag|=1<<18
        sz=max(0,min(0xffff,mac[2]))
        if PROJECTION<sz*2:
            shift=0
            while shift<16 and not (sz<<shift)&0x8000:shift+=1
            numerator=PROJECTION<<shift;divisor=sz<<shift
            u=UNR[(divisor-0x7fc0)>>7]+0x101
            divisor=(0x2000080-divisor*u)>>8;divisor=(0x80+divisor*u)>>8
            n=min(0x1ffff,(numerator*divisor+0x8000)>>16)
        else:n=0x1ffff;flag|=1<<17
        offset_y=self.box.word(CENTRE_Y)
        x=(n*ir1+(OFFSET_X<<16))>>16;y=(n*ir2+(offset_y<<16))>>16
        if not -0x400<=x<=0x3ff:flag|=1<<14
        if not -0x400<=y<=0x3ff:flag|=1<<13
        return (max(-0x400,min(0x3ff,x)),max(-0x400,min(0x3ff,y))),sz,flag

    def step(self,cpu,address,size,word):
        op=word>>26
        if op==0x12 and address in self.COMMANDS:
            kind=self.COMMANDS[address]
            if kind=='mvmva':
                r=self.half(SCRATCH_PAD+0x28,9);v=self.half(SCRATCH_PAD+0x20,3)
                self.mac=[wrap(sum(r[row*3+k]*v[k] for k in range(3))>>12) for row in range(3)];return
            r=self.half(SCRATCH_PAD+0x48,9);t=struct.unpack('<3i',self.box.read(SCRATCH_PAD+0x5c,12))
            corners=[0,8,0x10] if kind=='rtpt' else [0x18]
            self.flag=0
            for at in corners:
                point,self.sz,flag=self.project(r,t,self.half(SCRATCH_PAD+at,3));self.flag|=flag
                self.sxy=self.sxy[1:]+[point]
            if self.flag&0x7f87e000:self.flag|=0x80000000
            return
        if op==0x12:                                                 # cfc2 $31 -> t4
            cpu.reg_write(UC_MIPS_REG_T4,self.flag);return
        rt=word>>16&0x1f;base=word>>21&0x1f;offset=word&0xffff;offset-=0x10000 if offset&0x8000 else 0
        target=(cpu.reg_read(UC_MIPS_REG_ZERO+base)+offset)&0xffffffff
        if 25<=rt<=27:value=self.mac[rt-25]
        elif 12<=rt<=14:x,y=self.sxy[rt-12];value=(x&0xffff)|(y&0xffff)<<16
        elif rt==19:value=self.sz
        else:raise AssertionError(f'swc2 of GTE register {rt} at {address:#x} is not emulated.')
        self.box.word(target,value)


class Cutscene:
    def __init__(self,box):
        self.box=box;self.cpu=box.cpu;self.program=box.program
        self.cpu.mem_map(SCRATCH_PAD,0x1000)
        self.cpu.hook_add(UC_HOOK_CODE,self.gte,begin=min(GTE),end=max(GTE))
        for address in LOGGED:self.cpu.hook_add(UC_HOOK_CODE,self.gte,begin=address,end=address)
        for address in (ALLOCATE_HEAP,RELEASE_HEAP):self.cpu.hook_add(UC_HOOK_CODE,self.heap,begin=address,end=address)
        self.arena=ARENA;self.memory=None;self.written=set()
        self.saved={};self.log=[];self.setup_stubs=set()
        self.gte=Gte(box,self.cpu);self.drawn=[]
        self.cpu.hook_add(UC_HOOK_CODE,self.packet,begin=DRAWN,end=DRAWN)
        box.word(0x8009bc40+0x70,ORDERING_TABLES[0]);box.word(0x8009bcb8+0x70,ORDERING_TABLES[1])
        # [8009c620]: the landmark instances (a cleared block; place() fills one per placement).
        box.word(0x8009c620,LANDMARKS);box.write(LANDMARKS,bytes(0x54*INSTANCES));self.count=0

    def packet(self,cpu,address,size,data):
        """8008a224: a packet the draw is about to link: its particle (s0 - 6), the packet (s3) and SZ3 (1f8000b0)."""
        particles=self.box.word(PARTICLES)&0xffffffff
        self.drawn.append(((cpu.reg_read(UC_MIPS_REG_S0)-6-particles)//0x4c,cpu.reg_read(UC_MIPS_REG_S3),self.box.word(SCRATCH_PAD+0xb0)))

    def packets(self):
        """The packets the draw linked this frame, in particle order, as the digest the C# draw exports (WorldMapParticleDraw
        .Digest): words {index, SZ3, x0, y0 .. x3, y3, r, g, b, draw word, uv0..uv3}, and their count."""
        import hashlib
        rows=[]
        for index,at,depth in self.drawn:
            prim=self.box.read(at,0x28)
            xy=[value for o in (8,0x10,0x18,0x20) for value in struct.unpack_from('<2h',prim,o)]
            uv=[struct.unpack_from('<H',prim,o)[0] for o in (0xc,0x14,0x1c,0x24)]
            rows+= [index,depth,*xy,prim[4],prim[5],prim[6],struct.unpack_from('<H',prim,0x16)[0],*uv]
        self.drawn=[]
        return [hashlib.sha1(struct.pack('<%di'%len(rows),*rows)).hexdigest()[:16],len(rows)//18]

    def code(self,address):return struct.unpack_from('<I',self.program,address-0x8006faf0)[0]

    def mode(self,mode):return struct.unpack_from('<3I',self.program,MODES+mode*12-0x8006faf0)

    def calls(self,start):
        """The jal targets of the routine at start, up to its single jr $ra."""
        targets=[];pc=start
        while True:
            word=self.code(pc)
            if word>>26==3:targets.append((pc&0xf0000000)|(word&0x3ffffff)<<2)
            if word==0x03e00008:return targets,pc+8
            pc+=4

    def stub(self,address):
        if address not in self.saved:self.saved[address]=self.box.read(address,8)
        self.box.write(address,struct.pack('<2I',0x03e00008,0x00001021))   # jr $ra / move $v0, $zero
        self.cpu.ctl_remove_cache(address,address+8)

    def restore(self):
        # Unicorn keeps translated blocks across memory writes: each restored entry drops its cached (stubbed) block, or a
        # routine the set-up stubbed would keep running as a stub in the frames.
        for address,data in self.saved.items():self.box.write(address,data);self.cpu.ctl_remove_cache(address,address+len(data))
        self.saved.clear()

    def heap(self,cpu,address,size,data):
        value=0
        if address==ALLOCATE_HEAP:
            size_=cpu.reg_read(UC_MIPS_REG_A0);value=self.arena;self.arena=(self.arena+size_+7)&~7
            if self.arena>ARENA_END:raise AssertionError(f'The sandbox heap arena is full ({size_:#x} bytes asked).')
            self.box.write(value,bytes(size_))
        cpu.reg_write(UC_MIPS_REG_V0,value);cpu.reg_write(UC_MIPS_REG_PC,cpu.reg_read(UC_MIPS_REG_RA))

    def gte(self,cpu,address,size,data):
        if address in LOGGED:
            a0,a1,a2=(cpu.reg_read(r) for r in (UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2))
            # Only the arguments each routine takes: start (sound), volume (sound, level), fade (sound, level, frames),
            # music (a0, a1), emitter (group, place x/y/z, a2).
            # The emitter's a2, when given, points at three halfwords (its direction angles): logged after the pointer.
            if address==0x80089160:self.log.append([address,a0,int(a1!=0),*(struct.unpack('<3h',self.box.read(a1,6)) if a1 else (0,0,0)),wrap(a2),*(struct.unpack('<3h',self.box.read(a2,6)) if a2 else ())])
            elif address in(0x80039e60,0x80039e18):self.log.append([address,a0&0xffff])
            elif address in(0x800721e4,0x80038428):self.log.append([address])
            elif address in(0x800894c8,0x80089514):self.log.append([address,a0])
            elif address==0x80037fd8:self.log.append([address,wrap(a1)])
            elif address in(0x8003a89c,0x80039a80):self.log.append([address,wrap(a1),wrap(a2)])
            elif address==0x8003a2e4:self.log.append([address,a0&0xffff,wrap(a1)])
            else:self.log.append([address,a0&0xffff,wrap(a1),wrap(a2)])
            if address in EMITTER_CALLS:return
            cpu.reg_write(UC_MIPS_REG_V0,0);cpu.reg_write(UC_MIPS_REG_PC,cpu.reg_read(UC_MIPS_REG_RA));return
        if address not in GTE:return
        a0,a1,a2=(cpu.reg_read(r) for r in (UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2))
        if address in(0x80048d7c,0x8004a480,0x8004a4d8,0x8004920c,0x80048c4c):
            self.gte_more(cpu,address,a0,a1,a2);cpu.reg_write(UC_MIPS_REG_PC,cpu.reg_read(UC_MIPS_REG_RA));return
        m=struct.unpack('<9h',self.box.read(a0,18))
        if address==0x8004947c:
            v=struct.unpack('<3i',self.box.read(a1,12));parts=[split(x) for x in v]
            out=[]
            for row in range(3):
                r=m[row*3:row*3+3]
                low=trunc_shift(sum(r[i]*parts[i][1] for i in range(3)))
                high=sum(r[i]*parts[i][0] for i in range(3))<<3
                out.append(wrap(low+high))
        else:
            v=struct.unpack('<3h',self.box.read(a1,6))
            out=[wrap(trunc_shift(sum(m[row*3+i]*v[i] for i in range(3)))) for row in range(3)]
        self.box.write(a2,struct.pack('<3i',*out))
        cpu.reg_write(UC_MIPS_REG_PC,cpu.reg_read(UC_MIPS_REG_RA))

    def place(self,disc,record):
        """80084580 over the record's placements (metadata section 3: count halfword, then 16-byte records {model, flags,
        x, y, z, rx, ry, rz}): per instance +0 = 0, +2 model, +4 flags, +8 x, +0xc y, +0x10 -z (800846bc..800846c8), +0x18
        rx, +0x1a ry, +0x1c rz, +0x20 RotMatrixYXZ of them (retail 8004a92c), +0x50 = 0; then instance +0x150 / 0x54 hidden
        (800847f0..800847f4). Model setup calls (8002cb54, 8002c8cc, 8003f968) do not touch these words."""
        box=self.box;metadata=RetailMap(disc,self.program,record).metadata
        start=struct.unpack_from('<i',metadata,4+3*4)[0];count=struct.unpack_from('<H',metadata,start)[0]
        if count>INSTANCES:raise AssertionError(f'Record {record} has {count} placements.')
        for index in range(count):
            model,flags,x,y,z,rx,ry,rz=struct.unpack_from('<2H6h',metadata,start+2+index*16);at=LANDMARKS+index*0x54
            box.write(at,struct.pack('<hHH2x3i4x3h',0,model,flags,x,y,-z,rx,ry,rz));box.word(at+0x50,0)
            box.call(0x8004a92c,at+0x18,at+0x20)
        box.half(LANDMARKS+0x150,1);self.count=count

    def packet_buffers(self):
        """Each instance's model (+0x40: a header whose +4 count is 2 here) and its two draw buffers' packet lists (+0x48 /
        +0x4c, 0x50 cleared bytes each), which the draw-only writers (8007a06c, 8007ebbc, 800816dc, 80083108, 800809ec,
        800831d8) fill; the model's own packets are not decoded, so the buffers start cleared."""
        box=self.box
        for index in range(self.count):
            at=LANDMARKS+index*0x54;header=self.allocate(8);packets=self.allocate(0xa0)
            box.write(header,struct.pack('<4xH2x',2));box.word(at+0x40,header);box.word(at+0x48,packets);box.word(at+0x4c,packets+0x50)

    def allocate(self,size):
        value=self.arena;self.arena=(self.arena+size+7)&~7;self.box.write(value,bytes(size));return value

    def packet_lists(self):
        """Both draw buffers' first two packets of every landmark instance (0xa0 bytes each, in instance order), hashed."""
        import hashlib
        data=b''.join(self.box.read(self.box.word(LANDMARKS+index*0x54+0x48)&0xffffffff,0xa0) for index in range(self.count))
        return hashlib.sha1(data).hexdigest()[:16]

    def gte_more(self,cpu,address,a0,a1,a2):
        """The coprocessor routines the cutscene tasks reach, from the instruction sequences of the kernel (exe.asm):
        VectorNormal 80048d7c (SQR lm=1 sf=0 on the low halves, LZCS of the sum, table 80056b94 read from kernel memory,
        GPF sf=0 then an arithmetic shift), OuterProduct12 8004a480 (OP sf=1), MulMatrix0 8004920c (MVMVA sf=1 per column, IR
        saturated to s16), SquareRoot0 80048c4c (LZCS, table 80056a00)."""
        box=self.box
        def lzc(value):
            value&=0xffffffff
            if value&0x80000000:value^=0xffffffff
            count=0
            while count<32 and not value&(0x80000000>>count):count+=1
            return count
        def table(base,mantissa):return struct.unpack('<h',box.read(base+(mantissa-64)*2,2))[0]
        def mantissa(value,even):return value<<(even-24) if even>=24 else value>>(24-even)
        if address==0x80048d7c:
            ir=[s16(v&0xffff) for v in struct.unpack('<3i',box.read(a0,12))]
            total=sum(v*v for v in ir)
            if total>0x7fffffff:raise AssertionError('VectorNormal: the add traps on overflow.')
            # A zero vector: every product with the table entry is 0, whatever entry the zero count indexes.
            if total==0:box.write(a1,bytes(12));return
            even=lzc(total)&~1;shift=(31-even)>>1
            factor=table(0x80056b94,mantissa(total,even))
            box.write(a1,struct.pack('<3i',*(wrap(factor*v)>>shift for v in ir)))
        elif address in(0x8004a480,0x8004a4d8):
            # OP with sf=1 (OuterProduct12) or sf=0 (OuterProduct0, 4b70000c): MAC1..3 stored (swc2 25..27), low 32 bits.
            shift=12 if address==0x8004a480 else 0
            d=[s16(v&0xffff) for v in struct.unpack('<3i',box.read(a0,12))];i=[s16(v&0xffff) for v in struct.unpack('<3i',box.read(a1,12))]
            box.write(a2,struct.pack('<3i',*(wrap((x)>>shift) for x in (d[1]*i[2]-d[2]*i[1],d[2]*i[0]-d[0]*i[2],d[0]*i[1]-d[1]*i[0]))))
        elif address==0x8004920c:
            m=struct.unpack('<9h',box.read(a0,18));n=struct.unpack('<9h',box.read(a1,18));out=[0]*9
            for column in range(3):
                for row in range(3):
                    value=sum(m[row*3+k]*n[k*3+column] for k in range(3))>>12
                    out[row*3+column]=max(-0x8000,min(0x7fff,value))
            box.write(a2,struct.pack('<9h',*out))
            cpu.reg_write(UC_MIPS_REG_V0,a2)
        else:
            value=a0&0xffffffff;count=lzc(value)
            if count==32:result=0
            else:
                even=count&~1;shift=(31-even)>>1
                if value&0x80000000:raise AssertionError('SquareRoot0 of a negative word.')
                result=((table(0x80056a00,mantissa(value,even))<<shift)&0xffffffff)>>12
            cpu.reg_write(UC_MIPS_REG_V0,result)

    def call(self,address):
        cpu=self.cpu;cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,RETURN)
        try:cpu.emu_start(address,RETURN,count=5000000)
        except Exception as error:raise AssertionError(f'Retail routine {address:#x} stopped at {cpu.reg_read(UC_MIPS_REG_PC):#x} (ra {cpu.reg_read(UC_MIPS_REG_RA):#x}): {error}') from None
        if cpu.reg_read(UC_MIPS_REG_PC)!=RETURN:raise AssertionError(f'Retail routine {address:#x} did not return.')

    def setup(self,mode,state,disc):
        """The mode's set-up routine over the given campaign words; returns the registered tasks."""
        init,setup,free=self.mode(mode)
        box=self.box;box.write(STATE,state)
        targets,_=self.calls(setup)
        # 80097bc0 (the terrain window's start, called with the focus) runs as retail code; its own calls are stubbed.
        if PLACE not in targets:raise AssertionError(f'Set-up {setup:x} does not place the landmarks (80084580).')
        # The routines the set-up's calls are stubbed by stay stubbed in the frames (sound, CD, GPU, VSync, loaders), except
        # the pure kernel helpers the draw-only packet writers use (PURE).
        self.setup_stubs=set(targets)-{REGISTER,ALLOCATE,WINDOW_START,EFFECTS_INIT,PACKETS_INIT,*EMITTER_CALLS}
        for target in self.setup_stubs:self.stub(target)
        for target in self.calls(WINDOW_START)[0]:self.stub(target)
        # 8009766c: the list is fixed here and cleared by the retail clear 800976c8.
        if ALLOCATE in targets:
            self.saved.setdefault(ALLOCATE,box.read(ALLOCATE,8));box.write(ALLOCATE,struct.pack('<2I',0x08000000|(CLEAR>>2&0x3ffffff),0))
        box.word(TASKS,LIST);box.write(LIST,bytes(0x2000))
        # 80073e30 (the minimap's packet build): whether the set-up reaches it (its body is stubbed like every other call).
        built=[];hook=self.cpu.hook_add(UC_HOOK_CODE,lambda *_:built.append(1),begin=MINIMAP_BUILD,end=MINIMAP_BUILD)
        self.log=[];self.call(setup);self.restore();calls=self.log;self.log=[];self.cpu.hook_del(hook)
        # 80097bc0 (the window start, retail code here) clears the chunk table 8009c184..8009c580; the chunk loader it calls
        # (stubbed) fills it again around the window before a frame reads the terrain: the whole record's table is put back.
        box.write(CHUNK_TABLE,struct.pack('<256I',*(TERRAIN+index*2048 for index in range(256))))
        # 80071b9c: a cutscene mode loads map record mode + 1.
        self.place(disc,mode+1);self.packet_buffers()
        tasks=[]
        for slot in range(64):
            record=box.read(LIST+slot*0x80,0x80)
            if struct.unpack_from('<I',record,0x1c)[0]:tasks.append(struct.unpack_from('<2I',record,0x18))
        return dict(init=init,setup=setup,free=free,tasks=tasks,calls=calls,minimap_built=int(bool(built)))

    def effects(self):
        """The emitters and particles as two digests (SHA-1 of the retail bytes, first 16 hex digits) and the live particle
        count. An emitter without flag 0x10 (+0x4f) has its +4 word masked: 80089c1c stores whatever the last limited emitter
        (or the caller) left in s5/fp there, and nothing reads it; +0x1a (the caller's fourth place halfword 80089160 copies)
        is masked too."""
        import hashlib
        box=self.box;table=box.word(EMITTERS)&0xffffffff;particles=box.word(PARTICLES)&0xffffffff
        if not table or not particles:return ['','',0]
        emitters=bytearray(box.read(table,0x200*0x54))
        for index in range(0x200):
            if not emitters[index*0x54+0x4f]&0x10:emitters[index*0x54+4:index*0x54+8]=bytes(4)
            emitters[index*0x54+0x1a:index*0x54+0x1c]=bytes(2)
        cloud=box.read(particles,0x100*0x4c)
        live=sum(1 for index in range(0x100) if struct.unpack_from('<h',cloud,index*0x4c+6)[0])
        return [hashlib.sha1(emitters).hexdigest()[:16],hashlib.sha1(cloud).hexdigest()[:16],live]

    def snapshot(self):
        box=self.box;slots=[]
        for slot in range(64):
            record=box.read(LIST+slot*0x80,0x80)
            if struct.unpack_from('<I',record,0x1c)[0]==0:break
            slots.append(record.hex())
        words=dict(
            angles=list(struct.unpack('<3h',box.read(ANGLES,6))),camera=list(struct.unpack('<8h',box.read(CAMERA,16))),
            up=list(struct.unpack('<3i',box.read(CAMERA+0x10,12))),focus=list(struct.unpack('<3i',box.read(FOCUS,12))),
            target=list(struct.unpack('<3i',box.read(TARGET,12))),position=list(struct.unpack('<3i',box.read(POSITION,12))),distance=box.word(DISTANCE),fade_step=box.word(FADE_STEP),
            fade_colour=box.word(FADE_COLOUR),fading=box.word(FADING),hook=box.word(HOOK)&0xffffffff,clock=box.word(CLOCK),
            enabled=box.word(ENABLED),exit_code=box.word(EXIT_CODE),seed=box.word(SEED)&0xffffffff,
            view=list(struct.unpack('<9h',box.read(VIEW,18)))+list(struct.unpack('<3i',box.read(VIEW+0x14,12))),
            window=list(struct.unpack('<3i',box.read(WINDOW,12))),centre=box.half(0x8009be0c))
        # Each landmark instance: +0x20 its rotation, +8 its place (x, y, z), +0x50 the instance it hangs from (index or -1).
        instances=[]
        for index in range(self.count):
            record=box.read(LANDMARKS+index*0x54,0x54);parent=struct.unpack_from('<I',record,0x50)[0]
            instances.append(list(struct.unpack_from('<9h',record,0x20))+list(struct.unpack_from('<3i',record,8))+[(parent-LANDMARKS)//0x54 if parent else -1,struct.unpack_from('<h',record,0)[0]])
        words['instances']=instances
        # [8009d148]: the streak lengths a task allocates on the heap (0xc0 halfwords), when it has.
        lengths=box.word(0x8009d148)&0xffffffff
        words['lengths']=list(struct.unpack('<192H',box.read(lengths,384))) if lengths else []
        words['calls']=self.log;self.log=[]
        words['effects']=self.effects()
        words['draw']=self.packets()
        if getattr(self,'cloud_draw',None):words['clouds']=self.cloud_quads()
        words['packets']=self.packet_lists()
        return slots,words

    def audit(self):
        """--audit: after each frame, the words that changed outside what the snapshot compares (the task list, the landmark
        instances, the shared words, the stack, the scratch pad, the heap arena), so a conversion knows the state it leaves
        out. Pages are compared whole, then word by word where they differ."""
        compared=[(LIST,LIST+0x2000),(LANDMARKS,LANDMARKS+0x54*INSTANCES),(0x801f0000,0x80200000),(ARENA,ARENA_END)]
        compared+=[(a,a+n) for a,n in ((ANGLES,6),(CAMERA,0x1c),(FOCUS,12),(TARGET,16),(POSITION,12),(DISTANCE,4),(FADE_STEP,4),(FADE_COLOUR,4),(FADING,4),(HOOK,4),(CLOCK,4),(ENABLED,4),(EXIT_CODE,4),(VIEW,0x20),(WINDOW,12),(0x8005a1fc,4),(0x8009be3c,4),(0x8009d7f0,4),(HELD,2),(PRESSED,2))]
        memory=bytes(self.cpu.mem_read(0,0x200000))
        if self.memory is not None:
            for page in range(0,0x200000,0x1000):
                if memory[page:page+0x1000]==self.memory[page:page+0x1000]:continue
                for at in range(page,page+0x1000,4):
                    address=0x80000000|at
                    if memory[at:at+4]!=self.memory[at:at+4] and not any(a<=address<b for a,b in compared):self.written.add(address)
        self.memory=memory

    def enable_clouds(self):
        """The clouds as retail runs them in a cutscene whose set-up calls 800863e0 / 800865a0 (stubbed with every other set-up
        call): both run here right after the set-up (they draw from the kernel generator only, so the draws land where the
        set-up would have made them), and the draw 80086798 runs live each frame with its coprocessor instructions computed
        by validate_worldmap_clouds.CloudGte, the depth cue SetFogNearFar(0x800 or 0xb00 when the record's exit code 8009d7cc is
        2, 0xe80, H) as the set-up's 80072bb0 leaves it. Each frame's linked cloud quads go to words['clouds']."""
        from tests.validate_worldmap_clouds import CloudGte,fog,INIT,TEMPLATES,DRAW,DRAW_END,LINKS
        box=self.box;self.call(INIT);self.call(TEMPLATES)
        self.cloud_gte=gte=CloudGte();gte.h=PROJECTION;gte.ofx=OFFSET_X<<16
        gte.dqa,gte.dqb=fog(0xb00 if box.word(EXIT_CODE)==2 else 0x800,0xe80,PROJECTION)
        for pc in range(DRAW,DRAW_END,4):
            word=self.code(pc);op=word>>26
            if op in (0x12,0x32,0x3a):box.write(pc,bytes(4));self.cpu.hook_add(UC_HOOK_CODE,self.cloud_coprocessor,begin=pc,end=pc,user_data=word)
        self.cpu.ctl_remove_cache(DRAW,DRAW_END)
        self.cpu.hook_add(UC_HOOK_CODE,self.cloud_start,begin=DRAW,end=DRAW)
        for pc in LINKS:self.cpu.hook_add(UC_HOOK_CODE,self.cloud_link,begin=pc,end=pc)
        self.cloud_draw=DRAW;self.cloud_links=[]

    def cloud_start(self,cpu,address,size,data):
        # The GTE offset y the draw projects with: the screen offset 8009be0c the frame's SetGeomOffset set.
        self.cloud_gte.ofy=struct.unpack('<h',self.box.read(CENTRE_Y,2))[0]<<16

    def cloud_coprocessor(self,cpu,address,size,word):
        from unicorn.mips_const import UC_MIPS_REG_0
        gte=self.cloud_gte;operation=word>>26;target=UC_MIPS_REG_0+(word>>16&31);register=word>>11&31
        if operation==0x12:
            kind=word>>21&31
            if word&1<<25:gte.command(word)
            elif kind==0:cpu.reg_write(target,gte.read_data(register)&0xffffffff)
            elif kind==2:cpu.reg_write(target,gte.read_control(register)&0xffffffff)
            elif kind==4:gte.write_data(register,cpu.reg_read(target))
            elif kind==6:gte.write_control(register,cpu.reg_read(target))
            else:raise NotImplementedError(f'COP2 {word:#x}')
        else:
            memory=(cpu.reg_read(UC_MIPS_REG_0+(word>>21&31))+((word&0xffff)^0x8000)-0x8000)&0xffffffff
            if operation==0x32:gte.write_data(word>>16&31,struct.unpack('<I',self.box.read(memory,4))[0])
            else:self.box.write(memory,struct.pack('<I',gte.read_data(word>>16&31)&0xffffffff))

    def cloud_link(self,cpu,address,size,data):
        from unicorn.mips_const import UC_MIPS_REG_T3
        self.cloud_links.append((cpu.reg_read(UC_MIPS_REG_T3),self.box.word(SCRATCH_PAD+0x2d8)))

    def cloud_quads(self):
        """The cloud quads 80086798 linked this frame, in link order: depth, corners, colour, code, draw word, CLUT, texels."""
        rows=[]
        for at,depth in self.cloud_links:
            prim=self.box.read(at,0x28)
            rows.append([depth,*(v for o in (8,0x10,0x18,0x20) for v in struct.unpack_from('<2h',prim,o)),prim[4],prim[5],prim[6],prim[7],
                         struct.unpack_from('<H',prim,0x16)[0],struct.unpack_from('<H',prim,0xe)[0],*(struct.unpack_from('<H',prim,o)[0] for o in (0xc,0x14,0x1c,0x24))])
        self.cloud_links=[];return rows

    def frame(self,held,pressed):
        box=self.box
        box.half(HELD,held);box.half(PRESSED,pressed)
        # 80071430..80071464: each frame swaps the draw buffer and its index.
        buffer=box.word(0x8009be3c)&0xffffffff;box.word(0x8009be3c,0x8009bc40+0x78 if buffer==0x8009bc40 else 0x8009bc40);box.word(0x8009d7f0,box.word(0x8009d7f0)==0)
        targets=set()
        for slot in range(64):
            record=box.read(LIST+slot*0x80,0x80)
            update=struct.unpack_from('<I',record,0x1c)[0]
            if update:
                for routine in struct.unpack_from('<2I',record,0x18):targets|=set(self.reach(routine))
        for target in ((targets&set(STUBS))|(self.setup_stubs-PURE))-set(LOGGED)-{getattr(self,'cloud_draw',None)}:self.stub(target)
        self.call(RUN);self.restore()

    def reach(self,routine,seen=None):
        """Every routine a task routine calls, transitively, stopping at the stubbed draw calls."""
        seen=seen if seen is not None else set()
        if routine in seen:return seen
        seen.add(routine)
        if routine in STUBS or routine in GTE or routine in LOGGED or not 0x8006faf0<=routine<0x8009bbb0:return seen
        for target in self.calls(routine)[0]:self.reach(target,seen)
        return seen

    def leave(self,free):
        targets,_=self.calls(free)
        for target in set(targets):self.stub(target)
        self.call(free);self.restore()
        field,heading,_,entry=struct.unpack('<4h',self.box.read(DESTINATION,8))
        return dict(field=field,heading=heading&0xffff,entry=entry,keep=self.box.word(KEEP))


# Pad words in the frame loop's layout (800712d0 copies the kernel's held and pressed halfwords): bit 0x1000 up,
# 0x4000 down, 0x8000 left, 0x2000 right, 0x4 L1, 0x8 R1, 0x40 cross.
SCRIPTS={
    'look':[(0,0)]*12+[(0x1000,0)]*40+[(0x8000,0)]*50+[(0x4000,0)]*90+[(0x2000,0)]*30+[(0x8,0)]*20+[(0x4,0)]*25+[(0x1000|0x2000,0)]*30+[(0,0)]*20+[(0x40,0x40)],
    'still':[(0,0)]*80+[(0x40,0x40)],
}


LIMIT=4000
# The kernel generator's seed word 8005a1fc (8003fa38) at the mode's start, per pad script: the C# owner draws from the
# campaign's one generator (XenoWorld.NextRandom) started at the same seed.
SEEDS={'look':0x2545f491,'still':0x1b873593}
# The arrival's position word 8009d3d4 (+0x231e, stored by the entry 80070fd8, which the oracle does not run), per pad script:
# set-ups, tasks and free routines that index a table by it see both values.
ARRIVALS={'look':0,'still':1}
ARRIVAL=0x8009d3d4


def run(disc,mode,script,progress,audit=False):
    box=Sandbox(disc);cut=Cutscene(box)
    # 80071ef0 (the mode's init) loads the record's metadata and terrain (record mode + 1, 80071b9c): the chunk table
    # 8009c184 and width 8009d160 the terrain routines read (80093660, 80093a5c).
    retail=RetailMap(disc,box.program,mode+1);box.load_map(retail)
    box.word(EMITTERS,0x80180000+struct.unpack_from('<I',retail.metadata,0x18)[0])
    box.word(SEED,SEEDS[script]);box.word(ARRIVAL,ARRIVALS[script])
    # Campaign words: story progress (field variable word 0, 0x8006ef64 = 0x80070000 - 0x109c); the rest zero, so the
    # minimap shows (+0x1842 = 0).
    state=bytearray(0x2400)
    struct.pack_into('<h',state,0x8006ef64-STATE,progress)
    # 80070ff4: the entry selects the map record (80071b9c: its files and the exit code 8009d7cc) before the loop.
    box.call(0x80071b9c,mode,progress)
    plan=cut.setup(mode,bytes(state),disc)
    # 800863e0 / 800865a0: a set-up that makes the clouds gets them made here, and its draw task draws them live.
    if 0x800863e0 in cut.calls(plan['setup'])[0] and CLOUDS:cut.enable_clouds()
    # 80097bc0 (run in the set-up) clears the chunk table 8009c184..8009c580 (80097c1c..80097c34) and the terrain window keep
    # 800980d4 (stubbed: its CD requests) would load the chunks around the window into it; every chunk stays resident here.
    box.write(0x8009c184,struct.pack('<256I',*(0x80100000+index*2048 for index in range(256))))
    # 800712d0..80071308: the frame loop starts with the draw buffer 8009bc40, buffer index 1 and the loop enabled.
    box.word(0x8009be3c,0x8009bc40);box.word(0x8009d7f0,1);box.word(ENABLED,1)
    if audit:cut.audit()
    frames=[];script_pads=SCRIPTS[script]
    # After the script the pad rests until the mode's own tasks end the loop (modes that run a fixed flight).
    for frame in range(LIMIT):
        held,pressed=script_pads[frame] if frame<len(script_pads) else (0,0)
        cut.frame(held,pressed)
        if audit:cut.audit()
        slots,words=cut.snapshot();frames.append(dict(held=held,pressed=pressed,slots=slots,words=words))
        if words['enabled']==0:break
    if audit:
        # Contiguous written ranges with the routines (task code addresses) that wrote them.
        ranges=[]
        for address in sorted(cut.written):
            if ranges and address<=ranges[-1][1]+4:ranges[-1][1]=address
            else:ranges.append([address,address])
        for start,end in ranges:print(f'XENO_WORLDMAP_CUTSCENE_AUDIT mode={mode} {start:08x}..{end+3:08x}',flush=True)
    exit_=cut.leave(plan['free'])
    return dict(mode=mode,script=script,seed=SEEDS[script],arrival=ARRIVALS[script],setup=plan['setup'],free=plan['free'],tasks=[[a,b] for a,b in plan['tasks']],calls=plan['calls'],frames=frames,exit=exit_)


PLAYABLE_SEED=0x6b8b4567
# 8009d55c: the place the camera follows (four words) and 8009d52c the followed heading (the player task's 8008a414..8008a448).
FOLLOWED,FOLLOWED_HEADING=0x8009d55c,0x8009d52c
# The held pad per frame of the playable walk (else 0): L1 (0x4) and R1 (0x8) turn the world camera by 0x200, L1+R1 (3).
PADS={60:0x4,61:0x4,200:0x8,330:0xc,331:0xc,332:0xc,450:0x8}
MOVER=0x801cd000               # a task record for 8008c1dc (+0x28..+0x30 the place, +0x5c the heading)


# The map's return from a battle (validate_worldmap_cutscenes.playable(battle=n)): the module runner 80019acc clears the map
# module's bss (record 8001808c + 3 * 16 {entry 80070cfc, 8009bbb0, 8009d80c, clear 1}; the jal 80019560 at 80019b64), then the
# entry's set-up runs with 8009c894 = 1 (80070f78).
MODULES,SAVE,RESTORE,BSS_CLEAR=0x8001808c,0x80075460,0x8007565c,0x80019560
# The words of the battle return the C# owners hold (WorldMapEncounters.ReturnFromBattle), exported after the set-up.
RETURN_WORDS={'toggle_held':0x8009c7e8,'toggle_request':0x8009bd34,'toggle_both':0x8009cec0,'due':0x8009d80c,'count':0x8009bd04,
              'form':0x8009d144,'fade_colour':0x8009cca4,'fade_step':0x8009d3cc,'fading':0x8009c178,'clock':CLOCK,'phase':0x8009c618,'centre':CENTRE_Y,
              'shown':0x8009bd24,'message':0x8009ce68}


def battle_return(box,cut,retail,progress):
    """The map leaves for a battle and comes back, as retail code where the sandbox holds the state: the battle exit's save
    80075460 (the task list [8009be24] and the saved words into 8005a4e4..); the module runner's clear 80019560 over the module
    record's range (8009bbb4..8009d80c, every word); then the entry and the playable set-up 80072238 in their order with
    8009c894 = 1. Run as retail code: 80071b9c (80070ff4, the record words for mode 1 and the progress), the set-up's constant
    stores 800722c4..80072374 (the base matrix copy, the fader words, 8009d804, the L2+R2 words 8009cec0 / 8009c7e8 / 8009bd34,
    8009d144, 8009c178, the frame hook), the restore 8007565c (80072424), 80088f64 (800724a8), 80097cb8(8009be28) (80072548,
    its chunk loads and sea draw stubbed), 8007290c..8007293c and 8008901c (80072944). Put back as the set-up's own writers
    put them (the sandbox does not run those loaders): the record's files (80071ef0 at 80072298 reads them again: chunk
    table 8009c184, metadata, exit groups, regions; [8009bcc0] = metadata + 0x18 by 800735e4), H 8009bcdc = 0x100 (80072bd0),
    the task list [8009be24] (8009766c at 800722bc, cleared by 800976c8), the travel mode 8009be10 = 1 (80075e70 in 80075d4c,
    on foot), the draw buffers 8009be3c / 8009d7f0 (the frame loop 80071300). Not run: the sound, CD, GPU and the party / Gear
    tasks' 80075d4c (no party task here); the resume registrations (80072784..80072908) register no routine in slots 9 and 10,
    which keep their restored records. Returns the exported words after the set-up and every nonzero word of the range."""
    # The player holds L2+R2 as the battle starts: the movers' pad read 80090a18 (retail code) leaves 8009c7e8 = 1.
    box.half(HELD,3);box.call(0x80090a18);left=box.word(0x8009c7e8);box.half(HELD,0)
    box.call(SAVE)
    record=MODULES+3*16;entry,start,end,clears=(box.word(record+o)&0xffffffff for o in (0,4,8,12))
    assert (entry,start,end,clears)==(0x80070cfc,0x8009bbb0,0x8009d80c,1) and box.word(0x80019b64)&0xffffffff==0x0c006558,('Unverified map module record',hex(entry),hex(start),hex(end),clears)
    box.call(BSS_CLEAR,start,end)
    assert all(b==0 for b in box.read(start+4,end+4-(start+4))),'80019560 left words in the range'
    box.call(0x80071b9c,1,progress)
    box.load_map(retail);box.word(EMITTERS,0x80180000+struct.unpack_from('<I',retail.metadata,0x18)[0])
    box.write(0x8009c184,struct.pack('<256I',*(0x80100000+index*2048 for index in range(256))))
    box.word(0x8009bcdc,PROJECTION);box.word(TASKS,LIST);cut.call(CLEAR)
    box.cpu.emu_start(0x800722c4,0x80072378,count=10000)
    box.word(0x8009c894,1);cut.call(RESTORE)
    box.word(0x8009be10,1)
    cut.call(EFFECTS_INIT)
    for target in cut.calls(0x80097cb8)[0]:cut.stub(target)
    cut.cpu.reg_write(UC_MIPS_REG_A0,TARGET);cut.call(0x80097cb8);cut.restore()
    box.write(0x8009c184,struct.pack('<256I',*(0x80100000+index*2048 for index in range(256))))
    box.cpu.emu_start(0x8007290c,0x8007293c,count=100000)
    cut.call(PACKETS_INIT)
    box.word(0x8009be3c,0x8009bc40);box.word(0x8009d7f0,1)
    words={name:box.word(address) for name,address in RETURN_WORDS.items()}
    words.update(angles=list(struct.unpack('<3h',box.read(ANGLES,6))),camera=list(struct.unpack('<8h',box.read(CAMERA,16))),up=list(struct.unpack('<3i',box.read(CAMERA+0x10,12))),
        view=list(struct.unpack('<9h',box.read(VIEW,18)))+list(struct.unpack('<3i',box.read(VIEW+0x14,12))),target=list(struct.unpack('<4i',box.read(TARGET,16))),
        window=list(struct.unpack('<3i',box.read(WINDOW,12))),distance=box.word(DISTANCE),effects=cut.effects())
    nonzero=[[start+4+at,struct.unpack_from('<I',box.read(start+4,end+4-(start+4)),at)[0]] for at in range(0,end-start,4)]
    return dict(words=words,left_toggle_held=left,nonzero=[[a,v] for a,v in nonzero if v])


def playable(disc,progress,start=None,frames=600,battle=None):
    """The playable map's effects (--export-playable): the record mode 1 selects for the progress (80071b9c, which writes its
    index, the configuration, to 8009c610); 80088f64 and 8008901c as the set-up runs them; the set-up's own instructions
    8007290c..80072938 (group 0xe started when 8009c610 is 0); then per frame the party task's trail (8008a8a8..8008a930: a
    frame whose place moved runs 8008c1dc(0x2f, task, 1f800000), a still frame 800894c8(0x2f)) for a party walking in x and
    z over the map (its height the ground 80093978 under the place, as the mover 80095414 stands it), the camera tasks of
    slots 9 (init 80091430, update 800914d0) and 10 (80091b54, 80091c18) following the party's place 8009d55c with the held
    pad 8009cd4c (L1 / R1 frames in PADS), and the draw task's 80097440 (form 0), 80089748 and 80089c78. Each frame exports
    the held pad, the view 8009c808, target 8009be28, angles 8009bd38, camera record 8009bd40, distance 8009d3f0 and both
    camera slots' words, the centre y, the place and heading, the emitter and particle digests, the live count, the draw's
    packet digest and count and the seed word."""
    box=Sandbox(disc);cut=Cutscene(box)
    # 80071be0..80071bf8: entry 8009b57c + n * 8 for the band n (1-based), so the record table index (0x8009b584 + i * 8,
    # the C# configuration) is n - 1, which 8009c610 keeps.
    box.call(0x80071b9c,1,progress);record=box.word(0x8009c610)
    retail=RetailMap(disc,box.program,record);box.load_map(retail)
    box.word(EMITTERS,0x80180000+struct.unpack_from('<I',retail.metadata,0x18)[0]);box.word(SEED,PLAYABLE_SEED)
    box.write(0x8009c184,struct.pack('<256I',*(0x80100000+index*2048 for index in range(256))))
    cut.call(EFFECTS_INIT);cut.call(PACKETS_INIT)
    box.cpu.emu_start(0x8007290c,0x8007293c,count=100000)
    box.word(0x8009be3c,0x8009bc40);box.word(0x8009d7f0,1);box.half(CENTRE_Y,0x70)
    # 80072bc8..80072bd8: H 0x100 also kept at 8009bcdc (the camera's distance choice 80091ff8 reads it); travel mode 1 (foot).
    box.word(0x8009bcdc,PROJECTION);box.word(0x8009be10,1);box.word(TASKS,LIST);box.write(LIST,bytes(0x2000))
    # The walk, 6 units in x and 3 in z a frame, standing still every 50th frame: from the start given (a stretch that
    # enters and leaves terrain type 3, the trail's), else from the group 0xe emitter's first offset (record metadata) less
    # 0x300 in x.
    emitter=0x80180000+struct.unpack_from('<I',retail.metadata,0x18)[0]+0xe*8*0x54
    sx,sy,sz=struct.unpack('<3h',box.read(emitter+0x24,6))
    x,z=((sx-0x300)<<12,sz<<12) if start is None else (start[0]<<12,start[1]<<12);heading=0x400
    def follow(x,z):
        y=wrap(box.call(0x80093978,x,z));box.write(FOLLOWED,struct.pack('<4i',x,y,z,0));box.half(FOLLOWED_HEADING,heading);return y
    y=follow(x,z);camera_start=[x,y,z,0,heading]
    for slot,init in ((9,0x80091430),(10,0x80091b54)):box.call(init,slot)
    rows=[];last=None;returned=None
    for frame in range(frames):
        if frame==battle:returned=battle_return(box,cut,retail,progress)
        buffer=box.word(0x8009be3c)&0xffffffff;box.word(0x8009be3c,0x8009bc40+0x78 if buffer==0x8009bc40 else 0x8009bc40);box.word(0x8009d7f0,box.word(0x8009d7f0)==0)
        if frame%50!=49:x+=6<<12;z+=3<<12
        y=follow(x,z);held=PADS.get(frame,0);box.half(HELD,held)
        box.write(MOVER+0x28,struct.pack('<3i',x,y,z));box.word(MOVER+0x5c,heading)
        moving=last is not None and last!=(x,z);last=(x,z)
        if moving:
            box.cpu.reg_write(UC_MIPS_REG_A2,SCRATCH_PAD);box.call(0x8008c1dc,0x2f,MOVER)
        else:box.call(0x800894c8,0x2f)
        # Slots 9 and 10 after the party task, then the draw task (form 0: 8009d144 is 0).
        box.call(0x800914d0,9);box.call(0x80091c18,10)
        if box.word(0x8009d144):raise AssertionError('The playable draw left form 0.')
        cut.cpu.reg_write(UC_MIPS_REG_A0,CAMERA);cut.call(0x80097440)
        cut.call(0x80089748);cut.call(DRAW)
        view=list(struct.unpack('<9h',box.read(VIEW,18)))+list(struct.unpack('<3i',box.read(VIEW+0x14,12)))
        slots=[list(struct.unpack_from('<2h',box.read(LIST+slot*0x80+0x20,4)))+list(struct.unpack('<4i',box.read(LIST+slot*0x80+0x28,16)))+list(struct.unpack('<5i',box.read(LIST+slot*0x80+0x50,20)))+[wrap(box.word(LIST+slot*0x80+0x64)),wrap(box.word(LIST+slot*0x80+0x68))] for slot in (9,10)]
        target=list(struct.unpack('<4i',box.read(TARGET,16)))
        rows.append(dict(place=[x,y,z,heading],held=held,moving=int(moving),view=view,target=[target[0]>>12,target[2]>>12],target_words=target,
            angles=list(struct.unpack('<3h',box.read(ANGLES,6))),camera=list(struct.unpack('<8h',box.read(CAMERA,16))),distance=box.word(DISTANCE),slots=slots,centre=box.half(CENTRE_Y),effects=cut.effects(),draw=cut.packets(),seed=box.word(SEED)&0xffffffff,terrain=box.call(0x80093f18,MOVER+0x28)))
    case=dict(progress=progress,record=record,index=record,start=list(start or ()),seed=PLAYABLE_SEED,camera_start=camera_start,frames=rows)
    if battle is not None:case.update(battle_frame=battle,returned=returned)
    return case


def main():
    repository=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',type=Path,nargs='?',default=repository/'disc1.bin')
    parser.add_argument('--modes',default='8,11')
    parser.add_argument('--export-cases',type=Path)
    parser.add_argument('--export-setups',type=Path)
    parser.add_argument('--export-surface',type=Path,help='80093a5c at random points of the cutscene records (sea surface contract)')
    parser.add_argument('--export-playable',type=Path,help="the playable map's effects and draw (records 1 and 2)")
    parser.add_argument('--audit',action='store_true',help='list the memory the frames write that the snapshot does not compare')
    args=parser.parse_args()
    cases=[]
    with XenogearsDisc(args.disc) as disc:
        for mode in (int(value) for value in args.modes.split(',')):
            for script in SCRIPTS:
                case=run(disc,mode,script,0,args.audit and script=='look');cases.append(case)
                last=case['frames'][-1]['words']
                print(f'XENO_WORLDMAP_CUTSCENE mode={mode} script={script} setup={case["setup"]:08x} tasks={" ".join(f"{a:08x}/{b:08x}" for a,b in case["tasks"])} frames={len(case["frames"])} enabled={last["enabled"]} exit_code={last["exit_code"]} angles={last["angles"]} exit={case["exit"]}',flush=True)
        # Every cutscene mode's set-up alone (8..18): the words it leaves and the tasks it registers.
        setups=[]
        for mode in range(8,19):
            box=Sandbox(disc);cut=Cutscene(box);box.call(0x80071b9c,mode,0)
            plan=cut.setup(mode,bytes(0x2400),disc)
            words={f'{address:08x}':box.word(address)&0xffffffff for address in (FADE_COLOUR,FADE_STEP,0x8009d804,0x8009d144,HOOK,FOCUS,FOCUS+4,FOCUS+8,EXIT_CODE)}
            setups.append(dict(mode=mode,setup=plan['setup'],tasks=[[a,b] for a,b in plan['tasks']],words=words,minimap_built=plan['minimap_built']))
            print(f'XENO_WORLDMAP_CUTSCENE_SETUP mode={mode} setup={plan["setup"]:08x} tasks={len(plan["tasks"])} fade={words[f"{FADE_COLOUR:08x}"]}/{words[f"{FADE_STEP:08x}"]} focus=({box.word(FOCUS)>>12},{box.word(FOCUS+4)>>12},{box.word(FOCUS+8)>>12})',flush=True)
        # 80093a5c (the sea surface) alone over the cutscene records' terrain: random points, draw clocks and wave phases,
        # run as retail code with the coprocessor routines computed (OuterProduct0, VectorNormal).
        surface=[]
        if args.export_surface:
            import random
            draw=random.Random(0x5eaf00d)
            for record in (2,11,13,15):
                box=Sandbox(disc);cut=Cutscene(box);retail=RetailMap(disc,box.program,record);box.load_map(retail)
                width=retail.width
                for _ in range(400):
                    x=draw.randrange(0,width<<23);z=draw.randrange(0,16<<23);clock=draw.randrange(0,0x10000);phase=draw.choice((0x400,draw.randrange(0,0x1000)))
                    box.word(CLOCK,clock);box.word(0x8009c618,phase)
                    cut.cpu.reg_write(UC_MIPS_REG_A0,x);cut.cpu.reg_write(UC_MIPS_REG_A1,z)
                    try:cut.call(0x80093a5c)
                    except AssertionError as error:
                        if 'traps' in str(error) or 'stopped' in str(error):continue
                        raise
                    surface.append([record,x,z,clock,phase,wrap(cut.cpu.reg_read(UC_MIPS_REG_V0))])
            args.export_surface.write_text(json.dumps(surface,separators=(',',':'))+'\n')
            print(f'XENO_WORLDMAP_SURFACE_ORACLE points={len(surface)} records=2,11,13,15 nonzero={sum(1 for row in surface if row[5])}',flush=True)
        if args.export_playable:
            playables=[]
            # Progress 0 (configuration 0: group 0xe runs) and 30 (configuration 1); the start (17408, 11776) walks
            # in and out of terrain type 3 nine times in 600 frames on both records.
            # A battle return at frame 300 (the camera turned, group 0xe and the trail live) on configurations 0 and 1.
            for progress,start,battle in ((0,None,None),(0,(17408,11776),None),(30,(17408,11776),None),(0,None,300),(30,(17408,11776),300)):
                case=playable(disc,progress,start,battle=battle);playables.append(case);rows=case['frames']
                back=f' battle_at={battle} returned_live={case["returned"]["words"]["effects"][2]} left_live={rows[battle-1]["effects"][2]} nonzero_words={len(case["returned"]["nonzero"])} camera_record={case["returned"]["words"]["camera"]} view0={case["returned"]["words"]["view"][0]}' if battle else ''
                print(f'XENO_WORLDMAP_PLAYABLE_EFFECTS record={case["record"]} index={case["index"]} frames={len(rows)} live={sum(r["effects"][2] for r in rows)} drawn={sum(r["draw"][1] for r in rows)} moving={sum(r["moving"] for r in rows)} terrain3={sum(r["terrain"]==3 for r in rows)}'+back,flush=True)
            args.export_playable.write_text(json.dumps(playables,separators=(',',':'))+'\n')
    if args.export_cases:args.export_cases.write_text(json.dumps(cases,separators=(',',':'))+'\n')
    if args.export_setups:args.export_setups.write_text(json.dumps(setups,separators=(',',':'))+'\n')
    print(f'XENO_WORLDMAP_CUTSCENE_ORACLE cases={len(cases)} frames={sum(len(c["frames"]) for c in cases)} modes={args.modes}',flush=True)


if __name__=='__main__':main()
