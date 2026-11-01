"""Decode the disc character set and preserve message timing as native data."""
import struct


def messages(bundle):
    count = struct.unpack_from('<I', bundle)[0] + 1
    offsets = struct.unpack_from(f'<{count}H', bundle, 4)
    result = []
    punctuation = {16:' ',17:'+',18:',',19:'-',20:'.',21:'/',58:'[',59:']',60:'=',87:'!',88:'"',89:'#',90:'%',91:'&',92:"'",93:'(',94:')',95:':',96:'?'}
    for offset in offsets:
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
            elif value == 15:
                sub = bundle[cursor]
                cursor += 1
                operand = bundle[cursor]
                cursor += 1
                if sub == 0:tokens.append(dict(type='pause', offset=len(text), ticks=operand))
                elif sub == 2:
                    automatic += operand
                    tokens.append(dict(type='auto_close', offset=len(text), ticks=operand))
                elif sub == 1:tokens.append(dict(type='style', offset=len(text), value=operand))
                elif sub == 5:
                    names = ['Fei','Citan','Elly','Bart','Billy','Rico','Emeralda','Chu-Chu','Maria']
                    text += names[operand] if operand < len(names) else '{character:' + str(operand) + '}'
                else:tokens.append(dict(type='unresolved', offset=len(text), sub=sub, value=operand))
            elif 22 <= value <= 31:text += chr(value - 22 + 48)
            elif 32 <= value <= 57:text += chr(value - 32 + 65)
            elif 61 <= value <= 86:text += chr(value - 61 + 97)
            elif value in punctuation:text += punctuation[value]
            else:tokens.append(dict(type='unresolved_character', offset=len(text), value=value))
        result.append(dict(text=text, tokens=tokens, auto_close_ticks=automatic))
    return result

class DialogueFontImporter:
    """Original 16x11 boot glyphs as a native bitmap-font atlas."""
    @staticmethod
    def export(disc, destination):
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
        (destination/'dialogue-font.json').write_text(json.dumps(document,separators=(',',':'))+'\n')
        return document
