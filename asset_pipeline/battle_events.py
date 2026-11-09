"""Install-time scripted-battle translation to native wol-engine event graphs.

This is independent of the field bytecode format. Noah's MIT battle-event code
and the original US event overlay supply operand and synchronization semantics.
Unsupported source instructions fail conversion rather than skipping a scene.
"""
import hashlib
import struct
from .field_events import FieldEventCompiler


class BattleEventCompiler:
    node_name = staticmethod(FieldEventCompiler.node_name)

    def __init__(self,source,field,battle,actor=0,slot=0,dialogs=None,call_slot=0,*,combat_events=False):
        self.source,self.field,self.battle,self.actor,self.slot = source,field,battle,actor,slot
        self.call_slot=call_slot
        self.combat_events=combat_events
        if len(source)<0x44:raise ValueError('Truncated battle-event header.')
        self.actors = struct.unpack_from('<I',source,0x40)[0]
        if not 1<=self.actors<=16 or not 0<=actor<self.actors or not 0<=slot<8 or not 0<=call_slot<8 or len(source)<0x44+self.actors*16:raise ValueError('Invalid battle-event actor table.')
        self.entries = struct.unpack_from('<8H',source,0x44+actor*16)
        self.code = source[0x44+self.actors*16:]
        self.id = f'battle.{field}.{battle}.actor.{actor}.routine.{slot}.call.{call_slot}'
        self.dialogs = dialogs or []
        self.nodes,self.variables,self.requests = {},{},set()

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
                command('screen.fade',dict(direction='out' if op==0x1e else 'in',ticks=immediate(1)))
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
                length,terminal = 1,True
                command('battle.finish',{},True)
            elif op in (0x21,0x37):
                length = 1
                command('battle.combat_result' if op==0x37 else 'battle.result_presentation',dict(result='success') if op==0x37 else dict(silent=True))
            elif op==0x22:
                length = 1
                if self.combat_events:effects.append(dict(op='set',path=['battle_script','combat_active'],value=True))
                else:command('battle.script_return',{},True)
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
    def from_source(cls,source,dialogs,field=2,battle=1,event=1,*,compact_invocations=False,native_encounter=False,combat_events=False,event_enabled=True):
        if len(source)<0x44:raise ValueError('Truncated battle-event header.')
        count = struct.unpack_from('<I',source,0x40)[0]
        if native_encounter and event_enabled:
            entry=struct.unpack_from('<H',source,0x44)[0];code=0x44+count*16
            if code+entry>=len(source) or source[code+entry]!=0x20:raise ValueError('Native encounter requires its original cinematic prelude.')
        pending,visited,requested = ([] if native_encounter else [(actor,slot) for actor in range(count) for slot in (0,1)]),set(),set()
        routines={};variables={}
        while pending:
            actor,slot = pending.pop(0)
            if (actor,slot) in visited:continue
            visited.add((actor,slot))
            compiler = cls(source,field,battle,actor,slot,dialogs,combat_events=combat_events)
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
            for call_slot in call_slots:catalog.append(cls(source,field,battle,actor,slot,dialogs,call_slot,combat_events=combat_events).compile())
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
        if combat_events:world['battle_script']=dict(combat_active=False,camera_mode=2)
        return dict(schema=1,catalog=flows,actions={'battle.enter':{},'battle.tick':{}},configuration=dict(journal_lifecycle=False,transition_budget=16384),world=world,source=dict(field=field,battle=battle,event=event,script_sha256=hashlib.sha256(source).hexdigest(),actor_count=count,routines=len(visited),invocation_slot_limits=slot_limits,initial_event_halted=native_encounter))

    @classmethod
    def from_disc(cls,disc,field=2,battle=1,*,compact_invocations=False,native_encounter=False,combat_events=False):
        from .battle_assets import BattleAssetImporter
        from .rig_assets import RigAssetImporter
        from .text import messages
        from .xenogears_disc import unpack
        arena = BattleAssetImporter(disc,field,battle)
        bank = RigAssetImporter.parts(disc.file(disc.dirs[32]))
        source = unpack(bank[arena.configuration[3]*2])
        dialogs = messages(unpack(bank[arena.configuration[3]*2+1]))
        return cls.from_source(source,dialogs,field,battle,arena.configuration[3],compact_invocations=compact_invocations,native_encounter=native_encounter,combat_events=combat_events,event_enabled=bool(arena.configuration[1]&0x20))
