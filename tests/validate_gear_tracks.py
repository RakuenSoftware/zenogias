# SPDX-License-Identifier: AGPL-3.0-only
"""Compare the stepped Gear bone and camera track curves with the owned US handlers.

Retail 800af678 starts a scripted bone track (Gear OP1D) and 800a0838 steps it;
800b026c steps the camera tracks OP65/66/67 start (800b0164) and reports to
OP69. The curve models below are the ones the shared engine implements
(RigNodeTrack.Advance, CameraChannelTrack.Advance); tests/gear_presentation_contracts.tscn
checks the engine against the same numbers on the presentation clock.
"""
import hashlib
import itertools
from pathlib import Path
import struct
import sys
from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_V0

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc,unpack

RIG,BONE,TRACKS,POOL,STACK,RETURN=0x80120000,0x8012007c,0x80130000,0x80138000,0x801fe000,0x801ff000


def truncate(value,divisor):
    return int(value/divisor) if value%divisor else value//divisor


def bone_model(kind,relative_start,relative_end,repeat,start,end,duration,current,steps):
    """RigNodeTrack: the value after each step, and whether the track still runs."""
    first=[a+(b if relative_start else 0) for a,b in zip(start,current)];last=[a+(b if relative_end else 0) for a,b in zip(end,current)]
    value=list(current) if kind==2 else list(first);rate,change,step,held=list(first),list(last),0,False;out=[]
    for _ in range(steps):
        if not held:
            if kind==0:
                if step==duration:
                    if repeat:step=0;value=list(first)
                    else:held=True
                else:step+=1;value=[a+truncate((b-a)*step,duration) for a,b in zip(first,last)]
            elif kind==1:
                share=[truncate(b-a,duration) for a,b in zip(value,last)]
                if any(share):value=[a+b for a,b in zip(value,share)]
                else:value=list(last);held=True
            else:
                if step==duration:
                    if repeat:change=[0,0,0]
                    else:held=True
                else:step+=1
                if not held:rate=[a+b for a,b in zip(rate,change)];value=[a+b for a,b in zip(value,rate)]
        out.append((tuple(value),held))
    return out


def camera_model(approach,start,end,duration,steps):
    """CameraChannelTrack with a step period: value and activity after each step."""
    value,active,out=start,True,[]
    for step in range(1,steps+1):
        if active:
            if approach:
                share=truncate(end-value,duration)
                if share:value+=share;active=duration>1
                else:active=False
            else:
                value=start+truncate((end-start)*step,duration);active=step<duration
        out.append((value,active))
    return out


def main():
    with XenogearsDisc(sys.argv[1]) as disc:overlay=unpack(disc.file(38))
    assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
    def machine():
        cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
        # 800a23e8 returns a finished track to its pool.
        cpu.hook_add(UC_HOOK_CODE,lambda m,*_:m.reg_write(UC_MIPS_REG_PC,m.reg_read(UC_MIPS_REG_RA)),begin=0x800a23e8,end=0x800a23e8)
        return cpu
    def call(cpu,address,arguments,stack=()):
        for register,value in zip((UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3),arguments):cpu.reg_write(register,value&0xffffffff)
        cpu.mem_write((STACK&0x1fffff)+0x10,b''.join(struct.pack('<i',value) for value in stack))
        cpu.reg_write(UC_MIPS_REG_SP,STACK);cpu.reg_write(UC_MIPS_REG_RA,RETURN);cpu.emu_start(address,RETURN,count=200000)
        assert cpu.reg_read(UC_MIPS_REG_PC)==RETURN,hex(cpu.reg_read(UC_MIPS_REG_PC))
        return cpu.reg_read(UC_MIPS_REG_V0)
    def read(cpu,address,form):return struct.unpack(form,cpu.mem_read(address&0x1fffff,struct.calcsize(form)))

    # Bone tracks: rotation (shorts at bone +0x54) and translation (words at +0x5c), kinds 0..2.
    vectors=[((0,0,0),(64,0,0),16),((320,0,0),(-12,0,0),12),((300,0,0),(-10,0,0),20),((0,0,0),(-1024,0,0),20),((0,0,0),(0,3584,512),16),((939,-3500,1660),(939,-1500,1660),5),((4,-24,-2),(0,1,0),20),((0,-260,0),(0,8,0),20),((7,-9,11),(-200,333,-1),7),((0,0,0),(5,5,5),1)]
    cases=moving=0
    for channel,kind,flags,repeat,(start,end,duration),current in itertools.product((0,1),(0,1,2),(0,0x20,0x40,0x60),(0,1),vectors,((0,0,0),(100,-200,300))):
        if kind==2:
            # The velocity is a 16-bit word (800a15c8). The converter rejects a kind-2 track with relative operands,
            # and a translation whose velocity would leave that range (a rotation's wrap is a whole number of turns).
            if flags or channel and any(abs(a+b*duration)>0x7fff for a,b in zip(start,end)):continue
        cpu=machine();cpu.mem_write(RIG&0x1fffff,bytes(0x200));cpu.mem_write(TRACKS&0x1fffff,bytes(0x100))
        cpu.mem_write((RIG&0x1fffff)+0xa,struct.pack('<H',2));cpu.mem_write((RIG&0x1fffff)+4,struct.pack('<I',RIG))
        cpu.mem_write((BONE&0x1fffff)+0x54,struct.pack('<3h',*current));cpu.mem_write((BONE&0x1fffff)+0x5c,struct.pack('<3i',*current))
        # A pose stream owns both channels before the instruction; 800af678 reuses its record.
        cpu.mem_write((BONE&0x1fffff)+0x70,struct.pack('<2I',TRACKS,TRACKS+0x20))
        call(cpu,0x800af678,(RIG,POOL,BONE,flags|channel),(kind,0,repeat,*start,*end,duration))
        steps=3*duration+6;expected=bone_model(kind,bool(flags&0x20),bool(flags&0x40),bool(repeat),start,end,duration,current,steps)
        first=tuple(a+(b if flags&0x20 else 0) for a,b in zip(start,current))
        value=read(cpu,BONE+(0x5c if channel else 0x54),'<3i' if channel else '<3h')
        # Kinds 0 and 1 write their start at once (800af8d8); kind 2 leaves the bone where the pose put it.
        assert value==(tuple(current) if kind==2 else first),(channel,kind,flags,value)
        for step,(wanted,held) in enumerate(expected,1):
            report=call(cpu,0x800a0838,(POOL,RIG,0,0))
            value=read(cpu,BONE+(0x5c if channel else 0x54),'<3i' if channel else '<3h')
            if not channel:wanted=tuple((axis+0x8000)%0x10000-0x8000 for axis in wanted)
            assert value==wanted,(channel,kind,flags,repeat,start,end,duration,current,step,value,wanted)
            running=read(cpu,BONE+0x70+channel*4,'<I')[0]!=0
            # Without repeat the record is released on the step that ends the track (800a0f98): after `duration`
            # steps, or for an approach on the step whose share is zero (800a0ce0; with a duration of
            # one the first step already lands on the end). A repeating track never is.
            assert running==(bool(repeat) or (not held and duration>1 if kind==1 else step<duration)),(channel,kind,flags,repeat,duration,step,running)
            moving+=not held
        cases+=1

    # Camera tracks: channel 3 (distance, 800c3b98) of the nine at 800c3bac; type 2 linear, 3 approach (OP67 arg&1).
    camera_cases=waits=0
    for approach,(start,end,duration),tag in itertools.product((0,1),((512,768,8),(1824,1824,8),(0,-900,12),(700,-3,1),(40,45,16),(-2000,2000,30),(100,1000,2)),(0,1)):
        cpu=machine();cpu.mem_write(0xc3b80,bytes(0x80));cpu.mem_write(TRACKS&0x1fffff,bytes(0x100))
        cpu.mem_write(0xc3bac+3*4,struct.pack('<I',TRACKS))
        # What 800b0164 stores for OP67: active, type, tag, current=start, target, counter, duration.
        cpu.mem_write(TRACKS&0x1fffff,struct.pack('<4B6h2h',1,0,2+approach,tag,start,0,0,end,0,0,0,duration))
        cpu.mem_write(0xc3b84,bytes((0,)))
        expected=camera_model(bool(approach),start,end,duration,12*duration+40);wait=None
        for step,(wanted,active) in enumerate(expected,1):
            if not read(cpu,0x800c3bac+12,'<I')[0]:
                assert not active;break
            call(cpu,0x800b026c,(POOL,1,0,0))
            value=read(cpu,0x800c3b98,'<h')[0];flags=read(cpu,0x800c3b88,'<B')[0]
            assert value==wanted,(approach,start,end,duration,step,value,wanted)
            # Bit0 is what OP69 polls (800adc9c): set while a track carrying the requested tag is short of its end.
            assert bool(flags&1)==(active and tag==0),(approach,start,end,duration,tag,step,flags,active)
            if wait is None and not flags&1:wait=step
        # The engine's approach then writes the end; retail leaves the remainder below one share.
        assert abs(end-expected[-1][0])<duration and not expected[-1][1]
        # OP69 issued with the track returns on the VM run after the first update without bit0.
        assert wait==(1 if tag else next(step for step,(_,active) in enumerate(expected,1) if not active)),(approach,start,end,duration,tag,wait)
        camera_cases+=1;waits+=wait

    # The step clock: 800a9a50 adds the elapsed vertical blanks to 800c3e88 and steps bones and camera once per two.
    cpu=machine();calls=[]
    def stop(m,*_):
        calls.append(m.reg_read(UC_MIPS_REG_A1));m.emu_stop()
    cpu.hook_add(UC_HOOK_CODE,lambda m,*_:(m.reg_write(UC_MIPS_REG_V0,0),m.reg_write(UC_MIPS_REG_PC,m.reg_read(UC_MIPS_REG_RA))),begin=0x8003f8cc,end=0x8003f8cc)
    cpu.hook_add(UC_HOOK_CODE,lambda m,*_:(m.reg_write(UC_MIPS_REG_V0,0),m.reg_write(UC_MIPS_REG_PC,m.reg_read(UC_MIPS_REG_RA))),begin=0x800aa514,end=0x800aa514)
    cpu.hook_add(UC_HOOK_CODE,lambda m,*_:(m.reg_write(UC_MIPS_REG_V0,0),m.reg_write(UC_MIPS_REG_PC,m.reg_read(UC_MIPS_REG_RA))),begin=0x800a4cf8,end=0x800a4cf8)
    cpu.hook_add(UC_HOOK_CODE,stop,begin=0x800b026c,end=0x800b026c)
    cpu.mem_write(0xc3df8,bytes((1,)));cpu.mem_write(0x58c8+0x60000,struct.pack('<I',0x80160000))
    clock=[]
    for skipped in (0,0,0,0,1,0,2,0,0,5):
        calls.clear();cpu.mem_write(0xccc5c,struct.pack('<I',skipped))
        for register,value in ((UC_MIPS_REG_A0,0),(UC_MIPS_REG_A1,0),(UC_MIPS_REG_A2,0),(UC_MIPS_REG_A3,0),(UC_MIPS_REG_SP,STACK),(UC_MIPS_REG_RA,RETURN)):cpu.reg_write(register,value)
        cpu.emu_start(0x800a9a50,RETURN,count=200000);clock.append(calls[0])
    # One blank per frame: a step every second frame. Dropped frames are made up, at most three steps at once.
    assert clock==[0,1,0,1,1,0,2,0,1,3],clock
    print(f'XENO_GEAR_TRACKS_PASS bone_cases={cases} bone_moving_steps={moving} camera_cases={camera_cases} camera_wait_steps={waits} step_clock={clock}')


if __name__=='__main__':main()
