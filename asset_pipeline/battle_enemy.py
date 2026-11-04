"""Install-time enemy-decision translation into WoL predicates and integer effects.

The enemy decision format is distinct from field and battle-event bytecode.
This compiler emits native graphs; no source instruction decoder runs in game.
Operations follow Noah's MIT enemyScript.cpp and verified retail handlers
8007b578 (word property), 8007bb70/8007bbd8 (drops). Unknown reachable
instructions fail conversion. Unreachable sibling routines are not imported.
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

    def instruction(self, pc):
        if pc < self.entry or pc + 4 > self.limit or (pc-self.entry) % 4:
            raise ValueError(f'Enemy decision leaves its routine at {pc:#x}.')
        return tuple(self.source[pc:pc+4])

    def variable(self, bank, index):
        if bank not in ('bytes', 'words') or not 0 <= index < (16 if bank == 'bytes' else 8):
            raise ValueError('Invalid enemy variable index.')
        return self.base + [bank, str(index)]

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
                    plan=['battle_ai','plan',str(cursor)];source=self.contexts+[str(cursor)]
                    kind={0:'end',1:'attack',2:'approach',4:'animation',7:'copy_enemy',12:'show_name',14:'delay',15:'camera',16:'hide_name'}.get(b,f'untranslated.{b}')
                    effects += [set_(plan,dict(kind=kind)),copy(plan+['damage_record'],source+['1']),dict(op='copy',path=plan+['animation'],value_path=source+['2'],rounding='floor',bits=8,signed=True),copy(plan+['name'],source+['3']),copy(plan+['argument'],source+['5']),math(plan+['argument'],'mul',256),dict(op='math',path=plan+['argument'],operator='add',value_path=source+['4'],bits=16,signed=True),copy(plan+['target_mask'],source+['7']),math(plan+['target_mask'],'mul',256),math(plan+['target_mask'],'add',value_path=source+['6'],bits=16),copy(plan+['delay'],source+['4']),set_(['battle_ai','plan_length'],cursor if b==0 else cursor+1)]
            elif op == 4:
                effects.append(set_(self.variable('bytes',a),b))
            elif op == 0x0c:
                if b==0: raise ValueError('Enemy modulo by zero.')
                effects += remainder(self.variable('bytes',a),b)
            elif op == 0x2c:
                # Retail 8007b578 reads the first masked entity through
                # 80079e7c. Property1 is current normal HP (+4c), not Gear HP.
                if b!=1:raise ValueError('Unverified enemy word-property selector.')
                mask=self.variable('words',c);output=self.variable('words',a)
                choices=[]
                for candidate in range(12):
                    read=[copy(output,['battle_slots',str(candidate),'hp']),math(output,'bit_and',65535,bits=16)]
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
                if a!=6: raise ValueError('Unsupported enemy context word destination.')
                if cursor>=32: raise ValueError('Enemy decision context overflow.')
                word=self.variable('words',b)
                for offset,operator,operand in ((6,'bit_and',255),(7,'shift_right',8)):
                    path=self.contexts+[str(cursor),str(offset)]
                    effects += [copy(path,word),math(path,operator,operand)]
            elif op == 0x64:
                effects.append(set_(self.variable('words',a),1<<self.slot))
            elif op in (0x40,0x41,0x43,0x4a):
                # Native graph retries retain each RNG draw, including draws
                # of slots already tested. Selection is not a shuffled list.
                output=self.variable('words',a)
                tested=self.scratch+['tested']; picked=self.scratch+['picked']
                draw=name+'.draw'; choose=name+'.choose'; done=key(target,cursor)
                self.nodes[name]=dict(transitions=[dict(automatic=True,effects=[set_(output,0),set_(tested,0)],to=draw)])
                self.nodes[draw]=dict(transitions=[dict(automatic=True,effects=[dict(op='random',path=picked,maximum=32767,seed_path=['random_seed']),math(picked,'bit_and',255)]+remainder(picked,3),to=choose)])
                choices=[]
                for candidate in range(3):
                    actor=['battle_slots',str(candidate)]
                    predicate=[dict(path=picked,value=candidate),dict(path=actor+['filled'],value=True),dict(path=actor+['hidden'],value=False),{'not':dict(path=actor+['status7c'],op='mask',value=0xc002)},dict(path=actor+['mounted'],value=op==0x4a)]
                    if b==0: predicate.append({'not':dict(path=actor+['status84'],op='mask',value=0x20)})
                    if op in (0x41,0x43): predicate.append(dict(path=actor+['row'],op='eq' if op==0x41 else 'ne',value_path=['battle_slots',str(self.slot),'row']))
                    choices.append(dict(automatic=True,when={'all':predicate},effects=[set_(output,1<<candidate)],to=done))
                    # Marking an already tested invalid candidate again is
                    # harmless; the draw has still advanced the original RNG.
                for candidate in range(3):
                    mark=name+f'.tested.{candidate}'
                    choices.append(dict(automatic=True,when=dict(path=picked,value=candidate),effects=[math(tested,'bit_or',1<<candidate)],to=mark))
                    self.nodes[mark]=dict(transitions=[dict(automatic=True,when=dict(path=tested,value=7),to=done),dict(automatic=True,to=draw)])
                self.nodes[choose]=dict(transitions=choices); pending.append((target,cursor)); continue
            elif op == 0x50:
                # A zero target mask indexes slot 11 in the original code.
                # Require that sentinel row in the battle state as well.
                mask=self.variable('words',b); row=self.scratch+['row']; bit=self.scratch+['bit']
                select=name+'.row'; count=name+'.count'
                effects.append(copy(row,['battle_slots','11','row']))
                self.nodes[name]=dict(transitions=[dict(automatic=True,effects=effects,to=select)])
                for candidate in range(11):
                    test=select+f'.{candidate}'
                    following=select+f'.{candidate+1}' if candidate<10 else count
                    self.nodes[test]=dict(transitions=[dict(automatic=True,effects=[copy(bit,mask),math(bit,'bit_and',1<<candidate)],to=test+'.check')])
                    self.nodes[test+'.check']=dict(transitions=[dict(automatic=True,when=dict(path=bit,op='ne',value=0),effects=[copy(row,['battle_slots',str(candidate),'row'])],to=count),dict(automatic=True,to=following)])
                self.nodes[select]=dict(transitions=[dict(automatic=True,to=select+'.0')])
                output=self.variable('bytes',a)
                self.nodes[count]=dict(transitions=[dict(automatic=True,effects=[set_(output,0)],to=count+'.3')])
                for candidate in range(3,11):
                    actor=['battle_slots',str(candidate)]
                    destination=count+f'.{candidate+1}' if candidate<10 else key(target,cursor)
                    predicate={'all':[dict(path=actor+['filled'],value=True),dict(path=actor+['hidden'],value=False),{'not':dict(path=actor+['status7c'],op='mask',value=0xc002)},{'not':dict(path=actor+['status84'],op='mask',value=0x20)},dict(path=actor+['row'],value_path=row)]}
                    self.nodes[count+f'.{candidate}']=dict(transitions=[dict(automatic=True,when=predicate,effects=[dict(op='add',path=output,value=1)],to=destination),dict(automatic=True,to=destination)])
                pending.append((target,cursor));continue
            elif op in (0x80,0x9a):
                pass
            elif op in (0x81,0x82,0x83,0x85,0x8f,0x90):
                word=op in (0x82,0x90)
                conditions=dict(path=self.variable('words' if word else 'bytes',a),op={0x81:'eq',0x82:'eq',0x83:'lte',0x85:'gte',0x8f:'ne',0x90:'ne'}[op],value=b+c*256 if word else b)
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
        clear=[set_(self.scratch,{}),set_(self.contexts,{str(i):{str(j):0 for j in range(8)} for i in range(32)}),set_(['battle_ai','plan'],{}),set_(['battle_ai','plan_length'],0)]
        self.nodes['start']=dict(transitions=[dict(automatic=True,effects=clear,to=key(self.entry,0))])
        return dict(id=f'battle.enemy.{self.slot}'+({2:'.reaction',3:'.end_turn'}.get(self.program,'')),auto_start=True,entry='start',nodes=self.nodes,journal_transitions=False,
                    source=dict(format='enemy-decision',sha256=hashlib.sha256(self.source).hexdigest(),entry=self.entry,limit=self.limit,slot=self.slot,program=self.program,attack_ids=sorted(self.attack_ids),animation_ids=sorted(self.animation_ids),context_types=sorted(self.context_types),semantic_plan=True))
