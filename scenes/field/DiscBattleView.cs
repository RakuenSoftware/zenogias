using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine.World;
using Xeno.Combat;
using Xeno.Disc;

namespace Xeno;

/// <summary>
/// A battle run from the copied disc (the disc path, <see cref="TitleLoop.DiscFields"/>): the arena decoded at load time
/// (<see cref="BattleArenaSource"/> → <see cref="FieldDiscDocument.BuildArena"/> → <see cref="FieldScene.LoadField"/>), the
/// encounter built from the disc decoders and the live campaign (<see cref="BattleEncounter.FromDisc"/>), each combatant drawn
/// by the one sprite-bank decoder (party: directory 45, <see cref="BattleSprites"/>; enemies: the set's roster,
/// <see cref="EnemySpriteRoster"/>), and the typed combat rules ticked at the battle's 60 Hz with the player's buttons.
/// Enemies decide through the enemy AI interpreter (<see cref="EnemyAiInterpreter"/>). What the disc path does not have yet
/// stops with its name: action drawings (the battle effect interpreter), Gear bodies (a rig scene from GearRigData).
/// </summary>
public partial class DiscBattleView : Node3D
{
    /// <summary>The battle's frame rate: the battle loop runs every vertical blank.</summary>
    public const int BattleHz = 60;
    public FieldScene Field = null!;
    public BattleEncounter Encounter = null!;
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
            FieldId = loop.FieldId; Formation = loop.DiscBattleFormation;
            var disc = DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);
            var world = loop.Campaign ??= XenoNewGame.Create(disc);
            var row = BattleArenaSource.Formation(FieldArchive.Load(disc, FieldId).Encounters, Formation);
            var arena = BattleArenaSource.Load(disc, row);
            Encounter = BattleEncounter.FromDisc(world, disc, FieldId, Formation);
            var state = Encounter.State;
            var (document, textures) = FieldDiscDocument.BuildArena(arena);
            var objects = document["objects"].AsGodotArray();
            for (int slot = 0; slot < BattleState.SlotCount; slot++)
            {
                var actor = state[slot]; if (!actor.Filled) continue;
                objects.Add(new Godot.Collections.Dictionary { ["id"] = slot, ["model"] = -1, ["position"] = new Godot.Collections.Array { actor.Home.X, actor.Home.Y, actor.Home.Z }, ["sprite"] = true, ["grounded"] = true });
            }
            Field = new FieldScene(); AddChild(Field);
            var loaded = Field.LoadField(document, textures);
            if (loaded != Error.Ok) throw new InvalidOperationException($"Arena of battle {FieldId}.{Formation} did not load: {loaded}");
            Field.PrepareEnvironment();
            if (Field.SetAmbientLight(Colors.White, false) != Error.Ok) throw new InvalidOperationException("Cannot light the disc arena.");
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets");
            var roster = EnemySpriteRoster.Load(disc, new BattleFormation(row).EnemySet);
            for (int slot = 0; slot < BattleState.SlotCount; slot++)
            {
                var participant = state[slot]; if (!participant.Filled) continue;
                if (participant.Mounted) throw new NotSupportedException($"Battle {FieldId}.{Formation} slot {slot}: a Gear body needs a rig scene built from GearRigData (GearRigSource.{(slot < 3 ? "PartyGear" : "EnemyGear")}); the disc path has no rig scene builder yet.");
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
            var target = new Vector3((float)arena.CameraTarget[0], (float)arena.CameraTarget[1], (float)arena.CameraTarget[2]);
            Field.SnapCamera(CameraPart.Target, target); Field.SnapCamera(CameraPart.Eye, new((float)arena.CameraEye[0], (float)arena.CameraEye[1], (float)arena.CameraEye[2]));
            // The battle's sound on the one sound service: entry sounds (8001bbac, entry mode 0 as an encounter starts,
            // 8005954c), the field's battle piece with the field piece held (800783a0), the battle event set.
            _sound = assets.Sound(disc);
            _sound.BattleEntry(0); _sound.StartBattleMusic(_sound.BattleMusic); _sound.EnterBattle();
            GD.Print($"XENO_BATTLE_SOUND battle={FieldId}.{Formation} music={_sound.CurrentMusic} held={(_sound.HasHeldMusic ? 1 : 0)} field_music={_sound.FieldMusicBeforeBattle}");
            loop.DiscBattleReady(this);
        }
        catch (Exception error) { loop.FieldFailed($"Cannot run battle {FieldId}.{Formation} from the disc: {error}"); }
    }

    /// <summary>One battle frame: the player's buttons, then one tick of the typed rules. Action playback belongs to the
    /// battle effect interpreter; until it lands, the first action to play stops the battle with its name.</summary>
    public void Tick(int buttons)
    {
        Encounter.SetButtons(buttons);
        var result = Encounter.AdvanceTick();
        if (!result.Succeeded) throw new InvalidOperationException(result.Error);
        var playback = Encounter.State.Queue.Playback;
        if (playback.AwaitingPlayback)
        {
            string action;
            try { action = $"{playback.Current.Kind} (animation {playback.Current.Animation}, record {playback.Current.DamageRecord})"; } catch (InvalidOperationException) { action = $"sequence of {playback.Count}"; }
            throw new NotSupportedException($"Battle drawing interpreter missing: {Encounter.State.Queue.Program} action {action} of slot {Encounter.State.Queue.ExpectedActor?.Slot} has no drawing on the disc path.");
        }
    }

    public override void _ExitTree()
    {
        if (Encounter != null && ReferenceEquals(Encounter.World.Battle, Encounter.State)) Encounter.World.EndBattle();
        foreach (var asset in _assets) asset.Dispose();
        _assets.Clear();
        // Battle end: the sets are released and the field piece returns (800790b0).
        if (_sound != null) { _sound.LeaveBattle(); _sound.EndBattleMusic(); _sound = null; }
    }
}
