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
    public int Buttons => Field.Input.Buttons;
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
    /// <summary>80080968: the material word of the triangle under the actor on its layer (the scene's triangles are the
    /// walkmesh's, in order).</summary>
    public int SurfaceMaterial(int actor)
    {
        if (Walkmesh == null || !Scene.Actors.TryGetValue(Id(actor), out var node)) return 0;
        int layer = Scene.ActorWalkmeshes.GetValueOrDefault(Id(actor));
        if ((uint)layer >= (uint)Scene.WalkmeshLayers.Length || layer >= Walkmesh.Layers.Length) return 0;
        var hit = Scene.SurfacePosition(node.Position, -1, Scene.WalkmeshLayers[layer], new SurfaceConstraints(IgnoreMaterial: true));
        return hit.Ok && hit.Triangle < Walkmesh.Layers[layer].Triangles.Length ? (int)Walkmesh.Materials[Walkmesh.Layers[layer].Triangles[hit.Triangle].Material] : 0;
    }
    /// <summary>fe 06: the material index of the walkmesh triangle under the actor on its layer (the scene's triangles are the
    /// walkmesh's, in order).</summary>
    public int SurfaceMaterialIndex(int actor)
    {
        if (Walkmesh == null || !Scene.Actors.TryGetValue(Id(actor), out var node)) return 0;
        int layer = Scene.ActorWalkmeshes.GetValueOrDefault(Id(actor));
        if ((uint)layer >= (uint)Scene.WalkmeshLayers.Length || layer >= Walkmesh.Layers.Length) return 0;
        var hit = Scene.SurfacePosition(node.Position, -1, Scene.WalkmeshLayers[layer], new SurfaceConstraints(IgnoreMaterial: true));
        return hit.Ok && hit.Triangle < Walkmesh.Layers[layer].Triangles.Length ? Walkmesh.Layers[layer].Triangles[hit.Triangle].Material : 0;
    }
    /// <summary>80: the material table word changes (the one walkmesh's <see cref="Xeno.Disc.FieldWalkmesh.Materials"/>), and
    /// every scene triangle of that material takes its walk rules again (as FieldDiscDocument made them).</summary>
    public void SetSurfaceMaterial(int material, int part, int value)
    {
        if (Walkmesh == null || (uint)material >= (uint)Walkmesh.Materials.Length) throw new InvalidOperationException($"80 changes material {material} of a walk surface with {Walkmesh?.Materials.Length ?? 0}.");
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
    /// <summary>A model surface's plane normal the controlled actor's step wrote (+0x50..+0x58, 80084338); the actor's next move
    /// takes the walk surface's again.</summary>
    private readonly Dictionary<int, (int X, int Y, int Z)> _surfaceNormals = new();
    public void SetSurfaceNormal(int actor, (int X, int Y, int Z) normal) => _surfaceNormals[actor] = normal;
    public (int X, int Y, int Z) SurfaceNormal(int actor)
    {
        if (_surfaceNormals.TryGetValue(actor, out var written)) return written;
        if (Walkmesh == null || !Scene.Actors.TryGetValue(Id(actor), out var node)) return default;
        int layer = Scene.ActorWalkmeshes.GetValueOrDefault(Id(actor));
        if ((uint)layer >= (uint)Scene.WalkmeshLayers.Length || layer >= Walkmesh.Layers.Length) return default;
        var hit = Scene.SurfacePosition(node.Position, -1, Scene.WalkmeshLayers[layer], new SurfaceConstraints(IgnoreMaterial: true));
        return hit.Ok && hit.Triangle < Walkmesh.Layers[layer].Triangles.Length ? Walkmesh.Layers[layer].Normal(hit.Triangle) : default;
    }
    public int ActorGround(int actor)
    {
        if (!Scene.Actors.TryGetValue(Id(actor), out var node) || Scene.WalkmeshLayers.Length == 0) return 0;
        int layer = Scene.ActorWalkmeshes.GetValueOrDefault(Id(actor));
        if ((uint)layer >= (uint)Scene.WalkmeshLayers.Length) return 0;
        var hit = Scene.SurfacePosition(node.Position, -1, Scene.WalkmeshLayers[layer], new SurfaceConstraints(IgnoreMaterial: true));
        return hit.Ok ? (int)Math.Round(-hit.Position.Y * 64) : 0;
    }
    /// <summary>800b2344 / 800b2346 (<see cref="XenoFieldState.Launch"/>).</summary>
    public int LaunchEnabled => Field.Launch.Enabled;
    public int LaunchAnimation => Field.Launch.Animation;
    /// <summary>800b218c / 800b2178 (<see cref="XenoFieldState.SurfacePushScale"/>, <see cref="XenoFieldState.SurfacePushHeading"/>).</summary>
    public int SurfacePushScale { get => Field.SurfacePushScale; set => Field.SurfacePushScale = value; }
    public int SurfacePushHeading { get => Field.SurfacePushHeading; set => Field.SurfacePushHeading = value; }
    /// <summary>8007b814 / 8007bac0: the step along the walk surface as the scene's one mover (FieldScene.MoveActor:
    /// walk surface, slides, layers) would take it, handed back without moving the actor (its node, triangle, layer and
    /// heading are restored); the move commits in <see cref="CommitActor"/> after the controlled actor's step. False when
    /// the actor has no surface under it or the mover cannot take the step.</summary>
    public bool WalkActor(int actor, ref Fixed3 step, int? elevation = null)
    {
        string id = Id(actor);
        if (!Scene.Actors.TryGetValue(id, out var node)) return false;
        Relocate(id, node);
        var before = node.Position; bool player = id == Scene.PlayerId;
        int triangle = player ? Scene.PlayerTriangle : Scene.ActorSteering.GetValueOrDefault(id)?.Triangle ?? -1;
        bool hadLayer = Scene.ActorWalkmeshes.TryGetValue(id, out int layer); var walkLayer = Scene.WalkLayer;
        bool hadHeading = Scene.ActorHeadings.TryGetValue(id, out float heading);
        bool moved = Move(id, node, step, elevation);
        var after = node.Position;
        Scene.SetActorPosition(id, before); node.Position = before; _located[id] = before;
        if (player) { Scene.PlayerTriangle = triangle; Scene.WalkLayer = walkLayer; }
        else if (Scene.ActorSteering.TryGetValue(id, out var steering)) steering.Triangle = triangle;
        if (hadLayer) Scene.ActorWalkmeshes[id] = layer; else Scene.ActorWalkmeshes.Remove(id);
        if (hadHeading) Scene.ActorHeadings[id] = heading; else Scene.ActorHeadings.Remove(id);
        if (!moved) return false;
        // The step the mover took (16.16 field units, y down); an unchanged step keeps its exact words.
        int x = (int)Math.Round((after.X - before.X) * FieldUnit), z = (int)Math.Round((after.Z - before.Z) * FieldUnit), y = (int)Math.Round(-(after.Y - before.Y) * FieldUnit);
        if (Math.Abs(x - step.X) > 0x10 || Math.Abs(z - step.Z) > 0x10) step = new(x, y, z); else step = step with { Y = y };
        return true;
    }
    /// <summary>80084a40: the actor moves by its velocity through the scene's one mover.</summary>
    public void CommitActor(int actor, Fixed3 velocity, int? elevation)
    {
        _surfaceNormals.Remove(actor);
        string id = Id(actor);
        if (Scene.Actors.TryGetValue(id, out var node)) Move(id, node, velocity, elevation);
    }
    /// <summary>800c2694 (<see cref="XenoFieldState.Input"/>).</summary>
    public int PressedButtons => Field.Input.FramePressed;
    /// <summary>One step of the scene's mover. The scene's own actor collision is off for every disc actor: the field's
    /// collision is the controlled actor's step (FieldInterpreter.ControlledStep, 80084158).</summary>
    private bool Move(string id, Node3D node, Fixed3 step, int? elevation)
    {
        RetireSceneCollision(); Relocate(id, node); MovementClasses(id);
        var move = new Vector3((float)(step.X / FieldUnit), 0, (float)(step.Z / FieldUnit));
        var before = node.Position;
        if (move.LengthSquared() >= 1e-12f)
        {
            float baseSpeed = id == Scene.PlayerId ? Scene.MovementSpeed : Scene.ActorSpeeds.GetValueOrDefault(id, Scene.DefaultActorSpeed) * Scene.ActorTimeScales.GetValueOrDefault(id, 1);
            Scene.MoveActor(move.Normalized(), 1.0 / 30, id, speedScale: move.Length() * 30 / baseSpeed);
        }
        bool moved = move.LengthSquared() < 1e-12f || node.Position.DistanceSquaredTo(before) > 1e-12f;
        if (moved && elevation is int y && node.Position.Y != -y / 64f) Scene.SetActorPosition(id, node.Position with { Y = -y / 64f });
        _located[id] = node.Position;
        return moved;
    }
    /// <summary>Where the mover last left each actor. An actor found elsewhere was placed by something else (a script's
    /// placement, party staging, a battle return): the mover's triangle for it (the scene's start triangle for the next
    /// projection) belongs to the old place, so it is dropped and the mover locates the actor afresh, as retail's walk
    /// finds the triangle under the actor's own position (8007b1c4) every time.</summary>
    private readonly System.Collections.Generic.Dictionary<string, Vector3> _located = new();
    private void Relocate(string id, Node3D node)
    {
        if (_located.TryGetValue(id, out var at) && at == node.Position) return;
        if (id == Scene.PlayerId) Scene.PlayerTriangle = -1;
        else if (Scene.ActorSteering.TryGetValue(id, out var steering)) steering.Triangle = -1;
        _located[id] = node.Position;
    }
    /// <summary>Every scene actor's body takes no part in the scene's own actor collision (ActorPhysicsState.Collision).</summary>
    /// <summary>The walk surface blocks an actor by its movement classes, +0 bits 8..10 (16 gives a party body 0x400 on
    /// foot, 0x200 in a Gear): a triangle whose material bits 5..7 share one stops it (8007c9d4..8007c9e4). The mover takes
    /// the actor's live classes, not the scene's default for its player or actors.</summary>
    private void MovementClasses(string id)
    {
        if (Interpreter == null || !int.TryParse(id, out int actor) || (uint)actor >= (uint)Interpreter.Entities.Length) return;
        if (!Scene.ActorPhysics.TryGetValue(id, out var body)) Scene.ActorPhysics[id] = body = new ActorPhysicsState();
        body.MovementClass = (int)(Interpreter.Entities[actor].Flags0 >> 8 & 7);
    }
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
        var at = new Vector3(x / 64f, 0, z / 64f); var ground = Scene.SurfacePosition(at);
        if (ground.Ok) at.Y = ground.Position.Y;
        var placed = Scene.SetActorPosition(Id(actor), at);
        if (placed != Error.Ok) throw new InvalidOperationException($"Field actor {actor} cannot stand at ({x}, {z}): {placed}.");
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
    private readonly Dictionary<int, Xeno.Disc.SpriteBank> _partyBanks = new();
    /// <summary>Party slot <paramref name="slot"/>'s bank: the drawing staging chose (8006fabc), else the member itself (its
    /// Gear + 0x10 in a Gear field, 8001acf0), from directory 4 file drawing + 5.</summary>
    private Xeno.Disc.SpriteBank PartyBank(int slot, int character)
    {
        int drawing = Field.PartyDrawings[slot];
        if (drawing == 0xff) drawing = (CurrentField & 0xc000) != 0 ? (CharacterGear(character) is var gear && gear == 0xff ? 0 : gear) + 0x10 : character;
        if (!_partyBanks.TryGetValue(drawing, out var bank)) _partyBanks[drawing] = bank = new Xeno.Disc.SpriteBank(Xeno.Disc.XenoDisc.Unpack(ReadFieldFile(drawing + 5)));
        return bank;
    }
    public void AbsentPartyMember(int actor) { if (Scene.Actors.TryGetValue(Id(actor), out var node)) node.Visible = false; }

    /// <summary>8009fa54: the entrance row <paramref name="entry"/> (x, z, walk layer) places the actor.</summary>
    public void PlaceAtEntry(int actor, int entry)
    {
        if (Entrances.Count == 0) return; // 8009fa54: a script without the 0xff entrance table places nothing
        if ((uint)entry >= (uint)Entrances.Count) throw new InvalidOperationException($"Field entry {entry} is past the {Entrances.Count} entrances of the field.");
        var row = Entrances[entry];
        Scene.ActorWalkmeshes[Id(actor)] = row.Layer;
        PlaceActor(actor, row.X, row.Z);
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
    /// <summary>d6: the engine's dialogue transition length (FieldScene.SetDialogueTransition); the mode word has no other reader yet.</summary>
    public int DialogueTransitionMode { get; private set; }
    public void DialogueTransition(int mode, int ticks) { DialogueTransitionMode = mode; if (ticks >= 0) { TransitionTicks = ticks; Scene.SetDialogueTransition(ticks); } }
    // ---- dialogue windows: the retail records (FieldDialogueWindows) bound to the engine's dialogue presenter ----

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
    /// <summary>800adb2c: the sound service (<see cref="XenogearsAssets.Sound"/>) reads a music bank whole when it is
    /// requested, so no stream is ever pending (as <see cref="DiscBusy"/>).</summary>
    public bool MusicStreaming => false;
    /// <summary>Overlay table 800ae1e0 (two portrait file numbers per id).</summary>
    public byte[] PortraitFiles => _portraitFiles ??= Overlay[(int)(0x800ae1e0u - Xeno.Disc.FieldVram.OverlayBase)..];
    private byte[]? _portraitFiles;
    /// <summary>Reads the portrait files (directory 4) for <see cref="UploadPortrait"/>; set by the field view.</summary>
    public System.Func<int, byte[]>? PortraitFile { get; set; }
    /// <summary>The cache slots' pictures as uploaded (80070340): picture and mirrored picture per slot.</summary>
    private readonly (int Portrait, Texture2D Picture, Texture2D Mirrored)?[] _portraitSlots = new (int, Texture2D, Texture2D)?[3];
    public void UploadPortrait(int slot, int portrait, int file, int second)
    {
        if (PortraitFile == null) throw new InvalidOperationException("Portrait upload without a disc reader.");
        Texture2D Load(int number)
        {
            var picture = Xeno.Disc.DialoguePortraitPictures.Picture(PortraitFile(number));
            using var image = Image.CreateFromData(picture.Width, picture.Height, false, Image.Format.Rgba8, picture.Pixels);
            return ImageTexture.CreateFromImage(image);
        }
        _portraitSlots[slot] = (portrait, Load(file), Load(second));
    }
    /// <summary>8007f814 / 80086200 through the one field projection: the camera's view matrix 800afa64 from the drawn
    /// eye and target (<see cref="FieldCamera.ViewMatrix"/>), the actor's model matrix (rotation, scale 0x1000, integer
    /// position), H from a0's projection distance.</summary>
    public (int X, int Y) ActorScreenPoint(int actor, int lift)
    {
        var view = Camera.ViewMatrix(Camera.EyeDrawn, Camera.TargetDrawn);
        return FieldProjection.ActorPoint(view, FieldProjection.ActorMatrix(Actor(actor), ActorPosition(actor)), lift, Math.Max(1, Camera.Projection));
    }

    /// <summary>
    /// 8007f8dc, the record's part (window record 800c26b0 + 0x498*i): the text renderer starts (80032f54: origin x + 8,
    /// + 0x44 beside a portrait, y + 8, width, lines; rate 1 after an 8-frame transition, else 2 at 8007fd10), the number
    /// registers take variables 0x16/0x18/0x1a/0x1c and the item selector the low half of 0x1c (8007f9c8..8007fa3c), the
    /// message (8007fd40), frameless bit 2, owner, anchor, transition 800b21d6, the 0x800 independent input and 0x400 right
    /// portrait (+0x3f4 |= 0x20); an anchor off screen (+4 bit 0x200) closes it at once unless the flags keep it (bit 0).
    /// The presenter shows the window at the request's rectangle (8007e114: w*4 + 16 by h*14 + 16), without its frame when
    /// the record's flags have 0x40 (the drawer 8007e1c0 skips the frame parts at 8007e47c, 8007e7f8 and 8007ed30).
    /// </summary>
    public void OpenDialogueWindow(in FieldDialogueRequest request)
    {
        var window = DialogueWindows[request.Window]; var owner = Interpreter!.Entities[request.Owner];
        // 8007faf4..8007fbe4: a portrait shows unless the flags have bit 2; the text moves right of it unless 0x400 puts it
        // on the right (8007fc90). Slot (+0x12c bits 2..4, 8009c37c) and side pick the picture (8007f5ac: k = slot*2 + 1,
        // or slot*2 with 0x400, the mirrored second file).
        bool shown = owner.DialoguePortrait != 0xff && (request.Flags & 2) == 0, right = (request.Flags & 0x400) != 0;
        window.PortraitShown = (byte)(shown ? 1 : 0); window.Portrait = (byte)(shown ? owner.DialoguePortrait : 0x80);
        window.Choice = -1;
        // 8007f900: the window's top is y - 8; the text starts 8 inside it (8007fcac..8007fcd4).
        window.Text.Initialise(0, request.X + 8 + (shown && !right ? 0x44 : 0), request.Y, request.Width, request.Height);
        window.BoxX = (short)request.X; window.BoxY = (short)(request.Y - 8); window.BoxWidth = (short)(request.Width * 4 + 16); window.BoxHeight = (short)(request.Height * 14 + 16);
        if (right) window.Flags |= 0x20;
        window.Text.Speed = (byte)(TransitionTicks == 8 ? 1 : 2);
        for (int index = 0; index < 4; index++) window.Text.Numbers[index] = Interpreter.Get(0x16 + 2 * index);
        window.Text.Selector = (short)window.Text.Numbers[3];
        window.Message = new TextCursor(DialogueBlock, 0).Message(request.Message);
        window.Closing = 0; window.Text.Flags |= 2;
        window.Owner = (short)request.Owner; window.Actor = (short)request.Anchor; window.Transition = (short)TransitionTicks;
        window.Independent = (short)((request.Flags & 0x800) != 0 ? 1 : 0);
        if ((Interpreter.Entities[request.Anchor].Flags4 & 0x200) != 0 && (request.Flags & 1) == 0) window.State = 0;
        // 8007fa40..8007fac4: the point the window opens from (mode 2 the top centre, mode 3 the window centre, else the
        // anchor's screen point 0x40 up); 8007fe38..8007ff38: the offset from it and its step over the transition.
        var (pointX, pointY) = request.Mode switch
        {
            2 => (0xa0, window.BoxY + 0x20),
            3 => (request.X + 8 + request.Width * 2, window.BoxY + 8 + request.Height * 7),
            _ => ActorScreenPoint(request.Anchor, -0x40),
        };
        window.OffsetX = (pointX - (request.Width * 2 + 8) - request.X) << 16; window.OffsetY = (pointY - (request.Height * 7 + 8) - window.BoxY) << 16;
        if ((request.Flags & 0x100) != 0) { window.Transition = 1; window.StepX = -window.OffsetX; window.StepY = -window.OffsetY; }
        else { window.StepX = -(window.OffsetX / (short)TransitionTicks); window.StepY = -(window.OffsetY / (short)TransitionTicks); }
        window.PromptDelay = 2;
        string channel = WindowChannel(request.Window);
        if (shown)
        {
            int slot = (int)(owner.Flags12C >> 2) & 7;
            if (slot >= 3 || _portraitSlots[slot] is not { } picture || picture.Portrait != owner.DialoguePortrait)
                throw new InvalidOperationException($"Dialogue window {request.Window}: portrait {owner.DialoguePortrait} is not resident in cache slot {slot} (8009c154).");
            Scene.SetDialoguePortrait(channel, new DialoguePortrait(null, picture.Picture, picture.Mirrored, false, true));
        }
        else Scene.SetDialoguePortrait(channel, default);
        var style = new DialogueStyle(new(window.BoxX, window.BoxY), new(window.BoxWidth, window.BoxHeight), new(shown && !right ? 8 + 0x44 - 64 : 8, 8),
            Frameless: (window.Flags & 0x40) != 0, ShowPortrait: shown, PortraitRight: right, DismissOnConfirm: false, Wrap: false);
        var opened = Scene.OpenDialogue(channel, new DialogueMessage(" "), style);
        if (opened != Godot.Error.Ok) throw new System.InvalidOperationException($"Dialogue window {request.Window} for actor {request.Owner} did not open: {opened}");
    }

    /// <summary>The interpreter whose entities the window model reads (+0x80 portrait, +4 off screen) and writes (+0x81).</summary>
    public FieldInterpreter? Interpreter { get; set; }
    /// <summary>The dialogue font and the system text (directory 1 files 4 and 5: 80033558 / 800335f4 at 800197d0 / 80019828).</summary>
    public FieldTextSource? Text { get; set; }
    /// <summary>800b21d6: the window transition length d6 sets (8 at field entry).</summary>
    public int TransitionTicks { get; private set; } = 8;
    private static string WindowChannel(int window) => "window" + window;

    /// <summary>
    /// After the scripts: the windows' frame (800805f4 then 8008004c) with the field frame's pressed (800c2694) and repeat
    /// (800c3900) words (<see cref="FieldInputState.BeginFrame"/>), then the presenter shows each record as it stands: closed records close, open ones show the lines
    /// the text renderer drew from the top line on.
    /// </summary>
    public void DialogueFrame()
    {
        if (Text == null) throw new InvalidOperationException("The field's dialogue text source (font, system text) is not set.");
        DialogueWindows.Frame(Field.Input.FramePressed, Field.Input.FrameRepeat, Text, (owner, choice) => Interpreter!.Entities[owner].DialogueChoice = choice, TransitionTicks);
        for (int index = 0; index < FieldDialogueWindows.Count; index++)
        {
            var window = DialogueWindows[index]; string channel = WindowChannel(index);
            if (window.Closing != 0) { if (Scene.Dialogues.ContainsKey(channel)) Scene.CloseDialogue(channel); continue; }
            var text = window.Text; var (x, y, width, height) = window.Drawn;
            // 80034888 / 80034800: every line's glyph sprites carry the colour (0x80 neutral; c/128 modulation), the
            // highlighted line (+0x6e) draws raw (its sprites' bit 0, 80034aa4).
            var tint = text.LineColour is { } c ? new Color(Math.Min(1f, c.R / 128f), Math.Min(1f, c.G / 128f), Math.Min(1f, c.B / 128f)) : Colors.White;
            var view = new DialogueView(text.Shown(), new Rect2(x, y, width, height), tint, text.Highlight == 0xff ? -1 : text.Highlight, Colors.White,
                window.Marker is { } point ? new Vector2(point.X - x, point.Y - y) : null);
            var error = Scene.SetDialogueView(channel, view);
            if (error != Godot.Error.Ok) throw new InvalidOperationException($"Dialogue window {index}: the presenter did not take its view ({error}).");
        }
    }

    // ---- field camera (FieldCamera registers -> the engine's field camera) ----------------------------------------
    // Retail field units are 16.16 words with y down; the scene keeps (x, -y, z) / 64 and draws it through the mirrored
    // view (XenoHandedness, retail look-at 80073750), so retail headings and points map without a turn.
    private const double FieldUnit = 64.0 * 65536.0;
    public static Vector3 ToScene(Fixed3 point) => new((float)(point.X / FieldUnit), (float)(-point.Y / FieldUnit), (float)(point.Z / FieldUnit));
    public static Fixed3 FromScene(Vector3 point) => new(checked((int)Math.Round(point.X * FieldUnit)), checked((int)Math.Round(-point.Y * FieldUnit)), checked((int)Math.Round(point.Z * FieldUnit)));

    public FieldCamera Camera => Field.Camera;
    public bool TryActorPosition(int actor, out Fixed3 position)
    {
        position = default;
        if (!Scene.Actors.TryGetValue(actor.ToString(), out var node)) return false;
        position = FromScene(node.Position); return true;
    }
    public Fixed3 ActorPosition(int actor) => Scene.Actors.TryGetValue(actor.ToString(), out var node) ? FromScene(node.Position)
        : throw new InvalidOperationException($"Field camera: actor {actor} has no scene actor (8009cd7c operand).");


    /// <summary>The frame update's mode bookkeeping (80073230) before the scripts run; rate changes reach the engine.</summary>
    /// <summary>Kernel ratan2 (8004b32c) over the boot executable's octant.</summary>
    public Xeno.Battling.BattlingArctangent Arctangent { get; set; } = null!;
    /// <summary>
    /// The actor draw pass's screen test (80075b44, 80075e84..80075ecc): every sprite actor (+0x58 bit 0x40) whose script
    /// entity lacks +4 bit 0x2000 projects its local (0, -2 * (h / 3), 0), h = (s16)800af9fc, and +4 bit 0x200 says the
    /// point is off screen (x + 9 or y + 0x27 outside 0x143 / 0x18f, unsigned). 9c and the initialiser (8007ff70) read it.
    /// </summary>
    public void ScreenBounds()
    {
        if (Drawings == null || Interpreter == null) return;
        int lift = -2 * ((short)Camera.Pitch / 3);
        for (int actor = 0; actor < Interpreter.Entities.Length; actor++)
        {
            var entity = Interpreter.Entities[actor];
            if (!Drawings.IsSprite(actor) || (entity.Flags4 & 0x2000) != 0 || !Scene.Actors.ContainsKey(actor.ToString())) continue;
            var (x, y) = ActorScreenPoint(actor, lift);
            entity.Flags4 = (uint)(x + 9) >= 0x143 || (uint)(y + 0x27) >= 0x18f ? entity.Flags4 | 0x200 : entity.Flags4 & ~0x200u;
        }
    }

    /// <summary>
    /// The frame update 80073230 (<see cref="FieldCamera.Frame"/>: tracks, follow goals, easing), then the view heading
    /// and the screen layers; the engine draws the drawn eye and target FieldCamera leaves (its own follow camera, tracks
    /// and response stay off on the disc path: the scene is always in script mode).
    /// </summary>
    public void CameraFrame()
    {
        Camera.Frame(this);
        // 80073a80: the view heading from the goals, as the frame update stores it (the opener's camera octant reads it).
        if (Arctangent != null)
        {
            Camera.ViewHeading = (short)(Arctangent.Atan2(Camera.TargetGoal.Z - Camera.EyeGoal.Z, Camera.TargetGoal.X - Camera.EyeGoal.X) - 0x400);
        }
        // 80071cb4 -> 80071a8c: the layers advance while the field loop's screen state is 2; the 800adc08 hold (b4 sets
        // it, b3 and the field entry clear it) keeps a finished layer active.
        if (Screen.Loop == 2) for (int layer = 0; layer < FieldScreen.Layers; layer++) Screen.Frame(layer, hold: Screen.Hold == 1);
        DrawBoundaryFrame();
        Control.TurnFrame();                                                          // 800749e4..80074a44
        Scene.SetCameraScriptMode(true);
        var placed = Scene.SetCameraView(ToScene(Camera.EyeDrawn), ToScene(Camera.TargetDrawn));
        if (placed != Error.Ok) throw new InvalidOperationException($"Field camera: the engine refused the view (eye {Camera.EyeDrawn}, target {Camera.TargetDrawn}): {placed}.");
    }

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
        _secondList ??= Pictures.GradientSet != 0 || System.Array.Exists(vm.Entities, entity => (entity.ObjectFlags & 0x40) == 0 && (entity.ObjectFlags & 0x8000) != 0);
        int boundary = Control.DrawBoundary;
        if (boundary == _drawnBoundary) return;
        _drawnBoundary = boundary;
        float unlimited = _unlimitedFar ??= Scene.Camera.Far;
        Scene.Camera.Far = !_secondList.Value && FieldControl.DrawDistance(boundary) is { } far ? Math.Max(Scene.Camera.Near * 2, far) : unlimited;
    }

    /// <summary>Script entity +0x72 (the y its last move or placement left): the integer part of the actor's y.</summary>
    public int ActorWalkHeight(int actor) => ActorPosition(actor).Y >> 16;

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
        if (!Field.Transition.Request(new FieldDestination(control.Field, World.Variables.Read(2, false), control.TransitionMode, control.TransitionTicks), new PresentationReceipt(0, 0, 0), approach: false))
            throw new InvalidOperationException($"Field change to {control.Field}: the transition owner already has one ({Field.Transition.Phase}).");
    }
    public FieldLighting Lighting => Field.Lighting;
    /// <summary>fe 3f: the back colour lights every model (the scene's ambient light, in the document's linear space);
    /// e5: the depth cue colour as ambient and the fog colour between near and far (field units / 64), as the
    /// converter's environment.fog lowering did (minimum span 100 units).</summary>
    public void LightingChanged(bool fog)
    {
        var lighting = Lighting; var error = Error.Ok;
        if (!fog) error = Scene.SetAmbientLight(Color.Color8(lighting.AmbientRed, lighting.AmbientGreen, lighting.AmbientBlue), true);
        else
        {
            error = Scene.SetAmbientLight(Color.Color8(lighting.CueRed, lighting.CueGreen, lighting.CueBlue), true);
            if (error == Error.Ok) error = Scene.SetDepthFog(Color.Color8(lighting.FogRed, lighting.FogGreen, lighting.FogBlue), lighting.FogNear / 64f, lighting.FogFar / 64f, 100 / 64f);
        }
        if (error != Error.Ok) throw new InvalidOperationException($"Field lighting: the engine refused {(fog ? "e5" : "fe 3f")} ({error}).");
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
            else if ((short)effect.Ticks > 0) { Scene.FadeScreen(fadeIn: effect.RedStep < 0, effect.Ticks); Scene.ScreenFade.Color = new Color(0, 0, 0, effect.Red / 65280f); Scene.FadeJob.Start = Scene.ScreenFade.Color; }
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
                break;
            case CameraChange.Shake:
            {
                var goal = new Fixed3(camera.Shake.X + camera.ShakeStep.X * camera.ShakeTicks, camera.Shake.Y + camera.ShakeStep.Y * camera.ShakeTicks, camera.Shake.Z + camera.ShakeStep.Z * camera.ShakeTicks);
                var amplitude = ToScene(goal);
                error = Scene.ShakeCamera(new Vector3(amplitude.X, -amplitude.Y, amplitude.Z), Math.Max(1, camera.ShakeTicks));
                break;
            }
        }
        if (error != Error.Ok) throw new InvalidOperationException($"Field camera: the engine refused {change} ({error}).");
    }
    /// <summary>The actor stands at the 16.16 point (the scene node takes it; the engine keeps the position).</summary>
    public void MoveActorTo(int actor, Fixed3 position)
    {
        var placed = Scene.SetActorPosition(Id(actor), ToScene(position));
        if (placed != Error.Ok) throw new InvalidOperationException($"Field actor {actor} cannot move: {placed}.");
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
