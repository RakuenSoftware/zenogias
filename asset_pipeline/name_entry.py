"""Original character and Gear name slots edited by the name-entry menu."""
import struct

from .xenogears_disc import unpack


class NameEntryImporter:
    """The kernel's 31 twenty-byte names: 0..10 characters, 11..30 Gears.

    Menu overlay 2600 (801c559c) limits a character name to nine glyphs and a
    Gear name to ten. On exit (801cbbc8) it writes the entered name to the
    three slots its table (menu archive entry 5, +0x20+3n) lists for index n.
    """
    SLOTS = 31

    def __init__(self, disc):
        kernel = disc.file(disc.dirs[16] + 1)
        archive = disc.file(disc.dirs[16] - 1)
        if len(kernel) < self.SLOTS * 20:raise ValueError('Truncated original name slots.')
        count = struct.unpack_from('<I', archive)[0]
        if count < 6:raise ValueError('The menu archive has no name-entry table.')
        start, end = struct.unpack_from('<2I', archive, 4 + 5 * 4)
        self.table = unpack(archive[start:end])
        if len(self.table) < 0x20 + self.SLOTS * 3:raise ValueError('Truncated name-entry slot table.')
        self.names = [self.decode(kernel[slot * 20:slot * 20 + 20]) for slot in range(self.SLOTS)]

    @staticmethod
    def decode(raw):
        # Menu glyphs, one per halfword: 10..19 digits, 1a hyphen, 20..39
        # capitals, 3d..56 small letters; 0f pads the slot.
        text = ''
        for value, high in zip(raw[0::2], raw[1::2]):
            if value in (0x0f, 0x00):break
            if high:raise ValueError('Unverified two-byte name glyph.')
            if 0x10 <= value <= 0x19:text += chr(value - 0x10 + 48)
            elif value == 0x1a:text += '-'
            elif 0x20 <= value <= 0x39:text += chr(value - 0x20 + 65)
            elif 0x3d <= value <= 0x56:text += chr(value - 0x3d + 97)
            else:raise ValueError(f'Unverified name glyph {value:#x}.')
        return text

    def entry(self, index):
        if not 0 <= index < self.SLOTS:raise ValueError('Invalid original name slot.')
        slots = []
        for slot in self.table[0x20 + index * 3:0x23 + index * 3]:
            if slot >= self.SLOTS:raise ValueError('The name-entry table selects a slot outside the kernel names.')
            if slot not in slots:slots.append(slot)
        if not self.names[index]:raise ValueError('The source edits an unnamed slot.')
        return dict(Index=index, Slots=slots, MaxLength=9 if index < 11 else 10, Default=self.names[index])

    def export_catalog(self, indices):
        return dict(Names=self.names, Entries=[self.entry(index) for index in sorted(set(indices))])
