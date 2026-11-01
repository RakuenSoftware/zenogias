"""Offline conversion of original field models/textures/walkmeshes to native scene data.

Noah's MIT field/model loaders are the format reference. Runtime rendering uses
ordinary Godot mesh/material/collision primitives through the shared WoL engine.
"""
import hashlib
import json
import math
from pathlib import Path
import struct
import numpy as np
from PIL import Image
from .xenogears_disc import unpack


class FieldAssetImporter:
    @classmethod
    def install_intro(cls, disc, destination):
        """Install the opening/Lahan native asset set into a private generation.

        Field events beyond the opening text remain deliberately unavailable until
        their complete instruction sets are translated, rather than publishing a
        partial catalog with silently missing actors.
        """
        import tempfile
        from .character_assets import CharacterAssetImporter
        from .field_events import compile_disc_field
        destination = Path(destination)
        destination.mkdir(parents=True, exist_ok=True)
        assets = {}
        with tempfile.TemporaryDirectory(prefix='xeno-fields-') as temporary:
            temporary = Path(temporary)
            for field in (4, 2, 14, 13, 1):
                folder = temporary / str(field)
                document = cls(disc, field).export(folder)
                document['textures'] = {}
                for image in sorted(folder.glob('*.png')):
                    key = f'graphics/field.{field}.{image.stem}'
                    filename = f'field-{field}-{image.name}'
                    (destination / filename).write_bytes(image.read_bytes())
                    assets[key] = dict(file=filename, sha256=hashlib.sha256(image.read_bytes()).hexdigest())
                    document['textures'][image.stem] = key
                filename = f'field-{field}.json'
                data = (json.dumps(document, separators=(',', ':')) + '\n').encode()
                (destination / filename).write_bytes(data)
                key = f'field.{field}'
                assets[key] = dict(file=filename, sha256=hashlib.sha256(data).hexdigest(), source=document['source'])
            character = CharacterAssetImporter(unpack(disc.file(disc.dirs[4] + 3)))
            folder = temporary / 'fei'
            definition = character.locomotion(folder)
            for frame in definition['frames'].values():
                image = folder / frame['file']
                filename = 'fei-' + image.name
                key = f'graphics/character.fei.{image.stem}'
                (destination / filename).write_bytes(image.read_bytes())
                assets[key] = dict(file=filename, sha256=hashlib.sha256(image.read_bytes()).hexdigest())
                frame['asset'] = key
                del frame['file']
            filename = 'character-fei.json'
            data = (json.dumps(definition, separators=(',', ':')) + '\n').encode()
            (destination / filename).write_bytes(data)
            assets['character.fei'] = dict(file=filename, sha256=hashlib.sha256(data).hexdigest())
            program = compile_disc_field(disc, 4)
            filename = 'field-4-events.json'
            data = (json.dumps(program, separators=(',', ':')) + '\n').encode()
            (destination / filename).write_bytes(data)
            assets['field.4.events'] = dict(file=filename, sha256=hashlib.sha256(data).hexdigest(), source=program['source'])
        return assets

    def __init__(self, disc, field):
        self.disc, self.field = disc, field
        self.bundle = disc.field(field)
        self.vram = [0] * (1024 * 512)
        self.textures = {}

    def component(self, offset):
        return unpack(self.bundle[struct.unpack_from('<I', self.bundle, offset)[0]:])

    def load_textures(self):
        data = self.disc.file(self.disc.dirs[4] + 183 + self.field * 2)
        offset = 0
        while offset + 28 <= len(data):
            kind, x, y, mx, my, width, height = struct.unpack_from('<H2x6H', data, offset)
            chunks = struct.unpack_from('<H', data, offset + 18)[0]
            if not width or not height:
                break
            if kind not in (0x1200, 0x1201) or width > 1024 or height > 512 or chunks > 1024:
                raise ValueError(f'Unrecognized field texture upload at {offset:#x}')
            heights = struct.unpack_from(f'<{chunks}H', data, offset + 28)
            offset += (28 + chunks * 2 + 2047) & ~2047
            for h in heights:
                if x + mx + width > 1024 or y + my + h > 512:
                    raise ValueError('Field texture upload out of VRAM bounds.')
                for row in range(h):
                    start = (y + my + row) * 1024 + x + mx
                    self.vram[start:start + width] = struct.unpack_from(f'<{width}H', data, offset + row * width * 2)
                y += h
                offset += (width * h * 2 + 2047) & ~2047
        self.texture_words = np.asarray(self.vram, dtype=np.uint16).reshape(512, 1024)

    def texture(self, status, clut):
        key = f'texture-{status:04x}-{clut:04x}'
        if key in self.textures:
            return key
        tx, ty, depth = (status & 15) * 64, ((status >> 4) & 1) * 256, (status >> 7) & 3
        px, py = (clut & 63) * 16, clut >> 6
        if depth > 2 or py >= 512:
            raise ValueError('Unsupported field texture page.')
        x = np.arange(256, dtype=np.int32)[None, :]
        y = np.arange(256, dtype=np.int32)[:, None]
        if depth in (0, 1):
            packing = 4 if depth == 0 else 2
            bits = 4 if depth == 0 else 8
            words = self.texture_words[y + ty, tx + x // packing]
            indices = ((words >> ((x % packing) * bits)) & ((1 << bits) - 1)).astype(np.uint8)
            palette = self.texture_words[py, px:px + (1 << bits)]
            colors = np.zeros((256, 3), dtype=np.uint8)
            for channel, shift in enumerate((0, 5, 10)):
                colors[:len(palette), channel] = (((palette >> shift) & 31) * 255 // 31).astype(np.uint8)
            image = Image.fromarray(indices).convert('P')
            image.putpalette(colors.tobytes())
            alpha = np.full(256, 255, dtype=np.uint8)
            alpha[:len(palette)][palette == 0] = 0
            image.info['transparency'] = alpha.tobytes()
        else:
            values = self.texture_words[y + ty, tx + x]
            pixels = np.empty((256, 256, 4), dtype=np.uint8)
            for channel, shift in enumerate((0, 5, 10)):
                pixels[:, :, channel] = ((values >> shift) & 31) * 255 // 31
            pixels[:, :, 3] = np.where(values == 0, 0, 255)
            image = Image.fromarray(pixels)
        self.textures[key] = image
        return key

    def model(self, data):
        blocks = []
        count = struct.unpack_from('<I', data)[0]
        for index in range(count):
            header = 0x10 + index * 0x38
            flags, vertices_count, primitives_count, mesh_count = struct.unpack_from('<4H', data, header)
            vertices_offset, normals_offset, mesh_offset, commands_offset = struct.unpack_from('<4I', data, header + 8)
            vertices = [struct.unpack_from('<3h', data, vertices_offset + i * 8) for i in range(vertices_count)]
            groups = {}
            mp, dp, remaining, tpage, clut = mesh_offset, commands_offset, 0, 0, 0
            parsed = 0
            while remaining or mesh_count:
                if not remaining:
                    _, _, remaining = struct.unpack_from('<BBH', data, mp)
                    mp += 4
                    mesh_count -= 1
                command = struct.unpack_from('<I', data, dp)[0]
                dp += 4
                kind = (command >> 24) & ~(16 | 2 | 1)
                if kind == 0xc4:
                    tpage = command & 0xffff
                    continue
                if kind == 0xc8:
                    clut = command & 0xffff
                    continue
                if kind not in (0x20, 0x24, 0x28, 0x2c):
                    raise ValueError(f'Unrecognized model primitive {kind:#x}')
                quad, textured = bool(kind & 8), bool(kind & 4)
                n = 4 if quad else 3
                indices = struct.unpack_from('<4H', data, mp)
                mp += 8
                remaining -= 1
                parsed += 1
                if any(i >= len(vertices) for i in indices[:n]):
                    raise ValueError('Field model vertex index out of bounds.')
                uv = [(0, 0)] * n
                if textured:
                    if quad:
                        uv = list(zip(data[dp:dp + 8:2], data[dp + 1:dp + 8:2]))
                        dp += 8
                    else:
                        uv = list(zip(data[dp:dp + 4:2], data[dp + 1:dp + 4:2])) + [(command & 255, (command >> 8) & 255)]
                        dp += 4
                texture = self.texture(tpage, clut) if textured else ''
                color = [1, 1, 1, 1] if textured else [(command >> s & 255) / 255 for s in (0, 8, 16)] + [1]
                group = groups.setdefault(texture, dict(texture=texture, vertices=[], uv=[], colors=[]))
                order = (0, 1, 2, 3, 2, 1) if quad else (0, 1, 2)
                for corner in order:
                    x, y, z = vertices[indices[corner]]
                    group['vertices'].append([x / 64, -y / 64, z / 64])
                    group['uv'].append([uv[corner][0] / 256, uv[corner][1] / 256])
                    group['colors'].append(color)
            if parsed != primitives_count:
                raise ValueError('Field primitive count mismatch.')
            blocks.append(dict(groups=list(groups.values()), flags=flags))
        return dict(blocks=blocks)

    def walkmesh(self):
        data = self.component(0x134)
        count = struct.unpack_from('<I', data)[0]
        if not 0 <= count <= 4:
            raise ValueError('Invalid walkmesh layer count.')
        layers = []
        material_offset = struct.unpack_from('<I', data, 20)[0]
        for index in range(count):
            size = struct.unpack_from('<I', data, 4 + index * 4)[0]
            triangles_offset, vertices_offset = struct.unpack_from('<2I', data, 24 + index * 8)
            triangles, maximum = [], -1
            for i in range(size // 14):
                a, b, c, ab, bc, ca, material, flags = struct.unpack_from('<6h2B', data, triangles_offset + i * 14)
                maximum = max(maximum, a, b, c)
                material_flags = struct.unpack_from('<I', data, material_offset + material * 4)[0]
                triangles.append(dict(vertices=[a, b, c], neighbours=[ab, bc, ca], material=material_flags, walkable=not bool(material_flags & 0x800000), flags=flags))
            vertices = []
            for i in range(maximum + 1):
                x, y, z = struct.unpack_from('<3h', data, vertices_offset + i * 8)
                vertices.append([x / 64, -y / 64, z / 64])
            layers.append(dict(vertices=vertices, triangles=triangles))
        return layers

    def export(self, destination):
        destination = Path(destination)
        destination.mkdir(parents=True, exist_ok=True)
        self.load_textures()
        raw = self.component(0x138)
        count = struct.unpack_from('<I', raw)[0]
        offsets = list(struct.unpack_from(f'<{count}I', raw, 4)) + [len(raw)]
        models = [self.model(raw[offsets[i]:offsets[i + 1]]) for i in range(count)]
        objects = []
        count = struct.unpack_from('<H', self.bundle, 0x18c)[0]
        for i in range(count):
            flags, rx, ry, rz, x, y, z, model = struct.unpack_from('<H6hH', self.bundle, 0x190 + i * 16)
            objects.append(dict(id=i, flags=flags, model=model, position=[x / 64, -y / 64, z / 64], rotation_radians=[-rx * math.tau / 4096, ry * math.tau / 4096, -rz * math.tau / 4096], sprite=bool(flags & 0x40)))
        for name, image in self.textures.items():
            image.save(destination / (name + '.png'))
        script = self.component(0x144)
        actors = struct.unpack_from('<I', script, 0x80)[0]
        code = script[0x84 + 64 * actors:]
        first_init = struct.unpack_from('<H', script, 0x84)[0]
        entries = []
        if code[0] == 0xff and first_init > 0 and (first_init - 1) % 7 == 0:
            for index in range((first_init - 1) // 7):
                x, z, layer, camera, facing = struct.unpack_from('<hh3B', code, 1 + index * 7)
                entries.append(dict(position=[x / 64, 0, z / 64], layer=layer, camera=camera, facing=facing))
        document = dict(schema=1, field=self.field, models=models, objects=objects, entries=entries, walkmeshes=self.walkmesh(), source=dict(bundle_sha256=hashlib.sha256(self.bundle).hexdigest()))
        (destination / 'field.json').write_text(json.dumps(document, separators=(',', ':')) + '\n')
        return document
