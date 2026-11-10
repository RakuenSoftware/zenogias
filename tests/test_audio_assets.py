"""Installation-scoped audio reuse preserves aliases and disc ownership."""
from pathlib import Path
import json
import struct
import tempfile
import unittest
from unittest.mock import patch

from asset_pipeline.audio_assets import AudioAssetImporter


class AudioInstallationReuse(unittest.TestCase):
    def test_requested_banks_retry_only_incomplete_assets_and_reuse_discovery(self):
        def bank(identifier):
            result=bytearray(48);result[:4]=b'wds ';struct.pack_into('<H',result,32,identifier);return bytes(result)
        reads=[];batches=[]
        class Disc:
            path=Path('/owned/disc.bin');dirs={28:1000}
            def file(self,index):
                reads.append(index)
                if index==24:return bank(0)
                if index in (1018,1020,1022):
                    sequence=bytearray(32);sequence[:4]=b'smds';struct.pack_into('<H',sequence,22,4);return bytes(sequence)
                if index==1017:return bank(4)
                if index==1019:return bank(42)
                raise AssertionError(index)
        def render(arguments,**_):
            job=json.loads(Path(arguments[-1].removeprefix('--audio-job=')).read_text());requests=job['requests'];batches.append([r['sound_id'] for r in requests]);records=[]
            for request in requests:
                banks=[struct.unpack_from('<H',Path(p).read_bytes(),32)[0] for p in request['additional_banks']]
                if request['sound_id'] in (1,2) and 42 not in banks:records.append(dict(required_sample_bank=42))
                else:records.append(dict(source=dict(sample_banks=[4]+banks)))
            Path(job['result']).write_text(json.dumps(records))
            return type('Result',(),dict(returncode=0,stdout='',stderr=''))()
        with tempfile.TemporaryDirectory() as temporary,patch.dict('os.environ',{'GODOT_BIN':'owned-godot'}),patch('asset_pipeline.audio_assets.subprocess.run',side_effect=render):
            records=AudioAssetImporter(Disc()).render([('music',i,Path(temporary)/f'{i}.wav') for i in range(3)])
        self.assertEqual(batches,[[0,1,2],[1,2]])
        self.assertEqual(reads.count(1019),1)
        self.assertEqual(records[0]['source']['sample_banks'],[4,0])
        self.assertEqual(records[1]['source']['sample_banks'],[4,0,42])
        self.assertEqual(records[1]['source']['additional_bank_sha256'],records[2]['source']['additional_bank_sha256'])

    def test_unbanked_field_sound_plays_absent_banks_on_the_boot_list_head(self):
        # 8003e4f0/8003e44c keep the registered-list head (bank 0) when 800383ec finds no bank; an unbanked
        # field sound has only the boot banks and the music bank registered (field 290's sound test, sound 300).
        def bank(identifier):
            result=bytearray(48);result[:4]=b'wds ';struct.pack_into('<H',result,32,identifier);return bytes(result)
        jobs=[]
        class Disc:
            path=Path('/owned/disc.bin');dirs={4:500,28:1000}
            def file(self,index):
                if index in (24,26,27,1005):return bank({24:0,26:1,27:2,1005:5}[index])
                if index==500+0xa8-2:
                    sequence=bytearray(32);sequence[:4]=b'seds';return bytes(sequence)
                if 1017<=index<1017+160:return b''
                raise AssertionError(index)
        def render(arguments,**_):
            job=json.loads(Path(arguments[-1].removeprefix('--audio-job=')).read_text());records=[]
            for request in job['requests']:
                jobs.append(dict(request))
                wanted={300:198,301:38}.get(request['sound_id'])
                if wanted is not None and wanted not in request.get('fallback_banks',[]):records.append(dict(required_sample_bank=wanted))
                else:records.append(dict(source=dict(sample_banks=[0],absent_banks=request.get('fallback_banks',[]))))
            Path(job['result']).write_text(json.dumps(records))
            return type('Result',(),dict(returncode=0,stdout='',stderr=''))()
        with tempfile.TemporaryDirectory() as temporary,patch.dict('os.environ',{'GODOT_BIN':'owned-godot'}),patch('asset_pipeline.audio_assets.subprocess.run',side_effect=render):
            records=AudioAssetImporter(Disc()).render([('sound',300,Path(temporary)/'300.wav')])
            self.assertEqual(records[0]['source']['absent_banks'],[198])
            self.assertEqual(jobs[-1]['fallback_banks'],[198])
            # A boot-resident bank cannot be absent: the request stays rejected.
            with self.assertRaisesRegex(ValueError,'No original sample bank 38 supplies sound 301'):
                AudioAssetImporter(Disc()).render([('sound',301,Path(temporary)/'301.wav')])
            # Only unbanked field sounds have the proven residency; other families still reject.
            with self.assertRaisesRegex(ValueError,'No original sample bank 198 supplies field_sound'):
                AudioAssetImporter(Disc()).render([('field_sound',(5<<16)|300,Path(temporary)/'f.wav')])

    def test_field_music_selects_the_resident_common_bank1(self):
        def bank(identifier):
            result=bytearray(48);result[:4]=b'wds ';struct.pack_into('<H',result,32,identifier);return bytes(result)
        reads=[]
        class Disc:
            path=Path('/owned/disc.bin');dirs={28:1000}
            def file(self,index):
                reads.append(index)
                if index==24:return bank(0)
                if index==26:return bank(1)
                if index==1066:
                    sequence=bytearray(32);sequence[:4]=b'seds';struct.pack_into('<H',sequence,22,5);return bytes(sequence)
                if index==1017:return bank(5)
                raise AssertionError(index)
        def render(arguments,**_):
            job=json.loads(Path(arguments[-1].removeprefix('--audio-job=')).read_text());records=[]
            for request in job['requests']:
                banks=[struct.unpack_from('<H',Path(p).read_bytes(),32)[0] for p in request['additional_banks']]
                records.append(dict(source=dict(sample_banks=[5]+banks)) if 1 in banks else dict(required_sample_bank=1))
            Path(job['result']).write_text(json.dumps(records))
            return type('Result',(),dict(returncode=0,stdout='',stderr=''))()
        with tempfile.TemporaryDirectory() as temporary,patch.dict('os.environ',{'GODOT_BIN':'owned-godot'}),patch('asset_pipeline.audio_assets.subprocess.run',side_effect=render):
            records=AudioAssetImporter(Disc()).render([('music',24,Path(temporary)/'24.wav')])
        self.assertEqual(records[0]['source']['sample_banks'],[5,0,1])
        self.assertNotIn(1019,reads)

    def test_gear_sound_banks_share_the_overlay_resource_route_and_sequence_layout(self):
        def bank(identifier):
            result=bytearray(48);result[:4]=b'wds ';struct.pack_into('<H',result,32,identifier);return bytes(result)
        def container(*members):
            offset=4+4*len(members);table=[]
            for member in members:table.append(offset if member else 0);offset+=len(member)
            return struct.pack(f'<{len(members)+1}I',len(members),*table)+b''.join(members)
        sequence=bytearray(32);sequence[:4]=b'seds';struct.pack_into('<2H',sequence,20,256,0)
        resource=container(b'\0'*8,container(b'',bytes(sequence),b'',b'',b'',b''))
        reads=[]
        class Disc:
            path=Path('/owned/disc.bin');dirs={42:2000,44:3000}
            def file(self,index):
                reads.append(index)
                if index==24:return bank(0)
                if index in (3003,3004):return bank(3005-index)
                if index in (2002,2003,2006,2106,2171,2192,2196):return resource
                raise AssertionError(index)
        jobs=[]
        def render(arguments,**_):
            job=json.loads(Path(arguments[-1].removeprefix('--audio-job=')).read_text())
            jobs.extend((request['sound_id'],[struct.unpack_from('<H',Path(path).read_bytes(),32)[0] for path in request['additional_banks']]) for request in job['requests'])
            Path(job['result']).write_text(json.dumps([dict(source={}) for _ in job['requests']]))
            return type('Result',(),dict(returncode=0,stdout='',stderr=''))()
        with tempfile.TemporaryDirectory() as temporary,patch.dict('os.environ',{'GODOT_BIN':'owned-godot'}),patch('asset_pipeline.audio_assets.subprocess.run',side_effect=render):
            folder=Path(temporary)
            # Heimdal 5, Schpariel 173, Sword Seraph 194, Clawknight 198.
            AudioAssetImporter(Disc()).render([('gear_sound',bank_index*256+7,folder/f'{bank_index}.wav') for bank_index in (5,173,194,198)])
            self.assertEqual([index for index in reads if 2000<=index<3000],[2003,2171,2192,2196])
            self.assertEqual(jobs,[(256<<16|7,[1,2])]*4)
            # Vierge 4, Stier 8 and the second Gigafoot model 108 take the same route.
            del reads[:],jobs[:]
            AudioAssetImporter(Disc()).render([('gear_sound',bank_index*256+7,folder/f'{bank_index}.wav') for bank_index in (4,8,108)])
            self.assertEqual([index for index in reads if 2000<=index<3000],[2002,2006,2106])
            self.assertEqual(jobs,[(256<<16|7,[1,2])]*3)
            with self.assertRaisesRegex(ValueError,'Unverified Gear sound resource'):
                AudioAssetImporter(Disc()).render([('gear_sound',7*256+7,folder/'7.wav')])

    def test_music_keeps_resident_bank_available_for_sequence_bank_changes(self):
        def bank(identifier):
            result=bytearray(48);result[:4]=b'wds ';struct.pack_into('<H',result,32,identifier);return bytes(result)
        class Disc:
            path=Path('/owned/disc.bin')
            dirs={28:1000}
            def file(self,index):
                if index==24:return bank(0)
                if index==1050:
                    sequence=bytearray(32);sequence[:4]=b'smds';struct.pack_into('<H',sequence,22,4);return bytes(sequence)
                if index==1017:return bank(4)
                raise AssertionError(index)
        def render(arguments,**_):
            job=json.loads(Path(arguments[-1].removeprefix('--audio-job=')).read_text())
            request=job['requests'][0]
            self.assertEqual(Path(request['bank']).read_bytes(),bank(4))
            self.assertEqual([Path(path).read_bytes() for path in request['additional_banks']],[bank(0)])
            Path(job['result']).write_text(json.dumps([dict(source=dict(sample_banks=[0,4]))]))
            return type('Result',(),dict(returncode=0,stdout='',stderr=''))()
        with tempfile.TemporaryDirectory() as temporary,patch.dict('os.environ',{'GODOT_BIN':'owned-godot'}),patch('asset_pipeline.audio_assets.subprocess.run',side_effect=render):
            records=AudioAssetImporter(Disc()).render([('music',16,Path(temporary)/'music.wav')])
        self.assertEqual(records[0]['source']['sample_banks'],[0,4])

    def test_aliases_and_folders_share_one_render_per_disc_source(self):
        disc=object();other_disc=object();cache={};rendered=[]
        def render(owner,jobs):
            records=[]
            for kind,identifier,destination in jobs:
                rendered.append((owner.disc,kind,identifier));destination.write_bytes(f'{kind}/{identifier}'.encode())
                records.append(dict(frames=31,sample_rate=44100,loop_start=None,source=dict(executable_sha256='owned-driver')))
            return records
        def encode(arguments,**_):
            source=Path(arguments[arguments.index('-i')+1]);Path(arguments[-1]).write_bytes(b'OggS'+source.read_bytes())
        with tempfile.TemporaryDirectory() as temporary,patch.object(AudioAssetImporter,'render',render),patch('asset_pipeline.audio_assets.subprocess.run',side_effect=encode):
            root=Path(temporary)
            first=AudioAssetImporter.install(disc,root/'one',[('sound',1,'sound/attack.a'),('sound',1,'sound/attack.b')],cache=cache)
            second=AudioAssetImporter.install(disc,root/'two',[('sound',1,'sound/attack.c'),('sound',2)],cache=cache)
            third=AudioAssetImporter.install(other_disc,root/'three',[('sound',1)],cache=cache)
            self.assertEqual(rendered,[(disc,'sound',1),(disc,'sound',2),(other_disc,'sound',1)])
            self.assertEqual(first['sound/attack.a'],first['sound/attack.b'])
            self.assertEqual(first['sound/attack.a'],second['sound/attack.c'])
            self.assertEqual((root/'one'/first['sound/attack.a']['file']).read_bytes(),(root/'two'/second['sound/attack.c']['file']).read_bytes())
            self.assertEqual(third['sound/1']['source'],first['sound/attack.a']['source'])
            with self.assertRaises(ValueError):AudioAssetImporter.install(disc,root/'invalid',[('sound',1,'music/wrong-family')],cache=cache)


if __name__=='__main__':unittest.main()
