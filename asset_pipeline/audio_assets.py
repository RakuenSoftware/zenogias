"""Install-time audio rendering using the owner's US disc sound driver.

Only the audio subsystem runs in the offline MIPS sandbox. Godot receives Ogg
streams and loop offsets; gameplay events remain native wol-engine flows.
The SPU DSP is Noah's separately licensed BSD-3-Clause component.
"""
import ctypes
import hashlib
import os
from pathlib import Path
import platform
import shutil
import struct
import subprocess
import sys
import tempfile
import wave


class AudioAssetImporter:
    EXECUTABLE_SHA256 = 'dc0b2dd786203d4cce5927c5a3fc85a18f39a3f7406078860076ebb0bbae7119'

    @classmethod
    def install(cls,disc,destination,requests):
        destination = Path(destination)
        destination.mkdir(parents=True,exist_ok=True)
        assets = {}
        converted = {}
        with tempfile.TemporaryDirectory(prefix='xeno-audio-') as temporary:
            for request in sorted(set(requests)):
                if len(request) not in (2,3):raise ValueError('Invalid audio installation request.')
                kind,identifier=request[:2]
                asset_key=request[2] if len(request)==3 else f'{kind}/{identifier}'
                if not isinstance(asset_key,str):raise ValueError('Invalid installed audio asset key.')
                if len(request)==3 and not asset_key.startswith('music/' if kind=='music' else 'sound/'):raise ValueError('Invalid installed audio asset family.')
                if not isinstance(identifier,int) or identifier<0:raise ValueError('Invalid audio identifier.')
                identity=(kind,identifier)
                if identity in converted:
                    assets[asset_key]=converted[identity]
                    continue
                original = Path(temporary)/f'{kind}-{identifier}.wav'
                with cls(disc) as converter:metadata = converter.render(kind,identifier,original)
                filename = f'{kind}-{identifier}.ogg'
                subprocess.run(['ffmpeg','-nostdin','-hide_banner','-loglevel','error','-y','-i',str(original),'-c:a','libvorbis','-q:a','6',str(destination/filename)],check=True)
                converted[identity] = dict(file=filename,sha256=hashlib.sha256((destination/filename).read_bytes()).hexdigest(),**metadata)
                assets[asset_key] = converted[identity]
        return assets

    def __init__(self, disc):
        from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_PROT_ALL, UC_HOOK_CODE, UC_HOOK_MEM_READ, UC_HOOK_MEM_WRITE
        from unicorn import mips_const as registers
        self.registers = registers
        self.disc = disc
        # Resolve the executable through ISO9660, independently of the game FAT.
        pvd = disc.read(16,2048)
        record = pvd[156:190]
        root = disc.read(struct.unpack_from('<I',record,2)[0],struct.unpack_from('<I',record,10)[0])
        offset,executable = 0,None
        while offset<len(root):
            length = root[offset]
            if not length:offset=(offset//2048+1)*2048;continue
            entry = root[offset:offset+length]
            if entry[33:33+entry[32]]==b'SLUS_006.64;1':
                executable = disc.read(struct.unpack_from('<I',entry,2)[0],struct.unpack_from('<I',entry,10)[0])
                break
            offset+=length
        if executable is None or hashlib.sha256(executable).hexdigest()!=self.EXECUTABLE_SHA256:
            raise ValueError('Audio conversion currently requires the verified US Disc1 executable.')
        source = Path(__file__).resolve().parent
        vendor = source.parent/'third_party/noah/spu'
        sources = [source/'audio_spu.cpp']+[vendor/name for name in ('spu.cpp','spureverb.cpp','spu_tables.cpp')]
        suffix = '.dll' if os.name=='nt' else '.dylib' if sys.platform=='darwin' else '.so'
        library = source/('xeno_audio'+suffix)
        if not library.is_file():
            digest = hashlib.sha256(b''.join(path.read_bytes() for path in sources+list(sorted(vendor.glob('*.h'))))+platform.platform().encode()).hexdigest()[:20]
            cache = Path(os.environ.get('XDG_CACHE_HOME',Path.home()/'.cache'))/'xeno/audio'/digest
            library = cache/('xeno_audio'+suffix)
            if not library.is_file():
                compiler = shutil.which('c++')
                if compiler is None:raise ValueError('The offline audio converter is missing. Build/package xeno_audio before installing discs.')
                cache.mkdir(parents=True,exist_ok=True)
                with tempfile.TemporaryDirectory(dir=cache) as temporary:
                    built = Path(temporary)/library.name
                    subprocess.run([compiler,'-std=c++20','-O2','-shared','-fPIC','-include','cstdint','-include','algorithm','-I',str(vendor),*[str(path) for path in sources],'-o',str(built)],check=True)
                    built.replace(library)
        self.dsp = ctypes.CDLL(str(library))
        self.dsp.xeno_audio_create.restype = ctypes.c_void_p
        self.dsp.xeno_audio_destroy.argtypes = [ctypes.c_void_p]
        self.dsp.xeno_audio_write.argtypes = [ctypes.c_void_p,ctypes.c_int,ctypes.c_int]
        self.dsp.xeno_audio_read.argtypes = [ctypes.c_void_p,ctypes.c_int]
        self.dsp.xeno_audio_samples.argtypes = [ctypes.c_void_p,ctypes.c_void_p,ctypes.c_int]
        self.dsp.xeno_audio_upload.argtypes = [ctypes.c_void_p,ctypes.c_void_p,ctypes.c_int,ctypes.c_int]
        self.handle = self.dsp.xeno_audio_create()
        self.cpu = Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN)
        self.ram = ctypes.create_string_buffer(0x200000)
        for address in (0,0x80000000,0xa0000000):self.cpu.mem_map_ptr(address,0x200000,UC_PROT_ALL,ctypes.addressof(self.ram))
        self.cpu.mem_map(0x1f800000,0x10000)
        self.cpu.mem_map(0xbfc00000,0x10000)
        address,size = struct.unpack_from('<2I',executable,24)
        self.cpu.mem_write(address,executable[2048:2048+size])
        self.cpu.reg_write(registers.UC_MIPS_REG_SP,0x801ff000)
        self.transfer_address = 0
        # Timer delivery is explicit at 240 Hz; host event and interrupt APIs do
        # not run. Driver allocation, sequencing, ADSR and modulation run intact.
        self.host_events = {0x800404d4,0x800404e4,0x800404f4,0x80040514,0x80040474,0x800405f4,0x800406c8,0x8004d600}
        for address in self.host_events|{0x8004d8d8,0x8004d878,0x8003f6b0,0xa0,0xb0,0xc0}:
            self.cpu.hook_add(UC_HOOK_CODE,self.execute_host_call,begin=address,end=address)
        self.cpu.hook_add(UC_HOOK_MEM_WRITE|UC_HOOK_MEM_READ,self.hardware,begin=0x1f801c00,end=0x1f801dff)
        self.call(0x80037b88,0)
        self.dsp.xeno_audio_write(self.handle,0x1aa//2,0xc000)

    def close(self):
        if self.handle:
            self.dsp.xeno_audio_destroy(self.handle)
            self.handle = None

    def __enter__(self):return self
    def __exit__(self,*_):self.close()

    def execute_host_call(self,cpu,address,size,user):
        r = self.registers
        result = 1
        if address==0x8004d8d8:
            self.transfer_address = cpu.reg_read(r.UC_MIPS_REG_A0)
            result = self.transfer_address
        elif address==0x8004d878:
            pointer,length = cpu.reg_read(r.UC_MIPS_REG_A0),cpu.reg_read(r.UC_MIPS_REG_A1)
            if not 0<=length<=0x80000 or not 0<=self.transfer_address<=0x80000-length:raise ValueError('Invalid sound DMA range.')
            data = bytes(cpu.mem_read(pointer,length))
            self.dsp.xeno_audio_upload(self.handle,data,length,self.transfer_address)
            # Synchronous installation DMA completes through the original queue
            # callback, retaining its ownership and queue advancement semantics.
            cpu.reg_write(r.UC_MIPS_REG_PC,0x8003bb64)
            return
        elif address==0x8003f6b0:raise ValueError(f'Original sound driver rejected conversion: {cpu.reg_read(r.UC_MIPS_REG_A0):#x}')
        elif address in (0xa0,0xb0,0xc0):
            if address!=0xb0 or cpu.reg_read(r.UC_MIPS_REG_T1) not in (0xc,0xd):raise ValueError('Unsupported offline audio host call.')
        cpu.reg_write(r.UC_MIPS_REG_V0,result)
        cpu.reg_write(r.UC_MIPS_REG_PC,cpu.reg_read(r.UC_MIPS_REG_RA))

    def hardware(self,cpu,access,address,size,value,user):
        from unicorn import UC_MEM_WRITE
        if access==UC_MEM_WRITE:
            for offset in range(0,size,2):self.dsp.xeno_audio_write(self.handle,(address-0x1f801c00+offset)//2,(value>>(offset*8))&65535)
        else:
            data = b''.join(struct.pack('<H',self.dsp.xeno_audio_read(self.handle,(address-0x1f801c00+offset)//2)) for offset in range(0,size,2))
            cpu.mem_write(address,data)

    def call(self,address,*arguments):
        r = self.registers
        for register,value in zip((r.UC_MIPS_REG_A0,r.UC_MIPS_REG_A1,r.UC_MIPS_REG_A2,r.UC_MIPS_REG_A3),arguments):self.cpu.reg_write(register,value)
        self.cpu.reg_write(r.UC_MIPS_REG_RA,0x801ff800)
        self.cpu.emu_start(address,0x801ff800,count=1000000)
        if self.cpu.reg_read(r.UC_MIPS_REG_PC)!=0x801ff800:raise ValueError('Offline audio instruction budget exceeded.')
        return self.cpu.reg_read(r.UC_MIPS_REG_V0)

    def render(self,kind,identifier,destination,maximum_seconds=300):
        if kind not in ('music','sound','gear_sound','gear_base_sound','battle_sound'):raise ValueError('Unknown audio asset family.')
        sound_id=identifier
        if kind=='sound':
            bank = self.disc.file(24)
            sequence = self.disc.file(self.disc.dirs[4]+0xa8-2)
        elif kind=='battle_sound':
            # Battle-event loader reads file4 in directory20. The disc FAT
            # directory entry addresses file2, hence the two-file offset.
            sequence=self.disc.file(self.disc.dirs[32]+2)
            bank=self.disc.file(24)
            if sequence[:4]!=b'seds' or struct.unpack_from('<H',sequence,22)[0]!=0 or bank[:4]!=b'wds ' or struct.unpack_from('<H',bank,32)[0]!=0:
                raise ValueError('Battle sound sequence does not match the resident sample bank.')
            sound_id|=struct.unpack_from('<H',sequence,20)[0]<<16
        elif kind=='gear_base_sound':
            from .rig_assets import RigAssetImporter
            model,sound_id=divmod(identifier,256)
            if model==0:control=self.disc.file(self.disc.dirs[41]+1)
            elif model in (1,2):
                # Verified opening enemy set: models 0 and 2. Its model and
                # control pointers are independent within the battle bundle.
                enemies=self.disc.file(self.disc.dirs[13]+19)
                index=0 if model==1 else 2
                offset=struct.unpack_from('<I',enemies,8+index*12)[0]
                control=enemies[offset:]
            else:raise ValueError('Unverified base Gear sound resource.')
            container=RigAssetImporter.parts(control)
            sequence=RigAssetImporter.parts(container[-1])[1]
            bank=self.disc.file(24)
            if sequence[:4]!=b'seds' or struct.unpack_from('<H',sequence,22)[0]!=0 or bank[:4]!=b'wds ' or struct.unpack_from('<H',bank,32)[0]!=0:
                raise ValueError('Base Gear sound sequence does not match the verified sample bank.')
            sound_id|=struct.unpack_from('<H',sequence,20)[0]<<16
        elif kind=='gear_sound':
            from .rig_assets import RigAssetImporter
            auxiliary,sound_id=divmod(identifier,256)
            if auxiliary not in (2,220):raise ValueError('Unverified Gear sound resource.')
            resource=RigAssetImporter.parts(self.disc.file(self.disc.dirs[42]+auxiliary-2))
            sequence=RigAssetImporter.parts(resource[1])[1]
            bank=self.disc.file(24)
            if sequence[:4]!=b'seds' or struct.unpack_from('<H',sequence,22)[0]!=0 or bank[:4]!=b'wds ' or struct.unpack_from('<H',bank,32)[0]!=0:
                raise ValueError('Gear sound sequence does not match the verified sample bank.')
            # Retail event type5 resolves the sequence ID before playing a
            # local effect number (Battle overlay 0x800ae220..0x800ae29c).
            sound_id|=struct.unpack_from('<H',sequence,20)[0]<<16
        else:
            sequence = self.disc.file(self.disc.dirs[28]+18+identifier*2)
            bank_id = struct.unpack_from('<H',sequence,22)[0]
            bank = None
            for index in range(80):
                candidate = self.disc.file(self.disc.dirs[28]+17+index*2)
                if candidate[:4]==b'wds ' and struct.unpack_from('<H',candidate,32)[0]==bank_id:
                    bank = candidate
                    break
            if bank is None:raise ValueError(f'Missing sample bank {bank_id} for music {identifier}.')
        self.cpu.mem_write(0x80100000,bank)
        self.call(0x80037fd8,0x80100000)
        self.cpu.mem_write(0x80140000,sequence)
        if kind!='music':
            self.call(0x80038428,0x80140000)
            # Render at full reference gain/center pan. The native presentation
            # command applies each field event's own volume and pan afterward.
            self.call(0x80039f18,sound_id,127,64)
            manager = struct.unpack_from('<I',self.ram,0x595d8)[0]
            tracks = 16
        else:
            manager = self.call(0x800397fc,0x80140000,127,0)
            tracks = sequence[20]
        destination = Path(destination)
        loop_start,loop_end,quiet_ticks = None,None,0
        with wave.open(str(destination),'wb') as output:
            output.setparams((2,2,44100,0,'NONE','not compressed'))
            for tick in range(maximum_seconds*240):
                self.call(0x8003c020)
                count = (tick+1)*44100//240-tick*44100//240
                samples = (ctypes.c_int16*(count*2))()
                self.dsp.xeno_audio_samples(self.handle,samples,count)
                output.writeframesraw(bytes(samples))
                loops,active = [],False
                for track in range(tracks):
                    offset = manager-0x80000000+0x94+track*0x158
                    flags = struct.unpack_from('<H',self.ram,offset)[0]
                    active |= bool(flags&1)
                    if flags&1 and struct.unpack_from('<I',self.ram,offset+24)[0]:loops.append(struct.unpack_from('<h',self.ram,offset+32)[0])
                if loops and min(loops)>=1 and loop_start is None:loop_start=(tick+1)*44100//240
                if loops and min(loops)>=2:
                    loop_end=(tick+1)*44100//240
                    break
                # Integer reverb can retain a few PCM units of DC after every
                # original sequence track ends. That numerical floor must not
                # turn finite cues into a five-minute failed conversion.
                quiet_ticks = quiet_ticks+1 if not active and max(map(abs,samples),default=0)<=4 else 0
                if quiet_ticks>=24:break
            else:raise ValueError(f'Audio {kind}/{identifier} did not finish or reach two loop boundaries.')
            frames = output.getnframes()
        return dict(loop_start=loop_start if loop_end else None,frames=frames,sample_rate=44100,source=dict(executable_sha256=self.EXECUTABLE_SHA256,sequence_sha256=hashlib.sha256(sequence).hexdigest(),bank_sha256=hashlib.sha256(bank).hexdigest()))
