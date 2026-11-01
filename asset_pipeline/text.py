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
