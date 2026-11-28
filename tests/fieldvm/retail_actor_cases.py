# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the field interpreter's actor family (FieldInterpreter.Actors.cs).

Runs the original handlers (field overlay, table 800ae2a0) in the MIPS sandbox of retail_field_cases.py over generated
states. The engine routines the handlers call are stubbed and recorded with their arguments (walk-surface placement
8009e574, height 8009e810, sprite setup 80076ac0, entry placement 8009fa54 / 800a0c94, model speed 80021bcc, model
heading 80072254); everything the handlers write themselves is read back: the script entities, the object flags (field
entity +0x58), the actor words (+0x50/+0x52 of the field entity; +0x60 +0x64 +0x76 +0xe4 +0x104 +0x106 +0x108 of the
script entity), the party actors (8005a444), the controlled actor (800b226c), the yield and slot-ended globals.

usage: retail_actor_cases.py disc1.bin out.json [cases per opcode]
"""
import json, random, struct, sys
from pathlib import Path
from unicorn import UcError, UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_PC, UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_V0

sys.path.insert(0, str(Path(__file__).resolve().parent))
import retail_field_cases as base

RETURN, SCRIPT_FILE, ACTORS, ENTITIES, VARS, ACTOR_COUNT, START = base.RETURN, base.SCRIPT_FILE, base.ACTORS, base.ENTITIES, base.VARS, base.ACTOR_COUNT, base.START
PARTY_CHARACTERS, PARTY_ACTORS, GEAR_GRAPHICS, CONTROLLED, CONTROLLED2 = 0x80062590, 0x8005a444, 0x800b2268, 0x800b226c, 0x800b233e
CHANGE, IDLE_MARKS, HELD, DIALOGUES, CAMPAIGN_POINTER, CAMPAIGN = 0x800adb1c, 0x800b21ce, 0x800b2176, 0x800c2a14, 0x8005a39c, 0x80100000
CURRENT_FIELD = 0x8004f34c
# 800afb1c: the sprite-bank section (u32 count, u32 offsets): a table of 0x40 members at 0x80120000.
BANKS_POINTER, BANKS = 0x800afb1c, 0x80120000
PAD, ALTERNATE, VIEW_HEADING, WINDOWS = 0x800afe9c, 0x800b2354, 0x800af98c, 0x800c2aa0
# 800821f4 runs live (its jump rules on +0 0x800, 80082224..80082298); the animation starts it makes are stubbed: 800245d8 and
# the field mecha module's 801e8330.
STUBS = {0x80085634: 'sound', 0x800245d8: 'animate', 0x801e8330: 'animate', 0x80081f80: 'face', 0x80079288: 'encounter', 0x8009e574: 'place', 0x8009e810: 'height', 0x80076ac0: 'sprite', 0x8009fa54: 'entry', 0x800a0c94: 'sync', 0x80021bcc: 'speed', 0x80072254: 'turn', 0x8007b1c4: 'surface', 0x80080968: 'material', 0x80031bdc: 'alloc', 0x8001ad1c: 'graphics', 0x8001b044: 'graphics', 0x8001b3a8: 'graphics', 0x80023290: 'blend', 0x801e8030: 'rig_remove', 0x800a98e8: 'particles_stop'}
LAYER_COUNT = 0x800afb54
ZONES = 0x80140000   # script entity +0x114 of actor a: ZONES + 0x10 * a (the zone 17 writes)
PARTS = 0x80144000   # script entity +0x118 of actor a: PARTS + 0x80 * a (db's 32 part words)
RECORDED_LIVE = frozenset([0x8009e810, 0x8009e574])
PLACE_OPS = (0x19, 0x1a, 0x1b, 0x1d)
# The drawn object's travel record (+0x7c) of actor a: TRAVEL + 0x40 * a (+0x0c the signal, +0x18 the page table); its set
# record (+0x24) SET_RECORDS + 0x10 * a (+4 / +6 the picture origin 8002303c copies into entry 0).
TRAVEL, SET_RECORDS, RIGS = 0x80148000, 0x80149000, 0x8014a000
SPRITE_OPS = (0x15e, 0x1a6, 0x1a7, 0x1c1)   # fe 5f / fe 9a: the field oracle (actor_colours)
# Drawing words of the script entity: +0x128 (fe c5), +0x11e (fe 5b), +0x134 / +0xee (dd); fe 38 reads the positions.
LOOK_OPS = (0x1c5, 0x15b, 0xdd, 0x138, 0x18b, 0x1ce, 0x105, 0x1ca)   # fe 46: the field oracle


class ActorSandbox(base.Sandbox):
    def __init__(self, image):
        super().__init__(image)
        self.calls = []
        self.w(0x800b2346, struct.pack('<H', 3))   # the jump animation from field entry (8007067c)
        self.snapshot = bytes(self.cpu.mem_read(0, 0x200000))
        for address in STUBS: self.cpu.hook_add(UC_HOOK_CODE, self.stub, begin=address, end=address, user_data=address)

    # Stubs a subclass runs live instead (the encounter oracle runs 80079288 itself).
    live = frozenset()

    def prepare(self, case): pass

    def entry(self, case, op):
        if 'call' in case:
            # A routine called directly (a0 = its argument), the current slot's flags preset by the case.
            self.cpu.reg_write(UC_MIPS_REG_A0, case['call'][1])
            return case['call'][0], RETURN
        return self.table[op], RETURN

    def collect(self, case, after): pass

    def stub(self, cpu, address, size, user):
        if address in self.live: return
        sp = cpu.reg_read(UC_MIPS_REG_SP)
        if address in RECORDED_LIVE:
            # Recorded and run: 8009e810 writes the actor's own words (+0x24 = y << 16, +0xec, +0x72); 8009e574 places the actor
            # through the stubbed surface lookup 8007b1c4 and material read 80080968 and resets its words.
            args = [cpu.reg_read(r) for r in (UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3)] + list(struct.unpack('<3I', self.r(sp + 0x10, 12)))
            self.calls.append(dict(name=STUBS[address], args=[a - (1 << 32) if a & 0x80000000 else a for a in args], ra=cpu.reg_read(UC_MIPS_REG_RA), actor=struct.unpack('<I', self.r(0x800afd1c, 4))[0]))
            return
        args = [cpu.reg_read(r) for r in (UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3)] + list(struct.unpack('<3I', self.r(sp + 0x10, 12)))
        ra = cpu.reg_read(UC_MIPS_REG_RA)
        self.calls.append(dict(name=STUBS[address], args=[a - (1 << 32) if a & 0x80000000 else a for a in args], ra=ra))
        result = 0
        if STUBS[address] == 'alloc': result = ZONES + 0x100   # 80031bdc(size, 0): a fresh block (17's zone)
        if STUBS[address] == 'surface':
            # 8007b1c4(x, z, layer, &point): the case's surface of the layer (triangle, height into point +2). A layer the
            # case leaves off (null) is what 8007b444 does when no triangle lies under the point: triangle 0, point zeroed.
            if args[2] not in self.surfaces: self.undefined = True  # retail would read an unset height
            triangle, height = self.surfaces.get(args[2], (-1, None))
            if triangle is None: triangle, height = 0, 0; self.w(args[3], bytes(6))
            if height is not None: self.w(args[3] + 2, struct.pack('<h', height))
            result = triangle & 0xffffffff
        cpu.reg_write(UC_MIPS_REG_V0, result); cpu.reg_write(UC_MIPS_REG_PC, ra)

    def run_case(self, case):
        cpu = self.cpu; cpu.mem_write(0, self.snapshot); self.calls = []
        self.undefined = False
        self.surfaces = {layer: (tuple(surface) if surface else (None, None)) for layer, surface in enumerate(case.get('surfaces', []))}
        self.w(LAYER_COUNT, struct.pack('<h', case.get('layers', 1)))
        header = bytearray(bytes.fromhex(case['bitmap'])) + struct.pack('<I', ACTOR_COUNT)
        for actor in range(ACTOR_COUNT): header += struct.pack('<32H', *case['entries'][actor])
        self.w(SCRIPT_FILE, header)
        code_base = SCRIPT_FILE + len(header)
        body = bytearray(0x400); code = bytes.fromhex(case['code']); body[START:START + len(code)] = code
        self.w(code_base, body)
        for address, value in ((0x800adbf8, SCRIPT_FILE), (0x800adc00, code_base), (0x800adbfc, ACTOR_COUNT), (0x800afb10, ACTORS),
                               (0x800b0078, ENTITIES), (0x800b06b8, ACTORS), (0x800afd1c, 0), (0x800b00c0, 0), (0x800affec, case['ended']),
                               (GEAR_GRAPHICS, case['gears']), (CONTROLLED, case['controlled']), (CHANGE, case['change']), (CAMPAIGN_POINTER, CAMPAIGN), (CURRENT_FIELD, case['field']), (BANKS_POINTER, BANKS)):
            self.w(address, struct.pack('<I', value))
        self.w(0x800b218c, struct.pack('<h', 0x1000)); self.w(0x800b2178, struct.pack('<H', 0))
        self.w(PARTY_ACTORS, struct.pack('<3I', *case['party'])); self.w(PARTY_CHARACTERS, struct.pack('<3I', *case['characters']))
        self.w(IDLE_MARKS, bytes([case['idle_marks']])); self.w(HELD, struct.pack('<h', case['held']))
        for window in range(4): self.w(DIALOGUES + window * 0x498, struct.pack('<h', case['dialogues'][window]))
        for window, (owner, busy, state) in enumerate(case['windows']):
            self.w(WINDOWS + window * 0x498 + 0x06, struct.pack('<h', busy)); self.w(WINDOWS + window * 0x498 + 0x0c, struct.pack('<h', state)); self.w(WINDOWS + window * 0x498 + 0x0e, struct.pack('<h', owner))
        self.w(PAD, struct.pack('<H', case['pad'])); self.w(ALTERNATE, bytes([case['alternate']])); self.w(VIEW_HEADING, struct.pack('<h', case['view_heading']))
        self.w(CAMPAIGN + 0x22b1, bytes(case['in_gear']))
        for character, gear in enumerate(case.get('gear_bytes', [])): self.w(CAMPAIGN + 0x30c + 0xa4 * character, bytes([gear]))
        self.w(BANKS, struct.pack('<65I', 0x40, *(0x200 + member * 0x40 for member in range(0x40))))
        self.w(VARS, bytes.fromhex(case['vars']))
        self.w(0x800afb20, struct.pack('<I', 0x80141000)); self.w(0x80141000, struct.pack('<4I', *case.get('material_table', [0] * 4)))
        if 'party_words' in case: pw = case['party_words']; self.w(0x800b2348, struct.pack('<H', pw[0])); self.w(0x800b21cc, bytes([pw[1]])); self.w(0x800b21ce, bytes([pw[2], pw[3]]))
        self.w(0x8005a1fc, struct.pack('<I', case.get('seed', 0))); self.w(0x800b234c, struct.pack('<hh', 0xff, case.get('stand', 0))); self.w(0x800b2355, bytes([0, 5])); self.w(0x800b21b4, struct.pack('<h', case.get('turn_rate', 0x80)))
        for actor, entity in enumerate(case['entities']):
            field = ACTORS + actor * 0x5c; script = ENTITIES + actor * 0x200
            self.w(field + 0x4c, struct.pack('<I', ENTITIES + actor * 0x200)); self.w(field + 4, struct.pack('<I', 0x80110000 + actor * 0x100))
            self.write_entity(ENTITIES + actor * 0x200, entity)
            words = case['actors'][actor]
            self.w(field + 0x20, struct.pack('<3i', 0x7fff0000, 0x7fff0000, 0x7fff0000))
            self.w(script + 0xe2, bytes([words['counter']]))
            self.w(field + 0x50, struct.pack('<3H', *words['rotation'])); self.w(field + 0x58, struct.pack('<H', words['object_flags']))
            script = ENTITIES + actor * 0x200
            self.w(script + 0x18, struct.pack('<4H', *words.get('bounds', [0, 0, 0, 0])))
            self.w(script + 0xe0, struct.pack('<h', words.get('jump_frames', 0))); self.w(script + 0x10, struct.pack('<h', words.get('layer', 0)))
            self.w(field + 0x40, struct.pack('<3i', *words.get('drawn40', [0, 0, 0])))
            self.w(0x80110000 + actor * 0x100 + 0x18, struct.pack('<i', words.get('model_speed', 0)))
            self.w(0x80110000 + actor * 0x100 + 0x10, struct.pack('<i', words.get('lift', 0))); self.w(0x80110000 + actor * 0x100 + 0x1c, struct.pack('<i', words.get('gravity', 0x10000)))
            self.w(script + 0x60, struct.pack('<h', words['forward_x'])); self.w(script + 0x64, struct.pack('<h', words['forward_z']))
            self.w(script + 0x76, struct.pack('<H', words['speed'])); self.w(script + 0xe4, struct.pack('<H', words['character'])); self.w(script + 0xe8, struct.pack('<H', words['partner']))
            self.w(script + 0x104, struct.pack('<3H', *words['direction']))
            self.w(script + 0x20, struct.pack('<3i', *words['position'])); self.w(script + 0x30, struct.pack('<3i', *words['velocity'])); self.w(script + 0x40, struct.pack('<3i', *words['motion40']))
            self.w(script + 0xd0, struct.pack('<3i', *words['step'])); self.w(script + 0x102, struct.pack('<h', words['frames']))
            self.w(script + 0xf4, struct.pack('<3h', *words.get('scales', [0x1000] * 3)))
            self.w(0x80110000 + actor * 0x100 + 0x2c, struct.pack('<H', words.get('model2c', 0))); self.w(0x80110000 + actor * 0x100 + 0x82, struct.pack('<H', words.get('model82', 0)))
            self.w(script + 0x75, bytes([words.get('linked', 0xff)])); self.w(script + 0x11c, struct.pack('<H', words.get('direction11c', 0)))
            self.w(0x80110000 + actor * 0x100 + 0xc, struct.pack('<i', words.get('object_c', 0))); self.w(0x80110000 + actor * 0x100 + 0x14, struct.pack('<i', words.get('object_14', 0)))
            self.w(script + 0xec, struct.pack('<h', words.get('elevation', 0)))
            if 'triangles' in words:   # 800a0524's walk words: +8 triangles, +0x72, +0x50 normal, field entity +0xc matrix
                self.w(script + 8, struct.pack('<4h', *words['triangles'])); self.w(script + 0x72, struct.pack('<h', words['walk_height']))
                self.w(script + 0x50, struct.pack('<3i', *words['normal'])); self.w(field + 0xc, struct.pack('<9h', *words['matrix'][:9]) + bytes(2) + struct.pack('<3i', *words['matrix'][9:]))
            self.w(script + 0x118, struct.pack('<I', PARTS + 0x80 * actor)); self.w(PARTS + 0x80 * actor, struct.pack('<32i', *words.get('parts', [0] * 32)))
            self.w(script + 0x70, struct.pack('<H', words.get('tilt', 0)))
            self.w(script + 0x68, struct.pack('<4h', *words.get('previous', [0, 0, 0]), words.get('stuck', 0)))
            self.w(script + 0x114, struct.pack('<I', ZONES + 0x10 * actor)); self.w(ZONES + 0x10 * actor, struct.pack('<8h', *words.get('zone', [0] * 8)))
            self.w(script + 0xe6, struct.pack('<h', words['idle'])); self.w(script + 0xe8, struct.pack('<H', words['partner'])); self.w(script + 0xea, struct.pack('<h', words['walk']))
            if 'look' in words:
                look = words['look']
                self.w(script + 0x128, struct.pack('<H', look['rig'])); self.w(script + 0x11e, struct.pack('<h', look['rate'])); self.w(script + 0x134, struct.pack('<I', look['w134'])); self.w(script + 0xee, struct.pack('<h', look['lift']))
            if 'sprite' in words:
                drawn = 0x80110000 + actor * 0x100; sprite = words['sprite']
                self.w(drawn + 0x7c, struct.pack('<I', TRAVEL + 0x40 * actor)); self.w(drawn + 0x24, struct.pack('<I', SET_RECORDS + 0x10 * actor))
                self.w(TRAVEL + 0x40 * actor, bytes(0x40)); self.w(TRAVEL + 0x40 * actor + 0xc, struct.pack('<H', sprite['signal']))
                self.w(SET_RECORDS + 0x10 * actor + 4, struct.pack('<2H', *sprite['origin'])); self.w(script + 0xfc, bytes(sprite['colours']))
                self.w(script + 0x130, struct.pack('<I', sprite['flags130']))
        if 'jump' in case:
            # a7's jump (8009f6a8): 800adb02, the pressed word 800c2694, the launch words 800b2340..800b2346, the menu request
            # 800adb64, the running actor's material +0x14 (80081f5c runs live).
            j = case['jump']
            self.w(0x800adb02, struct.pack('<h', j['still'])); self.w(0x800c2694, struct.pack('<H', j['pressed']))
            self.w(0x800b2340, struct.pack('<Hhhh', j['ticks'], j['counter'], j['enabled'], 3)); self.w(0x800adb64, struct.pack('<I', j['menu']))
            self.w(ENTITIES + 0x14, struct.pack('<I', j['material'])); self.w(0x800adb28, struct.pack('<I', 0x5a5a))
        if 'rigs' in case:
            # 801e8670[slot]: each slot's controller (RIGS + 0x40 * slot), +0x34 nonzero; 800b2264 the slots taken.
            self.w(0x801e8670, struct.pack('<8I', *(RIGS + 0x40 * slot for slot in range(8))))
            for slot in range(8): self.w(RIGS + 0x40 * slot + 0x34, bytes([0x5a]))
            self.w(0x800b2264, struct.pack('<i', case['rigs']))
        if 'rig_word' in case: self.w(0x800b234a, struct.pack('<h', case['rig_word']))
        if 'gear_actors' in case: self.w(0x8006f990, struct.pack('<3I', *case['gear_actors']))
        if 'seats' in case: self.w(0x8006be2c, struct.pack('<3h', *case['seats']))   # the menu's in-Gear snapshot
        if 'walk' in case:
            # fe 06: each actor's triangle per layer (script entity +8), layer l's triangle table 800afb24[l] (14-byte rows,
            # material index byte +0xc).
            for layer, materials in enumerate(case['walk']['materials']):
                table = 0x80130000 + 0x100 * layer; self.w(0x800afb24 + 4 * layer, struct.pack('<I', table))
                for triangle, material in enumerate(materials): self.w(table + 14 * triangle + 0xc, bytes([material]))
            for actor, triangles in enumerate(case['walk']['triangles']): self.w(ENTITIES + actor * 0x200 + 8, struct.pack('<4h', *triangles))
        self.prepare(case)
        cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.reg_write(UC_MIPS_REG_RA, RETURN)
        op = code[case['entities'][0]['pc'] - START]
        start, until = self.entry(case, op)
        cpu.emu_start(start, until, count=400000)
        if cpu.reg_read(UC_MIPS_REG_PC) != until: raise RuntimeError(f"handler for {op:02x} did not return")
        actors = []
        for actor in range(ACTOR_COUNT):
            field, script = ACTORS + actor * 0x5c, ENTITIES + actor * 0x200
            motion = dict(position=list(struct.unpack('<3i', self.r(script + 0x20, 12))), velocity=list(struct.unpack('<3i', self.r(script + 0x30, 12))), motion40=list(struct.unpack('<3i', self.r(script + 0x40, 12))),
                          step=list(struct.unpack('<3i', self.r(script + 0xd0, 12))), frames=struct.unpack('<h', self.r(script + 0x102, 2))[0])
            model = 0x80110000 + actor * 0x100
            motion.update(model_speed=struct.unpack('<i', self.r(model + 0x18, 4))[0], walk=struct.unpack('<h', self.r(script + 0xea, 2))[0], bounds=list(struct.unpack('<4H', self.r(script + 0x18, 8))), jump_frames=struct.unpack('<h', self.r(script + 0xe0, 2))[0], layer=struct.unpack('<h', self.r(script + 0x10, 2))[0],
                          lift=struct.unpack('<i', self.r(model + 0x10, 4))[0], gravity=struct.unpack('<i', self.r(model + 0x1c, 4))[0])
            motion['elevation'] = struct.unpack('<h', self.r(script + 0xec, 2))[0]; motion['idle'] = struct.unpack('<h', self.r(script + 0xe6, 2))[0]
            motion['linked'] = self.r(script + 0x75, 1)[0]; motion['direction11c'], = struct.unpack('<H', self.r(script + 0x11c, 2))
            motion['object_c'], = struct.unpack('<i', self.r(model + 0xc, 4)); motion['object_14'], = struct.unpack('<i', self.r(model + 0x14, 4))
            motion['scales'] = list(struct.unpack('<3h', self.r(script + 0xf4, 6)))
            motion['previous'] = list(struct.unpack('<3h', self.r(script + 0x68, 6))); motion['stuck'], = struct.unpack('<h', self.r(script + 0x6e, 2))
            motion['parts'] = list(struct.unpack('<32i', self.r(PARTS + 0x80 * actor, 0x80))); motion['tilt'], = struct.unpack('<H', self.r(script + 0x70, 2))
            motion['model2c'], = struct.unpack('<H', self.r(model + 0x2c, 2)); motion['model82'], = struct.unpack('<H', self.r(model + 0x82, 2))
            motion['zone'] = list(struct.unpack('<8h', self.r(struct.unpack('<I', self.r(script + 0x114, 4))[0], 16)))
            motion['drawn'] = list(struct.unpack('<3i', self.r(field + 0x20, 12))); motion['counter'] = self.r(script + 0xe2, 1)[0]
            actors.append(dict(**motion, rotation=list(struct.unpack('<3H', self.r(field + 0x50, 6))), partner=struct.unpack('<H', self.r(script + 0xe8, 2))[0], object_flags=struct.unpack('<H', self.r(field + 0x58, 2))[0],
                               forward_x=struct.unpack('<h', self.r(script + 0x60, 2))[0], forward_z=struct.unpack('<h', self.r(script + 0x64, 2))[0],
                               speed=struct.unpack('<H', self.r(script + 0x76, 2))[0], character=struct.unpack('<H', self.r(script + 0xe4, 2))[0],
                               direction=list(struct.unpack('<3H', self.r(script + 0x104, 6)))))
        after = dict(vars=self.r(VARS, 0x800).hex(), entities=[self.read_entity(ENTITIES + a * 0x200) for a in range(ACTOR_COUNT)], actors=actors,
                    windows=[struct.unpack('<h', self.r(WINDOWS + window * 0x498 + 0x0c, 2))[0] for window in range(4)],
                    party=list(struct.unpack('<3I', self.r(PARTY_ACTORS, 12))), in_gear=list(self.r(CAMPAIGN + 0x22b1, 3)), controlled=struct.unpack('<I', self.r(CONTROLLED, 4))[0],
                    calls=[call for call in self.calls if call['name'] not in ('sync', 'talk')],
                    yielded=struct.unpack('<I', self.r(0x800b00c0, 4))[0], ended=struct.unpack('<I', self.r(0x800affec, 4))[0])
        if 'seats' in case: after['seats'] = list(struct.unpack('<3h', self.r(0x8006be2c, 6))); after['running'] = struct.unpack('<I', self.r(0x800afd1c, 4))[0]
        if 'gear_actors' in case: after['drawn_objects'] = [(struct.unpack('<I', self.r(ACTORS + actor * 0x5c + 4, 4))[0] - 0x80110000) // 0x100 for actor in range(ACTOR_COUNT)]
        if code[:2] in (b'\xfe\x1f', b'\xfe\x20'):   # the objects' own positions (+0..+8, by object index)
            for actor in range(ACTOR_COUNT): actors[actor]['object_position'] = list(struct.unpack('<3i', self.r(0x80110000 + actor * 0x100, 12)))
        if any('triangles' in words for words in case['actors']):
            for actor in range(ACTOR_COUNT):
                field, script = ACTORS + actor * 0x5c, ENTITIES + actor * 0x200
                actors[actor].update(triangles=list(struct.unpack('<4h', self.r(script + 8, 8))), walk_height=struct.unpack('<h', self.r(script + 0x72, 2))[0], normal=list(struct.unpack('<3i', self.r(script + 0x50, 12))),
                                     matrix=list(struct.unpack('<9h', self.r(field + 0xc, 18))) + list(struct.unpack('<3i', self.r(field + 0x20, 12))))
        after['push'] = [struct.unpack('<h', self.r(0x800b218c, 2))[0], struct.unpack('<H', self.r(0x800b2178, 2))[0]]
        if 'rigs' in case:
            after['rigs'] = struct.unpack('<i', self.r(0x800b2264, 4))[0]
            after['rig_resources'] = list(struct.unpack('<8H', self.r(0x800b21dc, 16)))   # 800b21dc[slot], 93's resource * 2
            for slot in range(8):
                if self.r(RIGS + 0x40 * slot + 0x34, 1)[0] == 0: self.calls.append(dict(name='rig_pause', args=[slot], ra=0))
            after['calls'] = [call for call in self.calls if call['name'] not in ('sync', 'talk')]
        if 'rig_word' in case: after['rig_word'] = struct.unpack('<h', self.r(0x800b234a, 2))[0]
        if any('look' in words for words in case['actors']):
            after['looks'] = [dict(rig=struct.unpack('<H', self.r(ENTITIES + a * 0x200 + 0x128, 2))[0], rate=struct.unpack('<h', self.r(ENTITIES + a * 0x200 + 0x11e, 2))[0],
                                   w134=struct.unpack('<I', self.r(ENTITIES + a * 0x200 + 0x134, 4))[0], lift=struct.unpack('<h', self.r(ENTITIES + a * 0x200 + 0xee, 2))[0]) for a in range(ACTOR_COUNT)]
        if any('sprite' in words for words in case['actors']):
            sprites = []
            for actor in range(ACTOR_COUNT):
                script = ENTITIES + actor * 0x200; travel = TRAVEL + 0x40 * actor
                table, = struct.unpack('<I', self.r(travel + 0x18, 4))
                sprites.append(dict(signal=struct.unpack('<H', self.r(travel + 0xc, 2))[0], colours=list(self.r(script + 0xfc, 6)), flags130=struct.unpack('<I', self.r(script + 0x130, 4))[0]))
                if table:
                    # 8002303c(object, count, 0) allocated count * 4 bytes (80031bdc's size argument); entries 1.. are the handler's.
                    count = next(call['args'][0] for call in self.calls if call['name'] == 'alloc') // 4
                    entries = list(struct.unpack(f'<{2 * count}h', self.r(table, 4 * count)))
                    self.calls.append(dict(name='pages', args=[actor] + entries[2:], ra=0, origin=entries[:2]))
            after['sprites'] = sprites
            after['calls'] = [call for call in self.calls if call['name'] not in ('sync', 'talk')]
        after['ground_byte'], after['stand'] = struct.unpack('<hh', self.r(0x800b234c, 4)); after['entry_modes'] = list(self.r(0x800b2355, 2))
        after['launch'] = list(struct.unpack('<Hhhh', self.r(0x800b2340, 8)))
        if 'jump' in case: after['jump'] = dict(still=struct.unpack('<h', self.r(0x800adb02, 2))[0], counter=struct.unpack('<h', self.r(0x800b2342, 2))[0], index=struct.unpack('<I', self.r(0x800adb28, 4))[0])
        after['material_table'] = list(struct.unpack('<4I', self.r(0x80141000, 16)))
        after['party_words'] = [struct.unpack('<H', self.r(0x800b2348, 2))[0], self.r(0x800b21cc, 1)[0], self.r(0x800b21ce, 1)[0], self.r(0x800b21cf, 1)[0]]
        after['seed'] = struct.unpack('<I', self.r(0x8005a1fc, 4))[0]; after['turn_rate'] = struct.unpack('<h', self.r(0x800b21b4, 2))[0]
        after['field'] = struct.unpack('<I', self.r(CURRENT_FIELD, 4))[0]; after['gears'] = struct.unpack('<I', self.r(GEAR_GRAPHICS, 4))[0]
        self.collect(case, after)
        return after


def instruction(rng, op):
    if op == 0x100000: op = 0x4a
    if op in (RIDERS, TOGGLE): return bytes([0xfe, 0x1f])   # not run: 800ace24 / 800ace90 is called directly
    def u16(v): return struct.pack('<H', v & 0xffff)
    def literal_or_variable(values): return u16(0x8000 | rng.choice(values)) if rng.random() < 0.7 else u16(base.variable(rng))
    if op == 0x1ca: return bytes([0xfe, 0xca, rng.choice([0, 0, 1, 1, 2, 5])])
    if op == 0x105: return bytes([0xfe, 0x05, rng.choice([0, 1, 2, 3, 0xfb, 0xff, 0xfe, 0xfd])]) + literal_or_variable([0, 1, 2, 3]) + u16(rng.randrange(0x400))
    if op == 0x18b: return bytes([0xfe, 0x8b]) + u16(base.variable(rng))
    if op == 0x1ce: return bytes([0xfe, 0xce]) + literal_or_variable([0, 0x40, 0x20, 0x7fff])
    if op == 0x1c5: return bytes([0xfe, 0xc5]) + literal_or_variable([0, 1, 2, 3, 0xf]) + literal_or_variable([0, 1, 5, 0x20, 0xfff])
    if op == 0x15b: return bytes([0xfe, 0x5b]) + literal_or_variable([0, 0x10, 0x40, 0x5b, 0x200, 0x7fff])
    if op == 0xdd:
        flags = rng.randrange(256)
        return bytes([op]) + (struct.pack('<h', rng.choice([0, 1, 2, 3, 4, -1])) if flags & 0x80 else u16(base.variable(rng))) + (struct.pack('<h', rng.randrange(-0x8000, 0x8000)) if flags & 0x40 else u16(base.variable(rng))) + bytes([flags])
    if op == 0x138: return bytes([0xfe, 0x38]) + u16(base.variable(rng)) + bytes([rng.choice([0, 1, 2, 3, 0xfb, 0xff, 0xfe, 0xfd]), rng.choice([0, 1, 2, 3, 0xfb, 0xff, 0xfe, 0xfd])])
    if op == 0x15e: return bytes([0xfe, 0x5e]) + literal_or_variable([0, 1, 2, 3, 4, 7, 8, 0x7fff])
    if op == 0x1a6: return bytes([0xfe, 0xa6]) + literal_or_variable([0x0e, 0x0f, 0x16, 0x18, 0x19, 0x123, 0]) + literal_or_variable([0, 0x80, 0xff, 1])
    if op == 0x1a7: return bytes([0xfe, 0xa7]) + b''.join(literal_or_variable([0x0e, 0x0f, 0x16, 0x18, 0x19, 0x123, 0]) + literal_or_variable([0, 0x80, 0xff, 1]) for _ in range(2))
    if op == 0x1c1: return bytes([0xfe, 0xc1]) + u16(base.variable(rng)) + u16(base.variable(rng)) + u16(0x8000 | rng.randrange(3))
    if op == 0x1ae: return bytes([0xfe, 0xae]) + literal_or_variable([0, 1, 0xff]) + literal_or_variable([3, 5, 0x20]) + literal_or_variable([0, 4, 0x10, 0x7fff])
    if op == 0x91: return bytes([op, rng.choice([0, 1, 2, 3, 5, 11, 0xff])]) + u16(rng.randrange(0x400))
    if op == 0x1c3: return bytes([0xfe, 0xc3])
    if op == 0x1c4: return bytes([0xfe, 0xc4, rng.choice([0, 1, 2, 3, 0xfb, 0xff, 0xfe, 0xfd])])
    if op == 0x106: return bytes([0xfe, 0x06, rng.choice([0, 1, 2, 3, 0xfb, 0xff, 0xfe, 0xfd])]) + literal_or_variable([0, 1, 2, 3]) + u16(rng.randrange(0x400))
    if op == 0x16: return bytes([op]) + literal_or_variable([0, 1, 2, 3, 5, 0xfc, 0xfd, 0xfe, 0xff, 11, 0x40])
    if op == 0x11f: return bytes([0xfe, 0x1f])
    if op == 0x120: return bytes([0xfe, 0x20, rng.randrange(3)])
    if op in (0x59,): return bytes([op])
    if op == 0x80: return bytes([op, rng.randrange(4), rng.choice([0, 1, 2, 3, 4, 0xff])]) + literal_or_variable([0, 1, 0x80, 0xff, 0x100, 0x7fff])
    if op == 0x1b6: return bytes([0xfe, 0xb6, rng.choice([0, 1, 2, 3, 0xfb, 0xff, 0xfe])])
    if op == 0x1b7: return bytes([0xfe, 0xb7]) + literal_or_variable([0, 1, 2, 0xff])
    if op == 0x1b8: return bytes([0xfe, 0xb8, rng.choice([0, 1, 2])]) + literal_or_variable([0, 1, 2, 3, 4, 5])
    if op == 0x101: return bytes([0xfe, 0x01])
    if op == 0x147: return bytes([0xfe, 0x47]) + literal_or_variable([0x80, 0x40, 0x100, 0, 0x7fff])
    if op == 0x121: return bytes([0xfe, 0x21]) + literal_or_variable([0, 1, 2, 3, 5, 0xfc, 0xfd, 0xfe, 0xff, 11, 0x40])
    if op in (0x23, 0xa7, 0x0c, 0x46): return bytes([op])
    if op == 0x19:
        flags = rng.randrange(256)
        return bytes([op]) + b''.join(struct.pack('<h', rng.randrange(-3000, 3000)) if flags & mask else u16(base.variable(rng)) for mask in (0x80, 0x40)) + bytes([flags])
    if op == 0x1d: return bytes([op]) + struct.pack('<3h', rng.randrange(-3000, 3000), rng.randrange(-3000, 3000), rng.randrange(-500, 500))
    if op == 0x5f: return bytes([op, rng.randrange(8) if rng.random() < 0.8 else rng.randrange(16)])
    if op == 0x21: return bytes([op]) + literal_or_variable([0, 1, 0x100, 0x1000, 0x7fff])
    if op in (0xbd, 0xbe, 0xbf, 0xc0, 0xc1, 0xc2): return bytes([op]) + literal_or_variable([0, 1, 0x80, 0x400, 0x7ff])
    if op == 0x69: return bytes([op]) + u16(0x8000 | rng.randrange(16))
    if op == 0x22: return bytes([op])
    if op == 0x93: return bytes([op]) + literal_or_variable([0, 1, 2, 0x10, 0x7f])
    if op == 0x6a: return bytes([op]) + u16(0x8000 | rng.randrange(16))
    if op in (0x10, 0x11):
        # Variable operands only where the variable bank's random words keep the squared distance inside 32 bits; a
        # larger sum makes SquareRoot0 index outside its table, which the runtime refuses.
        flags = rng.randrange(256) | 0xe0
        start = bytes([op, 0]) + b''.join(struct.pack('<h', rng.randrange(-2000, 2000)) if flags & mask else u16(base.variable(rng)) for mask in (0x80, 0x40, 0x20)) + bytes([flags])
        return start + (bytes([op, 1]) if op == 0x10 else bytes([op, 1]) + u16(0x8000 | rng.choice([1, 3, 10, 40])))
    if op in (0xc4, 0xc5): return bytes([op, rng.choice([0, 0, 1, rng.randrange(256)])])
    if op in (0xe8, 0xe9): return bytes([op]) + u16(0x8000 | rng.choice([0, 1, 4, 0x40])) + u16(0x8000 | rng.choice([1, 2, 0x1f, 0x40])) + u16(0x8000 | rng.choice([0x1000, 0x1001, 0, 0x400, 0x800, 0x123]))
    def flagged(offsets, extra=b''):
        flags = rng.randrange(256)
        return b''.join(struct.pack('<h', rng.randrange(-3000, 3000)) if flags & mask else u16(base.variable(rng)) for mask in offsets) + extra + bytes([flags])
    if op in (0x24, 0x25): return bytes([op, rng.choice([0, 1, 2, 3, 0xfb, 0xff, 0xfe])])
    if op == 0x1b:
        flags = rng.randrange(256)
        return bytes([op]) + b''.join(struct.pack('<h', rng.randrange(-3000, 3000)) if flags & mask else u16(base.variable(rng)) for mask in (0x80, 0x40)) + bytes([rng.randrange(4), flags])
    if op == 0x1c:
        flags = rng.randrange(256)
        return bytes([op]) + (struct.pack('<h', rng.randrange(-3000, 3000)) if flags & 0x80 else u16(base.variable(rng))) + bytes([flags])
    if op == 0x11c: return bytes([0xfe, 0x1c]) + flagged((0x80, 0x40, 0x20))
    if op in (0x67, 0x68): return bytes([op, rng.choice([0, 1, 2, 3, 0xfb, 0xff, 0xfe])]) + u16(0x8000 | rng.randrange(8))
    if op in (0x6b, 0x6c): return bytes([op]) + literal_or_variable([0, 1, 2, 3, 7, 9])
    if op == 0xaa: return bytes([op, rng.randrange(8)])
    if op == 0x11e: return bytes([0xfe, 0x1e, rng.choice([0, 1, 1, 2, 0xff])])
    if op == 0x2d: return bytes([op, rng.choice([0, 1, 2, 3, 0xfb, 0xff, 0xfe])]) + b''.join(u16(base.variable(rng)) for _ in range(3))
    if op in (0x52, 0x53): return bytes([op, rng.choice([0, 1, 2, 3, 0xfb, 0xff])]) + (literal_or_variable([0, 1, 2, 5, 30]) if op == 0x53 else b'')
    if op == 0x44: return bytes([op]) + literal_or_variable([0, 0x400, 0x800, 0xc00, 0x123]) + literal_or_variable([0, 1, 2, 5, 30])
    if op in (0x4e, 0x4f): op = 0x4a if op == 0x4e else 0x4b   # same layout; the caller puts the opcode back
    if op in (0x4a, 0x4b):
        flags = rng.randrange(256)
        start = bytes([op]) + b''.join(struct.pack('<h', rng.randrange(-1500, 1500)) if flags & mask else u16(base.variable(rng)) for mask in (0x80, 0x40)) + bytes([flags])
        start = start + (literal_or_variable([0, 1, 2, 5, 30]) if op == 0x4b else b'')
        return start
    if op in (0x4c, 0x4d, 0x50, 0x51):
        flags = rng.randrange(256)
        def coord(mask, low, high): return struct.pack('<h', rng.randrange(low, high)) if flags & mask else u16(base.variable(rng))
        start = bytes([op]) + coord(0x80, -1500, 1500) + coord(0x40, -1500, 1500) + bytes([flags]) + coord(0x20, -1500, 1500)
        return start + (literal_or_variable([0, 1, 2, 5, 30]) if op in (0x4d, 0x51) else b'')
    if op == 0x45:
        flags = rng.randrange(256)
        return bytes([op]) + literal_or_variable([0, 0x400, 0x800, 0xc00, 0x123]) + (struct.pack('<h', rng.randrange(-1500, 1500)) if flags & 0x80 else u16(base.variable(rng))) + literal_or_variable([0, 1, 2, 5, 30]) + bytes([flags])
    if op in (0x54, 0x55):
        flags = rng.randrange(256)
        return bytes([op, rng.randrange(4)]) + (struct.pack('<h', rng.randrange(-1500, 1500)) if flags & 0x80 else u16(base.variable(rng))) + bytes([flags]) + (literal_or_variable([0, 1, 2, 5, 30]) if op == 0x55 else b'')
    if op in (0x103, 0x104, 0x109): return bytes([0xfe, op & 0xff]) + literal_or_variable([0x1000, 0x800, 0, 1, 0x7fff, 0x2000])
    if op == 0x108: return bytes([0xfe, 0x08]) + b''.join(literal_or_variable([0x1000, 0x800, 0, 0x7fff, 0x2000]) for _ in range(3))
    if op == 0xf8: return bytes([op, rng.choice(list(range(8)) + [8, 0xff])]) + u16(rng.choice([1, 0x8000, 0x800, 0x40, rng.randrange(0x10000)]))
    if op == 0xf9: return bytes([op, rng.choice([0, 1, 2, 3, 0xfb, 0xff, 0xfe])])
    if op == 0xf6: return bytes([op, rng.choice([0, 1, 2, 3, 0xff])])
    if op == 0x139: return bytes([0xfe, 0x39]) + literal_or_variable([0x1000, 0x800, 0, 0x7fff])
    if op == 0x7f: return bytes([op]) + literal_or_variable([0, 0x400, 0x800, 0x7fff])
    if op == 0x17:
        flags = rng.randrange(256)
        return bytes([op]) + b''.join(struct.pack('<h', rng.randrange(-3000, 3000)) if flags & (0x80 >> corner) else u16(base.variable(rng)) for corner in range(8)) + bytes([flags])
    if op == 0x1e: return bytes([op])
    if op == 0x2c: return bytes([op, rng.choice([0, 1, 2, 5, 0x20, 0xff, rng.randrange(256)])])
    if op in (0x6f, 0x1a): return bytes([op, rng.choice([0, 1, 2, 3, 0xfb, 0xff, 0xfe])]) if op == 0x6f else bytes([op, rng.randrange(4)])
    if op == 0x117: return bytes([0xfe, 0x17, rng.choice([0, 1, 2, 3, 0xfb, 0xff, 0xfe]), rng.choice([0, 1, 2, 3, 0xfb, 0xff, 0xfd])])
    if op == 0x18: return bytes([op]) + bytes(rng.choice([0, 0, 1, 0x10, 0x7f, 0xff]) for _ in range(4))
    if op in (0x27, 0x28, 0x29): return bytes([op, rng.choice([0, 1, 2, 3, 0xfb, 0xff, 0xfe])])
    if op == 0x0b: return bytes([op]) + literal_or_variable([0, 1, 2, 5, 9])
    if op == 0x57:
        # A start form (byte +1: 0/1/2, bit 0x80 = land on walk layer +6) and its continuation 57 03, or 57 0f.
        if rng.random() < 0.1: return bytes([op, 0x0f])
        form = rng.choice([0, 1, 2]) | rng.choice([0, 0, 0x80]); flags = rng.randrange(256)
        def operand(mask, literals):
            return struct.pack('<h', rng.choice(literals)) if flags & mask else struct.pack('<H', base.variable(rng))
        start = bytes([op, form]) + operand(0x80, list(range(-2000, 2000, 7))) + operand(0x40, list(range(-2000, 2000, 7)))
        start += operand(0x20, [0, 1, 2, 3] if form & 0x80 else list(range(-1500, 1500, 11)))
        start += operand(0x10, [1, 2, 3, 5, 10, 30, 60] if form & 3 != 2 else [0, 10, 100, 400, -50]) + bytes([flags])
        return start + bytes([op, rng.choice([3, 3, 7])])
    if op == 0x115: return bytes([0xfe, 0x15]) + literal_or_variable([0, 1, 2, 5]) + literal_or_variable([0, 1, 3, 0x10])
    if op == 0x141: return bytes([0xfe, 0x41]) + u16(0x8000 | rng.choice([0, 1, 2, 3, 7]))
    if op == 0x5d: return bytes([op, rng.choice([0, 1, 2, 5, 0xff, rng.randrange(256)])])
    if op == 0x5e: return bytes([op])
    if op == 0x2e: return bytes([op]) + u16(base.variable(rng))
    if op == 0x70: return bytes([op, rng.choice([0, 1, 2])])
    if op in (0xd7, 0xd8, 0xd9): return bytes([op]) + literal_or_variable([0, 1, 0x400, 0x800, 0xfff, 0x7fff])
    if op == 0xfa: return bytes([op, rng.choice([0, 1, 2, 3, 4, 5, 6, 9]), rng.choice([0, 1, 2, 3, 0xfb, 0xff, 0xfe])]) + literal_or_variable([0, 1, 0x80, 0x400, 0x7ff])
    if op == 0x89: return bytes([op, rng.choice([0, 1, 2, 3, 0xfb, 0xff, 0xfe])]) + literal_or_variable([0, 1, 10, 100, 1000, 0x7fff]) + u16(rng.randrange(0x400))
    if op == 0xdb: return bytes([op]) + u16(0x8000 | rng.choice([0, 1, 5, 31])) + literal_or_variable([0, 1, 0xfff, 0x1000, 0x7fff, 0x8000 & 0x7fff])
    if op in (0x1b5, 0x143, 0x144, 0x124): return bytes([0xfe, op & 0xff])
    if op == 0x123:
        flags = rng.randrange(256)
        def coord(mask): return struct.pack('<h', rng.choice([0x7fff] if mask == 0x80 and rng.random() < 0.1 else [rng.randrange(-600, 600)])) if flags & mask else u16(base.variable(rng))
        return bytes([0xfe, 0x23]) + b''.join(coord(mask) for mask in (0x80, 0x40, 0x20, 0x10, 0x08, 0x04)) + bytes([flags]) + b''.join(u16(0x8000 | rng.choice([0, 1, 5, 15, 0xff])) for _ in range(3))
    if op == 0x58: return bytes([op]) + literal_or_variable([0, 1, 0x400, 0x800, 0xfff, 0x7fff]) + bytes([rng.choice([0, 1, 2, 2, 3])])
    if op == 0x5c: return bytes([op]) + u16(0x8000 | rng.choice([0, 1, 2, 3, 5]))
    if op in (0x145, 0x14d, 0x14c): return bytes([0xfe, op & 0xff, rng.choice([0, 1, 2, 5, 0xff, rng.randrange(256)])])
    raise ValueError(op)


WALK_TO = 0x100000  # pseudo opcode: 80099ac0 called directly with each slot mode
RIDERS = 0x100001   # pseudo opcode: 800ace24 (the menu's Gear swap, 800ad978(0)) called directly
TOGGLE = 0x100002   # pseudo opcode: 800ace90 (the main loop's L2 + R2 swap at 80078930, 800ad978(1)) called directly
WALK3D = (0x4c, 0x4d, 0x50, 0x51, 0x45, 0x54, 0x55)
OPCODES = [0x11f, 0x120, RIDERS, TOGGLE, *SPRITE_OPS, *LOOK_OPS, 0x1ae, 0x91, 0x1c3, 0x1c4, 0x106, 0x80, 0x1b6, 0x1b8, 0x59, 0x101, 0x147, 0x121, 0xf8, 0xf9, 0xf6, *WALK3D, 0x103, 0x108, 0x104, 0x109, 0x17, 0x1e, 0x139, 0x7f, 0x52, 0x53, 0x4e, 0x4f, 0x44, 0x11e, 0x2d, 0x4a, 0x4b, WALK_TO, 0x24, 0x25, 0x1b, 0x1c, 0x11c, 0x67, 0x68, 0x6b, 0x6c, 0xaa, 0x2c, 0x6f, 0x117, 0x1a, 0x18, 0x28, 0x29, 0x57, 0x16, 0x23, 0xa7, 0x0c, 0x19, 0x1d, 0x5f, 0x21, 0x46, 0xbd, 0xbe, 0xbf, 0xc0, 0xc1, 0xc2, 0x0b, 0x115, 0x141, 0x1b5, 0x143, 0x144, 0x124, 0x123, 0x58, 0x5c, 0x5d, 0x5e, 0x145, 0x14d, 0x14c, 0x2e, 0x70, 0xd7, 0xd8, 0xd9, 0xfa, 0x89, 0xdb, 0x69, 0x22, 0x6a, 0x27, 0x10, 0x11, 0xc4, 0xc5, 0xe8, 0xe9, 0x93]


def actor_words(rng):
    return dict(position=[rng.randrange(-2000, 2000) << 16 | rng.randrange(0x10000) for _ in range(3)], velocity=[rng.randrange(-0x40000, 0x40000) for _ in range(3)], motion40=[rng.randrange(-0x40000, 0x40000) for _ in range(3)],
                step=[rng.randrange(-0x40000, 0x40000) for _ in range(3)], counter=rng.choice([0, 1, 5, 0x1d, 0x1e, 0x1f, 0x40]), frames=rng.choice([0, 1, 2, 5, 30, -1]), idle=rng.choice([0, 2, 0xff]), walk=rng.choice([0xff, 0xff, 3]),
                rotation=[rng.randrange(0x10000) for _ in range(3)], partner=rng.choice([0, 1, 2, 0xff, rng.randrange(0x10000)]), object_flags=rng.randrange(0x10000), forward_x=rng.randrange(-0x8000, 0x8000),
                forward_z=rng.randrange(-0x8000, 0x8000), speed=rng.randrange(0x10000), character=rng.randrange(0x10000), direction=[rng.randrange(0x10000) for _ in range(3)])


def main():
    image, out = sys.argv[1], sys.argv[2]
    per = int(sys.argv[3]) if len(sys.argv) > 3 else 100
    only = {int(code, 16) for code in sys.argv[4].split(',')} if len(sys.argv) > 4 else None   # optional subset (hex codes, fe xx as 1xx)
    box = ActorSandbox(image); rng = random.Random(20261112); cases = []; skipped = {}
    for op in OPCODES:
        if only is not None and op not in only: continue
        for _ in range(per):
            entities = [base.random_entity(rng) for _ in range(ACTOR_COUNT)]
            if op in (0xa7, 0x0c):
                if rng.random() < 0.3: entities[0]['flags0'] &= ~0x4000
                else: entities[0]['flags0'] |= 0x4000
            members = [rng.choice([0, 1, 2, 3, 5, 11]) for _ in range(3)]
            for slot in range(3):
                if rng.random() < 0.2: members[slot] = 0xff
            dialogues = [rng.choice([1, -1, 0x40]) for _ in range(4)]; held_word = 0
            if op in (0xa7, 0x0c) and entities[0]['flags0'] & 0x4000:
                roll = rng.random()
                if roll < 0.25: dialogues[rng.randrange(4)] = 0
                elif roll < 0.5: held_word = rng.choice([1, -1, 3])
            windows = [(rng.choice([0, 0, 1, 2, 5]), rng.choice([0, 0, 1]), rng.choice([0, 1, 7])) for _ in range(4)]
            if op in (0x10, 0x11):
                # Start form at the instruction or its continuation 9 bytes on; a usable speed (+0x76).
                if rng.random() < 0.5: entities[0]['pc'] = START + 9
                for slot in entities[0]['slots']: slot['flags'] = (slot['flags'] & ~0xffff) | rng.choice([0, 1, 5, 0xffff])
            case = dict(code=instruction(rng, op).hex(), bitmap=bytes(rng.randrange(256) for _ in range(0x80)).hex(),
                        entries=[[rng.randrange(0x400) for _ in range(32)] for _ in range(ACTOR_COUNT)],
                        party=[rng.choice([0, 1, 2, 3, 0xff]) for _ in range(3)], characters=members, ended=rng.randrange(2),
                        gears=rng.choice([0, 1]), controlled=rng.randrange(4), change=rng.choice([0, 0, 1]), idle_marks=rng.choice([0, 0, 1]),
                        held=held_word, field=rng.randrange(0x10000), windows=windows, pad=rng.choice([0, rng.randrange(0x10000), (rng.randrange(16) << 12) | rng.randrange(0x1000)]), alternate=rng.choice([0, 0, 1]), view_heading=rng.randrange(-0x800, 0x1000), dialogues=dialogues, in_gear=[rng.randrange(2) for _ in range(3)],
                        vars=bytes(rng.randrange(256) for _ in range(0x800)).hex(), entities=entities, actors=[actor_words(rng) for _ in range(ACTOR_COUNT)])
            case['material_table'] = [rng.randrange(1 << 32) for _ in range(4)]
            case['seed'] = rng.randrange(1 << 32); case['turn_rate'] = rng.randrange(-0x8000, 0x8000); case['stand'] = rng.choice([0, 1])
            if op == 0xa7 and rng.random() < 0.7:
                case['jump'] = dict(still=rng.choice([0, 0x1f, 0x20, 0x21, 5]), pressed=rng.choice([0, 0x80, 0x80, rng.randrange(0x10000)]), ticks=rng.choice([0, 3, 0x10]),
                                    counter=rng.choice([0, 0, 1, 5]), enabled=rng.choice([0, 0, 1, -1]), menu=rng.choice([0xff, 0xff, 0xff, 0, 2]),
                                    material=rng.choice([0, 0x400000, 0x400000 | rng.randrange(0x100), rng.randrange(0x100), rng.randrange(1 << 32)]))
                if rng.random() < 0.5: case['pad'] |= 0x80
                # Mostly the controlled actor with control free (no choice waiting, 800b2176 clear), not already jumping.
                if rng.random() < 0.8:
                    entities[0]['flags0'] |= 0x4000; case['held'] = 0; case['dialogues'] = [1] * 4
                    if rng.random() < 0.7: entities[0]['flags0'] &= ~0x1e00
                if rng.random() < 0.5:
                    w = case['actors'][0]; w['previous'] = [((p + 0x80000000 & 0xffffffff) - 0x80000000) >> 16 for p in w['position']]; w['stuck'] = 0
            if op == 0x106:
                case['walk'] = dict(materials=[[rng.randrange(4) for _ in range(8)] for _ in range(4)], triangles=[[rng.randrange(8) for _ in range(4)] for _ in range(ACTOR_COUNT)])
                for words in case['actors']: words['layer'] = rng.randrange(4)
            if op in (0x1b5, 0x143, 0x144, 0x124, 0x123):
                # The party walk words (800b2348, 800b21cc / ce / cf), the party actors distinct, positions near each other,
                # usable speeds (+0x76) and model speeds; +0x68..+0x6e sometimes the position itself (standing still).
                case['party_words'] = [rng.choice([0, 0, 1, 3]), rng.randrange(2), rng.randrange(2), rng.randrange(2)]
                pool = rng.sample(range(4), 3); case['party'] = [pool[slot] if slot == 0 or rng.random() < 0.85 else 0xff for slot in range(3)]
                case['layers'] = 5; case['surfaces'] = [(rng.randrange(0x400), rng.randrange(-1500, 1500)) for _ in range(4)]
                vars = bytearray.fromhex(case['vars'])
                for offset in range(0, 0x800, 2): struct.pack_into('<h', vars, offset, rng.choice([0, 1, 5, 30, rng.randrange(-600, 600)]))
                case['vars'] = vars.hex()
                for words in case['actors']:
                    words['position'] = [rng.randrange(-600, 600) << 16 | rng.randrange(0x10000) for _ in range(3)]
                    words['speed'] = rng.choice([0x100, 0x80, 0x200]); words['model_speed'] = rng.choice([0, 0, 0x40000, 0x400000])
                    words['previous'] = [p >> 16 for p in words['position']] if rng.random() < 0.5 else [rng.randrange(-600, 600) for _ in range(3)]
                    words['stuck'] = rng.choice([0, 1, 0x3f, 0x40, 0x41])
                    words['object_flags'] = rng.choice([0x200, 0x220, 0x240, words['object_flags']])
                    if rng.random() < 0.3:
                        words['position'][0] = (case['actors'][0]['position'][0] & ~0xffff) | rng.randrange(0x10000); words['position'][2] = (case['actors'][0]['position'][2] & ~0xffff) | rng.randrange(0x10000)
            if op == 0x5e and rng.random() < 0.5: entities[0]['flags4'] |= 0x10000
            if op == 0x5c:
                # The slots' Gear records (variables 0x2a + 6*slot: field | layer << 14, x, z), often this field; Gear bytes.
                case['gear_bytes'] = [rng.choice([0, 3, 0xff]) for _ in range(11)]
                case['characters'] = [5 if member == 11 else member for member in case['characters']]   # the guest has no Gear byte
                vars = bytearray.fromhex(case['vars'])
                for slot in range(3):
                    field = case['field'] & 0xfff if rng.random() < 0.7 else rng.randrange(0x1000)
                    struct.pack_into('<Hhh', vars, 0x2a + 6 * slot, field | rng.randrange(4) << 14, rng.randrange(-1500, 1500), rng.randrange(-1500, 1500))
                case['vars'] = vars.hex(); case['layers'] = rng.choice([1, 2, 3, 5]); case['surfaces'] = [(rng.randrange(0x400), rng.randrange(-1500, 1500)) for _ in range(4)]
            if op in (0x59, 0x101): case['actors'][0]['frames'] = rng.choice([15, 31, 47, -1, 0, 14])
            if op in (0xc4, 0xc5, 0xe8, 0xe9):
                for entity in entities: entity['flags12c'] = (entity['flags12c'] & ~0x20) | rng.choice([0, 0x20, 0x20])
            if op == 0x57:
                # Variables the jump reads: small values (layers 0..3, a usable duration or speed).
                vars = bytearray.fromhex(case['vars'])
                for offset in range(0, 0x800, 2): struct.pack_into('<h', vars, offset, rng.choice([1, 2, 3, 5, 30, rng.randrange(1, 1500)]))
                case['vars'] = vars.hex()
                if case['code'][2:4] != '0f' and rng.random() < 0.6: entities[0]['pc'] = START + 11
                # A layer with no triangle under the point (null): 8007b1c4's not-found return (8007b444).
                case['layers'] = rng.choice([1, 2, 3, 4]); case['surfaces'] = [None if rng.random() < 0.25 else (rng.randrange(0x400), rng.randrange(-1500, 1500)) for _ in range(4)]
                words = case['actors'][0]; words['jump_frames'] = rng.choice([0, 1, 5, 30]); words['frames'] = rng.choice([0, 1, 4, 5, 29, 30, 31])
                words['lift'] = rng.randrange(-0x400000, 0x400000); words['gravity'] = rng.choice([0x10000, 0x8000, 0x20000, rng.randrange(-0x40000, 0x40000)]); words['layer'] = rng.randrange(4)
                words['position'] = [rng.randrange(-1500, 1500) << 16 | rng.randrange(0x10000) for _ in range(3)]
            if op in PLACE_OPS:
                # 8009e574 looks up walk layers 0..count-2 (800afb54 - 1) and reads its own layer's height from them.
                case['layers'] = 5; case['surfaces'] = [(rng.randrange(0x400), rng.randrange(-1500, 1500)) for _ in range(4)]
            for words in case['actors']: words['elevation'] = rng.randrange(-0x8000, 0x8000)
            for words in case['actors']: words['linked'] = rng.randrange(256); words['direction11c'] = rng.randrange(0x10000); words['object_c'] = rng.randrange(-0x40000, 0x40000); words['object_14'] = rng.randrange(-0x40000, 0x40000)
            for words in case['actors']: words['scales'] = [rng.randrange(-0x8000, 0x8000) for _ in range(3)]; words['model2c'] = rng.randrange(0x10000); words['model82'] = rng.randrange(0x10000)
            for words in case['actors']: words['drawn40'] = [rng.randrange(-0x8000, 0x8000) for _ in range(3)]
            for words in case['actors']: words['bounds'] = [rng.randrange(0x10000) for _ in range(4)]; words['layer'] = rng.randrange(4)
            if op == 0x16: case['gear_actors'] = [rng.randrange(ACTOR_COUNT) for _ in range(3)]
            if op in (0x16, 0x5c):   # +0 bit 0 set or not (16 / 5c mask with -0x301 / -0x501, which keep it)
                for entity in entities: entity['flags0'] |= rng.randrange(2)
            if op == 0x120:   # fe 20: a slot's member (8005a444) riding or not, its Gear actor (8006f990) another actor; the walk state 800a0524 copies
                pool = rng.sample(range(ACTOR_COUNT), 4)
                case['gear_actors'] = [pool[0], pool[1], pool[2]]; case['party'] = [pool[3] if rng.random() < 0.5 else rng.choice([a for a in range(ACTOR_COUNT) if a != g]) for g in case['gear_actors']]
                case['characters'] = [rng.choice([0, 1, 2, 5, 0xff]) for _ in range(3)]
                case['in_gear'] = [rng.choice([0, 1, 1]) for _ in range(3)]; case['field'] = rng.randrange(0x10000)
                for entity in entities: entity['flags0'] |= rng.randrange(2)   # a Gear actor that does not run (+0 bit 0) runs again
                for words in case['actors']:
                    words['layer'] = rng.randrange(4); words['position'] = [rng.randrange(-3000, 3000) << 16 | rng.randrange(0x10000) for _ in range(3)]
                    words['triangles'] = [rng.randrange(-1, 0x400) for _ in range(4)]; words['walk_height'] = rng.randrange(-0x8000, 0x8000)
                    words['normal'] = [rng.randrange(-0x1000, 0x1001) for _ in range(3)]; words['matrix'] = [rng.randrange(-0x8000, 0x8000) for _ in range(9)] + [rng.randrange(-0x100000, 0x100000) for _ in range(3)]
            if op == TOGGLE:   # 800ace90 from the main loop: marks by slot 0's +0x22b1 and 8001acf0, then 800ad978(1)
                pool = rng.sample(range(ACTOR_COUNT), 4)
                case['gear_actors'] = pool[:3]; case['party'] = [0xff if rng.random() < 0.15 else pool[3] if rng.random() < 0.5 else rng.choice([a for a in range(ACTOR_COUNT) if a != g]) for g in case['gear_actors']]
                case['characters'] = [rng.choice([0, 1, 2, 5, 0xff]) for _ in range(3)]
                case['gear_bytes'] = [rng.choice([0xff, rng.randrange(0x30)]) for _ in range(11)]
                # An empty party slot (80062590 word 0xff) has no actor (8005a444 0xff).
                case['party'] = [0xff if character == 0xff else actor for actor, character in zip(case['party'], case['characters'])]
                case['in_gear'] = [rng.choice([0, 1]) for _ in range(3)]; case['seats'] = [rng.choice([0, 1]) for _ in range(3)]
                case['gears'] = rng.choice([0, 1, 1, 1]); case['field'] = rng.randrange(0x10000)
                case['call'] = [0x800ace90, 0]
                for entity in entities: entity['flags0'] |= rng.randrange(2)
                for words in case['actors']:
                    words['layer'] = rng.randrange(4); words['position'] = [rng.randrange(-3000, 3000) << 16 | rng.randrange(0x10000) for _ in range(3)]
                    words['triangles'] = [rng.randrange(-1, 0x400) for _ in range(4)]; words['walk_height'] = rng.randrange(-0x8000, 0x8000)
                    words['normal'] = [rng.randrange(-0x1000, 0x1001) for _ in range(3)]; words['matrix'] = [rng.randrange(-0x8000, 0x8000) for _ in range(9)] + [rng.randrange(-0x100000, 0x100000) for _ in range(3)]
            if op == RIDERS:   # 800ace24 after the menu: snapshot 8006be2c against +0x22b1, then 800ad978(0) boards (800ad4d4) or leaves (800acfd0)
                pool = rng.sample(range(ACTOR_COUNT), 4)   # four actors: a member may be another slot's Gear actor
                case['gear_actors'] = pool[:3]; case['party'] = [0xff if rng.random() < 0.15 else pool[3] if rng.random() < 0.5 else rng.choice([a for a in range(ACTOR_COUNT) if a != g]) for g in case['gear_actors']]
                case['characters'] = [rng.choice([0, 1, 2, 5, 0xff]) for _ in range(3)]
                case['in_gear'] = [rng.choice([0, 1]) for _ in range(3)]; case['seats'] = [rng.choice([0, 1]) for _ in range(3)]
                case['gears'] = rng.choice([0, 1, 1, 1]); case['field'] = rng.randrange(0x10000)
                case['call'] = [0x800ace24, 0]
                for entity in entities: entity['flags0'] |= rng.randrange(2)
                for words in case['actors']:
                    words['layer'] = rng.randrange(4); words['position'] = [rng.randrange(-3000, 3000) << 16 | rng.randrange(0x10000) for _ in range(3)]
                    words['triangles'] = [rng.randrange(-1, 0x400) for _ in range(4)]; words['walk_height'] = rng.randrange(-0x8000, 0x8000)
                    words['normal'] = [rng.randrange(-0x1000, 0x1001) for _ in range(3)]; words['matrix'] = [rng.randrange(-0x8000, 0x8000) for _ in range(9)] + [rng.randrange(-0x100000, 0x100000) for _ in range(3)]
            if op == 0x11f:   # fe 1f run by a Gear actor (8006f990) of some slot, its member (8005a444) another actor, on foot or not
                case['gear_actors'] = [rng.choice([0, 0, 1, 2, 3, 0xff]) for _ in range(3)]
                case['party'] = [rng.randrange(1, ACTOR_COUNT) for _ in range(3)]   # a slot whose Gear actor runs names a member (8005a444 0xff would index past the actors)
                case['in_gear'] = [rng.choice([0, 0, 1]) for _ in range(3)]; case['field'] = rng.randrange(0x10000)
                for entity in entities: entity['flags0'] |= rng.randrange(2)   # +0 bit 0 (the masks -0x501 / -0x1801 keep it)
                for words in case['actors']: words['layer'] = rng.randrange(4); words['position'] = [rng.randrange(-3000, 3000) << 16 | rng.randrange(0x10000) for _ in range(3)]
            if op == 0x1ca:
                case['rigs'] = rng.randrange(0, 8); entities[0]['flags12c'] |= rng.randrange(8) << 13; entities[0]['flags4'] |= rng.choice([0, 0x2000])
            if op == 0x93:   # 93: a free rig slot (800b2264 below the module's eight); +4 bits 0 / 11 / 13 vary (the mask is -0x801)
                case['rigs'] = rng.randrange(0, 5)   # 800b225f[slot] = 0 reaches the count 800b2264 from slot 5 (the runtime refuses)
                for entity in entities: entity['flags4'] |= rng.choice([0, 1]) | rng.choice([0, 0x800]) | rng.choice([0, 0x2000])
            if op == 0x1ce: case['rig_word'] = rng.randrange(-0x8000, 0x8000)
            if op in LOOK_OPS:
                for words in case['actors']: words['look'] = dict(rig=rng.randrange(0x10000), rate=rng.randrange(-0x8000, 0x8000), w134=rng.randrange(1 << 32), lift=rng.randrange(-0x8000, 0x8000))
                if op == 0x138:
                    for words in case['actors']: words['position'] = [rng.randrange(-3000, 3000) << 16 | rng.randrange(0x10000) for _ in range(3)]
            if op in SPRITE_OPS:
                for words in case['actors']:
                    words['sprite'] = dict(signal=rng.choice([0, 1, 1, 2, 0xff, rng.randrange(0x10000)]), origin=[rng.randrange(0x400), rng.randrange(0x200)],
                                           colours=[rng.randrange(256) for _ in range(6)], flags130=rng.randrange(1 << 32))
            if op in (0x4e, 0x4f):
                code = bytearray.fromhex(case['code']); code[0] = op; case['code'] = code.hex()
            if op in WALK3D:
                vars = bytearray.fromhex(case['vars'])
                for offset in range(0, 0x800, 2): struct.pack_into('<h', vars, offset, rng.choice([0, 1, 2, 3, 30, rng.randrange(-1500, 1500)]))
                case['vars'] = vars.hex()
                for words in case['actors']: words['position'] = [rng.randrange(-1500, 1500) << 16 | rng.randrange(0x10000) for _ in range(3)]
                words = case['actors'][0]; words['speed'] = rng.choice([0x100, 0x100, 0x80, 0x200, 0x40, 0x1000])
                slot = entities[0]['slots'][entities[0]['current']]
                # The slot modes each layout is read in (a mode of another layout would read its operands as other
                # fields): x, z, y layouts 0 / 1, the direction layout 0 / 3, the actor layout 2 (54 / 55 set it).
                mode = rng.choice({0x45: [0, 3], 0x54: [0, 2], 0x55: [0, 2]}.get(op, [0, 1]))
                slot['flags'] = (slot['flags'] & ~0x1ffffff) | rng.choice([0xffff, 0xffff, 0, 1, 5]) | (mode << 23)
                if op in (0x50, 0x51, 0x45) and rng.random() < 0.5: slot['flags'] &= ~0x1800000   # their first frame
                words['step'] = [rng.randrange(-1500, 1500) for _ in range(3)]
                if rng.random() < 0.3 and op in (0x4c, 0x4d):   # near the target: the arrival branch
                    code = bytes.fromhex(case['code'])
                    if code[5] & 0xe0 == 0xe0 and (slot['flags'] >> 23) & 3 == 0:
                        x, z = struct.unpack_from('<hh', code, 1); y, = struct.unpack_from('<h', code, 6)
                        words['position'] = [(x + rng.randrange(-8, 9)) << 16, (y + rng.randrange(-8, 9)) << 16, (z + rng.randrange(-8, 9)) << 16]
            if op in (0x4a, 0x4b, WALK_TO, 0x52, 0x53, 0x4e, 0x4f, 0x44):
                vars = bytearray.fromhex(case['vars'])
                for offset in range(0, 0x800, 2): struct.pack_into('<h', vars, offset, rng.choice([0, 1, 2, 3, 30, rng.randrange(-1500, 1500)]))
                case['vars'] = vars.hex()
                words = case['actors'][0]; words['speed'] = rng.choice([0x100, 0x100, 0x80, 0x200]); words['direction'][1] = rng.randrange(0x10000)
                words['position'] = [rng.randrange(-1500, 1500) << 16 | rng.randrange(0x10000) for _ in range(3)]
                if rng.random() < 0.3 and op in (0x4a, 0x4b, 0x4e, 0x4f, WALK_TO):   # near the target: the arrival branch
                    code = bytes.fromhex(case['code']); flags = code[5]
                    if flags & 0xc0 == 0xc0:
                        x, z = struct.unpack_from('<hh', code, 1); words['position'][0] = (x + rng.randrange(-8, 9)) << 16; words['position'][2] = (z + rng.randrange(-8, 9)) << 16
                for word in case['actors']: word['model_speed'] = rng.choice([0, 0, 0x40000, 0x20000])
                slot = entities[0]['slots'][entities[0]['current']]
                slot['flags'] = (slot['flags'] & ~0x1ffffff) | rng.choice([0xffff, 0xffff, 0, 1, 5]) | (rng.randrange(4) << 23 if op == WALK_TO else rng.randrange(4) << 23)
                if op in (0x52, 0x53, 0x4e, 0x4f, 0x44) and rng.random() < 0.5: slot['flags'] &= ~0x1800000   # their first frame
                if op == 0x44 and (slot['flags'] >> 23) & 3 in (1, 2): slot['flags'] |= 0x1800000
                if (slot['flags'] >> 23) & 3 == 2 and op not in (0x52, 0x53, 0x44):
                    code = bytearray.fromhex(case['code']); code[1] = rng.choice([0, 1, 2, 3, 0xff, 0xfb]); case['code'] = code.hex()
                if op == WALK_TO: case['call'] = [0x80099ac0, rng.choice([0, 0xffff, 5])]
            if op in (0x10, 0x11): case['actors'][0]['speed'] = rng.choice([0x40, 0x100, 0x200, 0x1000])
            try: case['after'] = box.run_case(case)
            except UcError:
                # A random state the sandbox cannot read back (57 leaving +0x114, the zone pointer, outside memory): not a case.
                skipped[op] = skipped.get(op, 0) + 1
                if skipped[op] > per // 10: raise
                continue
            if box.undefined: continue
            cases.append(case)
    Path(out).write_text(json.dumps(cases))
    print(f'{len(cases)} retail actor cases for {len(OPCODES)} opcodes' + (f'; skipped (unreadable after): {skipped}' if skipped else ''))


if __name__ == '__main__':
    main()
