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
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_V0

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.xenogears_disc import XenogearsDisc
from tests.validate_worldmap_encounters import RETURN,STATE,Sandbox

MODES=0x8009a058
TASKS=0x8009be24             # [8009be24]: the 64 task slots of 0x80 bytes (8009766c)
REGISTER,ALLOCATE,CLEAR,RUN=0x80097718,0x8009766c,0x800976c8,0x80097800
LIST=0x801d0000
HELD,PRESSED=0x8009cd4c,0x8009bd10
ENABLED,EXIT_CODE,KEEP=0x8009d554,0x8009d7cc,0x8009bbc4
ANGLES,CAMERA,FOCUS,TARGET=0x8009bd38,0x8009bd40,0x8009c5ac,0x8009be28
FADE_STEP,FADE_COLOUR,FADING,DISTANCE,HOOK,CLOCK=0x8009d3cc,0x8009cca4,0x8009c178,0x8009d3f0,0x8009cd40,0x8009c5bc
MINIMAP_HIDDEN=STATE+0x1842
DESTINATION=STATE+0x231a     # +0x231a field, +0x231c heading, +0x2320 entry
SCRATCH_PAD=0x1f800000
# Calls a task makes that only draw or talk to the GPU, CD or sound unit, with the role each has (wm.asm, exe.asm).
STUBS={
    0x80097440:'terrain draw (camera at 8009bd40)',0x80097244:'terrain draw, second form',0x80089748:'effect draw',
    0x80089c78:'effect draw',0x80085cdc:'sprite draw',0x8008615c:'sprite draw',0x800747dc:'object draw',
    0x800848f4:'landmark draw',0x800980d4:'sky draw',0x800981c8:'sea draw',0x80096130:'sea draw',0x80098cc0:'sea draw',
    0x800983a0:'horizon draw',0x8009932c:'ordering-table link',0x80073b04:'shadow draw',0x800737ec:'shadow draw',
    0x80086798:'particle draw (calls the frame hook 8009cd40)',0x800740b8:'minimap draw',0x8004a14c:'GTE: SetBackColor',
    0x80043a1c:'GPU: draw-mode word',0x80043e20:'GPU: draw-mode packet',0x80043bfc:'GPU: tile packet',
    0x8004a12c:'GTE: SetGeomOffset',
}
GTE={0x8004947c:'ApplyMatrixLV',0x80049cec:'ApplyMatrixSV'}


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


class Cutscene:
    def __init__(self,box):
        self.box=box;self.cpu=box.cpu;self.program=box.program
        self.cpu.mem_map(SCRATCH_PAD,0x1000)
        self.cpu.hook_add(UC_HOOK_CODE,self.gte,begin=min(GTE),end=max(GTE))
        self.saved={}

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

    def restore(self):
        for address,data in self.saved.items():self.box.write(address,data)
        self.saved.clear()

    def gte(self,cpu,address,size,data):
        if address not in GTE:return
        a0,a1,a2=(cpu.reg_read(r) for r in (UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2))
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

    def call(self,address):
        cpu=self.cpu;cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,RETURN)
        try:cpu.emu_start(address,RETURN,count=5000000)
        except Exception as error:raise AssertionError(f'Retail routine {address:#x} stopped at {cpu.reg_read(UC_MIPS_REG_PC):#x} (ra {cpu.reg_read(UC_MIPS_REG_RA):#x}): {error}') from None
        if cpu.reg_read(UC_MIPS_REG_PC)!=RETURN:raise AssertionError(f'Retail routine {address:#x} did not return.')

    def setup(self,mode,state):
        """The mode's set-up routine over the given campaign words; returns the registered tasks."""
        init,setup,free=self.mode(mode)
        box=self.box;box.write(STATE,state)
        targets,_=self.calls(setup)
        for target in set(targets)-{REGISTER,ALLOCATE}:self.stub(target)
        # 8009766c: the list is fixed here and cleared by the retail clear 800976c8.
        if ALLOCATE in targets:
            self.saved.setdefault(ALLOCATE,box.read(ALLOCATE,8));box.write(ALLOCATE,struct.pack('<2I',0x08000000|(CLEAR>>2&0x3ffffff),0))
        box.word(TASKS,LIST);box.write(LIST,bytes(0x2000))
        self.call(setup);self.restore()
        tasks=[]
        for slot in range(64):
            record=box.read(LIST+slot*0x80,0x80)
            if struct.unpack_from('<I',record,0x1c)[0]:tasks.append(struct.unpack_from('<2I',record,0x18))
        return dict(init=init,setup=setup,free=free,tasks=tasks)

    def snapshot(self):
        box=self.box;slots=[]
        for slot in range(64):
            record=box.read(LIST+slot*0x80,0x80)
            if struct.unpack_from('<I',record,0x1c)[0]==0:break
            slots.append(record.hex())
        words=dict(
            angles=list(struct.unpack('<3h',box.read(ANGLES,6))),camera=list(struct.unpack('<8h',box.read(CAMERA,16))),
            up=list(struct.unpack('<3i',box.read(CAMERA+0x10,12))),focus=list(struct.unpack('<3i',box.read(FOCUS,12))),
            target=list(struct.unpack('<3i',box.read(TARGET,12))),distance=box.word(DISTANCE),fade_step=box.word(FADE_STEP),
            fade_colour=box.word(FADE_COLOUR),fading=box.word(FADING),hook=box.word(HOOK)&0xffffffff,clock=box.word(CLOCK),
            enabled=box.word(ENABLED),exit_code=box.word(EXIT_CODE))
        return slots,words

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
        for target in targets&set(STUBS):self.stub(target)
        self.call(RUN);self.restore()

    def reach(self,routine,seen=None):
        """Every routine a task routine calls, transitively, stopping at the stubbed draw calls."""
        seen=seen if seen is not None else set()
        if routine in seen:return seen
        seen.add(routine)
        if routine in STUBS or routine in GTE or not 0x8006faf0<=routine<0x8009bbb0:return seen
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


def run(disc,mode,script,progress):
    box=Sandbox(disc);cut=Cutscene(box)
    # Campaign words: story progress (field variable word 0, 0x8006ef64 = 0x80070000 - 0x109c); the rest zero, so the
    # minimap shows (+0x1842 = 0).
    state=bytearray(0x2400)
    struct.pack_into('<h',state,0x8006ef64-STATE,progress)
    # 80070ff4: the entry selects the map record (80071b9c: its files and the exit code 8009d7cc) before the loop.
    box.call(0x80071b9c,mode,progress)
    plan=cut.setup(mode,bytes(state))
    # 800712d0..80071308: the frame loop starts with the draw buffer 8009bc40, buffer index 1 and the loop enabled.
    box.word(0x8009be3c,0x8009bc40);box.word(0x8009d7f0,1);box.word(ENABLED,1)
    frames=[]
    for held,pressed in SCRIPTS[script]:
        cut.frame(held,pressed)
        slots,words=cut.snapshot();frames.append(dict(held=held,pressed=pressed,slots=slots,words=words))
        if words['enabled']==0:break
    exit_=cut.leave(plan['free'])
    return dict(mode=mode,script=script,setup=plan['setup'],free=plan['free'],tasks=[[a,b] for a,b in plan['tasks']],frames=frames,exit=exit_)


def main():
    repository=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',type=Path,nargs='?',default=repository/'disc1.bin')
    parser.add_argument('--modes',default='8,11')
    parser.add_argument('--export-cases',type=Path)
    parser.add_argument('--export-setups',type=Path)
    args=parser.parse_args()
    cases=[]
    with XenogearsDisc(args.disc) as disc:
        for mode in (int(value) for value in args.modes.split(',')):
            for script in SCRIPTS:
                case=run(disc,mode,script,0);cases.append(case)
                last=case['frames'][-1]['words']
                print(f'XENO_WORLDMAP_CUTSCENE mode={mode} script={script} setup={case["setup"]:08x} tasks={" ".join(f"{a:08x}/{b:08x}" for a,b in case["tasks"])} frames={len(case["frames"])} enabled={last["enabled"]} exit_code={last["exit_code"]} angles={last["angles"]} exit={case["exit"]}',flush=True)
        # Every cutscene mode's set-up alone (8..18): the words it leaves and the tasks it registers.
        setups=[]
        for mode in range(8,19):
            box=Sandbox(disc);cut=Cutscene(box);box.call(0x80071b9c,mode,0)
            plan=cut.setup(mode,bytes(0x2400))
            words={f'{address:08x}':box.word(address)&0xffffffff for address in (FADE_COLOUR,FADE_STEP,0x8009d804,0x8009d144,HOOK,FOCUS,FOCUS+4,FOCUS+8,EXIT_CODE)}
            setups.append(dict(mode=mode,setup=plan['setup'],tasks=[[a,b] for a,b in plan['tasks']],words=words))
            print(f'XENO_WORLDMAP_CUTSCENE_SETUP mode={mode} setup={plan["setup"]:08x} tasks={len(plan["tasks"])} fade={words[f"{FADE_COLOUR:08x}"]}/{words[f"{FADE_STEP:08x}"]} focus=({box.word(FOCUS)>>12},{box.word(FOCUS+4)>>12},{box.word(FOCUS+8)>>12})',flush=True)
    if args.export_cases:args.export_cases.write_text(json.dumps(cases,separators=(',',':'))+'\n')
    if args.export_setups:args.export_setups.write_text(json.dumps(setups,separators=(',',':'))+'\n')
    print(f'XENO_WORLDMAP_CUTSCENE_ORACLE cases={len(cases)} frames={sum(len(c["frames"]) for c in cases)} modes={args.modes}',flush=True)


if __name__=='__main__':main()
