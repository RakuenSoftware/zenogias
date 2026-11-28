// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Godot;
using Wol.Engine.Flow;
using Wol.Engine.World;
using Xeno.Field;

namespace Xeno;

/// <summary>
/// The field interpreter's host in the game: every member routes to an existing owner. Script variables are the
/// banks of <see cref="XenoWorld"/> and <see cref="XenoFieldState"/> (through <see cref="FieldVariableBank"/>);
/// field-local words (party actors, transitions) are <see cref="XenoFieldState"/>'s; presentation is the engine's
/// <see cref="FieldScene"/>. Family lanes add members to <see cref="IFieldHost"/> and implement them here.
/// </summary>
public sealed partial class XenoFieldHost : IFieldHost
{
    public XenoFieldHost(FieldScene scene, XenoWorld world, XenoFieldState field)
    {
        Scene = scene; World = world; Field = field;
    }

    public FieldScene Scene { get; }
    public XenoWorld World { get; }
    public XenoFieldState Field { get; }

    /// <summary>800adb74 == 1: a full-screen field movie runs actor 0's scripts (800a2054).</summary>
    public bool FirstActorOnly => Field.ScriptMovie.State == 1;
    /// <summary>The field's movie words (<see cref="XenoFieldState.ScriptMovie"/>).</summary>
    public FieldMovie Movie => Field.ScriptMovie;
    /// <summary>800b21cc (fe 23 / fe 24 while the party walks into place, fe 44 clears it).</summary>
    public bool PartyActorsSuspended { get => Field.PartyActorsSuspended; set => Field.PartyActorsSuspended = value; }
    /// <summary>800b2348 (<see cref="XenoFieldState.PartyMoveInstant"/>).</summary>
    public int PartyPlacing { get => Field.PartyMoveInstant; set => Field.PartyMoveInstant = value; }
    public int PartyActor(int slot) => Field.PartyActors[slot];
    /// <summary>The field's input owner: held (masked by d5's enable mask) and accumulated words.</summary>
    public int Buttons => Field.Input.Buttons & Field.Input.FrameMask;
    public int AccumulatedButtons { get => Field.Input.Accumulated; set => Field.Input.Accumulated = value; }
    /// <summary>Sprite setups requested by scripts (80076ac0), in order.</summary>
    public readonly System.Collections.Generic.List<(int Actor, FieldSpriteSetup Setup)> Sprites = new();
    /// <summary>The game's one sound service (<see cref="XenogearsAssets.Sound"/>).</summary>
    public required IFieldSound Sound { get; init; }
    /// <summary>8008a558: disc reads complete synchronously at runtime, so the reader is never busy.</summary>
    public bool DiscBusy => false;
    /// <summary>800adbdc: the field control word (set at field start, cleared when the field leaves or a battle is requested).</summary>
    public bool FieldRunning => Control.Running != 0;

    // ---- actor family -------------------------------------------------------------------------------------------

    /// <summary>The field overlay (directory 0 file 14, loaded at 8006faf0) for its constant tables.</summary>
    public byte[] Overlay { get; init; } = [];
    /// <summary>The field's entrance table (FieldSceneSource.Entrances, the rows 8009fa54 reads).</summary>
    public IReadOnlyList<Xeno.Disc.FieldEntrance> Entrances { get; init; } = [];
    private readonly Dictionary<int, FieldActor> _actors = new();
    public FieldActor Actor(int actor) => _actors.TryGetValue(actor, out var found) ? found : _actors[actor] = new FieldActor();
    private static string Id(int actor) => actor.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Hands an actor change to the scene: the rotation turns the actor's model (4096 per turn; the scene's x and z
    /// turn the other way, as the converted landmarks do). The walk direction, forward vector and animation speed are read
    /// by the actor motion owner (not yet on the disc path).</summary>
    public void ActorChanged(int actor, ActorChange change)
    {
        if (change == ActorChange.Direction) { Walk(actor); return; }
        if (change == ActorChange.Animation) { if (!AnimateSprite(actor)) Animate(actor); return; }
        // +0xea and the collision sizes are read by the per-frame actor update (80081184..80081394), not on the disc path yet.
        if (change is ActorChange.WalkAnimation or ActorChange.Bounds) return;
        if (change == ActorChange.RigRecord) { _rigRecordsPending.Add(actor); return; }   // placed by the frame's draw pass (PresentRigRecords)
        if (change == ActorChange.SpriteLook) return;   // colours and forms: the frame's draw pass (PresentLooks)
        if (change == ActorChange.Scale)
        {
            // 80072254: ScaleMatrix (80049dcc) of the model's rotation by +0xf4 / +0xf6 / +0xf8 (4096 = 1).
            if (Scene.Actors.TryGetValue(Id(actor), out var scaled)) { var w = Actor(actor); scaled.Scale = new(Factor(w.ScaleX), Factor(w.ScaleY), Factor(w.ScaleZ)); }
            // A zero scale collapses the retail matrix; the scene keeps an invertible node (a vanishing factor).
            static float Factor(short scale) => scale == 0 ? 1e-4f : scale / 4096f;
            return;
        }
        if (change != ActorChange.Rotation || !Scene.Actors.TryGetValue(Id(actor), out var node)) return;
        var words = Actor(actor);
        node.Rotation = new(-(short)words.RotationX * Mathf.Tau / 4096, (short)words.RotationY * Mathf.Tau / 4096, -(short)words.RotationZ * Mathf.Tau / 4096);
        // d7 / d8 / d9: the draw pass turns the model matrix by +0x70 about the +0x12c axis after its rotation (80049bdc).
        if (_tiltAxes.TryGetValue(actor, out int axis) && axis != 0)
        {
            float angle = (short)words.Tilt * Mathf.Tau / 4096;
            var turn = axis switch { 1 => new Basis(Vector3.Right, -angle), 2 => new Basis(Vector3.Up, angle), _ => new Basis(Vector3.Back, -angle) };
            node.Basis = new Basis(node.Basis.GetRotationQuaternion()).Scaled(node.Scale) * turn;
        }
    }
    private readonly Dictionary<int, int> _tiltAxes = new();
    /// <summary>d7 / d8 / d9: +0x70 and the +0x12c axis; the model turns again (80072254 after the draw's matrix).</summary>
    public void ActorTilt(int actor, int axis, int angle)
    {
        Actor(actor).Tilt = (ushort)angle; _tiltAxes[actor] = axis;
        ActorChanged(actor, ActorChange.Rotation);
    }

    /// <summary>800821f4: the actor's drawing plays animation +0xe8 through the engine's character owner (the sprite bank's
    /// clip "animation.N"). An actor without a sprite drawing (a model, nothing bound yet) has no clip to change; a bank
    /// without the clip stops with the actor, animation and bank.</summary>
    private void Animate(int actor)
    {
        int animation = (short)Actor(actor).Animation;
        var result = Scene.SetActorAnimation(Id(actor), "animation." + animation.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (result is Error.Ok or Error.DoesNotExist) return;
        throw new InvalidOperationException($"Field actor {actor}: its sprite bank has no animation {animation} (800821f4): {result}.");
    }

    /// <summary>The controlled actor's walk direction came from the pad (a7): the scene leaves the body to the scripts' mover
    /// (<see cref="WalkActor"/>, run by the frame's actor update).</summary>
    private void Walk(int actor)
    {
        if (actor == Field.ControlledEntity && Scene.Actors.ContainsKey(Id(actor))) Scene.EventControlledInput = true;
    }

    /// <summary>The field's walkmesh (the one walkmesh reader); its triangles carry the retail material words.</summary>
    public Xeno.Disc.FieldWalkmesh? Walkmesh { get; init; }
    /// <summary>80080968's word (the material of the actor's triangle +8 + 2 * layer on its layer: the one walk surface,
    /// <see cref="FieldInterpreter.WalkSurface"/>).</summary>
    public int SurfaceMaterial(int actor)
    {
        if (Interpreter?.WalkSurface is not { } surface) return 0;
        int layer = ActorLayer(actor);
        return (uint)layer < (uint)surface.Layers ? unchecked((int)surface.MaterialOf(layer, Actor(actor).Triangles[layer & 3])) : 0;
    }
    /// <summary>fe 06 (80095d6c): the material index (+0xc) of the actor's triangle on its layer.</summary>
    public int SurfaceMaterialIndex(int actor)
    {
        if (Walkmesh == null) return 0;
        int layer = ActorLayer(actor);
        if ((uint)layer >= (uint)Walkmesh.Layers.Length) return 0;
        var triangles = Walkmesh.Layers[layer].Triangles; int triangle = Actor(actor).Triangles[layer & 3];
        return (uint)triangle < (uint)triangles.Length ? triangles[triangle].Material : 0;
    }
    /// <summary>80: the material table word changes (the one walkmesh's <see cref="Xeno.Disc.FieldWalkmesh.Materials"/>), and
    /// every scene triangle of that material takes its walk rules again (as FieldDiscDocument made them).</summary>
    public void SetSurfaceMaterial(int material, int part, int value)
    {
        if (Walkmesh == null || (uint)material >= (uint)Walkmesh.Materials.Length) throw new InvalidOperationException($"80 changes material {material} past the walk surface's {Walkmesh?.Materials.Length ?? 0}-word table: 800924d4 would write past the section's allocation (not modelled).");
        uint word = UnboundFieldHost.MaterialWord(Walkmesh.Materials[material], part, value);
        Walkmesh.Materials[material] = word;
        for (int layer = 0; layer < Math.Min(Walkmesh.Layers.Length, Scene.WalkmeshLayers.Length); layer++)
        {
            var source = Walkmesh.Layers[layer].Triangles; var target = Scene.WalkmeshLayers[layer].Triangles;
            for (int index = 0; index < Math.Min(source.Length, target.Length); index++)
                if (source[index].Material == material)
                    target[index] = target[index] with { Walkable = (word & 0x800000) == 0, BlockedClasses = (int)(word >> 5 & 7), JumpBlockedClasses = (int)(word >> 3 & 3), JumpUpHill = (word & 0x400000) != 0 };
        }
    }
    /// <summary>Script entity +0x50..+0x58: the stored surface normal (every writer stores it: the move 80084fac, placement
    /// 8009e670, the followers 80081a34, a model surface 80084338); never written yet, the plane normal of the actor's
    /// triangle on its layer.</summary>
    private readonly Dictionary<int, (int X, int Y, int Z)> _surfaceNormals = new();
    public void SurfaceScratch(int y) => World.ScratchPlaceY = y;
    public void SetSurfaceNormal(int actor, (int X, int Y, int Z) normal) => _surfaceNormals[actor] = normal;
    public (int X, int Y, int Z) SurfaceNormal(int actor)
    {
        if (_surfaceNormals.TryGetValue(actor, out var written)) return written;
        if (Walkmesh == null) return default;
        int layer = ActorLayer(actor);
        if ((uint)layer >= (uint)Walkmesh.Layers.Length) return default;
        int triangle = Actor(actor).Triangles[layer & 3];
        return (uint)triangle < (uint)Walkmesh.Layers[layer].Triangles.Length ? Walkmesh.Layers[layer].Normal(triangle) : default;
    }
    /// <summary>800b2344 / 800b2346 (<see cref="XenoFieldState.Launch"/>).</summary>
    public int LaunchEnabled => Field.Launch.Enabled;
    public int LaunchAnimation => Field.Launch.Animation;
    /// <summary>800b218c / 800b2178 (<see cref="XenoFieldState.SurfacePushScale"/>, <see cref="XenoFieldState.SurfacePushHeading"/>).</summary>
    public int SurfacePushScale { get => Field.SurfacePushScale; set => Field.SurfacePushScale = value; }
    public int SurfacePushHeading { get => Field.SurfacePushHeading; set => Field.SurfacePushHeading = value; }
    /// <summary>The disc path walks and moves on the field's walkmesh in the interpreter (FieldWalkSurface, 80084a40); a field
    /// without a walkmesh cannot walk.</summary>
    public bool WalkActor(int actor, ref Fixed3 step, int? elevation = null) => throw new InvalidOperationException($"Field {CurrentField} actor {actor} walks (8007b814 / 8007bac0) on a field without a walkmesh.");
    public void CommitActor(int actor, Fixed3 velocity, int? elevation) => throw new InvalidOperationException($"Field {CurrentField} actor {actor} moves (80084a40) on a field without a walkmesh.");
    /// <summary>800adb00 (<see cref="FieldInputState.MoveMask"/>).</summary>
    public int MoveMask { get => Field.Input.MoveMask; set => Field.Input.MoveMask = value & 0xffff; }
    /// <summary>800c2694 (<see cref="XenoFieldState.Input"/>).</summary>
    public int PressedButtons => Field.Input.FramePressed;
    /// <summary>Every scene actor's body takes no part in the scene's own actor collision (ActorPhysicsState.Collision): the
    /// field's collision is the interpreter's (80084158) and its moves are the walk surface's.</summary>
    private void RetireSceneCollision()
    {
        foreach (var id in Scene.Actors.Keys)
        {
            if (!Scene.ActorPhysics.TryGetValue(id, out var body)) Scene.ActorPhysics[id] = body = new ActorPhysicsState();
            if (body.Collision != false) body.Collision = false;
        }
    }
    public int ActorLayer(int actor) => Scene.ActorWalkmeshes.GetValueOrDefault(Id(actor));
    /// <summary>800adb68 (XenoFieldState.PlayerControlTick).</summary>
    public bool PlayerControlTicked { get => Field.PlayerControlTick; set => Field.PlayerControlTick = value; }
    /// <summary>The menu request words (one owner, <see cref="XenoFieldState.Menus"/>).</summary>
    public FieldMenus Menus => Field.Menus;

    /// <summary>8009e574: the actor stands at (x, z) on the walk surface (height from the surface under it, 0 off it).</summary>
    public void PlaceActor(int actor, int x, int z)
    {
        // 8009e5e4..8009e75c: y is the height of 8007b1c4 on the actor's layer (0 off it); the triangles, ground, walk height
        // and normal follow from the same lookups (FieldInterpreter.LocateSurface).
        int layer = ActorLayer(actor), height = 0;
        if (Walkmesh != null && (uint)layer < (uint)Walkmesh.Layers.Length - 1 && Walkmesh.Layers[layer].Surface(x, z, out int found) >= 0) height = found;
        MoveActorTo(actor, new Fixed3(x << 16, height << 16, z << 16));
        Actor(actor).Located = null;
        Interpreter?.LocateSurface(actor);
    }

    /// <summary>8009e810: the actor's height (y grows downward in field units).</summary>
    public void SetActorHeight(int actor, int y)
    {
        if (!Scene.Actors.TryGetValue(Id(actor), out var node)) throw new InvalidOperationException($"Field actor {actor} has no scene node.");
        var at = node.Position; at.Y = -y / 64f; Scene.SetActorPosition(Id(actor), at);
    }

    public int OverlayHalf(int address)
    {
        long offset = (uint)address - Xeno.Disc.FieldVram.OverlayBase;
        if (offset < 0 || offset + 2 > Overlay.Length) throw new InvalidOperationException($"Overlay address {address:x8} lies outside the loaded field overlay.");
        return System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(Overlay.AsSpan((int)offset));
    }

    /// <summary>800adb1c: the transition owner has a request.</summary>
    public int PartyCharacter(int slot) => World.PartyIdentity(slot);
    public void SetPartyActor(int slot, int actor) => Field.PartyActors[slot] = actor;

    /// <summary>800b226c: the controlled actor; the scene's player is attached to it on its walk layer.</summary>
    public int ControlledActor
    {
        get => Field.ControlledEntity;
        set
        {
            Field.ControlledEntity = value;
            string id = Id(value);
            if (Scene.Actors.ContainsKey(id) && Scene.PlayerId != id && Scene.WalkmeshLayers.Length > 0)
            {
                int layer = Scene.ActorWalkmeshes.GetValueOrDefault(id);
                var attached = Scene.AttachPlayer(id, Scene.WalkmeshLayers[layer], layer, requireSurface: false);
                if (attached != Error.Ok) throw new InvalidOperationException($"The controlled field actor {value} cannot take the player: {attached}.");
            }
        }
    }
    /// <summary>800b2268 (fe 1e writes it): party members are drawn as their Gears where they sit in them.</summary>
    public bool PartyGearGraphics { get => Field.GearGraphics; set => Field.GearGraphics = value; }
    public int PartyGearMode { get => Field.GearGraphicsMode; set => Field.GearGraphicsMode = value; }
    public bool PartySlotInGear(int slot) => World.PartyRecord(slot) is { Mounted: true };
    /// <summary>Party drawings requested by 16, kept for the sprite lane's bank decoder (as <see cref="Sprites"/>).</summary>
    public readonly List<(int Actor, int Character, int Slot)> PartySprites = new();
    /// <summary>80076ac0(actor, slot, [8005a414 + 4*slot], clut bank, 0, slot, 1): the member is drawn from its party slot's
    /// bank, the slot's drawing (8006fabc + 4*slot: the character, or in a Gear field its Gear + 0x10) read from directory
    /// 4 file drawing + 5 and decoded (80032eb4) by the one sprite-bank decoder; placed by clut bank 1 / 2 (80076d48).</summary>
    public void PartyMemberSprite(int actor, int character, int slot, int clutBank = 1)
    {
        PartySprites.Add((actor, character, slot));
        var setup = new FieldSpriteSetup(slot, slot, clutBank, 0, slot, 1);
        Sprites.Add((actor, setup));
        if (Drawings?.Bind(Scene, actor, setup, PartyBank(slot, character)) is { } bound) SetUpSprite(actor, setup, bound.Bank, bound.Placement, bound.Asset);
    }
    private readonly Dictionary<int, (Battle.BattleEffectTask Task, long Revision)> _changedPartyParts = new();
    /// <summary>Party slot <paramref name="slot"/>'s bank: the drawing staging chose (8006fabc), else the member itself (its
    /// Gear + 0x10 in a Gear field, 8001acf0), from directory 4 file drawing + 5.</summary>
    private Xeno.Disc.SpriteBank PartyBank(int slot, int character)
    {
        // 80076ac0 draws from the slot's buffer as field init (800780f4), fe 1e or a menu return last prepared it.
        int drawing = Field.PartyDrawings[slot];
        if (drawing == 0xff) drawing = (CurrentField & 0xc000) != 0 ? (CharacterGear(character) is var gear && gear == 0xff ? 0 : gear) + 0x10 : character;
        return Field.PartySpriteBanks.TryGet(slot, out var loaded) && loaded.Drawing == drawing ? loaded.Bank : LoadPartyBank(slot, drawing);
    }

    private Xeno.Disc.SpriteBank LoadPartyBank(int slot, int drawing) => Field.PartySpriteBanks.Load(slot, drawing, ReadPartyBank(drawing), PartyBankReplaced);
    private byte[] ReadPartyBank(int drawing) => Xeno.Disc.XenoDisc.Unpack(ReadFieldFile(drawing + 5));
    private void PartyBankReplaced(Xeno.Disc.SpriteBank bank, byte[] previous)
    {
        // Native cursors remain offsets into the slot's same fixed buffer, including child programs.
        if (_spriteVm != null) foreach (var task in _spriteVm.Tasks) { if (ReferenceEquals(task.Code, previous)) task.Code = bank.Data; if (ReferenceEquals(task.Model, previous)) task.Model = bank.Data; }
        foreach (var task in _spriteTasks.Values) { if (ReferenceEquals(task.Code, previous)) task.Code = bank.Data; if (ReferenceEquals(task.Model, previous)) task.Model = bank.Data; }
        PartyBankChanged(bank);
    }
    /// <summary>8001b044 / 8001b3a8: same-mode handoffs keep bytes; changed modes restore each occupied slot. Retail runs it
    /// only at field init (800780f4), fe 1e (8009fbbc), menu return (8007a33c) and the leaving step (800a5e98 / 800a5f9c),
    /// never per drawn frame.</summary>
    public void PreparePartySpriteBanks(bool force = false)
    {
        int mode = (CurrentField & 0xc000) == 0 ? 1 : 2;
        if (Field.PartySpriteBanks.Mode == mode && !force) return;
        Span<int> drawings = stackalloc int[3];
        for (int slot = 0; slot < 3; slot++)
        {
            int character = World.PartyIdentity(slot);
            drawings[slot] = character == 0xff ? 0xff : mode == 1 ? character : (CharacterGear(character) is var gear && gear == 0xff ? 0 : gear) + 0x10;
        }
        Field.PartySpriteBanks.Prepare(mode, drawings, ReadPartyBank, PartyBankReplaced, force);
    }
    /// <summary>8007a370 / restarted field module (8001b158(0)): decode the party files again into their retained slot
    /// owners from the slots' drawings (8006fabc), including explicit script replacements; the prepared mode 8004f31c (which
    /// the main loop's exit cleared, 80078b20) is not set again. The party organization (<paramref name="stageParty"/>)
    /// restages the slots from the party list (8001b044 -> 8001ad4c / 8001aeb8).</summary>
    public void RestorePartySpriteBanks(bool stageParty = false)
    {
        if (stageParty || !Field.PartySpriteBanks.Restore(ReadPartyBank, PartyBankReplaced)) PreparePartySpriteBanks(force: true);
    }

    /// <summary>800a3074 stores without a bank bound check. Field init first locks the common sound file (80085890,
    /// directory 4 native file a8), then allocates three 14000-byte party drawing buffers (80077c98..80077d10).
    /// Resolve only those owned sprite bytes; other native memory remains unmodelled and is rejected.</summary>
    public bool WriteOutsideVariables(int offset, int value)
    {
        if ((uint)offset > ushort.MaxValue) return false;
        uint address = 0x800c3a68u + ((uint)offset & ~1u);
        // 80019b3c / 80077e88: the field BSS ends at 800c426c; heap reset uses end+4, with an eight-byte header.
        uint first = 0x800c4278u + ((uint)ReadFieldFile(0xa8).Length + 3u & ~3u) + 8u;
        const uint capacity = 0x14000, stride = capacity + 8;
        if (address < first) return false;
        uint relative = address - first, slot = relative / stride, at = relative % stride;
        if (slot >= 3 || at + 2 > capacity || !Field.PartySpriteBanks.TryGet((int)slot, out var loaded) || at + 2 > loaded.Bank.Data.Length) return false;
        if (System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(loaded.Bank.Data.AsSpan((int)at)) == (ushort)value) return true;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(loaded.Bank.Data.AsSpan((int)at), (ushort)value);
        PartyBankChanged(loaded.Bank);
        return true;
    }
    private void PartyBankChanged(Xeno.Disc.SpriteBank bank)
    {
        if (Drawings == null) return;
        Drawings.Invalidate(bank);
        foreach (var pair in _spriteSetups)
            if (_spriteTasks.TryGetValue(pair.Key, out var task) && (ReferenceEquals(task.Primary, bank) || ReferenceEquals(task.Alternate, bank))) _changedPartyParts[pair.Key] = (task, task.PartsRevision);
    }
    public void AbsentPartyMember(int actor) { if (Scene.Actors.TryGetValue(Id(actor), out var node)) node.Visible = false; }

    /// <summary>8009fa54: the entrance row <paramref name="entry"/> (x, z, walk layer) places the actor; its camera and facing
    /// bytes go back to the interpreter (FieldInterpreter.Actors, <see cref="Xeno.Field.FieldEntranceView"/>).</summary>
    public (int Camera, int Facing)? PlaceAtEntry(int actor, int entry)
    {
        Xeno.Disc.FieldEntrance row;
        if (SceneData is { } source)
        {
            if (!Xeno.Disc.FieldSceneSource.TryEntrance(source.Archive.Script, entry, out row)) return null;
        }
        else
        {
            if (Entrances.Count == 0) return null;
            if ((uint)entry >= (uint)Entrances.Count) throw new InvalidOperationException($"Field entry {entry} is past the {Entrances.Count} entrances of the field.");
            row = Entrances[entry];
        }
        Scene.ActorWalkmeshes[Id(actor)] = row.Layer;
        PlaceActor(actor, row.X, row.Z);
        return (row.Camera, row.Facing);
    }

    /// <summary>800b21ce (<see cref="XenoFieldState.IdleMarksSuppressed"/>).</summary>
    public bool IdleMarksSuppressed { get => Field.IdleMarksSuppressed; set => Field.IdleMarksSuppressed = value; }
    /// <summary>800b2176: the control hold in FieldControl (fe 54 / 98 set it, fe 53 releases).</summary>
    public bool PlayerControlHeld => Control.PlayerHold != 0;
    /// <summary>a7's scene part: 800adb68 = 1 (the player had its control step). Talking is the scene's interaction
    /// owner (InteractionRequested), the retail talk check 80081f5c's equivalent.</summary>
    /// <summary>800b2340 / 800b2342 (<see cref="XenoFieldState.Launch"/>).</summary>
    public int LaunchTicks => Field.Launch.Ticks;
    public int LaunchCounter { get => Field.Launch.Counter; set => Field.Launch.Counter = (short)value; }
    public void SetLaunch(int enabled, int animation, int ticks)
    {
        var launch = Field.Launch;
        launch.Enabled = (short)enabled; launch.Animation = (ushort)animation; launch.Ticks = (ushort)ticks; launch.Counter = 0;
    }
    /// <summary>The field's one random-encounter owner (XenoFieldState.RandomEncounters).</summary>
    public FieldEncounters Encounters => Field.RandomEncounters;
    /// <summary>800adb04: set by the field view once the field's startup scripts have run (the field loop runs).</summary>
    public bool FieldLoopRunning { get; set; }
    /// <summary>80079288's battle request through the field's one battle owner: the encounter entry mode register (800b2355)
    /// is the launch's mode (800783a4) and the field resumes beneath the battle; the title loop starts it after the frame
    /// (<see cref="TitleLoop.StartDiscBattle"/>).</summary>
    public void StartEncounter(int formation)
    {
        Control.Running = 0;                                                         // 800adbdc = 0 (80079514)
        var entry = Field.BattleEntry; entry.Selected = entry.Encounter;
        if (!Field.BattleHandoff.Request(new BattleHandoff(ArchiveField, formation, true, null, entry.Selected)))
            throw new InvalidOperationException($"Field {CurrentField} encounter formation {formation} while another battle is pending.");
    }
    /// <summary>fe b8: 800b2355 / 800b2356 in the field's battle entry registers (the byte as a mode).</summary>
    public void SetBattleEntryMode(bool scripted, int mode)
    {
        var entry = Field.BattleEntry; var value = BattleEntryRegisters.Mode(mode & 0xff);
        if (scripted) entry.Scripted = value; else entry.Encounter = value;
    }
    /// <summary>800b2354 (fe d9).</summary>
    public bool AlternatePadDirections => Field.ControlsReversed != 0;
    /// <summary>27: the actor stops: its integrator state in the scene (velocity, acceleration, destination) is cleared.</summary>
    public void StopMotion(int actor) { if (Scene.ActorMotion.TryGetValue(Id(actor), out var motion)) motion.Reset(); }
    /// <summary>fe 41: the slot's in-Gear byte (campaign +0x22b1 + slot) is set. The campaign keeps that byte on the slot's
    /// roster record; an empty slot or the guest's slot has none, and a member who joins later starts on foot
    /// (XenoWorld.JoinParty clears it), so retail's write to an empty slot leaves nothing to observe.</summary>
    public void BoardGear(int slot)
    {
        if (World.PartyRecord(slot) is { } member) member.Mounted = true;
    }
    public void LeaveGear(int slot)
    {
        if (World.PartyRecord(slot) is { } member) member.Mounted = false;
    }

    // ---- battle requests ----------------------------------------------------------------------------------------

    /// <summary>71 / fe 84: the scripted entry mode becomes the selected one (8005954c = 800b2356) and the battle is
    /// handed to the field's battle owner; the title loop starts it after the frame (<see cref="TitleLoop.StartDiscBattle"/>).
    /// fe 84 with a destination returns to that field; otherwise this field resumes.</summary>
    public void RequestBattle(int formation, FieldBattleReturn? destination)
    {
        var entry = Field.BattleEntry; entry.Selected = entry.Scripted;
        var handoff = new BattleHandoff(ArchiveField, formation, destination == null, destination is { } leave ? new FieldDestination(leave.Field, leave.Entry) : null, entry.Selected);
        if (!Field.BattleHandoff.Request(handoff)) throw new InvalidOperationException($"Field {CurrentField} requested battle {formation} while another is pending.");
    }
    /// <summary>The field whose archive is loaded: its encounter block is the formation buffer 800658dc (copied at field
    /// load, 80071060), which every battle request of this field reads, also after fe 84 has set 8004f34c to the field
    /// the battle returns to.</summary>
    public int ArchiveField { get; init; }
    // ---- campaign words: XenoWorld ----
    /// <summary>[8005a39c]+0x1924: XenoWorld.Gold (retail an s32).</summary>
    public int Gold { get => unchecked((int)World.Gold); set => World.Gold = unchecked((uint)value); }
    /// <summary>79 / 7a (80097264 / 800972ac): records 0..10 get HP = max HP (+0x4c = +0x4e) or EP = max EP (+0x50 = +0x52).</summary>
    public void RestoreCharacters(bool ether)
    {
        for (int id = 0; id < 11; id++)
        {
            if (!World.Roster.TryGet(id, out var member)) throw new InvalidOperationException($"Character record {id} has no roster entry.");
            if (ether) member.Ep = member.MaxEp; else member.Hp = member.MaxHp;
        }
    }
    /// <summary>fe a4 (80088198): the 20 Gear records (XenoWorld.Gears, the one table): HP = max HP (+0x60 = +0x64), fuel =
    /// max fuel (+0x38 = +0x3a).</summary>
    public long GearHp(int gear) => (uint)gear < (uint)World.Gears.Length ? World.Gears[gear].Hp : throw new InvalidOperationException($"Gear record {gear} does not exist (campaign +0x978 + 0xa4 * gear, 20 records).");
    public void SetGearHp(int gear, long hp) { if ((uint)gear >= (uint)World.Gears.Length) throw new InvalidOperationException($"Gear record {gear} does not exist."); World.Gears[gear].Hp = hp; }
    public void RestoreGears() { foreach (var gear in World.Gears) { gear.Hp = gear.MaxHp; gear.Fuel = gear.MaxFuel & 0xffff; } }
    /// <summary>[8005a39c]+0x1d30: bits 0..10 are the roster's Available flags, bit 11 the field guest (XenoWorld.GuestRecruited).
    /// Bits 12..15 have no owner yet: a write that sets one is refused.</summary>
    public int RecruitedBits
    {
        get
        {
            int bits = World.GuestRecruited ? 1 << XenoWorld.FieldGuest : 0;
            for (int id = 0; id < 11; id++) if (World.Roster.TryGet(id, out var member) && member.Available) bits |= 1 << id;
            return bits;
        }
        set
        {
            if ((value & 0xf000) != 0) throw new InvalidOperationException($"Recruited bits {value:x4}: bits 12..15 have no campaign owner.");
            for (int id = 0; id < 11; id++) World.Roster.Get(id).Available = (value & 1 << id) != 0;
            World.GuestRecruited = (value & 1 << XenoWorld.FieldGuest) != 0;
        }
    }
    /// <summary>[8005a39c]+0x2318: bits 0..10 the roster's PartyLocked flags. Bits 11..15 have no owner yet: a write that sets
    /// one is refused.</summary>
    public int PartyLockBits
    {
        get
        {
            int bits = 0;
            for (int id = 0; id < 11; id++) if (World.Roster.TryGet(id, out var member) && member.PartyLocked) bits |= 1 << id;
            return bits;
        }
        set
        {
            if ((value & 0xf800) != 0) throw new InvalidOperationException($"Party lock bits {value:x4}: bits 11..15 have no campaign owner.");
            for (int id = 0; id < 11; id++) World.Roster.Get(id).PartyLocked = (value & 1 << id) != 0;
        }
    }
    /// <summary>Campaign +0x1834: the world map's travel flags (XenoWorld.WorldMap.Flags).</summary>
    public int TravelFlags { get => World.WorldMap.Flags; set => World.WorldMap.Flags = (ushort)value; }
    /// <summary>Campaign +0x182c..+0x1832: the saved Yggdrasil x, y, z and heading (XenoWorld.WorldMap).</summary>
    public int SavedYggdrasil(int index) => index switch { 0 => World.WorldMap.YggdrasilX, 1 => World.WorldMap.YggdrasilY, 2 => World.WorldMap.YggdrasilZ, 3 => World.WorldMap.YggdrasilHeading, _ => throw new System.ArgumentOutOfRangeException(nameof(index)) };
    public void SetSavedYggdrasil(int index, int value)
    {
        var map = World.WorldMap; ushort word = (ushort)value;
        switch (index) { case 0: map.YggdrasilX = word; break; case 1: map.YggdrasilY = word; break; case 2: map.YggdrasilZ = word; break; case 3: map.YggdrasilHeading = word; break; default: throw new System.ArgumentOutOfRangeException(nameof(index)); }
    }
    /// <summary>800b217a: the field input's enabled mask (<see cref="FieldInputState.EnabledMask"/>).</summary>
    public int ButtonMask { get => Field.Input.EnabledMask; set => Field.Input.EnabledMask = value & 0xffff; }
    /// <summary>[8005a39c]+0x1d32: XenoWorld.PartyFrameMask (u16).</summary>
    public int PartyFrameBits { get => (int)(World.PartyFrameMask & 0xffff); set => World.PartyFrameMask = (uint)(value & 0xffff); }
    /// <summary>fe a1 (80088360): character record +0xa0 = the Gear byte (s8).</summary>
    public void AssignGear(int character, int gear)
    {
        if ((uint)character >= 11) throw new InvalidOperationException($"fe a1: character {character} has no record (retail writes past the eleven).");
        World.AssignGear(World.Roster.Get(character), (sbyte)gear);
    }
    /// <summary>Character record +0x4c: CharacterState.Hp.</summary>
    public int CharacterHp(int character) => checked((int)Member(character).Hp);
    public void SetCharacterHp(int character, int hp) => Member(character).Hp = hp & 0xffff;
    /// <summary>Character record +0x77 / +0x78: CharacterState.WeightBase / WeightExtra.</summary>
    public (int Base, int Extra) CharacterWeight(int character) { var member = Member(character); return (member.WeightBase & 0xff, member.WeightExtra & 0xff); }
    public void SetCharacterWeightExtra(int character, int extra) => Member(character).WeightExtra = extra & 0xff;
    public int GearCommandFlags(int character) => Member(character).GearCommandFlags & 0xffff;
    public void SetGearCommandFlags(int character, int flags) => Member(character).GearCommandFlags = flags & 0xffff;
    private CharacterState Member(int character) => (uint)character < 11 && World.Roster.TryGet(character, out var member) ? member
        : throw new InvalidOperationException($"Character {character} has no record.");
    /// <summary>The inventory banks as XenoWorld.Inventory holds them (an empty slot is item 0, count 0).</summary>
    public int ItemSlots(int category) => World.Inventory.Categories[category].Length;
    public (int Item, int Count) ItemSlot(int category, int index) { var slot = World.Inventory.Categories[category][index]; return (slot.Item, slot.Quantity); }
    public void SetItemSlot(int category, int index, int item, int count)
    {
        if (item == 0xff && count == 0) { World.Inventory.Categories[category][index] = default; return; }   // 8009640c's emptied slot (id 0xff)
        if (item is <= 0 or > 255 || count is < 0 or > 99) throw new InvalidOperationException($"Item slot {category}/{index}: id {item} count {count} has no inventory form.");
        World.Inventory.Categories[category][index] = new ItemStack { Item = item, Quantity = count };
    }
    /// <summary>8004f34c: the field control word (the disc field view starts it at the loaded field).</summary>
    public int CurrentField => Control.Field;
    /// <summary>The field's sprite drawings (the one sprite-bank decoder over the archive's banks and the field VRAM).</summary>
    public FieldSpriteDrawings? Drawings { get; set; }
    public void ActorSprite(int actor, in FieldSpriteSetup setup)
    {
        Sprites.Add((actor, setup));
        if (Drawings?.Bind(Scene, actor, setup) is { } bound) SetUpSprite(actor, setup, bound.Bank, bound.Placement, bound.Asset);
    }
    /// <summary>d6: 800b217c, the frame-rate word (0 at field init, 80070af0). Besides choosing the window transition
    /// length (800b21d6, <see cref="TransitionTicks"/>) it paces the field loop: see <see cref="FrameVblanks"/>.</summary>
    public int DialogueTransitionMode { get; private set; }
    /// <summary>Vertical blanks one field frame lasts at least. The frame (8007554c) reads the blank count at its start
    /// (8007556c VSync(-1) -> s1) and, after its draw (DrawOTag 800758c8), waits until the count reaches s1 + 2 + [800b217c]
    /// (800758d0..800758f0); its VSync(0) (800756cc) makes it at least one. So mode 0 is 30 frames a second, d6 1 is 20,
    /// d6 2 is 15 (the window transitions of 8, 6 and 4 frames keep the same length in time).</summary>
    public int FrameVblanks => System.Math.Max(1, 2 + DialogueTransitionMode);
    public void DialogueTransition(int mode, int ticks) { DialogueTransitionMode = mode; if (ticks >= 0) TransitionTicks = ticks; }
    // ---- dialogue windows: the retail records (FieldDialogueWindows), drawn from their packets (the only dialogue path) ----

    public FieldDialogueWindows DialogueWindows { get; } = new();
    /// <summary>The field's dialogue block (archive section 7, 800adbf0).</summary>
    public byte[] DialogueBlock { get; set; } = [];
    /// <summary>800adbf4 (8007110c): the field's trigger quads.</summary>
    public byte[] TriggerBlock { get; set; } = [];
    /// <summary>Kernel name slots (directory 16 file 1) for name controls; entered names come from XenoWorld.Names.</summary>
    public string[] KernelNames { get; set; } = [];
    /// <summary>
    /// 8009c5a8's gates, each from its owner: 800afd04, a field change loads and fades (map jump 800a5c40 types 2..5; the
    /// transition owner's request); 800adb64 != 0xff, a menu module is pending (Triangle at 80078aa0, fe55..fe5a, fecf,
    /// feda; the field menu owner); 800adb2c, a music bank streams (80085580 until its poll 800854d0 clears it), see
    /// <see cref="MusicStreaming"/>.
    /// </summary>
    public bool DialogueSuppressed => MusicStreaming || Field.Transition.Phase != FieldTransitionPhase.Idle || Field.MainMenuRequested || Field.MenuOpen;
    /// <summary>800adb2c: a music bank streams (set by 80085580, cleared by the poll that ends it, 80085548); the sound
    /// service owns the stream (<see cref="IFieldSound.MusicBankLoading"/>, the same lifetime).</summary>
    public bool MusicStreaming => Sound.MusicBankLoading;
    /// <summary>Overlay table 800ae1e0 (two portrait file numbers per id).</summary>
    public byte[] PortraitFiles => _portraitFiles ??= Overlay[(int)(0x800ae1e0u - Xeno.Disc.FieldVram.OverlayBase)..];
    private byte[]? _portraitFiles;
    /// <summary>Reads the portrait files (directory 4) for <see cref="UploadPortrait"/>; set by the field view.</summary>
    public System.Func<int, byte[]>? PortraitFile { get; set; }
    /// <summary>The portrait each cache slot's pictures hold in VRAM (80070340), -1 before the first upload.</summary>
    private readonly int[] _portraitSlots = [-1, -1, -1];
    /// <summary>8009c1fc / 8009c258: the slot's pictures into the field's VRAM (<see cref="FieldPortraits.Upload"/>).</summary>
    public void UploadPortrait(int slot, int portrait, int file, int second)
    {
        if (PortraitFile == null) throw new InvalidOperationException("Portrait upload without a disc reader.");
        if (Vram == null) throw new InvalidOperationException("Portrait upload without the field's VRAM.");
        FieldPortraits.Upload(Vram.Words, Overlay, slot, PortraitFile(file), PortraitFile(second));
        _portraitSlots[slot] = portrait;
    }
    /// <summary>8007f814 / 80086200 through the one field projection: the camera's view matrix 800afa64 from the view's
    /// eye and target (<see cref="FieldCamera.ViewMatrix"/>), the actor's model matrix (rotation, scale 0x1000, integer
    /// position), H from a0's projection distance.</summary>
    public (int X, int Y) ActorScreenPoint(int actor, int lift)
    {
        var view = Camera.ViewTaken ? Camera.ViewMatrix(Camera.ViewEye, Camera.ViewTarget) : Camera.ViewMatrix(Camera.EyeDrawn, Camera.TargetDrawn);
        return FieldProjection.ActorPoint(view, FieldProjection.ActorMatrix(Actor(actor), ActorPosition(actor)), lift, Math.Max(1, Camera.Projection));
    }

    /// <summary>8007f8dc: the record (<see cref="FieldDialogueWindows.Open"/>, numbers from variables 0x16..0x1c, the anchor's
    /// screen point through the one projection); the window draws from its retail packets (<see cref="WindowsDrawn"/>).</summary>
    public void OpenDialogueWindow(in FieldDialogueRequest request)
    {
        var owner = Interpreter!.Entities[request.Owner];
        var numbers = new int[4]; for (int index = 0; index < 4; index++) numbers[index] = Interpreter.Get(0x16 + 2 * index);
        ushort record = DialogueWindows[request.Window].Flags; // +0x3f4 as 8009c5a8 set it (0x81 / 1, | 0x40)
        int anchor = request.Anchor;
        var window = DialogueWindows.Open(request, owner, Interpreter.Entities[anchor].Flags4, () => ActorScreenPoint(anchor, -0x40), TransitionTicks, numbers, DialogueBlock, WindowPackets);
        bool shown = window.PortraitShown == 1, right = (window.Flags & 0x20) != 0;
        if (shown)
        {
            int slot = (int)(owner.Flags12C >> 2) & 7;
            if (slot >= 3 || _portraitSlots[slot] != owner.DialoguePortrait)
                throw new InvalidOperationException($"Dialogue window {request.Window}: portrait {owner.DialoguePortrait} is not resident in cache slot {slot} (8009c154).");
        }
        if (WindowTrace)
            GD.Print($"WINDOW open frame={DialogueFrames} field={ArchiveField} window={request.Window} x={request.X} y={request.Y} message={request.Message} width={request.Width} height={request.Height} owner={request.Owner} anchor={request.Anchor} mode={request.Mode} facing={request.Facing} flags={request.Flags} record={record} point={window.OpenPoint.X},{window.OpenPoint.Y} portrait={owner.DialoguePortrait} flags12c={owner.Flags12C} transition={TransitionTicks} numbers={string.Join(',', numbers)}");
    }

    /// <summary>The interpreter whose entities the window model reads (+0x80 portrait, +4 off screen) and writes (+0x81).</summary>
    public FieldInterpreter? Interpreter { get; set; }
    /// <summary>The dialogue font and the system text (directory 1 files 4 and 5: 80033558 / 800335f4 at 800197d0 / 80019828).</summary>
    public FieldTextSource? Text { get; set; }
    /// <summary>800b21d6: the window transition length d6 sets (8 at field entry).</summary>
    public int TransitionTicks { get; private set; } = 8;
    /// <summary>Some window record is in use (its closing word +0x3f6 is 0): what a player sees as a window up.</summary>
    public bool WindowsOpen
    {
        get { foreach (var window in DialogueWindows.Windows) if (window.Closing == 0) return true; return false; }
    }
    /// <summary>Some window in use waits for the player: its text stopped (80033cd0: a full page, 02, or the message's end)
    /// or its choice runs (+0x364 = 0). A confirm pressed in a field frame (800c2694 bit 0x20) moves it on.</summary>
    public bool WindowWaiting
    {
        get { foreach (var window in DialogueWindows.Windows) if (window.Closing == 0 && window.Transition == 0 && (window.Text.Stopped != 0 || window.Choice == 0)) return true; return false; }
    }
    /// <summary>The windows in use with what each shows: the lines the text renderer drew from the top line on and the
    /// rectangle 8007e1c0 drew this frame (logs and checks read the retail records, the only dialogue path).</summary>
    public System.Collections.Generic.IEnumerable<(int Window, string Text, (int X, int Y, int Width, int Height) Box)> OpenWindows()
    {
        for (int index = 0; index < FieldDialogueWindows.Count; index++)
            if (DialogueWindows[index].Closing == 0) yield return (index, DialogueWindows[index].Text.Shown(), DialogueWindows[index].Drawn);
    }

    /// <summary>
    /// After the scripts: the windows' frame (800805f4 then 8008004c) with the field frame's pressed (800c2694) and repeat
    /// (800c3900) words (<see cref="FieldInputState.BeginFrame"/>); the strips it loads go to VRAM and its packets to the
    /// presenter (<see cref="WindowsDrawn"/>).
    /// </summary>
    public void DialogueFrame()
    {
        if (Text == null) throw new InvalidOperationException("The field's dialogue text source (font, system text) is not set.");
        _windowFrame.Clear();
        bool wereOpen = System.Linq.Enumerable.Any(DialogueWindows.Windows, w => w.Closing == 0);
        if (WindowTrace)
            for (int index = 0; index < FieldDialogueWindows.Count; index++)
                if (DialogueWindows[index].Closing == 0 && DialogueWindows[index].State == 0) GD.Print($"WINDOW close frame={DialogueFrames} window={index}");
        DialogueWindows.Frame(Field.Input.FramePressed, Field.Input.FrameRepeat, Text, (owner, choice) => Interpreter!.Entities[owner].DialogueChoice = choice, TransitionTicks, WindowPackets, _windowFrame);
        foreach (var (x, y, width, height, words) in _windowFrame.Uploads)
        {
            if (Vram == null) throw new InvalidOperationException("The dialogue text strips have no VRAM to load into.");
            Vram.Words.Write(x, y, width, height, words);
        }
        int frame = DialogueFrames++;
        if (WindowTrace)
        {
            if (System.Linq.Enumerable.Any(DialogueWindows.Windows, w => w.Closing == 0)) GD.Print($"WINDOW shown frame={frame} field={ArchiveField}");
            if ((wereOpen || System.Linq.Enumerable.Any(DialogueWindows.Windows, w => w.Closing == 0)) && (Field.Input.FramePressed | Field.Input.FrameRepeat) != 0)
                GD.Print($"WINDOW pad frame={frame} pressed={Field.Input.FramePressed} repeat={Field.Input.FrameRepeat}");
            for (int index = 0; index < FieldDialogueWindows.Count; index++)
            {
                var window = DialogueWindows[index];
                if (window.Choice == 0 && _choiceWas[index] != 0) GD.Print($"WINDOW choice frame={frame} window={index} lines={window.ChoiceFirst << 4 | window.ChoiceFirst + window.ChoiceCount - 1}");
                _choiceWas[index] = window.Choice;
            }
        }
        WindowsDrawn?.Invoke(_windowFrame);
    }

    private readonly short[] _choiceWas = [-1, -1, -1, -1];
    /// <summary>The windows' frames run so far (one per <see cref="DialogueFrame"/>).</summary>
    public int DialogueFrames { get; private set; }
    /// <summary>Analysis only (XENO_WINDOW_TRACE=1): each window opened and each pad word while windows run, against
    /// <see cref="DialogueFrames"/>, as the retail window oracle's scenarios take them.</summary>
    public static readonly bool WindowTrace = System.Environment.GetEnvironmentVariable("XENO_WINDOW_TRACE") == "1";

    /// <summary>The windows' packets of the last frame (GPU order: <see cref="FieldWindowFrame.Drawn"/>), for the presenter.</summary>
    public event Action<FieldWindowFrame>? WindowsDrawn;
    private readonly FieldWindowFrame _windowFrame = new();
    /// <summary>The window packets' static tables (field overlay 800ade9c..800adf54).</summary>
    public FieldWindowPackets WindowPackets => _windowPackets ??= new FieldWindowPackets(Overlay);
    private FieldWindowPackets? _windowPackets;

    // ---- field camera (FieldCamera registers -> the engine's field camera) ----------------------------------------
    // Retail field units are 16.16 words with y down; the scene keeps (x, -y, z) / 64 and draws it through the mirrored
    // view (XenoHandedness, retail look-at 80073750), so retail headings and points map without a turn.
    private const double FieldUnit = 64.0 * 65536.0;
    public static Vector3 ToScene(Fixed3 point) => new((float)(point.X / FieldUnit), (float)(-point.Y / FieldUnit), (float)(point.Z / FieldUnit));
    public static Fixed3 FromScene(Vector3 point) => new(checked((int)Math.Round(point.X * FieldUnit)), checked((int)Math.Round(-point.Y * FieldUnit)), checked((int)Math.Round(point.Z * FieldUnit)));

    public FieldCamera Camera => Field.Camera;
    /// <summary>Script entity +0x20..+0x28 as the interpreter last wrote them (16.16), with the scene position they were handed
    /// as: the scene keeps floats, so the exact words are kept here while the node stays where they put it. A node moved by
    /// anything else reads back from the scene.</summary>
    private readonly Dictionary<int, (Fixed3 Exact, Vector3 Scene)> _positions = new();
    public bool TryActorPosition(int actor, out Fixed3 position)
    {
        position = default;
        if (!Scene.Actors.TryGetValue(actor.ToString(), out var node)) return false;
        position = _positions.TryGetValue(actor, out var kept) && kept.Scene == node.Position ? kept.Exact : FromScene(node.Position);
        return true;
    }
    public Fixed3 ActorPosition(int actor) => TryActorPosition(actor, out var position) ? position
        : throw new InvalidOperationException($"Field camera: actor {actor} has no scene actor (8009cd7c operand).");


    /// <summary>The frame update's mode bookkeeping (80073230) before the scripts run; rate changes reach the engine.</summary>
    /// <summary>Kernel ratan2 (8004b32c) over the boot executable's octant.</summary>
    public Xeno.Battling.BattlingArctangent Arctangent { get; set; } = null!;
    /// <summary>
    /// The actor draw pass's screen test (80075b44, 80075e84..80075ecc): every sprite actor (+0x58 bit 0x40) whose script
    /// entity lacks +4 bit 0x2000 projects its local (0, -2 * (h / 3), 0), h = (s16)800af9fc, and +4 bit 0x200 says the
    /// point is off screen (<see cref="Xeno.Field.FieldProjection.OffScreen"/>: y + 9 outside 0x143 or x + 0x27 outside 0x18f). 9c and the initialiser (8007ff70) read it.
    /// </summary>
    public void ScreenBounds()
    {
        if (Drawings == null || Interpreter == null) return;
        // 80075040 (the object pass 800748e8, over every object record 800afb10): a model object is drawn only while its
        // object flags (+0x58) lack 0x20: the archive row's flags (e.g. a row's 0x929) for an object no script actor runs,
        // the script entity's (23 / 25 set the bit, 22 / 24 / 16 clear it) for the others.
        if (SceneData is { } data)
            for (int actor = 0; actor < data.Archive.ObjectsCount; actor++)
            {
                var row = data.Archive.Object(actor);
                if (row.Sprite || !Scene.Actors.ContainsKey(actor.ToString())) continue;
                int flags = actor < Interpreter.Entities.Length ? Interpreter.Entities[actor].ObjectFlags : row.Flags;
                bool drawn = (flags & 0x20) == 0;
                if (!_drawnSprites.TryGetValue(actor, out bool shown) || shown != drawn) { _drawnSprites[actor] = drawn; ActorVisible(actor, drawn); }
            }
        ObjectPassLinks();
        ObjectPassTurns();
        ObjectPassOrders();
        ObjectPassBounds();
        int lift = -2 * ((short)Camera.Pitch / 3);
        for (int actor = 0; actor < Interpreter.Entities.Length; actor++)
        {
            var entity = Interpreter.Entities[actor];
            // 80075ee0 / 80075c18: the pass draws a sprite actor only while its object flags (+0x58) lack 0x20 and +4 lacks
            // 0x2000000, whatever set them (the field's load, 23 / 25 / 29, fe c3 / fe c4; 22 / 24 clear them); with +4 bit
            // 0x2000 (80075c64) the pass takes the actor's Gear slot words instead (80076300..80076464) and draws no sprite
            // (the actor's node stays: a Gear slot's rig bound to it is its child).
            if (Drawings.IsSprite(actor) && Scene.Actors.ContainsKey(actor.ToString()))
            {
                if (Scene.SpriteStates.TryGetValue(actor.ToString(), out var sprite))
                {
                    if ((entity.Flags4 & 0x2000) != 0) { if (_gearSlotSprites.Add(actor)) sprite.Visible = false; }
                    else if (_gearSlotSprites.Remove(actor)) sprite.Visible = true;
                }
                bool drawn = (entity.ObjectFlags & 0x20) == 0 && (entity.Flags4 & 0x2000000) == 0;
                if (!_drawnSprites.TryGetValue(actor, out bool shown) || shown != drawn) { _drawnSprites[actor] = drawn; ActorVisible(actor, drawn); }
            }

            if (!Drawings.IsSprite(actor) || (entity.Flags4 & 0x2000) != 0 || !Scene.Actors.ContainsKey(actor.ToString())) continue;
            var (x, y) = ActorScreenPoint(actor, lift);
            entity.Flags4 = Xeno.Field.FieldProjection.OffScreen(x, y) ? entity.Flags4 | 0x200 : entity.Flags4 & ~0x200u;
        }
    }

    /// <summary>
    /// The view heading from the goals, the frame update 80073230 (<see cref="FieldCamera.Frame"/>: tracks, follow goals,
    /// easing) and the screen layers, after the frame's scripts (800739c0); the engine draws the drawn eye and target FieldCamera leaves (its own follow camera, tracks
    /// and response stay off on the disc path: the scene is always in script mode).
    /// </summary>
    public void CameraFrame()
    {
        // 80073a80: the view heading from the goals before the camera's step (80073ae4 -> 80073230); the opener's camera
        // octant reads it.
        if (Arctangent != null)
        {
            Camera.ViewHeading = (short)(Arctangent.Atan2(Camera.TargetGoal.Z - Camera.EyeGoal.Z, Camera.TargetGoal.X - Camera.EyeGoal.X) - 0x400);
        }
        Camera.Frame(this);
        // 80071cb4 -> 80071a8c: the layers advance while the field loop's screen state is 2; the 800adc08 hold (b4 sets
        // it, b3 and the field entry clear it) keeps a finished layer active.
        if (Screen.Loop == 2) for (int layer = 0; layer < FieldScreen.Layers; layer++) Screen.Frame(layer, hold: Screen.Hold == 1);
        DrawBoundaryFrame();
        Control.TurnFrame();                                                          // 800749e4..80074a44
        Scene.SetCameraScriptMode(true);
        // 80074108 (every frame's draw): SetGeomScreen(800af9f8): the projection plane is the camera distance word, which the
        // camera's initialisation sets to 0x200 (8007266c) and a0, b6 and the zoom step (80072dd4) change.
        if (Camera.Distance > 0 && Camera.Distance != _projectionApplied) { Camera.Projection = Camera.Distance; CameraChanged(CameraChange.Geometry); }
        Camera.TakeView(Control.StartFrames);
        DepthCueFrame();
        ModelLightFrame();
        var placed = Scene.SetCameraView(ToScene(Camera.ViewEye), ToScene(Camera.ViewTarget));
        if (placed != Error.Ok) throw new InvalidOperationException($"Field camera: the engine refused the view (eye {Camera.ViewEye}, target {Camera.ViewTarget}): {placed}.");
    }

    private readonly System.Collections.Generic.Dictionary<int, bool> _drawnSprites = new();
    /// <summary>Sprite actors the draw pass leaves to their Gear slot (+4 bit 0x2000): their sprite is hidden while it is set.</summary>
    private readonly HashSet<int> _gearSlotSprites = new();
    private int _projectionApplied;
    private float? _unlimitedFar;
    private int _drawnBoundary = -1;
    private bool? _secondList;
    /// <summary>
    /// The ordering-table boundary (800b21d4, <see cref="FieldControl.DrawBoundary"/>): without the second list 800adb4c the
    /// slots past it are not drawn (80075864..800758b4), a far cull at <see cref="FieldControl.DrawDistance"/>. 800adb4c is
    /// set at field load (80071970..80071990) when the background gradient was set (800b00b2, fe 82) or an object that is
    /// not a sprite has object flag 0x8000 (8007469c); then every slot is drawn.
    /// </summary>
    private void DrawBoundaryFrame()
    {
        if (Interpreter is not { } vm) return;
        // 8007469c reads every object record (800afb10, as many as the archive's rows), not only those a script actor runs.
        _secondList ??= Pictures.GradientSet != 0 || SceneData is { } data && System.Linq.Enumerable.Any(data.Archive.Objects(), row => (row.Flags & 0x40) == 0 && (row.Flags & 0x8000) != 0);
        int boundary = Control.DrawBoundary;
        if (boundary == _drawnBoundary) return;
        _drawnBoundary = boundary;
        float unlimited = _unlimitedFar ??= Scene.Camera.Far;
        Scene.Camera.Far = !_secondList.Value && FieldControl.DrawDistance(boundary) is { } far ? Math.Max(Scene.Camera.Near * 2, far) : unlimited;
    }

    /// <summary>Script entity +0x72 (the walk step 8007b814 / 8007bac0 and placement 8009e75c write it).</summary>
    public int ActorWalkHeight(int actor) => Actor(actor).WalkHeight;

    public FieldScreen Screen => Field.Screen;
    public FieldControl Control => Field.Control;
    /// <summary>8003fa38 on the campaign's one kernel seed (XenoWorld.NextRandom).</summary>
    public int KernelRandom() => World.NextRandom();
    /// <summary>
    /// 98 / 12's busy test (800932fc..80093338), each word from its owner:
    /// 8004f308 == -1, the field music step has work left (XenoSound.PendingMusic: 80085b20 arms it, 80078b5c steps it);
    /// 800adb2c, the overlay file loader 80085560 has a read in flight (its one caller is the music bank load 80085bcc):
    /// <see cref="MusicStreaming"/>;
    /// 800adb90, fe 4a's file read waits for fe 4b (set 8008ae10, cleared 8008aa04): FieldInterpreter.FileReadPending.
    /// </summary>
    public bool FieldBusy => MusicStreaming || Sound.PendingMusic == -1 || (Interpreter?.FileReadPending ?? 0) != 0;
    private readonly Dictionary<int, byte[]> _actorFiles = new();
    /// <summary>fe 4a: the file's words (the copy install's directory 4).</summary>
    public void ReadActorFile(int actor, int file) => _actorFiles[actor] = ReadFieldFile(file);
    /// <summary>fe 4b: the file the actor's drawn object takes as +0x4c (80021bf0); the reader of that word is not traced, so
    /// the file stays with the actor here.</summary>
    public readonly Dictionary<int, byte[]> BoundActorFiles = new();
    public void BindActorFile(int actor) { if (_actorFiles.Remove(actor, out var words)) { BoundActorFiles[actor] = words; AlternateSet(actor); } }
    /// <summary>98 / 12: the one transition owner takes the change (scripts stop while it is pending, 800adb1c) and
    /// the disc field view hands it to the title loop.</summary>
    public void FieldChangeRequested()
    {
        var control = Control;
        if (!Field.Transition.Request(new FieldDestination(control.Field, Interpreter!.Variables.Read(2, unsigned: true), control.TransitionMode, control.TransitionTicks), new PresentationReceipt(0, 0, 0), approach: false))
            throw new InvalidOperationException($"Field change to {control.Field}: the transition owner already has one ({Field.Transition.Phase}).");
    }
    public FieldLighting Lighting => Field.Lighting;
    /// <summary>fe 3f: the back colour lights every model (the scene's ambient light, in the document's linear space).
    /// e5 sets the depth cue (800b218e): from then on every model draws in column 4 / 5 (80073e38), where only the textured
    /// flat records are cued and the others draw as in column 0, so the back colour stays the ambient light; the cue
    /// itself is applied each frame by <see cref="DepthCueFrame"/>.</summary>
    public void LightingChanged(bool fog)
    {
        var lighting = Lighting;
        var error = Scene.SetAmbientLight(Color.Color8(lighting.AmbientRed, lighting.AmbientGreen, lighting.AmbientBlue), true);
        if (error != Error.Ok) throw new InvalidOperationException($"Field lighting: the engine refused {(fog ? "e5" : "fe 3f")} ({error}).");
        if (fog) DepthCueFrame();
        ModelLightFrame();
    }

    /// <summary>
    /// Column 1 (80073e38: object flags &amp; 0xc set, no cue) relights records 0..3, 8 and 9 of each object every frame
    /// (8002ed20, 8002f2e0, 8002f6b4, 8002f4b4, 8002f8d0, 8002fae8: NCCS / NCS / NCCT / NCT of the model's normals). The
    /// object draw 800748e8 sets LLM = L x M (80030b14 from 80074ffc): L the view setup's light rows (80059f64, 8006fdec),
    /// M the object's projection matrix (the view 800afa64 with the world scale, x the object's rotation) halved
    /// (ScaleMatrix 0x800 at 80074ff0); so the lights turn with the camera and their strength is half the world scale.
    /// BK = the view setup's ambient &lt;&lt; 4 (80030c40 from 8007501c, 800afb04); LCM is the colour matrix 8006fdec loaded,
    /// which nothing in a field loads again (the fe 3d / fe 3e matrices 800b221c / 800b223c and the fe 3f back colour reach
    /// only a Gear field's mecha draw, 8007520c -&gt; 801e7d14, behind 800b2264). The engine's vertex light (GteColourSteps: NCS's 4096 and 128 steps) takes the rows of
    /// L x (view / 2) as world directions in scene axes (y negated; the object's rotation is the view's own transform) and
    /// LCM / BK in texture-modulation units (2 / 4096: IR' / 16 is the packet colour, 128 = 1). While the cue is set every
    /// model draws in column 4 / 5, which relights nothing. Runs every frame after the view is taken.
    /// </summary>
    public void ModelLightFrame()
    {
        if (SceneData is not { } data) return;
        (Vector3, Vector3, Vector3, Vector3, Vector3, Vector3, Vector3)? key = null;
        if (Lighting.Fog == 0)
        {
            var gte = _viewLighting ??= new Xeno.Disc.FieldLighting(data.View);
            var view = Camera.ViewTaken ? Camera.ViewMatrix(Camera.ViewEye, Camera.ViewTarget) : Camera.ViewMatrix(Camera.EyeDrawn, Camera.TargetDrawn);
            Vector3 Direction(int row)
            {
                // 80030b14: LLM column k = L x (M column k) >> 12, M = ScaleMatrix(view, 0x800) (each element x 0x800 >> 12).
                Span<int> d = stackalloc int[3];
                for (int k = 0; k < 3; k++) { long sum = 0; for (int i = 0; i < 3; i++) sum += (long)gte.Llm[row, i] * (view[i, k] * 0x800 >> 12); d[k] = (int)Math.Clamp(sum >> 12, -0x8000, 0x7fff); }
                return new(d[0] / 4096f, -d[1] / 4096f, d[2] / 4096f);
            }
            Vector3 Colour(int column) => new(gte.Lcm[0, column] / 2048f, gte.Lcm[1, column] / 2048f, gte.Lcm[2, column] / 2048f);
            key = (Direction(0), Direction(1), Direction(2), Colour(0), Colour(1), Colour(2), new Vector3(gte.Bk[0] / 2048f, gte.Bk[1] / 2048f, gte.Bk[2] / 2048f));
        }
        if (_shownModelLight == key && _modelLightSet) return;
        _shownModelLight = key; _modelLightSet = true;
        VertexLight? light = key is { } k2 ? new VertexLight(k2.Item7, [k2.Item1, k2.Item2, k2.Item3], [k2.Item4, k2.Item5, k2.Item6], GteColourSteps.Normal, GteColourSteps.Shade, GteColourSteps.Limit) : null;
        var error = Scene.SetVertexLight(light, FieldDiscDocument.ObjectLightSet);
        if (error != Error.Ok) throw new InvalidOperationException($"Field model light: the engine refused {key} ({error}).");
        if (light != null && !_lightShown) { _lightShown = true; GD.Print($"XENO_MODEL_LIGHT {key}"); }
    }
    private (Vector3, Vector3, Vector3, Vector3, Vector3, Vector3, Vector3)? _shownModelLight; private bool _modelLightSet;
    private bool _lightShown;
    private Xeno.Disc.FieldLighting? _viewLighting;

    /// <summary>The GTE's DQA / DQB as the field leaves them (<see cref="GteDepthCue"/>).</summary>
    private GteDepthCue _gteDepthCue = GteDepthCue.InitGeom;
    private ModelDepthCue? _shownDepthCue;
    /// <summary>
    /// The depth cue of one frame while 800b218e is set: 80074938..80074990 put the cue colour 800b2190 in RGBC (8002c6e0 to
    /// 80059598, loaded by every cued record), the fog colour 800b2194 as the far colour (SetFarColor 8004a10c) and run
    /// SetFogNearFar(800b2198, 800b219a, 800af9f8). A cued record (8002ef0c / 8002f0e4 / 8002fcfc / 8002ff0c) then writes
    /// DPCS(RGBC) with IR0 = clamp((DQB + DQA * H / SZ) &gt;&gt; 12, 0, 1000h) of its last vertex as the packet colour and clears
    /// the raw-texture bit, so the GPU draws texel * lerp(cue, fog, IR0 / 1000h) / 80h: the engine's multiplicative model
    /// depth cue with near = cue / 80h, far = fog / 80h and p = DQB / 2^24 + DQA * H * 2^16 / 2^24 / SZ. SZ is the depth
    /// through the view matrix, which carries the world scale (800afac4, ScaleMatrix in FieldCamera.ViewMatrix): SZ = 64 x
    /// the world scale / 1000h x the scene depth.
    /// </summary>
    private void DepthCueFrame()
    {
        var lighting = Lighting;
        if (lighting.Fog == 0) return;
        _gteDepthCue = _gteDepthCue.FogNearFar(lighting.FogNear, lighting.FogFar, Camera.Distance);
        int h = Math.Max(1, Camera.Projection);
        var cue = new ModelDepthCue(new Color(lighting.CueRed / 128f, lighting.CueGreen / 128f, lighting.CueBlue / 128f), new Color(lighting.FogRed / 128f, lighting.FogGreen / 128f, lighting.FogBlue / 128f),
            _gteDepthCue.Dqb / 16777216f, (float)(_gteDepthCue.Dqa * (double)h * 65536 / 16777216 / (64.0 * Camera.WorldScale / 4096)));
        if (_shownDepthCue == cue) return;
        var error = Scene.SetModelDepthCue(cue);
        if (error != Error.Ok) throw new InvalidOperationException($"Field depth cue: the engine refused {cue} ({error}).");
        if (_shownDepthCue == null) GD.Print($"XENO_DEPTH_CUE near={lighting.CueRed:x2}{lighting.CueGreen:x2}{lighting.CueBlue:x2} far={lighting.FogRed:x2}{lighting.FogGreen:x2}{lighting.FogBlue:x2} dqa={_gteDepthCue.Dqa} dqb={_gteDepthCue.Dqb} h={h} surfaces={Scene.DepthCuedSurfaces}");
        _shownDepthCue = cue;
    }

    /// <summary>800760ac..800760e8: with the depth cue on, a sprite's colour is DPCS(RGBC) at the IR0 of its own transform
    /// (the RTPS at 80075e4c of its origin through the view and its model matrix), handed to 80021b98.</summary>
    private (byte Red, byte Green, byte Blue) SpriteDepthCue(int actor)
    {
        var lighting = Lighting; int h = Math.Max(1, Camera.Projection);
        var view = Camera.ViewTaken ? Camera.ViewMatrix(Camera.ViewEye, Camera.ViewTarget) : Camera.ViewMatrix(Camera.EyeDrawn, Camera.TargetDrawn);
        var point = FieldProjection.Rtps(PsxGte.CompMatrix(view, FieldProjection.ActorMatrix(Actor(actor), ActorPosition(actor))), (0, 0, 0), h, FieldProjection.OffsetX, FieldProjection.OffsetY);
        int ir0 = _gteDepthCue.Ir0(FieldProjection.Divide(h, point.Z));
        static byte Channel(byte near, byte far, int ir0) => (byte)Math.Clamp(near + ((far - near) * ir0 >> 12), 0, 255);
        return (Channel(lighting.CueRed, lighting.FogRed, ir0), Channel(lighting.CueGreen, lighting.FogGreen, ir0), Channel(lighting.CueBlue, lighting.FogBlue, ir0));
    }
    public bool MenuDisabled { get => Field.MenuDisabled; set => Field.MenuDisabled = value; }
    public bool CompassHidden { get => Field.CompassHidden; set => Field.CompassHidden = value; }
    /// <summary>f1 started a screen colour layer: the engine's screen effect moves to the colour the layer reaches
    /// (current + step * frames) over the same frames. Modes 0 mix at half opacity, 1 add, 2 subtract, 3 add at a
    /// quarter: the PSX semi-transparency rates, as the converter's screen.color_effect lowering mapped them.</summary>
    public void ScreenChanged(int layer)
    {
        var effect = Screen.Effects[layer];
        if (layer == 0)
        {
            // Layer 0 is the fader (80071dcc / 80071e58: grey, mode 2, to 0xff00 or from it): the engine's screen fader
            // goes to black or from it over the same frames; with no frames (a zero divisor) it stays where it starts.
            if (effect.Mode != 2 || effect.Red != effect.Green || effect.Red != effect.Blue) throw new InvalidOperationException($"Screen layer 0 is the fader; mode {effect.Mode} colour {effect.Red:x}/{effect.Green:x}/{effect.Blue:x} is not a fade.");
            if (effect.Active == 0) Scene.FadeScreen(fadeIn: true, 1);
            else if ((short)effect.Ticks > 0) { float level = effect.Red / 65280f, end = effect.RedStep < 0 ? 0 : 1; Scene.SetScreenFade(ScreenFadeMode.Mix, level, (end - level) / effect.Ticks); }
            else Scene.FadeScreen(fadeIn: effect.Red == 0, 1);
            return;
        }
        float Channel(int value, int step) => Math.Clamp((value + (long)step * effect.Ticks) / 65280f, 0, 1);
        var (blend, gain, alpha) = SemiTransparency(effect.Mode, "f1 8008b248");
        var error = Scene.SetScreenColorEffect(new Color(Channel(effect.Red, effect.RedStep), Channel(effect.Green, effect.GreenStep), Channel(effect.Blue, effect.BlueStep), alpha), Math.Max(1, effect.Ticks), blend, false, gain, releaseWhenZero: true);
        if (error != Error.Ok) throw new InvalidOperationException($"Screen effect: the engine refused layer {layer} ({error}).");
    }

    /// <summary>The PSX semi-transparency rate of a screen tile as the engine's screen effect blend: 0 mixes at half
    /// opacity, 1 adds, 2 subtracts, 3 adds a quarter. Field layers (f1) and the battle fader (800b39c0) draw the same tile.</summary>
    public static (CanvasItemMaterial.BlendModeEnum Blend, float Gain, float Alpha) SemiTransparency(int mode, string caller) => mode switch
    {
        0 => (CanvasItemMaterial.BlendModeEnum.Mix, 1f, .5f), 1 => (CanvasItemMaterial.BlendModeEnum.Add, 1f, 1f),
        2 => (CanvasItemMaterial.BlendModeEnum.Sub, 1f, 1f), 3 => (CanvasItemMaterial.BlendModeEnum.Add, .25f, 1f),
        _ => throw new InvalidOperationException($"Screen effect mode {mode} ({caller}) is not a semi-transparency rate."),
    };
    /// <summary>
    /// fe 26 / fe 27 through the engine's screen distortion (a 20 x 14 grid of the 320 x 224 frame whose column vertices
    /// move across by amplitude.x * sin(phase.x + u * frequency.x) and row vertices down by amplitude.y * sin(phase.y + v *
    /// frequency.y), the phases advancing by speed each tick, the parameters moving linearly over the frames): A / 320 and
    /// B / 224 of the frame, C * 20 and D * 14 (one step per column / row) and E, F as angles (4096 per turn); rcos is
    /// sin a quarter turn on, so the phases start at 800b20b0 / 800b20b2 + a quarter turn.
    /// </summary>
    public void ScreenWarpChanged(ScreenWarpChange change)
    {
        var warp = Screen.Warp; var error = Error.Ok;
        switch (change)
        {
            case ScreenWarpChange.Started:
            {
                float Target(int index) => (short)((warp.Values[index] + (long)warp.Steps[index] * warp.Ticks) >> 16);
                var grid = new Vector2I(20, 14); const float turn = Mathf.Tau / 4096;
                error = Scene.PrepareScreenDistortion(grid);
                // The draw links into one ordering-table slot (800a51b4..800a5580), so the GPU runs it last-linked first: the
                // 15 moves that save frame lines b0h..e0h to the strip at (3c0h, 0) (800aeb24, 800a54a0..800a5520); grid rows
                // 0..12 (800a4a44..800a4a7c: frame lines 16 j..16 j + 16) drawn in place 20h lower, 16 j + 20h + wave (row 0's
                // top fixed at 20h, 800a535c..800a5374; row 12's bottom at f0h, 800a52d8); the move (GP0 80h) of lines 20h..e0h up
                // to 0 (SetDrawMove 80043e4c, [800b20b4]); last rows 14..16 from the strip at 16 j - 30h + wave (bottom fixed at
                // e0h, 800a50cc..800a5130). The picture ends where the frame was: offset 0.
                if (error == Error.Ok) error = Scene.SetScreenDistortionOffset(Vector2.Zero);
                // 800a5378..800a5420: a vertex moves by whole pixels ((rcos(phase) * A) >> 12, floored), the outer columns keep x 0 /
                // 140h (800a50c0, 800a509c) and the top and bottom rows their lines (pinned border); the tiles sample the copied
                // frame at whole texels.
                if (error == Error.Ok) error = Scene.SetScreenDistortionQuantum(new Vector2(1 / 320f, 1 / 224f), true);
                if (error == Error.Ok && !Scene.ScreenWarp.Visible) error = Scene.SetScreenDistortionPhase(new(warp.PhaseX * turn + Mathf.Pi / 2, warp.PhaseY * turn + Mathf.Pi / 2));
                if (error == Error.Ok) error = Scene.SetScreenDistortion(grid, new(Target(0) / 320f, Target(1) / 224f), new(Target(2) * 20 * turn, Target(3) * 14 * turn), new(Target(4) * turn, Target(5) * turn), warp.Ticks);
                break;
            }
            case ScreenWarpChange.Releasing: error = Scene.StopScreenDistortion(Math.Max(1, (int)warp.Ticks)); break;
            case ScreenWarpChange.Stopped: error = Scene.StopScreenDistortion(0); break;
            case ScreenWarpChange.Freed: error = Scene.StopScreenDistortion(0, release: true); break;
        }
        if (error != Error.Ok) throw new InvalidOperationException($"Screen distortion ({change}): the engine refused it ({error}).");
    }

    private bool _warpDriven;
    /// <summary>
    /// 800a4dac's draw after its state step (<see cref="FieldScreenWarp.Frame"/>, from the draw pass 80075638): column i of
    /// the grid moves by (rcos(800b20b0 + C i) A) &gt;&gt; 12 and row j by (rcos(800b20b2 + D j) B) &gt;&gt; 12 with this frame's
    /// parameters (high halves) and phases; the scene's wave takes exactly these every frame (whole pixels, the engine's own
    /// speed stopped). When the distortion has ended (800b2078 clear) the scene's stops.
    /// </summary>
    public void ScreenWarpFrame()
    {
        var warp = Screen.Warp;
        if (warp.Active == 0)
        {
            if (_warpDriven && Scene.StopScreenDistortion(0) != Error.Ok) throw new InvalidOperationException("Screen distortion: the engine refused to stop it.");
            _warpDriven = false; return;
        }
        const float turn = Mathf.Tau / 4096;
        var error = Scene.SetScreenDistortionWave(new Vector2I(20, 14), new(warp.High(0) / 320f, warp.High(1) / 224f), new(warp.High(2) * 20 * turn, warp.High(3) * 14 * turn),
            new(warp.PhaseX * turn + Mathf.Pi / 2, warp.PhaseY * turn + Mathf.Pi / 2));
        if (error != Error.Ok) throw new InvalidOperationException($"Screen distortion: the engine refused this frame's wave ({error}).");
        _warpDriven = true;
    }

    public void BackgroundChanged()
    {
        if (Scene.SetScreenBackground(Color.Color8(Screen.BackgroundRed, Screen.BackgroundGreen, Screen.BackgroundBlue)) != Error.Ok) throw new InvalidOperationException("Screen background: the engine refused the e7 colour.");
    }

    public void CameraChanged(CameraChange change)
    {
        var camera = Camera; Error error = Error.Ok;
        switch (change)
        {
            case CameraChange.Geometry:
                // a0: H = distance (8004a14c); the scene camera's vertical field of view spans the 224-line screen at
                // that plane, its distance is retail distance / 32 (the follow update 80072b70 places the eye at
                // 2 * distance field units), the heading is 4096 per turn.
                if (camera.Projection <= 0) throw new InvalidOperationException($"Field camera: projection distance {camera.Projection} (a0 8009ba7c) must be positive.");
                error = Scene.SetCameraGeometry(camera.Distance / 32f, Mathf.RadToDeg(2 * MathF.Atan(112f / camera.Projection)), (float)(camera.Heading * Math.Tau / 4096), camera.Pitch, camera.Projection / 128f);
                _projectionApplied = camera.Projection;
                break;
            case CameraChange.Shake:
                // The shake reaches the view through the look-at offset (FieldCamera.ShakeOffset, 80073b08), drawn with the
                // frame's view; the engine's own camera shake is not used.
                break;
        }
        if (error != Error.Ok) throw new InvalidOperationException($"Field camera: the engine refused {change} ({error}).");
    }
    /// <summary>The actor stands at the 16.16 point (the scene node takes it; the engine keeps the position).</summary>
    public void MoveActorTo(int actor, Fixed3 position)
    {
        RetireSceneCollision();
        var placed = Scene.SetActorPosition(Id(actor), ToScene(position));
        if (placed != Error.Ok) throw new InvalidOperationException($"Field actor {actor} cannot move: {placed}.");
        if (Scene.Actors.TryGetValue(Id(actor), out var node)) _positions[actor] = (position, node.Position);
        Actor(actor).ModelPosition = position;   // the drawn object (field entity +4) +0..+8 takes it too (800990e8..80099174)
    }
    /// <summary>80081f80: the model faces the walk direction (as rotation y, 4096 per turn).</summary>
    public void FaceDirection(int actor, int direction)
    {
        if (Scene.Actors.TryGetValue(Id(actor), out var node)) node.Rotation = node.Rotation with { Y = (short)direction * Mathf.Tau / 4096 };
    }
    /// <summary>Kernel ratan2 8004b32c over the executable's octant (BattlingArctangent.FromExecutable).</summary>
    public int Ratan2(int a, int b) => (Arctangent ?? throw new InvalidOperationException("The field host has no ratan2 table.")).Atan2(a, b);
    /// <summary>8007b1c4 on the field's walkmesh (<see cref="Xeno.Disc.WalkmeshLayer.Surface"/>): the triangle of walk layer
    /// <paramref name="layer"/> under (x, z) and its height (field units, y down); -1 off the layer.</summary>
    public int SurfaceAt(int layer, int x, int z, out int height)
    {
        height = 0;
        if (Walkmesh == null || (uint)layer >= (uint)Walkmesh.Layers.Length) return -1;
        return Walkmesh.Layers[layer].Surface(x, z, out height);
    }
    public int WalkLayers => Scene.WalkmeshLayers.Length;
    /// <summary>Field entity +0x58 bit 0x20: the scene draws the actor or not.</summary>
    public void ActorVisible(int actor, bool visible) { if (Scene.Actors.TryGetValue(Id(actor), out var node)) node.Visible = visible; }
    /// <summary>Entity +0x10: the actor's walk layer in the scene (as 8009fa54's entrance layer).</summary>
    public void SetActorLayer(int actor, int layer) => Scene.ActorWalkmeshes[Id(actor)] = layer;
    /// <summary>e8/e9: the drawn position of the given axes (whole field units; y grows downward).</summary>
    public void SetDrawnPosition(int actor, int? x, int? y, int? z)
    {
        if (!Scene.Actors.TryGetValue(Id(actor), out var node)) throw new InvalidOperationException($"Field actor {actor} has no scene node.");
        var at = node.Position;
        if (x is int px) at.X = px / 64f;
        if (y is int py) at.Y = -py / 64f;
        if (z is int pz) at.Z = pz / 64f;
        Scene.SetActorPosition(Id(actor), at);
    }
}
