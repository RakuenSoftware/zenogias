"""Install-time Xenogears -> WoL world-event compiler (US title and experimental intro/Lahan fields).

No Xenogears opcodes are shipped to the runtime. Each source instruction becomes
engine predicates, mutations, commands and graph edges. Unknown instructions are
errors with byte offsets. Format/semantics reference: yaz0r/Noah (MIT).
"""
import hashlib
import copy
import math
import struct
from .xenogears_disc import XenogearsDisc,unpack
from .text import messages


# Fields whose complete event scripts have been checked on the chronological route.
VERIFIED_FIELDS=frozenset((490, 4, 2, 3, 14, 13, 1, 5, 6, 7, 8, 9, 10, 11, 12, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 44, 45, 49, 50, 53, 54, 55, 56, 57, 58, 59, 60, 61, 62, 63, 64, 65, 66, 67, 68, 69, 70, 71, 72, 73, 74, 75, 76, 77, 78, 79, 80, 81, 82, 83, 84, 278, 280, 281, 282, 287, 288, 289, 290, 291, 292, 293, 295, 299, 301, 302, 304, 515,
    # S03 Bledavik and the tournament (125/130: fe 5f/9a colour modes 1-2 and the two-layer drawing of special
    # animations 0x20/0x21, character_assets.SPECIAL_ANIMATION_LAYERS). Not yet: 102/129 (sound
    # 359 needs sample bank 2 under an unproven field bank 6), 101 (d8 model swivel on a rig actor). 147's unyielding
    # polling loop (actor 23 script 1) runs under the retail per-actor frame budget (meter_instructions).
    103, 104, 105, 106, 107, 108, 109, 110, 111, 112, 113, 114, 115, 116, 117, 118, 119, 120, 121, 122, 123, 124, 125, 126, 127, 128, 130, 131, 147, 148, 149, 305, 306, 307))
# Disc 1 after the Thames (S10-S17): every script slot compiles; installed by FieldAssetImporter.install_late_disc1.
VERIFIED_FIELDS|=frozenset((326,327,328,329,330,331,332,333,334,335,336,337,338,339,340,341,342,343,344,345,346,347,348,349,350,351,352,353,354,355,356,357,358,359,360,361,362,363,364,365,366,367,368,369,370,371,372,373,374,375,376,377,378,379,380,381,382,383,384,385,386,387,388,405,406,407,408,409,410,412,413,414,415,416,417,418,419,420,421,422,423,424,425,426,427,428,429,430,431,432,433,434,435,436,437,438,439,440,441,442,443,444,445,446,447,448,449,450,451,452,453,454,455,456,459,460,461,462,463,464,465,466,470,471,472,473,474,475,476,477,478,479,480,481,482,484,485,486,487,492,151,163,303,483,494,495,501,502,504,506,507,508,509,510,511,512,513,516,518,519,520,521,522,523,524,526,527,528,529,530,531,532,533,534,535,536,537,538,539,540,541,542,543,544,545,546,547,548,549,550,551,552,553,554,555,556,557,558,559,560,561,562,563,564,565,566,567,568,569,570,571,572,574,575,576,577,578,580,581,582,583,584,585,586,587,588,589,590,591,592,593,594,595,596,597,598,599,600,601,602,603,604,605,606,607,608,609,610,611,457,458,467,468,469,283,411,491,505,525,573,579))
# Route segments S06-S09 (desert sortie and border fleet, Kislev, Goliath Factory, the Thames).
from .route_s06_s09 import FIELDS as _S06_S09_FIELDS
VERIFIED_FIELDS=VERIFIED_FIELDS|frozenset(_S06_S09_FIELDS)
from .castle_nisan_route import FIELDS as _CASTLE_NISAN_FIELDS
VERIFIED_FIELDS=VERIFIED_FIELDS|frozenset(_CASTLE_NISAN_FIELDS)

# Campaign cells at [8005a39c] (0x8006d634) that field scripts share with the world-map program
# (private FAT file 37). The map readers and writers are cited in runtime/WorldMapTravelState.cs.
WORLD_MAP_STATE={
    0x182c:['world_map','yggdrasil','x'],0x182e:['world_map','yggdrasil','y'],0x1830:['world_map','yggdrasil','z'],0x1832:['world_map','yggdrasil','heading'],
    0x1834:['world_map','flags'],
    0x1844:['world_map','thames','x'],0x1846:['world_map','thames','z'],
    0x184e:['world_map','drift','x'],0x1850:['world_map','drift','low_z'],0x1852:['world_map','drift','z'],0x1854:['world_map','drift','placed'],0x1856:['world_map','drift','script_mark'],
}

class FieldEventCompiler:
    # 8007838c: a random encounter takes its music from the selected slot of the table at 800b2270. The field
    # start fills all sixteen slots with 0x1d (80070960..80070a1c) and nothing else writes them, so every random
    # encounter plays music 29. When another piece plays (8004f338 differs) the loop marks it to be kept
    # (8004f348, unless nothing plays), stops it through 8001b66c, which then saves the handle in 8004f2fc
    # instead of freeing it, and loads music 29 (80085b20), which starts at volume 7f (80085e14..80085e40).
    # Scripted launches (800934a4, 800935f4) do none of this: their music is the field script's.
    ENCOUNTER_MUSIC=dict(type='music.play',args=dict(asset='29',suspend=True))
    # 80078d44 runs when the field program returns. The battle left its music playing (801e2744 stops it only
    # for a launch that did not come from a field); 800790c4 finds it differs from the field's own piece, which
    # 8007954c restored from 800afc78, stops it and, with a kept handle, resumes that handle through
    # 80039b68(handle, 7f, f0): from its position, rising from silence over 0xf0 ticks.
    ENCOUNTER_RETURN_MUSIC=dict(type='music.resume',args=dict(volume=1,ticks=0xf0))
    @classmethod
    def encounter_rules(cls,weights,actor_count=256):
        """Translate retail 8008e718/80079288 into ordinary native flows.

        Timers are unsigned halfwords. Initialization rejects duplicate draws;
        rollover refills before decrementing timers. A weighted roll of zero
        deliberately consumes the due timer without starting a battle.
        """
        weights=tuple(weights)
        if len(weights)!=16 or any(not isinstance(value,int) or not 0<=value<=255 for value in weights):raise ValueError('Invalid original encounter weights.')
        if not isinstance(actor_count,int) or not 1<=actor_count<=256:raise ValueError('Invalid field encounter actor count.')
        own=['encounters'];index=own+['index'];timer=own+['candidate'];timers=own+['timers']
        init={
            'begin':dict(transitions=[dict(automatic=True,when=dict(path=own+['count'],value=0),effects=[dict(op='set',path=own+['period'],value=0)],end='complete'),dict(automatic=True,effects=[dict(op='array_fill',path=timers,value=65535),dict(op='set',path=index,value=0)],to='generate')]),
            'generate':dict(transitions=[dict(automatic=True,when=dict(path=index,op='gte',value_path=own+['count']),effects=[dict(op='set',path=index,value=0)],to='increment'),dict(automatic=True,effects=[dict(op='random',path=timer,seed_path=['random_seed'],maximum=32767),dict(op='copy',path=own+['span'],value_path=own+['period'],offset=1),dict(op='math',path=timer,operator='mul',value_path=own+['span'],bits=32,signed=True),dict(op='math',path=timer,operator='shift_right',value=15,bits=32,signed=True),dict(op='math',path=timer,operator='bit_and',value=65535,bits=32,signed=False),dict(op='array_find',path=own+['found'],value_path=timers,needle_path=timer)],to='unique')]),
            'unique':dict(transitions=[dict(automatic=True,when=dict(path=own+['found'],op='gte',value=0),to='generate'),dict(automatic=True,effects=[dict(op='array_set',path=timers,index_path=index,value_path=timer),dict(op='add',path=index,value=1)],to='generate')]),
            'increment':dict(transitions=[dict(automatic=True,when=dict(path=index,op='gte',value_path=own+['count']),end='complete'),dict(automatic=True,effects=[dict(op='copy',path=timer,value_path=timers,index_path=index),dict(op='math',path=timer,operator='add',value=1,bits=16,signed=False),dict(op='array_set',path=timers,index_path=index,value_path=timer),dict(op='add',path=index,value=1)],to='increment')]),
        }
        gates={'all':[dict(path=['encounters_enabled'],value=True),dict(path=own+['period'],op='gt',value=0),dict(path=own+['controlled_actor'],op='ne',value=''),dict(path=own+['buttons'],op='mask',value=0xf000),{'not':{'any':[dict(path=own+['dialogues',str(actor)],value=True) for actor in range(actor_count)]}}]}
        check={
            'gate':dict(transitions=[dict(automatic=True,when=gates,effects=[dict(op='add',path=own+['countdown'],value=-1)],to='rollover'),dict(automatic=True,end='complete')]),
            'rollover':dict(transitions=[dict(automatic=True,when=dict(path=own+['countdown'],value=0),effects=[dict(op='set',path=own+['reset_requested'],value=True)],to='refilled'),dict(automatic=True,effects=[dict(op='set',path=index,value=0)],to='expire')]),
            'refilled':dict(transitions=[dict(automatic=True,when=dict(path=own+['reset_requested'],value=False),effects=[dict(op='set',path=index,value=0)],to='expire')]),
            'expire':dict(transitions=[dict(automatic=True,when=dict(path=index,op='gte',value_path=own+['count']),effects=[dict(op='array_find',path=own+['found'],value_path=timers,value=0)],to='due'),dict(automatic=True,effects=[dict(op='copy',path=timer,value_path=timers,index_path=index)],to='decrement')]),
            'decrement':dict(transitions=[dict(automatic=True,when=dict(path=timer,value=65535),effects=[dict(op='add',path=index,value=1)],to='expire'),dict(automatic=True,effects=[dict(op='math',path=timer,operator='sub',value=1,bits=16,signed=False),dict(op='array_set',path=timers,index_path=index,value_path=timer),dict(op='add',path=index,value=1)],to='expire')]),
            'due':dict(transitions=[dict(automatic=True,when=dict(path=own+['found'],op='lt',value=0),end='complete'),dict(automatic=True,effects=[dict(op='array_set',path=timers,index_path=own+['found'],value=65535),dict(op='random',path=own+['roll'],seed_path=['random_seed'],maximum=sum(weights))],to='select')]),
            'select':dict(transitions=[]),
            'battle':dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=['battle_transition','pending'],value=True),dict(op='copy',path=['battle_entry','selected'],value_path=['battle_entry','encounter'])],commands=[cls.ENCOUNTER_MUSIC,dict(type='battle.play',args=dict(resume=True),args_from=dict(asset=own+['selected']),**{'await':True})],to='returned')]),
            'returned':dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending','field.encounters.check']),effects=[dict(op='set',path=['battle_transition','pending'],value=False)],commands=[cls.ENCOUNTER_RETURN_MUSIC],end='complete')]),
        }
        for slot in range(15,-1,-1):
            if weights[slot]:check['select']['transitions'].append(dict(automatic=True,when=dict(path=own+['roll'],op='gt',value=sum(weights[:slot])),effects=[dict(op='set',path=own+['selected'],value=slot)],to='battle'))
        check['select']['transitions'].append(dict(automatic=True,end='complete'))
        return dict(catalog=[
            dict(id='field.encounters.initialize',auto_start=True,repeatable=True,journal_transitions=False,when=dict(path=own+['reset_requested'],value=True),entry='begin',enter=[dict(op='copy',path=own+['countdown'],value_path=own+['period'])],on_end=[dict(op='set',path=own+['reset_requested'],value=False)],nodes=init),
            dict(id='field.encounters.check',auto_start=True,repeatable=True,journal_transitions=False,when=dict(path=own+['requested'],op='gt',value_path=own+['completed']),entry='gate',enter=[dict(op='copy',path=own+['running'],value_path=own+['requested'])],on_end=[dict(op='copy',path=own+['completed'],value_path=own+['running'])],nodes=check),
        ],actions={'field.encounter_input':dict(effects=[dict(op='copy',path=own+[name],scope='facts',value_path=[name]) for name in ('buttons','controlled_actor','dialogues')])},world=dict(period=0,count=0,reset_requested=False,countdown=0,timers=[65535]*32,index=0,candidate=0,span=0,found=-1,roll=0,selected=-1,requested=0,running=0,completed=0,buttons=0,controlled_actor='',dialogues={}))

    def __init__(self, script, field=490, actor=0, slot=0, dialogs=None, initial_progress=None, party=None, triggers=None, sprite_bank_count=None, gear_owners=None, player_actor=1, texture_animations=None, static_models=(), dialog_block=None, sprite_pages=None):
        self.static_models=tuple(static_models)
        self.dialog_block=dialog_block
        self.source = script
        self.field = field
        if len(script) < 0x84:
            raise ValueError('Truncated field script header.')
        self.actors = struct.unpack_from('<I', script, 0x80)[0]
        if not 1 <= self.actors <= 256 or field not in VERIFIED_FIELDS or (field == 490 and self.actors != 1):
            raise ValueError('This field is outside the verified campaign conversion route.')
        self.code = script[0x84 + self.actors * 0x40:]
        self.actor, self.slot = actor, slot
        self.title = field == 490
        self.dialogs = dialogs or []
        self.initial_progress = initial_progress
        self.constant_progress = field==2 and initial_progress==3
        self.party = party
        self.player_actor=player_actor
        self.texture_animations=[] if texture_animations is None else texture_animations
        self.sprite_pages=[] if sprite_pages is None else sprite_pages
        self.gear_owners=None if gear_owners is None else tuple(gear_owners)
        if sprite_bank_count is not None and (not isinstance(sprite_bank_count,int) or not 0<=sprite_bank_count<=256):raise ValueError("Invalid installed sprite bank count.")
        self.sprite_bank_count=sprite_bank_count
        self.triggers = triggers or []
        self.entries = list(struct.unpack_from('<32H', script, 0x84 + actor * 64))
        # Retail 0x8008b978 selects the first actor whose script-0 entry starts
        # `16 <character>`. It compares only the operand's low byte.
        self.party_initializers={}
        for candidate in range(self.actors):
            entry=struct.unpack_from('<H',script,0x84+candidate*64)[0]
            if entry+1<len(self.code) and self.code[entry]==0x16:self.party_initializers.setdefault(self.code[entry+1],candidate)
        self.id = f'field.{field}.actor.{actor}' if self.title else f'field.{field}.actor.{actor}.script.{slot}'
        self.nodes = {}
        self.startup_edges = set()  # ids of startup-pass edges (run_startup_pass), not counted per frame
        self.variables = {str(v): 0 for v in [0x400, 0x402, 0x404, 0x406, 0x408, 0x46]}

    def word(self, pc):
        if pc < 0 or pc + 2 > len(self.code):
            raise ValueError(f'Field{self.field}: truncated operand at {pc:#x}')
        return struct.unpack_from('<H', self.code, pc)[0]

    def compile(self):
        queue = [(p, ()) for p in ([self.entries[0], self.entries[1]] if self.title else [self.entries[self.slot]])]
        while queue:
            pc, stack = queue.pop()
            out_stack = stack
            key = self.node_name(pc, stack)
            if key in self.nodes:
                continue
            if not 0 <= pc < len(self.code):
                raise ValueError(f'Invalid field branch {pc:#x}')
            op = self.code[pc]
            ex = self.code[pc + 1] if op == 0xfe else None
            effects, commands, branches = [], [], []
            completion_mutations = []
            length = 0
            wait = False
            terminal = False
            join_condition = None
            def set_value(path, value):
                effects.append(dict(op='set', path=path, value=value))
            def immediate(offset):
                value = self.word(pc + offset)
                if not value & 0x8000:
                    raise ValueError(f'Field{self.field} {pc:#x}: unimplemented variable command operand')
                return value & 0x7fff
            def variable(value):
                # Title references are unsigned 16-bit script variables; byte offsets are retained.
                if value & 1:
                    raise ValueError(f'Unaligned field variable at {pc:#x}')
                if not 0<=value<0x800:raise ValueError(f'Field variable outside the original word bank at {pc:#x}: {value:#x}')
                self.variables.setdefault(str(value), 0)
                return ['vars', str(value)]
            def command(kind, args=None, blocking=False, bindings=None):
                nonlocal wait
                # The resident sequence's sound zero has two null voice
                # addresses. Retail playSoundEffectSub releases that selected
                # channel pair; it does not load or play an audio resource.
                if kind=='sound.play' and args['asset']==0:
                    kind='sound.stop';args=dict(channel=args['channel'])
                commands.append(dict(type=kind, args=args or {}, **({'args_from':bindings} if bindings else {}), **{'await': blocking}))
                wait = blocking
            if op == 0x00:
                length = 1
                if self.title and pc < self.entries[1]:
                    branches = [(self.entries[1], {})]
                else:
                    terminal = True
            elif op in (0x04, 0x0d):
                length = 1
                if op == 0x0d and stack:
                    branches = [(stack[-1], {})]
                    out_stack = stack[:-1]
                else:terminal = True
            elif op == 0x05:
                length = 3
                if len(stack) >= 8:raise ValueError(f'Call depth exceeded at {pc:#x}')
                out_stack = stack + (pc + length,)
                branches = [(self.word(pc + 1), {})]
            elif op == 0x01:
                length = 3
                branches = [(self.word(pc + 1), {})]
            elif op == 0x02:
                length = 8
                control = self.code[pc + 5]
                comparator = {0:'eq',1:'ne',2:'gt',3:'lt',4:'gte',5:'lte',6:'mask',7:'ne',9:'mask',10:'mask_missing'}.get(control & 15)
                if comparator is None or control & 0xf0 not in (0, 0x40, 0x80, 0xc0):
                    raise ValueError(f'Unsupported field comparison at {pc:#x}')
                left, right = self.word(pc + 1), self.word(pc + 3)
                if control & 0xf0 == 0xc0:
                    # 800a1d1c: both operands are signed immediates (800acd7c), so
                    # the test is a constant and only one side is reachable.
                    first,second=(struct.unpack('<h',struct.pack('<H',value))[0] for value in (left,right))
                    holds={'eq':first==second,'ne':first!=second,'gt':first>second,'lt':first<second,'gte':first>=second,'lte':first<=second,'mask':bool(first&second),'mask_missing':bool(~first&second)}[comparator]
                    branches = [(pc + length if holds else self.word(pc + 6), {})]
                elif control & 0x80:
                    if comparator in ('mask_missing',):raise ValueError(f'Unsupported reversed mask at {pc:#x}')
                    comparator = {'gt':'lt','lt':'gt','gte':'lte','lte':'gte'}.get(comparator,comparator)
                    left, right = right, left
                if control & 0xf0 != 0xc0:
                    condition = dict(path=variable(left), op=comparator)
                    if control & 0xc0:
                        unsigned = bool(self.source[(left // 2) // 8] & (1 << ((left // 2) % 8)))
                        condition['value'] = right if unsigned or comparator.startswith('mask') else struct.unpack('<h',struct.pack('<H',right))[0]
                    else:
                        condition['value_path'] = variable(right)
                    branches = [(pc + length, condition), (self.word(pc + 6), {})]
            elif op==0xfb:
                length=5
                packed=self.word(pc+1)
                # Retail getVariable divides its byte address by two; packed
                # selectors retain the low nibble as the bit within that word.
                condition=dict(path=variable((packed>>4)&~1),op='mask',value=1<<(packed&15))
                branches=[(pc+length,condition),(self.word(pc+3),{})]
            elif op==0x91:
                length=4;character=self.code[pc+1]
                branches=[(pc+length,dict(path=['party'],op='contains',value=character)),(self.word(pc+2),{})]
            elif op==0xb9:
                # Retail 0x80096534 tests bit (byte@1) of the availability mask at
                # game state +0x1d30 (the one BA/BB set and clear): set continues
                # at pc+4, clear jumps to the u16 at pc+2.
                length=4;character=self.code[pc+1]&31
                # Bit 11 is the field guest's recruited bit, which FE18 0B sets;
                # bits 12..15 belong to no identity.
                if character>11:raise ValueError('An availability bit has no installed character record.')
                branches=[(pc+length,dict(path=['available_party'],op='contains',value=character)),(self.word(pc+2),{})]
            elif op==0xfe and ex in (0x0a,0x0b):
                length=4
                packed=self.word(pc+2)
                effects.append(dict(op='math',path=variable((packed>>4)&~1),operator='set_bit' if ex==0x0a else 'clear_bit',value=packed&15,bits=16,signed=False))
            elif op in (0x07, 0x08, 0x09):
                length=3;operand=self.code[pc+1];selected=['party_actors',str(0xff-operand)] if operand in (0xfd,0xfe) else None
                actor=self.actor if operand==0xfb else self.player_actor if operand==0xff else operand
                if selected is None and actor>=self.actors:raise ValueError(f'Unresolved script recipient {actor} at {pc:#x}')
                requested_slot=self.code[pc+2]&31
                targets=tuple(target for target in range(self.actors) if struct.unpack_from('<H',self.source,0x84+target*64+requested_slot*2)[0]) if selected is not None else (actor,)
                following=self.node_name(pc+length,stack);source=dict(field=self.field,actor=self.actor,pc=pc,callers=list(stack),bytes=self.code[pc:pc+length].hex())
                dispatch=[]
                for actor in targets:
                    call=key+'.recipient.'+str(actor) if selected is not None else key
                    slot=self.code[pc+2]&31;name=f'{actor}.{slot}'
                    ordered=[dict(op='add',path=['request_order'],value=1),dict(op='copy',path=['requests',name,'order'],value_path=['request_order']),dict(op='set',path=['requests',name,'priority'],value=self.code[pc+2]>>5),dict(op='add',path=['requests',name,'requested'],value=1)]
                    guard={'all':[dict(path=['entities',str(actor),'enabled'],value=True),dict(path=['requests',name,'requested'],value_path=['requests',name,'completed'])]}
                    target=following
                    if op!=0x07:
                        target=call+'.joining'
                        self.nodes[target]=dict(transitions=[dict(automatic=True,when=dict(path=['requests',name,'running' if op==0x08 else 'completed'],value_path=['requests',name,'requested']),to=following)])
                    self.nodes[call]=dict(transitions=[dict(automatic=True,when=guard,effects=ordered,commands=[],source=source,to=target),dict(automatic=True,to=following,source=source)])
                    if selected is not None:dispatch.append(dict(automatic=True,when=dict(path=selected,value=actor),to=call))
                if selected is not None:self.nodes[key]=dict(transitions=dispatch+[dict(automatic=True,to=following)])
                queue.append((pc+length,stack));continue
            elif op==0xfe and ex in (0x43,0x44):
                length=2;command('party.follow_mode',dict(immediate=ex==0x43))
            elif op in (0x60, 0x64, 0xab):
                length = 1
                # 8008fdd0 (60) copies the target goal 800af8c0 to the target track's
                # start 800af8f0; 80090068 (64) copies the eye goal 800af8b0 to 800af910.
                # They read the goals that 80072e20 eases the drawn camera toward, and
                # the capture reports those. 80090300 (AB) fills both points of both
                # tracks (800af8f0/800af900 and 800af910/800af920).
                command('camera.capture', dict(target=op != 0x64, position=op != 0x60),True)
                for component,enabled in [('target',op!=0x64),('eye',op!=0x60)]:
                    for role in ('start','end') if op==0xab else ('start',):
                        if enabled:completion_mutations.append(dict(op='copy',path=['presentation','camera',component,role],scope='facts',value_path=[component]))
            elif op in (0xad,0xae):
                # 80090b18 (AD) writes the integer halves of the target goal
                # 800af8c0, 80090b9c (AE) those of the eye goal 800af8b0, to three
                # variables in x, z, y order. FE A8/A9 are the drawn-position twins.
                length=7;component='target' if op==0xad else 'eye'
                for offset,axis,scale in ((1,'x',64),(3,'z',64),(5,'y',-64)):
                    effects.append(dict(op='copy',path=variable(self.word(pc+offset)),value_path=['presentation','camera',component,'goal',axis],scale=scale,rounding='floor',bits=16,signed=True))
            elif op==0xf0:
                # 80090dec copies the camera snapshot registers 800af938 (heading),
                # 800af936 (pitch) and 800af930 (distance) to three variables.
                length=7
                for offset,name in ((1,'heading'),(3,'pitch'),(5,'distance')):
                    effects.append(dict(op='copy',path=variable(self.word(pc+offset)),value_path=['presentation','camera','snapshot',name],bits=16,signed=True))
            elif op in (0xaf,0xb0,0xb1):
                # 80090c20 / 80090cb8 / 80090d50: byte@3 zero reads one snapshot
                # register into the variable word@1; otherwise the raw word@1
                # (800acdb8, no literal flag) overwrites it. Heading and pitch are
                # halfwords read back signed; the distance is a word.
                length=4;name={0xaf:'heading',0xb0:'pitch',0xb1:'distance'}[op];register=['presentation','camera','snapshot',name]
                if self.code[pc+3]==0:effects.append(dict(op='copy',path=variable(self.word(pc+1)),value_path=register,bits=16,signed=True))
                else:set_value(register,self.word(pc+1) if op==0xb1 else struct.unpack_from('<h',self.code,pc+1)[0])
            elif op==0xd5:
                # 80092628 stores the raw word@1 at 800b217a (0xffff from 80070a54
                # on field entry). 80074754 ANDs pad 1's held, pressed and repeat
                # words with it before scripts, movement, dialogue and the menu read
                # them; pad 2 and battles are not masked. The source button word has
                # the retail layout. Manual camera rotation (L1 4, R1 8) is one
                # shared switch, so a mask must keep or drop both.
                length=3;mask=self.word(pc+1)
                if mask&0xc in (4,8):raise ValueError(f'Button mask {mask:#06x} splits the camera rotation pair at {pc:#x}')
                set_value(['input','enabled_mask'],mask)
            elif op==0x62:
                length=2;target=self.code[pc+1]
                target=self.actor if target==0xfb else self.player_actor if target==0xff else target
                if target>=self.actors:raise ValueError(f'Untranslated camera target actor {target:#x} at {pc:#x}')
                path=['presentation','camera','target','end']
                effects.append(dict(op='copy',path=path,value_path=['entities',str(target),'position']))
                commands.append(dict(type='camera.point',args=dict(component='target',role='end'),args_from=dict(position=path)))
            elif op in (0x52,0x53):
                length = 2 if op==0x52 else 4
                target = self.code[pc+1]
                target = self.actor if target==0xfb else self.player_actor if target==0xff else target
                args = dict(actor=str(self.actor),target=str(target))
                if op==0x53:args['ticks'] = immediate(2)
                command('actor.follow',args,True)
            elif op in (0x6d,0x6e):
                length = 8
                flags = self.code[pc+7]
                # 8009a6ac (6D) scales 8003f8b0, the sine halfword of the table at
                # 800523f0 (entry 1024 = 4096,0); 8009a768 (6E) scales 8003f8cc,
                # its cosine halfword. Field 70's pursuit pairs 6E with x and 6D
                # with z around ratan2(dz,dx).
                wave = dict(op='wave',path=variable(self.word(pc+1)),shape='sine' if op==0x6d else 'cosine',period=4096,quantum=1/4096,rounding='floor')
                for offset,name,mask in [(3,'phase',0x40),(5,'amplitude',0x20)]:
                    if flags&mask:wave[name] = struct.unpack_from('<h',self.code,pc+offset)[0]
                    else:wave[name+'_path'] = variable(self.word(pc+offset))
                effects.append(wave)
            elif op in (0x76,0x77):
                # Retail US dispatch 80093a68/80093a98 clears/sets only the
                # manual-orbit lock. Noah currently documents only 76.
                length = 1
                command('camera.orbit_control',dict(enabled=op==0x76,step_radians=math.pi/4,ticks=8))
            elif op == 0xa1:
                length = 3
                operand=self.word(pc+1)
                command('camera.orbit_stops',dict(mask=operand&255) if operand&0x8000 else {},bindings=None if operand&0x8000 else dict(mask=['unsigned_vars',variable(operand)[1]]))
            elif op==0x56:
                length = 10
                args,bindings={},{}
                for name,offset,mask in (('return_field',1,0x80),('position',3,0x40),('yaw',5,0x20),('mode',7,0x10)):
                    operand=self.word(pc+offset)
                    if self.code[pc+9]&mask:args[name]=operand
                    else:bindings[name]=variable(operand)
                command('worldmap.enter',args,True,bindings)
                terminal = True
            elif op==0x80:
                length=5
                material,byte=self.code[pc+1:pc+3]
                value=immediate(3)
                # US800924d4 writes one byte of the shared walkmesh material.
                if byte==0:command('surface.material',dict(index=material,blocked_classes=(value>>5)&7,jump_blocked_classes=(value>>3)&3))
                elif byte==2:command('surface.material',dict(index=material,walkable=not bool(value&128),jump_uphill=bool(value&64)))
                elif byte not in (1,3):raise ValueError('Invalid source material byte.')
            elif op==0x89:
                length=6
                actor=self.code[pc+1]
                actor=self.actor if actor==0xfb else self.player_actor if actor==0xff else actor
                if actor>=self.actors:raise ValueError('Unbound distance-test actor.')
                own=['entities',str(self.actor)];coordinate=own+['query_coordinate'];target=own+['query_target_coordinate'];total=own+['query_value']
                effects.append(dict(op='set',path=total,value=0))
                for axis,scale in (('x',64),('y',-64),('z',64)):
                    effects.extend([
                        dict(op='copy',path=coordinate,value_path=own+['position',axis],scale=scale,rounding='floor',bits=16,signed=True),
                        dict(op='copy',path=target,value_path=['entities',str(actor),'position',axis],scale=scale,rounding='floor',bits=16,signed=True),
                        dict(op='math',path=coordinate,operator='sub',value_path=target,bits=16,signed=True),
                        dict(op='math',path=coordinate,operator='mul',value_path=coordinate,bits=32,signed=True),
                        dict(op='math',path=total,operator='add',value_path=coordinate,bits=32,signed=True),
                    ])
                operand=self.word(pc+2)
                condition=dict(path=own+['query_root'],op='lt',**(dict(value=operand&0x7fff) if operand&0x8000 else dict(value_path=variable(operand))))
                decision=key+'.branch';targets=[(pc+length,condition),(self.word(pc+4),{})]
                self.nodes[key]=dict(transitions=[dict(automatic=True,effects=effects,to=decision,source=dict(field=self.field,actor=self.actor,pc=pc,bytes=self.code[pc:pc+length].hex()))])
                self.nodes[decision]=dict(transitions=[dict(automatic=True,when=condition,to=self.node_name(target,stack)) for target,condition in targets])
                queue.extend((target,stack) for target,condition in targets)
                continue
            elif op==0xfe and ex==0x73:
                # 8009861c: var[word@2] = 80099a4c(c-a, d-b), the same
                # Square0/SquareRoot0 distance, between the points (a@4, b@6)
                # and (c@8, d@10). Byte@12 bits 0x40, 0x20, 0x10 and 0x08 make
                # each a signed immediate instead of a variable.
                length=13;flags=self.code[pc+12];own=['entities',str(self.actor)];coordinate=own+['query_coordinate'];target=own+['query_target_coordinate'];total=own+['query_value']
                destination=variable(self.word(pc+2))
                def load(path,index):
                    operand=self.word(pc+4+index*2)
                    if flags&(0x40>>index):return dict(op='set',path=path,value=struct.unpack('<h',struct.pack('<H',operand))[0])
                    return dict(op='copy',path=path,value_path=variable(operand))
                effects.append(dict(op='set',path=total,value=0))
                for first,second in ((0,2),(1,3)):
                    effects.extend([load(coordinate,second),load(target,first),
                        dict(op='math',path=coordinate,operator='sub',value_path=target,bits=32,signed=True),
                        dict(op='math',path=coordinate,operator='mul',value_path=coordinate,bits=32,signed=True),
                        dict(op='math',path=total,operator='add',value_path=coordinate,bits=32,signed=True)])
                effects.append(dict(op='copy',path=destination,value_path=own+['query_root'],rounding='floor',bits=16,signed=not bool(self.source[int(destination[1])//16]&(1<<((int(destination[1])//2)%8)))))
            elif op==0xfe and ex==0x38:
                # 8008e1b4: var[word@2] = 80099a4c(dx,dz), opcode 89's
                # Square0/SquareRoot0 distance without height, between the
                # actors selected by bytes @4 and @5 (8009cdb4: fb self,
                # ff/fe/fd party slots 0..2). An empty party slot stores zero.
                length=6;own=['entities',str(self.actor)];coordinate=own+['query_coordinate'];target=own+['query_target_coordinate'];total=own+['query_value']
                destination=variable(self.word(pc+2))
                stored=dict(rounding='floor',bits=16,signed=not bool(self.source[int(destination[1])//16]&(1<<((int(destination[1])//2)%8))))
                selectors=list(self.code[pc+4:pc+6])
                dynamic=[index for index,selector in enumerate(selectors) if selector in (0xfd,0xfe)]
                if len(dynamic)>1:raise ValueError(f'Field{self.field} {pc:#x}: distance between two party followers needs paired actor branches')
                for index,selector in enumerate(selectors):
                    if index in dynamic:continue
                    selectors[index]=self.actor if selector==0xfb else self.player_actor if selector==0xff else selector
                    if selectors[index]>=self.actors:raise ValueError('Unbound distance actor.')
                def measure(first,second):
                    result=[dict(op='set',path=total,value=0)]
                    for axis in ('x','z'):
                        result.extend([
                            dict(op='copy',path=coordinate,value_path=['entities',str(first),'position',axis],scale=64,rounding='floor',bits=16,signed=True),
                            dict(op='copy',path=target,value_path=['entities',str(second),'position',axis],scale=64,rounding='floor',bits=16,signed=True),
                            dict(op='math',path=coordinate,operator='sub',value_path=target,bits=16,signed=True),
                            dict(op='math',path=coordinate,operator='mul',value_path=coordinate,bits=32,signed=True),
                            dict(op='math',path=total,operator='add',value_path=coordinate,bits=32,signed=True),
                        ])
                    return result+[dict(op='copy',path=destination,value_path=own+['query_root'],**stored)]
                if not dynamic:effects.extend(measure(*selectors))
                else:
                    following=self.node_name(pc+length,stack);slot=str(0xff-selectors[dynamic[0]])
                    source=dict(field=self.field,actor=self.actor,pc=pc,callers=list(stack),bytes=self.code[pc:pc+length].hex())
                    edges=[]
                    for candidate in range(self.actors):
                        pair=list(selectors);pair[dynamic[0]]=candidate
                        edges.append(dict(automatic=True,when=dict(path=['party_actors',slot],value=candidate),effects=measure(*pair),to=following,source=source))
                    self.nodes[key]=dict(transitions=edges+[dict(automatic=True,effects=[dict(op='set',path=destination,value=0)],to=following,source=source)])
                    queue.append((pc+length,stack));continue
            elif op==0xfe and ex==0x06:
                length=7
                actor=self.code[pc+2]
                selected=['entities',str(self.actor),'query_material']
                waiting=key+'.waiting';decision=key+'.branch'
                query=lambda target:dict(type='actor.surface_material',args=dict(actor=str(target)),**{'await':True})
                source=dict(field=self.field,actor=self.actor,pc=pc,bytes=self.code[pc:pc+length].hex())
                if actor in (0xfd,0xfe):
                    # 80095d6c resolves fe/fd to the second and third party
                    # slots' actors (8009cdb4) and jumps to word@5 when the slot
                    # is empty.
                    self.nodes[key]=dict(transitions=[dict(automatic=True,when=dict(path=['party_actors',str(0xff-actor)],value=candidate),commands=[query(candidate)],to=waiting,source=source) for candidate in range(self.actors)]+[dict(automatic=True,to=self.node_name(self.word(pc+5),stack),source=source)])
                else:
                    actor=self.actor if actor==0xfb else self.player_actor if actor==0xff else actor
                    if actor>=self.actors:raise ValueError('Unbound surface-material actor.')
                    self.nodes[key]=dict(transitions=[dict(automatic=True,commands=[query(actor)],to=waiting,source=source)])
                self.nodes[waiting]=dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',self.id]),effects=[dict(op='copy',path=selected,scope='facts',value_path=['material'])],to=decision)])
                operand=self.word(pc+3)
                condition=dict(path=selected,op='eq',**(dict(value=operand&0x7fff) if operand&0x8000 else dict(value_path=variable(operand))))
                targets=[(pc+length,condition),(self.word(pc+5),{})]
                self.nodes[decision]=dict(transitions=[dict(automatic=True,when=condition,to=self.node_name(target,stack)) for target,condition in targets])
                queue.extend((target,stack) for target,condition in targets)
                continue
            elif op==0x44:
                # 80098184 reads the duration@3 through 800acdec, like the heading@1.
                length = 5
                args,bindings = dict(actor=str(self.actor)),{}
                heading,ticks = self.word(pc+1),self.word(pc+3)
                if ticks&0x8000:args['ticks'] = ticks&0x7fff
                else:bindings['ticks'] = variable(ticks)
                if heading&0x8000:args['radians'] = (heading&0x7fff)*math.tau/4096+math.pi/2
                else:
                    args.update(angle_scale=math.tau/4096,heading_offset=math.pi/2)
                    bindings['radians'] = variable(heading)
                command('actor.walk_heading',args,True,bindings or None)
            elif op==0x8a or op==0xfe and ex==2:
                length = 4 if op==0x8a else 5
                actor = self.code[pc+length-3]
                actor = self.actor if actor==0xfb else self.player_actor if actor==0xff else actor
                command('actor.in_view',dict(actor=str(actor),rectangle=[1,1,319,223] if op==0x8a else [33,33,255,159],viewport=[320,224]),True)
                waiting = key+'.waiting'
                edge = dict(automatic=True,commands=commands,to=waiting,source=dict(field=self.field,actor=self.actor,pc=pc,bytes=self.code[pc:pc+length].hex()))
                self.nodes[key] = dict(transitions=[edge])
                selected = ['entities',str(self.actor),'query_visible']; decision = waiting+'.branch'
                receipt = dict(scope='facts',path=['command_id'],value_path=['_event_pending',self.id])
                self.nodes[waiting] = dict(transitions=[dict(action='event.complete',when=receipt,effects=[dict(op='copy',path=selected,scope='facts',value_path=['visible'])],to=decision)])
                targets = [(pc+length,dict(path=selected,value=True)),(self.word(pc+length-2),{})]
                self.nodes[decision] = dict(transitions=[dict(automatic=True,when=condition,to=self.node_name(target,stack)) for target,condition in targets])
                queue.extend((target,stack) for target,condition in targets)
                continue
            elif op==0x5b:
                # Source execution remains parked at this instruction. A native
                # quiescent node preserves the invocation without manufacturing
                # a timer/completion transaction every frame.
                parked = key+'.parked'
                self.nodes[key] = dict(transitions=[dict(automatic=True,commands=[dict(type='actor.stop',args=dict(actor=str(self.actor)))],to=parked,source=dict(field=self.field,actor=self.actor,pc=pc,bytes='5b'))])
                self.nodes[parked] = dict(transitions=[])
                continue
            elif op==0x5a:
                length = 1
                command('actor.stop', dict(actor=str(self.actor)))
                command('wait', dict(ticks=1), True)
            elif op==0x58:
                length=4;axis=self.code[pc+3]
                if axis>2:raise ValueError('Invalid absolute actor rotation axis.')
                operand=self.word(pc+1);scale=(1 if axis==1 else -1)*math.tau/4096
                args=dict(actor=str(self.actor),axis='xyz'[axis])
                if operand&0x8000:command('actor.rotation',dict(**args,radians=(operand&0x7fff)*scale))
                else:command('actor.rotation',dict(**args,radians_scale=scale),bindings=dict(radians=variable(operand)))
            elif op==0xf9:
                # 8008de64 stores the 8009cdb4 selector's actor at entity+0x75,
                # the parent whose matrix 80074c18 composes; an empty party slot
                # (0xff) leaves the parent unchanged.
                length=2;target=self.code[pc+1]
                if target in (0xfd,0xfe,0xff):
                    following=self.node_name(pc+length,stack)
                    self.nodes[key]=dict(transitions=[dict(automatic=True,when=dict(path=['party_actors',str(0xff-target)],value=candidate),commands=[dict(type='actor.parent',args=dict(actor=str(self.actor),target=str(candidate)),**{'await':False})],to=following) for candidate in range(self.actors) if candidate!=self.actor]+[dict(automatic=True,to=following)])
                    queue.append((pc+length,stack));continue
                if target>=self.actors:raise ValueError('Unresolved field parent actor selector.')
                command('actor.parent',dict(actor=str(self.actor),target=str(target)))
            elif op==0xfe and ex==0x49:
                # 8008dafc stores 0xff at entity+0x75: opcode F9's parent is
                # cleared (80074c74 and 800834a8 skip the composition for 0xff).
                length=2
                command('actor.parent',dict(actor=str(self.actor),target=''))
            elif op in (0xd7,0xd8,0xd9):
                # Source swivel is absolute and composes with the authored
                # model matrix; it does not move the actor or its collision.
                # 800946bc/80094710/80094764 store mode 1/2/3 in the low bits
                # of entity +0x12c and the angle in +0x70; 80074afc builds the
                # model rotation (angle,0,0), (0,angle,0) or (0,0,angle) from
                # them. The source Y axis points down, so only Y keeps its sign.
                length = 3
                operand = self.word(pc+1)
                args = dict(actor=str(self.actor),axis={0xd7:'x',0xd8:'y',0xd9:'z'}[op])
                scale = (1 if op==0xd8 else -1)*math.tau/4096
                if operand&0x8000:command('actor.model_rotation',dict(**args,radians=(operand&0x7fff)*scale))
                else:
                    command('actor.model_rotation',dict(**args,radians_scale=scale),bindings=dict(radians=variable(operand)))
            elif op==0xfa:
                # US800947b0: change the selected entity's authored 3D rotation.
                length=5;mode=self.code[pc+1];target=self.code[pc+2]
                if mode>5:raise ValueError('Invalid selected actor rotation operation.')
                target=self.actor if target==0xfb else self.player_actor if target==0xff else target
                operand=self.word(pc+3);scale=(1 if mode%2==0 else -1)*(1 if mode//2==1 else -1)*math.tau/4096
                args=dict(actor=str(target),axis=('x','y','z')[mode//2])
                if operand&0x8000:args['radians']=(operand&0x7fff)*scale;command('actor.rotate_by',args)
                else:args['radians_scale']=scale;command('actor.rotate_by',args,bindings=dict(radians=variable(operand)))
            elif op in (0xbd, 0xbe, 0xbf, 0xc0, 0xc1, 0xc2):
                length = 3
                args = dict(actor=str(self.actor),axis={0xbd:'x',0xbe:'x',0xbf:'y',0xc0:'y',0xc1:'z',0xc2:'z'}[op])
                scale = (1 if op in (0xbe,0xbf,0xc2) else -1)*math.tau/4096
                if self.word(pc+1)&0x8000:args['radians']=immediate(1)*scale;command('actor.rotate_by',args)
                else:
                    args['radians_scale'] = scale
                    commands.append(dict(type='actor.rotate_by',args=args,args_from=dict(radians=variable(self.word(pc+1)))))
            elif op == 0xef:
                length = 3
                mask = immediate(1)
                command('camera.wait', dict(components=[name for bit,name in [(1,'target'),(2,'eye')] if mask&bit]), True)
            elif op == 0xfe and ex in range(0x90, 0x97):
                length = {0x90:10,0x91:15,0x92:15,0x93:12,0x94:11,0x95:15,0x96:2}[ex]
                names = {0x90:'particles.bank',0x91:'particles.position',0x92:'particles.physics',0x93:'particles.parameters',0x94:'particles.scale',0x95:'particles.color',0x96:'particles.start'}
                if ex == 0x96:
                    command(names[ex], dict(actor=str(self.actor)))
                elif ex == 0x90:
                    command(names[ex], dict(actor=str(self.actor), bank=immediate(2), count=immediate(4), values=[immediate(i) for i in (6,8)]))
                elif ex == 0x93:
                    # 80089574 reads all five operands through 800acdec. The two
                    # delays are plain halfword stores (bank +0x322/+0x324), so a
                    # variable binds directly; the shape, flag and depth operands
                    # select installed modes and stay literal.
                    flags = immediate(8)
                    args,bindings=dict(actor=str(self.actor), shape=str(immediate(6)), random_rotation=bool(flags&1), range_mode='line' if flags&64 else 'circle' if flags&128 else 'random', sorting=immediate(10)),{}
                    for name,offset in (('start_delay',2),('end_delay',4)):
                        operand=self.word(pc+offset)
                        if operand&0x8000:args[name]=operand&0x7fff
                        else:bindings[name]=variable(operand)
                    command(names[ex], args, bindings=bindings)
                else:
                    fields = {0x91:['start_x','start_y','start_z','end_x','end_y','end_z'],
                              0x92:['speed','gravity_x','gravity_y','gravity_z','start_range','end_range'],
                              0x94:['width','height','width_delta','height_delta'],
                              0x95:['red','green','blue','red_delta','green_delta','blue_delta']}[ex]
                    flags = self.code[pc + length - 1]
                    values, dynamic = dict(actor=str(self.actor)), {}
                    for index, name in enumerate(fields):
                        offset = 2 + index * 2
                        scale = (1/64 if ex in (0x91,0x92) else 1/4096 if ex==0x94 else 1/128)
                        if ex==0x92 and name in ('speed','gravity_x','gravity_y','gravity_z'):scale=1/(4096*64)
                        if name in ('start_y','end_y','gravity_y'):scale=-scale
                        if flags & (0x80 >> index):values[name] = struct.unpack_from('<h', self.code, pc + offset)[0]*scale
                        else:
                            path = ['presentation','particle_values',name]
                            effects.append(dict(op='copy',path=path,value_path=variable(self.word(pc+offset)),scale=scale))
                            dynamic[name] = path
                    commands.append(dict(type=names[ex], args=values, args_from=dynamic))
            elif op == 0xfe and ex in (0x8f, 0x97):
                length = 9 if ex == 0x8f else 3
                if ex == 0x8f:
                    target = self.code[pc+2]
                    target = self.actor if target==0xfb else self.player_actor if target==0xff else target
                    command('particles.reset', dict(actor=str(self.actor), attachment=str(target), mode=immediate(3), rig=immediate(5), bone=immediate(7)))
                else:
                    command('particles.stop', dict(actor=str(self.actor), slot=self.code[pc + 2]))
            elif op == 0xfe and ex == 0xa5:
                length = 8
                command('particles.angle', dict(actor=str(self.actor), speed_scale=immediate(2), blend=['add','subtract','add','mix'][immediate(4)&3], angle=immediate(6) * 6.283185307179586 / 4096))
            elif op == 0xfe and ex == 0xbd:
                length = 8
                # 80088b68 ORs 0x80 (1) or 0x40 (2) into the bank flags +0x2f6;
                # any other selector, 0 included, ORs zero and changes nothing:
                # it does not clear a circle or line flag an earlier fe 93 or
                # fe bd set, so only 1 and 2 are range changes.
                if immediate(2) in (1,2):command('particles.range_mode', dict(actor=str(self.actor), range_mode={1:'circle',2:'line'}[immediate(2)]))
            elif op in (0x84, 0x85, 0x86):
                length = 5
                comparator = {0x84: 'lt', 0x85: 'gt', 0x86: 'eq'}[op]
                branches = [(pc + length, dict(path=variable(0), op=comparator, value=immediate(1))), (self.word(pc + 3), {})]
                if (self.slot==0 or self.constant_progress) and self.initial_progress is not None:
                    passed = {'lt':self.initial_progress < immediate(1), 'gt':self.initial_progress > immediate(1), 'eq':self.initial_progress == immediate(1)}[comparator]
                    branches = [(pc + length if passed else self.word(pc + 3), {})]
            elif op==0xa6:
                # US80097410 selects one of the following three-byte jumps.
                # Resolve this finite source table into ordinary flow branches.
                length=3;operand=self.word(pc+1);targets=[]
                while pc+3+len(targets)*3+3<=len(self.code) and self.code[pc+3+len(targets)*3]==1:
                    targets.append(pc+3+len(targets)*3)
                if not targets:raise ValueError('A computed branch has no bounded original jump table.')
                if operand&0x8000:
                    index=operand&0x7fff
                    if index>=len(targets):raise ValueError('A computed branch exceeds its original jump table.')
                    branches=[(targets[index],{})]
                else:
                    selected=variable(operand)
                    self.nodes[key]=dict(transitions=[dict(automatic=True,when=dict(path=selected,value=index),to=self.node_name(target,stack)) for index,target in enumerate(targets)]+[dict(automatic=True,effects=[dict(op='require',path=selected,minimum=0,maximum=len(targets)-1,message='The animation signal exceeds its original jump table.')],end='invalid_source_branch')])
                    queue.extend((target,stack) for target in targets);continue
            elif op == 0x87:
                # 80096790 reads the progress value through 800acdec and stores
                # it in variable 0 (800a3074).
                length = 3;operand=self.word(pc+1)
                if operand&0x8000:set_value(variable(0), operand&0x7fff)
                else:effects.append(dict(op='copy',path=variable(0),value_path=variable(operand)))
            elif op == 0x98:
                # 800932d0 reads the field@1 and the entry@3 through 800acdec.
                length = 5
                args,bindings = {},{}
                for name,offset in (('field',1),('entry',3)):
                    operand = self.word(pc+offset)
                    if operand&0x8000:args[name] = operand&0x7fff
                    else:bindings[name] = variable(operand)
                command('field.change', args, True, bindings or None)
                terminal = True
            elif op == 0x88:
                # 800967e8: var[word@1] = var[0], the story progress.
                length = 3
                effects.append(dict(op='copy',path=variable(self.word(pc+1)),value_path=variable(0)))
            elif op == 0x2f:
                # 80099ef8: var[word@1] = the running entity's halfword +0xe4,
                # the character 800a08b8 (opcode 16) gave it, or 0xff for an
                # entity that is not a party character. A present character's
                # entity is the one registered for its party slot (8005a444).
                length=3;following=self.node_name(pc+length,stack);destination=variable(self.word(pc+1))
                signed=not bool(self.source[int(destination[1])//16]&(1<<((int(destination[1])//2)%8)))
                self.nodes[key]=dict(transitions=[dict(automatic=True,when=dict(path=['party_actors',str(slot)],value=self.actor),effects=[dict(op='copy',path=destination,value_path=['party',str(slot)],rounding='floor',bits=16,signed=signed)],to=following) for slot in range(3)]+[dict(automatic=True,effects=[dict(op='set',path=destination,value=0xff)],to=following)])
                queue.append((pc+length,stack));continue
            elif op == 0x71:
                length=3;value=self.word(pc+1)
                set_value(['battle_transition','pending'],True)
                # 800935f8 launches with the scripted entry mode (800b2356).
                effects.append(dict(op='copy',path=['battle_entry','selected'],value_path=['battle_entry','scripted']))
                command('battle.play',dict(resume=True,**(dict(asset=value&0x7fff) if value&0x8000 else {})),True,bindings=None if value&0x8000 else dict(asset=variable(value)))
                completion_mutations.append(dict(op='set',path=['battle_transition','pending'],value=False))
            elif op == 0xfe and ex == 0x72:
                # 800988b8: var[word@2] = 80073930(current@4, target@6, step@8):
                # step a 12-bit angle toward its target by the shorter way,
                # stopping on the target instead of overshooting. Flag bits
                # 0x40/0x20/0x10 of byte@10 select signed immediates.
                length=11;flags=self.code[pc+10];own=['entities',str(self.actor)]
                turn,direction,clamp=own+['turn_angle'],own+['turn_direction'],own+['turn_clamp']
                def operand(offset,mask):
                    if flags&mask:return dict(value=struct.unpack_from('<h',self.code,pc+offset)[0])
                    return dict(value_path=variable(self.word(pc+offset)))
                def load(path,source):
                    return dict(op='set',path=path,value=source['value']) if 'value' in source else dict(op='copy',path=path,value_path=source['value_path'])
                def arithmetic(path,operator,source):return dict(op='math',path=path,operator=operator,bits=32,signed=True,**source)
                current,target,step=operand(4,0x40),operand(6,0x20),operand(8,0x10)
                effects.extend([
                    # Inputs are read before the destination may alias one of them.
                    load(turn,current),
                    # Turn upward (1) when (current-target)&0xfff >= 0x800.
                    dict(op='copy',path=direction,value_path=turn),arithmetic(direction,'sub',target),
                    arithmetic(direction,'bit_and',dict(value=0xfff)),arithmetic(direction,'shift_right',dict(value=11)),
                    # turn = current - step + 2*direction*step
                    dict(op='copy',path=clamp,value_path=direction),arithmetic(clamp,'mul',step),arithmetic(clamp,'mul',dict(value=2)),
                    arithmetic(turn,'sub',step),arithmetic(turn,'add',dict(value_path=clamp)),
                    # Overshoot leaves the target on the turning side: clamp to it.
                    dict(op='copy',path=clamp,value_path=turn),arithmetic(clamp,'sub',target),
                    arithmetic(clamp,'bit_and',dict(value=0xfff)),arithmetic(clamp,'shift_right',dict(value=11)),
                    arithmetic(clamp,'bit_xor',dict(value_path=direction)),
                    load(direction,target),arithmetic(direction,'sub',dict(value_path=turn)),arithmetic(direction,'mul',dict(value_path=clamp)),
                    arithmetic(turn,'add',dict(value_path=direction)),arithmetic(turn,'bit_and',dict(value=0xfff)),
                    dict(op='copy',path=variable(self.word(pc+2)),value_path=turn),
                ])
            elif op == 0xfe and ex == 0x76:
                # 80098738: var[word@2] = 80099a04(D-A, F-C, E-B), the same
                # Square0/SquareRoot0 distance as opcode 89, between points
                # (A,B,C)@4/6/8 and (D,E,F)@10/12/14. Byte@16 selects signed
                # immediates: 0x40 A, 0x20 B and C, 0x10 D, 0x08 E and F.
                length=17;flags=self.code[pc+16];own=['entities',str(self.actor)]
                coordinate,target,total=own+['query_coordinate'],own+['query_target_coordinate'],own+['query_value']
                def operand(offset,mask):
                    if flags&mask:return dict(value=struct.unpack_from('<h',self.code,pc+offset)[0])
                    return dict(value_path=variable(self.word(pc+offset)))
                effects.append(dict(op='set',path=total,value=0))
                for (first,first_mask),(second,second_mask) in (((4,0x40),(10,0x10)),((6,0x20),(12,0x08)),((8,0x20),(14,0x08))):
                    start,end=operand(first,first_mask),operand(second,second_mask)
                    effects.extend([
                        dict(op='set',path=coordinate,value=end['value']) if 'value' in end else dict(op='copy',path=coordinate,value_path=end['value_path'],bits=16,signed=True),
                        dict(op='math',path=coordinate,operator='sub',bits=16,signed=True,**start),
                        dict(op='math',path=coordinate,operator='mul',value_path=coordinate,bits=32,signed=True),
                        dict(op='math',path=total,operator='add',value_path=coordinate,bits=32,signed=True),
                    ])
                effects.append(dict(op='copy',path=variable(self.word(pc+2)),value_path=own+['query_root']))
            elif op == 0xfe and ex == 0xd3:
                # 80087420: var[word@14] = (((E<<16)/C)*A)>>16 and
                # var[word@16] = (((F<<16)/D)*B)>>16 in 32-bit signed
                # arithmetic, A..F being the 800acdec operands @2..@12
                # (15-bit literal or variable). All six are read first.
                length=18;own=['entities',str(self.actor)]
                def operand(offset):
                    value=self.word(pc+offset)
                    return dict(value=value&0x7fff) if value&0x8000 else dict(value_path=variable(value))
                for scratch,factor,divisor,numerator in ((own+['query_value'],2,6,10),(own+['query_coordinate'],4,8,12)):
                    divide=operand(divisor)
                    # A zero divisor leaves the R3000 quotient to its
                    # undefined-division result; only literal divisors occur.
                    if not divide.get('value'):raise ValueError(f'Field{self.field} {pc:#x}: unverified scale divisor')
                    start=operand(numerator)
                    effects.append(dict(op='set',path=scratch,value=start['value']) if 'value' in start else dict(op='copy',path=scratch,value_path=start['value_path']))
                    effects.extend(dict(op='math',path=scratch,operator=operator,bits=32,signed=True,**right) for operator,right in (('shift_left',dict(value=16)),('div',divide),('mul',operand(factor)),('shift_right',dict(value=16))))
                effects.extend([dict(op='copy',path=variable(self.word(pc+14)),value_path=own+['query_value']),dict(op='copy',path=variable(self.word(pc+16)),value_path=own+['query_coordinate'])])
            elif op == 0xfe and ex == 0xd4:
                # 80086fd0: 33 screen SPRTs on the shared field page (960,256)
                # with CLUT (256,247). Mode 0 (800aac08) allocates them: entry 0
                # is the 16x16 cell at UV (224,112), entries 1..32 the 8x8 cell
                # at (224,96), all grey 0x80. Mode 1 (800aae4c) sets sprite A's
                # position to (B,C) minus (4,12) for D=0, (4,4) for D=1 and
                # nothing otherwise, and links it into this frame's ordering
                # table only. Mode 3 (800aadc8) stores sprite A's RGB bytes.
                # Mode 2 (800aabd8) frees the block. A..D are 800acdec operands.
                mode=self.code[pc+2]
                def sprite_operands(names):
                    args,bound={},{}
                    for offset,name in names:
                        value=self.word(pc+offset)
                        if value&0x8000:args[name]=value&0x7fff
                        else:bound[name]=variable(value)
                    if args.get('sprite',0)>32:raise ValueError(f'Field{self.field} {pc:#x}: screen sprite outside the 33-entry block')
                    return args,bound
                if mode in (0,2):
                    length=3
                    command('screen.sprites',dict(active=mode==0))
                elif mode==1:
                    length=11;args,bound=sprite_operands(((3,'sprite'),(5,'x'),(7,'y')))
                    args['offset']={0:[-4,-12],1:[-4,-4]}.get(immediate(9),[0,0])
                    command('screen.sprite',args,bindings=bound or None)
                elif mode==3:
                    length=11;args,bound=sprite_operands(((3,'sprite'),(5,'red'),(7,'green'),(9,'blue')))
                    command('screen.sprite.color',args,bindings=bound or None)
                else:raise ValueError(f'Field{self.field} {pc:#x}: unknown screen sprite mode')
            elif op == 0xfe and ex == 0x77:
                # 8008a2e8: phase 0 starts loading directory-4 file 0x7fb+N,
                # N being the s16 file operand of the phase-1 instruction that
                # follows it (flag 0x80 of that instruction's byte@11 = literal).
                # Phase 1 waits for the read, then 80070340 uploads the TIM's
                # pixels to VRAM (X,Y) and its CLUT, when it has one, to
                # (0,0xe8+C), or to the TIM's own rectangle for C=0xff. Flags
                # 0x40/0x20/0x10 mark X/Y/C literal. Phase 2 frees the file.
                # Every phase ends the script's frame (0x800b00c0).
                phase=self.code[pc+2]
                if phase==0:
                    length=3
                    if self.code[pc+3:pc+6]!=bytes((0xfe,0x77,1)) or not self.code[pc+14]&0x80:raise ValueError(f'Field{self.field} {pc:#x}: unpaired texture file load')
                elif phase==1:
                    length=12
                    if self.code[pc+11]&0xf0!=0xf0:raise ValueError(f'Field{self.field} {pc:#x}: unimplemented variable command operand')
                    file,x,y,clut=struct.unpack_from('<4h',self.code,pc+3)
                    if file<0 or x<0 or y<0 or not (0<=clut<24 or clut==0xff):raise ValueError(f'Field{self.field} {pc:#x}: invalid texture upload')
                    # At X>=0x2c0, Y>=0x100 retail first saves the particle page
                    # (800a915c): (704,256,320,224) is the screen picture that
                    # FE9D/FE9C (800a5924) and field change mode 4 (800a5c40)
                    # draw as five 64-wide 16-bit columns, not a field texture.
                    if x>=0x2c0 and y>=0x100:
                        if (x,y)!=(0x2c0,0x100):raise ValueError(f'Field{self.field} {pc:#x}: a screen picture upload away from (704,256)')
                        command('screen.picture.load',dict(picture=f'tim.{file}'))
                    else:command('textures.patch',dict(patch=f'tim.{file}.{x}.{y}.{clut}'))
                elif phase==2:length=3
                else:raise ValueError(f'Field{self.field} {pc:#x}: unknown texture upload phase')
                command('wait',dict(ticks=1),True)
            elif op == 0xfe and ex == 0x67:
                # 8008ee14 (20 bytes, nine 800acdec operands): movie file@2
                # (800c3a20; 800a72f0 passes file+2 to the decoder 801d37cc),
                # sector offset@4 (3a2a), first frame@6 (3a2c), last frame@8
                # (3a2e), mode@10 (3a30: 0xfe sets the loop flag 800c3a3a,
                # bit 0x40 goes to 800adb80, the low nibble is kept), VRAM
                # x@12 / y@14 (3a22/3a26, 3a24/3a28: both decode buffers),
                # width@16, height@18. It sets movie state 800adb74 to 2 and the
                # request 800adb70, and does not end the frame. The movie loop
                # 800a7c58 then keeps running the field (800a7f5c: 80077dac,
                # 8007554c) while the decoder (801d3538 with 800c3a36=0: 16-bit
                # MDEC output, DecDCTin mode 0 at 801d46a0, no STP bit) writes
                # each frame into the rectangle; the sector filter 801d6040
                # drops sectors until the first frame. 800a8060..800a80ac leave
                # on the stop request 800adb84 (fe cb), on the last frame (unless
                # looping) and, in state 2, on a pad press of bit 0x80
                # (800a7fa0); state 2 does not restore VRAM (800a8198), so the
                # last frame stays in the texture pages.
                length = 20
                words = [self.word(pc + offset) for offset in range(2, 20, 2)]
                if any(not value & 0x8000 for value in words):
                    # Field 665 reads the sector offset from var 0x400 (11100 /
                    # 12600, set just before by opcode 35): those sectors of
                    # disc 1 file 8 hold frames 808 and 958, while disc 2's
                    # file 8 holds frames 1111 and 1261 there. Its stream is
                    # disc 2's.
                    raise ValueError(f'Field{self.field} {pc:#x}: a texture movie operand read from a variable (disc 2 stream)')
                resource, offset, first, final, mode, x, y, width, height = [value & 0x7fff for value in words]
                if mode & 0x40:
                    # 800a7218 passes 3 (realtime XA audio, CdlSetfilter at
                    # 801d3928) instead of 1 when 800adb80 is set; the loop
                    # mode 0xfe carries that bit as well.
                    raise ValueError(f'Field{self.field} {pc:#x}: a texture movie with its XA audio track is not converted')
                if first < 1 or final < first or (width, height) != (320, 224) or x % 64 or y % 256 or x + width > 1024 or y + height > 512:
                    raise ValueError(f'Field{self.field} {pc:#x}: unsupported texture movie parameters')
                command('textures.movie', dict(movie=f'{resource+2}.{offset}.{first}-{final}', file_number=resource + 2, sector_offset=offset, first_frame=first, frames=final, rectangle=[x, y, width, height]))
            elif op == 0xfe and ex in (0xcb,0xcc):
                length = 2
                if ex == 0xcb:
                    # 800a0eb0 adds 1 to the stop request 800adb84 and yields;
                    # the movie loop clears it on entry (800a7c70) and, in
                    # movie state 2, leaves when it is set (800a8074).
                    command('textures.movie_stop', {})
                    command('wait', dict(ticks=1), True)
                else:
                    # 800a0e54 repeats (pc-1, yield) while the movie state
                    # 800adb74 is nonzero, then continues and yields.
                    command('textures.movie_wait', dict(until='stopped'), True)
            elif op == 0xfe and ex == 0xe1:
                # 80087580: operands@2 (source) and @4 (destination) through
                # 800acdec; copies the 0xa4-byte Gear record at
                # [8005a39c]+0x978+0xa4*source over the destination's, then
                # pc+6. Field 618 copies Gears 0x10, 4, 5, 6 over 0x0b..0x0e.
                # The roster keeps one Gear per pilot (CharacterState.Gear);
                # records of Gears no pilot holds have no typed owner.
                raise ValueError(f'Field{self.field} {pc:#x}: a Gear record copy needs the Gear record bank, which has no typed owner')
            elif op == 0xfe and ex == 0xdf:
                # 80086e1c, one 800acdec operand, 4 bytes. Mode 0 clears all of
                # VRAM (ClearImage 0,0,1280,512) and rebuilds both draw and
                # display environments 640x224 at (0,0) and (0,256); mode 1
                # sets and mode 2 clears 800adb54; while it is set the frame loop
                # (800abec8) links five prepared primitives over the 8-bit
                # 640x224 picture fe 77 uploads to (640,0) with palette row
                # 0xe8 (field 41, file 0x56, faded through fe dd). The setup
                # of those primitives was not found, so the mode is rejected.
                raise ValueError(f'Field{self.field} {pc:#x}: the 640-wide picture display mode is not converted')
            elif op == 0xfe and ex in (0x9c,0x9d):
                # 8008efa0 (fe 9c) / 8008f070 (fe 9d) store the 800acdec
                # duration in 800adb3c and mode 2 / 3 in 800adb38, and return.
                # The frame loop (800782e4) calls 800a5924 after the script
                # pass and the frame's draw; it runs further whole frames,
                # scripts included, inside its own loops:
                # mode 3 sets bit 15 of every picture word (800a5774), builds
                # five additive POLY_FT4 columns over VRAM (704,256,320,224)
                # (800a663c: semi-transparent, tpage mode B+F, 16-bit), fades
                # the field out (80071dcc, as opcode b4) and shows the picture
                # at brightness (i-1)*(0x800000/N)>>16 on frame 0<i<N, 0 on
                # frame 0 (800a5600 writes the next frame's buffer), 0x80 being
                # the texel itself. It then keeps redrawing its two primitive
                # buffers, steps N-1 and N-2 in turn, until the mode register
                # changes.
                # mode 2 draws the picture alone on a cleared screen for four
                # frames without updating the field (800a5884), fades the
                # field in (80071e58, as opcode b3) and shows the picture at
                # 0x80, then 0x80-((i-1)*(0x800000/N)>>16) on frame i, for N
                # frames; it clears the mode register and restores the
                # particle page (800a91f0).
                length=4;ticks=self.word(pc+2)
                if not ticks&0x8000 or not ticks&0x7fff:raise ValueError(f'Field{self.field} {pc:#x}: unimplemented variable command operand')
                command('screen.picture',dict(mode='in' if ex==0x9d else 'out',ticks=ticks&0x7fff))
            elif op == 0xfe and ex == 0xa3:
                # 800881e8: byte@2 zero calls 800a915c, which copies VRAM
                # (960,256,64,256) - the particle page under the last picture
                # column - to the heap once (800adb34 guards it); non-zero
                # calls 800a91f0, which uploads that copy again and frees it.
                # Particles and screen sprites here are installed pictures of
                # their own and a screen picture never overwrites them, so the
                # copy has no consumer.
                length=3
            elif op == 0xfe and ex == 0xdd:
                # 800871b0: mode 0 stores VRAM (0,A,256,B) - B palette rows -
                # into a capture buffer; mode 1 writes row A of that capture,
                # each 5-bit channel scaled by min(B,32)/32 (80026f44, GTE GPF;
                # a non-zero colour never becomes transparent zero), to a
                # second buffer that the frame loop (800757f8) uploads over the
                # captured rectangle. Mode 2 frees both buffers. Modes 0, 2 and
                # the bare mode 3 end the script's frame (0x800b00c0). Rows of
                # a capture that are never written upload uninitialised heap
                # in retail; they are left unchanged here.
                mode=self.code[pc+2]
                if mode==0:
                    length=7;row,rows=immediate(3),immediate(5)
                    if not rows or row+rows>512:raise ValueError(f'Field{self.field} {pc:#x}: palette capture outside VRAM')
                    command('textures.palette.capture',dict(row=row,rows=rows))
                elif mode==1:
                    length=7;args,factor=dict(row=immediate(3)),self.word(pc+5)
                    if factor&0x8000:args['factor']=factor&0x7fff
                    command('textures.palette.fade',args,bindings=None if factor&0x8000 else dict(factor=variable(factor)))
                elif mode==2:
                    length=3
                    command('textures.palette.release')
                elif mode==3:length=3
                else:raise ValueError(f'Field{self.field} {pc:#x}: unknown palette fade mode')
                if mode!=1:command('wait',dict(ticks=1),True)
            elif op == 0xfe and ex == 0x8b:
                # 80089b54: var[word@2] = the first party slot (8005a444[0..2])
                # holding the running entity, or 0xff when it is not a member.
                length=4;following=self.node_name(pc+length,stack);destination=variable(self.word(pc+2))
                self.nodes[key]=dict(transitions=[dict(automatic=True,when=dict(path=['party_actors',str(slot)],value=self.actor),effects=[dict(op='set',path=destination,value=slot)],to=following) for slot in range(3)]+[dict(automatic=True,effects=[dict(op='set',path=destination,value=0xff)],to=following)])
                queue.append((pc+length,stack));continue
            elif op == 0xfe and ex in (0xc3,0xc4):
                # 8009e014 (fe c3, running entity) and 8009df78 (fe c4, actor
                # byte@2 through 8009cdb4) set bits 0x02000800 of flags4. 0x800
                # is fe 09's mecha suppression. 0x02000000 is read only by the
                # sprite pass 80075b44, which then skips every draw of that
                # actor (80076134 for kinds -0x22/-0x21, 800761e4 otherwise);
                # show opcodes 22/24 clear it again (8009de48/8009df10).
                length=2 if ex==0xc3 else 3;operand=0xfb if ex==0xc3 else self.code[pc+2]
                def hide(target):
                    return ([dict(op='math',path=['entities',str(target),'flags4'],operator='bit_or',value=0x02000800,bits=32,signed=False)],
                            [dict(type=kind,args=args,**{'await':False}) for kind,args in (('actor.mecha_suppression',dict(actor=str(target),suppressed=True)),('actor.visible',dict(actor=str(target),visible=False)))])
                if operand in (0xfd,0xfe,0xff):
                    # 8009cdb4: ff/fe/fd are the party slots' actors; an empty slot (0xff) is skipped.
                    following=self.node_name(pc+length,stack);dispatch=[]
                    for target in range(self.actors):
                        flag,hidden=hide(target)
                        dispatch.append(dict(automatic=True,when=dict(path=['party_actors',str(0xff-operand)],value=target),effects=flag,commands=hidden,to=following))
                    self.nodes[key]=dict(transitions=dispatch+[dict(automatic=True,to=following)])
                    queue.append((pc+length,stack));continue
                target=self.actor if operand==0xfb else operand
                if target>=self.actors:raise ValueError(f'Unresolved hidden actor {target} at {pc:#x}')
                flag,hidden=hide(target);effects.extend(flag);commands.extend(hidden)
            elif op == 0xfe and ex == 0xca:
                # 800a0ee8 clears flags4 0x2000 (the Gear-model drawing path of
                # 80075c64) on the running entity. Byte@2 = 0 also zeroes the
                # model slot's visible byte (+34 of 801f8670[slot]), exactly
                # fe 5c mode 0; 1 frees the slot (801e8030) and drops the loaded
                # Gear count 800b2264. Either way the Gear model is no longer
                # drawn; native rigs are owned by the scene, not freed by script.
                length=3
                if self.code[pc+2]>1:raise ValueError(f'Unexpected gear release phase at {pc:#x}')
                effects.append(dict(op='math',path=['entities',str(self.actor),'flags4'],operator='bit_and',value=-0x2001,bits=32,signed=False))
                command('actor.rig_visible',dict(actor=str(self.actor),visible=False))
            elif op == 0xfe and ex == 0xdb:
                # 80097200 refills one character record ([8005a39c]+26c+a4*n):
                # HP +4c from +4e and EP +50 from +52, the per-character form of
                # opcodes 79/7a. The operand is a raw record index.
                length=4;character=immediate(2)
                if character>10:raise ValueError(f'Invalid restored character {character} at {pc:#x}')
                for resource in ('hp','ep'):
                    effects.append(dict(op='copy',path=['character_stats',str(character),resource],value_path=['character_stats',str(character),'max_'+resource]))
            elif op == 0xfe and ex == 0x25:
                # 8008d5c8 stores byte@2 at 800b21cd (zero on field entry,
                # 80070760). The follow camera's target (80072a38) is the
                # followed body lifted 32 units while the walk over the camera
                # layer reaches it (8007cd80). When that walk is stopped the
                # target keeps the stopped point and, with the byte zero, the
                # body's ground height (entity+72) of the tick it was first
                # stopped (latch 800adba8, cleared when the walk is free again);
                # a nonzero byte keeps following the lifted body height.
                length=3
                set_value(['presentation','camera','follow','track_height'],self.code[pc+2])
            elif op == 0xfe and ex == 0x5e:
                # 8008f2d8 -> 80023290 selects the actor sprite's semi-transparency
                # mode (bits 5..7 of +3c), the same mapping as battle effect BA.
                length=4;mode=immediate(2)&7
                command('sprite.style',dict(actor=str(self.actor),blend={0:'mix',1:'mix',2:'add',3:'subtract',4:'add',5:'mix',6:'add',7:'subtract'}[mode],opacity=0.5 if mode in (1,5) else 0.25 if mode==4 else 1.0))
            elif op == 0xfe and ex == 0xb7:
                # 80087e5c stores a signed halfword at 800b234c (reset to 0xff on
                # field entry). 800798bc then uses it instead of the controlled
                # body's Gear flags to choose the main-menu mode (800788b8).
                length=4;operand=self.word(pc+2)
                if operand&0x8000:set_value(['presentation','menu_override'],operand&0x7fff) # 800acdec: 15-bit literal
                else:effects.append(dict(op='copy',path=['presentation','menu_override'],value_path=variable(operand),bits=16,signed=True))
            elif op == 0xfe and ex == 0x68:
                # 80092c20 -> 80092894 mode 1 steers the controlled actor toward
                # source (x,z) like held input, finishing within 16 units or after
                # 65 blocked ticks; the exit approach is the same routine's mode 0.
                # Byte@6 bits 0x80/0x40 select signed immediates for x@2 and z@4.
                length=7;flags=self.code[pc+6];args,bound={},{}
                for axis,offset,mask in (('x',2,0x80),('z',4,0x40)):
                    if flags&mask:args[axis]=struct.unpack_from('<h',self.code,pc+offset)[0]
                    else:bound[axis]=variable(self.word(pc+offset))
                commands.append(dict(type='player.approach',args=args,**(dict(args_from=bound) if bound else {}),**{'await':True}));wait=True
            elif op == 0xfe and ex == 0x7f:
                length=2
                command('wait',dict(ticks=1),True)
                branches=[(pc+length,dict(path=['battle_transition','pending'],value=False)),(pc,{})]
            elif op == 0xfe and ex == 0x84:
                length = 10
                # 800933f8 reads the formation @2 through 800acdec: a 15-bit
                # literal, or the variable selected by a clear bit 15.
                formation=self.word(pc+2);destination=immediate(6)
                args=dict(asset=formation&0x7fff) if formation&0x8000 else {};bound=None if formation&0x8000 else dict(asset=variable(formation))
                # 800934a8 launches with the scripted entry mode (800b2356).
                effects.append(dict(op='copy',path=['battle_entry','selected'],value_path=['battle_entry','scripted']))
                if destination==32767:
                    # OPX84 leaves the current field intact for this sentinel
                    # and resumes at its advanced script PC after combat.
                    command('battle.play',dict(args,resume=True),True,bound)
                else:
                    command('battle.play',dict(args,return_field=destination,entry=immediate(8)),True,bound)
                    terminal = True
            elif op == 0xfe and ex == 0xbf:
                # 80087848 launches the Battling program (kernel module 4, disc
                # file 35 at 8006faf0). It holds the script (pc-1, yield) until
                # the field is idle (800adbdc/800adbe4 set, 800adb2c clear,
                # 8004f308 loaded), then stores the low byte of six 800acdec
                # operands at 8005061c..80050621, raises the module handoff
                # (800adb88=1) and selects exit 2 (800adbe8=0): 80078648 saves
                # the field snapshot (800a3f4c) and 80079634 enters module 4,
                # so the script resumes behind the following fe 7f.
                # Battling reads them at 80085654..800856dc: @2 the launch kind
                # (0 one bout that returns to the field, 1 the program's own
                # menu, 2 a bout with the scripted-event flag 800928c4), @4 the
                # rule (0 bout, 1 practice -> 800928c8=4, 2 tutorial ->
                # 800928c8=5), @6/@8 the Gear ids of player 1 and player 2
                # (80092798/8009279c, loaded by 8008509c), @10 the number of
                # round wins that decides the bout (80099d9f, compared with
                # both win counters at 80085d70; 0 never decides it, as the
                # practice launches use) and @12 the computer level 0..2
                # (80099d98, read at 80090e48).
                length=14;args,bound={},{}
                for offset,name in ((2,'launch'),(4,'rule'),(6,'player_gear'),(8,'opponent_gear'),(10,'rounds'),(12,'level')):
                    operand=self.word(pc+offset)
                    if operand&0x8000:args[name]=operand&0xff
                    else:bound[name]=variable(operand)
                if 'launch' in args and args['launch']>2 or 'rule' in args and args['rule']>2:
                    raise ValueError(f'Field{self.field} {pc:#x}: unknown Battling launch kind or rule')
                command('battling.play',args,True,bound or None)
            elif op == 0xfe and ex == 0xc0:
                # 80087800 writes the Battling result byte 80050622 to the
                # variable named by the raw word @2 (800acdb8 -> 800a3074).
                # Battling clears it when a bout starts (80079c04), 80075060
                # sets 1..3 for a player-1 win and 0x81..0x88 for a loss, and
                # giving up stores 0x7f (800724c0).
                length=4
                effects.append(dict(op='copy',path=variable(self.word(pc+2)),value_path=['battling','result'],bits=16,signed=True))
            elif op == 0xa0:
                length = 7
                if all(self.word(pc+offset)&0x8000 for offset in (1,3,5)):
                    focal = max(1,immediate(5))
                    command('camera.geometry', dict(azimuth=(immediate(1) + 4) % 8 * math.pi / 4, pitch=immediate(3), vertical_fov=math.degrees(2*math.atan(112/focal)), distance=focal*2/64,sprite_near=focal/128))
                else:
                    # 8009ba7c reads all three operands through 800acdec. A variable
                    # one (typically an F0/B1 snapshot being restored) keeps the
                    # sector, pitch and distance in retail units for the runtime.
                    args={};bindings={}
                    for offset,name in ((1,'sector'),(3,'pitch'),(5,'focal')):
                        operand=self.word(pc+offset)
                        if operand&0x8000:args[name]=operand&0x7fff
                        else:bindings[name]=variable(operand)
                    command('camera.geometry',args,bindings=bindings)
            elif op == 0xe7 or (op == 0xfe and ex == 0x3f):
                # 80091a78 (e7) and 8008b0e8 (fe 3f) read three 800acdec
                # operands, literal or variable, and store each low byte (sb)
                # as the clear/far colour.
                length = 7 if op == 0xe7 else 8
                colors=[];bindings={};scratch=['entities',str(self.actor),'query_value']
                for channel,offset in zip('rgb',(1,3,5) if op==0xe7 else (2,4,6)):
                    operand=self.word(pc+offset)
                    if operand&0x8000:colors.append((operand&0xff)/255)
                    else:
                        colors.append(0);path=['entities',str(self.actor),'query_color',channel]
                        effects.extend([dict(op='copy',path=scratch,value_path=variable(operand)),dict(op='math',path=scratch,operator='bit_and',value=255,bits=32,signed=False),dict(op='copy',path=path,value_path=scratch,scale=1/255)])
                        bindings[dict(r='red',g='green',b='blue')[channel]]=path
                command('screen.background', dict(color=colors),bindings=bindings or None)
            elif op == 0xf1:
                length = 11
                mode = immediate(1)
                if mode not in (0,1,2,3):raise ValueError(f'Unknown screen blend mode at {pc:#x}')
                colors=[];bindings={};gain=(.25 if mode==3 else 1)/255
                for channel,offset in (('red',3),('green',5),('blue',7)):
                    operand=self.word(pc+offset)
                    if operand&0x8000:colors.append((operand&0x7fff)*gain)
                    else:
                        colors.append(0);path=['entities',str(self.actor),'query_color',channel[0]]
                        effects.append(dict(op='copy',path=path,value_path=variable(operand),scale=gain));bindings[channel]=path
                command('screen.color_effect',dict(blend={0:'mix',1:'add',2:'subtract',3:'add'}[mode],color=colors,opacity=0.5 if mode==0 else 1.0,ticks=immediate(9)),bindings=bindings or None)
            elif op == 0x16 or (op==0xfe and ex==0x21):
                length = 3 if op==0x16 else 4
                operand = self.word(pc+(1 if op==0x16 else 2))
                character = operand&0x7fff if operand&0x8000 else None
                selected = None if character is not None else variable(operand)
                if character in (0xfd,0xfe,0xff):
                    slot = character-0xfd
                    selected=['party',str(slot)];character=None
                # Retail 0x8008cf3c maps fd/fe/ff to the three party slots, fc to
                # "nobody" and passes every other value through; 0x8009fa00 then
                # searches the party table for it. The per-character sprite table
                # at 0x800ae294 has twelve entries (the opcode table starts at
                # 0x800ae2a0), so identities 12..0xfb can never be party members
                # and, like fc, always take the absent path.
                never_present = character is not None and 12<=character<=0xfc
                # Identity 11 is Margie as a field guest: FE18 0B places her in a
                # party slot, 0x8008a7dc loads her drawing from directory 4 file
                # 11+5 like any member, and 0x800a31e8 stores her identity in the
                # kernel party bytes. The kernel holds eleven 0xa4-byte character
                # records (0x26c..0x977), so she has none: battle setup
                # (0x801e5384) and the party menus (0x801c6b54, 0x801c55f0) mask
                # the recruited and frame words with 0x7ff before admitting a
                # slot. The party owner holds her slot as guest membership; this
                # handler only searches the slots and binds the drawing.
                if character is not None and not never_present and character not in (*range(12),255):raise ValueError(f'Unresolved party character selector at {pc:#x}')
                # Absent party members terminate their actor's initialization.
                # Variable selectors are read when this native flow executes.
                source = dict(field=self.field, actor=self.actor, pc=pc, callers=list(stack), bytes=self.code[pc:pc + length].hex())
                membership = dict(path=['party'],op='contains',**(dict(value=character) if selected is None else dict(value_path=selected)))
                bind = dict(type='actor.character',args=dict(actor=str(self.actor),**(dict(asset=character) if selected is None else {})),**(dict(args_from=dict(asset=selected)) if selected is not None else {}))
                self.nodes[key] = dict(transitions=[
                    dict(automatic=True, when=membership,
                         effects=[dict(op='set',path=['entities',str(self.actor),'enabled'],value=True)],
                         commands=[bind],to=self.node_name(pc + length, stack), source=source),
                    dict(automatic=True, effects=[dict(op='set',path=['entities',str(self.actor),'enabled'],value=False)],
                         commands=[dict(type='actor.visible',args=dict(actor=str(self.actor),visible=False))],
                         end='absent_party', source=source)])
                if selected is not None and self.sprite_bank_count is not None:
                    selection=key+'.character'
                    self.nodes[key]['transitions'][0].pop('commands')
                    self.nodes[key]['transitions'][0]['to']=selection
                    self.nodes[selection]=dict(transitions=[dict(automatic=True,when=dict(path=selected,value=identity),commands=[dict(type='actor.character',args=dict(actor=str(self.actor),asset=identity))],to=self.node_name(pc+length,stack),source=source) for identity in range(12)])
                if never_present or (self.field in (490,4,2,14,13,1,5,6,7,8,9,10,11,12) and character is not None and self.party is not None and character not in self.party):
                    self.nodes[key]['transitions'] = [self.nodes[key]['transitions'][1]]
                else:queue.append((pc + length, stack))
                continue
            elif op==0xfe and ex==0x1e:
                length=3
                command('party.graphics',dict(gears=True,shadow_scale=self.code[pc+2]))
            elif op==0x5c:
                length=3;operand=self.word(pc+1)
                if operand&0x8000:command('actor.gear',dict(actor=str(self.actor),slot=min(operand&0x7fff,2)))
                else:
                    source=dict(field=self.field,actor=self.actor,pc=pc,callers=list(stack),bytes=self.code[pc:pc+length].hex())
                    self.nodes[key]=dict(transitions=[dict(automatic=True,when=dict(path=variable(operand),value=slot) if slot<2 else {},commands=[dict(type='actor.gear',args=dict(actor=str(self.actor),slot=slot))],to=self.node_name(pc+length,stack),source=source) for slot in range(3)])
                    queue.append((pc+length,stack));continue
            elif op==0xfe and ex==0x20:
                length=3;slot=self.code[pc+2]
                if slot>=3:raise ValueError('Invalid scripted dismount party slot.')
                command('actor.disembark',dict(actor=str(self.actor),slot=slot))
            elif op==0xfe and ex==0x1f:
                length=2
                command('actor.board',dict(actor=str(self.actor)))
            elif op == 0x0b:
                length = 3
                value = self.word(pc+1)
                if not value&0x8000 and self.sprite_bank_count is not None:
                    if self.sprite_bank_count==0:raise ValueError('A dynamic sprite selection has no source banks.')
                    selected=variable(value); choice=key+'.bank'
                    source=dict(field=self.field,actor=self.actor,pc=pc,callers=list(stack),bytes=self.code[pc:pc+length].hex())
                    self.nodes[key]=dict(transitions=[dict(automatic=True,effects=[dict(op='require',path=selected,minimum=0,maximum=self.sprite_bank_count-1,message=f'Field{self.field} actor{self.actor} source{pc:#x}: sprite bank is outside the installed source table.')],to=choice,source=source)])
                    self.nodes[choice]=dict(transitions=[dict(automatic=True,when=dict(path=selected,value=bank),commands=[dict(type='actor.sprite',args=dict(actor=str(self.actor),asset=bank),**{'await':False})],to=self.node_name(pc+length,stack),source=source) for bank in range(self.sprite_bank_count)])
                    queue.append((pc+length,stack));continue
                command('actor.sprite',dict(actor=str(self.actor),**(dict(asset=value&0x7fff) if value&0x8000 else {})),bindings=None if value&0x8000 else dict(asset=variable(value)))
            elif op == 0x93:
                length = 3
                command('actor.rig', dict(actor=str(self.actor), asset=immediate(1)))
            elif op == 0xfe and ex == 0x15:
                length = 6
                command('actor.sprite', dict(actor=str(self.actor), asset=immediate(2), variant=immediate(4)))
            elif op in (0x1b,0x1c,0x1d) or (op == 0xfe and ex == 0x1c):
                length = 4 if op == 0x1c else 7 if op in (0x1b,0x1d) else 9
                base = 2 if op == 0xfe else 1
                flags = 0xe0 if op == 0x1d else self.code[pc + length - 1]
                if op==0x1b:command('actor.walkmesh',dict(actor=str(self.actor),layer=self.code[pc+5]))
                for axis,offset,mask,scale in ([('y',1,0x80,-1/64)] if op == 0x1c else [('x',base,0x80,1/64),('z',base+2,0x40,1/64)]+([] if op==0x1b else [('y',base+4,0x20,-1/64)])):
                    path = ['entities',str(self.actor),'position',axis]
                    if flags & mask:set_value(path,struct.unpack_from('<h',self.code,pc+offset)[0]*scale)
                    else:effects.append(dict(op='copy',path=path,value_path=variable(self.word(pc+offset)),scale=scale))
                commands.append(dict(type='actor.position',args=dict(actor=str(self.actor)),args_from=dict(position=['entities',str(self.actor),'position'])))
            elif op == 0x1f:
                length = 2
                value = self.code[pc + 1]
                command('actor.collision_layers',dict(actor=str(self.actor),disabled_layers=[layer for layer in range(3) if value&(1<<layer)],unrestricted_layers=[layer for layer in range(3) if value&(1<<(layer+4))]))
            elif op == 0x21:
                length = 3
                operand=self.word(pc+1)
                if operand&0x8000:command('actor.time_scale',dict(actor=str(self.actor),value=256/max(1,immediate(1))))
                else:command('actor.time_scale',dict(actor=str(self.actor)),bindings=dict(source_ticks=variable(operand)))
            elif op in (0x5f,0x6a):
                length = 2 if op == 0x5f else 3
                value = self.code[pc + 1] if op == 0x5f else immediate(1)
                angle = [0,4,6,2,7,1,5,3][value & 7] if op==0x5f else ((value & 7)+4)%8
                command('actor.face',dict(actor=str(self.actor),angle=angle,relative_camera=op==0x6a))
            elif op==0x68:
                # 8009ac34: like 67, the actor selected by byte@1 faces the
                # eight-way table entry (800aea34) chosen by the 800acdec
                # operand@2, but first subtracts the camera yaw (800af98c) as
                # aa does. 8009cdb4 resolves ff/fe/fd to the party slots'
                # actors and skips the write when the slot is empty.
                length=4;operand=self.word(pc+2);target=self.code[pc+1]
                if not operand&0x8000:raise ValueError(f'Field{self.field} {pc:#x}: unimplemented variable command operand')
                if operand&0x7fff>=16:raise ValueError(f'Camera-relative facing outside the source direction table at {pc:#x}')
                face=lambda actor:dict(type='actor.face',args=dict(actor=str(actor),angle=((operand&0x7fff)+4)%8,relative_camera=True),**{'await':False})
                if target in (0xfd,0xfe,0xff):
                    following=self.node_name(pc+length,stack)
                    self.nodes[key]=dict(transitions=[dict(automatic=True,when=dict(path=['party_actors',str(0xff-target)],value=actor),commands=[face(actor)],to=following) for actor in range(self.actors)]+[dict(automatic=True,to=following)])
                    queue.append((pc+length,stack));continue
                target=self.actor if target==0xfb else target
                if target>=self.actors:raise ValueError(f'Unresolved camera-relative facing actor {target:#x} at {pc:#x}')
                commands.append(face(target))
            elif op==0x67 and self.code[pc+1] in (0xfd,0xfe):
                # 8009abfc -> 8009a958 resolves operand@1 with 8009cdb4 (fe/fd =
                # second/third party actors) and skips an empty slot (0xff).
                length=4;slot=str(0xff-self.code[pc+1]);angle=immediate(2)%8;following=self.node_name(pc+length,stack)
                self.nodes[key]=dict(transitions=[dict(automatic=True,when=dict(path=['party_actors',slot],value=actor),commands=[dict(type='actor.face',args=dict(actor=str(actor),angle=angle,relative_camera=False),**{'await':False})],to=following) for actor in range(self.actors)]+[dict(automatic=True,to=following)])
                queue.append((pc+length,stack));continue
            elif op in (0x67,0xaa):
                length = 4 if op==0x67 else 2
                target = self.code[pc+1] if op==0x67 else self.actor
                target = self.actor if target==0xfb else self.player_actor if target==0xff else target
                if target>=self.actors:raise ValueError(f'Unresolved facing actor {target:#x} at {pc:#x}')
                value = immediate(2) if op==0x67 else self.code[pc+1]
                command('actor.face',dict(actor=str(target),angle=(value+(4 if op==0xaa else 0))%8,relative_camera=op==0xaa))
            elif op==0xf8:
                length=4;mode=self.code[pc+1];mask=self.word(pc+2)
                if mode>7:raise ValueError(f'Invalid field flag bank at {pc:#x}')
                bank='flags0' if mode&2==0 else 'flags4'
                value=mask<<(16 if mode&1 else 0)
                effects.append(dict(op='math',path=['entities',str(self.actor),bank],operator='bit_and' if mode&4 else 'bit_or',value=~value if mode&4 else value,bits=32,signed=False))
                if bank=='flags0' and value==0x2000:command('actor.bounds',dict(actor=str(self.actor),shape='capsule' if mode&4 else 'box'))
                elif bank=='flags4' and value in (0x40,0x80,0xc0):
                    # 80084158 probes a flags4 0x80 entity's model (80083288)
                    # under each moving body: a body above its top or within 16
                    # units below it stands on that top (80084520 stores the
                    # entity at body +0x74 and its step in +0x40..48; 80084a40
                    # takes the top as the ground and drops +0x74 again unless
                    # the walkmesh lies 10 units below). 800828d0 then turns a
                    # controlled body about a supporter whose flags4 has 0xc0
                    # by that supporter's change of Y rotation (record +0x52),
                    # at the distance 800825ac measures while the body is not
                    # sliding. Bit 0x40 alone only arms that turn.
                    surface=dict(actor=str(self.actor))
                    if value&0x80:surface['enabled']=not bool(mode&4)
                    if value&0x40:surface['carry']=not bool(mode&4)
                    command('actor.collision_surface',surface)
                elif bank=='flags4' and value==0x40000:pass  # The live flag owns the original box-facing constraint.
                elif bank=='flags0' and value==0x100 and not mode&4:
                    # Every sprite and model initialiser sets this bit (800a07e0,
                    # 800a0da0, 800a141c, 800a15b0, 800a16c8) and nothing in the
                    # field overlay tests it; script flag tests read the live flag.
                    pass
                elif bank=='flags0' and value&~0x700==0 and value&0x600:
                    # Bits 0x100/0x200/0x400 are the body's movement classes:
                    # the walkmesh walk tests (flags0>>8)&7 against material
                    # bits 5..7 (8007c298, 8007c9d4) and (flags0>>9)&3 against
                    # the jump-blocking bits 3..4 (8007c9c0, 80081f5c). OP16
                    # gives a party body 0x400 (on foot) or 0x200 (Gear).
                    # 0x400 is also read by the contact-shadow pass (800764bc,
                    # one quad per model-kind record): the quad is 0.75 of the
                    # entity scale, and a quarter of that for a 0x400 body in a
                    # Gear-graphics field (800768ec, 800b2268). No converted
                    # field shows actor shadows yet. The 0x600 bits are read by
                    # the field snapshot restore (800a3e7c), which the kept
                    # scene has no use for. The body's class follows the live
                    # flag.
                    command('actor.physics',dict(actor=str(self.actor)),False,dict(movement_class=['entities',str(self.actor),'movement_class']))
                else:raise ValueError(f'Untranslated field flag behavior {bank}/{value:#x} at {pc:#x}')
            elif op in (0xcd,0xce):
                length=1
                effects.append(dict(op='math',path=['entities',str(self.actor),'flags0'],operator='bit_or' if op==0xcd else 'bit_and',value=0x800000 if op==0xcd else -0x800001,bits=32,signed=False))
            elif op==0xfe and ex==0x09:
                length=4
                enabled=immediate(2)!=0
                effects.append(dict(op='math',path=['entities',str(self.actor),'flags4'],operator='bit_or' if enabled else 'bit_and',value=0x800 if enabled else -0x801,bits=32,signed=False))
                command('actor.mecha_suppression',dict(actor=str(self.actor),suppressed=enabled))
            elif op==0xfe and ex in (0x30,0x31,0x32,0x33,0x34,0x35,0x36,0x37):
                # 8008e3e8/8008e414/8008e440/8008e46c pass the running entity's
                # flag halfword (+0/+2/+4/+6) to 8008e148: continue when it
                # shares a bit with word@2, else jump to word@4. fe 34..37 are
                # the same tests on the actor selected by byte@4 (jump at @5).
                selected_actor=ex>=0x34;length=7 if selected_actor else 6;jump=self.word(pc+length-2)
                actor=self.code[pc+4] if selected_actor else self.actor
                mask=self.word(pc+2)<<(16 if ex&1 else 0)
                bank='flags0' if ex&3<2 else 'flags4'
                if selected_actor and actor in (0xfd,0xfe):
                    # 8008e298 resolves fe/fd through 8009cdb4 to party slot
                    # 1/2's actor and tests its flags with no empty-slot
                    # guard; an unoccupied slot is left without a branch.
                    if bank=='flags4' and mask&0x4000:raise ValueError('A party follower surface-contact test needs its probe actor.')
                    selected=['party_actors',str(0xff-actor)];taken=self.node_name(pc+length,stack);skipped=self.node_name(jump,stack)
                    self.nodes[key]=dict(transitions=[dict(automatic=True,when={'all':[dict(path=selected,value=candidate),dict(path=['entities',str(candidate),bank],op='mask',value=mask)]},to=taken) for candidate in range(self.actors)]+[dict(automatic=True,when=dict(path=selected,value=candidate),to=skipped) for candidate in range(self.actors)])
                    queue.extend([(pc+length,stack),(jump,stack)]);continue
                if selected_actor:actor=self.actor if actor==0xfb else self.player_actor if actor==0xff else actor
                if actor>=self.actors:raise ValueError('Invalid field flag actor.')
                if bank=='flags4' and mask&0x4000:
                    wait_key=key+'.surface';check=key+'.surface_flags';selected=['entities',str(actor),'surface_contact'];flags_path=['entities',str(actor),'flags4']
                    self.nodes[key]=dict(transitions=[dict(automatic=True,commands=[dict(type='actor.surface_probe',args=dict(actor=str(actor),target=str(self.player_actor)),**{'await':True})],to=wait_key)])
                    self.nodes[wait_key]=dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',self.id]),effects=[dict(op='copy',path=selected,scope='facts',value_path=['intersects']),dict(op='math',path=flags_path,operator='bit_and',value=-0x4001,bits=32,signed=False)],to=check)])
                    self.nodes[check]=dict(transitions=[dict(automatic=True,when=dict(path=selected,value=True),effects=[dict(op='math',path=flags_path,operator='bit_or',value=0x4000,bits=32,signed=False)],to=check+'.branch'),dict(automatic=True,to=check+'.branch')])
                    self.nodes[check+'.branch']=dict(transitions=[dict(automatic=True,when=dict(path=flags_path,op='mask',value=mask),to=self.node_name(pc+length,stack)),dict(automatic=True,to=self.node_name(jump,stack))])
                    queue.extend([(pc+length,stack),(jump,stack)]);continue
                branches=[(pc+length,dict(path=['entities',str(actor),bank],op='mask',value=mask)),(jump,{})]
            elif op==0xfe and ex==0x99:
                # 8008848c stores operand^1 at 800b236c (cleared on field entry, 80070850). fe 55
                # (80093744) and the menu button (80078a98) pass it to the menu program as its
                # parameter byte 80059171: nonzero makes the main menu preselect File (801c6ab8).
                length=3
                set_value(['menu_mode'],self.code[pc+2]^1)
            elif op==0xfe and ex==0xaa:
                length=3;target=self.code[pc+2]
                target=self.actor if target==0xfb else self.player_actor if target==0xff else target
                if target>=self.actors:raise ValueError('Unresolved camera-follow actor.')
                command('camera.follow',dict(actor=str(target)))
            elif op==0xfe and ex in (0xa8,0xa9):
                length=8;component='target' if ex==0xa8 else 'eye'
                for offset,axis,scale in ((2,'x',64),(4,'z',64),(6,'y',-64)):
                    effects.append(dict(op='copy',path=variable(self.word(pc+offset)),value_path=['presentation','camera',component,'current',axis],scale=scale,rounding='floor',bits=16,signed=True))
            elif op==0xfe and ex==0x9b:
                # 8008ef5c stores the 800acdec duration in 800adb3c and mode 1
                # in 800adb38, as fe 9c / fe 9d store modes 2 / 3. 800a5924
                # serves mode 1 like mode 2 (800a5a7c) after first copying the
                # displayed frame (0,0,320,224) to the picture at (704,256)
                # (800a4748 -> 800a476c, MoveImage 8004495c): the frame is
                # drawn alone for four frames without updating the field
                # (800a5884), then the field fades in from black (80071e58)
                # while the frame, added on top, dims from 0x80 to 0 over N
                # frames (800a5600) - a dissolve from the frozen frame.
                length=4;ticks=self.word(pc+2)
                if not ticks&0x8000 or not ticks&0x7fff:raise ValueError(f'Field{self.field} {pc:#x}: unimplemented variable command operand')
                command('screen.picture',dict(mode='dissolve',ticks=ticks&0x7fff))
            elif op==0xf7:
                length=5
                set_value(['encounters','period'],immediate(1))
                set_value(['encounters','count'],min(32,immediate(3)))
                set_value(['encounters','reset_requested'],True)
                # OP_F7 calls the timer initializer synchronously. Let its owning
                # flow finish before a subsequent instruction can consume RNG.
                join_condition=dict(path=['encounters','reset_requested'],value=False)
            elif op==0x17:
                length = 18
                if self.code[pc+17]!=255:raise ValueError(f'Dynamic movement zone at {pc:#x}')
                points = [[struct.unpack_from('<h',self.code,pc+offset)[0]/64,struct.unpack_from('<h',self.code,pc+offset+2)[0]/64] for offset in (1,5,9,13)]
                command('actor.movement_zone',dict(actor=str(self.actor),polygon=points))
            elif op==0xe6:
                length = 9
                x,z,width,depth = struct.unpack_from('<4h',self.code,pc+1)
                command('camera.limits',dict(minimum=dict(x=x/64,z=(z-depth)/64),maximum=dict(x=(x+width)/64,z=z/64)))
            elif op == 0x18:
                length = 5
                command('actor.bounds',dict(actor=str(self.actor),**{name:self.code[pc+i]/32 for i,name in enumerate(['width','depth','height','radius'],1) if self.code[pc+i]}))
            elif op in (0x27,0x28,0x29):
                length = 2
                actor = self.code[pc+1]
                if actor in (0xfd,0xfe):
                    # Retail 0x8009cdb4 resolves fe/fd to the second and third
                    # party actors; an empty slot (0xff) skips the instruction.
                    following=self.node_name(pc+length,stack)
                    self.nodes[key]=dict(transitions=[dict(automatic=True,when=dict(path=['party_actors',str(0xff-actor)],value=target),effects=[dict(op='set',path=['entities',str(target),'enabled'],value=op==0x28)],**(dict(commands=[dict(type='actor.visible',args=dict(actor=str(target),visible=False),**{'await':False})]) if op==0x29 else {}),to=following) for target in range(self.actors)]+[dict(automatic=True,to=following)])
                    queue.append((pc+length,stack));continue
                actor = self.actor if actor == 0xfb else self.player_actor if actor == 0xff else actor
                if actor >= self.actors:raise ValueError(f'Unresolved actor at {pc:#x}')
                if op==0x29 and actor==self.actor and self.slot>0 and pc+2<len(self.code) and self.code[pc+2]==0x00:
                    # 8009dac4 (29) only sets the entity's disabled bit (+0 |= 1, +4 |= 0x100000, actor +58 |= 0x20)
                    # and advances pc: it sets neither yield flag (800b00c0, 800affec), so the interpreter loop
                    # 800a1ec8 runs the following 00 (800a1b70) in the same slice and releases this request slot
                    # (+90 |= 0x3c0000, +8f = ff) before the disabled entity is skipped. The flow's own-actor pause
                    # must not stop it between the two instructions (see the lifecycle in compile_disc_field).
                    set_value(['requests',f'{self.actor}.{self.slot}','releasing'],True)
                set_value(['entities',str(actor),'enabled'],op == 0x28)
                if op == 0x29:command('actor.visible',dict(actor=str(actor),visible=False))
                command('actor.stop',dict(actor=str(actor)))
            elif op==0xfe and ex==0x17 and (self.code[pc+2] in (0xfd,0xfe) or self.code[pc+3] in (0xfd,0xfe)):
                # 8009aa00 resolves both operands with 8009cdb4 (fe/fd = the
                # second/third party actors), skips the instruction when either
                # slot is empty (0xff) and turns the first toward the second.
                length=4;following=self.node_name(pc+length,stack)
                def candidates(operand):
                    if operand in (0xfd,0xfe):return [(dict(path=['party_actors',str(0xff-operand)],value=target),target) for target in range(self.actors)]
                    resolved=self.actor if operand==0xfb else self.player_actor if operand==0xff else operand
                    if resolved>=self.actors:raise ValueError(f'Unresolved facing actor at {pc:#x}')
                    return [(None,resolved)]
                transitions=[]
                for first_when,first in candidates(self.code[pc+2]):
                    for second_when,second in candidates(self.code[pc+3]):
                        conditions=[when for when in (first_when,second_when) if when]
                        transitions.append(dict(automatic=True,when=conditions[0] if len(conditions)==1 else {'all':conditions},commands=[dict(type='actor.face_actor',args=dict(actor=str(first),target=str(second)),**{'await':False})],to=following))
                self.nodes[key]=dict(transitions=transitions+[dict(automatic=True,to=following)])
                queue.append((pc+length,stack));continue
            elif op == 0x6f or (op==0xfe and ex==0x17):
                length = 2 if op==0x6f else 4
                actor = self.actor
                if op!=0x6f:
                    actor = self.code[pc+2]
                    actor = self.actor if actor==0xfb else self.player_actor if actor==0xff else actor
                target = self.code[pc+1 if op==0x6f else pc+3]
                target = self.actor if target==0xfb else self.player_actor if target==0xff else target
                command('actor.face_actor',dict(actor=str(actor),target=str(target)))
            elif op in (0x4e,0x4f,0x50,0x51):
                # US80098274/800977a4: relative coordinates from the invocation origin,
                # with the same bounded walk as the absolute movement command.
                length={0x4e:6,0x4f:8,0x50:8,0x51:10}[op];flags=self.code[pc+5];destination=['entities',str(self.actor),'destination'];temporary=['entities',str(self.actor),'query_coordinate']
                for axis,offset,mask in [('x',1,0x80),('z',3,0x40)]+([('y',6,0x20)] if op in (0x50,0x51) else []):
                    effects.append(dict(op='copy',path=temporary,value_path=['entities',str(self.actor),'position',axis],scale=64,rounding='floor',bits=32,signed=True))
                    effect=dict(op='math',path=temporary,operator='add',bits=32,signed=True)
                    if flags&mask:effect['value']=struct.unpack_from('<h',self.code,pc+offset)[0]*(-1 if axis=='y' else 1)
                    else:
                        effect['value_path']=variable(self.word(pc+offset))
                        if axis=='y':effect['operator']='sub'
                    effects.extend([effect,dict(op='copy',path=destination+[axis],value_path=temporary,scale=1/64)])
                command('actor.move',dict(actor=str(self.actor),follow_surface=op in (0x4e,0x4f),**(dict(has_height=True) if op in (0x50,0x51) else {}),**(dict(max_ticks=immediate(6 if op==0x4f else 8)) if op in (0x4f,0x51) else {})),True,bindings=dict(destination=destination))
            elif op==0xca:
                # 8009a824: var[word@1] = ratan2(op@3, op@5) via 8004b32c; flag
                # bits 0x40/0x20 of byte@7 select signed immediates.
                length=8;flags=self.code[pc+7];angle=dict(op='angle',path=variable(self.word(pc+1)),table_path=['angle_table'])
                for name,offset,mask in (('y',3,0x40),('x',5,0x20)):
                    if flags&mask:angle[name]=struct.unpack_from('<h',self.code,pc+offset)[0]
                    else:angle[name+'_path']=variable(self.word(pc+offset))
                effects.append(angle)
            elif op==0x49:
                # 80093d48: var[word@3] = halfword at script byte word@1 +
                # index@5 (immediate or variable), signed when byte@7 is set.
                length=8;base=self.word(pc+1);index=self.word(pc+5);signed=self.code[pc+7]!=0
                if index&0x8000:
                    offset=base+(index&0x7fff)
                    if offset+2>len(self.code):raise ValueError(f'Field{self.field} {pc:#x}: script table read outside its code')
                    set_value(variable(self.word(pc+3)),struct.unpack_from('<h' if signed else '<H',self.code,offset)[0])
                else:
                    if base+2>len(self.code):raise ValueError(f'Field{self.field} {pc:#x}: script table outside its code')
                    effects.append(dict(op='copy',path=variable(self.word(pc+3)),value_path=['script_tables',f'{base:x}'],index_path=variable(index),bits=16,signed=signed))
            elif op in (0x4a,0x4b,0x4c,0x4d):
                length = {0x4a:6,0x4b:8,0x4c:8,0x4d:10}[op]
                flags = self.code[pc+5]
                destination = ['entities',str(self.actor),'destination']
                for axis,offset,mask in [('x',1,0x80),('z',3,0x40)]+([('y',6,0x20)] if op in (0x4c,0x4d) else []):
                    if flags & mask:set_value(destination+[axis],struct.unpack_from('<h',self.code,pc+offset)[0]*(-1 if axis=='y' else 1)/64)
                    else:effects.append(dict(op='copy',path=destination+[axis],value_path=variable(self.word(pc+offset)),scale=(-1 if axis=='y' else 1)/64))
                commands.append(dict(type='actor.move',args=dict(actor=str(self.actor),follow_surface=op not in (0x4c,0x4d),has_height=op in (0x4c,0x4d)),args_from=dict(destination=destination),**{'await':True}))
                if op in (0x4b,0x4d):commands[-1]['args']['max_ticks'] = immediate(6 if op==0x4b else 8)
                wait = True
            elif op in (0x14,0x15):
                length = 1
                # Retail 80093c48 clears fieldRandomBattleVar (enabled);
                # 80093c6c sets -1. Noah's name for OP14 is misleading.
                set_value(['encounters_enabled'],op == 0x14)
            elif op == 0xb5:
                length = 5
                # OP_B5Sub uses the same +4 eye/target basis as OP_A0.
                command('camera.orbit',dict(sector=(immediate(1)+4)%8,ticks=immediate(3)),True)
            elif op==0xb6:
                length=5
                args={};bindings={}
                for name,offset in (('value',1),('ticks',3)):
                    operand=self.word(pc+offset)
                    if operand&0x8000:args[name]=(operand&0x7fff)/112 if name=='value' else operand&0x7fff
                    elif name=='ticks':bindings[name]=variable(operand)
                    else:
                        path=['entities',str(self.actor),'query_color','r']
                        effects.append(dict(op='copy',path=path,value_path=variable(operand),scale=1/112));bindings[name]=path
                command('camera.projection',args,bindings=bindings or None)
            elif op==0x70:
                length=2;slot=self.code[pc+1]
                if slot>=3:raise ValueError('Invalid party-facing slot.')
                command('party.face',dict(actor=str(self.actor),slot=slot,away=True))
            elif op==0xfe and ex==0x69 and not self.word(pc+4)&0x8000:
                # 8008a6e0 with a variable selector: 8008cf3c maps fd/fe/ff to
                # the party slots' characters and fc (or an empty slot's 0xff)
                # to none, which stores 0; otherwise var[word@2] = record
                # +77 + +78 (base weight + extra weight).
                length=6;selected=variable(self.word(pc+4));destination=variable(self.word(pc+2));following=self.node_name(pc+length,stack)
                def weigh(character):
                    return [dict(op='copy',path=destination,value_path=['character_stats',str(character),'weight_base']),dict(op='math',path=destination,operator='add',value_path=['character_stats',str(character),'weight_extra'],bits=16,signed=False)]
                dispatch=[dict(automatic=True,when=dict(path=selected,value=character),effects=weigh(character),to=following) for character in range(11)]
                for slot in range(3):
                    dispatch.extend(dict(automatic=True,when={'all':[dict(path=selected,value=0xfd+slot),dict(path=['party',str(slot)],value=character)]},effects=weigh(character),to=following) for character in range(11))
                dispatch.extend(dict(automatic=True,when=dict(path=selected,value=none),effects=[dict(op='set',path=destination,value=0)],to=following) for none in (0xfc,0xfd,0xfe,0xff))
                dispatch.append(dict(automatic=True,effects=[dict(op='require',path=selected,minimum=0,maximum=10,message='A weight query selects no character record.')],end='invalid_weight_character'))
                self.nodes[key]=dict(transitions=dispatch)
                queue.append((pc+length,stack));continue
            elif op==0xfe and ex in (0x69,0x6b):
                length=6;character=immediate(4)
                if character in (0xfd,0xfe,0xff):
                    index=character-0xfd
                    character=self.party[index] if self.party and index<len(self.party) else 255
                if character not in (*range(11),255):raise ValueError('Invalid weight character.')
                if ex==0x69:
                    path=variable(self.word(pc+2))
                    if character==255:set_value(path,0)
                    else:effects.extend([dict(op='copy',path=path,value_path=['character_stats',str(character),'weight_base']),dict(op='math',path=path,operator='add',value_path=['character_stats',str(character),'weight_extra'],bits=16,signed=False)])
                elif character!=255:
                    path=['character_stats',str(character),'weight_extra'];operand=self.word(pc+2)
                    effects.append(dict(op='set',path=path,value=operand&0x7fff) if operand&0x8000 else dict(op='copy',path=path,value_path=variable(operand)))
                    effects.append(dict(op='math',path=path,operator='sub',value_path=['character_stats',str(character),'weight_base'],bits=32,signed=True))
                    target=self.node_name(pc+length,stack);clamp=key+'.weight'
                    self.nodes[key]=dict(transitions=[dict(automatic=True,effects=effects,to=clamp)])
                    self.nodes[clamp]=dict(transitions=[dict(automatic=True,when=dict(path=path,op='lt',value=0),effects=[dict(op='set',path=path,value=0)],to=target),dict(automatic=True,effects=[dict(op='math',path=path,operator='bit_and',value=255,bits=32,signed=False)],to=target)])
                    queue.append((pc+length,stack));continue
            elif op==0xfe and ex==0x23:
                length=21;flags=self.code[pc+14]
                for slot in range(3):
                    args=dict(slot=slot,coordinate_scale=1/64);bindings={}
                    for axis,offset,mask in [('x',2+slot*4,0x80>>(slot*2)),('z',4+slot*4,0x40>>(slot*2))]:
                        if flags&mask:args[axis]=struct.unpack_from('<h',self.code,pc+offset)[0]
                        else:bindings[axis]=variable(self.word(pc+offset))
                    operand=self.word(pc+15+slot*2)
                    if operand&0x8000:args['angle']=operand&0x7fff
                    else:bindings['angle']=variable(operand)
                    command('party.move',args,True,bindings or None)
                # 8009b5f8: the completed formation clears fe b5's request.
                completion_mutations.append(dict(op='set',path=['party_move_instant'],value=0))
            elif op==0xfe and ex==0x24:
                length=2
                for slot in (1,2):command('party.move',dict(slot=slot,gather=True),True)
                # 8009b2e8: the completed gathering clears fe b5's request.
                completion_mutations.append(dict(op='set',path=['party_move_instant'],value=0))
            elif op == 0xfe and ex == 0x07:
                length = 3
                effects.append(dict(op='math',path=['entities',str(self.actor),'flags4'],operator='bit_or' if self.code[pc+2] else 'bit_and',value=0x400 if self.code[pc+2] else -0x401,bits=32,signed=False))
            elif op==0xfe and ex==0xb1:
                # US80087fd4 builds the 109 original observer HUD tiles.
                length=2
                command('screen.overlay',dict(key='observer',visible=True))
            elif op==0xfe and ex==0x8d:
                # US8008f394 preserves selected sound pairs on field retirement.
                length=4;operand=self.word(pc+2)
                if operand&0x8000:set_value(['audio_keep_mask'],operand&0x7fff)
                else:effects.append(dict(op='copy',path=['audio_keep_mask'],value_path=variable(operand)))
            elif op==0xfe and ex==0x1d:
                # US800984ec / renderObjects: nonscript model translation.
                # The source stores (x,z,y); rendering negates the vertical axis.
                # Byte@8 bits 0x80/0x40/0x20 select signed immediates (8009cf78,
                # 8009cfbc, 8009d000); a clear bit reads the variable instead. The
                # halfwords at 800b21ae/b0/b2 are added to the accumulated
                # translation every frame (800749e4..80074a44).
                length=9;flags=self.code[pc+8]
                x,z,y=struct.unpack_from('<3h',self.code,pc+2)
                if flags&0xe0==0xe0:
                    for model in self.static_models:command('actor.motion',dict(actor=str(model),velocity=[x*30/64,-y*30/64,z*30/64]))
                elif self.static_models:
                    # Narrow each variable to the stored signed halfword (negating
                    # the vertical one) and let the motion scale the whole vector.
                    args={};bound={}
                    for name,offset,mask,scratch,sign in (('velocity_x',2,0x80,'query_coordinate',1),('velocity_z',4,0x40,'query_target_coordinate',1),('velocity_y',6,0x20,'query_value',-1)):
                        if flags&mask:args[name]=sign*struct.unpack_from('<h',self.code,pc+offset)[0]
                        else:
                            path=['entities',str(self.actor),scratch];bound[name]=path
                            effects.append(dict(op='copy',path=path,value_path=variable(self.word(pc+offset)),bits=16,signed=True,**(dict(scale=-1) if sign<0 else {})))
                    for model in self.static_models:command('actor.motion',dict(actor=str(model),velocity_scale=30/64,**args),bindings=bound)
            elif op == 0xfe and ex == 0x66:
                length = 10
                args=dict(asset=immediate(2),channel=immediate(8));bindings={}
                for name,offset,scale,bias,component in (('pan',4,1/64,-1,'r'),('volume',6,1/127,0,'g')):
                    operand=self.word(pc+offset)
                    if operand&0x8000:args[name]=(operand&0x7fff)*scale+bias
                    else:
                        path=['entities',str(self.actor),'query_color',component]
                        effects.append(dict(op='copy',path=path,value_path=variable(operand),scale=scale,offset=bias));bindings[name]=path
                command('sound.play',args,bindings=bindings or None)
            elif op in (0x24,0x25):
                length=2;operand=self.code[pc+1]
                if operand in (0xfd,0xfe,0xff):
                    following=self.node_name(pc+length,stack)
                    self.nodes[key]=dict(transitions=[dict(automatic=True,when=dict(path=['party_actors',str(0xff-operand)],value=target),commands=[dict(type='actor.visible',args=dict(actor=str(target),visible=op==0x24),**{'await':False})],to=following) for target in range(self.actors)]+[dict(automatic=True,to=following)])
                    queue.append((pc+length,stack));continue
                command('actor.visible',dict(actor=str(self.actor if operand==0xfb else operand),visible=op==0x24))
            elif op in (0x5d,):
                length = 2
                value = self.code[pc+1]
                command('actor.animation_release' if value==255 else 'actor.animation',dict(actor=str(self.actor),animation=value))
            elif op == 0xfe and ex == 0x45:
                length = 3
                value = self.code[pc+2]
                command('actor.animation_release' if value==255 else 'actor.animation',dict(actor=str(self.actor),animation=value))
            elif op in (0x6b,0x6c):
                length = 3
                command('actor.turn',dict(actor=str(self.actor),radians=immediate(1)*3.141592653589793/4*(1 if op==0x6b else -1)))
            elif op == 0xa2:
                length = 2
                command('camera.wait',dict(components=[name for bit,name in [(1,'scale'),(8,'pitch'),(16,'focal')] if self.code[pc+1]&bit]),True)
            elif op==0xdf:
                length=6;dest=self.word(pc+1);output=variable(dest)
                effect=dict(op='math',path=output,operator='div',bits=16,signed=not bool(self.source[dest//16]&(1<<((dest//2)%8))))
                if self.code[pc+5]&0x40:
                    effect['value']=struct.unpack_from('<h',self.code,pc+3)[0] or 1
                    effects.append(effect)
                else:
                    divisor=variable(self.word(pc+3));effect['value_path']=divisor
                    self.nodes[key]=dict(transitions=[dict(automatic=True,when=dict(path=divisor,value=0),to=self.node_name(pc+length,stack)),dict(automatic=True,effects=[effect],to=self.node_name(pc+length,stack))])
                    queue.append((pc+length,stack));continue
            elif op in (0x38,0x39,0x3a,0x3b,0x3f,0x40,0x41,0x42,0xde):
                length = 5 if op in (0x41,0x42) else 6
                dest = self.word(pc+1)
                effect = dict(op='math',path=variable(dest),operator={0x38:'add',0x39:'sub',0x3a:'set_bit',0x3b:'clear_bit',0x3f:'bit_or',0x40:'bit_xor',0x41:'shift_left',0x42:'shift_right',0xde:'mul'}[op],bits=16,signed=not bool(self.source[dest//16] & (1<<((dest//2)%8))))
                if op in (0x41,0x42) and self.word(pc+3)&0x8000:effect['value']=immediate(3)
                elif op not in (0x41,0x42) and self.code[pc+5]&0x40:effect['value']=struct.unpack_from('<h',self.code,pc+3)[0]
                else:effect['value_path']=variable(self.word(pc+3))
                effects.append(effect)
            elif op == 0x3d:
                length = 3
                effects.append(dict(op='add',path=variable(self.word(pc+1)),value=-1))
            elif op in (0x43,0xa8):
                length = 3 if op==0x43 else 5
                if op==0xa8 and not self.word(pc+3)&0x8000:
                    # 8009d1f0: var[word@1] = (rand() * (limit+1)) >> 15, with
                    # the limit@3 read through 800acdec after the draw.
                    draw,span=['entities',str(self.actor),'query_coordinate'],['entities',str(self.actor),'query_target_coordinate']
                    effects.extend([
                        dict(op='random',path=draw,maximum=32767,seed_path=['random_seed']),
                        dict(op='copy',path=span,value_path=variable(self.word(pc+3)),offset=1),
                        dict(op='math',path=draw,operator='mul',value_path=span,bits=32,signed=True),
                        dict(op='math',path=draw,operator='shift_right',value=15,bits=32,signed=True),
                        dict(op='copy',path=variable(self.word(pc+1)),value_path=draw),
                    ])
                else:effects.append(dict(op='random',path=variable(self.word(pc+1)),maximum=32767 if op==0x43 else immediate(3),seed_path=['random_seed']))
            elif op == 0x74:
                # 8008f668 reads the sound through 800acdec, so the operand may be a
                # variable. The table of sounds it can select is proven and filled by
                # bind_variable_sounds once every script of the field is compiled.
                length = 3;operand=self.word(pc+1)
                if operand&0x8000:command('sound.play',dict(asset=operand&0x7fff,volume=1.0,pan=0.0,channel=3))
                else:commands.append(dict(type='sound.play',args=dict(assets={},volume=1.0,pan=0.0,channel=3),args_from=dict(asset=variable(operand)),**{'await':False}))
            elif op==0xfe and ex==0x10:
                length=6
                command('music.tempo',dict(scale=(immediate(2) or 256)/256,ticks=math.ceil(immediate(4)/8)))
            elif op == 0xfe and ex == 0x63:
                # US 8008f4a0 -> 8003a55c: update the selected sound pair's
                # m74_pan (value << 8), never its volume or playback position.
                length=6
                operand=self.word(pc+2)
                if operand&0x8000:command('sound.pan',dict(channel=immediate(4),pan=((operand&0x7fff)-64)/64))
                else:
                    pan=['entities',str(self.actor),'query_color','r']
                    effects.append(dict(op='copy',path=pan,value_path=variable(operand),scale=1/64,offset=-1))
                    command('sound.pan',dict(channel=immediate(4)),bindings=dict(pan=pan))
            elif op == 0xfe and ex in (0x13,0x14,0x65):
                length = 6
                if ex!=0x65 and not self.word(pc+4)&0x8000:
                    # 8008cd48/8008cdd4 read the emitter volume through 800acdec.
                    volume=['entities',str(self.actor),'query_color','g']
                    effects.append(dict(op='copy',path=volume,value_path=variable(self.word(pc+4)),scale=1/127))
                    command('sound.play',dict(asset=immediate(2),pan=0.0,channel=0,actor=str(self.actor)),bindings=dict(volume=volume))
                else:command('sound.play',dict(asset=immediate(2),volume=immediate(4)/127 if ex!=0x65 else 1.0,pan=0.0,channel=immediate(4) if ex==0x65 else 0,actor=str(self.actor)))
            elif op == 0xfe and ex in (0x47,0x5b):
                length = 4
                command('actor.turn_rate',dict(actor=str(self.actor),radians_per_tick=immediate(2)*math.tau/4096))
            elif op in (0xb7,0xb8):
                length = 1
                command('camera.height_check',dict(enabled=op==0xb8))
            elif op==0xdb:
                length = 5
                # 80091f84 reads the channel@1 and the strength@3 through 800acdec.
                args = dict(actor=str(self.actor));bindings={}
                if self.word(pc+1)&0x8000:args['index']=immediate(1)
                else:bindings['index']=variable(self.word(pc+1))
                if self.word(pc+3)&0x8000:args['value'] = min(4095,immediate(3))/4096
                else:
                    operand = variable(self.word(pc+3)); operand[0] = 'unsigned_vars'
                    args.update(divisor=4096,maximum=4095);bindings['value']=operand
                command('actor.deformation',args,bindings=bindings)
            elif op==0x2e:
                length = 3
                command('actor.heading',dict(actor=str(self.actor)),True)
                completion_mutations.append(dict(op='copy',path=variable(self.word(pc+1)),scope='facts',value_path=['sector']))
            elif op in (0xc9,0xcb,0x0a,0xcc):
                length = 4
                index = self.code[pc+1]
                if index>=len(self.triggers):raise ValueError(f'Missing trigger {index} at {pc:#x}')
                points = self.triggers[index]
                condition = dict(path=['entities',str(self.player_actor),'position'],op='inside_polygon',value=[[p[0],p[2]] for p in points])
                if op in (0xcb,0xcc):condition['plane_height']=points[0][1]
                if op in (0x0a,0xcc):
                    if len(stack)>=8:raise ValueError(f'Trigger call depth exceeded at {pc:#x}')
                    called = stack+(pc+4,)
                    target = self.word(pc+2)
                    self.nodes[key] = dict(transitions=[dict(automatic=True,when=condition,to=self.node_name(target,called)),dict(automatic=True,to=self.node_name(pc+4,stack))])
                    queue.extend([(target,called),(pc+4,stack)])
                    continue
                branches = [(pc+4,condition),(self.word(pc+2),{})]
            elif op in (0x0c, 0xa7):
                length = 1
                command('actor.update', dict(actor=str(self.actor), continuous=op == 0x0c))
                if op == 0x0c:terminal = True
            elif op == 0x19:
                length = 6
                flags = self.code[pc + 5]
                for axis, offset, mask in [('x', 1, 0x80), ('z', 3, 0x40)]:
                    path = ['entities', str(self.actor), 'position', axis]
                    if flags & mask:
                        set_value(path, struct.unpack_from('<h', self.code, pc + offset)[0] / 64)
                    else:
                        effects.append(dict(op='copy', path=path, value_path=variable(self.word(pc + offset)), scale=1 / 64))
                commands.append(dict(type='actor.position', args=dict(actor=str(self.actor)), args_from=dict(position=['entities', str(self.actor), 'position'])))
                # setCurrentActor2DPosition also finds the active walkmesh
                # triangle and resets Y to its height, even for NPCs whose
                # subsequent movement ignores walkmesh boundaries. 8009e574 searches
                # each layer with 8007b1c4 (first triangle by index, no material
                # test; height 0 off the mesh): source_search.
                command('actor.ground',dict(actor=str(self.actor),source_search=True))
            elif op in (0x22, 0x23):
                length = 1
                command('actor.visible', dict(actor=str(self.actor), visible=op == 0x22))
            elif op == 0x69:
                length = 3
                operand=self.word(pc+1)
                if operand&0x8000:command('actor.face',dict(actor=str(self.actor),angle=(operand&0x7fff)%8))
                else:command('actor.face',dict(actor=str(self.actor)),bindings=dict(angle=variable(operand)))
            elif op == 0x2c:
                length = 2
                value = self.code[pc+1]
                command('actor.animation_release' if value==255 else 'actor.animation',dict(actor=str(self.actor),animation=value))
            elif op == 0x5e:
                length = 1
                command('actor.animation_wait',dict(actor=str(self.actor)),True)
            elif op == 0x46:
                length = 1
                command('actor.interaction_offset',dict(actor=str(self.actor),distance=36/64,direction=[1,0,0]))
            elif op in (0xc4,0xc5):
                length = 2
                command('actor.door',dict(actor=str(self.actor),open=op==0xc4,radians=(1 if self.code[pc+1] else -1)*960*6.283185307179586/4096,ticks=30),True)
            elif op == 0xd6:
                length = 3
                command('dialogue.transition',dict(ticks={0:8,1:6,2:4}.get(immediate(1),8)))
            elif op == 0x1a:
                length = 2
                command('actor.walkmesh',dict(actor=str(self.actor),layer=self.code[pc+1]))
            elif op==0xfe and ex in (0x5f,0x9a):
                # 8008f1c8 (fe 5f, running entity) and 8008f0b4 (fe 9a, actor
                # byte@3) read one r,g,b triple (three 800acdec operands) and
                # store it by byte@2: bit 0 into +fc..fe, the sprite colour
                # 80076214 applies on every ordinary draw (0x80 is neutral),
                # bit 1 into +ff..101, the second colour (both start at 0x80,
                # 80080bb8..80080bcc). The second colour draws the lower part of
                # a clipped sprite (+134 bit 0x40, 800762d8 -> 8001e368; the
                # sprite.clip side 2) and subgroup 3 of the two-layer drawing of
                # special animations 0x20/0x21 (80076118, installed as layered
                # animations, character_assets.SPECIAL_ANIMATION_LAYERS); the
                # first colour also draws the upper clip part and subgroup 4.
                # sprite.style red/green/blue is the first colour, second_* the
                # second; mode 0 stores nothing.
                first=4 if ex==0x9a else 3;length=first+6;mode=self.code[pc+2];target=self.code[pc+3] if ex==0x9a else self.actor
                if mode&~3:raise ValueError('Unknown actor colour bank selector.')
                # 8009cdb4(2): ff, fe and fd name the actors of party slots 0-2 ([8005a444..a44c]),
                # fb the running entity; an empty slot (ff) leaves the colours unchanged (8008f0cc).
                slot=['party_actors',str(0xff-target)] if target in (0xfd,0xfe) else None
                target=self.actor if target==0xfb else self.player_actor if target==0xff else target
                args=dict(actor=str(target));bindings={}
                for channel,offset in (('red',first),('green',first+2),('blue',first+4)):
                    operand=self.word(pc+offset);names=[name for name,bit in ((channel,1),('second_'+channel,2)) if mode&bit]
                    if operand&0x8000:
                        for name in names:args[name]=(operand&255)/128
                    elif names:
                        path=['entities',str(self.actor),'query_color',channel[0]]
                        effects.append(dict(op='copy',path=['entities',str(self.actor),'query_coordinate'],value_path=variable(operand),bits=8,signed=False))
                        effects.append(dict(op='copy',path=path,value_path=['entities',str(self.actor),'query_coordinate'],scale=1/128))
                        for name in names:bindings[name]=path
                if mode==0:pass
                elif slot is not None:
                    following=self.node_name(pc+length,stack)
                    styled=lambda actor:dict(type='sprite.style',args=dict(args,actor=str(actor)),**({'args_from':bindings} if bindings else {}),**{'await':False})
                    self.nodes[key]=dict(transitions=[dict(automatic=True,when=dict(path=slot,value=actor),effects=list(effects),commands=[styled(actor)],to=following) for actor in range(self.actors)]+[dict(automatic=True,effects=list(effects),to=following)])
                    queue.append((pc+length,stack));continue
                else:command('sprite.style',args,bindings=bindings or None)
            elif op == 0xfe and ex == 0x03:
                # 8008d0f4 stores one 4.12 value as all three model-matrix scale
                # axes (+f4/f6/f8) and rebuilds the matrix (80072254).
                length = 4;operand=self.word(pc+2)
                if operand&0x8000:command('actor.scale',dict(actor=str(self.actor),value=(operand&0x7fff)/4096))
                else:
                    path=['entities',str(self.actor),'query_value']
                    effects.append(dict(op='copy',path=path,value_path=variable(operand),scale=1/4096))
                    command('actor.scale',dict(actor=str(self.actor)),bindings=dict(value=path))
            elif op == 0xfe and ex == 0x08:
                # 8008d180: the same matrix rebuild with independent x/y/z 4.12
                # scales at @2/@4/@6 (literal operands carry bit 15).
                length = 8;axes=[];bound={}
                for name,offset,component in (('x',2,'r'),('y',4,'g'),('z',6,'b')):
                    operand=self.word(pc+offset)
                    if operand&0x8000:axes.append((operand&0x7fff)/4096)
                    else:
                        path=['entities',str(self.actor),'query_color',component];axes.append(1.0)
                        effects.append(dict(op='copy',path=path,value_path=variable(operand),scale=1/4096));bound['scale_'+name]=path
                command('actor.scale',dict(actor=str(self.actor),axes=axes),bindings=bound or None)
            elif op == 0xfe and ex == 0x53:
                # 80093ac8 also clears 800b21d0 (menu disabled) and 800b21d1
                # (compass hidden), the two bytes fe 4f..52 write one at a time.
                length = 2
                set_value(['encounters_enabled'],True)
                set_value(['menu_disabled'],False)
                command('control.enabled',dict(enabled=True))
                command('compass.visible',dict(enabled=True))
            elif op == 0xfe and ex == 0x4a:
                length = 4
                command('actor.special_animation',dict(actor=str(self.actor),asset=immediate(2)))
            elif op == 0xfe and ex == 0x4b:
                length = 2
                # Native animation assets are synchronously bound by the command above.
            elif op==0xfe and ex==0x46:
                length=3;enabled=self.code[pc+2]==0
                effects.append(dict(op='math',path=['entities',str(self.actor),'flags4'],operator='bit_or' if enabled else 'bit_and',value=0x20000 if enabled else 0xfffdffff,bits=32,signed=False))
                command('rig.heading',dict(actor=str(self.actor),anchor='Gear',offset=math.pi,enabled=enabled))
            elif op == 0xe5:
                length = 17
                fog=dict(color=[immediate(i)/255 for i in (7,9,11)],distance_scale=1/64,minimum_span=100/64);bindings={}
                for name,offset in (('near',13),('far',15)):
                    value=self.word(pc+offset)
                    if value&0x8000:fog[name]=value&0x7fff
                    else:bindings[name]=variable(value)
                command('environment.fog',fog,bindings=bindings)
                command('environment.ambient',dict(color=[immediate(i)/255 for i in (1,3,5)],color_space='linear'))
            elif op==0xfe and ex==0x98:
                # 800884cc sets the radius 80086078 uses to attenuate positional sounds.
                length=4;operand=self.word(pc+2)
                if operand&0x8000:set_value(['presentation','sound_radius'],operand&0x7fff)
                else:effects.append(dict(op='copy',path=['presentation','sound_radius'],value_path=variable(operand)))
            elif op==0xfe and ex==0x8a:
                # 80089f18 selects the positional-sound listener used by
                # 80086908: 0 player actor, 1 camera eye, 2 camera target.
                length=4;operand=self.word(pc+2)
                if operand&0x8000:set_value(['presentation','sound_listener'],operand&0x7fff)
                else:effects.append(dict(op='copy',path=['presentation','sound_listener'],value_path=variable(operand)))
            elif op==0xfe and ex in (0xba,0xbc):
                # 80087c34 stores the saved Yggdrasil position x, y, z and heading at
                # [8005a39c]+182c..1832; 80087d80 stores the travel flags at +1834
                # (low 13 bits Yggdrasil type, 0x2000 arrive at the saved position,
                # 0x4000 party aboard). The world-map program reads and writes the
                # same cells: 8008dff4/8008e034 (position), 80073300 and 80073448
                # (flags), 80075248 (encounter period).
                count=4 if ex==0xba else 1;flags=self.code[pc+2+2*count];length=3+2*count
                for index in range(count):
                    register=list(WORLD_MAP_STATE[0x182c+2*index if ex==0xba else 0x1834]);operand=self.word(pc+2+2*index)
                    if flags&(0x80>>index):set_value(register,operand)
                    else:effects.append(dict(op='copy',path=register,value_path=variable(operand),bits=16,signed=False))
            elif op==0xfe and ex==0xc7:
                # 800882b8 reads the selected character's Gear byte (kernel
                # character record +0xa0) through 8008cf3c; selector 0xfc is none.
                length=6;selector=self.word(pc+2);destination=self.word(pc+4)
                if not selector&0x8000:raise ValueError(f'Field{self.field} {pc:#x}: unimplemented variable command operand')
                selector&=0x7fff
                if selector in (0xfd,0xfe,0xff) or selector!=0xfc and selector>10:raise ValueError(f'Field{self.field} {pc:#x}: unsupported Gear query character {selector:#x}')
                # Bit 15 addresses 800c3a68+word, outside the 2 KiB word bank;
                # retail has no reader for that write.
                if not destination&0x8000:
                    if selector==0xfc:set_value(variable(destination),0xff)
                    else:effects.extend([dict(op='copy',path=variable(destination),value_path=['assigned_gears',str(selector)]),dict(op='math',path=variable(destination),operator='bit_and',value=0xff,bits=16,signed=False)])
            elif op==0xfe and ex==0xde:
                # 80087148 ORs operand@4 into the halfword at
                # [8005a39c]+0x16da+0x20*operand@2: that character's Gear
                # command flags, which the battle command menu reads.
                length=6;character=immediate(2);operand=self.word(pc+4)
                if character>10:raise ValueError(f'Field{self.field} {pc:#x}: Gear command flags outside the character records')
                effects.append(dict(op='math',path=['character_stats',str(character),'gear_command_flags'],operator='bit_or',bits=16,signed=False,**(dict(value=operand&0x7fff) if operand&0x8000 else dict(value_path=variable(operand)))))
            elif op==0xfe and ex in (0xb9,0xbb):
                # 80087b5c/80087d30 load the saved Yggdrasil position and heading
                # ([8005a39c]+182c..1832) or the travel flags (+1834) into variables.
                count=4 if ex==0xb9 else 1;length=2+2*count
                for index in range(count):
                    effects.append(dict(op='copy',path=variable(self.word(pc+2+2*index)),value_path=list(WORLD_MAP_STATE[0x182c+2*index if ex==0xb9 else 0x1834])))
            elif op == 0xfe and ex == 0x0c:
                length = 14
                # These six globals have no read references in the retail field
                # overlay. Preserve their state without inventing a visual effect.
                set_value(['presentation','shared_geometry'],list(struct.unpack_from('<6h',self.code,pc+2)))
            elif op==0xfe and ex==0x88:
                length=19
                if self.code[pc+18]!=0xff:raise ValueError('Dynamic distance-light profile needs bound operands.')
                row=self.word(pc+2)
                if row>2:raise ValueError('Invalid distance-light row.')
                first=struct.unpack_from('<3h',self.code,pc+4);last=struct.unpack_from('<3h',self.code,pc+10)
                command('lighting.distance',dict(id=str(row),start_color=[(a-b)/4096 for a,b in zip(first,last)],end_color=[0,0,0],distance=self.word(pc+16)/64,quantum=1/64,color_space='linear'))
            elif op==0xfe and ex==0x89:
                length=12
                if self.code[pc+10]!=0xf0:raise ValueError('Dynamic distance-light anchor needs bound operands.')
                row=self.word(pc+2);actor=self.code[pc+11]
                if row>2 or actor!=255 and actor>=self.actors:raise ValueError('Invalid distance-light anchor.')
                x,z,y=struct.unpack_from('<3h',self.code,pc+4)
                command('lighting.distance',dict(id=str(row),origin=[x/64,-y/64,z/64],actor='' if actor==255 else str(actor),enabled=actor!=255,color_space='linear'))
            elif op == 0xfe and ex in (0x3d,0x3e):
                length = 11
                flags = self.code[pc+10]
                if not flags&0x80:raise ValueError(f'Dynamic light matrix row at {pc:#x}')
                row = self.word(pc+2)
                # 8008aec8 (fe 3d) stores x,y,z at 800b221c+row*6, the rows of
                # the light matrix; 8008afd8 (fe 3e) stores r,g,b at
                # 800b223c+row*2, +6 and +12, column `row` of the colour
                # matrix that follows it (MATRIX: nine words, a pad word and
                # three long translations the GTE never loads for either).
                # Neither checks the row. Row 3 of fe 3d lands on the light
                # matrix's pad and first translation, which nothing reads;
                # row 3 of fe 3e lands on light 0's green (its red operand),
                # light 0's blue (its green operand) and the colour matrix's
                # pad (its blue operand).
                names=('direction_x','direction_y','direction_z') if ex==0x3d else ('red','green','blue')
                if row==3:
                    if ex==0x3d:names=()
                    else:row=0;names=('green','blue')
                elif row>2:raise ValueError(f'Invalid light matrix row at {pc:#x}')
                args=dict(id=str(row),color_space='linear');bindings={}
                for index,(name,offset) in enumerate(zip(names,(4,6,8))):
                    scale=(-1 if ex==0x3d and index==1 else 1)/4096
                    if flags&(0x40>>index):args[name]=struct.unpack_from('<h',self.code,pc+offset)[0]*scale
                    else:
                        path=['entities',str(self.actor),'query_color','rgb'[index]]
                        effects.append(dict(op='copy',path=['entities',str(self.actor),'query_coordinate'],value_path=variable(self.word(pc+offset)),bits=16,signed=True))
                        effects.append(dict(op='copy',path=path,value_path=['entities',str(self.actor),'query_coordinate'],scale=scale))
                        bindings[name]=path
                if names:command('lighting.directional',args,bindings=bindings or None)
            elif op == 0xfe and ex == 0x04:
                length = 4
                command('actor.sprite_scale',dict(actor=str(self.actor),value=immediate(2)*2/4096))
            elif op == 0xfe and ex == 0x62:
                length = 6
                # US8008f444 reads channel from operand4 and volume from2.
                args={};bindings={}
                for name,offset in (('volume',2),('channel',4)):
                    operand=self.word(pc+offset)
                    if operand&0x8000:args[name]=(operand&0x7fff)/(127 if name=='volume' else 1)
                    elif name=='channel':bindings[name]=variable(operand)
                    else:
                        path=['entities',str(self.actor),'query_color','r']
                        effects.append(dict(op='copy',path=path,value_path=variable(operand),scale=1/127));bindings[name]=path
                command('sound.volume',args,bindings=bindings or None)
            elif op==0xfe and ex==0x64:
                length = 4
                mask = immediate(2)
                command('sound.wait',dict(channels=[channel for channel in range(8) if mask&(3<<(channel*2))]),True)
            elif op == 0xfe and ex == 0x26:
                length = 16
                command('screen.distortion',dict(amplitude=[immediate(2)/320,immediate(4)/224],frequency=[immediate(6)*20*math.tau/4096,immediate(8)*14*math.tau/4096],speed=[immediate(10)*math.tau/4096,immediate(12)*math.tau/4096],grid=[20,14],ticks=immediate(14)))
            elif op == 0xfe and ex == 0x27:
                mode = self.code[pc+2]
                length = 5 if mode==0 else 3
                if mode>3:raise ValueError(f'Unknown distortion control at {pc:#x}')
                if mode==1:command('screen.distortion_wait',{},True)
                else:command('screen.distortion_stop',dict(ticks=max(1,immediate(3)) if mode==0 else 0,release=mode==3))
            elif op == 0xf2:
                length = 9
                args=dict(amplitude=[0,0,0]);bindings={}
                for axis,offset,scale in ((0,1,1/64),(1,5,-1/64),(2,3,1/64)):
                    operand=self.word(pc+offset)
                    if operand&0x8000:args['amplitude'][axis]=(operand&0x7fff)*scale
                    else:
                        path=['entities',str(self.actor),'query_color','rgb'[axis]]
                        effects.append(dict(op='copy',path=path,value_path=variable(operand),scale=scale));bindings['amplitude_'+'xyz'[axis]]=path
                operand=self.word(pc+7)
                if operand&0x8000:args['ticks']=operand&0x7fff
                else:bindings['ticks']=variable(operand)
                command('camera.shake',args,bindings=bindings or None)
            elif op == 0xfe and ex==0xce:
                # 800a0dc0 stores operand@2 at 800b234a (0x40 on field entry).
                # Its only reader, 80077b08, passes it to 801e738c -> 801df5f4
                # as the capacity of the mecha overlay's 20-byte list-node
                # pool. Installed rigs are not drawn from a fixed pool, so a
                # larger budget has no state or presentation consumer.
                length=4
                if immediate(2)<0x40:raise ValueError('Unverified reduced mecha node pool.')
            elif op == 0xfe and ex==0x5d:
                # 8008f6a8 reads the sound@2, pan@4 and volume@6 through 800acdec.
                # A variable pan or volume is scaled into the actor's scratch
                # colour, as FE 63 and FE 13 do.
                length = 8;args=dict(asset=immediate(2),channel=3);bindings={}
                for name,offset,component,scaling in (('pan',4,'r',dict(scale=1/64,offset=-1)),('volume',6,'g',dict(scale=1/127))):
                    operand=self.word(pc+offset)
                    if operand&0x8000:args[name]=((operand&0x7fff)-64)/64 if name=='pan' else (operand&0x7fff)/127
                    else:
                        scratch=['entities',str(self.actor),'query_color',component]
                        effects.append(dict(op='copy',path=scratch,value_path=variable(operand),**scaling));bindings[name]=scratch
                command('sound.play',args,bindings=bindings)
            elif op == 0xfe and ex==0x8c:
                length = 8
                # US8008f3d0 passes operand3's channel pair, operand1's
                # volume and operand5's duration to 8003a450. Each is read by
                # 800acdec: a 15-bit literal or a script variable.
                args={};bindings={}
                for name,offset in (('volume',2),('channel',4),('ticks',6)):
                    operand=self.word(pc+offset)
                    if operand&0x8000:args[name]=(operand&0x7fff)/(127 if name=='volume' else 1)
                    elif name!='volume':bindings[name]=variable(operand)
                    else:
                        path=['entities',str(self.actor),'query_color','r']
                        effects.append(dict(op='copy',path=path,value_path=variable(operand),scale=1/127));bindings[name]=path
                command('sound.volume',args,bindings=bindings or None)
            elif op == 0xfe and ex==0x6a:
                # 8008a604 stores N at 800b21d4. The frame (800758ac ->
                # 80075458 -> 80043b84) links only ordering-table entries
                # N..0 and hangs the panorama table on slot N (8007587c), so
                # primitives sorted deeper than N are not drawn. The model
                # renderer (8002e1c8..) sorts by (AVSZ >> [80050100]); InitGeom
                # leaves ZSF3 = 0x155 (average depth / 4) and the field sets
                # the shift to 2 (80070b90), so slot = view depth / 16 and the
                # 4096 slots span the whole 16-bit depth range. Slot N is
                # therefore a far cull at (N + 1) * 16 depth units, which is
                # (N + 1) / 4 world units at the 1/64 field scale. 4095 links
                # the full table: nothing is culled.
                length=4;operand=self.word(pc+2)
                if operand&0x8000:
                    if (operand&0x7fff)>4095:raise ValueError(f'Field{self.field} {pc:#x}: ordering-table boundary outside its 4096 slots')
                    command('camera.depth_limit',dict(slot=operand&0x7fff))
                else:command('camera.depth_limit',{},bindings=dict(slot=variable(operand)))
            elif op==0xfe and ex==0xb8:
                # 80087de0 stores the battle-entry mode byte: selector byte 0
                # writes 800b2355, copied to 8005954c by the main loop's
                # random-encounter launch (800783a4); any other selector
                # writes 800b2356, copied by the scripted launches (opcode 71
                # at 800935f8, fe 84 at 800934a8). Field initialization sets
                # them to 0 (800708d0) and 5 (80070670). The battle program
                # passes 8005954c to 800b8098, whose table 80070a10 runs the
                # standard entry (800b7870) for 0 and 5 and the alternative
                # entries 801e8588/801e91e8/801e9594/801e893c for 1..4.
                length=5;operand=self.word(pc+3);register=['battle_entry','scripted' if self.code[pc+2] else 'encounter']
                if operand&0x8000:
                    if (operand&0x7fff)>5:raise ValueError(f'Field{self.field} {pc:#x}: unknown battle entry mode {operand&0x7fff}')
                    set_value(register,operand&0x7fff)
                else:effects.append(dict(op='copy',path=register,value_path=variable(operand),bits=8,signed=False))
            elif op==0xfe and ex==0x0f:
                # 8008c938 -> 8003a948(music, semitones, ticks) ramps the
                # sequence's pitch offset (+0x7c, added to every voice's
                # note at 8003ede8 in 1/256 semitones). Byte 6 flags 0x80 and
                # 0x40 mark signed immediates (8009cf78/8009cfbc). The ramp
                # counter (+0x84) is stepped at 8003c1dc by the same sequence
                # update that steps the fe 10 tempo ramp (+0x6c at 8003c188),
                # so both use the same tick conversion.
                length=7;flags=self.code[pc+6]
                if flags&0xc0!=0xc0:raise ValueError(f'Field{self.field} {pc:#x}: unimplemented variable command operand')
                semitones,ticks=struct.unpack_from('<2h',self.code,pc+2)
                if ticks<0 or not -48<=semitones<=48:raise ValueError(f'Field{self.field} {pc:#x}: unsupported music transposition {semitones} over {ticks}')
                command('music.transpose',dict(semitones=semitones,ticks=math.ceil(ticks/8)))
            elif op==0xfe and ex in (0xd5,0xd6):
                # 80087960 loads the Thames position x, z ([8005a39c]+1844, +1846,
                # written by the world map at 800884ec/80088500) into variables;
                # 800879d0 loads the second drifting object's x, z (+184e, +1852,
                # written at 80088654/80088674 and by fe d7).
                length=6
                for index,cell in enumerate((0x1844,0x1846) if ex==0xd5 else (0x184e,0x1852)):
                    effects.append(dict(op='copy',path=variable(self.word(pc+2+2*index)),value_path=list(WORLD_MAP_STATE[cell])))
            elif op==0xfe and ex==0xd7:
                # 80087ab8 stores the drifting object's x and z at [8005a39c]+184e
                # and +1852, clears +1850 (the low word of z) and +1854 (the flag
                # the world map sets once it has placed the object, 80088594) and
                # sets +1856 to 1. It advances
                # seven bytes but reads its immediate flags (0x80, 0x40) at
                # byte 10, as the eleven-byte fe ba does: retail takes them
                # from whatever follows the instruction.
                length=7
                if pc+10>=len(self.code):raise ValueError(f'Field{self.field}: truncated operand at {pc:#x}')
                flags=self.code[pc+10]
                for index,cell in enumerate((0x184e,0x1852)):
                    operand=self.word(pc+2+2*index)
                    if flags&(0x80>>index):set_value(list(WORLD_MAP_STATE[cell]),operand)
                    else:effects.append(dict(op='copy',path=list(WORLD_MAP_STATE[cell]),value_path=variable(operand),bits=16,signed=False))
                for cell,value in ((0x1850,0),(0x1854,0),(0x1856,1)):set_value(list(WORLD_MAP_STATE[cell]),value)
            elif op==0xfe and ex==0xd0:
                # 8008764c copies character record a over record b: the
                # 0xa4-byte record at [8005a39c]+26c and the 0x20-byte
                # ability record at +16c0. Overwriting record 9 or 10 also
                # sets bit 0x2000 or 0x1000 of +22b6.
                length=6;source,destination=immediate(2),immediate(4)
                if source>10 or destination>10 or source==destination:raise ValueError(f'Field{self.field} {pc:#x}: invalid character record copy {source} -> {destination}')
                command('roster.overwrite',dict(source=source,destination=destination))
            elif op==0xfe and ex in (0xc8,0xc9):
                length=19
                if self.code[pc+18]!=255:raise ValueError('Dynamic particle view offsets need prepared value bindings.')
                command('particles.views',dict(actor=str(self.actor),first=0 if ex==0xc8 else 4,offsets=[[struct.unpack_from('<h',self.code,pc+2+index*4+axis*2)[0]/64 for axis in range(2)] for index in range(4)]))
            elif op==0xfe and ex==0xc2:
                length=10;operand=self.word(pc+2);mode,rig,bone=(immediate(offset) for offset in (4,6,8))
                if operand&0x8000:
                    target=operand&0x7fff;target=0 if target==255 else target
                    if target>=self.actors:raise ValueError('A particle attachment exceeds this field actor bank.')
                    command('particles.reset',dict(actor=str(self.actor),attachment=str(target),mode=mode,rig=rig,bone=bone))
                else:
                    selected=variable(operand);following=self.node_name(pc+length,stack)
                    self.nodes[key]=dict(transitions=[dict(automatic=True,when=dict(path=selected,value=target),commands=[dict(type='particles.reset',args=dict(actor=str(self.actor),attachment=str(0 if target==255 else target),mode=mode,rig=rig,bone=bone),**{'await':False})],to=following) for target in list(range(min(self.actors,255)))+[255]]+[dict(automatic=True,effects=[dict(op='require',path=selected,minimum=0,maximum=self.actors-1,message='A particle attachment exceeds this field actor bank.')],end='invalid_particle_attachment')])
                    queue.append((pc+length,stack));continue
            elif op==0xfe and ex==0xc1:
                # US80088508 reads the parked Gear's sprite signal and actor
                # address; signal1 remains latched, while other signals clear.
                length=8;slot=immediate(6)
                if slot>=3:raise ValueError('A Gear signal needs an installed party slot.')
                own=['entities',str(self.actor)];read=key+'.signal';following=self.node_name(pc+length,stack)
                self.nodes[key]=dict(transitions=[dict(automatic=True,commands=[dict(type='actor.gear_signal',args=dict(actor=str(self.actor),slot=slot),**{'await':False})],to=read,source=dict(field=self.field,actor=self.actor,pc=pc,bytes=self.code[pc:pc+length].hex()))])
                self.nodes[read]=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=variable(self.word(pc+2)),value_path=own+['query_value']),dict(op='copy',path=variable(self.word(pc+4)),value_path=own+['query_target_coordinate'])],to=following)])
                queue.append((pc+length,stack));continue
            elif op==0xfe and ex==0xc5:
                # US80086f7c stores the packed Gear slot/bone for the model
                # matrix composition in US80074c18. Native bone0 is the root.
                length=6
                if not self.word(pc+2)&self.word(pc+4)&0x8000:raise ValueError('Dynamic Gear bone parenting requires prepared target branches.')
                packed=((immediate(2)<<12)|immediate(4))&0xffff
                if packed==0xffff:command('actor.parent',dict(actor=str(self.actor),target=''))
                else:command('actor.rig_parent',dict(actor=str(self.actor),slot=packed>>12,bone=packed&0xfff))
            elif op == 0xfe and ex==0x5c:
                mode = self.code[pc+2]
                if mode==0:
                    length = 3
                    command('actor.rig_visible',dict(actor=str(self.actor),visible=False))
                elif mode==1:
                    if self.code[pc+3:pc+6]!=bytes.fromhex('fe5c02'):raise ValueError(f'Unjoined gear replacement at {pc:#x}')
                    length = 8
                    command('actor.rig',dict(actor=str(self.actor),asset=immediate(6)))
                else:raise ValueError(f'Unexpected gear replacement phase at {pc:#x}')
            elif op == 0xfe and ex==0x3c:
                length = 6
                operand=self.word(pc+2)
                command('rig.animation',dict(animation=immediate(4),**(dict(slot=operand&0x7fff) if operand&0x8000 else {})),bindings=None if operand&0x8000 else dict(slot=variable(operand)))
            elif op==0xfe and ex in (0x3a,0x3b):
                length=4;selected=immediate(2)
                if selected in (0xfd,0xfe,0xff):
                    slot=selected-0xfd;selected=self.party[slot] if self.party is not None and slot<len(self.party) else 255
                # Retail 0x8008ced0/0x8008ce64 set or clear bit `identity` of the
                # 16-bit frame word (+0x1d32) for any identity but 0xff. Margie's
                # actors clear bit 11; its readers (0x801e5384, 0x801c6b54,
                # 0x801c55f0) keep only bits 0..10, so the bit has no consumer.
                if selected not in (*range(12),255):raise ValueError('Invalid party-frame character selector.')
                if selected!=255:effects.append(dict(op='math',path=['party_frame_mask'],operator='set_bit' if ex==0x3a else 'clear_bit',value=selected,bits=16,signed=False))
            elif op==0xfe and ex==0x9f:
                length=5;selected=immediate(3)
                if self.code[pc+2] not in (0,1):raise ValueError("Unverified party lock mode.")
                if selected in (0xfd,0xfe,0xff):
                    slot=selected-0xfd;selected=self.party[slot] if self.party is not None and slot<len(self.party) else 255
                if selected not in (*range(11),255):raise ValueError('Invalid party-lock character selector.')
                if selected!=255:set_value(['character_stats',str(selected),'party_locked'],self.code[pc+2]==0)
            elif op==0xfe and ex==0xa4:
                length=2
                if self.gear_owners is None:raise ValueError('Gear restoration needs the installed roster assignments.')
                # US80088198 restores u32 HP(+60 from+64) and u16 fuel(+38
                # from+3a). Noah's partial structure labels these writes wrong.
                # Compile only represented Gear owners to their canonical roster.
                for character in self.gear_owners:
                    for current,maximum in (('gear_hp','gear_max_hp'),('gear_fuel','gear_max_fuel')):
                        effects.append(dict(op='copy',path=['character_stats',str(character),current],value_path=['character_stats',str(character),maximum]))
            elif op==0xfe and ex in (0xa6,0xa7):
                # US800888a4 (a6) and US800889bc (a7) give the running actor's sprite a page table through
                # 8002303c: entry 0 is the bank origin, entries 1 (and 2 for a7) come from operand pairs read
                # by 800acdec, x=(first&15)*64 and y=(first>>4)*256+second. The prebacked frame builder
                # (8001d8b8..8001d930) then takes each tile's texture page from this table instead of
                # origin+page*64. Sprite sheets are converted at install time, so the placements are
                # recorded for the installer; the remaining record fields they set (+12c/+130) only mirror them.
                length=6 if ex==0xa6 else 10;pages={}
                for page in range(1,2 if ex==0xa6 else 3):
                    first,second=self.word(pc+2+(page-1)*4),self.word(pc+4+(page-1)*4)
                    if not first&second&0x8000:pages=None;break
                    first&=0x7fff;second&=0x7fff
                    pages[str(page)]=[(first&15)*64,(first>>4)*256+second]
                self.sprite_pages.append(dict(actor=self.actor,pc=pc,pages=pages))
            elif op==0xfe and ex==0x1b:
                # US8008b5d4 adds signed byte-wrapped UV deltas to model
                # triangles. Prepared full texture pages preserve those deltas.
                length=6
                u,v=struct.unpack_from('<2h',self.code,pc+2)
                command('model.uv_shift',dict(actor=str(self.actor),delta=[u/256,v/256]))
            elif op==0xfe and ex==0x48:
                length=9;flags=self.code[pc+8];args={};bindings={}
                # Native Rx*Ry*Rz premultiplies the view matrix. In Godot
                # camera-local coordinates its inverse is Rz*Ry*Rx.
                for axis,offset,mask,sign,component in (('x',2,0x80,-1,'r'),('z',4,0x40,1,'b'),('y',6,0x20,1,'g')):
                    scale=sign*math.tau/4096
                    if flags&mask:args[axis]=struct.unpack_from('<h',self.code,pc+offset)[0]*scale
                    else:
                        path=['entities',str(self.actor),'query_color',component]
                        effects.append(dict(op='copy',path=path,value_path=variable(self.word(pc+offset)),scale=scale));bindings[axis]=path
                command('camera.view_rotation',args,bindings=bindings or None)
            elif op==0xfe and ex==0x1a:
                # Retail 0x8008b894 parks while no party load is staged
                # ([0x800adbc4]==0xff) or its CD read is busy, binds the loaded
                # drawing to the party slot and calls 0x8008b978 with the staged
                # character [0x800adbc8]; it then clears the stage. Installed
                # immutable resources bind synchronously: there is no CD wait.
                length=2;staged=['party_load','character']
                if self.slot==0:
                    # During field initialization ([0x800adb1c]==0) 0x8008b978
                    # only sets the availability bit, which FE18/FEC6 already
                    # published. The entry actors that follow bind the drawing.
                    set_value(staged,0xff)
                else:
                    # Reached other than from the FE18/FEC6 that staged the
                    # load: select the staged character when this executes.
                    # With no staged load the script parks here, as in retail.
                    source=dict(field=self.field,actor=self.actor,pc=pc,callers=list(stack),bytes=self.code[pc:pc+length].hex())
                    self.nodes[key]=dict(transitions=[edge for character in range(12) for edge in self.party_load_edges(key,character,self.node_name(pc+length,stack),source,dict(path=staged,value=character))])
                    queue.append((pc+length,stack));continue
            elif op==0xfe and ex==0x18:
                # Retail 0x8008bdd8 takes any identity byte: a free slot
                # (0x8008a790) receives it and its mounted byte (+0x22b1) is
                # cleared, otherwise bit `character` of the recruited word
                # (+0x1d30) is set. Identities 0..10 are character records and
                # 11 is the field guest; no drawing exists for a higher one.
                length=3;character=self.code[pc+2]
                if character>11:raise ValueError('Invalid staged party character.')
                present=self.node_name(pc+5,stack);added=self.node_name(pc+3,stack)
                # A placed character continues at pc+3, the FE1A that binds it.
                # After initialization that FE1A reinitializes the character's
                # actor; lower it on this edge, where the character is known.
                loads=self.slot!=0 and self.code[pc+3:pc+5]==bytes((0xfe,0x1a))
                if loads:
                    source=dict(field=self.field,actor=self.actor,pc=pc+3,callers=list(stack),bytes='fe1a')
                    added=key+'.load';self.nodes[added]=dict(transitions=self.party_load_edges(added,character,present,source))
                self.nodes[key]=dict(transitions=[dict(automatic=True,when={'any':[dict(path=['party'],op='contains',value=character),dict(path=['party'],op='size_gte',value=3)]},effects=[dict(op='array_add',path=['available_party'],value=character,unique=True)],to=present),dict(automatic=True,effects=[dict(op='array_add',path=['party'],value=character,unique=True,maximum_count=3),dict(op='array_add',path=['available_party'],value=character,unique=True)]+([] if loads else [dict(op='set',path=['party_load','character'],value=character)]),to=added)])
                for edge in self.nodes[key]['transitions']:
                    for slot in range(3):
                        selector=['entities',str(self.actor),'party_slot_index']
                        edge['effects'].extend([dict(op='set',path=selector,value=slot),dict(op='copy',path=variable(0x3e+slot*2),value_path=['party'],index_path=selector,default=255)])
                queue.extend([(pc+5,stack)] if loads else [(pc+3,stack),(pc+5,stack)]);continue
            elif op==0xfe and ex==0xc6:
                # Retail 0x8008bc80 is FE18 with a 0x800acdec operand (u16 at
                # pc+2: literal when bit 15 is set, otherwise a variable read).
                # 0xff adds nobody. A character that is not yet in the party and
                # finds a free slot (0x8008a790) is placed and its resources
                # requested; execution continues at pc+4, the FE1A that binds
                # them. Otherwise only its availability bit (+0x1d30) is set. Both
                # non-placing exits advance to pc+6, over that two-byte FE1A.
                length=4;operand=self.word(pc+2)
                placed=self.node_name(pc+4,stack);skipped=self.node_name(pc+6,stack)
                source=dict(field=self.field,actor=self.actor,pc=pc,callers=list(stack),bytes=self.code[pc:pc+length].hex())
                selector=['entities',str(self.actor),'party_slot_index']
                # As for FE18, the FE1A at pc+4 is lowered on the placing edge.
                loads=self.slot!=0 and self.code[pc+4:pc+6]==bytes((0xfe,0x1a))
                def roster_edges(character,selected):
                    loaded=placed
                    if loads:
                        loaded=f'{key}.load.{character}';self.nodes[loaded]=dict(transitions=self.party_load_edges(loaded,character,skipped,dict(field=self.field,actor=self.actor,pc=pc+4,callers=list(stack),bytes='fe1a')))
                    edges=[dict(automatic=True,when={'any':[dict(path=['party'],op='contains',value=character),dict(path=['party'],op='size_gte',value=3)]},effects=[dict(op='array_add',path=['available_party'],value=character,unique=True)],to=skipped,source=source),
                           dict(automatic=True,effects=[dict(op='array_add',path=['party'],value=character,unique=True,maximum_count=3),dict(op='array_add',path=['available_party'],value=character,unique=True)]+([] if loads else [dict(op='set',path=['party_load','character'],value=character)]),to=loaded,source=source)]
                    for edge in edges:
                        if selected is not None:edge['when']={'all':[selected,edge['when']]} if 'when' in edge else selected
                        for slot in range(3):edge['effects'].extend([dict(op='set',path=selector,value=slot),dict(op='copy',path=variable(0x3e+slot*2),value_path=['party'],index_path=selector,default=255)])
                    return edges
                if operand&0x8000:
                    character=operand&0x7fff
                    if character==0xff:transitions=[dict(automatic=True,to=skipped,source=source)]
                    elif character>11:raise ValueError('Invalid staged party character.')
                    else:transitions=roster_edges(character,None)
                else:
                    # Only the installed records 0..10 and the field guest (11)
                    # can join; any other variable value leaves the script
                    # waiting here.
                    chosen=variable(operand)
                    transitions=[dict(automatic=True,when=dict(path=chosen,value=0xff),to=skipped,source=source)]
                    for character in range(12):transitions.extend(roster_edges(character,dict(path=chosen,value=character)))
                self.nodes[key]=dict(transitions=transitions)
                queue.extend([(pc+6,stack)] if loads else [(pc+4,stack),(pc+6,stack)]);continue
            elif op == 0xfe and ex==0x19:
                length = 3
                selected=self.code[pc+2]
                member=dict(value_path=['party',str(selected-0xfd)]) if selected in (0xfd,0xfe,0xff) else dict(value=selected)
                effects.append(dict(op='array_remove',path=['party'],**member))
                for slot in range(3):
                    selector=['entities',str(self.actor),'party_slot_index']
                    effects.extend([dict(op='set',path=selector,value=slot),dict(op='copy',path=variable(0x3e+slot*2),value_path=['party'],index_path=selector,default=255)])
            elif op in (0xba,0xbb):
                length = 2
                character=self.code[pc+1]&31
                # Bit 11 is the field guest's recruited bit, which FE18 0B sets.
                if character>11:raise ValueError('An availability bit has no installed character record.')
                effects.append(dict(op='array_add',path=['available_party'],value=character,unique=True) if op==0xba else dict(op='array_remove',path=['available_party'],value=character))
            elif op == 0xee:
                length = 3
                slots = [('target','start'),('target','end'),('eye','start'),('eye','end')]
                a,b = self.code[pc+1:pc+3]
                if a>3 or b>3:raise ValueError(f'Invalid camera point selector at {pc:#x}')
                effects.append(dict(op='copy',path=['presentation','camera',*slots[b]],value_path=['presentation','camera',*slots[a]]))
                commands.append(dict(type='camera.point',args=dict(component=slots[b][0],role=slots[b][1]),args_from=dict(position=['presentation','camera',*slots[b]])))
            elif op == 0xfe and ex == 0xd2:
                # 8008752c only advances the script past its two operand
                # bytes: the retail handler reads and stores nothing.
                length = 4
            elif op == 0xf3:
                length = 7
                command('camera.measure_orbit',{},True)
                for offset,name,scale,delta in [(1,'heading',4096/6.283185307179586,0),(3,'pitch',1,1),(5,'distance',32,0)]:
                    completion_mutations.append(dict(op='copy',path=variable(self.word(pc+offset)),scope='facts',value_path=[name],scale=scale,offset=delta))
            elif op == 0xa5:
                # 8009a534: var[word@1] = 8009a514() = (7-((tan-0x100)>>9))&7, the
                # camera sector also published as variable 8. tan (800af98c,
                # 80073a80) is ratan2 of target minus eye, less 0x400; in F3's
                # eye-minus-target heading H that is -H-0x800, so the sector is
                # ((H+0x8ff)>>9)&7 (B5 sector s turns the camera to H=(s+4)*512).
                length = 3
                destination = variable(self.word(pc+1))
                command('camera.measure_orbit',{},True)
                completion_mutations.append(dict(op='copy',path=destination,scope='facts',value_path=['heading'],scale=4096/6.283185307179586,offset=0x8ff))
                completion_mutations.append(dict(op='math',path=destination,operator='shift_right',value=9,bits=16,signed=False))
                completion_mutations.append(dict(op='math',path=destination,operator='bit_and',value=7,bits=16,signed=False))
            elif op==0xeb:
                length=20
                flags=self.code[pc+13]
                x,z,y,heading,pitch,radius=struct.unpack_from('<6h',self.code,pc+1)
                if flags&0x1c!=0x1c:
                    # 800910c0 with a live heading (0x10 clear), pitch (0x08) or
                    # radius (0x04). With A=((pitch*0xb60)>>8)+0xc00 and the 4096
                    # scaled table of 6D/6E (the 800af93a factor is always 0x1000):
                    #   v=(-(cos(A)*radius<<5))>>16, h=(sin(A)*radius<<5)>>16,
                    #   X=x+((sin(heading)*-h)>>12), Z=z+((cos(heading)*-h)>>12), Y=y+v.
                    # A floored wave of amplitude a yields (table*a)>>12, so v uses
                    # -2*radius and h uses 2*radius. Every operand is read into the
                    # three scratch words before the first destination is written.
                    first,second,third=(['entities',str(self.actor),name] for name in ('query_coordinate','query_target_coordinate','query_value'))
                    def integer(path,operator,**operand):effects.append(dict(op='math',path=path,operator=operator,bits=32,signed=True,**operand))
                    def table(path,shape,phase,amplitude):effects.append(dict(op='wave',path=path,shape=shape,period=4096,quantum=1/4096,rounding='floor',amplitude_path=amplitude,**phase))
                    if flags&0x08:elevation=dict(phase=((pitch*0xb60)>>8)+0xc00)
                    else:
                        effects.append(dict(op='copy',path=first,value_path=variable(self.word(pc+9))))
                        integer(first,'mul',value=0xb60);integer(first,'shift_right',value=8);integer(first,'add',value=0xc00)
                        elevation=dict(phase_path=first)
                    if flags&0x04:set_value(second,-2*radius)
                    else:
                        effects.append(dict(op='copy',path=second,value_path=variable(self.word(pc+11))))
                        integer(second,'mul',value=-2)
                    table(third,'cosine',elevation,second)
                    integer(second,'mul',value=-1)
                    table(first,'sine',elevation,second)
                    integer(first,'mul',value=-1)
                    yaw=dict(phase=heading) if flags&0x10 else dict(phase_path=variable(self.word(pc+7)))
                    table(second,'sine',yaw,first)
                    table(first,'cosine',yaw,first)
                    for path,offset,mask,origin in ((second,1,0x80,x),(first,3,0x40,z),(third,5,0x20,y)):
                        integer(path,'add',**(dict(value=origin) if flags&mask else dict(value_path=variable(self.word(pc+offset)))))
                    for path,offset in ((second,14),(first,16),(third,18)):
                        effects.append(dict(op='copy',path=variable(self.word(pc+offset)),value_path=path))
                else:
                    # The authored angles and radius are constants. Fold the original
                    # 12-bit trigonometry and signed 16.16 matrix calculation at
                    # installation; capture any live origin before the three variable writes.
                    angle=(((pitch*0xb60)>>8)+0xc00)&4095
                    cosine=round(math.cos(angle*math.tau/4096)*4096);sine=round(math.sin(angle*math.tau/4096)*4096)
                    vertical=(((-cosine*radius*32+0x80000000)&0xffffffff)-0x80000000)>>16
                    horizontal=(((sine*radius*32+0x80000000)&0xffffffff)-0x80000000)>>16
                    delta=(((-horizontal*65536+0x80000000)&0xffffffff)-0x80000000)
                    yaw=(heading&4095)*math.tau/4096
                    output=[]
                    for origin,coefficient in ((x,round(math.sin(yaw)*4096)),(z,round(math.cos(yaw)*4096))):
                        rotated=(((coefficient*delta>>12)+0x80000000)&0xffffffff)-0x80000000
                        output.append(((((origin<<16)+rotated+0x80000000)&0xffffffff)-0x80000000)>>16)
                    output.append(((y+vertical+32768)&65535)-32768)
                    captured=[]
                    for axis,offset,mask,scratch in ((0,1,0x80,'query_coordinate'),(1,3,0x40,'query_target_coordinate'),(2,5,0x20,'query_value')):
                        if flags&mask:captured.append(None)
                        else:
                            path=['entities',str(self.actor),scratch];captured.append(path)
                            effects.append(dict(op='copy',path=path,value_path=variable(self.word(pc+offset)),bits=16,signed=True))
                    for axis,(offset,value,origin) in enumerate(zip((14,16,18),output,(x,z,y))):
                        target=variable(self.word(pc+offset))
                        if captured[axis] is None:set_value(target,value)
                        else:effects.append(dict(op='copy',path=target,value_path=captured[axis],offset=((value-origin+32768)&65535)-32768,bits=16,signed=True))
            elif op == 0xec:
                length = 15
                selector = self.code[pc+1]
                if selector>3:raise ValueError(f'Invalid orbit origin at {pc:#x}')
                origin = [('target','start'),('target','end'),('eye','start'),('eye','end')][selector]
                flags = self.code[pc+8]
                path = ['presentation','orbit']
                for name,offset,mask,scale in [('heading',2,0x80,6.283185307179586/4096),('pitch',4,0x40,3.141592653589793/180),('distance',6,0x20,2/64)]:
                    if flags&mask:set_value(path+[name],struct.unpack_from('<h',self.code,pc+offset)[0]*scale)
                    else:effects.append(dict(op='copy',path=path+[name],value_path=variable(self.word(pc+offset)),scale=scale))
                effects.append(dict(op='orbit',path=path+['point'],origin_path=['presentation','camera',*origin],**{name+'_path':path+[name] for name in ['heading','pitch','distance']}))
                for offset,axis,scale in [(9,'x',64),(11,'z',64),(13,'y',-64)]:effects.append(dict(op='copy',path=variable(self.word(pc+offset)),value_path=path+['point',axis],scale=scale))
            elif op == 0xfe and ex in (0x41,0x42):
                length = 4; operand=self.word(pc+2); selected=None if operand&0x8000 else variable(operand)
                source=dict(field=self.field,actor=self.actor,pc=pc,callers=list(stack),bytes=self.code[pc:pc+length].hex())
                cases=((min(operand&0x7fff,2),{}),) if selected is None else ((0,dict(path=selected,value=0)),(1,dict(path=selected,value=1)),(2,{}))
                transitions=[]
                for party_slot,condition in cases:
                    changes=[dict(op='set',path=['party_state',str(party_slot),'mounted'],value=ex==0x41)]
                    for offset,value in ((0x2a+party_slot*6,self.field&0xfff),(0x2c+party_slot*6,0),(0x2e+party_slot*6,0)):
                        changes.append(dict(op='set',path=variable(offset),value=value))
                    transitions.append(dict(automatic=True,when=condition,effects=changes,to=self.node_name(pc+length,stack),source=source))
                self.nodes[key]=dict(transitions=transitions); queue.append((pc+length,stack)); continue
            elif op == 0xfe and ex==0xa1:
                length = 6
                set_value(['assigned_gears',str(immediate(2))],immediate(4))
            elif op == 0xfe and ex==0xa2:
                length = 2
                command('music.ready',{},True)
            elif op == 0xa9:
                length = 2
                command('dialogue.choices',dict(actor=str(self.actor),first=self.code[pc+1]>>4,last=self.code[pc+1]&15))
            elif op == 0xfe and ex in (0x4c,0x4d):
                length = 3
                command('actor.animation',dict(actor=str(self.actor),animation=self.code[pc+2],special=True))
            elif op == 0x92:
                length = 1
                effects.append(dict(op='add',path=['entities',str(self.actor),'script_generation'],value=1))
                terminal = True
            elif op == 0xf6:
                length=2;mode=self.code[pc+1]
                if mode==1:command('actor.rotation_lock',dict(actor=str(self.actor),enabled=True))
                elif mode==2:effects.append(dict(op='math',path=['entities',str(self.actor),'flags4'],operator='bit_or',value=0x80000,bits=32,signed=False))
                elif mode==0:
                    # Unlock display heading. Only an actor using the source
                    # sprite-motion override also has its horizontal VM motion
                    # cleared; mode2 itself never changes the facing lock.
                    target=self.node_name(pc+length,stack);flags=['entities',str(self.actor),'flags4']
                    unlock=dict(type='actor.rotation_lock',args=dict(actor=str(self.actor),enabled=False),**{'await':False})
                    source=dict(field=self.field,actor=self.actor,pc=pc,callers=list(stack),bytes=self.code[pc:pc+length].hex())
                    self.nodes[key]=dict(transitions=[
                        dict(automatic=True,when=dict(path=flags,op='mask',value=0x80000),effects=[dict(op='math',path=flags,operator='bit_and',value=0xfff7ffff,bits=32,signed=False)],commands=[unlock,dict(type='actor.motion',args=dict(actor=str(self.actor),velocity_x=0,velocity_z=0),**{'await':False})],to=target,source=source),
                        dict(automatic=True,commands=[unlock],to=target,source=source)])
                    queue.append((pc+length,stack));continue
            elif op == 0x12:
                # 80093200 runs 98's handler, then reads the transition
                # mode@5 (800b0048) and its duration@7 (800afd14) through
                # 800acdec as well. 800a5c40 serves modes 0..6 (jump table
                # 8006fdac); a larger mode skips the styling and a zero
                # duration divides by zero in the fader steps of modes 0, 1,
                # 2 and 4 (80071dcc, 800a5710, 80071e58, 800a56a8), so both
                # are rejected. Mode 6 with no duration leaves the fader black.
                length = 9
                args,bindings = {},{}
                for name,offset in (('field',1),('entry',3),('mode',5),('ticks',7)):
                    operand = self.word(pc+offset)
                    if operand&0x8000:args[name] = operand&0x7fff
                    else:bindings[name] = variable(operand)
                if args.get('mode',0)>6:raise ValueError(f'Field{self.field} {pc:#x}: field change transition mode {args["mode"]} is outside the original table.')
                if 'ticks' in args and 'mode' in args and args['ticks']==0 and args['mode'] in (0,1,2,4):raise ValueError(f'Field{self.field} {pc:#x}: field change transition mode {args["mode"]} has no duration.')
                command('field.change',args,True,bindings or None)
                terminal = True
            elif op == 0x47:
                # 80092ea0 -> 80092894 reads the field@2 and the entry@4 through
                # 800acdec, as 98 (800932d0) reads its own pair.
                length = 6
                args,bindings = dict(actor=str(self.actor)),{}
                for name,offset in (('field',2),('entry',4)):
                    operand = self.word(pc+offset)
                    if operand&0x8000:args[name] = operand&0x7fff
                    else:bindings[name] = variable(operand)
                command('field.exit',args,True,bindings or None)
                terminal = True
            elif op == 0x2d:
                length = 8
                actor = self.code[pc+1]
                if actor in (0xfd,0xfe):
                    # Retail 0x8009a024 resolves fe/fd through 0x8009cdb4 to the
                    # second and third party actors and writes nothing when that
                    # slot is empty (0xff).
                    following=self.node_name(pc+length,stack)
                    targets=[variable(self.word(pc+offset)) for offset in (2,4,6)]
                    self.nodes[key]=dict(transitions=[dict(automatic=True,when=dict(path=['party_actors',str(0xff-actor)],value=target),effects=[dict(op='copy',path=path,value_path=['entities',str(target),'position',axis],scale=scale) for path,(axis,scale) in zip(targets,(('x',64),('z',64),('y',-64)))],to=following) for target in range(self.actors)]+[dict(automatic=True,to=following)])
                    queue.append((pc+length,stack));continue
                actor = self.actor if actor==0xfb else self.player_actor if actor==0xff else actor
                if actor>=self.actors:raise ValueError(f'Invalid actor position selector at {pc:#x}')
                for offset,axis,scale in [(2,'x',64),(4,'z',64),(6,'y',-64)]:effects.append(dict(op='copy',path=variable(self.word(pc+offset)),value_path=['entities',str(actor),'position',axis],scale=scale))
            elif op == 0xa4:
                length = 4
                flags = self.code[pc+3]
                if flags&0x80:command('camera.pitch',dict(degrees=struct.unpack_from('<h',self.code,pc+1)[0],ticks=flags&127))
                else:commands.append(dict(type='camera.pitch',args=dict(ticks=flags&127),args_from=dict(degrees=variable(self.word(pc+1)))))
            elif op in (0x10,0x11):
                if self.code[pc+1]!=0 or self.code[pc+9:pc+11]!=bytes((op,1)):raise ValueError(f'Unjoined interpolated movement at {pc:#x}')
                length = 11 if op==0x10 else 13
                flags = self.code[pc+8]
                path = ['entities',str(self.actor),'destination']
                for offset,axis,mask,scale in [(2,'x',0x80,1/64),(4,'z',0x40,1/64),(6,'y',0x20,-1/64)]:
                    if flags&mask:set_value(path+[axis],struct.unpack_from('<h',self.code,pc+offset)[0]*scale)
                    else:effects.append(dict(op='copy',path=path+[axis],value_path=variable(self.word(pc+offset)),scale=scale))
                commands.append(dict(type='actor.move',args=dict(actor=str(self.actor),speed=1.875,has_height=True,follow_surface=False,**(dict(max_ticks=immediate(11)) if op==0x11 else {})),args_from=dict(destination=path),**{'await':True}))
                wait = True
            elif op==0xe0:
                # 80091e98 is DD (80091e00) for the actor selected by byte@1
                # (8009cdb4): bits 5-6 of +0x134 from the side@2 and the clip
                # ordinate +0xee from the height@4, with the flags at byte@6. An
                # empty party slot (ff) skips both stores.
                length=7;flags=self.code[pc+6];args={};bindings={}
                for name,offset,mask in (('side',2,0x80),('height',4,0x40)):
                    if flags&mask:
                        args[name]=self.word(pc+offset) if name=='side' else struct.unpack_from('<h',self.code,pc+offset)[0]
                        if name=='side' and args[name]&3==3:raise ValueError('Combined sprite clipping colors require conversion.')
                    else:bindings[name]=variable(self.word(pc+offset))
                clip=lambda actor:dict(type='sprite.clip',args=dict(actor=str(actor),**args),**({'args_from':bindings} if bindings else {}),**{'await':False})
                target=self.code[pc+1]
                if target in (0xfd,0xfe,0xff):
                    following=self.node_name(pc+length,stack)
                    self.nodes[key]=dict(transitions=[dict(automatic=True,when=dict(path=['party_actors',str(0xff-target)],value=actor),commands=[clip(actor)],to=following) for actor in range(self.actors)]+[dict(automatic=True,to=following)])
                    queue.append((pc+length,stack));continue
                target=self.actor if target==0xfb else target
                if target>=self.actors:raise ValueError(f'Unresolved sprite clip actor {target:#x} at {pc:#x}')
                commands.append(clip(target))
            elif op==0xdd:
                length=6;flags=self.code[pc+5];args=dict(actor=str(self.actor));bindings={}
                for name,offset,mask in (('side',1,0x80),('height',3,0x40)):
                    if flags&mask:
                        args[name]=self.word(pc+offset) if name=='side' else struct.unpack_from('<h',self.code,pc+offset)[0]
                        if name=='side' and args[name]&3==3:raise ValueError('Combined sprite clipping colors require conversion.')
                    else:bindings[name]=variable(self.word(pc+offset))
                command('sprite.clip',args,bindings=bindings or None)
            elif op == 0x57:
                mode = self.code[pc+1]
                if mode==15:
                    length = 2
                    command('actor.ground',dict(actor=str(self.actor)))
                elif mode in (0,1,2,0x80,0x81) and self.code[pc+11:pc+13]==bytes.fromhex('578f'):
                    length = 13
                    flags = self.code[pc+10]
                    path = ['entities',str(self.actor),'destination']
                    for offset,name,mask,scale in [(2,'x',0x80,1/64),(4,'z',0x40,1/64),(6,'y',0x20,-1/64),(8,'ticks',0x10,1)]:
                        if flags&mask:set_value(path+[name],struct.unpack_from('<h',self.code,pc+offset)[0]*scale)
                        else:effects.append(dict(op='copy',path=path+[name],value_path=variable(self.word(pc+offset)),scale=scale))
                    if mode&0x7f in (1,2):
                        own=['entities',str(self.actor)];value=own+['query_value'];coordinate=own+['query_coordinate']
                        if mode&0x7f==1:
                            # US80099474 derives duration from horizontal source
                            # distance divided by the authored units per tick.
                            second=own+['query_target_coordinate']
                            for axis,temporary in (('x',coordinate),('z',second)):
                                effects.extend([
                                    dict(op='copy',path=temporary,value_path=own+['position',axis],scale=-64,rounding='floor',bits=32,signed=True),
                                    dict(op='copy',path=value,value_path=path+[axis],scale=64,bits=32,signed=True),
                                    dict(op='math',path=temporary,operator='add',value_path=value,bits=32,signed=True),
                                    dict(op='math',path=temporary,operator='shift_left',value=16,bits=32,signed=True),
                                    dict(op='math',path=temporary,operator='shift_right',value=16,bits=32,signed=True),
                                    dict(op='math',path=temporary,operator='mul',value_path=temporary,bits=32,signed=True),
                                ])
                            effects.extend([dict(op='copy',path=value,value_path=coordinate),dict(op='math',path=value,operator='add',value_path=second,bits=32,signed=True)])
                        else:
                            # US80099504: sqrt(abs(-height-deltaY)).
                            effects.extend([
                                dict(op='copy',path=coordinate,value_path=own+['position','y'],scale=-64,rounding='floor',bits=16,signed=True),
                                dict(op='copy',path=value,value_path=path+['y'],scale=-64,bits=32,signed=True),
                                dict(op='math',path=value,operator='sub',value_path=coordinate,bits=32,signed=True),
                                dict(op='math',path=value,operator='mul',value=-1,bits=32,signed=True),
                                dict(op='math',path=value,operator='sub',value_path=path+['ticks'],bits=32,signed=True),
                            ])
                        absolute=key+'.absolute';duration=key+'.duration';normalise=key+'.normalise';launch=key+'.launch';waiting=key+'.waiting'
                        self.nodes[key]=dict(transitions=[dict(automatic=True,effects=effects,to=absolute,source=dict(field=self.field,actor=self.actor,pc=pc,bytes=self.code[pc:pc+length].hex()))])
                        self.nodes[absolute]=dict(transitions=[dict(automatic=True,when=dict(path=value,op='lt',value=0),effects=[dict(op='math',path=value,operator='mul',value=-1,bits=32,signed=True)],to=duration),dict(automatic=True,to=duration)])
                        duration_effects=[dict(op='copy',path=coordinate,value_path=own+['query_root'])]
                        if mode&0x7f==1:duration_effects.append(dict(op='math',path=coordinate,operator='div',value_path=path+['ticks'],bits=32,signed=True))
                        duration_effects.append(dict(op='copy',path=path+['ticks'],value_path=coordinate))
                        self.nodes[duration]=dict(transitions=[dict(automatic=True,effects=duration_effects,to=normalise)])
                        self.nodes[normalise]=dict(transitions=[dict(automatic=True,when=dict(path=path+['ticks'],value=0),effects=[dict(op='set',path=path+['ticks'],value=1)],to=launch),dict(automatic=True,to=launch)])
                        self.nodes[launch]=dict(transitions=[dict(automatic=True,commands=[dict(type='actor.jump',args=dict(actor=str(self.actor),**(dict(ground_layer=self.word(pc+6) if flags&0x20 else 0) if mode&0x80 else {})),args_from=dict(destination=path,ticks=path+['ticks']),**{'await':True})],to=waiting)])
                        self.nodes[waiting]=dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',self.id]),to=self.node_name(pc+length,stack))])
                        queue.append((pc+length,stack))
                        continue
                    commands.append(dict(type='actor.jump',args=dict(actor=str(self.actor)),args_from=dict(destination=path,ticks=path+['ticks']),**{'await':True}))
                    if mode==0x80:commands[-1]['args']['ground_layer'] = self.word(pc+6) if flags&0x20 else 0
                    wait = True
                else:raise ValueError(f'Unjoined ballistic movement at {pc:#x}')
            elif op==0xfe and ex==0xb0:
                # 8008aacc: phase 0 frees the bank in slot@3 (table 80062518)
                # and starts reading the bank file named by resource@5, both
                # 800acdec operands; phase 1 registers the read file. A
                # resource below 0x80 is file resource+2 of directory 0x1c.
                # Bit 0x80 selects file (resource&0x7f)+0x1f of directory 0x2c,
                # or file 4 of directory 0x1c while 8004f370 is 1. 8004f370 is
                # only cleared (8001ab68); no field, Gear, battle or menu code
                # writes it, so the directory 0x2d family (80028470(0x2c,1))
                # applies. Fields 321 and 725 name the bank through a variable
                # that the script sets to literals before each load; the
                # catalog pass resolves those values (bind_variable_banks).
                mode=self.code[pc+2]
                if mode==0:
                    length=7;slot=immediate(3);operand=self.word(pc+5)
                    if slot!=3:raise ValueError('Unqualified field sample-bank slot or resource.')
                    if operand&0x8000:set_value(['audio_bank'],operand&0x7fff)
                    else:effects.append(dict(op='copy',path=['audio_bank'],value_path=variable(operand)))
                elif mode==1:length=3 # Installed immutable audio is already resident.
                else:raise ValueError('Unknown field sample-bank loading phase.')
            elif op == 0xfe and ex==0x4e:
                length = 2
                command('actor.animation_bank_remove',dict(actor=str(self.actor),prefix='special.'))
            elif op == 0xe1:
                # 80091bbc copies VRAM (sx,sy,width,height) to (dx,dy). Bits
                # 0x80..0x04 of byte@13 mark the six words literal in that
                # order (8009cf78..8009d0cc); a clear bit reads the variable
                # the word names. A variable operand selects among the patches
                # bind_variable_patches installs for the values it can hold.
                length = 14;flags=self.code[pc+13]
                if flags&3:raise ValueError(f'Field{self.field} {pc:#x}: unknown texture copy flags')
                rectangle,bindings=[],{}
                for index,name in enumerate(('sx','sy','width','height','dx','dy')):
                    if flags&(0x80>>index):rectangle.append(struct.unpack_from('<h',self.code,pc+1+index*2)[0])
                    else:
                        rectangle.append(None);bindings[name]=variable(self.word(pc+1+index*2))
                if bindings:command('textures.patch',dict(patch=f'{pc:04x}',rectangle=rectangle),bindings=bindings)
                else:command('textures.patch',dict(patch=f'{pc:04x}'))
            elif op==0xda:
                length=17;parameters=struct.unpack_from('<8H',self.code,pc+1)
                x,y,width,height,count,sx,sy,speed=parameters
                if not 0<count<=32 or min(width,height)<1 or height%count or x+width>1024 or sx+width>1024 or y+height>512 or sy+height>512:raise ValueError('Invalid native texture strip animation.')
                identifier=len(self.texture_animations)
                self.texture_animations.append(dict(actor=self.actor,pc=pc,parameters=list(parameters)))
                command('textures.strips.start',dict(animation=str(identifier)))
            elif op==0xfe and ex==0x40:
                # 80092148: bank@2 and strip@4 are 800acdec operands, the
                # velocity the raw byte@6. The byte is stored only when the
                # strip is below the bank's strip count (800affac); a variable
                # bank or strip is resolved among the installed animations.
                length=8;velocity=(self.word(pc+6)+128)%256-128
                if self.word(pc+2)&0x8000 and self.word(pc+4)&0x8000:
                    bank=immediate(2);index=immediate(4)
                    if bank>=len(self.texture_animations) or index>=self.texture_animations[bank]['parameters'][4]:raise ValueError('Unbound texture strip velocity write.')
                    command('textures.strips.velocity',dict(animation=str(bank),strip=index,velocity=velocity))
                else:
                    args,bindings=dict(velocity=velocity),{}
                    for name,offset in (('animation',2),('strip',4)):
                        operand=self.word(pc+offset)
                        if not operand&0x8000:bindings[name]=variable(operand)
                        elif name=='animation':args[name]=str(operand&0x7fff)
                        else:args[name]=operand&0x7fff
                    if args.get('strip',0)>=32:raise ValueError('Unbound texture strip velocity write.')
                    command('textures.strips.velocity',args,bindings=bindings)
            elif op == 0xc7:
                length = 3
                command('camera.orbit_by',dict(radians=3.141592653589793/4,ticks=immediate(1)))
                command('wait',dict(ticks=1),True)
            elif op == 0x72:
                length = 3
                music=immediate(1)
                command('music.stop',{}) if music==255 else command('music.play',dict(asset=str(music)))
            elif op in (0x79,0x7a):
                length = 1
                resource='hp' if op==0x79 else 'ep'
                # Retail recovery restores all eleven records, including
                # characters currently outside the active party.
                effects.extend(dict(op='copy',path=['character_stats',str(i),resource],value_path=['character_stats',str(i),'max_'+resource]) for i in range(11))
            elif op == 0x7b:
                length=4
                flags=self.code[pc+3]
                amount=dict(value=struct.unpack_from('<h',self.code,pc+1)[0]) if flags&0x80 else dict(value_path=variable(self.word(pc+1)))
                destination=self.node_name(pc+length,stack)
                source=dict(field=self.field,actor=self.actor,pc=pc,callers=list(stack),bytes=self.code[pc:pc+length].hex())
                self.nodes[key]=dict(transitions=[dict(automatic=True,to=key+'.hp.0',source=source)])
                # US 800969fc uses masks {7,1,2,4}: all active slots or
                # one slot. Select its current member, never a baked party ID.
                for character in range(11):
                    node=key+'.hp.'+str(character)
                    following=key+'.hp.'+str(character+1) if character<10 else destination
                    path=['character_stats',str(character),'hp']
                    selected=dict(path=['party'],op='contains',value=character) if flags&3==0 else dict(path=['party',str((flags&3)-1)],value=character)
                    self.nodes[node]=dict(transitions=[dict(automatic=True,when=selected,effects=[dict(op='math',path=path,operator='sub',bits=32,signed=True,**amount)],to=node+'.clamp'),dict(automatic=True,to=following)])
                    # The source clamps before its u16 store; retain that order
                    # for negative operands and arithmetic wrap as well.
                    self.nodes[node+'.clamp']=dict(transitions=[dict(automatic=True,when=dict(path=path,op='lte',value=0),effects=[dict(op='set',path=path,value=1)],to=following),dict(automatic=True,effects=[dict(op='math',path=path,operator='bit_and',value=65535,bits=32,signed=False)],to=following)])
                queue.append((pc+length,stack))
                continue
            elif op == 0xfe and ex == 0xac:
                # 8008dd6c is opcode 7B for Gears: operand@2 (signed immediate
                # when byte@4 has 0x80, else a variable) is subtracted from the
                # u32 Gear HP (record +0x60) of the party slots chosen by masks
                # {7,1,2,4}[byte@4&3], never leaving it below 1 (8008dbf0).
                # A member whose Gear byte is 0xff is skipped.
                length=5;flags=self.code[pc+4]
                amount=dict(value=struct.unpack_from('<h',self.code,pc+2)[0]) if flags&0x80 else dict(value_path=variable(self.word(pc+2)))
                destination=self.node_name(pc+length,stack)
                source=dict(field=self.field,actor=self.actor,pc=pc,callers=list(stack),bytes=self.code[pc:pc+length].hex())
                self.nodes[key]=dict(transitions=[dict(automatic=True,to=key+'.gear_hp.0',source=source)])
                for character in range(11):
                    node=key+'.gear_hp.'+str(character)
                    following=key+'.gear_hp.'+str(character+1) if character<10 else destination
                    path=['character_stats',str(character),'gear_hp'];gear=['assigned_gears',str(character)]
                    selected=dict(path=['party'],op='contains',value=character) if flags&3==0 else dict(path=['party',str((flags&3)-1)],value=character)
                    self.nodes[node]=dict(transitions=[dict(automatic=True,when={'all':[selected,dict(path=gear,op='gte',value=0),dict(path=gear,op='ne',value=255)]},effects=[dict(op='math',path=path,operator='sub',bits=32,signed=True,**amount)],to=node+'.clamp'),dict(automatic=True,to=following)])
                    self.nodes[node+'.clamp']=dict(transitions=[dict(automatic=True,when=dict(path=path,op='lte',value=0),effects=[dict(op='set',path=path,value=1)],to=following),dict(automatic=True,to=following)])
                queue.append((pc+length,stack))
                continue
            elif op==0xfe and ex in (0xad,0xb4):
                # 80096b58 (fe ad) stores the u16 at +0x2b8 (HP), 80096c40
                # (fe b4) the one at +0x2bc (EP), of the character in party
                # slot byte@4 (80062590) into variable word@2; an empty slot
                # (ff) stores nothing.
                length=5;slot=self.code[pc+4]
                if slot>2:raise ValueError(f'Party resource query outside the three party slots at {pc:#x}')
                destination=variable(self.word(pc+2));following=self.node_name(pc+length,stack)
                source=dict(field=self.field,actor=self.actor,pc=pc,callers=list(stack),bytes=self.code[pc:pc+length].hex())
                self.nodes[key]=dict(transitions=[dict(automatic=True,when=dict(path=['party',str(slot)],value=character),effects=[dict(op='copy',path=destination,value_path=['character_stats',str(character),'hp' if ex==0xad else 'ep'])],to=following,source=source) for character in range(11)]+[dict(automatic=True,to=following,source=source)])
                queue.append((pc+length,stack));continue
            elif op in (0x7c,0x7e):
                # 80096f18 (7C) and 80097108 (7E) are the same routine: for the
                # slots of mask {7,1,2,4}[byte@3&3] they call 80096920, which adds
                # the amount to the member's u16 at +0x2bc (EP) and caps it at
                # +0x2be (max EP). The HP adder 80096844 has no caller in the US
                # build. Byte@3 bit 0x80 selects a signed immediate (8009cf78).
                length=4
                flags=self.code[pc+3]
                amount=dict(value=struct.unpack_from('<h',self.code,pc+1)[0]) if flags&0x80 else dict(value_path=variable(self.word(pc+1)))
                destination=self.node_name(pc+length,stack)
                source=dict(field=self.field,actor=self.actor,pc=pc,callers=list(stack),bytes=self.code[pc:pc+length].hex())
                self.nodes[key]=dict(transitions=[dict(automatic=True,to=key+'.ep.0',source=source)])
                for character in range(11):
                    node=key+'.ep.'+str(character)
                    following=key+'.ep.'+str(character+1) if character<10 else destination
                    path=['character_stats',str(character),'ep'];maximum=['character_stats',str(character),'max_ep']
                    selected=dict(path=['party'],op='contains',value=character) if flags&3==0 else dict(path=['party',str((flags&3)-1)],value=character)
                    self.nodes[node]=dict(transitions=[dict(automatic=True,when=selected,effects=[dict(op='math',path=path,operator='add',bits=16,signed=False,**amount)],to=node+'.cap'),dict(automatic=True,to=following)])
                    # The sum is stored as u16 before the unsigned comparison.
                    self.nodes[node+'.cap']=dict(transitions=[dict(automatic=True,when=dict(path=path,op='gt',value_path=maximum),effects=[dict(op='copy',path=path,value_path=maximum)],to=following),dict(automatic=True,to=following)])
                queue.append((pc+length,stack))
                continue
            elif op == 0x9a:
                length = 6 if immediate(1)==0 else 3
                command('camera.follow',dict(actor=str(self.player_actor),ticks=immediate(1)))
                command('camera.orbit_control',dict(enabled=True,step_radians=math.pi/4,ticks=8))
            elif op == 0x34:
                # US 80096214 resolves the current inventory stack and reads
                # its quantity, or zero when no matching stack exists.
                length=5
                operand=self.word(pc+1)
                selected=variable(operand) if not operand&0x8000 else ['entities',str(self.actor),'item_query']
                if operand&0x8000:set_value(selected,operand&0x7fff)
                effects.append(dict(op='copy',path=variable(self.word(pc+3)),value_path=['inventory'],index_path=selected,default=0))
            elif op == 0x8d:
                length=3
                target=self.node_name(pc+length,stack)
                source=dict(field=self.field,actor=self.actor,pc=pc,callers=list(stack),bytes=self.code[pc:pc+length].hex())
                if not self.word(pc+1)&0x8000:
                    # 8009640c reads the item through 800acdec. A variable item
                    # selects its stack and its bank's slot list at run time, the
                    # way 8C does when it gives one.
                    selected=variable(self.word(pc+1));scratch=['entities',str(self.actor),'item_count'];cursor=['entities',str(self.actor),'inventory_slot']
                    decrement=[dict(op='math',path=scratch,operator='sub',value=1,bits=8,signed=False),dict(op='copy',path=['inventory'],target_index_path=selected,value_path=scratch)]
                    self.nodes[key]=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=scratch,value_path=['inventory'],index_path=selected,default=0)],to=key+'.take',source=source)])
                    choices=[dict(automatic=True,when=dict(path=scratch,op='gt',value=1),effects=decrement,to=target)]
                    for category,_,_,capacity in XenogearsDisc.INVENTORY_BANKS:
                        prefix=key+f'.bank.{category}';slots=['inventory_slots',str(category)]
                        choices.append(dict(automatic=True,when={'all':[dict(path=scratch,value=1),dict(path=selected,op='gte',value=category*256),dict(path=selected,op='lt',value=(category+1)*256)]},effects=decrement+[dict(op='array_find',path=cursor,value_path=slots,needle_path=selected)],to=prefix))
                        self.nodes[prefix]=dict(transitions=[dict(automatic=True,when=dict(path=cursor,op='gte',value=0),effects=[dict(op='array_set',path=slots,index_path=cursor,value=-1)],to=target),dict(automatic=True,to=target)])
                    choices.append(dict(automatic=True,to=target));self.nodes[key+'.take']=dict(transitions=choices)
                    queue.append((pc+length,stack));continue
                item=immediate(1);path=['inventory',str(item)]
                # Retail only decrements an existing stack and removes its
                # item ID when the count reaches zero. Native inventory is
                # keyed by item ID, with zero representing an absent stack.
                cursor=['entities',str(self.actor),'inventory_slot'];category=item//256
                clear=[dict(op='add',path=path,value=-1),dict(op='array_find',path=cursor,value_path=['inventory_slots',str(category)],value=item)]
                self.nodes[key]=dict(transitions=[dict(automatic=True,when=dict(path=path,value=1),effects=clear,to=key+'.clear'),dict(automatic=True,when=dict(path=path,op='gt',value=1),effects=[dict(op='add',path=path,value=-1)],to=target,source=source),dict(automatic=True,to=target,source=source)])
                self.nodes[key+'.clear']=dict(transitions=[dict(automatic=True,when=dict(path=cursor,op='gte',value=0),effects=[dict(op='array_set',path=['inventory_slots',str(category)],index_path=cursor,value=-1)],to=target),dict(automatic=True,to=target)])
                queue.append((pc+length,stack))
                continue
            elif op==0x8b:
                length=5;operand=self.word(pc+1)
                selected=variable(operand) if not operand&0x8000 else ['entities',str(self.actor),'item_query']
                if operand&0x8000:set_value(selected,operand&0x7fff)
                scratch=['entities',str(self.actor),'item_count']
                effects.append(dict(op='copy',path=scratch,value_path=['inventory'],index_path=selected,default=0))
                branches=[(pc+length,dict(path=scratch,op='gt',value=0)),(self.word(pc+3),{})]
            elif op==0x8c:
                length=3;operand=self.word(pc+1)
                selected=variable(operand) if not operand&0x8000 else ['entities',str(self.actor),'item_query']
                if operand&0x8000:set_value(selected,operand&0x7fff)
                scratch=['entities',str(self.actor),'item_count'];following=self.node_name(pc+length,stack)
                effects.append(dict(op='copy',path=scratch,value_path=['inventory'],index_path=selected,default=0))
                self.nodes[key]=dict(transitions=[dict(automatic=True,effects=effects,to=key+'.give')])
                cursor=['entities',str(self.actor),'inventory_slot'];free=['entities',str(self.actor),'inventory_free']
                increment=[dict(op='math',path=scratch,operator='add',value=1,bits=8,signed=False),dict(op='copy',path=['inventory'],target_index_path=selected,value_path=scratch)]
                choices=[dict(automatic=True,when=dict(path=scratch,op='gte',value=99),to=following)]
                for category,_,_,capacity in XenogearsDisc.INVENTORY_BANKS:
                    prefix=key+f'.bank.{category}';slots=['inventory_slots',str(category)]
                    choices.append(dict(automatic=True,when={'all':[dict(path=selected,op='gte',value=category*256),dict(path=selected,op='lt',value=(category+1)*256)]},effects=[dict(op='set',path=cursor,value=0),dict(op='set',path=free,value=-1)],to=prefix))
                    self.nodes[prefix]=dict(transitions=[dict(automatic=True,effects=[dict(op='array_find',path=cursor,value_path=slots,needle_path=selected),dict(op='array_find',path=free,value_path=slots,value=-1)],to=prefix+'.match')])
                    self.nodes[prefix+'.match']=dict(transitions=[dict(automatic=True,when=dict(path=cursor,op='gte',value=0),effects=increment,to=following),dict(automatic=True,when=dict(path=free,op='gte',value=0),effects=[dict(op='array_set',path=slots,index_path=free,value_path=selected)]+increment,to=following),dict(automatic=True,to=following)])
                choices.append(dict(automatic=True,to=following));self.nodes[key+'.give']=dict(transitions=choices)
                queue.append((pc+length,stack));continue
            elif op in (0x8f,0x90):
                length=3;operand=self.word(pc+1)
                amount=dict(value=operand&0x7fff)
                if not operand&0x8000:
                    scratch=['entities',str(self.actor),'gold_operand']
                    effects.append(dict(op='copy',path=scratch,value_path=variable(operand),bits=16,signed=False))
                    amount=dict(value_path=scratch)
                # The native instruction clamps before storing currency. Never publish a negative or over-cap canonical balance.
                bounds=dict(maximum=9999999) if op==0x8f else dict(minimum=0)
                effects.append(dict(op='math',path=['gold'],operator='add' if op==0x8f else 'sub',bits=32,signed=True,**amount,**bounds))
                following=self.node_name(pc+length,stack)
                self.nodes[key]=dict(transitions=[dict(automatic=True,effects=effects,to=following)])
                queue.append((pc+length,stack));continue
            elif op==0x8e:
                length=7
                amount=struct.unpack_from('<I',self.code,pc+1)[0]
                branches=[(pc+length,dict(path=['gold'],op='gte',value=amount)),(self.word(pc+5),{})]
            elif op==0x59 or (op==0xfe and ex==0x01):
                length = 1 if op==0x59 else 2
                command('actor.steer',dict(actor=str(self.actor),period=16,turn_radians=math.pi/4,turn_probability=0.25 if op==0x59 else 1.0,stop_when_straight=op==0x59))
                command('wait',dict(ticks=1),True)
            elif op == 0x20:
                length = 3
                # Retail US 8009e10c replaces these six source bits. The old
                # gravity/elevation labels were guesses; preserve the actual flags.
                operand=self.word(pc+1);target=['entities',str(self.actor),'flags0']
                clear=dict(op='math',path=target,operator='bit_and',value=~0x080000bc,bits=32,signed=False)
                if operand&0x8000:
                    value=operand&0x7fff
                    flags=((value&1)<<7)|((value&4)<<3)|((value&8)<<1)|((value&16)>>1)|((value&32)>>3)|((value&64)<<21)
                    effects.extend([clear,dict(op='math',path=target,operator='bit_or',value=flags,bits=32,signed=False)])
                else:
                    source=['unsigned_vars',variable(operand)[1]];mapping=((1,0x80),(4,0x20),(8,0x10),(16,8),(32,4),(64,0x08000000))
                    self.nodes[key]=dict(transitions=[dict(automatic=True,effects=[clear],to=key+'.flags.0')])
                    for index,(mask,flag) in enumerate(mapping):
                        following=key+'.flags.'+str(index+1) if index+1<len(mapping) else self.node_name(pc+length,stack)
                        self.nodes[key+'.flags.'+str(index)]=dict(transitions=[dict(automatic=True,when=dict(path=source,op='mask',value=mask),effects=[dict(op='math',path=target,operator='bit_or',value=flag,bits=32,signed=False)],to=following),dict(automatic=True,to=following)])
                    queue.append((pc+length,stack));continue
            elif op == 0x9d:
                length = 4
                command('camera.scale', dict(value=immediate(1)/4096, ticks=self.code[pc + 3]))
            elif op==0xcf:
                length=5
                for name,value in zip(('x','y','width','height'),(self.code[pc+1]*2,self.code[pc+2],(self.code[pc+3]*3)&255,self.code[pc+4])):set_value(['entities',str(self.actor),'dialogue_style',name],value)
            elif op == 0xd0:
                # 8009cee0 reads all five operands through 800acdec: x and y are
                # halfword stores, the width is three times the operand in a byte,
                # the height a byte and the flags a word.
                length = 11;style=['entities',str(self.actor),'dialogue_style']
                if all(self.word(pc+i)&0x8000 for i in (1,3,5,7,9)):
                    values = [immediate(i) for i in (1,3,5,7,9)]
                    values[2]=(values[2]*3)&255;values[3]&=255
                    set_value(style,dict(zip(['x','y','width','height','flags'],values)))
                else:
                    for offset,name,conversion in ((1,'x',{}),(3,'y',{}),(5,'width',dict(scale=3,bits=8,signed=False)),(7,'height',dict(bits=8,signed=False)),(9,'flags',{})):
                        operand=self.word(pc+offset)
                        if operand&0x8000:set_value(style+[name],((operand&0x7fff)*3)&255 if name=='width' else (operand&0x7fff)&255 if name=='height' else operand&0x7fff)
                        else:effects.append(dict(op='copy',path=style+[name],value_path=variable(operand),**conversion))
            elif op == 0xf4:
                length = 2
                if self.code[pc+1]:set_value(['entities',str(self.actor),'dialogue_style'],dict(x=0,y=0,width=0,height=0,flags=0))
                else:command('dialogue.close',dict(actor=str(self.actor)))
                command('wait',dict(ticks=1),True)
            elif op in (0xd2, 0xf5, 0xfc,0xd4):
                length = 5 if op in (0xfc,0xd4) else 4
                index = self.word(pc + (2 if op in (0xfc,0xd4) else 1))
                if index >= len(self.dialogs):
                    # 80033728 does not compare the index with the table's count;
                    # the decoder follows the bytes retail reads while they stay in
                    # the block (fields 488 and 722 hold such debug leftovers).
                    if self.dialog_block is None:raise ValueError(f'Missing dialogue {index} at {pc:#x}')
                    try:message = messages(self.dialog_block,overflow=index)
                    except ValueError as error:raise ValueError(f'{error} (at {pc:#x})') from None
                else:message = self.dialogs[index]
                args = dict(actor=str(self.actor),message=message,mode=3 if op==0xf5 else 0,flags=self.code[pc+length-1])
                if op in (0xfc,0xd4):
                    anchor = self.code[pc+1]
                    args.update(anchor=str(self.actor if anchor==0xfb else self.player_actor if anchor==0xff else anchor),copy_portrait=op==0xfc)
                command('dialogue.open', args)
                commands[-1]['args_from'] = dict(style=['entities',str(self.actor),'dialogue_style'])
                if 'variants' in args['message']:commands[-1]['args_from']['message']=['unsigned_vars','28']
                registers=sorted({token['register'] for token in message.get('tokens',()) if token['type']=='number'})
                if registers:
                    # 8009c5a8 -> 8007f8dc copies script variables 16, 18, 1a and 1c (800a3018, signed or
                    # unsigned by the variable's flag) into window words +70..+7c as the window opens; the
                    # number controls format those words, so later variable writes do not reach the text.
                    # Each name variant (0F04, word +80) keeps the same number controls.
                    for register in registers:commands[-1]['args_from'][f'number{register}']=variable(0x16+2*register)
            elif op == 0x9c:
                length = 1
                command('dialogue.wait', dict(actor=str(self.actor)), True)
                completion_mutations.append(dict(op='copy',path=variable(0x14),scope='facts',value_path=['choice']))
            elif op == 0xfe and ex in (0x0d, 0x0e, 0x54, 0x8e):
                length = {0x0d: 4, 0x0e: 6, 0x54: 2, 0x8e: 6}[ex]
                if ex == 0x0d:
                    operand = self.word(pc+2)
                    if not operand&0x8000:
                        portrait_args=dict(actor=str(self.actor))
                        if self.sprite_bank_count is not None:
                            from .text import DialoguePortraitImporter
                            portrait_args['characters']=list(range(12 if operand in (0x3e,0x40,0x42) else len(DialoguePortraitImporter.mapping)))
                        command('dialogue.portrait',portrait_args,bindings=dict(character=variable(operand)))
                        portrait = None
                    else:portrait = operand&0x7fff
                    if portrait==0xfc:portrait=-1
                    elif portrait in (0xfd,0xfe,0xff):
                        slot=portrait-0xfd
                        if self.party is None:raise ValueError('Party portrait requires a verified party context.')
                        portrait=self.party[slot] if slot<len(self.party) else -1
                    if portrait is not None:command('dialogue.portrait', dict(actor=str(self.actor), **(dict(clear=True) if portrait<0 else dict(character=portrait))))
                elif ex == 0x0e:
                    command('music.fade', dict(volume=immediate(2) / 127, ticks=immediate(4)))
                elif ex == 0x54:
                    # 80093b10 also sets 800b21d0 (menu disabled) and 800b21d1
                    # (compass hidden).
                    set_value(['encounters_enabled'],False)
                    set_value(['menu_disabled'],True)
                    command('control.enabled', dict(enabled=False))
                    command('compass.visible',dict(enabled=False))
                else:
                    command('camera.bounds_padding', dict(x=immediate(2), z=immediate(4)))
            elif op in (0x35, 0x3e):
                length = 6
                dest = variable(self.word(pc + 1))
                value = self.word(pc + 3)
                if self.code[pc + 5] & 0x40:
                    effects.append(dict(op='set' if op == 0x35 else 'bit_and', path=dest, value=value))
                elif op == 0x35:
                    effects.append(dict(op='copy', path=dest, value_path=variable(value)))
                else:
                    # 8009d5b8 ANDs the destination with the 8009cfbc operand: a
                    # variable when byte@5 bit 0x40 is clear.
                    target=self.word(pc+1)
                    effects.append(dict(op='math',path=dest,operator='bit_and',value_path=variable(value),bits=16,signed=not bool(self.source[target//16] & (1<<((target//2)%8)))))
            elif op==0x33:
                length=1
                set_value(['input','accumulated'],0)
            elif op==0x1e:
                length=1
                effects.extend([dict(op='math',path=['entities',str(self.actor),'flags0'],operator='bit_and',value=-0x40001,bits=32,signed=False),dict(op='math',path=['entities',str(self.actor),'flags0'],operator='bit_or',value=0x400000,bits=32,signed=False)])
                set_value(['entities',str(self.actor),'forced_elevation'],0)
                effects.append(dict(op='copy',path=['entities',str(self.actor),'base_height'],value_path=['entities',str(self.actor),'position','y']))
            elif op==0xfe and ex==0xda:
                # 80093790 stores 1 in the menu argument byte 80059171, raises
                # menu request 6 (800adb64) and yields. The menu dispatcher
                # loads file 2603 (menu directory +11, a copy of 2597) and
                # exe 8001c578 (jump table 800183bc[5]) runs 801c57a4: it sets
                # 80059171 to 1 again and asks menu text 0x7d..0x7f ("Save?",
                # "No / Yes", 801cacf8 -> 801d2f4c draws three rows). The
                # chooser 801caa38 starts on the right entry (0x143) and
                # returns 1 for the left one. Left (No) or cancel (801ea8fc)
                # asks 0x80..0x82 ("Are you sure you / don't need to save?",
                # "Yes / No"): left there skips saving, anything else opens
                # File in save mode (801c531c with 801e96a4/a5 set). Field 612
                # follows it with fe 87 and its field change. The prompt is
                # the save-point menu (menu argument 1) behind the two
                # questions; compile_disc_field installs their retail text.
                length=2
                set_value(['menu_open'],True)
                command('game.menu',dict(mode=1,save_prompt=dict(question=0x7d,confirmation=0x80)),True)
                completion_mutations.append(dict(op='set',path=['menu_open'],value=False))
            elif op==0xfe and ex==0x55:
                length=2
                set_value(['menu_open'],True)
                command('game.menu',{},True,dict(mode=['menu_mode']))
                completion_mutations.append(dict(op='set',path=['menu_open'],value=False))
            elif op==0xfe and ex==0x59:
                length=4;merchant=immediate(2)&255
                if merchant>=40:raise ValueError('Invalid original merchant stock selector.')
                set_value(['menu_open'],True)
                command('shop.open',dict(merchant=merchant),True)
                completion_mutations.append(dict(op='set',path=['menu_open'],value=False))
            elif op==0xfe and ex==0x5a:
                length=4;merchant=immediate(2)&255
                if merchant>=30:raise ValueError('Invalid original Gear merchant stock selector.')
                # 80093a04 stores the merchant in the menu parameter byte (80059171) and requests
                # menu 5; it does not write the fe 99 word (800b236c) the main menu and fe 55 read.
                set_value(['menu_open'],True)
                command('gear_shop.open',dict(merchant=merchant),True)
                completion_mutations.append(dict(op='set',path=['menu_open'],value=False))
            elif op==0xfe and ex==0x56:
                # 80093930 stores operand@2 (800acdec) in variable 2 and its
                # saved copies ([8005a39c]+0x1932/+0x2320), raises menu request
                # 1 (800adb64) and yields. Overlay 2598 (dirs[16]+4, base
                # 801c5000) is the party organisation screen; on return
                # 8007a300 reloads the party it left at [8005a39c]+0x1d34.
                length=4;operand=self.word(pc+2)
                if operand&0x8000:set_value(variable(2),operand&0x7fff);set_value(['saved_entry'],operand&0x7fff)
                else:
                    effects.append(dict(op='copy',path=variable(2),value_path=variable(operand)))
                    effects.append(dict(op='copy',path=['saved_entry'],value_path=variable(operand),bits=16,signed=False))
                set_value(['menu_open'],True)
                command('party.organize',{},True)
                completion_mutations.append(dict(op='set',path=['menu_open'],value=False))
            elif op==0xfe and ex==0xcf:
                # 80093888 records the pending field change exactly as opcode
                # 98 does (80092f44, entry@4 into variable 2, field@2 into
                # 8004f34c), then raises the same menu request 1. The party is
                # organised first and the field change follows its return.
                args,bindings={},{}
                for name,offset in (('field',2),('entry',4)):
                    operand=self.word(pc+offset)
                    if operand&0x8000:args[name]=operand&0x7fff
                    else:bindings[name]=variable(operand)
                source=dict(field=self.field,actor=self.actor,pc=pc,callers=list(stack),bytes=self.code[pc:pc+6].hex())
                self.nodes[key]=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=['menu_open'],value=True)],commands=[dict(type='party.organize',args={},**{'await':True})],to=key+'.organize',source=source)])
                self.nodes[key+'.organize']=dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',self.id]),effects=[dict(op='set',path=['menu_open'],value=False)],to=key+'.change')])
                self.nodes[key+'.change']=dict(transitions=[dict(automatic=True,effects=[],commands=[dict(type='field.change',args=args,**({'args_from':bindings} if bindings else {}),**{'await':True})],end='handoff',source=source)])
                continue
            elif op==0xfe and ex==0x58:
                # 80093824 stores operand@2 in 80059171, raises menu request 3
                # and yields. Overlay 2600 (dirs[16]+6, base 801c5000) edits
                # name slot n of the 31 twenty-byte names at [8005a39c]+0:
                # 0..10 characters, 11..30 Gears.
                length=4;index=immediate(2)&255
                if index>=31:raise ValueError('Invalid original name slot.')
                set_value(['menu_open'],True)
                command('name.entry',dict(index=index),True)
                completion_mutations.append(dict(op='set',path=['menu_open'],value=False))
            elif op==0xfe and ex==0x87 and not self.title:
                length=2
                join_condition=dict(path=['menu_open'],value=False)
            elif op in (0x36, 0x37, 0x3c):
                length = 3
                effects.append(dict(op='add' if op == 0x3c else 'set', path=variable(self.word(pc + 1)), value=0 if op == 0x37 else 1))
            elif op in (0x31,0x32):
                length = 5
                branches = [(pc + length, dict(path=['input', 'buttons' if op==0x31 else 'accumulated'], op='mask', value=self.word(pc + 1))), (self.word(pc + 3), {})]
                if self.field == 4 and self.word(pc+1) == 32:
                    # Native content hint follows the actual authored gate;
                    # source timing and controller conditions remain intact.
                    branches[0][1]['_prompt_visible'] = False
                    branches[1][1]['_prompt_visible'] = True
            elif op == 0xe2:
                # 80096150 -> 800960e4 continues only while the held pad word
                # 800afe9c (the word 31 masks) equals raw word@1 exactly;
                # otherwise it jumps to word@3.
                length = 5
                branches = [(pc + length, dict(path=['input', 'buttons'], value=self.word(pc + 1))), (self.word(pc + 3), {})]
            elif op == 0x26:
                length = 3
                operand=self.word(pc+1)
                if operand&0x8000:command('wait',dict(ticks=(operand&0x7fff)+1),True)
                else:
                    duration=['entities',str(self.actor),'query_coordinate']
                    effects.extend([dict(op='copy',path=duration,value_path=variable(operand),bits=16,signed=False),dict(op='add',path=duration,value=1)])
                    command('wait',{},True,bindings=dict(ticks=duration))
            elif op in (0xb3, 0xb4):
                length = 3
                command('screen.fade', dict(direction='in' if op == 0xb3 else 'out', ticks=immediate(1)))
            elif op == 0x75:
                length = 3
                if self.title:
                    # The title field's only music instruction is `75 ff 80` in front of its menu: 8008f76c stops
                    # the piece that plays (8001b66c). Nothing plays after a boot; after a lost battle it is the
                    # piece the field start selected for result 1 (8007908c).
                    if immediate(1)!=255:raise ValueError('The title field starts no music of its own.')
                    command('music.stop',{})
                else:
                    music=immediate(1)
                    command('music.stop',{}) if music==255 else command('music.play',dict(asset=str(music)))
            elif op == 0xac:
                length = 4
                kind = self.code[pc + 1]
                value = self.word(pc + 2)
                if not self.title:
                    if kind&15 not in (0,1):raise ValueError(f'Invalid camera interpolation component at {pc:#x}')
                    args=dict(component='target' if kind&15==0 else 'eye',snap_start=bool(kind&0x80))
                    if value&0x8000:args['ticks']=value&0x7fff
                    command('camera.interpolate',args,bindings=None if value&0x8000 else dict(ticks=variable(value)))
            elif op in (0x61, 0x63, 0x65, 0xa3):
                length = 8
                if self.title:
                    set_value(['presentation', f'camera_{op:02x}'], list(struct.unpack_from('<3h', self.code, pc + 1)))
                else:
                    component = 'target' if op in (0x61, 0x63) else 'eye'
                    role = 'start' if op in (0x61, 0x65) else 'end'
                    path = ['presentation', 'camera', component, role]
                    flags = self.code[pc + 7]
                    for axis, offset, mask, scale in [('x',1,0x80,1/64),('z',3,0x40,1/64),('y',5,0x20,-1/64)]:
                        if flags & mask:set_value(path + [axis], struct.unpack_from('<h', self.code, pc + offset)[0] * scale)
                        else:effects.append(dict(op='copy', path=path + [axis], value_path=variable(self.word(pc + offset)), scale=scale))
                    commands.append(dict(type='camera.point', args=dict(component=component, role=role), args_from=dict(position=path)))
            elif op == 0x9b:
                length = 5
                args,bindings = dict(quantum=1/64,fraction_bits=16,invert_y=True),{}
                for name,offset in [('target',1),('eye',3)]:
                    operand=self.word(pc+offset)
                    if operand&0x8000:args[name]=max(1,operand&0x7fff)
                    else:bindings[name]=variable(operand)
                # The title uses a raster, not the field's 3D camera. Preserve
                # this source node and timing without emitting an unconsumed command.
                if not self.title:command('camera.response',args,bindings=bindings)
            elif op in (0x2a,0x2b):
                length=1
                if self.title:set_value(['presentation',f'controller_{op:02x}'],True)
                else:command('actor.interaction',dict(actor=str(self.actor),enabled=op==0x2b))
            elif op == 0xc6:
                # Noah's OP_INCREASE_FIELD_EXECUTION_MAX_CYCLES only raises the
                # original interpreter's instruction allowance. WoL executes
                # the compiled flow directly; this is not mutable scene state.
                length = 1
            elif op == 0xbc:
                length = 1
                if not self.title:
                    # OP_INIT_ENTITY_SCRIPT creates the source's auxiliary sprite
                    # controller even for model actors, then synchronizes its pose.
                    # WoL already owns one native pose and a prepared drawing bank;
                    # retain the two observable flag changes, without a dummy sprite
                    # or a second transform that would need synchronization.
                    for bank,mask in [('flags0',0x100),('flags4',0x800)]:
                        effects.append(dict(op='math',path=['entities',str(self.actor),bank],operator='bit_or',value=mask,bits=32,signed=False))
            elif op==0xfe and ex==0x6d:
                # 8008fb28 only refreshes the snapshot registers: 800af938 = heading
                # 800af9e6, 800af936 = pitch 800af9fc, 800af930 = (distance 800af9f8 *
                # zoom 800af9fe) >> 12, and resets 800af93a to 0x1000.
                length=2
                for name in ('heading','pitch','distance'):effects.append(dict(op='copy',path=['presentation','camera','snapshot',name],value_path=['presentation','camera','follow',name]))
            elif op == 0x99:
                length = 1
                if not self.title:
                    # 8008fb98 takes the same snapshot as FE 6D before entering script mode.
                    for name in ('heading','pitch','distance'):effects.append(dict(op='copy',path=['presentation','camera','snapshot',name],value_path=['presentation','camera','follow',name]))
                    command('camera.response',dict(target=12,eye=12,quantum=1/64,fraction_bits=16,invert_y=True))
                    command('camera.script',dict(enabled=True))
                    command('camera.orbit_control',dict(enabled=False))
            elif op == 0x5b:
                length = 1
                set_value(['presentation', 'controller_5b'], True)
            elif op == 0xfe and ex == 0xe0:
                length=3
                set_value(['pause_disabled'],bool(self.code[pc+2]))
            elif op == 0xfe and ex == 0x80:
                length=16
                x,y,width,height,palette,depth,turns=(self.word(pc+offset) for offset in range(2,16,2))
                width=max(1,width)
                if depth>2 or width>2048 or height>512:raise ValueError('Invalid source panorama geometry.')
                if not self.title and height>0:command('background.texture',dict(asset=f'field.panorama.{x}.{y}.{width}.{height}.{palette}.{depth}',origin=[x,y],size=[width,height],palette=[0,palette],depth=depth,turns=struct.unpack('<h',struct.pack('<H',turns))[0]))
            elif op == 0xfe and ex == 0x81:
                length=9;flags=self.code[pc+8];args={};bindings={}
                for offset,name,mask,scale in ((4,'distance',0x40,1/64),(6,'height',0x20,-1/64)):
                    if flags&mask:args[name]=struct.unpack_from('<h',self.code,pc+offset)[0]*scale
                    else:bindings[name]=variable(self.word(pc+offset));args[name+'_scale']=scale
                if not self.title:command('background.anchor',args,bindings=bindings or None)
            elif op == 0xfe and ex == 0x82:
                length=26;args={};bindings={}
                for offset,name in enumerate(('top_red','top_green','top_blue','middle_red','middle_green','middle_blue','bottom_red','bottom_green','bottom_blue')):
                    operand=self.word(pc+2+offset*2)
                    if operand&0x8000:args[name]=operand&255
                    else:bindings[name]=variable(operand)
                if self.title:
                    # Field490's all-black geometry sits behind the installed
                    # title raster. Its width control is 256, not zero. The
                    # raster owns this background; it has no field panorama.
                    if bindings or any(args.values()):raise ValueError('A colored title gradient requires a matching title raster.')
                else:
                    # 800274cc scales textured panorama quads with camera
                    # distance. The gradient's projected anchors are independent.
                    for name,offset,component in (('panorama_distance_step',22,'g'),('panorama_distance_offset',24,'b')):
                        operand=self.word(pc+offset)
                        if operand&0x8000:args[name]=(operand&0x7fff)/64
                        else:
                            path=['entities',str(self.actor),'query_color',component]
                            effects.append(dict(op='copy',path=path,value_path=variable(operand),scale=1/64));bindings[name]=path
                    operand=self.word(pc+20)
                    if operand&0x8000:args['lower_anchor_scale']=(operand&0x7fff)/256
                    else:bindings['lower_anchor_scale']=variable(operand);args['lower_anchor_scale_factor']=1/256
                    command('background.colors',args,bindings=bindings or None)
            elif op == 0xfe and ex == 0x52:
                length=2
                if not self.title:command('compass.visible',dict(enabled=False))
            elif op == 0xfe and ex == 0x51:
                # 80093bfc clears 800b21d1, the byte fe 52 (80093c20) sets; the
                # compass draw at 80074360/80074488 is skipped while it is set.
                length=2
                if not self.title:command('compass.visible',dict(enabled=True))
            elif op == 0xfe and ex in (0x4f,0x50):
                # 80093bb0 clears and 80093bd4 sets 800b21d0. 80078a5c skips the
                # menu button's request (0x80) and 80079a18 refuses to open the
                # main menu while the byte is set. Scripted menus ignore it.
                length=2
                set_value(['menu_disabled'],ex==0x50)
            elif op == 0xfe and ex == 0x86:
                length=3
                set_value(['presentation','field_86'],list(self.code[pc+2:pc+length]))
            elif op == 0xfe and ex in (0x16,0x74):
                # US field overlay 8008c7d8 frees only the actor's temporary
                # animation upload buffer and clears its allocation flag.
                # Native immutable sprite banks are owned by the field scene.
                # FE74 only prints a variable in the source debug overlay.
                length = 2 if ex==0x16 else 4
            elif op == 0xfe and ex == 0xcd:
                length = 4
                set_value(variable(self.word(pc + 2)), 1)
            elif op == 0xfe and ex == 0x57:
                length = 2
                command('menu.open', dict(timeout_ticks=601, timeout_facts=dict(menu_result=1)), True)
            elif op == 0xfe and ex in (0x61, 0x87):
                length = 2
                if ex == 0x61 and pc >= 20 and self.code[pc-20:pc-18] == b'\xfe\x67':
                    # 8008e9f8 yields (pc-1) until 800adb7c is set, which the
                    # movie loop does once the stream runs (800a7e54), then
                    # clears it and yields once more. After fe 60 the awaited
                    # movie has ended with the flag set; after fe 67 the
                    # field runs on, so this waits for the texture movie.
                    command('textures.movie_wait', dict(until='started'), True)
                # Otherwise the preceding movie/menu command owns its completion barrier.
            elif op == 0xfe and ex == 0xa0:
                length=13;flags=self.code[pc+12]
                if flags&0xf8!=0xf8:raise ValueError(f'Dynamic movie parameters at {pc:#x}')
                # 8008ea58 stores five signed immediates (8009cf78.. with byte@12's
                # 0x80..0x08) at 800c3a20/2a/2c/2e/38. 800a7290 reads the sector
                # offset 800c3a2a back unsigned (lhu), so field 42's 36000..60000
                # are ordinary offsets. The fifth value (800c3a38) is not fe 60's
                # mode (800c3a30): unless it is 0xff, 80085788 loads sound set
                # index 0x115+n of directory 0x1c and 80085678 plays cue list n
                # of the table at 800ae060 against the movie frame; the catalog
                # pass (bind_movie_cues) installs that list.
                resource,offset,first,final,cue_list=struct.unpack_from('<hH3h',self.code,pc+2)
                if resource<0 or first<1 or final<first or not 0<=cue_list<=0xff:raise ValueError('Invalid movie frame range.')
                command('movie.play',dict(asset=f'fmv/{resource+2}.{first}-{final}',file_number=resource+2,sector_offset=offset,first_frame=first,frames=final,**(dict(cue_list=cue_list) if cue_list!=0xff else {}),skippable=False),True)
            elif op == 0xfe and ex == 0x60:
                length = 10
                values = [self.word(pc + i) for i in (2, 4, 6, 8)]
                if any(not value & 0x8000 for value in values):
                    raise ValueError(f'Dynamic movie parameters at {pc:#x}')
                resource, offset, frames, mode = [value & 0x7fff for value in values]
                if mode&15 not in (1,2) or offset!=0:raise ValueError(f'Unsupported movie presentation parameters at {pc:#x}')
                command('movie.play',dict(asset='opening_movie' if (resource,mode)==(13,130) else f'fmv/{resource+2}.1-{frames}',file_number=resource+2,first_frame=1,frames=frames,mode=mode,skippable=bool(mode&0x80)),True)
            elif op == 0xfe and ex == 0x85:
                length = 4
                effects.append(dict(op='copy', path=variable(self.word(pc + 2)), value_path=['presentation', 'movie_frame']))
            elif op == 0xfe and ex == 0x83:
                length = 4
                command('game.handoff', dict(mode=immediate(2)))
                terminal = True
            elif op==0x94:
                # 800945d4 zeroes the clock's frame counter (8004f318), stops
                # it (mode 8004f328 = 0xff) and writes variable 10 =
                # (operand@1 & 0xff) << 8 | (operand@3 & 0xff): minutes and
                # seconds. Both operands use 800acdec. 800a325c steps the
                # variable every 31st field frame unless mode bit 0x80 is set.
                length=5
                set_value(['clock','ticks'],0);set_value(['clock','mode'],0xff)
                minutes,seconds=self.word(pc+1),self.word(pc+3)
                if minutes&0x8000 and seconds&0x8000:set_value(variable(10),(minutes&0xff)<<8|seconds&0xff)
                else:
                    high=['entities',str(self.actor),'query_value'];low=['entities',str(self.actor),'query_coordinate']
                    for path,operand in ((high,minutes),(low,seconds)):
                        effects.append(dict(op='set',path=path,value=operand&0x7fff) if operand&0x8000 else dict(op='copy',path=path,value_path=variable(operand)))
                        effects.append(dict(op='math',path=path,operator='bit_and',value=255,bits=32,signed=False))
                    effects.append(dict(op='math',path=high,operator='shift_left',value=8,bits=32,signed=False))
                    effects.append(dict(op='math',path=high,operator='bit_or',value_path=low,bits=32,signed=False))
                    effects.append(dict(op='copy',path=variable(10),value_path=high))
            elif op==0x95:
                # 80094650 stores byte@1 as the clock mode: bit 0x80 stops
                # the clock and bit 0x04 counts down (800a32dc, 800a3304).
                length=2
                set_value(['clock','mode'],self.code[pc+1])
            elif op==0x96:
                # 8009468c zeroes the frame counter and stops the clock.
                length=1
                set_value(['clock','ticks'],0);set_value(['clock','mode'],0xff)
            elif op==0xfe and ex==0xb5:
                # 80087fa4 increments 800b2348. While it is nonzero the party
                # walk 8009aee0 (fe 23 / fe 24) places each member straight on
                # its destination through 8009e574 instead of walking there.
                length=2
                effects.append(dict(op='math',path=['party_move_instant'],operator='add',value=1,bits=16,signed=False))
            elif op==0xfe and ex==0x9e:
                # 8008efe4 passes four 800acdec operands (x, y, width, height)
                # to 80071f64, which stores them as the clip rectangle of both
                # draw environments (the second at y + 0x100).
                length=10
                args=dict(rectangle=[0,0,0,0]);bindings={}
                for index,name in enumerate(('x','y','width','height')):
                    operand=self.word(pc+2+index*2)
                    if operand&0x8000:args['rectangle'][index]=operand&0x7fff
                    else:bindings[name]=variable(operand)
                command('screen.clip',args,bindings=bindings or None)
            elif op==0xfe and ex==0x05:
                # 80095cc4 continues when the walkmesh layer (entity +0x10) of
                # the actor selected by byte@2 equals the 800acdec operand@3;
                # it jumps to word@5 otherwise, and when 8009cdb4 resolves a
                # party selector (ff/fe/fd) to an empty slot.
                length=7;selector=self.code[pc+2];operand=self.word(pc+3);jump=self.word(pc+5)
                expected=dict(value=operand&0x7fff) if operand&0x8000 else dict(value_path=variable(operand))
                layer=lambda actor:dict(path=['entities',str(actor),'walkmesh_layer'],op='eq',**expected)
                if selector in (0xfd,0xfe,0xff):
                    following=self.node_name(pc+length,stack);slot=['party_actors',str(0xff-selector)]
                    source=dict(field=self.field,actor=self.actor,pc=pc,callers=list(stack),bytes=self.code[pc:pc+length].hex())
                    self.nodes[key]=dict(transitions=[dict(automatic=True,when={'all':[dict(path=slot,value=actor),layer(actor)]},to=following,source=source) for actor in range(self.actors)]+[dict(automatic=True,to=self.node_name(jump,stack),source=source)])
                    queue.extend([(pc+length,stack),(jump,stack)]);continue
                actor=self.actor if selector==0xfb else selector
                if actor>=self.actors:raise ValueError(f'Unresolved walkmesh-layer actor {actor:#x} at {pc:#x}')
                branches=[(pc+length,layer(actor)),(jump,{})]
            elif op==0xfe and ex==0x39 or op==0x7f:
                # Both registers belong to the surface push of 80082620: a
                # body on a walkmesh triangle whose material has bit 0x8000
                # (grounded) or 0x4000 (jumping) is carried at the speed and
                # direction its material selects (800826cc -> 8007b614).
                # fe 39 (8008d230) stores the 800acdec operand@2 as the signed
                # 12-bit fixed speed scale 800b218c (0x1000 on field entry,
                # 800709ec; 8007b614 is its only reader). 7f (80095300) stores
                # the 800acdec operand@1 at 800b2178 (zero on field entry,
                # 80070ad0), which 800826b4 adds to the material's 12-bit
                # direction. Neither touches pad walking.
                length,offset,name=(4,2,'scale') if op==0xfe else (3,1,'heading')
                operand=self.word(pc+offset);path=['presentation','surface_push',name]
                effects.append(dict(op='set',path=path,value=operand&0x7fff) if operand&0x8000 else dict(op='copy',path=path,value_path=variable(operand)))
            elif op==0xfe and ex==0xd9:
                # 80087a7c stores byte@2 at 800b2354 (zero on field entry,
                # 800708f0). While it is nonzero the pad controller 8009f914
                # reads its walk heading from the table at 800adf88 instead of
                # 800adf68: the same sixteen d-pad entries turned by 0x800, so
                # the controlled body walks away from every pressed direction.
                length=3
                set_value(['input','reversed'],self.code[pc+2])
            elif op==0xfe and ex==0xb6:
                # 80087e98 hands pad control to the actor selected by byte@2
                # (8009cdb4: ff/fe/fd the party slots' actors, fb the running
                # actor; an empty slot does nothing). It stores the actor at
                # 800b226c (controlled body) and 800b233e (followed by the
                # camera), clears flags0 0x01004000 of every actor and sets
                # 0x4000 on the new one. 800b234e (target is not party slot
                # 0's actor) is only written in the field program.
                length=3;selector=self.code[pc+2]
                control=lambda target:[dict(type='actor.control',args=dict(actor=str(target)),**{'await':False})]
                if selector in (0xfd,0xfe,0xff):
                    following=self.node_name(pc+length,stack)
                    self.nodes[key]=dict(transitions=[dict(automatic=True,when=dict(path=['party_actors',str(0xff-selector)],value=target),commands=control(target),to=following) for target in range(self.actors)]+[dict(automatic=True,to=following)])
                    queue.append((pc+length,stack));continue
                target=self.actor if selector==0xfb else selector
                if target>=self.actors:raise ValueError(f'Unresolved controlled actor {target:#x} at {pc:#x}')
                commands.extend(control(target))
            elif op==0xfe and ex==0xd1:
                # 8008754c sets bit 0x4000 of [8005a39c]+22b6 (clear in the New
                # Game image). The Result routines read it: 801e403c lets AP
                # per turn pass 6 and the deathblow unlock walk go past its
                # seventh entry only while it is set.
                length=2
                set_value(['advanced_deathblows'],True)
            elif op==0xfe and ex==0xae:
                # 80096af4 stores three 800acdec operands: enable@2 at
                # 800b2344, animation@4 at 800b2346 (3 on field entry,
                # 8007067c; 800708b0 clears the enable) and ticks@6 at
                # 800b2340, and clears the counter 800b2342; length 8.
                # Enabled, the pad controller (8009f848) starts a launch on
                # each press of 0x80 once the counter is zero, without the
                # airborne (flags0 0x1800) test of the ordinary jump: it sets
                # flags0 0x800, entity+e8 = 0xff so the pose restarts, and
                # reloads the counter with `ticks`; the counter drops by one
                # every frame (8009f8f8). The mover (80083034) poses the body
                # with `animation` instead of 3 and leaves the forward speed
                # to that animation's a0/a5. Fields 496-500 and 503 issue
                # (1, 4, 16) on sprite Gear bodies (5c), whose installed bank
                # carries animation 4 as `locomotion.launches`. The runtime
                # owner is the pad controller of `actor.update`.
                length=8
                for name,offset in (('enabled',2),('animation',4),('ticks',6)):
                    operand=self.word(pc+offset)
                    if operand&0x8000:set_value(['input','boost',name],operand&0x7fff)
                    else:effects.append(dict(op='copy',path=['input','boost',name],value_path=variable(operand)))
                set_value(['input','boost','counter'],0)
            elif op==0xfe and ex==0xaf:
                # 8008800c: flag byte@12 marks literal operands (0x80 slot@2,
                # 0x40 bone@4, 0x20/0x10/0x08 x@6/y@8/z@10). 801e72cc copies
                # the matrix of that bone of the mecha rig slot (bone 0 is the
                # body root); RotTrans (8004a54c) of the local point through it
                # gives the world point written to variables @13/@15/@17.
                length=19;flags=self.code[pc+12]
                if flags&0xc0!=0xc0:raise ValueError(f'Field{self.field} {pc:#x}: unimplemented variable command operand')
                slot,bone=struct.unpack_from('<2h',self.code,pc+2)
                if slot<0 or bone<0:raise ValueError(f'Invalid rig bone selection at {pc:#x}')
                args=dict(slot=slot,bone=bone,point=[0,0,0]);bindings={}
                for index,(name,mask) in enumerate((('x',0x20),('y',0x10),('z',0x08))):
                    if flags&mask:args['point'][index]=struct.unpack_from('<h',self.code,pc+6+index*2)[0]
                    else:bindings[name]=variable(self.word(pc+6+index*2))
                command('rig.bone_point',args,True,bindings or None)
                for index,name in enumerate('xyz'):
                    completion_mutations.append(dict(op='copy',path=variable(self.word(pc+13+index*2)),scope='facts',value_path=[name]))
            else:
                raise ValueError(f'Field{self.field}: unsupported opcode {op:02x}' + (f' {ex:02x}' if ex is not None else '') + f' at {pc:#06x}')
            if pc + length > len(self.code):
                raise ValueError(f'Truncated instruction at {pc:#x}')
            # Field storage is 16-bit. Reads select signedness through the
            # header bitmap; native transforms must not leak fractions into
            # later bit operations or change a negative coordinate's sign.
            for effect in effects+completion_mutations:
                path = effect.get('path',[])
                if len(path)!=2 or path[0]!='vars':continue
                offset = int(path[1])
                signed = not bool(self.source[offset//16]&(1<<((offset//2)%8)))
                if effect['op']=='set' and isinstance(effect.get('value'),(int,float)):
                    value = int(effect['value'])&65535
                    effect['value'] = value-65536 if signed and value>=32768 else value
                elif effect['op']=='copy':effect.update(rounding='floor',bits=16,signed=signed)
                elif effect['op']=='angle':effect.update(bits=16,signed=signed)
                elif effect['op'] in ('add','bit_and'):effect.update(operator=effect['op'],op='math',bits=16,signed=signed)
            if self.constant_progress:
                for effect in effects:
                    if effect['path']==['vars','0'] and not (effect['op']=='set' and effect.get('value')==self.initial_progress):raise ValueError(f'Opening profile changes story progress at {pc:#x}')
            if not branches:
                branches = [(pc + length, {})]
            edges = []
            source = dict(field=self.field, actor=self.actor, pc=pc, callers=list(stack), bytes=self.code[pc:pc + length].hex())
            for branch_index, (target, condition) in enumerate(branches):
                branch_commands = commands
                if '_prompt_visible' in condition:
                    visible = condition.pop('_prompt_visible')
                    branch_commands = commands + [dict(type='screen.prompt',args=dict(text='Confirm to continue',visible=visible),**{'await':False})]
                edge = dict(automatic=True, when=condition, effects=effects, commands=branch_commands, source=source)
                if terminal:
                    edge['end'] = 'handoff' if commands else 'stopped'
                elif join_condition is not None:
                    joining = key + '.joining'
                    edge['to'] = joining
                    self.nodes[joining] = dict(transitions=[dict(automatic=True, when=join_condition, to=self.node_name(target, out_stack))])
                    queue.append((target, out_stack))
                elif wait:
                    waiting = key + '.waiting' + ('.'+str(branch_index) if len(branches)>1 else '')
                    edge['to'] = waiting
                    completion_effects = list(completion_mutations)
                    if commands[0]['type'] == 'menu.open':
                        completion_effects.append(dict(op='copy', path=variable(0x46), scope='facts', value_path=['menu_result']))
                    if commands[0]['type'] == 'movie.play' and self.title:
                        completion_effects.append(dict(op='set', path=['presentation', 'movie_frame'], value=commands[0]['args']['frames']))
                    self.nodes[waiting] = dict(transitions=[dict(action='event.complete', when=dict(scope='facts', path=['command_id'], value_path=['_event_pending', self.id]), to=self.node_name(target, out_stack), effects=completion_effects)])
                    if commands[0]['type'] == 'menu.open':
                        # The resident menu owner intercepts return 0 and
                        # changes to Field4 before the title script resumes.
                        # Compiling only Field490 wrongly replays the AMV.
                        self.nodes[waiting]['transitions'].insert(0,dict(
                            action='event.complete',
                            when={'all':[dict(scope='facts',path=['command_id'],value_path=['_event_pending',self.id]),dict(scope='facts',path=['menu_result'],value=0)]},
                            effects=completion_effects,
                            commands=[dict(type='game.handoff',args=dict(mode=0),**{'await':False})],
                            end='new_game'))
                    queue.append((target, out_stack))
                else:
                    edge['to'] = self.node_name(target, out_stack)
                    queue.append((target, out_stack))
                edges.append(edge)
            self.nodes[key] = dict(transitions=edges)
        if not self.title:
            self.schedule_cycles()
            requested = ['requests', f'{self.actor}.{self.slot}', 'requested']
            completed = ['requests', f'{self.actor}.{self.slot}', 'completed']
            flow = dict(id=self.id, journal_transitions=False, auto_start=True, entry=self.node_name(self.entries[self.slot]), nodes=self.nodes)
            if self.slot == 0:
                self.run_startup_pass()
                flow['when'] = dict(path=['entities', str(self.actor), 'initialized'], value=False)
                # Native startAllEntityScripts runs actor initializers in order.
                # An offline expansion (such as F7's RNG timer flow) may wait;
                # later actors must still see its completed shared parameters.
                if self.actor:flow['when']={'all':[flow['when'],dict(path=['entities',str(self.actor-1),'initialized'],value=True)]}
                # A source initializer can park permanently at OP5B while its
                # body is ready for the field's update scripts. Publish that
                # readiness on the actual terminal/parking edge, once. Ending
                # the parked invocation would discard its source slot policy.
                for node in self.nodes.values():
                    for edge in node['transitions']:
                        if 'end' in edge or edge.get('to','').endswith('.parked'):
                            edge.setdefault('effects',[]).extend([dict(op='set',path=['entities',str(self.actor),'initialized'],value=True),dict(op='add',path=['initialized_count'],value=1)])
            elif self.slot == 1:
                flow['repeatable'] = True
                flow['when'] = {'all': [dict(path=['initialized_count'],value=self.actors),dict(path=['entities',str(self.actor),'enabled'],value=True)]}
                flow['when']['all'].append(dict(path=['_event_clock'],op='gt',value_path=['entities',str(self.actor),'update_tick']))
                flow['enter'] = [dict(op='copy',path=['entities',str(self.actor),'update_tick'],value_path=['_event_clock'])]
            else:
                flow['repeatable'] = True
                flow['when'] = {'all':[dict(path=requested, op='gt', value_path=completed), dict(path=['entities',str(self.actor),'enabled'],value=True)]}
                flow['enter'] = [dict(op='copy', path=['requests', f'{self.actor}.{self.slot}', 'running'], value_path=requested)]
                flow['on_end'] = [dict(op='copy', path=completed, value_path=['requests', f'{self.actor}.{self.slot}', 'running'])]
            self.meter_instructions(flow)
            return dict(flow=flow, variables=self.variables)
        # The title is presented by its installed raster and native menu controls.
        # These stores were never consumed by that renderer or by the translated
        # script. Keep the original nodes/timing, without inventing mutable state
        # for discarded field-camera and controller bookkeeping.
        for node in self.nodes.values():
            for edge in node['transitions']:
                edge['effects'] = [effect for effect in edge.get('effects', [])
                                   if (effect['path'][:1] != ['presentation'] or effect['path'] == ['presentation', 'movie_frame'])
                                   and effect['path'][:1] not in (['party_state'],['pause_disabled'])]
        # User-directed content overlay: every original resource13 request uses
        # the same persisted Eldridge/Stars rotation, regardless of caller.
        for node in list(self.nodes.values()):
            for original in list(node['transitions']):
                movies = original.get('commands', [])
                if len(movies) != 1 or movies[0]['type'] != 'movie.play':
                    continue
                amv = dict(original, when=dict(path=['extra_amv_next'], value=True),
                           effects=[dict(op='set', path=['extra_amv_next'], value=False)],
                           commands=[dict(type='movie.play', args=dict(asset='stars_movie', frames=0), **{'await': True})])
                original['effects'] = [dict(op='set', path=['extra_amv_next'], value=True)]
                node['transitions'].insert(0, amv)
        flow = dict(id=self.id, journal_transitions=False, auto_start=True, when=dict(path=['boot_done'], value=True), entry=f'pc.{self.entries[0]:04x}', enter_commands=[dict(type='title.show', args={})], nodes=self.nodes)
        world = dict(boot_done=False, extra_amv_next=False, vars=self.variables, input=dict(buttons=0), presentation=dict(movie_frame=0))
        boot = dict(id='boot', start_action='boot', entry='logos', enter_commands=[dict(type='movie.play', args=dict(asset='boot_movie'), **{'await': True})], nodes=dict(logos=dict(transitions=[dict(action='event.complete', when=dict(scope='facts', path=['command_id'], value_path=['_event_pending', 'boot']), effects=[dict(op='set', path=['boot_done'], value=True)], end='complete')])))
        return dict(schema=1, presentation_hz=30, catalog=[boot, flow], world=world, actions={"input.buttons": {"effects": [dict(op="copy", path=["input", "buttons"], scope="facts", value_path=["buttons"])]}, "title.return":dict(when=dict(path=['boot_done'],value=False),effects=[dict(op='set',path=['boot_done'],value=True)])}, source=dict(field=self.field, variable_signed={key:not bool(self.source[int(key)//16]&(1<<((int(key)//2)%8))) for key in self.variables}, script_sha256=hashlib.sha256(self.source).hexdigest(), entries=self.entries, compiler='Xeno FieldEventCompiler; Noah field/opcodes.cpp reference'))

    def party_load_edges(self,name,character,following,source,selected=None):
        """Lower a post-initialization FE1A for one staged character.

        Retail 0x8008b978 reinitializes the first actor whose initializer
        starts `16 <character>`: 0x80080a74 resets its entity record (flags
        0xb0/0x800, all eight script slots idle), 0x8008d380 copies the leader's
        [0x800b226c] position and walkmesh layer, 0x800a1ec8(0xffff) runs its
        initializer to its return and 0x80077268 moves every following party
        actor onto the leader. A character without such an actor keeps only
        the availability bit that FE18/FEC6 already published.
        """
        staged=['party_load','character'];target=self.party_initializers.get(character)
        guard=dict(when=selected) if selected is not None else {}
        clear=[dict(op='set',path=staged,value=0xff)] if selected is not None else []
        if target is None:return [dict(automatic=True,**guard,effects=clear,to=following,source=source)]
        if target==self.actor:
            # Retail keeps the caller running in the reset record's first slot.
            # No converted field relies on it; refuse it when it is certain,
            # and fault instead of guessing on a dynamically staged character.
            if selected is None:raise ValueError('A party actor cannot reinitialize its own running script.')
            return [dict(automatic=True,**guard,effects=[dict(op='require',path=staged,minimum=-1,maximum=-1,message='A party actor cannot reinitialize its own running script.')],to=following,source=source)]
        restarting=f'{name}.reinitialize.{character}';joining=restarting+'.joining'
        # The reset first retires the actor's running scripts; only then may
        # its initializer become eligible again.
        self.nodes[restarting]=dict(transitions=[dict(automatic=True,effects=self.restart_effects(target),to=joining,source=source)])
        # Retail runs that initializer inside this instruction.
        self.nodes[joining]=dict(transitions=[dict(automatic=True,when=dict(path=['entities',str(target),'initialized'],value=True),commands=[dict(type='party.regroup',args={},**{'await':False})],to=following,source=dict(source,party_reinitialized=character))])
        return [dict(automatic=True,**guard,effects=clear+self.reinitialize_effects(target),commands=[dict(type='actor.reinitialize',args=dict(actor=str(target),leader=True),**{'await':False})],to=restarting,source=source)]

    @staticmethod
    def reinitialize_effects(actor):
        """Retail 0x80080a74: default entity flags and no running script slot."""
        entity=['entities',str(actor)]
        return [dict(op='add',path=entity+['script_generation'],value=1),dict(op='set',path=entity+['flags0'],value=0xb0),dict(op='set',path=entity+['flags4'],value=0x800)]

    @staticmethod
    def restart_effects(actor):
        """Make the actor's script-0 flow eligible exactly as at field load."""
        return [dict(op='set',path=['entities',str(actor),'initialized'],value=False),dict(op='add',path=['initialized_count'],value=-1)]

    @staticmethod
    def node_name(pc, stack=()):
        return f'pc.{pc:04x}' + ('.return.' + '.'.join(f'{p:04x}' for p in stack) if stack else '')

    # Retail startup pass (US 80071768 -> 800a28d4, branch 800a2de0): each actor's script 0 is run once, in
    # actor order, by 800a1ec8 with budget 0xffff and 800affec (the frame-yield gate) cleared (800a2f18).
    # 800a1ec8 only stops when an op sets both 800b00c0 and 800affec (00 at 800a1b70, 800a0874, 800a0be8,
    # 800a1954) or after 0x400 executions (800a1ef8). A per-frame yield therefore ends nothing here:
    # 59 (8009f4cc steer step) and 5a (8009524c stop) set only 800b00c0 and advance pc; 26 (8009dd34)
    # counts its frame counter down once per execution; 10 (80098cac) re-executes its step op 10 01
    # until +0x102 reaches 0 and then stores the destination (80098f20..80099020). Up to the first instruction that waits for something outside the actor's own
    # script (a camera, dialogue, another actor...), the startup therefore spends no field frame.
    STARTUP_YIELDS = {'59': 'wait', '5a': 'wait', '26': 'wait', '10': 'actor.move'}
    STARTUP_BUDGET = 0x400

    def run_startup_pass(self):
        """Give the self-contained prefix of an actor initializer its retail zero-frame timing."""
        def kind(edge):
            source = edge.get('source', {}).get('bytes', '')
            awaited = [command for command in edge.get('commands', []) if command.get('await')]
            if not awaited:return 'plain'
            for prefix, command_type in self.STARTUP_YIELDS.items():
                if source.startswith(prefix) and len(awaited) == 1 and awaited[0]['type'] == command_type:
                    if command_type == 'wait' and 'ticks' not in awaited[0].get('args', {}):return 'external'
                    return command_type
            return 'external'
        prefix, order, executions, stack = set(), [], 0, [(self.node_name(self.entries[self.slot]), ())]
        while stack:
            name, path = stack.pop()
            if name in path:return  # a source loop: its length is not bounded by the startup budget
            if name in prefix or name not in self.nodes:continue
            prefix.add(name);order.append(name)
            for edge in self.nodes[name]['transitions']:
                executions += 1
                if 'end' in edge or edge.get('to', '').endswith('.parked'):continue
                found = kind(edge)
                if found == 'external':continue
                if found == 'wait':executions += edge['commands'][-1]['args']['ticks']
                if edge.get('to'):stack.append((edge['to'], path + (name,)))
        if executions > self.STARTUP_BUDGET:return
        for name in order:
            for edge in self.nodes[name]['transitions']:
                found = kind(edge)
                if found != 'external':self.startup_edges.add(id(edge))
                if found == 'wait':
                    for command in edge['commands']:
                        if command['type'] == 'wait':command['args']['ticks'] = 0
                elif found == 'actor.move':
                    # The walk's steps all run inside the pass. A walk onto the actor's own point keeps its
                    # facing (80098e98: no 8004b32c call) and stores the destination; anything else keeps
                    # the shared engine's walk.
                    waiting = edge['to'];target = self.nodes[waiting]['transitions'][0]['to']
                    own = ['entities', str(self.actor)];snap = name + '.startup'
                    walk = dict(automatic=True, commands=edge.pop('commands'), to=waiting, source=edge.get('source'))
                    edge['to'] = snap
                    self.nodes[snap] = dict(transitions=[
                        dict(automatic=True, when={'all': [dict(path=own + ['destination', axis], value_path=own + ['position', axis]) for axis in ('x', 'z')]},
                             effects=[dict(op='copy', path=own + ['position', 'y'], value_path=own + ['destination', 'y'])],
                             commands=[dict(type='actor.position', args=dict(actor=str(self.actor)), args_from=dict(position=own + ['position']), **{'await': False})],
                             to=target, source=edge.get('source')),
                        walk])

    # Retail field runner 800a1ec8, called once per actor per frame by 800a2030 with a0 = 8 (800a2250) and
    # 800affec = 1 (800a2244): it stores the limit at 800afc7c, runs one instruction per pass (s0 counts them) and
    # stops after an instruction when s0 reaches [800afc7c] (800a2000..800a2010), when the instruction ended the
    # frame (800b00c0 and 800affec both 1, 800a1fe4..800a1ff8), or before the next one when s0 > 0x400 (800a1ef8).
    # The limit is never reset in that mode (800a1f84 skips the 0xffff reload), so an actor runs at most 8
    # instructions a frame unless instructions raise [800afc7c]. Writers (all +=, never lowered):
    # FE C1/C2/8F/BD/A5 (+4: 80088544, 80088778, 8008888c, 80088c00, 80088cd8), FE C8/C9 (+4 through 80088d38,
    # 80088fdc), FE 90..97 (+4: 80089154..80089b10), 99 (+4, 8008fbc0), 9B 60-66 A3 AB AD-B1 F0 F3 EB-EE and FE A8/A9
    # (+1: 8008fdb0..8009192c, 80090a7c, 80090b00), 87 and C6 (+0x20: 800967a8, 800a1eb8) - each on every path of
    # its handler. Path-dependent ones: the dialogue helper 8009c5a8 (D2/D4/F5, FC through 8009c01c) adds 0x20 on
    # entry (8009c5f0) and 8 more when the actor owns no window yet (8009c6e0, the only path that opens it and
    # advances; with a window it ends the frame at 8009cc8c); 9C advances only when the actor has no window
    # (8009bb40, +8); FE DD modes 0 and 1 (+0x20: 8008723c, 800872f0); C9/CB add 1 when the player is outside the
    # trigger and the jump is taken (80095898, 80095a54), 0A/CC when it is outside and the call is skipped (800954f0,
    # 80095704). FE 1A's synchronous initializer run (8008b978) restores the caller's limit (8008bc3c).
    INSTRUCTION_BUDGET = dict(per_tick=8, maximum=0x401)
    BUDGET_RAISES = {**{op: 1 for op in (0x9b, 0x60, 0x61, 0x62, 0x63, 0x64, 0x65, 0x66, 0xa3, 0xab, 0xad, 0xae, 0xaf, 0xb0, 0xb1, 0xf0, 0xf3, 0xeb, 0xec, 0xed, 0xee)},
                     0x99: 4, 0x87: 0x20, 0xc6: 0x20, 0x9c: 8, 0xd2: 0x28, 0xd4: 0x28, 0xf5: 0x28, 0xfc: 0x28}
    BUDGET_RAISES_FE = {**{ex: 4 for ex in (0xc1, 0xc2, 0x8f, 0xbd, 0xa5, 0xc8, 0xc9, 0x90, 0x91, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97)}, 0xa8: 1, 0xa9: 1}
    PRIMARY_NODE = __import__('re').compile(r'pc\.[0-9a-f]{4}(\.return(\.[0-9a-f]{4})+)?')

    def budget_raise(self, pc, edge):
        op = self.code[pc]
        if op == 0xfe:
            ex = self.code[pc + 1]
            if ex == 0xdd:return 0x20 if self.code[pc + 2] in (0, 1) else 0
            return self.BUDGET_RAISES_FE.get(ex, 0)
        if op in (0xc9, 0xcb, 0x0a, 0xcc):return 0 if edge.get('when') else 1
        return self.BUDGET_RAISES.get(op, 0)

    def meter_instructions(self, flow):
        """Count every executed source instruction against the actor's per-frame budget (see INSTRUCTION_BUDGET).

        One counted transition per source instruction: the edges leaving its own node (the synthetic completion,
        joining and branch nodes are not instructions). The startup pass's own instructions run under the
        startup budget instead (run_startup_pass), and an ending edge leaves nothing to bound.
        """
        flow['instruction_budget'] = dict(group=self.actor, **self.INSTRUCTION_BUDGET)
        for name, node in self.nodes.items():
            if not self.PRIMARY_NODE.fullmatch(name):continue
            pc = int(name[3:7], 16)
            for edge in node['transitions']:
                if 'end' in edge or 'action' in edge or id(edge) in self.startup_edges:continue
                edge['meter'] = self.budget_raise(pc, edge)

    def schedule_cycles(self):
        """Yield unblocked polling cycles to the shared engine's next logical tick.

        The original field scheduler limits instructions per update. A source busy
        loop must not become an infinitely settling native flow or starve actors.
        Camera captures complete synchronously. Follow those receipt edges too;
        asynchronous source calls and explicit waits retain their own timing.
        """
        visiting, complete = set(), set()
        def visit(name):
            if name in complete:return
            visiting.add(name)
            for edge in self.nodes[name]['transitions']:
                target = edge.get('to')
                if not (edge.get('automatic') or edge.get('action')=='event.complete') or target is None:continue
                if any(command.get('await') and command['type']!='camera.capture' for command in edge.get('commands',[])):continue
                if target in visiting:
                    barrier = name + '.yield.' + target
                    edge.setdefault('commands', []).append(dict(type='wait', args=dict(ticks=1), **{'await':True}))
                    edge['to'] = barrier
                    self.nodes[barrier] = dict(transitions=[dict(action='event.complete', when=dict(scope='facts', path=['command_id'], value_path=['_event_pending', self.id]), to=target)])
                else:visit(target)
            visiting.remove(name)
            complete.add(name)
        visit(self.node_name(self.entries[self.slot]))
        for name in list(self.nodes):visit(name)


def bind_variable_sounds(catalog, actions):
    """Fill the sound table of each variable-operand sound.play.

    A variable sound is installable only when every write to its variable in the
    field is a literal or a bounded random draw; the table then covers each value
    but zero, which the runtime treats as retail's voiceless sound zero. Returns the
    table per variable, or raises ValueError naming the write that defeats the proof.
    """
    pending={}
    for flow in catalog:
        for node in flow['nodes'].values():
            for edge in node['transitions']:
                for command in edge.get('commands',[]):
                    if command['type']=='sound.play' and 'asset' in command.get('args_from',{}):pending.setdefault(tuple(command['args_from']['asset']),[]).append(command)
    if not pending:return {}
    conditions=frozenset(('eq','ne','lt','lte','gt','gte','mask','mask_missing','contains','size_gte','inside_polygon'))
    values={path:{0} for path in pending}
    operands=[catalog,actions]
    while operands:
        operand=operands.pop()
        if isinstance(operand,list):operands.extend(operand)
        elif isinstance(operand,dict):
            operands.extend(operand.values())
            path=operand.get('path')
            if not isinstance(path,list) or tuple(path) not in values or operand.get('op','eq') in conditions:continue
            if operand['op']=='set' and isinstance(operand.get('value'),int) and not isinstance(operand['value'],bool) and 0<=operand['value']<=0x7fff:values[tuple(path)].add(operand['value'])
            elif operand['op']=='random' and isinstance(operand.get('maximum'),int) and 0<=operand['maximum']<=0x7fff:values[tuple(path)].update(range(operand['maximum']+1))
            else:raise ValueError(f"Variable sound {'/'.join(path)} has an unbounded write: {operand['op']}")
    reached=narrow_variable_sounds(catalog,actions,values)
    tables={}
    for path,commands in pending.items():
        for command in commands:
            selected=reached.get(id(command),values[path])
            table={str(value):value for value in sorted(selected) if value}
            if not table:raise ValueError(f"Variable sound {'/'.join(path)} is never assigned a sound.")
            command['args']['assets']=table
            tables[path]=dict(tables.get(path,{}),**table)
    return tables


def narrow_variable_sounds(catalog, actions, values):
    """Values each variable sound.play can actually read, following its own flow's guards.

    Field 290's sound test draws var 1076 and loops back to draw again while it equals 0, 300,
    335..350, 408 or 409 (pc 11d0..1290: `02 34 04 <value> 40` then `01 a411`), so those numbers
    never reach its sound.play. A flow is narrowed only when it holds every write to the variable
    (no other actor can change it between the guard and the play); transitions are tried in order
    (FlowAuthoring: each condition falls through to the next), effects run before commands.
    Returns {id(command): values}.
    """
    writers={}
    operands=[(None,actions)]+[(flow.get('id'),flow) for flow in catalog]
    while operands:
        owner,operand=operands.pop()
        if isinstance(operand,list):operands.extend((owner,item) for item in operand)
        elif isinstance(operand,dict):
            operands.extend((owner,item) for item in operand.values())
            path=operand.get('path')
            if isinstance(path,list) and tuple(path) in values and operand.get('op') in ('set','random'):writers.setdefault(tuple(path),set()).add(owner)
    reached={}
    for flow in catalog:
        plays=[(command,tuple(command['args_from']['asset'])) for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='sound.play' and 'asset' in command.get('args_from',{})]
        for path in {path for _,path in plays}:
            if writers.get(path,set())-{flow.get('id')}:continue
            def written(edge):
                result=None
                for effect in edge.get('effects',[]):
                    if effect.get('path')!=list(path):continue
                    if effect.get('op')=='set':result={effect['value']}
                    elif effect.get('op')=='random':result=set(range(effect['maximum']+1))
                    else:return None
                return result
            identities={id(play) for play,play_path in plays if play_path==path}
            incoming={flow['entry']:set(values[path])};pending=[flow['entry']];seen={}
            while pending:
                name=pending.pop();remaining=set(incoming[name])
                for edge in flow['nodes'][name]['transitions']:
                    when=edge.get('when',{});carried=set(remaining)
                    if when.get('path')==list(path) and set(when)<={'path','op','value'} and isinstance(when.get('value'),int):
                        literal=when['value']
                        if when.get('op','eq')=='eq':carried&={literal};remaining-={literal}
                        elif when.get('op')=='ne':carried-={literal};remaining&={literal}
                    after=written(edge)
                    if after is not None:carried=after
                    for command in edge.get('commands',[]):
                        if id(command) in identities:seen[id(command)]=seen.get(id(command),set())|carried
                    target=edge.get('to')
                    if target is not None and not carried<=incoming.get(target,set()):incoming[target]=incoming.get(target,set())|carried;pending.append(target)
                    if not when:break
            for command,play_path in plays:
                if play_path==path and id(command) in seen:reached[id(command)]=seen[id(command)]
    return reached


MOVIE_CUE_VOLUME=0x6000/0x7f00


def bind_movie_cues(disc, catalog):
    """Replace each fe a0 cue list number with the sounds 80085678 plays.

    800ae060 holds {frame, sound} halfword pairs, lists closed by frame 0xffff
    and the table opening with one; 80085788 starts list n after the (n+1)th
    close. Every movie frame 80085678 plays the next sounds whose frame plus the
    movie's first frame (800c3a2c) has been reached, through 80039ec4: sound
    byte 0 of the set, on driver channel ((sound >> 7) & 0xe) ^ 8 - the slot
    2c a script sound on channel c uses (8003a20c) for c = (sound >> 8) ^ 4 -
    at driver volume 0x6000 where scripts play at 0x7f00 (80039f18).
    Returns the audio requests for the installed sounds.
    """
    commands=[command for flow in catalog for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='movie.play' and 'cue_list' in command['args']]
    if not commands:return set()
    overlay=unpack(disc.file(36));base=0x8006faf0;start=0x800ae060-base
    if struct.unpack_from('<H',overlay,start)[0]!=0xffff:raise ValueError('The movie cue table does not open with a closed list.')
    requests=set()
    for command in commands:
        args=command['args'];number=args.pop('cue_list');cursor=start;closed=0
        while closed<number+1:
            if cursor>=len(overlay):raise ValueError('Movie cue list beyond the original table.')
            if struct.unpack_from('<H',overlay,cursor)[0]==0xffff:closed+=1
            cursor+=4
        cues=[]
        while True:
            frame,sound=struct.unpack_from('<2H',overlay,cursor);cursor+=4
            if frame==0xffff:break
            if sound>>8>7:raise ValueError('A movie cue names a channel beyond the driver slots.')
            alias=f'movie-cue-{number}.{sound&0xff}'
            cues.append([frame,alias,(sound>>8)^4]);requests.add(('movie_sound',(number<<16)|(sound&0xff),'sound/'+alias))
        args['cues']=cues;args['cue_volume']=MOVIE_CUE_VOLUME
    return requests


def bind_variable_banks(catalog, actions):
    """Values a variable sample-bank load (fe b0) can name.

    Every write to the variable in the field must be a literal; the initial zero
    counts too. Each value must be a bank resource 8008aacc can read (below
    0x100). Returns the sorted values per variable path.
    """
    paths={tuple(effect['value_path']) for flow in catalog for node in flow['nodes'].values() for edge in node['transitions'] for effect in edge.get('effects',[]) if effect.get('path')==['audio_bank'] and effect.get('op')=='copy'}
    if not paths:return {}
    conditions=frozenset(('eq','ne','lt','lte','gt','gte','mask','mask_missing','contains','size_gte','inside_polygon'))
    values={path:{0} for path in paths};operands=[catalog,actions]
    while operands:
        operand=operands.pop()
        if isinstance(operand,list):operands.extend(operand)
        elif isinstance(operand,dict):
            operands.extend(operand.values())
            path=operand.get('path')
            if not isinstance(path,list) or tuple(path) not in values or operand.get('op','eq') in conditions:continue
            if operand['op']=='set' and isinstance(operand.get('value'),int) and not isinstance(operand['value'],bool) and 0<=operand['value']<0x100:values[tuple(path)].add(operand['value'])
            else:raise ValueError(f"Variable sample bank {'/'.join(path)} has an unbounded write: {operand['op']}")
    return {path:sorted(found) for path,found in values.items()}


def bind_variable_patches(catalog, actions):
    """Install one patch per value a variable texture copy (e1) can select.

    A variable operand is installable when every write to its variable in the
    field is a literal, a bounded random draw or a literal step; its values are
    then the closure of those literals (and the initial zero) under the steps,
    kept to the copies that stay inside VRAM. The command keeps its bindings
    and gains the table the runtime indexes with the bound values; the
    returned rectangles name the copy of every installed patch. Raises
    ValueError naming the write, or the table size, that defeats the proof.
    """
    order=('sx','sy','width','height','dx','dy');limits=(1024,512,1024,512,1024,512)
    pending=[]
    for flow in catalog:
        for node in flow['nodes'].values():
            for edge in node['transitions']:
                for command in edge.get('commands',[]):
                    if command['type']=='textures.patch' and command.get('args_from'):pending.append(command)
    if not pending:return {}
    conditions=frozenset(('eq','ne','lt','lte','gt','gte','mask','mask_missing','contains','size_gte','inside_polygon'))
    names={path[1] for command in pending for path in command['args_from'].values()}
    literals={name:{0} for name in names};steps={name:set() for name in names}
    operands=[catalog,actions]
    while operands:
        operand=operands.pop()
        if isinstance(operand,list):operands.extend(operand)
        elif isinstance(operand,dict):
            operands.extend(operand.values())
            path=operand.get('path')
            if not isinstance(path,list) or len(path)!=2 or path[0] not in ('vars','unsigned_vars') or path[1] not in names or operand.get('op','eq') in conditions:continue
            value=operand.get('value');literal=isinstance(value,int) and not isinstance(value,bool)
            if operand['op']=='set' and literal and 0<=value<1024:literals[path[1]].add(value)
            elif operand['op']=='random' and isinstance(operand.get('maximum'),int) and 0<=operand['maximum']<1024:literals[path[1]].update(range(operand['maximum']+1))
            elif operand['op']=='add' and literal and value:steps[path[1]].add(abs(value))
            elif operand['op']=='math' and operand.get('operator') in ('add','sub') and literal and value:steps[path[1]].add(abs(value))
            else:raise ValueError(f"Variable texture copy operand vars/{path[1]} has an unbounded write: {operand.get('operator',operand['op'])}")
    values={}
    for name in names:
        reached=set(literals[name]);frontier=list(reached)
        while frontier:
            value=frontier.pop()
            for step in steps[name]:
                for following in (value+step,value-step):
                    if 0<=following<1024 and following not in reached:
                        reached.add(following);frontier.append(following)
        values[name]=sorted(reached)
    rectangles={}
    for command in pending:
        args=command['args'];bound=[name for name in order if name in command['args_from']];table={}
        if 'width' in bound or 'height' in bound:raise ValueError('A variable texture copy size has no installed patch.')
        choices=[()]
        for name in bound:choices=[choice+(value,) for choice in choices for value in values[command['args_from'][name][1]]]
        for choice in choices:
            rectangle=list(args['rectangle'])
            for name,value in zip(bound,choice):rectangle[order.index(name)]=value
            sx,sy,width,height,dx,dy=rectangle
            if min(rectangle)<0 or not width or not height or max(sx,dx)+width>1024 or max(sy,dy)+height>512:continue
            key='.'.join(map(str,choice));table[key]=args['patch']+'.'+key;rectangles[table[key]]=rectangle
        if not table:raise ValueError(f"Variable texture copy {args['patch']} never stays inside VRAM.")
        if len(table)>64:raise ValueError(f"Variable texture copy {args['patch']} selects among {len(table)} patches.")
        command['args']=dict(patches=table)
    return rectangles


def link_party_reinitialization(catalog,requests):
    """Bind post-initialization party loads (FE1A, retail 0x8008b978) across a field's flows.

    The joining actor's initializer becomes restartable, its pending script
    requests are dropped with its slots, and in Gear graphics mode
    ([0x8004f34c]&0xc000, set by FE1E) the Gear actor that OP5C registered for
    the joining member's party slot (table 0x8006f990) is reset and
    reinitialized after the pilot, without the leader's placement.
    """
    flows={flow['id']:flow for flow in catalog}
    def named_edges():
        for flow in catalog:
            for name,node in list(flow['nodes'].items()):
                for edge in node['transitions']:yield flow,name,edge
    def edges():
        for flow,_,edge in named_edges():yield flow,edge
    gear_mode=any(command['type']=='party.graphics' and command['args'].get('gears') for _,edge in edges() for command in edge.get('commands',[]))
    gear_actors=sorted({int(command['args']['actor']) for flow,edge in edges() if flow['id'].endswith('.script.0') for command in edge.get('commands',[]) if command['type']=='actor.gear'})
    for flow,name,edge in list(named_edges()):
        source=edge.get('source',{})
        if 'party_reinitialized' not in source:continue
        character=source['party_reinitialized'];edge['source']={name:value for name,value in source.items() if name!='party_reinitialized'}
        if not gear_mode or not gear_actors:continue
        caller=int(flow['id'].split('.')[3]);following=edge['to'];selecting=edge['to']=name+'.gear';transitions=[]
        for slot in range(3):
            for gear in gear_actors:
                if gear==caller:raise ValueError('A party Gear actor cannot reinitialize its own running script.')
                restarting=f'{selecting}.{slot}.{gear}';joining=restarting+'.joining'
                transitions.append(dict(automatic=True,when={'all':[dict(path=['gear_graphics'],value=True),dict(path=['party',str(slot)],value=character),dict(path=['gear_actors',str(slot)],value=gear)]},effects=FieldEventCompiler.reinitialize_effects(gear),commands=[dict(type='actor.reinitialize',args=dict(actor=str(gear),leader=False),**{'await':False})],to=restarting,source=edge['source']))
                flow['nodes'][restarting]=dict(transitions=[dict(automatic=True,effects=FieldEventCompiler.restart_effects(gear),to=joining,source=edge['source'])])
                flow['nodes'][joining]=dict(transitions=[dict(automatic=True,when=dict(path=['entities',str(gear),'initialized'],value=True),to=following,source=edge['source'])])
        # On foot, or with no Gear registered for that slot, nothing follows.
        transitions.append(dict(automatic=True,to=following,source=edge['source']))
        flow['nodes'][selecting]=dict(transitions=transitions)
    restarted=set()
    for flow,edge in edges():
        for command in edge.get('commands',[]):
            if command['type']!='actor.reinitialize':continue
            actor=command['args']['actor'];restarted.add(actor)
            # The reset idles all eight script slots: queued calls are lost.
            for name in requests:
                if name.startswith(actor+'.'):edge['effects'].extend(dict(op='copy',path=['requests',name,phase],value_path=['requests',name,'requested']) for phase in ('running','completed'))
    for actor in sorted(restarted,key=int):
        field=catalog[0]['id'].split('.')[1];initializer=flows.get(f'field.{field}.actor.{actor}.script.0')
        if initializer is None:continue
        # A parked initializer still owns its flow: retire it with the other
        # slots, then let the cleared `initialized` word start it again.
        own=f'{actor}.0';generation=['entities',actor,'script_generation']
        initializer['repeatable']=True
        initializer.setdefault('enter',[]).append(dict(op='copy',path=['requests',own,'generation'],value_path=generation))
        initializer['end_when']=[dict(when=dict(path=['requests',own,'generation'],op='ne',value_path=generation),reason='slots_cleared')]
        initializer['cancel_wait_on_end']=True


def bind_contact_shadows(catalog, sprite_actors):
    """Give sprite actors the field contact shadow when their body initializer runs.

    800764bc draws one shadow quad per actor record whose +0x58 has 0x40 set and 0x20 clear (the field object
    table halfword, 800713a0; 80071540 sets 0x20 on load) while flags4 & 0x102a00, flags0 & 0x10000 and
    +0x14 & 0x200002 are clear. The body initializers 0b (800a1624), 16 and fe 21 (800a08b8, 800a06e8) and fe 15
    (800a14f0) clear both 0x20 and flags4 0x800; 93 does too but sets flags4 0x2000 (the Gear model path), which
    hides the shadow. Hiding (23/25 set 0x20) is the actor's own visibility, which the engine shadow follows as a
    child of the actor; fe 09 and fe c3/c4 (flags4 0x800) already switch it through actor.mecha_suppression.
    The quad is 0.75 of the entity scale (the field document's shadow size, scaled with the actor). In a
    Gear-graphics field (fe 1e sets 800b2268, 8009fbf0) 800768ec draws a quarter of that under a flags0 0x400
    body, which the field document's single shadow size cannot express: such fields get no shadows here.
    """
    commands=[command for flow in catalog for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])]
    if any(command['type']=='party.graphics' and command['args'].get('gears') for command in commands):return
    for flow in catalog:
        for node in flow['nodes'].values():
            for edge in node['transitions']:
                commands=edge.get('commands')
                if not commands:continue
                extended=[]
                for command in commands:
                    extended.append(command)
                    actor=command.get('args',{}).get('actor')
                    if command['type'] in ('actor.sprite','actor.character','actor.rig') and actor is not None and int(actor) in sprite_actors:
                        extended.append(dict(type='actor.shadow',args=dict(actor=actor,visible=command['type']!='actor.rig'),**{'await':False}))
                edge['commands']=extended


def save_prompt_text(menu_text, first):
    """Retail 801d2f4c draws menu text rows first..first+2: two question rows
    and a row holding both answers, left then right, split by spaces."""
    from .text import messages
    rows=messages(menu_text)
    if first+2>=len(rows):raise ValueError(f'Save prompt text {first:#x} lies outside the menu text.')
    lines=[rows[first+index]['text'].strip() for index in range(2)]
    choices=rows[first+2]['text'].split()
    if len(choices)!=2 or not lines[0]:raise ValueError(f'Save prompt text {first:#x} is not two rows and two answers.')
    return dict(lines=[line for line in lines if line],choices=choices)

def bind_save_prompts(catalog, disc):
    """Replace the menu text indices of fe da save prompts with their retail rows."""
    menu_text=None
    for flow in catalog:
        for node in flow['nodes'].values():
            for edge in node['transitions']:
                for command in edge.get('commands',[]):
                    prompt=command['args'].get('save_prompt') if command['type']=='game.menu' else None
                    if prompt is None or not isinstance(prompt.get('question'),int):continue
                    if menu_text is None:
                        from .rig_assets import RigAssetImporter
                        # The menu program's text (menu directory -1, member 3).
                        menu_text=unpack(RigAssetImporter.parts(disc.file(disc.dirs[16]-1))[3])
                    command['args']['save_prompt']=dict(question=save_prompt_text(menu_text,prompt['question']),confirmation=save_prompt_text(menu_text,prompt['confirmation']))

def compile_disc_title(disc):
    bundle = disc.field(490)
    offset = struct.unpack_from('<I', bundle, 0x144)[0]
    script = unpack(bundle[offset:])
    return FieldEventCompiler(script).compile()


def compile_disc_field(disc, field, *, tolerate_unsupported=False, initial_progress=None, party=None, reachable_only=False):
    from .text import messages
    # Field490 is the title program, not a room: the executable loads it at
    # boot (8001b7e4) and its one actor's two entry points form one flow that
    # compile_disc_title lowers. Its program has no per-slot field flows.
    if field==490:raise ValueError('Field490 is the title program; compile it with compile_disc_title.')
    initial = disc.initial_campaign_state()
    if party is None:party = initial['party']
    bundle = disc.field(field)
    script = unpack(bundle[struct.unpack_from('<I', bundle, 0x144)[0]:])
    dialog_block = unpack(bundle[struct.unpack_from('<I', bundle, 0x14c)[0]:])
    dialogs = messages(dialog_block)
    if any(token['type']=='item_name' for dialog in dialogs for token in dialog['tokens']):
        from .rig_assets import RigAssetImporter
        system=RigAssetImporter.parts(unpack(disc.file(disc.dirs[1]+5)))
        names=[(bank*256+index,name['text']) for bank,member in ((0,22),(1,23),(2,17),(3,51),(4,50)) for index,name in enumerate(messages(system[member])[:256])]
        for dialog in dialogs:
            if not any(token['type']=='item_name' for token in dialog['tokens']):continue
            variants=[]
            for identifier,name in names:
                text=dialog['text'];tokens=[];shift=0
                for token in dialog['tokens']:
                    offset=token['offset']+shift
                    if token['type']=='item_name':text=text[:offset]+name+text[offset:];shift+=len(name)
                    else:tokens.append(dict(token,offset=offset))
                variants.append(dict(index=identifier,message=dict(text=text,tokens=tokens,auto_close_ticks=dialog['auto_close_ticks'],dimensions=dialog['dimensions'])))
            dialog['variants']=variants
    trigger_data = unpack(bundle[struct.unpack_from('<I',bundle,0x150)[0]:])
    triggers = []
    for offset in range(0,len(trigger_data)-23,24):
        points = []
        for corner in range(4):
            x,y,z = struct.unpack_from('<3h',trigger_data,offset+corner*6)
            points.append([x/64,-y/64,z/64])
        triggers.append(points)
    actor_count = struct.unpack_from('<I', script, 0x80)[0]
    object_count=struct.unpack_from('<H',bundle,0x18c)[0]
    static_models=tuple(index for index in range(actor_count,object_count) if not struct.unpack_from('<H',bundle,0x190+index*16)[0]&0x40)
    texture_animations=[];sprite_pages=[]
    sprite_banks=unpack(bundle[struct.unpack_from('<I',bundle,0x13c)[0]:])
    sprite_bank_count=struct.unpack_from('<I',sprite_banks)[0]
    # Link the source's first party-character initializer to its authored actor.
    # Script actor numbers are field-local; the roster's character IDs are not.
    player_actor=1
    for candidate in range(actor_count):
        try:
            initializer=FieldEventCompiler(script,field,candidate,0,dialogs,initial_progress,party,triggers,sprite_bank_count,gear_owners=tuple(map(int,initial['assigned_gears']))).compile().get('flow')
        except (ValueError,IndexError,struct.error):
            # The main pass retains the full actor/slot diagnostic below.
            continue
        if initializer is None or not party:continue
        for node in initializer['nodes'].values():
            for edge in node['transitions']:
                raw=bytes.fromhex(edge.get('source',{}).get('bytes',''))
                offset=1 if raw[:1]==bytes((0x16,)) else 2 if raw[:2]==bytes((0xfe,0x21)) else None
                operand=struct.unpack_from('<H',raw,offset)[0] if offset is not None else None
                if operand in (0x80fe,0x80ff,0x40,0x42):continue
                if any(command['type']=='actor.character' and command['args'].get('asset')==party[0] for command in edge.get('commands',[])):player_actor=candidate
    catalog, errors, variables, requests = [], [], {}, {}
    pending = [(actor,slot) for slot in (range(4) if field not in (490,4,2) else range(2)) for actor in range(actor_count)] if reachable_only else [(actor,slot) for slot in range(32) for actor in range(actor_count)]
    visited = set()
    while pending:
            actor,slot = pending.pop(0)
            if (actor,slot) in visited:continue
            visited.add((actor,slot))
            entries = struct.unpack_from('<32H', script, 0x84 + actor * 64)
            if slot > 0 and entries[slot] == 0:
                continue
            requests[f'{actor}.{slot}'] = dict(requested=0,running=0,completed=0,priority=7,order=0)
            try:
                compiled = FieldEventCompiler(script, field, actor, slot, dialogs, initial_progress, party, triggers,sprite_bank_count,gear_owners=tuple(map(int,initial['assigned_gears'])),player_actor=player_actor,texture_animations=texture_animations,static_models=static_models,dialog_block=dialog_block,sprite_pages=sprite_pages).compile()
                catalog.append(compiled['flow'])
                variables.update(compiled['variables'])
                if reachable_only:
                    for node in compiled['flow']['nodes'].values():
                        for edge in node['transitions']:
                            for effect in edge.get('effects',[]):
                                path = effect.get('path',[])
                                if effect['op'] == 'add' and path[0] == 'requests':
                                    recipient, requested_slot = map(int,path[1].split('.'))
                                    pending.append((recipient,requested_slot))
            except (ValueError, IndexError, struct.error) as error:
                errors.append(dict(actor=actor, slot=slot, error=str(error)))
    if errors and not tolerate_unsupported:
        raise ValueError(f'Field{field} translation incomplete: {errors[0]}')
    bind_save_prompts(catalog,disc)
    bind_contact_shadows(catalog,{actor for actor in range(min(actor_count,object_count)) if struct.unpack_from('<H',bundle,0x190+actor*16)[0]&0x40})
    if field==4:
        # User-directed input overlay: the five introductory paragraphs advance
        # on their native dialogue receipt, not the original fixed reading hold.
        # Keep the source text/order and the transition after the last paragraph.
        main=next(flow for flow in catalog if flow['id']=='field.4.actor.0.script.1')
        narration=[]
        for key,node in main['nodes'].items():
            for edge in node['transitions']:
                requested=next((effect['path'][1] for effect in edge.get('effects',[]) if effect['op']=='add' and effect.get('path',[])[:1]==['requests'] and effect['path'][1] in {f'12.{slot}' for slot in range(5,10)}),None)
                if requested is not None:narration.append((key,edge,requested))
        narration.sort(key=lambda entry:int(entry[0].split('.')[1],16))
        if len(narration)!=5:raise ValueError('Unverified prologue narration controller.')
        for index,(key,edge,requested) in enumerate(narration):
            joined=main['nodes'][edge['to']]['transitions'][0]
            joined['when']=dict(path=['requests',requested,'completed'],value_path=['requests',requested,'requested'])
            if index<4:joined['to']=narration[index+1][0]
            else:
                pending=[joined['to']]
                visited_nodes=set()
                while pending:
                    at=pending.pop(0)
                    if at in visited_nodes:continue
                    visited_nodes.add(at)
                    transitions=main['nodes'][at]['transitions']
                    if any(command['type']=='screen.fade' and command['args']['direction']=='out' for transition in transitions for command in transition.get('commands',[])):
                        joined['to']=at
                        break
                    pending.extend(transition['to'] for transition in transitions if 'to' in transition)
                else:raise ValueError('Missing prologue narration exit transition.')
    for flow in catalog:
        for node in flow['nodes'].values():
            for edge in node['transitions']:
                for command in edge.get('commands',[]):
                    if command['type']=='movie.play' and command['args']['asset'].startswith('fmv/'):
                        command['args']['asset']='fmv/'+disc.identifier.lower()+'.'+command['args']['asset'][4:]
    # Some reused fields retain bone-parent words for models which this
    # visit disables before the first draw. Their dormant references are never
    # dereferenced by retail rendering. Remove only provably unobserved parents:
    # every initializer path hides/disables the model, its other scripts are
    # empty, and no other controller can read or reactivate the actor.
    for initializer in catalog:
        if not initializer['id'].endswith('.script.0'):continue
        actor=initializer['id'].split('.')[3]
        if not any(command['type']=='actor.rig_parent' for node in initializer['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])):continue
        pending=[(initializer['entry'],False,False,frozenset())];unobserved=True
        while pending and unobserved:
            at,hidden,disabled,parent_visited=pending.pop()
            if at in parent_visited:unobserved=False;break
            parent_visited=parent_visited|{at}
            if not initializer['nodes'][at]['transitions']:unobserved=False;break
            for edge in initializer['nodes'][at]['transitions']:
                if not edge.get('automatic') or any(command.get('await') or command['args'].get('actor')!=actor or command['type'] not in ('actor.rig_parent','actor.visible','actor.interaction','actor.stop') or command['type']=='actor.visible' and command['args']['visible'] or command['type']=='actor.interaction' and command['args']['enabled'] for command in edge.get('commands',[])):
                    unobserved=False;break
                invisible=hidden or any(command['type']=='actor.visible' and not command['args']['visible'] for command in edge.get('commands',[]))
                stopped=disabled
                for effect in edge.get('effects',[]):
                    if effect.get('path')==['entities',actor,'enabled']:stopped=effect['op']=='set' and effect.get('value') is False
                if 'to' in edge:pending.append((edge['to'],invisible,stopped,parent_visited))
                elif not (invisible and stopped):unobserved=False;break
        if not unobserved:continue
        for flow in catalog:
            if flow is initializer:continue
            own=flow['id'].startswith(f'field.{field}.actor.{actor}.')
            for node in flow['nodes'].values():
                for edge in node['transitions']:
                    if own and (edge.get('commands') or edge.get('effects')):unobserved=False
            if own:continue
            inspection=[flow]
            while inspection:
                value=inspection.pop()
                if isinstance(value,dict):
                    if 'type' in value and any(value.get('args',{}).get(name)==actor or name in value.get('args_from',{}) for name in ('actor','target','position_actor')):unobserved=False
                    inspection.extend(value.values())
                elif isinstance(value,list):
                    if value[:2]==['entities',actor] and value[2:]!=['initialized'] or value[:1]==['requests'] and len(value)>1 and isinstance(value[1],str) and value[1].startswith(actor+'.'):unobserved=False
                    inspection.extend(value)
        if unobserved:
            for node in initializer['nodes'].values():
                for edge in node['transitions']:edge['commands']=[command for command in edge.get('commands',[]) if command['type']!='actor.rig_parent']
    rig_actors = sorted({int(command['args']['actor']) for flow in catalog if flow['id'].endswith('.script.0') for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='actor.rig'})
    from .rig_assets import RigAssetImporter
    rig_programs={}
    dynamic_rig_selection=any(command['type']=='rig.animation' and 'slot' in command.get('args_from',{}) for flow in catalog for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]))
    for flow in catalog:
        for node in flow['nodes'].values():
            for edge in node['transitions']:
                for command in edge.get('commands',[]):
                    if dynamic_rig_selection and command['type']=='actor.rig':
                        actor=int(command['args']['actor']);resource=command['args']['asset']
                        rig=RigAssetImporter(disc,resource);programs=rig.parts(rig.data2[-2])
                        rig_programs.setdefault(actor,set()).update(index-1 for index,program in enumerate(programs) if index and program)
    rig_bodies={command['args']['actor'] for flow in catalog for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='actor.rig'}
    for flow in catalog:
        for node in flow['nodes'].values():
            for edge in node['transitions']:
                # FE46 changes the source body's own heading policy. A timer
                # actor without a model has no Gear root to rotate. Its actual
                # flags remain authored effects, independent of selected rigs.
                edge['commands']=[command for command in edge.get('commands',[]) if command['type']!='rig.heading' or command['args']['actor'] in rig_bodies]
    # The original selection is a finite index into this field's installed
    # mecha bodies. Bind each resource once in ordinary conditional flow edges.
    for flow in catalog:
        for node in flow['nodes'].values():
            expanded=[]
            for edge in node['transitions']:
                dynamic=[command for command in edge.get('commands',[]) if command['type']=='rig.animation' and 'slot' in command.get('args_from',{})]
                if not dynamic:expanded.append(edge);continue
                if len(dynamic)!=1 or len(edge['commands'])!=1 or not rig_actors:raise ValueError('A dynamic Gear selection has no single installed resource owner.')
                selected=dynamic[0]['args_from']['slot']
                for slot in range(len(rig_actors)):
                    bound=copy.deepcopy(edge);bound['when']={'all':[bound.get('when',{}),dict(path=selected,value=slot)]}
                    animation=bound['commands'][0]['args']['animation']
                    if animation not in rig_programs[rig_actors[slot]]:
                        # Shared source subroutines can select several bodies,
                        # although some bodies have null program slots. Keep
                        # those invalid choices guarded at their source branch.
                        bound['commands']=[];bound.setdefault('effects',[]).append(dict(op='require',path=selected,minimum=-1,maximum=-1,message=f'The selected field Gear has no original animation {animation}.'))
                    else:
                        bound['commands'][0].pop('args_from');bound['commands'][0]['args']['slot']=slot
                    expanded.append(bound)
                invalid=copy.deepcopy(edge);invalid['commands']=[];invalid.setdefault('effects',[]).append(dict(op='require',path=selected,minimum=0,maximum=len(rig_actors)-1,message='The field Gear slot exceeds its installed bodies.'));expanded.append(invalid)
            node['transitions']=expanded
    for flow in catalog:
        for node in flow['nodes'].values():
            for edge in node['transitions']:
                for command in edge.get('commands',[]):
                    if command['type']=='actor.rig_parent':
                        args=command['args'];slot=args.pop('slot');bone=args.pop('bone')
                        if slot>=len(rig_actors):raise ValueError('A model parent references an unbound Gear slot.')
                        command['type']='actor.parent';args.update(target=str(rig_actors[slot]),node='Bone'+str(bone-1) if bone else 'Gear')
                        continue
                    if command['type']=='particles.reset':
                        args=command['args']; mode=args.pop('mode'); rig=args.pop('rig'); bone=args.pop('bone')
                        if mode==0:
                            args.update(space='heading',heading_offset=-math.pi/2)
                        elif mode==1:
                            if rig>=len(rig_actors):raise ValueError('A particle anchor references an unbound rig slot.')
                            args.update(space='anchor',attachment=str(rig_actors[rig]),anchor='Bone'+str(bone-1) if bone else 'Gear',start_origin=True)
                        elif mode==2:args.update(space='model',start_origin=True)
                        elif mode==3:args.update(space='sprite',heading_offset=-math.pi/2)
                        else:raise ValueError('Unverified particle attachment mode: '+str(mode))
                        continue
                    if command['type']=='actor.animation' and int(command['args']['actor']) in rig_actors:
                        # setVisualAnimation maps field locomotion IDs to Gear
                        # programs; explicit IDs16+ address programID-16.
                        animation=command['args']['animation']
                        if animation<16:
                            if animation>=12:raise ValueError('Unverified field Gear locomotion animation.')
                            animation=(1,2,2,2,0,0,0,6,0,0,0,0)[animation]
                        else:animation-=16
                        command['type']='rig.animation';command['args']['animation']=animation
                        continue
                    if command['type']=='rig.bone_point':
                        args=command['args'];slot=args.pop('slot');bone=args.pop('bone')
                        if slot>=len(rig_actors):raise ValueError('A bone query references an unbound Gear slot.')
                        args.update(actor=str(rig_actors[slot]),anchor='Bone'+str(bone-1) if bone else 'Gear')
                        continue
                    if command['type']!='rig.animation':continue
                    slot = command['args'].pop('slot')
                    if slot>=len(rig_actors):raise ValueError('A Gear animation references an unbound rig slot.')
                    command['args']['actor'] = str(rig_actors[slot])
    for flow in catalog:
        parts = flow['id'].split('.')
        actor,slot = int(parts[3]),int(parts[5])
        if slot==0:continue
        own = f'{actor}.{slot}'
        paused = [dict(path=['entities',str(actor),'enabled'],value=False)]
        if any(effect.get('path')==['requests',own,'releasing'] for node in flow['nodes'].values() for edge in node['transitions'] for effect in edge.get('effects',[])):
            # A slice that disables its own actor (29) and then releases the slot (00) runs to the end; the
            # disabled entity is skipped from the next slice on (800a1ec8 / 800a1b70, see opcode 29).
            paused[0] = {'all':[paused[0],dict(path=['requests',own,'releasing'],value=False)]}
            requests[own]['releasing'] = False
            flow.setdefault('enter',[]).append(dict(op='set',path=['requests',own,'releasing'],value=False))
            flow.setdefault('on_end',[]).append(dict(op='set',path=['requests',own,'releasing'],value=False))
        for other in requests:
            if not other.startswith(f'{actor}.') or int(other.split('.')[1])<2 or other==own:continue
            busy = dict(path=['requests',other,'requested'],op='gt',value_path=['requests',other,'completed'])
            if slot==1:paused.append(busy)
            else:paused.append({'all':[busy,{'any':[dict(path=['requests',other,'priority'],op='lt',value_path=['requests',own,'priority']),{'all':[dict(path=['requests',other,'priority'],value_path=['requests',own,'priority']),dict(path=['requests',other,'order'],op='gt',value_path=['requests',own,'order'])]}]}]})
        generation=['entities',str(actor),'script_generation']
        flow.setdefault('enter',[]).append(dict(op='copy',path=['requests',own,'generation'],value_path=generation))
        flow['end_when']=[dict(when=dict(path=['requests',own,'generation'],op='ne',value_path=generation),reason='slots_cleared')]
        flow['cancel_wait_on_end']=True
        for node in flow['nodes'].values():
            for edge in node['transitions']:
                if edge.get('source',{}).get('bytes')=='92':
                    for name in requests:
                        if name.startswith(f'{actor}.'):
                            edge['effects'].extend(dict(op='copy',path=['requests',name,phase],value_path=['requests',name,'requested']) for phase in ('running','completed'))
        flow['pause_when'] = {'any':paused}
        flow['when'] = {'all':[dict(path=['first_tick'],value=True),dict(path=['checkpoint','pending'],value=False),flow['when'],{'not':flow['pause_when']}]}
    link_party_reinitialization(catalog,requests)
    entities = {}
    for actor in range(actor_count):
        x, y, z = struct.unpack_from('<3h', bundle, 0x190 + actor * 16 + 8)
        entities[str(actor)] = dict(initialized=False,enabled=True,update_tick=-1,flags0=0xb0,flags4=0x800,position=dict(x=x/64,y=-y/64,z=z/64),destination=dict(x=0,z=0),dialogue_style=dict(x=0,y=0,width=0,height=0,flags=0))
    actions = {'field.enter':{},'field.tick':dict(effects=[dict(op='copy',path=['entities',str(actor),'position'],scope='facts',value_path=['positions',str(actor)]) for actor in range(actor_count)]),'input.buttons':dict(effects=[dict(op='copy',path=['input','buttons'],scope='facts',value_path=['buttons']),dict(op='math',path=['input','accumulated'],operator='bit_or',value_path=['input','buttons'],bits=16,signed=False)])}
    # syncKernelAndFieldStates publishes the controlled actor's integer source
    # coordinates before scripts run. These globals drive the night descent's
    # lookout trigger, among other events; stale zeroes trigger it at map entry.
    if actor_count > 1:
        for offset,axis,scale in ((0x1e,'x',64),(0x20,'z',64),(0x22,'y',-64)):
            variables.setdefault(str(offset),0)
            coordinate=dict(op='copy',path=['vars',str(offset)],scope='facts',value_path=['positions',str(player_actor),axis],scale=scale,rounding='floor',bits=16,signed=not bool(script[offset//16]&(1<<((offset//2)%8))))
            actions['field.tick']['effects'].append(coordinate)
    # Initializers enqueue presentation commands that place party actors at
    # the selected entry. Normal scripts start on the first source frame,
    # after those placements have been presented and sampled into coordinates.
    actions['field.tick']['effects'].append(dict(op='set',path=['first_tick'],value=True))
    # Loading rebuilds scene-local actors and scripts from the installed field.
    # Apply the saved player pose after every source initializer has enqueued
    # its placement, before normal field scripts see their first source tick.
    checkpoint = dict(pending=False,position=dict(x=0,y=0,z=0),layer=0,heading=0,camera_sector=0)
    restoration = [dict(op='copy',path=['entities',str(player_actor),'position'],value_path=['checkpoint','position'])]
    for coordinate in actions['field.tick']['effects']:
        source = coordinate.get('value_path',[])
        if len(source)!=3 or source[:2]!=['positions',str(player_actor)]:continue
        restored = dict(coordinate,value_path=['checkpoint','position',source[2]])
        restored.pop('scope',None);restoration.append(restored)
    restoration.append(dict(op='set',path=['checkpoint','pending'],value=False))
    catalog.append(dict(id='field.checkpoint',auto_start=True,journal_transitions=False,
        when={'all':[dict(path=['checkpoint','pending'],value=True),dict(path=['initialized_count'],value=actor_count)]},entry='restore',
        nodes={'restore':dict(transitions=[dict(automatic=True,
            effects=restoration,
            commands=[dict(type=kind,args=dict(actor=str(player_actor)) if kind.startswith('actor.') else dict(ticks=1),args_from=bindings,**{'await':False}) for kind,bindings in (
                ('actor.position',dict(position=['checkpoint','position'])),
                ('actor.walkmesh',dict(layer=['checkpoint','layer'])),
                ('actor.face',dict(radians=['checkpoint','heading'])),
                ('camera.orbit',dict(sector=['checkpoint','camera_sector'])),
            )],end='complete')])}))
    interactions = {}
    for actor,slot in visited:
        if slot not in (2,3):continue
        entry=struct.unpack_from('<H',script,0x84+actor*64+slot*2)[0]
        # Native empty action scripts are disabled before actors can be selected.
        if not entry or script[0x84+actor_count*64+entry]==0:continue
        name = f'{actor}.{slot}'
        interactions.setdefault(str(actor),{})['interact' if slot==2 else 'contact'] = True
        actions[f'field.interact.{actor}.{slot}'] = dict(when={'all':[dict(path=['entities',str(actor),'enabled'],value=True),dict(path=['requests',name,'requested'],value_path=['requests',name,'completed'])]},effects=[dict(op='add',path=['request_order'],value=1),dict(op='copy',path=['requests',name,'order'],value_path=['request_order']),dict(op='set',path=['requests',name,'priority'],value=3 if slot==2 else 4),dict(op='add',path=['requests',name,'requested'],value=1)])
    # Equipment rewards share the retail item identifier space above 511.
    # Seed every referenced counter; the native addition must remain strict.
    inventory = {**{str(i):0 for i in range(512)},**initial['inventory']}
    for flow in catalog:
        for node in flow['nodes'].values():
            for edge in node['transitions']:
                for effect in edge.get('effects',[]):
                    path = effect.get('path',[])
                    if len(path)==2 and path[0]=='inventory':inventory.setdefault(str(path[1]),0)
    shop_world={}
    merchants=sorted({command['args']['merchant'] for flow in catalog for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='shop.open'})
    if merchants:
        from .shop_catalog import ShopCatalogImporter
        shop_world=dict(shop_catalog=[ShopCatalogImporter(disc,merchant).export_catalog() for merchant in merchants])
    gear_merchants=sorted({command['args']['merchant'] for flow in catalog for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='gear_shop.open'})
    if gear_merchants:
        from .gear_equipment import GearEquipmentImporter,GearMerchantImporter
        shop_world.update(gear_equipment=GearEquipmentImporter(disc).export_catalog(),gear_shop_catalog=[GearMerchantImporter(disc,merchant).export_catalog() for merchant in gear_merchants])
    if any(command['type']=='party.organize' for flow in catalog for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])):
        from .name_entry import NameEntryImporter
        shop_world.update(party_organization=dict(Names=NameEntryImporter(disc).names[:11]))
    name_slots=sorted({command['args']['index'] for flow in catalog for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='name.entry'})
    if name_slots:
        from .name_entry import NameEntryImporter
        shop_world.update(name_entry=NameEntryImporter(disc).export_catalog(name_slots))
    encounters=dict(period=0,count=0,reset_requested=False)
    if any(effect.get('path')==['encounters','period'] for flow in catalog for node in flow['nodes'].values() for edge in node['transitions'] for effect in edge.get('effects',[])):
        encounter_data=unpack(bundle[struct.unpack_from('<I',bundle,0x148)[0]:])
        package=FieldEventCompiler.encounter_rules(encounter_data[0x200:0x210],actor_count)
        encounters=package['world'];actions.update(package['actions'])
        actions['field.tick']['effects']+=package['actions']['field.encounter_input']['effects']
        for flow in catalog:
            for name,node in list(flow['nodes'].items()):
                for ordinal,edge in enumerate(node['transitions']):
                    commands=edge.get('commands',[])
                    if any(command['type']=='field.change' for command in commands):
                        edge['when']={'all':[edge.get('when',{}),dict(path=['battle_transition','pending'],value=False)]}
                    update=next((command for command in commands if command['type']=='actor.update'),None)
                    if update is None:continue
                    # The two native service flows lead the catalog, so they
                    # finish synchronously at the original player-update call
                    # before another actor can consume the campaign RNG.
                    checking=name+f'.encounter.{ordinal}';waiting=checking+'.waiting'
                    continuation=dict(automatic=True)
                    if 'end' in edge:continuation['end']=edge.pop('end')
                    else:continuation['to']=edge['to']
                    edge['to']=checking
                    flow['nodes'][checking]=dict(transitions=[dict(automatic=True,when=dict(path=['player','id'],value=update['args']['actor']),effects=[dict(op='add',path=['encounters','requested'],value=1)],to=waiting),dict(continuation)])
                    flow['nodes'][waiting]=dict(transitions=[dict(continuation,when=dict(path=['encounters','completed'],value_path=['encounters','requested']))])
        catalog=package['catalog']+catalog
    # Native fields address the real actor roots directly. Publish only the
    # three source kernel words; never copy a whole actor/world view each tick.
    source_tick=[]
    for effect in actions['field.tick']['effects']:
        if effect['path'][0]!='vars':continue
        native={key:value for key,value in effect.items() if key!='scope'}
        native['value_path']=['player','position',effect['value_path'][-1]]
        source_tick.append(native)
    source_tick.extend(dict(op='copy',path=['vars',str(0x3e+slot*2)],value_path=['party',str(slot)]) for slot in range(3))
    source_tick.append(dict(op='set',path=['first_tick'],value=True))
    catalog.insert(0,dict(id='field.source_tick',auto_start=True,journal_transitions=False,entry='wait',nodes={
        'wait':dict(transitions=[dict(automatic=True,commands=[dict(type='wait',args=dict(ticks=1),**{'await':True})],to='publish')]),
        'publish':dict(transitions=[dict(automatic=True,effects=source_tick,to='wait')]),
    }))
    # An interaction starts an ordinary WOL flow. Its existing source guards
    # and mutations are compiled once with the rest of the installed catalog.
    for action,definition in actions.items():
        if not action.startswith('field.interact.'):continue
        catalog.append(dict(id=action,start_action=action,repeatable=True,journal_transitions=False,
                            when=definition['when'],entry='request',nodes={
                                'request':dict(transitions=[dict(automatic=True,effects=definition['effects'],end='complete')])
                            }))
    field_rules={};operands=[catalog]
    while operands:
        operand=operands.pop()
        if isinstance(operand,dict):operands.extend(operand.values())
        elif isinstance(operand,list):
            if operand[-1:]==['query_root']:
                executable=disc.executable();load=struct.unpack_from('<I',executable,24)[0]
                field_rules=dict(square_roots=list(struct.unpack_from('<192h',executable,2048+0x80056a00-load)))
                break
            operands.extend(operand)
    bank_values={}
    try:bank_values=bind_variable_banks(catalog,actions)
    except ValueError as error:
        if not tolerate_unsupported:raise ValueError(f'Field{field} translation incomplete: {error}')
        errors.append(dict(actor=None, slot=None, error=f'Field{field}: {error}'))
    def bank_selection(effect):
        if effect.get('op')=='copy':return set(bank_values.get(tuple(effect['value_path']),()))
        return {effect['value']}
    audio_resources=sorted({value for flow in catalog for node in flow['nodes'].values() for edge in node['transitions'] for effect in edge.get('effects',[]) if effect.get('path')==['audio_bank'] for value in bank_selection(effect)})
    audio_requests=set()
    try:audio_requests.update(bind_movie_cues(disc,catalog))
    except ValueError as error:
        if not tolerate_unsupported:raise ValueError(f'Field{field} translation incomplete: {error}')
        errors.append(dict(actor=None, slot=None, error=f'Field{field}: {error}'))
    try:bind_variable_sounds(catalog,actions)
    except ValueError as error:
        if not tolerate_unsupported:raise ValueError(f'Field{field} translation incomplete: {error}')
        errors.append(dict(actor=None, slot=None, error=f'Field{field}: {error}'))
    texture_patches={}
    try:texture_patches=bind_variable_patches(catalog,actions)
    except ValueError as error:
        if not tolerate_unsupported:raise ValueError(f'Field{field} translation incomplete: {error}')
        errors.append(dict(actor=None, slot=None, error=f'Field{field}: {error}'))
    if audio_resources:
        for flow in catalog:
            # Preserve bank loads that dominate a sound in this source flow.
            # Cross-flow state remains conditional; a local load makes other
            # banks (and the unbanked installation) unreachable for that sound.
            # A bank named by a variable (fe b0 in fields 321, 725) is followed
            # with the literal values of that variable and of the flow's
            # variable sound together, so each bank keeps only the sounds the
            # script stores alongside it.
            effects_of=[effect for node in flow['nodes'].values() for edge in node['transitions'] for effect in edge.get('effects',[])]
            sources={tuple(effect['value_path']) for effect in effects_of if effect.get('path')==['audio_bank'] and effect.get('op')=='copy'}
            voices={tuple(command['args_from']['asset']) for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='sound.play' and 'asset' in command.get('args_from',{})}
            source=next(iter(sources)) if len(sources)==1 else None;voice=next(iter(voices)) if len(voices)==1 and source else None
            def transfer(states,edge):
                result=set()
                for bank,held,spoken in states:
                    for effect in edge.get('effects',[]):
                        path=tuple(effect.get('path',()))
                        literal=effect.get('value') if effect.get('op')=='set' and isinstance(effect.get('value'),int) and not isinstance(effect.get('value'),bool) else None
                        if path==('audio_bank',):
                            if effect.get('op')=='copy':
                                if tuple(effect['value_path'])==source and held is not None:bank=('bank',held)
                                else:bank=('banks',tuple(bank_selection(effect)))
                            else:bank=('bank',effect['value'])
                        elif source and path==source:held=literal
                        elif voice and path==voice:spoken=literal
                    result.add((bank,held,spoken))
                return result
            def banks(bank):
                if bank is None:return {None}
                return {bank[1]} if bank[0]=='bank' else set(bank[1])
            incoming={flow['entry']:{(None,0 if source else None,0 if voice else None)}}
            pending=[flow['entry']]
            while pending:
                name=pending.pop()
                for edge in flow['nodes'][name]['transitions']:
                    selected=transfer(incoming[name],edge)
                    target=edge.get('to')
                    if target is not None:
                        previous=incoming.setdefault(target,set())
                        if not selected<=previous:previous.update(selected);pending.append(target)
            for name,node in flow['nodes'].items():
                edges=[]
                for edge in node['transitions']:
                    sounds=[command for command in edge.get('commands',[]) if command['type']=='sound.play' and (isinstance(command['args'].get('asset'),int) or 'assets' in command['args'])]
                    if sounds:
                        from copy import deepcopy
                        states=transfer(incoming.get(name,{(None,None,None)}),edge)
                        selected=set().union(*(banks(bank) for bank,_,_ in states))
                        for resource in audio_resources if None in selected else sorted(selected):
                            spoken={value for bank,_,value in states if resource in banks(bank)}
                            variant=deepcopy(edge);variant['when']={'all':[edge.get('when',{}),dict(path=['audio_bank'],value=resource)]}
                            for command in variant['commands']:
                                if command['type']=='sound.play' and 'assets' in command['args']:
                                    if voice and tuple(command.get('args_from',{}).get('asset',()))==voice and None not in spoken and spoken:
                                        command['args']['assets']={number:sound for number,sound in command['args']['assets'].items() if int(number) in spoken}
                                    for number,sound in command['args']['assets'].items():
                                        alias=f'field-bank-{resource}.{sound}'
                                        command['args']['assets'][number]=alias;audio_requests.add(('field_sound',(resource<<16)|sound,'sound/'+alias))
                                    continue
                                if command['type']!='sound.play' or not isinstance(command['args'].get('asset'),int):continue
                                sound=command['args']['asset'];alias=f'field-bank-{resource}.{sound}'
                                command['args']['asset']=alias;audio_requests.add(('field_sound',(resource<<16)|sound,'sound/'+alias))
                            edges.append(variant)
                        if None not in selected:continue
                    edges.append(edge)
                node['transitions']=edges
    # Unbanked variable sounds come from the resident sequence, like literal ones.
    for flow in catalog:
        for node in flow['nodes'].values():
            for edge in node['transitions']:
                for command in edge.get('commands',[]):
                    if command['type']=='sound.play':audio_requests.update(('sound',sound,f'sound/{sound}') for sound in command['args'].get('assets',{}).values() if isinstance(sound,int))
    # Opcode 49 tables index script bytes; publish each referenced table as
    # the halfword at every byte offset from its base to the end of the code.
    code=script[0x84+struct.unpack_from('<I',script,0x80)[0]*0x40:]
    script_tables={effect['value_path'][1]:None for flow in catalog for node in flow['nodes'].values() for edge in node['transitions'] for effect in edge.get('effects',[]) if effect.get('op')=='copy' and effect.get('value_path',[None])[0]=='script_tables'}
    for key in script_tables:base=int(key,16);script_tables[key]=[struct.unpack_from('<H',code,offset)[0] for offset in range(base,len(code)-1)]
    if script_tables:shop_world=dict(shop_world,script_tables=script_tables)
    if any(effect.get('op')=='angle' for flow in catalog for node in flow['nodes'].values() for edge in node['transitions'] for effect in edge.get('effects',[])):
        # PsyQ ratan2's octant table at 80057030 in the owned executable.
        executable=disc.executable();load=struct.unpack_from('<I',executable,24)[0]
        shop_world=dict(shop_world,angle_table=list(struct.unpack_from('<1025h',executable,2048+0x80057030-load)))
    return dict(schema=1,presentation_hz=30,catalog=catalog,actions=actions,audio_requests=sorted(audio_requests),interactions=interactions,field_rules=field_rules,configuration=dict(transition_budget=16384,journal_lifecycle=False,batch_clock_completions=True),
                world=dict(checkpoint=checkpoint,battle_transition=dict(pending=False),screen_transition=dict(requested=0,running=0,completed=0,ticks=1),initialized_count=0,first_tick=False,request_order=0,random_seed=0,menu_mode=0,menu_open=False,encounters=encounters,encounters_enabled=True,vars={**variables,**{str(0x3e+slot*2):party[slot] if slot<len(party) else 255 for slot in range(3)},**({'0':initial_progress} if initial_progress is not None else {})}, party=party,party_frame_mask=initial['party_frame_mask'], available_party=initial['available_party'],character_stats=initial['character_stats'], mounted={str(i):False for i in range(11)},assigned_gears=initial['assigned_gears'], inventory=inventory, inventory_slots=initial['inventory_slots'], gold=initial['gold'], ammunition_counters=initial['ammunition_counters'], entities=entities, requests=requests, presentation=dict(interpolation={},orbit={},particle_values={}, movie_frame=0,
                    camera={component:{role:dict(x=0,y=0,z=0) for role in ('start','end')} for component in ('target','eye')}), input=dict(buttons=0,accumulated=0),**shop_world),
                source=dict(field=field, texture_animations=texture_animations, sprite_pages=sprite_pages, texture_patches=texture_patches, player_actor=player_actor, initial_progress=initial_progress, party=party, script_sha256=hashlib.sha256(script).hexdigest(), variable_signed={str(offset):not bool(script[offset//16]&(1<<((offset//2)%8))) for offset in sorted(set(map(int,variables))|{0x3e,0x40,0x42}|({0} if initial_progress is not None else set()))}), errors=errors)
