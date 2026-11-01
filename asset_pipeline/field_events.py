"""Install-time Xenogears -> WoL world-event compiler (US Field490 first).

No Xenogears opcodes are shipped to the runtime. Each source instruction becomes
engine predicates, mutations, commands and graph edges. Unknown instructions are
errors with byte offsets. Format/semantics reference: yaz0r/Noah (MIT).
"""
import hashlib
import struct
from .xenogears_disc import unpack


class FieldEventCompiler:
    def __init__(self, script, field=490):
        self.source = script
        self.field = field
        if len(script) < 0x84:
            raise ValueError('Truncated field script header.')
        self.actors = struct.unpack_from('<I', script, 0x80)[0]
        if self.actors != 1 or field != 490:
            raise ValueError('Only the verified single-controller title field is currently enabled.')
        self.code = script[0x84 + self.actors * 0x40:]
        self.entries = list(struct.unpack_from('<32H', script, 0x84))
        self.id = f'field.{field}.actor.0'
        self.nodes = {}
        self.variables = {str(v): 0 for v in [0x400, 0x402, 0x404, 0x406, 0x408, 0x46]}

    def word(self, pc):
        if pc < 0 or pc + 2 > len(self.code):
            raise ValueError(f'Field{self.field}: truncated operand at {pc:#x}')
        return struct.unpack_from('<H', self.code, pc)[0]

    def compile(self):
        queue = [self.entries[0], self.entries[1]]
        while queue:
            pc = queue.pop()
            key = f'pc.{pc:04x}'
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
                    raise ValueError(f'Unaligned title variable at {pc:#x}')
                self.variables.setdefault(str(value), 0)
                return ['vars', str(value)]
            def command(kind, args=None, blocking=False):
                nonlocal wait
                commands.append(dict(type=kind, args=args or {}, **{'await': blocking}))
                wait = blocking
            if op == 0x00:
                length = 1
                if pc < self.entries[1]:
                    branches = [(self.entries[1], {})]
                else:
                    terminal = True
            elif op == 0x01:
                length = 3
                branches = [(self.word(pc + 1), {})]
            elif op == 0x02:
                length = 8
                control = self.code[pc + 5]
                comparator = {0: 'eq', 1: 'ne', 2: 'gt', 3: 'lt', 4: 'gte', 5: 'lte'}.get(control & 15)
                if comparator is None or control & 0xf0 not in (0, 0x40):
                    raise ValueError(f'Unsupported title comparison at {pc:#x}')
                condition = dict(path=variable(self.word(pc + 1)), op=comparator)
                if control & 0x40:
                    condition['value'] = struct.unpack_from('<h', self.code, pc + 3)[0]
                else:
                    condition['value_path'] = variable(self.word(pc + 3))
                branches = [(pc + length, condition), (self.word(pc + 6), {})]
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
                set_value(['presentation', 'interpolation', str(self.code[pc + 1])], immediate(2))
            elif op in (0x61, 0x63, 0x65, 0xa3):
                length = 8
                set_value(['presentation', f'camera_{op:02x}'], list(struct.unpack_from('<3h', self.code, pc + 1)))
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
            source = dict(field=self.field, actor=0, pc=pc, bytes=self.code[pc:pc + length].hex())
            for target, condition in branches:
                edge = dict(automatic=True, when=condition, effects=effects, commands=commands, source=source)
                if terminal:
                    edge['end'] = 'handoff' if commands else 'stopped'
                elif wait:
                    waiting = key + '.waiting'
                    edge['to'] = waiting
                    completion_effects = []
                    if commands[0]['type'] == 'menu.open':
                        completion_effects.append(dict(op='copy', path=variable(0x46), scope='facts', value_path=['menu_result']))
                    if commands[0]['type'] == 'movie.play':
                        completion_effects.append(dict(op='set', path=['presentation', 'movie_frame'], value=commands[0]['args']['frames']))
                    self.nodes[waiting] = dict(transitions=[dict(action='event.complete', when=dict(scope='facts', path=['command_id'], value_path=['_event_pending', self.id]), to=f'pc.{target:04x}', effects=completion_effects)])
                    queue.append(target)
                else:
                    edge['to'] = f'pc.{target:04x}'
                    queue.append(target)
                edges.append(edge)
            self.nodes[key] = dict(transitions=edges)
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


def compile_disc_title(disc):
    bundle = disc.field(490)
    offset = struct.unpack_from('<I', bundle, 0x144)[0]
    script = unpack(bundle[offset:])
    return FieldEventCompiler(script).compile()
