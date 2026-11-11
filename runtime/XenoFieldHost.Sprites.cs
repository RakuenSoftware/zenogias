using System;
using System.Collections.Generic;
using Godot;
using Xeno.Battle;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno;

/// <summary>
/// The field's sprite objects (field entity +4) run their animation programs on the one sprite interpreter
/// (<see cref="BattleEffectVm"/> with the kernel step 800248d4: 800591ad is clear outside a battle, frame skip 1 from
/// 80071fcc). Each task is a view over the actor's <see cref="FieldActor.Model"/> record, so the speed +0x18, the heading,
/// rate and velocity the walk (80081f80) reads are the words the program writes. The drawing shows the frame (+0x34) and
/// mirror (+0x3c bit 3) the program chose.
/// </summary>
public sealed partial class XenoFieldHost
{
    private BattleEffectVm? _spriteVm;
    /// <summary>The one sprite interpreter as the field runs it.</summary>
    public BattleEffectVm SpriteVm => _spriteVm ??= new BattleEffectVm(new SpriteObjects(this))
    {
        OverlayStep = false, FrameSkip = 1, Arctangent = Arctangent,
        UploadVram = (x, y, w, h, words) => (Vram ?? throw new InvalidOperationException("Field sprite program fc uploads to VRAM, and the field has no VRAM owner.")).Words.Write(x, y, w, h, words),
    };
    private readonly Dictionary<int, BattleEffectTask> _spriteTasks = new();
    private readonly Dictionary<BattleEffectTask, int> _spriteActors = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<int> _spritesDrew = new();
    private readonly Dictionary<int, string> _shownFrames = new();

    /// <summary>The sprite task of an actor's drawn object, or null (no setup yet, or a model object).</summary>
    public BattleEffectTask? SpriteTask(int actor) => _spriteTasks.GetValueOrDefault(actor);

    /// <summary>
    /// 80076ac0 after the bank is chosen: a new sprite (8002435c over the actor's object record: 80023804 initialisation,
    /// scale 0x1000 (80022000), +3c mode 1, +40 bits 13..16 clear, outside a battle the travel bit +a8 bit 0 with the
    /// record's +18 = 0, +6c itself, the set +48 with its picture origin, alias table +60, animation 0), then the field's
    /// setup: +40 bits 8..12 = 3 (80021c00), scale +2c 0xc00, speed scale +82 0x2000, the script entity's position, no
    /// velocity, gravity 0x10000, ground +84, +40 bit 18 when 800b218e is set, animation 0 (800245d8), heading 0 (80021fe0),
    /// the travel record's +14 = the actor, the cycle callback 80076a74; unless the setup's mode defers it, one tick at once
    /// (80023210), after which a travel word +0c of 0xff makes the object model-like (+4 |= 0x1000000, +0xea = 0xff).
    /// </summary>
    private void SetUpSprite(int actor, in FieldSpriteSetup setup, SpriteBank bank, FieldSpritePlacement placement)
    {
        var state = Actor(actor);
        Array.Clear(state.Model);
        var task = new BattleEffectTask(state.Model) { Name = $"field actor {actor}", Primary = bank, Alternate = bank, Code = bank.Data };
        task.Initialize();
        task.Animations = animation => animation >= 0 ? (bank.Data, bank.AnimationHeader(animation)) : throw new BattleEffectException($"Field actor {actor}: sprite animation {animation} names the alternate set (+4c), which 80076ac0 does not give.");
        task.AliasTable = bank.AnimationTable + ((bank.U16(bank.AnimationTable) & 0x3f) + 1) * 2;
        task.SetOrigin = placement.Origin;
        task.Set16(0x2c, 0x1000); task.SetObject16(6, 0x1000); task.SetObject16(8, 0x1000); task.SetObject16(0xa, 0x1000);   // 80022000
        task.Set32(0x3c, (task.U32(0x3c) & ~3u) | 1u);
        task.Set32(0x40, task.U32(0x40) & 0xfffe1fffu);
        task.Travel = new byte[BattleEffectTask.TravelSize]; task.VmWord |= 1u;                         // 8002440c: outside a battle
        _spriteTasks[actor] = task; _spriteActors[task] = actor;
        SpriteVm.StartAnimation(task, 0);                                                               // 800244ec
        task.Set32(0x40, (task.U32(0x40) & ~0x1f00u) | 3u << 8);                                        // 80021c00(task, 3)
        task.Set16(0x2c, 0xc00); task.Set16(0x82, 0x2000);
        var at = ActorPosition(actor);
        task.Set32(0, at.X); task.Set32(4, at.Y); task.Set32(8, at.Z);
        task.Set32(0xc, 0); task.Set32(0x10, 0); task.Set32(0x14, 0); task.Set32(0x1c, 0x10000);
        task.Set16(0x84, at.Y >> 16);
        SpriteVm.StartAnimation(task, 0);                                                               // 80076f38
        SpriteVm.SetHeading(task, 0);                                                                   // 80076f44
        task.SetTravel16(0x14, actor);                                                                  // 80076f6c
        task.Cycle = _ => { if (Interpreter is { } vm && (uint)actor < (uint)vm.Entities.Length) vm.Entities[actor].Flags4 |= 0x10000; };   // 80076a74
        if (setup.Mode == 0)
        {
            SpriteVm.Tick(task);                                                                        // 80076f78
            if (task.TravelU16(0xc) == 0xff && Interpreter is { } vm && (uint)actor < (uint)vm.Entities.Length)
            {
                state.WalkAnimation = 0xff; vm.Entities[actor].Flags4 |= 0x1000000;
                var now = ActorPosition(actor); task.Set32(0, now.X); task.Set32(4, now.Y); task.Set32(8, now.Z);
            }
        }
        _spritesDrew.Add(actor); _shownFrames.Remove(actor);
        PresentSprites();
    }

    /// <summary>A byte of the field overlay (loaded at 8006faf0).</summary>
    private int OverlayByte(uint address)
    {
        long at = (long)address - 0x8006faf0;
        return at >= 0 && at < Overlay.Length ? Overlay[at] : throw new InvalidOperationException($"Field overlay byte {address:x8} is outside the loaded overlay ({Overlay.Length} bytes).");
    }

    /// <summary>800821f4 for a sprite object: animation 0xff plays 0; with +4 bit 0x1000000 the object keeps its program;
    /// otherwise 800245d8 starts the animation; a Gear actor (+4 bit 0x2000) starts it on its mecha slot (801e8330).</summary>
    private bool AnimateSprite(int actor)
    {
        if (!_spriteTasks.TryGetValue(actor, out var task)) return false;
        int animation = (short)Actor(actor).Animation; if (animation == 0xff) animation = 0;
        uint flags4 = Interpreter is { } vm && (uint)actor < (uint)vm.Entities.Length ? vm.Entities[actor].Flags4 : 0;
        if ((flags4 & 0x2000) != 0)
        {
            // 800822d8..8008235c: a Gear actor's animation goes to its mecha slot (+12c bits 13..15): below 10h through the
            // overlay's byte table 800adfb8, else animation - 10h; 801e8330(slot, 0, it) starts it (+35 = 0, target 0) and
            // 800b21e4[slot] keeps it.
            var entity = Interpreter!.Entities[actor];
            int slot = (int)(entity.Flags12C >> 13) & 7;
            int rig = animation < 0x10 ? OverlayByte(0x800adfb8u + (uint)animation) : animation - 0x10;
            if (_rigs.ContainsKey(slot)) StartRigAnimation(slot, rig);   // 801e836c: an empty slot starts nothing
            Interpreter.Rigs.Animation[slot] = rig;
            return true;
        }
        if ((flags4 & 0x1000000) == 0) SpriteVm.StartAnimation(task, animation);
        return true;
    }

    /// <summary>The draw pass's sprite step (800752c8: 80075360..800753fc): every sprite object (object flags &amp; 0x60 ==
    /// 0x40) runs 80023210 unless +4 &amp; 0x600 == 0x200, +4 bit 0x1000 or +0 bit 0 holds it; a model object (+0x58 bit 0x40
    /// clear) with +4 bit 0x1000000 runs it too. Then the drawings show the frames chosen.</summary>
    public void SpriteFrame()
    {
        if (Interpreter is not { } vm) return;
        // 80075328 -> 8001c964: the kernel task list first: the children the actors' programs spawned (e0) run their own
        // tick (80022df4: 80023210, then the motion 80022cdc). They are not drawn yet.
        if (_spriteVm != null && _spriteVm.Tasks.Count > 0) _spriteVm.Frame();
        foreach (var (actor, task) in _spriteTasks)
        {
            if ((uint)actor >= (uint)vm.Entities.Length) continue;
            var entity = vm.Entities[actor];
            bool run = (entity.ObjectFlags & 0x60) == 0x40
                ? (entity.Flags4 & 0x600) != 0x200 && (entity.Flags4 & 0x1000) == 0 && (entity.Flags0 & 1) == 0
                : (entity.Flags4 & 0x1000000) != 0;
            if (run) SpriteVm.Tick(task);
        }
        PresentSprites();
    }

    /// <summary>The facing pass's object step (<see cref="IFieldHost.ObjectFacing"/>): a sprite takes its drawing direction
    /// from the drawn view heading (800af98e) plus the facing (800223b0); a model-like object its heading (80021fe0).</summary>
    public void ObjectFacing(int actor, int facing, bool model)
    {
        if (!_spriteTasks.TryGetValue(actor, out var task)) return;
        if (model) SpriteVm.SetHeading(task, facing);
        else SpriteVm.Direction(task, (short)(Camera.DrawnViewHeading + facing));
    }

    /// <summary>Each sprite that drew shows its frame clip (frame +0x34, mirrored with +0x3c bit 3); frame 0 draws nothing.</summary>
    private void PresentSprites()
    {
        foreach (int actor in _spritesDrew)
        {
            if (!_spriteTasks.TryGetValue(actor, out var task) || task.Frame == 0) continue;
            string clip = $"frame.{task.Frame}{((task.U32(0x3c) & 8) != 0 ? ".m" : "")}";
            if (_shownFrames.GetValueOrDefault(actor) == clip) continue;
            var shown = Scene.SetActorAnimation(Id(actor), clip);
            if (shown != Error.Ok) throw new InvalidOperationException($"Field actor {actor}: its drawing has no frame clip {clip} ({shown}).");
            _shownFrames[actor] = clip;
        }
        _spritesDrew.Clear();
    }

    /// <summary>What the sprite interpreter asks of the field: the drawings that changed; nothing of a battle.</summary>
    private sealed class SpriteObjects(XenoFieldHost host) : IBattleEffectHost
    {
        private static InvalidOperationException Battle(string what) => new($"Field sprite program: {what} is a battle's (the field's sprite programs run on the kernel step).");
        public int Random() => throw Battle("the kernel random (8003fa38) for ac");
        public int ActionResult(BattleEffectTask task) => throw Battle("an action result (f8)");
        public bool ComboActive => throw Battle("the Combo flag");
        public void Drew(BattleEffectTask task) { if (host._spriteActors.TryGetValue(task, out int actor)) host._spritesDrew.Add(actor); }
        public void Sound(BattleEffectTask task, object soundSet, int sound, uint routine) => throw Battle("a sound set");
        public void StopSound(BattleEffectTask task, object soundSet, int sound) => throw Battle("a sound set");
        public void Fade(int mode, int red, int green, int blue, int duration) => throw Battle("the fader (ca)");
        public void Shake(int x, int y, int z, int duration) => throw Battle("the tremor (cb)");
        public void GearAnimation(int slot, int sourceMask, int animation) => throw Battle("a Gear reaction");
        public void FrameCamera(int mask) => throw Battle("the battle camera");
        public (int X, int Z) Home(int slot) => throw Battle("a combatant home");
        public int Character(int slot) => throw Battle("a combatant");
        public void HitCue(BattleEffectTask task) => throw Battle("the hit cue (8b)");
        public BattleEffectTask? SlotSprite(int slot) => null;
        public void Spawned(BattleEffectTask child) { }
        public void Released(BattleEffectTask task) { }
    }
}
