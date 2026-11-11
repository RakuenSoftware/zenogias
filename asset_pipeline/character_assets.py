"""Convert disc sprite pieces to ordinary images and native animation timelines."""
from pathlib import Path
import hashlib
import json
import math
import struct
import tempfile
import numpy as np
from PIL import Image


# Field sprite pass 80076118 (overlay): while the current animation +e8 holds special animation 0x20 or 0x21 (fe 4c/4d
# store the special number complemented, 8008a93c), the actor is drawn twice instead of once. First its part mask +3d
# = 0xef keeps the pieces of subgroup 4 alone (8001e298 -> 8001e3d8, table 8004faf8), drawn in colour 1 (+fc..fe,
# 80021b98) sixteen ordering-table entries nearer than its ordinary entry (OT pointer - 0x40). Then +3d = 0xf7 keeps
# subgroup 3 alone, drawn in colour 2 (+ff..101) at the entry of the point (0, 0x12c, 0) of its model matrix
# (8004a64c = RotTransPers, OTZ >> [80050100] = 2), with no ordinary -2 entry adjustment (80076110). Entries are
# SZ/16, so 16 entries are 256 source units (4 scene units) and 2 entries 0.5; the model matrix carries the
# sprite's 3/4 scale (80075efc), so the point lies 300*3/4 source units below the actor.
SPECIAL_ANIMATION_LAYERS=dict(animations=(0x20,0x21),layers=[
    dict(subgroups=(4,),tint='primary',depth_anchor=[0,0,0],depth_bias=4.0),
    dict(subgroups=(3,),tint='secondary',depth_anchor=[0,-300*3/4/64,0],depth_bias=-0.5)])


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
                if 'layer_files' in frame:
                    frame['layers']=[]
                    for name in frame.pop('layer_files'):
                        layer=folder/name;data=layer.read_bytes();filename=identifier+'-'+layer.name;key=f'graphics/character.{identifier}.{layer.stem}'
                        (destination/filename).write_bytes(data);assets[key]=dict(file=filename,sha256=hashlib.sha256(data).hexdigest());frame['layers'].append(key)
            if definition.get('model_effects'):
                for name,image in self.model_textures.items():
                    filename=identifier+'-model-'+name+'.png';image.save(destination/filename)
                    key=f'graphics/character.{identifier}.model.{name}'
                    assets[key]=dict(file=filename,sha256=hashlib.sha256((destination/filename).read_bytes()).hexdigest())
                    definition['model_effects']['textures'][name]=key
            filename = 'character-'+identifier+'.json'
            data = (json.dumps(definition,separators=(',',':'))+'\n').encode()
            (destination/filename).write_bytes(data)
            assets['character.'+identifier] = dict(file=filename,sha256=hashlib.sha256(data).hexdigest())
        return assets

    def __init__(self, data, vram=None, origin=(0,0), *, battle_attack_voice_enabled=None, palette_variant=0, motion_hz=30, view_axis="camera", mirror_positive=False, model_context=None, page_origins=None, drawing_layers=None):
        # drawing_layers: dict(animations=ids, layers=[dict(subgroups=..., tint=..., depth_anchor=..., depth_bias=...)],
        # latent=False); latent layers are installed for those animations' frames without making them layered.
        # draws those animations as one picture per layer (the engine's layered drawing).
        self.drawing_layers=drawing_layers
        if motion_hz not in (30,60):raise ValueError("Unsupported sprite motion clock.")
        if view_axis not in ("camera","x","z"):raise ValueError("Unsupported sprite view axis.")
        self.view_axis = view_axis
        if not isinstance(mirror_positive,bool):raise ValueError("Sprite mirror basis must be boolean.")
        self.mirror_positive = mirror_positive
        self.motion_hz = motion_hz
        self.model_context = model_context
        self.data = data
        self.battle_attack_voice_enabled = battle_attack_voice_enabled
        self.palette_variant = palette_variant
        self.count = struct.unpack_from('<I', data)[0]
        if self.count < 3:
            raise ValueError('Invalid sprite bundle.')
        self.anim, self.frames, self.palette = struct.unpack_from('<3I', data, 4)
        animation_count=struct.unpack_from('<H',data,self.anim)[0]&63
        first_header=min(struct.unpack_from('<'+str(animation_count)+'H',data,self.anim+2),default=(animation_count+1)*2)
        self.frame_aliases=tuple(data[self.anim+(animation_count+1)*2:self.anim+first_header])
        self.frame_count = struct.unpack_from('<H', data, self.frames)[0] & 0x1ff
        self.prebacked = bool(struct.unpack_from('<H',data,self.frames)[0]&0x8000)
        self.vram, self.origin = vram, origin
        # Script page table: {page: (x, y)} for pages 1 and 2; entry 0 is the bank origin (8002303c).
        self.page_origins = {0:tuple(origin),**{int(page):tuple(value) for page,value in page_origins.items()}} if page_origins else None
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
        if count==0:
            # A frame with no pieces (header 00 00 00 00, e.g. field 101 bank 0 frame 19) draws nothing, like frame 0.
            self.images[number] = Image.new('RGBA',(1,1)),dict(file=f'frame-{number:03d}.png',size=[1,1],offset=[0,0])
            return self.images[number]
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
                elif getattr(self,'page_origins',None):
                    # A script page table (fe a6/a7 -> [obj+7c]+18, entry 0 the bank origin): 8001d8b8..8001d930
                    # takes the page from the entry's x (bits 6..9) and y bit 8, adds (x&63)>>2 to u for either
                    # depth and y&255 to v.
                    page=(fmt&14)>>1
                    if page not in self.page_origins:raise ValueError(f'Sprite sheet page {page} has no entry in its actor page table.')
                    px,py=self.page_origins[page]
                    if py&~0x1ff:raise ValueError('Sprite page table row is outside VRAM.')
                    tx,ty=(px&0x3ff)&~63,py&0x100
                    u=(u+((px&63)>>2))&255
                    v=(v+(py&255))&255
                    palette_bank=getattr(self,'palette_variant',0)*struct.unpack_from('<H',self.data,self.palette)[0]
                    colors=np.frombuffer(self.data,dtype='<u2',count=1<<bits,offset=self.palette+4+((flags&15)+palette_bank)*32)
                else:
                    tx=(self.origin[0]+(fmt&14)*32)&~63
                    ty=self.origin[1]&~255
                    # 8001d934..8001d97c wrap this page to x&0x3ff, inside the frame buffer; a sheet placed
                    # there comes from the actor's page table (fe a6/a7), which must then be supplied.
                    if tx>=1024:raise ValueError(f'Sprite sheet page {(fmt&14)>>1} lies past VRAM x=1024 and its actor page table is not known.')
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
            transformed.append((x+tx,y+ty,image,group))
        pieces=transformed
        left, top = min(p[0] for p in pieces), min(p[1] for p in pieces)
        right = max(x + im.width for x, y, im, _ in pieces)
        bottom = max(y + im.height for x, y, im, _ in pieces)
        result = Image.new('RGBA', (right - left, bottom - top))
        for x, y, image, _ in pieces:result.alpha_composite(image, (x - left, y - top))
        if not hasattr(self,'placements'):self.placements={}
        self.placements[number]=(left,top,result.size,pieces)
        metadata = dict(file=f'frame-{number:03d}.png', size=list(result.size), offset=[left + result.width / 2, -top - result.height / 2],source_extent=self.data[base+1],source_height=self.data[base+3],anchors=[[x/64,-y/64] for x,y,_ in groups.values()],anchor_quantum=1/64)
        self.images[number] = result, metadata
        return result, metadata

    def layer_frame(self, number, subgroups):
        """The pieces of the given sprite subgroups alone, on the canvas of the composed frame.

        Kernel 8001e3d8 tests every piece's subgroup (+14 & 7, assigned by 8001db54/8001d53c from the frame's
        group controls, 4 before any) against the sprite's part mask +3d through table 8004faf8 (1 << subgroup)
        and draws it only when the bits are clear; the subgroup's translation and rotation apply as in `frame`.
        """
        image,_=self.frame(number)
        if number==0 or number not in getattr(self,'placements',{}):return Image.new('RGBA',image.size)
        left,top,size,pieces=self.placements[number]
        result=Image.new('RGBA',size)
        for x,y,piece,group in pieces:
            if group in subgroups:result.alpha_composite(piece,(x-left,y-top))
        return result

    def drawn_frame(self, frame, held):
        """Return the frame retail shows when the animation counter reads `frame`.

        The VM stores any counter value (8001d2b0 sets +0x34), but both frame
        builders return before touching the drawing when the counter is not
        below frame count + 1 (8001db54..8001db68 -> 8001e114 for sheet frames,
        8001f91c..8001f928 for uploads). The previous drawing stays on screen
        and the counter keeps its value, so a later step can come back in range
        (special 107 steps 1..5 and back down over four frames).
        """
        if frame<=self.frame_count:return frame
        if held is None:raise ValueError('Sprite frame beyond its bank before any drawing in this animation.')
        return held

    def export(self, destination, animation_ids=(0,1)):
        destination = Path(destination)
        destination.mkdir(parents=True, exist_ok=True)
        animations,loops,motions,events,locomotion,physics,completion,loop_starts = {},{},{},{},{},{},{},{}
        launches,walk_speed = {},None
        instant = []
        context = getattr(self,"model_context",None); saved_words = saved_textures = None
        self.model_textures = {}; model_effects = dict(models=[],textures={},children={}); model_indices = {}; queued_children = set(); uploaded = set()
        if context is not None:
            saved_words,saved_textures = context.texture_words,context.textures
            context.texture_words = saved_words.copy(); context.textures = {}
        work = [(identifier,None) for identifier in animation_ids]
        while work:
            animation_id,child_header = work.pop(0); model_child = child_header is not None
            name = {0:'idle',1:'walk'}.get(animation_id,f'animation.{animation_id}')
            start = child_header if model_child else self.anim + struct.unpack_from('<H', self.data, self.anim + 2 + animation_id * 2)[0]
            mode = struct.unpack_from('<H', self.data, start)[0] & 3
            if mode not in (0,1,2):raise ValueError('Unsupported directional sprite animation.')
            for direction in range(1 if model_child else 5):
                view = direction if mode==2 else direction//2 if mode==1 else 0
                table = start + 4 + view * 2 + struct.unpack_from('<H', self.data, start + 4 + view * 2)[0]
                cursor = start + 2 + struct.unpack_from('<H', self.data, start + 2)[0]
                sequence, frame, table_index, stack = [], 0, 63, []
                held = None
                tint, modulated, unshown_tint = None, None, False
                mirror,flip_y = False,False
                drawing_scale=None;data_window=None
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
                # Sprite forward speed (obj+0x18, a0/a5), sampled per 60 Hz tick
                # beside the vertical motion for the boost launch profile.
                speed,speeds,launch = 0,[],None
                model_positions,model_rotations,model_scales = [],[],[]; model_scale=4096; rotation=[0,0,0]; model_offset=None; protect_at=None; protection_frames=0; inherit_heading=False; loop_from=-1; visited={}
                def advance_motion(ticks):
                    nonlocal y,vy
                    for tick in range(ticks):
                        motion.append(-y/(65536*64));speeds.append(speed)
                        if model_child:
                            if len(motion)>65536:raise ValueError(f'Unbounded model-effect animation at {cursor:#x}, child {child_header:#x}, y {y}, vy {vy}, scale {model_scale}, rotation {rotation}.')
                            model_positions.append([0,-y/(65536*64),0]); model_rotations.append(tuple(rotation)); model_scales.append(model_scale/4096)
                        if len(motion)%steps==0:
                            y+=vy
                            vy+=gravity
                            if not model_child and y>=0 and vy>0:y=0;vy=0
                for instruction in range(262144 if model_child else 8192):
                    state=(cursor,frame,held,table_index,mirror,flip_y,y,vy,tuple(stack),tuple(calls),tuple(v%4096 for v in rotation),model_offset,drawing_scale,model_scale)
                    if state in visited:
                        loop_from=visited[state]
                        if loop_from==len(motion):raise ValueError('Sprite animation loop has no drawing duration.')
                        op=0x82;break
                    visited[state]=len(motion)
                    instruction_start = cursor
                    op = self.data[cursor]
                    cursor += 1
                    if op in (0x80,0x81,0x82,0x8e):break
                    if op==0xfc and context is not None:
                        resource=cursor+int.from_bytes(self.data[cursor:cursor+3],'little');cursor+=3
                        if resource not in uploaded:
                            if uploaded:raise ValueError('Changing model-effect texture sets needs separate material states.')
                            count=struct.unpack_from('<I',self.data,resource)[0]
                            if not 0<count<=64:raise ValueError('Invalid embedded model texture count.')
                            offset=4+count*4
                            for item in range(count):
                                if struct.unpack_from('<I',self.data,resource+4+item*4)[0]!=offset:raise ValueError('Invalid embedded model texture pointer.')
                                kind,x,z,dx,dz,width,height=struct.unpack_from('<I6h',self.data,resource+offset)
                                if kind not in (0x1100,0x1101) or width<=0 or height<=0:raise ValueError('Invalid embedded model texture rectangle.')
                                x,z=(self.origin[0]+dx,self.origin[1]+dz) if kind==0x1100 else (x+dx,z+dz)
                                if x<0 or z<0 or x+width>1024 or z+height>512:raise ValueError('Embedded model texture exceeds VRAM.')
                                words=np.frombuffer(self.data,dtype='<u2',count=width*height,offset=resource+offset+16).reshape(height,width)
                                context.texture_words[z:z+height,x:x+width]=words;offset+=16+width*height*2
                            uploaded.add(resource)
                        continue
                    if op==0xe0 and context is not None:
                        if model_child:raise ValueError('Nested model-effect spawns need their own ownership binding.')
                        header=cursor+struct.unpack_from('<h',self.data,cursor)[0];cursor+=2
                        if not 0<=header<len(self.data)-6 or (struct.unpack_from('<H',self.data,header)[0]>>8)&7!=2:raise ValueError('Only modeled child effects are converted.')
                        child=f'{header:04x}'
                        if header not in queued_children:work.append((header,header));queued_children.add(header)
                        markers.extend([dict(tick=len(motion),type='command',command=dict(type='actor.visible',args=dict(child=child,visible=True))),dict(tick=len(motion),type='command',command=dict(type='actor.transform_track',args=dict(child=child,track_ref=child))),dict(tick=len(motion),type='command',command=dict(type='actor.protect',args=dict(child=child,protection_ref=child)))])
                        continue
                    if op==0x96 and context is not None:
                        if not model_child:markers.append(dict(tick=len(motion),type='command',command=dict(type='actor.clear_owned',args={})))
                        continue
                    if model_child and op==0xa3:
                        if self.data[cursor]!=0:raise ValueError('Nonzero model-effect gravity needs source integration.')
                        gravity=0;cursor+=1;continue
                    if model_child and op==0xe7:
                        model_scale=(model_scale+struct.unpack_from('<h',self.data,cursor)[0]*2)&65535
                        if model_scale&32768:model_scale-=65536
                        if model_scale<=0:raise ValueError('Nonpositive modeled-effect scale needs explicit mirror support.')
                        cursor+=2;continue
                    if model_child and op==0xa6:
                        vy+=struct.unpack_from('<b',self.data,cursor)[0]*8192*steps;cursor+=1;continue
                    if model_child and op==0xbc:
                        operand=self.data[cursor];cursor+=1
                        if operand==0xa4:protect_at=len(motion)
                        elif operand==0xa5:
                            if protect_at is not None:
                                if protect_at!=0:raise ValueError('Delayed model-effect protection needs a native cue.')
                                protection_frames=len(motion);protect_at=None
                        elif operand==0x96:y=0
                        else:raise ValueError(f'Unsupported model-effect positioning {operand:#x}.')
                        continue
                    if model_child and op==0x8d:continue
                    if model_child and op==0x94:inherit_heading=True;rotation[1]=0;continue
                    if model_child and op==0xce:
                        packed=struct.unpack_from('<H',self.data,cursor)[0];cursor+=2
                        if packed&~0x1ff:raise ValueError('Model-effect subgroup rotations need separate transforms.')
                        rotation[1]=(rotation[1]+(packed&511)*8)&65535;continue
                    if model_child and op==0xf5:
                        target=cursor+int.from_bytes(self.data[cursor:cursor+3],'little');cursor+=3
                        if model_offset is not None and model_offset!=target:raise ValueError('Animated model replacement needs separate visual nodes.')
                        model_offset=target
                        if target not in model_indices:
                            geometry=context.model(self.data[target:],single_part=True,texture_origin=self.origin)
                            for block in geometry['blocks']:
                                for group in block['groups']:group['unshaded']=True
                            model_indices[target]=len(model_effects['models']);model_effects['models'].append(geometry)
                        continue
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
                    if op==0xc3 and self.data[cursor]==0x0f and motion_hz==60:
                        # Battle 800b4b44 clears the facing/frame mirror flags
                        # and resets source direction through 80021fe0.
                        mirror=False;cursor+=1
                        markers.extend([dict(tick=len(motion),type='command',command=dict(type='sprite.style',args=dict(transform_mirror=False))),dict(tick=len(motion),type='command',command=dict(type='actor.face',args=dict(radians=0)))])
                        continue
                    if op==0xc3 and self.data[cursor]==0x56 and animation_id==21 and isinstance(getattr(self,'battle_voice_character',None),int) and isinstance(getattr(self,'battle_attack_voice_enabled',None),bool):
                        from .battle_assets import BattleAssetImporter
                        character=self.battle_voice_character
                        if not 0<=character<len(BattleAssetImporter.BATTLE_VOICE_FILES):raise ValueError('Invalid party death voice character.')
                        markers.append(dict(tick=len(motion),type='marker',name='battle.voice.'+str(BattleAssetImporter.BATTLE_VOICE_FILES[character])))
                        cursor+=1
                        continue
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
                    if op==0xf1 and not model_child and motion_hz==30:
                        # 80020f4c stores the three bytes at +28..+2a and, for a sprite (+3c&3 == 1), 8001f6b0
                        # copies that word into every piece's primitive colour: texture modulation, 0x80 = 1.0.
                        # It shows only while the primitive code's raw-texture bit (+2b bit 0) is clear.
                        tint=tuple(value/128 for value in self.data[cursor:cursor+3]);cursor+=3
                        if modulated:markers.append(dict(tick=len(motion),type='command',command=dict(type='sprite.style',args=dict(zip(('red','green','blue'),tint)))))
                        elif modulated is None:unshown_tint=True
                        continue
                    if op in (0x91,0x92) and not model_child and motion_hz==30:
                        # 80020de8 (91) clears and 80020df8 (92) sets the raw-texture bit, then 8001f6b0 refreshes
                        # the pieces: 91 turns the stored colour on, 92 draws the texture unmodulated (= 1.0).
                        modulated=op==0x91
                        if modulated and tint is None:raise ValueError('Sprite colour modulation turns on before its colour is known.')
                        markers.append(dict(tick=len(motion),type='command',command=dict(type='sprite.style',args=dict(zip(('red','green','blue'),tint if modulated else (1.0,1.0,1.0))))))
                        unshown_tint=False
                        continue
                    if op in (0xa0,0xa5):
                        # 80021958 (a0) sets and 80021884 (a5) adds the forward
                        # speed b*16*(skip+1): source units of 16384 at the
                        # 30 Hz field clock. It never moves the drawing.
                        value=struct.unpack_from('<b',self.data,cursor)[0];cursor+=1
                        speed=value if op==0xa0 else speed+value
                        continue
                    if op==0xa3 and not model_child:
                        # 800217a4: gravity b*4096*(skip+1)^2, replacing the
                        # header's for the rest of the animation.
                        gravity=struct.unpack_from('<b',self.data,cursor)[0]*4096*steps*steps;cursor+=1
                        if not motion:physics[f"animation.{animation_id}"]=dict(hz=motion_hz,gravity_per_tick=gravity/(65536*64))
                        continue
                    if op == 0xa1:
                        vy=struct.unpack_from('<b',self.data,cursor)[0]*8192*steps;cursor+=1
                        if animation_id==3 and direction==0 and vy<0 and gravity>0:
                            locomotion['jump']=dict(animation='animation.3',hz=motion_hz,takeoff_ticks=len(motion)/steps,velocity_per_tick=-vy/(65536*64),gravity_per_tick=gravity/(65536*64))
                        elif animation_id!=3 and direction==0 and not model_child and vy<0 and gravity>0 and launch is None and len(motion)%steps==0:
                            launch=dict(animation=f'animation.{animation_id}',hz=motion_hz,takeoff_ticks=len(motion)//steps,velocity_per_tick=-vy/(65536*64),gravity_per_tick=gravity/(65536*64))
                        continue
                    if op==0xcc:
                        # Select the original external local-data window. Frame
                        # aliases belong to the animation bank, independently.
                        data_window=instruction_start+struct.unpack_from('<h',self.data,cursor)[0];cursor+=2
                        if not 0<=data_window<len(self.data):raise ValueError('Sprite external local-data window exceeds its bank.')
                        continue
                    if op==0xbe:
                        packed=struct.unpack_from('<H',self.data,cursor)[0];cursor+=2
                        frame=packed&0x1ff
                        if packed&0x8000 and frame:
                            if frame>len(self.frame_aliases):raise ValueError('Mapped sprite frame exceeds its original external table.')
                            frame=self.frame_aliases[frame-1]
                        mirror,flip_y=bool(packed&0x200),bool(packed&0x400)
                        ticks=((packed>>11)&15)+1
                        held=self.drawn_frame(frame,held)
                        sequence.append(dict(frame=held,ticks=ticks,flip_x=mirror,flip_y=flip_y))
                        if drawing_scale is not None:sequence[-1]['scale']=drawing_scale
                        advance_motion(ticks)
                        self.frame(held)
                        continue
                    if op==0xee:
                        value=struct.unpack_from('<h',self.data,cursor)[0];cursor+=2
                        y=math.trunc(value*(2 if drawing_scale is None else drawing_scale))*65536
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
                    if op in (0xa9,0xaa,0xab):
                        # Same signed byte and drawing-scale conversion as the
                        # battle effect VM's source position offset handlers.
                        value=struct.unpack_from('<b',self.data,cursor)[0];cursor+=1
                        offset=dict(x=0,y=0,z=0);offset[{0xa9:'x',0xaa:'y',0xab:'z'}[op]]=int(value*(2 if drawing_scale is None else drawing_scale))/64*(-1 if op==0xaa else 1)
                        markers.append(dict(tick=len(motion),type='command',command=dict(type='actor.offset',args=dict(offset=offset,**(dict(mirror_x=True) if op==0xa9 else {})))))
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
                    # The frame counter is the sprite's u16 at +0x34 (80022738..80022744);
                    # nothing in the animation VM wraps or clamps it.
                    frame&=0xffff
                    held=self.drawn_frame(frame,held)
                    sequence.append(dict(frame=held,ticks=(op&15)+1,flip_x=mirror,flip_y=flip_y))
                    if drawing_scale is not None:sequence[-1]['scale']=drawing_scale
                    advance_motion((op&15)+1)
                    self.frame(held)
                else:raise ValueError('Unterminated locomotion animation.')
                if unshown_tint:raise ValueError('A sprite colour is set while its modulation state is unknown.')
                if not sequence:
                    if context is None or model_child or not any(marker.get('type')=='command' for marker in markers) or op not in (0x80,0x81,0x8e):raise ValueError('Empty locomotion animation.')
                    sequence=[dict(frame=0,ticks=1)];self.frame(0)
                    instant.extend([f'{name}.{direction}',f'animation.{animation_id}.{direction}'])
                if model_child:
                    from .rig_assets import RigAssetImporter
                    if model_offset is None or not model_positions:raise ValueError('A modeled child has no model or timeline.')
                    if protect_at is not None:raise ValueError('Unbounded model-effect protection.')
                    positions=model_positions+[model_positions[loop_from] if loop_from>=0 else model_positions[-1]]
                    rotations=model_rotations+[model_rotations[loop_from] if loop_from>=0 else model_rotations[-1]]
                    model_effects['children'][f'{child_header:04x}']=dict(model=model_indices[model_offset],protection_frames=protection_frames,inherit_heading=inherit_heading,
                        track=dict(hz=60,loop_from=loop_from,hide_on_end=op==0x8e,positions=positions,rotations=[RigAssetImporter.rotation(value) for value in rotations],scales=model_scales+[model_scales[loop_from] if loop_from>=0 else model_scales[-1]]))
                    continue
                if loop_from>=0:
                    loop_starts[f'{name}.{direction}']=loop_from
                    loop_starts[f'animation.{animation_id}.{direction}']=loop_from
                completion[f'{name}.{direction}']='hold' if op==0x81 else 'release'
                completion[f'animation.{animation_id}.{direction}']=completion[f'{name}.{direction}']
                animations[f'{name}.{direction}'] = sequence
                loops[f'{name}.{direction}'] = op==0x82
                animations[f'animation.{animation_id}.{direction}'] = sequence
                loops[f'animation.{animation_id}.{direction}'] = op==0x82
                if launch is not None:
                    # A launch keeps its last speed until the body lands (87).
                    launch['speed']=[speeds[tick] for tick in range(0,len(speeds),steps)]
                    launches[launch['animation']]=launch
                if direction==0 and animation_id==1 and not model_child:walk_speed=speeds[0] if speeds else None
                if any(motion):
                    motions[f'{name}.{direction}']=motion
                    motions[f'animation.{animation_id}.{direction}']=motion
                if markers:
                    events[f'{name}.{direction}']=markers
                    events[f'animation.{animation_id}.{direction}']=markers
        if context is not None:
            self.model_textures=dict(context.textures);context.texture_words=saved_words;context.textures=saved_textures
            if uploaded and not model_effects['children']:raise ValueError('Embedded sprite uploads without modeled children need atlas conversion.')
        if launches and walk_speed and walk_speed>0:
            # Launch speeds are relative to the walk animation's own speed,
            # the speed the runtime moves a walking body at. The last listed
            # speed holds until the body lands (87). A bank without a walk
            # speed exports no launch; the runtime rejects a launch it lacks.
            for launch in launches.values():
                while len(launch['speed'])>1 and launch['speed'][-1]==launch['speed'][-2]:launch['speed'].pop()
                launch['speed_scale']=[value/walk_speed for value in launch['speed']]
            locomotion['launches']=launches
        layering=getattr(self,'drawing_layers',None);layered=[]
        if layering:
            ids=[identifier for identifier in layering['animations'] if f'animation.{identifier}.0' in animations]
            layered=sorted({name for identifier in ids for name in animations if name.startswith(f'animation.{identifier}.') or name.startswith(f'{ {0:"idle",1:"walk"}.get(identifier,f"animation.{identifier}")}.')})
            for number in sorted({sample['frame'] for name in layered for sample in animations[name]}):
                metadata=self.frame(number)[1]
                metadata['layer_files']=[]
                for index,layer in enumerate(layering['layers']):
                    filename=f'frame-{number:03d}-layer-{index}.png'
                    self.layer_frame(number,tuple(layer['subgroups'])).save(destination/filename);metadata['layer_files'].append(filename)
        frames = {}
        for number, (image, metadata) in self.images.items():
            image.save(destination / metadata['file'])
            frames[str(number)] = metadata
        if layered:
            # Latent layers are drawn only while the actor's draw_layers style is set (an object flag such as C3 35's).
            layer_document=dict(drawing_layers=[{key:value for key,value in layer.items() if key!='subgroups'} for layer in layering['layers']],**({} if layering.get('latent') else dict(layered_animations=layered)))
        else:layer_document={}
        return dict(**layer_document,**(dict(view_axis=self.view_axis) if getattr(self,"view_axis","camera")!="camera" else {}),schema=1,frames=frames,animations=animations,loops=loops,loop_starts=loop_starts,motions=motions,events=events,completion=completion,instant_animations=instant,**(dict(model_effects=model_effects) if model_effects['children'] else {}),locomotion=locomotion,physics=physics,animation_hz=60,pixel_size=1/32,mirror_positive=getattr(self,"mirror_positive",False))
