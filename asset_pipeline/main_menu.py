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


class MainMenuImporter:
    BASE = 0x801c5000
    # 801c531c dispatches the confirmed cursor through the ten words at the
    # overlay's start: seven main-menu entries, then the save-point mode's three.
    DISPATCH = (0x801c5448, 0x801c53b8, 0x801c53d0, 0x801c53e0, 0x801c5400, 0x801c5410, 0x801c5430,
                0x801c5380, 0x801c5390, 0x801c5440)
    # 801c55a0 draws the entries from the (orb glyph, label glyph) pairs at
    # 801ea19c with 801e8978; the labels are composites in menu archive member 2.
    LABELS = 0x801ea19c
    ENTRIES = (('exit', 'Exit', 265, 305), ('file', 'File', 266, 304), ('gear', 'Gear', 267, 303),
               ('abilities', 'Abilities', 268, 302), ('items', 'Items', 269, 301), ('equip', 'Equip', 270, 300),
               ('status', 'Status', 271, 299))

    def __init__(self, disc):
        self.overlay = disc.file(disc.dirs[16] + 3)
        if len(self.overlay) < self.LABELS - self.BASE + 56:raise ValueError('Truncated original main-menu program.')
        if struct.unpack_from('<10I', self.overlay) != self.DISPATCH:raise ValueError('Unverified original main-menu dispatch.')
        pairs = struct.unpack_from('<14I', self.overlay, self.LABELS - self.BASE)
        if pairs != tuple(glyph for entry in self.ENTRIES for glyph in entry[2:]):raise ValueError('Unverified original main-menu entries.')
        self.names = NameEntryImporter(disc).names[:11]
        if any(not name for name in self.names):raise ValueError('An original character has no name.')

    def export_catalog(self):
        return dict(Schema=1, Names=self.names,
                    Entries=[dict(Id=identifier, Label=label, Orb=orb, Glyph=glyph) for identifier, label, orb, glyph in self.ENTRIES],
                    Source=dict(directory=16, file=3, base=self.BASE, entry=0x801c62a8, dispatch=0x801c531c, labels=self.LABELS,
                                overlay_sha256=hashlib.sha256(self.overlay).hexdigest()))

    def install(self, destination):
        destination = Path(destination);destination.mkdir(parents=True, exist_ok=True)
        document = self.export_catalog()
        raw = (json.dumps(document, separators=(',', ':')) + '\n').encode();filename = 'main-menu.json'
        (destination / filename).write_bytes(raw)
        return {'main_menu.catalog': dict(file=filename, sha256=hashlib.sha256(raw).hexdigest(), source=document['Source'])}
