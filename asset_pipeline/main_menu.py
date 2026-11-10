"""The in-field main menu's installed catalogue.

The retail program is disc file ``dirs[16]+3`` (menu mode 0), loaded at
0x801c5000 by the executable's 8001c1a8 and entered at 801c62a8. Only data the
native screens need is exported; the screens themselves are native.
"""
import hashlib
import json
from pathlib import Path
import struct

from .gear_equipment import GearEquipmentImporter
from .name_entry import NameEntryImporter
from .rig_assets import RigAssetImporter
from .text import messages
from .xenogears_disc import unpack


class MainMenuImporter:
    BASE = 0x801c5000
    ITEMS = 150
    WEAPONS = 100
    ACCESSORIES = 200
    # 801ddf24 lists twelve ether cells and 801e1ac8 thirteen deathblow rows.
    ETHER_CELLS = 12
    DEATHBLOWS = 13
    # 801c531c dispatches the confirmed cursor through the ten words at the
    # overlay's start: seven main-menu entries, then the save-point mode's three.
    DISPATCH = (0x801c5448, 0x801c53b8, 0x801c53d0, 0x801c53e0, 0x801c5400, 0x801c5410, 0x801c5430,
                0x801c5380, 0x801c5390, 0x801c5440)
    # 801c55a0 draws the entries from the (orb glyph, label glyph) pairs at
    # 801ea19c with 801e8978; the labels are composites in menu archive member 2.
    LABELS = 0x801ea19c
    OPTIONS = 0x801ea1ec
    STATUS_OPTIONS = ('Equip', 'Abilities', 'Skills')
    GEAR_OPTIONS = ('Equip', 'Abilities', 'Gear Option', 'Get ON - OFF')
    FILE_OPTIONS = ('Delete', 'Copy', 'Save')
    ENTRIES = (('exit', 'Exit', 265, 305), ('file', 'File', 266, 304), ('gear', 'Gear', 267, 303),
               ('abilities', 'Abilities', 268, 302), ('items', 'Items', 269, 301), ('equip', 'Equip', 270, 300),
               ('status', 'Status', 271, 299))

    def __init__(self, disc):
        self.overlay = disc.file(disc.dirs[16] + 3)
        if len(self.overlay) < self.LABELS - self.BASE + 56:raise ValueError('Truncated original main-menu program.')
        if struct.unpack_from('<10I', self.overlay) != self.DISPATCH:raise ValueError('Unverified original main-menu dispatch.')
        pairs = struct.unpack_from('<14I', self.overlay, self.LABELS - self.BASE)
        if pairs != tuple(glyph for entry in self.ENTRIES for glyph in entry[2:]):raise ValueError('Unverified original main-menu entries.')
        # 801e86c8 draws an entry's options from row (main cursor) of 801ea1ec: four (orb, label) pairs, 0xffff ends the row.
        rows = {row: struct.unpack_from('<8I', self.overlay, self.OPTIONS - self.BASE + row * 32) for row in (1, 2, 6)}
        if rows[6] != (272, 308, 273, 307, 274, 306, 0xffff, 0xffff):raise ValueError('Unverified original Status options.')
        if rows[2] != (272, 318, 273, 317, 274, 316, 275, 319) or rows[1] != (272, 298, 273, 297, 274, 295, 0xffff, 0xffff):raise ValueError('Unverified original Gear or File options.')
        self.names = NameEntryImporter(disc).names[:11]
        if any(not name for name in self.names):raise ValueError('An original character has no name.')
        # 801c72bc(0) loads the menu directory's table file: member 0 is the 150 sixteen-byte item
        # records ([work+0x330]+0x1c), member 14 their description text ([work+0x42c]+0x1180).
        tables = RigAssetImporter.parts(disc.file(disc.dirs[16]))
        records = unpack(tables[0]);names = messages(RigAssetImporter.parts(unpack(disc.file(disc.dirs[1] + 5)))[22]);descriptions = messages(unpack(tables[14]))
        if len(records) < self.ITEMS * 16 or len(names) < self.ITEMS or len(descriptions) < self.ITEMS:raise ValueError('Truncated original item tables.')
        self.items = []
        for item in range(self.ITEMS):
            descriptor, availability, factor, flags, mask = struct.unpack_from('<HB', records, item * 16 + 4) + (records[item * 16 + 8],) + struct.unpack_from('<HH', records, item * 16 + 10)
            # 801e31c0 reads only these effect bits; 0x0001 selects the two debug routines by factor.
            self.items.append(dict(Name=names[item]['text'].strip('\n'), Description=descriptions[item]['text'].strip('\n').replace('\n', ' '),
                                   Availability=availability, Party=bool(descriptor & 1), Factor=factor, Flags=flags, Mask=mask))
        # 801c7490..7518 loads table members 1 and 2 as the character weapon and accessory records
        # ([work+0x330]+0 and +4) the recalculation 801e36d4 reads; names as in the shops.
        system = RigAssetImporter.parts(unpack(disc.file(disc.dirs[1] + 5)))
        weapons = unpack(tables[1]);accessories = unpack(tables[2]);weapon_names = messages(system[23]);accessory_names = messages(system[17])
        if len(weapons) < self.WEAPONS * 16 or len(accessories) < self.ACCESSORIES * 16 or len(weapon_names) < self.WEAPONS or len(accessory_names) < 150:raise ValueError('Truncated original equipment tables.')
        # 801c76fc..7740 loads members 52 and 53 as the description text of character weapons and accessories
        # ([work+0x434]+0xa00, +0xa04); 801dff5c draws lines id*3..id*3+2 of the hovered entry.
        weapon_text = messages(unpack(tables[52]));accessory_text = messages(unpack(tables[53]))
        if len(weapon_text) != self.WEAPONS * 3 or len(accessory_text) != 450:raise ValueError('Unverified original equipment descriptions.')
        def described(text, item):return ' '.join(line for line in (text[item * 3 + row]['text'].strip('\n') for row in range(3)) if line) if item * 3 + 2 < len(text) else ''
        self.weapons = [dict(Name=weapon_names[item]['text'].strip('\n'), Description=described(weapon_text, item), Mask=struct.unpack_from('<H', weapons, item * 16)[0], Class=weapons[item * 16 + 6],
                             Trait0=struct.unpack_from('<H', weapons, item * 16 + 8)[0], Trait2=weapons[item * 16 + 10], Trait3=weapons[item * 16 + 11], Power=weapons[item * 16 + 12])
                        for item in range(self.WEAPONS)]
        self.accessories = [dict(Name=accessory_names[item]['text'].strip('\n') if item < len(accessory_names) else '', Description=described(accessory_text, item), Mask=struct.unpack_from('<H', accessories, item * 16)[0], Armour=accessories[item * 16 + 8],
                                 Effect=accessories[item * 16 + 9], Value=struct.unpack_from('<H', accessories, item * 16 + 10)[0], Amount=accessories[item * 16 + 12],
                                 Select=accessories[item * 16 + 13], Group=struct.unpack_from('<H', accessories, item * 16 + 14)[0]) for item in range(self.ACCESSORIES)]
        if any(record['Effect'] > 10 for record in self.accessories):raise ValueError('Unverified accessory effect type.')
        # The Equip screen (801e05d0) relies on these: the wearer test 801c865c masks with 1 << id (801e96a8), the
        # row-mode input table 801c515c, and loaded-ammunition counters that start at 100 in the New Game block.
        if struct.unpack_from('<16H', self.overlay, 0x801e96a8 - self.BASE) != tuple(1 << character for character in range(16)):raise ValueError('Unverified original wearer masks.')
        if struct.unpack_from('<11I', self.overlay, 0x801c515c - self.BASE) != (0x801e0c5c, 0x801e0c9c, 0x801e0c5c, 0x801e0cd4, 0x801e0c04, 0x801e0bfc, 0x801e0f24, 0x801e0f24, 0x801e0f24, 0x801e0d08, 0x801e0d2c):raise ValueError('Unverified original Equip inputs.')
        kernel = disc.file(disc.dirs[16] + 1);offset, count = disc.AMMUNITION_COUNTERS
        if len(kernel) < offset + count or any(value != 100 for value in kernel[offset:offset + count]):raise ValueError('Unverified initial ammunition counters.')
        # The Abilities list (801ddf24 in mode 0) and the Status screen's deathblow list (801e20c8). 801c72bc loads table
        # member 3+id as a character's technique block ([work+0x330]+0x20+id*4: 22 attack rows of 0x28 bytes, then 16
        # ether rows at +0x370), member 15 as the ether descriptions ([work+0x430]+0x1080, lines (id*16+cell)*2 and +1)
        # and member 43 as the deathblow requirement table ([work+0x438]+0x2578); 80033908 names ethers from system
        # member 20 (id*16+cell) and 80033784 deathblows from system member id.
        if struct.unpack_from('<16H', self.overlay, 0x801e96c8 - self.BASE) != tuple(0x8000 >> index for index in range(16)):raise ValueError('Unverified original ability masks.')
        if struct.unpack_from('<11I', self.overlay, 0x801c512c - self.BASE) != (0x801de1a0, 0x801de1ec, 0x801de1c8, 0x801de204, 0x801de154, 0x801de198, 0x801de238, 0x801de238, 0x801de238, 0x801de218, 0x801de224):raise ValueError('Unverified original Abilities inputs.')
        # 801dc3d8 enables a cell only when 801e97f0[id] has its bit (1 << cell): the ethers that work outside battle.
        self.ether_usable = list(struct.unpack_from('<11H', self.overlay, 0x801e97f0 - self.BASE))
        if self.ether_usable != [2, 0, 1, 0, 6, 0, 0, 1, 0, 1, 0]:raise ValueError('Unverified field-usable ethers.')
        ether_names = messages(system[20]);ether_text = messages(unpack(tables[15]));requirements = unpack(tables[43])
        if len(ether_names) < 11 * 16 or len(ether_text) < 11 * 32 or len(requirements) < 11 * 0x110:raise ValueError('Truncated original ability tables.')
        # The menu's copy of the requirement table is the Result program's (asset_pipeline/battle_rules.py result_tables).
        if requirements != unpack(RigAssetImporter.parts(disc.file(disc.dirs[18]))[0]):raise ValueError('The menu and Result deathblow requirement tables differ.')
        line = lambda text, index:text[index]['text'].strip()
        self.ethers = [];self.deathblows = []
        for character in range(11):
            block = unpack(tables[3 + character]);deathblow_names = messages(system[character])
            if len(block) < 0x370 + 16 * 0x28:raise ValueError('Truncated original technique block.')
            # Ether row +0 bit 0 targets the whole party and +0x13 is the EP cost. 801e35bc heals by byte +0x11 of row
            # (cell) of the block's FIRST table, the attack rows, not of the ether row: the original's own indexing.
            self.ethers.append([dict(Name=line(ether_names, character * 16 + cell), Description=' '.join(text for text in (line(ether_text, (character * 16 + cell) * 2 + row) for row in range(2)) if text),
                                     Cost=block[0x370 + cell * 0x28 + 0x13], Party=bool(struct.unpack_from('<H', block, 0x370 + cell * 0x28)[0] & 1), Power=block[cell * 0x28 + 0x11]) for cell in range(self.ETHER_CELLS)])
            # 801e1ac8: deathblow row i < 7 shows byte +0x17 of attack row 7+i as its AP cost; requirement k of row i is
            # the u16 at id*0x110 + i*14 + k*2 (801e1418). A name table shorter than thirteen rows leaves the rest blank:
            # the original would read past it, but those rows have no reachable requirement.
            self.deathblows.append(dict(Names=[line(deathblow_names, row) if row < len(deathblow_names) else '' for row in range(self.DEATHBLOWS)], Ap=[block[(row + 7) * 0x28 + 0x17] for row in range(7)],
                                        Requirements=[list(struct.unpack_from('<7H', requirements, character * 0x110 + row * 14)) for row in range(self.DEATHBLOWS)]))
        # 801e1544 (state 1) draws the bytes of row i of 801e97ac, five per row, skipping 0xff, as glyphs of the menu set
        # [work+0x2dc] (bundle member 2, where 0..9 are the digits 801c80b8 produces and 0x10 the money window's G):
        # 0xf9 is the Cross button, 0xfa Triangle, 0xfb Square. Their AP (3, 1, 2) sums to the AP column of rows 0..6.
        self.deathblow_buttons = [[glyph for glyph in self.overlay[0x801e97ac - self.BASE + row * 5:0x801e97ac - self.BASE + row * 5 + 5] if glyph != 0xff] for row in range(self.DEATHBLOWS)]
        if any(glyph not in (0xf9, 0xfa, 0xfb) for row in self.deathblow_buttons for glyph in row):raise ValueError('Unverified deathblow button glyphs.')
        if [sum({0xf9: 3, 0xfa: 1, 0xfb: 2}[glyph] for glyph in row) for row in self.deathblow_buttons[:7]] != [4, 5, 5, 6, 6, 6, 6]:raise ValueError('Unverified deathblow button AP.')
        if [(character, cell) for character in range(11) for cell in range(self.ETHER_CELLS) if self.ether_usable[character] >> cell & 1 and self.ethers[character][cell]['Party']] != [(4, 2)]:raise ValueError('Unverified whole-party field ethers.')
        if any(self.ether_usable[character] >> cell & 1 and not self.ethers[character][cell]['Name'] for character in range(11) for cell in range(self.ETHER_CELLS)):raise ValueError('A field-usable ether has no name.')
        usable = [item for item, record in enumerate(self.items) if record['Availability'] & 0x80]
        if usable != [1, 2, 3, 4, 5, 6, 7, 8, 9, 33, 34, 46, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 63, 64, 65, 72, 73, 74, 75]:raise ValueError('Unverified field-usable items.')
        if [item for item in usable if self.items[item]['Availability'] & 0x20] != [50]:raise ValueError('Unverified location-gated items.')
        if any(self.items[item]['Flags'] & ~0xc007 for item in usable):raise ValueError('A field-usable item carries an effect the field routine ignores.')

        self._gear(disc, tables, system)

    # 801e3c2c / 801e433c read the pilot table 801e9808 (byte-equal to the Gear shop's 801d70f4); 801e3ecc mirrors Gear
    # g < 7 into the record its jump table 801c522c names, passing it in a1 with `ori a1, zero, linked` at these addresses.
    PILOTS = (0, 0, 1, 2, 3, 4, 5, 7, 8, 6, 1, 9, 3, 4, 5, 0, 9, 15, 15, 15)
    LINKS = ((0x801e3f1c, 0x801e3f58, 1), (0x801e3f5c, 0x801e3f98, 15), (0x801e3f9c, 0x801e3fd8, 10), (0x801e3fdc, 0x801e4018, 11),
             (0x801e401c, 0x801e4058, 12), (0x801e4080, 0x801e40bc, 13), (0x801e4114, 0x801e414c, 14))
    # Gear blocks (table members 22+gear) hold sixteen Gear ether rows at +0x348 and four option rows at +0x5c8; Gears 17..19 are
    # shorter than that, so no list of theirs is defined.
    GEAR_BLOCKS = 17

    def _gear(self, disc, tables, system):
        if tuple(self.overlay[0x801e9808 - self.BASE:0x801e9808 - self.BASE + 20]) != self.PILOTS:raise ValueError('Unverified original Gear pilot table.')
        shop = disc.file(disc.dirs[16] + 8)
        if tuple(shop[0x120f4:0x120f4 + 20]) != self.PILOTS:raise ValueError('The menu and shop Gear pilot tables differ.')
        for gear, (case, call, linked) in enumerate(self.LINKS):
            if struct.unpack_from('<I', self.overlay, 0x801c522c + gear * 4 - self.BASE)[0] != case or struct.unpack_from('<I', self.overlay, call - self.BASE)[0] != 0x34050000 | linked:raise ValueError('Unverified original Gear mirror.')
        # 801e23cc: the four Gear options (label row 2) and the texts 801ea568: Equip, Ability, Ability, Get on / Get off.
        menu_text = messages(unpack(RigAssetImporter.parts(disc.file(disc.dirs[16] - 1))[3]))
        if tuple(self.overlay[0x801ea568 - self.BASE:0x801ea568 - self.BASE + 12]) != (0x12, 0x11, 0x77, 0x78, 0x13, 0x14, 0x12, 0x11, 0x77, 0x79, 0x13, 0x14):raise ValueError('Unverified original Gear texts.')
        self.boarding = [menu_text[0x78]['text'].strip(), menu_text[0x79]['text'].strip()]
        if self.boarding != ['Get on', 'Get off']:raise ValueError('Unverified original Get on / Get off texts: ' + repr(self.boarding))
        self.gear_equipment = GearEquipmentImporter(disc).export_catalog()
        ether_names = messages(system[48]); option_names = messages(system[52]); ether_text = messages(unpack(tables[20])); option_text = messages(unpack(tables[21]))
        line = lambda text, index:text[index]['text'].strip() if index < len(text) else ''
        self.gear_ethers = []; self.gear_options = []
        for gear in range(self.GEAR_BLOCKS):
            block = unpack(tables[22 + gear])
            if len(block) < 0x5c8 + 4 * 0x28:raise ValueError('Truncated original Gear block.')
            # 801dc3d8 modes 1 and 2: cost +0x13 of a Gear ether row, flags +0 (bit 0: every slot) and fuel +0x24 of an option row.
            self.gear_ethers.append([dict(Name=line(ether_names, gear * 16 + cell), Description=' '.join(text for text in (line(ether_text, (gear * 16 + cell) * 2 + row) for row in range(2)) if text),
                                          Cost=block[0x348 + cell * 0x28 + 0x13]) for cell in range(self.ETHER_CELLS)])
            self.gear_options.append([dict(Name=line(option_names, gear * 4 + option), Description=' '.join(text for text in (line(option_text, gear * 8 + option * 2 + row) for row in range(2)) if text),
                                           Fuel=struct.unpack_from('<H', block, 0x5c8 + option * 0x28 + 0x24)[0], Party=bool(struct.unpack_from('<H', block, 0x5c8 + option * 0x28)[0] & 1)) for option in range(4)])
            # 801e4998 computes the first option's fuel when the block is loaded; the disc leaves it 0.
            if self.gear_options[-1][0]['Name'] != 'Fix Frame HP' or self.gear_options[-1][0]['Fuel'] != 0 or self.gear_options[-1][0]['Party']:raise ValueError('Unverified original Fix Frame HP row.')

    def export_catalog(self):
        return dict(Schema=1, Names=self.names, StatusOptions=list(self.STATUS_OPTIONS), GearOptions=list(self.GEAR_OPTIONS), FileOptions=list(self.FILE_OPTIONS), Items=self.items, Weapons=self.weapons, Accessories=self.accessories,
                    Ethers=self.ethers, EtherUsable=self.ether_usable, Deathblows=self.deathblows, DeathblowButtons=self.deathblow_buttons,
                    GearEquipment=self.gear_equipment, GearEthers=self.gear_ethers, GearOptionRows=self.gear_options, Boarding=self.boarding,
                    Entries=[dict(Id=identifier, Label=label, Orb=orb, Glyph=glyph) for identifier, label, orb, glyph in self.ENTRIES],
                    Source=dict(directory=16, file=3, base=self.BASE, entry=0x801c62a8, dispatch=0x801c531c, labels=self.LABELS,
                                overlay_sha256=hashlib.sha256(self.overlay).hexdigest()))

    def install(self, destination):
        destination = Path(destination);destination.mkdir(parents=True, exist_ok=True)
        document = self.export_catalog()
        raw = (json.dumps(document, separators=(',', ':')) + '\n').encode();filename = 'main-menu.json'
        (destination / filename).write_bytes(raw)
        return {'main_menu.catalog': dict(file=filename, sha256=hashlib.sha256(raw).hexdigest(), source=document['Source'])}
