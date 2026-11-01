"""Install-time Xenogears -> WoL world-event compiler (US title and experimental intro/Lahan fields).

No Xenogears opcodes are shipped to the runtime. Each source instruction becomes
engine predicates, mutations, commands and graph edges. Unknown instructions are
errors with byte offsets. Format/semantics reference: yaz0r/Noah (MIT).
"""
import hashlib
import struct
from .xenogears_disc import unpack


class FieldEventCompiler:
    def __init__(self, script, field=490, actor=0, slot=0, dialogs=None):
        self.source = script
        self.field = field
        if len(script) < 0x84:
            raise ValueError('Truncated field script header.')
        self.actors = struct.unpack_from('<I', script, 0x80)[0]
        if not 1 <= self.actors <= 256 or field not in (490, 4, 2, 14, 13, 1) or (field == 490 and self.actors != 1):
            raise ValueError('Only verified intro/Lahan fields are currently enabled.')
        self.code = script[0x84 + self.actors * 0x40:]
        self.actor, self.slot = actor, slot
        self.title = field == 490
        self.dialogs = dialogs or []
        self.entries = list(struct.unpack_from('<32H', script, 0x84 + actor * 64))
        self.id = f'field.{field}.actor.{actor}' if self.title else f'field.{field}.actor.{actor}.script.{slot}'
        self.nodes = {}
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
            length = 0
            wait = False
            terminal = False
            join_condition = None
            recipient = None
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
                self.variables.setdefault(str(value), 0)
                return ['vars', str(value)]
            def command(kind, args=None, blocking=False):
                nonlocal wait
                commands.append(dict(type=kind, args=args or {}, **{'await': blocking}))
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
                comparator = {0: 'eq', 1: 'ne', 2: 'gt', 3: 'lt', 4: 'gte', 5: 'lte'}.get(control & 15)
                if comparator is None or control & 0xf0 not in (0, 0x40):
                    raise ValueError(f'Unsupported field comparison at {pc:#x}')
                condition = dict(path=variable(self.word(pc + 1)), op=comparator)
                if control & 0x40:
                    condition['value'] = struct.unpack_from('<h', self.code, pc + 3)[0]
                else:
                    condition['value_path'] = variable(self.word(pc + 3))
                branches = [(pc + length, condition), (self.word(pc + 6), {})]
            elif op in (0x07, 0x08, 0x09):
                length = 3
                actor = self.code[pc + 1]
                actor = self.actor if actor == 0xfb else 1 if actor == 0xff else actor
                if actor >= self.actors:raise ValueError(f'Unresolved script recipient {actor} at {pc:#x}')
                recipient = ['entities', str(actor), 'enabled']
                slot = self.code[pc + 2] & 31
                name = f'{actor}.{slot}'
                effects.append(dict(op='add', path=['requests', name, 'requested'], value=1))
                if op != 0x07:
                    # 08 joins until the recipient has STARTED, 09 until it ENDS.
                    # Intro camera workers intentionally keep running indefinitely.
                    join_condition = dict(path=['requests', name, 'running' if op == 0x08 else 'completed'], value_path=['requests', name, 'requested'])
            elif op in (0x60, 0x64, 0xab):
                length = 1
                command('camera.capture', dict(target=op != 0x64, position=op != 0x60))
            elif op in (0x5a, 0x5b):
                length = 1
                command('actor.stop', dict(actor=str(self.actor)))
                if op == 0x5b:terminal = True
                else:command('wait', dict(ticks=1), True)
            elif op in (0xbe, 0xbf, 0xc0, 0xc1, 0xc2):
                length = 3
                command('actor.rotate_by', dict(actor=str(self.actor), axis={0xbe:'x',0xbf:'y',0xc0:'y',0xc1:'z',0xc2:'z'}[op], radians=immediate(1) * (1 if op in (0xbf, 0xc1) else -1) * 6.283185307179586 / 4096))
            elif op == 0xef:
                length = 3
                command('camera.wait', dict(components=immediate(1)), True)
            elif op == 0xfe and ex in range(0x90, 0x97):
                length = {0x90:10,0x91:15,0x92:15,0x93:12,0x94:11,0x95:15,0x96:2}[ex]
                names = {0x90:'particles.bank',0x91:'particles.position',0x92:'particles.physics',0x93:'particles.parameters',0x94:'particles.scale',0x95:'particles.color',0x96:'particles.start'}
                if ex == 0x96:
                    command(names[ex], dict(actor=str(self.actor)))
                elif ex == 0x90:
                    command(names[ex], dict(actor=str(self.actor), bank=immediate(2), count=immediate(4), values=[immediate(i) for i in (6,8)]))
                elif ex == 0x93:
                    command(names[ex], dict(actor=str(self.actor), start_delay=immediate(2), end_delay=immediate(4), shape=immediate(6), flags=immediate(8), blend=immediate(10)))
                else:
                    fields = {0x91:['start_x','start_y','start_z','end_x','end_y','end_z'],
                              0x92:['speed','gravity_x','gravity_y','gravity_z','start_range','end_range'],
                              0x94:['width','height','width_delta','height_delta'],
                              0x95:['red','green','blue','red_delta','green_delta','blue_delta']}[ex]
                    flags = self.code[pc + length - 1]
                    values, dynamic = dict(actor=str(self.actor)), {}
                    for index, name in enumerate(fields):
                        offset = 2 + index * 2
                        if flags & (0x80 >> index):values[name] = struct.unpack_from('<h', self.code, pc + offset)[0]
                        else:dynamic[name] = variable(self.word(pc + offset))
                    commands.append(dict(type=names[ex], args=values, args_from=dynamic))
            elif op == 0xfe and ex in (0x8f, 0x97):
                length = 9 if ex == 0x8f else 3
                if ex == 0x8f:
                    command('particles.reset', dict(actor=self.code[pc + 2], parameters=[immediate(i) for i in (3, 5, 7)]))
                else:
                    command('particles.stop', dict(actor=str(self.actor), slot=self.code[pc + 2]))
            elif op == 0xfe and ex == 0xa5:
                length = 8
                command('particles.angle', dict(actor=str(self.actor), mode=immediate(2), flags=immediate(4), angle=immediate(6) * 6.283185307179586 / 4096))
            elif op == 0xfe and ex == 0xbd:
                length = 8
                command('particles.attachment', dict(actor=str(self.actor), mode=immediate(2)))
            elif op in (0x84, 0x85, 0x86):
                length = 5
                comparator = {0x84: 'lt', 0x85: 'gt', 0x86: 'eq'}[op]
                branches = [(pc + length, dict(path=variable(0), op=comparator, value=immediate(1))), (self.word(pc + 3), {})]
            elif op == 0x87:
                length = 3
                set_value(variable(0), immediate(1))
            elif op == 0x98:
                length = 5
                command('field.change', dict(field=immediate(1), entry=immediate(3)), True)
                terminal = True
            elif op == 0xa0:
                length = 7
                command('camera.geometry', dict(azimuth=(immediate(1) + 4) % 8 * 3.141592653589793 / 4, pitch=immediate(3), focal_length=immediate(5)))
            elif op == 0xe7:
                length = 7
                command('screen.background', dict(color=[immediate(i) / 255 for i in (1, 3, 5)]))
            elif op == 0xf1:
                length = 11
                command('screen.color_effect', dict(mode=immediate(1), color=[immediate(i) / 255 for i in (3, 5, 7)], ticks=immediate(9)))
            elif op == 0x16:
                length = 3
                character = immediate(1)
                if character > 10:raise ValueError(f'Unresolved party character selector at {pc:#x}')
                # PC initialization terminates absent characters' scripts. It
                # must not spawn every party placeholder in an opening scene.
                source = dict(field=self.field, actor=self.actor, pc=pc, callers=list(stack), bytes=self.code[pc:pc + length].hex())
                self.nodes[key] = dict(transitions=[
                    dict(automatic=True, when=dict(path=['party'], op='contains', value=character),
                         effects=[dict(op='set',path=['entities',str(self.actor),'enabled'],value=True)],
                         commands=[dict(type='actor.character',args=dict(actor=str(self.actor),asset=character))],
                         to=self.node_name(pc + length, stack), source=source),
                    dict(automatic=True, effects=[dict(op='set',path=['entities',str(self.actor),'enabled'],value=False)],
                         commands=[dict(type='actor.visible',args=dict(actor=str(self.actor),visible=False))],
                         end='absent_party', source=source)])
                queue.append((pc + length, stack))
                continue
            elif op == 0x0b:
                length = 3
                command('actor.sprite', dict(actor=str(self.actor), asset=immediate(1)))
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
            elif op in (0x22, 0x23):
                length = 1
                command('actor.visible', dict(actor=str(self.actor), visible=op == 0x22))
            elif op == 0x69:
                length = 3
                command('actor.face', dict(actor=str(self.actor), angle=immediate(1)))
            elif op == 0x2c:
                length = 2
                command('actor.animation', dict(actor=str(self.actor), animation=self.code[pc + 1]))
            elif op == 0x20:
                length = 3
                command('actor.control_flags', dict(actor=str(self.actor), flags=immediate(1)))
            elif op == 0x9d:
                length = 4
                command('camera.scale', dict(value=immediate(1), ticks=self.code[pc + 3]))
            elif op == 0xd0:
                length = 11
                set_value(['entities', str(self.actor), 'dialogue_style'], dict(zip(['x', 'y', 'width', 'height', 'flags'], [immediate(i) for i in (1, 3, 5, 7, 9)])))
            elif op == 0xf4:
                length = 2
                command('dialogue.close', dict(actor=str(self.actor), reset=bool(self.code[pc + 1])))
            elif op in (0xd2, 0xf5):
                length = 4
                index = self.word(pc + 1)
                if index >= len(self.dialogs):raise ValueError(f'Missing dialogue {index} at {pc:#x}')
                command('dialogue.open', dict(actor=str(self.actor), message=self.dialogs[index], mode=3 if op == 0xf5 else 0, flags=self.code[pc + 3]))
            elif op == 0x9c:
                length = 1
                command('dialogue.wait', dict(actor=str(self.actor)), True)
            elif op == 0xfe and ex in (0x0d, 0x0e, 0x54, 0x8e):
                length = {0x0d: 4, 0x0e: 6, 0x54: 2, 0x8e: 6}[ex]
                if ex == 0x0d:
                    command('dialogue.portrait', dict(actor=str(self.actor), character=immediate(2)))
                elif ex == 0x0e:
                    command('music.fade', dict(volume=immediate(2) / 127, ticks=immediate(4)))
                elif ex == 0x54:
                    command('control.enabled', dict(enabled=False))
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
                    raise ValueError(f'Variable bitmask not implemented at {pc:#x}')
            elif op in (0x36, 0x37, 0x3c):
                length = 3
                effects.append(dict(op='add' if op == 0x3c else 'set', path=variable(self.word(pc + 1)), value=0 if op == 0x37 else 1))
            elif op == 0x31:
                length = 5
                branches = [(pc + length, dict(path=['input', 'buttons'], op='mask', value=self.word(pc + 1))), (self.word(pc + 3), {})]
            elif op == 0x26:
                length = 3
                command('wait', dict(ticks=immediate(1) + 1), True)
            elif op in (0xb3, 0xb4):
                length = 3
                command('screen.fade', dict(direction='in' if op == 0xb3 else 'out', ticks=immediate(1)))
            elif op == 0x75:
                length = 3
                set_value(['presentation', 'music'], immediate(1))
            elif op == 0xac:
                length = 4
                kind = self.code[pc + 1]
                path = ['presentation', 'interpolation', str(kind)]
                value = self.word(pc + 2)
                if value & 0x8000:set_value(path, value & 0x7fff)
                else:effects.append(dict(op='copy', path=path, value_path=variable(value)))
                if not self.title:
                    commands.append(dict(type='camera.interpolate', args=dict(component='target' if kind & 15 == 0 else 'eye', snap_start=bool(kind & 0x80)), args_from=dict(ticks=path)))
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
                set_value(['presentation', 'camera_interpolation'], list(self.code[pc + 1:pc + length]))
            elif op in (0xbc, 0x99, 0xc6, 0x2a, 0x5b):
                length = 1
                # Title's controller has no sprite. Entity/camera lifecycle becomes scene state;
                # PS1 interpreter instruction budgets have no WoL execution equivalent.
                set_value(['presentation', f'controller_{op:02x}'], True)
            elif op == 0xfe and ex in (0x50, 0x52, 0x41, 0xe0, 0x80, 0x81, 0x82, 0x86):
                length = {0x50: 2, 0x52: 2, 0x41: 4, 0xe0: 3, 0x80: 16, 0x81: 9, 0x82: 26, 0x86: 3}[ex]
                set_value(['presentation', f'field_{ex:02x}'], list(self.code[pc + 2:pc + length]))
            elif op == 0xfe and ex == 0xcd:
                length = 4
                set_value(variable(self.word(pc + 2)), 1)
            elif op == 0xfe and ex == 0x57:
                length = 2
                command('menu.open', dict(timeout_ticks=601, timeout_facts=dict(menu_result=1)), True)
            elif op == 0xfe and ex in (0x61, 0x87):
                length = 2
                # The preceding movie/menu command owns its completion barrier.
            elif op == 0xfe and ex == 0x60:
                length = 10
                values = [self.word(pc + i) for i in (2, 4, 6, 8)]
                if any(not value & 0x8000 for value in values):
                    raise ValueError(f'Dynamic movie parameters at {pc:#x}')
                resource, offset, frames, mode = [value & 0x7fff for value in values]
                if (resource, offset, mode) != (13, 0, 130):
                    raise ValueError(f'Unsupported title presentation parameters at {pc:#x}')
                command('movie.play', dict(asset='opening_movie', frames=frames), True)
            elif op == 0xfe and ex == 0x85:
                length = 4
                effects.append(dict(op='copy', path=variable(self.word(pc + 2)), value_path=['presentation', 'movie_frame']))
            elif op == 0xfe and ex == 0x83:
                length = 4
                command('game.handoff', dict(mode=immediate(2)))
                terminal = True
            else:
                raise ValueError(f'Field{self.field}: unsupported opcode {op:02x}' + (f' {ex:02x}' if ex is not None else '') + f' at {pc:#06x}')
            if pc + length > len(self.code):
                raise ValueError(f'Truncated instruction at {pc:#x}')
            if not branches:
                branches = [(pc + length, {})]
            edges = []
            source = dict(field=self.field, actor=self.actor, pc=pc, callers=list(stack), bytes=self.code[pc:pc + length].hex())
            for target, condition in branches:
                if recipient is not None:condition = dict(path=recipient, value=True)
                edge = dict(automatic=True, when=condition, effects=effects, commands=commands, source=source)
                if terminal:
                    edge['end'] = 'handoff' if commands else 'stopped'
                elif join_condition is not None:
                    joining = key + '.joining'
                    edge['to'] = joining
                    self.nodes[joining] = dict(transitions=[dict(automatic=True, when=join_condition, to=self.node_name(target, out_stack))])
                    queue.append((target, out_stack))
                elif wait:
                    waiting = key + '.waiting'
                    edge['to'] = waiting
                    completion_effects = []
                    if commands[0]['type'] == 'menu.open':
                        completion_effects.append(dict(op='copy', path=variable(0x46), scope='facts', value_path=['menu_result']))
                    if commands[0]['type'] == 'movie.play':
                        completion_effects.append(dict(op='set', path=['presentation', 'movie_frame'], value=commands[0]['args']['frames']))
                    self.nodes[waiting] = dict(transitions=[dict(action='event.complete', when=dict(scope='facts', path=['command_id'], value_path=['_event_pending', self.id]), to=self.node_name(target, out_stack), effects=completion_effects)])
                    queue.append((target, out_stack))
                else:
                    edge['to'] = self.node_name(target, out_stack)
                    queue.append((target, out_stack))
                edges.append(edge)
            if recipient is not None:
                edges.append(dict(automatic=True, when=dict(path=recipient,value=False), to=self.node_name(pc + length, stack), source=source))
                queue.append((pc + length, stack))
            self.nodes[key] = dict(transitions=edges)
        if not self.title:
            self.schedule_cycles()
            requested = ['requests', f'{self.actor}.{self.slot}', 'requested']
            completed = ['requests', f'{self.actor}.{self.slot}', 'completed']
            flow = dict(id=self.id, journal_transitions=False, auto_start=True, entry=self.node_name(self.entries[self.slot]), nodes=self.nodes)
            if self.slot == 0:
                flow['when'] = dict(path=['entities', str(self.actor), 'initialized'], value=False)
                flow['on_end'] = [dict(op='set', path=['entities', str(self.actor), 'initialized'], value=True)]
            elif self.slot == 1:
                flow['when'] = {'all': [dict(path=['entities', str(actor), 'initialized'], value=True) for actor in range(self.actors)] + [dict(path=['entities',str(self.actor),'enabled'],value=True)]}
            else:
                flow['repeatable'] = True
                flow['when'] = {'all':[dict(path=requested, op='gt', value_path=completed), dict(path=['entities',str(self.actor),'enabled'],value=True)]}
                flow['enter'] = [dict(op='copy', path=['requests', f'{self.actor}.{self.slot}', 'running'], value_path=requested)]
                flow['on_end'] = [dict(op='copy', path=completed, value_path=['requests', f'{self.actor}.{self.slot}', 'running'])]
            return dict(flow=flow, variables=self.variables)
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
        world = dict(boot_done=False, extra_amv_next=False, vars=self.variables, input=dict(buttons=0), presentation=dict(movie_frame=0, interpolation={}))
        boot = dict(id='boot', start_action='boot', entry='logos', enter_commands=[dict(type='movie.play', args=dict(asset='boot_movie'), **{'await': True})], nodes=dict(logos=dict(transitions=[dict(action='event.complete', when=dict(scope='facts', path=['command_id'], value_path=['_event_pending', 'boot']), effects=[dict(op='set', path=['boot_done'], value=True)], end='complete')])))
        return dict(schema=1, catalog=[boot, flow], world=world, actions={"input.buttons": {"effects": [dict(op="copy", path=["input", "buttons"], scope="facts", value_path=["buttons"])]}}, source=dict(field=self.field, script_sha256=hashlib.sha256(self.source).hexdigest(), entries=self.entries, compiler='Xeno FieldEventCompiler; Noah field/opcodes.cpp reference'))

    @staticmethod
    def node_name(pc, stack=()):
        return f'pc.{pc:04x}' + ('.return.' + '.'.join(f'{p:04x}' for p in stack) if stack else '')

    def schedule_cycles(self):
        """Yield unblocked polling cycles to the shared engine's next logical tick.

        The original field scheduler limits instructions per update. A source busy
        loop must not become an infinitely settling native flow or starve actors.
        Explicit waits, calls and acyclic jumps keep their original timing.
        """
        visiting, complete = set(), set()
        def visit(name):
            if name in complete:return
            visiting.add(name)
            for edge in self.nodes[name]['transitions']:
                target = edge.get('to')
                if not edge.get('automatic') or target is None:continue
                if target in visiting:
                    barrier = name + '.yield.' + target
                    edge.setdefault('commands', []).append(dict(type='wait', args=dict(ticks=1), **{'await':True}))
                    edge['to'] = barrier
                    self.nodes[barrier] = dict(transitions=[dict(action='event.complete', when=dict(scope='facts', path=['command_id'], value_path=['_event_pending', self.id]), to=target)])
                else:visit(target)
            visiting.remove(name)
            complete.add(name)
        for name in list(self.nodes):visit(name)


def compile_disc_title(disc):
    bundle = disc.field(490)
    offset = struct.unpack_from('<I', bundle, 0x144)[0]
    script = unpack(bundle[offset:])
    return FieldEventCompiler(script).compile()


def compile_disc_field(disc, field, *, tolerate_unsupported=False):
    from .text import messages
    bundle = disc.field(field)
    script = unpack(bundle[struct.unpack_from('<I', bundle, 0x144)[0]:])
    dialogs = messages(unpack(bundle[struct.unpack_from('<I', bundle, 0x14c)[0]:]))
    actor_count = struct.unpack_from('<I', script, 0x80)[0]
    catalog, errors, variables, requests = [], [], {}, {}
    for slot in range(32):
        for actor in range(actor_count):
            entries = struct.unpack_from('<32H', script, 0x84 + actor * 64)
            if slot > 1 and entries[slot] == 0:
                continue
            requests[f'{actor}.{slot}'] = dict(requested=0, running=0, completed=0)
            try:
                compiled = FieldEventCompiler(script, field, actor, slot, dialogs).compile()
                catalog.append(compiled['flow'])
                variables.update(compiled['variables'])
            except (ValueError, IndexError, struct.error) as error:
                errors.append(dict(actor=actor, slot=slot, error=str(error)))
    if errors and not tolerate_unsupported:
        raise ValueError(f'Field{field} translation incomplete: {errors[0]}')
    entities = {}
    for actor in range(actor_count):
        x, y, z = struct.unpack_from('<3h', bundle, 0x190 + actor * 16 + 8)
        entities[str(actor)] = dict(initialized=False, enabled=True, position=dict(x=x / 64, y=-y / 64, z=z / 64))
    return dict(schema=1, catalog=catalog, actions={'field.enter':{}, 'input.buttons':dict(effects=[dict(op='copy', path=['input','buttons'], scope='facts', value_path=['buttons'])])}, configuration=dict(transition_budget=4096),
                world=dict(vars=variables, party=[0], entities=entities, requests=requests, presentation=dict(interpolation={}, movie_frame=0,
                    camera={component:{role:dict(x=0,y=0,z=0) for role in ('start','end')} for component in ('target','eye')}), input=dict(buttons=0)),
                source=dict(field=field, script_sha256=hashlib.sha256(script).hexdigest()), errors=errors)
