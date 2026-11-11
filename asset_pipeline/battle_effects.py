"""Convert battle effect controllers and particles to native presentation flows.

Child creation and bounded source loops are expanded during installation. The
runtime receives ordinary actor, sprite, screen and wait commands, never sprite
bytecode. Common particles use their own original atlas, even when their
controller lives in a Gear auxiliary bundle (Noah creation modes 5 and 6).
"""
import hashlib
from copy import deepcopy
import json
import math
from pathlib import Path
import struct
import numpy as np
from PIL import Image
from .rig_assets import RigAssetImporter as Rig
from .character_assets import CharacterAssetImporter


class RecipientLoopError(ValueError):
    """A drawing loops over its action's recipients (effect f8 kind 7) but was compiled for one fixed recipient."""


def fixed_scale(state,axis=None):
    """The sprite's compile-time scale; a scale drawn from a random local (indexed E7) is only known at run time."""
    value=state['scale'] if axis is None else state['axes_scale'][axis]
    if value is None:raise ValueError('A randomly sized battle sprite (indexed E7) is read as a fixed scale.')
    return value


class BattleEffectCompiler:
    def __init__(self,disc,geometry=None,*,clock_path=None,serial_actor_pool=False,asset_namespace=""):
        self.disc=disc
        self.asset_namespace=asset_namespace+"." if asset_namespace else ""
        self.geometry=geometry or {}
        self.clock_path=list(clock_path) if clock_path is not None else None
        self.sources={}
        self.sprites={}
        self.models=[]
        self.model_contexts={}
        self.model_offsets={}
        self.model_textures={}
        self.frame_styles={}
        self.directional_banks=set()
        self.frame_view_counts={}
        self.actors=[]
        self.catalog=[]
        self.world={}
        self.roots=[]
        self.audio_requests=set()
        self.dynamic_controllers=set()
        self.owner_by_actor={}
        self.owner_by_identifier={}
        self.cancellable_owners=set()
        self.target_animations={}
        # (owner, program, local) reads of heap-residue task locals compiled as 0 (documented assumption).
        self.assumed_residue=set()
        # Recipient-placed Gear effect records whose bone lies past the recipient's node table: (identifier, bone,
        # recipient, node count), placed at the owner's node (documented assumption, docs/BOOT_RUNTIME.md).
        self.assumed_recipient_bones=set()
        self.interruptions={}
        self.next_actor=1000
        self.actor_pool={} if serial_actor_pool else None
        # (scope, group) of the effect being compiled, or None. Effects linked for mutually exclusive Gear assignments of
        # the same player-filled slots (same scope, different group) never run in one battle, so they share actors: the
        # n-th actor of a sprite bank in one group is the n-th of that bank in every other group of the scope.
        self.exclusive=None;self._exclusive_ordinals={};self._exclusive_actors={}
        self.pool_ordinals={}
        self.action_roots={}
        self.shared_locals={}
        self.constant_locals={}
        self.stored_locals={}
        self.pause_locals=set()
        self.ribbon_swatches=set()
        self._ribbon_samples=None
        self.primary_sprites={}
        self.live_sounds=[]
        self.layered_frames={}
        # Root drawings that cast their action's prepared ability (c3 2f).
        self.casting_roots=set()
        # Ability banks whose frame set flag (8001ee68) is set: 800b7e94 spawns their program instead of
        # replacing the caster's frame set.
        self.object_frame_sets=set()

    # Frame numbers at or above this decode from the party sprite's primary set (see op 90).
    PRIMARY_FRAME_BASE=512

    def primary_sprite(self,sprite_bank):
        if not (isinstance(sprite_bank,str) and sprite_bank.startswith('character.')):raise ValueError('Untranslated alternate sprite frame set.')
        character=int(sprite_bank.split('.',1)[1]);primary=self.primary_sprites.get(character)
        if primary is None:
            from .battle_assets import BattleAssetImporter
            raw=self.disc.file(self.disc.dirs[45]+BattleAssetImporter.PARTY_SPRITE_FILES[character]-2)
            primary=self.primary_sprites[character]=CharacterAssetImporter(raw,motion_hz=60,view_axis='x')
        return primary

    def primary_frame_count(self,sprite_bank):
        return self.primary_sprite(sprite_bank).frame_count

    def primary_frame(self,sprite_bank,frame):
        """Map a frame drawn while a party attack drawing is on its primary set to its installed number.

        Battle 800ba568 / 800b8b48 (800bf2b8) load the acting on-foot party member's attack bundle, the file
        the US loader table 801e95bc+8n+4 names (Fei 18, directory 2D, the bank this compiler calls
        `character.N`), at turn start; 800b9a48 stores it as the sprite's alternate set (+4c) and 800b9a7c
        starts actions below 16 negated, so 800245d8 draws them from that set (+44 = +4c). Op 90 (800210f0)
        then switches the sprite to its primary set (+48 = the battle sprite file the loader table's first
        word names, `party.base.N`) and back. Only the frame set (800222bc / 80022224: frames, palette and
        program table) changes; the running program pointer stays, so later frame numbers decode from the
        primary bundle's frames with its palette.
        """
        primary=self.primary_sprite(sprite_bank)
        if not frame:return 0
        if not 1<=frame<=primary.frame_count:raise ValueError('Primary battle sprite frame exceeds its set.')
        number=self.PRIMARY_FRAME_BASE+frame;images=self.sprites[sprite_bank].images
        if number not in images:images[number]=primary.frame(frame)
        return number

    # C3 35 (800b483c) sets +3c bit 08000000h. Its one reader, the part drawer 8001e3d8 (8001e8d8..8001e928),
    # then links each piece into the ordering table at the sprite's entry minus its subgroup (+14 & 7, 4 before
    # any group control), instead of every piece at the sprite's own entry: subgroup n is drawn n entries nearer.
    # Battle sets the entry shift [80050100] to 2 (800b8984) as the field does, so an entry is SZ/16, 16 source
    # units: 0.25 scene units (the field's sixteen entries nearer = 4.0, character_assets.SPECIAL_ANIMATION_LAYERS).
    # The engine draws a drawing's first layer last (on top), so layer i holds subgroup 7-i. The bit is object state:
    # only C3 36 (800b4848) clears it, so it is the drawing actor's sprite.style draw_layers, and every frame drawn
    # while it may be set carries its eight subgroup layer pictures.
    SUBGROUP_LAYERS=[dict(tint='primary',depth_anchor=[0,0,0],depth_bias=(7-index)/4) for index in range(8)]

    def layered_frame(self,sprite_bank,frame):
        """Give a drawn frame its subgroup layer pictures (layer i = subgroup 7-i, SUBGROUP_LAYERS); the number stays."""
        if not frame:return 0
        if frame not in self.layered_frames.get(sprite_bank,{}):
            composer=self.primary_sprite(sprite_bank) if frame>=self.PRIMARY_FRAME_BASE else self.sprites[sprite_bank]
            source=frame-self.PRIMARY_FRAME_BASE if frame>=self.PRIMARY_FRAME_BASE else frame
            self.sprites[sprite_bank].frame(frame)
            if not hasattr(composer,'layer_frame'):raise ValueError('Subgroup drawing order needs a part-composed sprite bank.')
            self.layered_frames.setdefault(sprite_bank,{})[frame]=[composer.layer_frame(source,(7-index,)) for index in range(8)]
        return frame

    @staticmethod
    def party_subgroup_order_possible(disc,character):
        """Whether the party member's attack bundle (directory 2D, sprite file +15) may set C3 35 on its party sprite."""
        from .battle_assets import BattleAssetImporter
        data=Rig.parts(disc.file(disc.dirs[45]+BattleAssetImporter.PARTY_SPRITE_FILES[character]+15))[0]
        return any(data[index]==0xc3 and data[index+1]==0x35 for index in range(len(data)-1))

    def subgroup_order_possible(self,bank):
        """Whether a program of this bank may set C3 35, so that its party sprite may keep the bit between drawings."""
        data=self.sources.get(bank) or b''
        return any(data[index]==0xc3 and data[index+1]==0x35 for index in range(len(data)-1))

    def ribbon_swatch(self,bank,frame):
        """The 8x8 4-bit texels and STP state of a 800b4edc capture of `frame` in sprite `bank`.

        The capture copies VRAM at the frame's first piece; a battle sprite uploads each piece's tile
        rows unchanged (8001dc74), so texels 0-7 of rows 0-7 are the tile's first four bytes of each of
        its first eight rows read as nibbles. The CLUT copy starts at x = clut&0x3f (the palette number,
        not its halfword column) of the bank's palette row, which holds every palette of the bank in
        order (uploadCharacterSprite), so palette p >0 is read 15 entries early.
        """
        sprite=self.sprites.get(bank)
        if sprite is None or sprite.prebacked or not 1<=frame<=sprite.frame_count:raise ValueError('A ribbon capture needs a streamed sprite frame.')
        data=sprite.data;base=sprite.frames+struct.unpack_from('<H',data,sprite.frames+frame*2)[0]
        count=data[base]&63
        if not count:raise ValueError('A ribbon capture needs a drawn frame.')
        cursor=base+6+count*4
        while data[cursor]&0x80:
            control=data[cursor];cursor+=1
            if control&0x40:cursor+=(2 if control&0x20 else 0)+(1 if control&0x10 else 0);continue
            cursor+=(1 if control&1 else 0)+(1 if control&2 else 0)
        flags=data[cursor]
        tile=sprite.frames+struct.unpack_from('<H',data,base+6)[0]*4
        width,height,depth=struct.unpack_from('<BBH',data,tile)
        row_bytes=width//2 if depth&1==0 else width
        if row_bytes<4 or height<8:raise ValueError('A ribbon capture reaches VRAM outside its first tile.')
        palettes=struct.unpack_from('<H',data,sprite.palette)[0];number=flags&15
        if number+16>palettes*16:raise ValueError('A ribbon CLUT capture reaches beyond the palette row.')
        row=np.frombuffer(data,dtype='<u2',count=palettes*16,offset=sprite.palette+4)
        colors=row[number:number+16]
        pixels=bytearray();used=set()
        for y in range(8):
            raw=data[tile+4+y*row_bytes:tile+4+y*row_bytes+4]
            for x in range(8):
                value=int(colors[(raw[x//2]>>(4*(x&1)))&15]);used.add(value)
                pixels+=bytes((((value>>shift)&31)*255//31 for shift in (0,5,10)))+bytes((0 if value==0 else 255,))
        semi={value>>15 for value in used if value}
        if len(semi)>1:raise ValueError('A ribbon swatch mixes opaque and semi-transparent texels.')
        return bytes(pixels).hex(),bool(semi and semi.pop())

    def ribbon_samples(self,point_scale):
        """Weights of the 17 drawn points over the five drawing anchors (800c08cc with five points).

        `point_scale` is the ratio of a ribbon control point (800b50d4) to the drawn anchor.
        """
        if not 0<point_scale<=1:raise ValueError('Invalid ribbon point scale.')
        if self._ribbon_samples is None:
            from .xenogears_disc import unpack
            overlay=unpack(self.disc.file(38));table=0x800c37e8-0x8006faf0
            if struct.unpack_from('<I',overlay,0x800c3a68-0x8006faf0)[0]!=0x800c37e8:raise ValueError('Unexpected battle spline table.')
            rows=[]
            for kind,first in ((0,0),(4,1)):
                for step in range(8):
                    weights=struct.unpack_from('<4i',overlay,table+(kind*8+step)*16)
                    row=[0.0]*5
                    # GPF sf=1 scales each control point by weight/4096.
                    for index,weight in enumerate(weights):row[first+index]=weight/4096
                    rows.extend(row)
            rows.extend([0,0,0,0,1])
            self._ribbon_samples=rows
        return [weight*point_scale for weight in self._ribbon_samples]

    def source(self,bank):
        if bank not in self.sources:
            if bank=='solid':
                sprite=CharacterAssetImporter.__new__(CharacterAssetImporter)
                sprite.images={0:(Image.new('RGBA',(1,1),(255,255,255,255)),dict(size=[1,1],offset=[0,0]))}
                self.sprites[bank]=sprite
                self.sources[bank]=b''
                return b''
            if bank is None:
                data=self.disc.file(self.disc.dirs[44])
                atlas=self.disc.file(self.disc.dirs[44]-1)
            elif isinstance(bank,str) and bank.startswith('ability.'):
                ability=int(bank.split('.',1)[1])
                if not 0<=ability<512:raise ValueError('Invalid original ability-effect selector.')
                # setCurrentDirectory(0x0c,2), readFile(0x22+2*id).
                data=self.disc.file(self.disc.dirs[14]+ability*2+0x20)
                atlas=self.disc.file(self.disc.dirs[14]+ability*2+0x21)
                # 80022224 points the set's frame table at part 1 (+8); 8001ee68 reads bit 7 of its byte 1.
                table=struct.unpack_from('<I',data,8)[0] if len(data)>=12 else len(data)
                if table+2>len(data):raise ValueError('Invalid ability resource frame table.')
                if data[table+1]&0x80:self.object_frame_sets.add(bank)
            else:
                parts=Rig.parts(Rig.parts(self.disc.file(self.disc.dirs[42]+bank-2))[1])
                data,atlas=parts[0],parts[4]
            textures=Rig.__new__(Rig)
            textures.data1=[atlas]
            textures.relocate=False
            textures.textures={}
            textures.vram=[0]*(512*1024)
            textures.load_textures()
            self.model_contexts[bank]=textures
            self.sources[bank]=Rig.parts(data)[0]
            self.sprites[bank]=CharacterAssetImporter(data,textures.texture_words,(896,256),motion_hz=60)
        return self.sources[bank]

    def compile(self,identifier,args,rig,recipient_probe=False):
        if 'ability' in args:
            ability=args['ability'];bank=f'ability.{ability}';data=self.source(bank)
            header=struct.unpack_from('<H',data,2)[0]
            root=self.controller(identifier,bank,header,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(pool_group='ability',camera_mode='fit',damage_type=args['context'].get('damage_type'),damage_display_path=['battle','display','requested'],sound=dict(kind='ability_sound',ability=ability),context=args['context'],**args.get('controller_context',{})))
            root['enter_commands'].insert(0,dict(type='actor.attach',args=dict(actor=root['actor'],target=args['actor'],follow=False,inherit_heading=True)))
            root['flow']['enter_commands']=root['enter_commands'];self.roots.append(identifier)
            return root['request']
        record=args['record']
        bank=args['bank'] if record['auxiliary_bundle'] else None
        data=self.source(bank)
        count=struct.unpack_from('<H',data)[0]&63
        animation=record['animation']
        if animation>=count:raise ValueError('Missing original battle effect animation.')
        header=struct.unpack_from('<H',data,2+animation*2)[0]
        scale=int(record['scale']*int(rig.scale*4096))>>8
        recipients=not recipient_probe and self.gear_recipient_loop(identifier,args,rig)
        controller_context=dict(args,damage_type=args.get('context',{}).get('damage_type'),damage_display_path=['battle','display','requested'])
        if recipients:controller_context.update(self.RECIPIENT_PATHS,recipient_iteration=True)
        root=self.controller(identifier,bank,header,None,dict(color=[128,128,128],scale=2.0,velocity=[0,0,0],gravity=0.0),controller_context,root_scale=scale/4096,task_owner='actor.'+str(args['actor']))
        # The drawing starts on the action's first recipient: the one the Gear drawing was selected for (FieldView
        # plays the variant of action.Target), which 800bf3e8's list holds first.
        if recipients:root['flow']['enter'].append(dict(op='copy',path=['battle','attack_drawing_target'],value_path=['battle','attack_initial_target']));self.dynamic_controllers.add(identifier)
        attachment=dict(actor=root['actor'],target=args['actor'],node='Bone'+str(record['bone']-1) if record['bone'] else 'Gear',offset=[record['offset'][0]/64,-record['offset'][1]/64,record['offset'][2]/64],follow=bool(record['flags']&1))
        if record['placement']&128:
            recipient=str(args['context']['target']);flow=root['flow'];entry=flow['entry'];flow['entry']='placement'
            # 800ae3b0..800ae448: with placement bit 80h the record's bone selects a node of the recipient's model
            # (800d3368[first target], +4), read at model +2c + bone * 7ch with no bound against the node count. A bone
            # past the recipient's node table reads memory after it, which the disc does not determine. Documented
            # assumption (docs/BOOT_RUNTIME.md, project owner 2026-11-11): such a record is placed as the owner-model
            # branch places it (800ae400..800ae4f0: the owner's same node, at the recipient), recorded in
            # assumed_recipient_bones. A bone inside the table keeps the recipient's node.
            nodes=getattr(self,'rig_nodes',{}).get(recipient)
            mounted=dict(attachment,target=recipient)
            fallback=dict(attachment,position_actor=recipient)
            if record['bone'] and nodes is not None and record['bone']-1>=nodes:
                self.assumed_recipient_bones.add((identifier,record['bone'],recipient,nodes))
                flow['nodes']['placement']=dict(transitions=[dict(automatic=True,commands=[dict(type='actor.attach',args=fallback)],to=entry)])
            else:flow['nodes']['placement']=dict(transitions=[dict(automatic=True,when=dict(path=['battle_slots',recipient,'mounted'],value=True),commands=[dict(type='actor.attach',args=mounted)],to=entry),dict(automatic=True,commands=[dict(type='actor.attach',args=fallback)],to=entry)])
            self.dynamic_controllers.add(identifier)
        else:root['enter_commands'].insert(0,dict(type='actor.attach',args=attachment))
        if record['placement']&127==1:root['enter_commands'].insert(1,dict(type='actor.ground',args=dict(actor=root['actor'])))
        elif record['placement']&127!=0:raise ValueError('Untranslated battle effect placement mode.')
        # 800ae5d8: record +0d set -> yaw = record +0e (absolute); clear -> yaw = the owner Gear's heading (+56 of the object
        # at task+4) + 400h + record +0e. 800afb4c gives it to the new task as heading (80021fe0, +32) and sprite
        # direction (800223b0). An effect task's heading is the angle in 1/4096 turns (as ec 0e sets it); a Gear's engine
        # heading is its +56 minus the rig's model yaw (Gear op 40h, 800acbdc -> 800adf1c), so the relative form is the
        # Gear's engine heading plus the model yaw plus 400h + record +0e. The turn follows an attachment on no axis, which
        # only copies the Gear's heading; it precedes the placement, whose attachment may follow.
        if record['absolute_yaw']:heading=[dict(type='actor.face',args=dict(actor=root['actor'],radians=record['yaw']*math.tau/4096))]
        else:heading=[dict(type='actor.attach',args=dict(actor=root['actor'],target=str(args['actor']),follow=False,inherit_heading=True,axes=[])),dict(type='actor.turn',args=dict(actor=root['actor'],radians=getattr(rig,'model_yaw',math.pi)+(0x400+record['yaw'])*math.tau/4096))]
        root['enter_commands'][:0]=heading
        flow=root['flow']
        flow['enter_commands']=root['enter_commands']
        self.roots.append(identifier)
        return root['request']

    # The live recipient a drawing that loops over its action's recipients reads (BattleState.CurrentDrawingRecipient).
    RECIPIENT_PATHS=dict(target_slot_path=['battle','attack_drawing_target'],target_path=['battle','attack_target_actor'],target_extent_path=['battle','attack_target_extent'],target_height_path=['battle','attack_target_height'],target_camera_path=['battle','attack_camera_actors'])

    def gear_recipient_loop(self,identifier,args,rig):
        """Whether a Gear effect record's drawing loops over its action's recipients (effect f8 kind 7).

        Retail 800c1a2c: count = h[800d3678], index = 800bf954(task+74) (the place of the task's target in the
        list 800d363c that 800bf3e8 builds from the acting slot's action mask, actor record +14e, via 800beeb4),
        branch while index + 1 < count; 800bf8cc then stores the next entry (entry 0 past the end) in task+74.
        The Gear effect (800ae5d8 -> 800afb4c) is the same sprite task as an on-foot drawing, so it reads the same
        list. Such a drawing is compiled against the live recipient (battle/attack_drawing_target) instead of the
        one its variant was linked for. A drawing in an event playback (setupMechaForEvent, no queued action and
        so no action mask) keeps the fixed recipient and is rejected at the loop.
        """
        if self.clock_path is None or args.get('context',{}).get('cinematic_without_damage_display'):return False
        record=args['record'];data=self.source(args['bank'] if record['auxiliary_bundle'] else None)
        if not any(data[index]==0xf8 and data[index+3]&127==7 for index in range(len(data)-3)):return False
        probe=BattleEffectCompiler.__new__(BattleEffectCompiler);probe.__dict__.update(self.__dict__)
        for name in ('models','actors','catalog','roots','live_sounds'):setattr(probe,name,list(getattr(self,name)) if name=='models' else [])
        for name in ('owner_by_actor','owner_by_identifier','target_animations','interruptions','pool_ordinals','action_roots','model_offsets','model_textures'):setattr(probe,name,dict(getattr(self,name)) if name in ('model_offsets','model_textures') else {})
        for name in ('audio_requests','dynamic_controllers','cancellable_owners','casting_roots','assumed_residue','assumed_recipient_bones'):setattr(probe,name,set())
        probe.actor_pool={} if self.actor_pool is not None else None
        probe.world={name:deepcopy(self.world[name]) for name in ('_shared','_voices') if name in self.world}
        for name in ('frame_styles','frame_view_counts','directional_banks','shared_locals','constant_locals','pause_locals','stored_locals','_exclusive_ordinals','_exclusive_actors'):setattr(probe,name,deepcopy(getattr(self,name)))
        try:BattleEffectCompiler.compile(probe,identifier,args,rig,recipient_probe=True)
        except RecipientLoopError:return True
        except ValueError:return False
        return False

    def party_death(self,character,actor,descriptor):
        """Play the imported held death drawing and its source-timed voice."""
        tick=descriptor.get('voice_tick');sample=descriptor.get('voice_sample');enabled=descriptor.get('voice_enabled')
        # A death drawing without its own voice instruction (tick and sample None) plays silently.
        voiceless=tick is None and sample is None and enabled is False
        if voiceless:tick=sample=0
        if self.clock_path is None or isinstance(character,bool) or not isinstance(character,int) or not 0<=character<11 or not 0<=actor<3 or not isinstance(tick,int) or tick<0 or not isinstance(sample,int) or sample<0 or not isinstance(enabled,bool):raise ValueError('Unverified party death playback binding.')
        identifier=f'battle.party_death.{actor}.character.{character}';own=['battle_effects',identifier]
        if identifier in self.world:raise ValueError('Duplicate party death playback binding.')
        self.world[identifier]=dict(requested=0,running=0,completed=0,deadline=0,voice_at=0)
        self.world.setdefault('_voices',dict(enabled=True,seen=0))
        asset=f'battle.sprite.{sample}'
        if voiceless:asset=None
        if enabled:self.audio_requests.add(('sprite_sound',sample,'sound/'+asset))
        flow=dict(id=identifier,auto_start=True,repeatable=True,journal_transitions=False,cancel_wait_on_end=True,entry='begin',
            when=dict(path=own+['requested'],op='gt',value_path=own+['completed']),
            enter=[dict(op='copy',path=own+['running'],value_path=own+['requested']),dict(op='copy',path=own+['deadline'],value_path=self.clock_path,offset=1),dict(op='add',path=['presentation','effects_active'],value=1)],
            on_end=[dict(op='copy',path=own+['completed'],value_path=own+['running']),dict(op='add',path=['presentation','effects_active'],value=-1)],
            nodes={
                'begin':dict(transitions=[dict(automatic=True,when=dict(path=self.clock_path,op='gte',value_path=own+['deadline']),effects=[dict(op='copy',path=own+['voice_at'],value_path=self.clock_path,offset=tick)],commands=[dict(type='actor.animation',args=dict(actor=str(actor),name='animation.21'))],to='voice')]),
                'voice':dict(transitions=[dict(automatic=True,when=dict(path=self.clock_path,op='gte',value_path=own+['voice_at']),to='sound')]),
                'sound':dict(transitions=([dict(automatic=True,when=dict(path=['battle_effects','_voices','enabled'],value=True),commands=[dict(type='sound.play',args=dict(asset=asset,channel=-1,channels=list(range(7))))],to='wait')] if enabled else [])+[dict(automatic=True,to='wait')]),
                'wait':dict(transitions=[dict(automatic=True,commands=[dict(type='actor.animation_wait',args=dict(actor=str(actor)),**{'await':True})],to='finished')]),
                'finished':dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',identifier]),end='complete')]),
            })
        self.catalog.append(flow);self.roots.append(identifier);self.dynamic_controllers.add(identifier)
        return dict(flow=flow,request=own+['requested'])

    def party_opening(self,character,actor,animation):
        """Compile the party sprite's opening animation (disc file 2615 801e6bdc..801e6c48).

        With entry mode 0 the battle loader grounds every party sprite (800ba8f4), stores its own position as
        the destination (+a0/+a2/+a4) and sets the animation (800245d8). All three run at once, so each slot
        has its own pool. The script itself records the destination again (sprite op bc d8) before it moves.
        """
        bank=f'party.base.{character}'
        if isinstance(character,bool) or not isinstance(character,int) or not 0<=character<11 or not 0<=actor<3 or bank not in self.sources:raise ValueError('Unverified party opening binding.')
        return self.on_foot_action(bank,actor,actor,animation,-1,profile=character,opening=True)

    def foot_action_convertible(self,character,actor,target,attack,damage_types,*,preceding=(),**options):
        """Dry-run on-foot actions on a scratch compiler that shares only the decoded source caches.

        The cross-program state a later compile checks against (shared data-window bytes, constant sound
        operands, pause operands) is copied, so a drawing that would conflict with installed ones fails here too.
        Nothing is registered on this compiler; decoded sprite frames may be cached on the shared sprites.
        """
        from copy import deepcopy
        probe=BattleEffectCompiler.__new__(BattleEffectCompiler);probe.__dict__.update(self.__dict__)
        for name in ('models','actors','catalog','roots','live_sounds'):setattr(probe,name,[])
        for name in ('owner_by_actor','owner_by_identifier','target_animations','interruptions','pool_ordinals','action_roots','model_offsets','model_textures'):setattr(probe,name,{})
        for name in ('audio_requests','dynamic_controllers','cancellable_owners','casting_roots','assumed_residue','assumed_recipient_bones'):setattr(probe,name,set())
        probe.actor_pool={} if self.actor_pool is not None else None
        probe.world={name:deepcopy(self.world[name]) for name in ('_shared','_voices') if name in self.world}
        for name in ('frame_styles','frame_view_counts','directional_banks','shared_locals','constant_locals','pause_locals','stored_locals'):setattr(probe,name,deepcopy(getattr(self,name)))
        try:
            # The drawings an install compiles before this one, so shared-byte conflicts appear in install order.
            for earlier in preceding:
                for damage_type in damage_types:probe.on_foot_action(character,actor,target,earlier,damage_type,**options)
            for damage_type in damage_types:probe.on_foot_action(character,actor,target,attack,damage_type,**options)
        except ValueError:return False
        return True

    def on_foot_action(self,character,actor,target,attack,damage_type,*,reaction=False,movement=False,destination_path=None,profile=None,dynamic_target=False,custom_program=None,grapple=None,opening=False,combo=None,event_travel=False,ability=None):
        """Compile an on-foot attack, reaction, enemy death or travel pose.

        The serial actor pool must finish before another attack starts. This
        installs drawing/effect playback and a supplied travel destination.
        Route composition, reaction requests and turn rules belong to the
        normal encounter linker. Serial attacks bind the live target once;
        the queue retains that binding until the entire effect tree retires.
        Interruptible reaction programs keep their own request envelopes.
        `ability` is the word of the ability resource the action prepared before this drawing (enemy context 13),
        which an effect op c3 2f in the drawing casts.
        """
        # An enemy attack's drawing is any program of its bank: retail 80078998 copies the decision context's
        # animation byte (800d2e5e + 8n) into the queued drawing record (800c402f + 48h*n) exactly as the party
        # attack setters do, and the reader 800aa7dc treats only f7h and ffh specially; no lower bound applies.
        death=reaction and attack==21 and damage_type==0 and isinstance(character,str) and character.startswith('enemy.') and character in self.sources
        if opening and (reaction or movement or custom_program is not None or destination_path is not None or damage_type!=-1 or not isinstance(character,str) or not character.startswith('party.base.') or attack!=23):raise ValueError('Unverified party opening program.')
        # A battle event's OP3E (801e95e4) walks a sprite with its own distance task: 800bf7c8(sprite, 8, 801e95b0)
        # measures the three-dimensional distance to the target registers every tick (800bf73c, 800b57e4) and,
        # once it is below 8 or has grown, only restores the standing animation (801e95b0): no snap to the point.
        if event_travel and not (movement and attack==2):raise ValueError('Only the walk (animation 2) is an event travel.')
        if movement:
            if reaction or character not in self.sources or attack not in (2,3,4) or not isinstance(destination_path,(tuple,list)) or not destination_path:raise ValueError('Unverified on-foot movement program.')
        # Reaction poses are the party/enemy bank programs a hit or an A4 (target animation) selects. Pose 7
        # of the party bank is selected by an A4 in an enemy attack of world-map region 2 (configuration
        # 1, region 2); it compiles through the same strict opcode set as the hit poses.
        elif custom_program is None and (damage_type not in (-1,0,4,5,6) or (reaction and (character not in self.sources or (attack not in (7,8,9,10,12,14,15) and not death))) or (not reaction and not ((not isinstance(character,(str,bool)) and character in range(11) and 0<=attack<14) or (isinstance(character,str) and character.startswith('party.base.') and attack in ((23,) if opening else (17,19,30))) or (isinstance(character,str) and character.startswith('enemy.') and character in self.sources and 0<=attack<struct.unpack_from('<H',self.sources[character])[0])))):raise ValueError(f'Unverified on-foot sprite program: bank={character!r} actor={actor} target={target} animation={attack} damage={damage_type}.')
        if destination_path is not None and (not isinstance(destination_path,(tuple,list)) or not destination_path):raise ValueError('Invalid original battle destination binding.')
        if self.clock_path is None:raise ValueError('Basic attack playback requires the actor clock.')
        self.world.setdefault('_voices',dict(enabled=True,seen=0))
        actor,target=str(actor),str(target);bank=character if reaction or isinstance(character,str) else f'character.{character}'
        shared_target=self.actor_pool is not None and (not reaction or dynamic_target) and not opening
        action_key=(bank,actor,attack,damage_type,profile,tuple(destination_path or ()),dynamic_target,custom_program,grapple,combo,event_travel,ability)
        if shared_target and action_key in self.action_roots:return self.action_roots[action_key]
        if bank not in self.sources:
            if isinstance(character,str):raise ValueError('Battle sprite bank is not installed: '+character)
            # Each party member's basic attack programs are its own bundle: the battle sprite's file
            # number +15 in directory 2D (battleSpriteLoader.cpp), with its one sequence and sample bank.
            from .battle_assets import BattleAssetImporter
            raw=self.disc.file(self.disc.dirs[45]+BattleAssetImporter.PARTY_SPRITE_FILES[character]+15);resources=Rig.parts(raw)
            if len(resources)!=5 or resources[3][:4]!=b'seds' or resources[4][:4]!=b'wds ' or struct.unpack_from('<H',resources[0])[0]&63<7:raise ValueError('Unverified party attack program bundle.')
            self.sources[bank]=resources[0];self.sprites[bank]=CharacterAssetImporter(raw,motion_hz=60,view_axis='x')
        data=self.sources[bank];header=struct.unpack_from('<H',data,2+attack*2)[0]
        script_bank=bank
        if custom_program is not None:
            script_bank,header=custom_program
            if not reaction or not bank.startswith(('party.base.','enemy.')) or script_bank not in self.sources or not 0<=header<len(self.sources[script_bank])-4:raise ValueError('Invalid installed target drawing program.')
        identifier=f'battle.{"movement" if movement else "reaction" if reaction else "opening" if opening else "playback"}.{actor}.{"target" if shared_target else target}.{attack}.{damage_type}'
        if profile is not None:identifier+=f'.character.{profile}'
        if event_travel:identifier+='.event'
        if ability is not None:
            if reaction or movement or opening or isinstance(ability,bool) or not isinstance(ability,int) or not 0<=ability<0x8000:raise ValueError('Invalid prepared ability binding.')
            identifier+=f'.ability.{ability}'
        if custom_program is not None:identifier+=f'.script.{script_bank}.{header}'+('.grapple.'+'.'.join(map(str,grapple)) if grapple is not None else '')
        root=self.controller(identifier,script_bank,header,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(**(dict(drawing_bank=bank) if custom_program is not None else {}),pool_group='reaction.'+actor if reaction else 'opening.'+actor if opening else 'movement' if movement else 'attack',camera_mode='fit',damage_display_path=['battle','display','requested'],sound=dict(kind='sprite_sound') if reaction or isinstance(character,str) else dict(kind='character_sound',character=character),damage_type=damage_type,one_cycle=isinstance(character,str) and character.startswith('party.base.') and attack==17,recipient_iteration=shared_target and not reaction,looping_travel=movement and attack==2,**(dict(travel_arrival=8/64,count_cycles=True) if event_travel else {}),source_scale_path=self.geometry.get(actor,{}).get('source_scale_path'),voice_character=int(bank.rsplit('.',1)[1]) if isinstance(bank,str) and bank.startswith('party.base.') else None,**(dict(combo=False) if not reaction and not movement and not isinstance(character,(str,bool)) and character in range(11) else dict(combo=combo) if isinstance(combo,bool) else {}),context=dict(target=target,origin=actor),terrain_contact=True,**(dict(prepared_ability=ability) if ability is not None else {}),**(dict(target_slot_path=['battle','attack_origin_slot' if reaction else 'attack_drawing_target'],target_path=['battle','attack_origin_actor' if reaction else 'attack_target_actor'],target_extent_path=['battle','attack_origin_extent' if reaction else 'attack_target_extent'],target_height_path=['battle','attack_origin_height' if reaction else 'attack_target_height'],target_camera_path=['battle','attack_origin_camera_actors' if reaction else 'attack_camera_actors']) if shared_target else {})))
        if shared_target and not reaction:root['flow']['enter'].append(dict(op='copy',path=['battle','attack_drawing_target'],value_path=['battle','attack_initial_target']))
        source_scale_path=self.geometry.get(actor,{}).get('source_scale_path')
        if source_scale_path:
            root['flow']['enter'].append(dict(op='set',path=list(source_scale_path),value=8192))
            root['flow']['on_end'].append(dict(op='set',path=list(source_scale_path),value=8192))
        if not reaction and not movement and not opening:root['flow']['enter'].append(dict(op='set',path=['battle_effects','_voices','seen'],value=0))
        if reaction:
            group=['battle_effects','_pool','reaction.'+actor]
            self.world.setdefault('_pool',{}).setdefault('reaction.'+actor,{}).setdefault('generation',0)
            self.world[identifier]['reaction_generation']=0
            root['flow']['enter'].append(dict(op='copy',path=['battle_effects',identifier,'reaction_generation'],value_path=group+['generation']))
            root['flow']['sustain']=dict(path=['battle_effects',identifier,'reaction_generation'],value_path=group+['generation'])
        root['enter_commands'][:0]=[
            dict(type='actor.attach',args=dict(actor=root['actor'],target=actor,follow=False,inherit_heading=True)),
            dict(type='actor.physics',args=dict(actor=root['actor'],ground=True,collision=False)),
            dict(type='sprite.style',args=dict(actor=root['actor'],facing_from_actor=actor,**(dict(facing_from_heading=True) if movement and bank in self.directional_banks else {})),args_from=dict(transform_mirror=['battle_slots',actor,'source_mirror'])),
            dict(type='actor.visible',args=dict(actor=actor,visible=False)),
            # Keep the logical target at its live pose while the original
            # drawing is rendered by a pooled playback actor. Subsequent
            # attacks and hit attachments must not aim at the formation home.
            dict(type='actor.attach',args=dict(actor=actor,target=root['actor'],follow=True)),
        ]
        root['flow']['end_commands'][:0]=[
            dict(type='actor.attach',args=dict(actor=actor,target=root['actor'],follow=False)),
            dict(type='actor.detach',args=dict(actor=actor)),
            dict(type='actor.visible',args=dict(actor=actor,visible=not death)),
        ]+([] if death else [dict(type='actor.animation',args=dict(actor=actor,name='idle'))])
        if grapple is not None:
            parent_actor,target_anchor,subject_anchor=grapple
            root['enter_commands'].append(dict(type='actor.attach',args=dict(actor=root['actor'],target=parent_actor,axes=['x','y'],follow=True,target_drawing_anchor=target_anchor,subject_drawing_anchor=subject_anchor)))
        if destination_path is not None:
            root['enter_commands'].append(dict(type='actor.motion',args=dict(actor=root['actor'],capture_destination=True),args_from=dict(destination=list(destination_path))))
        if movement:
            root['enter_commands'].append(dict(type='actor.face_point',args=dict(actor=root['actor'],motion_destination=True)))
            # Approach completion snaps to mA0 (battleAnimationCallback_2);
            # return cleanup restores the formation (cancelJumpAnim).
            if not event_travel:root['flow']['end_commands'][:0]=[dict(type='actor.position',args=dict(actor=root['actor']),args_from=dict(position=list(destination_path))),dict(type='actor.ground',args=dict(actor=root['actor']))]
        self.roots.append(identifier)
        if shared_target:
            root['target_bound']=True
            self.action_roots[action_key]=root
        return root

    def controller(self,identifier,bank,header,parent,inherited,context,root_scale=None,task_owner=None):
        data=self.source(bank)
        flags,relative=struct.unpack_from('<2H',data,header)
        mode=((flags>>8)&7)+(8 if flags&0x4000 else 0)
        if mode==3 and parent is not None:mode=inherited.get('render_mode')
        camera_commands=None
        if mode in (10,11):
            from .battle_choreography import BattleChoreographyCompiler
            _,camera_commands=BattleChoreographyCompiler(None,animation=data).controller(header,linked_effects=True,damage_type=context.get('damage_type'),combo=context.get('combo'))
            self.dynamic_controllers.add(identifier)
        # Mode 14 is an ordinary sprite task: 80023468 (table 80018664) gives it the sprite task layout of
        # mode 0 on the creator's own bank, 80024730 (table 800186a4) runs no mode setup and 80025224
        # (table 8004fd40) installs mode 0's draw callback 80025258. Its one difference is in the frame
        # setter: 8001dc74 replaces the bank's texture origin with a strip from the rotating scratch
        # area at (0x300+cursor, 0x140+0x40*n) that 8001f530 allocates by the frame's byte 4, so the
        # child's frame pixels do not overwrite its creator's. Frames are decoded from the bundle's own
        # tile data here, so that upload address has no presentation consumer.
        if mode not in (0,4,5,9,10,11,14,15):raise ValueError(f'Untranslated battle effect render mode {mode}.')
        sprite_bank='solid' if mode==9 else None if mode==5 else context.get('drawing_bank',bank)
        if mode!=15:self.source(sprite_bank)
        prior_ordinals=self.pool_ordinals
        if self.actor_pool is not None:
            if parent is None:self.pool_ordinals={}
            ordinal=self.pool_ordinals.get(sprite_bank,0);self.pool_ordinals[sprite_bank]=ordinal+1
            key=(context.get('pool_group','main'),sprite_bank,mode==15,ordinal)
            actor=self.actor_pool.setdefault(key,str(1000+len(self.actor_pool)))
        elif self.exclusive is not None:
            scope,group=self.exclusive;ordinals=self._exclusive_ordinals.setdefault((scope,group),{})
            slot=(sprite_bank,mode==15);ordinal=ordinals.get(slot,0);ordinals[slot]=ordinal+1
            actor=self._exclusive_actors.get((scope,slot,ordinal))
            if actor is None:actor=self._exclusive_actors[(scope,slot,ordinal)]=str(self.next_actor);self.next_actor+=1
        else:actor=str(self.next_actor)
        if self.actor_pool is not None or self.exclusive is None:self.next_actor+=1
        origin=context.get('context',{}).get('origin')
        owner=self.owner_by_actor[parent] if parent is not None else task_owner or ('actor.'+str(origin) if origin is not None else 'root.'+identifier)
        self.owner_by_actor[actor]=owner;self.owner_by_identifier[identifier]=owner
        self.world.setdefault('_owners',{}).setdefault(owner,dict(generation=0))
        generation=['battle_effects','_owners',owner,'generation']
        if not any(item['id']==int(actor) for item in self.actors):
            self.actors.append(dict(id=int(actor),model=-1,sprite=mode!=15,position=[0,0,0],**({} if mode==15 else dict(effect_asset='battle-effect.'+self.asset_namespace+str(sprite_bank)))))
        own=['battle_effects',identifier]
        self.world[identifier]=dict(requested=0,running=0,completed=0,position=dict(x=0,y=0,z=0),heading=0.0,pitch=0.0,radius=0.0,random=0,rotation=dict(x=0,y=0,z=0),scratch=0,move_speed=0,move_operand=0,motion_speed=0.0)
        if mode in (10,11):self.world[identifier]['camera_ratio']=0;self.world[identifier]['camera_climb']=dict(x=0.0,y=0.0,z=0.0)
        flow=dict(id=identifier,auto_start=True,repeatable=True,journal_transitions=False,cancel_wait_on_end=True,entry='0',when=dict(path=own+['requested'],op='gt',value_path=own+['completed']),enter=[dict(op='copy',path=own+['running'],value_path=own+['requested']),dict(op='add',path=['presentation','effects_active'],value=1)],on_end=[dict(op='copy',path=own+['completed'],value_path=own+['running']),dict(op='add',path=['presentation','effects_active'],value=-1)],end_commands=[dict(type='actor.retire',args=dict(actor=actor)),dict(type='actor.detach',args=dict(actor=actor))],nodes={})
        if self.actor_pool is not None:
            group=context.get('pool_group','main');pool=['battle_effects','_pool',group]
            self.world.setdefault('_pool',{}).setdefault(group,dict(owner='',active=0))
            flow['enter'].append(dict(op='add',path=pool+['active'],value=1))
            flow['on_end'].append(dict(op='add',path=pool+['active'],value=-1))
            if parent is None:
                flow['when']={'all':[flow['when'],dict(path=pool+['owner'],value='')]}
                flow['enter'].insert(0,dict(op='set',path=pool+['owner'],value=identifier))
                self.catalog.append(dict(id=identifier+'.pool_release',auto_start=True,repeatable=True,journal_transitions=False,when={'all':[dict(path=pool+['owner'],value=identifier),dict(path=pool+['active'],value=0)]},entry='end',nodes={'end':dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=pool+['owner'],value='')],end='complete')])}))
        if parent is not None or task_owner is not None:
            self.world[identifier].update(generation=0,protected=False)
            flow['enter'][1:1]=[dict(op='copy',path=own+['generation'],value_path=generation),dict(op='set',path=own+['protected'],value=False)]
            flow['sustain']={'any':[dict(path=own+['protected'],value=True),dict(path=own+['generation'],value_path=generation)]}
        if parent is None or not flags&0x800:flow['enter'].insert(1,dict(op='set',path=own+['move_speed'],value=0))
        self.catalog.append(flow)
        enter_commands=[dict(type='actor.visible',args=dict(actor=actor,visible=mode not in (9,10,11,15))),dict(type='actor.motion_reset',args=dict(actor=actor))]
        if mode==9:enter_commands.append(dict(type='sprite.style',args=dict(actor=actor,scale=3)))
        if parent is not None:
            enter_commands.append(dict(type='actor.attach',args=dict(actor=actor,target=parent,offset=[0,0,0],follow=False,inherit_heading=True)))
            if flags&0x800:enter_commands.append(dict(type='actor.motion',args=dict(actor=actor,velocity_from_actor=parent,integration='explicit')))
            enter_commands.append(dict(type='sprite.style',args=dict(actor=actor,facing_from_actor=parent,**(dict(angle_from_actor=parent) if mode!=9 and flags&0x1000 else dict(angle=0,angle_x=0,angle_y=0)))))
        else:enter_commands.append(dict(type='sprite.style',args=dict(actor=actor,angle=0,angle_x=0,angle_y=0)))
        state=dict(inherited)
        if inherited.get('dynamic_color'):raise ValueError('Untranslated inherited runtime battle sprite color.')
        state['color']=list(inherited['color'])
        state['velocity']=list(inherited['velocity'])
        state['opacity']=1.0
        state.pop('data_window',None)
        # Object flag 0x01000000 belongs to one source object, not its children.
        state.pop('camera_space',None);state.pop('camera_point',None)
        state['external_values']={}
        state.pop('depth_order_requested',None)
        # A child runs the default update callback (80023804), not its creator's polar placement.
        state.pop('polar',None)
        # A child's +3c keeps only bits 3 and 4 of its creator's (80023cb4..80023ce0), never C3 35's bit. A root draws
        # on the party sprite object, whose bit an earlier drawing may have left set (only C3 36 clears it): unknown
        # (None) when its bank can set it at all.
        state['subgroup_depth']=None if parent is None and task_owner is None and self.subgroup_order_possible(bank) else False
        state['render_mode']=mode
        # A child copies its creator's current frame set (+44, 80023e74), but render modes 5 (the common atlas) and
        # 9 (solid fill) never draw from it; their drawing bank, which their own children inherit, is not the party's.
        if mode in (5,9):state.pop('primary_frames',None)
        enter_commands.append(dict(type='sprite.style',args=dict(actor=actor,blend='mix',tint_bypass=False,world_space=False,scale_before_rotation=False,repeat_x=1,strip_speed=0,motion_line_seconds=0,render_priority=0,pivot=[0,0],color=[value/(255 if mode==9 or state.get('motion_line') else 128) for value in state['color']]+[1.0])))
        if mode!=9 and not flags&0x2000:state['scale']=2.0
        if root_scale is not None:state['scale']=root_scale
        state['axes_scale']=list(inherited.get('axes_scale',[state['scale']]*3)) if flags&0x2000 and parent is not None else [state['scale']]*3
        if None in state['axes_scale']:raise ValueError('A child inheriting a live battle sprite scale needs live conversion.')
        gravity=(flags>>2)&63
        if gravity&32:gravity-=64
        state['gravity']=-gravity*2048/(65536*64)*3600
        if mode!=9:enter_commands.append(dict(type='sprite.style',args=dict(actor=actor,**(dict(scale_from_actor=parent) if parent is not None and flags&0x2000 else dict(scale=state['scale'])))))
        if state['gravity']:enter_commands.append(dict(type='actor.motion',args=dict(actor=actor,acceleration=[0,state['gravity'],0],integration='explicit')))
        if mode==15:
            for command in enter_commands:
                if command['type']=='sprite.style':command['type']='model.style'
        nodes=flow['nodes']
        step=0
        def emit(commands=None,effects=None,ticks=None,ticks_from=None,barrier=None):
            nonlocal step
            key=str(step)
            # 800b5cc0 places a polar object every frame: every register it reads must be known when a frame ends.
            if (ticks or ticks_from) and state.get('polar') and not all(state['polar'].values()):raise ValueError('A polar placement reaches a frame with an unconverted register.')
            if mode==15:
                for command in commands or []:
                    if command['type']=='sprite.style' and command.get('args',{}).get('actor')==actor:command['type']='model.style'
            if camera_commands is not None and any(command['type'] in ('actor.attach','actor.position') and command.get('args',{}).get('actor')==actor for command in commands or []):
                commands=list(commands)+[dict(type='camera.snap',args=dict(component='eye' if mode==10 else 'target',destination_actor=actor))]
            edge=dict(automatic=True,commands=commands or [],effects=effects or [],to=str(step+1))
            if parent is None and context.get('source_scale_path'):
                for command in commands or []:
                    if command['type']=='sprite.style' and 'scale' in command.get('args',{}):edge['effects'].append(dict(op='set',path=list(context['source_scale_path']),value=int(round(command['args']['scale']*4096))))

            if ticks is not None or ticks_from is not None or barrier is not None:
                if barrier is not None:edge['commands'].append(dict(barrier,**{'await':True}))
                elif ticks_from is not None:
                    if self.clock_path is None:raise ValueError('Dynamic battle sprite timing requires the actor clock.')
                    self.dynamic_controllers.add(identifier)
                    duration=own+['wait_duration'];self.world[identifier]['wait_duration']=0
                    edge['effects'].append(dict(op='copy',path=duration,value_path=ticks_from,offset=2))
                    edge['commands'].append(dict(type='wait',args={},args_from=dict(ticks=duration),**{'await':True}))
                else:edge['commands'].append(dict(type='wait',args=dict(ticks=max(1,ticks)),**{'await':True}))
                edge['to']=key+'.waiting'
                nodes[edge['to']]=dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',identifier]),effects=[],to=str(step+1))])
            nodes[key]=dict(transitions=[edge])
            step+=1
        emit(ticks=1)
        pc=header+2+relative
        stack=[]
        polls={};pc_frames={};pc_visits={}
        calls=[]
        stack_pointer=16
        stack_values=[None]*16;call_slots=set()
        stack_maximum=[None]*16
        frame=0;table_index=63;frame_views=None
        composed=False  # whether this task has composed a drawing yet
        frame_flip_x=False;frame_flip_y=False
        blend='mix'
        pc_nodes={};approach=None
        camera_cursor=0
        for instruction in range(4096):
            if camera_commands is not None:
                if camera_cursor>=len(camera_commands):break
                command=camera_commands[camera_cursor];camera_cursor+=1
                if command['type']=='compiler.camera_instruction':pc=command['args']['pc']
                elif command['type']=='compiler.camera_velocity':
                    # The live component plus velocity*ticks (source y points down), reached at the same constant rate.
                    velocity,ticks,component=command['args']['velocity'],command['args']['ticks'],command['args']['component']
                    live=['presentation','camera',component,'current'];goal=own+['camera_climb']
                    emit(effects=[dict(op='copy',path=goal+[axis],value_path=live+[axis]) for axis in 'xyz']+[dict(op='add',path=goal+['y'],value=-velocity*ticks/512)])
                    emit(barrier=dict(type='camera.motion',args=dict(component=component,speed=abs(velocity)*60/512,max_ticks=ticks),args_from=dict(destination=goal),**{'await':True}))
                    continue
                else:
                    if 'destination_actor_role' in command.get('args',{}):
                        # BC C0/C1 goal: the action's target or origin core, as the sprite form of BC resolves it.
                        args=dict(command['args']);role=args.pop('destination_actor_role');command=dict(command,args=args)
                        path=context.get('target_path') if role=='target' else None
                        if path:command['args_from']=dict(destination_actor=list(path))
                        else:args['destination_actor']=str(context['context'][role])
                    if command.get('await'):emit(barrier=command)
                    else:emit([command])
                    continue
            if not 0<=pc<len(data):raise ValueError('Battle effect controller exceeds its bundle.')
            op=data[pc]
            start=pc
            pc_nodes.setdefault(start,str(step))
            pc_frames.setdefault(start,(len(calls),stack_pointer,len(stack)));pc_visits[start]=pc_visits.get(start,0)+1
            pc+=1
            if camera_commands is not None and op in (0x99,0x9a,0x9b,0x9c,0xcd,0xce,0xe7):
                if mode!=10:raise ValueError('Radial target-camera controllers require their original origin policy.')
                live=['presentation','camera','live']
                if op==0x9b:emit(effects=[dict(op='copy',path=own+['camera_ratio'],value_path=live+['ratio'])])
                elif op==0x99:emit(effects=[dict(op='copy',path=own+['rotation',axis],value_path=live+['rotation',axis]) for axis in 'xyz'])
                elif op==0xe7:
                    value=struct.unpack_from('<h',data,pc)[0]
                    emit(effects=[dict(op='math',path=own+['camera_ratio'],operator='add',value=value*2,bits=16,signed=True)])
                elif op in (0xcd,0xce):
                    # Kernel cd (8001ff0c) adds to rotation x and ce (8001ffc0) to rotation y, 8 units per step.
                    packed=struct.unpack_from('<H',data,pc)[0]
                    if packed&0x1e00:raise ValueError('Radial camera rotation needs a relative whole-root turn.')
                    value=packed&511;value=value-512 if value&256 else value
                    emit(effects=[dict(op='add',path=own+['rotation','x' if op==0xcd else 'y'],value=value*math.tau/512)])
                else:
                    updates=[dict(op='copy',path=own+['radius'],value_path=live+['distance'])]
                    if op==0x9c:updates=[dict(op='copy',path=own+['radius'],value_path=live+['projection']),dict(op='math',path=own+['radius'],operator='mul',value=4096,bits=32,signed=True),dict(op='math',path=own+['radius'],operator='div',value_path=own+['camera_ratio'],bits=32,signed=True)]
                    emit([dict(type='camera.radial',args={},args_from=dict(rotation=live+['rotation'] if op==0x9c else own+['rotation'],distance=own+['radius']))],updates)
                continue
            if camera_commands is not None and op==0x98:
                if parent is not None:
                    key=str(step);emit();nodes[key]['transitions'][0]['when']=dict(path=context['parent_completed'],value_path=context['parent_requested'])
                continue
            sound_operand=None
            sound_primary=False
            if op in (0xc8,0xe8) and data[pc] == (0xb9 if op==0xc8 else 0x4f):
                sound_primary=op==0xe8
                selector=data[pc+1]
                address=state.get('data_window',-len(data)-128)+(selector&127)
                if not selector&128 or not 0<=address<len(data):raise ValueError('Untranslated indexed battle sprite sound local.')
                sound_operand=state['external_values'].get(address,data[address])
                if address not in state['external_values']:
                    # A byte any drawing of this bank stores to persists in the bundle (the data window is the bank's
                    # own bytes), so the read selects the sound by the live byte: resolve_live_sounds lists every
                    # value the compiled drawings store there, after all of them are compiled.
                    identity=(bank,address)
                    if identity not in self.shared_locals:
                        values=self.world.setdefault('_shared',dict(bytes=[]))['bytes'];self.shared_locals[identity]=len(values);values.append(data[address])
                    # The placeholder keeps the drawing-run merge from folding this node into a clip.
                    key=str(step);emit([dict(type='compiler.live_sound')])
                    self.live_sounds.append(dict(identity=identity,initial=data[address],node=nodes[key],identifier=identifier,primary=sound_primary,sound=dict(context.get('sound',{})),owner=identifier))
                    pc+=2;continue
                pc+=2;op=0xb9
            if op==0x82 and context.get('looping_travel'):
                if approach is not None or calls or stack_pointer!=16:raise ValueError('Unbalanced looping travel program.')
                # Restart the original walk cycle as native drawing/motion
                # nodes. The external travel callback ends it on horizontal
                # overshoot, independently of the drawing-cycle boundary.
                key=str(step);emit();nodes[key]['transitions'][0]['to']=pc_nodes[header+2+relative]
                if context.get('count_cycles'):
                    # 82 (800c1e5c) calls the drawing's cycle callback (+0x68) before it restarts the walk; an
                    # event's callback (801e93e8) releases the routine that started it at the first one.
                    self.world[identifier]['cycles']=0;flow['enter'].append(dict(op='set',path=own+['cycles'],value=0))
                    nodes[key]['transitions'][0]['effects'].append(dict(op='add',path=own+['cycles'],value=1))
                approach=dict(callback=None,first=0,monitor=identifier+'.approach',radius=context.get('travel_arrival',0),spatial='travel_arrival' in context,watched=list(nodes),entry=str(step),index=1)
                self.interruptions[identifier]=[approach]
                flow['enter'].append(dict(op='set',path=own+['approach_watch'],value=1))
                break
            if op==0x82 and context.get('one_cycle'):break
            if op==0xd4:
                # Retail 800c1d4c adds its signed word to the program pointer
                # exactly as E1 does (800c1f08), then calls the drawing's cycle
                # callback (+0x68): the one 82 (800c1e5c) calls before it
                # restarts the animation. Item preparation (animation 17)
                # closes with 82 for most party sprites; Bart's (3) and party
                # sprite 10's close with `d4 fd ff`, which repeats their last
                # call instead of the whole animation. A one-cycle program
                # ends at that callback either way.
                if pc+2>len(data):raise ValueError('Truncated battle sprite cycle branch.')
                destination=start+struct.unpack_from('<h',data,pc)[0]
                if not context.get('one_cycle') or calls or approach is not None or destination>=start or destination not in pc_nodes:raise ValueError(f'Untranslated battle sprite cycle branch at {start:#x}: owner={identifier}.')
                break
            if op in (0x8e,0x8f,0x80,0x81):
                if approach is not None and 'entry' not in approach:
                    nodes[str(step)]=dict(transitions=[dict(automatic=True,end='complete')]);step+=1
                    approach['watched']=[key for key in nodes if int(key.split('.')[0])>=approach['first']]
                    approach['entry']=str(step);pc=approach['callback'];continue
                break
            if op<0x80 or op==0xbe:
                if op==0xbe:
                    packed=struct.unpack_from('<H',data,pc)[0];pc+=2
                    frame_views=None
                    frame=packed&511
                    if packed&0x8000 and frame:
                        if state.get('primary_frames'):raise ValueError('Untranslated primary-set battle frame alias.')
                        aliases=self.sprites[sprite_bank].frame_aliases
                        if frame>len(aliases):raise ValueError('Mapped battle frame exceeds its original table.')
                        frame=aliases[frame-1]
                    frame_flip_x=bool(packed&0x200);frame_flip_y=bool(packed&0x400)
                    delay=((packed>>11)&15)+1
                else:
                    if op<0x10:frame=0 if mode==9 else frame+1
                    elif op<0x20:
                        direction_mode=flags&3
                        if direction_mode==3 or mode==9:raise ValueError('Untranslated battle sprite view-table mode.')
                        table_index=(table_index+1)&63;frame_views=[]
                        for direction in range(5):
                            view=direction if direction_mode==2 else direction//2 if direction_mode==1 else 0
                            pointer=header+4+view*2
                            table=pointer+struct.unpack_from('<H',data,pointer)[0]
                            packed_frame=struct.unpack_from('<H',data,table+table_index*2)[0]
                            frame_views.append(dict(frame=packed_frame&511,ticks=1,flip_x=bool(packed_frame&0x200),flip_y=frame_flip_y))
                        self.directional_banks.add(sprite_bank)
                        frame=frame_views[0]['frame']
                    elif op<0x30:frame=0 if mode==9 else frame-1
                    if frame_views is not None and (op<0x10 or 0x20<=op<0x30):
                        for sample in frame_views:sample['frame']+=1 if op<0x10 else -1
                        frame=frame_views[0]['frame']
                    delay=(op&15)+1 if op<0x40 else 1
                if state.get('depth_order_requested') and (frame or frame_views is not None):raise ValueError('A visible battle effect requires its source depth-order policy.')
                commands=[]
                if mode==9 or state.get('motion_line'):commands.append(dict(type='actor.visible',args=dict(actor=actor,visible=frame==0)))
                elif mode==15:pass # Model tasks have no sprite drawing transfer.
                elif frame_views is not None:
                    for sample in frame_views:
                        if not 0<=sample['frame']<=(self.primary_frame_count(sprite_bank) if state.get('primary_frames') else self.sprites[sprite_bank].frame_count):sample['frame']=0
                    drawn=[dict(sample,frame=self.primary_frame(sprite_bank,sample['frame'])) for sample in frame_views] if state.get('primary_frames') else frame_views
                    if state['subgroup_depth'] is not False:drawn=[dict(sample,frame=self.layered_frame(sprite_bank,sample['frame'])) for sample in drawn]
                    for sample in drawn:self.sprites[sprite_bank].frame(sample['frame'])
                    name=f'frame.views{flags&3}.'+'.'.join(str(sample['frame'])+('f' if sample['flip_x'] else '')+('v' if sample['flip_y'] else '') for sample in drawn)
                    self.frame_styles.setdefault(sprite_bank,{})[name]=[dict(sample) for sample in drawn]
                    self.frame_view_counts.setdefault(sprite_bank,{})[name]={0:2,1:4,2:8}[flags&3]
                    commands.append(dict(type='actor.animation',args=dict(actor=actor,name=name)));composed=True
                elif (op<0x40 or op==0xbe) and hasattr(self.sprites[sprite_bank],'frame_count') and frame&0xffff>(self.primary_frame_count(sprite_bank) if state.get('primary_frames') else self.sprites[sprite_bank].frame_count):
                    # The battle sprite VM steps the entity's u16 frame through 8001d2b0 without a bound
                    # (800c122c / 800c128c) and BE stores it as given; the composers build nothing past the
                    # current set (8001db50..8001db68, uploads 8001f91c..8001f928), so the last composed picture
                    # stays: no drawing change. A new child task has composed none and draws nothing; its pooled
                    # actor's earlier drawing must not show (Emeralda's Deathblow row 0 spawns a child after op 90
                    # put the set on the 99-frame primary bundle, whose BE asks for frame 201).
                    frame&=0xffff
                    if parent is not None and not composed:
                        self.sprites[sprite_bank].frame(0);commands.append(dict(type='actor.animation',args=dict(actor=actor,name='frame.0')))
                elif frame or op==0xbe:
                    drawn=self.primary_frame(sprite_bank,frame) if state.get('primary_frames') else frame
                    if state['subgroup_depth'] is not False:drawn=self.layered_frame(sprite_bank,drawn)
                    self.sprites[sprite_bank].frame(drawn)
                    name=f'frame.{drawn}'
                    if frame_flip_x or frame_flip_y:
                        name+=f'.flip{int(frame_flip_x)+2*int(frame_flip_y)}'
                        self.frame_styles.setdefault(sprite_bank,{})[name]=dict(frame=drawn,ticks=1,flip_x=frame_flip_x,flip_y=frame_flip_y)
                    commands.append(dict(type='actor.animation',args=dict(actor=actor,name=name)));composed=True
                emit(commands,ticks=delay)
            elif op in (0xe0,0xbd):
                if op==0xbd:
                    # BD selects the common sprite bundle, whereas E0's
                    # relative child header stays in its caller's bank.
                    animation=data[pc];pc+=1;child_bank=None
                    common=self.source(child_bank)
                    count=struct.unpack_from('<H',common)[0]&63
                    if animation>=count:raise ValueError('Missing common battle sprite child animation.')
                    child_header=struct.unpack_from('<H',common,2+animation*2)[0]
                else:
                    child_bank=bank
                    child_header=pc+struct.unpack_from('<h',data,pc)[0];pc+=2
                # Child code can remain in an auxiliary bank while its source
                # drawing pointer follows the parent (including mode5's atlas).
                child_context=dict(context,drawing_bank=sprite_bank)
                child_context.update(parent_completed=own+['completed'],parent_requested=own+['requested'])
                child_identifier=identifier+'.child.'+str(step);child_path=['battle_effects',child_identifier]
                captured=[]
                if context.get('target_slot_path'):
                    captured=[dict(op='copy',path=child_path+['target_slot'],value_path=list(context['target_slot_path']))]
                    child_context.update(target_slot_path=child_path+['target_slot'],target_path=child_path+['target_actor'],target_extent_path=child_path+['target_extent'],target_height_path=child_path+['target_height'],target_camera_path=child_path+['target_camera'])
                child=self.controller(child_identifier,child_bank,child_header,actor,state,child_context)
                if captured:
                    self.world[child_identifier]['target_slot']=0
                    self.dynamic_controllers.add(child_identifier)
                child['flow']['enter_commands']=child['enter_commands']
                emit(effects=captured+([dict(op='set',path=child['request'][:-1]+['parent_actor'],value=actor)] if self.actor_pool is not None else [])+[dict(op='copy',path=child['request'][:-1]+['move_speed'],value_path=own+['move_speed']),dict(op='add',path=child['request'],value=1)])
            elif op==0xf3 and mode==15:
                if pc+3>len(data):raise ValueError('Truncated battle model binding.')
                offset=int.from_bytes(data[pc:pc+3],'little',signed=True);target=pc+offset;pc+=3
                if offset==0:
                    emit([dict(type='actor.visible',args=dict(actor=actor,visible=False))]);continue
                if not 0<=target<len(data):raise ValueError('Battle model binding exceeds its bundle.')
                key=(bank,target)
                if key not in self.model_offsets:
                    if bank not in self.model_contexts:raise ValueError(f'Untranslated battle model task (F3) in bank {bank}, which has no model texture context.')
                    self.model_offsets[key]=len(self.models)
                    geometry=self.model_contexts[bank].tmd_model(data[target:],vertex_scale=1/64)
                    for block in geometry['blocks']:
                        for group in block['groups']:
                            texture=group['texture']
                            if not texture:continue
                            name=f'battle-model.{bank}.{texture}'
                            self.model_textures[name]=(bank,texture);group['texture']=name
                    self.models.append(geometry)
                index=self.model_offsets[key]
                placement=next(item for item in self.actors if item['id']==int(actor))
                if placement['model'] not in (-1,index):raise ValueError('A battle model swap requires prepared geometry banks.')
                placement['model']=index
                emit([dict(type='actor.visible',args=dict(actor=actor,visible=True))])
            elif op==0xb3:
                table_index=data[pc]&63;pc+=1
            elif op==0xb4:
                if stack_pointer==0:raise ValueError('Battle sprite loop stack overflow.')
                stack_pointer-=1;stack_values[stack_pointer]=dict(value=data[pc])
                stack_maximum[stack_pointer]=data[pc]
                stack.append((stack_pointer,data[pc]));pc+=1
                color_pc=pc+2 if pc+2<len(data) and data[pc]==0xa8 else pc
                turn_after=color_pc+5<len(data) and data[color_pc+4]==0xa8
                wait_pc=color_pc+(6 if turn_after else 4)
                if not (color_pc!=pc and turn_after) and wait_pc+4<=len(data) and data[color_pc]==0xf2 and 0x30<=data[wait_pc]<0x40 and data[wait_pc+1]==0xe4 and wait_pc+1+struct.unpack_from('<h',data,wait_pc+2)[0]==pc:
                    # The counted body changes only drawing tint (and an
                    # optional fixed heading). Its source steps belong on the
                    # shared animation clock, including random initial colours.
                    count=data[pc-1]+1;hold=(data[wait_pc]&15)+1
                    delta=[value-256 if value&128 else value for value in data[color_pc+1:color_pc+4]]
                    angle=struct.unpack_from('<b',data,pc+1 if color_pc!=pc else color_pc+5)[0]*math.tau/256 if color_pc!=pc or turn_after else None
                    samples=[dict(sample,ticks=count*hold) for sample in frame_views] if frame_views is not None else [dict(frame=0 if mode==9 else frame,ticks=count*hold,flip_x=frame_flip_x,flip_y=frame_flip_y)]
                    if state.get('primary_frames'):samples=[dict(sample,frame=self.primary_frame(sprite_bank,sample['frame'])) for sample in samples]
                    if state['subgroup_depth'] is not False:samples=[dict(sample,frame=self.layered_frame(sprite_bank,sample['frame'])) for sample in samples]
                    events=[];denominator=255 if mode==9 or state.get('motion_line') else 128
                    for index in range(count):
                        tick=index*hold
                        if angle is not None and not turn_after:events.append(dict(tick=tick,type='command',command=dict(type='actor.turn',args=dict(radians=angle))))
                        events.append(dict(tick=tick,type='command',command=dict(type='sprite.style',args=dict(color_delta=[value/denominator for value in delta],color_bounds=[0,255/denominator]))))
                        if turn_after:events.append(dict(tick=tick,type='command',command=dict(type='actor.turn',args=dict(radians=angle))))
                        if mode==9:events.append(dict(tick=tick,type='command',command=dict(type='actor.visible',args=dict(visible=frame==0))))
                    for sample in samples:
                        self.sprites[sprite_bank].frame(sample['frame']);sample['events']=events
                    name='fade.'+hashlib.sha256(json.dumps(samples,sort_keys=True,separators=(',',':')).encode()).hexdigest()[:20]
                    self.frame_styles.setdefault(sprite_bank,{})[name]=samples if frame_views is not None else samples[0]
                    if frame_views is not None:self.frame_view_counts.setdefault(sprite_bank,{})[name]={0:2,1:4,2:8}[flags&3]
                    emit([dict(type='actor.animation',args=dict(actor=actor,name=name))],ticks=count*hold);composed=True
                    # A cancelled clip must not run later visibility/style cues.
                    reset=dict(type='actor.animation',args=dict(actor=actor,name='idle'))
                    if reset not in flow['end_commands']:flow['end_commands'].append(reset)
                    if state.get('dynamic_color'):
                        paths=[own+['color_bytes',str(index)] for index in range(3)]
                        effects=[dict(op='math',path=path,operator='add',value=value*count,minimum=0,maximum=255,bits=8,signed=False) for path,value in zip(paths,delta) if value]
                        effects.extend(dict(op='copy',path=own+['display_color',str(index)],value_path=path,scale=1/denominator) for index,path in enumerate(paths))
                        emit(effects=effects)
                    else:state['color']=[max(0,min(255,value+change*count)) for value,change in zip(state['color'],delta)]
                    stack.pop();stack_pointer+=1;pc=wait_pc+4
                    continue
            elif op in (0xe1,0xe2):
                if op==0xe2:
                    if len(calls)>=32:raise ValueError('Battle sprite call stack overflow.')
                    # The retail interpreter pushes a three-byte return
                    # address, not one abstract stack element as in Noah.
                    if stack_pointer<3:raise ValueError('Battle sprite call stack overflow.')
                    calls.append((pc+2,stack_pointer))
                    stack_pointer-=3
                    stack_values[stack_pointer:stack_pointer+3]=[None]*3
                    call_slots.update(range(stack_pointer,stack_pointer+3))
                    stack_maximum[stack_pointer:stack_pointer+3]=[None]*3
                destination=start+struct.unpack_from('<h',data,pc)[0]
                if op==0xe1 and start in polls and polls[start]['target']==destination:
                    # The E1 that closes an FA polling loop (below): back to the loop head; the test now knows its exit.
                    poll=polls.pop(start)
                    if poll['frames']!=(len(calls),stack_pointer,len(stack)):raise ValueError('Unbalanced shared sprite polling loop body.')
                    if not any(name.endswith('.waiting') and int(name.split('.')[0])>=int(poll['head']) for name in nodes):raise ValueError('A shared sprite polling loop body never yields.')
                    key=str(step);emit();nodes[key]['transitions'][0]['to']=poll['head']
                    nodes[poll['key']]['transitions']=[dict(automatic=True,when=dict(path=poll['path'],op='ne',value=0),to=str(step)),dict(automatic=True,to=poll['body'])]
                    pc=start+3;continue
                if op==0xe1 and approach is not None and 'entry' not in approach and destination in pc_nodes:
                    # Retail jumps to the callback inside the same task, so a loop armed inside a subroutine keeps
                    # that frame: the callback later returns (85) to the caller, as it does here. The loop must be
                    # balanced: the same frames and locals as when FB armed the callback.
                    if approach.get('frames')!=(len(calls),stack_pointer):raise ValueError('Untranslated approach callback inside a sprite call.')
                    key=str(step);emit();nodes[key]['transitions'][0]['to']=pc_nodes[destination]
                    approach['watched']=[key for key in nodes if int(key.split('.')[0])>=approach['first']]
                    approach['entry']=str(step);pc=approach['callback']
                else:pc=destination
            elif op==0x85:
                if not calls:raise ValueError('Battle sprite return stack underflow.')
                pc,caller_pointer=calls.pop()
                if stack_pointer!=caller_pointer-3:raise ValueError('Unbalanced battle sprite subroutine locals.')
                stack_pointer=caller_pointer
            elif op==0xfb:
                # FB stores a new callback and radius in the object (replacing a spent one). A callback that
                # is taken clears the watch, so an FB inside it starts the next, independent approach.
                if self.clock_path is None or approach is not None and 'entry' not in approach:raise ValueError('Untranslated nested battle approach callback.')
                callback=start+struct.unpack_from('<h',data,pc)[0];radius=data[pc+2]*2/64;pc+=3
                if not 0<=callback<len(data):raise ValueError('Battle approach callback exceeds its bundle.')
                index=len(self.interruptions.get(identifier,[]))+1
                monitor=identifier+'.approach'+('' if index==1 else f'.{index}')
                emit(effects=[dict(op='set',path=own+['approach_watch'],value=index),dict(op='set',path=own+['approach_interrupt'],value=0)])
                approach=dict(callback=callback,first=step,monitor=monitor,radius=radius,index=index,frames=(len(calls),stack_pointer));self.interruptions.setdefault(identifier,[]).append(approach)
            elif op==0xf8:
                damage=context.get('damage_type');kind=data[pc+2]&127
                if kind==7:
                    if not context.get('recipient_iteration') or data[pc+2]&128:raise RecipientLoopError('A drawing recipient loop needs its actual action mask.')
                    destination=start+struct.unpack_from('<h',data,pc)[0];pc+=3
                    if destination not in pc_nodes:raise ValueError('Unconverted forward drawing recipient loop.')
                    key=str(step);emit()
                    nodes[key]['transitions']=[dict(automatic=True,when=dict(path=['battle','attack_next_target'],op='gte',value=0),effects=[dict(op='copy',path=['battle','attack_drawing_target'],value_path=['battle','attack_next_target'])],to=pc_nodes[destination]),dict(automatic=True,effects=[dict(op='copy',path=['battle','attack_drawing_target'],value_path=['battle','attack_initial_target'])],to=str(step))]
                    self.dynamic_controllers.add(identifier)
                    continue
                if kind==8:
                    # Retail 800c199c: kind 8 tests 800c4928, which only the Combo handler 8008c4a8 sets (8008c570) and
                    # the end of the command phase clears (80080ac0). A drawing played outside Combo sees it clear.
                    if not isinstance(context.get('combo'),bool):raise ValueError('A Combo drawing branch needs its known Combo state.')
                    selected=context['combo']
                    if data[pc+2]&128:selected=not selected
                    pc=start+struct.unpack_from('<h',data,pc)[0] if selected else pc+3
                    continue
                # Retail 800c19c8..800c1a20 (table 80070e04): kinds 0..3, 5 and 6 test the result byte for equality.
                if not isinstance(damage,int) or kind not in (0,1,2,3,4,5,6):raise ValueError(f'Untranslated battle sprite result branch: controller={identifier} bank={bank} pc={start:#x} kind={kind} damage={damage}.')
                # Retail800c19f4 groups damage kinds4 and7 in the same branch.
                # The source's high bit inverts the selected predicate.
                selected=damage in (4,7) if kind==4 else damage==kind
                if data[pc+2]&128:selected=not selected
                pc=start+struct.unpack_from('<h',data,pc)[0] if selected else pc+3
            elif op==0xe4:
                if not stack:raise ValueError('Battle effect loop stack underflow.')
                address,remaining=stack.pop()
                if isinstance(remaining,dict):
                    # A counter pushed from a local (indexed B4). The body is unrolled up to the local's
                    # largest value; each E4 (kernel 80021c20..: decrement, branch while nonzero) leaves the
                    # loop when the live counter is zero.
                    if stack_pointer!=address:raise ValueError('Unbalanced dynamic battle sprite loop.')
                    counter=stack_values[address]['value_path']
                    if remaining['bound']:
                        key=str(step);emit()
                        leave=dict(automatic=True,when=dict(path=counter,value=0),to=None);remaining['exits'].append(leave)
                        nodes[key]['transitions']=[leave,dict(automatic=True,effects=[dict(op='math',path=counter,operator='add',value=-1,bits=8,signed=False)],to=str(step))]
                        stack.append((address,dict(remaining,bound=remaining['bound']-1)));pc=start+struct.unpack_from('<h',data,pc)[0]
                        continue
                    stack_pointer+=1;pc+=2
                    # Every exit joins the code after the loop with a different static state, so that code
                    # must be the program's end.
                    if data[pc]!=0x8e or approach is not None and 'entry' not in approach:raise ValueError('Untranslated code after a dynamic battle sprite loop.')
                    for leave in remaining['exits']:leave['to']=str(step)
                    continue
                if stack_pointer!=address or stack_values[address]!=dict(value=remaining):raise ValueError('Dynamic battle sprite loop counter requires native branching.')
                stack_pointer+=1
                offset=struct.unpack_from('<h',data,pc)[0]
                if remaining:
                    stack_pointer-=1;stack_values[stack_pointer]=dict(value=remaining-1)
                    stack_maximum[stack_pointer]=remaining-1
                    stack.append((stack_pointer,remaining-1));pc=start+offset
                else:pc+=2
            elif op==0xa7:
                delay=data[pc];pc+=1
                if delay&128:
                    if self.clock_path is None:raise ValueError('Untranslated battle effect global cadence.')
                    emit([dict(type='presentation.pause',args=dict(domain='actors',ticks=(delay&127)+1))],ticks=1)
                else:emit(ticks=delay+2)
            elif op==0xb8:
                # Retail 80021494 reads the operand signed (lb) and subtracts it
                # from the local stack byte (+8c): a negative count releases
                # locals that an earlier B8 reserved.
                count=struct.unpack_from('<b',data,pc)[0];pc+=1
                if count>stack_pointer:raise ValueError('Battle sprite local stack overflow.')
                if stack_pointer-count>16:raise ValueError('Battle sprite local stack underflow.')
                stack_pointer-=count
            elif op==0xe5:
                selector=data[pc];address=stack_pointer+selector
                if selector&128 or not 0<=address<16:raise ValueError('Untranslated battle effect random local.')
                path=own+(['scratch'] if address==15 else ['locals',str(address)])
                if address!=15:self.world[identifier].setdefault('locals',{}).setdefault(str(address),0)
                stack_values[address]=dict(value_path=path)
                stack_maximum[address]=max(0,data[pc+1]-1)
                emit(effects=[dict(op='random',path=path,seed_path=['random_seed'],maximum=32767),dict(op='math',path=path,operator='bit_and',value=255,bits=32),dict(op='copy',path=path,value_path=path,scale=data[pc+1]/256,rounding='floor')])
                pc+=2
            elif op in (0xa0,0xa5,0xae,0xb6,0xb7,0xc5,0xc8):
                indexed=op==0xc8;operation=data[pc] if indexed else op
                if indexed:
                    selector=data[pc+1]
                    if selector&128:
                        address=state.get('data_window',-len(data)-128)+(selector&127)
                        if not 0<=address<len(data):raise ValueError('Missing battle sprite external local window.')
                        operand=state['external_values'].get(address,data[address]);identity=(bank,address)
                        if identity not in self.shared_locals:
                            values=self.world.setdefault('_shared',dict(bytes=[]))['bytes'];self.shared_locals[identity]=len(values);values.append(data[address])
                        effects=[dict(op='copy',path=own+['move_operand'],value_path=['battle_effects','_shared','bytes',str(self.shared_locals[identity])])]
                    elif 0<=stack_pointer+selector<16 and stack_values[stack_pointer+selector] is not None:
                        operand=stack_values[stack_pointer+selector]
                        effects=[dict(op='copy' if 'value_path' in operand else 'set',path=own+['move_operand'],**operand)]
                    elif 0<=stack_pointer+selector<16 and stack_pointer+selector not in call_slots and operation in (0xa0,0xa5,0xae,0xb6,0xb7,0xc5):
                        # Task objects come from the heap (800233a4 -> 80031bdc for every 80023a48 kind); neither the
                        # object init 80023804 nor the child spawn 80023b84 writes the locals +8e..+9d, so a local read
                        # before this task writes it holds the previous heap occupant's byte, which the original does
                        # not determine. Documented assumption (owner's decision, 2026-11-11): the byte reads as 0, as
                        # in freshly cleared memory. Known case: battle 79:0 guest Gear death drawing (resident bank
                        # 0x77d, b8 02 c8 a0 00 ...), where it is the dying Gear's drift speed.
                        effects=[dict(op='set',path=own+['move_operand'],value=0)]
                        self.assumed_residue.add((identifier,start,stack_pointer+selector))
                    else:raise ValueError(f'Untranslated indexed battle effect operation {operation:#x} at {start:#x}: owner={identifier}.')
                    pc+=2
                    if operation==0xa7:
                        # A7's high bit pauses the global actor queue. Random
                        # waits used by the verified particles stay below128;
                        # larger runtime values need their own native branch.
                        if selector&128:
                            if operand>=128:raise ValueError('Untranslated indexed global battle sprite pause.')
                            self.pause_locals.add((bank,address));emit(effects=effects,ticks_from=own+['move_operand'])
                        elif 'value' in operand:
                            if operand['value']>=128:raise ValueError('Untranslated indexed global battle sprite pause.')
                            emit(ticks=operand['value']+2)
                        else:
                            if stack_maximum[stack_pointer+selector] is None or stack_maximum[stack_pointer+selector]>=128:raise ValueError('Untranslated indexed global battle sprite pause.')
                            emit(effects=effects,ticks_from=own+['move_operand'])
                        continue
                    if operation in (0xf1,0xf2):
                        if selector&128:
                            if address+2>=len(data):raise ValueError('Truncated external sprite color window.')
                            operands=[]
                            for channel in range(3):
                                identity=(bank,address+channel)
                                if identity not in self.shared_locals:
                                    values=self.world.setdefault('_shared',dict(bytes=[]))['bytes'];self.shared_locals[identity]=len(values);values.append(data[address+channel])
                                operands.append(dict(value_path=['battle_effects','_shared','bytes',str(self.shared_locals[identity])]))
                        else:
                            if stack_pointer+selector+2>=16:raise ValueError('Truncated local sprite color window.')
                            operands=stack_values[stack_pointer+selector:stack_pointer+selector+3]
                        if any(value is None for value in operands):raise ValueError('Uninitialized indexed battle sprite color.')
                        state['dynamic_color']=True
                        self.world[identifier].setdefault('color_bytes',{str(index):value for index,value in enumerate(state['color'])})
                        self.world[identifier].setdefault('display_color',{str(index):value/(255 if mode==9 or state.get('motion_line') else 128) for index,value in enumerate(state['color'])})
                        effects=[]
                        for index,value in enumerate(operands):
                            path=own+['color_bytes',str(index)]
                            if operation==0xf2:
                                # Kernel F2 reads the three operand bytes signed and adds each, saturated, to its
                                # channel, exactly as the literal form; C8 only supplies the operand address.
                                delta=own+['move_operand']
                                effects += [dict(op='copy' if 'value_path' in value else 'set',path=delta,**value),dict(op='math',path=delta,operator='bit_and',value=255,bits=8,signed=True),
                                            dict(op='math',path=path,operator='add',value_path=delta,minimum=0,maximum=255,bits=8,signed=False)]
                            else:effects.append(dict(op='copy' if 'value_path' in value else 'set',path=path,**value))
                            effects.append(dict(op='copy',path=own+['display_color',str(index)],value_path=path,scale=1/(255 if mode==9 or state.get('motion_line') else 128)))
                        emit([dict(type='sprite.style',args=dict(actor=actor,opacity=state['opacity']),args_from={name:own+['display_color',str(index)] for index,name in enumerate(('red','green','blue'))})],effects)
                        continue
                    if operation==0xa1:
                        # Battle C8 (800c1fc8) resolves the local (8001fba4) and
                        # passes its address to the kernel dispatcher 8001fbe4 as
                        # the operand pointer. Kernel A1 (800219ac) reads that
                        # byte signed (800219d8) and replaces the vertical
                        # velocity, exactly as the literal form below does.
                        self.world[identifier].setdefault('vertical_speed',0.0)
                        effects += [dict(op='math',path=own+['move_operand'],operator='bit_and',value=255,bits=8,signed=True),dict(op='copy',path=own+['vertical_speed'],value_path=own+['move_operand'],scale=-8192*60/(65536*64))]
                        emit([dict(type='actor.motion',args=dict(actor=actor,integration='explicit'),args_from=dict(velocity_y=own+['vertical_speed']))],effects)
                        continue
                    if operation in (0xe9,0xea):
                        # C8 passes the resolved local's address as the operand pointer (800c1fc8 -> 8001fbe4).
                        # Kernel e9/ea (80021374/800213a8) read the halfword there (low byte, then the next byte
                        # sign-extended as the high byte) and add twice it to the transform's 16-bit x/y scale.
                        if mode==9:continue
                        address=stack_pointer+selector
                        if selector&128 or not 0<=address<15 or stack_values[address] is None or stack_values[address+1] is None:raise ValueError('Untranslated indexed sprite axis scale operand.')
                        axis=0 if operation==0xe9 else 1
                        low,high=stack_values[address],stack_values[address+1]
                        live=own+['axis_scale',str(axis)]
                        if state['axes_scale'][axis] is None:
                            # A scale set from a run-time local before: the axis word lives in axis_scale (16.16
                            # fixed, 4096 = 1) and this write adds twice the halfword to it, wrapped to 16 bits.
                            operand=own+['move_operand'];delta=own+['axis_scale_delta'];step_path=own+['axis_scale_step']
                            self.world[identifier].setdefault('axis_scale_step',0)
                            effects=[dict(op='copy' if 'value_path' in high else 'set',path=operand,**high),
                                     dict(op='math',path=operand,operator='bit_and',value=255,bits=8,signed=True),
                                     dict(op='math',path=operand,operator='mul',value=256,bits=32,signed=True),
                                     dict(op='math',path=operand,operator='add',**({'value_path':low['value_path']} if 'value_path' in low else {'value':low['value']&255}),bits=32,signed=True),
                                     dict(op='math',path=operand,operator='mul',value=2,bits=32,signed=True),
                                     dict(op='copy',path=step_path,value_path=live),
                                     dict(op='math',path=operand,operator='add',value_path=live,bits=16,signed=True),
                                     dict(op='copy',path=live,value_path=operand),
                                     dict(op='math',path=step_path,operator='sub',value_path=operand,bits=32,signed=True),
                                     dict(op='copy',path=delta,value_path=step_path,scale=-1/4096)]
                            emit([dict(type='sprite.style',args=dict(actor=actor),args_from={'scale_x_delta' if axis==0 else 'scale_y_delta':delta})],effects)
                            continue
                        previous=int(round(state['axes_scale'][axis]*4096))
                        if 'value' in low and 'value' in high:
                            value=(low['value']&255)|((((high['value']&255)^128)-128)<<8)
                            scale=(previous+value*2)&65535;scale=scale-65536 if scale>=32768 else scale
                            state['axes_scale'][axis]=scale/4096
                            emit([dict(type='sprite.style',args=dict(actor=actor,**{'scale_x_delta' if axis==0 else 'scale_y_delta':scale/4096-previous/4096}))])
                            continue
                        operand=own+['move_operand'];delta=own+['axis_scale_delta']
                        self.world[identifier].setdefault('axis_scale_delta',0.0)
                        effects=[dict(op='copy' if 'value_path' in high else 'set',path=operand,**high),
                                 dict(op='math',path=operand,operator='bit_and',value=255,bits=8,signed=True),
                                 dict(op='math',path=operand,operator='mul',value=256,bits=32,signed=True),
                                 dict(op='math',path=operand,operator='add',**({'value_path':low['value_path']} if 'value_path' in low else {'value':low['value']&255}),bits=32,signed=True),
                                 dict(op='math',path=operand,operator='mul',value=2,bits=32,signed=True),
                                 dict(op='math',path=operand,operator='add',value=previous,bits=16,signed=True),
                                 dict(op='copy',path=live,value_path=operand),
                                 dict(op='copy',path=delta,value_path=operand,scale=1/4096,offset=-previous/4096)]
                        # The new scale is only known at run time; a later relative write to this axis reads it.
                        self.world[identifier].setdefault('axis_scale',{'0':0,'1':0})
                        state['axes_scale'][axis]=None
                        emit([dict(type='sprite.style',args=dict(actor=actor),args_from={'scale_x_delta' if axis==0 else 'scale_y_delta':delta})],effects)
                        self.dynamic_controllers.add(identifier)
                        continue
                    if operation==0xe7:
                        # Battle C8 (800c1fc8) passes the local's address to the kernel dispatcher; kernel E7
                        # (80021340) reads the halfword there little-endian, doubles it as a signed 16-bit
                        # step and adds it to the scale word +2c, which 80022000 stores into the object and its
                        # three axes. The byte above the last local (+8e+16 = +9e) is the low byte of the wait
                        # counter, which is zero whenever the script runs (800c11f4 tests the halfword).
                        if selector&128:raise ValueError('Untranslated indexed battle sprite scale from the external window.')
                        high_address=stack_pointer+selector+1
                        high=0 if high_address==16 else (stack_values[high_address] or {}).get('value')
                        if high is None:raise ValueError('Indexed battle sprite scale needs a known high byte.')
                        if mode==9:continue
                        if 'value' in operand:
                            word=((operand['value']&255)|(high&255)<<8);word=word-65536 if word>=32768 else word
                            if state['scale'] is not None:
                                scale=(int(round(state['scale']*4096))+word*2)&65535;scale=scale-65536 if scale>=32768 else scale
                                state['scale']=scale/4096;state['axes_scale']=[state['scale']]*3
                                emit([dict(type='sprite.style',args=dict(actor=actor,scale=state['scale']))]);continue
                            effects=[dict(op='set',path=own+['move_operand'],value=word)]
                        else:effects+=[dict(op='math',path=own+['move_operand'],operator='bit_and',value=255,bits=32)]+([dict(op='math',path=own+['move_operand'],operator='add',value=(high&255)<<8,bits=32)] if high&255 else [])
                        word_path=own+['scale_word'];display=own+['display_scale']
                        if state['scale'] is not None:
                            self.world[identifier]['scale_word']=0;self.world[identifier]['display_scale']=0.0
                            effects.insert(0,dict(op='set',path=word_path,value=int(round(state['scale']*4096))))
                        self.dynamic_controllers.add(identifier)
                        effects+=[dict(op='math',path=own+['move_operand'],operator='mul',value=2,bits=16,signed=True),dict(op='math',path=word_path,operator='add',value_path=own+['move_operand'],bits=16,signed=True),dict(op='copy',path=display,value_path=word_path,scale=1/4096)]
                        if parent is None and context.get('source_scale_path'):effects.append(dict(op='copy',path=list(context['source_scale_path']),value_path=word_path))
                        state['scale']=None;state['axes_scale']=[None]*3
                        emit([dict(type='sprite.style',args=dict(actor=actor),args_from=dict(scale=display))],effects)
                        continue
                    if operation==0xb4:
                        # Kernel B4 (80021480 -> 80021ca0) pushes the operand byte as a loop counter.
                        if selector&128 or 'value_path' not in operand or stack_maximum[stack_pointer+selector] is None:raise ValueError('Untranslated indexed battle sprite loop count.')
                        if stack_pointer==0:raise ValueError('Battle sprite loop stack overflow.')
                        bound=stack_maximum[stack_pointer+selector];stack_pointer-=1
                        path=own+(['scratch'] if stack_pointer==15 else ['locals',str(stack_pointer)])
                        if stack_pointer!=15:self.world[identifier].setdefault('locals',{}).setdefault(str(stack_pointer),0)
                        self.dynamic_controllers.add(identifier)
                        emit(effects=[dict(op='copy',path=path,value_path=operand['value_path'])])
                        stack_values[stack_pointer]=dict(value_path=path);stack_maximum[stack_pointer]=bound
                        stack.append((stack_pointer,dict(bound=bound,exits=[])))
                        continue
                    if operation in (0xa9,0xaa,0xab):
                        # Kernel A9/AA/AB (80021698/800216f4/80021730): signed byte * scale +2c, truncated >> 12,
                        # added to X (negated when mirrored), Y or Z, as the literal form below.
                        scale=int(fixed_scale(state)*4096);axis={0xa9:'x',0xaa:'y',0xab:'z'}[operation]
                        self.world[identifier].setdefault('offset_vector',dict(x=0,y=0,z=0))
                        effects+=[dict(op='math',path=own+['move_operand'],operator='bit_and',value=255,bits=8,signed=True),dict(op='math',path=own+['move_operand'],operator='mul',value=scale,bits=32,signed=True),dict(op='math',path=own+['move_operand'],operator='div',value=4096,bits=32,signed=True)]
                        effects+=[dict(op='copy',path=own+['offset_vector',name],value_path=own+['move_operand'],scale=-1/64 if operation==0xaa else 1/64) if name==axis else dict(op='set',path=own+['offset_vector',name],value=0) for name in ('x','y','z')]
                        emit([dict(type='actor.offset',args=dict(actor=actor,**(dict(mirror_x=True) if operation==0xa9 else {})),args_from=dict(offset=own+['offset_vector']))],effects)
                        continue
                    if operation not in (0xa0,0xa5,0xae,0xb6,0xb7,0xc5):raise ValueError(f'Untranslated indexed battle effect operation {operation:#x} at {start:#x}: owner={identifier}.')
                else:
                    effects=[dict(op='set',path=own+['move_operand'],value=data[pc])];pc+=1
                if operation==0xc5:
                    emit([dict(type='actor.motion_step',args=dict(actor=actor),args_from=dict(ticks=own+['move_operand']))],effects)
                    continue
                if operation in (0xb6,0xb7):
                    # Kernel 80021518 (B6) and 80021544 (B7): signed byte <<4
                    # added to the transform's X or Y angle (+20 halfwords 0 and
                    # 2) without consulting the mirror bit, unlike AE. Reflecting
                    # source Y negates the native X angle and keeps Y, as CD/CE.
                    if mode==9:continue # Rectangle tasks have no transform block.
                    axis='x' if operation==0xb6 else 'y'
                    effects += [dict(op='math',path=own+['move_operand'],operator='bit_and',value=255,bits=8,signed=True),dict(op='copy',path=own+['rotation',axis],value_path=own+['move_operand'],scale=(-1 if axis=='x' else 1)*math.tau/256)]
                    emit([dict(type='sprite.style',args=dict(actor=actor),args_from={'angle_'+axis+'_delta':own+['rotation',axis]})],effects)
                    continue
                if operation==0xae:
                    # Kernel 800214d4: signed byte <<4, mirrored Z rotation.
                    # Reflecting source Y negates the native Z angle.
                    effects += [dict(op='math',path=own+['move_operand'],operator='bit_and',value=255,bits=8,signed=True),dict(op='copy',path=own+['rotation','z'],value_path=own+['move_operand'],scale=-math.tau/256)]
                    emit([dict(type='sprite.style',args=dict(actor=actor,mirror_angle=True),args_from=dict(angle_delta=own+['rotation','z']))],effects)
                    continue
                # Battle's C8 handler (800c1fc8) resolves the selected local and
                # dispatches its generic operation. A0/A5 read that byte signed.
                effects += [dict(op='math',path=own+['move_operand'],operator='bit_and',value=255,bits=8,signed=True),dict(op='math',path=own+['move_operand'],operator='mul',value=8192,bits=32,signed=True),dict(op='copy',path=own+['move_speed'],value_path=own+['move_operand']) if operation==0xa0 else dict(op='math',path=own+['move_speed'],operator='add',value_path=own+['move_operand'],bits=32,signed=True),dict(op='copy',path=own+['motion_speed'],value_path=own+['move_speed'],scale=60/(65536*64))]
                emit([dict(type='actor.motion',args=dict(actor=actor,velocity_z=0,local=True,integration='explicit'),args_from=dict(velocity_x=own+['motion_speed']))]+([dict(type='sprite.style',args=dict(actor=actor),args_from=dict(strip_speed=own+['motion_speed']))] if state.get('strip') else []),effects)
            elif op==0xcc:
                # CC selects the external local-data window, not a texture or
                # animation bundle. Only high-bit local operands dereference it.
                state['data_window']=start+struct.unpack_from('<h',data,pc)[0]
                pc+=2
            elif op==0xd0:
                paths=[]
                for selector in data[pc:pc+2]:
                    if selector&128:
                        address=state.get('data_window',-len(data)-128)+(selector&127)
                        if not 0<=address<len(data):raise ValueError('Missing indexed byte window.')
                        identity=(bank,address)
                        if identity not in self.shared_locals:
                            values=self.world.setdefault('_shared',dict(bytes=[]))['bytes'];self.shared_locals[identity]=len(values);values.append(data[address])
                        paths.append(['battle_effects','_shared','bytes',str(self.shared_locals[identity])])
                    else:
                        address=stack_pointer+selector
                        if not 0<=address<16 or stack_values[address] is None:raise ValueError('Uninitialized indexed byte sum.')
                        paths.append(own+(['scratch'] if address==15 else ['locals',str(address)]))
                pc+=2
                emit(effects=[dict(op='math',path=paths[0],operator='add',value_path=paths[1],bits=8,signed=False)])
                self.dynamic_controllers.add(identifier)
            elif op in (0xdf,0xd6,0xfa,0xe6):
                # e6 (kernel 80020dcc) is df's byte store (80020db4) that also clears the following byte.
                selector=data[pc];identity=None
                if selector&128:
                    address=state.get('data_window',-len(data)-128)+(selector&127)
                    if not 0<=address<len(data):raise ValueError('Missing shared sprite local window.')
                    identity=(bank,address)
                    if identity not in self.shared_locals:
                        values=self.world.setdefault('_shared',dict(bytes=[]))['bytes'];self.shared_locals[identity]=len(values);values.append(data[address])
                    path=['battle_effects','_shared','bytes',str(self.shared_locals[identity])]
                else:
                    address=stack_pointer+selector
                    if not 0<=address<16:raise ValueError('Invalid sprite stack byte.')
                    path=own+(['scratch'] if address==15 else ['locals',str(address)])
                    if address!=15:self.world[identifier].setdefault('locals',{}).setdefault(str(address),0)
                    if op not in (0xdf,0xe6) and stack_values[address] is None:raise ValueError('Uninitialized mutable sprite byte.')
                    stack_values[address]=dict(value_path=path)
                    stack_maximum[address]=255
                if op in (0xdf,0xd6,0xe6):
                    value=data[pc+1];pc+=2
                    # A stored constant bounds the local until an addition (d6) or another writer changes it.
                    if identity is None and op!=0xd6:stack_maximum[address]=value
                    if op==0xd6:
                        if identity in self.constant_locals or identity in self.pause_locals:raise ValueError('Mutable indexed byte requires a live operand.')
                        if identity is not None:state['external_values'].pop(address,None);self.stored_locals.setdefault(identity,set()).add(-1)
                        emit(effects=[dict(op='math',path=path,operator='add',value=value,bits=8,signed=False)])
                        if identity in state.get('ribbon_layers',{}):
                            emit([dict(type='sprite.ribbon.layer',args=dict(id=state['ribbon_layers'][identity][0],layer=state['ribbon_layers'][identity][1]),args_from=dict(behind=path))])
                        self.dynamic_controllers.add(identifier)
                        continue
                    if identity in self.constant_locals and self.constant_locals[identity]!=value:raise ValueError(f'A mutable shared drawing operand needs live conversion: bank={bank} address={address:#x} old={self.constant_locals[identity]} new={value} owner={identifier}.')
                    if identity in self.pause_locals and value>=128:raise ValueError('A mutable shared global-pause operand needs live conversion.')
                    if identity is not None:state['external_values'][address]=value;self.stored_locals.setdefault(identity,set()).add(value)
                    emit(effects=[dict(op='set',path=path,value=value)])
                    if identity in state.get('ribbon_layers',{}):
                        # The ribbon reads its layer bytes while drawing (800b52bc).
                        emit([dict(type='sprite.ribbon.layer',args=dict(id=state['ribbon_layers'][identity][0],layer=state['ribbon_layers'][identity][1],behind=value!=0))])
                    if op==0xe6:
                        # 80020ddc clears the byte after the one 8001fba4 resolved, in the same
                        # stack frame or external data window.
                        if identity is not None:
                            following=address+1
                            if not following<len(data):raise ValueError('Missing shared sprite local window.')
                            successor=(bank,following)
                            if successor in self.constant_locals and self.constant_locals[successor]!=0:raise ValueError(f'A mutable shared drawing operand needs live conversion: bank={bank} address={following:#x} old={self.constant_locals[successor]} new=0 owner={identifier}.')
                            self.stored_locals.setdefault(successor,set()).add(0)
                            if successor not in self.shared_locals:
                                values=self.world.setdefault('_shared',dict(bytes=[]))['bytes'];self.shared_locals[successor]=len(values);values.append(data[following])
                            state['external_values'][following]=0
                            emit(effects=[dict(op='set',path=['battle_effects','_shared','bytes',str(self.shared_locals[successor])],value=0)])
                        else:
                            if not 0<=address+1<16:raise ValueError('Untranslated wide sprite byte store.')
                            following=own+(['scratch'] if address+1==15 else ['locals',str(address+1)])
                            if address+1!=15:self.world[identifier].setdefault('locals',{}).setdefault(str(address+1),0)
                            stack_values[address+1]=dict(value=0);stack_maximum[address+1]=0
                            emit(effects=[dict(op='set',path=following,value=0)])
                else:
                    destination=start+struct.unpack_from('<h',data,pc+1)[0];pc+=3
                    # The original polling loop yields one actor tick, then
                    # branches back until the child sets the shared byte.
                    if destination==pc+4 and data[pc:pc+2]==bytes((0x30,0xe1)) and pc+1+struct.unpack_from('<h',data,pc+2)[0]==start:
                        key=str(step);emit();wait=str(step);emit(ticks=1)
                        nodes[wait+'.waiting']['transitions'][0]['to']=key
                        nodes[key]['transitions']=[dict(automatic=True,when=dict(path=path,op='ne',value=0),to=str(step)),dict(automatic=True,to=wait)]
                    elif destination==pc+3 and data[pc]==0xe1 and pc+struct.unpack_from('<h',data,pc+1)[0] in pc_nodes:
                        # Some reactions repeat their authored movement and
                        # frame waits while another controller owns this byte.
                        loop=pc_nodes[pc+struct.unpack_from('<h',data,pc+1)[0]]
                        key=str(step);emit()
                        nodes[key]['transitions']=[dict(automatic=True,when=dict(path=path,op='ne',value=0),to=str(step)),dict(automatic=True,to=loop)]
                    elif destination>pc+3 and data[destination-3]==0xe1 and destination-3 not in polls and (destination-3+struct.unpack_from('<h',data,destination-2)[0] in (start,*[address for address in pc_frames if address<start and pc_visits[address]==1])):
                        # A loop whose E1 (just before the exit) returns to this FA or to an earlier point of the same
                        # straight-line code: it repeats, with its own frame waits, until the byte another controller
                        # owns turns non-zero (FA branches on non-zero) and then continues past the E1. Each part is
                        # converted once and the loop must return with the frame it started with.
                        target=destination-3+struct.unpack_from('<h',data,destination-2)[0]
                        key=str(step);emit()
                        polls[destination-3]=dict(key=key,body=str(step),path=path,target=target,head=key if target==start else pc_nodes[target],frames=(len(calls),stack_pointer,len(stack)) if target==start else pc_frames[target])
                        self.dynamic_controllers.add(identifier);continue
                    else:raise ValueError(f'Unconverted shared sprite local branch layout at {start:#x}: {data[start:start+16].hex()} owner={identifier} bank={bank}.')
                    pc=destination
                self.dynamic_controllers.add(identifier)

            elif op in (0xb0,0xb9):
                if sound_operand is None:sound_operand=data[pc];pc+=1
                emit([self.sound_command(dict(kind='sprite_sound') if op==0xb0 else context.get('sound',{}),sound_operand,sound_primary)])
            elif op==0xbc:
                kind=data[pc];pc+=1
                if kind in (0xa4,0xa5):
                    if parent is None or 'protected' not in self.world[identifier]:raise ValueError('Battle sprite protection requires an owning task.')
                    emit([dict(type='actor.attach',args=dict(actor=actor,target=parent,offset=[0,0,0],follow=False))],
                         [dict(op='copy',path=own+['generation'],value_path=generation),dict(op='set',path=own+['protected'],value=kind==0xa4)])
                    continue
                if kind<128 and parent is None:
                    # Retail 80020638..80020644 returns without changing the
                    # position when this root has no parent sprite core.
                    continue
                if kind<128 and parent is not None:
                    # The source reads the parent's subgroup translation, or
                    # zero when its optional transform table is absent. CF and
                    # other subgroup writers remain strict conversion errors.
                    if inherited.get('render_mode') in (0,5,14):
                        emit([dict(type='actor.attach',args=dict(actor=actor,target=parent,offset=[0,0,0],follow=False))])
                    continue
                if kind==0x82:
                    # Retail8002076c averages the current action's target-core
                    # positions in signed 16.16, then stores signed integers.
                    emit([dict(type='actor.position',args=dict(actor=actor),args_from=dict(position=['battle','attack_target_center']))])
                    continue
                if kind==0xd8:
                    # Kernel 800202f4 sends kind&0x3f=0x18 (table 800185a8) to 80020428, which reads the
                    # sprite's own integer position words (+2/+6/+0a) without a transform; bit 0x40 then
                    # stores them as its destination (80020a74: +a0/+a2/+a4) and leaves the sprite in place.
                    emit([dict(type='actor.motion',args=dict(actor=actor,destination_from_actor=actor,capture_destination=True,position_quantum=1/64))])
                    continue
                if kind in (0x80,0x81,0xc0,0xc1):
                    origin_position=kind in (0x81,0xc1);destination_position=bool(kind&0x40)
                    target=context['context']['origin' if origin_position else 'target']
                    command=dict(type='actor.motion',args=dict(actor=actor,destination_from_actor=target,capture_destination=True,position_quantum=1/64)) if destination_position else dict(type='actor.attach',args=dict(actor=actor,target=target,follow=False,position_quantum=1/64,position_rounding=['floor','ceil','floor']))
                    if not origin_position and context.get('target_path'):
                        argument='destination_from_actor' if destination_position else 'target'
                        del command['args'][argument];command['args_from']={argument:list(context['target_path'])}
                    emit([command])
                    continue
                if kind==0x97:
                    # Retail800203e8 reads the GTE screen offset and places the
                    # object at ((160-ofx)*2,(112-ofy)*2) with its own Z, without
                    # the view transform. Battle runs at offset (160,164)
                    # (800b8298); only drawing temporarily selects 112 for flag
                    # bit31 (80025974), and the effect subs 31/32 that change it
                    # are unconverted. The engine camera keeps that 52-line
                    # offset for camera-space actors too.
                    if not state.get('camera_space') or state.get('camera_point') is None:raise ValueError('Unverified screen-centred battle effect placement.')
                    point=state['camera_point']=(0,(112-164)*2,state['camera_point'][2])
                    emit([dict(type='actor.position',args=dict(actor=actor,position=dict(x=0,y=-point[1]/64,z=-point[2]/64)))])
                    continue
                # Retail 800202f4 dispatches kind&0x3f through 800185a8 for the
                # offset, then 80020a74 moves (0x40) instead of placing.
                offset_kind,moving=kind&0xbf,bool(kind&0x40)
                if offset_kind==0x96:
                    # Kernel 8002044c: the parent object's (+70) integer XYZ, with no offset and no camera-space
                    # transform (s1 cleared); 0x40 makes it the motion destination (80020a74).
                    if parent is None:raise ValueError('A parent-placed battle sprite has no parent object.')
                    emit([dict(type='actor.motion',args=dict(actor=actor,destination_from_actor=parent,capture_destination=True,position_quantum=1/64)) if moving else dict(type='actor.attach',args=dict(actor=actor,target=parent,offset=[0,0,0],follow=False,position_quantum=1/64,position_rounding=['floor','ceil','floor']))])
                    continue
                if offset_kind in (0x88,0x89,0x8a):
                    # Kernel 80020620/28/30 select the target core (+74) and subgroup 1, 2 or 3 of its current
                    # drawing; 80020650..80020728 add that subgroup's translation (+20 -> +34, signed bytes,
                    # X negated when the drawing is mirrored, both scaled by the target's +2c >> 12) to the
                    # target's integer XYZ. Without a subgroup table the offset is zero, as in the engine.
                    anchor={0x88:2,0x89:1,0x8a:3}[offset_kind]
                    target=context['context']['target']
                    if moving:attachment=dict(type='actor.motion',args=dict(actor=actor,destination_from_actor=target,capture_destination=True,position_quantum=1/64,destination_drawing_anchor=anchor))
                    else:attachment=dict(type='actor.attach',args=dict(actor=actor,target=target,offset=[0,0,0],follow=False,position_quantum=1/64,position_rounding=['floor','ceil','floor'],target_drawing_anchor=anchor))
                    if context.get('target_path'):
                        target_arg='destination_from_actor' if moving else 'target'
                        del attachment['args'][target_arg];attachment['args_from']={target_arg:list(context['target_path'])}
                    emit([attachment])
                    continue
                if offset_kind not in (0x92,0x93,0x94,0x95,0xa2,0xa3):raise ValueError(f'Untranslated battle effect target attachment {kind:#x} at {start:#x}: owner={identifier} parent={parent} mode={mode}.')
                origin_attachment=offset_kind in (0xa2,0xa3)
                target=context['context']['origin' if origin_attachment else 'target']
                if target not in self.geometry:raise ValueError('Battle effect target dimensions were not supplied.')
                attachment=dict(type='actor.attach',args=dict(actor=actor,target=target,offset=[0,0,0],follow=False,position_quantum=1/64,position_rounding=['floor','ceil','floor']))
                if moving:attachment=dict(type='actor.motion',args=dict(actor=actor,destination_from_actor=target,capture_destination=True,position_quantum=1/64,destination_offset=[0,0,0]))
                if not origin_attachment and context.get('target_path'):
                    target_arg='destination_from_actor' if moving else 'target'
                    del attachment['args'][target_arg];attachment['args_from']={target_arg:list(context['target_path'])}
                # Retail80020578 subtracts the full unsigned core38 extent;
                # Noah's half-extent transcription is incorrect. The target's
                # signed integer XYZ words are read before adding this offset.
                extent_path=(context.get('target_height_path') or self.geometry[target].get('height_path')) if offset_kind==0x92 else ((None if origin_attachment else context.get('target_extent_path')) or self.geometry[target].get('extent_path'))
                if extent_path:
                    self.world[identifier]['attachment_extent']=0;self.world[identifier]['attachment_y']=0
                    self.dynamic_controllers.add(identifier)
                    attachment.setdefault('args_from',{})['destination_offset_y' if moving else 'offset_y']=own+['attachment_y']
                    extent_effects=[dict(op='copy',path=own+['attachment_extent'],value_path=list(extent_path),rounding='floor',bits=16,signed=False)]
                    if offset_kind==0x93:
                        # Retail800204f4 uses height - trunc((height-extent)/2).
                        height_path=context.get('target_height_path') or self.geometry[target].get('height_path')
                        if not height_path:raise ValueError('Battle effect target frame height was not supplied.')
                        self.world[identifier]['attachment_height']=0
                        extent_effects.extend([
                            dict(op='copy',path=own+['attachment_height'],value_path=list(height_path),rounding='floor',bits=16,signed=False),
                            dict(op='math',path=own+['attachment_extent'],operator='sub',value_path=own+['attachment_height'],bits=32,signed=True),
                            dict(op='math',path=own+['attachment_extent'],operator='div',value=2,bits=32,signed=True),
                            dict(op='math',path=own+['attachment_extent'],operator='add',value_path=own+['attachment_height'],bits=32,signed=True)])
                    if offset_kind in (0x95,0xa3):extent_effects.extend([dict(op='math',path=own+['attachment_extent'],operator='add',value=1,bits=32,signed=False),dict(op='math',path=own+['attachment_extent'],operator='div',value=2,bits=32,signed=False)])
                    emit([attachment],extent_effects+[dict(op='copy',path=own+['attachment_y'],value_path=own+['attachment_extent'],scale=1/64)])
                else:
                    if offset_kind in (0x92,0x93):raise ValueError('Battle effect target frame dimensions were not supplied.')
                    height=int(self.geometry[target].get('extent',self.geometry[target]['height'])*64);attachment['args']['destination_offset' if moving else 'offset'][1]=((height+1)//2 if offset_kind in (0x95,0xa3) else height)/64
                    emit([attachment])
            elif op==0xbf:
                size=data[pc];pc+=1
                if state.get('motion_line'):
                    emit([dict(type='sprite.style',args=dict(actor=actor,motion_line_seconds=65536/(1<<((size+4)&31))/60))]);continue
                if mode!=9:raise ValueError('Untranslated battle effect primitive dimension.')
                emit([dict(type='sprite.style',args=dict(actor=actor,scale=size))])
            elif op==0x8b:
                display=context.get('damage_display_path')
                if not display:raise ValueError('Battle damage display host was not supplied.')
                emit(effects=[dict(op='add',path=list(display),value=1)])
            elif op in (0x86,0x87):
                self.dynamic_controllers.add(identifier)
                emit(barrier=dict(type='actor.motion_wait',args=dict(actor=actor,component='velocity_y' if op==0x86 else 'ground_clearance',comparison='lte',value=0,**(dict(outside_surface_contact=True) if op==0x87 and context.get('terrain_contact') else {}))))
            elif op==0xa6:
                # US800218dc adds to vertical velocity; A1 replaces it.
                value=struct.unpack_from('<b',data,pc)[0];pc+=1
                emit([dict(type='actor.motion',args=dict(actor=actor,velocity_delta=[0,-value*8192*60/(65536*64),0],integration='explicit'))])
            elif op==0xa1:
                # Battle sprite actors use mx0=0, so the field-only trajectory
                # override is bypassed. The native component update preserves XZ.
                value=struct.unpack_from('<b',data,pc)[0];pc+=1
                emit([dict(type='actor.motion',args=dict(actor=actor,velocity_y=-value*8192*60/(65536*64),integration='explicit'))])
            elif op==0x88:
                # 800c18ec -> 800ba614: the goal (+a0..a4) lowered to the ground under it when that is higher
                # (800a5914/800a5870, as 89), then 800ba59c keeps the move speed +18 as the horizontal speed toward
                # it and +10 = 16*(-g)*d/(speed>>11) + speed*dy/d: the vertical launch that meets the goal height
                # after d/speed frames under the current gravity +1c. Unlike 89, no position truncation and no
                # first vertical step (80022b2c).
                self.dynamic_controllers.add(identifier)
                emit([dict(type='actor.motion',args=dict(actor=actor,ballistic=True,ground_destination=True,integration='explicit'),args_from=dict(ballistic_speed=own+['motion_speed']))])
            elif op in (0x89,0xc2):
                parameters=dict(actor=actor,ballistic=True,position_quantum=1/64,ground_destination=True,initial_vertical_step=True,integration='explicit')
                commands=[]
                if op==0xc2:
                    value=struct.unpack_from('<b',data,pc)[0];pc+=1
                    # Retail 800c1674 uses the target's Z (core +0a). Noah's
                    # current transcription mistakenly repeats X here.
                    offset=math.trunc(value*int(fixed_scale(state)*4096)/4096)/64
                    parameters.update(destination_from_actor=context['context']['target'],destination_y=0,destination_offset=[-offset,0,0],mirror_destination_x=True)
                    commands.extend([dict(type='actor.ground',args=dict(actor=actor)),dict(type='actor.offset',args=dict(actor=actor,offset=dict(x=0,y=1/64,z=0)))])
                command=dict(type='actor.motion',args=parameters)
                if op==0xc2 and context.get('target_path'):
                    del parameters['destination_from_actor'];command['args_from']=dict(destination_from_actor=list(context['target_path']))
                commands.append(command);emit(commands)
            elif op==0xa2:
                priority=struct.unpack_from('<b',data,pc)[0];pc+=1
                emit([dict(type='sprite.style',args=dict(actor=actor,render_priority=priority))])
            elif op==0xa3:
                value=struct.unpack_from('<b',data,pc)[0];pc+=1
                gravity=-value*4096/(65536*64)*3600
                state['gravity']=gravity
                emit([dict(type='actor.motion',args=dict(actor=actor,acceleration=[0,gravity,0],integration='explicit'))])
            elif op==0x9f:
                # Battle dispatcher800c1368 sends9F straight to the common
                # bytecode advance at800c1ff8; there is no state mutation.
                continue
            elif op==0x93:
                # Refresh the current GPU transfer, copying subgroup transforms
                # only if the parent has them. This converter rejects every
                # subgroup mutation (including CF's subgroup selector), so its
                # admitted graphs always have the source's null subgroup block.
                # Native immutable frame textures already contain that transfer.
                continue
            elif op in (0xbb,0x91,0x92):
                # GPU code bit0 selects raw texture colours, independently of
                # bit1's semitransparency. Preserve the stored tint when bypassed.
                if op==0xbb:pc+=1
                else:emit([dict(type='sprite.style',args=dict(actor=actor,tint_bypass=op==0x92))])
            elif op==0x97:
                # US800c16f4 waits for contact, stops horizontal travel and
                # turns both source sprites toward each other (80023124).
                target=context.get('context',{}).get('target')
                if target is None:raise ValueError('Contact facing needs the original target.')
                self.dynamic_controllers.add(identifier)
                emit(barrier=dict(type='actor.motion_wait',args=dict(actor=actor,component='ground_clearance',comparison='lte',value=0,**(dict(outside_surface_contact=True) if context.get('terrain_contact') else {}))))
                target_path=context.get('target_path');key=str(step);emit()
                transitions=[]
                for candidate in self.geometry if target_path else (str(target),):
                    transition=dict(automatic=True,commands=[dict(type='actor.motion',args=dict(actor=actor,velocity_x=0,velocity_z=0)),dict(type='actor.face_actor',args=dict(actor=actor,target=candidate)),dict(type='actor.face_actor',args=dict(actor=candidate,target=actor))],to=str(step))
                    if target_path:transition['when']=dict(path=list(target_path),value=candidate)
                    transitions.append(transition)
                nodes[key]['transitions']=transitions
            elif op==0xec and data[pc]==0x61:
                # 800b4070 (three bytes): op C2 (800c1674) with the offset's side chosen by the target core (+74).
                # Both set Y one unit above the floor (+04 = (+84-1)<<16), the goal +a0..a4 = (target X + side *
                # trunc(n*scale(+2c)/4096), 0, target Z) and launch with 800ba768. C2 negates the offset unless the
                # caster's mirror bit +ac&4 is set; ec 61 does that only while the target's integer X (+02) equals
                # its formation home X (800c3eb0 + 28*slot + 0e, slot = +a8>>30 | (+ac&3)<<2, written from the
                # formation layout at 800880f0): left of home the offset is negated, right of it kept.
                value=struct.unpack_from('<b',data,pc+1)[0];pc+=2
                target=context.get('context',{}).get('target')
                if target is None:raise ValueError('Target-side placement needs the original target.')
                offset=math.trunc(value*int(fixed_scale(state)*4096)/4096)/64
                target_path=context.get('target_path');key=str(step);emit();transitions=[]
                for candidate in self.geometry if target_path else (str(target),):
                    parameters=dict(actor=actor,ballistic=True,position_quantum=1/64,ground_destination=True,initial_vertical_step=True,integration='explicit',destination_from_actor=candidate,destination_y=0,destination_offset=[-offset,0,0],mirror_destination_x=True)
                    transition=dict(automatic=True,commands=[dict(type='actor.ground',args=dict(actor=actor)),dict(type='actor.offset',args=dict(actor=actor,offset=dict(x=0,y=1/64,z=0))),dict(type='actor.motion',args=parameters,args_from=dict(destination_side_reference=['battle_slots',candidate,'home']))],to=str(step))
                    if target_path:transition['when']=dict(path=list(target_path),value=candidate)
                    transitions.append(transition)
                nodes[key]['transitions']=transitions;self.dynamic_controllers.add(identifier)
            elif op==0x8c:
                # Kernel 8c (8001fd50, one byte): the angle from the object to its target core (+74), 80023124 on
                # both integer XZ positions, set as its heading (80021fe0, +32) and sprite direction (800223b0,
                # +80 and the mirror bit +ac&4). This is the caster half of op 97's facing (800c1760..800c17a4,
                # the same calls with the same operands), without 97's contact wait, stop or target turn.
                target=context.get('context',{}).get('target')
                if target is None:raise ValueError('Target facing needs the original target.')
                target_path=context.get('target_path');key=str(step);emit();transitions=[]
                for candidate in self.geometry if target_path else (str(target),):
                    transition=dict(automatic=True,commands=[dict(type='actor.face_actor',args=dict(actor=actor,target=candidate))],to=str(step))
                    if target_path:transition['when']=dict(path=list(target_path),value=candidate)
                    transitions.append(transition)
                nodes[key]['transitions']=transitions;self.dynamic_controllers.add(identifier)
            elif op==0x96:
                self.cancellable_owners.add(owner)
                emit(effects=[dict(op='add',path=generation,value=1)])
            elif op==0xba:
                mode_value=data[pc]&7;pc+=1
                state['semi_mode']=mode_value
                blend={0:'mix',1:'mix',2:'add',3:'subtract',4:'add',5:'mix',6:'add',7:'subtract'}[mode_value]
                # PS1 ABR0 averages foreground and background. Treating this
                # as an opaque native mix turns smoke into solid grey chunks.
                state['opacity']=0.5 if mode_value in (1,5) else 0.25 if mode_value==4 else 1.0
                if state.get('dynamic_color'):emit([dict(type='sprite.style',args=dict(actor=actor,blend=blend,opacity=state['opacity']),args_from={name:own+['display_color',str(index)] for index,name in enumerate(('red','green','blue'))})])
                else:emit([dict(type='sprite.style',args=dict(actor=actor,blend=blend,color=[value/(255 if mode==9 or state.get('motion_line') else 128) for value in state['color']]+[state['opacity']]))])
            elif op==0xad:
                restitution=data[pc]/256;pc+=1
                emit([dict(type='actor.physics',args=dict(actor=actor,restitution=restitution))])
            elif op==0xa8:
                angle=struct.unpack_from('<b',data,pc)[0]*math.tau/256;pc+=1
                emit([dict(type='actor.turn',args=dict(actor=actor,radians=angle))])
            elif op==0xa4:
                animation=struct.unpack_from('<b',data,pc)[0];pc+=1
                target=context.get('context',{}).get('target')
                if target is None or animation<0:raise ValueError('Untranslated target animation bank change.')
                for candidate in self.geometry if context.get('target_path') else (str(target),):self.target_animations.setdefault(str(candidate),set()).add(animation)
                emit([dict(type='actor.animation',args=dict(animation=animation),args_from=dict(actor=list(context['target_path']))) if context.get('target_path') else dict(type='actor.animation',args=dict(actor=str(target),animation=animation))])
            elif op in (0xcd,0xce,0xcf):
                packed=struct.unpack_from('<H',data,pc)[0];pc+=2
                if mode==9:continue # Rectangle tasks have no transform block.
                if packed&0x0e00:raise ValueError('Untranslated battle sprite subgroup rotation.')
                # Reflect source Y. Retail CD keeps X rotation's sign even
                # when mirrored; CE/CF use the inherited facing bit. The
                # bounded executable check covers this difference from Noah.
                value=packed&511;value=value-512 if value&256 else value
                axis={0xcd:'angle_x',0xce:'angle_y',0xcf:'angle'}[op]
                emit([dict(type='sprite.style',args=dict(actor=actor,mirror_angle=op!=0xcd,**{axis if packed&0x1000 else axis+'_delta':value*math.tau/512*(1 if op==0xce else -1)}))])
            elif op==0xeb:
                # Kernel sprite handler 800213dc adds twice the operand to the transform's z scale (+0a), as
                # e9/ea (80021374/800213a8) do for x (+06) and y (+08). Sprite pieces are flat quads (z = 0),
                # so the z scale moves no vertex and leaves the drawing unchanged.
                pc+=2
            elif op in (0xe9,0xea):
                value=struct.unpack_from('<h',data,pc)[0];pc+=2
                if mode==9:continue
                axis=0 if op==0xe9 else 1
                scale=(int(round(fixed_scale(state,axis)*4096))+value*2)&65535
                scale=scale-65536 if scale>=32768 else scale
                delta=scale/4096-state['axes_scale'][axis]
                state['axes_scale'][axis]=scale/4096
                emit([dict(type='sprite.style',args=dict(actor=actor,**{'scale_x_delta' if op==0xe9 else 'scale_y_delta':delta}))])
            elif op in (0xb5,0xe7):
                value=struct.unpack_from('<b' if op==0xb5 else '<h',data,pc)[0]
                pc+=1 if op==0xb5 else 2
                if mode==9:continue
                scale=value*256 if op==0xb5 else (int(round(fixed_scale(state)*4096))+value*2)&65535
                scale=scale-65536 if scale>=32768 else scale
                state['scale']=scale/4096;state['axes_scale']=[state['scale']]*3
                emit([dict(type='sprite.style',args=dict(actor=actor,scale=state['scale']))])
            elif op in (0xf1,0xf2):
                values=list(data[pc:pc+3]);pc+=3
                if state.get('dynamic_color'):
                    paths=[own+['color_bytes',str(index)] for index in range(3)]
                    self.dynamic_controllers.add(identifier)
                    effects=[]
                    for path,value in zip(paths,values):
                        if op==0xf1:
                            effects.append(dict(op='set',path=path,value=value));continue
                        delta=value-256 if value&128 else value
                        if delta==0:continue
                        # Saturation is one bounded arithmetic operation. The
                        # source byte plus signed byte cannot overflow 32 bits;
                        # clamp before narrowing to the stored unsigned channel.
                        effects.append(dict(op='math',path=path,operator='add',value=delta,minimum=0,maximum=255,bits=8,signed=False))
                    effects.extend(dict(op='copy',path=own+['display_color',str(index)],value_path=path,scale=1/(255 if mode==9 or state.get('motion_line') else 128)) for index,path in enumerate(paths))
                    emit([dict(type='sprite.style',args=dict(actor=actor,opacity=state['opacity']),args_from={name:own+['display_color',str(index)] for index,name in enumerate(('red','green','blue'))})],effects)
                    continue
                if op==0xf2:
                    values=[value-256 if value&128 else value for value in values]
                    values=[max(0,min(255,old+delta)) for old,delta in zip(state['color'],values)]
                state['color']=values
                emit([dict(type='sprite.style',args=dict(actor=actor,color=[value/(255 if mode==9 or state.get('motion_line') else 128) for value in values]+[state['opacity']]))])
            elif op in (0xa9,0xaa,0xab):
                value=struct.unpack_from('<b',data,pc)[0];pc+=1
                offset=dict(x=0,y=0,z=0);offset[{0xa9:'x',0xaa:'y',0xab:'z'}[op]]=int(value*fixed_scale(state))/64*(-1 if op==0xaa else 1)
                emit([dict(type='actor.offset',args=dict(actor=actor,offset=offset,**(dict(mirror_x=True) if op==0xa9 else {})))])
            elif op in (0xc0,0xc1):
                magnitude=data[pc];pc+=1
                effects=[]
                effects.extend([dict(op='random',path=own+['radius'],seed_path=['random_seed'],maximum=32767),dict(op='math',path=own+['radius'],operator='bit_and',value=255,bits=32),dict(op='copy',path=own+['radius'],value_path=own+['radius'],scale=magnitude/256,rounding='floor'),dict(op='copy',path=own+['radius'],value_path=own+['radius'],scale=fixed_scale(state),rounding='floor'),dict(op='copy',path=own+['radius'],value_path=own+['radius'],scale=1/64)])
                for name in (('heading','pitch') if op==0xc1 else ('heading',)):
                    effects.extend([dict(op='random',path=own+[name],seed_path=['random_seed'],maximum=32767),dict(op='math',path=own+[name],operator='bit_and',value=4095,bits=32),dict(op='copy',path=own+[name],value_path=own+[name],scale=math.tau/4096)])
                effects.append(dict(op='set',path=own+['position'],value=dict(x=0,y=0,z=0)))
                effects.append(dict(op='orbit',path=own+['position'],origin_path=own+['position'],heading_path=own+['heading'],pitch_path=own+['pitch'],distance_path=own+['radius']))
                emit([dict(type='actor.offset',args=dict(actor=actor),args_from=dict(offset=own+['position']))],effects)
            elif op==0xc4:
                spread=data[pc];pc+=1
                effects=[dict(op='random',path=own+['random'],seed_path=['random_seed'],maximum=32767),dict(op='math',path=own+['random'],operator='bit_and',value=255,bits=32),dict(op='copy',path=own+['random'],value_path=own+['random'],scale=spread/256,rounding='floor'),dict(op='copy',path=own+['rotation','z'],value_path=own+['random'],scale=math.tau/256,offset=-(spread//2)*math.tau/256)]
                emit([dict(type='actor.motion',args=dict(actor=actor),args_from=dict(velocity_rotation=own+['rotation']))],effects)
            elif op==0xac:
                spread=data[pc];pc+=1
                effects=[dict(op='random',path=own+['random'],seed_path=['random_seed'],maximum=32767),dict(op='math',path=own+['random'],operator='bit_and',value=255,bits=32),dict(op='copy',path=own+['random'],value_path=own+['random'],scale=spread/256,rounding='floor'),dict(op='copy',path=own+['heading'],value_path=own+['random'],scale=math.tau/256,offset=-(spread//2)*math.tau/256)]
                emit([dict(type='actor.turn',args=dict(actor=actor),args_from=dict(radians=own+['heading']))],effects)
            elif op==0x8a:
                emit([dict(type='actor.motion',args=dict(actor=actor,velocity_x=0,velocity_z=0))]+([dict(type='sprite.style',args=dict(actor=actor,strip_speed=0))] if state.get('strip') else []),
                     [dict(op='set',path=own+['move_speed'],value=0),dict(op='set',path=own+['motion_speed'],value=0)])
            elif op==0xec and data[pc]==0x0e and state.get('polar') is not None:
                # 800b4b84 -> 80021fe0 -> 80022974: the heading (+32) and +0c / +14 from the move speed, which a polar
                # placement reads as radius and roll: both must be set again before the frame ends.
                angle=data[pc+1]*math.tau/256;pc+=2;state['polar'].update(x=False,z=False)
                emit([dict(type='actor.face',args=dict(actor=actor,radians=angle))])
            elif op==0xec and data[pc]==0x0e:
                angle=data[pc+1]*math.tau/256;pc+=2
                emit([dict(type='actor.face',args=dict(actor=actor,radians=angle)),dict(type='actor.motion',args=dict(actor=actor,velocity_z=0,local=True,integration='explicit'),args_from=dict(velocity_x=own+['motion_speed']))])
            elif op==0xec and data[pc]==0x30:
                anchor=data[pc+1];pc+=2
                emit([dict(type='sprite.style',args=dict(actor=actor,pivot_from_drawing_anchor=anchor))])
            elif op==0xe8 and data[pc]==0x4b:
                selector=data[pc+1];pc+=2
                if selector&128:
                    address=state.get('data_window',-len(data)-128)+(selector&127);identity=(bank,address)
                    if not 0<=address<len(data):raise ValueError('Missing angle operand window.')
                    if identity not in self.shared_locals:
                        values=self.world.setdefault('_shared',dict(bytes=[]))['bytes'];self.shared_locals[identity]=len(values);values.append(data[address])
                    operand=dict(value_path=['battle_effects','_shared','bytes',str(self.shared_locals[identity])])
                else:
                    address=stack_pointer+selector
                    if not 0<=address<16 or stack_values[address] is None:raise ValueError('Missing angle stack operand.')
                    operand=stack_values[address]
                emit([dict(type='sprite.style',args=dict(actor=actor),args_from=dict(angle_delta=own+['rotation','z']))],effects=[dict(op='copy' if 'value_path' in operand else 'set',path=own+['move_operand'],**operand),dict(op='math',path=own+['move_operand'],operator='bit_and',value=255,bits=8,signed=True),dict(op='copy',path=own+['rotation','z'],value_path=own+['move_operand'],scale=-math.tau/4096)])
            elif op==0x90 or op==0xc3 and data[pc] in (0x68,0x69):
                # Frame-set selection. A party attack drawing (bank `character.N`) starts on its sprite's alternate
                # set (+44 = +4c, +b0 bit 400h set by 800245d8, +af = the negated action, see primary_frame). Op 90
                # (800210f0) switches to the primary set (+48) when the current set is not it and clears bit 400h,
                # else to +4c and sets it. C3 68 (800b3fa8) selects +4c when the signed +af is negative, else +48;
                # C3 69 (800b3f88) selects the set bit 400h names. 800222bc rebuilds only when the set changes.
                # A child copies +44 and +48 from its creator (80023e74..80023e88) but not +4c, +af (cleared by
                # 80023804) or bit 400h, so in a child only op 90 away from the alternate set is determined.
                # Other banks run on their primary set (+44 = +48, +af below 80h, bit 400h clear: see the stores
                # listed below); there C3 68 / C3 69 change nothing and op 90 would select an unset +4c.
                kind=op if op==0x90 else data[pc]
                if op==0xc3:pc+=1
                party_attack=isinstance(sprite_bank,str) and sprite_bank.startswith('character.')
                if not party_attack:
                    # Every Battle store to +af writes a pose below 80h (800b93f8, 800b946c, 800b99ec: 11h/1ch,
                    # 800bfe14: status icons, 800c1448: 3fh) and the word stores to +ac (800b4540, 800b4b30, 800b5998,
                    # 800b90dc, 800bb508, 800bf838, 800c002c, 800c1c74) change only its low bits.
                    if kind==0x90 or state.get('primary_frames'):raise ValueError(f'Untranslated battle effect opcode {op:02x} at {start:#x}: owner={identifier} following={data[pc:pc+6].hex()}.')
                elif parent is None:
                    if kind==0x90:state['primary_frames']=not state.get('primary_frames')
                    elif kind==0x68:state['primary_frames']=False
                    # C3 69: bit 400h always names the current set here, so nothing changes.
                elif kind==0x90 and not state.get('primary_frames'):state['primary_frames']=True
                else:raise ValueError(f'Untranslated child frame-set selection {kind:02x} at {start:#x}: owner={identifier}.')
            elif op==0xc3 and data[pc]==4:
                pc+=1;state.pop('grapple',None);key=str(step);emit();transitions=[]
                for candidate,roots in state.pop('grapple_roots',{}).items():
                    transitions.append(dict(automatic=True,when=dict(path=list(context['target_path']),value=candidate),commands=[dict(type='actor.detach',args=dict(actor=root)) for root in sorted(roots)],to=str(step)))
                transitions.append(dict(automatic=True,to=str(step)));nodes[key]['transitions']=transitions;self.dynamic_controllers.add(identifier)
            elif op==0xe8 and data[pc]==0x17:
                # Battle 800c136c: e8 runs c3 sub-operation 17h (800b4988) on the byte 8001fba4 resolves from the
                # selected local: the velocity is multiplied by that signed byte over 64, as ec 17 does immediately.
                selector=data[pc+1];pc+=2
                if selector&128:
                    address=state.get('data_window',-len(data)-128)+(selector&127);identity=(bank,address)
                    if not 0<=address<len(data):raise ValueError('Missing velocity scale operand window.')
                    if identity not in self.shared_locals:
                        values=self.world.setdefault('_shared',dict(bytes=[]))['bytes'];self.shared_locals[identity]=len(values);values.append(data[address])
                    operand=dict(value_path=['battle_effects','_shared','bytes',str(self.shared_locals[identity])])
                else:
                    address=stack_pointer+selector
                    if not 0<=address<16 or stack_values[address] is None:raise ValueError('Missing velocity scale stack operand.')
                    operand=stack_values[address]
                self.world[identifier].setdefault('velocity_scale',0.0)
                emit([dict(type='actor.motion',args=dict(actor=actor),args_from=dict(velocity_scale=own+['velocity_scale']))],effects=[dict(op='copy' if 'value_path' in operand else 'set',path=own+['move_operand'],**operand),dict(op='math',path=own+['move_operand'],operator='bit_and',value=255,bits=8,signed=True),dict(op='copy',path=own+['velocity_scale'],value_path=own+['move_operand'],scale=1/64)])
            elif op==0xec and data[pc]==0x17:
                value=struct.unpack_from('<b',data,pc+1)[0];pc+=2
                emit([dict(type='actor.motion',args=dict(actor=actor,velocity_scale=value/64))])
            elif op==0xec and data[pc]==3:
                packed=data[pc+1];pc+=2;state['grapple']=(packed&15,packed>>4)
                target=context.get('context',{}).get('target')
                if target is None:raise ValueError('A drawing attachment needs its source target.')
                key=str(step);emit();transitions=[]
                for candidate in self.geometry if context.get('target_path') else (str(target),):
                    if int(candidate)>=3:continue
                    transition=dict(automatic=True,commands=[dict(type='actor.attach',args=dict(actor=candidate,target=actor,axes=['x','y'],follow=False,target_drawing_anchor=packed&15,subject_drawing_anchor=packed>>4))],to=str(step))
                    if context.get('target_path'):transition['when']=dict(path=list(context['target_path']),value=candidate)
                    transitions.append(transition)
                nodes[key]['transitions']=transitions;self.dynamic_controllers.add(identifier)
            elif op==0xe3:
                target_header=start+struct.unpack_from('<h',data,pc)[0];pc+=2
                recipient=str(context.get('context',{}).get('target',''))
                # Gear bodies use their mecha controller, not the retired
                # on-foot sprite VM. E3 only replaces that sprite header.
                recipients=[candidate for candidate,body in self.geometry.items() if not body.get('rig') or body.get('mixed')] if context.get('target_path') else [recipient] if not self.geometry.get(recipient,{}).get('rig') or self.geometry[recipient].get('mixed') else []
                if not recipients:continue
                profiles=[int(key.rsplit('.',1)[1]) for key in self.sources if isinstance(key,str) and key.startswith('party.base.')]
                key=str(step);emit();transitions=[]
                for candidate in recipients:
                    banks=[(f'party.base.{profile}',profile) for profile in profiles] if int(candidate)<3 else [(self.geometry[candidate].get('drawing_bank'),None)]
                    if not banks or any(drawing_bank not in self.sources for drawing_bank,profile in banks):raise ValueError('Target drawing replacement requires its installed sprite bank.')
                    for drawing_bank,profile in banks:
                        # The Combo flag (800c4928, F8 kind 8) is global: the replaced target program sees the attacker's.
                        replacement=self.on_foot_action(drawing_bank,candidate,context['context']['origin'],0,0,reaction=True,profile=profile,dynamic_target=True,custom_program=(bank,target_header),grapple=(actor,*state['grapple']) if 'grapple' in state else None,combo=context.get('combo'))
                        if 'grapple' in state:state.setdefault('grapple_roots',{}).setdefault(candidate,set()).add(replacement['actor'])
                        generation=['battle_effects','_pool','reaction.'+candidate,'generation']
                        conditions=[dict(path=['battle_slots',candidate,'mounted'],value=False)]
                        if context.get('target_path'):conditions.append(dict(path=list(context['target_path']),value=candidate))
                        if profile is not None:conditions.append(dict(path=['battle_slots',candidate,'character_id'],value=profile))
                        transitions.append(dict(automatic=True,when={'all':conditions},effects=[dict(op='add',path=generation,value=1),dict(op='add',path=replacement['request'],value=1)],to=str(step)))
                transitions.append(dict(automatic=True,to=str(step)))
                nodes[key]['transitions']=transitions;self.dynamic_controllers.add(identifier)
            elif op==0xec and data[pc]==0x40:
                maximum=data[pc+1]*4*math.tau/4096;pc+=2
                emit([dict(type='actor.motion_steer',args=dict(actor=actor,radians=maximum,position_quantum=1/64,velocity_quantum=128*60/(65536*64),angle_quantum=math.tau/4096))])
            elif op==0xec and data[pc]==0x34:
                value=struct.unpack_from('<b',data,pc+1)[0];pc+=2
                gravity=-int(value*2*2)*32/(65536*64)*3600
                state['gravity']=gravity
                emit([dict(type='actor.motion',args=dict(actor=actor,acceleration=[0,gravity,0],integration='explicit'))])
            elif op==0xc3 and data[pc] in (0x06,0x07,0x41):
                kind=data[pc];pc+=1
                target=context.get('context',{}).get('origin' if kind==0x06 else 'target')
                if isinstance(target,bool) or not isinstance(target,(int,str)) or str(target) not in tuple(map(str,range(11))):raise ValueError('Battle target camera requires an explicit source slot.')
                if context.get('camera_mode')!='fit':raise ValueError('Battle target camera requires verified fitting mode.')
                target=str(target)
                from .battle_rules import BattleRulesCompiler
                args=deepcopy(BattleRulesCompiler.CAMERA_FIT_COMMAND['args'])
                if kind!=0x06 and context.get('target_camera_path'):emit([dict(type='camera.fit',args=args,args_from=dict(actors=['battle','attack_pair_camera_actors'] if kind==0x41 else list(context['target_camera_path'])))])
                else:
                    args['actors']={target:int(target)}
                    if kind==0x41:
                        origin=str(context['context']['origin']);args['actors'][origin]=int(origin)
                    emit([dict(type='camera.fit',args=args)])
            elif op==0xc3 and data[pc]==0x15:
                # Retail800b4a00 sets object flag 0x01000000. Drawing (80025308)
                # then skips the world-to-view matrix, and attachments that keep
                # their offset transform field points by it (80020a20). The
                # object therefore lives in the camera's frame. The engine's
                # camera frame is the view with Y and Z negated (world: Y only).
                pc+=1;state['camera_space']=True;state.pop('camera_point',None)
                if not any(command['type']=='actor.camera_space' for command in flow['end_commands']):
                    flow['end_commands'].insert(0,dict(type='actor.camera_space',args=dict(actor=actor,enabled=False)))
                emit([dict(type='actor.camera_space',args=dict(actor=actor,enabled=True))])
            elif op==0xf9 and data[pc]==0x1d:
                # 800b494c -> 800b6a7c -> battle module 801fc4c4 (model_fragments): the model task's primitives fly apart
                # from the object matrix it has now, and the task stops drawing the model (geometry pointers cleared).
                from . import model_fragments
                offset=pc+1+struct.unpack_from('<h',data,pc+1)[0];pc+=3
                if mode!=15:raise ValueError('Model fragments need a model task (render mode 15).')
                # With +3a set, 800b6a7c scales the record through 80022cac: not converted.
                if state.get('radius_scaled'):raise ValueError('Untranslated scaled model fragment record (task +3a).')
                placement=next(item for item in self.actors if item['id']==int(actor))
                key=next((key for key,index in self.model_offsets.items() if index==placement['model']),None)
                if key is None or key[0]!=bank:raise ValueError('Model fragments need the model this task built (F3).')
                tmd=data[key[1]:]
                if struct.unpack_from('<I',tmd,8)[0]!=1:raise ValueError('Model fragments of a TMD with several objects.')
                # 80022224 names the module from bits 6..11 of the bank's first halfword; 800beb04 loads it.
                module=(struct.unpack_from('<H',data)[0]>>6)&63
                if module==0 or not model_fragments.module_matches(self.disc.file(self.disc.dirs[14]+module)):raise ValueError(f'Unconverted battle module {module} for model fragments.')
                if not hasattr(self,'_fixed_math'):self._fixed_math=model_fragments.FixedMath(self.disc.executable())
                record=model_fragments.fragment_record(data,offset);centres=model_fragments.fragment_centres(tmd)
                speeds,spins=model_fragments.random_tables(record)
                geometry=self.model_contexts[bank].tmd_model(tmd,vertex_scale=1/64,primitive_indices=True)
                surfaces=[group['primitives'] for block in geometry['blocks'] for group in block['groups'] if group['vertices']]
                emit([dict(type='model.fragments',args=dict(actor=actor,surfaces=surfaces,centres=centres,directions=[self._fixed_math.launch_row(centre) for centre in centres],
                    unit=[1/64,-1/64,1/64],angle_scale=[-math.tau/4096,math.tau/4096,-math.tau/4096],gravity=record['gravity'],lifetime=record['lifetime'],speeds=speeds,spins=spins),
                    args_from=dict(seed=own+['random'])),dict(type='actor.visible',args=dict(actor=actor,visible=False))],
                    [dict(op='random',path=own+['random'],seed_path=['random_seed'],maximum=32767)])
            elif op==0xf9 and data[pc]==0x2d:
                # Retail800b48c4 -> 800b6930 stores the int16 triple at the
                # relative operand as the object's 16.16 position.
                if not state.get('camera_space'):raise ValueError('Unverified absolute world battle effect position.')
                offset=pc+1+struct.unpack_from('<h',data,pc+1)[0];pc+=3
                if not 0<=offset<=len(data)-6:raise ValueError('Battle effect position exceeds its bundle.')
                point=struct.unpack_from('<3h',data,offset);state['camera_point']=point
                emit([dict(type='actor.position',args=dict(actor=actor,position=dict(x=point[0]/64,y=-point[1]/64,z=-point[2]/64)))])
            elif op==0xec and data[pc]==0x4e:
                # Retail800b42f8 stops the sound that kernel B0 (8001fcfc)
                # started from the same sprite bank and number (8003a14c).
                sound=data[pc+1];pc+=2;asset=f'battle.sprite.{sound}'
                self.audio_requests.add(('sprite_sound',sound,'sound/'+asset))
                emit([dict(type='sound.stop',args=dict(asset=asset))])
            elif op==0xc3 and data[pc]==0x2f:
                # Cast the prepared ability. 800b4674 -> 800bf730 only stores the object in 800c3628; the battle
                # controller's tick (800b9f78, called every frame through 800bea80) clears it at 800b9fb4 and runs
                # 800b7e94 on the action's sprite 800c3e1c (800b8048 at 800b9900), not on the object. 800b7e94 binds
                # the resource last loaded into 800594f0 (the enemy's context-13 preparation, see
                # BattleEnemyCompiler.prepared_abilities) as frame set 8005a474 (80022224, pages 380h,100h and
                # palette row 1f4h; 800beb04 uploads its texture file), and because that set's flag (byte 1 bit 7 of
                # its frame table, 8001ee68) is set it spawns program 800c3df0 (= word >> 9) of the resource as a
                # child of the sprite drawing from that set (80023b84, the spawn E0/BD use). 800c0fac registers the
                # resource's seds/wds pair as the sound bank (+50) of both the child and the sprite, so the sprite's
                # later b9 sounds and the children it spawns afterwards (80023ea4 copies +50) use it too. 8003a89c
                # ramps the battle music (800c3e54) to 60h over 78h ticks and 800c35d4 records that; the action end
                # (800b8ebc, at 800b8f9c) ramps it back to 7fh over 50h ticks. 800d3350 / 800c35d4 / the stack
                # copy of the sprite's frame set have no other presentation consumer. With the flag clear 800b7e94
                # instead replaces the sprite's own frame set (+4c) and restarts it (800245d8 -1): not converted.
                pc+=1
                ability=context.get('prepared_ability')
                if parent is not None:raise ValueError(f'Battle effect c3 2f casts on the action sprite, not on a child task, at {start:#x}: owner={identifier}.')
                if ability is None:raise ValueError(f'Battle effect c3 2f at {start:#x} casts an ability resource the action never prepared: owner={identifier}.')
                resource,program=ability&511,ability>>9
                child_bank=f'ability.{resource}';resources=self.source(child_bank)
                if child_bank not in self.object_frame_sets:raise ValueError(f'Battle effect c3 2f casts ability resource {resource} into the sprite\'s own frame set (800b7fb4): not converted.')
                if program>=struct.unpack_from('<H',resources)[0]&63:raise ValueError('Missing original prepared ability program.')
                child_header=struct.unpack_from('<H',resources,2+program*2)[0]
                sound=dict(kind='ability_sound',ability=resource)
                child_context=dict(context,drawing_bank=child_bank,sound=sound,parent_completed=own+['completed'],parent_requested=own+['requested'])
                child_identifier=identifier+'.cast.'+str(step);child_path=['battle_effects',child_identifier]
                captured=[]
                if context.get('target_slot_path'):
                    captured=[dict(op='copy',path=child_path+['target_slot'],value_path=list(context['target_slot_path']))]
                    child_context.update(target_slot_path=child_path+['target_slot'],target_path=child_path+['target_actor'],target_extent_path=child_path+['target_extent'],target_height_path=child_path+['target_height'],target_camera_path=child_path+['target_camera'])
                child=self.controller(child_identifier,child_bank,child_header,actor,state,child_context)
                if captured:
                    self.world[child_identifier]['target_slot']=0
                    self.dynamic_controllers.add(child_identifier)
                child['flow']['enter_commands']=child['enter_commands']
                emit([dict(type='music.fade',args=dict(volume=0x60/127,ticks=0x78))],effects=captured+([dict(op='set',path=child['request'][:-1]+['parent_actor'],value=actor)] if self.actor_pool is not None else [])+[dict(op='copy',path=child['request'][:-1]+['move_speed'],value_path=own+['move_speed']),dict(op='add',path=child['request'],value=1)])
                context=dict(context,sound=sound);self.casting_roots.add(identifier)
                restore=dict(type='music.fade',args=dict(volume=1.0,ticks=0x50))
                if restore not in flow['end_commands']:flow['end_commands'].append(restore)
            elif op==0xc3 and data[pc]==0x48:
                # 800b433c changes the object matrix from S*R to R*S.
                pc+=1
                emit([dict(type='sprite.style',args=dict(actor=actor,scale_before_rotation=True))])
            elif op==0xc3 and data[pc]==0x08:
                # Retail800b6dc0 clears the optional per-subgroup transform
                # bank. Subgroup writers remain rejected, so this bank is
                # identically zero for every installed drawing.
                pc+=1
            elif op==0xc3 and data[pc]==0x64:
                # This flag changes draw ordering only. A controller that never
                # submits a drawing has no affected presentation; reject an
                # actual drawing until its depth policy has been converted.
                state['depth_order_requested']=True;state['radius_scaled']=True;pc+=1
            elif op==0xc3 and data[pc]==0x20:
                # 800b5dc4 stores frame number 1 at +34 (no composition: the drawn picture stays) and replaces the
                # task's update callback (+6c +8, 8001cd6c) with 800b5cc0: run the program (80023210), then place the
                # object at its destination (+a0) plus RotMatrix(0, +10 >> 13, +14 >> 13) (8003f738) applied to
                # (+0c >> 13, 0, 0) (80049cec), the radius scaled by +3a / 1024 when +3a is set (80022cac). The motion
                # registers are no longer integrated. tests/validate_polar_placement.py runs 800b5cc0.
                if mode==15:raise ValueError('Polar placement in a model task.')
                if state.get('radius_scaled') or state.get('depth_order_requested'):raise ValueError('Polar placement after C3 64 (800b4008 sets the radius scale +3a).')
                pc+=1;frame=1;state['polar']=dict(x=False,y=False,z=False)
                self.world[identifier].setdefault('polar',dict(x=0,y=0,z=0,radius=0,yaw=0,roll=0))
                reset=dict(type='actor.polar',args=dict(actor=actor,enabled=False))
                if reset not in flow['end_commands']:flow['end_commands'].append(reset)
            elif op==0xec and data[pc] in (0x28,0x2a,0x2b,0x21) and state.get('polar') is not None:
                # 800b46c0 (28: +0c = n << 8), 800b4790 (2a: +10 = n << 12), 800b47c0 (2b: +10 += n << 8) and 800b4728
                # (21: +14 = n << 12), n = trunc(byte * 16 * scale(+82) / 4096). Under C3 20 these registers are the
                # polar radius (+0c), yaw (+10) and roll (+14), each read >> 13 (800b5cc0).
                kind=data[pc];value=struct.unpack_from('<b',data,pc+1)[0];pc+=2
                scale=int(round(fixed_scale(state)*4096));increment=int(value*16*scale/4096)
                register,shift,add={0x28:('x',8,False),0x2a:('y',12,False),0x2b:('y',8,True),0x21:('z',12,False)}[kind]
                if add and not state['polar'][register]:raise ValueError('A polar register is changed before it is known.')
                state['polar'][register]=True;path=own+['polar',register]
                effects=[dict(op='math',path=path,operator='add',value=increment<<shift,bits=32,signed=True) if add else dict(op='set',path=path,value=((increment<<shift)+(1<<31))%(1<<32)-(1<<31))]
                derived={'x':'radius','y':'yaw','z':'roll'}[register]
                effects.append(dict(op='copy',path=own+['polar',derived],value_path=path,scale=1/8192,rounding='floor'))
                if all(state['polar'].values()):
                    emit([dict(type='actor.polar',args=dict(actor=actor,enabled=True,steps=4096,fixed_point_one=4096,axis_scale=[1/64,-1/64,1/64]),args_from=dict(radius=own+['polar','radius'],yaw=own+['polar','yaw'],roll=own+['polar','roll']))],effects)
                else:emit(effects=effects)
            elif op==0xc3 and data[pc]==0x1e:
                # 800b61b0 sets +34 (no drawing until a frame op clears it, as for C3 05), replaces the draw callback
                # (task +1c +8, 8001cd64) with 800b6004 and stores 40h (flat line) in the colour code +2b. 800b6004
                # draws a one-pixel line in colour +28 from the object's projected position (+2/+6/+a) to its
                # creator's (+70), linked at the object's own depth.
                if parent is None:raise ValueError('A line to the creator in a root drawing.')
                pc+=1;state['motion_line']=True;frame=1
                emit([dict(type='actor.visible',args=dict(actor=actor,visible=False)),dict(type='sprite.style',args=dict(actor=actor,color=[value/255 for value in state['color']]+[state['opacity']],motion_line_to_actor=parent,motion_line_reference_height=224,motion_line_quantum=1/64))])
                reset=dict(type='sprite.style',args=dict(actor=actor,motion_line_to_actor=''))
                if reset not in flow['end_commands']:flow['end_commands'].append(reset)
            elif op==0xc3 and data[pc]==0x05:
                if mode not in (4,9):raise ValueError('Unverified motion-line task layout.')
                pc+=1;state['motion_line']=True;frame=1
                emit([dict(type='actor.visible',args=dict(actor=actor,visible=False)),dict(type='sprite.style',args=dict(actor=actor,color=[value/255 for value in state['color']]+[state['opacity']],motion_line_seconds=2**12/60,motion_line_reference_height=224,motion_line_quantum=1/64))])
            elif op==0xc3 and data[pc]==0x55:
                pc+=1
                if context.get('camera_mode')!='fit':raise ValueError('Battle caster/group camera needs verified fitting mode.')
                from .battle_rules import BattleRulesCompiler
                emit([dict(type='camera.fit',args=deepcopy(BattleRulesCompiler.CAMERA_FIT_COMMAND['args']),args_from=dict(actors=['battle','attack_group_camera_mask']))])
            elif op==0xc3 and data[pc]==0x65:
                pc+=1
                if context.get('camera_mode')!='fit':raise ValueError('Battle group camera requires verified fitting mode.')
                path=context.get('camera_actors_path')
                if not isinstance(path,(list,tuple)) or not path or any(not isinstance(part,str) or not part for part in path):raise ValueError('Battle group camera requires an explicit live recipient path.')
                from .battle_rules import BattleRulesCompiler
                args=deepcopy(BattleRulesCompiler.CAMERA_FIT_COMMAND['args']);args['allow_empty']=True
                emit([dict(type='camera.fit',args=args,args_from=dict(actors=list(path)))])
            elif op==0xc3 and data[pc]==0x67:
                pc+=1
                if self.clock_path is None:raise ValueError('Battle camera wait requires the actor clock.')
                if context.get('camera_mode')!='fit':raise ValueError('Battle camera wait requires verified fitting mode.')
                self.dynamic_controllers.add(identifier)
                emit(barrier=dict(type='camera.wait',args=dict(components=['eye','target'],fit_tolerance=4/64,clock='actors')))
            elif op==0xc3 and data[pc]==0x56:
                pc+=1
                enabled=getattr(self.sprites.get(bank),'battle_attack_voice_enabled',None)
                if enabled is False:continue
                character=context.get('voice_character');slot=context.get('context',{}).get('origin')
                if enabled is not True or not isinstance(character,int) or not 0<=character<=16 or slot is None or not 0<=int(slot)<11:raise ValueError('Battle attack voice requires an explicitly enabled character and source slot.')
                from .battle_assets import BattleAssetImporter
                number=BattleAssetImporter.BATTLE_VOICE_FILES[character];asset=f'battle.sprite.{number}'
                self.audio_requests.add(('sprite_sound',number,'sound/'+asset))
                voices=['battle_effects','_voices'];self.world.setdefault('_voices',dict(enabled=True,seen=0));bit=1<<int(slot)
                self.dynamic_controllers.add(identifier)
                key=str(step);emit()
                nodes[key]['transitions']=[dict(automatic=True,when={'all':[dict(path=voices+['enabled'],value=True),{'not':dict(path=voices+['seen'],op='mask',value=bit)}]},effects=[dict(op='math',path=voices+['seen'],operator='bit_or',value=bit,bits=16,signed=False)],commands=[dict(type='sound.play',args=dict(asset=asset,channel=-1,channels=list(range(7))))],to=str(step)),dict(automatic=True,to=str(step))]
            elif op==0xc3 and data[pc]==0x1c:
                pc+=1
                emit([dict(type='actor.motion',args=dict(actor=actor,local=False,position_quantum=1/64),args_from=dict(speed_toward_destination=own+['motion_speed']))])
            elif op==0xc3 and data[pc]==0x2c:
                if mode!=15:raise ValueError('The ordinary model draw callback requires a model task.')
                # US800b6438 installs draw callback80025a88. The prepared F3
                # model already uses the shared world-space model renderer.
                pc+=1
            elif op==0xc3 and data[pc]==0x25:
                if bank!='ability.6':raise ValueError('Unconverted custom drawing module.')
                # Retail module3, 801fc6fc: sixteen repetitions of the
                # current drawing, anchored at construction, scrolling by
                # m18 movement speed. Its update/draw use no game state.
                state['strip']=True;pc+=1
                emit([dict(type='sprite.style',args=dict(actor=actor,repeat_x=16,world_space=True,strip_quantum=1/64))])
            elif op==0xc3 and data[pc]==0x0c:
                pc+=1
                emit([dict(type='sprite.style',args=dict(actor=actor,align_velocity_3d=True))])
            elif op==0xec and data[pc]==0x4a:
                angle=struct.unpack_from('<b',data,pc+1)[0]*math.tau/4096;pc+=2
                emit([dict(type='sprite.style',args=dict(actor=actor,angle_y_delta=angle))])
            elif op==0xc3 and data[pc]==0x53:
                pc+=1;frame_flip_x=frame_flip_y=False
                emit([dict(type='sprite.style',args=dict(actor=actor,transform_mirror=False))])
            elif op==0xc3 and data[pc]==0x09:
                pc+=1
                emit([dict(type='actor.turn',args=dict(actor=actor,radians=math.pi)),dict(type='actor.motion',args=dict(actor=actor,velocity_scale=-1))])
            elif op==0xc3 and data[pc]==0x0f:
                pc+=1
                emit([dict(type='sprite.style',args=dict(actor=actor,angle=0,mirror_angle=False,transform_mirror=False))])
            elif op==0xc3 and data[pc]==0x23:
                pc+=1
                emit([dict(type='actor.face_point',args=dict(actor=actor,motion_destination=True))])
            elif op==0xc3 and data[pc] in (0x35,0x36):
                # C3 35 (800b483c) / C3 36 (800b4848) set / clear +3c bit 08000000h: per-subgroup ordering (see
                # SUBGROUP_LAYERS). Only the part drawer 8001e3d8 reads it, the draw callback of modes 0 and 14.
                kind=data[pc];pc+=1
                if kind==0x35 and mode not in (0,14):raise ValueError('Subgroup drawing order outside a part-drawn sprite task.')
                state['subgroup_depth']=kind==0x35
                emit([dict(type='sprite.style',args=dict(actor=actor,draw_layers=kind==0x35))])
                # 80023804 zeroes +3c in a new child: a pooled actor must not keep the bit for its next drawing.
                reset=dict(type='sprite.style',args=dict(actor=actor,draw_layers=False))
                if kind==0x35 and parent is not None and reset not in flow['end_commands']:flow['end_commands'].append(reset)
            elif op==0xc3 and data[pc] in (0x3b,0x3c):
                # C3 3B (800b4828) / C3 3C (800b4834) set / clear +3c bit 20000000h. Mode 0's draw callback 80025258
                # (mode 14 installs the same one) reads it at 800253c0: set, the drawing is linked at its creator's
                # (+70) ordering-table entry +2e, which the creator stored when it was drawn (800252ec / 800254bc),
                # instead of at its own depth plus bias (+30); the part drawer 8001e298 -> 8001e3d8 then links the
                # subgroups relative to that entry. 80023804 zeroes +3c in every new child, so a pooled actor drops
                # the binding at its end.
                kind=data[pc];pc+=1
                if mode not in (0,14):raise ValueError('Creator drawing order outside a part-drawn sprite task.')
                if parent is None:raise ValueError('Creator drawing order in a root drawing.')
                emit([dict(type='sprite.style',args=dict(actor=actor,depth_from_actor=parent if kind==0x3b else ''))])
                reset=dict(type='sprite.style',args=dict(actor=actor,depth_from_actor=''))
                if kind==0x3b and reset not in flow['end_commands']:flow['end_commands'].append(reset)
            elif op==0xc3 and data[pc]==0x3f:
                # 800b481c sets +3c bit 04000000h, the bit C3 1F (800b47f8) clears. Its one reader, the vertical
                # integrator 80022b2c, then skips the floor branch (the clamp at +84 and the bounce, 80022b7c..
                # 80022c64) and integrates Y freely (80022c68). Children start with it set (80023d10, 80024130).
                pc+=1
                emit([dict(type='actor.physics',args=dict(actor=actor,ground=False))])
            elif op==0xc3 and data[pc] in (0x0a,0x1f):
                kind=data[pc];pc+=1
                emit([dict(type='sprite.style',args=dict(actor=actor,align_velocity=True))] if kind==0x0a else [dict(type='actor.physics',args=dict(actor=actor,ground=True,collision=False))])
            elif op in (0xed,0xef):
                # Kernel ED/EF (80021a44/80021aa0) store the signed word as the object's whole X or Z position;
                # the other coordinates stay. In the camera frame the engine's Z is negated (see F9 2D).
                value=struct.unpack_from('<h',data,pc)[0];pc+=2
                axis='x' if op==0xed else 'z';coordinate=value/64*(-1 if op==0xef and state.get('camera_space') else 1)
                emit([dict(type='actor.position',args=dict(actor=actor,position=dict(x=coordinate if axis=='x' else 0,y=0,z=coordinate if axis=='z' else 0),axes=[axis]))])
            elif op==0xee:
                value=struct.unpack_from('<h',data,pc)[0];pc+=2
                offset=-math.trunc(value*int(fixed_scale(state)*4096)/4096)/64
                emit([dict(type='actor.ground',args=dict(actor=actor)),dict(type='actor.offset',args=dict(actor=actor,offset=dict(x=0,y=offset,z=0)))])
            elif op==0xcb:
                # Retail800c13e4 ->800b3658: camera tremor amplitude and
                # interpolation duration, with sign alternating every2 ticks.
                offset=pc+struct.unpack_from('<h',data,pc)[0];pc+=2
                x,y,z,ticks=data[offset:offset+4]
                emit([dict(type='camera.shake',args=dict(amplitude=[x/64,-y/64,z/64],ticks=ticks*2,pattern='alternate',period=2))])
            elif op==0xf9 and data[pc]==0x3d:
                # Retail 800b450c -> 800b4edc (4-byte instruction, table 8004fc40): MoveImage of the 8x8
                # halfwords at the drawing's first piece (u>>2 + page, v) to VRAM (0x3f0,0x1f0) and of 16
                # CLUT halfwords from (clut&0x3f, clut>>6) to (0x3f0,0x1ee). The ribbon of EC 01 samples them.
                if mode==15 or mode==9:raise ValueError('A ribbon texture capture needs a sprite drawing.')
                pc+=3;self.ribbon_swatches.add(self.ribbon_swatch(sprite_bank,frame))
            elif op==0xec and data[pc]==0x01:
                # Retail 800b4cb4: 8001fba4 resolves the operand byte, 800b572c starts the ribbon task
                # (update 800b5588, draw 800b56e4) on the object's owner. Its five control points are the
                # current frame's subgroups 1,2,3,5,6 (table 800c356c), x*scale>>13 (800b50d4), where the
                # sprite draw places the same subgroup at (x<<k)*scale>>12 (8001e520, k = object +0x40 bits
                # 8-12, the drawing scale this compiler keeps as state['scale']). Each update the head takes its point and the others move half way
                # (rounded toward zero) when the frame changes their targets. The draw callback runs
                # 800c08cc: spline weights (table at *800c3a68, GTE GPF sf=1, so four times the weighted
                # points) for kinds 0 and 4 over points 0-3 and 1-4, eight steps each, then point 4 itself.
                # 800b51b0 draws each segment as a POLY_FT4 of operand byte 0 pixels (0 -> 4, 800b57a8)
                # perpendicular to the screen direction, joined to the previous one, texture column
                # u=0xc0+n&7, v=0xf0..0xf7 of the captured swatch, colour 0xf0, semi-transparent with
                # ABR (mode-1)&3 of the object's mode byte, at OT depth +2 when operand byte n/8 is set
                # (behind the drawing) and -2 when clear.
                if mode not in (0,14):raise ValueError('A ribbon needs an ordinary sprite owner.')
                selector=data[pc+1];pc+=2
                if not selector&128:raise ValueError('Untranslated stack-local ribbon operand.')
                address=state.get('data_window',-len(data)-128)+(selector&127)
                if not 0<=address<len(data)-1:raise ValueError('Missing ribbon operand window.')
                if len(self.ribbon_swatches)!=1:raise ValueError('A ribbon needs exactly one captured swatch.')
                (swatch,stp),=self.ribbon_swatches
                paths=[]
                for offset in (0,1):
                    identity=(bank,address+offset)
                    if identity not in self.shared_locals:
                        values=self.world.setdefault('_shared',dict(bytes=[]))['bytes'];self.shared_locals[identity]=len(values);values.append(data[address+offset])
                    paths.append(['battle_effects','_shared','bytes',str(self.shared_locals[identity])])
                abr=(state.get('semi_mode',0)-1)&3 if state.get('semi_mode',0) else 0
                blend,opacity=('mix',0.5) if abr==0 else ('add',1.0) if abr==1 else ('subtract',1.0) if abr==2 else ('add',0.25)
                if not stp:blend,opacity='mix',1.0
                ribbon='ribbon.'+owner
                state['ribbon_layers']={(bank,address+offset):(ribbon,offset) for offset in (0,1)}
                emit([dict(type='sprite.ribbon',args=dict(id=ribbon,actor=actor,anchors=[1,2,3,5,6],samples=self.ribbon_samples(1/(2*state['scale'])),reference_height=224,texture=dict(width=8,height=8,rgba=swatch),columns=8,row_span=7/8,color=[240/128]*3+[opacity],blend=blend,snapped=1,follow=0.5,quantum=1/64,segments_per_layer=8,layer_depth=2/64),args_from=dict(width_byte=paths[0],layer_0=paths[0],layer_1=paths[1]))])
                if not any(command['type']=='sprite.ribbon.clear' and command['args']['id']==ribbon for command in flow['end_commands']):
                    flow['end_commands'].insert(0,dict(type='sprite.ribbon.clear',args=dict(id=ribbon)))
            elif op==0xc3 and data[pc]==0x02:
                # Retail 800b4d04: 8001d0a4 finds the owner's task running update 800b5588 and ends it.
                pc+=1;state.pop('ribbon_layers',None)
                emit([dict(type='sprite.ribbon.clear',args=dict(id='ribbon.'+owner))])
            elif op==0xf9 and data[pc]==0x3a:
                pc+=1;offset=pc+struct.unpack_from('<h',data,pc)[0];pc+=2
                red,green,blue,ticks,mode_value,weight=data[offset:offset+6]
                # 800b451c -> 800b3cd4: one shared task (800c3560) ramps its weight from the current one to this one
                # over ticks*2 frames (800b3b94) and gives slot 0 mode m and 32 - weight (800b3c74 -> 800a6444).
                # Mode 4 scales each colour by (32 - weight) / 32. Mode 3 moves each colour toward its own grey: the
                # stage palette's 15-bit entries (80025d4c, refreshed from 800d3604 each frame at 800a6b70) to
                # g + floor((c - g) * (32 - weight) / 32), g = (r + g + b) / 3 in 5-bit levels (GTE GPF at 80025f2c),
                # where a negative step is masked to its field (80025f44..80025f70) and its borrow ORs into the next
                # field's lowest bit (packed_borrow); and the background primitives' 8-bit colours (800a6884, mean at
                # 800a697c, step truncated toward zero). Mode 0 targets the colour itself plus the offsets (80025dd0, 800a6910), so with
                # zero offsets nothing changes while the weight still ramps. Colour offsets (non-zero r, g, b) and
                # modes 1 and 2 (half and quarter colour) are not converted.
                if (red,green,blue)!=(0,0,0) or mode_value not in (0,3,4) or weight>32 or ticks==0:raise ValueError(f'Untranslated geometry palette transform {(red,green,blue,ticks,mode_value,weight)}.')
                emit([dict(type='environment.tint',args=dict(weight=weight,ticks=ticks*2,**({3:dict(target='grey',levels=32,packed_borrow=True),0:dict(target='own')}.get(mode_value,{}))))])
            elif op==0xca:
                offset=pc+struct.unpack_from('<h',data,pc)[0];pc+=2
                red,green,blue,ticks,mode_value=data[offset:offset+5]
                if mode_value not in (0,1,2,3,4):raise ValueError(f'Untranslated battle effect fader {mode_value:#x} at {start:#x} in {identifier}.')
                emit([dict(type='screen.color_effect',args=dict(blend={0:'retain',1:'mix',2:'add',3:'subtract',4:'add'}[mode_value],color=[value/255 for value in (red,green,blue)],gain=.25 if mode_value==4 else 1,opacity=0.5 if mode_value==1 else 1.0,ticks=max(1,ticks>>1),release_when_zero=True,clock='actors' if self.clock_path is not None else 'presentation'))])
            else:raise ValueError(f'Untranslated battle effect opcode {op:02x} at {start:#x}: owner={identifier} following={data[pc:pc+6].hex()}.')
        else:raise ValueError('Unbounded battle effect program.')
        if polls:raise ValueError('A shared sprite polling loop never reaches its back jump.')
        nodes[str(step)]=dict(transitions=[dict(automatic=True,end='complete')])
        if parent is not None and mode not in (9,10,11,15) and approach is None:
            # Literal drawing runs are character animations, not per-frame
            # event controllers. Random setup, child spawns and variable waits
            # remain at their original source boundaries outside the clip.
            incoming={}
            for name,node in nodes.items():
                for transition in node['transitions']:
                    if 'to' in transition:incoming.setdefault(transition['to'],set()).add(name)
            for first in list(nodes):
                if first not in nodes or first.endswith('.waiting'):continue
                key=first;consumed=[];clock=0;drawings=None;frames=[[] for _ in range(5)];markers=[];deferred=[];frame_commands=0;terminal=None;destination=None;views=8
                while key in nodes and key not in consumed:
                    edge_list=nodes[key]['transitions']
                    if len(edge_list)!=1:break
                    edge=edge_list[0]
                    if not edge.get('automatic') or edge.get('when'):break
                    commands=edge.get('commands',[]);effects=edge.get('effects',[])
                    if effects:
                        # Private RGB bookkeeping can retire at the end of a
                        # finite drawing run. Tint itself advances on the native
                        # clip, including randomized initial colour and saturation.
                        denominator=128
                        copies=[dict(op='copy',path=own+['display_color',str(index)],value_path=own+['color_bytes',str(index)],scale=1/denominator) for index in range(3)]
                        if effects[-3:]!=copies or len(commands)!=1:break
                        command=commands[0]
                        sources={name:own+['display_color',str(index)] for index,name in enumerate(('red','green','blue'))}
                        if command.get('type')!='sprite.style' or command.get('args_from')!=sources or command.get('await') or set(command.get('args',{}))-{'actor','opacity'}:break
                        updates=effects[:-3];channels={};operation=None
                        for update in updates:
                            path=update.get('path',[])
                            if path[:-1]!=own+['color_bytes'] or path[-1] not in ('0','1','2') or path[-1] in channels or not isinstance(update.get('value'),int):operation=None;break
                            kind=update['op']
                            if kind=='math' and update==dict(op='math',path=path,operator='add',value=update['value'],minimum=0,maximum=255,bits=8,signed=False):kind='delta'
                            elif kind!='set' or set(update)!={'op','path','value'}:operation=None;break
                            if operation is not None and operation!=kind:operation=None;break
                            operation=kind;channels[path[-1]]=update['value']
                        if operation=='set' and len(channels)==3:
                            style=dict(color=[channels[str(index)]/denominator for index in range(3)]+[command['args'].get('opacity',1)])
                        elif operation=='delta' or not updates:
                            style=dict(color_delta=[channels.get(str(index),0)/denominator for index in range(3)],color_bounds=[0,255/denominator],opacity=command['args'].get('opacity',1))
                        else:break
                        commands=[dict(type='sprite.style',args=dict(actor=actor,**style))]
                    waits=[];accepted=True;next_drawings=drawings;next_markers=[];changes=0
                    for command in commands:
                        kind=command['type'];args=command.get('args',{})
                        if kind=='wait' and command.get('await') and not command.get('args_from') and isinstance(args.get('ticks'),int):waits.append(command);continue
                        if command.get('await') or command.get('args_from') or args.get('actor',actor)!=actor:accepted=False;break
                        if kind=='actor.animation':
                            name=args.get('name','')
                            if not name.startswith('frame.'):accepted=False;break
                            style=self.frame_styles.get(sprite_bank,{}).get(name)
                            if style is None:
                                if not name[6:].isdigit():accepted=False;break
                                style=dict(frame=int(name[6:]),ticks=1)
                            next_drawings=[dict(style[direction] if isinstance(style,list) else style) for direction in range(5)]
                            if any('events' in drawing or 'sequence' in drawing for drawing in next_drawings):accepted=False;break
                            views=self.frame_view_counts.get(sprite_bank,{}).get(name,views);changes+=1
                        elif kind in ('sprite.style','actor.turn','actor.offset','actor.visible'):
                            cue=deepcopy(command);cue['args'].pop('actor',None);next_markers.append(dict(tick=clock,type='command',command=cue))
                        else:accepted=False;break
                    if not accepted or len(waits)>1:break
                    after=edge.get('to');receipt=None;hold=0
                    if waits:
                        if next_drawings is None or after not in nodes:break
                        reply=nodes[after]['transitions']
                        if len(reply)!=1 or reply[0].get('action')!='event.complete' or reply[0].get('effects'):break
                        receipt=after;after=reply[0].get('to');hold=waits[0]['args']['ticks']
                        if hold<1:break
                    consumed.append(key)
                    if receipt is not None:consumed.append(receipt)
                    drawings=next_drawings;markers.extend(next_markers);deferred.extend(deepcopy(effects));frame_commands+=changes
                    if hold:
                        for direction in range(5):frames[direction].append(dict(drawings[direction],ticks=hold))
                        clock+=hold
                    if 'end' in edge:terminal=edge['end'];destination=None;break
                    destination=after
                    if after is None or incoming.get(after,set())-set(consumed):break
                    key=after
                if clock<2 or frame_commands<2 or any(not sequence for sequence in frames):continue
                # Without a timed final hold, leave the immediate trailing
                # commands outside the clip rather than delaying their output.
                if markers and markers[-1]['tick']>clock:continue
                payload=dict(sequence=frames,events=markers,view_count=views)
                clip='drawing.'+hashlib.sha256(json.dumps(payload,sort_keys=True,separators=(',',':')).encode()).hexdigest()[:20]
                self.frame_styles.setdefault(sprite_bank,{})[clip]=[dict(sequence=sequence,events=markers) for sequence in frames]
                self.frame_view_counts.setdefault(sprite_bank,{})[clip]=views
                waiting=first+'.drawing_wait'
                for old in consumed:
                    if old!=first:del nodes[old]
                nodes[first]=dict(transitions=[dict(automatic=True,commands=[dict(type='actor.animation',args=dict(actor=actor,name=clip)),dict(type='wait',args=dict(ticks=clock),**{'await':True})],to=waiting)])
                completion=dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',identifier]))
                if terminal is not None or deferred:
                    ending=first+'.drawing_end';ending_edge=dict(automatic=True,effects=deferred)
                    if terminal is not None:ending_edge['end']=terminal
                    else:ending_edge['to']=destination
                    nodes[ending]=dict(transitions=[ending_edge]);completion['to']=ending
                else:completion['to']=destination
                nodes[waiting]=dict(transitions=[completion])
                reset=dict(type='actor.animation',args=dict(actor=actor,name='idle'))
                if reset not in flow['end_commands']:flow['end_commands'].append(reset)
        if approach is not None:
            self.dynamic_controllers.add(identifier)
            self.world[identifier].update(approach_watch=0,approach_interrupt=0,approach_tick=0)
            flow['on_end'].append(dict(op='set',path=own+['approach_watch'],value=0))
        for approach in self.interruptions.get(identifier,[]):
            monitor=approach['monitor'];monitor_own=['battle_effects',monitor];self.world[monitor]=dict(completed=0)
            self.catalog.append(dict(id=monitor,auto_start=True,repeatable=True,journal_transitions=False,cancel_wait_on_end=True,
                when={'all':[dict(path=own+['approach_watch'],value=approach['index']),dict(path=own+['running'],op='ne',value_path=monitor_own+['completed'])]},
                sustain={'all':[dict(path=own+['approach_watch'],value=approach['index']),dict(path=own+['requested'],op='gt',value_path=own+['completed'])]},
                enter=[dict(op='copy',path=monitor_own+['completed'],value_path=own+['running'])],entry='wait',nodes={
                    'wait':dict(transitions=[dict(automatic=True,commands=[dict(type='actor.distance_wait',args=dict(actor=actor,motion_destination=True,radius=approach['radius'],**(dict(axes='xz') if approach['callback'] is None and not approach.get('spatial') else {}),comparison='lt',or_increasing=True,position_quantum=1/64),**{'await':True})],to='received')]),
                    'received':dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',monitor]),effects=[dict(op='set',path=own+['approach_interrupt'],value=1),dict(op='copy',path=own+['approach_tick'],value_path=self.clock_path,offset=1)],end='complete')]),
                }))
        if self.actor_pool is not None and parent is not None:
            # A pooled particle's parent is a spawn-time binding. Its immutable
            # native program can then be reused by other serialized attacks
            # without retaining a different graph for every parent actor ID.
            self.world[identifier]['parent_actor']=''
            commands=enter_commands+flow['end_commands']
            for node in nodes.values():
                for edge in node['transitions']:commands.extend(edge.get('commands',[]))
            for command in commands:
                args=command.get('args',{})
                for key in ('target','facing_from_actor','angle_from_actor','scale_from_actor','velocity_from_actor','depth_from_actor','motion_line_to_actor'):
                    if args.get(key)==parent:
                        command.setdefault('args_from',{})[key]=own+['parent_actor'];args.pop(key)
        flow['enter_commands']=enter_commands
        if self.actor_pool is not None and parent is None:self.pool_ordinals=prior_ordinals
        return dict(actor=actor,flow=flow,enter_commands=enter_commands,request=own+['requested'])

    def sound_command(self,sound,operand,primary):
        """The sound.play command of sprite sound b0 / b9 (or c8 b9 / e8 4f) with this operand, and its audio request."""
        kind=sound.get('kind')
        if kind=='character_sound' and sound.get('character') in range(11):
            asset=f'character.{sound["character"]}.{operand}';number=sound['character']*256+operand
        elif kind=='ability_sound':asset=f'ability.{sound["ability"]}.{operand}';number=sound['ability']*256+operand
        elif kind=='sprite_sound':asset=f'battle.sprite.{operand}';number=operand
        else:raise ValueError('Untranslated battle sprite sound bank.')
        self.audio_requests.add((kind,number,'sound/'+asset))
        parameters=dict(asset=asset,channel=7 if primary else -1)
        if not primary:parameters['channels']=list(range(7))
        return dict(type='sound.play',args=parameters)

    def resolve_live_sounds(self):
        """Bind each indexed sound read of a shared data-window byte to the values the compiled drawings store there.

        The byte starts at its bundle value and only the compiled drawings' literal stores (df, e6, and the zero
        e6 writes after its byte) change it, so those values are every value the read can see. An addition (d6)
        to the byte leaves it unbounded and stays rejected. One value plays its sound as a constant.
        """
        for read in self.live_sounds:
            identity=read['identity'];values={read['initial'],*self.stored_locals.get(identity,())}
            if -1 in values:raise ValueError(f'A shared drawing sound operand changed by an addition needs live conversion: bank={identity[0]} address={identity[1]:#x} owner={read["owner"]}.')
            edge=read['node']['transitions'][0];edge['commands']=[command for command in edge['commands'] if command['type']!='compiler.live_sound']
            if len(values)==1:edge['commands']=[self.sound_command(read['sound'],read['initial'],read['primary'])]+edge['commands'];continue
            path=['battle_effects','_shared','bytes',str(self.shared_locals[identity])]
            read['node']['transitions']=[dict(edge,when=dict(path=path,value=value),commands=[self.sound_command(read['sound'],value,read['primary'])]+edge['commands']) for value in sorted(values)]+[edge]
            self.dynamic_controllers.add(read['identifier'])
        self.live_sounds=[]

    def link_timelines(self):
        """Merge each finite effect tree into one native timed program.

        Children retain independent actor physics. Their authored waits and
        spawn times become absolute offsets in their root's timeline, avoiding
        a separate VM-sized flow for every fading particle. Argument snapshots
        preserve the value bound at each original native command boundary.
        """
        from copy import deepcopy
        self.resolve_live_sounds()
        definitions={flow['id']:flow for flow in self.catalog}
        linked=[];linked_ids=set()
        for root in self.roots:
            family={root};pending=[root]
            while pending:
                identifier=pending.pop()
                for node in definitions[identifier]['nodes'].values():
                    for edge in node['transitions']:
                        for operation in edge.get('effects',[]):
                            path=operation.get('path',[])
                            if operation['op']=='add' and path[:1]==['battle_effects'] and path[-1]=='requested' and path[1] not in family:
                                family.add(path[1]);pending.append(path[1])
            # Reusing drawing actors does not require independent controller
            # graphs. Retain graph scheduling for actual dynamic/cancellation
            # boundaries; pooled RNG must also retain its source task order.
            pooled_boundary=self.actor_pool is not None and (definitions[root].get('sustain') or definitions[root].get('end_when') or any(operation.get('op')=='random' for identifier in family for operations in [definitions[identifier].get('enter',[]),definitions[identifier].get('on_end',[])]+[edge.get('effects',[]) for node in definitions[identifier]['nodes'].values() for edge in node['transitions']] for operation in operations))
            if pooled_boundary or family&self.dynamic_controllers or self.owner_by_identifier.get(root) in self.cancellable_owners:
                if self.clock_path is None:raise ValueError('Runtime-valued battle effects require the actor clock.')
                # Random durations and color saturation are native graph
                # branches, not fixed timeline offsets. Keep this finite tree
                # as native flows and put every wait on the same actor clock.
                for identifier in definitions:
                    if identifier not in family or identifier in linked_ids:continue
                    linked_ids.add(identifier)
                    flow=deepcopy(definitions[identifier]);deadline=['battle_effects',identifier,'deadline']
                    self.world[identifier]['deadline']=0
                    for node in flow['nodes'].values():
                        for edge in node['transitions']:
                            waits=[command for command in edge.get('commands',[]) if command['type']=='wait' and command.get('await',False)]
                            if not waits:continue
                            if len(waits)!=1:raise ValueError('Multiple barriers at one retained sprite boundary.')
                            wait=waits[0];edge['commands'].remove(wait)
                            effects=edge.setdefault('effects',[])
                            effects.append(dict(op='copy',path=deadline,value_path=self.clock_path,offset=wait['args'].get('ticks',0)))
                            if wait.get('args_from'):
                                effects.append(dict(op='math',path=deadline,operator='add',bits=32,signed=False,value_path=wait['args_from']['ticks']))
                            flow['nodes'][edge['to']]['transitions']=[dict(automatic=True,when=dict(path=self.clock_path,op='gte',value_path=deadline),to=flow['nodes'][edge['to']]['transitions'][0]['to'])]
                    linked.append(flow)
                continue
            bins={}
            command_serial=0
            def schedule(identifier,clock,main=False):
                nonlocal command_serial
                flow=definitions[identifier]
                key=flow['entry']
                enter_effects=[] if main else [operation for operation in flow['enter'] if operation.get('path')!=['battle_effects',identifier,'running']]
                entries=[(enter_effects,flow.get('enter_commands',[]))]
                visited=set()
                while True:
                    for operations,commands in entries:
                        bucket=bins.setdefault(clock,dict(effects=[],commands=[]))
                        for operation in operations:
                            path=operation['path']
                            if operation['op']=='add' and path[:1]==['battle_effects'] and path[-1]=='requested':
                                schedule(path[1],clock)
                            else:bucket['effects'].append(deepcopy(operation))
                        for original in commands:
                            if original.get('await',False):raise ValueError('A battle effect timeline contains a dynamic presentation barrier.')
                            command=deepcopy(original)
                            bound={}
                            for name,path in command.get('args_from',{}).items():
                                storage=['battle_effects',root,'bound',str(command_serial),name]
                                # A record operand (a velocity rotation) is captured whole, so its storage has the record's shape.
                                source=self.world.get(path[1]) if path[:1]==['battle_effects'] and len(path)==3 else None
                                shape=source.get(path[2]) if isinstance(source,dict) else None
                                self.world[root].setdefault('bound',{}).setdefault(str(command_serial),{})[name]=dict(x=0,y=0,z=0) if isinstance(shape,dict) and set(shape)=={'x','y','z'} else 0
                                bucket['effects'].append(dict(op='copy',path=storage,value_path=path))
                                bound[name]=storage
                            if bound:command['args_from']=bound
                            bucket['commands'].append(command)
                            command_serial+=1
                    if key in visited:raise ValueError('An effect tree cannot be flattened across a native graph cycle.')
                    visited.add(key)
                    edges=flow['nodes'][key]['transitions']
                    if len(edges)!=1:raise ValueError('An effect tree has dynamic native branches.')
                    edge=edges[0]
                    commands=[]
                    delay=0
                    for command in edge.get('commands',[]):
                        if command['type']=='wait' and command.get('await',False):delay+=command['args']['ticks']
                        else:commands.append(command)
                    entries=[(edge.get('effects',[]),commands)]
                    if 'end' in edge:
                        ending=[operation for operation in flow.get('on_end',[]) if main or operation.get('path')!=['battle_effects',identifier,'completed']]
                        entries.append((ending,flow.get('end_commands',[])))
                        # Emit the final node and cleanup at this same clock.
                        bucket=bins.setdefault(clock,dict(effects=[],commands=[]))
                        for operations,commands in entries:
                            bucket['effects'].extend(deepcopy(operations))
                            bucket['commands'].extend(deepcopy(commands))
                        return clock
                    key=edge['to']
                    if delay:
                        # Emit everything before the wait before moving the
                        # authored clock; the private receipt node adds no time.
                        bucket=bins.setdefault(clock,dict(effects=[],commands=[]))
                        for operations,commands in entries:
                            bucket['effects'].extend(deepcopy(operations))
                            bucket['commands'].extend(deepcopy(commands))
                        entries=[]
                        clock+=delay
            schedule(root,0,True)
            # A snapshot is necessary only when a later write in this same
            # clock bucket overlaps the argument. Other commands can bind the
            # original field directly without persistent temporary storage.
            for bucket in bins.values():
                captures={tuple(operation['path']):(index,operation) for index,operation in enumerate(bucket['effects']) if operation['op']=='copy' and operation['path'][:3]==['battle_effects',root,'bound']}
                discard=set()
                for command in bucket['commands']:
                    for name,path in command.get('args_from',{}).items():
                        capture=captures.get(tuple(path))
                        if capture is None:continue
                        index,operation=capture
                        source=tuple(operation['value_path'])
                        later=[tuple(write[key]) for write in bucket['effects'][index+1:] for key in ('path','seed_path') if key in write]
                        if any(source[:len(write)]==write or write[:len(source)]==source for write in later):continue
                        command['args_from'][name]=operation['value_path'][:]
                        discard.add(index)
                bucket['effects']=[operation for index,operation in enumerate(bucket['effects']) if index not in discard]
            flow=deepcopy(definitions[root])
            flow['nodes']={}
            flow['entry']='0'
            flow.pop('enter_commands',None)
            # The root counter is retired at its authored end above, while
            # this combined program waits for the last remaining child.
            flow['on_end']=[]
            flow.pop('end_commands',None) # Already scheduled at the authored root end.
            if self.clock_path is not None:
                self.world[root].update(clock_start=0,deadline=0)
                flow['enter'].append(dict(op='copy',path=['battle_effects',root,'clock_start'],value_path=self.clock_path))
            previous=0
            for index,(clock,bucket) in enumerate(sorted(bins.items())):
                key=str(index)
                emit=key+'.emit' if clock>previous else key
                if clock>previous:
                    if self.clock_path is not None:
                        flow['nodes'][key]=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=['battle_effects',root,'deadline'],value_path=['battle_effects',root,'clock_start'],offset=clock)],to=key+'.waiting')])
                        flow['nodes'][key+'.waiting']=dict(transitions=[dict(automatic=True,when=dict(path=self.clock_path,op='gte',value_path=['battle_effects',root,'deadline']),to=emit)])
                    else:
                        flow['nodes'][key]=dict(transitions=[dict(automatic=True,commands=[dict(type='wait',args=dict(ticks=clock-previous),**{'await':True})],to=key+'.waiting')])
                        flow['nodes'][key+'.waiting']=dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',root]),to=emit)])
                # Consecutive literal style writes share one source instant;
                # only their final combined state can reach the renderer. Keep
                # motion-derived angles and bound values as ordering barriers.
                commands=[]
                for command in bucket['commands']:
                    plain=command['type']=='sprite.style' and not command.get('args_from') and set(command['args'])<={'actor','blend','color','scale','angle'}
                    if plain and commands:
                        prior=commands[-1]
                        if prior['type']=='sprite.style' and not prior.get('args_from') and set(prior['args'])<={'actor','blend','color','scale','angle'} and prior['args']['actor']==command['args']['actor']:
                            prior['args'].update(command['args'])
                            continue
                    commands.append(command)
                # A presentation batch holds at most 256 commands (FlowPresentationBatch); a larger instant continues
                # through automatic edges in the same tick, after the instant's effects.
                chunks=[commands[start:start+256] for start in range(0,len(commands),256)] or [[]]
                for part,chunk in enumerate(chunks):
                    edge=dict(automatic=True,effects=bucket['effects'] if part==0 else [],commands=chunk)
                    if part+1<len(chunks):edge['to']=f'{emit}.part.{part+1}'
                    elif index+1<len(bins):edge['to']=str(index+1)
                    else:edge['end']='complete'
                    flow['nodes'][emit if part==0 else f'{emit}.part.{part}']=dict(transitions=[edge])
                previous=clock
            linked.append(flow)
        if self.actor_pool is not None:linked.extend(flow for flow in definitions.values() if flow['id'].endswith('.pool_release'))
        for flow in linked:
            own=['battle_effects',flow['id']]
            for interruption in self.interruptions.get(flow['id'],[]):flow.setdefault('interrupts',[]).append(dict(when={'all':[dict(path=own+['approach_watch'],value=interruption['index']),dict(path=own+['approach_interrupt'],value=1),dict(path=self.clock_path,op='gte',value_path=own+['approach_tick'])]},effects=[dict(op='set',path=own+['approach_watch'],value=0)],to=interruption['entry']))
        linked.extend(definitions[interruption['monitor']] for approaches in self.interruptions.values() for interruption in approaches)
        self.catalog=linked

    def finalize(self,program,*,compact_identifiers=True,stable_identifiers=False):
        """Prune private storage and publish compact native program identifiers.

        This pass runs offline. Random writes retain their seed effects, parent
        dictionary reads retain all child values, and unrecognized mutations
        remain intact. Completion receipts and global busy counters are untouched.
        """
        symbols={}
        def rename(value):
            if isinstance(value,list):return [rename(item) for item in value]
            if isinstance(value,dict):return {symbols.get(key,key):item if key=='message' else rename(item) for key,item in value.items()}
            return symbols.get(value,value) if isinstance(value,str) else value
        if self.actor_pool is not None:
            # Serialized attacks/travel and their children can reuse an
            # identical native program on the same pooled actor. Commands,
            # initial data, owner, timing and descendant references must all
            # match after self-ID rebinding. Reactions retain independent
            # request envelopes: a new hit can interrupt a running reaction.
            # Different live particle actors never share mutable storage.
            aliases={};canonical={};discard=set()
            for flow in reversed(program['catalog']):
                identifier=flow['id']
                if identifier not in self.world:continue
                if identifier in self.roots and not identifier.startswith(('battle.movement.','battle.playback.')):continue
                symbols=dict(aliases);symbols[identifier]='@self'
                key=hashlib.sha256(json.dumps([rename(flow),rename(self.world[identifier])],sort_keys=True,separators=(',',':')).encode()).digest()
                if key in canonical:
                    aliases[identifier]=canonical[key];discard.add(identifier)
                    if identifier in self.roots:discard.add(identifier+'.pool_release')
                else:canonical[key]=identifier
            symbols=aliases
            program['catalog']=rename([flow for flow in program['catalog'] if flow['id'] not in discard])
            self.world=rename({key:value for key,value in self.world.items() if key not in discard})
            for section in ('actions','battle_reactions','battle_clips','battle_event_links','cases'):
                if section in program:program[section]=rename(program[section])
        catalog=program['catalog']
        def predicates(condition):
            result=[]
            if not isinstance(condition,dict):return result # A constant condition reads no state.
            if 'all' in condition or 'any' in condition:
                for child in condition.get('all',condition.get('any',[])):result.extend(predicates(child))
            elif 'not' in condition:result.extend(predicates(condition['not']))
            else:
                if condition.get('scope','world')=='world' and condition.get('path'):result.append(tuple(condition['path']))
                if condition.get('value_path'):result.append(tuple(condition['value_path']))
            return result
        groups=[]
        commands=[]
        conditions=[]
        for flow in catalog:
            groups.extend((flow.get('enter',[]),flow.get('on_end',[])))
            commands.extend(flow.get('enter_commands',[])+flow.get('end_commands',[]))
            conditions.extend((flow.get('when',{}),flow.get('pause_when',{}),flow.get('sustain',{})))
            conditions.extend(ending.get('when',{}) for ending in flow.get('end_when',[]))
            conditions.extend(interrupt['when'] for interrupt in flow.get('interrupts',[]))
            groups.extend(interrupt.get('effects',[]) for interrupt in flow.get('interrupts',[]))
            for node in flow['nodes'].values():
                for edge in node['transitions']:
                    groups.append(edge.get('effects',[]))
                    commands.extend(edge.get('commands',[]))
                    conditions.append(edge.get('when',{}))
        while True:
            reads=set()
            for condition in conditions:reads.update(predicates(condition))
            for command in commands:reads.update(tuple(path) for path in command.get('args_from',{}).values())
            for group in groups:
                for operation in group:
                    for key in ('value_path','seed_path','origin_path','heading_path','pitch_path','distance_path'):
                        if key in operation and not (key=='value_path' and operation.get('scope','world')=='facts'):reads.add(tuple(operation[key]))
            # These load-bound views dereference the captured participant; the
            # underlying address must survive pruning with its derived reads.
            reads.update(path[:-1]+('target_slot',) for path in tuple(reads) if len(path)==3 and path[0]=='battle_effects' and path[2] in ('target_actor','target_extent','target_height','target_camera') and path[1] in self.world and 'target_slot' in self.world[path[1]])
            private={path for path in reads if path[:1]==('battle_effects',)}
            prefixes={path[:length] for path in private for length in range(len(path)+1)}
            removed=0
            for group in groups:
                kept=[]
                for operation in group:
                    path=tuple(operation.get('path',[]))
                    if path[:1]==('battle_effects',) and operation['op'] in ('set','copy','add','math','orbit') and path not in prefixes and not any(path[:length] in private for length in range(len(path)+1)):removed+=1
                    else:kept.append(operation)
                group[:]=kept
            if not removed:break
        needed=set(private)
        for group in groups:
            for operation in group:
                path=tuple(operation.get('path',[]))
                if path[:1]==('battle_effects',):needed.add(path)
        # Vector registers have one typed shape even when only one component
        # is read by a source instruction. Keep that load-boundary shape.
        needed.update(path[:3] for path in tuple(needed) if len(path)>=4 and path[2] in ('position','rotation'))
        needed_prefixes={path[:length] for path in needed for length in range(len(path)+1)}
        def retain(value,path):
            if any(path[:length] in needed for length in range(len(path)+1)):return value
            if isinstance(value,dict):return {key:retain(item,path+(key,)) for key,item in value.items() if path+(key,) in needed_prefixes or any((path+(key,))[:length] in needed for length in range(len(path)+2))}
            return value
        self.world=retain(self.world,('battle_effects',))
        # Scratch fields have fixed typed owners. Pool reuse retains those
        # records; pruning applies only to unused installed operands, never to
        # a live object whose fields would need recreating at the next spawn.
        program['world']['battle_effects']=self.world
        if program.get('source',{}).get('native_combat'):
            # Drawing programs are an immutable library. Record their exact
            # transitive inputs so the campaign can bind only its live party's
            # profiles, including the original pool-release/approach observers.
            indexes={flow['id']:index for index,flow in enumerate(catalog)}
            dependencies=[set() for _ in catalog]
            for index,flow in enumerate(catalog):
                pending=[flow]
                while pending:
                    value=pending.pop()
                    if isinstance(value,dict):pending.extend(value.values())
                    elif isinstance(value,list):pending.extend(value)
                    elif isinstance(value,str) and value in indexes and indexes[value]!=index:dependencies[index].add(indexes[value])
                # Observers: the pool release and the approach monitors (.approach, then .approach.2, ...).
                for suffix in ('.pool_release','.approach',*(f'.approach.{order}' for order in range(2,17))):
                    companion=indexes.get(flow['id']+suffix)
                    if companion is not None:dependencies[index].add(companion)
            program['battle_dependencies']=[sorted(edges) for edges in dependencies]
        if compact_identifiers:
            # One bijection changes references, never graph behavior. Retain the
            # readable source names in the developer symbol map. Shared library
            # IDs must not change when another formation adds/removes a flow.
            symbols={flow['id']:('b'+hashlib.sha256(flow['id'].encode()).hexdigest()[:16] if stable_identifiers else f'b{index}') for index,flow in enumerate(catalog)}
            for identifier in self.world:
                if identifier not in symbols and identifier not in ('_voices','_owners','_pool','_shared'):symbols[identifier]='p'+hashlib.sha256(identifier.encode()).hexdigest()[:16] if stable_identifiers else f'p{len(symbols)}'
            if len(set(symbols.values()))!=len(symbols):raise ValueError('Native battle identifier collision.')
            for key in ('catalog','actions','world','battle_reactions','battle_clips','battle_event_links','cases'):
                if key in program:program[key]=rename(program[key])
            program.setdefault('source',{})['symbols']={short:original for original,short in symbols.items()}


    def install(self,destination,*,document=None):
        destination=Path(destination)
        assets={}
        if self.models:
            if document is None:raise ValueError('Modeled effects require their owning scene document.')
            first=len(document['models']);document['models'].extend(self.models)
            for actor in self.actors:
                if not actor['sprite'] and actor['model']>=0:actor['model']+=first
            for name,(bank,texture) in self.model_textures.items():
                filename=name+'.png';self.model_contexts[bank].textures[texture].save(destination/filename)
                key='graphics/'+name;assets[key]=dict(file=filename,sha256=hashlib.sha256((destination/filename).read_bytes()).hexdigest())
                document['textures'][name]=key
        for bank,sprite in self.sprites.items():
            name='battle-effect.'+self.asset_namespace+str(bank)
            if bank!='solid':sprite.frame(0)
            definition=dict(schema=1,pixel_size=1/64,frames={},animations={},loops={},motions={},events={},view_counts=self.frame_view_counts.get(bank,{}),**(dict(view_axis='world',mirror_positive=False) if bank in self.directional_banks else {}))
            for number,(image,metadata) in sprite.images.items():
                filename=f'{name}-frame-{number}.png'
                image.save(destination/filename)
                key='graphics/character.'+name+'.frame.'+str(number)
                assets[key]=dict(file=filename,sha256=hashlib.sha256((destination/filename).read_bytes()).hexdigest())
                definition['frames'][str(number)]=dict(asset=key,size=metadata['size'],offset=metadata['offset'],**{key:metadata[key] for key in ('source_extent','source_height','anchors','anchor_quantum') if key in metadata})
                if number in self.layered_frames.get(bank,{}):
                    layer_keys=[]
                    for index,layer in enumerate(self.layered_frames[bank][number]):
                        layer_file=f'{name}-frame-{number}-layer-{index}.png';layer.save(destination/layer_file)
                        layer_key=key+'.layer.'+str(index);layer_keys.append(layer_key)
                        assets[layer_key]=dict(file=layer_file,sha256=hashlib.sha256((destination/layer_file).read_bytes()).hexdigest())
                    definition['frames'][str(number)]['layers']=layer_keys
                for direction in range(5):
                    definition['animations'][f'frame.{number}.{direction}']=[dict(frame=number,ticks=1)]
                    definition['loops'][f'frame.{number}.{direction}']=True
            for direction in range(5):definition['animations'][f'idle.{direction}']=[dict(frame=0,ticks=1)]
            for style_name,sample in self.frame_styles.get(bank,{}).items():
                for direction in range(5):
                    drawing=dict(sample[direction] if isinstance(sample,list) else sample)
                    events=drawing.pop('events',None)
                    definition['animations'][f'{style_name}.{direction}']=drawing.pop('sequence',[drawing])
                    definition['loops'][f'{style_name}.{direction}']=events is None
                    if events is not None:definition['events'][f'{style_name}.{direction}']=events
            # Layers are drawn while the actor's draw_layers style (C3 35's bit) is set, not per animation.
            if self.layered_frames.get(bank):definition['drawing_layers']=deepcopy(self.SUBGROUP_LAYERS)
            filename='character-'+name+'.json'
            raw=(json.dumps(definition,separators=(',',':'))+'\n').encode()
            (destination/filename).write_bytes(raw)
            assets['character.'+name]=dict(file=filename,sha256=hashlib.sha256(raw).hexdigest())
        return assets
