"""Retail oracle for the field main loop's exits and the hand-off to the next game mode (the Battling program among them).

'loop' cases run 80078558..800786ec, the field main loop's three exits after a frame, with s1 = 1 and s2 = -1 as
80078168 / 8007816c set them: the draw buffer 800adb08, the lifecycle words 800adbe4 (56), 800adbe8 (fe bf) and 800adbd8
(fe 83), and 80078bc8's busy result (stubbed: 0 or -1). Stopped at 80078abc (left: the reason in s0) or 800786f4 (stays).
Read back: the reason, 8004f310 (the Battling departures), and the calls 800a3f4c (the field kept) / 8001b66c.

'leave' cases call 8007954c(2), the Battling program's hand-off (80079634): the record's +0x1932 / 8004f324 / 8004f30c
before, then +0x2320 / +0x2322 / 8004f30c and the game-mode call 8001996c(a0) after. 8004f370 is 0 (only the executable's
init writes it, 8001ab68, and nothing sets it).

The C# test (`FieldVmTests exits`) runs FieldControl.MainLoopExit and SaveRecordResume.StoreLeaving on the same words.

usage: retail_field_exit_cases.py disc1.bin out.json [cases per kind]
"""
import json, random, struct, sys
from pathlib import Path
from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_PC, UC_MIPS_REG_A0, UC_MIPS_REG_V0, UC_MIPS_REG_S0, UC_MIPS_REG_S1, UC_MIPS_REG_S2

sys.path.insert(0, str(Path(__file__).resolve().parent))
from retail_field_cases import Sandbox, RETURN, CAMPAIGN

DRAW_BUFFER, READY, BATTLING_EXIT, MODULE_EXIT = 0x800adb08, 0x800adbe4, 0x800adbe8, 0x800adbd8
BATTLING_ENTRIES, RETURNS, MUSIC, CAMPAIGN_POINTER, DEBUG_STAY = 0x8004f310, 0x8004f30c, 0x8004f324, 0x8005a39c, 0x8004f370
STUBS = {0x80078bc8: 'busy', 0x80028a60: 'sync', 0x800320b8: 'free', 0x800320e8: 'free', 0x800a3f4c: 'keep', 0x8001b66c: 'leave3',
         0x8001996c: 'mode', 0x80019acc: 'mode_go', 0x800a30fc: 'resume', 0x80085fb8: 'sound', 0x80085f30: 'sound', 0x8001bb50: 'mode80'}
STAY, LEFT = 0x800786f4, 0x80078abc


class ExitSandbox(Sandbox):
    def __init__(self, image):
        super().__init__(image)
        self.snapshot = bytes(self.cpu.mem_read(0, 0x200000))
        for address in STUBS: self.cpu.hook_add(UC_HOOK_CODE, self.stub, begin=address, end=address, user_data=address)
        for address in (STAY, LEFT): self.cpu.hook_add(UC_HOOK_CODE, self.stop, begin=address, end=address)

    def w(self, address, data): self.cpu.mem_write(address & 0x1fffffff, data)
    def r(self, address, size): return bytes(self.cpu.mem_read(address & 0x1fffffff, size))

    def stop(self, cpu, address, size, user):
        if self.kind == 'loop': self.stopped = address; cpu.emu_stop()

    def stub(self, cpu, address, size, user):
        name = STUBS[address]
        self.calls.append([name, cpu.reg_read(UC_MIPS_REG_A0)])
        cpu.reg_write(UC_MIPS_REG_V0, self.busy & 0xffffffff if name == 'busy' else 0)
        cpu.reg_write(UC_MIPS_REG_PC, cpu.reg_read(UC_MIPS_REG_RA))

    def run(self, case):
        cpu = self.cpu; cpu.mem_write(0, self.snapshot); self.calls = []; self.kind = case['kind']; self.stopped = None
        self.w(CAMPAIGN_POINTER, struct.pack('<I', CAMPAIGN)); self.w(DEBUG_STAY, struct.pack('<i', 0))
        self.w(BATTLING_ENTRIES, struct.pack('<i', case['entries'])); self.w(RETURNS, struct.pack('<i', case['returns']))
        cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000)
        if self.kind == 'loop':
            self.busy = case['busy']
            for address, value in ((DRAW_BUFFER, case['draw_buffer']), (READY, case['ready']), (BATTLING_EXIT, case['battling']), (MODULE_EXIT, case['module'])):
                self.w(address, struct.pack('<i', value))
            self.w(0x8004f334, struct.pack('<i', -1))
            cpu.reg_write(UC_MIPS_REG_S0, 0); cpu.reg_write(UC_MIPS_REG_S1, 1); cpu.reg_write(UC_MIPS_REG_S2, 0xffffffff)
            cpu.emu_start(0x80078558, RETURN, count=2000)
            if self.stopped is None: raise RuntimeError('the exit slice did not reach 800786f4 or 80078abc')
            reason = cpu.reg_read(UC_MIPS_REG_S0) if self.stopped == LEFT else 0
        else:
            self.busy = 0
            self.w(CAMPAIGN + 0x1932, struct.pack('<H', case['variable2'])); self.w(MUSIC, struct.pack('<i', case['music']))
            self.w(CAMPAIGN + 0x2320, struct.pack('<2H', 0x5a5a, 0x5a5a))
            cpu.reg_write(UC_MIPS_REG_A0, 2); cpu.reg_write(UC_MIPS_REG_RA, RETURN)
            cpu.emu_start(0x8007954c, RETURN, count=2000)
            reason = 2
        return dict(reason=reason, entries=struct.unpack('<i', self.r(BATTLING_ENTRIES, 4))[0], returns=struct.unpack('<i', self.r(RETURNS, 4))[0],
                    resume=list(struct.unpack('<2H', self.r(CAMPAIGN + 0x2320, 4))), calls=[call for call in self.calls if call[0] in ('keep', 'leave3', 'mode')])


def main():
    image, out = sys.argv[1], sys.argv[2]
    per = int(sys.argv[3]) if len(sys.argv) > 3 else 300
    box = ExitSandbox(image); rng = random.Random(20261112); cases = []
    for _ in range(per):
        case = dict(kind='loop', draw_buffer=rng.choice([0, 1, 1, 1]), busy=rng.choice([0, 0, 0, -1]), entries=rng.randrange(0, 4), returns=rng.randrange(0, 4),
                    ready=rng.choice([0, -1, -1, 1]), battling=rng.choice([0, 0, -1, -1, 1]), module=rng.choice([0, -1, -1, 1]))
        case['after'] = box.run(case); cases.append(case)
    for _ in range(per):
        case = dict(kind='leave', variable2=rng.randrange(0x10000), music=rng.choice([0xff, rng.randrange(0x100), rng.randrange(-0x8000, 0x8000)]), entries=rng.randrange(0, 4), returns=rng.randrange(0, 4))
        case['after'] = box.run(case); cases.append(case)
    Path(out).write_text(json.dumps(cases))
    print(f'{len(cases)} retail field exit cases')


if __name__ == '__main__':
    main()
