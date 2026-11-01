import hashlib
import io
import json
from pathlib import Path
import tempfile
import unittest
import zipfile
from PIL import Image
from asset_pipeline.content_pack import install_pack


class ContentPackTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        image = Image.new('RGB', (640, 448), (13, 42, 73))
        data = io.BytesIO()
        image.save(data, format='PNG')
        self.data = data.getvalue()

    def tearDown(self):
        self.temp.cleanup()

    def pack(self, key='title', filename='images/title.png', digest=None):
        record = dict(file=filename)
        if digest is not None:record['sha256'] = digest
        manifest = dict(schema=1, id='test-hd', name='Synthetic HD fixture', assets={key: record})
        source = self.root / 'pack.zip'
        with zipfile.ZipFile(source, 'w') as archive:
            archive.writestr('pack.json', json.dumps(manifest))
            archive.writestr(filename, self.data)
        return source

    def test_installs_pack_separately_and_hashes_assets(self):
        dest = install_pack(self.pack(), self.root / 'packs')
        manifest = json.loads((dest / 'pack.json').read_text())
        self.assertEqual((dest / 'images/title.png').read_bytes(), self.data)
        self.assertEqual(manifest['assets']['title']['sha256'], hashlib.sha256(self.data).hexdigest())
        self.assertFalse((self.root / 'manifest.json').exists())

    def test_rejects_path_escape(self):
        with self.assertRaisesRegex(ValueError, 'Unsafe'):
            install_pack(self.pack(filename='../outside.png'), self.root / 'packs')
        self.assertFalse((self.root / 'outside.png').exists())

    def test_rejects_event_code_replacement(self):
        with self.assertRaisesRegex(ValueError, 'not executable events'):
            install_pack(self.pack(key='title_events'), self.root / 'packs')

    def test_rejects_hash_mismatch_and_duplicate_id(self):
        with self.assertRaisesRegex(ValueError, 'checksum'):
            install_pack(self.pack(digest='0' * 64), self.root / 'packs')
        dest = install_pack(self.pack(), self.root / 'packs')
        before = (dest / 'pack.json').read_bytes()
        with self.assertRaisesRegex(ValueError, 'already installed'):
            install_pack(self.pack(), self.root / 'packs')
        self.assertEqual((dest / 'pack.json').read_bytes(), before)
