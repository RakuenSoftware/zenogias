# SPDX-License-Identifier: AGPL-3.0-only
"""Decode the disc character set and preserve message timing as native data."""
import struct


# Dialogue number controls 0F 09/0A/0C (jump table 80018a7c) -> 80033cf0(value, mode, signed).
# 80033cf0 writes ten digits as glyph indices mode*16+digit, drops leading zeros (keeping the last
# digit) and, when signed, prefixes index mode*16+0B (non-negative) or mode*16+0A (negative, magnitude
# printed); unsigned formatting divides the word as unsigned. 80033abc maps each index through the
# two-byte table system member 27 ([80059360]+6c); mode 1 is the ordinary digits 16-1F, '-' 13 and '+' 11,
# mode 0 the symbol glyphs 61-6A, 7E and 7D. tests/validate_dialogue_numbers.py runs both routines.
NUMBER_CONTROLS={9:(0,False),10:(1,False),12:(1,True)}
def _glyph(code):
    return {16:' ',17:'+',18:',',19:'-',20:'.',21:'/'}.get(code) or (chr(code-22+48) if 22<=code<=31 else chr(0xe000+code))
NUMBER_GLYPHS={0:(''.join(_glyph(0x61+d) for d in range(10)),_glyph(0x7e),_glyph(0x7d)),1:(''.join(_glyph(0x16+d) for d in range(10)),_glyph(0x13),_glyph(0x11))}

def format_number(token, value):
    """80033cf0 for one installed number token and the register word."""
    value &= 0xffffffff
    if 'minus' in token:
        negative = value >= 0x80000000
        magnitude = (-value) & 0xffffffff if negative else value
        return (token['minus'] if negative else token['plus'])+''.join(token['digits'][int(c)] for c in str(magnitude))
    return ''.join(token['digits'][int(c)] for c in str(value))

def messages(bundle, overflow=None):
    if len(bundle)>=4 and struct.unpack_from('<I',bundle)[0]==0xffff:
        if overflow is not None:raise ValueError(f'Dialogue {overflow} reads an empty message block.')
        return []
    count = struct.unpack_from('<I', bundle)[0] + 1
    offsets = struct.unpack_from(f'<{count}H', bundle, 4)
    result = []
    if overflow is not None:
        # Retail 80033728 returns block + u16[block+4+index*2] and 8003373c /
        # 80033760 read the size pair at block + 4+count*2+index*2; none of them
        # compares the index with the count. An index past the table therefore
        # reads its offset out of the size pairs (or the text) and its size out
        # of the text. That is defined only while every byte read stays inside
        # the block: past it retail prints whatever the heap holds.
        if overflow < count:raise ValueError('The message index is inside its table.')
        metadata = 4+count*2+overflow*2
        if 4+overflow*2+2 > len(bundle) or metadata+2 > len(bundle):raise ValueError(f'Dialogue {overflow} reads its offset outside the message block.')
        start = struct.unpack_from('<H', bundle, 4+overflow*2)[0]
        if bundle.find(b'\0', start) < 0:raise ValueError(f'Dialogue {overflow} reads its text outside the message block.')
        offsets = (start,)
    punctuation = {16:' ',17:'+',18:',',19:'-',20:'.',21:'/',58:'[',59:']',60:'=',87:'!',88:'"',89:'#',90:'%',91:'&',92:"'",93:'(',94:')',95:':',96:'?'}
    for index, offset in enumerate(offsets):
        cursor, text, tokens, automatic = offset, '', [], 0
        while cursor < len(bundle):
            value = bundle[cursor]
            cursor += 1
            if value == 0:
                break
            if value == 1:text += '\n'
            elif value == 2:
                text += '\n\n'
                tokens.append(dict(type='page', offset=len(text)))
            elif value == 3:tokens.append(dict(type='confirm_pause',offset=len(text)))
            elif value == 15:
                sub = bundle[cursor]
                cursor += 1
                operand = bundle[cursor]
                cursor += 1
                if sub == 4:
                    cursor -= 1  # Retail 80034188: parameter is source word 1C, not the next byte.
                    tokens.append(dict(type='item_name',offset=len(text)))
                elif sub == 0:tokens.append(dict(type='pause', offset=len(text), ticks=operand//2))
                elif sub == 2:
                    duration = (operand+2)//2
                    automatic += duration
                    tokens.append(dict(type='auto_close', offset=len(text), ticks=duration))
                elif sub == 13:
                    if bundle[cursor:cursor+2] != bytes((15,2)) or cursor+3 >= len(bundle) or bundle[cursor+3] != 0:
                        raise ValueError('Nonterminal confirmable dialogue delay is not verified.')
                    # Retail 800343E0 sets a confirmable delay and auto-close.
                    # The render routine decrements once in the token frame,
                    # twice in subsequent waiting frames, then closes on the
                    # next update. Confirm skips to the following close token.
                    tokens.append(dict(type='confirm_window',offset=len(text),ticks=(operand+2)//2,confirmed_ticks=(bundle[cursor+2]+2)//2+1,timeout_choice=255))
                elif sub == 1:tokens.append(dict(type='rate', offset=len(text), value=operand))
                elif sub == 14:tokens.append(dict(type='character_delay', offset=len(text), value=operand))
                elif sub in NUMBER_CONTROLS:
                    # 80034360/80034370/8003439c: format window word +70+4n, which 8007f8dc
                    # filled from script variable 16+2n when the window opened (registers 0-3).
                    if operand > 3:raise ValueError(f'Dialogue number register {operand} is outside the source variables.')
                    mode,signed = NUMBER_CONTROLS[sub]
                    tokens.append(dict(type='number', offset=len(text), register=operand, digits=NUMBER_GLYPHS[mode][0], **(dict(minus=NUMBER_GLYPHS[mode][1],plus=NUMBER_GLYPHS[mode][2]) if signed else {})))
                elif sub == 5:
                    names = ['Fei','Citan','Elly','Bart','Billy','Rico','Emeralda','Chu-Chu','Maria']
                    text += names[operand] if operand < len(names) else '{character:' + str(operand) + '}'
                else:tokens.append(dict(type='unresolved', offset=len(text), sub=sub, value=operand))
            elif 22 <= value <= 31:text += chr(value - 22 + 48)
            elif 32 <= value <= 57:text += chr(value - 32 + 65)
            elif 61 <= value <= 86:text += chr(value - 61 + 97)
            elif value in punctuation:text += punctuation[value]
            elif 16<=value<254:text += chr(0xe000+value)
            else:tokens.append(dict(type='unresolved_character', offset=len(text), value=value))
        metadata = 4+count*2+index*2
        if overflow is not None:
            metadata = 4+count*2+overflow*2
            if any(token['type'].startswith('unresolved') for token in tokens):raise ValueError(f'Dialogue {overflow} reads bytes that are not message text.')
            return dict(text=text, tokens=tokens, auto_close_ticks=automatic, dimensions=dict(width=bundle[metadata],height=bundle[metadata+1]))
        dimensions = dict(width=bundle[metadata],height=bundle[metadata+1]) if metadata+2<=min(offsets) else {}
        result.append(dict(text=text, tokens=tokens, auto_close_ticks=automatic,dimensions=dimensions))
    return result

class DialogueFontImporter:
    """Original 16x11 boot glyphs as a native bitmap-font atlas."""
    @staticmethod
    def export(disc, destination, *, labels=None):
        import hashlib
        import json
        from pathlib import Path
        from PIL import Image
        from .xenogears_disc import unpack
        raw = unpack(disc.file(disc.dirs[1] + 6 - 2))
        highest, offset, lead, wide_offset, narrow, trail, base = struct.unpack_from('<7H',raw)
        if offset != 14 or base != 16 or len(raw) < offset+(highest-base+1)*22:
            raise ValueError('Unrecognized original dialogue font.')
        atlas = Image.new('RGBA',(256,((highest-base)//16+1)*12))
        mapping = {16:' ',17:'+',18:',',19:'-',20:'.',21:'/',58:'[',59:']',60:'=',87:'!',88:'"',89:'#',90:'%',91:'&',92:"'",93:'(',94:')',95:':',96:'?'}
        mapping.update({i:chr(i-22+48) for i in range(22,32)})
        mapping.update({i:chr(i-32+65) for i in range(32,58)})
        mapping.update({i:chr(i-61+97) for i in range(61,87)})
        glyphs = {}
        for code in range(base,highest+1):
            index = code-base
            x,y = (index%16)*16,(index//16)*12
            for row in range(11):
                bits = struct.unpack_from('<H',raw,offset+index*22+row*2)[0]
                for column in range(16):
                    bit = 7-column if column<8 else 23-column
                    if bits & (1<<bit):atlas.putpixel((x+column,y+row),(255,255,255,255))
            character = mapping.get(code,chr(0xe000+code))
            glyphs[str(ord(character))] = dict(rect=[x,y,16,11],advance=8 if index<narrow else 12)
        destination = Path(destination)
        destination.mkdir(parents=True,exist_ok=True)
        atlas.save(destination/'dialogue-font.png')
        document = dict(schema=1,size=11,ascent=11,descent=1,glyphs=glyphs,texture='graphics/dialogue.font',source_sha256=hashlib.sha256(raw).hexdigest())
        if labels is not None:
            # renderString's one-line buffer is 57 four-pixel cells. The
            # original rasterizer ORs a one-pixel outline around each ink bit;
            # index1/3 are the light font color, index2 is the blue outline.
            # Keep the padded 13-row texture and source advances, including
            # clearing the next scanline before compositing each glyph.
            document['labels'] = {}
            colors = ((0,0,0,0),(238,238,238,255),(49,33,132,255),(238,238,238,255))
            fallback = None
            for identifier, encoded in labels.items():
                pixels = [[0]*240 for _ in range(13)]; cursor = 0
                position = 0
                while position < len(encoded):
                    code = encoded[position]; position += 1
                    if not base <= code <= highest:raise ValueError('Untranslated control or extended character in battle label.')
                    advance = 8 if code-base < narrow else 12
                    glyph_offset = offset+(code-base)*22
                    bitmap = None
                    # Retail 80034FFC selects a 256-glyph page for a prefix;
                    # FFFF instead uses the boot executable's fallback bitmap.
                    if lead and code >= lead:
                        if position == len(encoded):raise ValueError('Truncated extended character in battle label.')
                        second = encoded[position]; position += 1
                        glyph_offset = offset+wide_offset+(code-lead)*256*22+second*22
                        advance = 8 if code == lead and second < trail else 12
                        if code == second == 255:
                            if fallback is None:
                                executable = disc.executable(); load = struct.unpack_from('<I',executable,24)[0]; start = 2048+0x800501d0-load
                                if start < 2048 or start+22 > len(executable):raise ValueError('Missing original fallback font glyph.')
                                fallback = executable[start:start+22]
                            bitmap = fallback
                    if bitmap is None:
                        if glyph_offset < offset or glyph_offset+22 > len(raw):raise ValueError('Extended character exceeds original font.')
                        bitmap = raw[glyph_offset:glyph_offset+22]
                    if cursor+advance > 228:break
                    for y in (0,1):
                        for x in range(12):pixels[y][cursor+x] = 0
                    for row in range(11):
                        for x in range(12):pixels[row+2][cursor+x] = 0
                        bits = struct.unpack_from('<H',bitmap,row*2)[0]
                        for column in range(12):
                            if not bits & (1 << (7-column if column<8 else 23-column)):continue
                            # The packed source expands one font bit into a
                            # 3x3 outline, with the central pixel as ink.
                            for dy in range(3):
                                for dx in range(3):
                                    x = cursor+column+dx
                                    if x < cursor+12:pixels[row+dy][x] |= 1 if dx==dy==1 else 2
                    cursor += advance
                if cursor == 0:continue
                image = Image.new('RGBA',(cursor,13))
                image.putdata([colors[pixels[y][x]] for y in range(13) for x in range(cursor)])
                filename = 'dialogue-label-'+str(identifier)+'.png'; image.save(destination/filename)
                document['labels'][str(identifier)] = dict(file=filename,width=cursor,height=13)
            if fallback is not None:document['fallback_font_sha256']=hashlib.sha256(fallback).hexdigest()
        (destination/'dialogue-font.json').write_text(json.dumps(document,separators=(',',':'))+'\n')
        return document


class DialoguePortraitImporter:
    """Disc TIM portraits; character/file mapping follows Noah (MIT)."""
    mapping = ((0, 0), (6, 6), (17, 17), (19, 20), (21, 21), (23, 23), (24, 24), (28, 28), (27, 27), (17, 17), (25, 25), (34, 34), (35, 35), (36, 36), (37, 37), (79, 79), (82, 82), (83, 83), (26, 26), (52, 52), (81, 81), (77, 77), (78, 78), (33, 33), (41, 41), (29, 29), (43, 43), (50, 51), (42, 42), (53, 53), (56, 56), (38, 38), (1, 1), (2, 2), (3, 3), (4, 4), (5, 5), (7, 7), (8, 8), (9, 9), (10, 10), (11, 11), (12, 12), (13, 13), (14, 14), (15, 15), (16, 16), (18, 18), (30, 30), (31, 31), (32, 32), (39, 39), (40, 40), (44, 44), (45, 45), (46, 46), (47, 47), (48, 48), (49, 49), (54, 54), (22, 22), (57, 57), (58, 58), (59, 59), (60, 60), (61, 61), (62, 62), (63, 63), (64, 64), (65, 65), (66, 66), (67, 67), (68, 68), (69, 69), (70, 70), (71, 71), (72, 72), (73, 73), (74, 74), (75, 75), (76, 76), (80, 80), (55, 55), (84, 84), (85, 85), (86, 86), (87, 87), (88, 88), (89, 89), (90, 90))

    @classmethod
    def install(cls, disc, destination):
        import hashlib
        from pathlib import Path
        from PIL import Image
        destination = Path(destination)
        assets = {}
        for index in sorted({number for pair in cls.mapping for number in pair}):
            blob = disc.file(disc.dirs[4]+0x46+index-2)
            magic, flags = struct.unpack_from('<2I',blob)
            if magic!=16 or flags!=9:raise ValueError('Unrecognized 8-bit dialogue portrait TIM.')
            size,_,_,colors,rows = struct.unpack_from('<I4H',blob,8)
            palette = struct.unpack_from(f'<{colors*rows}H',blob,20)
            offset=8+size
            size,_,_,width,height=struct.unpack_from('<I4H',blob,offset)
            if size!=12+width*height*2 or width*2!=64 or height!=64:raise ValueError('Unexpected dialogue portrait dimensions.')
            pixels=[]
            for value in blob[offset+12:offset+size]:
                color=palette[value]
                pixels.append(tuple(((color>>shift)&31)*255//31 for shift in (0,5,10))+(0 if color==0 else 255,))
            image=Image.new('RGBA',(64,64)); image.putdata(pixels)
            name=f'portrait-{index}.png'; image.save(destination/name)
            assets[f'graphics/portrait.{index}']=dict(file=name,sha256=hashlib.sha256((destination/name).read_bytes()).hexdigest())
        for character,pair in enumerate(cls.mapping):
            for side,index in zip(('left','right'),pair):assets[f'graphics/dialogue.portrait.{character}.{side}']=assets[f'graphics/portrait.{index}'].copy()
        return assets
