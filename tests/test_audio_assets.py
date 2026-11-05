"""Installation-scoped audio reuse preserves aliases and disc ownership."""
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from asset_pipeline.audio_assets import AudioAssetImporter


class AudioInstallationReuse(unittest.TestCase):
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
