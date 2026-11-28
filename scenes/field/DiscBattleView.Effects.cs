// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine.World;
using Xeno.Battle;

namespace Xeno;

/// <summary>
/// The battle effect interpreter's tasks on screen. A combatant's sprite task draws on the combatant's actor; every task it
/// spawns (e0, bd) that draws a sprite (+3c mode 1) takes an effect actor from a pool laid into the arena document (the
/// scene's actors come from the document), carrying the drawing of the combatant whose set it draws from. Each frame a
/// drawn task shows its frame clip (its set, frame +34, mirror +3c bit 3), its place (+00/+04/+08), and the sprite
/// primitive state 8001f6b0 hands the GPU: colour +28..+2a (texel × colour / 128, unless the raw-texture bit +2b bit 0),
/// semi-transparency (+2b bit 1) with the rate ((+3c &gt;&gt; 5) &amp; 7) - 1, the drawing object's x / y scale (+06 / +08,
/// 4096 = 1) and rotation (+00..+04 with the roll +30).
/// </summary>
public partial class DiscBattleView
{
    /// <summary>Actor ids of the effect actors: 9100 + n.</summary>
    public const int EffectActorBase = 9100, EffectActorCount = 192;
    private readonly Dictionary<BattleEffectTask, string> _effectActors = new();
    private readonly Stack<string> _freeEffectActors = new();
    /// <summary>Combatant slot -> its current drawing (frame clips of its set and attack bundle).</summary>
    private readonly Dictionary<int, CharacterAsset> _slotAssets = new();
    /// <summary>Actor -> the drawing it carries and the last primitive state shown.</summary>
    private readonly Dictionary<string, (CharacterAsset? Asset, string Clip, SpriteLook Look)> _shownEffects = new();

    /// <summary>What 8001f6b0 puts into a sprite's primitives, plus the drawing object's scale and rotation.</summary>
    private readonly record struct SpriteLook(SpritePrimitiveLook Primitive, int ScaleX, int ScaleY, int RotationX, int RotationY, int RotationZ);

    /// <summary>Effect actors drawing a task now.</summary>
    public int EffectActorsDrawing => _effectActors.Count;

    private static void AddEffectActors(Godot.Collections.Dictionary document)
    {
        var objects = document["objects"].AsGodotArray();
        for (int n = 0; n < EffectActorCount; n++) objects.Add(new Godot.Collections.Dictionary { ["id"] = EffectActorBase + n, ["model"] = -1, ["position"] = new Godot.Collections.Array { 0, 0, 0 }, ["sprite"] = true });
    }

    private void PrepareEffectActors()
    {
        for (int n = EffectActorCount - 1; n >= 0; n--) _freeEffectActors.Push((EffectActorBase + n).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private static BattleEffectTask Root(BattleEffectTask task) { while (task.Parent is { } parent) task = parent; return task; }

    /// <summary>The playback reports a task that drew, spawned or ended: its actor shows its current frame clip.</summary>
    private void PresentTask(BattleEffectTask task)
    {
        int slot = Array.IndexOf(Playback.Sprites, task);
        if (slot >= 0) { ShowFrame(Encounter.State[slot].ActorId, task, slot); return; }
        if (task.Released) { RetireEffect(task); return; }
        if ((task.U32(0x3c) & 3) != 1 || task.Frame == 0 || BuildsNoParts(task)) return;
        // The owner is the combatant whose entity (800c3eb0 + 8c8ch + slot*4) the task descends from: a sprite, or a Gear's
        // body, which a Gear program's cast (73 -> 800b8068 -> 800b7e94) spawns an ability's drawing on. A body draws no
        // sprite of its own: its first drawn set becomes the slot's drawing, which only effect actors carry.
        int owner = Array.IndexOf(Playback.Bodies, Root(task));
        if (owner < 0) return;
        if (!_slotAssets.ContainsKey(owner))
        {
            if (Playback.Sprites[owner] != null || task.FrameSet is not { } set) return;
            // Frame clips only: the effect interpreter chooses the frames; the set's animations run on the interpreter.
            _drawings[owner] = (set, set.SheetPictures ? new Xeno.Disc.SpriteSheet(Vram, (0, 0)) : null, new SortedSet<int>());
            if (set.SheetPictures) _sheetSetSlots.Add(owner);
            Draw(owner, GetNode<XenogearsAssets>("/root/XenogearsAssets"));
        }
        if (!_effectActors.TryGetValue(task, out var actor))
        {
            if (!_freeEffectActors.TryPop(out actor!)) throw new InvalidOperationException($"Battle effect task {task.Name}: all {EffectActorCount} effect actors are drawing.");
            _effectActors[task] = actor;
        }
        ShowFrame(actor, task, owner);
    }

    /// <summary>8001dae8 (8001db50..8001db68): a frame past the count of the set record's frame table (word &amp; 1ffh)
    /// builds no parts and returns, leaving +40 bits 2..7: the object keeps drawing the parts it had, and a task that never
    /// built a frame draws nothing (<see cref="Xeno.Battle.BattleEffectVm"/>'s composer makes the same test). A set may declare
    /// no frames of its own while its program still steps frame numbers (be): the ability resource e9 a Gear body casts
    /// (800b7e94) is a sheet set with frame word 8000h, whose tasks show frames 1 and 74h; such a frame changes nothing on
    /// screen, and such a set never becomes a body's drawing.</summary>
    private static bool BuildsNoParts(BattleEffectTask task) => task.FrameSet is { } set && task.Frame > set.FrameCount;

    private void ShowFrame(string actor, BattleEffectTask task, int slot)
    {
        if (task.Frame == 0 || BuildsNoParts(task)) return;
        // Prefix can rebuild and retire the previous bank; read the actor's binding only after that replacement.
        string? prefix = Prefix(slot, task.FrameSet);
        if (prefix == null) return;
        _shownEffects.TryGetValue(actor, out var shown);
        if (slot >= 0 && Playback.Sprites[slot] != task && _slotAssets.TryGetValue(slot, out var asset) && !ReferenceEquals(shown.Asset, asset))
        {
            var taken = Field.SetCharacter(actor, asset);
            if (taken != Error.Ok) throw new InvalidOperationException($"Effect actor {actor} cannot take the drawing of slot {slot} ({taken}).");
            Field.SetCharacterVisibility(actor, true);
            shown = (asset, "", default);
        }
        string clip = $"{prefix}.{task.Frame}{((task.U32(0x3c) & 8) != 0 ? ".m" : "")}";
        XenoFieldHost.ProgramMirror(Field, actor);
        if (clip != shown.Clip && Field.SetActorAnimation(actor, clip) != Error.Ok) throw new InvalidOperationException($"Battle sprite {task.Name} has no frame {clip}.");
        _shownEffects[actor] = (shown.Asset, clip, shown.Look);
    }

    /// <summary>Sets a slot's drawing carries besides its own and its attack bundle (an ability bank a cast draws from).</summary>
    private readonly Dictionary<int, List<Xeno.Disc.SpriteBank>> _extraSets = new();
    private readonly Dictionary<(int Slot, Xeno.Disc.SpriteBank Bank), string> _knownSets = new();

    /// <summary>The clip prefix of the set a task draws from in the slot's drawing; a set not yet in it is added (the drawing
    /// is rebuilt).</summary>
    private string? Prefix(int slot, Xeno.Disc.SpriteBank? set)
    {
        if (set == null || !_drawings.TryGetValue(slot, out var drawing)) return null;
        // The playback and the drawing decode the same file separately: a set is the slot's own or its bundle when its bytes
        // are.
        static bool Same(Xeno.Disc.SpriteBank a, Xeno.Disc.SpriteBank b) => ReferenceEquals(a, b) || a.Data.AsSpan().SequenceEqual(b.Data);
        var identity = (slot, set);
        if (_knownSets.TryGetValue(identity, out var known)) { RefreshSheets(slot, set); return known; }
        if (Same(set, drawing.Bank)) return _knownSets[identity] = "frame";
        if (_attackBanks.TryGetValue(slot, out var attacks) && Same(set, attacks)) return _knownSets[identity] = "alternate";
        if (!_extraSets.TryGetValue(slot, out var extra)) _extraSets[slot] = extra = new();
        int index = extra.FindIndex(candidate => Same(candidate, set));
        if (index >= 0) { RefreshSheets(slot, set); return $"set{index}"; }
        // A set whose pictures lie in VRAM (8001ee68) is composed from the battle's VRAM (the ability's picture stream put
        // every word its frames sample there, `battlefx pictures`).
        if (set.SheetPictures) _sheetSetSlots.Add(slot);
        extra.Add(set); Draw(slot, GetNode<XenogearsAssets>("/root/XenogearsAssets"));
        return _knownSets[identity] = $"set{extra.Count - 1}";
    }

    /// <summary>Slots whose drawing carries a set composed from VRAM, and those whose VRAM was written since it was composed.</summary>
    private readonly HashSet<int> _sheetSetSlots = new(), _staleSheetSlots = new();

    /// <summary>The VRAM rectangles each slot's composed frames sampled (SpriteFrame.Reads).</summary>
    private readonly Dictionary<int, List<Rect2I>> _sheetReads = new();

    /// <summary>A write of (x, y, width, height) makes stale the sheet-set slots whose composed frames sampled a word of it.</summary>
    private void SheetWritten(int x, int y, int width, int height)
    {
        var area = new Rect2I(x, y, width, height);
        foreach (int slot in _sheetSetSlots)
            if (_sheetReads.TryGetValue(slot, out var reads)) { foreach (var read in reads) if (read.Intersects(area)) { _staleSheetSlots.Add(slot); break; } }
            else _staleSheetSlots.Add(slot);
    }

    /// <summary>A VRAM set drawn after the battle's VRAM changed is composed again (the GPU samples the words as they are).</summary>
    private void RefreshSheets(int slot, Xeno.Disc.SpriteBank set)
    {
        if (!set.SheetPictures || !_staleSheetSlots.Remove(slot)) return;
        Draw(slot, GetNode<XenogearsAssets>("/root/XenogearsAssets"));
    }

    /// <summary>The picture sheet of an added set: the battle's VRAM (80022338: a VRAM set's origin comes from the record +7c,
    /// unused by the ability sets, whose pieces name their pages and palettes themselves).</summary>
    private Xeno.Disc.SpriteSheet? SheetOf(int slot, Xeno.Disc.SpriteBank set) => !set.SheetPictures ? null : _drawings[slot].Sheet ?? new Xeno.Disc.SpriteSheet(Vram, (0, 0));

    private void RetireEffect(BattleEffectTask task)
    {
        if (!_effectActors.Remove(task, out var actor)) return;
        Field.SetCharacterVisibility(actor, false);
        _freeEffectActors.Push(actor);
    }

    /// <summary>Once per battle frame after the playback: each effect actor follows its task (or is freed when the task
    /// left the list), and every drawn sprite shows its primitive state.</summary>
    private void PresentEffects()
    {
        if (_effectActors.Count > 0)
            foreach (var (task, actor) in new List<KeyValuePair<BattleEffectTask, string>>(_effectActors))
            {
                if (task.Released || !Playback.Vm.Tasks.Contains(task)) { RetireEffect(task); continue; }
                Field.SetActorPosition(actor, WorldPlace(task));
                ApplyLook(actor, task);
            }
        for (int slot = 0; slot < Playback.Sprites.Length; slot++)
            if (Playback.Sprites[slot] is { } sprite && Field.CharacterDefinitions.ContainsKey(Encounter.State[slot].ActorId)) ApplyLook(Encounter.State[slot].ActorId, sprite);
    }

    /// <summary>A task's place in engine units; a camera-space drawing (+3c bit 24, drawn without the view transform) is
    /// taken back through the frame's view (inverse of 8004fbb8: Rᵀ(p - T)).</summary>
    private Vector3 WorldPlace(BattleEffectTask task)
    {
        float x = task.S32(0) / 65536f, y = task.S32(4) / 65536f, z = task.S32(8) / 65536f;
        if ((task.U32(0x3c) & 0x01000000u) != 0)
        {
            var v = Camera.View(); var shake = Camera.ShakeOffset;
            float px = x - v.TX - shake.X, py = y - v.TY - shake.Y, pz = z - v.TZ - shake.Z;
            float R(short m) => m / 4096f;
            float wx = R(v.M11) * px + R(v.M21) * py + R(v.M31) * pz, wy = R(v.M12) * px + R(v.M22) * py + R(v.M32) * pz, wz = R(v.M13) * px + R(v.M23) * py + R(v.M33) * pz;
            x = wx; y = wy; z = wz;
        }
        return new Vector3(x / 64f, -y / 64f, z / 64f);
    }

    private void ApplyLook(string actor, BattleEffectTask task)
    {
        var look = new SpriteLook(SpritePrimitiveLook.Of(task), task.ObjectS16(6), task.ObjectS16(8), task.ObjectS16(0), task.ObjectS16(2), task.ObjectS16(4) + task.S16(0x30));
        _shownEffects.TryGetValue(actor, out var shown);
        if (shown.Look == look && shown.Clip != null && _lookApplied.Contains(actor)) return;
        _shownEffects[actor] = (shown.Asset, shown.Clip ?? "", look); _lookApplied.Add(actor);
        // The colour, opacity and blend of the primitives (SpritePrimitiveLook), then the object's scale and turns.
        float Angle(int units) => -units * Mathf.Tau / 4096f;
        var style = new SpriteStyle
        {
            Scale = look.ScaleX / 4096f, ScaleYDelta = (look.ScaleY - look.ScaleX) / 4096f,
            Angle = Angle(look.RotationZ), AngleX = Angle(look.RotationX), AngleY = Angle(look.RotationY),
        };
        look.Primitive.Apply(style);
        if (Field.ApplySpriteStyle(actor, style) != Error.Ok) throw new InvalidOperationException($"Battle sprite {task.Name} cannot take its primitive state on actor {actor}.");
    }
    private readonly HashSet<string> _lookApplied = new();
}
