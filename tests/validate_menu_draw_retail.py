# SPDX-License-Identifier: AGPL-3.0-only
"""Run the retail menu program (kernel directory 16 file 3, base 801c5000) under unicorn and record what it draws.

The boot executable and the overlay are loaded as on the PlayStation; the menu is entered through its launcher 8001c634
(work block 0x1e98 bytes at [800625a0], SetGeomOffset(160,112) / SetGeomScreen(512) in 8001be14, mode byte 80059460).
Before it: the boot's font set-up (80033558 with kernel directory 1 file 4, 800335f4 with file 5, as 80019780..8001982c)
and New Game (8001b970: the kernel record into the save block 8006d634, names from font codes to bytes).
Everything runs as retail code except what touches hardware or the disc:
  - CD: 80028470 (directory), 800288ec (size), 800295d8 (read), 80028a60 (wait): file n of directory d is disc file
    dirs[d]-2+n (80028928); 80028530 (the disc number) returns 1;
  - GPU: ClearOTag(R) 80044ad8, DrawOTag 80044bd0 (the order table is walked and recorded), LoadImage 80044894,
    ClearImage 80044764 and MoveImage 8004495c (into a 1024x512 VRAM), DrawSync/VSync/PutDrawEnv/PutDispEnv/ResetGraph return;
  - GTE (unicorn has no COP2): every COP2 instruction of the executable and the loaded program runs on the one GTE model
    (tests/fieldvm/psx_gte_full.py through tests/psx_gte.py), after the boot's InitGeom settings (80048bc4 from 800195f0);
    the GTE wrappers (SetGeomOffset, SetRotMatrix, RotTransPers4, ..) run as retail code, so the screens' zoom through
    their matrices (with perspective) is the hardware's;
  - the allocator 80031bdc (a bump heap), free 800320e8, sound 801c8574, the pad reader 801c7d78 (it leaves the scripted
    code at work+0x325: 1 down, 3 up, 4 confirm, 5 cancel, 8 nothing).
Each screen is a pad script from the main menu; the last frame's packets (DrawOTag order) are written as canonical lines,
with the VRAM words every textured packet samples (its texel rectangle and its CLUT row).
Usage: validate_menu_draw_retail.py [disc1.bin] --export=FILE [--only=NAME,..]   (the C# contracts compare: --menu-draw-cases=FILE)
"""
import sys,struct,json
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parent))
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc,unpack
from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE,UC_HOOK_MEM_UNMAPPED
from unicorn.mips_const import *
P=lambda a:a&0x1fffffff
BASE,SAVE=0x801c5000,0x8006d634
HEAP0,HEAP1=0x80100000,0x801c0000
BUNDLE=0x800f0000
class Machine:
    def __init__(self,disc_path,mode=0):
        with XenogearsDisc(disc_path) as d:
            exe=d.executable();self.overlay=d.file(d.dirs[16]+3);bundle=d.file(d.dirs[16]-1)
            kernel=(d.file(d.dirs[16]+1)+bytes(0x2400))[:0x2400]
            self.dirs=d.dirs;self.disc_path=disc_path
            font=unpack(d.file(d.dirs[1]+4));second=unpack(d.file(d.dirs[1]+5))
        c=self.cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);c.mem_map(0,0x200000);c.mem_map(0x1f800000,0x1000)
        load,size=struct.unpack_from('<II',exe,24);c.mem_write(P(load),exe[2048:2048+size]);c.reg_write(UC_MIPS_REG_GP,struct.unpack_from('<I',exe,0x14)[0])
        c.mem_write(P(BASE),self.overlay);c.mem_write(P(SAVE),kernel)
        c.mem_write(P(BUNDLE),bundle);c.mem_write(P(0x8005945c),struct.pack('<I',BUNDLE))
        c.mem_write(P(0x80059460),bytes((mode,)));c.mem_write(P(0x80059178),b'\0')
        self.heap=HEAP0;self.vram=bytearray(1024*512*2);self.frames=[];self.codes=[]
        self.stubs={}
        def ret(v=0):
            def f(m):m.reg_write(UC_MIPS_REG_V0,v)
            return f
        S=self.stubs
        S[0x80031bdc]=self.malloc;S[0x800320e8]=ret();S[0x801c7d78]=self.pad
        for a in (0x80032498,0x80044534,0x800445d0,0x8004b54c,0x80044c44,0x80044e9c,0x801c8574,0x80019ca0,0x8001bd40):S[a]=ret()
        S[0x80044ad8]=self.clear_ot;S[0x80044bd0]=self.draw_ot;S[0x80044894]=self.load_image;S[0x8004495c]=self.move_image;S[0x80044764]=self.clear_image
        # 80028530: the disc number (the CD's disc id); the oracle runs disc 1 (File / Save writes it - 1 at +0x19d4).
        S[0x80028530]=ret(1)
        self.base=0
        def setdir(m):self.base=self.dirs[self.a(0)+self.a(1)]-2;m.reg_write(UC_MIPS_REG_V0,self.base)  # 80028470 + 80028928: file n = dirs[a0+a1]-1+n-1
        def size(m):m.reg_write(UC_MIPS_REG_V0,(len(self.file(self.base+self.a(0)))+3)&~3)
        def read(m):m.mem_write(P(self.a(1)),self.file(self.base+self.a(0)));m.reg_write(UC_MIPS_REG_V0,0)
        S[0x80028470]=setdir;S[0x800288ec]=size;S[0x800295d8]=read;S[0x80028a60]=ret()
        c.hook_add(UC_HOOK_CODE,self.code,begin=0x80010000,end=0x801fffff)
        c.hook_add(UC_HOOK_MEM_UNMAPPED,self.bad)
        self.boot_fonts(font,second)
        # New Game (8001b970): the kernel record into the save block, names from font codes to bytes (80033b34).
        c.reg_write(UC_MIPS_REG_SP,0x801fe000);c.reg_write(UC_MIPS_REG_RA,0x801ff000);c.emu_start(0x8001b970,0x801ff000,count=2000000)
        # The GTE: the executable's and the program's COP2 code on the one model, the boot's InitGeom (80048bf4) first.
        from psx_gte import Gte
        self.cop2=Gte();self.cop2.patch(c,0x80010000,0x80059800);self.cop2.patch(c,BASE,BASE+len(self.overlay))
        c.reg_write(UC_MIPS_REG_SP,0x801fe000);c.reg_write(UC_MIPS_REG_RA,0x801ff000);c.emu_start(0x80048bf4,0x801ff000,count=100)
    def load_program(self,data,extra=()):
        """Another menu program at BASE (and resident modules: (address, bytes)), its COP2 code on the GTE model."""
        ranges=[(BASE,BASE+max(len(self.overlay),len(data)))];self.overlay=data;self.cpu.mem_write(P(BASE),data)
        for address,module in extra:self.cpu.mem_write(P(address),module);ranges.append((address,address+len(module)))
        for start,end in ranges:
            for k in [k for k in self.cop2.ops if start<=k<end]:del self.cop2.ops[k]
        self.cop2.patch(self.cpu,BASE,BASE+len(data))
        for address,module in extra:self.cop2.patch(self.cpu,address,address+len(module))
    @staticmethod
    def s32(v):return v-(1<<32) if v&0x80000000 else v
    def file(self,i):
        with XenogearsDisc(self.disc_path) as d:return d.file(i)
    def bad(self,m,access,address,size,value,_):
        print('unmapped %x at pc %08x ra %08x'%(address,m.reg_read(UC_MIPS_REG_PC),m.reg_read(UC_MIPS_REG_RA)));return False
    def code(self,m,address,size,_):
        cop2=getattr(self,'cop2',None)
        if cop2 is not None:cop2.step(m,address)
        f=self.stubs.get(address)
        if f is None:return
        f(m);m.reg_write(UC_MIPS_REG_PC,m.reg_read(UC_MIPS_REG_RA))
    def a(self,i):return self.cpu.reg_read((UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3)[i])
    def malloc(self,m):
        n=(self.a(0)+15)&~15
        if self.heap+n>HEAP1:raise RuntimeError('heap')
        p=self.heap;self.heap+=n;m.mem_write(P(p),bytes(n));m.reg_write(UC_MIPS_REG_V0,p)
    def pad(self,m):
        work=struct.unpack('<I',m.mem_read(P(0x800625a0),4))[0]
        code=self.codes.pop(0) if self.codes else 8
        if not self.codes and code==8 and self.stop_when_idle:m.emu_stop()
        m.mem_write(P(work+0x325),bytes((code,)))
    def clear_ot(self,m):
        ot,n=self.a(0),self.a(1)
        for i in range(n):m.mem_write(P(ot+4*i),struct.pack('<I',0x00ffffff if i==0 else (ot+4*(i-1))&0xffffff))
    def load_image(self,m):
        x,y,w,h=struct.unpack('<4h',m.mem_read(P(self.a(0)),8));data=m.mem_read(P(self.a(1)),w*h*2)
        for r in range(h):
            if 0<=y+r<512:self.vram[((y+r)*1024+x)*2:((y+r)*1024+x+w)*2]=data[r*w*2:(r+1)*w*2]
    def clear_image(self,m):
        # ClearImage(rect, r, g, b) 80044764: the rectangle filled with the colour as a 15-bit word (mask bit clear).
        x,y,w,h=struct.unpack('<4h',m.mem_read(P(self.a(0)),8));r,g,b=self.a(1)&0xff,self.a(2)&0xff,self.a(3)&0xff
        word=struct.pack('<H',(r>>3)|(g>>3)<<5|(b>>3)<<10)
        for row in range(h):
            if 0<=y+row<512:self.vram[((y+row)*1024+x)*2:((y+row)*1024+x+w)*2]=word*w
    def move_image(self,m):
        x,y,w,h=struct.unpack('<4h',m.mem_read(P(self.a(0)),8));dx,dy=self.a(1),self.a(2)
        rows=[bytes(self.vram[((y+r)*1024+x)*2:((y+r)*1024+x+w)*2]) for r in range(h)]
        for r,row in enumerate(rows):self.vram[((dy+r)*1024+dx)*2:((dy+r)*1024+dx+w)*2]=row
    def draw_ot(self,m):
        p=self.a(0);prims=[];guard=0
        while True:
            tag=struct.unpack('<I',m.mem_read(P(p),4))[0];n=tag>>24
            if n:prims.append(bytes(m.mem_read(P(p+4),n*4)))
            nxt=tag&0xffffff
            if nxt==0xffffff:break
            p=0x80000000|nxt;guard+=1
            if guard>100000:raise RuntimeError('ot loop')
        self.frames.append(prims)
    def boot_fonts(self,font,second):
        # The boot (80019780..8001982c) unpacks two kernel files into the heap and hands them to 80033558 (the dialogue
        # font: header words -> 8005934c..80059364) and 800335f4.
        for data,routine in ((font,0x80033558),(second,0x800335f4)):
            p=self.heap+16;self.heap+=(len(data)+31)&~15;self.cpu.mem_write(P(p),data)
            c=self.cpu;c.reg_write(UC_MIPS_REG_A0,p);c.reg_write(UC_MIPS_REG_SP,0x801fe000);c.reg_write(UC_MIPS_REG_RA,0x801ff000)
            c.emu_start(routine,0x801ff000,count=100000)
    def run(self,entry=0x8001c634,codes=(),stop_when_idle=True,count=200000000):
        self.codes=list(codes);self.stop_when_idle=stop_when_idle
        c=self.cpu;c.reg_write(UC_MIPS_REG_SP,0x801fe000);c.reg_write(UC_MIPS_REG_RA,0x801ff000)
        try:c.emu_start(entry,0x801ff000,count=count)
        except Exception as e:raise AssertionError('%s at %08x ra %08x after %d frames'%(e,c.reg_read(UC_MIPS_REG_PC),c.reg_read(UC_MIPS_REG_RA),len(self.frames)))
        return c.reg_read(UC_MIPS_REG_PC)
class MemoryCard:
    """
    The card side of the BIOS as the menu program uses it, over a modelled card per port (bu00: and bu10:): files of 8 KiB
    blocks (15 per card), each a name and its bytes. The menu calls (all through the BIOS tables at a0h / b0h, t1 the function):
      - events: OpenEvent b0:08 (class f4000001h = SwCARD, spec 4 IOE / 8000h ERROR / 100h TIMEOUT / 2000h NEWCARD) returns a
        handle; EnableEvent b0:0c, CloseEvent b0:09, UnDeliverEvent b0:20 (clears a delivered spec); TestEvent b0:0b returns 1
        once for the spec the last card operation delivered;
      - _card_info a0:ab(chan): a card in the port delivers IOE (it was acknowledged at the title), an empty port TIMEOUT;
      - InitCARD b0:4a, StartCARD b0:4b, StopCARD b0:4c, ChangeClearPad b0:5b and _bu_init a0:70 set nothing;
      - files: firstfile b0:42(name, dirent) / nextfile b0:43(dirent) over the port's files matching the pattern ('*', '?'),
        dirent = name[20], attr, size, next, head (28h bytes); open b0:32(name, mode: 1 read, 2 write, 200h | blocks << 16
        create), read b0:34 / write b0:35 (whole 80h-byte sectors), close b0:36, erase b0:45, rename b0:44.
    EnterCriticalSection / ExitCriticalSection (800404d4 / 800404e4, syscall 1 and 2) return.
    """
    BLOCK=0x2000;BLOCKS=15
    def __init__(self,ports):
        self.ports=ports;self.events={};self.next_handle=0xf1000000;self.delivered=set();self.fds={};self.next_fd=3;self.found=None;self.calls=[]
    def install(self,machine):
        self.m=machine
        machine.stubs[0x800404d4]=lambda m:m.reg_write(UC_MIPS_REG_V0,1)
        machine.stubs[0x800404e4]=lambda m:m.reg_write(UC_MIPS_REG_V0,1)
        # 8004e794 (InitCARD: b0:4a, then the kernel patches through GetC0Table b0:56 / GetB0Table b0:57) and 8004e7e8
        # (StartCARD b0:4b, ChangeClearPad b0:5b): the card driver's set-up inside the BIOS, nothing the model needs.
        for address in (0x8004e794,0x8004e7e8):machine.stubs[address]=lambda m:m.reg_write(UC_MIPS_REG_V0,1)
        machine.cpu.hook_add(UC_HOOK_CODE,self.bios,begin=0xa0,end=0xc0)
    @staticmethod
    def match(pattern,name):
        # The device alone ("bu00:", the File scan 801d9c84's pattern) lists every file, as the BIOS's search does for an
        # empty name; otherwise '?' matches one character and '*' the rest.
        if pattern=='':return True
        if len(pattern)!=len(name) and '*' not in pattern:return False
        for i,c in enumerate(pattern):
            if c=='*':return True
            if i>=len(name) or (c!='?' and c!=name[i]):return False
        return len(pattern)==len(name)
    def port(self,path):
        if not path.startswith('bu'):raise AssertionError('card path %r'%path)
        return int(path[2]),path[5:]
    def string(self,address):
        b=bytes(self.m.cpu.mem_read(P(address),64));return b[:b.index(0)].decode('latin1')
    def dirent(self,address,name,data):
        e=name.encode('latin1')[:19].ljust(20,b'\0')+struct.pack('<5I',0x50,len(data),0,0,0)
        self.m.cpu.mem_write(P(address),e[:0x28])
    def bios(self,m,address,size,_):
        if address not in (0xa0,0xb0,0xc0):return
        f=m.reg_read(UC_MIPS_REG_T1);a=[self.m.a(i) for i in range(4)];v=0
        key=('%02x'%address,f)
        if key==('b0',0x08):v=self.next_handle;self.next_handle+=1;self.events[v]=a[1]
        elif key in (('b0',0x09),('b0',0x0c),('b0',0x0d),('a0',0x70),('a0',0x44),('b0',0x4a),('b0',0x4b),('b0',0x4c),('b0',0x5b)):v=1
        elif key==('b0',0x20):self.delivered.discard(a[1]);v=1
        elif key==('b0',0x0b):
            spec=self.events.get(a[0])
            if spec in self.delivered:self.delivered.discard(spec);v=1
        elif key==('a0',0xab):
            self.delivered.add(4 if self.ports.get(a[0]>>4) is not None else 0x100);v=1
        elif key==('b0',0x42):
            port,pattern=self.port(self.string(a[0]));files=self.ports.get(port) or {}
            self.found=[(n,d) for n,d in files.items() if self.match(pattern,n)];v=self.nextfile(a[1])
        elif key==('b0',0x43):v=self.nextfile(a[0])
        elif key==('b0',0x32):
            port,name=self.port(self.string(a[0]));files=self.ports.get(port)
            if files is None:v=0xffffffff
            elif a[1]&0x200:
                blocks=a[1]>>16
                if name in files or sum((len(d)+self.BLOCK-1)//self.BLOCK for d in files.values())+blocks>self.BLOCKS:v=0xffffffff
                else:files[name]=bytearray(blocks*self.BLOCK);v=0xffffffff  # create: closed again by the caller before writing
                if v==0xffffffff and name in files:v=self.open(port,name)
            elif name in files:v=self.open(port,name)
            else:v=0xffffffff
        elif key in (('b0',0x34),('b0',0x35)):
            port,name,at=self.fds[a[0]];data=self.ports[port][name];n=a[2]
            if key[1]==0x34:m.mem_write(P(a[1]),bytes(data[at:at+n]))
            else:data[at:at+n]=bytes(m.mem_read(P(a[1]),n))
            self.fds[a[0]]=(port,name,at+n);v=n
        elif key==('b0',0x36):self.fds.pop(a[0],None);v=a[0]
        elif key==('b0',0x45):
            port,name=self.port(self.string(a[0]));v=1 if self.ports.get(port,{}).pop(name,None) is not None else 0
        elif key==('b0',0x44):
            (p1,n1),(p2,n2)=self.port(self.string(a[0])),self.port(self.string(a[1]));files=self.ports.get(p1)
            if files is not None and n1 in files and n2 not in files:files[n2]=files.pop(n1);v=1
        else:raise AssertionError('BIOS %s:%02x(%x, %x, %x, %x) is not modelled (ra %08x)'%(key[0],f,a[0],a[1],a[2],a[3],m.reg_read(UC_MIPS_REG_RA)))
        self.calls.append((key,v));m.reg_write(UC_MIPS_REG_V0,v);m.reg_write(UC_MIPS_REG_PC,m.reg_read(UC_MIPS_REG_RA))
    def open(self,port,name):
        fd=self.next_fd;self.next_fd+=1;self.fds[fd]=(port,name,0);return fd
    def nextfile(self,address):
        if not self.found:return 0
        name,data=self.found.pop(0);self.dirent(address,name,data);return address
def lines(words):
    out=[];i=0
    P=lambda k:'(%d,%d)'%(struct.unpack('<h',struct.pack('<H',words[k]&0xffff))[0],struct.unpack('<h',struct.pack('<H',words[k]>>16))[0])
    T=lambda k:'(%d,%d)'%(words[k]&0xff,(words[k]>>8)&0xff)
    while i<len(words):
        w=words[i];c=w>>24
        if 0x2c<=c<=0x2f:out.append('%02x %06x %s%s%s%s %s%s%s%s clut=%04x page=%04x'%(c,w&0xffffff,P(i+1),P(i+3),P(i+5),P(i+7),T(i+2),T(i+4),T(i+6),T(i+8),words[i+2]>>16,(words[i+4]>>16)&0xffff));i+=9
        elif 0x28<=c<=0x2b:out.append('%02x %06x %s%s%s%s'%(c,w&0xffffff,P(i+1),P(i+2),P(i+3),P(i+4)));i+=5
        elif 0x38<=c<=0x3b:out.append('%02x %06x,%06x,%06x,%06x %s%s%s%s'%(c,w&0xffffff,words[i+2]&0xffffff,words[i+4]&0xffffff,words[i+6]&0xffffff,P(i+1),P(i+3),P(i+5),P(i+7)));i+=8
        elif 0x40<=c<=0x43:out.append('%02x %06x %s%s'%(c,w&0xffffff,P(i+1),P(i+2)));i+=3
        elif 0x48<=c<=0x4b:
            # A flat poly-line: its vertices up to the terminator 5555_5555h (the GPU ends on 5xxx5xxxh).
            j=i+1
            while j<len(words) and (words[j]&0xf000f000)!=0x50005000:j+=1
            out.append('%02x %06x %s'%(c,w&0xffffff,''.join(P(k) for k in range(i+1,j))));i=j+1
        elif c in(0xe1,0xe2,0xe3,0xe4,0xe5,0xe6):out.append('%02x %06x'%(c,w&0xffffff));i+=1
        elif w==0:i+=1
        else:out.append('?? '+' '.join('%08x'%x for x in words[i:]));break
    return out
def packet_lines(p):return lines(list(struct.unpack('<%dI'%(len(p)//4),p)))

def texel_rects(lines_words):
    """The VRAM rectangles a textured packet samples: its texels (in VRAM words) and its CLUT row."""
    out=set()
    for words in lines_words:
        c=words[0]>>24
        if not 0x2c<=c<=0x2f:continue
        clut=words[2]>>16;page=(words[4]>>16)&0xffff
        us=[words[k]&0xff for k in (2,4,6,8)];vs=[(words[k]>>8)&0xff for k in (2,4,6,8)]
        depth=(page>>7)&3;per=(4,2,1)[depth];tx=(page&15)*64;ty=((page>>4)&1)*256
        x0=tx+min(us)//per;x1=tx+(max(us)+per-1)//per+1;y0=ty+min(vs);y1=ty+max(vs)+1
        out.add((x0,y0,x1-x0,y1-y0))
        if depth<2:out.add(((clut&63)*16,clut>>6,16 if depth==0 else 256,1))
    return sorted(out)
SCRIPTS={'file':[8]*40+[3]+[8]*10+[4]+[8]*140,'main':[8]*60,'status':[8]*40+[1]+[8]*10+[4]+[8]*60,'equip':[8]*40+[1,8,8,1]+[8]*10+[4]+[8]*60,
 'items':[8]*40+[1,8,8,1,8,8,1]+[8]*10+[4]+[8]*60,'abilities':[8]*40+[3,8,8,3,8,8,3]+[8]*10+[4]+[8]*60,
 'gear':[8]*40+[3,8,8,3]+[8]*10+[4]+[8]*60,
 'title':[8]*60}
# Menu mode per screen (80059460): 0 the field's main menu, 2 the title's load screen (New Game / Continue / Sound), 1 party
# order.
MODES={'title':2,'party':1,'party-reserve':1,'party-picked':1,'party-picked-moved':1}
# Programs other than the main menu (16/3): the launcher reads file mode + 5 of directory 10h (800295d8 at 8001c4d4; disc
# file dirs[16] - 2 + n) and calls the mode's entry (table 800183bc). Mode 1, party order: dirs[16] + 4 (26012 bytes), entry
# 801cb0a8, its pad reader 801c92ac (leaves the code at work+0x325 as 801c7d78 does), its frame routine 801c94a0 (ClearOTag,
# the element list 801c9210, DrawOTag at 801c9584).
PROGRAMS={1:(4,0x801c92ac)}
# Status's options (801d2ec0's cursor starts on Skills): Down twice to Equip, Confirm; Down once to Abilities, Confirm.
SCRIPTS['status-equip']=SCRIPTS['status']+[1,8,8,1]+[8]*10+[4]+[8]*60
SCRIPTS['status-abilities']=SCRIPTS['status']+[1]+[8]*10+[4]+[8]*60
SCRIPTS['party']=[8]*60
# Equip's list (801e05d0 with sp+60h set: 801dff5c's rows, the list cursor 801db0a8, the compare bars of 801d8de4): Confirm on
# the Weapon row (New Game's bank holds no weapon: the empty list); Down twice and Confirm on Martial Cap's row (the blank row
# that removes it, previewed: Defense 15-1).
SCRIPTS['equip-list']=SCRIPTS['equip']+[4]+[8]*40
SCRIPTS['equip-accessory']=SCRIPTS['equip']+[1,8,8,1,8,8,4]+[8]*40
# Over a route save earned by play (bledavik-work 74bledavik: Fei, Elly and Citan; accessory bank 2 holds one id 18): Down
# (Martial Wear's row: its description); Down, Confirm, Down (the list's second row, id 18, previewed against the snapshot);
# then Confirm (the exchange: the closed screen over the rebuilt list).
SCRIPTS['equip-bag']=SCRIPTS['equip']+[1]+[8]*40
SCRIPTS['equip-bag-chosen']=SCRIPTS['equip']+[1,8,8,4,8,8,1]+[8]*40
# The Gear entry over the same save: Fei mounted (the boarding text Get off, 801ea568 + 6); R1 to Bart, whose Gear (4)
# holds weapon 16.
SCRIPTS['gearpage-mounted']=SCRIPTS['gear']
SCRIPTS['gearpage-weapon']=SCRIPTS['gear']+[9]+[8]*40
SCRIPTS['equip-bag-next']=SCRIPTS['equip']+[9]+[8]*20+[1,8,8,4,8,8,1]+[8]*40
SCRIPTS['equip-bag-third']=SCRIPTS['equip']+[9]+[8]*20+[9]+[8]*20+[1,8,8,4,8,8,1]+[8]*40
SCRIPTS['equip-bag-moved']=SCRIPTS['equip']+[1,8,8,4,8,8,1,8,8,4]+[8]*40
# Party order over a route save earned by play (gangway-work 45sigurd: Fei in the party, Citan and Bart recruited and held
# out of it): its save block written by the C# contracts (--save-record, New Game's image under the save's typed fields)
# into 8006d634 after New Game. 'party-reserve': cursor 0; 'party-picked': Confirm (Fei picked, the cursor on the reserve);
# 'party-picked-moved': then Down.
SAVES={'party-reserve':'/home/virant/dev/wol/xeno-agents/gangway-work/saves/45sigurd.json'}
for _name in ('equip-bag','equip-bag-chosen','equip-bag-moved','equip-bag-next','equip-bag-third','gearpage-mounted','gearpage-weapon','main-party'):SAVES[_name]='/home/virant/dev/wol/xeno-agents/bledavik-work/saves/74bledavik.json'
SAVES['party-picked']=SAVES['party-picked-moved']=SAVES['party-reserve']
SCRIPTS['party-reserve']=[8]*60
SCRIPTS['party-picked']=[8]*60+[4]+[8]*30
SCRIPTS['party-picked-moved']=[8]*60+[4]+[8]*30+[1]+[8]*30
# Screens whose state is played first: a merchant session (tests/validate_shop_draw_retail.py, merchant 1) with the pad, its
# save block (8006d634, 2400h bytes: gold, the inventory banks) carried into the menu. 'items-bag': with the New Game's 100
# gold, Buy, three Aquasols (right three times), Confirm, Yes (left), Confirm: bank 0 holds them.
SHOP_SESSION=[8]*40+[4]+[8]*40+[0,8,8,8,8,8,8]*3+[4]+[8]*20+[2]+[8]*8+[4]+[8]*40
PRELUDES={'items-bag':SHOP_SESSION,'items-bag-right':SHOP_SESSION}
SCRIPTS['items-bag']=SCRIPTS['items']
# The Abilities list of the next listed member (R1, code 9) once the window has opened.
SCRIPTS['abilities-next']=SCRIPTS['abilities'][:-60]+[8]*30+[9]+[8]*40
# The cursor moved right onto an empty cell once the window has opened: no description, no target labels.
SCRIPTS['items-bag-right']=[8]*40+[1,8,8,1,8,8,1]+[8]*10+[4]+[8]*30+[0]+[8]*40
# The menu parameter byte 80059171 (the field's fe 99 copy / the world map's 1): nonzero is a save point, where the main
# cursor starts on File (801c6aa0) and File lists Save (801e86c8 counts row 0+1 of 801ea1ec).
REQUEST={'file-save':1,'file-saved':1}
# At a save point: Confirm (File), the File screen with Save under the cursor.
SCRIPTS['file-save']=[8]*40+[4]+[8]*140
# At a save point, played: File, Save (Confirm), block 1 (Confirm), "This block is free. Save?" Yes (Left, Confirm), the
# card written (bu00:BASLUS-006640), "Finished" (Confirm), back at the top level; File again (Confirm): the used block.
SCRIPTS['file-saved']=[8]*40+[4]+[8]*60+[4]+[8]*60+[4]+[8]*40+[2]+[8]*10+[4]+[8]*150+[4]+[8]*120+[4]+[8]*140
# The save's screens on the way (801cbd90, block choice 801ca750 mode 2): the block choice on block 1 (the highlight
# 801cf37c, the red outline, the block cursor 801c9930), moved right one column and down one row (block 5); "This block is
# free. Save?" (801cacf8(5fh): window slot 2, three text records, cursor 3 on No); Yes (Left: cursor 2); "Finished"
# (801cacf8(5ch)) over the full green progress bar (801cff64, [33ch]+52h = 2).
SCRIPTS['file-block']=[8]*40+[4]+[8]*60+[4]+[8]*60
SCRIPTS['file-block-moved']=[8]*40+[4]+[8]*60+[4]+[8]*60+[0]+[8]*10+[1]+[8]*30
SCRIPTS['file-ask']=[8]*40+[4]+[8]*60+[4]+[8]*60+[4]+[8]*40
SCRIPTS['file-ask-yes']=[8]*40+[4]+[8]*60+[4]+[8]*60+[4]+[8]*40+[2]+[8]*10
SCRIPTS['file-finished']=[8]*40+[4]+[8]*60+[4]+[8]*60+[4]+[8]*40+[2]+[8]*10+[4]+[8]*150
for _name in ('file-block','file-block-moved','file-ask','file-ask-yes','file-finished'):REQUEST[_name]=1
# Screens recorded frame by frame: the top level's opening (801d2dxx: the arc unfold 801e8474(8, 801ea19c), two frames a step;
# the party panels' slide 801d29a8(1) -> 801c81e0 / 801c8324; the gold window, then the play-time window; then the loop).
# 'main-party': the same opening over the 74bledavik route save (three listed members sliding on their three paths).
SCRIPTS['main-party']=[8]*60
# Each entry closed again (Cancel once its loop runs): the screen matrix zooms out (801d1eb0), the panels slide back in.
for _name in ('status','equip','items','abilities'):SCRIPTS[_name+'-close']=SCRIPTS[_name]+[5]+[8]*80
# (The Gear entry's: 'gearpage-close'; names starting 'gear-' are the Gear merchant's.)
SCRIPTS['gearpage-close']=SCRIPTS['gear']+[5]+[8]*80
# An entry opened again after its close (Confirm once the top level runs): the screen matrix as the close left it (801d1d40
# keeps stepping the zoom out at the top level; work+1d8h / +1e0h are not reset) until 801d1e80 restarts the zoom.
for _name in ('status','items'):SCRIPTS[_name+'-again']=SCRIPTS[_name+'-close']+[4]+[8]*60
# Screens recorded frame by frame from a later frame (FRAMES_FROM): 'file-ask' from the block choice's loop through the
# question's window opening (801d2f4c: 801d3b00's growth, the text's two frames) into its loop (801caa38).
FRAMES_FROM={'file-ask':150}
# File closed again (Cancel once its loop runs, frame 192): 801d2cb4's close back to the top level, recorded frame by frame
# from the press.
SCRIPTS['file-close']=SCRIPTS['file']+[5]+[8]*80
FRAMES_FROM['file-close']=190
# The save's write played as retail plays it (the port writes at once): from the question's loop through the Yes (read in
# frame 214), the write's message and bar (215..256) and "Finished".
FRAMES_FROM['file-finished']=210
ANIMATED={'file','file-ask','file-close','file-finished','status-equip','status-abilities','main','main-party','status','gear','equip','items','abilities','status-close','equip-close','items-close','abilities-close','gearpage-close','status-again','items-again'}
def alphabet_rects(image):
    """The menu bundle's 8 x 8 alphabet (glyphs 10..61 of the glyph table, part 2): the VRAM rectangles its quads sample and
    their CLUT rows. Recorded with the title so the port's added Settings label (MenuTitleScreen) is checked against the
    VRAM the load screen has filled."""
    with XenogearsDisc(image) as d:bundle=d.file(d.dirs[16]-1)
    n=struct.unpack_from('<I',bundle,0)[0];offs=struct.unpack_from('<%dI'%n,bundle,4);g=unpack(bundle[offs[2]:offs[3]])
    words=[]
    for glyph in range(10,62):
        o=struct.unpack_from('<H',g,4+2*glyph)[0]
        for q in range(struct.unpack_from('<h',g,o)[0]):
            u,v,w,h=struct.unpack_from('<4h',g,o+4+28*q);depth,cx,cy,px,py=struct.unpack_from('<5H',g,o+4+28*q+16)
            page=((py&0x200)<<2)|((px&0x3ff)>>6)|((py&0x100)>>4)|((depth&3)<<7);clut=(cy<<6)|((cx>>4)&0x3f)
            words.append([0x2d000000,0,clut<<16|v<<8|u,0,page<<16|v<<8|(u+w),0,(v+h)<<8|u,0,(v+h)<<8|(u+w)])
    return texel_rects(words)
def save_record(image,save):
    """The save block of a route save (the C# contracts' --save-record: New Game's image under the save's typed fields)."""
    import subprocess,tempfile,os
    root=Path(__file__).resolve().parents[1]
    with tempfile.TemporaryDirectory() as d:
        out=os.path.join(d,'record')
        subprocess.run(['dotnet','run','--no-build','--project',str(root/'tests/domain/XenoDomainContracts.csproj'),'--','--save-record=%s:%s'%(save,out),'--disc-image='+image],check=True,capture_output=True)
        return Path(out).read_bytes()
def played(image,codes):
    """The save block after a merchant session played with the pad (the gold and banks the menu then reads)."""
    from validate_shop_draw_retail import Merchant
    merchant=Merchant(image);merchant.run(codes=codes)
    return bytes(merchant.cpu.mem_read(P(SAVE),0x2400))
def main():
    image=next((a for a in sys.argv[1:] if not a.startswith('--')),'/home/virant/dev/wol/xeno/disc1.bin')
    export=next((a[9:] for a in sys.argv if a.startswith('--export=')),None)
    only=next((a[7:].split(',') for a in sys.argv if a.startswith('--only=')),None)
    screens=[]
    for name,script in SCRIPTS.items():
        if only and name not in only:continue
        machine=Machine(image,mode=MODES.get(name,0))
        if MODES.get(name,0) in PROGRAMS:
            file,pad=PROGRAMS[MODES[name]]
            with XenogearsDisc(image) as d:machine.load_program(d.file(d.dirs[16]+file))
            for address in (0x801c7d78,0x801c8574):machine.stubs.pop(address,None)
            machine.stubs[pad]=machine.pad;machine.stubs[0x80039db8]=lambda m:m.reg_write(UC_MIPS_REG_V0,0)
        if name in REQUEST:machine.cpu.mem_write(P(0x80059171),bytes((REQUEST[name],)))
        # The File entry reads the cards: an empty formatted card in port 1, none in port 2.
        ports={0:{},1:None}
        if name.startswith('file'):MemoryCard(ports).install(machine)
        prelude=PRELUDES.get(name)
        if prelude:machine.cpu.mem_write(P(SAVE),played(image,prelude))
        if name in SAVES:
            # The names stay New Game's (8001b970 turned them from font codes into bytes; the save holds no entered name):
            # the record's name slots (31 x 20 bytes) are the kernel image's font codes.
            record=save_record(image,SAVES[name]);names=bytes(machine.cpu.mem_read(P(SAVE),31*20))
            machine.cpu.mem_write(P(SAVE),names+record[31*20:])
        # 801db0a8(index, top, mode, 0): the list cursor's calls, each one tick of its glyph animation (state for the C# view).
        # Counted up to the recorded frame's DrawOTag (80044bd0).
        ticks=[0,0]
        def tick(m,a,s_,_,ticks=ticks):
            if machine.a(3)&0xff==0:ticks[0]+=1
        def drawn(m,a,s_,_,ticks=ticks):ticks[1]=ticks[0]
        # 801d01d0 (the cards element, one call a frame while File shows): its calls step the highlight's level (work+4d4h,
        # reset once at the menu's start by 801c6d5c) and the icons' animation (work+4cch/4d0h).
        cards=[0,0]
        def card_tick(m,a,s_,_,cards=cards):cards[0]+=1
        def card_drawn(m,a,s_,_,cards=cards):cards[1]=cards[0]
        machine.cpu.hook_add(UC_HOOK_CODE,tick,begin=0x801db0a8,end=0x801db0a8)
        machine.cpu.hook_add(UC_HOOK_CODE,drawn,begin=0x80044bd0,end=0x80044bd0)
        machine.cpu.hook_add(UC_HOOK_CODE,card_tick,begin=0x801d01d0,end=0x801d01d0)
        machine.cpu.hook_add(UC_HOOK_CODE,card_drawn,begin=0x80044bd0,end=0x80044bd0)
        machine.run(codes=script)
        frame=[list(struct.unpack('<%dI'%(len(p)//4),p)) for p in machine.frames[-1]]
        settled=machine.frames[-1]==machine.frames[-2]
        text=[line for words in frame for line in lines(words)]
        shown=texel_rects(frame)+(alphabet_rects(image) if name=='title' else [])
        rects=[dict(x=x,y=y,w=w,h=h,words=bytes(b for r in range(h) for b in machine.vram[((y+r)*1024+x)*2:((y+r)*1024+x+w)*2]).hex()) for x,y,w,h in sorted(set(shown))]
        gold=struct.unpack('<I',machine.cpu.mem_read(P(0x8006ef58),4))[0]
        # Animated screens: every recorded frame's lines (DrawOTag order), for the frame-by-frame contracts.
        start=FRAMES_FROM.get(name,0)
        every=[[line for p in f for line in lines(list(struct.unpack('<%dI'%(len(p)//4),p)))] for f in machine.frames[start:]] if name in ANIMATED else None
        screens.append(dict(name=name,script=script,frames=len(machine.frames),frame_from=start,settled=settled,list_cursor_calls=ticks[1],card_calls=cards[1],lines=text,vram=rects,frame_lines=every,
            shop_inputs=[c for c in prelude if c!=8] if prelude else [],gold=gold,request_mode=REQUEST.get(name,0),
            card={n:bytes(d).hex() for n,d in ports[0].items()},save=SAVES.get(name)))
        print('MENU_DRAW_RETAIL screen=%s frames=%d settled=%s packets=%d commands=%d vram_rects=%d'%(name,len(machine.frames),settled,len(frame),len(text),len(rects)))
    if export:
        Path(export).write_text(json.dumps(dict(disc=image,screens=screens)))
    print('MENU_DRAW_RETAIL_PASS screens=%d'%len(screens))

if __name__=='__main__':
    main()
