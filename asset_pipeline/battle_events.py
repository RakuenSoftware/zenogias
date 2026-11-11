"""Install-time scripted-battle translation to native wol-engine event graphs.

This is independent of the field bytecode format. Noah's MIT battle-event code
and the original US event overlay supply operand and synchronization semantics.
Unsupported source instructions fail conversion rather than skipping a scene.

Battle code runs the event before combat (800712e4), again from the battle
loop (80071e14, 80072110, 80079db0) and once more at battle end (80071548).
Every call enters the interpreter 801e879c, which returns at once while the
event state's halt byte (+0x800) is set and otherwise runs whole actor passes
until an OP22 has been executed (801e9378..801e93bc). Battle end runs it only
after a victory or an OP25 defeat: it stores 0xff in variable 0, the party's
knock-out bits in variables 16..18 and clears the halt byte (80071498..80071540).
Three kinds of script follow from the opening routine of actor 0:

- OP20 first: the event halts itself for the duration of combat. Its opening
  still runs to OP22, and what follows that OP22 (routine 1 once the opening
  routine has ended) is the closing scene. `combat_events` compiles all of it
  against `battle_script`; `native_encounter` is the older form that installs
  none of it and reports `source.initial_event_halted`.
- OP37 first: no combat takes place; the whole battle is the script, which is
  the default conversion.
- Neither: the script stays live between turns and needs `combat_events`.

Instructions that drive an on-foot sprite's own drawing programs are emitted as `compiler.*` requests with their source
operands. They are not runtime commands: the encounter linker has to resolve
them and refuses to install a program in which one survives.
"""
import hashlib
import struct
from functools import lru_cache
from .field_events import FieldEventCompiler


class BattleEventCompiler:
    node_name = staticmethod(FieldEventCompiler.node_name)
    # The retail battle-event overlay is disc file 3087, loaded at 801e5000.
    # Its interpreter (801e879c) runs four instructions per actor and frame:
    # 801e8854 indexes the 76-entry table at 801e5030 with the opcode, and
    # every thunk adds its handler's returned length to the routine cursor
    # (801e9314). These are the lengths of the instructions converted here.
    LENGTHS={0:1,1:3,2:8,3:3,4:3,5:3,6:6,7:3,8:3,0x0d:3,0x0e:3,0x18:4,0x19:5,0x1a:11,0x1b:2,0x1c:1,0x1d:1,0x1e:3,0x1f:3,
        0x20:1,0x21:1,0x22:1,0x23:7,0x24:5,0x25:1,0x26:9,0x27:9,0x28:6,0x29:9,0x2a:5,0x2b:3,0x2f:5,0x31:9,0x35:5,0x36:3,0x37:1,0x38:7,
        0x39:1,0x3a:5,0x3b:3,0x3c:3,0x3e:9,0x3f:9,0x40:3,0x41:7,0x44:1,0x45:9,0x48:5,0x49:3,0x4b:3}

    @staticmethod
    @lru_cache(maxsize=16)
    def analyse(source):
        """Decode every routine once for the facts one instruction cannot see.

        `writers` maps a variable to its assignment sites, `aliases` counts the
        routine table entries per entry address, `returns` holds the OP49
        operands, and `halted`/`defeat_result` are the flags that the opening
        routine sets before it first hands control to combat. A routine that
        contains an unconverted instruction clears `complete`; proofs that
        need the whole event then fail instead of guessing.
        """
        count=struct.unpack_from('<I',source,0x40)[0];code=source[0x44+count*16:]
        routines,writers,aliases,returns,complete={}, {}, {}, set(), True
        for actor in range(count):
            for slot,entry in enumerate(struct.unpack_from('<8H',source,0x44+actor*16)):
                aliases[entry]=aliases.get(entry,0)+1
                # Unused table rows may point past the code; a request for one
                # still fails in compile().
                reached,targets,pending,decoded=set(),set(),[entry] if entry<len(code) else [],True
                while pending:
                    pc=pending.pop()
                    while pc not in reached:
                        length=BattleEventCompiler.LENGTHS.get(code[pc]) if 0<=pc<len(code) else None
                        if length is None or pc+length>len(code):decoded=False;break
                        reached.add(pc);op=code[pc]
                        if op in (6,7,8,0x0d,0x0e):writers.setdefault((struct.unpack_from('<H',code,pc+1)[0]&0xfffe)//2,set()).add(pc)
                        elif op==0x49:returns.add(struct.unpack_from('<H',code,pc+1)[0])
                        if op==0:break
                        if op==1:pc=struct.unpack_from('<H',code,pc+1)[0];targets.add(pc);continue
                        if op==2:
                            target=struct.unpack_from('<H',code,pc+6)[0];targets.add(target);pending.append(target)
                        pc+=length
                routines[(actor,slot)]=dict(reached=frozenset(reached),targets=frozenset(targets),decoded=decoded)
                complete&=decoded
        # Battle entry (disc file 2615, 801e4060..801e409c) clears the halt,
        # defeat-result and field-return bytes, so only instructions that
        # actor 0's opening routine reaches unconditionally before its first
        # OP22 are known to hold when combat starts.
        opening=set();pc=struct.unpack_from('<H',source,0x44)[0]
        while 0<=pc<len(code) and code[pc] not in (0,1,2,0x22) and code[pc] in BattleEventCompiler.LENGTHS:
            opening.add(code[pc]);pc+=BattleEventCompiler.LENGTHS[code[pc]]
        return dict(routines=routines,writers=writers,aliases=aliases,returns=frozenset(returns),complete=complete,halted=0x20 in opening,defeat_result=3 if 0x25 in opening else None)

    @staticmethod
    def link_requests(program):
        """Every `compiler.*` request left in a flow or a whole program.

        A request is not a runtime command: until the encounter linker has
        replaced it the battle cannot be installed, so a scan has to count
        each one as a gap. Returns sorted (type, flow id, source pc) rows.
        """
        flows=program['catalog'] if 'catalog' in program else [program]
        return sorted((command['type'],flow['id'],edge.get('source',{}).get('pc',-1)) for flow in flows for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type'].startswith('compiler.'))

    def __init__(self,source,field,battle,actor=0,slot=0,dialogs=None,call_slot=0,*,combat_events=False,party=None):
        self.source,self.field,self.battle,self.actor,self.slot = source,field,battle,actor,slot
        self.call_slot=call_slot
        self.combat_events=combat_events
        if party is not None and (len(party)>3 or any(member is not None and not (isinstance(member,int) and 0<=member<0x10) for member in party)):raise ValueError('Invalid battle-event party.')
        self.party=None if party is None else tuple(party)
        if len(source)<0x44:raise ValueError('Truncated battle-event header.')
        self.actors = struct.unpack_from('<I',source,0x40)[0]
        if not 1<=self.actors<=16 or not 0<=actor<self.actors or not 0<=slot<8 or not 0<=call_slot<8 or len(source)<0x44+self.actors*16:raise ValueError('Invalid battle-event actor table.')
        self.entries = struct.unpack_from('<8H',source,0x44+actor*16)
        self.code = source[0x44+self.actors*16:]
        self.id = f'battle.{field}.{battle}.actor.{actor}.routine.{slot}.call.{call_slot}'
        self.dialogs = dialogs or []
        self.nodes,self.variables,self.requests = {},{},set()
        self.facts=self.analyse(bytes(source))
        self.reaching=self.definitions()

    def definitions(self):
        """Literal variable values that provably reach each instruction.

        Operand words without bit 15 name a variable (801e57f8). Retail scripts
        use them for negative coordinates and animations, assigning a literal
        with OP06 just before the instruction. Only the straight line from the
        routine entry is followed, a branch into it discards what was known,
        and `operand` additionally requires that no other routine, enemy
        decision or battle code can write the variable.
        """
        routine=self.facts['routines'][(self.actor,self.slot)]
        known,reaching,pc={}, {}, self.entries[self.slot]
        while pc in routine['reached'] and pc not in reaching:
            if pc in routine['targets'] and pc!=self.entries[self.slot]:known={}
            reaching[pc]=dict(known);op=self.code[pc]
            if op in (0,1,2):break
            if op in (6,7,8,0x0d,0x0e):
                index=(self.word(pc+1)&0xfffe)//2
                if op==6:
                    if self.code[pc+5]&0x40:known[index]=struct.unpack_from('<h',self.code,pc+3)[0]
                    else:known.pop(index,None)
                elif op in (7,8):known[index]=int(op==7)
                elif index in known:known[index]=((known[index]+(1 if op==0x0d else -1)+0x8000)&0xffff)-0x8000
            pc+=self.LENGTHS[op]
        return reaching

    def word(self,offset):
        if offset<0 or offset+2>len(self.code):raise ValueError(f'Truncated battle-event operand at {offset:#x}')
        return struct.unpack_from('<H',self.code,offset)[0]

    def compile(self):
        pending = [self.entries[self.slot]]
        while pending:
            pc = pending.pop()
            key = self.node_name(pc)
            if key in self.nodes:continue
            if not 0<=pc<len(self.code):raise ValueError('Invalid battle-event branch.')
            op = self.code[pc]
            commands,effects = [],[]
            length,terminal,blocking,joined,request = 0,False,False,None,None
            def immediate(offset):
                raw = self.word(pc+offset)
                if not raw&0x8000:raise ValueError(f'Dynamic battle-event command operand at {pc:#x}')
                return raw&0x7fff
            def command(kind,args=None,awaited=False):
                nonlocal blocking
                commands.append(dict(type=kind,args=args or {},**{'await':awaited}))
                blocking |= awaited
            def operand(offset,signed=False):
                # Retail 801e57f8: bit 15 marks a 15-bit literal; otherwise the
                # word is twice a variable index, read as a halfword.
                raw=self.word(pc+offset)
                if raw&0x8000:return raw&0x7fff
                index=(raw&0xfffe)//2;known=self.reaching.get(pc,{})
                # Enemy decision OP70 writes variables 0..255 and battle code
                # writes 0 and 16..18, so only higher indices whose every
                # assignment lies in this singly referenced routine qualify.
                if index not in known or index<256 or not self.facts['complete'] or self.facts['aliases'][self.entries[self.slot]]!=1 or not self.facts['writers'].get(index,set())<=self.facts['routines'][(self.actor,self.slot)]['reached']:
                    raise ValueError(f'Dynamic battle-event command operand at {pc:#x}')
                return known[index] if signed else known[index]&0xffff
            def participant(offset,name='actor'):
                # Retail 801e5a98: a code below 0x10 is a character, resolved
                # to the party slot holding it (slot 0 when absent); any other
                # code is a battle slot plus 13, so 0x10 is the first enemy.
                code=operand(offset)&0xff
                if code>=0x10:
                    if not 3<=code-13<11:raise ValueError(f'Invalid battle-event participant at {pc:#x}')
                    return {name:str(code-13)}
                if self.party is None:return {name+'_character':code}
                return {name:str(self.party.index(code) if code in self.party else 0)}
            if op==0:
                length,terminal = 1,True
            elif op==1:
                length = 3
            elif op in (3,4,5):
                length = 3
                recipient,packed = self.code[pc+1:pc+3]
                entry = packed&31
                if recipient>=self.actors or entry>=8:raise ValueError(f'Invalid battle-event script request at {pc:#x}')
                self.requests.add((recipient,entry))
                request=(recipient,entry,packed>>5)
                if op==4:joined=dict(path=['actors',str(recipient),'last_entry'],value=entry)
                elif op==5:joined={'all':[dict(path=['actors',str(recipient),'slots',str(index),'routine'],op='ne',value=entry) for index in range(1,8)]+[dict(path=['actors',str(recipient),'last_entry'],op='ne',value=entry)]}
            elif op==2:
                length=8;flags=self.code[pc+5];comparison=flags&15
                if flags&0x80:raise ValueError('Untranslated literal-left battle comparison.')
                left=(self.word(pc+1)&0xfffe)//2;self.variables[left]=0
                condition=dict(path=['battle_event_variables',str(left)],op={0:'eq',1:'ne',2:'gt',3:'lt',4:'gte',5:'lte',6:'mask',7:'ne'}.get(comparison,''))
                if not condition['op']:raise ValueError('Untranslated battle comparison.')
                if flags&0x40:condition['value']=struct.unpack_from('<h',self.code,pc+3)[0]
                else:
                    right=(self.word(pc+3)&0xfffe)//2;self.variables[right]=0;condition['value_path']=['battle_event_variables',str(right)]
                destination=self.word(pc+6)
                cost=[dict(op='add',path=['cadence','steps',str(self.actor)],value=-1)]
                self.nodes[key]=dict(transitions=[dict(automatic=True,when=condition,effects=cost,to=self.node_name(pc+length)),dict(automatic=True,effects=cost,to=self.node_name(destination))])
                pending.extend((pc+length,destination));continue
            elif op in (13,14):
                length=3;address=(self.word(pc+1)&0xfffe)//2
                if address>=512:raise ValueError('Battle variable exceeds the original bank.')
                self.variables[address]=0
                effects.append(dict(op='math',path=['battle_event_variables',str(address)],operator='add' if op==13 else 'sub',value=1,bits=16,signed=True))
            elif op in (6,7,8):
                length=6 if op==6 else 3
                address=(self.word(pc+1)&0xfffe)//2
                if address>=512:raise ValueError('Battle variable exceeds the original bank.')
                self.variables[address]=0
                value=1 if op==7 else 0
                if op==6:
                    if not self.code[pc+5]&0x40:raise ValueError('Untranslated variable-valued battle assignment.')
                    value=struct.unpack_from('<h',self.code,pc+3)[0]
                effects.append(dict(op='set',path=['battle_event_variables',str(address)],value=value))
            elif op in (0x18,0x19):
                length = 4 if op==0x18 else 5
                index = self.word(pc+(1 if op==0x18 else 2))
                if index>=len(self.dialogs):raise ValueError('Missing battle dialogue.')
                if op==0x19:command('dialogue.portrait',dict(actor=str(self.actor),character=self.code[pc+1]))
                command('dialogue.open',dict(actor=str(self.actor),message=self.dialogs[index],mode=0,flags=self.code[pc+length-1]))
                commands[-1]['args_from'] = dict(style=['presentation','dialogue_style'])
                command('dialogue.wait',dict(actor=str(self.actor)),True)
            elif op==0x1a:
                length = 11
                values = [immediate(offset) for offset in (1,3,5,7,9)]
                style = dict(x=32767 if not values[0] else values[0],y=32767 if not values[1] else values[1],width=16 if not values[2] else values[2],height=8 if not values[3] else values[3],flags=values[4])
                effects.append(dict(op='set',path=['presentation','dialogue_style'],value=style))
            elif op==0x1b:
                length = 2
                portrait = self.code[pc+1]
                if portrait==0xf3:portrait=0
                elif portrait>=0xf4:raise ValueError('Unresolved battle party portrait.')
                command('dialogue.portrait',dict(actor=str(self.actor),character=portrait))
            elif op in (0x1e,0x1f):
                length = 3
                # Retail 801e7388 (1e) and 801e73d4 (1f) call the battle fader
                # 800b39c0(frames, 2, c, c, c) with c = ff or 0; OP28 (801e786c)
                # is its general form. The fader's draw (800b3918) hands its
                # mode byte to GetTPage (80043a1c) as the blend rate, and rate 2
                # is background minus foreground: 1e darkens the screen to
                # black and 1f lets it go. 800b39c0 doubles the frame count
                # (800b3a14) for its step counter. Battle start leaves the
                # fader at full strength (800711a0) for a formation with an
                # event, which is why an opening 1f reveals the scene.
                command('screen.color_effect',dict(color=[1.0,1.0,1.0] if op==0x1e else [0.0,0.0,0.0],opacity=1,blend='subtract',ticks=immediate(1)*2,clock='actors',**(dict(release_when_zero=True) if op==0x1f else {})))
            elif op in (0x1c,0x1d):
                length=1
                effects.append(dict(op='set',path=['battle_script','camera_mode'],value=2 if op==0x1c else 1))
                if op==0x1d and self.combat_events:
                    from copy import deepcopy
                    from .battle_rules import BattleRulesCompiler
                    camera=deepcopy(BattleRulesCompiler.CAMERA_FIT_COMMAND)
                    camera['args'].update(snap=True,allow_empty=True)
                    camera['args_from']=dict(actors=['battle','living_camera_mask'])
                    commands.append(camera)
            elif op==0x20:
                # Retail 801e746c sets the event state's halt byte (+0x800) and
                # 800c3d44, then returns 1: the routine continues. The
                # interpreter tests the halt byte only on entry (801e87d0), so
                # this pass still runs to its OP22; the later calls from the
                # battle loop (80071e14, 80072110, 80079db0) return at once.
                # Battle end (80071498..80071548) stores 0xff in variable 0,
                # clears the halt and runs the event once more. With the
                # encounter the halt is live `battle_script` state; without it
                # only the opening, unconditional form is a static property,
                # published as source.initial_event_halted.
                if self.combat_events:effects.append(dict(op='set',path=['battle_script','halted'],value=True))
                elif not self.facts['halted']:raise ValueError(f'Unverified conditional battle-event halt at {pc:#x}')
                length=1
            elif op==0x21 and self.combat_events:
                # Retail 801e74b8 sets 800d2fc4, the halt byte and the battle
                # end byte 800c48ea = 1. The battle loop (800713ac..800713cc)
                # leaves when either byte is set, battle end skips an unhalted
                # event's last run (800714c8) and the result program skips its
                # award screens (801e2624). All three are `battle_script`
                # state of the encounter.
                length=1
                effects.append(dict(op='set',path=['battle_script','end_requested'],value=True))
            elif op in (0x21,0x37):
                length = 1
                command('battle.combat_result' if op==0x37 else 'battle.result_presentation',dict(result='success') if op==0x37 else dict(silent=True))
            elif op==0x22:
                length = 1
                if self.combat_events:effects.append(dict(op='set',path=['battle_script','combat_active'],value=True))
                else:command('battle.script_return',{},True)
            elif op==0x24:
                length=5
                # Retail 801e7700 decodes two operands (801e57f8) and stores
                # the low byte of the first plus one at 8005947c and the low
                # byte of the second at 8005954c, the battle-entry mode byte.
                # When the battle ends with end byte 1, 0x21 or 0x40 (victory,
                # an event's end or OP25 defeat, escape) the main loop
                # (8001b75c..8001b7cc) selects game mode 2 again instead of the
                # field while 8005947c is nonzero; 8001b828 leaves the music
                # flag 800594f8 clear for it. The next battle start
                # (80070fd4..8007104c) takes formation byte-1 into 80059508
                # and clears 8005947c, so one queued formation runs once, with
                # the queued entry mode (8007115c, 8007128c).
                formation,mode=operand(1)&0xff,operand(3)&0xff
                if formation>=16:raise ValueError(f'Invalid chained battle formation at {pc:#x}')
                if mode>5:raise ValueError(f'Unverified chained battle entry mode at {pc:#x}')
                command('battle.chain',dict(formation=formation,entry=mode))
            elif op==0x25:
                # Retail 801e775c sets 800c3d5c and returns 1. Its only reader
                # is battle end (80071428): when a battle with an event ends in
                # defeat (800c48ea bit 7 without the escape bit 6), the result
                # byte 800594d0 that the field reads becomes 3, the end byte
                # becomes 1 and the event's closing run happens as it does
                # after a victory. Nothing clears the flag during the battle.
                # Without the encounter only the opening unconditional form is
                # a static property, published as source.scripted_defeat_result.
                if self.combat_events:effects.append(dict(op='set',path=['battle_script','scripted_defeat'],value=True))
                elif self.facts['defeat_result'] is None:raise ValueError(f'Unverified conditional scripted-defeat policy at {pc:#x}')
                length=1
            elif op==0x23:
                length = 7
                command('battle.rig_action',dict(actor=str(immediate(1)-0xf3),target=str(immediate(3)-0xf3),action=immediate(5)),True)
            elif op==0x26:
                length=9
                destination,yaw,entry,mode=[immediate(offset) for offset in (1,3,5,7)]
                command('battle.return_destination',dict(field=destination,camera_yaw=yaw,entry=entry,mode=mode))
            elif op==0x27:
                length=9
                mode,resource,fade,frames=[immediate(offset) for offset in (1,3,5,7)]
                if mode!=1 or fade!=1:raise ValueError('Unverified scripted battle movie mode.')
                command('movie.play',dict(asset=f'fmv/{resource+2}.1-{frames}',file_number=resource+2,first_frame=1,frames=frames,mode=mode|128,skippable=False),True)
            elif op==0x28:
                length=6
                if pc+length>len(self.code):raise ValueError('Truncated battle screen fader.')
                blend,red,green,blue,ticks=self.code[pc+1:pc+6]
                if blend>3:raise ValueError('Invalid original battle screen blend.')
                command('screen.color_effect',dict(color=[channel/255/(4 if blend==3 else 1) for channel in (red,green,blue)],opacity=.5 if blend==0 else 1,blend=('mix','add','subtract','add')[blend],ticks=ticks*2,clock='actors'))
            elif op==0x29:
                length = 9
                point = [immediate(offset) for offset in (1,3,5)]
                # The retail handler calls 800b3658 -> 800b3358: a scene-shake
                # amplitude task, despite the PC reference's camera-target name.
                command('camera.shake',dict(amplitude=[-point[0]/64,point[1]/64,point[2]/64],ticks=immediate(7)*2,pattern='alternate',period=2,space='view'))
            elif op==0x2a:
                length = 5
                command('battle.choreography',dict(actor=str(immediate(1)-0xf3),clip=immediate(3)))
            elif op==0x2b:
                length = 3
                command('wait',dict(ticks=max(1,immediate(1)*2),pause_clock=False),True)
            elif op==0x2f:
                length = 5
                command('music.fade',dict(volume=immediate(1)/127,ticks=immediate(3)))
            elif op==0x41:
                length=7
                # Retail 801e7ff4 -> 8003a2e4 changes the existing sound's
                # external volume; it does not start another voice.
                sound,bank=immediate(1),immediate(5)
                if bank:raise ValueError('Unverified resident scripted battle sound-volume bank.')
                value=self.word(pc+3)
                if value&0x8000:command('sound.volume',dict(asset=sound,bank='battle_event',volume=(value&0x7fff)/128,ticks=0))
                else:
                    index=(value&0xfffe)//2;self.variables[index]=0
                    command('sound.volume',dict(asset=sound,bank='battle_event',ticks=0));commands[-1]['args_from']=dict(volume=['battle_event_volume',str(index)])
            elif op==0x31:
                length = 9
                # Verified retail overlay 801e7f98..801e7fb8: zero selects
                # event.m818; nonzero selects the resident sequence pointer.
                command('sound.play',dict(asset=immediate(1),volume=immediate(3)/127,pan=(immediate(5)-64)/64,channel=-1,bank='battle' if immediate(7) else 'battle_event'))
            elif op==0x35:
                length = 5
                command('battle.choreography_bind',dict(actor=str(immediate(1)-0xf3),asset=immediate(3)))
            elif op in (0x36,0x40):
                length = 3
                command('battle.choreography_remove',dict(actor=str(immediate(1)-0xf3),reset_camera=op==0x40))
            elif op==0x38:
                length = 7
                command('battle.rig_animation',dict(actor=str(immediate(1)-0xf3),target=str(immediate(3)-0xf3),animation=immediate(5)))
            elif op==0x3a:
                length = 5
                command('battle.character_animation',dict(character=immediate(1),animation=immediate(3)))
            elif op==0x39:
                length=1
                command('battle.mount',dict(slot=0))
            elif op in (0x3b,0x3c):
                length=3
                # Retail 801e81ec/801e823c resolve one participant to its
                # sprite (800ccb3c + slot*4). OP3B (801e950c) calls the sprite
                # animation setter 800245d8 with the sprite's own current
                # index (+0xaf), restarting that animation. OP3C (801e9550)
                # zeroes the animation tick counter (+0x9e) and the frame base
                # that drawing opcodes below 0x10 add (+0x34, 80024944), and
                # clears flag bits 2..7 (+0x40). Both act on the drawing
                # program of an installed sprite, so they are link requests
                # for the encounter's sprite programs, not runtime commands.
                command('compiler.sprite_animation_restart' if op==0x3b else 'compiler.sprite_playback_reset',participant(1))
            elif op in (0x3e,0x3f):
                length=9
                # Retail 801e82dc/801e83c0 mark the participant busy (event
                # state +0x804) and return 0 until the sprite's end-of-
                # animation callback 801e93e8 clears it, then return 9. Both
                # store the signed point in the sprite's target registers
                # (+0xa0/+0xa2/+0xa4), in source arena units. OP3F (801e9694)
                # plays animation 3. OP3E (801e95e4) turns the sprite toward
                # the point (800bef8c -> 80021fe0/800223b0), plays animation 2
                # and starts task 800bf73c, which measures the remaining
                # distance every tick (800b57e4) and, once it is below 8 or
                # grows, restores the standing animation (+0xb0, 801e95b0).
                command('compiler.sprite_travel',dict(participant(1),animation=3 if op==0x3f else 2,source_position=[operand(offset,True) for offset in (3,5,7)],turn=op==0x3e,**(dict(arrival_distance=8) if op==0x3e else {})),True)
            elif op==0x45:
                length=9
                # Retail 801e84a4 clears the pending damage records
                # (80085388: amounts 0, types 0xff), stores the low byte of
                # the fourth operand as the target's damage type (800c4000 +
                # target), points the attacker at the target and turns it
                # (801e9894), loads a party attacker's attack drawings
                # (800bf2b8) and plays the signed animation (801e9430; a
                # negative index selects ~index in the attack bank at sprite
                # +0x4c). It blocks like OP3F until the animation ends.
                animation=operand(5,True)
                if not -0x80<=animation<0x80:raise ValueError(f'Invalid scripted sprite attack animation at {pc:#x}')
                command('compiler.sprite_attack',dict(participant(1),**participant(3,'target'),animation=animation,damage_type=operand(7)&0xff),True)
            elif op==0x48:
                length=5
                # Retail 801e8750 -> 800b838c(set, clip) selects directory
                # 0x2d (80028470(0x2c,1)) and reads row `set` of the table at
                # 800c35dc: {first file, first sound}. File `first` is the
                # set's sequence (80038428) and file first+1+clip the clip's
                # own sample bank (80037fd8); set 8 always loads first+1. It
                # starts sound first sound+clip of that sequence (80039e60)
                # and then only draws frames (800be790) while 8003a5d0
                # reports the sound busy: the event and the battle stand
                # still. Awaiting the sound in this routine is the same thing
                # only while nothing else of the event can be running, which
                # holds when every routine request of the event is a joining
                # OP05 and the other actors' resident routines hold nothing
                # but portrait selections.
                voice,clip=operand(1),operand(3)
                if voice>10 or voice==8 and clip:raise ValueError(f'Unverified scripted battle voice set at {pc:#x}')
                idle=all(self.code[address] in (0,0x1b) for (actor,slot),routine in self.facts['routines'].items() if actor!=self.actor and slot<2 for address in routine['reached'])
                only_joining=all(self.code[address] not in (3,4) for routine in self.facts['routines'].values() for address in routine['reached'])
                if not self.facts['complete'] or not idle or not only_joining:raise ValueError(f'Unverified event activity during a blocking battle voice at {pc:#x}')
                command('sound.play',dict(asset=f'battle.voice.{voice}.{clip}',bank='battle_voice',voice_set=voice,clip=clip,volume=1.0,pan=0.0,channel=7))
                command('sound.wait',dict(channels=[7]),True)
            elif op==0x49:
                length=3
                # Retail 801e7424 stores the operand's low byte in 8005942c.
                # The field's return from battle (field overlay 80078e38,
                # 80078ec8, 80078f0c, 80078f9c) replaces its usual reveal with
                # a brightness ramp when the byte is 1. Battle entry clears
                # it (801e409c) and nothing else writes it, so an event whose
                # every OP49 stores 0 never changes it. With the byte at 1 the
                # field skips its usual reveal step (80078ec8) and instead
                # calls 800a5600 with a level that falls from 0x80 to 0 in
                # steps of 4 per frame (80078f44..80078fd4). The mode is typed
                # state of the battle handoff; the field's return owns its
                # presentation.
                mode=operand(1)&0xff
                if mode or not self.facts['complete'] or self.facts['returns']!={0x8000}:
                    if mode>1:raise ValueError(f'Unverified field return mode at {pc:#x}')
                    command('battle.field_return_mode',dict(mode=mode))
            elif op==0x4b:
                length=3
                # Retail 801e7684 sets bit 0 of the participant's combat
                # record +0x36 (800ccd1e + slot*0x170). 8009c0ac and 800af5c0
                # read it to keep a Gear below one eighth of its HP out of
                # the damaged standing pose.
                slot=participant(1)
                if 'actor' not in slot or not self.combat_events:raise ValueError(f'Combat record write needs the encounter and its party at {pc:#x}')
                effects.append(dict(op='math',path=['battle_slots',slot['actor'],'status36'],operator='bit_or',value=1,bits=16,signed=False))
            elif op==0x44:
                length=1
                command('battle.clear_drawings')
            else:raise ValueError(f'Battle {self.field}/{self.battle}: unsupported opcode {op:02x} at {pc:#06x}')
            steps=['cadence','steps',str(self.actor)]
            cost=dict(op='set',path=steps,value=0) if op==0 else dict(op='add',path=steps,value=-1)
            edge = dict(automatic=True,effects=[cost]+effects,commands=commands,source=dict(pc=pc,bytes=self.code[pc:pc+length].hex()))
            target = self.word(pc+1) if op==1 else pc+length
            if terminal:edge['end']='handoff' if commands else 'complete'
            elif joined is not None:
                waiting = key+'.joining'
                edge['to'] = waiting
                self.nodes[waiting] = dict(transitions=[dict(automatic=True,when=joined,effects=[dict(op='add',path=steps,value=-1)],to=self.node_name(target))])
                pending.append(target)
            elif blocking:
                waiting = key+'.waiting'
                edge['to'] = waiting
                self.nodes[waiting] = dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',self.id]),effects=[dict(op='add',path=steps,value=-1)],to=self.node_name(target))])
                pending.append(target)
            else:
                edge['to'] = self.node_name(target)
                pending.append(target)
            if request is None:self.nodes[key] = dict(transitions=[edge])
            else:
                # Retail allocates the lowest free invocation slot; selection
                # then runs the highest occupied slot, irrespective of tag or
                # packed priority. Explicit native branches retain that stack.
                recipient,entry,priority=request
                choices=[]
                for index in range(1,8):
                    allocation=dict(edge)
                    path=['actors',str(recipient),'slots',str(index)]
                    allocation['when']=dict(path=path+['routine'],value=-1)
                    allocation['effects']=edge['effects']+[dict(op='set',path=path+['routine'],value=entry),dict(op='set',path=path+['priority'],value=priority)]
                    choices.append(allocation)
                self.nodes[key]=dict(transitions=choices)
        flow = dict(id=self.id,auto_start=True,journal_transitions=False,entry=self.node_name(self.entries[self.slot]),nodes=self.nodes)
        own=['actors',str(self.actor),'slots',str(self.call_slot),'routine']
        flow.update(repeatable=True,when=dict(path=own,value=self.slot),pause_when={'any':[dict(path=['cadence','phase'],op='ne',value=self.actor),dict(path=['cadence','steps',str(self.actor)],op='lte',value=0),dict(path=['actors',str(self.actor),'selected_slot'],op='ne',value=self.call_slot)]},on_end=[dict(op='set',path=own,value=1 if self.call_slot==0 else -1),dict(op='set',path=['actors',str(self.actor),'slots','0','routine'],value=1)])
        if self.call_slot==0:flow['end_when']=[dict(when=dict(path=own,op='ne',value=self.slot),reason='replaced')]
        return flow

    @classmethod
    def from_source(cls,source,dialogs,field=2,battle=1,event=1,*,compact_invocations=False,native_encounter=False,combat_events=False,event_enabled=True,party=None):
        if len(source)<0x44:raise ValueError('Truncated battle-event header.')
        count = struct.unpack_from('<I',source,0x40)[0]
        if native_encounter and event_enabled:
            entry=struct.unpack_from('<H',source,0x44)[0];code=0x44+count*16
            if code+entry>=len(source) or source[code+entry]!=0x20:raise ValueError('Native encounter requires its original cinematic prelude.')
        if not 1<=count<=16 or len(source)<0x44+count*16:raise ValueError('Invalid battle-event actor table.')
        facts=cls.analyse(bytes(source));halted=bool(event_enabled and facts['halted'])
        pending,visited,requested = ([] if native_encounter else [(actor,slot) for actor in range(count) for slot in (0,1)]),set(),set()
        routines={};variables={}
        while pending:
            actor,slot = pending.pop(0)
            if (actor,slot) in visited:continue
            visited.add((actor,slot))
            compiler = cls(source,field,battle,actor,slot,dialogs,combat_events=combat_events,party=party)
            routines[(actor,slot)]=compiler.compile();variables.update(compiler.variables)
            requested.update(compiler.requests)
            pending.extend(compiler.requests)
        slot_limits={actor:7 for actor in range(count)}
        if compact_invocations:
            from graphlib import TopologicalSorter, CycleError
            calls={key:[] for key in routines}
            try:
                for key,flow in routines.items():
                    # Acyclic routines execute each request site at most once.
                    tuple(TopologicalSorter({name:{edge['to'] for edge in node['transitions'] if 'to' in edge} for name,node in flow['nodes'].items()}).static_order())
                    for node in flow['nodes'].values():
                        sites={edge.get('source',{}).get('bytes','') for edge in node['transitions']}
                        for encoded in sites:
                            raw=bytes.fromhex(encoded)
                            if len(raw)==3 and raw[0] in (3,4,5):calls[key].append((raw[1],raw[2]&31))
                    if key[1]==1 and calls[key]:raise CycleError('Repeatable background routine creates invocations')
                order=list(TopologicalSorter({key:set(children) for key,children in calls.items()}).static_order())
                births={key:int(key[1]==0) for key in routines}
                for caller in reversed(order):
                    for callee in calls[caller]:births[callee]+=births[caller]
                slot_limits={actor:min(7,sum(number for (owner,routine),number in births.items() if owner==actor and routine>=2)) for actor in range(count)}
            except CycleError:
                pass # Recursive/cyclic source retains every original slot.
        catalog=[]
        for actor,slot in sorted(visited):
            call_slots=([0] if slot in (0,1) else [])+(list(range(1,slot_limits[actor]+1)) if (actor,slot) in requested else [])
            for call_slot in call_slots:catalog.append(cls(source,field,battle,actor,slot,dialogs,call_slot,combat_events=combat_events,party=party).compile())
        if compact_invocations:
            import copy
            groups={}
            retained=[]
            for flow in catalog:
                parts=flow['id'].split('.')
                actor,slot=int(parts[4]),int(parts[8])
                if slot==0:retained.append(flow)
                else:groups.setdefault((actor,slot),[]).append(flow)
            for (actor,slot),flows in groups.items():
                identity=f'battle.{field}.{battle}.actor.{actor}.call.{slot}'
                merged=copy.deepcopy(flows[0])
                merged.update(id=identity,entry='select.routine',nodes={'select.routine':dict(transitions=[])})
                routines=[]
                for flow in flows:
                    routine=int(flow['when']['value'])
                    routines.append(routine)
                    names={name:f'routine.{routine}.{name}' for name in flow['nodes']}
                    def translate(value):
                        if isinstance(value,dict):return {key:translate(item) for key,item in value.items()}
                        if isinstance(value,list):return [translate(item) for item in value]
                        if isinstance(value,str):return identity if value==flow['id'] else names.get(value,value)
                        return value
                    merged['nodes'].update({names[name]:translate(node) for name,node in flow['nodes'].items()})
                    merged['nodes']['select.routine']['transitions'].append(dict(automatic=True,when=copy.deepcopy(flow['when']),to=names[flow['entry']]))
                merged['when']=dict(path=['actors',str(actor),'slots',str(slot),'routine'],op='in',value=routines)
                retained.append(merged)
            catalog=retained
        # The source scheduler renders once before each actor's four-opcode
        # slice. Native world arithmetic selects its phase and invocation slot;
        # no source instruction dispatcher runs during gameplay.
        clock=['cadence','tick']
        enter=[dict(op='copy',path=clock,value_path=['_event_clock']),dict(op='copy',path=['cadence','phase'],value_path=['_event_clock'],offset=count-1),dict(op='copy',path=['cadence','quotient'],value_path=['cadence','phase']),dict(op='math',path=['cadence','quotient'],operator='div',value=count,bits=32),dict(op='math',path=['cadence','quotient'],operator='mul',value=count,bits=32),dict(op='math',path=['cadence','phase'],operator='sub',value_path=['cadence','quotient'],bits=32)]
        phases=[]
        selectors=[]
        for actor in range(count):
            path=['actors',str(actor)]
            phases.append(dict(automatic=True,when=dict(path=['cadence','phase'],value=actor),effects=[dict(op='set',path=['cadence','steps',str(actor)],value=4),dict(op='set',path=path+['selected_steps'],value=-1)],end='scheduled'))
            for call_slot in range(7,-1,-1):
                selectors.append(dict(automatic=True,when={'all':[dict(path=['cadence','phase'],value=actor),dict(path=['cadence','steps',str(actor)],op='gt',value=0),dict(path=path+['selected_steps'],op='ne',value_path=['cadence','steps',str(actor)]),dict(path=path+['slots',str(call_slot),'routine'],op='ne',value=-1)]},effects=[dict(op='copy',path=path+['selected_steps'],value_path=['cadence','steps',str(actor)]),dict(op='set',path=path+['selected_slot'],value=call_slot),dict(op='copy',path=path+['last_entry'],value_path=path+['slots',str(call_slot),'routine'])],to='select'))
        cadence=dict(id='battle.cadence',auto_start=True,repeatable=True,journal_transitions=False,when=dict(path=['_event_clock'],op='gt',value_path=clock),entry='schedule',enter=enter,nodes={'schedule':dict(transitions=phases)})
        selection=dict(id='battle.invocations',auto_start=True,journal_transitions=False,entry='select',nodes={'select':dict(transitions=selectors)})
        actors={str(actor):dict(last_entry=0,selected_slot=0,selected_steps=-1,slots={str(index):dict(routine=0 if index==0 and not native_encounter else -1,priority=7) for index in range(8)}) for actor in range(count)}
        flows=[] if native_encounter else [cadence,selection]+catalog
        if combat_events:
            for flow in flows:
                paused=dict(path=['battle_script','combat_active'],value=True)
                flow['pause_when']={'any':[flow['pause_when'],paused]} if 'pause_when' in flow else paused
        world=dict(battle_event_variables={str(index):0 for index in sorted(variables)},actors=actors,cadence=dict(tick=0,phase=-1,quotient=0,steps={str(actor):0 for actor in range(count)}),presentation=dict(dialogue_style=dict(x=32767,y=32767,width=16,height=8,flags=496)))
        if combat_events:world['battle_script']=dict(combat_active=False,camera_mode=2,halted=False,scripted_defeat=False,end_requested=False)
        return dict(schema=1,catalog=flows,actions={'battle.enter':{},'battle.tick':{}},configuration=dict(journal_lifecycle=False,transition_budget=16384),world=world,source=dict(field=field,battle=battle,event=event,script_sha256=hashlib.sha256(source).hexdigest(),actor_count=count,routines=len(visited),invocation_slot_limits=slot_limits,initial_event_halted=native_encounter or halted,**(dict(scripted_defeat_result=facts['defeat_result']) if event_enabled and facts['defeat_result'] is not None else {})))

    @classmethod
    def from_disc(cls,disc,field=2,battle=1,*,compact_invocations=False,native_encounter=False,combat_events=False,party=None):
        from .battle_assets import BattleAssetImporter
        from .rig_assets import RigAssetImporter
        from .text import messages
        from .xenogears_disc import unpack
        arena = BattleAssetImporter(disc,field,battle)
        bank = RigAssetImporter.parts(disc.file(disc.dirs[32]))
        source = unpack(bank[arena.configuration[3]*2])
        dialogs = messages(unpack(bank[arena.configuration[3]*2+1]))
        return cls.from_source(source,dialogs,field,battle,arena.configuration[3],compact_invocations=compact_invocations,native_encounter=native_encounter,combat_events=combat_events,event_enabled=bool(arena.configuration[1]&0x20),party=party)
