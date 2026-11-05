"""Independent synthetic sectors; no original game assets in fixtures."""
from pathlib import Path
import struct
import tempfile
import unittest
from unittest.mock import patch

from asset_pipeline.xenogears_disc import XenogearsDisc


class DiscAssetTests(unittest.TestCase):
    def test_executable_follows_boot_configuration_and_root_extent(self):
        for filename in (b'SLUS_006.64;1',b'SLUS_006.69;1'):
            executable=bytearray(4096);executable[:8]=b'PS-X EXE';struct.pack_into('<I',executable,28,2048)
            configuration=b'BOOT = cdrom:\\'+filename+b'\r\nTCB = 4\r\n'
            volume=bytearray(2048);volume[:7]=b'\x01CD001\x01';struct.pack_into('<H',volume,128,2048);struct.pack_into('<I',volume,158,22);struct.pack_into('<I',volume,166,2048)
            directory=bytearray(2048);offset=0
            for name,sector,payload in ((b'SYSTEM.CNF;1',180,configuration),(filename,185,executable)):
                length=33+len(name)+(len(name)%2==0);record=bytearray(length);record[0]=length;record[32]=len(name);record[33:33+len(name)]=name
                struct.pack_into('<I',record,2,sector);struct.pack_into('<I',record,10,len(payload));directory[offset:offset+length]=record;offset+=length;self.put(sector,payload)
            self.put(16,volume);self.put(22,directory);self.path.write_bytes(self.raw)
            with XenogearsDisc(self.path) as disc:self.assertEqual(disc.executable(),bytes(executable))
            executable[:8]=b'BAD FILE';self.put(185,executable);self.path.write_bytes(self.raw)
            with XenogearsDisc(self.path) as disc,self.assertRaisesRegex(ValueError,'boot executable'):disc.executable()
            executable[:8]=b'PS-X EXE';struct.pack_into('<I',executable,28,4096);self.put(185,executable);self.path.write_bytes(self.raw)
            with XenogearsDisc(self.path) as disc,self.assertRaisesRegex(ValueError,'boot executable'):disc.executable()
        directory[0]=1;self.put(22,directory);self.path.write_bytes(self.raw)
        with XenogearsDisc(self.path) as disc,self.assertRaisesRegex(ValueError,'directory record'):disc.executable()

    def test_initial_party_and_gear_assignments_come_from_kernel_save_data(self):
        data=bytearray(0x231c)
        data[0x1d34:0x1d37]=bytes([0,2,255])
        struct.pack_into('<H',data,0x1d30,5)
        struct.pack_into('<I',data,0x1924,1234)
        struct.pack_into('<4H',data,0x26c+0x4c,7,50,3,10)
        data[0x26c+0x77:0x26c+0x79]=bytes([50,3])
        data[0x26c+0x58:0x26c+0x5b]=bytes([255,12,129])
        data[0x26c+0x6a]=7;data[0x26c+0x74:0x26c+0x77]=bytes([1,0,149])
        struct.pack_into('<H',data,0x26c+0x84,0x8001)
        data[0x16c0+0x17]=3
        for i in range(11):struct.pack_into('<b',data,0x26c+i*0xa4+0xa0,-1)
        struct.pack_into('<b',data,0x26c+2*0xa4+0xa0,3)
        with XenogearsDisc(self.path) as disc,patch.object(disc,'file',return_value=bytes(data)):
            state=disc.initial_campaign_state()
        self.assertEqual(state['party'],[0,2])
        self.assertEqual(state['available_party'],[0,2])
        self.assertEqual(state['assigned_gears']['2'],3)
        self.assertEqual(state['assigned_gears']['1'],-1)
        self.assertEqual(state['gold'],1234)
        expected={name:0 for name in XenogearsDisc.CHARACTER_STATS}
        expected.update(hp=7,max_hp=50,ep=3,max_ep=10,weight_base=50,weight_extra=3,attack=255,defence=12,agility=129,status84=0x8001,ap_per_turn=3)
        expected.update(weapon_id=7,accessory_0=1,accessory_1=0,accessory_2=149)
        expected.update({f'abilities_{word}':0 for word in range(4)})
        self.assertEqual(state['character_stats']['0'],expected)
        self.assertEqual(len(state['character_stats']),11)
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.path = Path(self.temp.name) / 'disc.bin'
        self.raw = bytearray(300 * 2352)
        self.raw[:12] = bytes.fromhex('00ffffffffffffffffffff00')
        self.put(23, b'DS01_XENOGEARS' + bytes(19))
        table = bytearray(32768)
        for index, sector, size in [(1, 60, 4672), (2, 80, 2051), (1164, 100, 155648)]:
            table[index * 7:index * 7 + 7] = sector.to_bytes(3, 'little') + struct.pack('<i', size)
        self.put(24, table)
        directories = [-1] * 61
        directories[4] = directories[25] = 1
        self.put(40, struct.pack('<61h', *directories))
        self.put(80, b'A' * 2048 + b'XYZ')
        self.raw[60 * 2352 + 24:60 * 2352 + 28] = bytes.fromhex('60010180')
        self.raw[60 * 2352 + 18] = 0x42
        self.raw[62 * 2352 - 1] = 0xAB
        texture = bytearray(155648)
        struct.pack_into('<H2x6H', texture, 0, 0x1200, 512, 0, 0, 0, 320, 3)
        struct.pack_into('<H', texture, 18, 75)
        struct.pack_into('<75H', texture, 28, *([3] * 74 + [2]))
        struct.pack_into('<3H', texture, 2048, 0x001f, 0x03e0, 0x7c00)
        self.put(100, texture)
        self.path.write_bytes(self.raw)

    def put(self, sector, payload):
        for offset in range(0, len(payload), 2048):
            block = payload[offset:offset + 2048]
            start = (sector + offset // 2048) * 2352 + 24
            self.raw[start:start + len(block)] = block

    def test_normal_file_crosses_sector_headers_without_including_them(self):
        with XenogearsDisc(self.path) as disc:
            self.assertEqual(disc.file(2), b'A' * 2048 + b'XYZ')

    def test_movie_preserves_raw_xa_sectors_and_audio_subheader(self):
        with XenogearsDisc(self.path) as disc:
            movie, source = disc.movie(2)
            self.assertEqual(len(movie), 4704)
            self.assertEqual(movie[18], 0x42)
            self.assertEqual(movie[-1], 0xAB)
            self.assertEqual(source['fat_index'], 1)

    def test_title_channels_and_chunk_padding(self):
        with XenogearsDisc(self.path) as disc:
            image, _ = disc.title_image()
            self.assertEqual(image.size, (320, 224))
            self.assertEqual([image.getpixel((x, 0)) for x in range(3)],
                             [(255, 0, 0), (0, 255, 0), (0, 0, 255)])
            self.assertEqual(image.getpixel((319, 223)), (0, 0, 0))

    def test_rejects_truncated_raw_image(self):
        self.path.write_bytes(self.raw[:-1])
        with self.assertRaisesRegex(ValueError, 'multiple of 2352'):
            XenogearsDisc(self.path)

    def test_rejects_invalid_movie_sector_count(self):
        struct.pack_into('<i', self.raw, 24 * 2352 + 24 + 7 + 3, 4671)
        self.path.write_bytes(self.raw)
        with XenogearsDisc(self.path) as disc:
            with self.assertRaisesRegex(ValueError, 'sector count'):
                disc.movie(2)

    def test_rejects_unknown_title_layout(self):
        struct.pack_into('<H', self.raw, 100 * 2352 + 24 + 18, 74)
        self.path.write_bytes(self.raw)
        with XenogearsDisc(self.path) as disc:
            with self.assertRaisesRegex(ValueError, 'layout'):
                disc.title_image()


if __name__ == '__main__':
    unittest.main()
