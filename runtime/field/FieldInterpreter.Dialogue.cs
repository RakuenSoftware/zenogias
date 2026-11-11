namespace Xeno.Field;

/// <summary>Dialogue window family (field overlay; dialogue entry 8009c5a8). One handler per opcode.</summary>
public sealed partial class FieldInterpreter
{
    private void RegisterDialogue()
    {
        // cf x y w h (8009ce48): the window style from byte operands: x*2 (+0x88), y (+0x8a), width*3 (+0x82), height (+0x83).
        Register(0xcf, vm =>
        {
            var entity = vm.Entity;
            entity.WindowX = (short)(vm.U8(1) * 2); entity.WindowY = (short)vm.U8(2);
            entity.WindowWidth = (byte)(vm.U8(3) * 3); entity.WindowHeight = (byte)vm.U8(4);
            vm.Advance(5);
        });
        // d0 x y w h flags (8009cee0): the same from five 800acdec operands, with the flags word (+0x84).
        Register(0xd0, vm =>
        {
            var entity = vm.Entity;
            entity.WindowX = (short)vm.ImmediateOrVariable(1); entity.WindowY = (short)vm.ImmediateOrVariable(3);
            entity.WindowWidth = (byte)(vm.ImmediateOrVariable(5) * 3); entity.WindowHeight = (byte)vm.ImmediateOrVariable(7);
            entity.WindowFlags = (uint)vm.ImmediateOrVariable(9);
            vm.Advance(11);
        });
        // f4 n (8009be9c): n != 0 clears the window style; n == 0 closes the actor's open window (8009cd18, state = 0).
        // Either way the instruction ends the actor's frame (800b00c0 = 1).
        Register(0xf4, vm =>
        {
            var entity = vm.Entity;
            if (vm.U8(1) != 0) { entity.WindowWidth = 0; entity.WindowX = 0; entity.WindowY = 0; entity.WindowHeight = 0; entity.WindowFlags = 0; }
            else if (vm.Host.DialogueWindows.Find(vm.Actor) is var window and >= 0) vm.CloseWindow(window);
            vm.Advance(2);
            vm.Yielded = true;
        });
        // 9c (8009bb0c): wait for the actor's dialogue window. With no window: budget + 8, variable 0x14 = the choice (+0x81),
        // next instruction. With one: yield until the window actor's script entity has +4 bit 0x200; then, unless bit 0 of
        // the style flags (+0x84 high half, or its low half when the high one is 0) keeps the window, end the slot when its
        // priority is not 7 (800a1b70), start closing the window and yield.
        Register(0x9c, vm =>
        {
            int window = vm.Host.DialogueWindows.Find(vm.Actor);
            if (window < 0) { vm.Budget += 8; vm.Set(0x14, vm.Entity.DialogueChoice); vm.Advance(1); return; }
            int actor = vm.Host.DialogueWindows[window].Actor;
            if ((uint)actor >= (uint)vm.Entities.Length) throw vm.Error($"9c: dialogue window actor {actor} has no script entity");
            vm.Yielded = true;
            if ((vm.Entities[actor].Flags4 & 0x200) == 0) return;
            uint flags = vm.Entity.WindowFlags, kept = (flags >> 16) != 0 ? flags >> 16 : flags & 0xffff;
            if ((kept & 1) != 0) return;
            if (vm.Entity.Current.Priority != 7) vm.EndSlot(); // 800a1b70, the 00 handler
            vm.CloseWindow(window);
            vm.Yielded = true;
        });
        // a9 lines (8009bc98): with a window (8009cd18) the budget gains 8; once its text stopped at the end (80033cd0 == 1)
        // or a timed close runs (+0x84 and +0x6c set) the choice starts: +0x364 = 0, the actor's +0x81 = 0xff, first line
        // = high nibble, count = low nibble - first + 1, cursor 0, the lines take colour (0xef, 0x1e, 0xf0) (80034800); then
        // PC + 2. Until then the instruction waits. Without a window: PC + 2. Either way the actor's frame ends.
        Register(0xa9, vm =>
        {
            int index = vm.Host.DialogueWindows.Find(vm.Actor);
            if (index >= 0)
            {
                vm.Budget += 8;
                var window = vm.Host.DialogueWindows[index]; var text = window.Text;
                if (text.Stopped != 1 && (text.Timer == 0 || text.EndPending == 0)) { vm.Yielded = true; return; }
                window.Choice = 0; vm.Entity.DialogueChoice = 0xff;
                int lines = vm.U8(1);
                window.ChoiceFirst = (short)(lines >> 4); window.ChoiceCursor = 0; window.ChoiceCount = (short)((lines & 0xf) - (lines >> 4) + 1);
                text.Colour(0xef, 0x1e, 0xf0);
            }
            vm.Advance(2);
            vm.Yielded = true;
        });
        // fe0d portrait (8008cf9c): operand +2 (800acdec) through 8008cf3c: 0xfd/0xfe/0xff = the character of party slot
        // 0/1/2 (80062590..98), 0xfc = 0xff (none), else itself; stored as entity +0x80.
        Register(0x10d, vm =>
        {
            int value = vm.ImmediateOrVariable(2);
            int portrait = value switch { 0xff => vm.Host.PartyCharacter(2), 0xfe => vm.Host.PartyCharacter(1), 0xfd => vm.Host.PartyCharacter(0), 0xfc => 0xff, _ => value };
            vm.Entity.DialoguePortrait = (byte)portrait;
            vm.Advance(4);
        });
        // d6 mode (800925a0): transition mode (800b217c); modes 0, 1, 2 set its length to 8, 6, 4 frames (800b21d6).
        Register(0xd6, vm =>
        {
            int mode = vm.ImmediateOrVariable(1);
            vm.Host.DialogueTransition(mode, mode switch { 0 => 8, 1 => 6, 2 => 4, _ => -1 });
            vm.Advance(3);
        });
        // d2 message flags (8009c0b4): open a window for the running actor (8009c5a8 mode 0). f5 (8009c12c): mode 3.
        Register(0xd2, vm => vm.OpenDialogue(vm.Actor, 0));
        Register(0xf5, vm => vm.OpenDialogue(vm.Actor, 3));
        // d3 (8009c0dc) and 03 (8009c104): modes 1 and 2, the unstyled window (72 cells by 4 lines at the top or bottom).
        Register(0xd3, vm => vm.OpenDialogue(vm.Actor, 1));
        Register(0x03, vm => vm.OpenDialogue(vm.Actor, 2));
        // d4 actor message flags (8009c01c): an absent actor (0xff after 8009cdb4) skips six bytes, the d4 and the 9c after
        // it; otherwise PC + 1 and 8009c5a8(actor, 0), and PC - 1 again when it did not open.
        Register(0xd4, vm => vm.OpenAnchored());
        // fc actor message flags (8009bf8c): as d4, first copying the anchor's portrait (+0x80) to the running actor.
        Register(0xfc, vm =>
        {
            int anchor = vm.ActorOperand(1);
            if (anchor != 0xff)
            {
                if ((uint)anchor >= (uint)vm.Entities.Length) throw vm.Error($"fc: anchor actor {anchor} has no script entity");
                vm.Entity.DialoguePortrait = vm.Entities[anchor].DialoguePortrait;
            }
            vm.OpenAnchored();
        });
    }

    /// <summary>State word +0x3fc = 0 (f4 8009bf14, 9c 8009bc78, 8009c5a8): the windows' frame (800805f4) frees the record.</summary>
    private void CloseWindow(int index) => Host.DialogueWindows[index].State = 0;

    private void OpenAnchored()
    {
        int anchor = ActorOperand(1);
        if (anchor == 0xff) { Advance(6); return; }
        Advance(1);
        if (OpenDialogue(anchor, 0) < 0) Advance(-1);
    }

    /// <summary>
    /// 8009c5a8(anchor, mode): opens a dialogue window for the running actor, placed by the anchor. Returns 0 when it opened
    /// (entity +0x104 |= 0x8000, PC + 4), -1 when it yields to retry (gates, a portrait still loading, the actor's previous
    /// window still up, no free window).
    /// </summary>
    private int OpenDialogue(int anchor, int mode)
    {
        var windows = Host.DialogueWindows; var entity = Entity;
        Budget += 0x20;
        if (Host.DialogueSuppressed || DialoguesOpened != 0 || Host.Movie.Request == 0 && Host.DiscBusy
            || entity.DialoguePortrait != 0xff && windows.Portraits.Request(entity.DialoguePortrait, ref entity.Flags12C, windows, Host.PortraitFiles, Host.UploadPortrait) < 0)
        { Yielded = true; return -1; }
        DialoguesOpened++;
        int previous = windows.Find(Actor);
        if (previous >= 0) { Yielded = true; CloseWindow(previous); return -1; }
        Budget += 8;
        int message = U16(1);
        int slot;
        if (!windows.AnyFree())
        {
            slot = windows.Oldest();
            if (slot != 0xffff) { CloseWindow(slot); Yielded = true; return -1; }
            throw Error("8009c5a8: no free dialogue window and none in use (80080760 returned 0xffff)");
        }
        slot = windows.Allocate();
        int active = 0, activeFlags = 0;
        foreach (var window in windows.Windows) if (window.Closing == 0) { active++; activeFlags |= window.Flags; }
        var (width, height) = Xeno.Disc.XenoText.WindowCells(Host.DialogueBlock, message);
        bool styled = mode is 0 or 3;
        if (styled) { if (entity.WindowWidth != 0) width = entity.WindowWidth; if (entity.WindowHeight != 0) height = entity.WindowHeight; }
        uint flagsWord = entity.WindowFlags, low = flagsWord & 0xffff; entity.WindowFlags = low;
        int flags = (int)low, operand = U8(3);
        if (operand != 0) { flags = (int)(flagsWord & 0xff00) | operand; entity.WindowFlags = low | (uint)flags << 16; }
        int placement = (flags >> 4) & 3, x = 0, y = 0x10;
        bool portrait = entity.DialoguePortrait != 0xff && (flags & 2) == 0;
        bool lower;
        switch (placement)
        {
            case 1: lower = false; break;
            case 2: lower = true; break;
            case 0:
            {
                int camera = (7 - (((short)Host.Camera.ViewHeading - 0x100) >> 9)) & 7;
                bool near = ((((int)(entity.Flags12C >> 9) & 7) - camera) & 7) < 5;
                lower = near ? (activeFlags & 0x80) == 0 : (activeFlags & 0x80) != 0 || active != 0;
                break;
            }
            default: throw Error($"8009c5a8: placement 3 (style flags 0x{flags:x}) positions the window from an unset screen point");
        }
        windows[slot].Flags = (ushort)(lower ? 0x81 : 1);
        if (styled)
        {
            var (sx, sy) = Host.ActorScreenPoint(anchor, -0x40);
            x = sx;
            if (mode == 0) y = lower ? sy + 0x30 : sy - height * 14 - 0x24;
            else { x = 0xa0; y = lower ? 0x94 : 0x14; }
            if (portrait) { width = System.Math.Max(width, 0x18) + 0x11; height = 4; y = lower ? 0x94 : 0x10; }
        }
        else { width = 0x48; height = 4; x = 0xa0; y = lower ? 0x94 : 0x10; }
        x = x - 8 - width * 2;
        if (x < 0xc) x = 0xc;
        if (x + 0x10 + width * 4 >= 0x135) x = 0x124 - width * 4;
        if (y < 0x10) y = 0x10;
        if (y + 8 + height * 14 >= 0xd5) y = 0xcc - height * 14;
        if (styled)
        {
            if (entity.WindowX != 0) x = entity.WindowX;
            if (entity.WindowY != 0) y = entity.WindowY;
            if (entity.WindowWidth != 0) width = entity.WindowWidth;
            if (entity.WindowHeight != 0) height = entity.WindowHeight;
            if (portrait) height = 4;
        }
        if ((flags & 0x40) != 0) windows[slot].Flags |= 0x40;
        int facing;
        if ((flags & 0xc) == 0)
        {
            int camera = (7 - (((short)Host.Camera.ViewHeading - 0x100) >> 9)) & 7;
            if ((uint)anchor >= (uint)Entities.Length) throw Error($"8009c5a8: anchor actor {anchor} has no script entity");
            int direction = (short)Host.Actor(anchor).Direction106 >> 9; // anchor +0x106 (8009cbe0)
            facing = ((direction - camera + 1) & 7) < 4 ? 0 : 0x400;
        }
        else facing = (flags & 4) != 0 ? 0x400 : 0;
        Host.OpenDialogueWindow(new FieldDialogueRequest((short)x, (short)y, message, slot, width, height, Actor, anchor, mode, facing, flags));
        windows.OpenMask |= (ushort)(1 << slot); // 8009ccf8
        Host.Actor(Actor).Direction |= 0x8000; // +0x104 bit 15: stand still (8009cc80)
        Host.ActorChanged(Actor, ActorChange.Direction);
        Advance(4);
        return 0;
    }
}
