using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine.Combat;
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
/// battle effect interpreter (<see cref="Xeno.Battle.BattlePlayback"/>). A formation with an event program runs it in the
/// battle event interpreter at retail's call sites (<see cref="BattleEncounter.AdvanceEvent"/>) with the engine routines of
/// <see cref="DiscBattleEventHost"/>. What the disc path does not have yet stops with its name: an effect opcode without a
/// handler, an event routine without an owner, Gear bodies (a rig scene from GearRigData).
/// </summary>
public partial class DiscBattleView : Node3D
{
    /// <summary>The battle's frame rate: the battle loop runs every vertical blank.</summary>
    public const int BattleHz = 60;
    public FieldScene Field = null!;
    public BattleEncounter Encounter = null!;
    /// <summary>The attack bundle's frames are numbered from here in a party drawing.</summary>
    public const int AlternateFrames = 512;
    public Xeno.Battle.BattlePlayback Playback = null!;
    public int FieldId { get; private set; }
    public int Formation { get; private set; }
    /// <summary>Combatant slot -> the animation its drawing stands in.</summary>
    public IReadOnlyDictionary<int, int> Stances => _stances;
    private readonly Dictionary<int, int> _stances = new();
    private readonly List<CharacterAsset> _assets = new();
    /// <summary>The engine routines of the battle (fader, dialogue, sprites, ...) the event interpreter and battle start call.</summary>
    public DiscBattleEventHost Host { get; private set; } = null!;
    /// <summary>Battle end's closing run (the event's included) has finished.</summary>
    public bool Closed => _closed;
    /// <summary>Combatant slot -> its drawing bank, sheet and the animations decoded into its drawing so far.</summary>
    private readonly Dictionary<int, (SpriteBank Bank, SpriteSheet? Sheet, SortedSet<int> Animations)> _drawings = new();
    private readonly Dictionary<int, SpriteBank> _attackBanks = new();

    /// <summary>The slot's drawing with the animations it has needed so far, through the one sprite-bank decoder.</summary>
    private void Draw(int slot, XenogearsAssets assets)
    {
        var (bank, sheet, animations) = _drawings[slot];
        // Every frame of the set (and of the attack bundle, from AlternateFrames) as a held clip: the battle effect interpreter
        // chooses the frames (Present).
        _attackBanks.TryGetValue(slot, out var attacks);
        using var content = assets.CharacterContent(bank, SpriteHost.Battle, animations, sheet, extend: built =>
        {
            SpriteCharacterDefinition.AddFrameClips(built, bank, "frame", 0, sheet);
            if (attacks != null) SpriteCharacterDefinition.AddFrameClips(built, attacks, "alternate", AlternateFrames);
        });
        using var definition = content["definition"].AsGodotDictionary(); using var images = content["images"].AsGodotDictionary();
        var made = CharacterAsset.Load(definition, images, BattleHz, out var asset);
        if (made != Error.Ok) { asset.Dispose(); throw new InvalidOperationException($"Battle drawing of slot {slot} did not load: {made}"); }
        _assets.Add(asset);
        string id = Encounter.State[slot].ActorId;
        var set = Field.SetCharacter(id, asset, preservePresentation: Field.SpriteStates.ContainsKey(id));
        if (set != Error.Ok) throw new InvalidOperationException($"Slot {slot} cannot take its battle drawing ({set}).");
    }

    /// <summary>A sprite animation a program asks for (801e9430 -> 800245d8 plays any animation of the bank): decoded into
    /// the slot's drawing the first time it is needed.</summary>
    public void EnsureAnimation(int slot, int animation)
    {
        if (!_drawings.TryGetValue(slot, out var drawing)) throw new InvalidOperationException($"Slot {slot} has no battle drawing.");
        if (!drawing.Animations.Add(animation)) return;
        Draw(slot, GetNode<XenogearsAssets>("/root/XenogearsAssets"));
    }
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
            Playback = new Xeno.Battle.BattlePlayback(Encounter, disc, new BattleFormation(row).EnemySet, arena.Configuration, world.NextRandom);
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
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets");
            Field.DialogueFont = assets.FontAsset(XenoFont.Load(disc));
            var loaded = Field.LoadField(document, textures);
            if (loaded != Error.Ok) throw new InvalidOperationException($"Arena of battle {FieldId}.{Formation} did not load: {loaded}");
            Field.PrepareEnvironment();
            if (Field.SetAmbientLight(Colors.White, false) != Error.Ok) throw new InvalidOperationException("Cannot light the disc arena.");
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
                _drawings[slot] = (bank, bank.SheetPictures ? sheet : null, new SortedSet<int> { stance });
                // The party member's attack bundle (the alternate set +4c): its frames join the drawing from AlternateFrames.
                if (slot < 3) _attackBanks[slot] = Xeno.Battle.BattleEffectBanks.PartyAttacks(disc, participant.Character.Id);
                Draw(slot, assets);
                string id = participant.ActorId;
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
            Host = new DiscBattleEventHost(Field, Encounter, _sound, XenoNames.Load(disc), Camera, EnsureAnimation, Playback, disc);
            // The effect interpreter's tremor (cb, 800c1410) starts the one scene shake (800b3658), as the event's does.
            Playback.Tremor = Camera.Shake;
            foreach (var (slot, stance) in _stances) if (stance >= 0) Host.SetStance(slot, stance == 0 ? "idle" : "animation." + stance);
            if (Encounter.EventProgram != null)
            {
                Host.Interpreter = Encounter.AttachEvent(Host);
                // 801e5588..801e55dc: the event start loads directory 0x20 file 4 (the table numbering starts at 2) and registers it.
                Host.RegisterEventSet(disc.DirectoryFile(BattleEncounter.EventDirectory, 4 - 2));
            }
            // 800711a0: battle start leaves the fader black (subtract white); without an event 800711c8 reveals the scene
            // over 0x14 frames, with one the event's own fader (an opening OP1F) does.
            Host.Fader(0, 2, 0xff, 0xff, 0xff);
            if (Encounter.EventProgram == null) Host.Fader(0x14, 2, 0, 0, 0);
            Present(disc);
            loop.DiscBattleReady(this);
        }
        catch (Exception error) { loop.FieldFailed($"Cannot run battle {FieldId}.{Formation} from the disc: {error}"); }
    }

    /// <summary>Connects the action playback to the scene: a combatant sprite's drawn frame (its set, number, mirror +3c bit 3)
    /// becomes its held frame clip, the sprites' sound sets play through the one sound service (80039e60 PlaySetSound,
    /// 80039db8 PlayReservedSetSound; b0 the resident battle set), and the fader (800b39c0); the tremor is BattleCamera's shake (set in _Ready).
    /// Spawned effect tasks are not drawn yet.</summary>
    private void Present(XenoDisc disc)
    {
        var sprites = Playback.Sprites; var sound = _sound!;
        Playback.Presentation = task =>
        {
            int slot = Array.IndexOf(sprites, task); if (slot < 0 || task.Frame == 0) return;
            string name = $"{(task.OnAlternate ? "alternate" : "frame")}.{task.Frame}{((task.U32(0x3c) & 8) != 0 ? ".m" : "")}";
            if (Field.SetActorAnimation(Encounter.State[slot].ActorId, name) != Error.Ok) throw new InvalidOperationException($"Battle sprite of slot {slot} has no frame {name}.");
        };
        var sets = new Dictionary<object, int>();
        for (int slot = 0; slot < 3; slot++)
            if (sprites[slot]?.SoundSet is { } set && !sets.ContainsKey(set))
            {
                var parts = ResourceContainer.Split(disc.DirectoryFile(Xeno.Battle.BattleEffectBanks.PartyDirectory, Xeno.Battle.BattleEffectBanks.PartyAttackFile(Encounter.State[slot].Character.Id)));
                // The driver refuses some attack bundle sets (its error hook, code 15h); the bundle's sounds then stay silent
                // and the refusal is printed with the set (open question for the sound lane: 800c0fac's order / slots).
                try { var (handle, identifier) = sound.RegisterSet(parts[3]); _soundSets.Add(handle); sets[set] = identifier; }
                catch (Xeno.Sound.XenoSoundDriverException error) { GD.Print($"XENO_BATTLE_SOUND set_refused slot={slot} character={Encounter.State[slot].Character.Id} reason=\"{error.Message}\""); sets[set] = -1; }
            }
        Playback.Vm.CommonSounds = SoundResident;
        Playback.Sounds = (task, set, number, routine) =>
        {
            int identifier = ReferenceEquals(set, SoundResident) ? sound.BattleSetIdentifier : sets.TryGetValue(set, out int known) ? known : throw new InvalidOperationException($"Battle sound set of {task.Name} is not registered.");
            if (identifier < 0) return;
            if (routine == 0x80039db8) sound.PlayReservedSetSound(identifier, number); else sound.PlaySetSound(identifier, number);
        };
        // 800b39c0 through the one fader of the battle host.
        Playback.Fader = (mode, red, green, blue, duration) => Host.Fader(duration, mode, red, green, blue);
    }
    private static readonly object SoundResident = new();
    private readonly List<uint> _soundSets = new();

    /// <summary>One battle frame, in one order: the player's buttons (one edge variable, <see cref="_pressed"/>), the scene's
    /// presentation clock, the event host's frame (a confirm press drives the event dialogue), then the event slice while the
    /// battle loop called the event (opening, call sites), else battle end (closing run, result program) or one tick of the
    /// typed rules; the action playback; the scene shake task (800b3358); the camera (800bbab8) and the interface.</summary>
    public void Tick(int buttons)
    {
        _pressed = buttons & ~_held; _held = buttons;
        // The battle's drawn frame (800716d8 draws before each event slice and in every loop pass): the scene's one
        // presentation clock steps once per battle frame (sprite animations, screen effect, dialogue reveal).
        Field.AdvancePresentation();
        Host.Frame(_pressed);
        // A host routine that draws frames inside itself (800be790 from the voice wait) holds the loop: tasks, camera, view only.
        if (Host.Holding) Playback.Frame();
        else if (Encounter.AdvanceEvent()) Playback.Frame();
        else if (Encounter.State.Cycle.Stage == TurnStage.Finished)
        {
            // Battle end may hand the frame back to the title loop, which leaves this scene: the view is drawn first.
            Camera.StepShake(); AdvanceCamera(); PresentInterface(); Close(); return;
        }
        else
        {
            Encounter.SetButtons(buttons);
            var result = Encounter.AdvanceTick();
            if (!result.Succeeded) throw new InvalidOperationException(result.Error);
            var playback = Encounter.State.Queue.Playback;
            if (playback.AwaitingPlayback && AcknowledgePlayback)
            {
                if (!Encounter.CompletePlayback(playback.Requested)) throw new InvalidOperationException("The playback receipt is no longer current.");
            }
            // The current action's drawing runs on the battle effect interpreter; its receipt is acknowledged when the drawing
            // ends. An opcode or state the interpreter does not have yet stops the battle with its name and address.
            else Playback.Frame();
        }
        Camera.StepShake(); AdvanceCamera(); PresentInterface();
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
    /// battle steps two frames (801e211c). The victory result screen (EXP, levels, items)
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
        Host?.ReleaseEventSet();
        if (_sound != null) { foreach (uint handle in _soundSets) _sound.UnregisterSet(handle); _soundSets.Clear(); _sound.LeaveBattle(); _sound.EndBattleMusic(); _sound = null; }
    }
}
