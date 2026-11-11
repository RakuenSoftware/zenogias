"""Convert original battle arenas to native geometry and authored placements.

Model/texture format reference: Noah (MIT). The environment side-table layout
is also checked against the owned US loader at 0x801e7338..0x801e73a8.
"""
import hashlib
import json
import math
import numpy as np
from PIL import Image
from pathlib import Path
import struct
from .rig_assets import RigAssetImporter
from .battle_parties import BattleRoster,MountedPartyChoice,party_key,CAVE_FIELDS,ESCORT_FLAG,ESCORT_GUEST_CHARACTER,ESCORT_GUEST_GEAR,ESCORT_GUEST_RECORD,ESCORT_GUEST_SLOTS,halt_only_event,story_roster


class EnemyModelTextures(RigAssetImporter):
    """The VRAM an enemy set's sprite loader leaves behind, as the texture source of a model its programs bind.

    Effect f3 mode 15 binds a TMD from the enemy's own bundle; its primitives name a texture page and CLUT in
    VRAM, where the enemy loader has uploaded only the atlas strips. A primitive that reads outside them would
    show whatever else VRAM holds, so it is refused.
    """
    def __init__(self,words,loaded):
        self.texture_words=words;self.loaded=loaded;self.textures={};self.relocate=False

    def texture(self,status,clut,rect=None,*,layout=None):
        depth=(status>>7)&3;packing={0:4,1:2,2:1}.get(depth)
        tx,ty=(status&15)*64,((status>>4)&1)*256;px,py=(clut&63)*16,clut>>6
        u,v,width,height=rect if rect is not None else (0,0,256,256)
        if packing is None or py>=512 or not self.loaded[ty+v:ty+v+height,tx+u//packing:tx+(u+width-1)//packing+1].all() or depth<2 and not self.loaded[py,px:px+(16 if depth==0 else 256)].all():
            raise ValueError('An enemy model texture lies outside its uploaded sprite atlas.')
        return super().texture(status,clut,rect,layout=layout)


class BattleAssetImporter(RigAssetImporter):
    PARTY_SPRITE_FILES=(1,2,4,3,5,6,7,8,9,10,11)
    BATTLE_VOICE_FILES=tuple({9:2,10:6,8:15}.get(character,character)+0x52 for character in range(17))
    # Party sprite animations the battle program sets outside an action (tests/validate_battle_party_poses.py runs
    # the routines). 800b853c: a victory gives every party sprite whose animation is not the death animation 0x15
    # animation 0x18; an escape raises the fader (800b39c0(0x28, 2, ff, ff, ff)), gives them animation 5 and runs
    # 0x28 frames; a defeat poses nobody. Disc file 2615 801e6bdc..801e6c48: with entry mode 0 every party sprite
    # takes animation 0x17 when the battle loads. Both walk the sprite table 800ccb3c, which holds no Gear body.
    PARTY_POSES=dict(victory=0x18,escape=5,escape_frames=0x28,opening=0x17,opening_entry_mode=0,down=0x15)
    # The on-foot party sprite's animations a battle installs: stand, walk, the end poses and death. The opening
    # animation 0x17 is a drawing program instead (BattleEffectCompiler.party_opening, clip kind 'opening'): its
    # script records its own position as the destination (sprite op bc d8), moves up and back from it and jumps
    # down onto it (op 89).
    PARTY_SPRITE_ANIMATIONS=(0,1,PARTY_POSES['escape'],21,PARTY_POSES['victory'])

    @classmethod
    def party_pose_program(cls):
        return dict(victory=cls.PARTY_POSES['victory'],escape=cls.PARTY_POSES['escape'],escape_frames=cls.PARTY_POSES['escape_frames'])

    @staticmethod
    def gear_roster_models(roster):
        """The model each Gear entry of an enemy roster stands in, as the retail loader 801e6314 resolves it.

        The roster holds a count byte, the first texture column and twelve-byte entries from offset 8: control
        offset, model offset, a Gear byte (+8) and a byte (+11) the on-foot path alone stores. For a Gear entry
        the loader tests only the model word (801e6434): a word of 8 or more is a model, loaded for every
        combatant of that type. While loading entry n it also walks the later entries (801e64a8) and, for each
        Gear entry whose model word equals n, rewrites its local copy of every such combatant's type to n and
        counts it as a further instance of the same model (801e64ec). A Gear entry with a model word below 8
        therefore owns no resources: its combatants are drawn and animated with entry n's model and control
        data, while their type byte (800c3eb6 + slot * 0x1c) and with it their statistics, name and decisions
        stay their own. Reaching such an entry in its own turn ends the walk (801e66c8 advances the index but
        not the entry pointers), so nothing after it is loaded.

        Returns {entry index: index of the entry whose model and control it uses}.
        """
        if len(roster)<8 or not 1<=roster[0]<=8 or 8+roster[0]*12>len(roster):raise ValueError('Invalid battle model roster.')
        models={};ended=False
        for index in range(roster[0]):
            control,model,gear=struct.unpack_from('<2IB',roster,8+index*12)
            if not gear:
                if ended and model>=8:raise ValueError('Enemy roster entry follows a shared Gear entry and is never loaded.')
                continue
            if model>=8:
                if ended:raise ValueError('Enemy roster entry follows a shared Gear entry and is never loaded.')
                if not 8+roster[0]*12<=control<model<len(roster):raise ValueError('Invalid Gear resource offsets.')
                models[index]=index
            else:
                if model not in models or models[model]!=model:raise ValueError('Shared Gear roster entry does not name a loaded model.')
                models[index]=model;ended=True
        return models

    def enemy_gear_model(self,enemy_type):
        """The roster entry whose rig a mounted enemy type uses (see gear_roster_models)."""
        models=self.gear_roster_models(self.disc.file(self.disc.dirs[13]+self.configuration[0]*2+1))
        if enemy_type not in models:raise ValueError('Mounted enemy exceeds its original model roster.')
        return models[enemy_type]

    @property
    def party_characters(self):
        """The declared roster's members: the ordered party when mounted, the character library on foot."""
        return self.declared_roster().members

    def declared_roster(self):
        roster=getattr(self,'roster',None)
        if roster is None:raise ValueError('No story party is declared for this battle.')
        if isinstance(roster,MountedPartyChoice):raise ValueError('This battle fields a mounted party the player picks; it is linked once per ordering (install_party_choice).')
        return roster

    def assigned_gear(self,character):
        """The Gear linked for a character: the roster's, else the New Game assignment (state+26c+a0)."""
        roster=getattr(self,'roster',None)
        if isinstance(roster,MountedPartyChoice) and character in roster.pool:return roster.gear(self.disc,character)
        if isinstance(roster,BattleRoster) and character in roster.members:return roster.gear(self.disc,character)
        gear=self.disc.initial_campaign_state()['assigned_gears'][str(character)]
        if gear<0:raise ValueError('Mounted character has no assigned Gear.')
        return gear

    @property
    def escort(self):
        """Formation flag 0x10 (801e5384): party slot 0 fights beside two guest Gears (see battle_parties)."""
        return bool(self.configuration[1]&ESCORT_FLAG)

    def gear_slots(self):
        """(party slot, character, Gear) for every party slot that owns a Gear body in this battle.

        For a MountedPartyChoice linked per slot this is the first ordering, the default body of each slot; every
        other body a slot can hold is in slot_pilots().
        """
        if isinstance(getattr(self,'roster',None),MountedPartyChoice) and not self.escort:
            return tuple((slot,character,self.assigned_gear(character)) for slot,character in enumerate(self.roster.orderings()[0]))
        roster=self.declared_roster()
        if self.escort:
            # Only party slot 0 fights for the party; every slot is mounted (801e4120) and slots 1 and 2 are the
            # guests, character 10 in Gear 0x11, whatever the party holds.
            if not roster.mounted or len(roster.members)!=1 or roster.both_forms:raise ValueError('A guest-Gear formation fields exactly one mounted party member.')
            member=roster.members[0]
            return ((0,member,self.assigned_gear(member)),*((slot,ESCORT_GUEST_CHARACTER,ESCORT_GUEST_GEAR) for slot in ESCORT_GUEST_SLOTS))
        if not roster.mounted and roster.both_forms and roster.both_forms!=roster.members:raise ValueError('A party that boards during the battle beside on-foot members is not converted.')
        return tuple((slot,character,self.assigned_gear(character)) for slot,character in enumerate(roster.members if roster.mounted else roster.both_forms))

    # (character, row) of on-foot Deathblows whose converted drawing has been rendered and checked in a real
    # encounter: actors framed, camera outside the terrain. A row that converts but is not listed stays
    # uninstalled, so its X input is refused.
    # Fei 0 and 1: tests/ValidateDesert.cs --deathblows from the earned Dazil departure; Fei learns both rows in
    # the natural desert battles (801e3a78 unlocks) and the harness fires them with 1 AP + X and 1 AP + 1 AP + X.
    RENDER_VERIFIED_DEATHBLOWS=frozenset({(0,0),(0,1)})

    @staticmethod
    def install_foot_deathblows(effects,combat,profile,actor,target):
        """Mark the on-foot Deathblow rows whose record and every result drawing (0, 4, 5) convert as installed."""
        for kit in combat['party_attacks']:
            if kit['character']!=profile or kit['gear']>=0:continue
            for entry in kit.get('foot_deathblows',[]):
                # Decided once, against the first target drawn; the encounter's later targets compile strictly.
                if 'probed' in entry or kit['records'][entry['record']] is None or (profile,entry['row']) not in BattleAssetImporter.RENDER_VERIFIED_DEATHBLOWS:continue
                entry['probed']=True
                # Installs compile basics, then the installed rows in order: probe against that same history.
                earlier=[*range(7),*(other['animation'] for other in kit['foot_deathblows'] if other['installed'])]
                entry['installed']=effects.foot_action_convertible(profile,actor,target,entry['animation'],(0,4,5),preceding=earlier,profile=profile,destination_path=['battle','movement_goal'])

    # (character, ability) of on-foot techniques whose drawing has been rendered in a real encounter.
    # Fei 0 (Raijin) and 1 (Chi): tests/ValidateDesert.cs --chi / --techniques from the earned Dazil departure.
    RENDER_VERIFIED_TECHNIQUES=frozenset({(0,0),(0,1)})

    @staticmethod
    def technique_results(combat,profile,animation):
        """The result types an on-foot technique's drawing can be started with (FieldView finds it by the first).

        Physical records publish hit (0), critical (4) or miss (5); healing (80095690) always publishes 2.
        """
        kit=next(kit for kit in combat['party_attacks'] if kit['character']==profile and kit['gear']<0)
        technique=next(ability for ability in kit['techniques'] if ability['animation']==animation)
        operation=kit['records'][technique['record']]['operation']
        if operation=='physical':return (0,4,5)
        if operation=='healing':return (2,)
        raise ValueError(f'Unconverted on-foot technique result: character={profile} record={technique["record"]} operation={operation}.')

    def on_foot_technique(self,character,ability,records):
        """The technique entry of on-foot ability n: record 22+n, queued with drawing number 22+n."""
        index=22+ability;record=records[index*40:(index+1)*40]
        return dict(ability=ability,record=index,animation=index,cost=record[0x13],descriptor=struct.unpack_from('<H',record)[0],**self.on_foot_technique_drawing(character,index))

    def on_foot_technique_drawing(self,character,animation):
        """The effect resource and casting pose of an on-foot technique, from its queued drawing number.

        The drawing number is the technique's record index: 8008ae4c sets the chain [+2dch] to ability+17h,
        8008af58..8008af64 pass chain-1 (= record 22+ability) to 80085ccc, which stores it at 800d2c98, and
        8008aff4..8008b004 copy that byte into the drawing record (800c402f+48h*n) that the sprite step reads at
        800b9564 as its action. (Record byte 2 is not read on this path: Elly's records 22..37 hold 20..35, which
        would collide with her advanced Deathblows 18 and 19.) Only 80098d0c replaces 800d2c98 (with c2h, for
        800d2c9e bit 8000h).
        Retail 800b9978..800b99f4: an action animation of 16 or more is not a sprite program. The
        ability resource is (animation-16) plus the character's base (800c3630), and the caster plays
        pose 28 when that resource is below the character's threshold (800c3648, the deathblows) and
        pose 17 otherwise, before 800bf600 loads the resource.
        """
        from .xenogears_disc import unpack
        overlay=unpack(self.disc.file(self.disc.dirs[1]+14))
        if hashlib.sha256(overlay).hexdigest()!='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291':raise ValueError('Unverified technique resource table.')
        if not 0<=character<11 or not 16<=animation<256:raise ValueError('An on-foot technique needs an ability animation.')
        return self.technique_drawing(animation,*(struct.unpack_from('<h',overlay,address-0x8006faf0+character*2)[0] for address in (0x800c3630,0x800c3648)))

    @staticmethod
    def technique_drawing(animation,base,threshold):
        effect=animation-16+base
        if animation<16 or not 0<=effect<512:raise ValueError('Invalid technique ability resource.')
        return dict(effect=effect,prepare=28 if effect<threshold else 17)

    @staticmethod
    def preparation_clips(effects,combat,bank,actor):
        """The drawing an on-foot enemy's PrepareAbility action plays, as a pose clip (none without a preparation).

        Drawing action f4 (800b9420) stores 11h as the sprite's pose (+af); 800bf600 starts that program of the
        sprite's own bank (800245d8) and steps battle frames until its end callback 800bf5e8 counts 800c3ce8,
        while 800b7c34 loads the resource. The program is a drawing like an attack's (children, sounds), so it is
        compiled as one, without a result.
        """
        if not any(decision['source'].get('ability_ids') for decision in combat['decisions'] if decision['source']['slot']==actor):return []
        root=effects.on_foot_action(bank,actor,0,0x11,-1,destination_path=['battle','movement_goal'])
        return [dict(actor=actor,character=-1,animation=0x11,damage=-1,kind='pose',request=root['request'])]

    @staticmethod
    def enemy_attack_clips(effects,combat,bank,actor,target,animation,damage):
        """The attack drawing clips of an on-foot enemy animation, one per ability its decisions prepare before it.

        A drawing that casts (effect op c3 2f) plays the resource the action prepared (enemy context 13, see
        BattleEnemyCompiler.prepared_abilities), so each prepared ability is its own drawing and its clip names
        it; the encounter selects it by the ability its PrepareAbility action loaded. A drawing that does not
        cast is the same for every ability and stays one clip without one.
        """
        abilities=sorted({ability for decision in combat['decisions'] if decision['source']['slot']==actor for drawn,ability in decision['source'].get('prepared_abilities',()) if drawn==animation}) or [None]
        clips=[]
        for ability in abilities:
            root=effects.on_foot_action(bank,actor,target,animation,damage,destination_path=['battle','movement_goal'],ability=ability)
            if ability is not None and root['flow']['id'] not in effects.casting_roots:return [dict(request=root['request'])]
            clips.append(dict(request=root['request'],**({} if ability is None else dict(ability=ability))))
        return clips

    def halts_without_script(self):
        """True when the formation's event is only the OP20 halt of one actor (the tournament's event 32)."""
        from .xenogears_disc import unpack
        return halt_only_event(unpack(self.parts(self.disc.file(self.disc.dirs[32]))[self.configuration[3]*2]))

    # Event commands an on-foot encounter can run without a Gear linker.
    ON_FOOT_EVENT_COMMANDS=frozenset(('screen.color_effect','wait','camera.fit','camera.shake','music.fade','dialogue.portrait','dialogue.open','dialogue.wait','battle.field_return_mode'))

    def on_foot_event(self):
        """The formation's event program for an on-foot encounter, or None when it needs a linker that does not exist.

        The program is compiled against the encounter (`combat_events`). An on-foot encounter has no Gear,
        choreography or sprite linker, so every command of the program must be one the scene binds as it is;
        the tournament's event 32 (halt, OP25, the opening reveal and the closing fade) is such a program.
        """
        if not hasattr(self,'_on_foot_event'):
            from .battle_events import BattleEventCompiler
            roster=getattr(self,'roster',None);party=roster.members if roster is not None and len(roster.members)==1 else None
            try:
                program=BattleEventCompiler.from_disc(self.disc,self.field,self.battle,compact_invocations=True,combat_events=True,party=party)
                self.link_on_foot_event(program,party)
                kinds={command['type'] for flow in program['catalog'] for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])}
                self._on_foot_event=program if kinds<=self.ON_FOOT_EVENT_COMMANDS|{'actor.animation','compiler.sprite_travel'} else None
            except ValueError:self._on_foot_event=None
        return self._on_foot_event

    @staticmethod
    def link_on_foot_event(program,party):
        """Resolve the event's sprite requests against the on-foot encounter; returns the drawings they need.

        OP3A (thunk 801e9090 -> 801e818c) resolves its participant through 801e5a98 (a code below 0x10 is the
        party slot holding that character, 800d2d24[0..2], slot 0 when absent; 0x10 and up is battle slot
        code-13) and hands it to 801e9430, which takes sprite 800ccb3c[slot] and, for a nonnegative index,
        starts that animation of the sprite's own bank (800245d8). It installs only the end-of-animation
        callback 801e93e8 (clears the event's busy byte +0x804) and the standing index +0xb0 (1 for animation
        1, else -1), which only OP3E's arrival reads; nothing waits on it. With one declared party member
        the slot is static; a party that the live roster orders is not resolved here.
        """
        drawings=program.setdefault('source',{}).setdefault('event_drawings',{})
        for flow in program['catalog']:
            for node in flow['nodes'].values():
                for edge in node['transitions']:
                    for command in edge.get('commands',[]):
                        if command['type']!='battle.character_animation':continue
                        code,animation=command['args']['character'],command['args']['animation']
                        if animation<0:raise ValueError('An event attack-bank drawing (801e9430, negative index) has no on-foot link.')
                        if code>=0x10:
                            if not 3<=code-13<11:raise ValueError('Invalid battle-event participant.')
                            slot=code-13
                        elif party is not None and len(party)==1:slot=0
                        else:raise ValueError('An event sprite participant is chosen by the live party order.')
                        command.update(type='actor.animation',args=dict(actor=str(slot),animation=animation))
                        drawings.setdefault(str(slot),[])
                        if animation not in drawings[str(slot)]:drawings[str(slot)].append(animation)

    @staticmethod
    def event_sprite_travels(program):
        """Every OP3E/OP3F request of an on-foot event program, as (command, edge, flow, waiting node name)."""
        found=[]
        for flow in program['catalog']:
            for name,node in flow['nodes'].items():
                for edge in node['transitions']:
                    for command in edge.get('commands',[]):
                        if command['type']!='compiler.sprite_travel':continue
                        if 'actor' not in command['args']:raise ValueError('An event sprite participant is chosen by the live party order.')
                        if edge.get('to')!=name+'.waiting' or edge['commands']!=[command]:raise ValueError('Unexpected event sprite travel shape.')
                        found.append((command,edge,flow,name+'.waiting'))
        return found

    @staticmethod
    def link_event_sprite_travels(program,requests):
        """Replace each OP3E/OP3F request with the drawing it starts and the wait on its release.

        Retail 801e82dc (OP3E) and 801e83c0 (OP3F) mark the participant busy (event state +0x804), store the point
        in the sprite's target registers (+0xa0..+0xa4) and start the drawing with the end-of-animation callback
        801e93e8, which clears the busy byte; the instruction is executed again every slice and returns 9 only once
        the byte is clear. OP3F plays the jump (animation 3, 801e9694), released when its program ends. OP3E
        (801e95e4) turns to the point, plays the walk (animation 2) and starts the distance task (800bf7c8); the walk
        restarts through drawing op 82, which calls the callback first (800c1e5c), so the routine continues at the
        first walk cycle or, when the task stops the walk before that, when the walk's drawing ends.
        `requests` holds, per request in event_sprite_travels order, the drawing's request register.
        """
        travels=BattleAssetImporter.event_sprite_travels(program)
        if len(travels)!=len(requests):raise ValueError('Every event sprite travel needs its drawing.')
        steps=None
        for (command,edge,flow,waiting),request in zip(travels,requests):
            own=list(request[:-1]);args=command['args']
            point=[args['source_position'][0]/64,-args['source_position'][1]/64,args['source_position'][2]/64]
            edge['commands']=[]
            edge['effects']+=[dict(op='set',path=['battle','movement_goal',axis],value=value) for axis,value in zip('xyz',point)]+[dict(op='add',path=own+['requested'],value=1)]
            released=dict(path=own+['completed'],op='gte',value_path=own+['requested'])
            if args['turn']:released={'any':[released,{'all':[dict(path=own+['running'],value_path=own+['requested']),dict(path=own+['cycles'],op='gt',value=0)]}]}
            transition=flow['nodes'][waiting]['transitions'][0]
            if transition.get('action')!='event.complete':raise ValueError('Unexpected event sprite travel wait.')
            flow['nodes'][waiting]['transitions']=[dict(automatic=True,when=released,effects=transition.get('effects',[]),to=transition['to'])]

    # Halted events that are still installed without their program, and why.
    EVENTLESS={(2,2):'the opening needs OP42/OP43 (801e86d0/801e86f4, the party status window), and its closing OP24 (801e7700) chains into 2:0',
               (70,15):"the closing scene plays Calamity's Gear action 22, whose bone transform track (Gear opcode 1d) has no rig command"}

    def slot_pilots(self):
        """{party slot: ((character, Gear), ...)} of every body each mounted party slot can hold here."""
        roster=getattr(self,'roster',None)
        if isinstance(roster,MountedPartyChoice) and not self.escort:return roster.slot_pilots(self.disc)
        return {slot:((character,gear),) for slot,character,gear in self.gear_slots()}

    def rig_importers(self):
        # The Lahan nightmare formations keep the sound and auxiliary bank bindings their
        # scripted scenes were linked with; every other Gear roster is read from its own data.
        campaign=(self.field,self.battle) not in ((2,1),(2,2),(2,3))
        # Every Gear any party slot can hold (one rig per Gear, shared by the slots).
        bodies=[(None,None,gear) for gear in dict.fromkeys(gear for pilots in self.slot_pilots().values() for _,gear in pilots)]
        enemy=self.disc.file(self.disc.dirs[13]+self.configuration[0]*2+1)
        from .xenogears_disc import unpack
        overlay=unpack(self.disc.file(self.disc.dirs[1]+0x10-2))
        if hashlib.sha256(overlay).hexdigest()!='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291':raise ValueError('Unverified Battle party Gear table.')
        definitions=[]
        for _,character,gear in bodies:
            start=overlay[0x800c3508-0x8006faf0+gear*2]
            if not start:raise ValueError('The assigned party Gear has no original model bank.')
            identifier='battle-weltall' if gear==0 else f'battle-gear{gear}'
            definitions.append((identifier,self.disc.file(self.disc.dirs[41]+start-1),self.disc.file(self.disc.dirs[41]+start),(2,) if gear==0 else ()))
        # Combatants of a shared roster entry stand in the model of the entry it names (801e64a8).
        for index in sorted({self.enemy_gear_model(value&127) for value in self.configuration[8:16] if value&127!=127 and value&128}):
            auxiliary=() if campaign else ((221,) if self.battle==3 else ()) if index==0 else (220,226)
            control,model=struct.unpack_from('<2I',enemy,8+index*12)
            definitions.append((f'battle-enemy{index}',enemy[model:],enemy[control:],auxiliary))
        # Bone poses use the retail 30 Hz sample clock inside the battle's
        # 60 Hz native event timeline. Do not compensate for PS1 slowdown here.
        # Source OP43 faces the root using atan2(-dx,-dz): every Gear
        # shares the native -Z forward convention. The native +Z heading
        # therefore needs the same half-turn basis for allies and enemies.
        rigs={}
        for identifier,model,control,auxiliary in definitions:
            resource=self.rig_namespace+identifier.removeprefix('battle')
            rig=RigAssetImporter(self.disc,resource,model_data=model,animation_data=control,poses_only=True,animation_rate=30,presentation_rate=60,model_yaw=math.pi)
            # The native attack loader runs action26 before the approach. Its
            # OP04 selects the basic attack bank independently of event85.
            rig.base_sound_source={'battle-weltall':0,'battle-enemy0':1,'battle-enemy2':2,'battle-enemy1':3}.get(identifier)
            if identifier.startswith('battle-gear'):
                rig.base_sound_source=int(identifier.removeprefix('battle-gear'));rig.base_sound_name=identifier;rig.base_sound_kind='party_gear_sound'
            if campaign and identifier.startswith('battle-enemy'):
                rig.base_sound_source=4+self.configuration[0]*8+int(identifier.removeprefix('battle-enemy'))
                rig.base_sound_name=f'enemy{self.configuration[0]}.'+identifier
            actions=rig.parts(rig.data2[-2]);setup=actions[27]
            rig.basic_attack_bank=None
            if setup[:1]==bytes((4,)):
                if len(setup)!=8 or setup[4:]!=bytes.fromhex('03000000'):raise ValueError('Unverified Gear attack resource setup.')
                selector=struct.unpack_from('<H',setup,2)[0]
                if selector>16:raise ValueError('Invalid Gear attack resource selector.')
                rig.basic_attack_bank=overlay[0x800c3530-0x8006faf0+selector]+setup[1]
            elif not campaign or setup!=bytes.fromhex('03000000'):raise ValueError('Unverified Gear attack resource setup.')
            resources=set(auxiliary)
            if rig.basic_attack_bank is not None:resources.add(rig.basic_attack_bank)
            if campaign:
                setup=actions[30]
                if setup[:1]==bytes((4,)):
                    if setup[4:] not in (bytes.fromhex('0500030000007777'),bytes.fromhex('03000000')):raise ValueError('Unverified Gear event resource setup.')
                    selector=struct.unpack_from('<H',setup,2)[0]
                    if selector>16:raise ValueError('Invalid Gear event resource selector.')
                    resources.add(overlay[0x800c3530-0x8006faf0+selector]+setup[1])
            rig.auxiliary_data={index:self.disc.file(self.disc.dirs[42]+index-2) for index in resources}
            rigs[resource]=rig
        return rigs

    def event_context(self,rigs):
        """Battle geometry per slot. `party_choices` holds {slot: {Gear: geometry}} for each party slot that can
        hold more than one Gear (a MountedPartyChoice linked per slot); `actors` then has the default body."""
        actors={};choices={}
        party={slot:gear for slot,_,gear in self.gear_slots()}
        slots=tuple(party)+tuple(slot for slot in range(3,11) if self.configuration[slot+5]&127!=127)
        def body(slot,gear):
            layout=slot if slot<3 else self.configuration[24+slot-3]&127
            px,pz,ex,ez=struct.unpack_from('<4h',self.config,0x100+layout*8)
            x,z=(px,pz) if slot<3 else (ex,ez)
            rig=self.rig_namespace+(('-weltall' if gear==0 else f'-gear{gear}') if slot<3 else f'-enemy{self.enemy_gear_model(self.configuration[slot+5]&127) if self.configuration[slot+5]&128 else self.configuration[slot+5]&127}')
            if rig not in rigs:
                return dict(rig=None,position=dict(x=x/64,y=0,z=z/64),layout=layout,center=dict(x=(px+ex)/128,y=0,z=(pz+ez)/128),radius=0,height=0)
            definition=self.parts(rigs[rig].data1[3])[0]
            bounds=struct.unpack_from('<3h',definition,2)
            flags=struct.unpack_from('<H',definition,12)[0]
            scale=rigs[rig].scale
            return dict(rig=rig,position=dict(x=x/64,y=0,z=z/64),layout=layout,center=dict(x=(px+ex)/128,y=0,z=(pz+ez)/128),radius=int(bounds[0 if flags&8 else 2]*scale)/64,height=int(bounds[0]*scale)/64,extent=(int(bounds[0]*scale)>>1)/64)
        for slot in slots:actors[str(slot)]=body(slot,party[slot] if slot<3 else -1)
        for slot,pilots in self.slot_pilots().items():
            if len(pilots)>1:choices[str(slot)]={gear:body(slot,gear) for _,gear in pilots}
        points=[]
        for index in range(12):
            x,y,z=struct.unpack_from('<3h',self.config,0x47c+index*12)
            points.append(dict(x=x/64,y=-y/64,z=z/64))
        return dict(actors=actors,**(dict(party_choices=choices) if choices else {}),camera_points=points,camera_scale=struct.unpack_from('<h',self.config,0x344)[0]/4096,cinematic_without_damage_display=True)

    def enemy_decisions(self):
        """Convert this encounter's enemy turn routines, gated by live turn slot.

        The battle host supplies battle_slots (live rows/status/visibility),
        dispatches a selected turn, then consumes contexts when ready_slot is
        published. This installs decisions, not damage or a battle scheduler.
        """
        from .battle_enemy import BattleEnemyCompiler
        source=self.disc.file(self.disc.dirs[13]+self.configuration[0]*2)
        catalog=[];enemies={}
        for index,value in enumerate(self.configuration[8:16]):
            enemy_type=value&127
            if enemy_type==127:continue
            slot=index+3
            for program,phase in ((0,'turn'),(2,'reaction'),(3,'end_turn')):
                compiler=BattleEnemyCompiler.from_enemy_set(source,enemy_type,slot,program=program)
                if compiler is None:continue
                flow=compiler.compile()
                flow.update(repeatable=True,when=dict(path=['battle_ai',phase+'_slot'],value=slot),
                            on_end=[dict(op='set',path=['battle_ai',phase+'_slot'],value=-1),
                                    dict(op='set',path=['battle_ai','ready_slot'],value=slot),
                                    dict(op='set',path=['battle_ai','ready_program'],value=phase)])
                catalog.append(flow)
            enemies[str(slot)]=dict(bytes={str(i):0 for i in range(16)},words={str(i):0 for i in range(8)})
        return dict(catalog=catalog,initial_world=dict(battle_ai=dict(turn_slot=-1,reaction_slot=-1,end_turn_slot=-1,ready_slot=-1,ready_program="",enemies=enemies)),
                    configuration=dict(transition_budget=1024,journal_lifecycle=False),
                    source=dict(enemy_set=self.configuration[0],sha256=hashlib.sha256(source).hexdigest()))

    def native_combat(self,character_library=(0,2),*,mounted_party=(),both_forms=(),combat_events=False,seated=None):
        """Install native encounter records and decisions without damage/event graphs.

        Party placement contains no stats. Runtime participants refer to the
        campaign's active roster; only enemies have encounter-local records.
        """
        from .battle_rules import BattleRulesCompiler
        from .xenogears_disc import unpack
        # The loader copies every fighter the same way (801e54e0..801e55f8): the 0xa4 character record, then
        # bundle member 4 + character (0x5f0 bytes, 38 attack records) and member 16 + Gear (0x690 bytes, 42
        # records), with no test of which character it is. Any of the eleven characters is therefore valid.
        if not character_library or len(set(character_library))!=len(character_library) or any(isinstance(character,bool) or not isinstance(character,int) or not 0<=character<11 for character in character_library):
            raise ValueError('Attack records are outside the original character roster.')
        event_source={}
        if self.configuration[1]&0x20 and not combat_events:
            from .battle_events import BattleEventCompiler
            # Retail OP20 (801e746c) stops the whole event slice before actor1.
            # The field owns the later request for the next scripted battle.
            initial=BattleEventCompiler.from_disc(self.disc,self.field,self.battle,native_encounter=True)
            event_source=dict(initial_event_halted=True,event_sha256=initial['source']['script_sha256'])
        decisions=self.enemy_decisions()
        # Party slots are placeholders the live roster replaces on entry, so a library larger than the three
        # slots seats its first three members here; every member's attack kit is still installed below.
        # A mounted pool the player picks from (MountedPartyChoice) seats its first ordering (`seated`).
        original=self.battle_state(seated if seated is not None else character_library[:3] if not mounted_party else character_library,mounted_party=[character for character in mounted_party if seated is None or character in seated])
        enemies=[]
        for key,actor in original['battle_slots'].items():
            slot=int(key)
            if slot<3 or slot>=11 or not actor['filled']:continue
            enemies.append(dict(slot=slot,type=actor['enemy'],row=actor['row'],hidden=actor['hidden'],
                character={name:actor[name] for name in (*self.disc.CHARACTER_STATS,*self.disc.GEAR_STATS)},mounted=actor['mounted'],
                entity_flags=actor['entity_flags'],stop_ticks=actor['stop_ticks'],status_timers=list(actor['status_timers'].values()),
                exp=actor['exp_reward'],gold=actor['gold_reward'],
                drops=[dict(category=actor[priority+'_drop_class'],item=actor[priority+'_drop_item'],chance=actor[priority+'_drop_chance']) for priority in ('primary','secondary')]))
        banks=RigAssetImporter.parts(self.disc.file(self.disc.dirs[12]+1))
        common=unpack(banks[3]);attack_ids=sorted({index for flow in decisions['catalog'] for index in flow['source']['attack_ids']})
        if any(index>=len(common)//40 for index in attack_ids):raise ValueError('Enemy attack index exceeds the original common bank.')
        # A mounted attacker's records decode through the Gear result table (retail 80094230 -> 8009c198),
        # and its basic records 0..2 become 15..17 against a recipient on foot (8009ca90).
        source_enemies=self.disc.file(self.disc.dirs[13]+self.configuration[0]*2)
        mounted_slots={enemy['slot'] for enemy in enemies if enemy['mounted']}
        for enemy in enemies:
            base=0x32+enemy['type']*0x170+0xa4
            if enemy['mounted'] and (source_enemies[base+0x99] or source_enemies[base+4]):raise ValueError('Unconverted enemy Gear armour-loss or ammunition byte.')
        gear_ids={index for flow in decisions['catalog'] if flow['source']['slot'] in mounted_slots for index in flow['source']['attack_ids']}
        foot_ids={index for flow in decisions['catalog'] if flow['source']['slot'] not in mounted_slots for index in flow['source']['attack_ids']}
        def decode(index,mounted,required):
            try:return BattleRulesCompiler.attack_record(common[index*40:(index+1)*40],mounted=mounted)
            except ValueError:
                if required:raise
                return None
        enemy_attacks=[decode(index,False,index in foot_ids) if index in attack_ids else None for index in range(max(11,max(attack_ids,default=-1)+1))]
        swapped={index+15 for index in gear_ids if index<3 and (index+16)*40<=len(common)}
        enemy_gear_attacks=[decode(index,True,index in gear_ids) if index in gear_ids|swapped else None for index in range(max(gear_ids|swapped,default=-1)+1)]
        def descriptors(table):return [BattleRulesCompiler.attack_descriptor(common[index*40:(index+1)*40]) if record is not None else None for index,record in enumerate(table)]
        party_attacks=[]
        kits=[(character,self.assigned_gear(character) if mounted else -1) for character in character_library for mounted in ((False,True) if character in both_forms else (character in mounted_party,))]
        if self.escort:
            # The guests load bundle members 4 + 10 and 16 + 0x11 like any fighter (801e5598..801e55f4).
            if len(character_library)!=1 or tuple(mounted_party)!=tuple(character_library):raise ValueError('A guest-Gear formation fields exactly one mounted party member.')
            kits.append((ESCORT_GUEST_CHARACTER,ESCORT_GUEST_GEAR))
        for character,gear in kits:
            records=unpack(banks[16+gear if gear>=0 else 4+character])
            # Retail 80094230 sends every mounted attacker to the Gear driver
            # (8009c198), whose own result table (800c34dc) decodes the kind byte.
            decoded=[BattleRulesCompiler.attack_record(records[index*40:(index+1)*40],mounted=gear>=0) if index<(18 if gear>=0 else 7) else None for index in range((22 if gear>=0 else 23) if character in (0,3) else 18 if gear>=0 else 7)]
            techniques=[];foot_deathblows=None
            if gear<0:
                # On-foot Deathblow rows 0..6 are attack records 7..13 (80087af0 queues chain-1 for chain row+8, and
                # 801e1ac8 reads their AP at +17h); the queued action and drawing number is the same index. A record
                # whose rule does not convert stays out of the table, and its row is never installed.
                decoded+=[None]*(14-len(decoded))
                foot_deathblows=[]
                for row in range(7):
                    try:decoded[7+row]=BattleRulesCompiler.attack_record(records[(7+row)*40:(8+row)*40])
                    except ValueError:decoded[7+row]=None
                    foot_deathblows.append(dict(row=row,record=7+row,animation=7+row,installed=False))
            if character==0 and gear>=0:
                index=21;record=records[index*40:(index+1)*40]
                if struct.unpack_from('<H',record)[0]!=0x1000 or record[0x13]!=2 or record[2]!=48:raise ValueError('Unverified initial Fei Ether definition.')
                decoded[index]=BattleRulesCompiler.attack_record(record,mounted=True)
                techniques.append(dict(ability=0,record=index,animation=record[2],cost=record[0x13],descriptor=struct.unpack_from('<H',record)[0],effect=6,prepare=-1))
            elif gear<0:
                # On foot, ability n of ability word 1 is attack record 22+n (8008b28c, 8008ae68), and its drawing number
                # is that record index, not the record's byte 2 (see on_foot_technique_drawing).
                if character==3:decoded=decoded[:14]
                for ability in range(16):
                    if (character,ability) not in self.RENDER_VERIFIED_TECHNIQUES:continue
                    index=22+ability;record=records[index*40:(index+1)*40]
                    decoded+=[None]*(index+1-len(decoded))
                    decoded[index]=BattleRulesCompiler.attack_record(record)
                    techniques.append(self.on_foot_technique(character,ability,records))
            elif character==3 and gear>=0:
                # Brigandier's first Ether record: Gear status kind1 (8009d354).
                index=21;record=records[index*40:(index+1)*40]
                if struct.unpack_from('<H',record)[0]!=0x3000 or record[0x13]!=2 or record[2]!=48 or record[0x16]!=1:raise ValueError('Unverified initial Bart Gear Ether definition.')
                decoded[index]=BattleRulesCompiler.attack_record(record,mounted=True)
                techniques.append(dict(ability=0,record=index,animation=record[2],cost=record[0x13],descriptor=struct.unpack_from('<H',record)[0],effect=6,prepare=-1))
            special_options=BattleRulesCompiler.special_options(records,decoded) if gear>=0 else []
            party_attacks.append(dict(character=character,gear=gear,records=decoded,techniques=techniques,**(dict(special_options=special_options) if special_options else {}),**(dict(foot_deathblows=foot_deathblows) if foot_deathblows is not None else {}),
                descriptors=[BattleRulesCompiler.attack_descriptor(records[index*40:(index+1)*40]) if record is not None else None for index,record in enumerate(decoded)]))
            chain=BattleRulesCompiler.basic_chain(self.disc)
            party_attacks[-1]['inputs']=[[dict(record=(input if gear>=0 else chain[step*3+input]-1),animation=(records[input*40+2] if gear>=0 else chain[step*3+input]-1),action_points=(-1 if step==0 else 0) if gear>=0 else input+1,fuel=struct.unpack_from('<H',records,input*40+36)[0] if gear>=0 else 0,next_chain=0 if gear>=0 else chain[step*3+input],relocate=gear<0) for input in range(3)] for step in range(8)]
            if gear>=0:
                # Retail 8009a2d4 copies the fuel word at +24h of the first fifteen
                # slot records; 80083948 selects 3+3*tier+input (12+input in mode 4).
                party_attacks[-1]['gear_attacks']=[dict(record=index,animation=records[index*40+2],fuel=struct.unpack_from('<H',records,index*40+36)[0]) for index in range(15)]
        layout=original['battle_layout']
        result_resource=unpack(RigAssetImporter.parts(self.disc.file(self.disc.dirs[18]))[0])
        result_flags=struct.unpack_from('<H',self.disc.file(self.disc.dirs[16]+1),0x22b6)[0]
        results=dict(BattleRulesCompiler.result_tables(result_resource,character_library),standard_progression=bool(result_flags&0x8000),silent_result=bool(self.configuration[1]&8),categories=list(self.disc.DROP_CATEGORIES))
        controls=BattleRulesCompiler.control_tables(self.disc)
        boot=self.disc.executable();boot_load=struct.unpack_from('<I',boot,24)[0]
        controls['marker_colors']=[min(255,((struct.unpack_from('<h',boot,2048+0x800523f0-boot_load+phase*64*4)[0]+4096)>>6)+128) for phase in range(64)]
        escort={}
        if self.escort:
            # Gear 0x11 belongs to no character, so the campaign keeps no record of it; the kernel's New Game
            # block holds the record the loader copies (8006dfac + 0x11*0xa4 = state+978+0x11*0xa4).
            data=self.disc.file(self.disc.dirs[16]+1);base=0x978+ESCORT_GUEST_GEAR*0xa4
            escort=dict(escort=dict(slots=list(ESCORT_GUEST_SLOTS),character=ESCORT_GUEST_CHARACTER,gear=ESCORT_GUEST_GEAR,
                gear_record={name:struct.unpack_from('<'+encoding,data,base+offset)[0] for name,(offset,encoding) in self.disc.GEAR_STATS.items()},
                record=dict(ESCORT_GUEST_RECORD)))
        return dict(schema=1,field=self.field,formation=self.battle,**escort,
            party_rows=list(self.configuration[4:7]),enemies=enemies,
            positions=[layout['positions'][str(row)] for row in range(4)],gear_positions=[layout['gear_positions'][str(row)] for row in range(8)],
            routes=[[layout['routes'][str(origin)][str(target)] for target in range(4)] for origin in range(4)],
            accessible=[[layout['accessible'][str(origin)][str(target)] for target in range(4)] for origin in range(4)],
            decisions=decisions['catalog'],enemy_attacks=enemy_attacks,enemy_attack_descriptors=descriptors(enemy_attacks),**(dict(enemy_gear_attacks=enemy_gear_attacks,enemy_gear_attack_descriptors=descriptors(enemy_gear_attacks)) if enemy_gear_attacks else {}),party_attacks=party_attacks,attack_chain=BattleRulesCompiler.basic_chain(self.disc),deathblow_patterns=BattleRulesCompiler.foot_deathblow_combos(self.disc),
            controls=controls,items=[list(unpack(banks[2])[index*16:(index+1)*16]) for index in range(48)],results=results,source=dict(decisions['source'],event_enabled=bool(self.configuration[1]&0x20),**event_source))

    def battle_state(self,party,*,mounted_party=()):
        """Decode source combatants and their on-foot or Gear placement.

        Party stats originate in the kernel campaign records; the live host
        replaces them with current campaign values on battle entry. Enemy base
        records are copied from the selected encounter set, retaining current
        HP separately from maximum HP. Slot11 is the source selector sentinel.
        """
        if not 1<=len(party)<=3 or len(set(party))!=len(party) or any(not isinstance(character,int) or not 0<=character<11 for character in party):raise ValueError('Invalid battle party.')
        if any(character not in party for character in mounted_party):raise ValueError('Mounted party member is absent from the party.')
        campaign=self.disc.initial_campaign_state()
        enemies=self.disc.file(self.disc.dirs[13]+self.configuration[0]*2)
        if len(enemies)<0x32+8*0x170:raise ValueError('Truncated enemy combatant records.')
        slots={};formations={str(i):dict(count=0,member_mask=0) for i in range(32)}
        for slot in range(12):
            enemy=self.configuration[8+slot-3] if 3<=slot<11 else 127
            filled=slot<len(party) if slot<3 else slot<11 and enemy&127!=127
            actor={name:0 for name in self.disc.CHARACTER_STATS};actor['ap_per_turn']=0
            mounted=False;gear_stats={name:0 for name in self.disc.GEAR_STATS}
            entity_flags=0;stop_ticks=0;status_timers={str(i):0 for i in range(13)};character=-1;enemy_type=-1;row=0;member=0
            actor.update(exp_reward=0,gold_reward=0,reward_excluded=False,reward_visual_excluded=False,physical_exp_weight=1,ether_exp_weight=1,primary_drop_chance=0,secondary_drop_chance=0,primary_drop_item=0,secondary_drop_item=0,primary_drop_class=0,secondary_drop_class=0)
            if filled:
                if slot<3:
                    character=party[slot];actor.update(campaign['character_stats'][str(character)])
                    mounted=character in mounted_party
                    gear_stats.update({name:actor.get(name,0) for name in self.disc.GEAR_STATS})
                    layout=slot if mounted else self.configuration[4+slot]
                else:
                    enemy_type=enemy&127
                    if enemy_type>=8:raise ValueError('Invalid encounter enemy type.')
                    base=0x32+enemy_type*0x170
                    actor.update({name:struct.unpack_from('<'+encoding,enemies,base+offset)[0] for name,(offset,encoding) in self.disc.CHARACTER_STATS.items()})
                    entity_flags=enemies[base+0x15a];stop_ticks=enemies[base+0x15c];status_timers={str(i):value for i,value in enumerate(enemies[base+0x15d:base+0x16a])};layout=self.configuration[24+slot-3]
                    mounted=bool(enemy&128)
                    gear_stats.update({name:struct.unpack_from('<'+encoding,enemies,base+0xa4+offset)[0] for name,(offset,encoding) in self.disc.GEAR_STATS.items()})
                    actor.update(exp_reward=struct.unpack_from('<I',enemies,base+0x14c)[0],gold_reward=struct.unpack_from('<H',enemies,base+0x156)[0],
                                 **{f'{priority}_drop_{field}':enemies[base+offset] for priority,shift in (('primary',0),('secondary',1)) for field,offset in (('chance',0x150+shift),('item',0x152+shift),('class',0x154+shift))})
                row=layout&127
                if row>=(8 if mounted else 4):raise ValueError('Invalid battle formation row.')
                formation=formations[str(row+(8 if slot>=3 else 0)+(16 if mounted else 0))];member=0 if mounted else formation['count']
                if member>=(5 if slot>=3 else 3):raise ValueError('On-foot formation exceeds its capacity.')
                formation['count']=1 if mounted else formation['count']+1;formation['member_mask']|=1<<member
            actor.update(filled=bool(filled),mounted=mounted,hidden=bool(filled and slot>=3 and self.configuration[16+slot-3]&128),character=character,enemy=enemy_type,row=row,member=member,entity_flags=entity_flags,
                         commands_default=actor['commands_enabled'],current_target=-1,action_modifier=0,source_mirror=False,source_scale=8192,
                         fuel=gear_stats['gear_fuel'],max_fuel=gear_stats['gear_max_fuel'],**gear_stats,
                         ap_stock=0,readiness=0,readiness_saved=0,readiness_half=0,readiness_ready=0,stop_ticks=stop_ticks,status_timers=status_timers)
            slots[str(slot)]=actor
        positions={str(row):[dict(x=struct.unpack_from('<h',self.config,4+row*32+member*4)[0]/64,y=0,z=struct.unpack_from('<h',self.config,6+row*32+member*4)[0]/64) for member in range(8)] for row in range(4)}
        gear_positions={str(row):[dict(x=struct.unpack_from('<h',self.config,0x100+row*8+side*4)[0]/64,y=0,z=struct.unpack_from('<h',self.config,0x102+row*8+side*4)[0]/64) for side in range(2)] for row in range(8)}
        routes={}
        for origin in range(4):
            routes[str(origin)]={}
            for target in range(4):
                route=[]
                for selector in self.config[0x140+(origin*8+target)*8+1:0x140+(origin*8+target+1)*8] if any(actor['filled'] and not actor['mounted'] for actor in slots.values()) else ():
                    if selector==255:break
                    # initJumpData 800877e0 reads each waypoint at arena
                    # config + (selector&7)*32 (800878c0..80087930) with no
                    # bound on the three bits: 0 is the central waypoint in
                    # the four bytes before m4, used by desert jump routes,
                    # and 1..7 are member 7 of position rows 0..6. Rows 4..6
                    # hold no formation, only these waypoint slots: selectors
                    # 85/86/87 in the route template shared by the tournament
                    # ring (8), Lahan (18) and the castle hall (31) point
                    # there. Bit 7 picks the jump (80087960..80087974); bits
                    # 3..6 are never read.
                    x,z=struct.unpack_from('<2h',self.config,(selector&7)*32)
                    route.append(dict(position=dict(x=x/64,y=0,z=z/64),animation=3 if selector&128 else 2))
                routes[str(origin)][str(target)]=route
        for slot,actor in slots.items():
            if actor['filled']:actor['home']=dict(gear_positions[str(actor['row'])][int(int(slot)>=3)] if actor['mounted'] else positions[str(actor['row'])][actor['member']+(3 if int(slot)>=3 else 0)])
        return dict(battle_frames={str(slot):dict(frame_extent_scale=8192,frame_header_extent=0,frame_extent=0,frame_header_height=0,frame_height=0) for slot in range(12)},battle_slots=slots,battle_formations=formations,battle_layout=dict(positions=positions,gear_positions=gear_positions,routes=routes,accessible={str(origin):{str(target):self.config[0x140+(origin*8+target)*8]==0 for target in range(4)} for origin in range(4)}),character_stats=campaign['character_stats'])

    @staticmethod
    def party_sprite_identifier(character):
        return {0:'battle-fei',2:'battle-citan'}.get(character,f'battle-character-{character}')

    def install_party_sprites(self,destination,party,animation_ids=None,*,battle_attack_voice_enabled=None,effects=None):
        """Install source-mapped human battle sprites, including directory file1."""
        from .character_assets import CharacterAssetImporter
        destination=Path(destination);destination.mkdir(parents=True,exist_ok=True)
        animation_ids=None if animation_ids is None else tuple(animation_ids)
        # Noah battleSpriteLoader.cpp: character0 is file1, not file2.
        # The disc directory base points at file2; Citan's file4 remains +2.
        assets={}
        for character in sorted(set(party)):
            if not isinstance(character,int) or not 0<=character<len(self.PARTY_SPRITE_FILES):raise ValueError('Invalid human battle character.')
            raw=self.disc.file(self.disc.dirs[45]+self.PARTY_SPRITE_FILES[character]-2)
            identifier={0:'battle-fei',2:'battle-citan'}.get(character,f'battle-character-{character}')
            # The authored party drawing faces right; keep its visual basis
            # separate from the source-space movement/facing bit.
            # A party sprite whose attack bundle can set C3 35 may keep the bit after a drawing (only C3 36 clears it,
            # 800b4848), and the part drawer then orders its later frames by subgroup too: those frames carry latent
            # subgroup layers (BattleEffectCompiler.SUBGROUP_LAYERS), drawn while the actor's draw_layers is set. Without
            # drawing programs nothing can set the bit.
            from .battle_effects import BattleEffectCompiler
            latent=None
            if effects is not None and BattleEffectCompiler.party_subgroup_order_possible(self.disc,character):
                latent=dict(animations=list(animation_ids) if animation_ids is not None else list(range(64)),latent=True,layers=[dict(layer,subgroups=(7-index,)) for index,layer in enumerate(BattleEffectCompiler.SUBGROUP_LAYERS)])
            character_sprite=CharacterAssetImporter(raw,battle_attack_voice_enabled=battle_attack_voice_enabled,motion_hz=60,view_axis="x",mirror_positive=True,drawing_layers=latent)
            character_sprite.battle_voice_character=character
            if effects is not None:
                bank=f'party.base.{character}';effects.sources[bank]=self.parts(raw)[0];effects.sprites[bank]=character_sprite
            assets.update(character_sprite.install(destination,identifier,animation_ids))
            assets['character.'+identifier]['source']=dict(character=character,directory=45,file_number=self.PARTY_SPRITE_FILES[character],sha256=hashlib.sha256(raw).hexdigest())
            definition=json.loads((destination/assets['character.'+identifier]['file']).read_text())
            if 'animation.21.0' in definition['animations']:
                voices=[[(entry['tick'],entry['name']) for entry in definition['events'].get(f'animation.21.{direction}',[]) if entry.get('type')=='marker' and entry.get('name','').startswith('battle.voice.')] for direction in range(5)]
                if len(voices[0])>1 or any(voice!=voices[0] for voice in voices):raise ValueError('Unverified party death voice timing.')
                # The voice is the drawing's own c3 56 (800b41b8). Emeralda's death drawing has none in any
                # direction, so retail plays it silently; the death keeps no voice instead of inventing one.
                assets['character.'+identifier]['source']['death']=dict(voice_tick=voices[0][0][0],voice_sample=self.BATTLE_VOICE_FILES[character],voice_enabled=battle_attack_voice_enabled) if voices[0] else dict(voice_tick=None,voice_sample=None,voice_enabled=False)

        return assets

    def install_enemy_sprites(self,destination,animation_ids=None,*,effects=None,required_animation_ids=None):
        """Convert the selected on-foot encounter roster from its original atlases.

        This prepares character assets only. Normal battle rules and arena
        presentation remain separately gated until their source is translated.
        """
        from .character_assets import CharacterAssetImporter
        destination=Path(destination);destination.mkdir(parents=True,exist_ok=True)
        animation_ids=None if animation_ids is None else tuple(animation_ids)
        enemy_set=self.configuration[0]
        data=self.disc.file(self.disc.dirs[13]+enemy_set*2+1)
        if len(data)<8:raise ValueError('Truncated battle sprite roster.')
        count,start_page=struct.unpack_from('<2B',data)
        if not 1<=count<=8 or 8+count*12>len(data):raise ValueError('Invalid battle sprite roster.')
        vram=np.zeros((512,1024),dtype=np.uint16);loaded=np.zeros((512,1024),dtype=bool);origins=[];entries=[];x=start_page*64+320
        for index in range(count):
            control,atlas,gear=struct.unpack_from('<2IB',data,8+index*12)
            if gear:
                # A Gear model takes the next 64-pixel texture column (801e644c); a shared entry
                # (model word below 8) loads nothing.
                if atlas>7:x+=64
                entries.append(None)
                continue
            if not 8+count*12<=control<len(data):raise ValueError('Invalid enemy sprite control offset.')
            if atlas>7:
                if not 8+count*12<=atlas<=len(data)-4:raise ValueError('Invalid enemy sprite atlas offset.')
                strips=struct.unpack_from('<I',data,atlas)[0]
                if not 1<=strips<=16 or atlas+4+strips*4>len(data):raise ValueError('Invalid enemy atlas strip table.')
                origin=(x,256)
                for strip in range(strips):
                    offset=atlas+struct.unpack_from('<I',data,atlas+4+strip*4)[0]
                    if not atlas+4+strips*4<=offset<=len(data)-4:raise ValueError('Invalid enemy atlas strip offset.')
                    width,height=struct.unpack_from('<2H',data,offset);left=x+strip*64
                    if not width or not height or left<0 or left+width>1024 or height>256 or offset+4+width*height*2>len(data):raise ValueError('Enemy atlas strip exceeds its texture page.')
                    vram[256:256+height,left:left+width]=np.frombuffer(data,dtype='<u2',count=width*height,offset=offset+4).reshape(height,width);loaded[256:256+height,left:left+width]=True
                origins.append(origin);x+=strips*64
                if x>704:x=0
            else:
                if atlas>=len(origins):raise ValueError('Enemy atlas alias does not reference a loaded page.')
                origin=origins[atlas]
            entries.append((control,origin))
        assets={}
        for selected in sorted(set(value&127 for value in self.configuration[8:16] if value&127!=127 and not value&128)):
            if selected>=len(entries):raise ValueError('Encounter enemy exceeds its sprite roster.')
            if any(value&128 for value in self.configuration[8:16] if value&127==selected):raise ValueError('Gear combatant cannot use an on-foot sprite.')
            control,origin=entries[selected]
            # Native profile calibration: this bank's blue enemy artwork
            # faces right; the other verified mountain enemy faces left.
            # Retain the original pixels and keep their bases separate.
            character=CharacterAssetImporter(data[control:],vram,origin,motion_hz=60,view_axis="x",mirror_positive=(enemy_set,selected)==(1,0))
            identifier=f'enemy-{enemy_set}-{selected}'
            if effects is not None:
                bank=f'enemy.{enemy_set}.{selected}';effects.sources[bank]=self.parts(data[control:])[0];effects.sprites[bank]=character
                effects.model_contexts.setdefault(bank,EnemyModelTextures(vram,loaded))
                for slot,value in enumerate(self.configuration[8:16],3):
                    if value==selected and str(slot) in effects.geometry:effects.geometry[str(slot)]['drawing_bank']=bank
            selected_animations=animation_ids if animation_ids is None else tuple(sorted(set(animation_ids)|set((required_animation_ids or {}).get(selected,()))))
            assets.update(character.install(destination,identifier,selected_animations))
            assets['character.'+identifier]['source']=dict(enemy_set=enemy_set,enemy=selected,roster_sha256=hashlib.sha256(data).hexdigest(),default_animation=data[8+selected*12+11],animation_ids=None if selected_animations is None else list(selected_animations))
        return assets

    def install_interface(self,destination,*,include_names=False,result_screen=False):
        """Install the original battle glyph quads and their exact texture crops.

        Glyph IDs include complete words, bars and borders as well as digits.
        Keep source offsets, UVs and flips for native UI and damage playback.
        Like arena export this consumes the importer's texture workspace.
        """
        from .xenogears_disc import unpack
        destination=Path(destination);destination.mkdir(parents=True,exist_ok=True)
        banks=self.parts(self.disc.file(self.disc.dirs[18] if result_screen else self.disc.dirs[12]+1))
        font,sprites=(unpack(banks[1]),unpack(banks[2])) if result_screen else (unpack(banks[0]),unpack(banks[1]))
        count=struct.unpack_from('<I',font)[0]
        if not 1<=count<=1024 or len(font)<4+2*count or struct.unpack_from('<H',font,4)[0]!=4+2*count:raise ValueError('Invalid battle interface glyph table.')
        self.vram=[0]*(512*1024);self.textures={};self.load_textures(sprites)
        glyphs={}
        for identifier in range(count):
            offset=struct.unpack_from('<H',font,4+identifier*2)[0]
            if offset<4+2*count or offset+4>len(font):raise ValueError('Invalid battle interface glyph offset.')
            polygons,reserved=struct.unpack_from('<2H',font,offset)
            if polygons>1024 or offset+4+28*polygons>len(font):raise ValueError('Truncated battle interface glyph quads.')
            quads=[]
            for index in range(polygons):
                u,v,width,height,x,y,flags,reserved_poly,depth,cx,cy,tx,ty,flip_x,flip_y=struct.unpack_from('<6h7H2B',font,offset+4+28*index)
                if depth not in (0,1,2) or cx%16 or flip_x not in (0,1) or flip_y not in (0,1) or width<0 or height<0:raise ValueError('Unsupported battle interface quad.')
                status=(tx//64&15)|((ty//256&1)<<4)|(depth<<7)
                clut=(cy<<6)|(cx//16)
                quad=dict(uv=[u,v],size=[width,height],offset=[x,y],flip_x=bool(flip_x),flip_y=bool(flip_y),flags=flags,reserved=reserved_poly,tpage=[tx,ty],clut=[cx,cy],depth=depth)
                if width and height:quad['texture']=self.texture(status,clut,(u,v,width,height))
                quads.append(quad)
            glyphs[str(identifier)]=dict(quads=quads,reserved=reserved)
        assets={}
        for name,image in self.textures.items():
            prefix='battle-result-ui-' if result_screen else 'battle-ui-';key='graphics/battle.result.ui.' if result_screen else 'graphics/battle.ui.'
            filename=prefix+name+'.png';image.convert('RGBA').save(destination/filename)
            assets[key+name]=dict(file=filename,sha256=hashlib.sha256((destination/filename).read_bytes()).hexdigest())
        for glyph in glyphs.values():
            for quad in glyph['quads']:
                if 'texture' in quad:quad['texture']=('graphics/battle.result.ui.' if result_screen else 'graphics/battle.ui.')+quad['texture']
        if result_screen:
            overlay=unpack(self.disc.file(self.disc.dirs[1]+14));base=0x8006faf0
            digest=hashlib.sha256(overlay).hexdigest()
            if digest!='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291':raise ValueError('Unverified Result layout implementation.')
            labels=[dict(glyph=overlay[0x800c3268-base+index],position=[struct.unpack_from('<h',overlay,0x800c327c-base+index*2)[0],struct.unpack_from('<H',overlay,0x800c32a0-base+index*2)[0]]) for index in range(18)]
            portraits={};portrait_data=unpack(banks[3])
            for character in range(11):
                blob=portrait_data[character*0x460:(character+1)*0x460]
                if len(blob)!=0x460 or struct.unpack_from('<2I',blob)!=(16,9):raise ValueError('Invalid Result party portrait TIM.')
                # The retail loader uploads the selected member's 24x24 TIM
                # over the slot glyph. Export identities, never slot defaults.
                self.textures={};self.load_textures(struct.pack('<2I',1,8)+blob)
                name=self.texture(128,480<<6,(0,0,24,24));filename=f'battle-result-portrait-{character}.png';self.textures[name].convert('RGBA').save(destination/filename)
                key=f'graphics/battle.result.portrait.{character}';assets[key]=dict(file=filename,sha256=hashlib.sha256((destination/filename).read_bytes()).hexdigest())
                portraits[str(character)]=dict(texture=key,size=[24,24])
            result_overlay=self.disc.file(self.disc.dirs[16]+2);result_digest=hashlib.sha256(result_overlay+bytes(26624-len(result_overlay))).hexdigest()
            if result_digest!='c0ae90d4db9f81edfe4b856ac234308614c12dd3a9dd7212be92cb4c5b9d14e8':raise ValueError('Unverified Result presentation implementation.')
            progress_labels=[]
            for index,glyph in enumerate((21,40,57,40,47,30,51,237)):
                progress_labels.append(dict(glyph=glyph,position=[56+index*8 if index<5 else 104+(index-5)*8,128],color=[1,.5,.5,1]))
            for y,first in ((128,17),(136,14)):
                progress_labels += [dict(glyph=glyph,position=[136+index*8,y],color=[1,1,1,1]) for index,glyph in enumerate((first,25,48,36,59))]
            progress_labels += [dict(glyph=glyph,position=[88,144+index*8],color=([1,1,1,1] if index%2==0 else [.5,.5,.5,1])) for index,glyph in enumerate((222,223,224,225,226,228,235))]
            bars={}
            for kind,top in enumerate(((255,128,128),(128,255,128),(255,0,0),(0,0,255))):
                image=Image.new('RGBA',(1,6));image.putdata([tuple(value*(6-row)//6 for value in top)+(255,) for row in range(6)])
                filename=f'battle-result-bar-{kind}.png';image.save(destination/filename);key=f'graphics/battle.result.bar.{kind}'
                assets[key]=dict(file=filename,sha256=hashlib.sha256((destination/filename).read_bytes()).hexdigest());bars[str(kind)]=key
            document=dict(schema=1,glyphs=glyphs,summary_labels=labels,portraits=portraits,progress_labels=progress_labels,progress_bars=bars,source=dict(font_sha256=hashlib.sha256(font).hexdigest(),texture_sha256=hashlib.sha256(sprites).hexdigest(),portraits_sha256=hashlib.sha256(portrait_data).hexdigest(),layout_overlay_sha256=digest,result_overlay_sha256=result_digest))
        else:
            overlay=unpack(self.disc.file(self.disc.dirs[1]+14));base=0x8006faf0
            digest=hashlib.sha256(overlay).hexdigest()
            if digest!='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291':raise ValueError('Unverified battle menu layout implementation.')
            layouts={}
            for index,pointer in enumerate(struct.unpack_from('<19I',overlay,0x800c2f4c-base)):
                rows=[];offset=pointer-base
                if not 0<=offset<len(overlay):raise ValueError('Battle menu layout pointer exceeds its overlay.')
                for row in range(128):
                    glyph,x,y,flags=struct.unpack_from('<4h',overlay,offset+row*8)
                    if glyph==-1:break
                    if glyph>=0x4000:
                        if glyph-0x4000 not in (*range(16),16,17,18,20,21,22,24,25,26):raise ValueError('Unverified battle command glyph selector.')
                    elif str(glyph) not in glyphs:raise ValueError('Battle menu references a missing glyph.')
                    rows.append(dict(glyph=glyph,position=[x,y],flags=flags))
                else:raise ValueError('Unterminated battle menu layout.')
                layouts[str(index)]=rows
            templates=[]
            for pointer in struct.unpack_from('<19I',overlay,0x800c20f0-base):
                offset=pointer-base
                if not 0<=offset<=len(overlay)-8:raise ValueError('Battle command template exceeds its overlay.')
                template=list(overlay[offset:offset+8])
                if any(glyph!=255 and str(glyph) not in glyphs for glyph in template):raise ValueError('Battle command template references a missing glyph.')
                templates.append(template)
            menus=dict(states=[dict(batches=list(overlay[0x800c2f98-base+index*4:0x800c2f98-base+index*4+2]),layouts=list(overlay[0x800c2f98-base+index*4+2:0x800c2f98-base+index*4+4])) for index in range(26)],layouts=layouts,command_loadouts=templates[:16],alternatives=templates[16:])
            document=dict(schema=1,glyphs=glyphs,menus=menus,source=dict(font_sha256=hashlib.sha256(font).hexdigest(),texture_sha256=hashlib.sha256(sprites).hexdigest(),menu_overlay_sha256=digest))
            # Party window columns (800742a0): HP digit columns 800c3076 (24 per slot) and the slot offsets 800c3254 per layout.
            document['party_window']=dict(hp_columns=list(struct.unpack_from('<72h',overlay,0x800c3076-base)),offsets=list(struct.unpack_from('<9h',overlay,0x800c3254-base)))
        if include_names or result_screen:
            from .text import DialogueFontImporter
            labels={}
            if result_screen:
                bundle=unpack(self.disc.file(self.disc.dirs[1]+5));name_banks=self.parts(bundle)
                # Result drop classes and Field inventory categories differ.
                # These are the original system-name bundles for encoded IDs.
                references={}
                for category,member in ((0,22),(1,23),(2,17),(3,50),(4,51)):
                    count=struct.unpack_from('<I',name_banks[member])[0]+1
                    references.update({str(category*256+identifier):(member,identifier) for identifier in range(1,min(count,256))})
                # Result notices name the ability a member learned (801e3a18) from that member's own
                # bank, for whoever fought. Every character is installed; the party is not known here.
                for character in range(11):
                    count=struct.unpack_from('<I',name_banks[character])[0]+1
                    references.update({f'ability.0.{character}.{bit}':(character,bit) for bit in range(min(count,16))})
                    references.update({f'ability.1.{character}.{bit}':(20,character*16+bit) for bit in range(16)})
                references.update({name:(18,identifier) for name,identifier in (('heading.items',20),('heading.gold',21),('heading.learned',24))})
                for name,(member,identifier) in references.items():
                    names=name_banks[member];count=struct.unpack_from('<I',names)[0]+1
                    if not 1<=count<=512 or not 0<=identifier<count or len(names)<4+count*2:raise ValueError('Invalid Result name table.')
                    offset=struct.unpack_from('<H',names,4+identifier*2)[0]
                    if not 4+count*2<=offset<len(names):raise ValueError('Invalid Result name offset.')
                    end=names.find(b'\0',offset)
                    if end<0:raise ValueError('Unterminated Result name.')
                    encoded=names[offset:end]
                    if encoded in (b'',b'\x01'):continue # Unassigned retail entries.
                    labels[name]=encoded
                labels.update({f'quantity.{quantity}':bytes([22+quantity]) for quantity in range(1,9)})
                document['reward_headings']=[dict(name='heading.items',position=[32,32]),dict(name='heading.gold',position=[184,64])]
                # Retail initial-state setup 8001bb74..8001bb98, also read by
                # Battle window setup 80077454. ABR 2 subtracts the fill color.
                document['window_style']=dict(color=[136/255,118/255,84/255,1],blend='subtract')
            else:
                source=self.disc.file(self.disc.dirs[13]+self.configuration[0]*2)
                start=struct.unpack_from('<H',source,0x30)[0];bundle=source[start:]
                count=struct.unpack_from('<I',bundle)[0]+1
                if not 1<=count<=256 or len(bundle)<4+count*2:raise ValueError('Invalid encounter name table.')
                for index,offset in enumerate(struct.unpack_from(f'<{count}H',bundle,4)):
                    if not 4+count*2<=offset<len(bundle):raise ValueError('Invalid encounter name offset.')
                    end=bundle.find(b'\0',offset)
                    if end<0:raise ValueError('Unterminated encounter name.')
                    labels[str(index)]=bundle[offset:end]
                # Battle loader 801e56cc relocates bundle member 15 into
                # 800d329c; Item header 8009070c indexes that description
                # table. It is not one of the system-name banks.
                system=self.parts(unpack(self.disc.file(self.disc.dirs[1]+5)))
                descriptions=unpack(banks[15]);records=unpack(banks[2])
                for kind,source,identifiers in (('name',system[22],range(1,48)),('description',descriptions,range(1,48)),('label',system[18],(*range(10),15,17,18,19,22,23,31))):
                    count=struct.unpack_from('<I',source)[0]+1
                    if not 1<=count<=512 or len(source)<4+count*2:raise ValueError('Invalid Item label table.')
                    for identifier in identifiers:
                        if identifier>=count:raise ValueError('Missing Item label.')
                        offset=struct.unpack_from('<H',source,4+identifier*2)[0]
                        if not 4+count*2<=offset<len(source):raise ValueError('Invalid Item label offset.')
                        end=source.find(b'\0',offset)
                        if end<0:raise ValueError('Unterminated Item label.')
                        encoded=source[offset:end]
                        if encoded in (b'',b'\x01'):continue
                        labels[f'item.{kind}.{identifier}']=encoded
                labels['technique.label.slash']=bytes((21,))
                # Chi/Ether names and two original description lines per entry.
                # Gear Ether names (system bank 20) are indexed by pilot; their descriptions by Gear.
                pilots={gear:int(character) for character,gear in self.disc.initial_campaign_state()['assigned_gears'].items() if gear>=0}
                for form,identities in ((0,range(3)),(1,sorted(gear for gear in pilots if pilots[gear]<4))):
                    description_table=self.disc.file(self.disc.dirs[35]-1+form)
                    for identity in identities:
                        name_table=system[identity if form==0 else 20]
                        for ability in range(16):
                            requests=[(f'technique.name.{form}.{identity}.{ability}',name_table,ability if form==0 else pilots[identity]*16+ability)]
                            requests.extend((f'technique.description{line}.{form}.{identity}.{ability}',description_table,(identity*16+ability)*2+line) for line in range(2))
                            for label,table,entry in requests:
                                entries=struct.unpack_from('<I',table)[0]+1
                                if entries>1024 or len(table)<4+entries*2:raise ValueError('Invalid original technique text table.')
                                if entry>=entries:continue # Unassigned ability names have no source entry.
                                offset=struct.unpack_from('<H',table,4+entry*2)[0]
                                if not 4+entries*2<=offset<len(table):raise ValueError('Invalid original technique text offset.')
                                end=table.find(b'\0',offset)
                                if end<0:raise ValueError('Unterminated original technique text.')
                                if table[offset:end] not in (b'',b'\x01'):labels[label]=table[offset:end]
                # Special Options: 800930ac names entry Gear*4+i of system bank 52 (80033a8c); 8009382c draws lines
                # 2*(Gear*4+i) and +1 of the table 8007fe3c loads (800288ec(3): the file after the Gear Ether texts).
                option_text=self.disc.file(self.disc.dirs[35]+1)
                for identity in sorted(gear for gear in pilots if pilots[gear]<4):
                    for option in range(4):
                        requests=[(f'option.name.{identity}.{option}',system[52],identity*4+option)]
                        requests.extend((f'option.description{line}.{identity}.{option}',option_text,(identity*4+option)*2+line) for line in range(2))
                        for label,table,entry in requests:
                            entries=struct.unpack_from('<I',table)[0]+1
                            if entries>1024 or len(table)<4+entries*2:raise ValueError('Invalid original Special Option text table.')
                            if entry>=entries:continue
                            offset=struct.unpack_from('<H',table,4+entry*2)[0]
                            if not 4+entries*2<=offset<len(table):raise ValueError('Invalid original Special Option text offset.')
                            end=table.find(b'\0',offset)
                            if end<0:raise ValueError('Unterminated original Special Option text.')
                            if table[offset:end] not in (b'',b'\x01'):labels[label]=table[offset:end]
                if len(records)<48*16:raise ValueError('Truncated Item descriptors.')
                document['items']=dict(descriptors=[struct.unpack_from('<H',records,index*16+4)[0] for index in range(48)])
                document['window_style']=dict(color=[136/255,118/255,84/255,1],blend='subtract')
                document['source']['item_descriptions_sha256']=hashlib.sha256(descriptions).hexdigest()
                document['source']['item_names_sha256']=hashlib.sha256(system[22]).hexdigest()
                document['source']['item_labels_sha256']=hashlib.sha256(system[18]).hexdigest()
                # The spinning selection marker is a custom F3/G3 packet
                # buffer embedded in the boot executable, outside the FAT.
                # Read it from the supplied disc, never Noah's binary copy.
                marker=self.disc.executable()[0xcf6c:0xcf6c+368]
                digest=hashlib.sha256(marker).hexdigest()
                if digest!='831bfa067137aed3fed17327ed7738e768e499dca076162f99c67c02dac5d7b3':raise ValueError('Unverified original target-marker mesh.')
                if struct.unpack_from('<I',marker,8)[0]!=1:raise ValueError('Unsupported target-marker subbuffers.')
                vertex_offset,vertex_count=struct.unpack_from('<2I',marker,12)
                packet_offset,packet_count=struct.unpack_from('<2I',marker,28)
                points=[struct.unpack_from('<3h',marker,12+vertex_offset+index*8) for index in range(vertex_count)]
                group=dict(texture='',blend='opaque',unshaded=True,cull='back',vertices=[],uv=[],colors=[])
                cursor=12+packet_offset
                for index in range(packet_count):
                    words,_,flags,code=struct.unpack_from('<4B',marker,cursor)
                    kind=(code&0x1c)|(((flags^1)&1)<<8)
                    if (kind,words) not in ((0,4),(0x10,6)) or cursor+words*4>len(marker):raise ValueError('Unsupported target-marker polygon.')
                    indices=struct.unpack_from('<3H',marker,cursor+(8 if kind==0 else 16))
                    for corner,vertex in enumerate(indices):
                        if vertex>=vertex_count:raise ValueError('Invalid target-marker vertex.')
                        x,y,z=points[vertex];color=cursor+4+(corner*4 if kind==0x10 else 0)
                        group['vertices'].append([x/64,-y/64,z/64]);group['uv'].append([0,0]);group['colors'].append([component/255 for component in marker[color:color+3]]+[1])
                    cursor+=words*4
                document['target_marker']=dict(model=dict(blocks=[dict(flags=0,groups=[group])]),screen_scale=dict(pixels_per_unit=32,reference_size=[320,224],depth_quantum=1/64,focal_quantum=1,inverse_quantum=1/2048,scale_quantum=1/4096),source_sha256=digest,vertex_count=vertex_count,triangle_count=packet_count)
            label_folder='battle-result-names' if result_screen else f'battle-names-{self.configuration[0]}';folder=destination/label_folder
            label_prefix='graphics/battle.result.names.' if result_screen else f'graphics/battle.names.{self.configuration[0]}.'
            raster=DialogueFontImporter.export(self.disc,folder,labels=labels)
            document['names']={}
            for identifier,label in raster['labels'].items():
                filename=label_folder+'/'+label['file'];key=label_prefix+identifier
                # 80090a18 samples a 96-pixel-wide name strip. Preserve the
                # source clip instead of squeezing long names into the column.
                # 800930ac's Special Option list sprite is 96 pixels wide as well (80076ce8 w=60h).
                if identifier.startswith(('item.name.','option.name.')) and label['width']>96:
                    with Image.open(destination/filename) as image:image.crop((0,0,96,13)).save(destination/filename)
                    label['width']=96
                assets[key]=dict(file=filename,sha256=hashlib.sha256((destination/filename).read_bytes()).hexdigest())
                document['names'][identifier]=dict(texture=key,size=[label['width'],label['height']])
            document['source']['names_sha256']=hashlib.sha256(bundle).hexdigest()
            document['source']['dialogue_font_sha256']=raster['source_sha256']
        interface='battle.result_interface' if result_screen else 'battle.interface'+('.'+str(self.configuration[0]) if include_names else '')
        raw=(json.dumps(document,separators=(',',':'))+'\n').encode();filename=interface.replace('.','-')+'.json';(destination/filename).write_bytes(raw)
        assets[interface]=dict(file=filename,sha256=hashlib.sha256(raw).hexdigest(),source=document['source'])
        return assets

    def install_party_choice(self,destination,*,audio_cache=None,encounters=None):
        """Install a MountedPartyChoice: one linked battle per ordering, keyed by its slot order.

        Each ordering is the ordinary mounted install of that BattleRoster; its formation document, combat
        records and linked program are stored under battle.<field>.<formation>.party.<c0>-<c1>-<c2>.
        Everything else an ordering installs (arena textures, rigs, effect and sound assets) is keyed by the
        formation and the Gear, not the order, and must come out byte-identical for every ordering; a
        difference is refused rather than letting one ordering overwrite another's asset. The index
        battle.<field>.<formation>.parties lists the orderings; the runtime selects the live packed party's.
        """
        if encounters is not None:raise ValueError('A player-chosen mounted party is installed one formation at a time.')
        choice=self.roster;destination=Path(destination);destination.mkdir(parents=True,exist_ok=True)
        if audio_cache is None:audio_cache={}
        base=f'battle.{self.field}.{self.battle}';shared={};installed={};orderings=[]
        for roster in choice.rosters():
            importer=type(self)(self.disc,self.field,self.battle,roster=roster);importer.party_suffix=party_key(roster.members);importer.party_linking='ordering'
            assets=importer.install(destination,audio_cache=audio_cache)
            own={key for key in assets if key in (base+importer.party_suffix,base+importer.party_suffix+'.combat',base+importer.party_suffix+'.cinematic')}
            if len(own)!=3:raise ValueError('A mounted ordering did not install its formation, combat and program.')
            conflicts=[]
            for key,record in assets.items():
                if key in own:continue
                digest=record.get('sha256') if isinstance(record,dict) else None
                if key in shared and shared[key]!=digest:conflicts.append(key)
                shared[key]=digest
            if conflicts:raise ValueError(f'Party orderings disagree on the shared assets {sorted(conflicts)}.')
            installed.update(assets);orderings.append(list(roster.members))
        raw=(json.dumps(dict(field=self.field,formation=self.battle,orderings=orderings,gears={str(character):gear for character,gear in choice.gears}),separators=(',',':'))+'\n').encode()
        filename=f'battle-{self.field}-{self.battle}-parties.json';(destination/filename).write_bytes(raw)
        installed[base+'.parties']=dict(file=filename,sha256=hashlib.sha256(raw).hexdigest())
        return installed

    def install(self,destination,*,audio_cache=None,encounters=None):
        """Install native battle data and its shared asset/program library.

        Original formations retain their own placements, AI and initial state.
        Identical native flows and original audiovisual assets are stored once;
        formation documents contain references to those installed definitions.
        """
        # Retail picks the fighters and their bodies from the live party when the battle loads (see
        # battle_parties). The declared roster says which bodies can stand there; the formation's own
        # data (event script, flags) selects the linker.
        roster=getattr(self,'roster',None)
        # A player-chosen mounted party is linked once per (slot, Gear) into one battle (below); the per-ordering
        # install (install_party_choice) stays as its cross-check.
        if isinstance(roster,MountedPartyChoice):
            if self.party_linking=='ordering' or self.escort:return self.install_party_choice(destination,audio_cache=audio_cache,encounters=encounters)
            if encounters is not None:raise ValueError('A player-chosen mounted party is installed one formation at a time.')
        if self.escort and (roster is None or not roster.mounted):raise ValueError('This formation fields party slot 0 beside two guest Gears (801e5384); it needs a mounted party.')
        scripted=bool(self.configuration[1]&0x20)
        if roster is not None and roster.scene is None and not roster.mounted and not roster.both_forms and (not scripted or self.on_foot_event() is not None):
            import shutil
            import tempfile
            from copy import deepcopy
            from .battle_effects import BattleEffectCompiler
            from .battle_rules import BattleRulesCompiler
            from .audio_assets import AudioAssetImporter
            library=roster.members
            selected=(self.battle,) if encounters is None else tuple(encounters)
            if len(self.encounter_weights)!=16 or not selected or len(set(selected))!=len(selected) or any(isinstance(battle,bool) or not isinstance(battle,int) or battle not in range(16) for battle in selected):
                raise ValueError('Only original normal formations can be installed.')
            destination=Path(destination);destination.mkdir(parents=True,exist_ok=True)
            namespace=f'normal-{self.field}';installed={};shared_definitions={};shared_records={}
            if audio_cache is None:audio_cache={}
            with tempfile.TemporaryDirectory(prefix='xeno-battle-library-') as temporary:
                for battle in selected:
                    importer=type(self)(self.disc,self.field,battle,roster=roster)
                    events=importer.on_foot_event() if importer.configuration[1]&0x20 else None
                    if importer.configuration[1]&ESCORT_FLAG or importer.configuration[1]&0x20 and events is None:raise ValueError('A selected formation is not a normal on-foot encounter.')
                    folder=Path(temporary)/str(battle);folder.mkdir()
                    document=importer.export(folder)
                    combat=importer.native_combat(library,combat_events=events is not None)
                    enemies=tuple(enemy['slot'] for enemy in combat['enemies']);party_slots=tuple(range(3));actors=party_slots+enemies
                    effects=BattleEffectCompiler(importer.disc,{str(slot):dict(height_path=['battle_frames',str(slot),'frame_height'],extent_path=['battle_frames',str(slot),'frame_extent'],source_scale_path=['battle_slots',str(slot),'source_scale']) for slot in actors},clock_path=['presentation','actor_tick'],serial_actor_pool=True)
                    required_animations={enemy['type']:{animation for decision in combat['decisions'] if decision['source']['slot']==enemy['slot'] for purpose in ('default_animation_ids','pose_animation_ids') for animation in decision['source'][purpose]} for enemy in combat['enemies']}
                    # Drawings an event's OP3A starts on a sprite (link_on_foot_event).
                    event_drawings=events['source'].get('event_drawings',{}) if events is not None else {}
                    for enemy in combat['enemies']:required_animations.setdefault(enemy['type'],set()).update(event_drawings.get(str(enemy['slot']),()))
                    party_drawings=tuple(sorted(set(self.PARTY_SPRITE_ANIMATIONS)|{animation for slot in party_slots for animation in event_drawings.get(str(slot),())}))
                    assets=importer.install_enemy_sprites(folder,(0,1),effects=effects,required_animation_ids=required_animations)
                    assets.update(importer.install_party_sprites(folder,library,party_drawings,effects=effects,battle_attack_voice_enabled=True))
                    assets.update(importer.install_interface(folder,include_names=True))
                    assets.update(importer.install_interface(folder,result_screen=True))
                    interface=json.loads((folder/assets['battle.interface.'+str(importer.configuration[0])]['file']).read_text())
                    marker=interface['target_marker'];marker_model=len(document['models']);document['models'].append(marker['model'])
                    document['target_markers']=[dict(actor=str(9000+slot),screen_scale=marker['screen_scale']) for slot in actors]
                    document['objects'].extend(dict(id=9000+slot,model=marker_model,position=[0,0,0]) for slot in actors)
                    clips=[];reactions=[]
                    for actor in actors:
                        target=enemies[0] if actor<3 else 0
                        enemy=next((enemy for enemy in combat['enemies'] if enemy['slot']==actor),None)
                        for profile in library if actor<3 else (-1,):
                            bank=f'party.base.{profile}' if actor<3 else f'enemy.{importer.configuration[0]}.{enemy["type"]}'
                            for animation in (2,3,4):
                                clip=effects.on_foot_action(bank,actor,target,animation,0,movement=True,destination_path=['battle','movement_goal'],profile=profile if actor<3 else None)
                                clips.append(dict(actor=actor,character=profile,animation=animation,damage=0,kind='movement',request=clip['request']))
                            if actor<3:
                                clip=effects.party_opening(profile,actor,self.PARTY_POSES['opening'])
                                clips.append(dict(actor=actor,character=profile,animation=self.PARTY_POSES['opening'],damage=-1,kind='opening',request=clip['request']))
                                for animation,kind in ((17,'item_prepare'),(19,'item_cast')):
                                    clip=effects.on_foot_action(bank,actor,target,animation,0,profile=profile)
                                    clips.append(dict(actor=actor,character=profile,animation=animation,damage=0,kind=kind,request=clip['request']))
                            for animation in (8,9,10,12,14,15) if actor<3 else (8,9,10,12):
                                clip=effects.on_foot_action(bank,actor,target,animation,0,reaction=True,profile=profile if actor<3 else None,dynamic_target=True)
                                reactions.append(dict(actor=actor,character=profile,animation=animation,origin=-1,request=clip['request'],generation=['battle_effects','_pool','reaction.'+str(actor),'generation']))
                            if actor<3:
                                descriptor=assets['character.'+({0:'battle-fei',2:'battle-citan'}.get(profile,f'battle-character-{profile}'))]['source']['death']
                                clip=effects.party_death(profile,actor,descriptor)
                            else:clip=effects.on_foot_action(bank,actor,target,21,0,reaction=True,dynamic_target=True)
                            clips.append(dict(actor=actor,character=profile,animation=21,damage=0,kind='death',request=clip['request']))
                            if actor<3:self.install_foot_deathblows(effects,combat,profile,actor,target)
                            animations=tuple(range(7))+tuple(entry['animation'] for kit in combat['party_attacks'] if kit['character']==profile and kit['gear']<0 for entry in kit.get('foot_deathblows',[]) if entry['installed'])+tuple(ability['animation'] for kit in combat['party_attacks'] if kit['character']==profile and kit['gear']<0 for ability in kit.get('techniques',[])) if actor<3 else sorted({operation['value'] for decision in combat['decisions'] if decision['source']['slot']==actor for node in decision['nodes'].values() for edge in node['transitions'] for operation in edge.get('effects',[]) if operation.get('op')=='set' and operation.get('path',[])[:2]==['battle_ai','contexts'] and operation['path'][-1]=='2'})
                            if not animations:raise ValueError('No original enemy attack drawing is referenced.')
                            if actor>=3:clips.extend(self.preparation_clips(effects,combat,bank,actor))
                            for animation in animations:
                                for damage in (self.technique_results(combat,profile,animation) if actor<3 and animation>=22 else (0,4,5) if actor<3 else (-1,0,4,5,6)):
                                    if actor<3 and animation>=22:
                                        technique=next(ability for kit in combat['party_attacks'] if kit['character']==profile and kit['gear']<0 for ability in kit['techniques'] if ability['animation']==animation)
                                        identifier=f'battle.technique.{actor}.{target}.{animation}.{damage}.character.{profile}'
                                        request=effects.compile(identifier,dict(ability=technique['effect'],actor=str(actor),context=dict(origin=str(actor),target=str(target),damage_type=damage),controller_context=dict(recipient_iteration=True,target_slot_path=['battle','attack_drawing_target'],target_path=['battle','attack_target_actor'],target_extent_path=['battle','attack_target_extent'],target_height_path=['battle','attack_target_height'],target_camera_path=['battle','attack_camera_actors'],camera_actors_path=['battle','attack_target_camera_mask'])),None)
                                        root=next(flow for flow in effects.catalog if flow['id']==identifier)
                                        root['enter'].append(dict(op='copy',path=['battle','attack_drawing_target'],value_path=['battle','attack_initial_target']))
                                        clip=dict(request=request)
                                    elif actor>=3:
                                        for clip in self.enemy_attack_clips(effects,combat,bank,actor,target,animation,damage):clips.append(dict(clip,actor=actor,character=profile,animation=animation,damage=damage,kind='attack'))
                                        continue
                                    else:clip=effects.on_foot_action(profile,actor,target,animation,damage,profile=profile,destination_path=['battle','movement_goal'])
                                    clips.append(dict(actor=actor,character=profile,animation=animation,damage=damage,kind='attack',request=clip['request']))
                    item_ids=(1,2,3)
                    for actor in party_slots:
                        for item in item_ids:
                            record=combat['items'][item];effect=record[14]|record[15]<<8;ability=effect&511;bank='ability.'+str(ability)
                            source=effects.source(bank);animation=effect>>9
                            if animation>=struct.unpack_from('<H',source)[0]&63:raise ValueError('Missing original item drawing variant.')
                            header=struct.unpack_from('<H',source,2+animation*2)[0];identifier=f'battle.item.{actor}.{effect}'
                            clip=effects.controller(identifier,bank,header,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(pool_group='item',camera_mode='fit',recipient_iteration=True,damage_type=2,damage_display_path=['battle','display','requested'],sound=dict(kind='ability_sound',ability=ability),context=dict(origin=str(actor),target='0'),target_slot_path=['battle','attack_drawing_target'],target_path=['battle','attack_target_actor'],target_extent_path=['battle','attack_target_extent'],target_height_path=['battle','attack_target_height'],target_camera_path=['battle','attack_camera_actors']))
                            clip['enter_commands'].insert(0,dict(type='actor.attach',args=dict(actor=clip['actor'],target=str(actor),follow=False,inherit_heading=True)))
                            clip['flow']['enter'].append(dict(op='copy',path=['battle','attack_drawing_target'],value_path=['battle','attack_initial_target']))
                            effects.roots.append(identifier)
                            clips.append(dict(actor=actor,character=-1,animation=effect,damage=0,kind='item',request=clip['request']))
                    for actor in actors:
                        enemy=next((enemy for enemy in combat['enemies'] if enemy['slot']==actor),None)
                        for profile in library if actor<3 else (-1,):
                            bank=f'party.base.{profile}' if actor<3 else f'enemy.{importer.configuration[0]}.{enemy["type"]}'
                            installed_reactions={reaction['animation'] for reaction in reactions if reaction['actor']==actor and reaction['character']==profile}
                            for animation in sorted(effects.target_animations.get(str(actor),set())-installed_reactions):
                                clip=effects.on_foot_action(bank,actor,enemies[0] if actor<3 else 0,animation,0,reaction=True,profile=profile if actor<3 else None,dynamic_target=True)
                                reactions.append(dict(actor=actor,character=profile,animation=animation,origin=-1,request=clip['request'],generation=['battle_effects','_pool','reaction.'+str(actor),'generation']))
                    event_links=[]
                    if events is not None:
                        for command,_,_,_ in self.event_sprite_travels(events):
                            args=command['args'];slot=int(args['actor'])
                            if slot<3:
                                if len(library)!=1:raise ValueError('An event sprite travel of a party slot needs a one-member party.')
                                profile=library[0];bank=f'party.base.{profile}'
                            else:
                                enemy=next((enemy for enemy in combat['enemies'] if enemy['slot']==slot),None)
                                if enemy is None:raise ValueError('An event sprite travel names an empty battle slot.')
                                profile=None;bank=f'enemy.{importer.configuration[0]}.{enemy["type"]}'
                            if args['turn']:request=effects.on_foot_action(bank,slot,enemies[0] if slot<3 else 0,2,0,movement=True,destination_path=['battle','movement_goal'],profile=profile,event_travel=True)['request']
                            else:request=next(clip['request'] for clip in clips if clip['kind']=='movement' and clip['actor']==slot and clip['animation']==args['animation'] and clip['character']==(profile if slot<3 else -1))
                            event_links.append(request)
                    effects.link_timelines();assets.update(effects.install(folder,document=document))
                    starters=[]
                    for index,clip in enumerate(clips):
                        identifier=f'battle.drawing.request.{index}';clip['starter']=identifier
                        starters.append(dict(id=identifier,repeatable=True,entry='start',nodes={'start':dict(transitions=[dict(automatic=True,effects=[dict(op='add',path=clip['request'],value=1)],end='complete')])}))
                    program=dict(battle_event_links=event_links,battle_items=list(item_ids),presentation_hz=60,catalog=effects.catalog+starters,world=dict(vars={},entities={},requests={},battle_drawing=list(actors),battle_effects=effects.world,presentation=dict(effects_active=0)),battle_reactions=reactions,battle_clips=clips,party_poses=self.party_pose_program(),interactions={},source=dict(native_combat=True,battle=importer.battle,field=importer.field,variable_signed={}))
                    program['battle_camera']=deepcopy(BattleRulesCompiler.CAMERA_FIT_COMMAND)
                    program['battle_camera']['args_from']=dict(actors=['battle','action_camera_mask'])
                    program['battle_camera']['args']['allow_empty']=True
                    effects.finalize(program,stable_identifiers=True)
                    indexes={flow['id']:index for index,flow in enumerate(program['catalog'])}
                    for clip in program['battle_clips']:
                        clip['starter']=indexes[clip['starter']]
                        if clip['kind']=='opening':clip['program']=indexes[clip['request'][1]]
                    for reaction in program['battle_reactions']:reaction['program']=indexes[reaction['request'][1]]
                    program['source'].pop('symbols',None)
                    event_links=program.pop('battle_event_links')
                    if events is not None:
                        self.link_event_sprite_travels(events,event_links)
                        # The event's flows run beside the drawings: every one is a controller of the scene
                        # and none depends on a drawing program.
                        first=len(program['catalog']);program['catalog'].extend(events['catalog'])
                        program['battle_dependencies'].extend([] for _ in events['catalog'])
                        program['battle_controllers']=list(program.get('battle_controllers',[]))+list(range(first,len(program['catalog'])))
                        presentation=events['world'].pop('presentation');program['world']['presentation'].update(presentation)
                        program['world'].update(events['world']);program['source'].update(event=events['source'])
                    assets.update(AudioAssetImporter.install(importer.disc,folder,sorted(effects.audio_requests),cache=audio_cache))
                    document.update(presentation_hz=60,combatants=[],interface='battle.interface.'+str(importer.configuration[0]),result_interface='battle.result_interface',effect_actors=effects.actors)
                    document['characters']=[dict(id=slot,roster_slot=slot,assets={str(character):{0:'battle-fei',2:'battle-citan'}.get(character,f'battle-character-{character}') for character in library},position=document['party_slots'][slot]['position']) for slot in party_slots]+document['enemy_characters']
                    document['objects'].extend(dict(id=item['id'],model=-1,sprite=True,position=item['position']) for item in document['characters']);document['objects'].extend(effects.actors)
                    for name,filename in list(document['textures'].items()):
                        if filename in assets:continue
                        key=f'graphics/battle.{importer.field}.{importer.battle}.{name}';assets[key]=dict(file=filename);document['textures'][name]=key
                    renames={key:('/'.join((key.split('/',1)[0],namespace+'.'+key.split('/',1)[1])) if '/' in key else key.split('.',1)[0]+'.'+namespace+'.'+key.split('.',1)[1]) for key in assets}
                    renames.update({key[len('character.'):]:renames[key][len('character.'):] for key in assets if key.startswith('character.')})
                    renames.update({key[len('sound/'):]:renames[key][len('sound/'):] for key in assets if key.startswith('sound/')})
                    documents=[document,program]
                    for record in assets.values():
                        path=folder/record['file']
                        if path.suffix=='.json':documents.append(json.loads(path.read_text()))
                        else:documents.append(None)
                    for entry in documents:
                        pending=[entry]
                        while pending:
                            item=pending.pop()
                            if isinstance(item,dict):
                                for key,value in list(item.items()):
                                    mapped=renames.get(key,key)
                                    if mapped!=key:del item[key]
                                    item[mapped]=renames.get(value,value) if isinstance(value,str) else value
                                    if isinstance(value,(dict,list)):pending.append(value)
                            elif isinstance(item,list):
                                for index,value in enumerate(item):
                                    if isinstance(value,str):item[index]=renames.get(value,value)
                                    elif isinstance(value,(dict,list)):pending.append(value)
                    for (key,record),entry in zip(assets.items(),documents[2:]):
                        key=renames[key];path=folder/record['file']
                        if entry is not None:
                            if key not in shared_definitions:
                                shared_definitions[key]=entry;shared_records[key]=record
                            else:
                                if not key.startswith('character.') and shared_definitions[key]!=entry:raise ValueError('Conflicting shared battle definition: '+key)
                                pending=[(shared_definitions[key],entry)]
                                while pending:
                                    existing,addition=pending.pop()
                                    for name,value in addition.items():
                                        if name not in existing:existing[name]=value
                                        elif isinstance(existing[name],dict) and isinstance(value,dict):pending.append((existing[name],value))
                                        elif existing[name]!=value:raise ValueError('Conflicting shared battle animation/frame: '+key+': '+name)
                        else:
                            raw=path.read_bytes();digest=hashlib.sha256(raw).hexdigest()
                            filename='battle-library/assets/'+digest+path.suffix
                            if key in installed and installed[key]['sha256']!=digest:raise ValueError('Conflicting shared battle asset: '+key)
                            target=destination/filename;target.parent.mkdir(parents=True,exist_ok=True)
                            if not target.exists():shutil.copyfile(path,target)
                            installed[key]=dict(record,file=filename,sha256=digest)
                    for suffix,entry in (('',document),('.cinematic',program),('.combat',combat)):
                        filename=f'battle-{importer.field}-{importer.battle}'+('-events' if suffix=='.cinematic' else '-combat' if suffix=='.combat' else '')+'.json'
                        raw=(json.dumps(entry,separators=(',',':'))+'\n').encode();(destination/filename).write_bytes(raw)
                        installed[f'battle.{importer.field}.{importer.battle}'+suffix]=dict(file=filename,sha256=hashlib.sha256(raw).hexdigest(),source=entry['source'])
            for key,entry in shared_definitions.items():
                raw=(json.dumps(entry,sort_keys=True,separators=(',',':'))+'\n').encode();digest=hashlib.sha256(raw).hexdigest()
                filename='battle-library/assets/'+digest+'.json';(destination/filename).write_bytes(raw)
                installed[key]=dict(shared_records[key],file=filename,sha256=digest)
            return installed
        if encounters is not None:raise ValueError('Opening battles do not use normal encounter formation data.')
        if roster is None:raise ValueError('No story party is declared for this battle.')
        if roster.scene=='cinematic':
            from .battle_cinematic import BattleCinematicCompiler
            from .audio_assets import AudioAssetImporter
            destination=Path(destination);destination.mkdir(parents=True,exist_ok=True)
            document=self.export(destination);cinematic=BattleCinematicCompiler(self.disc,self.field,self.battle,compact_identifiers=False,arena=self)
            program=cinematic.compile();program['interactions']={}
            program['source']['variable_signed']={}
            assets={}
            for name,filename in document['textures'].items():
                raw=(destination/filename).read_bytes();installed=f'battle-{self.field}-{self.battle}-{filename}';(destination/installed).write_bytes(raw)
                key=f'graphics/battle.{self.field}.{self.battle}.{name}';assets[key]=dict(file=installed,sha256=hashlib.sha256(raw).hexdigest());document['textures'][name]=key
            for rig in cinematic.rigs.values():assets.update(rig.install(destination))
            assets.update(cinematic.effects.install(destination,document=document))
            assets.update(AudioAssetImporter.install(self.disc,destination,cinematic.audio_requests,cache=audio_cache))
            movies={command['args']['asset']:command['args'] for flow in program['catalog'] for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='movie.play'}
            for asset,args in movies.items():assets[asset]=self.disc.install_movie(destination/(asset.replace('/','-')+'.ogv'),args['file_number'],first_frame=args['first_frame'],final_frame=args['frames'])
            document.update(presentation_hz=60,characters=[],effect_actors=cinematic.effects.actors)
            document['combatants']=[dict(id=int(actor),rig=record['rig'],position=list(record['position'].values()),target=int(program['world']['rig_resources'][actor]['target'])) for actor,record in cinematic.context['actors'].items()]
            document['objects'].extend(dict(id=actor['id'],model=-1,position=actor['position']) for actor in document['combatants'])
            document['objects'].extend(cinematic.effects.actors)
            for suffix,value in (('',document),('.cinematic',program)):
                filename=f'battle-{self.field}-{self.battle}'+suffix+'.json';raw=(json.dumps(value,separators=(',',':'))+'\n').encode();(destination/filename).write_bytes(raw)
                assets[f'battle.{self.field}.{self.battle}'+suffix]=dict(file=filename,sha256=hashlib.sha256(raw).hexdigest())
            return assets
        if roster.scene is None and (roster.mounted or roster.both_forms):
            from copy import deepcopy
            from .battle_cinematic import BattleCinematicCompiler
            from .battle_rules import BattleRulesCompiler
            from .audio_assets import AudioAssetImporter
            from .battle_effects import BattleEffectCompiler
            # A member who boards during the battle runs its event script live beside the combat.
            interactive=bool(roster.both_forms)
            bodies=self.gear_slots();party_slots=tuple(slot for slot,_,_ in bodies)
            destination=Path(destination);destination.mkdir(parents=True,exist_ok=True)
            # A formation with an event (flag 0x20) keeps it: the opening runs to its OP22 before
            # combat and battle end runs it once more (800712e4, 80071548).
            scripted=interactive or bool(self.configuration[1]&0x20) and (self.field,self.battle) not in self.EVENTLESS
            # A MountedPartyChoice is linked once per (slot, Gear): every pool member's kit is installed, the
            # first ordering seats the placeholder slots, and each player-filled slot gets one body (rig bank)
            # per Gear it can hold; the live pilot's is activated at entry.
            choice=isinstance(roster,MountedPartyChoice)
            seated=roster.orderings()[0] if choice else roster.members;library=roster.pool if choice else roster.members
            slot_pilots=self.slot_pilots()
            if choice:
                from .battle_events import BattleEventCompiler
                # Battle events name party members by character (801e5a98 resolves the slot holding it), so the
                # event program must not depend on the order the player picked.
                linked={json.dumps(BattleEventCompiler.from_disc(self.disc,self.field,self.battle,compact_invocations=True,native_encounter=not scripted,combat_events=scripted,party=order),sort_keys=True) for order in roster.orderings()}
                if len(linked)!=1:raise ValueError('The battle event names a party member whose slot the player picks.')
            document=self.export(destination);combat=self.native_combat(library,mounted_party=library if roster.mounted else (),both_forms=roster.both_forms,combat_events=scripted,seated=seated)
            context=self.event_context(self.rig_importers())
            choices=context.get('party_choices',{})
            document['combatants']=[dict(id=int(actor),rig=body['rig'],position=list(body['position'].values()),**(dict(gear=gear) if actor in choices else {})) for actor,record in context['actors'].items() if record.get('rig') for gear,body in (choices[actor].items() if actor in choices else ((None,record),))]
            cinematic=BattleCinematicCompiler(self.disc,self.field,self.battle,compact_identifiers=False,native_encounter=not scripted,combat_events=scripted,arena=self,party=seated)
            cinematic.context['cinematic_without_damage_display']=False
            if interactive:
                for slot in party_slots:cinematic.context['actors'][str(slot)]['mixed']=True
            cinematic.program['source']['native_combat']=True
            cinematic.program['source']['variable_signed']={}
            cinematic.program['world'].update(vars={},entities={},requests={},battle_drawing=list(party_slots)+[enemy['slot'] for enemy in combat['enemies']])
            clips=[];reactions=[];assets={};effects=None
            foot_enemies=[enemy for enemy in combat['enemies'] if not enemy['mounted'] and enemy['character']['max_hp']>0]
            required_animations={enemy['type']:{animation for decision in combat['decisions'] if decision['source']['slot']==enemy['slot'] for purpose in ('default_animation_ids','pose_animation_ids') for animation in decision['source'][purpose]} for enemy in foot_enemies}
            if foot_enemies and not interactive:
                geometry={str(slot):dict(height_path=['battle_frames',str(slot),'frame_height'],extent_path=['battle_frames',str(slot),'frame_extent'],source_scale_path=['battle_slots',str(slot),'source_scale'],**{key:context['actors'][str(slot)][key] for key in ('rig',) if key in context['actors'][str(slot)]}) for slot in party_slots+tuple(enemy['slot'] for enemy in combat['enemies'])}
                effects=BattleEffectCompiler(self.disc,geometry,asset_namespace=f'{self.field}.{self.battle}'+self.party_suffix.replace('.party.','.party'),clock_path=['presentation','actor_tick'],serial_actor_pool=True)
                assets.update(self.install_enemy_sprites(destination,(0,1),effects=effects,required_animation_ids=required_animations))
            if interactive:
                # The boarding members' on-foot bodies and the enemy sprites share one effect linker,
                # created before any on-foot enemy drawing is compiled.
                geometry={str(slot):dict(height_path=['battle_frames',str(slot),'frame_height'],extent_path=['battle_frames',str(slot),'frame_extent'],source_scale_path=['battle_slots',str(slot),'source_scale'],**{key:context['actors'][str(slot)][key] for key in ('rig',) if key in context['actors'][str(slot)]},mixed=slot in party_slots) for slot in party_slots+tuple(enemy['slot'] for enemy in combat['enemies'])}
                effects=BattleEffectCompiler(self.disc,geometry,asset_namespace=f'{self.field}.{self.battle}'+self.party_suffix.replace('.party.','.party'),clock_path=['presentation','actor_tick'],serial_actor_pool=True)
                assets.update(self.install_party_sprites(destination,roster.both_forms,self.PARTY_SPRITE_ANIMATIONS,effects=effects,battle_attack_voice_enabled=True))
                assets.update(self.install_enemy_sprites(destination,(0,1),effects=effects,required_animation_ids=required_animations))
            for enemy in foot_enemies:
                actor=enemy['slot'];body=cinematic.context['actors'][str(actor)]
                body.update(mixed=True,reaction_animations={0:0,1:1,8:8,9:9,10:12,11:12,12:12,13:12,14:12})
                context['actors'][str(actor)].update(body)
                bank=f'enemy.{self.configuration[0]}.{enemy["type"]}'
                for animation in (2,3,4):
                    clip=effects.on_foot_action(bank,actor,0,animation,0,movement=True,destination_path=['battle','movement_goal'])
                    clips.append(dict(actor=actor,character=-1,animation=animation,damage=0,kind='movement',request=clip['request']))
                for animation in (8,9,10,12):
                    clip=effects.on_foot_action(bank,actor,0,animation,0,reaction=True,dynamic_target=True)
                    reactions.append(dict(actor=actor,character=-1,animation=animation,origin=-1,request=clip['request'],program=clip['flow']['id'],generation=['battle_effects','_pool','reaction.'+str(actor),'generation']))
                clip=effects.on_foot_action(bank,actor,0,21,0,reaction=True,dynamic_target=True)
                clips.append(dict(actor=actor,character=-1,animation=21,damage=0,kind='death',request=clip['request']))
                clips.extend(self.preparation_clips(effects,combat,bank,actor))
                animations=sorted({animation for flow in combat['decisions'] if flow['source']['slot']==actor for animation in flow['source']['animation_ids']})
                for animation in animations:
                    for damage in (-1,0,4,5,6):
                        for clip in self.enemy_attack_clips(effects,combat,bank,actor,0,animation,damage):clips.append(dict(clip,actor=actor,character=-1,animation=animation,damage=damage,kind='attack'))
            for actor,profile,_ in bodies if interactive else ():
                bank=f'party.base.{profile}';target=combat['enemies'][0]['slot']
                for animation in (2,3,4):
                    clip=effects.on_foot_action(bank,actor,target,animation,0,movement=True,destination_path=['battle','movement_goal'],profile=profile)
                    clips.append(dict(actor=actor,character=profile,gear=-1,animation=animation,damage=0,kind='movement',request=clip['request']))
                for animation in (8,9,10,12,14,15):
                    clip=effects.on_foot_action(bank,actor,target,animation,0,reaction=True,profile=profile,dynamic_target=True)
                    reactions.append(dict(actor=actor,character=profile,gear=-1,animation=animation,origin=-1,request=clip['request'],generation=['battle_effects','_pool','reaction.'+str(actor),'generation']))
                descriptor=assets['character.'+self.party_sprite_identifier(profile)]['source']['death'];clip=effects.party_death(profile,actor,descriptor)
                clips.append(dict(actor=actor,character=profile,gear=-1,animation=21,damage=0,kind='death',request=clip['request']))
                opening=effects.party_opening(profile,actor,self.PARTY_POSES['opening'])
                clips.append(dict(actor=actor,character=profile,gear=-1,animation=self.PARTY_POSES['opening'],damage=-1,kind='opening',request=opening['request']))
                preparation=effects.on_foot_action(bank,actor,target,17,0,profile=profile)
                clips.append(dict(actor=actor,character=profile,gear=-1,animation=17,damage=0,kind='item_prepare',request=preparation['request']))
                techniques={ability['animation']:ability for kit in combat['party_attacks'] if kit['character']==profile and kit['gear']<0 for ability in kit['techniques']}
                self.install_foot_deathblows(effects,combat,profile,actor,target)
                deathblows=[entry['animation'] for kit in combat['party_attacks'] if kit['character']==profile and kit['gear']<0 for entry in kit.get('foot_deathblows',[]) if entry['installed']]
                for animation in (*range(7),*deathblows,*techniques):
                    for damage in (self.technique_results(combat,profile,animation) if animation in techniques else (0,4,5)):
                        if animation in techniques:
                            identifier=f'battle.technique.{actor}.{target}.{animation}.{damage}.character.{profile}'
                            request=effects.compile(identifier,dict(ability=techniques[animation]['effect'],actor=str(actor),context=dict(origin=str(actor),target=str(target),damage_type=damage),controller_context=dict(recipient_iteration=True,target_slot_path=['battle','attack_drawing_target'],target_path=['battle','attack_target_actor'],target_extent_path=['battle','attack_target_extent'],target_height_path=['battle','attack_target_height'],target_camera_path=['battle','attack_camera_actors'],camera_actors_path=['battle','attack_target_camera_mask'])),None)
                            next(flow for flow in effects.catalog if flow['id']==identifier)['enter'].append(dict(op='copy',path=['battle','attack_drawing_target'],value_path=['battle','attack_initial_target']))
                            clip=dict(request=request)
                        else:clip=effects.on_foot_action(profile,actor,target,animation,damage,profile=profile,destination_path=['battle','movement_goal'])
                        clips.append(dict(actor=actor,character=profile,gear=-1,animation=animation,damage=damage,kind='attack',request=clip['request']))
            for index,clip in enumerate(clips):
                identifier=f'battle.drawing.request.{index}';clip['starter']=identifier
                cinematic.program['catalog'].append(dict(id=identifier,repeatable=True,entry='start',nodes={'start':dict(transitions=[dict(automatic=True,effects=[dict(op='add',path=clip['request'],value=1)],end='complete')])}))
            def drawing(actor,target,animation,damage,kind,ability=None,pilot=None):
                # A party drawing belongs to one pilot and Gear (BattleDrawings filters clips by the live Gear);
                # a slot the player fills has one per Gear, and the request inside resolves every other named
                # player-filled slot by the Gear it holds when the drawing runs.
                fixed=str(actor) in cinematic.gear_choices
                identifier=f'battle.drawing.{kind}.{actor}.{target}.{animation}.{damage}'+(f'.gear.{pilot[1]}' if fixed else '')
                def action(selected):
                    return dict(automatic=True,commands=[dict(type='battle.rig_action',args=dict(actor=str(actor),origin=str(actor),target=str(target),action=animation,damage_type=damage,**(dict(ability=selected) if selected is not None else {})),**{'await':True})],to='finished')
                nodes=dict(finished=dict(transitions=[dict(action='event.complete',end='complete')]))
                if isinstance(ability,tuple) and not cinematic.ability_needed(actor,target,animation,(damage,),gears={str(actor):pilot[1]} if fixed else None):ability=None
                if isinstance(ability,tuple):
                    nodes['start']=dict(transitions=[dict(automatic=True,when=dict(path=['battle','prepared_ability'],value=selected),to=f'ability.{selected}') for selected in ability])
                    for selected in ability:nodes[f'ability.{selected}']=dict(transitions=[action(selected)])
                else:nodes['start']=dict(transitions=[action(ability)])
                cinematic.program['catalog'].append(dict(id=identifier,repeatable=True,entry='start',nodes=nodes))
                if fixed:cinematic.program['catalog'][-1]['source']=dict(gears={str(actor):pilot[1]})
                clips.append(dict(kind=kind,actor=actor,character=pilot[0] if actor<3 else -1,gear=pilot[1] if actor<3 else -1,target=-1 if kind=='death' else target,animation=animation,damage=damage,starter=identifier))
            for actor,pilot in [(slot,pilot) for slot in party_slots for pilot in slot_pilots[slot]]+[(enemy['slot'],None) for enemy in combat['enemies']]:
                gears={str(actor):pilot[1]} if str(actor) in cinematic.gear_choices else {}
                if actor<3:
                    profile=next(profile for profile in combat['party_attacks'] if profile['character']==pilot[0] and profile['gear']==pilot[1])
                    targets=[enemy['slot'] for enemy in combat['enemies'] if context['actors'][str(enemy['slot'])].get('rig') or context['actors'][str(enemy['slot'])].get('reaction_animations')]
                    # Tier Deathblows (records 3..11) share the basic-attack action bank. One whose
                    # drawing is not yet convertible stays in the record table but is marked
                    # uninstalled, so the command refuses it instead of playing nothing.
                    deathblows=[]
                    for entry in profile.get('gear_attacks',[]):
                        entry['installed']=entry['record']<3 or 3<=entry['record']<12 and all(cinematic.convertible(actor,target,entry['animation'],gears=gears) for target in targets)
                        if 3<=entry['record']<12 and entry['installed']:deathblows.append(entry['animation'])
                    animations=[entry['animation'] for entry in profile['inputs'][0]]+deathblows+[entry['animation'] for entry in profile.get('techniques',[])]
                    # A Gear status record publishes no damage result when applied (FFh) and result 6 otherwise.
                    status_animations={entry['animation'] for entry in profile.get('techniques',[]) if profile['records'][entry['record']]['operation']=='gear_status'}
                    # Special Options (8008add0 performs record 37+i): a self-targeted record (descriptor 4000h) draws on
                    # its own Gear, the others on each opponent. One whose drawing does not convert stays uninstalled.
                    self_drawn=[]
                    for entry in profile.get('special_options',[]):
                        if entry is None or entry.get('installed') is False:continue
                        recipients=[actor] if entry['descriptor']&0x4000 else targets
                        if not all(cinematic.convertible(actor,target,entry['animation'],with_effects=True,gears=gears) for target in recipients):
                            entry.update(installed=False,reason='Unconverted Special Option drawing.');continue
                        entry['installed']=True
                        if entry['descriptor']&0x4000:self_drawn.append(entry['animation'])
                        elif entry['animation'] not in animations:animations.append(entry['animation'])
                    for animation in self_drawn:
                        for damage in (0,2,4,5):drawing(actor,actor,animation,damage,'attack',pilot=pilot)
                else:
                    if not context['actors'][str(actor)].get('rig'):continue
                    animations=sorted({animation for flow in combat['decisions'] if flow['source']['slot']==actor for animation in flow['source']['animation_ids']})
                    targets=[int(target) for target,body in context['actors'].items() if body.get('rig') or body.get('reaction_animations')]
                    status_animations=set()
                preloaded={ability for flow in combat['decisions'] if flow['source']['slot']==actor for ability in flow['source'].get('ability_ids',())}
                # 800b9eac..800b9f00 keeps the low nine bits of a queued context 13 (800d39e4).
                if any(ability>=512 for ability in preloaded):raise ValueError('A queued ability resource exceeds the nine bits its preparation keeps.')
                # With several, an action that plays the prepared resource (OP73) selects its variant by the one the
                # last context 13 loaded (battle/prepared_ability); one that does not plays without any.
                ability=next(iter(preloaded)) if len(preloaded)==1 else tuple(sorted(preloaded)) if preloaded else None
                if not animations:cinematic.variant(str(actor),str(actor),'0',10,0,gears=dict(gears,**{slot:min(cinematic.gear_choices[slot]) for slot in cinematic.named_choices('0') if slot not in gears}))
                if actor<3:drawing(actor,actor,21,0,'death',pilot=pilot)
                else:
                    for animation in sorted({pose for flow in combat['decisions'] if flow['source']['slot']==actor for pose in flow['source']['pose_animation_ids']}):drawing(actor,actor,animation,0,'pose')
                for target in targets:
                    if animations:
                        drawing(actor,target,2,0,'approach',pilot=pilot);drawing(actor,target,4,0,'return',pilot=pilot)
                    for animation in animations:
                        for damage in (-1,6) if animation in status_animations else (0,2,4,5) if actor<3 else (-1,0,2,4,5,6):drawing(actor,target,animation,damage,'attack',ability=ability,pilot=pilot)
            cinematic.program.update(battle_clips=clips,battle_reactions=reactions)
            if effects is None and (self.field,self.battle)==(70,15):
                # Each Calamity attack variant nests its falling-debris drawings six
                # levels deep; one serial pool keeps ~700 actors instead of ~27k.
                effects=BattleEffectCompiler(self.disc,cinematic.context['actors'],asset_namespace=f'{self.field}.{self.battle}'+self.party_suffix.replace('.party.','.party'),clock_path=['presentation','actor_tick'],serial_actor_pool=True)
            program=cinematic.compile(effects=effects);clips=program['battle_clips'];reactions=program['battle_reactions'];indexes={flow['id']:index for index,flow in enumerate(program['catalog'])}
            for clip in clips:
                clip['starter']=indexes[clip['starter']]
                if clip['kind']=='opening':clip['program']=indexes[clip['request'][1]]
            for reaction in reactions:reaction['program']=indexes[reaction.get('program',reaction['request'][1])]
            if interactive:program['party_poses']=self.party_pose_program()
            program.update(battle_clips=clips,battle_controllers=list(range(len(program['catalog']))),battle_reactions=reactions,interactions={},embedded_deaths=[int(actor) for actor,record in cinematic.context['actors'].items() if record.get('rig') and 3<=int(actor)<11],battle_heights=[[int(actor),int(record['height']*64)] for actor,record in cinematic.context['actors'].items() if int(actor)<11 and actor not in cinematic.gear_choices]+[[int(actor),int(record['height']*64),gear,record['rig']] for actor,bodies in cinematic.gear_choices.items() for gear,record in bodies.items()])
            # Detached Gear parts are hidden copies of their source's model, not combatants.
            document['combatants'].extend(dict(id=int(actor),rig=record['rig'],position=list(record['position'].values()),hidden=True) for actor,record in cinematic.context['actors'].items() if 'clone_of' in record)
            program['battle_camera']=deepcopy(BattleRulesCompiler.CAMERA_FIT_COMMAND)
            program['battle_camera']['args_from']=dict(actors=['battle','action_camera_mask']);program['battle_camera']['args']['allow_empty']=True
            for name,filename in document['textures'].items():
                raw=(destination/filename).read_bytes();installed=f'battle-{self.field}-{self.battle}-{filename}';(destination/installed).write_bytes(raw)
                key=f'graphics/battle.{self.field}.{self.battle}.{name}';assets[key]=dict(file=installed,sha256=hashlib.sha256(raw).hexdigest());document['textures'][name]=key
            for rig in cinematic.rigs.values():assets.update(rig.install(destination))
            assets.update(cinematic.effects.install(destination,document=document))
            assets.update(AudioAssetImporter.install(self.disc,destination,cinematic.audio_requests,cache=audio_cache))
            assets.update(self.install_interface(destination,include_names=True));assets.update(self.install_interface(destination,result_screen=True))
            interface=json.loads((destination/assets['battle.interface.'+str(self.configuration[0])]['file']).read_text());marker=interface['target_marker'];marker_model=len(document['models']);document['models'].append(marker['model'])
            actors=program['world']['battle_drawing'];document['target_markers']=[dict(actor=str(9000+slot),screen_scale=marker['screen_scale']) for slot in actors]
            document['objects'].extend(dict(id=9000+slot,model=marker_model,position=[0,0,0]) for slot in actors)
            characters=([dict(id=slot,roster_slot=slot,assets={str(character):self.party_sprite_identifier(character)},position=document['party_slots'][slot]['position']) for slot,character,_ in bodies]+document['enemy_characters']) if interactive else [character for character in document['enemy_characters'] if any(enemy['slot']==character['id'] for enemy in foot_enemies)]
            document.update(presentation_hz=60,interface='battle.interface.'+str(self.configuration[0]),result_interface='battle.result_interface',effect_actors=cinematic.effects.actors,characters=characters)
            for actor in document['combatants']:
                actor['target']=(3 if interactive else 4) if actor['id']==0 else 0
                if not any(item['id']==actor['id'] for item in document['objects']):document['objects'].append(dict(id=actor['id'],model=-1,position=actor['position']))
            for character in characters:
                existing=next((item for item in document['objects'] if item['id']==character['id']),None)
                if existing is None:document['objects'].append(dict(id=character['id'],model=-1,position=character['position'],sprite=True))
                else:existing['sprite']=True
            document['objects'].extend(cinematic.effects.actors)
            ordering=getattr(self,'party_suffix','')
            for suffix,value in (('',document),('.combat',combat),('.cinematic',program)):
                filename=f'battle-{self.field}-{self.battle}{ordering.replace(".","-")}{suffix}.json';raw=(json.dumps(value,separators=(',',':'))+'\n').encode();(destination/filename).write_bytes(raw)
                assets[f'battle.{self.field}.{self.battle}'+ordering+suffix]=dict(file=filename,sha256=hashlib.sha256(raw).hexdigest())
            return assets
        if roster.scene!='opening':raise ValueError('An on-foot battle whose event script runs beyond its halt prelude has no converted linker.')
        import tempfile
        destination = Path(destination)
        destination.mkdir(parents=True,exist_ok=True)
        assets = {}
        with tempfile.TemporaryDirectory(prefix='xeno-battle-') as temporary:
            temporary = Path(temporary)
            document = self.export(temporary)
            assets.update(self.install_party_sprites(destination,[2],(0,1,11,17,20),battle_attack_voice_enabled=False))
            layout=self.configuration[5]&127
            if layout>=4:raise ValueError('Invalid on-foot party formation.')
            x,z=struct.unpack_from('<2h',self.config,4+layout*32)
            document['characters']=[dict(id=1,character=2,asset='battle-citan',position=[x/64,0,z/64])]
            document['objects'].append(dict(id=1,model=-1,position=[x/64,0,z/64],sprite=True))
            for name,filename in list(document['textures'].items()):
                raw = (temporary/filename).read_bytes()
                installed = f'battle-{self.field}-{self.battle}-{filename}'
                (destination/installed).write_bytes(raw)
                key = f'graphics/battle.{self.field}.{self.battle}.{name}'
                assets[key] = dict(file=installed,sha256=hashlib.sha256(raw).hexdigest())
                document['textures'][name] = key
            for rig in self.rig_importers().values():assets.update(rig.install(destination))
            from .battle_choreography import BattleChoreographyCompiler
            choreography=BattleChoreographyCompiler.from_disc(self.disc)
            raw=(json.dumps(choreography,separators=(',',':'))+'\n').encode()
            filename=f'battle-{self.field}-{self.battle}-choreography.json'
            (destination/filename).write_bytes(raw)
            document['choreography']=f'battle.{self.field}.{self.battle}.choreography'
            assets[document['choreography']]=dict(file=filename,sha256=hashlib.sha256(raw).hexdigest(),source=choreography['source'])
            from .battle_events import BattleEventCompiler
            events=BattleEventCompiler.from_disc(self.disc,self.field,self.battle)
            raw=(json.dumps(events,separators=(',',':'))+'\n').encode()
            filename=f'battle-{self.field}-{self.battle}-events.json'
            (destination/filename).write_bytes(raw)
            document['events']=f'battle.{self.field}.{self.battle}.events'
            assets[document['events']]=dict(file=filename,sha256=hashlib.sha256(raw).hexdigest(),source=events['source'])
            from .battle_cinematic import BattleCinematicCompiler
            cinematic=BattleCinematicCompiler(self.disc)
            program=cinematic.compile(document.pop('ambient_particles',()))
            assets.update(cinematic.effects.install(destination,document=document))
            raw=(json.dumps(program,separators=(',',':'))+'\n').encode()
            filename=f'battle-{self.field}-{self.battle}-cinematic.json'
            (destination/filename).write_bytes(raw)
            document['cinematic']=f'battle.{self.field}.{self.battle}.cinematic'
            assets[document['cinematic']]=dict(file=filename,sha256=hashlib.sha256(raw).hexdigest(),source=program['source'])
            document['effect_actors']=program['effect_actors']
            document['objects'].extend(program['effect_actors'])
            document['combatants'] = []
            for slot in (0,3,4,5,6,7):
                position_slot = 0 if slot==0 else self.configuration[24+slot-3]&127
                x,z = struct.unpack_from('<2h',self.config,0x100+position_slot*8+(0 if slot==0 else 4))
                rig = self.rig_namespace+('-weltall' if slot==0 else f'-enemy{self.configuration[slot+5]&127}')
                document['combatants'].append(dict(id=slot,rig=rig,position=[x/64,0,z/64],target=int(program['world']['rig_resources'][str(slot)]['target'])))
                document['objects'].append(dict(id=slot,model=-1,position=[x/64,0,z/64],sprite=True))
            assets.update(self.install_interface(destination));document['interface']='battle.interface'
            filename = f'battle-{self.field}-{self.battle}.json'
            raw = (json.dumps(document,separators=(',',':'))+'\n').encode()
            (destination/filename).write_bytes(raw)
            assets[f'battle.{self.field}.{self.battle}'] = dict(file=filename,sha256=hashlib.sha256(raw).hexdigest(),source=document['source'])
        return assets

    @staticmethod
    def encounter_block(disc,field):
        """The 0x200 formation block and weight rows a battle is launched with.

        A field carries one at bundle +0x148. The world-map program copies the
        block of the encounter region under the party to the same kernel buffer
        (0x80075fc8..0x8007606c -> 0x800658dc), so a region is addressed here as
        source WORLD_MAP_ENCOUNTER_SOURCE + configuration*16 + region.
        """
        from .xenogears_disc import unpack
        from .worldmap_package import WORLD_MAP_ENCOUNTER_SOURCE,WorldMapPackage
        if field>=WORLD_MAP_ENCOUNTER_SOURCE:
            configuration,region=divmod(field-WORLD_MAP_ENCOUNTER_SOURCE,16)
            return WorldMapPackage.region_block(disc,configuration,region)
        bundle = disc.field(field)
        return unpack(bundle[struct.unpack_from('<I',bundle,0x148)[0]:])

    def __init__(self,disc,field=2,battle=1,*,roster=None):
        self.disc,self.field,self.battle = disc,field,battle
        if roster is not None and not isinstance(roster,(BattleRoster,MountedPartyChoice)):raise ValueError('A battle roster must be declared as a BattleRoster or a MountedPartyChoice.')
        # How a MountedPartyChoice is linked: 'slot' (once per slot and Gear, one battle) or 'ordering' (one
        # battle per slot order, install_party_choice).
        self.party_linking='slot'
        # Asset key suffix of the one ordering a MountedPartyChoice install links (see install_party_choice).
        # Effect assets are linked against the bodies in the slots (target heights, recipients), so they are
        # namespaced per ordering as well.
        self.party_suffix=''
        self.roster=roster if roster is not None else story_roster(field,battle)
        from .worldmap_package import WORLD_MAP_ENCOUNTER_SOURCE
        self.world_map=field>=WORLD_MAP_ENCOUNTER_SOURCE
        self.rig_namespace=f'battle-{field}-{battle}'
        encounters = self.encounter_block(disc,field)
        if not 0<=battle<16 or len(encounters)<512:raise ValueError('Invalid battle configuration.')
        self.encounter_weights=tuple(encounters[0x200:0x210])
        self.configuration = encounters[battle*32:(battle+1)*32]
        self.arena = self.configuration[2]
        self.raw_model = disc.file(disc.dirs[15]+4+self.arena*2)
        self.raw_config = disc.file(disc.dirs[15]+5+self.arena*2)
        self.data1 = self.parts(self.raw_model)
        self.config = self.raw_config[4:]
        if len(self.data1)!=5 or len(self.config)<0x514:raise ValueError('Unsupported battle environment resource layout.')
        self.relocate = False
        self.vram = [0]*(512*1024)
        self.textures = {}

    def export(self,destination):
        destination = Path(destination)
        destination.mkdir(parents=True,exist_ok=True)
        self.load_textures()
        geometry = self.model(self.data1[1])
        scale = struct.unpack_from('<h',self.parts(self.data1[3])[0],8)[0]/4096
        models,objects,variants = [],[],{}
        smoke_emitters=[]
        smoke_shapes={}
        opening=(self.field,self.battle)==(2,1)
        if opening:
            # Native smoke reconstruction uses puffs from the original cloud atlas.
            # Rising, expanding, fading particles replace the rigid column cards;
            # this is an audiovisual enhancement, not recovered PS1 effect code.
            geometry_smoke=geometry['blocks'][0]['groups'][0]
            _,page,palette,*_=geometry_smoke['texture'].split('-')
            cloud=self.textures[self.texture(int(page,16),int(palette,16),(8,102,44,42))].convert('RGBA')
            pixels=np.asarray(cloud).copy()
            alpha=np.clip(pixels[:,:,:3].max(axis=2).astype(float)*4,0,255).astype(np.uint8)
            pixels[:,:,:3]=72
            pixels[:,:,3]=alpha
            self.textures['smoke-puff']=Image.fromarray(pixels)
            smoke_shapes['smoke']=dict(texture='smoke-puff',size=[1,1],offset=[0,0],filter='linear')
        for offset in range(0,len(self.data1[2]),4):
            model,parent = struct.unpack_from('<2h',self.data1[2],offset)
            if model==-2:break
            if parent!=-1 or not 0<=model<len(geometry['blocks']):raise ValueError('Unsupported battle environment bone hierarchy.')
            x,y,z,mode = struct.unpack_from('<3hH',self.data1[4],offset*2)
            if mode not in range(8):raise ValueError('Unknown battle environment presentation mode.')
            variant = (model,mode)
            if variant not in variants:
                variants[variant] = len(models)
                block = json.loads(json.dumps(geometry['blocks'][model]))
                for group in block['groups']:
                    group['billboard'] = {1:'y',2:'full'}.get(mode,'none')
                    group['unshaded'] = True
                    group['vertices'] = [[coordinate*scale for coordinate in vertex] for vertex in group['vertices']]
                models.append(dict(blocks=[block]))
            identifier=100+offset//4
            smoke=opening and model in (0,1,2) and mode==1
            objects.append(dict(id=identifier,model=-1 if smoke else variants[variant],position=[x/64,-y/64,z/64],rotation_radians=[0,0,0],sprite=smoke,depth_mode=mode))
            if smoke:
                height=max(v[1] for b in models[variants[variant]]['blocks'] for g in b['groups'] for v in g['vertices'])
                smoke_emitters.append(dict(actor=str(identifier),shape='smoke',count=8,delay=0,emission_ticks=32767,start_delay=0,end_delay=160,prewarm=True,blend='mix',start_range=0.35,end_range=1.5,start_x=0,start_y=0.5,start_z=0,end_x=0,end_y=height,end_z=0,speed=height/160,width=1.5,height=1.5,width_delta=0.018,height_delta=0.018,alpha=0.7,fade_in=16,fade_out=64,random_rotation=True,rotation_speed=0.002))
        points = struct.unpack_from('<6h',self.config,0x47c)
        walkmeshes=[]
        vertices_offset,triangles_offset=struct.unpack_from('<2I',self.config,0x50c)
        if vertices_offset or triangles_offset:
            if not 0x514<=vertices_offset<triangles_offset<=len(self.config)-4 or (triangles_offset-vertices_offset)%8:raise ValueError('Invalid battle terrain offsets.')
            vertices=[]
            for offset in range(vertices_offset,triangles_offset,8):
                x,y,z=struct.unpack_from('<3h',self.config,offset)
                vertices.append([x/64,-y/64,z/64])
            count=struct.unpack_from('<I',self.config,triangles_offset)[0]
            if not count or triangles_offset+4+count*14>len(self.config):raise ValueError('Invalid battle terrain triangle count.')
            triangles=[]
            for index in range(count):
                a,b,c,n0,n1,n2,flags,_=struct.unpack_from('<6h2B',self.config,triangles_offset+4+index*14)
                if any(vertex<0 or vertex>=len(vertices) for vertex in (a,b,c)) or any(neighbour<-1 or neighbour>=count for neighbour in (n0,n1,n2)):raise ValueError('Invalid battle terrain connectivity.')
                triangles.append(dict(vertices=[a,b,c],neighbours=[n0,n1,n2],flags=flags,walkable=True))
            walkmeshes.append(dict(vertices=vertices,triangles=triangles))
        document = dict(particle_shapes=smoke_shapes,ambient_particles=smoke_emitters,schema=1,models=models,objects=objects,walkmeshes=walkmeshes,entries=[],textures={},camera=dict(target=[points[0]/64,-points[1]/64,points[2]/64],eye=[points[3]/64,-points[4]/64,points[5]/64]),source=dict(field=self.field,battle=self.battle,arena=self.arena,event=self.configuration[3],model_sha256=hashlib.sha256(self.raw_model).hexdigest(),configuration_sha256=hashlib.sha256(self.raw_config).hexdigest()))
        if not opening:
            document['party_slots']=[];document['enemy_characters']=[]
            roster=self.disc.file(self.disc.dirs[13]+self.configuration[0]*2+1)
            for side in ('party','enemy'):
                counts={}
                for index in range(3 if side=='party' else 8):
                    value=self.configuration[4+index] if side=='party' else self.configuration[8+index]
                    if value&127==127:continue
                    layout=value&127 if side=='party' else self.configuration[24+index]&127
                    if value&128:
                        if layout>=8:raise ValueError('Invalid Gear formation row.')
                        x,z=struct.unpack_from('<2h',self.config,0x100+layout*8+(0 if side=='party' else 4))
                        document.setdefault('combatants',[]).append(dict(id=index if side=='party' else 3+index,rig=self.rig_namespace+('-weltall' if side=='party' else f'-enemy{self.enemy_gear_model(value&127)}'),position=[x/64,0,z/64]))
                        continue
                    member=counts.get(layout,0);counts[layout]=member+1
                    if layout>=4 or member>=(3 if side=='party' else 5):raise ValueError('Unsupported on-foot formation.')
                    x,z=struct.unpack_from('<2h',self.config,4+layout*32+(member+(0 if side=='party' else 3))*4)
                    if side=='party':document['party_slots'].append(dict(slot=index,position=[x/64,0,z/64]))
                    else:document['enemy_characters'].append(dict(id=3+index,enemy=value&127,animation=roster[8+(value&127)*12+11],asset=f'enemy-{self.configuration[0]}-{value&127}',position=[x/64,0,z/64]))
        document['background_layers'] = []
        # Retail loader 801e7580: six 40-byte environment descriptors.
        for index in range(6):
            base = 0x360+index*40
            kind = struct.unpack_from('<H',self.config,base+24)[0]
            if kind==0:continue
            anchor=struct.unpack_from('<3i',self.config,base)
            if kind==3:
                x,y,tile,altitude,_,cx,cy,spacing,_,_,_,_=struct.unpack_from('<12H',self.config,base+16)
                if not tile or tile>256 or tile&(tile-1) or not spacing or x%64 or y%256:raise ValueError('Unsupported cloud-plane texture layout.')
                texture=self.texture((x//64)|((y//256)<<4),cy*64+cx//16)
                name=f'clouds-{index}';self.textures[name]=self.textures[texture].crop((0,0,tile,tile))
                colors=[[channel/255 for channel in self.config[0x458+band*4:0x45b+band*4]] for band in range(3)]
                u,v=struct.unpack_from('<2h',self.config,0x454)
                pitch_gain=struct.unpack_from('<h',self.config,0x452)[0]
                tilt_curve=[]
                for step in range(65):
                    pitch=-math.pi/2+step*math.pi/64
                    source_pitch=round(-pitch*4096/math.tau)
                    angle=math.trunc((source_pitch-256)*pitch_gain/512)
                    angle=math.trunc(angle*(1024-abs(source_pitch))/1024)
                    tilt_curve.append([pitch,-angle*math.tau/4096])
                document['background_layers'].extend([
                    dict(mode='gradient',colors=colors,reference_size=[320,224],height=-anchor[1]/64,distance=anchor[2]/64,band_width=64,priority=-128),
                    dict(mode='plane',texture=name,height=altitude/64,camera_height_scale=0.25,world_period=spacing*2/64,uv_velocity=[u*60/(16*tile),v*60/(16*tile)],pitch_tilt_curve=tilt_curve,priority=-127)])
                document['source']['sky_projection']='Native plane with sampled source pitch warp; colour-band and retail pixel parity remain unverified.'
                continue
            if kind not in (1,2):raise ValueError('Unconverted battle background layer type.')
            x,y,width,height,_,cx,cy,depth,turns,_,_,_=struct.unpack_from('<12H',self.config,base+16)
            if depth!=1:raise ValueError('Unsupported battle panorama texture placement.')
            if not width or not 0<height<=256-y%256 or x+width//2>1024 or y>=512:raise ValueError('Invalid battle panorama extent.')
            # Kernel 8002709c keeps the VRAM origin as given (+0x334/+0x336)
            # and the row inside its page (+0x33a = y%256). The strip builder
            # 800278f8 then samples the picture linearly from that origin:
            # each strip starts at VRAM word x + texel/2, takes the texture
            # page that holds it (80027c64..80027c9c, 64-word steps) and
            # begins at u = ((x%64)*2 + texel) & 127 (80027a6c..80027aec),
            # running to the page's right edge. The origin need not sit on a
            # page boundary: the castle hall (arena 31) starts at word 544
            # and arena 53 at word 800, 32 words into pages 8 and 12.
            name=f'panorama-{index}';panorama=Image.new('RGBA',(width,height));left=0
            while left<width:
                word=x+left//2;u=word%64*2+left%2;span=min(256-u,width-left)
                texture=self.texture((word//64)|((y//256)<<4)|(depth<<7),cy*64+cx//16)
                panorama.paste(self.textures[texture].convert('RGBA').crop((u,y%256,u+span,y%256+height)),(left,0))
                left+=span
            self.textures[name]=panorama
            layer=dict(texture=name,pixel_size=[width,height],reference_size=[320,224],height=-anchor[1]/64,distance=anchor[2]/64,turns=turns,fill_background=opening)
            if kind==2:
                lower,step,offset=struct.unpack_from('<3h',self.config,base+34)
                if step<=0:raise ValueError('Unconverted battle panorama distance divisor.')
                layer['distance_scale']=dict(offset=offset/64,step=step/64,levels=256,quantum=1/64)
                colors=[[channel/255 for channel in self.config[0x458+band*4:0x45b+band*4]] for band in range(3)]
                document['background_layers'].append(dict(mode='gradient',colors=colors,reference_size=[320,224],height=-anchor[1]/64,distance=anchor[2]/64,lower_anchor_scale=lower/256,priority=-128))
            if not opening:layer['priority']=-126
            document['background_layers'].append(layer)
        for name,picture in self.textures.items():
            picture.save(destination/(name+'.png'))
            document['textures'][name] = name+'.png'
        (destination/'arena.json').write_text(json.dumps(document,separators=(',',':'))+'\n')
        document['environment_model_count']=len(document['models'])
        return document
