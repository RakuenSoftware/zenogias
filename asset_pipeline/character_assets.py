"""Convert disc sprite pieces to ordinary images and native animation timelines."""
from pathlib import Path
import hashlib
import json
import math
import struct
import tempfile
import numpy as np
from PIL import Image


class CharacterAssetImporter:
    def install(self, destination, identifier, animation_ids=None):
        """Publish native sprite clips; callers may select a verified scene set."""
        destination = Path(destination)
        assets = {}
        with tempfile.TemporaryDirectory(prefix='xeno-character-') as temporary:
            folder = Path(temporary)
            count = struct.unpack_from('<H',self.data,self.anim)[0]
            definition = self.export(folder,range(count) if animation_ids is None else animation_ids)
            for frame in definition['frames'].values():
                image = folder / frame.pop('file')
                filename = identifier+'-'+image.name
                key = f'graphics/character.{identifier}.{image.stem}'
                data = image.read_bytes()
                (destination/filename).write_bytes(data)
                assets[key] = dict(file=filename,sha256=hashlib.sha256(data).hexdigest())
                frame['asset'] = key
            filename = 'character-'+identifier+'.json'
            data = (json.dumps(definition,separators=(',',':'))+'\n').encode()
            (destination/filename).write_bytes(data)
            assets['character.'+identifier] = dict(file=filename,sha256=hashlib.sha256(data).hexdigest())
        return assets

    def __init__(self, data, vram=None, origin=(0,0), *, battle_attack_voice_enabled=None, palette_variant=0, motion_hz=30, view_axis="camera", mirror_positive=False):
        if motion_hz not in (30,60):raise ValueError("Unsupported sprite motion clock.")
        if view_axis not in ("camera","x","z"):raise ValueError("Unsupported sprite view axis.")
        self.view_axis = view_axis
        if not isinstance(mirror_positive,bool):raise ValueError("Sprite mirror basis must be boolean.")
        self.mirror_positive = mirror_positive
        self.motion_hz = motion_hz
        self.data = data
        self.battle_attack_voice_enabled = battle_attack_voice_enabled
        self.palette_variant = palette_variant
        self.count = struct.unpack_from('<I', data)[0]
        if self.count < 3:
            raise ValueError('Invalid sprite bundle.')
        self.anim, self.frames, self.palette = struct.unpack_from('<3I', data, 4)
        self.frame_count = struct.unpack_from('<H', data, self.frames)[0] & 0x1ff
        self.prebacked = bool(struct.unpack_from('<H',data,self.frames)[0]&0x8000)
        self.vram, self.origin = vram, origin
        if self.prebacked and vram is None:raise ValueError('Static NPC sprites require their field atlas.')
        self.images = {}

    def frame(self, number):
        if number in self.images:
            return self.images[number]
        if number==0:
            self.images[0] = Image.new('RGBA',(1,1)),dict(file='frame-000.png',size=[1,1],offset=[0,0])
            return self.images[0]
        if not 1 <= number <= self.frame_count:
            raise ValueError('Sprite frame index out of bounds.')
        base = self.frames + struct.unpack_from('<H', self.data, self.frames + number * 2)[0]
        header = self.data[base]
        count = header & 63
        cursor = base + (4+count*2 if self.prebacked else 6+count*4)
        pieces = []
        groups = {i:[0,0,0] for i in range(8)}
        group = 4
        for i in range(count):
            flip_y = False
            while self.data[cursor] & 0x80:
                control = self.data[cursor]
                cursor += 1
                if control & 0x40:
                    group=control&7
                    if control&0x20:
                        groups[group][:2]=struct.unpack_from('<2b',self.data,cursor)
                        cursor+=2
                    groups[group][2]=self.data[cursor] if control&0x10 else 0
                    if control&0x10:cursor+=1
                    continue
                flip_y = bool(control & 4)
                if control & 1:cursor += 1
                if control & 2:cursor += 1
            flags = self.data[cursor]
            if self.prebacked:
                tile = self.frames+struct.unpack_from('<H',self.data,base+4+i*2)[0]
                fmt = self.data[tile]
                embedded = bool(fmt&16)
                if embedded:fmt=self.data[tile]|self.data[tile+1]<<8;tile+=1
                u,v,width,height = struct.unpack_from('<4B',self.data,tile+1)
                depth = fmt&1
                packing,bits = (2,8) if depth else (4,4)
                if embedded:
                    page = (fmt>>1)&7
                    tx,ty = 768+(page&3)*64,(page>>2)*256
                    cx,cy = (fmt>>1)&240,((fmt>>9)&15)+460
                    colors = self.vram[cy,cx:cx+(1<<bits)]
                else:
                    tx=(self.origin[0]+(fmt&14)*32)&~63
                    ty=self.origin[1]&~255
                    u=(u+((self.origin[0]&63)>>(1 if depth else 2)))&255
                    v=(v+(self.origin[1]&255))&255
                    palette_bank=getattr(self,'palette_variant',0)*struct.unpack_from('<H',self.data,self.palette)[0]
                    colors=np.frombuffer(self.data,dtype='<u2',count=1<<bits,offset=self.palette+4+((flags&15)+palette_bank)*32)
                xs=(u+np.arange(width,dtype=np.int32)[None,:])&255
                ys=(v+np.arange(height,dtype=np.int32)[:,None])&255
                words=self.vram[ty+ys,tx+xs//packing]
                indices=((words>>((xs%packing)*bits))&((1<<bits)-1)).astype(np.uint8)
            else:
                tile = self.frames + struct.unpack_from('<H', self.data, base + 6 + i * 4)[0] * 4
                width, height, depth = struct.unpack_from('<BBH', self.data, tile)
                depth &= 1
                raw = np.frombuffer(self.data, dtype=np.uint8, count=width * height // (2 if depth == 0 else 1), offset=tile + 4)
                if depth == 0:
                    indices = np.empty(raw.size * 2, dtype=np.uint8)
                    indices[::2] = raw & 15
                    indices[1::2] = raw >> 4
                else:indices = raw
                indices = indices.reshape(height, width)
                palette_bank=getattr(self,'palette_variant',0)*struct.unpack_from('<H',self.data,self.palette)[0]
                colors = np.frombuffer(self.data, dtype='<u2', count=(256 if depth else 16), offset=self.palette + 4 + ((flags & 15)+palette_bank) * 32)
            values = colors[indices]
            rgba = np.empty((height, width, 4), dtype=np.uint8)
            for channel, shift in enumerate((0, 5, 10)):rgba[:, :, channel] = ((values >> shift) & 31) * 255 // 31
            rgba[:, :, 3] = np.where(values == 0, 0, 255)
            image = Image.fromarray(rgba)
            if flags & 64:image = image.transpose(Image.Transpose.FLIP_LEFT_RIGHT)
            if flip_y:image = image.transpose(Image.Transpose.FLIP_TOP_BOTTOM)
            if header & 0x80:
                x, y = struct.unpack_from('<2h', self.data, cursor + 1)
                cursor += 5
            else:
                x, y = struct.unpack_from('<2b', self.data, cursor + 1)
                cursor += 3
            pieces.append((x,y,image,group))
        # Subgroup matrices apply after the complete frame has been parsed;
        # later controls can update a group already referenced by a piece.
        transformed=[]
        for x,y,image,group in pieces:
            tx,ty,angle=groups[group]
            if angle:
                radians=angle*math.tau/256
                c,s=math.cos(radians),math.sin(radians)
                corners=[(c*px-s*py,s*px+c*py) for px in (x,x+image.width) for py in (y,y+image.height)]
                left,top=(math.floor(min(point[axis] for point in corners)+1e-8) for axis in (0,1))
                right,bottom=(math.ceil(max(point[axis] for point in corners)-1e-8) for axis in (0,1))
                image=image.transform((right-left,bottom-top),Image.Transform.AFFINE,(c,s,c*left+s*top-x,-s,c,-s*left+c*top-y),resample=Image.Resampling.NEAREST)
                x,y=left,top
            transformed.append((x+tx,y+ty,image))
        pieces=transformed
        left, top = min(p[0] for p in pieces), min(p[1] for p in pieces)
        right = max(x + im.width for x, y, im in pieces)
        bottom = max(y + im.height for x, y, im in pieces)
        result = Image.new('RGBA', (right - left, bottom - top))
        for x, y, image in pieces:result.alpha_composite(image, (x - left, y - top))
        metadata = dict(file=f'frame-{number:03d}.png', size=list(result.size), offset=[left + result.width / 2, -top - result.height / 2])
        self.images[number] = result, metadata
        return result, metadata

    def export(self, destination, animation_ids=(0,1)):
        destination = Path(destination)
        destination.mkdir(parents=True, exist_ok=True)
        animations,loops,motions,events,locomotion,physics = {},{},{},{},{},{}
        for animation_id in animation_ids:
            name = {0:'idle',1:'walk'}.get(animation_id,f'animation.{animation_id}')
            start = self.anim + struct.unpack_from('<H', self.data, self.anim + 2 + animation_id * 2)[0]
            mode = struct.unpack_from('<H', self.data, start)[0] & 3
            if mode not in (0,1,2):raise ValueError('Unsupported directional sprite animation.')
            for direction in range(5):
                view = direction if mode==2 else direction//2 if mode==1 else 0
                table = start + 4 + view * 2 + struct.unpack_from('<H', self.data, start + 4 + view * 2)[0]
                cursor = start + 2 + struct.unpack_from('<H', self.data, start + 2)[0]
                sequence, frame, table_index, stack = [], 0, 63, []
                mirror,flip_y = False,False
                drawing_scale=None
                y,vy = 0,0
                calls = []
                gravity = (struct.unpack_from('<H',self.data,start)[0]>>2)&63
                if gravity&32:gravity-=64
                # Sprite scripts run at 60 Hz; field movement runs at 30 Hz.
                # Noah scales gravity by (draw skip + 1)^2 and m82=0x2000.
                motion_hz = getattr(self,"motion_hz",30)
                steps = 60//motion_hz
                gravity*=2048*steps*steps
                physics[f"animation.{animation_id}"]=dict(hz=motion_hz,gravity_per_tick=gravity/(65536*64))
                motion,markers = [],[]
                def advance_motion(ticks):
                    nonlocal y,vy
                    for tick in range(ticks):
                        motion.append(-y/(65536*64))
                        if len(motion)%steps==0:
                            y+=vy
                            vy+=gravity
                            if y>=0 and vy>0:y=0;vy=0
                for instruction in range(8192):
                    instruction_start = cursor
                    op = self.data[cursor]
                    cursor += 1
                    if op in (0x80,0x81,0x82,0x8e):break
                    if op in (0xe1,0xe2):
                        if op==0xe2:
                            if len(calls)>=32:raise ValueError('Sprite animation call stack overflow.')
                            calls.append(cursor+2)
                        cursor=instruction_start+struct.unpack_from('<h',self.data,cursor)[0]
                        continue
                    if op==0x85:
                        if not calls:raise ValueError('Sprite animation return stack underflow.')
                        cursor=calls.pop()
                        continue
                    if op == 0x84:continue  # Reserved, no effect in the released field VM.
                    if op==0x8a:continue  # Stop horizontal locomotion; poses have no implicit X/Z motion.
                    if op==0xc3 and self.data[cursor]==0x56 and getattr(self,'battle_attack_voice_enabled',None) is False:
                        # US battle overlay 800b41b8 gates this attack voice on
                        # 800c3622. The opening event never enables the normal
                        # attack sound bank (800b8c04); its loader clears it.
                        # An unknown/enabled bank remains a strict error.
                        cursor+=1
                        continue
                    if op==0xb5:
                        # Sprite-entity scale is signed 8-bit << 8, in 12.12
                        # units. Keep positive authored scale on frame samples;
                        # unsupported mirrored/zero scales remain strict errors.
                        drawing_scale=struct.unpack_from('<b',self.data,cursor)[0]/16;cursor+=1
                        if drawing_scale<=0:raise ValueError('Nonpositive sprite drawing scale requires conversion.')
                        continue
                    if op == 0xa0:
                        cursor += 1  # Movement speed is independent of frame timing.
                        continue
                    if op == 0xa1:
                        vy=struct.unpack_from('<b',self.data,cursor)[0]*8192*steps;cursor+=1
                        if animation_id==3 and direction==0 and vy<0 and gravity>0:
                            locomotion['jump']=dict(animation='animation.3',hz=motion_hz,takeoff_ticks=len(motion)/steps,velocity_per_tick=-vy/(65536*64),gravity_per_tick=gravity/(65536*64))
                        continue
                    if op==0xbe:
                        packed=struct.unpack_from('<H',self.data,cursor)[0];cursor+=2
                        if packed&0x8000:raise ValueError('Packed sprite frame lookup requires its original external table.')
                        frame=packed&0x1ff
                        mirror,flip_y=bool(packed&0x200),bool(packed&0x400)
                        ticks=((packed>>11)&15)+1
                        sequence.append(dict(frame=frame,ticks=ticks,flip_x=mirror,flip_y=flip_y))
                        if drawing_scale is not None:sequence[-1]['scale']=drawing_scale
                        advance_motion(ticks)
                        self.frame(frame)
                        continue
                    if op in (0x86,0x87):
                        count=0
                        while (vy<0 if op==0x86 else y<0):
                            advance_motion(1);count+=1
                            if count>4096:raise ValueError('Unbounded sprite physics barrier.')
                        if sequence:sequence[-1]['ticks']+=count
                        continue
                    if op == 0xc6:
                        markers.append(dict(tick=len(motion),type='marker',name=str(self.data[cursor])))
                        cursor+=1;continue
                    if op == 0xb3:
                        table_index = self.data[cursor]&63;cursor+=1;continue
                    if op == 0xb4:
                        stack.append(self.data[cursor]);cursor+=1;continue
                    if op == 0xe4:
                        if not stack:raise ValueError('Animation loop stack underflow.')
                        count = stack.pop()
                        if count:
                            stack.append(count-1)
                            cursor=instruction_start+struct.unpack_from('<h',self.data,cursor)[0]
                        else:cursor+=2
                        continue
                    if op == 0xa7:
                        delay = self.data[cursor];cursor+=1
                        if delay&128:raise ValueError('Global sprite delay needs scene-timeline translation.')
                        if not sequence:raise ValueError('Animation delay before first frame.')
                        sequence[-1]['ticks']+=delay+2
                        advance_motion(delay+2)
                        continue
                    if op >= 0x40:
                        raise ValueError(f'Unsupported locomotion animation instruction {op:#x} at {instruction_start:#x}, following {self.data[cursor:cursor+6].hex()}')
                    if op < 0x10:frame += 1
                    elif op < 0x20:
                        table_index = (table_index+1)&63
                        entry = struct.unpack_from('<H', self.data, table + table_index * 2)[0]
                        frame = entry & 0x1ff
                        mirror=bool(entry&0x200)
                    elif op < 0x30:
                        frame-=1
                    if frame>self.frame_count:frame=0
                    sequence.append(dict(frame=frame,ticks=(op&15)+1,flip_x=mirror,flip_y=flip_y))
                    if drawing_scale is not None:sequence[-1]['scale']=drawing_scale
                    advance_motion((op&15)+1)
                    self.frame(frame)
                else:raise ValueError('Unterminated locomotion animation.')
                if not sequence:raise ValueError('Empty locomotion animation.')
                animations[f'{name}.{direction}'] = sequence
                loops[f'{name}.{direction}'] = op==0x82
                animations[f'animation.{animation_id}.{direction}'] = sequence
                loops[f'animation.{animation_id}.{direction}'] = op==0x82
                if any(motion):
                    motions[f'{name}.{direction}']=motion
                    motions[f'animation.{animation_id}.{direction}']=motion
                if markers:
                    events[f'{name}.{direction}']=markers
                    events[f'animation.{animation_id}.{direction}']=markers
        frames = {}
        for number, (image, metadata) in self.images.items():
            image.save(destination / metadata['file'])
            frames[str(number)] = metadata
        return dict(**(dict(view_axis=self.view_axis) if getattr(self,"view_axis","camera")!="camera" else {}),schema=1,frames=frames,animations=animations,loops=loops,motions=motions,events=events,locomotion=locomotion,physics=physics,animation_hz=60,pixel_size=1/32,mirror_positive=getattr(self,"mirror_positive",False))
