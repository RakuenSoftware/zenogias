"""Retail oracle for the field interpreter's own opcodes.

Runs the original handlers of the field overlay (disc 1 file 36, base 8006faf0; opcode table 800ae2a0) in a MIPS
sandbox (unicorn) over generated states and writes the before/after states as JSON cases. The C# test
(`FieldVmTests cases=<file>`) runs the same states through the runtime interpreter and compares every field.

Retail globals used: 800b0078 script entity, 800b06b8 field entity, 800afd1c actor, 800adc00 code, 800adbf8
script file (signedness bitmap), 800adbfc actor count, 800afb10 actor array (0x5c stride, +0x4c script entity),
800c3a68 variable bank, 8005a444 party actors, 800b00c0 yield, 800affec slot ended, 800afc7c run budget, dialogue
windows (four records at 800c26b0, stride 0x498: +0x3f4 flags, +0x3f6 closing, +0x3f8 age, +0x3fc state, +0x3fe owner,
+0x400 window actor), 800b2174 open mask, 80062590 party characters, 800b217c / 800b21d6 dialogue transition, dialogue
opener gates 800adb2c 800afd04 800c4268 800adb64 800adb70, 800af98c camera angle, 800adbf0 dialogue block.
Stubbed (the oracle supplies their results): 800286cc disc busy, 8009c154 portrait load, 8007f814 actor screen point
(GTE), 8007f8dc window initialiser (its arguments are recorded).

usage: retail_field_cases.py disc1.bin out.json
"""
import json, random, struct, sys
from pathlib import Path
from unicorn import Uc, UcError, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_HOOK_MEM_UNMAPPED, UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_PC, UC_MIPS_REG_0, UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_V0

sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
from asset_pipeline.xenogears_disc import XenogearsDisc, unpack
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from validate_battling_math import Gte, s16, s32  # the modelled geometry coprocessor (Unicorn has no COP2)

BASE, RETURN = 0x8006faf0, 0x80001000
SCRIPT_FILE, ACTORS, ENTITIES, VARS = 0x80180000, 0x80190000, 0x801a0000, 0x800c3a68
ACTOR_COUNT, START = 4, 0x200
# Field camera block 800af880..800afa10 (FieldCamera), 800b21d8, the run budget 800afc7c.
CAMERA, CAMERA_SIZE, RELEASE, BUDGET = 0x800af880, 0x1c8, 0x800b21d8, 0x800afc7c
SCREEN, SCREEN_SIZE = 0x800b20fc, 0xa4   # screen colour effect layers and the clear colour 800b219c (FieldScreen)
# Control words: player hold 800b2176, menu / compass 800b21d0 / 800b21d1, lifecycle 800adbd8..800adbec (FieldControl).
HOLD, SWITCHES, LIFECYCLE, LIFECYCLE_SIZE = 0x800b2176, 0x800b21d0, 0x800adbd8, 0x18
# Field change: busy words 8004f308 / 800adb90 (800adb2c and the movie request 800adb70 are the dialogue gates), field 8004f34c, leaving style
# 800b0048 / 800afd14, controlled actor 800b226c (its entity +0x106 is the direction).
BUSY, FIELD, STYLE, CONTROLLED = (0x8004f308, 0x800adb90), 0x8004f34c, (0x800b0048, 0x800afd14), 0x800b226c
OBJECTS = 0x801b0000   # drawn objects the actor records point at (+4)
TRIGGERS, TRIGGER_QUADS = 0x801b8000, 4   # the field's trigger quads (800adbf4, 24 bytes each) for c9 / cb / 0a / cc
TRIGGER_OPS = [0xc9, 0xcb, 0x0a, 0xcc]
ITEM_BANKS = ((0x2026, 0x1f90, 150), (0x1d9c, 0x1d38, 100), (0x1ec8, 0x1e00, 200), (0x2120, 0x20bc, 100), (0x221a, 0x2184, 150))   # ids, counts, slots
CAMPAIGN_OPS = [0x1c7, 0x1ac, 0x8b, 0xb9, 0x1a4, 0x169, 0x16b, 0x13a, 0x13b, 0x8e, 0x34, 0x8d, 0x7b, 0x8c, 0x8f, 0x90, 0x79, 0x7a, 0xba, 0xbb, 0x1a1, 0x1a2]   # gold, HP / EP, recruited bits, assigned Gear, the music-step wait
AMBIENT, TRACK_HEIGHT, CAMERA_ACTOR = 0x800b225c, 0x800b21cd, 0x800b233e   # fe 3f back colour, fe 25 follow height byte, fe aa camera actor
WARP, WARP_SIZE, WARP_BUFFERS = 0x800b2078, 0x3c, 0x800adb24   # fe 26 / fe 27 distortion words (FieldScreenWarp), its buffers flag
# Particle templates 800b02cc (eight banks of 0x78), the selection words 800b2374..800b2384, 800adb40, 800b0044 and the
# script rerun word 800adb8c (fe 96's gate); the group start 800a99a8 and stop 800a98e8 are stubbed and record their
# arguments at STUB+0x80 (FieldParticles; the engine runs the groups).
PARTICLES, PARTICLES_SIZE, SELECTION, BANK_ACTOR, WORD44, RERUN = 0x800b02cc, 0x3c0, 0x800b2374, 0x800adb40, 0x800b0044, 0x800adb8c
GROUP_STUB = 0x80
# Light and colour matrices 800b221c..800b225b and the fe 0c words 800b21a0..800b21ab (FieldLighting); the kernel seed
# 8005a1fc (43 / a8 draw from rand 8003fa38).
LIGHTS, LIGHTS_SIZE, WORDS21A0, SEED = 0x800b221c, 0x40, 0x800b21a0, 0x8005a1fc
FADE = (0x800adc04, 0x800adc08)   # the field loop's screen state (i32, 2 while a field runs) and the fader hold (s16)
# COP2 code the camera handlers reach: SquareRoot0 / VectorNormal (80048c4c..), Square0 (8004a414), SetGeomScreen (8004a14c).
GTE_RANGES = ((0x80048c4c, 0x80048e94), (0x8004a414, 0x8004a438), (0x8004a14c, 0x8004a150), (0x8004947c, 0x800495dc), (0x8004960c, 0x80049750))   # + ApplyMatrixLV, PushMatrix / PopMatrix (ec's 80091008)
WINDOWS, STUB, BLOCK = 0x800c26b0, 0x80170000, 0x80171000
WINDOW_FIELDS = (('flags', 0x3f4, 'H'), ('closing', 0x3f6, 'h'), ('age', 0x3f8, 'H'), ('state', 0x3fc, 'h'), ('owner', 0x3fe, 'h'), ('actor', 0x400, 'h'),
                 # the text renderer's part (80033cd0 +0x10/+0x6b, a9 +0x6c/+0x84) and the choice words +0x364..+0x36a
                 ('lines', 0x0c, 'h'), ('text_flags', 0x10, 'H'), ('stop', 0x6b, 'B'), ('end', 0x6c, 'B'), ('timer', 0x84, 'h'),
                 ('choice', 0x364, 'h'), ('first', 0x366, 'h'), ('count', 0x368, 'h'), ('cursor', 0x36a, 'h'),
                 ('pshown', 0x47c, 'B'), ('portrait', 0x47d, 'B'))
PORTRAITS, PORTRAIT_CURSOR = 0x800b06a4, 0x800adb0c   # 8009c154's cache: three (id, state, second) halfword triples
LINE_PRIMS = 0x80172000   # +0x28: four lines of 0x60-byte primitives (80034800 colours bytes 4..6 of four sprites each)
GATES = ((0x800adb2c, 'I'), (0x800afd04, 'I'), (0x800c4268, 'I'), (0x800adb64, 'I'), (0x800adb70, 'I'))


# Battle launch (71 80093568, fe 84 800933f8): the guard and 800adbdc / 800adbe0 are lifecycle words, 8004f34c the field
# word; besides them the scripted entry mode 800b2356 and the outputs 8005954c / 80059508 / 800594f8 (bytes), 800adb88 and
# 800adb18. fe 41 / fe 42 (8009fc48 / 8009fcac): the campaign pointer 8005a39c and its mount bytes +0x22b1.
CAMPAIGN = 0x80160000
BATTLE_DEFAULTS = dict(scripted=5, mounts=[0, 0, 0])
# Menu words (FieldMenus): 8004f350 pending (i32), 80059171 parameter (byte), 800b236c fe 99 word (u16), 800b234c fe b7 override
# (u16), campaign +0x2320 the resume entry (u16); the request 800adb64 is gates[3].
MENU_WORDS = ((0x8004f350, '<i'), (0x80059171, '<B'), (0x800b236c, '<H'), (0x800b234c, '<H'), (CAMPAIGN + 0x2320, '<H'))
MENU_DEFAULTS = [0, 0, 0, 0xff, 0]
# Title and mode words: fe e0 800b2358 (byte), fe 86 800afe84, fe 83 800b0064 (with 800adbd8 in the lifecycle words and
# 800b2176 the hold); fe cd reads the directory table [8004fdf4] (sector 40, 61 halfwords; +0x78 the disc number).
TITLE_WORDS = ((0x800b2358, '<B'), (0x800afe84, '<i'), (0x800b0064, '<i'))
DIRECTORY = 0x80173000


# Dialogue state for cases made by other generators (sound): every window free, no gate set, the disc check skipped.
DIALOGUE_DEFAULTS = dict(windows=[dict(flags=0, closing=0, age=0xffff, state=0, owner=-1, actor=0, lines=0, text_flags=0, stop=0, end=0, timer=0, choice=-1, first=0, count=0, cursor=0, pshown=0, portrait=0x80) for _ in range(4)],
                         portraits=dict(ids=[0xff] * 3, states=[0xff] * 3, seconds=[0] * 3, cursor=0), mask=0, gates=[0, 0, 0, 0xff, 1],
                         disc=0, screen_point=[0, 0], block=(struct.pack('<I', 0) + bytes(8)).hex(), characters=[0xff, 0xff, 0xff], transition=[0, 8], directions=[[0, 0]] * 4)


def words(*values): return b''.join(struct.pack('<I', v & 0xffffffff) for v in values)
# lui v0,0x8017; jr ra; lw v0,off(v0)
def returning(offset): return words(0x3c028017, 0x03e00008, 0x8c420000 | offset)
# 8007f814: *a1 = [STUB+8], *a2 = [STUB+12]
SCREEN_STUB = words(0x3c088017, 0x8d090008, 0xaca90000, 0x8d09000c, 0x03e00008, 0xacc90000)
# 8007f8dc: record a0..a3 and the seven stack arguments at STUB+0x20.., flag STUB+0x60 = 1
RECORD = words(0x3c088017, 0xad040020, 0xad050024, 0xad060028, 0xad07002c,
               *[w for k in range(7) for w in (0x8fa90010 + 4 * k, 0xad090030 + 4 * k)], 0x24090001, 0xad090060, 0x03e00008, 0)


class FollowGte(Gte):
    """The modelled GTE plus what the walkmesh and the eye turn use: SXY0..2, NCLIP into MAC0, the translation."""
    def __init__(self):
        super().__init__(); self.sxy = [0, 0, 0]; self.mac0 = 0; self.translation = [0, 0, 0]

    def write_data(self, register, value):
        if 12 <= register <= 14: self.sxy[register - 12] = value & 0xffffffff
        elif register == 24: self.mac0 = s32(value)
        else: super().write_data(register, value)

    def read_data(self, register):
        if 12 <= register <= 14: return self.sxy[register - 12]
        if register == 24: return self.mac0 & 0xffffffff
        return super().read_data(register)

    def write_control(self, register, value):
        if 5 <= register <= 7: self.translation[register - 5] = s32(value)
        else: super().write_control(register, value)

    def read_control(self, register):
        if 5 <= register <= 7: return self.translation[register - 5] & 0xffffffff
        return super().read_control(register)

    def command(self, word):
        if word & 0x3f == 0x06:
            (x0, y0), (x1, y1), (x2, y2) = [(s16(v), s16(v >> 16)) for v in self.sxy]
            self.mac0 = s32(x0 * y1 + x1 * y2 + x2 * y0 - x0 * y2 - x1 * y0 - x2 * y1); return
        super().command(word)


class Sandbox:
    def __init__(self, image):
        with XenogearsDisc(image) as disc:
            overlay = unpack(disc.file(36)); exe = disc.executable()
        load, size = struct.unpack_from('<II', exe, 24)
        self.table = [struct.unpack_from('<I', overlay, 0x800ae2a0 - BASE + 4 * i)[0] for i in range(256)]
        cpu = self.cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN)
        cpu.mem_map(0, 0x200000); cpu.mem_map(0x1f800000, 0x10000)
        cpu.mem_write(load & 0x1fffffff, exe[2048:2048 + size]); cpu.mem_write(BASE & 0x1fffffff, overlay)
        for bios in (0xa0, 0xb0, 0xc0): cpu.mem_write(bios, struct.pack('<2I', 0x03e00008, 0))
        self.gte = FollowGte(); self.projection = None; self.words = {}
        for begin, end in GTE_RANGES:
            for address in range(begin, end, 4):
                word = struct.unpack('<I', bytes(cpu.mem_read(address & 0x1fffffff, 4)))[0]
                if word >> 26 in (0x12, 0x32, 0x3a):
                    self.words[address] = word
                    cpu.hook_add(UC_HOOK_CODE, self.coprocessor, begin=address, end=address)
        cpu.hook_add(UC_HOOK_CODE, self.normal_clip, begin=0x8004a70c, end=0x8004a70c)
        self.snapshot = bytes(cpu.mem_read(0, 0x200000))
        def unmapped(uc, access, address, size, value, data):
            uc.mem_map(address & ~0xfff, 0x1000); return True
        cpu.hook_add(UC_HOOK_MEM_UNMAPPED, unmapped)

    def normal_clip(self, cpu, address, size, user):
        # NormalClip 8004a70c (mtc2 SXY0..2, NCLIP, mfc2 MAC0): Unicorn has no COP2, so the coprocessor's NCLIP is modelled:
        # MAC0 = SX0*SY1 + SX1*SY2 + SX2*SY0 - SX0*SY2 - SX1*SY0 - SX2*SY1 (x = low half, y = high half), low 32 bits.
        def split(word): return ((word & 0xffff) ^ 0x8000) - 0x8000, (((word >> 16) & 0xffff) ^ 0x8000) - 0x8000
        (x0, y0), (x1, y1), (x2, y2) = (split(cpu.reg_read(r)) for r in (UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2))
        cpu.reg_write(UC_MIPS_REG_V0, (x0 * y1 + x1 * y2 + x2 * y0 - x0 * y2 - x1 * y0 - x2 * y1) & 0xffffffff)
        cpu.reg_write(UC_MIPS_REG_PC, cpu.reg_read(UC_MIPS_REG_RA))

    def coprocessor(self, cpu, address, size, user):
        word, gte = self.words[address], self.gte
        operation, target, register = word >> 26, UC_MIPS_REG_0 + (word >> 16 & 31), word >> 11 & 31
        if operation == 0x12:
            kind = word >> 21 & 31
            if word & 1 << 25: gte.command(word)
            elif kind == 0: cpu.reg_write(target, gte.read_data(register))
            elif kind == 2: cpu.reg_write(target, gte.read_control(register))
            elif kind == 4: gte.write_data(register, cpu.reg_read(target))
            elif kind == 6 and register == 26: self.projection = cpu.reg_read(target)   # H (SetGeomScreen)
            elif kind == 6: gte.write_control(register, cpu.reg_read(target))
            else: raise NotImplementedError(f'COP2 {word:#x}')
        else:
            memory = (cpu.reg_read(UC_MIPS_REG_0 + (word >> 21 & 31)) + ((word & 0xffff) ^ 0x8000) - 0x8000) & 0x1fffffff
            if operation == 0x32: gte.write_data(word >> 16 & 31, struct.unpack('<I', cpu.mem_read(memory, 4))[0])
            else: cpu.mem_write(memory, struct.pack('<I', gte.read_data(word >> 16 & 31)))
        cpu.reg_write(UC_MIPS_REG_PC, address + 4)

    def w(self, address, data): self.cpu.mem_write(address & 0x1fffffff, bytes(data))
    def r(self, address, size): return bytes(self.cpu.mem_read(address & 0x1fffffff, size))

    def run(self, case):
        cpu = self.cpu; cpu.mem_write(0, self.snapshot)
        header = bytearray(bytes.fromhex(case['bitmap'])) + struct.pack('<I', ACTOR_COUNT)
        for actor in range(ACTOR_COUNT):
            header += struct.pack('<32H', *case['entries'][actor])
        self.w(SCRIPT_FILE, header)
        code_base = SCRIPT_FILE + len(header)
        body = bytearray(0x400); code = bytes.fromhex(case['code']); body[START:START + len(code)] = code
        self.w(code_base, body)
        for address, value in ((0x800adbf8, SCRIPT_FILE), (0x800adc00, code_base), (0x800adbfc, ACTOR_COUNT), (0x800afb10, ACTORS),
                               (0x800b0078, ENTITIES), (0x800b06b8, ACTORS), (0x800afd1c, 0), (0x800b00c0, 0), (0x800affec, case['ended'])):
            self.w(address, struct.pack('<I', value))
        self.w(0x8005a444, struct.pack('<3I', *case['party']))
        self.w(0x800afe9c, struct.pack('<H', case['pad'])); self.w(0x800afc6c, struct.pack('<H', case['accumulated']))
        self.w(VARS, bytes.fromhex(case['vars']))
        self.w(CAMERA, bytes.fromhex(case['camera'])); self.w(RELEASE, struct.pack('<I', case['release'])); self.w(BUDGET, struct.pack('<I', 8))
        for key, value in DIALOGUE_DEFAULTS.items(): case.setdefault(key, value)
        # The open mask 800b2174 and transition mode 800b217c lie inside the screen block: the case's block carries them.
        screen = bytearray.fromhex(case['screen']); struct.pack_into('<H', screen, 0x78, case['mask']); struct.pack_into('<I', screen, 0x80, case['transition'][0] & 0xffffffff)
        case['screen'] = screen.hex()
        self.w(SCREEN, bytes.fromhex(case['screen']))
        if 'lifecycle' in case:   # control words (FieldControl); oracles without them leave the snapshot
            self.w(HOLD, struct.pack('<h', case['hold'])); self.w(SWITCHES, bytes(case['switches'])); self.w(LIFECYCLE, bytes.fromhex(case['lifecycle']))
            for address, value in zip(BUSY, case['busy']): self.w(address, struct.pack('<i', value))
            self.w(FIELD, struct.pack('<i', case['field']))
            for address, value in zip(STYLE, case['style']): self.w(address, struct.pack('<i', value))
            self.w(CONTROLLED, struct.pack('<i', case['controlled']))
            for actor in range(ACTOR_COUNT):   # motion words (script entity +0x30..+0x48) and the drawn object (field entity +4)
                self.w(ENTITIES + actor * 0x200 + 0x30, struct.pack('<7i', *case['motion'][actor]))
                self.w(ACTORS + actor * 0x5c + 4, struct.pack('<I', OBJECTS + actor * 0x40)); self.w(OBJECTS + actor * 0x40 + 0xc, struct.pack('<3i', *case['object'][actor]))
            self.w(AMBIENT, bytes(case['ambient'])); self.w(TRACK_HEIGHT, bytes([case['track_height']])); self.w(CAMERA_ACTOR, struct.pack('<H', case.get('camera_actor', 0)))
            if 'warp' in case: self.w(WARP, bytes.fromhex(case['warp'])); self.w(WARP_BUFFERS, struct.pack('<I', case['warp_buffers']))
            if 'fade' in case: self.w(FADE[0], struct.pack('<i', case['fade'][0])); self.w(FADE[1], struct.pack('<h', case['fade'][1]))
        if 'lights' in case: self.w(LIGHTS, bytes.fromhex(case['lights'])); self.w(WORDS21A0, bytes.fromhex(case['words21a0']))
        if 'seed' in case: self.w(SEED, struct.pack('<I', case['seed']))
        if 'started' in case: self.w(0x800adb1c, struct.pack('<I', case['started']))
        if 'distance' in case: self.w(0x800b22e2, bytes.fromhex(case['distance']))
        if 'actor_colours' in case:
            for actor in range(ACTOR_COUNT): self.w(ENTITIES + actor * 0x200 + 0xfc, bytes(case['actor_colours'][actor]))
        if 'margins' in case: self.w(0x800c3a5c, struct.pack('<2i', *case['margins']))
        if 'words' in case:
            self.w(0x800b233c, struct.pack('<h', case['words']['w233c'])); self.w(CAMPAIGN + 0x1834, struct.pack('<H', case['words']['travel'])); self.w(CAMPAIGN + 0x182c, struct.pack('<4H', *case['words']['yggdrasil']))
            wd = case['words']; self.w(CAMPAIGN + 0x2318, struct.pack('<H', wd['lock'])); self.w(0x800b21ae, struct.pack('<3h', *wd['steps'])); self.w(0x800b21d2, bytes([wd['flags']]))
        if 'commands' in case:
            for id, word in enumerate(case['commands']): self.w(CAMPAIGN + 0x16da + id * 0x20, struct.pack('<H', word))
        if 'draw' in case: self.w(0x800b21d4, struct.pack('<h', case['draw'][0])); self.w(0x800b2184, struct.pack('<3h', *case['draw'][1:]))
        if 'resume' in case: self.w(CAMPAIGN + 0x231a, struct.pack('<5H', *case['resume'])); self.w(0x800b02c8, bytes([case['frozen']]))
        if 'start_frames' in case:   # fe 02: 800adc18, and 80095a7c returns the case's screen point (its GTE projection is the projection oracle's)
            self.w(0x800adc18, struct.pack('<I', case['start_frames'])); self.w(0x80095a7c, words(0x3c088017, 0x8d090008, 0xac890000, 0x8d09000c, 0x03e00008, 0xaca90000))
        if 'campaign' in case:
            c = case['campaign']
            self.w(CAMPAIGN + 0x1924, struct.pack('<i', c['gold'])); self.w(CAMPAIGN + 0x1d30, struct.pack('<2H', c['recruited'], c['frame'])); self.w(0x8004f308, struct.pack('<i', c['music_step']))
            for id, (hp, max_hp, ep, max_ep, gear, weight, extra) in enumerate(c['records']):
                base = CAMPAIGN + 0x26c + id * 0xa4
                self.w(base + 0x4c, struct.pack('<4H', hp, max_hp, ep, max_ep)); self.w(base + 0xa0, struct.pack('<b', gear)); self.w(base + 0x77, bytes([weight, extra]))
            for gear, (hp, max_hp, fuel, max_fuel) in enumerate(c['gears']):
                base = CAMPAIGN + 0x978 + gear * 0xa4
                self.w(base + 0x38, struct.pack('<2H', fuel, max_fuel)); self.w(base + 0x60, struct.pack('<2I', hp, max_hp))
            for (ids, counts, size), bank in zip(ITEM_BANKS, c['items']):
                self.w(CAMPAIGN + ids, bytes(item for item, _ in bank)); self.w(CAMPAIGN + counts, bytes(count for _, count in bank))
        if 'triggers' in case:
            self.w(TRIGGERS, bytes.fromhex(case['triggers'])); self.w(0x800adbf4, struct.pack('<I', TRIGGERS))
            for actor in range(ACTOR_COUNT): self.w(ENTITIES + actor * 0x200 + 0x1a, struct.pack('<H', case['heights'][actor]))
        if 'particles' in case:
            self.w(PARTICLES, bytes.fromhex(case['particles'])); self.w(SELECTION, struct.pack('<5i', *case['selection']))
            self.w(BANK_ACTOR, struct.pack('<i', case['bank_actor'])); self.w(WORD44, struct.pack('<i', case['word44'])); self.w(RERUN, struct.pack('<i', case['rerun']))
            for stub, kind in ((0x800a99a8, 0), (0x800a98e8, 1)):   # record (kind, a0, a1) and a flag at STUB+0x80
                self.w(stub, words(0x3c088017, 0x24090000 | kind, 0xad090080, 0xad040084, 0xad050088, 0x24090001, 0xad09008c, 0x03e00008, 0))
        self.gte = FollowGte(); self.projection = None
        for index, window in enumerate(case['windows']):
            for name, offset, kind in WINDOW_FIELDS: self.w(WINDOWS + index * 0x498 + offset, struct.pack('<' + kind, window.get(name, DIALOGUE_DEFAULTS['windows'][0][name])))
            self.w(WINDOWS + index * 0x498 + 0x28, struct.pack('<I', LINE_PRIMS + index * 0x180)); self.w(LINE_PRIMS + index * 0x180, bytes(0x180))
        for (address, kind), value in zip(GATES, case['gates']): self.w(address, struct.pack('<' + kind, value))
        self.w(STUB, words(case['disc'], 0, case['screen_point'][0], case['screen_point'][1]) + bytes(0x70))
        self.w(BLOCK, bytes.fromhex(case['block'])); self.w(0x800adbf0, struct.pack('<I', BLOCK))
        if code[0] == 0x47 or code[:2] == b'\xfe\x68': self.w(0x800821f4, words(0x03e00008, 0))   # the walk's animation call (drawing; not compared)
        if 'walk_saved' in case: self.w(0x800b2350, struct.pack('<I', case['walk_saved']))   # fe 68's kept +0 word
        # 8009c154 runs; its disc and memory calls are stubbed: the read poll 80028a60 finds the read done, 80070340 (upload)
        # counts at STUB+0x70, 800288ec sizes, 80031bdc allocates, 80028470 / 80029afc / 800320e8 return.
        self.w(0x80028a60, words(0x03e00008, 0x00001021)); self.w(0x800288ec, words(0x03e00008, 0x24020800)); self.w(0x80031bdc, words(0x03e00008, 0x3c028016))
        for stub in (0x80028470, 0x80029afc, 0x800320e8): self.w(stub, words(0x03e00008, 0))
        self.w(0x80070340, words(0x3c088017, 0x8d090070, 0x25290001, 0x03e00008, 0xad090070))
        cache = case['portraits']
        for slot in range(3): self.w(PORTRAITS + 6 * slot, struct.pack('<3h', cache['ids'][slot], cache['states'][slot], cache['seconds'][slot]))
        self.w(PORTRAIT_CURSOR, struct.pack('<i', cache['cursor']))
        self.w(0x800286cc, returning(0)); self.w(0x8007f814, SCREEN_STUB); self.w(0x8007f8dc, RECORD)
        self.w(0x80062590, struct.pack('<3I', *case['characters'])); self.w(0x800b21d6, struct.pack('<H', case['transition'][1]))
        for actor, entity in enumerate(case['entities']):
            self.w(ACTORS + actor * 0x5c + 0x4c, struct.pack('<I', ENTITIES + actor * 0x200))
            self.write_entity(ENTITIES + actor * 0x200, entity)
            self.w(ENTITIES + actor * 0x200 + 0x20, struct.pack('<3i', *case['positions'][actor]))
            self.w(ENTITIES + actor * 0x200 + 0x104, struct.pack('<2H', *case['directions'][actor]))
            if 'rotation' in case: self.w(ACTORS + actor * 0x5c + 0x52, struct.pack('<H', case['rotation'][actor]))
            if 'stuck' in case: self.w(ENTITIES + actor * 0x200 + 0x68, struct.pack('<4h', *case['stuck'][actor]))
        battle = case.get('battle', BATTLE_DEFAULTS)
        self.w(0x800b2356, bytes([battle['scripted']]))
        for address in (0x8005954c, 0x80059508, 0x800594f8): self.w(address, b'\xee')
        self.w(0x800adb88, struct.pack('<I', case.get('battle_requested', 0))); self.w(0x800adb18, struct.pack('<I', 0))
        self.w(0x8005a39c, struct.pack('<I', CAMPAIGN)); self.w(CAMPAIGN + 0x22b1, bytes(battle['mounts']))
        for (address, kind), value in zip(MENU_WORDS, case.get('menus', MENU_DEFAULTS)): self.w(address, struct.pack(kind, value))
        if 'title' in case:
            for (address, kind), value in zip(TITLE_WORDS, case['title']): self.w(address, struct.pack(kind, value))
            self.w(DIRECTORY, struct.pack('<61h', *case['directories'])); self.w(0x8004fdf4, struct.pack('<I', DIRECTORY))
        for address, kind, value in case.get('mem', []): self.w(address, struct.pack('<' + kind, value))   # single words (MEM_WORDS)
        cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.reg_write(UC_MIPS_REG_RA, RETURN)
        cpu.emu_start(self.table[code[0]], RETURN, count=200000)
        if cpu.reg_read(UC_MIPS_REG_PC) != RETURN: raise RuntimeError(f"handler for {code[0]:02x} did not return")
        launch = dict(mode=self.r(0x8005954c, 1)[0], formation=self.r(0x80059508, 1)[0], music=self.r(0x800594f8, 1)[0],
                      requested=struct.unpack('<I', self.r(0x800adb88, 4))[0], change=struct.unpack('<I', self.r(0x800adb18, 4))[0], mounts=list(self.r(CAMPAIGN + 0x22b1, 3)))
        menus = [struct.unpack('<i', self.r(0x800adb64, 4))[0]] + [struct.unpack(kind, self.r(address, struct.calcsize(kind)))[0] for address, kind in MENU_WORDS]
        result = {}
        if 'mem' in case: result |= dict(mem=[struct.unpack('<' + kind, self.r(address, struct.calcsize(kind)))[0] for address, kind, _ in case['mem']])
        if 'title' in case: result |= dict(title=[struct.unpack(kind, self.r(address, struct.calcsize(kind)))[0] for address, kind in TITLE_WORDS])
        if 'lights' in case: result |= dict(lights=self.r(LIGHTS, LIGHTS_SIZE).hex(), words21a0=self.r(WORDS21A0, 12).hex())
        if 'seed' in case: result |= dict(seed=struct.unpack('<I', self.r(SEED, 4))[0])
        if 'walk_saved' in case: result |= dict(walk_saved=struct.unpack('<I', self.r(0x800b2350, 4))[0])
        if 'distance' in case: result |= dict(distance=self.r(0x800b22e2, 0x58).hex())
        if 'actor_colours' in case: result |= dict(actor_colours=[list(self.r(ENTITIES + a * 0x200 + 0xfc, 6)) for a in range(ACTOR_COUNT)])
        if 'margins' in case: result |= dict(margins=list(struct.unpack('<2i', self.r(0x800c3a5c, 8))))
        if 'words' in case: result |= dict(words=dict(lock=struct.unpack('<H', self.r(CAMPAIGN + 0x2318, 2))[0], steps=list(struct.unpack('<3h', self.r(0x800b21ae, 6))), flags=self.r(0x800b21d2, 1)[0], w233c=struct.unpack('<h', self.r(0x800b233c, 2))[0], travel=struct.unpack('<H', self.r(CAMPAIGN + 0x1834, 2))[0], yggdrasil=list(struct.unpack('<4H', self.r(CAMPAIGN + 0x182c, 8)))))
        if 'commands' in case: result |= dict(commands=[struct.unpack('<H', self.r(CAMPAIGN + 0x16da + id * 0x20, 2))[0] for id in range(11)])
        if 'draw' in case: result |= dict(draw=list(struct.unpack('<h', self.r(0x800b21d4, 2))) + list(struct.unpack('<3h', self.r(0x800b2184, 6))))
        if 'resume' in case: result |= dict(resume=list(struct.unpack('<5H', self.r(CAMPAIGN + 0x231a, 10))), frozen=self.r(0x800b02c8, 1)[0])
        if 'campaign' in case:
            records = [list(struct.unpack('<4H', self.r(CAMPAIGN + 0x26c + id * 0xa4 + 0x4c, 8))) + [struct.unpack('<b', self.r(CAMPAIGN + 0x26c + id * 0xa4 + 0xa0, 1))[0]] + list(self.r(CAMPAIGN + 0x26c + id * 0xa4 + 0x77, 2)) for id in range(11)]
            result |= dict(campaign=dict(gold=struct.unpack('<i', self.r(CAMPAIGN + 0x1924, 4))[0], recruited=struct.unpack('<H', self.r(CAMPAIGN + 0x1d30, 2))[0], frame=struct.unpack('<H', self.r(CAMPAIGN + 0x1d32, 2))[0],
                                         music_step=struct.unpack('<i', self.r(0x8004f308, 4))[0], records=records,
                                         gears=[list(struct.unpack('<2H', self.r(CAMPAIGN + 0x978 + g * 0xa4 + 0x38, 4))) for g in range(20)],
                                         gear_hp=[list(struct.unpack('<2I', self.r(CAMPAIGN + 0x978 + g * 0xa4 + 0x60, 8))) for g in range(20)],
                                         items=[[list(pair) for pair in zip(self.r(CAMPAIGN + ids, size), self.r(CAMPAIGN + counts, size))] for ids, counts, size in ITEM_BANKS]))
        if 'particles' in case:
            kind, a0, a1, done = struct.unpack('<4i', self.r(STUB + GROUP_STUB, 16))
            result = dict(particles=self.r(PARTICLES, PARTICLES_SIZE).hex(), selection=list(struct.unpack('<5i', self.r(SELECTION, 20))),
                          bank_actor=struct.unpack('<i', self.r(BANK_ACTOR, 4))[0], word44=struct.unpack('<i', self.r(WORD44, 4))[0], group=[kind, a0, a1 & 0xff] if done else None)
        return result | dict(menus=menus, battle=launch, directions=[list(struct.unpack('<2H', self.r(ENTITIES + a * 0x200 + 0x104, 4))) for a in range(ACTOR_COUNT)], vars=self.r(VARS, 0x800).hex(), entities=[self.read_entity(ENTITIES + a * 0x200) for a in range(ACTOR_COUNT)],
                    windows=[{name: struct.unpack('<' + kind, self.r(WINDOWS + i * 0x498 + offset, struct.calcsize(kind)))[0] for name, offset, kind in WINDOW_FIELDS} for i in range(4)],
                    portraits=dict(ids=[struct.unpack('<h', self.r(PORTRAITS + 6 * k, 2))[0] for k in range(3)], states=[struct.unpack('<h', self.r(PORTRAITS + 6 * k + 2, 2))[0] for k in range(3)],
                                   seconds=[struct.unpack('<h', self.r(PORTRAITS + 6 * k + 4, 2))[0] for k in range(3)], cursor=struct.unpack('<i', self.r(PORTRAIT_CURSOR, 4))[0]),
                    uploads=struct.unpack('<I', self.r(STUB + 0x70, 4))[0],
                    colours=[[list(self.r(LINE_PRIMS + i * 0x180 + line * 0x60 + 4 + 0x14 * k, 3)) for line in range(4) for k in range(4)] for i in range(4)],
                    mask=struct.unpack('<H', self.r(0x800b2174, 2))[0], opened=struct.unpack('<I', self.r(0x800c4268, 4))[0],
                    request=list(struct.unpack('<11i', self.r(STUB + 0x20, 44))) if struct.unpack('<I', self.r(STUB + 0x60, 4))[0] else None,
                    transition=[struct.unpack('<I', self.r(0x800b217c, 4))[0], struct.unpack('<H', self.r(0x800b21d6, 2))[0]], 
                    accumulated=struct.unpack('<H', self.r(0x800afc6c, 2))[0], yielded=struct.unpack('<I', self.r(0x800b00c0, 4))[0], ended=struct.unpack('<I', self.r(0x800affec, 4))[0],
                    camera=self.r(CAMERA, CAMERA_SIZE).hex(), screen=self.r(SCREEN, SCREEN_SIZE).hex(), release=struct.unpack('<I', self.r(RELEASE, 4))[0], budget=struct.unpack('<I', self.r(BUDGET, 4))[0], projection=self.projection, hold=struct.unpack('<h', self.r(HOLD, 2))[0], switches=list(self.r(SWITCHES, 2)), lifecycle=self.r(LIFECYCLE, LIFECYCLE_SIZE).hex(), ambient=list(self.r(AMBIENT, 3)), field=struct.unpack('<i', self.r(FIELD, 4))[0], style=[struct.unpack('<i', self.r(a, 4))[0] for a in STYLE], track_height=self.r(TRACK_HEIGHT, 1)[0], camera_actor=struct.unpack('<H', self.r(CAMERA_ACTOR, 2))[0], warp=self.r(WARP, WARP_SIZE).hex(), stuck=[list(struct.unpack('<4h', self.r(ENTITIES + a * 0x200 + 0x68, 8))) for a in range(ACTOR_COUNT)], fade=[struct.unpack('<i', self.r(FADE[0], 4))[0], struct.unpack('<h', self.r(FADE[1], 2))[0]], motion=[list(struct.unpack('<7i', self.r(ENTITIES + a * 0x200 + 0x30, 28))) for a in range(ACTOR_COUNT)], object=[list(struct.unpack('<3i', self.r(OBJECTS + a * 0x40 + 0xc, 12))) for a in range(ACTOR_COUNT)])

    def write_entity(self, base, e):
        self.w(base, struct.pack('<I', e['flags0'])); self.w(base + 4, struct.pack('<I', e['flags4']))
        self.w(base + 0x78, struct.pack('<4H', *e['stack']))
        for i, s in enumerate(e['slots']):
            self.w(base + 0x8c + 8 * i, struct.pack('<HBBI', s['pc'], s['counter'], s['script'], s['flags']))
        self.w(base + 0xcc, struct.pack('<HBB', e['pc'], e['current'], e['waited']))
        self.w(base + 0x12c, struct.pack('<I', e['flags12c']))
        self.w(base + 0x80, struct.pack('<4B', e['portrait'], e['choice'], e['ww'], e['wh'])); self.w(base + 0x84, struct.pack('<I', e['wflags'])); self.w(base + 0x88, struct.pack('<hh', e['wx'], e['wy']))

    def read_entity(self, base):
        flags0, flags4 = struct.unpack('<2I', self.r(base, 8))
        stack = list(struct.unpack('<4H', self.r(base + 0x78, 8)))
        slots = []
        for i in range(8):
            pc, counter, script, flags = struct.unpack('<HBBI', self.r(base + 0x8c + 8 * i, 8))
            slots.append(dict(pc=pc, counter=counter, script=script, flags=flags))
        pc, current, waited = struct.unpack('<HBB', self.r(base + 0xcc, 4))
        flags12c, = struct.unpack('<I', self.r(base + 0x12c, 4))
        portrait, choice, ww, wh = struct.unpack('<4B', self.r(base + 0x80, 4)); wflags, = struct.unpack('<I', self.r(base + 0x84, 4)); wx, wy = struct.unpack('<hh', self.r(base + 0x88, 4))
        return dict(flags0=flags0, flags4=flags4, stack=stack, slots=slots, pc=pc, current=current, waited=waited, flags12c=flags12c, portrait=portrait, choice=choice, ww=ww, wh=wh, wflags=wflags, wx=wx, wy=wy)


def no_placement3(value):
    # Placement 3 ((flags >> 4) & 3) makes 8009c5a8 read an unset stack word for x (8009ca64); the runtime rejects it.
    return value & ~0x10 if (value >> 4) & 3 == 3 else value


def random_window(rng):
    used = rng.random() < 0.5
    return dict(flags=rng.choice([0, 1, 0x81, 0xc1, rng.randrange(0x10000)]), closing=rng.choice([0, 0, 1]), age=rng.randrange(0, 20) if used else 0xffff,
                state=rng.randrange(1, 0x8000), owner=rng.choice([0, 1, 2, 3, -1]) if used else rng.choice([-1, 0]), actor=rng.randrange(ACTOR_COUNT),
                lines=rng.choice([0, 1, 2, 4]), text_flags=rng.choice([0, 8, 0xc, 4, 0x204, rng.randrange(0x10000)]), stop=rng.choice([0, 1, 1, 2, 3]), end=rng.choice([0, 0, 1]),
                timer=rng.choice([0, 0, 1, 30]), choice=rng.choice([-1, -1, 0]), first=rng.randrange(16), count=rng.randrange(16), cursor=rng.randrange(16),
                pshown=rng.choice([0, 1]), portrait=rng.choice([0x80, rng.randrange(6)]))


def random_block(rng):
    # u32 last index, u16 offsets, then a (width, height) pair per message (8003373c / 80033760 read only those).
    count = 12
    block = bytearray(struct.pack('<I', count - 1)) + bytes(count * 2)
    for _ in range(count): block += bytes([rng.choice([1, 8, 0x14, 0x20, 0x30, rng.randrange(256)]), rng.choice([1, 2, 3, 4, rng.randrange(256)])])
    return bytes(block) + bytes(16)


def variable(rng):
    return rng.randrange(0, 0x400) * 2


def random_slot(rng, free_bias=0.5):
    priority = 0xf if rng.random() < free_bias else rng.randrange(0, 8)
    flags = rng.randrange(0, 1 << 16) | (rng.randrange(0, 3) << 16) | (priority << 18) | ((rng.random() < 0.2) << 22)
    return dict(pc=rng.randrange(0, 0x400), counter=rng.choice([0, 0, 1, 2, 5]), script=rng.choice([0xff, 0xff, rng.randrange(32)]), flags=flags)


def random_entity(rng):
    # +0 bit 0 and the +4 bits the handlers' masks clear (0x800 .. 0x2000000) vary too: a mask that clears one bit too many
    # (-0x301 read as ~0x301) shows.
    high = 0
    if rng.random() < 0.5:
        for bit in (0x800, 0x1000, 0x2000, 0x10000, 0x20000, 0x80000, 0x200000, 0x1000000, 0x2000000): high |= bit if rng.random() < 0.3 else 0
    return dict(flags0=rng.randrange(1 << 32), flags4=(0x100000 if rng.random() < 0.1 else 0) | rng.randrange(0, 0x800) | high, stack=[rng.randrange(0x400) for _ in range(4)],
                slots=[random_slot(rng) for _ in range(8)], pc=START, current=rng.randrange(8), waited=rng.randrange(8),
                flags12c=rng.randrange(0, 4) << 6, portrait=rng.choice([0xff, 0xff, rng.randrange(6), rng.randrange(6), rng.randrange(90)]), choice=rng.randrange(256), ww=rng.choice([0, 0, rng.randrange(256)]), wh=rng.choice([0, 0, rng.randrange(256)]), wflags=no_placement3(rng.choice([0, rng.randrange(0x100), rng.randrange(1 << 32)])), wx=rng.choice([0, 0, rng.randrange(-0x8000, 0x8000)]), wy=rng.choice([0, 0, rng.randrange(-0x8000, 0x8000)]))


def item_bank(rng, size):
    # Slots as the inventory holds them: item 0 / count 0 empty, else an id 1..255 with 1..99 (some at 99), each id once;
    # sometimes full.
    ids = rng.sample(range(1, 256), min(size, 255)); full = rng.random() < 0.1
    bank = []
    for index in range(size):
        if full or rng.random() < 0.5: bank.append([ids[index], rng.choice([1, 2, 50, 98, 99])])
        elif rng.random() < 0.2: bank.append([ids[index], 0])   # an id left with no count
        else: bank.append([0, 0])
    return bank


def instruction(rng, op):
    def u16(v): return struct.pack('<H', v & 0xffff)
    def operand(): return u16(rng.randrange(-0x8000, 0x8000)) if rng.random() < 0.5 else u16(variable(rng))
    if op == 0x146: return bytes([0xfe, 0x46, rng.choice([0, 0, 1, 0xff, rng.randrange(256)])])
    if op == 0x15f: return bytes([0xfe, 0x5f, rng.choice([0, 1, 2, 3, rng.randrange(256)])]) + b''.join(literal_or_variable(rng, [0, 0x40, 0x80, 0xff, 0x7fff]) for _ in range(3))
    if op == 0x19a: return bytes([0xfe, 0x9a, rng.choice([0, 1, 2, 3, rng.randrange(256)]), rng.choice([0, 1, 2, 3, 0xff, 0xfe, 0xfb])]) + b''.join(literal_or_variable(rng, [0, 0x40, 0x80, 0xff, 0x7fff]) for _ in range(3))
    if op == 0x02:
        control = rng.choice([0x00, 0x40, 0x80, 0xc0, 0x10]) | rng.randrange(0, 12)
        a = variable(rng) if control & 0x80 == 0 else rng.randrange(0x10000)
        b = variable(rng) if control & 0xc0 in (0x00, 0x80) else rng.randrange(0x10000)
        return bytes([op]) + u16(a) + u16(b) + bytes([control]) + u16(rng.randrange(0x400))
    if op in (0x6d, 0x6e):
        flags = rng.randrange(256)
        return bytes([op]) + u16(variable(rng)) + (struct.pack('<h', rng.randrange(-0x2000, 0x2000)) if flags & 0x40 else u16(variable(rng))) + (struct.pack('<h', rng.randrange(-0x8000, 0x8000)) if flags & 0x20 else u16(variable(rng))) + bytes([flags])
    if op == 0xfb: return bytes([op]) + u16(rng.randrange(0x800) << 4 | rng.randrange(16)) + u16(rng.randrange(0x400))
    if op in (0x01, 0x05): return bytes([op]) + u16(rng.randrange(0x400))
    if op == 0x06: return bytes([op]) + u16(rng.randrange(0x400)) + bytes(2)
    if op in (0x07, 0x08, 0x09): return bytes([op, rng.choice([0, 1, 2, 3, 0xff, 0xfe, 0xfb]), rng.randrange(256)])
    if op == 0x26: return bytes([op]) + (u16(0x8000 | rng.randrange(0, 8)) if rng.random() < 0.7 else u16(variable(rng)))
    if op in (0x36, 0x37, 0x3c, 0x3d): return bytes([op]) + u16(variable(rng))
    if op in (0x35, 0x38, 0x39, 0x3a, 0x3b, 0x3e, 0x3f, 0x40, 0xde, 0xdf):
        flags = rng.choice([0x40, 0x00]) | rng.randrange(0, 0x40) | (rng.randrange(2) << 7)
        second = u16(rng.randrange(-0x8000, 0x8000)) if flags & 0x40 else u16(variable(rng))
        return bytes([op]) + u16(variable(rng)) + second + bytes([flags])
    if op in (0x41, 0x42): return bytes([op]) + u16(variable(rng)) + (u16(0x8000 | rng.randrange(0, 40)) if rng.random() < 0.7 else u16(variable(rng)))
    if op == 0x87: return bytes([op]) + (u16(0x8000 | rng.randrange(0, 0x8000)) if rng.random() < 0.7 else u16(variable(rng)))
    if op == 0x88: return bytes([op]) + u16(variable(rng))
    if op in (0x84, 0x85, 0x86): return bytes([op]) + (u16(0x8000 | rng.randrange(0, 0x8000)) if rng.random() < 0.7 else u16(variable(rng))) + u16(rng.randrange(0x400))
    if op in (0x00, 0x04, 0x0d, 0x13, 0xfd, 0xff, 0x2a, 0x2b, 0xcd, 0xce, 0xc6): return bytes([op])
    if op in (0x31, 0x32, 0xe2, 0xe3): return bytes([op]) + u16(rng.choice([1 << rng.randrange(16), rng.randrange(0x10000)])) + u16(rng.randrange(0x400))
    if op == 0x33: return bytes([op])
    if op == 0x1f: return bytes([op, rng.randrange(256)])
    if op == 0x20: return bytes([op]) + (u16(0x8000 | rng.randrange(0, 0x8000)) if rng.random() < 0.7 else u16(variable(rng)))
    if op == 0xcf: return bytes([op] + [rng.randrange(256) for _ in range(4)])
    if op == 0xd0: return bytes([op]) + b''.join(u16(0x8000 | rng.randrange(0, 0x8000)) if rng.random() < 0.6 else u16(variable(rng)) for _ in range(5))
    if op == 0xf4: return bytes([op, rng.choice([0, 0, 1, rng.randrange(256)])])
    if op == 0x9c: return bytes([op])
    if op == 0xa9: return bytes([op, rng.choice([0x02, 0x13, 0x24, 0x01, rng.randrange(256)])])
    if op in (0xd2, 0xf5, 0xd3, 0x03): return bytes([op]) + u16(rng.randrange(0, 12)) + bytes([no_placement3(rng.choice([0, 0, rng.randrange(256), rng.choice([0x10, 0x20, 0x40, 0x04, 0x08, 0x02, 0x12, 0x22])]))])
    if op in (0xd4, 0xfc): return bytes([op, rng.choice([0, 1, 2, 3, 0xff, 0xfb])]) + u16(rng.randrange(0, 12)) + bytes([no_placement3(rng.choice([0, 0, rng.randrange(256), rng.choice([0x10, 0x20, 0x40, 0x04, 0x08, 0x02])]))])
    if op == 0x10d: return bytes([0xfe, 0x0d]) + (u16(0x8000 | rng.choice([0xfc, 0xfd, 0xfe, 0xff, rng.randrange(0x100), rng.randrange(0x8000)])) if rng.random() < 0.7 else u16(variable(rng)))
    if op == 0xd6: return bytes([op]) + (u16(0x8000 | rng.choice([0, 1, 2, 3, rng.randrange(0x8000)])) if rng.random() < 0.7 else u16(variable(rng)))
    if op == 0x107: return bytes([0xfe, 0x07, rng.choice([0, 1, 2, rng.randrange(256)])])
    if op in PARTICLE_OPS: return particle_instruction(rng, op)
    if op == 0x43: return bytes([op]) + u16(variable(rng))
    if op == 0xa8: return bytes([op]) + u16(variable(rng)) + (u16(0x8000 | rng.choice([0, 1, 7, 100, 0x7fff])) if rng.random() < 0.7 else u16(variable(rng)))
    if op == 0x92: return bytes([op])
    if op == 0x17f: return bytes([0xfe, 0x7f])
    if op == 0x116: return bytes([0xfe, 0x16])   # free the movement zone buffer (+0x114) when +0x12c bit 0x1000 says it is held
    if op == 0x10c: return bytes([0xfe, 0x0c]) + b''.join(u16(rng.randrange(0x10000)) for _ in range(6))
    if op in (0x13d, 0x13e):
        flags = rng.randrange(0x100); row = rng.choice([0, 1, 2, 3, 4, 9])
        return bytes([0xfe, op & 0xff]) + (struct.pack('<h', row) if flags & 0x80 else u16(variable(rng))) + b''.join(struct.pack('<h', rng.randrange(-0x1000, 0x1000)) if flags & m else u16(variable(rng)) for m in (0x40, 0x20, 0x10)) + bytes([flags])
    if op in CAMERA_OPS or op in CONTROL_OPS or op in WORD_OPS: return camera_instruction(rng, op)
    if op == 0x71: return bytes([op]) + literal_or_variable(rng, list(range(16)) + [0x123])
    if op == 0x184:
        destination = struct.pack('<H', 0xffff) if rng.random() < 0.4 else literal_or_variable(rng, [2, 15, 70, 0x200])
        return bytes([0xfe, 0x84]) + literal_or_variable(rng, list(range(16))) + bytes(2) + destination + literal_or_variable(rng, [0, 1, 3, 7])
    if op in (0x141, 0x142): return bytes([0xfe, op & 0xff]) + struct.pack('<H', 0x8000 | rng.randrange(0, 6))
    if op in (0x155, 0x1da, 0x157, 0x187): return bytes([0xfe, op & 0xff])
    if op in (0x158, 0x159, 0x15a, 0x156, 0x1b7): return bytes([0xfe, op & 0xff]) + literal_or_variable(rng, [0, 1, 7, 29, 39, 0x7fff])
    if op == 0x199: return bytes([0xfe, 0x99, rng.choice([0, 1, rng.randrange(256)])])
    if op in (0x1e0, 0x186): return bytes([0xfe, op & 0xff, rng.choice([0, 1, rng.randrange(256)])])
    if op == 0x1cd: return bytes([0xfe, 0xcd]) + struct.pack('<H', variable(rng))
    if op == 0x183: return bytes([0xfe, 0x83]) + literal_or_variable(rng, [1, 3, 0x81, 0])
    if op == 0x1cf: return bytes([0xfe, 0xcf]) + literal_or_variable(rng, [2, 70, 0x200, 0x4046]) + literal_or_variable(rng, [0, 1, 3])
    if op in TRIGGER_OPS: return bytes([op, 0]) + u16(rng.randrange(0x10000))   # quad index set by the case
    if 0x130 <= op <= 0x137:
        mask = rng.choice([1 << rng.randrange(16), rng.randrange(0x10000), 0])
        return bytes([0xfe, op & 0xff]) + u16(mask) + (bytes([rng.choice([0, 1, 2, 3, 0xfb])]) if op >= 0x134 else b'') + u16(rng.randrange(0x10000))
    if op == 0x188:
        flags = rng.choice([0xff, rng.randrange(256) | 0x80])
        values = [struct.pack('<h', rng.randrange(3))] + [struct.pack('<h', rng.randrange(-0x1000, 0x1000)) for _ in range(7)]
        return bytes([0xfe, 0x88]) + b''.join(v if flags & m else u16(variable(rng)) for v, m in zip(values, (0x80, 0x40, 0x20, 0x10, 8, 4, 2, 1))) + bytes([flags])
    if op == 0x189:
        flags = rng.choice([0xf0, rng.randrange(256) | 0x80])
        values = [struct.pack('<h', rng.randrange(3))] + [struct.pack('<h', rng.randrange(-0x1000, 0x1000)) for _ in range(3)]
        return bytes([0xfe, 0x89]) + b''.join(v if flags & m else u16(variable(rng)) for v, m in zip(values, (0x80, 0x40, 0x20, 0x10))) + bytes([flags, rng.choice([0, 1, 2, 3, 0xfb])])
    if op == 0x174: return bytes([0xfe, 0x74]) + u16(variable(rng))
    if op == 0xa6: return bytes([op]) + literal_or_variable(rng, [0, 1, 2, 5, 0x7fff])
    if op == 0x11d or op == 0x148:
        flags = rng.randrange(256)
        return bytes([0xfe, op & 0xff]) + b''.join(struct.pack('<h', rng.randrange(-0x8000, 0x8000)) if flags & mask else struct.pack('<H', variable(rng)) for mask in (0x80, 0x40, 0x20)) + bytes([flags])
    if op == 0x170: return bytes([0xfe, 0x70]) + literal_or_variable(rng, [0, 0x80, 0x81, 0xff, 0x7fff])
    if op == 0x19f: return bytes([0xfe, 0x9f, rng.choice([0, 0, 1, 2, 0xff])]) + literal_or_variable(rng, [0, 1, 2, 5, 10, 0xfc, 0xfd, 0xfe, 0xff])
    if op == 0xd5: return bytes([op]) + struct.pack('<H', rng.choice([0, 0xffff, 0xfff9, 0x7ff9, rng.randrange(0x10000)]))
    if op == 0xca:
        flags = rng.randrange(256)
        return bytes([op]) + struct.pack('<H', variable(rng)) + b''.join(struct.pack('<h', rng.randrange(-0x8000, 0x8000)) if flags & mask else struct.pack('<H', variable(rng)) for mask in (0x40, 0x20)) + bytes([flags])
    if op == 0x1bc:
        flags = rng.choice([0x80, 0, rng.randrange(256)])
        return bytes([0xfe, 0xbc]) + (struct.pack('<h', rng.choice([0, 0x4000, 1, -1, 0x7fff])) if flags & 0x80 else struct.pack('<H', variable(rng))) + bytes([flags])
    if op == 0x1ba:
        flags = rng.choice([0xf0, 0, rng.randrange(256)])
        return bytes([0xfe, 0xba]) + b''.join(struct.pack('<h', rng.randrange(-0x8000, 0x8000)) if flags & mask else struct.pack('<H', variable(rng)) for mask in (0x80, 0x40, 0x20, 0x10)) + bytes([flags])
    if op == 0x1de: return bytes([0xfe, 0xde]) + literal_or_variable(rng, list(range(11))) + literal_or_variable(rng, [0, 1, 0x8000 - 1, 0x10, rng.randrange(0x8000)])
    if op == 0x176:
        flags = rng.choice([0x78, 0, rng.randrange(256)])
        return bytes([0xfe, 0x76]) + struct.pack('<H', variable(rng)) + b''.join(struct.pack('<h', rng.choice([rng.randrange(-0x1000, 0x1000), rng.randrange(-0x400, 0x400)])) if flags & mask else struct.pack('<H', variable(rng)) for mask in (0x40, 0x20, 0x20, 0x10, 8, 8)) + bytes([flags])
    if op == 0x49:   # a halfword of the script near the instruction (its own bytes) or anywhere in the case's 0x400-byte body
        base = rng.choice([START, START + 1, START + 5, rng.randrange(0, 0x3f0)]); index = rng.randrange(0, 8)
        return bytes([0x49]) + struct.pack('<HH', base - index if base >= index else base, variable(rng)) + (struct.pack('<H', 0x8000 | index) if base >= index else struct.pack('<H', 0x8000)) + bytes([rng.choice([0, 0, 1, 0xff])])
    if op == 0x15c: return bytes([0xfe, 0x5c, rng.choice([3, 5, 0x80, 0xff, rng.randrange(3, 256)])])   # the modes without a branch (800a10a0 / 800a10b4)
    if op == 0x1d2: return bytes([0xfe, 0xd2]) + struct.pack('<H', rng.randrange(0x10000))
    if op == 0xa5: return bytes([op]) + struct.pack('<H', variable(rng))
    if op == 0x18d: return bytes([0xfe, 0x8d]) + literal_or_variable(rng, [0, 1, 4, 12, 0x7fff])
    if op == 0x122: return bytes([0xfe, 0x22]) + struct.pack('<H', variable(rng))
    if op == 0x16a: return bytes([0xfe, 0x6a]) + literal_or_variable(rng, [0, 0x720, 0xfff, 0x7fff, 100])
    if op == 0x16f:
        flags = rng.randrange(256)
        return bytes([0xfe, 0x6f]) + b''.join(struct.pack('<h', rng.randrange(-0x8000, 0x8000)) if flags & mask else struct.pack('<H', variable(rng)) for mask in (0x80, 0x40, 0x20)) + bytes([flags])
    if op == 0x18e: return bytes([0xfe, 0x8e]) + literal_or_variable(rng, [0, 16, 32, 0x7fff]) + literal_or_variable(rng, [0, 16, 32])
    if op in (0x169, 0x16b): return bytes([0xfe, op & 0xff]) + (u16(variable(rng)) if op == 0x169 else literal_or_variable(rng, [0, 40, 60, 120, 300])) + struct.pack('<H', 0x8000 | rng.choice([0, 1, 5, 10, 0xfc, 0xfd, 0xfe, 0xff]))
    if op == 0x56:
        flags = rng.choice([0xf0, 0x00, rng.randrange(256)])
        return bytes([op]) + b''.join(struct.pack('<H', rng.choice(values)) if flags & mask else u16(variable(rng)) for mask, values in ((0x80, [0x400, 0x4400]), (0x40, [0, 1, 9]), (0x20, [0xffff, 0, 0x400, 0xc00]), (0x10, [0, 1, 3]))) + bytes([flags])
    if op == 0x102: return bytes([0xfe, 0x02, rng.choice([0, 1, 2, 3, 0xfb, 0xff])]) + u16(rng.randrange(0x10000))
    if op == 0x8a: return bytes([op, rng.choice([0, 1, 2, 3, 0xfb, 0xff])]) + u16(rng.randrange(0x10000))
    if op in (0x13a, 0x13b): return bytes([0xfe, op & 0xff]) + literal_or_variable(rng, [0, 1, 5, 10, 11, 0xfc, 0xfd, 0xfe, 0xff])
    if op in (0x10a, 0x10b): return bytes([0xfe, op & 0xff]) + u16(variable(rng) << 4 | rng.randrange(16))
    if op == 0x1a4: return bytes([0xfe, 0xa4])
    if op == 0x8e: return bytes([op]) + struct.pack('<I', rng.choice([0, 1, 50, 9999999, rng.randrange(1 << 32)])) + u16(rng.randrange(0x10000))
    if op in (0x34, 0x8d): return bytes([op]) + literal_or_variable(rng, [1, 5, 0x105, 0x1ff, 0x210, 0x301, 0x4ff, 0x500]) + (u16(variable(rng)) if op == 0x34 else b'')
    if op == 0x7b:
        flags = rng.choice([0, 0x80]) | rng.randrange(4)
        return bytes([op]) + (struct.pack('<h', rng.choice([0, 1, 10, 500, -20])) if flags & 0x80 else u16(variable(rng))) + bytes([flags])
    if op == 0x8b: return bytes([op]) + literal_or_variable(rng, [1, 5, 0x105, 0x1ff, 0x210, 0x301, 0x4ff, 0x500, 0x7fff]) + u16(rng.randrange(0x10000))
    if op == 0x1c7: return bytes([0xfe, 0xc7]) + struct.pack('<H', 0x8000 | rng.choice([0, 1, 2, 5, 10, 0xfc, 0xfd, 0xfe, 0xff])) + struct.pack('<H', variable(rng))
    if op == 0x1ac:
        flags = rng.choice([0x80, 0, 0x81, 0x82, 0x83, rng.randrange(256)])
        return bytes([0xfe, 0xac]) + (struct.pack('<h', rng.choice([0, 1, 50, 9999, -5])) if flags & 0x80 else struct.pack('<H', variable(rng))) + bytes([flags])
    if op == 0x8c: return bytes([op]) + literal_or_variable(rng, [1, 5, 0x105, 0x1ff, 0x210, 0x301, 0x4ff, 0x500, 0x7fff])
    if op in (0x8f, 0x90): return bytes([op]) + literal_or_variable(rng, [0, 1, 100, 5000, 0x7fff])
    if op in (0x79, 0x7a): return bytes([op])
    if op == 0xb9: return bytes([op, rng.choice([0, 1, 5, 10, 11, 12, 15, rng.randrange(256)])]) + u16(rng.randrange(0x10000))
    if op in (0xba, 0xbb): return bytes([op, rng.choice([0, 1, 5, 10, 11, rng.randrange(256)])])
    if op == 0x1a1: return bytes([0xfe, 0xa1]) + struct.pack('<H', 0x8000 | rng.randrange(11)) + literal_or_variable(rng, [0, 1, 7, 19, 0xff, 0x7fff])
    if op == 0x1a2: return bytes([0xfe, 0xa2])
    raise ValueError(op)


def literal_or_variable(rng, literals):
    return struct.pack('<H', 0x8000 | rng.choice(literals)) if rng.random() < 0.7 else struct.pack('<H', variable(rng))


def camera_instruction(rng, op):
    def word(): return struct.pack('<H', rng.randrange(0x10000))
    def point():
        flags = rng.randrange(256)
        return b''.join(struct.pack('<h', rng.randrange(-4000, 4000)) if flags & mask else struct.pack('<H', variable(rng)) for mask in (0x80, 0x40, 0x20)) + bytes([flags])
    if op == 0xb6: return bytes([op]) + literal_or_variable(rng, [0, 0x100, 0x200, 0x7fff, 1]) + literal_or_variable(rng, [0, 0, 1, 5, 30, 0x7fff])
    if op == 0xa0: return bytes([op]) + literal_or_variable(rng, list(range(16))) + literal_or_variable(rng, [0, 10, 30, 45, 60]) + literal_or_variable(rng, [1, 0x100, 0x200, 0x300])
    if op in (0x99, 0x60, 0x64, 0xab, 0x76, 0x77): return bytes([op])
    if op == 0x9a: return bytes([op]) + literal_or_variable(rng, [0, 1, 4, 12])
    if op == 0x9b: return bytes([op]) + literal_or_variable(rng, [0, 1, 8, 12]) + literal_or_variable(rng, [0, 1, 8, 12])
    if op in (0x61, 0x63, 0x65, 0xa3): return bytes([op]) + point()
    if op in (0x62, 0x66): return bytes([op, rng.choice([0, 1, 2, 3, 0xfb, 0xff, 0xfe, 0xfd])])
    if op == 0xac:
        kind = rng.choice([0, 1, 2, 3, 4, 7]) | rng.choice([0, 0x80])
        if kind & 0xf in (2, 3): return bytes([op, kind]) + struct.pack('<H', 0x8000 | rng.randrange(1, 300))
        return bytes([op, kind]) + literal_or_variable(rng, [0, 1, 15, 30, 100])
    if op == 0xef: return bytes([op]) + literal_or_variable(rng, [0, 1, 2, 3])
    if op in (0xad, 0xae, 0xf0, 0xf3): return bytes([op]) + struct.pack('<3H', variable(rng), variable(rng), variable(rng))
    if op in (0x1a8, 0x1a9): return bytes([0xfe, op & 0xff]) + struct.pack('<3H', variable(rng), variable(rng), variable(rng))
    if op in (0xaf, 0xb0, 0xb1):
        mode = rng.choice([0, 0, 1, 0x40])
        return bytes([op]) + (struct.pack('<H', variable(rng)) if mode == 0 else word()) + bytes([mode])
    if op == 0x16d: return bytes([0xfe, 0x6d])
    if op == 0x16e: return bytes([0xfe, 0x6e]) + (struct.pack('<h', rng.randrange(-0x1000, 0x1000)) + bytes([0x80]) if rng.random() < 0.6 else struct.pack('<H', variable(rng)) + bytes([0]))
    if op == 0xf1: return bytes([op]) + literal_or_variable(rng, [0, 1, 2, 3]) + b''.join(literal_or_variable(rng, [0, 0x40, 0xff]) for _ in range(3)) + struct.pack('<H', 0x8000 | rng.randrange(1, 60))
    if op == 0xe7: return bytes([op]) + b''.join(literal_or_variable(rng, [0, 0x40, 0xff, 0x1ff]) for _ in range(3))
    if op == 0x9d: return bytes([op]) + literal_or_variable(rng, [0x1000, 0x800, 0x2000, 0]) + bytes([rng.choice([0, 1, 30, 255])])
    if op == 0xf2: return bytes([op]) + b''.join(literal_or_variable(rng, [0, 1, 8, 100]) for _ in range(3)) + literal_or_variable(rng, [0, 1, 30])
    if op == 0x13f: return bytes([0xfe, 0x3f]) + b''.join(literal_or_variable(rng, [0, 0x1e, 0xff, 0x17f]) for _ in range(3))
    if op == 0x125: return bytes([0xfe, 0x25, rng.choice([0, 1, rng.randrange(256)])])
    if op == 0xe5: return bytes([op]) + b''.join(literal_or_variable(rng, [0, 0x40, 0xff]) for _ in range(6)) + literal_or_variable(rng, [0, 100, 0x800]) + literal_or_variable(rng, [0x1000, 0x2000])
    if op == 0x98: return bytes([op]) + literal_or_variable(rng, [1, 4, 200]) + literal_or_variable(rng, [0, 3])
    if op == 0x12: return bytes([op]) + literal_or_variable(rng, [1, 4, 200]) + literal_or_variable(rng, [0, 3]) + literal_or_variable(rng, [0, 1, 6]) + literal_or_variable(rng, [1, 30])
    if op in (0x5a, 0x5b): return bytes([op])
    # 0 frames divide by zero (80071dcc / 80071e58); Unicorn's div does not leave the R3000's LO (-1 / +1), so no case uses it.
    if op == 0x126: return bytes([0xfe, 0x26]) + b''.join(literal_or_variable(rng, [0, 1, 4, 16, 0x40, 0x100]) for _ in range(6)) + literal_or_variable(rng, [0, 1, 30, 120])
    if op == 0x127:
        mode = rng.randrange(4)
        return bytes([0xfe, 0x27, mode]) + (literal_or_variable(rng, [0, 1, 30]) if mode == 0 else b'')
    if op == 0x47: return bytes([op, rng.randrange(256)]) + literal_or_variable(rng, [1, 4, 200]) + literal_or_variable(rng, [0, 3])
    if op == 0x168: return bytes([0xfe, 0x68]) + bytes(5)
    if op == 0x94: return bytes([op]) + literal_or_variable(rng, [0, 1, 59, 99, 0xff, 0x1234]) + literal_or_variable(rng, [0, 1, 59, 60, 0xff])
    if op == 0x95: return bytes([op, rng.choice([0, 4, 0x80, 0x84, 0xff, rng.randrange(256)])])
    if op in (0x1bb, 0x1c0, 0x1d5, 0x1d6, 0x1b9): return bytes([0xfe, op & 0xff]) + b''.join(struct.pack('<H', variable(rng)) for _ in range({0x1d5: 2, 0x1d6: 2, 0x1b9: 4}.get(op, 1)))
    if op in (0x1d1, 0x149, 0x116): return bytes([0xfe, op & 0xff])
    if op in (0x7c, 0x7e): return bytes([op]) + (struct.pack('<h', rng.choice([0, 1, 10, 100, 0x7fff, -5, rng.randrange(-0x8000, 0x8000)])) + bytes([0x80 | rng.randrange(4)]) if rng.random() < 0.6 else struct.pack('<H', variable(rng)) + bytes([rng.randrange(4)]))
    if op in (0x1ad, 0x1b4): return bytes([0xfe, op & 0xff]) + struct.pack('<H', variable(rng)) + bytes([rng.randrange(3)])
    if op == 0x1db: return bytes([0xfe, 0xdb]) + struct.pack('<H', 0x8000 | rng.randrange(11))
    if op in (0x1d0, 0x1e1): return bytes([0xfe, op & 0xff]) + b''.join(struct.pack('<H', 0x8000 | rng.randrange(11 if op == 0x1d0 else 20)) for _ in range(2))
    if op == 0x1bf: return bytes([0xfe, 0xbf]) + b''.join(literal_or_variable(rng, [0, 1, 2, 3, 0x7f, 0x1ff]) for _ in range(6))
    if op == 0x2f: return bytes([op]) + struct.pack('<H', variable(rng))
    if op == 0xe0:
        flags = rng.randrange(256)
        return bytes([op, rng.choice([0, 1, 2, 3, 0xfb, 0xff, 0xfe])]) + (struct.pack('<h', rng.randrange(-8, 8)) if flags & 0x80 else struct.pack('<H', variable(rng))) + (struct.pack('<h', rng.randrange(-0x8000, 0x8000)) if flags & 0x40 else struct.pack('<H', variable(rng))) + bytes([flags])
    if op == 0x1d9: return bytes([0xfe, 0xd9, rng.choice([0, 1, 0xff, rng.randrange(256)])])
    if op == 0x19e: return bytes([0xfe, 0x9e]) + b''.join(literal_or_variable(rng, [0, 8, 16, 0x140, 0xe0, 0x7fff]) for _ in range(4))
    if op == 0x1d3: return bytes([0xfe, 0xd3]) + b''.join(literal_or_variable(rng, [0, 1, 100, 0x100, 0x7fff]) for _ in range(2)) + b''.join(struct.pack('<H', 0x8000 | rng.choice([1, 3, 100, 0x7fff])) for _ in range(2)) + b''.join(literal_or_variable(rng, [0, 1, 100, 0x7fff]) for _ in range(2)) + b''.join(struct.pack('<H', variable(rng)) for _ in range(2))
    if op in (0x172, 0x173):
        count = 3 if op == 0x172 else 4; flags = rng.randrange(256)
        return bytes([0xfe, op & 0xff]) + struct.pack('<H', variable(rng)) + b''.join(struct.pack('<h', rng.randrange(-0x8000, 0x8000) if rng.random() < 0.3 else rng.randrange(-0x1000, 0x1000)) if flags & (0x40 >> k) else struct.pack('<H', variable(rng)) for k in range(count)) + bytes([flags])   # the point and flags are filled in by main (near the controlled actor)
    if op in (0xb3, 0xb4): return bytes([op]) + (struct.pack('<H', 0x8000 | rng.choice([1, 0x20, 0x3c, 0x7fff])) if rng.random() < 0.7 else struct.pack('<H', variable(rng)))
    if op in (0x14, 0x15): return bytes([op])
    if op in CONTROL_OPS: return bytes([0xfe, op & 0xff])
    if op == 0x97: return bytes([op]) + literal_or_variable(rng, [0, 1, 0x11, 0xf0, 0xff])
    if op == 0xa1: return bytes([op]) + literal_or_variable(rng, [0, 1, 0x81, 0xff])
    if op == 0xe6: return bytes([op]) + struct.pack('<4h', *(rng.randrange(-0x8000, 0x8000) for _ in range(4)))
    if op == 0x1aa: return bytes([0xfe, 0xaa, rng.choice([0, 1, 2, 3, 0xfb, 0xff, 0xfe, 0xfd])])
    if op == 0xb5: return bytes([op]) + literal_or_variable(rng, list(range(8))) + literal_or_variable(rng, [0, 1, 8, 30])
    if op == 0xc7: return bytes([op]) + literal_or_variable(rng, [0, 1, 8, 30])
    if op == 0xa4:
        flags = rng.choice([0, 0x80]) | rng.choice([0, 1, 15, 30, 0x7f])
        return bytes([op]) + (struct.pack('<h', rng.choice([0, 10, 30, 45, 60, -20])) if flags & 0x80 else struct.pack('<H', variable(rng))) + bytes([flags])
    if op == 0xa2: return bytes([op, rng.choice([0, 1, 8, 0x10, 0x19, rng.randrange(256)])])
    if op in (0xb7, 0xb8): return bytes([op])
    if op == 0xee: return bytes([op, rng.randrange(4), rng.randrange(4)])
    if op == 0xeb:
        flags = rng.randrange(256)
        def value(mask, literals): return struct.pack('<h', rng.choice(literals)) if flags & mask else struct.pack('<H', variable(rng))
        return bytes([op]) + value(0x80, [0, 100, -2000, 1500]) + value(0x40, [0, 50, -1500, 2000]) + value(0x20, [0, -300, 400]) + value(0x10, [0, 0x200, 0x800, -0x400, 0xfff]) + value(0x08, [0, 10, 30, 60, -15]) + value(0x04, [0, 0x100, 0x200, 0x800]) + bytes([flags]) + struct.pack('<3H', variable(rng), variable(rng), variable(rng))
    if op == 0xec:
        flags = rng.randrange(256)
        def value(mask, literals): return struct.pack('<h', rng.choice(literals)) if flags & mask else struct.pack('<H', variable(rng))
        return bytes([op, rng.randrange(4)]) + value(0x80, [0, 0x200, 0x800, -0x400, 0xfff]) + value(0x40, [0, 10, 30, 60, -15]) + value(0x20, [0, 0x100, 0x200, 0x800]) + bytes([flags]) + struct.pack('<3H', variable(rng), variable(rng), variable(rng))
    raise ValueError(op)


PARTICLE_OPS = [0x18f, 0x1c2, 0x190, 0x191, 0x192, 0x193, 0x194, 0x195, 0x1a5, 0x1bd, 0x1c8, 0x1c9, 0x196, 0x197]


def particle_instruction(rng, op):
    def flagged(count, values):   # s16 literals where the flags byte (after them) has the bit, variables elsewhere
        flags = rng.randrange(256) & ~((1 << (8 - count)) - 1) if count < 8 else rng.randrange(256)
        return b''.join(struct.pack('<h', rng.choice(values)) if flags & (0x80 >> k) else struct.pack('<H', variable(rng)) for k in range(count)) + bytes([flags])
    head = bytes([0xfe, op & 0xff])
    if op == 0x18f: return head + bytes([rng.choice([0, 1, 2, 3, 0xff, 0xfe, 0xfd, 0xfb])]) + b''.join(literal_or_variable(rng, [0, 1, 2, 3, 4, 7]) for _ in range(3))
    if op == 0x1c2: return head + literal_or_variable(rng, [0, 1, 2, 3, 0xff]) + b''.join(literal_or_variable(rng, [0, 1, 2, 3, 4, 7]) for _ in range(3))
    if op == 0x190: return head + literal_or_variable(rng, list(range(8))) + b''.join(literal_or_variable(rng, [0, 1, 8, 32, 0x7fff]) for _ in range(3))
    if op in (0x191, 0x192): return head + flagged(6, [0, 1, -64, 640, -0x3e8, 0x7fff, -0x8000])
    if op == 0x193: return head + b''.join(literal_or_variable(rng, [0, 1, 2, 3, 0x1c, 0x7fff]) for _ in range(5))
    if op == 0x194: return head + flagged(4, [0, 0x1000, -0x20, 0x1c8, 0x7fff])
    if op == 0x195: return head + flagged(6, [0, 0x80, 0xff, -4, 0x1ff, -0x8000])
    if op in (0x1a5, 0x1bd): return head + b''.join(literal_or_variable(rng, [0, 1, 2, 3, 0x400, 0xfff]) for _ in range(3))
    if op in (0x1c8, 0x1c9): return head + flagged(8, [0, 64, -64, 0x7fff])
    if op == 0x196: return head
    if op == 0x197: return head + bytes([rng.choice([0, 1, 2, 0xff])])
    raise ValueError(op)


CONTROL_OPS = [0x14, 0x15, 0x14f, 0x150, 0x151, 0x152, 0x153, 0x154, 0x13f, 0x125, 0xe5, 0x98, 0x12, 0x5a, 0x5b, 0xb3, 0xb4, 0x47, 0x126, 0x127, 0x168]
CAMERA_OPS = [0xeb, 0xb6, 0xb5, 0xc7, 0xa4, 0xa2, 0xb7, 0xb8, 0xee, 0xec, 0xa0, 0x63, 0xa3, 0x9b, 0x99, 0x60, 0x64, 0xac, 0x61, 0x62, 0x65, 0x66, 0xab, 0x9a, 0xef, 0xad, 0xae, 0x1a8, 0x1a9,
              0xaf, 0xb0, 0xb1, 0xf0, 0x16d, 0x16e, 0x76, 0x77, 0xa1, 0x97, 0xf1, 0x9d, 0xf2, 0xe7, 0xf3, 0xe6, 0x1aa]


def screen_block(rng):
    block = bytearray(rng.randrange(256) for _ in range(SCREEN_SIZE))
    for layer in range(2):
        for channel in range(3): struct.pack_into('<i', block, layer * 0x58 + 4 * channel, rng.randrange(-0x100, 0x10000))
    return block.hex()


def camera_block(rng):
    """A field camera block with points in a sane range (curved moves square 16-bit differences)."""
    block = bytearray(rng.randrange(256) for _ in range(CAMERA_SIZE))
    def fixed(offset):
        struct.pack_into('<3i', block, offset, *((rng.randrange(-4000, 4000) << 16) | rng.randrange(0x10000) for _ in range(3)))
    for offset in (0x00, 0x10, 0x30, 0x40, 0x70, 0x80, 0x90, 0xa0, 0x1b0): fixed(offset)
    struct.pack_into('<h', block, 0xb4, rng.choice([0, 1, 2, 3, -1, 1, 0]))
    for offset in (0xbe, 0xe0): struct.pack_into('<h', block, offset, rng.choice([0, 0, 1, 5, rng.randrange(-0x8000, 0x8000)]))
    struct.pack_into('<h', block, 0x17e, rng.choice([0x1000, 0x800, rng.randrange(-0x8000, 0x8000)]))
    return block.hex()


# Opcodes whose state is single words (MEM_WORDS, written before the handler and compared after): the clock 94 / 95,
# the campaign words fe bb / fe d5 / fe d6 / fe b9 / fe d1, the records 7c / 7e / fe ad / fe b4 / fe db / fe d0 / fe e1,
# the Battling words fe bf / fe c0, actor words 2f / fe 49 / e0 / fe 16, 800b2354 fe d9, the clip fe 9e, and the pure
# variable opcodes fe d3 / fe 72 / fe 73.
WORD_OPS = [0x94, 0x95, 0x1bb, 0x1d5, 0x1d6, 0x1b9, 0x1d1, 0x7c, 0x7e, 0x1ad, 0x1b4, 0x1db, 0x1d0, 0x1e1, 0x1bf, 0x1c0, 0x2f, 0x149, 0xe0, 0x116, 0x1d9, 0x19e, 0x1d3, 0x172, 0x173]
CLOCK, TICKS, REVERSED, BATTLING, CLIP0, CLIP1 = 0x8004f328, 0x8004f318, 0x800b2354, 0x80050618, 0x800b249c, 0x800ba590


def mem_words(rng, op):
    words = []
    if op in (0x94, 0x95): words += [[CLOCK, 'I', rng.choice([0, 0xff, 4, 0x80, rng.randrange(1 << 32)])], [TICKS, 'I', rng.randrange(0x40)]]
    if op == 0x1d9: words += [[REVERSED, 'B', rng.randrange(256)]]
    if op in (0x1bf, 0x1c0): words += [[BATTLING, 'I', rng.randrange(1 << 32)]] + [[BATTLING + 4 + k, 'B', rng.randrange(256)] for k in range(7)]
    if op in (0x1d1, 0x1d0): words += [[CAMPAIGN + 0x22b6, 'H', rng.randrange(0x10000)]]
    if op in (0x1d5, 0x1d6): words += [[CAMPAIGN + offset, 'H', rng.randrange(0x10000)] for offset in (0x1844, 0x1846, 0x184e, 0x1852)]
    if op == 0x19e:
        rect = [rng.randrange(0x10000) for _ in range(4)]
        words += [[CLIP0 + 2 * k, 'H', rect[k]] for k in range(4)] + [[CLIP1 + 2 * k, 'H', (rect[k] + (0x100 if k == 1 else 0)) & 0xffff] for k in range(4)]
    if op in (0x2f, 0x149, 0xe0):
        for actor in range(ACTOR_COUNT):
            base = ENTITIES + actor * 0x200
            words += [[base + 0xe4, 'H', rng.choice([0xff, rng.randrange(0x10000)])], [base + 0x75, 'B', rng.randrange(256)], [base + 0x134, 'I', rng.randrange(1 << 32)], [base + 0xee, 'H', rng.randrange(0x10000)]]
    return words


# Menu requests and their wait: fe 55, fe da, fe 57, fe 58, fe 59, fe 5a, fe 56, fe cf, fe 87, fe 99, fe b7.
MENU_OPS = [0x155, 0x1da, 0x157, 0x158, 0x159, 0x15a, 0x156, 0x1cf, 0x187, 0x199, 0x1b7]
# The title field's words: fe e0, fe 86, fe cd, fe 83.
TITLE_OPS = [0x1e0, 0x186, 0x1cd, 0x183]
OPCODES = [0x00, 0x01, 0x02, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0d, 0x13, 0x26, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3a, 0x3b,
           0x3c, 0x3d, 0x3e, 0x3f, 0x40, 0x41, 0x42, 0x84, 0x85, 0x86, 0x87, 0x88, 0x43, 0xa8, 0x92, 0x17f, 0x10c, 0x13d, 0x13e, 0xfd, 0xff, 0x1f, 0x20, 0x2a, 0x2b, 0xcd, 0xce, 0xc6, 0x107, 0x31, 0x32, 0x33, 0xe2, 0xe3, 0xcf, 0xd0, 0xf4, 0x9c, 0xa9, 0x10d, 0xd6, 0xd2, 0xf5, 0xd3, 0x03, 0xd4, 0xfc, 0x71, 0x184, 0x141, 0x142, 0xfb, 0xde, 0xdf, 0x6d, 0x6e, 0x10a, 0x10b, 0x102, 0x56, 0x130, 0x131, 0x132, 0x133, 0x134, 0x135, 0x136, 0x137, 0x18e, 0x16a, 0x16f, 0xa6, 0x11d, 0x170, 0x19f, 0xd5, 0x148, 0x8a, 0x122, 0xca, 0xa5, 0x18d, 0x1bc, 0x1ba, 0x1de, 0x176, 0x49, 0x15c, 0x1d2, 0x188, 0x189, 0x174, 0x146, 0x19a, 0x15f, 0x116] + CAMERA_OPS + CONTROL_OPS + PARTICLE_OPS + MENU_OPS + TITLE_OPS + TRIGGER_OPS + CAMPAIGN_OPS + WORD_OPS


def main():
    image, out = sys.argv[1], sys.argv[2]
    per = int(sys.argv[3]) if len(sys.argv) > 3 else 60
    only = {int(code, 16) for code in sys.argv[4].split(',')} if len(sys.argv) > 4 else None   # optional subset (hex codes, fe xx as 1xx)
    box = Sandbox(image); rng = random.Random(20261111); cases = []
    for op in OPCODES:
        if only is not None and op not in only: continue
        for _ in range(per):
            case = dict(code=instruction(rng, op).hex(), bitmap=bytes(rng.randrange(256) for _ in range(0x80)).hex(),
                        entries=[[rng.randrange(0x400) for _ in range(32)] for _ in range(ACTOR_COUNT)],
                        party=[rng.choice([0, 1, 2, 3, 0xff]) for _ in range(3)], pad=rng.choice([0, 1 << rng.randrange(16), rng.randrange(0x10000)]), accumulated=rng.choice([0, rng.randrange(0x10000)]), ended=rng.randrange(2),
                        vars=bytes(rng.randrange(256) for _ in range(0x800)).hex(), entities=[random_entity(rng) for _ in range(ACTOR_COUNT)],
                        windows=[random_window(rng) for _ in range(4)], mask=rng.randrange(0x10000),
                        gates=[rng.choice([0] * 6 + [1]), rng.choice([0] * 6 + [1]), rng.choice([0] * 5 + [1]), rng.choice([0xff] * 6 + [0]), rng.choice([0, 1])],
                        disc=rng.choice([0] * 5 + [1]), portraits=dict(ids=[rng.choice([0xff, rng.randrange(6)]) for _ in range(3)], states=[rng.choice([0xff, 0, 0, 0, 1, 2]) for _ in range(3)],
                                                                      seconds=[rng.randrange(2) for _ in range(3)], cursor=rng.randrange(3)),
                        screen_point=[rng.randrange(-40, 360), rng.randrange(-40, 260)], block=random_block(rng).hex(),
                        characters=[rng.choice([0, 1, 2, 5, 0xff, rng.randrange(256)]) for _ in range(3)], transition=[rng.randrange(4), rng.randrange(1, 16)],
                        hold=rng.choice([0, -1, 5]), switches=[rng.choice([0, 1]), rng.choice([0, 1])], ambient=[rng.randrange(256) for _ in range(3)],
                        busy=[rng.choice([0, 0, 0, -1]), rng.choice([0, 0, 0, 1])], field=rng.randrange(0x10000), style=[rng.randrange(8), rng.randrange(60)],
                        controlled=rng.randrange(ACTOR_COUNT), motion=[[rng.randrange(-0x10000, 0x10000) for _ in range(7)] for _ in range(ACTOR_COUNT)], object=[[rng.randrange(-0x10000, 0x10000) for _ in range(3)] for _ in range(ACTOR_COUNT)], track_height=rng.randrange(256), camera_actor=rng.randrange(ACTOR_COUNT), fade=[rng.choice([2, 2, 2, 0, 1]), rng.choice([0, 1, 1, 0, 5, -1])], lifecycle=b''.join(struct.pack('<i', rng.choice([0, -1, -1, 1])) for _ in range(6)).hex(),
                        camera=camera_block(rng), screen=screen_block(rng), release=rng.randrange(4), positions=[[rng.randrange(-0x40000000, 0x40000000) for _ in range(3)] for _ in range(ACTOR_COUNT)])
            if op in (0xb3, 0xb4) and not int(case['code'][2:6], 16) & 0x80:   # a variable operand: give it frames
                offset = struct.unpack('<H', bytes.fromhex(case['code'][2:6]))[0]; vars_ = bytearray.fromhex(case['vars'])
                vars_[offset:offset + 2] = struct.pack('<H', rng.randrange(1, 0x8000)); case['vars'] = vars_.hex()
            if op == 0x116:   # some entities hold a zone buffer (17 sets +0x12c bit 0x1000)
                for entity in case['entities']: entity['flags12c'] |= rng.choice([0, 0x1000, 0x1000 | 0x400])
            if op in (0x126, 0x127):   # distortion words: parameters in range, buffers built or not
                block = bytearray(rng.randrange(256) for _ in range(WARP_SIZE))
                struct.pack_into('<hhh', block, 0, rng.choice([0, 1, 1]), rng.choice([0, 1]), rng.choice([0, 1, 5, -1]))
                for index in range(12): struct.pack_into('<i', block, 8 + 4 * index, rng.randrange(-0x1000000, 0x1000000))
                case['warp'] = block.hex(); case['warp_buffers'] = 1 if op == 0x126 else rng.choice([0, 1])   # building the grid writes the stubbed allocator's buffers over sandbox memory
            if op == 0x47:   # facings for the exit actor; some cases place the controlled actor at the goal or let it stand
                case['rotation'] = [rng.randrange(0x10000) for _ in range(ACTOR_COUNT)]
                case['positions'] = [[rng.randrange(-0x100, 0x100) << 16 | rng.randrange(0x10000) for _ in range(3)] for _ in range(ACTOR_COUNT)]
                case['gates'][0] = rng.choice([0] * 5 + [1])
                case['stuck'] = [[rng.randrange(-0x100, 0x100) for _ in range(3)] + [rng.choice([0, 0x3f, 0x40, 0x41, 5])] for _ in range(ACTOR_COUNT)]
                c = case['controlled']; kind = rng.random()
                if kind < 0.3 and c != 0:   # at the goal: 40 units from the exit actor along its facing - 0x20
                    import math
                    angle = ((case['rotation'][0] + 0x3e0 - 0x400) & 0xfff) * math.tau / 4096
                    x0, y0, z0 = (v >> 16 for v in case['positions'][0])
                    case['positions'][c] = [(x0 + round(40 * math.cos(angle)) + rng.randrange(-8, 9)) << 16, case['positions'][c][1], (z0 - round(40 * math.sin(angle)) + rng.randrange(-8, 9)) << 16]
                elif kind < 0.6:   # standing still: the compared position is the actor's own
                    case['stuck'][c][:3] = [v >> 16 for v in case['positions'][c]]
            if op == 0x168:   # fe 68: a point near the controlled actor (some at it), the kept word 800b2350, standing still or not
                case['positions'] = [[rng.randrange(-0x100, 0x100) << 16 | rng.randrange(0x10000) for _ in range(3)] for _ in range(ACTOR_COUNT)]
                case['gates'][0] = rng.choice([0] * 5 + [1])
                case['stuck'] = [[rng.randrange(-0x100, 0x100) for _ in range(3)] + [rng.choice([0, 0x3f, 0x40, 0x41, 5])] for _ in range(ACTOR_COUNT)]
                case['walk_saved'] = rng.choice([0, 0, 0, 0x80, 0x81, 1, rng.randrange(1 << 32)])
                c = case['controlled']; cx, cz = case['positions'][c][0] >> 16, case['positions'][c][2] >> 16
                if rng.random() < 0.3: case['stuck'][c][:3] = [v >> 16 for v in case['positions'][c]]
                near = rng.random() < 0.4
                x = cx + rng.randrange(-9, 10) if near else rng.randrange(-0x300, 0x300) if rng.random() < 0.8 else rng.randrange(-0x8000, 0x8000)
                z = cz + rng.randrange(-9, 10) if near else rng.randrange(-0x300, 0x300) if rng.random() < 0.8 else rng.randrange(-0x8000, 0x8000)
                flags = rng.choice([0xc0, 0xc0, 0x80, 0x40, 0]) | rng.randrange(0x40)
                vars_ = bytearray.fromhex(case['vars']); operands = b''
                for value, mask in ((x, 0x80), (z, 0x40)):
                    if flags & mask: operands += struct.pack('<h', value)
                    else:
                        offset = variable(rng); operands += struct.pack('<H', offset)
                        vars_[offset:offset + 2] = struct.pack("<h", value)
                case['vars'] = vars_.hex(); case['code'] = (bytes([0xfe, 0x68]) + operands + bytes([flags])).hex()
            if op in WORD_OPS: case['mem'] = mem_words(rng, op)
            if op in (0x7c, 0x7e, 0x1ad, 0x1b4, 0x1db, 0x1d0, 0x1e1):   # the records (campaign words), party characters among them
                case['characters'] = [rng.choice([0, 1, 2, 5, 9, 10, 0xff]) for _ in range(3)]
                case['campaign'] = dict(gold=0, recruited=0, frame=0, music_step=0,
                                        records=[[rng.randrange(1000), rng.randrange(1000), rng.choice([0, rng.randrange(200), 0xfff0]), rng.choice([0, rng.randrange(200), 0xffff]), rng.choice([-1, 0, 3, 19]), rng.randrange(256), rng.choice([0, 0, 5, 200])] for _ in range(11)],
                                        items=[item_bank(rng, size) for _, _, size in ITEM_BANKS],
                                        gears=[[rng.randrange(1 << 20), rng.randrange(1 << 20), rng.randrange(0x10000), rng.randrange(0x10000)] for _ in range(20)])
                case['commands'] = [rng.randrange(0x10000) for _ in range(11)]
            if op in (0x10c, 0x13d, 0x13e):
                case['lights'] = bytes(rng.randrange(256) for _ in range(LIGHTS_SIZE)).hex(); case['words21a0'] = bytes(rng.randrange(256) for _ in range(12)).hex()
                if op != 0x10c and not bytes.fromhex(case['code'])[10] & 0x80:   # a variable row: one of the rows the runtime takes
                    offset = struct.unpack('<H', bytes.fromhex(case['code'])[2:4])[0]; vars_ = bytearray.fromhex(case['vars'])
                    vars_[offset:offset + 2] = struct.pack('<h', rng.choice([0, 1, 2, 3, 9])); case['vars'] = vars_.hex()
            if op == 0x17f: case['battle_requested'] = rng.choice([0, 1])
            if op == 0xb5:
                case['started'] = rng.choice([0, 1, 1])
                if not int(case['code'][2:6], 16) & 0x80:   # a variable sector: within reach of the overlay's turn table 800aea64 (farther reads leave the overlay; the runtime refuses)
                    offset = struct.unpack('<H', bytes.fromhex(case['code'][2:6]))[0]; vars_ = bytearray.fromhex(case['vars'])
                    vars_[offset:offset + 2] = struct.pack('<h', rng.randrange(-0x40, 0x40)); case['vars'] = vars_.hex()
            if op in (0x188, 0x189): case['distance'] = bytes(rng.randrange(256) for _ in range(0x58)).hex()
            if op in (0x19a, 0x15f): case['actor_colours'] = [list(bytes(rng.randrange(256) for _ in range(6))) for _ in range(ACTOR_COUNT)]   # script entity +fc..+101
            if op == 0x18e: case['margins'] = [rng.randrange(-100, 100), rng.randrange(-100, 100)]
            if op in (0x11d, 0x170, 0x19f, 0x18d, 0x1bc, 0x1ba): case['words'] = dict(lock=rng.randrange(0x800), steps=[rng.randrange(-0x8000, 0x8000) for _ in range(3)], flags=rng.randrange(256), w233c=rng.randrange(-0x8000, 0x8000), travel=rng.randrange(0x10000), yggdrasil=[rng.randrange(0x10000) for _ in range(4)])
            if op == 0x176:   # coordinates whose squared differences sum below 2^31 (80048c4c on a negative sum reads outside its table; the runtime refuses)
                code = bytes.fromhex(case['code']); flags = code[16]; vars_ = bytearray.fromhex(case['vars'])
                for index, mask in enumerate((0x40, 0x20, 0x20, 0x10, 8, 8)):
                    if not flags & mask: offset = struct.unpack('<H', code[4 + 2 * index:6 + 2 * index])[0]; vars_[offset:offset + 2] = struct.pack('<h', rng.randrange(-0x1000, 0x1000))
                case['vars'] = vars_.hex()
            if op == 0x1de:   # the eleven Gear command words; a variable character names one of them (retail has no bound)
                case['commands'] = [rng.randrange(0x10000) for _ in range(11)]
                if not int(case['code'][6:8], 16) & 0x80:
                    offset = struct.unpack('<H', bytes.fromhex(case['code'][4:8]))[0]; vars_ = bytearray.fromhex(case['vars'])
                    vars_[offset:offset + 2] = struct.pack('<H', rng.randrange(11)); case['vars'] = vars_.hex()
            if op in (0x16a, 0x16f): case['draw'] = [rng.randrange(-0x8000, 0x8000) for _ in range(4)]
            if op == 0x56:   # a frozen record: 800a31e8 returns at once (its variable writes are not modelled, SaveRecordResume)
                case['resume'] = [rng.randrange(0x10000) for _ in range(5)]; case['frozen'] = 1
            if op == 0x102:
                case['start_frames'] = rng.choice([0, 0, 0, 1, 4]); case['screen_point'] = [rng.choice([0x20, 0x21, 0x11f, 0x120, rng.randrange(-40, 360)]), rng.choice([0x20, 0x21, 0xbf, 0xc0, rng.randrange(-40, 260)])]
            if op == 0x8a:
                case['start_frames'] = rng.choice([0, 0, 0, 1, 4]); case['screen_point'] = [rng.choice([0, 1, 0x13f, 0x140, rng.randrange(-40, 360)]), rng.choice([0, 1, 0xdf, 0xe0, rng.randrange(-40, 260)])]
            if op in (0x43, 0xa8): case['seed'] = rng.randrange(1 << 32)
            if op in PARTICLE_OPS:   # templates, a bank selection inside the eight banks, the rerun gate
                case['particles'] = bytes(rng.randrange(256) for _ in range(PARTICLES_SIZE)).hex()
                case['selection'] = [rng.choice([0, 1, 3, 0xff]), rng.choice([0, 0x10, 0x20, 0x30, 5]), rng.randrange(4), rng.randrange(20), rng.randrange(8)]
                case['bank_actor'] = rng.randrange(-5, 5); case['word44'] = rng.randrange(-5, 5); case['rerun'] = rng.choice([0, 0, 0, 1])
                if op == 0x190 and not int(case['code'][6:8], 16) & 0x80:   # a variable bank number: inside the banks
                    offset = struct.unpack('<H', bytes.fromhex(case['code'][4:8]))[0]; vars_ = bytearray.fromhex(case['vars'])
                    vars_[offset:offset + 2] = struct.pack('<H', rng.randrange(8)); case['vars'] = vars_.hex()
            if op in (0x71, 0x184, 0x141, 0x142):
                case['battle'] = dict(scripted=rng.randrange(6), mounts=[rng.randrange(2) for _ in range(3)])
            if op == 0x12: case['gates'][4] = 0   # with a movie request (800adb70) 98 waits and 12 reads its own opcode bytes as operands (the runtime refuses)
            if op in (0x62, 0x66):  # 8009cd7c: an operand that resolves to no actor reads memory past the actor table
                case['party'][0] = rng.randrange(ACTOR_COUNT)
            if op in CAMPAIGN_OPS:
                case['characters'] = [rng.choice([0, 1, 2, 5, 10, 0xff]) for _ in range(3)]
                case['campaign'] = dict(gold=rng.choice([0, 50, 9999999, 9999990, rng.randrange(10000000)]), recruited=rng.randrange(0x1000), frame=rng.randrange(0x10000), music_step=rng.choice([0, -1, 1, -1]),
                                        records=[[rng.randrange(1000), rng.randrange(1000), rng.randrange(200), rng.randrange(200), rng.choice([-1, 0, 3, 19]), rng.randrange(256), rng.choice([0, 0, 5, 200])] for _ in range(11)],
                                        items=[item_bank(rng, size) for _, _, size in ITEM_BANKS],
                                        gears=[[rng.randrange(1 << 20), rng.randrange(1 << 20), rng.randrange(0x10000), rng.randrange(0x10000)] for _ in range(20)])
            if op in TRIGGER_OPS:   # quads around the controlled actor (either winding, some degenerate), heights around its y
                c = case['controlled']; centre = [rng.randrange(-0x400, 0x400) for _ in range(3)]
                case['positions'] = [[(v + rng.randrange(-12, 13)) << 16 | rng.randrange(0x10000) for v in centre] for _ in range(ACTOR_COUNT)]
                block = bytearray()
                for _ in range(TRIGGER_QUADS):
                    cx, cz, w, d = centre[0] + rng.randrange(-20, 21), centre[2] + rng.randrange(-20, 21), rng.randrange(0, 60), rng.randrange(0, 60)
                    corners = [(cx - w, cz + d), (cx + w, cz + d), (cx + w, cz - d), (cx - w, cz - d)]
                    if rng.random() < 0.8: corners.reverse()   # retail's inside winding
                    if rng.random() < 0.3: corners = [(x + rng.randrange(-15, 16), z + rng.randrange(-15, 16)) for x, z in corners]
                    y = centre[1] + rng.randrange(-100, 30)
                    for x, z in corners: block += struct.pack('<3h', x, y if rng.random() < 0.9 else rng.randrange(-0x8000, 0x8000), z)
                case['triggers'] = block.hex(); case['heights'] = [rng.choice([0, 0x40, 0x80, 0x80, 0x80, rng.randrange(0x10000)]) for _ in range(ACTOR_COUNT)]
                code = bytearray(instruction(rng, op)); code[1] = rng.randrange(TRIGGER_QUADS); case['code'] = code.hex()
                for entity in case['entities']: entity['flags12c'] = entity['flags12c'] & ~0x1c0 | rng.choice([0, 1, 3, 4, 4]) << 6   # retail keeps the call depth at most 4
            if op in MENU_OPS:
                case['menus'] = [rng.choice([0, 0, 1, 3]), rng.randrange(256), rng.randrange(0x10000), rng.choice([0xff, rng.randrange(0x10000)]), rng.randrange(0x10000)]
            if op in TITLE_OPS:
                case['title'] = [rng.choice([0, 1, rng.randrange(256)]), rng.choice([0, 1, rng.randrange(-5, 5)]), rng.choice([0, 1, 3, rng.randrange(-5, 300)])]
                case['directories'] = [rng.randrange(-1, 0x7fff) for _ in range(60)] + [rng.choice([1, 2, rng.randrange(-0x8000, 0x8000)])]
            case['after'] = box.run(case)
            cases.append(case)
    Path(out).write_text(json.dumps(cases))
    print(f'{len(cases)} retail cases for {len(OPCODES)} opcodes')


if __name__ == '__main__':
    main()
