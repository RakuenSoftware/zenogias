// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using Xeno.Combat;
using Xeno.Disc;

namespace Xeno.Battle;

/// <summary>
/// The battle's Gear controllers (800d3368[slot]): one per mounted combatant, its skeleton built from the one rig decoder
/// (party Gears: the battle bank of 800c3508, enemy Gears: the enemy set's Gear entry), run by the one Gear interpreter
/// every battle frame (800a9d88: 800aaa20 per controller). The Gear action player (800b9c84) starts an action's Gear
/// program through 800bee2c -> 800aa320 (+35 = 0, the target 800c3e30, 800aa934); the program's 02/03 end the action
/// (sp+158 -> 800b9258), which completes the playback.
/// </summary>
public sealed partial class BattleGears : IGearHost
{
    public readonly GearVm Vm;
    /// <summary>800d3368[20h]: the combatants' controllers (slots below 11), their clones (13h..1eh) and effect slots.</summary>
    public readonly GearController?[] Controllers = new GearController?[0x20];
    public readonly GearRigData?[] Rigs = new GearRigData?[0x20];
    /// <summary>
    /// The battle heap (80031bdc) as far as it is modelled: from the module switch the heap starts after the battle's BSS
    /// (80019bdc: 80031b10(800d39f0 + 4)) and reaches the boot's end block (801fc000). The battle start's allocations before
    /// the Gear set-ups (80070f40's buffers, the loader module 801e4000's, the event module's: retail/retail_battle_heap.py
    /// lists them) are not modelled: they are all taken from the bottom before the first set-up and none is freed before
    /// it (the temporaries come from the top), so each set-up lays its blocks out at the free tail exactly as here, while
    /// absolute addresses (the headers' next words) are not known (<see cref="KernelHeap.AddressesNominal"/>).
    /// </summary>
    public readonly KernelHeap Heap = new(0x800d39f4, 0x801fc000) { AddressesNominal = true };
    /// <summary>Each slot's set-up blocks on <see cref="Heap"/>.</summary>
    public readonly GearSetupHeap?[] SetUpBlocks = new GearSetupHeap?[0x20];
    private readonly BattleEncounter _encounter;
    private readonly BattleTerrain _terrain;
    private readonly Func<int> _random;
    private readonly byte[] _arena;
    private readonly XenoDisc _disc;
    private byte[]? _overlay;
    private byte[] Overlay => _overlay ??= XenoDisc.Unpack(_disc.DirectoryFile(GearRigSource.BattleOverlayDirectory, GearRigSource.BattleOverlayFile));
    /// <summary>The battle's one camera, whose tracks the Gear programs drive (65..6a, 0f).</summary>
    public BattleCamera Camera { get; }
    /// <summary>The draw buffer index (+c84, flipped every drawn frame) the camera's ground probe keys on (800b0b14).</summary>
    private int _buffer;
    /// <summary>The slot whose action program runs (until its 02/03 end the action), -1 = none.</summary>
    public int Acting { get; private set; } = -1;
    public bool ActionEnded { get; private set; }

    public BattleGears(BattleEncounter encounter, XenoDisc disc, int enemySet, byte[] arenaConfiguration, BattleTerrain terrain, BattleCamera camera, Xeno.Battling.BattlingArctangent arctangent, Func<int> random)
    {
        _encounter = encounter; _terrain = terrain; _random = random; _arena = arenaConfiguration; Camera = camera;
        Vm = new GearVm(this) { Arctangent = arctangent };
        Vm.ConditionValue = GearVm.Distance;
        // 800b9258: any controller's run that ended through 02 without +35 counts the action driver's +34 up (while a
        // driver exists, 800c3610), which plays the driver's next record (800ba060..800ba08c -> 800b9c78).
        Vm.ActionEnd = _ => { if (Acting >= 0) ActionEnded = true; };
        var state = encounter.State;
        _disc = disc;
        _enemySet = enemySet;
        ReadPacketBounds();
        // Retail's order (oracle retail_battle_heap.py): the enemies first (the event module, 801e65d0), then the party from
        // the highest slot down (800bb540 per boarding).
        for (int slot = 3; slot < BattleState.SlotCount; slot++)
        {
            var participant = state[slot]; if (!participant.Filled || !participant.Mounted) continue;
            SetUp(slot);
        }
        for (int slot = 2; slot >= 0; slot--)
        {
            var participant = state[slot]; if (!participant.Filled || !participant.Mounted) continue;
            SetUp(slot);
        }
    }

    private readonly int _enemySet;
    private System.Collections.Generic.Dictionary<int, int>? _enemyGears;

    /// <summary>800bb540 -> 800a979c(slot, ..., 0) -> 800a8bf0: the slot's Gear controller from its rig (a party slot: the
    /// battle bank of 800c3508 by the entity's Gear byte +a0, which 800a9540 loads; an enemy: the set's Gear entry). The
    /// battle start runs it for every mounted combatant, a boarding (800bb760) for the boarding slot.</summary>
    public GearController SetUp(int slot)
    {
        var participant = _encounter.State[slot];
        GearRigData rig;
        if (slot < 3) rig = GearRigSource.PartyGear(_disc, Overlay, participant.Character.Gear.Id);
        else
        {
            _enemyGears ??= GearRigSource.EnemyGearModels(_disc.DirectoryFile(GearRigSource.EnemyDirectory, _enemySet * 2 + 1));
            if (!_enemyGears.TryGetValue(participant.EnemyType, out int owner)) throw new GearProgramException($"Enemy type {participant.EnemyType} of set {_enemySet} is mounted but its roster entry is not a Gear.");
            rig = GearRigSource.EnemyGear(_disc, _enemySet, owner);
        }
        return SetUp(slot, rig);
    }

    private System.Collections.Generic.Dictionary<int, (int X, int Y, int ClutX, int ClutY)>? _enemyPlaces;
    /// <summary>801e6314's texture place for the enemy Gear in <paramref name="slot"/> (the roster's walk over the slots'
    /// types, 800c3eb0 + 1ch slot + 6; an empty slot's type is none).</summary>
    private (int, int, int, int) EnemyPlace(int slot)
    {
        var state = _encounter.State;
        _enemyPlaces ??= GearRigSource.EnemyTexturePlaces(_disc.DirectoryFile(GearRigSource.EnemyDirectory, _enemySet * 2 + 1), s => state[s].Filled ? state[s].EnemyType : -1);
        return _enemyPlaces.TryGetValue(slot, out var place) ? place
            : throw new GearProgramException($"Slot {slot}: enemy type {state[slot].EnemyType} of set {_enemySet} is set up as a Gear, but the battle loader 801e6314 gives it no texture place (its roster entry is no Gear entry the walk reaches).");
    }

    /// <summary>800a979c(slot, ...) -> 800a8bf0 on the Gear files 800c3b78 holds (<paramref name="rig"/>): the controller.</summary>
    private GearController SetUp(int slot, GearRigData rig)
    {
        Rigs[slot] = rig;
        var skeleton = GearSkeleton.FromRig(rig);
        // 800a8bf0's heap blocks, in its order (GearSetupHeap): what a retail read past the skeleton finds.
        SetUpBlocks[slot]?.Release(Heap);
        // 800a8f00: textures relocate (8009ec4c's fourth argument) unless the configuration's +c bit 2 (controller +4a);
        // a party Gear's places are 800bb540's, an enemy's the battle loader's (801e6314, GearRigSource.EnemyTexturePlaces).
        bool relocate = (BinaryPrimitives.ReadUInt16LittleEndian(rig.Configuration.AsSpan(0xc)) & 4) == 0;
        // The ability Gear's: 800b6324 -> 800a979c(0bh, 300h, 100h, 0, 1dbh).
        (int, int, int, int)? places = slot < 3 ? PartyPlace(slot) : slot == AbilitySlot ? (0x300, 0x100, 0, 0x1db) : EnemyPlace(slot);
        SetUpBlocks[slot] = GearSetupHeap.SetUp(Heap, rig, skeleton, $"slot {slot}", kernel: PacketKernel, relocate: relocate, places: places);
        var controller = new GearController { Skeleton = skeleton, Name = $"slot {slot}", Slot = slot };
        controller.Programs = animation => animation < 0x50 ? rig.Program(animation) : BundleProgram(controller, animation);
        // 800a8bf0 from 800bb540 -> 800a979c (setup flags 0): the configuration record, the motion scale times the
        // arena configuration's s16 +344 ([800658c8]+344, 800a90f8..800a9118).
        controller.Configure(rig.Configuration, (short)ArenaWord(0x344));
        controller.Initialize();   // 800aa898
        controller.Set8(0x34, 1);
        skeleton.Set8(0, 6, 1);   // 8009ec4c: the root's rotation order
        // The root stays where 8009ec4c left it (zero, 8009eeb8..8009eecc): animation 0 (800a9464) places it at the
        // combatant's home with 4a fdh (800ace70: x/z = 800c3eb0 +0e/+10 of the Gear's own slot).
        Controllers[slot] = controller;
        return controller;
    }

    /// <summary>A boarding's Gear (800bb540): set up (<see cref="SetUp(int)"/>) and animation 0 started (800a8bf0's 800a9464).</summary>
    public void Board(int slot) => Vm.Start(SetUp(slot), 0);

    /// <summary>The ability Gear's slot (0bh), which effect subs 46h / 47h / 51h load, set up and free.</summary>
    public const int AbilitySlot = 0xb;
    /// <summary>800c3b78: the Gear files the last 800a96b4 read (for the ability Gear's set up).</summary>
    private GearRigData? _loadedModel;

    /// <summary>Effect sub 46h (800b61f8): 800d36bc = 0 (the effect interpreter's Gear signals), 800a96b4(n) reads the
    /// ability Gear's files (<see cref="GearRigSource.AbilityGear"/> into 800c3b78), 800d2d4c = 0 (800b4484).</summary>
    public void LoadAbilityGear(int number)
    {
        (Effects ?? throw new GearProgramException("Effect sub 46h (800b61f8): the effect interpreter (800d36bc) is not connected.")).GearSignals = 0;
        _loadedModel = GearRigSource.AbilityGear(_disc, number);
        ProgramsEnded = 0;
    }

    /// <summary>Effect sub 47h (800b62c8) with its operand <paramref name="animation"/>: when it is 2 the loaded files are set
    /// up in slot 0bh (800a979c(0bh, 300h, 100h, 0, 1dbh): its texture places are the loaded rig's own here; animation 0
    /// starts, 800a8bf0) and the Gear plays 2 against the actor (800bee2c(0bh, 1 &lt;&lt; actor slot, 2)); otherwise slot 0bh plays
    /// the animation against the action's target mask 800d3634 (800bee2c -> 800aa320).</summary>
    public void StartAbilityGear(int animation, int actorSlot, int targetMask)
    {
        if (animation == 2)
        {
            var controller = SetUp(AbilitySlot, _loadedModel ?? throw new GearProgramException("Effect sub 47h (800b62c8): no ability Gear files were read (800a96b4, sub 46h)."));
            Vm.Start(controller, 0);
            Animate(AbilitySlot, 1 << actorSlot, 2);
            return;
        }
        Animate(AbilitySlot, targetMask, animation);
    }

    /// <summary>Effect sub 51h (800b626c): 800a9ff0(0bh), the ability Gear's controller is released.</summary>
    public void FreeAbilityGear() => Vm.Release(AbilitySlot);

    /// <summary>800a9458..800a9468: once set up, each combatant's Gear starts animation 0 of its own programs (800aa934).</summary>
    public void StartPrograms()
    {
        for (int slot = 0; slot < BattleState.SlotCount; slot++) if (Controllers[slot] is { } controller) Vm.Start(controller, 0);
    }

    /// <summary>Animation 50h.. of the loaded Gear effect bundle (+0c +4, word n-4eh); refused without a bundle (retail
    /// reads through a null +0c).</summary>
    private static byte[]? BundleProgram(GearController controller, int animation) =>
        controller.Bundle is GearBundle bundle ? bundle.Program(animation) ?? throw new GearProgramException($"Gear {controller.Name}: animation {animation:x} has no program in bundle file {bundle.File} (part 0 holds {bundle.Animation.Length} entries: {string.Join(",", System.Linq.Enumerable.Select(bundle.Animation, a => a.Length))}; 800aa9b8 reads entry n - 4eh of +0c +4).") : throw new GearProgramException($"Gear {controller.Name}: animation {animation:x} comes from the Gear effect bundle (+0c), none loaded.");

    /// <summary>800bee2c -> 800aa320: the slot's Gear plays <paramref name="animation"/> for its action against <paramref name="target"/>
    /// (+35 = 0, 800c3d40 = slot, 800c3e30 = target).</summary>
    public void StartAction(int slot, int animation, int target)
    {
        var controller = Controllers[slot] ?? throw new GearProgramException($"Slot {slot} has no Gear controller.");
        Acting = slot; ActionEnded = false; Target = target; ActingGear = slot;
        ReportReplacedEventAction(slot);
        controller.Set8(0x35, 0);
        Vm.Start(controller, animation, target);
    }

    /// <summary>800aa79c(actor, source) (CopyEnemy's mounted record fb, 800b9e50): the actor's controller stops drawing
    /// (+34 = 0), the source's draws (+34 = 1), and the two 800d3368 entries trade places, so the actor's slot runs the
    /// source's Gear from then on.</summary>
    public void Trade(int actor, int source)
    {
        var own = Gear(actor) ?? throw new GearProgramException($"800aa79c: slot {actor} has no Gear controller (800d3368).");
        var copied = Gear(source) ?? throw new GearProgramException($"800aa79c: the copied slot {source} has no Gear controller (800d3368).");
        own.Set8(0x34, 0); copied.Set8(0x34, 1);
        Controllers[actor] = copied; Controllers[source] = own;
        (Rigs[actor], Rigs[source]) = (Rigs[source], Rigs[actor]);   // each controller keeps its rig
        (SetUpBlocks[actor], SetUpBlocks[source]) = (SetUpBlocks[source], SetUpBlocks[actor]);   // and its heap blocks (its records' +68 / +6c)
    }

    /// <summary>800aa320(slot, mask, animation) (battle event OP38): 800c3d40 = slot, 800c3e30 = mask, +35 = 0 and the slot's
    /// Gear starts the animation (800aa934); nothing without a Gear.</summary>
    public void Animate(int slot, int mask, int animation)
    {
        ActingGear = slot & 0xffff; Target = mask & 0xffff;
        if (Gear(slot & 0xffff) is not { } controller) throw new GearProgramException($"800aa320: slot {slot} has no Gear controller (800d3368).");
        ReportReplacedEventAction(slot & 0xffff);
        controller.Set8(0x35, 0);
        Vm.Start(controller, animation, Target);
    }

    /// <summary>800aa384(slot, mask, action) (battle event 23): 800c3d40 = slot, 800c3e30 = mask, 800c3d68 = 1, the
    /// controller's action flag +35 = 1 (its 02/03 then end the action through 800ab1d8 -> 80080c6c), 80059464 = 0,
    /// 800591ac = 1, and the program starts (800aa934). <paramref name="ended"/> runs at that end (the event's Gear phase).</summary>
    public void EventAction(int slot, int mask, int action, Action ended)
    {
        ActingGear = slot & 0xffff; Target = mask & 0xffff;
        if (Gear(slot & 0xffff) is not { } controller) throw new GearProgramException($"800aa384: slot {slot} has no Gear controller (800d3368).");
        controller.Set8(0x35, 1);
        (Effects ?? throw new GearProgramException("800aa384: the effect interpreter's task count (80059464) is not connected.")).OpenTaskCount();   // 800aa3d4..800aa3e0
        _eventEnds[slot & 0xffff] = ended;
        Vm.Start(controller, action, Target);
    }
    private readonly System.Collections.Generic.Dictionary<int, Action> _eventEnds = new();
    /// <summary>
    /// DIVERGENCE FROM RETAIL (soft-lock safety). 800aa320 (battle actions through 800bee2c, event OP38) and 800aa454 (a hit
    /// reaction on a Gear target) clear the controller's action flag +35 and start another program while a battle event's
    /// Gear action (800aa384, +35 = 1) may still be running on that slot. Its 02/03 then never reach 800ab1d8 -> 80080c6c,
    /// so event state +34 stays 2 and the event's OP23 (801e74e0) waits forever. Retail soft-locks here (e.g. a command
    /// entered within the frames between an event call's return and the action's end, battle 456.14). Xeno resolves it:
    /// the replaced action's end is reported first (the 80080c6c half of 800ab1d8: +34 = 1). The 800ab1d8 count reset is
    /// not repeated, because the new owner (the action driver, 800bed4c) has opened its own count. Nothing changes when the
    /// action already ended, so every case in which retail does not hang plays as retail.
    /// </summary>
    private void ReportReplacedEventAction(int slot)
    {
        if (Gear(slot) is { } controller && controller.U8(0x35) != 0 && _eventEnds.Remove(slot, out var ended)) ended();
    }

    /// <summary>80080c6c(slot) from 800ab1d8: the slot's action record is done; an event's Gear action reports its end.</summary>
    private void ActionDone(int slot)
    {
        if (slot == Acting) ActionEnded = true;
        if (_eventEnds.Remove(slot, out var ended)) ended();
    }

    /// <summary>800aa454(slot, mask, animation) (effect a4 on a Gear target): like 800aa320 with 800c3d40 / 800c3e30 kept
    /// around it, and no start when the slot is the first target of the mask (800af400).</summary>
    public void TargetAnimation(int slot, int mask, int animation)
    {
        var saved = (ActingGear, Target);
        ActingGear = slot & 0xffff; Target = mask & 0xffff;
        if (Gear(slot & 0xffff) is not { } controller) throw new GearProgramException($"800aa454: slot {slot} has no Gear controller (800d3368).");
        ReportReplacedEventAction(slot & 0xffff);
        controller.Set8(0x35, 0);
        int first = 0; while (first < 13 && ((Target >> first) & 1) == 0) first++;
        if ((slot & 0xffff) != first) Vm.Start(controller, animation, Target);
        (ActingGear, Target) = saved;
    }

    /// <summary>800c3e30: the target of the action being started (the controllers' +10a copy it).</summary>
    public int Target { get; private set; }

    /// <summary>One battle frame: every controller (800a9d88, 800aaa20 with one update).</summary>
    public void Frame()
    {
        StepPulse();   // 800a9a50's first steps: the back colour pulse
        var view = DrawView();
        // 800a9d88: slots 0..1fh in order (a controller released or cloned during the loop is seen as the table holds it).
        for (int slot = 0; slot < Controllers.Length; slot++) if (Controllers[slot] is { } controller) Vm.Frame(controller, 1, 0);
        _buffer = 1 - _buffer;
        // 800a9dc8: the camera tracks after the controllers while 800c3df8.
        if (Camera.TracksRunning) Camera.UpdateTracks(Vm.TrackPool, 1, _buffer, this, _terrain);
        // 800a9df4..800a9e30: the attached Gears (+5c below ffh) follow their bones (800aab34).
        for (int slot = 0; slot < Controllers.Length; slot++) if (Controllers[slot] is { } attached && attached.U8(0x5c) < 0xff) Vm.Attach(attached);
        // 800a9e70: the Gears' packets into the frame's buffer half.
        DrawGears(view, _buffer);
        Publish();
    }

    /// <summary>The combatants' places are their Gears' roots (engine units).</summary>
    public void Publish()
    {
        var state = _encounter.State;
        for (int slot = 0; slot < BattleState.SlotCount; slot++)
        {
            var s = Controllers[slot]?.Skeleton; if (s == null) continue;
            state[slot].Position = new System.Numerics.Vector3(s.S32(0, GearSkeleton.Translation) / 64f, -s.S32(0, GearSkeleton.Translation + 4) / 64f, s.S32(0, GearSkeleton.Translation + 8) / 64f);
        }
    }

    public (int Triangle, int Height) Ground(int x, int y, int z, int hint) => _terrain.Ground(x, y, z, hint);
    public int FollowGround(GearController controller, int x, int y, int z)
    {
        var (triangle, height) = _terrain.Ground(x, y, z, controller.S16(0x1e));
        controller.Set16(0x1e, triangle);
        return height;
    }
    public int LandingGround(GearController controller, int x, int z)
    {
        var (triangle, height) = _terrain.Ground(x, 0, z, controller.S16(0x1e));
        controller.Set16(0x1e, triangle);
        return height;
    }
    public int Random() => _random() & 0x7fff;
    /// <summary>u16 at the arena configuration (800658c8) + offset.</summary>
    public int ArenaWord(int offset) => (uint)offset + 2 <= (uint)_arena.Length ? _arena[offset] | _arena[offset + 1] << 8 : throw new GearProgramException($"Arena configuration word +{offset:x} is outside its {_arena.Length} bytes.");
}
