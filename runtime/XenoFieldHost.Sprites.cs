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
        OverlayStep = false, FrameSkip = 1, Arctangent = Arctangent, PictureSlots = World.PictureSlots,
        UploadVram = (x, y, w, h, words) => (Vram ?? throw new InvalidOperationException("Field sprite program fc uploads to VRAM, and the field has no VRAM owner.")).Words.Write(x, y, w, h, words),
    };
    private readonly Dictionary<int, BattleEffectTask> _spriteTasks = new();
    private readonly Dictionary<BattleEffectTask, int> _spriteActors = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<int> _spritesDrew = new();
    private readonly Dictionary<int, string> _shownFrames = new();

    /// <summary>Pools of scene actors the spawned children draw on (laid into the field document, <see cref="AddChildActors"/>):
    /// sprite children 9100 + n, model children 9400 + n.</summary>
    public const int ChildSpriteBase = 9100, ChildSpriteCount = 64, ChildModelBase = 9400, ChildModelCount = 16;
    private readonly Dictionary<int, Wol.Engine.World.CharacterAsset> _spriteAssets = new();
    private readonly Dictionary<BattleEffectTask, string> _childActors = new(ReferenceEqualityComparer.Instance);
    private readonly Stack<string> _freeChildActors = new();
    private readonly Dictionary<string, (Wol.Engine.World.CharacterAsset Asset, string Clip)> _shownChildren = new();
    private readonly HashSet<string> _reported = new();
    private SpriteTaskModels? _childModels;

    /// <summary>The child pools, added to the field document before it loads.</summary>
    public static void AddChildActors(Godot.Collections.Dictionary document)
    {
        var objects = document["objects"].AsGodotArray();
        for (int n = 0; n < ChildSpriteCount; n++) objects.Add(new Godot.Collections.Dictionary { ["id"] = ChildSpriteBase + n, ["model"] = -1, ["position"] = new Godot.Collections.Array { 0, 0, 0 }, ["sprite"] = true });
        SpriteTaskModels.AddActors(document, ChildModelBase, ChildModelCount);
    }

    /// <summary>Spawned children drawn in the last frame: sprite children, model children.</summary>
    public (int Sprites, int Models) ChildrenDrawing => (_childActors.Count, _childModels?.Drawing ?? 0);

    private void Report(string key, string message) { if (_reported.Add(key)) GD.Print($"XENO_FIELD_SPRITES undrawn {message}"); }

    /// <summary>A spawned child's place: its task position (16.16 field units; the field never moves an actor's own task, so
    /// a child starts where its parent's object was set up, 80023b84).</summary>
    private static Vector3 ChildPlace(BattleEffectTask task) => ToScene(new Fixed3(task.S32(0), task.S32(4), task.S32(8)));

    /// <summary>Spawned children on screen: a sprite child (+3c mode 1) shows the frame clip of the set it draws from (its
    /// root actor's drawing, the same bank) at its place; a model child (mode 2) goes to the one model presenter over the
    /// field's VRAM. Colour, blend and object scale of sprite children (8001f6b0) are not applied yet (reported).</summary>
    private void PresentChildren()
    {
        var tasks = SpriteVm.Tasks;
        if (_childModels == null && Vram != null) _childModels = new SpriteTaskModels(Scene, Vram.Words, Vram, ChildPlace, Report, ChildModelBase, ChildModelCount);
        _childModels?.Present(tasks);
        if (_freeChildActors.Count == 0 && _childActors.Count == 0) for (int n = ChildSpriteCount - 1; n >= 0; n--) _freeChildActors.Push((ChildSpriteBase + n).ToString(System.Globalization.CultureInfo.InvariantCulture));
        var live = new HashSet<BattleEffectTask>(tasks, ReferenceEqualityComparer.Instance);
        foreach (var (task, actor) in new List<KeyValuePair<BattleEffectTask, string>>(_childActors))
            if (task.Released || !live.Contains(task) || (task.U32(0x3c) & 3) != 1 || task.Frame == 0) { Scene.SetCharacterVisibility(actor, false); _childActors.Remove(task); _freeChildActors.Push(actor); }
        foreach (var task in tasks)
        {
            if (task.Released || (task.U32(0x3c) & 3) != 1 || task.Frame == 0) continue;
            var root = task; while (root.Parent is { } parent) root = parent;
            if (!_spriteActors.TryGetValue(root, out int owner) || !_spriteAssets.TryGetValue(owner, out var asset)) continue;
            if (!ReferenceEquals(task.FrameSet, root.Primary)) { Report($"set{owner}", $"child_set task={task.Name} reason=\"a child drawing from another set than its actor bank\""); continue; }
            if (!_childActors.TryGetValue(task, out var actor))
            {
                if (!_freeChildActors.TryPop(out actor!)) throw new InvalidOperationException($"Field sprite child {task.Name}: all {ChildSpriteCount} child actors are drawing.");
                _childActors[task] = actor;
            }
            _shownChildren.TryGetValue(actor, out var shown);
            if (!ReferenceEquals(shown.Asset, asset))
            {
                if (Scene.SetCharacter(actor, asset) != Error.Ok) throw new InvalidOperationException($"Child actor {actor} cannot take the drawing of actor {owner}.");
                shown = (asset, "");
            }
            Scene.SetCharacterVisibility(actor, true);
            string clip = $"frame.{task.Frame}{((task.U32(0x3c) & 8) != 0 ? ".m" : "")}";
            ProgramMirror(Scene, actor);
            if (clip != shown.Clip && Scene.SetActorAnimation(actor, clip) != Error.Ok) throw new InvalidOperationException($"Field sprite child {task.Name} has no frame {clip}.");
            _shownChildren[actor] = (asset, clip);
            Scene.SetActorPosition(actor, ChildPlace(task));
            if ((task.U32(0x3c) & 0xe0) != 0 || task.U8(0x28) != 0x80 || task.U8(0x29) != 0x80 || task.U8(0x2a) != 0x80) Report("look", $"child_look task={task.Name} reason=\"colour and blend of sprite children (8001f6b0) are not applied\"");
        }
    }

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
    private void SetUpSprite(int actor, in FieldSpriteSetup setup, SpriteBank bank, FieldSpritePlacement placement, Wol.Engine.World.CharacterAsset asset)
    {
        _spriteAssets[actor] = asset;
        var state = Actor(actor);
        Array.Clear(state.Model);
        var task = new BattleEffectTask(state.Model) { Name = $"field actor {actor}", Primary = bank, Code = bank.Data };
        _spriteSetups[actor] = (bank, placement, setup.ClutBank != 0);
        task.Initialize();
        // 800245d8: animation n from the primary set (+48), ~n from the alternate (+4c: fe 4b binds the actor's file there).
        int member = placement.Member;
        task.Animations = animation => animation >= 0 ? (bank.Data, animation < bank.AnimationCount ? bank.AnimationHeader(animation) : throw new BattleEffectException($"Field actor {actor}: sprite animation {animation} is outside its set (field bank member {member}, {bank.AnimationCount} animations)."))
            : task.Alternate is { } alternate ? (alternate.Data, alternate.AnimationHeader(~animation))
            : throw new BattleEffectException($"Field actor {actor}: sprite animation {animation} names the alternate set (+4c), and no file is bound to the object (fe 4a / fe 4b).");
        task.AliasTable = bank.AnimationTable + ((bank.U16(bank.AnimationTable) & 0x3f) + 1) * 2;
        task.SetOrigin = placement.Origin; task.SetRecord.Clut = placement.Clut;
        task.Set32(0x3c, (task.U32(0x3c) & ~0xf00000u) | (uint)(placement.Variant & 0xf) << 20);   // 80024294: gp+0x48, the palette variant
        task.Set16(0x2c, 0x1000); task.SetObject16(6, 0x1000); task.SetObject16(8, 0x1000); task.SetObject16(0xa, 0x1000);   // 80022000
        task.Set32(0x3c, (task.U32(0x3c) & ~3u) | 1u);
        task.Set32(0x40, task.U32(0x40) & 0xfffe1fffu);
        task.Travel = new byte[BattleEffectTask.TravelSize]; task.VmWord |= 1u;                         // 8002440c: outside a battle (+18 clear: no page table)
        _spriteTasks[actor] = task; _spriteActors[task] = actor;
        task.Set32(0x3c, task.U32(0x3c) | 0x40000000u);                                                 // 800244bc: 800222bc attaches +48
        AlternateSet(actor);
        SpriteVm.StartAnimation(task, 0);                                                               // 800244ec
        task.Set32(0x40, (task.U32(0x40) & ~0x1f00u) | 3u << 8);                                        // 80021c00(task, 3)
        task.Set16(0x2c, 0xc00); task.Set16(0x82, 0x2000);
        var at = ActorPosition(actor);
        task.Set32(0, at.X); task.Set32(4, at.Y); task.Set32(8, at.Z);
        task.Set32(0xc, 0); task.Set32(0x10, 0); task.Set32(0x14, 0); task.Set32(0x1c, 0x10000);
        // 80076ea0: +84 = the low half of field entity +0x24, the translation y (whole units) of the actor's model matrix
        // (field entity +0x0c; the field load 800713f8, the placement sync 800a0cd0 and each frame's actor update write it
        // from the position, and 80075c34 copies +0x0c..+0x28 to +0x2c..+0x48): the actor's whole y.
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
        PresentLooks();
    }

    private readonly Dictionary<int, (SpriteBank Bank, FieldSpritePlacement Placement, bool Party)> _spriteSetups = new();

    /// <summary>fe 4b / fe 4e: the actor's drawn object takes (or loses) its bound file as the alternate set +4c (80021bf0);
    /// the file is a sprite bank decoded by the one decoder, and the drawing carries its frames beside the primary's.</summary>
    private void AlternateSet(int actor)
    {
        if (!_spriteTasks.TryGetValue(actor, out var task) || !_spriteSetups.TryGetValue(actor, out var setup) || Drawings == null) return;
        var alternate = BoundActorFiles.TryGetValue(actor, out var file) ? new SpriteBank(file) : null;
        task.Alternate = alternate;
        // fe 4e drops the file: +4c goes, but the attached set (+44) stays until the next 800245d8 attaches another, so the
        // drawing keeps the frames it may still show.
        if (alternate == null) return;
        Redraw(actor, task, setup.Placement);
    }

    /// <summary>The actor's drawing again from its placement, alternate set and page table (fe 4b, fe a6 / fe a7).</summary>
    private void Redraw(int actor, BattleEffectTask task, FieldSpritePlacement placement)
    {
        var (asset, _) = Drawings!.Bank(placement, Scene.PresentationHz, task.Alternate, task.Pages, _spriteSetups.TryGetValue(actor, out var drawn) && drawn.Party ? drawn.Bank : null);
        _spriteAssets[actor] = asset;
        var error = Scene.SetCharacter(Id(actor), asset, preservePresentation: true);
        if (error != Error.Ok) throw new InvalidOperationException($"Field actor {actor} cannot take its drawing with the alternate set: {error}");
        _shownFrames.Remove(actor); _spritesDrew.Add(actor);
    }

    /// <summary>fe 5e: 80023290 on the actor's drawn object (the one kernel routine, <see cref="BattleEffectVm.Blend"/>). A sprite
    /// applies it to its drawing (8001f6b0; presented by <see cref="PresentLooks"/>). A model object takes the words.</summary>
    public void SpriteBlend(int actor, int mode)
    {
        var task = SpriteTask(actor) ?? new BattleEffectTask(Actor(actor).Model) { Name = $"field actor {actor} (model object)" };
        if (!BattleEffectVm.Blend(task, mode)) return;
        SpritePieces.ApplyLook(task);   // 80023290 -> 8001f6b0
        if (!_spriteActors.ContainsKey(task)) return;
        _spritesDrew.Add(actor);   // the look goes to the drawing in the frame's draw pass (PresentLooks)
    }

    /// <summary>fe a6 / fe a7: 8002303c gives the actor's sprite a page table (travel record +0x18): entry 0 its picture
    /// origin, then <paramref name="pages"/>; the drawing is decoded again through it (8001d8b8).</summary>
    public void SpritePages(int actor, (int X, int Y)[] pages)
    {
        var task = SpriteTask(actor) ?? throw new InvalidOperationException($"Field actor {actor}: fe a6 / fe a7 give a page table to its drawn object's travel record (+0x7c), and the actor has no sprite object.");
        task.Pages = pages;
        if (_spriteSetups.TryGetValue(actor, out var setup) && Drawings != null) Redraw(actor, task, setup.Placement);
    }

    /// <summary>fe c1: the travel record's signal of the actor's sprite (+0x7c, +0x0c).</summary>
    public int SpriteSignal(int actor) => (SpriteTask(actor) ?? throw new InvalidOperationException($"Field actor {actor}: fe c1 reads its drawn object's travel record (+0x7c, +0x0c), and the actor has no sprite object.")).Signal;
    public void ClearSpriteSignal(int actor) => SpriteTask(actor)!.Signal = 0;
    public int? TravelSignal(int actor) => SpriteTask(actor) is { Travel: not null } task ? task.Signal : null;
    /// <summary>80035db0: the polls queued since this frame's gathering are dropped (<see cref="FieldInputState.ResetQueue"/>).</summary>
    public void ResetPad() => Field.Input.ResetQueue();

    /// <summary>16's Gear exchange (800a0a3c..800a0ac0): the two actors swap drawn objects (field entity +4): the records, the
    /// sprite tasks over them (whose travel records keep the actor that set them up, +0x14), and the drawings shown.</summary>
    public void SwapDrawnObjects(int actor, int other)
    {
        if (actor == other) return;
        Actor(actor).SwapDrawnObject(Actor(other));
        static void Swap<T>(Dictionary<int, T> map, int a, int b)
        {
            bool hasA = map.Remove(a, out var valueA), hasB = map.Remove(b, out var valueB);
            if (hasA) map[b] = valueA!;
            if (hasB) map[a] = valueB!;
        }
        bool drewA = _spriteAssets.ContainsKey(actor), drewB = _spriteAssets.ContainsKey(other);
        if (drewA != drewB) throw new InvalidOperationException($"16: actors {actor} and {other} exchange drawn objects and only one of them has a sprite drawing (the other's model object is not exchanged on the disc path).");
        Swap(_spriteTasks, actor, other); Swap(_spriteAssets, actor, other); Swap(_spriteSetups, actor, other);
        foreach (int which in new[] { actor, other })
        {
            if (_spriteTasks.TryGetValue(which, out var task)) _spriteActors[task] = which;
            _shownFrames.Remove(which);
            if (!_spriteAssets.TryGetValue(which, out var asset)) continue;
            var error = Scene.SetCharacter(Id(which), asset, preservePresentation: true);
            if (error != Error.Ok) throw new InvalidOperationException($"16: actor {which} cannot take the exchanged drawing: {error}");
            _spritesDrew.Add(which);
        }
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
            if (GearRigs.Has(slot)) StartRigAnimation(slot, rig);   // 801e836c: an empty slot starts nothing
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
        if (Control.DrawHeld) return;   // 800752d0: while 800adb05 holds the field's drawing, 800752c8 returns at once
        // 80075328 -> 8001c964: the kernel task list first: the children the actors' programs spawned (e0) run their own
        // tick (80022df4: 80023210, then the motion 80022cdc). They are not drawn yet.
        BuildActorFrames();   // 80075318 -> 8001d468
        if (_spriteVm != null && _spriteVm.Tasks.Count > 0) _spriteVm.Frame();
        if (_spriteVm != null && (_spriteVm.Tasks.Count > 0 || _childActors.Count > 0)) PresentChildren();
        DrawSpritePieces();   // 80075340 -> 80075b44: the actors' sprites as their programs left them last frame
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

    /// <summary>
    /// 800739c0 after the actor update 8008110c: 80073a4c stores the drawn view heading 800af98e = ratan2(target.z - eye.z,
    /// target.x - eye.x) - 0x400 of the drawn eye and target (800af880 / 800af890) before this frame's camera step 80073230
    /// (<see cref="CameraFrame"/>, which runs after it); the facing pass then adds it (80073d98).
    /// </summary>
    public void DrawnViewHeading()
    {
        if (Arctangent == null) return;
        Camera.DrawnViewHeading = (short)(Arctangent.Atan2(Camera.TargetDrawn.Z - Camera.EyeDrawn.Z, Camera.TargetDrawn.X - Camera.EyeDrawn.X) - 0x400);
        // 80073a9c..80073ad0: 800b00b4 = ratan2(80099a4c(target.x - eye.x, target.z - eye.z), target.y - eye.y) of the same
        // drawn points (integer parts), the pitch the particles of space 3 stand upright to (800aa3f8).
        int dx = (Camera.TargetDrawn.X - Camera.EyeDrawn.X) >> 16, dz = (Camera.TargetDrawn.Z - Camera.EyeDrawn.Z) >> 16;
        int distance = Xeno.Battling.BattlingMath.SquareRoot0(unchecked((short)dx * (short)dx + (short)dz * (short)dz));
        Camera.DrawnPitch = Arctangent.Atan2(distance, (Camera.TargetDrawn.Y - Camera.EyeDrawn.Y) >> 16);
    }

    /// <summary>The facing pass's object step (<see cref="IFieldHost.ObjectFacing"/>): a sprite takes its drawing direction
    /// from the drawn view heading (800af98e) plus the facing (800223b0); a model-like object its heading (80021fe0).</summary>
    public void ObjectFacing(int actor, int facing, bool model)
    {
        if (!_spriteTasks.TryGetValue(actor, out var task)) return;
        if (model) SpriteVm.SetHeading(task, facing);
        else SpriteVm.Direction(task, (short)(Camera.DrawnViewHeading + facing));
    }

    /// <summary>A sprite program chooses both the frame and its mirror (+0x3c bit 3, set by the view choice 800223b0 from the
    /// drawn view heading and the facing), and the drawing shows exactly that: the frame clip ("frame.N" or "frame.N.m") is a
    /// screen-space picture. The scene's own direction choice (a view bucket from its heading of the actor against the camera,
    /// swapped under the mirrored view) must not flip it again, so the actor's sprite mirror is held clear. Without this,
    /// whenever the camera looked across the actor's scene heading the scene added its own flip, and every sprite walking
    /// sideways was drawn facing away from its walk.</summary>
    public static void ProgramMirror(Wol.Engine.World.FieldScene scene, string actor) => scene.ActorSpriteMirrors[actor] = false;

    /// <summary>Each sprite that drew shows its frame clip (frame +0x34, mirrored with +0x3c bit 3); frame 0 draws nothing.</summary>
    private void PresentSprites()
    {
        // The draw pass (80075b44) draws a sprite actor's frame +0x34 every frame; frame 0 draws nothing, so a drawing whose
        // program has shown no frame yet (or shows 0) is not seen, whatever clip the scene bound it at.
        foreach (var (actor, task) in _spriteTasks)
        {
            bool framed = task.Frame != 0;
            if (_framedSprites.GetValueOrDefault(actor, true) == framed) continue;
            _framedSprites[actor] = framed; Scene.SetCharacterVisibility(Id(actor), framed);
        }
        foreach (int actor in _spritesDrew)
        {
            if (!_spriteTasks.TryGetValue(actor, out var task) || task.Frame == 0) continue;
            string clip = $"{(task.OnAlternate && task.Alternate != null ? "alternate" : "frame")}.{task.Frame}{((task.U32(0x3c) & 8) != 0 ? ".m" : "")}";
            if (_shownFrames.GetValueOrDefault(actor) == clip) continue;
            ProgramMirror(Scene, Id(actor));
            var shown = Scene.SetActorAnimation(Id(actor), clip);
            if (shown != Error.Ok) throw new InvalidOperationException($"Field actor {actor}: its drawing has no frame clip {clip} ({shown}).");
            _shownFrames[actor] = clip;
        }
        _spritesDrew.Clear();
    }
    private readonly Dictionary<int, bool> _framedSprites = new();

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
