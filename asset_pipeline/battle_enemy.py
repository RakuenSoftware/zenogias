"""Install-time enemy-decision translation into WoL predicates and integer effects.

The enemy decision format is distinct from field and battle-event bytecode.
This compiler emits load-time authoring. WOL compiles synchronous enemy decisions
to native code; no source instruction decoder or decision node table runs in game.
Operations follow Noah's MIT enemyScript.cpp and verified retail handlers
8007b578 (word property), 8007bb70/8007bbd8 (drops). Commands 01..74 dispatch
from retail 8007ef6c through the table at 8006fc3c + (opcode-1)*4; every
instruction is four bytes (opcode, a, b, c). Unknown reachable instructions
fail conversion. Unreachable sibling routines are not imported.
"""
import hashlib
import struct


class BattleEnemyCompiler:
    def __init__(self, source, entry, limit, slot):
        if not 3 <= slot < 11 or not 0 <= entry < limit <= len(source):
            raise ValueError('Invalid enemy decision bounds or battle slot.')
        self.source, self.entry, self.limit, self.slot = source, entry, limit, slot
        self.base = ['battle_ai', 'enemies', str(slot)]
        self.scratch = ['battle_ai', 'scratch']
        self.contexts = ['battle_ai', 'contexts']
        self.program = 0
        self.nodes = {}
        self.attack_ids = set()
        self.animation_ids = set()
        self.context_types = set()
        self.ability_ids = set()

    @classmethod
    def from_enemy_set(cls, source, enemy_type, slot, *, program=0):
        # The file starts with eight selector offsets, one per enemy type.
        # Each selected block then has four program offsets; entry zero is
        # the turn routine; entries2/3 are reaction/end-turn routines. Keep
        # these two levels distinct (retail 801e4870).
        if len(source)<0x32 or not 0<=enemy_type<8 or program not in (0,2,3):
            raise ValueError('Invalid enemy-set script header.')
        pointers=struct.unpack_from('<8H',source)
        table=pointers[enemy_type]
        if not 0x32<=table<len(source)-8:
            raise ValueError('Missing enemy turn script table.')
        relative=struct.unpack_from('<H',source,table+program*2)[0]
        if relative==65535 and program in (2,3):return None
        limit=min([p for p in pointers if p>table]+[struct.unpack_from('<H',source,0x30)[0]])
        if relative<8: raise ValueError('Invalid enemy program subentry.')
        compiler=cls(source,table+relative,limit,slot);compiler.program=program
        return compiler

    # Entity-record fields reached through 80079ed8 (bytes) and 8007a280 (words).
    # Byte table 8006fb7c (24 cases at 80079f00..8007a23c): 2 Gear +3c (engine output, entity +e0), 4 +58,
    # 5 +59, 6 +5a, 7 +2d, 9 +5b, 10 +5c, 11 +5e, 12 +5f, 13 +60. The others (+4, +56, +e3, +5d, +61, +64..+67,
    # +13c, +b6, +140..+142) are not converted.
    BYTE_PROPERTIES={2:'gear_engine_output',4:'attack',5:'defence',6:'agility',7:'armour',9:'ether',10:'ether_defence',11:'hit',12:'evade',13:'special_accuracy'}
    # Word table 8006fbdc (24 cases at 8007a2a8..8007a5e4, 0x24 bytes apart): 0 +4e, 1 +4c, 2..11 the status words
    # +7c..+8e, 12..20 +110..+12a, 21..23 the status words +34..+38.
    WORD_PROPERTIES={0:'max_hp',1:'hp',**{2+index:f'status{0x7c+2*index:x}' for index in range(10)},21:'status34',22:'status36',23:'status38'}

    def instruction(self, pc):
        if pc < self.entry or pc + 4 > self.limit or (pc-self.entry) % 4:
            raise ValueError(f'Enemy decision leaves its routine at {pc:#x}.')
        return tuple(self.source[pc:pc+4])

    def variable(self, bank, index):
        if bank not in ('bytes', 'words') or not 0 <= index < (16 if bank == 'bytes' else 8):
            raise ValueError('Invalid enemy variable index.')
        return self.base + [bank, str(index)]

    # Destination word of every converted command that stores a word variable.
    WORD_WRITERS={0x05:0,0x26:2,0x2c:0,0x40:0,0x41:0,0x43:0,0x47:0,0x4a:0,0x54:0,0x56:0,0x64:0,0x65:0,0x66:0,0x67:0}
    WORD_PRESERVING=frozenset((0x01,0x04,0x06,0x08,0x0c,0x28,0x29,0x2b,0x2f,0x39,0x3a,0x3b,0x3c,0x3d,0x3e,0x4f,0x50,0x52,0x58,0x59,0x62,0x63,0x69,0x70,0x72,0x74))

    def holds_self_mask(self, pc, word):
        """Prove that word[word] is this enemy's own mask whenever pc executes.

        A program is a list of groups: condition instructions (80..ef) and
        then commands. A failed condition skips to the next condition after
        the group's commands; FD/FF end the run. Every run that reaches pc
        therefore passed each earlier always-true (80) group, so a `64 word`
        there (retail 8007e1d0, 80089c08(slot)) reaches pc unless a later
        instruction in program order can store that word again.
        """
        known=False;always=False;commands=True;at=self.entry
        while at<pc:
            op,a,b,c=self.instruction(at)
            if 0x80<=op<0xf0:
                if commands:always=True;commands=False
                if op!=0x80:always=False
            else:
                commands=True
                if op in (0xfd,0xff):always=False
                elif op==0x64 and a==word:known=known or always
                elif op in self.WORD_WRITERS:
                    if (a,b,c)[self.WORD_WRITERS[op]]==word:known=False
                elif op not in self.WORD_PRESERVING:known=False
            at+=4
        return known

    def prepared_abilities(self):
        """The (attack animation, ability word) pairs whose drawing runs after the ability was prepared.

        Context 13 (case 800795c4 of the context dispatcher 8007942c) queues 800791fc: drawing action f4 with
        the context's bytes 4..5 as its word (800785d4 -> record +172h). The sprite step's f4 case (800b9420)
        loads that resource with 800bf600 -> 800b7c34 into the battle-wide buffer 800594f0 and keeps the program
        index (word >> 9) in 800c3df0; nothing casts it. A later drawing's effect op c3 2f casts whatever that
        buffer holds (800b4674 -> 800bf730 -> 800b9fb4 -> 800b7e94). Within one command group (between a
        condition and the next one, or FD/FF) an attack context therefore draws with the ability the group
        prepared before it. Any other layout (a preparation that outlives its group, an animation byte written
        from a word) is rejected here; an attack with no pair compiles without a prepared ability.
        """
        pairs=set();prepared=None;animation=0;dynamic=False
        for pc in range(self.entry,self.limit,4):
            op,a,b,c=self.source[pc:pc+4]
            if 0x80<=op<0xf0 or op in (0xfd,0xff):
                if prepared is not None and op not in (0xfd,0xff):raise ValueError(f'An enemy ability preparation outlives its command group at {pc:#x}.')
                prepared=None;animation=0;dynamic=False;continue
            if op==0x52 and a<=2<=a+1:dynamic=True
            elif op==0x3d and a<=2<=a+1:animation=b if a==2 else c
            elif op==1 and a==2:animation=b
            elif op==1 and a==0:
                if b==13:
                    if pc<self.entry+4 or self.source[pc-4:pc-2]!=bytes((0x3d,4)):raise ValueError('A queued ability needs its authored literal argument.')
                    prepared=struct.unpack_from('<H',self.source,pc-2)[0]
                elif b==1 and prepared is not None:
                    if dynamic:raise ValueError(f'A prepared ability attack takes its animation from a word at {pc:#x}.')
                    pairs.add(((animation+128)%256-128,prepared))
                animation=0;dynamic=False
        return sorted(pairs)

    def compile(self):
        pending = [(self.entry, 0)]
        def key(pc, cursor): return f'pc.{pc:04x}.context.{cursor}'
        def set_(path, value): return dict(op='set', path=path, value=value)
        def copy(path, value_path): return dict(op='copy', path=path, value_path=value_path)
        def math(path, operator, value=None, value_path=None, bits=32):
            return dict(op='math', path=path, operator=operator, bits=bits, signed=False,
                        **(dict(value_path=value_path) if value_path is not None else dict(value=value)))
        def remainder(path, divisor):
            # Use the existing shared integer primitives, preserving low-byte
            # modulo RNG rather than WoL's scaled random(maximum) distribution.
            temp = self.scratch+['quotient']
            return [copy(temp,path), math(temp,'div',divisor), math(temp,'mul',divisor),math(path,'sub',value_path=temp)]
        while pending:
            pc, cursor = pending.pop()
            name = key(pc,cursor)
            if name in self.nodes: continue
            op,a,b,c = self.instruction(pc)
            effects=[]; conditions=None; next_cursor=cursor
            target=pc+4
            def edge(destination, effects=(), when=None):
                result=dict(automatic=True, effects=list(effects))
                if when is not None: result['when']=when
                if destination is None: result['end']='complete'
                else:
                    result['to']=key(*destination); pending.append(destination)
                return result
            def context_write(offset, values):
                if cursor >= 32 or offset+len(values)>8:
                    raise ValueError(f'Enemy decision context overflow at {pc:#x}.')
                for i,value in enumerate(values): effects.append(set_(self.contexts+[str(cursor),str(offset+i)],value))
            if op in (0xfd,0xff):
                self.nodes[name]=dict(transitions=[edge(None)]); continue
            if op == 1:
                context_write(a,[b]); next_cursor += a==0
                if a==1:self.attack_ids.add(b)
                if a==2:self.animation_ids.add((b+128)%256-128)
                if a==0:self.context_types.add(b)
                if a==0:
                    # Lower committed source contexts to semantic action records
                    # during conversion. The host consumes named fields; it
                    # never needs to dispatch source context byte offsets.
                    kind={0:'end',1:'attack',2:'approach',3:'default_animation',4:'animation',7:'copy_enemy',12:'show_name',13:'prepare_ability',14:'delay',15:'camera',16:'hide_name'}.get(b)
                    if kind is None:raise ValueError(f'Untranslated enemy action context {b} at {pc:#x}.')
                    if self.program==2 and kind not in ('end','show_name','delay','hide_name'):
                        # Retail 800793f0 queues a reaction's contexts behind the player's attack; an
                        # attack context (80078998) would evaluate and commit inside the reaction,
                        # before the player's own commit. No disc-1 reaction reaches one.
                        raise ValueError(f'Unconverted reaction action context {b} at {pc:#x}.')
                    if b==13:
                        if pc<self.entry+4 or self.source[pc-4:pc-2]!=bytes((0x3d,4)):raise ValueError('A queued ability needs its authored literal argument.')
                        self.ability_ids.add(struct.unpack_from('<H',self.source,pc-2)[0])
                    effects.append(dict(op='combat',path=['battle_ai'],command='xenogears.ai.append_action',arguments=dict(cursor=cursor,kind=kind)))
            elif op == 4:
                effects.append(set_(self.variable('bytes',a),b))
            elif op==5:
                # Retail 8007a92c stores the unsigned 16-bit literal b|c<<8
                # in word[a] (800d3420 + enemy*64 + a*2).
                effects.append(set_(self.variable('words',a),b|(c<<8)))
            elif op==6:
                # Retail 8007a968 stores an unsigned 16-bit literal in the
                # separate four-entry 28.4 resource bank.
                if a>=4:raise ValueError('Invalid enemy fixed-point variable.')
                effects.append(set_(self.base+['fixed',str(a)],(b+c*256)<<4))
            elif op==0x2f:
                # Retail 8007b7b0 updates Gear resources immediately for an
                # enemy. Party writes instead publish a separate context20.
                # Verify the self-mask's reaching definition before lowering
                # this enemy-only source form to its direct canonical field.
                if a>=4 or b>1 or c>=8:raise ValueError('Unconverted enemy Gear resource operand.')
                previous=pc-4
                while previous>=self.entry and self.source[previous] in (6,0x2f):previous-=4
                if previous<self.entry or tuple(self.source[previous:previous+4])!=(0x64,c,0,0):raise ValueError('Gear resource assignment requires its verified enemy self mask.')
                effects.append(copy(['battle_slots',str(self.slot),'gear_hp' if b else 'gear_max_hp'],self.base+['fixed',str(a)]))
            elif op==0x28:
                # Retail 8007b3b0 -> 80079ed8(enemy+3,a,b,write): the byte-property
                # table 8006fb7c selects a field of the acting enemy's own entity
                # record (800ccce8 + slot*0x170) and stores b. Selector 6 is
                # agility +5a, which the readiness reload 80098af8 reads at its
                # next draw; selector 9 is ether +5b. c is not read.
                if a not in self.BYTE_PROPERTIES:raise ValueError(f'Unverified enemy byte-property selector {a} at {pc:#x}.')
                effects.append(set_(['battle_slots',str(self.slot),self.BYTE_PROPERTIES[a]],b))
            elif op==0x29:
                # Retail 8007b3e4 -> 8007a280(enemy+3,a,b|c<<8,write): the
                # word-property table 8006fbdc. Selector 0 is maximum HP +4e,
                # 1 is current HP +4c and 3 is the status-immunity word +7e.
                # The store is a raw halfword: no status bit changes with it.
                # Selector 2 (+7c) is not converted as a raw store: the slot's status7c is its Gear's when mounted.
                if a not in self.WORD_PROPERTIES or a==2:raise ValueError(f'Unverified enemy word-property selector {a} at {pc:#x}.')
                effects.append(set_(['battle_slots',str(self.slot),self.WORD_PROPERTIES[a]],b|(c<<8)))
            elif op==0x2b:
                # Retail 8007b4b8: the target is the first masked entity of
                # word[c] (80079e7c). A party target instead stores context
                # type 0x20 at 800d2e5c and advances the context cursor; any
                # other target, including the sentinel of an empty mask, has
                # byte property b (table 8006fb7c) set to byte[a]. Only the
                # acting enemy itself is a proven target here.
                self.variable('bytes',a);self.variable('words',c)
                if b not in self.BYTE_PROPERTIES:raise ValueError(f'Unverified enemy byte-property selector {b} at {pc:#x}.')
                if not self.holds_self_mask(pc,c):raise ValueError(f'Enemy byte-property assignment requires its verified enemy self mask at {pc:#x}.')
                effects.append(copy(['battle_slots',str(self.slot),self.BYTE_PROPERTIES[b]],self.variable('bytes',a)))
            elif op==0x63:
                # Retail 8007e154 stores a in the acting enemy's placement byte
                # 800c3eb7. Bit 0x80 then calls 80087edc(slot,slot), which
                # returns because both rows are equal; any other value calls
                # 800883ac, which removes the enemy from its formation row
                # (count 800d301c decremented, member bit 800d301d cleared).
                effects.append(dict(op='combat',path=self.base,command='xenogears.ai.set_hidden',arguments=dict(slot=self.slot,value=a)))
            elif op==0x69:
                # Retail 8007e674: the acting enemy's pending damage packet
                # becomes amount zero (800d2c54 + slot*4) of type 4, the miss
                # result (800d2c88 + slot). No operand is read.
                effects += [set_(['battle_slots',str(self.slot),'damage_amount'],0),set_(['battle_slots',str(self.slot),'damage_type'],4)]
            elif op==0x74:
                # Retail 8007e934 -> 80078508: every filled slot 0..10 reloads
                # its readiness and saved readiness through 80098af8 (one RNG
                # draw each, in slot order), an empty slot stores 0xff, and all
                # ready and half-step cells clear. The turn order and cursor
                # stay. No operand is read.
                effects.append(dict(op='combat',path=['battle_ai'],command='xenogears.ai.reload_readiness',arguments={}))
            elif op==0x70:
                # Retail 8007e7c0 writes the live event's halfword bank.
                effects += [set_(['battle_event_variables',str(a)],b),set_(['battle_script','combat_active'],False)]
            elif op==0x72:
                # Retail8007e8ac changes the first byte of a formation route;
                # zero reopens access between these two on-foot rows.
                if a>=4 or b>=4:raise ValueError('Unverified enemy formation route.')
                effects.append(set_(['battle_layout','accessible',str(a),str(b)],c==0))
            elif op in (0x58,0x59,0x65,0x66):
                # Retail 8007d5b0 (58) counts into byte[a] the party slots
                # 0..2 whose status word +7c has neither c000 bit. Unlike its
                # enemy twin 8007d610 (59) it tests neither the filled table
                # 800d2dcc nor the hidden byte, so an empty party slot (status
                # zero) is counted; b and c are not read.
                output=self.variable('bytes' if op in (0x58,0x59) else 'words',a)
                candidates=range(3,11) if op in (0x59,0x66) else range(3)
                begin=name+'.select';self.nodes[name]=dict(transitions=[dict(automatic=True,effects=[set_(output,0)],to=begin)])
                for candidate in candidates:
                    node=begin if candidate==candidates.start else name+f'.select.{candidate}'
                    following=name+f'.select.{candidate+1}' if candidate+1<candidates.stop else key(target,cursor)
                    conditions=[dict(path=['battle_slots',str(candidate),'filled'],value=True),dict(path=['battle_slots',str(candidate),'hidden'],value=False),{'not':dict(path=['battle_slots',str(candidate),'status7c'],op='mask',value=0xc000)}]
                    if op==0x58:conditions=conditions[2:]
                    if op in (0x65,0x66) and b in (1,2):conditions.append(dict(path=['battle_slots',str(candidate),'mounted'],value=b==1))
                    self.nodes[node]=dict(transitions=[dict(automatic=True,when={'all':conditions},effects=[math(output,'add',1) if op in (0x58,0x59) else math(output,'set_bit',candidate,bits=16)],to=following),dict(automatic=True,to=following)])
                pending.append((target,cursor));continue
            elif op == 8:
                # Retail 8007a9d0 adds in an integer and saturates before storing.
                output=self.variable('bytes',a);temporary=self.scratch+['quotient']
                effects=[copy(temporary,output),math(temporary,'add',b)]
                self.nodes[name]=dict(transitions=[edge((target,cursor),effects+[set_(output,255)],dict(path=output,op='gt',value=255-b)),edge((target,cursor),effects+[copy(output,temporary)])]);continue
            elif op == 0x0c:
                if b==0: raise ValueError('Enemy modulo by zero.')
                effects += remainder(self.variable('bytes',a),b)
            elif op == 0x26:
                # Retail 8007b310: OR word[a] and word[b] into word[c].
                output=self.variable('words',c);temporary=self.scratch+['quotient']
                effects += [copy(temporary,self.variable('words',a)),math(temporary,'bit_or',value_path=self.variable('words',b),bits=16),copy(output,temporary)]
            elif op == 0x2c:
                # Retail 8007b578 reads the first masked entity through
                # 80079e7c. Property1 is current normal HP (+4c), not Gear HP.
                # Property2 (word-property table 8006fbdc, entry 8007a2f0) is
                # the status word +7c. An empty mask selects the zeroed
                # sentinel entity after the eleven combatants.
                # The same table reads the other words: 0 maximum HP +4e, 2..11 the status words +7c..+8e and
                # 21..23 +34..+38 (selectors 12..20, +110..+12a, are not converted).
                if b not in self.WORD_PROPERTIES:raise ValueError(f'Unverified enemy word-property selector {b} at {pc:#x}.')
                mask=self.variable('words',c);output=self.variable('words',a)
                choices=[]
                for candidate in range(12):
                    read=[set_(output,0)] if b!=1 and candidate==11 else [copy(output,['battle_slots',str(candidate),self.WORD_PROPERTIES[b]]),math(output,'bit_and',65535,bits=16)]
                    choices.append(edge((target,cursor),read,dict(path=mask,op='mask',value=1<<candidate) if candidate<11 else None))
                self.nodes[name]=dict(transitions=choices);continue
            elif op in (0x39,0x3a):
                effects.append(set_(['battle_slots',str(self.slot),'exp_reward' if op==0x39 else 'gold_reward'],a|(b<<8)))
            elif op in (0x3b,0x3c):
                drop='primary' if op==0x3c else 'secondary'
                for field,value in (('class',a),('item',b),('chance',c)):
                    effects.append(set_(['battle_slots',str(self.slot),f'{drop}_drop_{field}'],value))
            elif op == 0x3d:
                context_write(a,[b,c])
            elif op == 0x3e:
                path=self.variable('bytes',a)
                if b==0: effects.append(set_(path,0))
                else:
                    effects += [dict(op='random',path=path,maximum=32767,seed_path=['random_seed']),math(path,'bit_and',255)]
                    if b<255: effects += remainder(path,b+1)
            elif op == 0x52:
                if a>6:raise ValueError('An enemy context word must fit its eight-byte packet.')
                if cursor>=32: raise ValueError('Enemy decision context overflow.')
                word=self.variable('words',b)
                temporary=self.scratch+['quotient']
                for offset,operator,operand in ((a,'bit_and',255),(a+1,'shift_right',8)):
                    path=self.contexts+[str(cursor),str(offset)]
                    effects += [copy(temporary,word),math(temporary,operator,operand),copy(path,temporary)]
            elif op==0x67:
                # Retail8007e438: all visible living party slots in the first
                # masked participant's row, including stunned/protected allies.
                self.variable('words',a);self.variable('words',b)
                effects.append(dict(op='combat',path=self.base,command='xenogears.ai.party_row_targets',arguments=dict(slot=self.slot,destination=a,source=b)))
            elif op == 0x64:
                effects.append(set_(self.variable('words',a),1<<self.slot))
            elif op in (0x40,0x41,0x43,0x4a):
                self.variable('words',a)
                # Selection resolves synchronously, including every repeated
                # retail RNG draw. The installed format names the target policy.
                effects.append(dict(op='combat',path=self.base,command='xenogears.ai.choose_target',arguments=dict(slot=self.slot,word=a,mounted=op==0x4a,row_mode='same' if op==0x41 else 'other' if op==0x43 else 'any',allow_protected=b!=0)))
            elif op==0x47:
                # Retail 8007c678: word[a] becomes the mask (80089c08) of the
                # party slot 0..2 with the lowest current HP (+4c, unsigned
                # halfword; a later slot wins ties) among those passing
                # 8007a628: filled, not hidden, status +7c without c002.
                # b==0 additionally rejects protected slots (+84 bit 20).
                # With no candidate the initial index zero still publishes
                # slot 0's mask.
                output=self.variable('words',a);lowest=self.scratch+['quotient']
                self.nodes[name]=dict(transitions=[dict(automatic=True,effects=[set_(lowest,65535),set_(output,1)],to=name+'.lowest.0')])
                for candidate in range(3):
                    actor=['battle_slots',str(candidate)];following=name+f'.lowest.{candidate+1}' if candidate<2 else key(target,cursor)
                    conditions=[dict(path=actor+['filled'],value=True),dict(path=actor+['hidden'],value=False),{'not':dict(path=actor+['status7c'],op='mask',value=0xc002)}]
                    if b==0:conditions.append({'not':dict(path=actor+['status84'],op='mask',value=0x20)})
                    conditions.append(dict(path=actor+['hp'],op='lte',value_path=lowest))
                    self.nodes[name+f'.lowest.{candidate}']=dict(transitions=[dict(automatic=True,when={'all':conditions},effects=[copy(lowest,actor+['hp']),set_(output,1<<candidate)],to=following),dict(automatic=True,to=following)])
                pending.append((target,cursor));continue
            elif op==0x48:
                # Retail 8007c75c is 47 over the enemy slots 3..10: word[a] becomes the mask of the enemy with
                # the lowest current HP (+4c, unsigned; a later slot wins ties) among those passing 8007a628
                # (filled, visible, entity +7c without c002, and without the protected bit 20 when b is zero).
                # With no candidate the initial index zero publishes slot 0's mask.
                output=self.variable('words',a);lowest=self.scratch+['quotient']
                self.nodes[name]=dict(transitions=[dict(automatic=True,effects=[set_(lowest,65535),set_(output,1)],to=name+'.lowest.3')])
                for candidate in range(3,11):
                    actor=['battle_slots',str(candidate)];following=name+f'.lowest.{candidate+1}' if candidate<10 else key(target,cursor)
                    conditions=[dict(path=actor+['filled'],value=True),dict(path=actor+['hidden'],value=False),{'not':dict(path=actor+['entity_status7c'],op='mask',value=0xc002)}]
                    if b==0:conditions.append(dict(path=actor+['protected'],value=False))
                    conditions.append(dict(path=actor+['hp'],op='lte',value_path=lowest))
                    self.nodes[name+f'.lowest.{candidate}']=dict(transitions=[dict(automatic=True,when={'all':conditions},effects=[copy(lowest,actor+['hp']),set_(output,1<<candidate)],to=following),dict(automatic=True,to=following)])
                pending.append((target,cursor));continue
            elif op == 0x54:
                self.variable('words',a)
                effects.append(dict(op='combat',path=self.base,command='xenogears.ai.choose_loadout',arguments=dict(slot=self.slot,word=a,loadout=b)))
            elif op == 0x56:
                self.variable('words',a)
                effects.append(dict(op='combat',path=self.base,command='xenogears.ai.choose_hidden_enemy',arguments=dict(slot=self.slot,word=a,allow_protected=b!=0)))
            elif op in (0x4f,0x50):
                # Retail 8007cfb8 (50) counts into byte[a] the enemy slots 3..10
                # that pass 8007a628(slot,0) and stand in the row (800c3eb4) of
                # the first masked entity of word[b]; 8007cea4 (4f) is the same
                # loop over party slots 0..2. c is not read.
                self.variable('bytes',a);self.variable('words',b)
                effects.append(dict(op='combat',path=self.base,command='xenogears.ai.count_party_row' if op==0x4f else 'xenogears.ai.count_row',arguments=dict(slot=self.slot,byte=a,word=b)))
            elif op==0x9b:
                # Retail 8007ef44 returns placement byte 800c3eb7 >> 7: only
                # the reserve bit, not the other values command 63 stores.
                conditions=dict(path=['battle_slots',str(self.slot),'reserve'],value=True)
            elif op in (0x80,0x9a):
                pass
            elif op==0x62:
                # Retail table entry 8006fc3c+61*4 is the dispatcher's common
                # exit 8007f89c itself: no handler runs, no operand is read
                # and only the program counter advances. The reaction runner
                # 80079ab0 alone tests the opcode first (80079bb0) and then
                # returns 1, which ends an on-foot attacker's turn.
                if self.program==2:effects.append(set_(['battle_ai','reaction_ends_turn'],True))
            elif op in (0x81,0x82,0x83,0x85,0x8f,0x90):
                word=op in (0x82,0x90)
                conditions=dict(path=self.variable('words' if word else 'bytes',a),op={0x81:'eq',0x82:'eq',0x83:'lte',0x85:'gte',0x8f:'ne',0x90:'ne'}[op],value=b+c*256 if word else b)
            elif op in (0x84,0x86,0x87,0x88,0x89,0x8a,0x8b,0x8c,0x8d,0x8e,0x91,0x92,0x93,0x94):
                # Opcodes 80..9b are clauses, not commands: the routine loop
                # (800799c8) sends them to 8007f8c0, whose table 8006fe0c +
                # (opcode-0x80)*4 names one predicate each. These compare a
                # byte (800d3430 + enemy*64), a word (800d3420) or a 32-bit
                # resource cell (800d3410, four entries) with a literal or
                # with a second cell of the same bank, all unsigned:
                #   84 8007ea08 word[a] <= b|c<<8     86 8007ea84 word[a] >= b|c<<8
                #   87 8007eac8 byte[a] == byte[b]    88 8007eb08 word[a] == word[b]
                #   89 8007eb50 byte[a] <= byte[b]    8a 8007eb90 word[a] <= word[b]
                #   8b 8007ebd8 byte[a] & b           8c 8007ec10 word[a] & (b+(c<<8))
                #   8d 8007ec54 byte[a] & byte[b]     8e 8007ec94 word[a] & word[b]
                #   91 8007ed58 byte[a] != byte[b]    92 8007ed98 word[a] != word[b]
                #   93 8007ede0 cell[a] == cell[b]    94 8007ee28 cell[a] <= cell[b]
                bank,operator,literal={0x84:('words','lte',True),0x86:('words','gte',True),0x87:('bytes','eq',False),0x88:('words','eq',False),0x89:('bytes','lte',False),0x8a:('words','lte',False),0x8b:('bytes','mask',True),0x8c:('words','mask',True),
                    0x8d:('bytes','mask',False),0x8e:('words','mask',False),0x91:('bytes','ne',False),0x92:('words','ne',False),0x93:('fixed','eq',False),0x94:('fixed','lte',False)}[op]
                def cell(index):
                    if bank!='fixed':return self.variable(bank,index)
                    if index>=4:raise ValueError('Invalid enemy fixed-point variable.')
                    return self.base+['fixed',str(index)]
                conditions=dict(path=cell(a),op=operator,**(dict(value=b+c*256 if bank=='words' else b) if literal else dict(value_path=cell(b))))
            elif op==0x2e:
                # Retail 8007b6c0 loads resource cell a (800d3410 + enemy*64 +
                # a*4). Selector b==1 reads the word at +104 of the first
                # combatant in mask word[c] (80079e7c: lowest set slot, else
                # the zeroed sentinel after the eleven): its current Gear HP,
                # the cell 2f selector 1 writes back. Selector 2 copies the
                # word at 8006ef58, whose writers are not established. Any
                # other selector returns without a write.
                if a>=4:raise ValueError('Invalid enemy fixed-point variable.')
                if b==2:raise ValueError('Unverified enemy resource selector 2 (global 8006ef58).')
                if b==1:
                    mask=self.variable('words',c);output=self.base+['fixed',str(a)]
                    self.nodes[name]=dict(transitions=[edge((target,cursor),[copy(output,['battle_slots',str(candidate),'gear_hp'])] if candidate<11 else [set_(output,0)],dict(path=mask,op='mask',value=1<<candidate) if candidate<11 else None) for candidate in range(12)]);continue
            elif op in (0x4b,0x44):
                # Retail 8007c33c (44) is the same loop with two other filters: the candidate's row byte
                # (800c3eb4 + slot*0x1c) differs from the acting enemy's own, and it is not mounted
                # (800d32a1 + slot*8 zero). The acting enemy always fails the row test.
                # Retail 8007cb20 clears word[a], collects the enemy slots 3..10
                # that pass 8007a628 (filled 800d2dcc, visibility byte 800c3eb7
                # zero, status +7c without c002 and, when b is zero, +84
                # without the protected bit 20) and are mounted (800d32a1 +
                # slot*8), then stores the mask (80089c08) of entry
                # 8001bd40(0, count-1): entry 0 without a draw for one
                # candidate, otherwise the low byte of one draw modulo the
                # count. With no candidate the word stays zero.
                output=self.variable('words',a);remaining=self.scratch+['quotient'];done=key(target,cursor)
                def candidate(slot):
                    actor=['battle_slots',str(slot)]
                    placement=[dict(path=actor+['mounted'],value=True)] if op==0x4b else [dict(path=actor+['row'],op='ne',value_path=['battle_slots',str(self.slot),'row']),dict(path=actor+['mounted'],value=False)]
                    return {'all':[dict(path=actor+['filled'],value=True),dict(path=actor+['hidden'],value=False),{'not':dict(path=actor+['entity_status7c'],op='mask',value=0xc002)}]+([dict(path=actor+['protected'],value=False)] if b==0 else [])+placement}
                self.nodes[name]=dict(transitions=[dict(automatic=True,effects=[set_(output,0)],to=name+'.count.3')])
                for slot in range(3,11):
                    following=name+f'.count.{slot+1}' if slot<10 else name+'.draw'
                    self.nodes[name+f'.count.{slot}']=dict(transitions=[dict(automatic=True,when=candidate(slot),effects=[math(output,'add',1,bits=16)],to=following),dict(automatic=True,to=following)])
                # The count lives in the destination word until the index replaces it.
                draws=[dict(automatic=True,when=dict(path=output,value=0),to=done),dict(automatic=True,when=dict(path=output,value=1),effects=[set_(remaining,0),set_(output,0)],to=name+'.pick.3')]
                for count in range(2,9):
                    draws.append(dict(automatic=True,when=dict(path=output,value=count),effects=[dict(op='random',path=remaining,maximum=32767,seed_path=['random_seed']),math(remaining,'bit_and',255),set_(output,0)],to=name+f'.index.{count}'))
                    self.nodes[name+f'.index.{count}']=dict(transitions=[dict(automatic=True,effects=[copy(output,remaining),math(output,'div',count,bits=16),math(output,'mul',count,bits=16),math(remaining,'sub',value_path=output),set_(output,0)],to=name+'.pick.3')])
                self.nodes[name+'.draw']=dict(transitions=draws)
                for slot in range(3,11):
                    following=name+f'.pick.{slot+1}' if slot<10 else done
                    self.nodes[name+f'.pick.{slot}']=dict(transitions=[dict(automatic=True,when={'all':[candidate(slot),dict(path=remaining,value=0)]},effects=[set_(output,1<<slot)],to=done),dict(automatic=True,when=candidate(slot),effects=[math(remaining,'sub',1)],to=following),dict(automatic=True,to=following)])
                pending.append((target,cursor));continue
            elif op==0x73:
                # Retail 8007e8e0 stores the slot of the first combatant in mask
                # word[a] (80079e7c), plus one, in 800d2dc0. The turn selector
                # 800723e0 consumes that byte before it walks the turn order:
                # the named combatant becomes the current actor, its ready
                # flag (800d2de4 + slot) is set and its readiness counter
                # (800d2e06 + slot*2) cleared. An empty mask yields 12, a slot
                # outside the eleven combatants, which the runtime refuses.
                mask=self.variable('words',a);forced=['battle_turns','forced_actor']
                self.nodes[name]=dict(transitions=[edge((target,cursor),[set_(forced,candidate+1)],dict(path=mask,op='mask',value=1<<candidate) if candidate<11 else None) for candidate in range(12)]);continue
            else:
                raise ValueError(f'Unsupported enemy decision opcode {op:02x} at {pc:#x}.')
            transitions=[edge((target,next_cursor),effects,conditions)]
            if conditions is not None:
                # A failed clause skips its remaining conditions, then all
                # commands (including FD/FF), to the next condition block.
                skipped=target
                while self.instruction(skipped)[0]>127: skipped+=4
                while ((self.instruction(skipped)[0]+128)&255)>111: skipped+=4
                transitions.append(edge((skipped,cursor)))
            self.nodes[name]=dict(transitions=transitions)
        clear=[dict(op='combat',path=['battle_ai'],command='xenogears.ai.begin',arguments={})]
        self.nodes['start']=dict(transitions=[dict(automatic=True,effects=clear,to=key(self.entry,0))])
        # A source decision runs synchronously. Straight-line assignments
        # form one ordered mutation batch; only actual clauses retain branches.
        # Never merge an entry reached by another branch or a cycle.
        incoming={key:set() for key in self.nodes}
        for origin,node in self.nodes.items():
            for edge in node['transitions']:
                if edge.get('to') in incoming:incoming[edge['to']].add(origin)
        for origin in list(self.nodes):
            if origin not in self.nodes:continue
            while len(self.nodes[origin]['transitions'])==1:
                edge=self.nodes[origin]['transitions'][0];following=edge.get('to')
                if not edge.get('automatic') or edge.get('when') or following==origin or following not in self.nodes or incoming[following]!={origin}:break
                successor=self.nodes[following]['transitions']
                if len(successor)!=1 or not successor[0].get('automatic') or successor[0].get('when'):break
                successor=successor[0]
                if any(operation['op']=='combat' for operation in edge.get('effects',[])+successor.get('effects',[])):break
                edge.setdefault('effects',[]).extend(successor.get('effects',[]))
                edge.pop('to',None)
                if 'to' in successor:
                    edge['to']=successor['to'];incoming[successor['to']].discard(following);incoming[successor['to']].add(origin)
                else:edge['end']=successor['end']
                del self.nodes[following]
        animation_sets={kind:set() for kind in ('default_animation','animation')}
        for origin,node in self.nodes.items():
            for edge in node['transitions']:
                for operation in edge.get('effects',[]):
                    kind=operation.get('arguments',{}).get('kind')
                    if kind not in animation_sets:continue
                    animations=animation_sets[kind]
                    path=['battle_ai','contexts',str(operation['arguments']['cursor']),'4']
                    pending=[origin];visited=set()
                    while pending:
                        at=pending.pop()
                        if at in visited:continue
                        visited.add(at)
                        for transition in self.nodes[at]['transitions']:
                            written=next((effect for effect in reversed(transition.get('effects',[])) if effect.get('path')==path),None)
                            if written is not None:
                                if written['op']!='set':raise ValueError('Dynamic enemy default animation needs installed alternatives.')
                                if written['value']<128:animations.add(written['value'])
                            elif not incoming.get(at):animations.add(0)
                            else:pending.extend(incoming[at])
        return dict(id=f'battle.enemy.{self.slot}'+({2:'.reaction',3:'.end_turn'}.get(self.program,'')),auto_start=True,entry='start',nodes=self.nodes,journal_transitions=False,
                    source=dict(format='enemy-decision',sha256=hashlib.sha256(self.source).hexdigest(),entry=self.entry,limit=self.limit,slot=self.slot,program=self.program,attack_ids=sorted(self.attack_ids),animation_ids=sorted(self.animation_ids),default_animation_ids=sorted(animation_sets['default_animation']),pose_animation_ids=sorted(animation_sets['animation']),context_types=sorted(self.context_types),ability_ids=sorted(self.ability_ids),prepared_abilities=[list(pair) for pair in self.prepared_abilities()],semantic_plan=True))
