"""The in-field main menu's installed catalogue.

The retail program is disc file ``dirs[16]+3`` (menu mode 0), loaded at
0x801c5000 by the executable's 8001c1a8 and entered at 801c62a8. Only data the
native screens need is exported; the screens themselves are native.
"""
import hashlib
import json
from pathlib import Path
import struct

from .name_entry import NameEntryImporter
from .rig_assets import RigAssetImporter
from .text import messages
from .xenogears_disc import unpack


class MainMenuImporter:
    BASE = 0x801c5000
    ITEMS = 150
    WEAPONS = 100
    ACCESSORIES = 200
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
        self.weapons = [dict(Name=weapon_names[item]['text'].strip('\n'), Mask=struct.unpack_from('<H', weapons, item * 16)[0], Class=weapons[item * 16 + 6],
                             Trait0=struct.unpack_from('<H', weapons, item * 16 + 8)[0], Trait2=weapons[item * 16 + 10], Trait3=weapons[item * 16 + 11], Power=weapons[item * 16 + 12])
                        for item in range(self.WEAPONS)]
        self.accessories = [dict(Name=accessory_names[item]['text'].strip('\n') if item < len(accessory_names) else '', Mask=struct.unpack_from('<H', accessories, item * 16)[0], Armour=accessories[item * 16 + 8],
                                 Effect=accessories[item * 16 + 9], Value=struct.unpack_from('<H', accessories, item * 16 + 10)[0], Amount=accessories[item * 16 + 12],
                                 Select=accessories[item * 16 + 13], Group=struct.unpack_from('<H', accessories, item * 16 + 14)[0]) for item in range(self.ACCESSORIES)]
        if any(record['Effect'] > 10 for record in self.accessories):raise ValueError('Unverified accessory effect type.')
        usable = [item for item, record in enumerate(self.items) if record['Availability'] & 0x80]
        if usable != [1, 2, 3, 4, 5, 6, 7, 8, 9, 33, 34, 46, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 63, 64, 65, 72, 73, 74, 75]:raise ValueError('Unverified field-usable items.')
        if [item for item in usable if self.items[item]['Availability'] & 0x20] != [50]:raise ValueError('Unverified location-gated items.')
        if any(self.items[item]['Flags'] & ~0xc007 for item in usable):raise ValueError('A field-usable item carries an effect the field routine ignores.')

    def export_catalog(self):
        return dict(Schema=1, Names=self.names, StatusOptions=list(self.STATUS_OPTIONS), GearOptions=list(self.GEAR_OPTIONS), FileOptions=list(self.FILE_OPTIONS), Items=self.items, Weapons=self.weapons, Accessories=self.accessories,
                    Entries=[dict(Id=identifier, Label=label, Orb=orb, Glyph=glyph) for identifier, label, orb, glyph in self.ENTRIES],
                    Source=dict(directory=16, file=3, base=self.BASE, entry=0x801c62a8, dispatch=0x801c531c, labels=self.LABELS,
                                overlay_sha256=hashlib.sha256(self.overlay).hexdigest()))

    def install(self, destination):
        destination = Path(destination);destination.mkdir(parents=True, exist_ok=True)
        document = self.export_catalog()
        raw = (json.dumps(document, separators=(',', ':')) + '\n').encode();filename = 'main-menu.json'
        (destination / filename).write_bytes(raw)
        return {'main_menu.catalog': dict(file=filename, sha256=hashlib.sha256(raw).hexdigest(), source=document['Source'])}
