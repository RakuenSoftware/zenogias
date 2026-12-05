// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Field;

/// <summary>
/// The field's menu request words. A script opcode or the menu button raises a request; the field main loop serves it
/// (800789b8 -> 800799d4), which loads menu module (request &amp; 0x7f) + 5 of the menu directory, runs it to its end and
/// clears the words (8007a400..8007a414). Requests: 0x80 the menu button (80078a90) and 0 fe 55 = the main menu (module
/// 5), 1 fe 56 / fe cf = party organisation, 2 fe 57 = the load screen, 3 fe 58 = name entry, 4 fe 59 = a merchant,
/// 5 fe 5a = a Gear merchant, 6 fe da = the save prompt (module 11).
/// </summary>
public sealed class FieldMenus
{
    public const int None = 0xff, MainMenu = 0x80;
    public const int ScriptedMainMenu = 0, PartyOrganization = 1, Load = 2, NameEntry = 3, Shop = 4, GearShop = 5, SavePrompt = 6;
    /// <summary>800adb64: the request; 0xff none (field start 80070930, after the menu 8007a404).</summary>
    public int Request = None;
    /// <summary>8004f350: requests raised by scripts since the last menu ended; fe 87 waits until it is 0 (8007a414 clears it).</summary>
    public int Pending;
    /// <summary>80059171: the menu's parameter byte (fe 58 name slot, fe 59 / fe 5a merchant, fe 55 / the button the fe 99 word).</summary>
    public int Parameter;
    /// <summary>801c5874 sets the forced-disc flag while fe da's File screen saves; 801cbd50 writes disc word 1.
    /// The prompt's parameter is the zero-based disc required by 801c8694 after saving or declining.</summary>
    public int SaveDisc(int currentDisc) => Request == SavePrompt ? Parameter + 1 : currentDisc;
    /// <summary>800b236c: the fe 99 word (operand byte ^ 1), handed to the main menu as its parameter.</summary>
    public int Mode;
    /// <summary>800b234c: fe b7's override of the main menu's body variant (800798bc); 0xff none.</summary>
    public int Override = None;
    /// <summary>The save record's resume words ([8005a39c]+0x231a / +0x2320): the campaign's own (<c>XenoWorld.Resume</c>),
    /// handed to the field when it starts; a field without a campaign keeps its own.</summary>
    public SaveRecordResume Resume = new();
    /// <summary>[8005a39c]+0x2320: the entry a save resumes at (fe 56 writes it with variable 2; 98 / 12 / the save record too).</summary>
    public int ResumeEntry { get => Resume.Entry; set => Resume.Entry = value; }
    /// <summary>[8005a39c]+0x231a: the field a save resumes in (98 / 12 and the load screen write it).</summary>
    public int ResumeField { get => Resume.Field; set => Resume.Field = value; }
    /// <summary>The save record's variable words ([8005a39c]+0x1930 + n) when they are not the running bank's: after the
    /// load screen loaded a save the record is the loaded campaign while the field still runs on its bank (80079f88 reads
    /// +0x1984 = variable 0x54 of the record). Null: the record is the host's (IFieldHost.RecordVariables).</summary>
    public System.Func<int, int>? RecordVariable;
    /// <summary>800afe84: fe 86's byte; after a menu 8007a168 fades the screen in from black (0x20..0x3e, 800adb50 = 1)
    /// when it is set, else out (0x1f..0, 800adb50 = 0); the field movie end (800a8248) reads it the same way.</summary>
    public int ReturnFade;
    /// <summary>8006be2c: the party's in-Gear bytes (+0x22b1 + slot) when the menu opened (80079e4c); 800ace24 turns them
    /// into "changed" flags when it closes.</summary>
    public readonly int[] SeatsAtOpen = new int[3];

    /// <summary>The field main loop's L2 + R2 latch ($s4 of 80077e88): cleared on a frame with neither held (80078888), set
    /// when the pair calls 800798bc (800788bc), so one press asks once.</summary>
    public bool GearButtonLatched;

    /// <summary>800798bc: 1 in a field without party Gear graphics (800b2268 clear), else 1 when the material word of the controlled
    /// actor's triangle (script entity +0x14, 80080968: <see cref="FieldActor.Material"/>) has 0xc0 and 0 otherwise; fe b7's override (800b234c, unless 0xff) replaces it.</summary>
    public static int Variant(int menuOverride, bool gearGraphics, int material) =>
        menuOverride != None ? menuOverride & 0xff : !gearGraphics || (material & 0xc0) != 0 ? 1 : 0;

    /// <summary>800798bc: writes <see cref="Variant"/> into the executable's body byte 80059179 (<paramref name="bodyByte"/>,
    /// the campaign's <c>XenoWorld.GearBodyByte</c>). Called on L2 + R2 (800788b8), when a menu is served (80079e68) and on
    /// every exit of the field main loop (80078abc).</summary>
    public void StoreVariant(ref int bodyByte, bool gearGraphics, int material) => bodyByte = Variant(Override, gearGraphics, material);

    /// <summary>
    /// 80078810..80078934 of the field main loop: while the field stays (800adbd8, 800adbdc, 800adbe4 and 800adbec all -1)
    /// and nothing is busy (80078bc8), L2 and R2 held together (800afe9c bits 1 and 2) on a frame the controlled body's
    /// update owned (800adb68) run 800798bc once per press (<see cref="GearButtonLatched"/>) into the body byte 80059179
    /// (<paramref name="bodyByte"/>); with no menu request pending (800adb64 = 0xff), the controlled body neither jumping nor
    /// falling (+0 bits 0x1800) and the byte 0 (80078920) the loop calls 800ace90 (<see cref="FieldInterpreter.GearToggle"/>):
    /// returns whether it does.
    /// </summary>
    public bool GearButton(ref int bodyByte, FieldControl control, bool busy, int held, bool controlTicked, bool gearGraphics, uint bodyFlags0, int material)
    {
        if (control.ModuleExit != -1 || control.Running != -1 || control.Ready != -1 || busy || control.Exit != -1) return false;
        if ((held & 3) == 0) GearButtonLatched = false;
        if ((held & 1) == 0 || !controlTicked || (held & 2) == 0 || GearButtonLatched) return false;
        StoreVariant(ref bodyByte, gearGraphics, material); GearButtonLatched = true;              // 800788b8
        return Request == None && (bodyFlags0 & 0x1800) == 0 && bodyByte == 0;
    }

    /// <summary>The script opcodes' common tail (80093740..80093a64): the request, 8004f350 + 1.</summary>
    public void Raise(int request) { Request = request; Pending++; }

    /// <summary>800789b8: a pending request is served on a frame whose draw buffer (800adb08) is 0 while the controlled body
    /// (800b226c) neither jumps nor falls (+0 bits 0x1800).</summary>
    public bool Dispatchable(int drawBuffer, uint bodyFlags0) => Request != None && drawBuffer == 0 && (bodyFlags0 & 0x1800) == 0;

    /// <summary>80078a40: the menu button (800c3900 bit 0x10) requests the main menu (0x80, parameter = the fe 99 word's low
    /// byte) unless fe 50 disabled it (800b21d0), a request is pending, or the controlled body's update did not own the
    /// frame (800adb68).</summary>
    public bool Button(int repeat, bool disabled, bool controlTicked)
    {
        if ((repeat & 0x10) == 0 || disabled || Request != None || !controlTicked) return false;
        Request = MainMenu; Parameter = Mode & 0xff;
        return true;
    }

    /// <summary>800799d4 at entry: the button's request is dropped when fe 50 disabled the menu meanwhile (80079a14).</summary>
    public bool Serves(bool disabled) => !(Request == MainMenu && disabled);

    /// <summary>The menu module the request loads (800799d4: 800288ec((request &amp; 0x7f) + 5)).</summary>
    public static int Module(int request) => (request & 0x7f) + 5;

    /// <summary>8007a3fc..8007a414: the request and 8004f350 are cleared after the module ran.</summary>
    public void Served() { Request = None; Pending = 0; }
}
