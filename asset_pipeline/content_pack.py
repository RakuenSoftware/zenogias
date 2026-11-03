"""Install a declarative community audiovisual pack beside the original content."""
import hashlib
import json
import math
from pathlib import Path, PurePosixPath
import re
import tempfile
import zipfile


def install_pack(source, packs_root):
    source, packs_root = Path(source), Path(packs_root)
    packs_root.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='xeno-pack-', dir=packs_root.parent) as temporary:
        stage = Path(temporary)
        with zipfile.ZipFile(source) as archive:
            manifest = json.loads(archive.read('pack.json'))
            if manifest.get('schema') != 1 or not re.fullmatch(r'[a-z0-9][a-z0-9_.-]{0,63}', str(manifest.get('id', ''))):
                raise ValueError('Invalid content-pack identity/schema.')
            if not isinstance(manifest.get('name'), str) or not isinstance(manifest.get('assets'), dict) or not manifest['assets']:
                raise ValueError('A content pack needs a name and audiovisual assets.')
            files = {}
            for key, record in manifest['assets'].items():
                supported = key in ['boot_movie', 'opening_movie', 'stars_movie', 'title'] or key.startswith('menu_') or key.startswith(('music/','sound/')) or key.startswith('graphics/') or key.startswith('fmv/')
                if not supported or key in ['title_events', 'disc1_archive', 'disc2_archive']:
                    raise ValueError('Packs may override audiovisual assets, not executable events: ' + key)
                if not isinstance(record, dict) or not isinstance(record.get('file'), str):
                    raise ValueError('Invalid pack asset record.')
                path = PurePosixPath(record['file'])
                if path.is_absolute() or '..' in path.parts or '\\' in str(path) or not path.parts:
                    raise ValueError('Unsafe content-pack asset path.')
                suffix = path.suffix.lower()
                expected = '.ogv' if key.endswith('_movie') or key.startswith('fmv/') else '.ogg' if key.startswith(('music/','sound/')) else '.png'
                if suffix != expected:
                    raise ValueError(f'{key} requires {expected} content.')
                if expected=='.ogg' and record.get('loop_start') is not None:
                    start,rate = record['loop_start'],record.get('sample_rate',44100)
                    if not isinstance(start,(int,float)) or isinstance(start,bool) or not math.isfinite(start) or start<0 or not isinstance(rate,(int,float)) or isinstance(rate,bool) or not math.isfinite(rate) or rate<=0:
                        raise ValueError('Invalid audio loop metadata.')
                data = archive.read(str(path))
                if suffix == '.png':
                    from PIL import Image
                    import io
                    with Image.open(io.BytesIO(data)) as picture:
                        picture.verify()
                elif not data.startswith(b'OggS') or (b'theora' if suffix == '.ogv' else b'vorbis') not in data[:8192]:
                    raise ValueError('A pack stream must be an Ogg container: ' + key)
                digest = hashlib.sha256(data).hexdigest()
                if record.get('sha256') and record['sha256'] != digest:
                    raise ValueError('Content-pack checksum mismatch: ' + key)
                files[str(path)] = data
                record['sha256'] = digest
            for name, data in files.items():
                destination = stage / name
                destination.parent.mkdir(parents=True, exist_ok=True)
                destination.write_bytes(data)
            (stage / 'pack.json').write_text(json.dumps(manifest, indent=2) + '\n')
        destination = packs_root / manifest['id']
        if destination.exists():
            raise ValueError('A pack with this ID is already installed; remove it before replacing it.')
        stage.replace(destination)
    return destination
