"""Export the Battling assets from the owned disc and check what was written.

The whole export (`BattlingAssetExporter`) goes to --output. Checked there:

* the catalogue names 49 Gears whose bone, model block, vertex and primitive
  counts equal the Gear table of the specification (Appendix C section 3);
* every glTF is structurally sound: buffer views lie inside the buffer,
  accessors inside their views, and every index names an existing object;
* every Gear has one animation per distinct motion with frames x bones
  rotation keys and as many translation keys, and those keys are the integer
  channels of motions.bin (Rx * Ry * Rz, 4096 a turn, Y negated, 1/64 units);
* bone world transforms composed from the exported glTF nodes agree with the
  integer composition of the same pose (root scale = parameter +0x20 / 4096);
* every event point names an existing bone, every image has its retail size,
  the terrain has 127 x 127 cells of two upward triangles whose texels stay
  inside their atlas tile, and the font has 43 glyphs.

--render writes PNGs made from the exported files only (WELTALL and SILVERSTAR
in motion 0 frame 0, and the textured arena from above) for comparison with
the analysis renders. Original data stays local; only counts are printed.
"""
import argparse
import json
import math
import struct
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import numpy as np
from PIL import Image

from asset_pipeline.battling_export import BattlingAssetExporter
from asset_pipeline.xenogears_disc import XenogearsDisc

# Appendix C section 3: bones, model blocks, vertices, primitives of Gears 0..48.
GEAR_TABLE = (
    (51, 20, 416, 707), (69, 40, 546, 759), (44, 21, 476, 801), (80, 17, 412, 606), (55, 32, 555, 696), (43, 21, 506, 785), (70, 30, 525, 875),
    (61, 33, 591, 802), (59, 43, 518, 771), (45, 16, 416, 762), (82, 38, 536, 764), (70, 42, 652, 921), (59, 24, 530, 939), (55, 23, 525, 823),
    (81, 25, 479, 756), (70, 30, 544, 813), (47, 22, 536, 812), (44, 15, 310, 533), (51, 19, 415, 748), (50, 14, 413, 764), (67, 18, 378, 676),
    (67, 21, 456, 823), (43, 16, 451, 838), (50, 16, 373, 630), (56, 18, 375, 619), (31, 15, 404, 689), (70, 27, 465, 812), (48, 23, 432, 722),
    (32, 14, 470, 916), (58, 23, 840, 1557), (40, 8, 314, 603), (40, 8, 321, 619), (44, 23, 686, 1247), (53, 12, 352, 418), (49, 16, 359, 615),
    (39, 16, 431, 782), (53, 22, 560, 1058), (46, 22, 481, 861), (43, 12, 366, 622), (39, 14, 346, 622), (72, 15, 338, 591), (41, 16, 438, 780),
    (48, 14, 435, 790), (67, 21, 460, 844), (55, 18, 387, 694), (87, 51, 601, 834), (29, 13, 416, 734), (69, 29, 402, 639), (58, 20, 433, 772))
COMPONENTS = {'SCALAR': 1, 'VEC2': 2, 'VEC3': 3, 'VEC4': 4}
TYPES = {5126: '<f4', 5125: '<u4'}


class Gltf:
    """A glTF document with its one external buffer, bounds-checked on load."""

    def __init__(self, path):
        self.path = Path(path)
        self.document = json.loads(self.path.read_text())
        document = self.document
        assert document['asset']['version'] == '2.0' and len(document['buffers']) == 1, path
        self.binary = (self.path.parent / document['buffers'][0]['uri']).read_bytes()
        assert len(self.binary) == document['buffers'][0]['byteLength'], path
        for view in document['bufferViews']:
            assert view['buffer'] == 0 and view['byteOffset'] % 4 == 0 and view['byteOffset'] + view['byteLength'] <= len(self.binary), path
        for accessor in document['accessors']:
            view = document['bufferViews'][accessor['bufferView']]
            size = COMPONENTS[accessor['type']] * 4 * accessor['count']
            assert accessor['count'] > 0 and accessor.get('byteOffset', 0) + size <= view['byteLength'], path
        nodes = document['nodes']
        parents = {}
        for index, node in enumerate(nodes):
            for child in node.get('children', []):
                assert 0 <= child < len(nodes) and child not in parents and child != index, path
                parents[child] = index
            assert 'mesh' not in node or 0 <= node['mesh'] < len(document['meshes']), path
        self.parents = parents
        assert document['scenes'][document['scene']]['nodes'] == [0] and len(parents) == len(nodes) - 1 and 0 not in parents, path
        for mesh in document['meshes']:
            assert mesh['primitives'], path
            for primitive in mesh['primitives']:
                counts = {self.count(accessor) for accessor in primitive['attributes'].values()}
                assert len(counts) == 1 and 0 <= primitive['material'] < len(document['materials']), path
                assert (self.count(primitive['indices']) if 'indices' in primitive else counts.pop()) % 3 == 0, path
        for material in document['materials']:
            texture = material['pbrMetallicRoughness'].get('baseColorTexture')
            if texture is not None:
                image = document['images'][document['textures'][texture['index']]['source']]
                assert (self.path.parent / image['uri']).is_file(), path
        for animation in document.get('animations', []):
            for channel in animation['channels']:
                sampler = animation['samplers'][channel['sampler']]
                assert 0 <= channel['target']['node'] < len(nodes) and self.count(sampler['input']) == self.count(sampler['output']), path

    def count(self, accessor):
        assert 0 <= accessor < len(self.document['accessors']), self.path
        return self.document['accessors'][accessor]['count']

    def values(self, accessor):
        accessor = self.document['accessors'][accessor]
        view = self.document['bufferViews'][accessor['bufferView']]
        width = COMPONENTS[accessor['type']]
        data = np.frombuffer(self.binary, dtype=TYPES[accessor['componentType']], count=accessor['count'] * width, offset=view['byteOffset'] + accessor.get('byteOffset', 0))
        return data.reshape(accessor['count'], width) if width > 1 else data

    def texture(self, material):
        texture = self.document['materials'][material]['pbrMetallicRoughness'].get('baseColorTexture')
        if texture is None:
            return None
        return self.path.parent / self.document['images'][self.document['textures'][texture['index']]['source']]['uri']


def quaternion_matrix(q):
    x, y, z, w = q
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                     [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                     [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


def gltf_pose(gltf, animation=None, key=0):
    """World 4x4 matrix of every node, optionally at one key of an animation."""
    nodes = gltf.document['nodes']
    rotation = {index: node.get('rotation', [0, 0, 0, 1]) for index, node in enumerate(nodes)}
    translation = {index: node.get('translation', [0, 0, 0]) for index, node in enumerate(nodes)}
    if animation is not None:
        for channel in animation['channels']:
            value = gltf.values(animation['samplers'][channel['sampler']]['output'])[key]
            (rotation if channel['target']['path'] == 'rotation' else translation)[channel['target']['node']] = value
    world = {}

    def resolve(index):
        if index not in world:
            local = np.eye(4)
            local[:3, :3] = quaternion_matrix(rotation[index]) * np.asarray(nodes[index].get('scale', [1, 1, 1]))
            local[:3, 3] = translation[index]
            world[index] = local if index not in gltf.parents else resolve(gltf.parents[index]) @ local
        return world[index]

    return [resolve(index) for index in range(len(nodes))]


def source_rotation(angles):
    """The kernel's RotMatrix 8003f738: Rx * Ry * Rz, 4096 units a turn."""
    (sx, cx), (sy, cy), (sz, cz) = [(math.sin(angle * math.tau / 4096), math.cos(angle * math.tau / 4096)) for angle in angles]
    rx = np.array([[1, 0, 0], [0, cx, -sx], [0, sx, cx]])
    ry = np.array([[cy, 0, sy], [0, 1, 0], [-sy, 0, cy]])
    rz = np.array([[cz, -sz, 0], [sz, cz, 0], [0, 0, 1]])
    return rx @ ry @ rz


def source_pose(gear, frame_values):
    """Bone world matrices in source axes and units from the integer channels of one frame."""
    world = []
    scale = gear['parameters']['model_scale'] / 4096
    for bone, values in zip(gear['skeleton'], frame_values):
        local = np.eye(4)
        local[:3, :3] = source_rotation(values[:3])
        local[:3, 3] = values[3:6]
        if bone['parent'] < 0:
            # The root node's scaled matrix (800731f8) multiplies every root bone.
            parent = np.diag([scale, scale, scale, 1.0])
        else:
            parent = world[bone['parent']]
        world.append(parent @ local)
    return world


def check_gear(root, gear, totals):
    directory = root / gear['directory']
    bones = len(gear['skeleton'])
    assert (bones, gear['model_blocks'], gear['model_vertices'], gear['model_primitives']) == GEAR_TABLE[gear['id']], f"Gear {gear['id']}: counts differ from the Gear table"
    gltf = Gltf(directory / gear['rig'])
    document = gltf.document
    nodes = document['nodes']
    assert nodes[0]['name'] == 'Gear' and nodes[0]['scale'] == [gear['parameters']['model_scale'] / 4096] * 3
    assert [node['name'] for node in nodes[1:bones + 1]] == [f'Bone{index}' for index in range(bones)]
    for index, bone in enumerate(gear['skeleton']):
        assert gltf.parents[index + 1] == bone['parent'] + 1
    parts = {int(node['name'][4:]): node for node in nodes[bones + 1:]}
    assert all(gear['skeleton'][bone]['model_block'] >= 0 and gltf.parents[nodes.index(node)] == bone + 1 for bone, node in parts.items())
    triangles = sum((gltf.count(primitive['attributes']['POSITION']) // 3) for mesh in document['meshes'] for primitive in mesh['primitives'])
    used = {bone['model_block'] for bone in gear['skeleton'] if bone['model_block'] >= 0}
    # A quad is two triangles, so the triangle count lies between one and two per primitive.
    assert gear['model_primitives'] <= triangles <= 2 * gear['model_primitives'] and len(document['meshes']) <= gear['model_blocks'] and len(used) <= len(document['meshes'])
    motions = np.frombuffer((directory / gear['motion_file']).read_bytes(), dtype='<i2')
    assert gear['motion_stride'] == bones * 12 and len(motions) * 2 == sum(motion['frames'] for motion in gear['motions']) * gear['motion_stride']
    assert len(document['animations']) == len(gear['motions']) and len(gear['animations']) == 48
    definition = json.loads((directory / gear['rig_definition']).read_text())
    assert definition['schema'] == 1 and sorted(definition['plans'], key=int) == [str(index) for index in range(len(gear['motions']))]
    keys = 0
    worst = 0.0
    for number, (animation, motion) in enumerate(zip(document['animations'], gear['motions'])):
        frames = motion['frames']
        values = motions[motion['offset'] // 2:motion['offset'] // 2 + frames * bones * 6].reshape(frames, bones, 6).astype(np.float64)
        assert animation['name'] == f'motion_{number}' and definition['plans'][str(number)] == dict(clips=[animation['name']], loop=False)
        assert len(animation['channels']) == bones * 2
        for channel in animation['channels']:
            sampler = animation['samplers'][channel['sampler']]
            bone = channel['target']['node'] - 1
            output = gltf.values(sampler['output'])
            assert 0 <= bone < bones and len(output) == frames and np.allclose(gltf.values(sampler['input']), np.arange(frames) / 30)
            if channel['target']['path'] == 'translation':
                assert np.allclose(output, values[:, bone, 3:6] * [1 / 64, -1 / 64, 1 / 64], atol=1e-4)
            else:
                # A quaternion and its negative are one rotation; compare the matrices.
                for frame in {0, frames // 2, frames - 1}:
                    mirrored = np.diag([1.0, -1.0, 1.0]) @ source_rotation(values[frame, bone, :3]) @ np.diag([1.0, -1.0, 1.0])
                    assert np.allclose(quaternion_matrix(output[frame].astype(np.float64)), mirrored, atol=1e-5)
            keys += frames
        # Bone world transforms of the first and last frame against the integer composition.
        for frame in {0, frames - 1}:
            exported = gltf_pose(gltf, animation, frame)
            mirror = np.diag([1 / 64, -1 / 64, 1 / 64, 1.0])
            for bone, matrix in enumerate(source_pose(gear, values[frame])):
                expected = mirror @ matrix @ np.diag([64.0, -64.0, 64.0, 1.0])
                worst = max(worst, float(np.abs(exported[bone + 1] - expected).max()))
    assert worst < 1e-3, f"Gear {gear['id']}: exported pose differs by {worst}"
    assert keys == 2 * bones * sum(motion['frames'] for motion in gear['motions'])
    events = points = 0
    for animation in gear['animations']:
        assert 0 <= animation['motion'] < len(gear['motions'])
        for entry in animation['events']:
            record = entry['record']
            assert 0 <= entry['first'] <= entry['last'] < 255
            events += 1
            if record['record'] in ('hit', 'effect'):
                for point in (record['point_a'], record['point_b']):
                    assert 0 <= point['bone'] < bones and len(point['offset']) == 3
                    points += 1
            elif record['record'] in ('hide_part', 'show_part'):
                assert 0 <= record['bone'] < bones
            else:
                assert record['record'] in ('sounds', 'snap')
    assert all(0 <= part < bones for part in gear['parameters']['hidden_parts']) and len(gear['combos']) == 15 and len(gear['combo_damage']) == 14
    for name, size in (('icon', (22, 22)), ('nameplate', (64, 8)), ('portrait', (60, 64))):
        with Image.open(directory / gear[name]) as image:
            assert image.size == size
    assert all((directory / texture).is_file() for texture in gear['textures']) and gear['textures']
    environment = 0
    if gear['environment'] is not None:
        sidecar = json.loads((directory / gear['environment']).read_text())
        for group in sidecar['groups']:
            primitive = document['meshes'][group['mesh']]['primitives'][group['primitive']]
            assert len(group['normals']) == gltf.count(primitive['attributes']['POSITION']) and (directory / group['texture']).is_file()
            environment += len(group['normals']) // 3
        assert environment == triangles
    for key, value in dict(bones=bones, motions=len(gear['motions']), frames=sum(motion['frames'] for motion in gear['motions']), keys=keys, triangles=triangles,
                           events=events, points=points, environment=environment, textures=len(gear['textures'])).items():
        totals[key] = totals.get(key, 0) + value
    totals['pose_error'] = max(totals.get('pose_error', 0.0), worst)


def check_arena(root, catalog):
    arena = root / Path(catalog['arena']).parent
    terrain = json.loads((root / catalog['arena']).read_text())
    cells = terrain['cells']
    assert cells == 128 and all(len(terrain[name]) == cells * cells for name in ('heights', 'classes', 'orientations', 'pages', 'tiles'))
    assert [terrain['classes'].count(kind) for kind in range(4)] == [643, 4078, 9548, 2115]
    gltf = Gltf(arena / terrain['mesh'])
    primitive = gltf.document['meshes'][0]['primitives'][0]
    points, uv, indices = gltf.values(primitive['attributes']['POSITION']), gltf.values(primitive['attributes']['TEXCOORD_0']), gltf.values(primitive['indices'])
    assert len(points) == 127 * 127 * 4 and len(indices) == 127 * 127 * 6 and int(indices.max()) < len(points)
    triangles = points[indices].reshape(-1, 3, 3).astype(np.float64)
    normals = np.cross(triangles[:, 1] - triangles[:, 0], triangles[:, 2] - triangles[:, 0])
    assert (normals[:, 1] > 0).all(), 'A terrain triangle does not face up'
    # Every vertex is its cell corner at the catalogue height.
    grid = points.reshape(127, 127, 4, 3)
    heights = np.asarray(terrain['heights']).reshape(cells, cells)
    for corner, (dx, dz) in enumerate(((0, 0), (1, 0), (0, 1), (1, 1))):
        assert np.allclose(grid[:, :, corner, 0], (np.arange(127)[None, :] + dx) * 4) and np.allclose(grid[:, :, corner, 2], (np.arange(127)[:, None] + dz) * 4)
        assert np.allclose(grid[:, :, corner, 1], -heights[dz:dz + 127, dx:dx + 127] / 64)
    with Image.open(arena / terrain['atlas']) as atlas:
        size = atlas.size
    # The four texels of a cell are the corners of one 16x16 tile: 15 texels apart on both axes.
    texels = uv.reshape(-1, 4, 2).astype(np.float64) * size - 0.5
    assert np.allclose(texels, np.round(texels), atol=1e-3)
    assert np.allclose(texels.max(axis=1) - texels.min(axis=1), 15, atol=1e-3) and texels.min() >= 8 and (texels.max(axis=(0, 1)) <= np.asarray(size) - 9).all()
    with Image.open(arena / terrain['backdrop']) as backdrop:
        assert backdrop.size == (128, 64)
    assert terrain['sky']['horizon'] == 96 and len(terrain['sky']['top']) == 3
    return len(indices) // 3


def check_interface(root, catalog):
    font = json.loads((root / catalog['font']).read_text())
    assert len(font['glyphs']) == 43 and len(font['characters']) == 43 and {entry['character'] for entry in font['characters']} >= set('ROUND 1 FIGHT!!')
    with Image.open(root / 'ui' / font['texture']) as image:
        assert image.size == (256, 39)
    textures = 0
    for name in ('ui', 'effects'):
        index = json.loads((root / catalog[name]).read_text())
        for entry in index['textures']:
            with Image.open(root / name / entry['file']) as image:
                assert image.size == (entry['width'], entry['height'])
            textures += 1
    assert textures == 31
    return textures


def rasterise(triangles, size, background=(40, 40, 60, 255)):
    """Draw (points [3, 3] as x, y, depth; uv [3, 2]; colour [3, 4]; texture) with a depth buffer; smaller depth wins."""
    image = np.zeros((size, size, 4), np.uint8)
    image[...] = background
    depth = np.full((size, size), np.inf)
    for points, uv, colour, texture in triangles:
        px, py, pz = points[:, 0], points[:, 1], points[:, 2]
        x0, x1 = int(max(0, math.floor(px.min()))), int(min(size - 1, math.ceil(px.max())))
        y0, y1 = int(max(0, math.floor(py.min()))), int(min(size - 1, math.ceil(py.max())))
        det = (py[1] - py[2]) * (px[0] - px[2]) + (px[2] - px[1]) * (py[0] - py[2])
        if x1 < x0 or y1 < y0 or abs(det) < 1e-9:
            continue
        xs, ys = np.meshgrid(np.arange(x0, x1 + 1) + 0.5, np.arange(y0, y1 + 1) + 0.5)
        w0 = ((py[1] - py[2]) * (xs - px[2]) + (px[2] - px[1]) * (ys - py[2])) / det
        w1 = ((py[2] - py[0]) * (xs - px[2]) + (px[0] - px[2]) * (ys - py[2])) / det
        w2 = 1 - w0 - w1
        inside = (w0 >= 0) & (w1 >= 0) & (w2 >= 0)
        z = w0 * pz[0] + w1 * pz[1] + w2 * pz[2]
        window = depth[y0:y1 + 1, x0:x1 + 1]
        inside &= z < window
        if not inside.any():
            continue
        if texture is not None:
            u = np.clip(((w0 * uv[0, 0] + w1 * uv[1, 0] + w2 * uv[2, 0]) * texture.shape[1]).astype(int), 0, texture.shape[1] - 1)
            v = np.clip(((w0 * uv[0, 1] + w1 * uv[1, 1] + w2 * uv[2, 1]) * texture.shape[0]).astype(int), 0, texture.shape[0] - 1)
            pixels = texture[v, u]
            inside &= pixels[..., 3] > 0
        else:
            pixels = np.zeros(xs.shape + (4,), np.uint8)
            pixels[...] = (np.clip(colour[0], 0, 1) * 255).astype(np.uint8)
        window[inside] = z[inside]
        image[y0:y1 + 1, x0:x1 + 1][inside] = pixels[inside]
    return image


def render_gear(root, gear, destination, size=384):
    """Front, side and top views of a Gear in motion 0 frame 0, from the exported rig only."""
    directory = root / gear['directory']
    gltf = Gltf(directory / gear['rig'])
    document = gltf.document
    world = gltf_pose(gltf, document['animations'][0], 0)
    environment = {}
    if gear['environment'] is not None:
        sidecar = json.loads((directory / gear['environment']).read_text())
        environment = {(group['mesh'], group['primitive']): (group, sidecar['map']) for group in sidecar['groups']}
    textures = {}
    parts = []
    for index, node in enumerate(document['nodes']):
        if 'mesh' not in node:
            continue
        for number, primitive in enumerate(document['meshes'][node['mesh']]['primitives']):
            points = gltf.values(primitive['attributes']['POSITION']).astype(np.float64) @ world[index][:3, :3].T + world[index][:3, 3]
            path = gltf.texture(primitive['material'])
            if path is not None and path not in textures:
                textures[path] = np.asarray(Image.open(path).convert('RGBA'))
            normals = None
            if (node['mesh'], number) in environment:
                group, mapping = environment[(node['mesh'], number)]
                rotation = world[index][:3, :3] / np.linalg.norm(world[index][:3, :3], axis=0)
                normals = (np.asarray(group['normals']) @ rotation.T, group, mapping)
            parts.append((points, gltf.values(primitive['attributes']['TEXCOORD_0']).astype(np.float64), gltf.values(primitive['attributes']['COLOR_0']), textures.get(path), normals))
    # Back to source axes (Y down), as the analysis renders show them.
    everything = np.concatenate([part[0] for part in parts]) * [1, -1, 1]
    centre, extent = (everything.min(0) + everything.max(0)) / 2, (everything.max(0) - everything.min(0)).max() * 0.55
    views = (np.eye(3), np.array([[0, 0, -1.0], [0, 1, 0], [1, 0, 0]]), np.array([[1.0, 0, 0], [0, 0, -1], [0, 1, 0]]))
    sheet = Image.new('RGBA', (size * 3, size))
    for column, view in enumerate(views):
        triangles = []
        for points, uv, colours, texture, normals in parts:
            projected = ((points * [1, -1, 1] - centre) @ view.T) / extent * size / 2 + [size / 2, size / 2, 0]
            if normals is not None:
                # Kernel drawer 80030750: texel = offset + floor(scale * view normal) on the 128-texel map.
                vectors, group, mapping = normals
                seen = (vectors * [1, -1, 1]) @ view.T
                texel = np.asarray(mapping['offset']) + np.floor(seen[:, :2] * mapping['texels_per_normal'])
                uv = np.asarray(group['origin']) + (texel + 0.5) / np.asarray(group['texels']) * np.asarray(group['size'])
            triangles.extend(zip(projected.reshape(-1, 3, 3), uv.reshape(-1, 3, 2), colours.reshape(-1, 3, 4), [texture] * (len(points) // 3)))
        sheet.paste(Image.fromarray(rasterise(triangles, size)), (column * size, 0))
    sheet.save(destination)


def render_arena(root, catalog, destination, size=1016):
    arena = root / Path(catalog['arena']).parent
    terrain = json.loads((root / catalog['arena']).read_text())
    gltf = Gltf(arena / terrain['mesh'])
    primitive = gltf.document['meshes'][0]['primitives'][0]
    points, uv, indices = gltf.values(primitive['attributes']['POSITION']).astype(np.float64), gltf.values(primitive['attributes']['TEXCOORD_0']).astype(np.float64), gltf.values(primitive['indices'])
    texture = np.asarray(Image.open(arena / terrain['atlas']).convert('RGBA'))
    scale = size / (127 * 4)
    # From above: x right, z down the image, the highest surface in front.
    projected = np.stack([points[:, 0] * scale, points[:, 2] * scale, -points[:, 1]], axis=1)[indices].reshape(-1, 3, 3)
    triangles = zip(projected, uv[indices].reshape(-1, 3, 2), [None] * len(projected), [texture] * len(projected))
    Image.fromarray(rasterise(triangles, size)).save(destination)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc', type=Path)
    parser.add_argument('--output', type=Path, required=True, help='Directory that receives battling/ (kept out of the repository)')
    parser.add_argument('--render', type=Path, help='Directory for PNGs rendered from the exported files')
    args = parser.parse_args()
    with XenogearsDisc(args.disc) as disc:
        assets = BattlingAssetExporter(disc).export(args.output)
    root = args.output / 'battling'
    assert all((args.output / entry['file']).is_file() for entry in assets.values())
    catalog = json.loads((root / 'catalog.json').read_text())
    assert catalog['schema'] == 1 and len(catalog['gears']) == 49 and [gear['id'] for gear in catalog['gears']] == list(range(49))
    assert len(catalog['combo_tree']) == 15 and len(catalog['animation_types']) == 33 and len(catalog['projectile_types']) == 7
    totals = {}
    for gear in catalog['gears']:
        check_gear(root, gear, totals)
    assert [gear['id'] for gear in catalog['gears'] if gear['environment'] is not None] == [21, 22]
    terrain_triangles = check_arena(root, catalog)
    textures = check_interface(root, catalog)
    if args.render is not None:
        args.render.mkdir(parents=True, exist_ok=True)
        render_gear(root, catalog['gears'][0], args.render / 'gear00_m0_f0.png')
        render_gear(root, catalog['gears'][21], args.render / 'gear21_m0_f0.png')
        render_arena(root, catalog, args.render / 'terrain_map.png')
    print(f"XENO_BATTLING_EXPORT_OK gears=49 files={len(assets)} bones={totals['bones']} motions={totals['motions']} frames={totals['frames']} "
          f"animation_keys={totals['keys']} triangles={totals['triangles']} environment_triangles={totals['environment']} gear_textures={totals['textures']} "
          f"events={totals['events']} event_points={totals['points']} pose_error={totals['pose_error']:.1e} terrain_triangles={terrain_triangles} "
          f"common_textures={textures} glyphs=43")


if __name__ == '__main__':
    main()
