using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine.World;
using Xeno.Combat;
using System.IO;
using Xeno.Disc;

namespace Xeno;

/// <summary>
/// A battle run from the copied disc (the disc path, <see cref="TitleLoop.DiscFields"/>): the arena decoded at load time
/// (<see cref="BattleArenaSource"/> → <see cref="FieldDiscDocument.BuildArena"/> → <see cref="FieldScene.LoadField"/>), the
/// encounter built from the disc decoders and the live campaign (<see cref="BattleEncounter.FromDisc"/>), each combatant drawn
/// by the one sprite-bank decoder (party: directory 45, <see cref="BattleSprites"/>; enemies: the set's roster,
/// <see cref="EnemySpriteRoster"/>), and the typed combat rules ticked at the battle's 60 Hz with the player's buttons.
/// Enemies decide through the enemy AI interpreter (<see cref="EnemyAiInterpreter"/>); actions play their drawings on the
/// battle effect interpreter (<see cref="Xeno.Battle.BattlePlayback"/>). What the disc path does not have yet stops with its
/// name: an effect opcode without a handler, Gear bodies (a rig scene from GearRigData).
/// </summary>
public partial class DiscBattleView : Node3D
{
    /// <summary>The battle's frame rate: the battle loop runs every vertical blank.</summary>
    public const int BattleHz = 60;
    public FieldScene Field = null!;
    public BattleEncounter Encounter = null!;
    public Xeno.Battle.BattlePlayback Playback = null!;
    public int FieldId { get; private set; }
    public int Formation { get; private set; }
    /// <summary>Combatant slot -> the animation its drawing stands in.</summary>
    public IReadOnlyDictionary<int, int> Stances => _stances;
    private readonly Dictionary<int, int> _stances = new();
    private readonly List<CharacterAsset> _assets = new();
    private Xeno.Sound.XenoSound? _sound;

    public override void _Ready()
    {
        var loop = GetNode<TitleLoop>("/root/TitleLoop");
        try
        {
            var request = loop.DiscBattleRequest ?? throw new InvalidOperationException("The disc battle scene has no request.");
            FieldId = request.Field & 0x3fff; Formation = request.Formation;
            var disc = DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);
            var world = loop.Campaign ??= XenoNewGame.Create(disc);
            var row = BattleArenaSource.Formation(FieldArchive.Load(disc, FieldId).Encounters, Formation);
            var arena = BattleArenaSource.Load(disc, row);
            Encounter = BattleEncounter.FromDisc(world, disc, FieldId, Formation);
            // The action playback the encounter waits on: each combatant's sprite on the battle effect interpreter.
            Playback = new Xeno.Battle.BattlePlayback(Encounter, disc, new BattleFormation(row).EnemySet, world.NextRandom);
            var state = Encounter.State;
            var (document, textures) = FieldDiscDocument.BuildArena(arena);
            var objects = document["objects"].AsGodotArray();
            for (int slot = 0; slot < BattleState.SlotCount; slot++)
            {
                var actor = state[slot]; if (!actor.Filled) continue;
                objects.Add(new Godot.Collections.Dictionary { ["id"] = slot, ["model"] = -1, ["position"] = new Godot.Collections.Array { actor.Home.X, actor.Home.Y, actor.Home.Z }, ["sprite"] = true, ["grounded"] = true });
            }
            AddTargetMarkers(document, state, disc);
            Field = new FieldScene(); AddChild(Field);
            var loaded = Field.LoadField(document, textures);
            if (loaded != Error.Ok) throw new InvalidOperationException($"Arena of battle {FieldId}.{Formation} did not load: {loaded}");
            Field.PrepareEnvironment();
            if (Field.SetAmbientLight(Colors.White, false) != Error.Ok) throw new InvalidOperationException("Cannot light the disc arena.");
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets");
            int enemySet = new BattleFormation(row).EnemySet;
            var roster = EnemySpriteRoster.Load(disc, enemySet);
            byte[]? battleOverlay = null; System.Collections.Generic.Dictionary<int, int>? enemyGears = null;
            for (int slot = 0; slot < BattleState.SlotCount; slot++)
            {
                var participant = state[slot]; if (!participant.Filled) continue;
                if (participant.Mounted)
                {
                    // A Gear body: the party Gear's battle bank (800c3508) or the enemy set's Gear entry (801e6314 sharing), built
                    // by the one rig builder and shown in its base pose; the Gear action interpreter plays its programs.
                    GearRigData data;
                    if (slot < 3) data = GearRigSource.PartyGear(disc, battleOverlay ??= XenoDisc.Unpack(disc.DirectoryFile(GearRigSource.BattleOverlayDirectory, GearRigSource.BattleOverlayFile)), participant.Character.Gear.Id);
                    else
                    {
                        enemyGears ??= GearRigSource.EnemyGearModels(disc.DirectoryFile(GearRigSource.EnemyDirectory, enemySet * 2 + 1));
                        if (!enemyGears.TryGetValue(participant.EnemyType, out int owner)) throw new InvalidDataException($"Enemy type {participant.EnemyType} of set {enemySet} is mounted but its roster entry is not a Gear.");
                        data = GearRigSource.EnemyGear(disc, enemySet, owner);
                    }
                    string actorId = participant.ActorId;
                    if (Field.PrepareRigBank(actorId, "gear", GearRigScene.Build(data, Field)) != Error.Ok || Field.ActivateRig(Field.RigBanks[(actorId, "gear")]) != Error.Ok) throw new InvalidOperationException($"Slot {slot} cannot take its Gear rig.");
                    Field.Rigs[actorId].Visible = true;
                    var gearBody = Field.Actors[actorId];
                    participant.ReadPosition = () => new(gearBody.Position.X, gearBody.Position.Y, gearBody.Position.Z);
                    participant.WritePosition = value => Field.SetActorPosition(actorId, new(value.X, value.Y, value.Z));
                    _stances[slot] = -1;
                    continue;
                }
                SpriteBank bank; SpriteSheet? sheet = null; int stance;
                // Enemies stand in their roster entry's default animation (+11); the party in animation 0 (the converter's opening; not yet traced).
                if (slot < 3) { bank = BattleSprites.Party(disc, participant.Character.Id); stance = 0; }
                else { (bank, var enemySheet) = roster.Drawing(participant.EnemyType); sheet = enemySheet; stance = roster.Entries[participant.EnemyType].DefaultAnimation; }
                using var content = assets.CharacterContent(bank, SpriteHost.Battle, [stance], bank.SheetPictures ? sheet : null);
                using var definition = content["definition"].AsGodotDictionary(); using var images = content["images"].AsGodotDictionary();
                var made = CharacterAsset.Load(definition, images, BattleHz, out var asset);
                if (made != Error.Ok) { asset.Dispose(); throw new InvalidOperationException($"Battle drawing of slot {slot} did not load: {made}"); }
                _assets.Add(asset);
                string id = participant.ActorId;
                if (Field.SetCharacter(id, asset) != Error.Ok) throw new InvalidOperationException($"Slot {slot} cannot take its battle drawing.");
                if (Field.SetActorAnimation(id, stance == 0 ? "idle" : "animation." + stance) != Error.Ok) throw new InvalidOperationException($"Slot {slot} has no animation {stance}.");
                var body = Field.Actors[id];
                participant.ReadPosition = () => new(body.Position.X, body.Position.Y, body.Position.Z);
                participant.WritePosition = value => Field.SetActorPosition(id, new(value.X, value.Y, value.Z));
                _stances[slot] = stance;
            }
            for (int slot = 0; slot < BattleState.SlotCount; slot++)
            {
                var participant = state[slot];
                if (participant.Filled && participant.CurrentTarget >= 0 && Field.AimActor(participant.ActorId, new(ActorAimKind.Actor, Target: state[participant.CurrentTarget].ActorId)) != Error.Ok) throw new InvalidOperationException("Cannot face the combatant's target.");
            }
            StartCamera(arena);
            StartInterface(disc, enemySet);
            // The battle's sound on the one sound service: entry sounds (8001bbac, entry mode 0 as an encounter starts,
            // 8005954c), the field's battle piece with the field piece held (800783a0), the battle event set.
            _sound = assets.Sound(disc);
            _sound.BattleEntry(0); _sound.StartBattleMusic(_sound.BattleMusic); _sound.EnterBattle();
            GD.Print($"XENO_BATTLE_SOUND battle={FieldId}.{Formation} music={_sound.CurrentMusic} held={(_sound.HasHeldMusic ? 1 : 0)} field_music={_sound.FieldMusicBeforeBattle}");
            loop.DiscBattleReady(this);
        }
        catch (Exception error) { loop.FieldFailed($"Cannot run battle {FieldId}.{Formation} from the disc: {error}"); }
    }

    /// <summary>One battle frame: the player's buttons, one tick of the typed rules, then one frame of the action playback.</summary>
    public void Tick(int buttons)
    {
        _pressed = buttons & ~_held; _held = buttons;
        if (Encounter.State.Cycle.Stage == TurnStage.Finished) { AdvanceCamera(); PresentInterface(); Close(); return; }
        Encounter.SetButtons(buttons);
        var result = Encounter.AdvanceTick();
        if (!result.Succeeded) throw new InvalidOperationException(result.Error);
        AdvanceCamera(); PresentInterface();
        var playback = Encounter.State.Queue.Playback;
        if (playback.AwaitingPlayback && AcknowledgePlayback)
        {
            if (!Encounter.CompletePlayback(playback.Requested)) throw new InvalidOperationException("The playback receipt is no longer current.");
            return;
        }
        // The current action's drawing runs on the battle effect interpreter; its receipt is acknowledged when the drawing
        // ends. An opcode or state the interpreter does not have yet stops the battle with its name and address.
        Playback.Frame();
    }

    /// <summary>Checks only: each queued action's receipt is acknowledged as soon as it is requested, without drawing it (as the
    /// headless disc-battle contract does), for battles whose drawings stop at an opcode the effect interpreter lacks.</summary>
    public bool AcknowledgePlayback { get; set; }
    /// <summary>The victory result screen's stage (0 summary .. 3 rewards), or -1 while it is not shown.</summary>
    public int ResultStage => _result?.Stage ?? -1;

    private bool _closed, _finalized;
    private int _leaveTicks;

    /// <summary>
    /// Battle end as the converted battle scene runs it (FieldView.Battle): the event's closing run (800713d4..80071558,
    /// <see cref="BattleEncounter.AdvanceClosing"/>), then the result program (801e252c). A silent victory and an escape need
    /// no result screen: an escape raises the fader to black over 0x28 frames and steps 0x28 frames (800b85f4); a lost
    /// battle steps two frames (801e211c). The victory result screen (EXP, levels, items) has no disc-path presentation
    /// is the result program over the result interface from the disc (<see cref="AdvanceResultScreen"/>). Then the title loop
    /// returns to the field.
    /// </summary>
    private void Close()
    {
        var state = Encounter.State;
        if (!_closed) { if (!Encounter.AdvanceClosing()) return; _closed = true; }
        if (!_finalized)
        {
            if (state.Phase == BattlePhase.Victory && !state.Rewards.Cancelled)
            {
                if (!state.Rewards.SilentResult) { if (!AdvanceResultScreen()) return; }
                else
                {
                    var prepared = Encounter.PrepareResults(); if (!prepared.Succeeded) throw new InvalidOperationException(prepared.Error);
                    var delivered = Encounter.DeliverResults(); if (!delivered.Succeeded) throw new InvalidOperationException(delivered.Error);
                }
            }
            if (state.Phase == BattlePhase.Escaped)
            {
                // A battle tick is half a frame: 0x28 frames are 0x50 ticks.
                if (_leaveTicks == 0 && Field.SetScreenColorEffect(new(1, 1, 1, 1), 0x28 * 2, CanvasItemMaterial.BlendModeEnum.Sub) != Error.Ok) throw new InvalidOperationException("Cannot present the escape fader.");
                if (_leaveTicks++ < 0x28 * 2) return;
            }
            var finalized = Encounter.FinalizeResults(); if (!finalized.Succeeded) throw new InvalidOperationException(finalized.Error);
            Exit = Encounter.Exit; _finalized = true; _leaveTicks = 0;
        }
        if (Exit == BattleExit.GameOver && _leaveTicks++ < FieldView.DefeatFrames * 2) return;
        GetNode<TitleLoop>("/root/TitleLoop").DiscBattleReturned(Exit);
    }
    /// <summary>The finished battle's result byte (800594d0).</summary>
    public BattleExit Exit { get; private set; }

    public override void _ExitTree()
    {
        if (Encounter != null && ReferenceEquals(Encounter.World.Battle, Encounter.State)) Encounter.World.EndBattle();
        RetireInterface();
        foreach (var asset in _assets) asset.Dispose();
        _assets.Clear();
        // Battle end: the sets are released and the field piece returns (800790b0).
        if (_sound != null) { _sound.LeaveBattle(); _sound.EndBattleMusic(); _sound = null; }
    }
}
