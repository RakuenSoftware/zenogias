// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Wol.Engine.Combat;
using Wol.Engine.World;
using Xeno.Combat;
using System.IO;
using Xeno.Disc;

namespace Xeno;

/// <summary>
/// A battle run from the copied disc (the disc path): the arena decoded at load time
/// (<see cref="BattleArenaSource"/> → <see cref="FieldDiscDocument.BuildArena"/> → <see cref="FieldScene.LoadField"/>), the
/// encounter built from the disc decoders and the live campaign (<see cref="BattleEncounter.FromDisc"/>), each combatant drawn
/// by the one sprite-bank decoder (party: directory 45, <see cref="BattleSprites"/>; enemies: the set's roster,
/// <see cref="EnemySpriteRoster"/>), and the typed combat rules ticked once per drawn battle frame (<see cref="Clock"/>) with the player's buttons.
/// Enemies decide through the enemy AI interpreter (<see cref="EnemyAiInterpreter"/>); actions play their drawings on the
/// battle effect interpreter (<see cref="Xeno.Battle.BattlePlayback"/>). A formation with an event program runs it in the
/// battle event interpreter at retail's call sites (<see cref="BattleEncounter.AdvanceEvent"/>) with the engine routines of
/// <see cref="DiscBattleEventHost"/>. What the disc path does not have yet stops with its name: an effect opcode without a
/// handler, an event routine without an owner, Gear bodies (a rig scene from GearRigData).
/// </summary>
public partial class DiscBattleView : Node3D
{
    /// <summary>Battle frames a lost battle runs after its music fade starts (801e211c).</summary>
    public const int DefeatFrames = 2;
    /// <summary>The vertical blank rate the battle's clock counts in (<see cref="Clock"/>); a drawn frame lasts one or more.</summary>
    public const int BattleHz = 60;
    public FieldScene Field = null!;
    public BattleEncounter Encounter = null!;
    /// <summary>The attack bundle's frames are numbered from here in a party drawing.</summary>
    public const int AlternateFrames = 512;
    public Xeno.Battle.BattlePlayback Playback = null!;
    /// <summary>The battle's one VRAM word store and its live picture owner (arena textures, enemy atlases, ability pictures).</summary>
    public PsxVram Vram { get; private set; } = null!;
    public XenoVramPictures Pictures { get; private set; } = null!;
    public int FieldId { get; private set; }
    public int Formation { get; private set; }
    /// <summary>Combatant slot -> the animation its drawing stands in.</summary>
    public IReadOnlyDictionary<int, int> Stances => _stances;
    private readonly Dictionary<int, int> _stances = new();
    private readonly List<CharacterAsset> _assets = new();
    private readonly Dictionary<CharacterAsset, Texture2D[]> _assetPictures = new();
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
        var content = assets.CharacterDrawing(bank, SpriteHost.Battle, animations, sheet, extend: built =>
        {
            SpriteCharacterDefinition.AddFrameClips(built, bank, "frame", 0, sheet);
            if (animations.Count == 0)
            {
                // A carrier of frame clips only (a Gear body's ability set): the clip a drawing starts on is its first frame.
                var clips = (System.Collections.Generic.Dictionary<string, object?>)built.Definition["animations"]!;
                var loops = (System.Collections.Generic.Dictionary<string, object?>)built.Definition["loops"]!; var completion = (System.Collections.Generic.Dictionary<string, object?>)built.Definition["completion"]!;
                for (int view = 0; view < SpriteAnimations.Views; view++) { clips[$"idle.{view}"] = clips[$"frame.1.{view}"]; loops[$"idle.{view}"] = false; completion[$"idle.{view}"] = "hold"; }
            }
            if (attacks != null) SpriteCharacterDefinition.AddFrameClips(built, attacks, "alternate", AlternateFrames);
            if (_extraSets.TryGetValue(slot, out var extra))
                for (int k = 0; k < extra.Count; k++) SpriteCharacterDefinition.AddFrameClips(built, extra[k], $"set{k}", AlternateFrames * (k + 2), SheetOf(slot, extra[k]));
            // The VRAM the composed frames sampled: a later write into it composes the slot again (SheetWritten).
            var reads = new System.Collections.Generic.List<Rect2I>();
            foreach (var frame in built.Frames.Values) foreach (var (x, y, width, height) in frame.Reads) reads.Add(new Rect2I(x, y, width, height));
            _sheetReads[slot] = reads;
        });
        var made = CharacterAsset.Load(content.Definition, content.Images, BattleHz, out var asset);
        if (made != Error.Ok) { asset.Dispose(); foreach (var picture in content.Images.Values.Distinct()) picture.Dispose(); throw new InvalidOperationException($"Battle drawing of slot {slot} did not load: {made}"); }
        _slotAssets.TryGetValue(slot, out var previous);
        _assets.Add(asset); _assetPictures.Add(asset, content.Images.Values.Distinct().ToArray()); _slotAssets[slot] = asset;
        // A Gear's body has no sprite; pooled effect actors can still carry its previous bank, even while hidden.
        if (Playback.Sprites[slot] != null)
        {
            string id = Encounter.State[slot].ActorId;
            var set = Field.SetCharacter(id, asset, preservePresentation: Field.SpriteStates.ContainsKey(id));
            if (set != Error.Ok) throw new InvalidOperationException($"Slot {slot} cannot take its battle drawing ({set}).");
        }
        if (previous != null)
        {
            foreach (var (actor, shown) in _shownEffects.ToArray())
                if (ReferenceEquals(shown.Asset, previous))
                {
                    var set = Field.SetCharacter(actor, asset, preservePresentation: true);
                    if (set != Error.Ok) throw new InvalidOperationException($"Effect {actor} cannot refresh its battle drawing ({set}).");
                    _shownEffects[actor] = (asset, shown.Clip, shown.Look);
                }
            var retired = Field.RetireCharacterAsset(previous);
            if (retired != Error.Ok) throw new InvalidOperationException($"Slot {slot}'s previous drawing is still owned ({retired}).");
            foreach (var picture in _assetPictures[previous]) picture.Dispose();
            _assetPictures.Remove(previous); _assets.Remove(previous);
        }
    }

    private Xeno.Sound.XenoSound? _sound;
    /// <summary>The battle's starter owns the music (<see cref="BattleHandoff.StarterMusic"/>).</summary>
    private bool _starterMusic;
    /// <summary>The next queued battle owns the current battle track; its final return restores the original field piece.</summary>
    internal bool PreserveMusicOnExit { get; set; }

    public override void _Ready()
    {
        var loop = GetNode<TitleLoop>("/root/TitleLoop");
        try
        {
            var request = loop.DiscBattleRequest ?? throw new InvalidOperationException("The disc battle scene has no request.");
            LoadTimings.Start();
            FieldId = request.Field & 0x3fff; Formation = request.Formation;
            var disc = loop.Disc;
            var world = loop.Campaign ??= XenoNewGame.Create(disc);
            // The formation buffer 800658dc: the field's encounter section, or the world-map region the map chose (80075e7c).
            var encounters = request.EncounterBlock(disc);
            var row = BattleArenaSource.Formation(encounters, Formation);
            // The battle's one VRAM (one word store, one live picture owner): the arena's textures, then the enemy roster's
            // atlas strips, then each ability resource's picture stream as the action loads it.
            Vram = new PsxVram();
            var arena = BattleArenaSource.Load(disc, row, Vram); LoadTimings.Lap("arena");
            Encounter = BattleEncounter.FromDisc(world, disc, FieldId, encounters, Formation);
            // The action playback the encounter waits on: each combatant's sprite on the battle effect interpreter.
            Playback = new Xeno.Battle.BattlePlayback(Encounter, disc, new BattleFormation(row).EnemySet, arena.Configuration, world.NextRandom, request.Entry, arena.ModelParts);
            // The combatants' sprite records as 800ba984 made them (checks: retail_sprite_draw_cases.py --creation).
            for (int made = 0; made < Playback.Sprites.Length; made++)
                if (Playback.Sprites[made] is { } t)
                    GD.Print($"XENO_BATTLE_SPRITE_MADE slot={made} 2c={t.U16(0x2c):x} scale={t.ObjectS16(6):x},{t.ObjectS16(8):x},{t.ObjectS16(0xa):x} 3c={t.U32(0x3c):x} 82={t.U16(0x82):x} 78={t.U32(0x78):x} b0={t.U8(0xb0):x} animation={t.Animation}");
            Playback.Vm.PictureSlots = world.PictureSlots; LoadTimings.Lap("encounter_playback");
            // The GTE's DQA / DQB (FLAG bit 15 of the battle's entries): InitGeom's, from the battle module's set-up (8001b894),
            // whichever scene launched the battle.
            Camera.DepthCue = Xeno.Field.GteDepthCue.Battle;
            var state = Encounter.State;
            var (document, textures) = FieldDiscDocument.BuildArena(arena);
            var objects = document["objects"].AsGodotArray();
            for (int slot = 0; slot < BattleState.SlotCount; slot++)
            {
                var actor = state[slot]; if (!actor.Filled) continue;
                objects.Add(new Godot.Collections.Dictionary { ["id"] = slot, ["model"] = -1, ["position"] = new Godot.Collections.Array { actor.Home.X, actor.Home.Y, actor.Home.Z }, ["sprite"] = true, ["grounded"] = true });
            }
            AddTargetMarkers(document, state, disc);
            AddEffectActors(document); AddModelActors(document); AddCloneActors(document); LoadTimings.Lap("document");
            // The arena is placed as (x, -y, z) / 64 like a field, a reflection, while the battle look-at 800bb844 (up 800c3730) is
            // a proper rotation: drawn through the mirrored view (XenoHandedness), as the disc fields are.
            Field = new FieldScene { MirrorView = XenoHandedness.MirrorView }; AddChild(Field);
            // The GPU textures every polygon affinely on the 320 x 224 frame (no perspective correction), sampling each pixel
            // once at its integer point; the frame spans the picture.
            if (Field.SetAffineTextures(new Vector2I(320, 224)) != Error.Ok) throw new InvalidOperationException("The battle's texture addressing was refused.");
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets");
            Field.DialogueFont = assets.DialogueFont(disc);
            var loaded = Field.LoadField(document, textures);
            if (loaded != Error.Ok) throw new InvalidOperationException($"Arena of battle {FieldId}.{Formation} did not load: {loaded}");
            LoadTimings.Lap("load_field");
            // The arena's pictures are bound live to the battle's VRAM: a write to a rectangle one samples decodes it again.
            Pictures = XenoVramPictures.ForDisc(Field, arena.Textures, textures);
            Field.PrepareEnvironment();
            PrepareEffectActors(); PrepareModelActors();
            _arenaModelCount = Field.ModelMeshes.Count; PrepareArenaDrawing(arena);
            LightModels(arena.Configuration); LoadTimings.Lap("arena_prepare");
            int enemySet = new BattleFormation(row).EnemySet;
            var roster = EnemySpriteRoster.Load(disc, enemySet, Pictures.Words);
            // Arena pictures the roster's strips overwrote (decoded again from the one VRAM).
            if (Pictures.Flush() != Error.Ok) throw new InvalidOperationException("The arena's pictures cannot be decoded from the battle's VRAM.");
            GD.Print($"XENO_BATTLE_VRAM battle={FieldId}.{Formation} arena_pictures={arena.Textures.Order.Count} redecoded_after_roster={Pictures.Redecoded}");
            LoadTimings.Lap("roster");
            byte[]? battleOverlay = null; System.Collections.Generic.Dictionary<int, int>? enemyGears = null;
            // The mounted combatants' rigs are decoded from the disc together on the worker pool (independent pure decodes);
            // each is then built in slot order.
            var gearData = new GearRigData?[BattleState.SlotCount]; var mounted = new List<int>();
            for (int slot = 0; slot < BattleState.SlotCount; slot++)
            {
                var participant = state[slot]; if (!participant.Filled || !participant.Mounted) continue;
                mounted.Add(slot);
                if (slot < 3) battleOverlay ??= XenoDisc.Unpack(disc.DirectoryFile(GearRigSource.BattleOverlayDirectory, GearRigSource.BattleOverlayFile));
                else enemyGears ??= GearRigSource.EnemyGearModels(disc.DirectoryFile(GearRigSource.EnemyDirectory, enemySet * 2 + 1));
            }
            try
            {
                System.Threading.Tasks.Parallel.ForEach(mounted, slot =>
                {
                    var participant = state[slot];
                    if (slot < 3) { gearData[slot] = GearRigSource.PartyGear(disc, battleOverlay!, participant.Character.Gear.Id); return; }
                    if (!enemyGears!.TryGetValue(participant.EnemyType, out int owner)) throw new InvalidDataException($"Enemy type {participant.EnemyType} of set {enemySet} is mounted but its roster entry is not a Gear.");
                    gearData[slot] = GearRigSource.EnemyGear(disc, enemySet, owner);
                });
            }
            catch (AggregateException error) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.Flatten().InnerExceptions[0]).Throw(); }
            LoadTimings.Lap("gear_sources");
            for (int slot = 0; slot < BattleState.SlotCount; slot++)
            {
                var participant = state[slot]; if (!participant.Filled) continue;
                if (participant.Mounted)
                {
                    // A Gear body: the party Gear's battle bank (800c3508) or the enemy set's Gear entry (801e6314 sharing), built
                    // by the one rig builder and shown in its base pose; the Gear action interpreter plays its programs.
                    var data = gearData[slot]!;
                    string actorId = participant.ActorId; LoadTimings.Lap("gear_source");
                    ShowGear(slot, data); LoadTimings.Lap("gear_rig");
                    var gearBody = Field.Actors[actorId];
                    participant.ReadPosition = () => new(gearBody.Position.X, gearBody.Position.Y, gearBody.Position.Z);
                    participant.WritePosition = value => Field.SetActorPosition(actorId, new(value.X, value.Y, value.Z));
                    _stances[slot] = -1;
                    continue;
                }
                SpriteBank bank; SpriteSheet? sheet = null; int stance;
                // Enemies stand in their roster entry's default animation (+11); the party in animation 1 (801e67a4 -> 800ba984:
                // stance and first animation 1).
                if (slot < 3) { bank = BattleSprites.Party(disc, participant.Character.Id); stance = 1; }
                else { (bank, var enemySheet) = roster.Drawing(participant.EnemyType); sheet = enemySheet; stance = roster.Entries[participant.EnemyType].DefaultAnimation; }
                _drawings[slot] = (bank, bank.SheetPictures ? sheet : null, new SortedSet<int> { 0, stance });   // the drawing's default clip is animation 0 (idle)
                // The party member's attack bundle (the alternate set +4c): its frames join the drawing from AlternateFrames.
                if (slot < 3) _attackBanks[slot] = Xeno.Battle.BattleEffectBanks.PartyAttacks(disc, participant.Character.Id);
                Draw(slot, assets); LoadTimings.Lap("sprite_slot");
                string id = participant.ActorId;
                if (Field.SetActorAnimation(id, stance switch { 0 => "idle", 1 => "walk", _ => "animation." + stance }) != Error.Ok) throw new InvalidOperationException($"Slot {slot} has no animation {stance}.");
                var body = Field.Actors[id];
                participant.ReadPosition = () => new(body.Position.X, body.Position.Y, body.Position.Z);
                participant.WritePosition = value => Field.SetActorPosition(id, new(value.X, value.Y, value.Z));
                _stances[slot] = stance;
            }
            for (int slot = 0; slot < BattleState.SlotCount; slot++)
            {
                var participant = state[slot];
                // A mounted combatant's body faces by its Gear's root drawing matrix alone (8009fb70: CompMatrix(view, record 0
                // +0c)); an engine aim would turn its rig a second time.
                if (participant.Filled && participant.CurrentTarget >= 0 && _gearBodies[slot] == null && Field.AimActor(participant.ActorId, new(ActorAimKind.Actor, Target: state[participant.CurrentTarget].ActorId)) != Error.Ok) throw new InvalidOperationException("Cannot face the combatant's target.");
            }
            StartCamera(arena); LoadTimings.Lap("camera");
            StartInterface(disc, enemySet); LoadTimings.Lap("interface");
            // The battle's sound on the one sound service: entry sounds (8001bbac, requested mode 8005954c), the field's battle piece with the field piece held (800783a0), the battle event set.
            _sound = assets.Sound(disc);
            _sound.BattleEntry((int)request.Entry); if (!request.StarterMusic && !loop.DiscBattleMusicContinues) _sound.StartBattleMusic(_sound.BattleMusic); _starterMusic = request.StarterMusic; _sound.EnterBattle();
            GD.Print($"XENO_BATTLE_SOUND battle={FieldId}.{Formation} music={_sound.CurrentMusic} held={(_sound.HasHeldMusic ? 1 : 0)} field_music={_sound.FieldMusicBeforeBattle}");
            Host = new DiscBattleEventHost(Field, Encounter, _sound, XenoNames.Load(disc), Camera, Playback, disc);
            // The effect interpreter's tremor (cb, 800c1410) starts the one scene shake (800b3658), as the event's does.
            Playback.Tremor = Camera.Shake;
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
            loop.DiscBattleReady(this); LoadTimings.Lap("ready"); LoadTimings.Report($"battle={FieldId}.{Formation}");
        }
        catch (Exception error) { loop.FieldFailed($"Cannot run battle {FieldId}.{Formation} from the disc: {error}"); }
    }

    /// <summary>Connects the action playback to the scene: every drawn task's frame and primitive state (Effects), the
    /// sprites' sound sets through the one sound service (80039e60 PlaySetSound, 80039db8 PlayReservedSetSound; b0 the
    /// resident battle set; a party attack's bundle set registered by the action driver as the attack starts, 800bf354 ->
    /// 800c0fac, and released at the action's end, 800bf3a4 -> 800c1140; the voice bank, 800b8b68), and the fader
    /// (800b39c0); the tremor is BattleCamera's shake (set in _Ready).</summary>
    private void Present(XenoDisc disc)
    {
        var sound = _sound!;
        Playback.Presentation = PresentTask;
        object? bundle = null; int bundleIdentifier = -1;
        Playback.RegisterBundle = slot =>
        {
            var parts = ResourceContainer.Split(disc.DirectoryFile(Xeno.Battle.BattleEffectBanks.PartyDirectory, Xeno.Battle.BattleEffectBanks.PartyAttackFile(Encounter.State[slot].Character.Id)));
            bundleIdentifier = sound.LoadBattleBundle(parts); bundle = new object();
            return bundle;
        };
        // 800c0fac on the cast ability's resource: its sound set when it carries one from part 3 on.
        Playback.RegisterAbilitySounds = ability =>
        {
            var parts = ResourceContainer.Split(disc.DirectoryFile(Xeno.Battle.BattleEffectBanks.AbilityDirectory, ability * 2 + 0x20));
            bool sounds = false; for (int part = 3; part < parts.Length; part++) sounds |= parts[part].AsSpan().StartsWith("seds"u8);
            if (!sounds) return new object();
            bundleIdentifier = sound.LoadBattleBundle(parts); bundle = new object();
            return bundle;
        };
        Playback.MusicFade = sound.FadeMusic;
        Playback.ReleaseBundle = () => { sound.ReleaseBattleBundle(); bundle = null; bundleIdentifier = -1; };
        Playback.LoadVoiceBank = sound.LoadVoiceBank;
        // 800b7e10..800b7e44: the ability's picture file streamed into the battle's VRAM (sets drawing from it are composed
        // again when they are next drawn).
        Playback.LoadAbilityPictures = ability =>
        {
            var file = disc.DirectoryFile(Xeno.Battle.BattleEffectBanks.AbilityDirectory, ability * 2 + 0x21);
            if (file.Length <= 0x10) return;
            FieldVram.UploadStream(Pictures.Words, file);
            foreach (var slot in _sheetSetSlots) _staleSheetSlots.Add(slot);
        };
        // MoveImage (8004495c) from the effects (c3 6b) and the ability load (resource e3h) on the battle's one VRAM.
        Playback.VramMove = (x, y, width, height, toX, toY) =>
        {
            Pictures.Words.Move(x, y, width, height, toX, toY);
            foreach (var slot in _sheetSetSlots) _staleSheetSlots.Add(slot);
        };
        // The frame builds' VRAM writes (8001dae8 queue, applied by 80025044) and sprite program fc's uploads on the same VRAM:
        // a packed set's pictures and palettes; a set composed from VRAM words they write is composed again when next drawn.
        // c3 54 keeps VRAM rectangles (StoreImage) and copies the frame on screen.
        Playback.Vm.UploadVram = (x, y, width, height, words) => { Pictures.Words.Write(x, y, width, height, words); SheetWritten(x, y, width, height); };
        Playback.Vm.ClearVram = (x, y, width, height) => { Pictures.Words.Fill(x, y, width, height, 0, 0, 0); SheetWritten(x, y, width, height); };
        Playback.Vm.StoreVram = (x, y, width, height) => Pictures.Words.Read(x, y, width, height);
        Playback.Vm.CaptureDisplay = () => XenoVramPictures.CaptureDisplay(Field) is { } frame ? XenoVramPictures.FrameWords(frame) : null;
        Playback.ReloadResidentPictures = () =>
        {
            Xeno.Battle.BattleEffectBanks.UploadCommonPictures(disc, Pictures.Words);
            foreach (var slot in _sheetSetSlots) _staleSheetSlots.Add(slot);
        };
        // The initial common-bank loader (801e6dc8) makes the same uploads before the first battle frame.
        Playback.ReloadResidentPictures();
        Playback.LoadGearBank = sound.LoadGearBank;
        // The Gears' sounds (800ae220 sets resolved): play 80039e60, level 8003a2e4, volume 8003a3b8.
        if (Playback.Gears is { } gears)
        {
            gears.ResidentSet = () => sound.BattleSetIdentifier;
            // 05 800ab33c..800ab368: the bundle's sound set (+b4 entry 1) is registered (80038428) unless it already is;
            // 06 -> 800b0060 unregisters it (8003852c).
            var bundleSets = new System.Collections.Generic.Dictionary<Xeno.Battle.GearBundle, uint>();
            gears.BundlePresentation = (slot, bundle) =>
            {
                var drawing = bundle.Drawing;
                if (drawing.Length < 2 || drawing[1].Length == 0 || sound.HasSet(drawing[1])) return false;
                bundleSets[bundle] = sound.RegisterSet(drawing[1]).Handle; return true;
            };
            gears.BundleRelease = (slot, bundle) => { if (bundleSets.Remove(bundle, out uint handle)) sound.UnregisterSet(handle); };
            gears.Sounds = request =>
            {
                switch (request.Routine)
                {
                    case 0x80039e60: sound.PlaySetSound(request.Identifier, request.Sound); break;
                    case 0x8003a2e4: sound.SetSetSoundLevel(request.Identifier, request.Sound, request.Value); break;
                    case 0x8003a3b8: sound.SetSetSoundVolume(request.Identifier, request.Sound, request.Value, request.Ticks); break;
                    default: throw new InvalidOperationException($"Gear sound routine {request.Routine:x8} has no sound service call.");
                }
            };
        }
        Playback.Vm.CommonSounds = SoundResident;
        Playback.Sounds = (task, set, number, routine) =>
        {
            // A set the driver no longer holds (a bundle released at its action's end) plays nothing.
            int identifier = ReferenceEquals(set, SoundResident) ? sound.BattleSetIdentifier : ReferenceEquals(set, bundle) ? bundleIdentifier : -1;
            if (identifier < 0) return;
            if (routine == 0x8003a14c) sound.StopSetSound(identifier, number);
            else if (routine == 0x80039db8) sound.PlayReservedSetSound(identifier, number);
            else if (routine == 0x80039ec4) sound.PlaySetSoundOn(identifier, number & 0xff, number >> 8);
            else sound.PlaySetSound(identifier, number);
        };
        // 800b39c0 through the one fader of the battle host.
        Playback.Fader = (mode, red, green, blue, duration) => Host.Fader(duration, mode, red, green, blue);
    }
    private static readonly object SoundResident = new();

    /// <summary>The battle's one clock (<see cref="BattleFrameClock"/>): blanks per drawn frame and update passes.</summary>
    public Xeno.Battle.BattleFrameClock Clock { get; } = new();
    /// <summary>The blanks the frame last run lasts (the title loop runs the next <see cref="Tick"/> after them); a frame
    /// the screen warp holds is one blank of its own VSync loop.</summary>
    public int FrameVblanks => Playback.Vm.ScreenWarp != null ? 1 : Clock.FrameVblanks;

    /// <summary>One drawn battle frame (800be790 and the battle loop's work before it), in one order: the player's buttons
    /// (one edge variable, <see cref="_pressed"/>), the event host's frame (a confirm press drives the event dialogue), then
    /// the event slice while the battle loop called the event (opening, call sites), else battle end (closing run, result
    /// program) or one tick of the typed rules; the action playback with its update passes (<see cref="BattleFrameClock.Passes"/>:
    /// the effect tasks, fader and shake once per vertical blank, each catch-up pass after a camera update); the camera
    /// (800bbab8), the interface (its HUD ticks once per blank) and the event's OP2B counters (once per blank in HUD
    /// mode 2). The frame's elapsed blanks (<see cref="Cost"/>) end it.</summary>
    public void Tick(int buttons)
    {
        _pressed = buttons & ~_held; _held = buttons;
        // c3 54's screen warp runs a VSync loop of its own inside the opcode: the battle frame waits for it.
        if (Playback.Vm.ScreenWarp != null) { HoldWarpFrame(); return; }
        EndWarp();
        int passes = Clock.Passes;
        if (Encounter.Event is { } ev) ev.ClockCountsWaits = true;
        // The warp ran inside a task's step (c3 54): the battle frame it stopped goes on with the rest of the effect tasks and
        // the frame's other work, then draws.
        if (Playback.Vm.FrameHeld)
        {
            Playback.Frame(Clock, CatchUpCamera);
            if (Playback.Vm.ScreenWarp != null) { HoldWarpFrame(); return; }
            EndFrame();
            return;
        }
        // The scene's presentation clock (screen colour effects: the fader task 800b36bc and the scene shake run in the
        // update list) steps once per vertical blank.
        for (int pass = 0; pass < passes; pass++) Field.AdvancePresentation();
        Host.Frame(_pressed);
        // A host routine that draws frames inside itself (800be790 from the voice wait) holds the loop: tasks, camera, view only.
        if (Host.Holding) Playback.Frame(Clock, CatchUpCamera);
        else if (Encounter.AdvanceEvent()) Playback.Frame(Clock, CatchUpCamera);
        else if (Encounter.State.Cycle.Stage == TurnStage.Finished)
        {
            // Battle end may hand the frame back to the title loop, which leaves this scene: the view is drawn first.
            Playback.Frame(Clock, CatchUpCamera);
            PresentFrame(); Clock.End(Xeno.Battle.BattleFrameCost.Elapsed(Encounter.State)); Close(); return;
        }
        else
        {
            Encounter.SetButtons(buttons);
            var result = Encounter.AdvanceTick(Clock.HudTicks);
            if (!result.Succeeded) throw new InvalidOperationException(result.Error);
            var playback = Encounter.State.Queue.Playback;
            if (playback.AwaitingPlayback && AcknowledgePlayback)
            {
                if (!Encounter.CompletePlayback(playback.Requested)) throw new InvalidOperationException("The playback receipt is no longer current.");
            }
            // The current action's drawing runs on the battle effect interpreter; its receipt is acknowledged when the drawing
            // ends. An opcode or state the interpreter does not have yet stops the battle with its name and address.
            else Playback.Frame(Clock, CatchUpCamera);
        }
        // A c3 54 in this frame: its loop's first frame is what the screen shows next.
        if (Playback.Vm.ScreenWarp != null) { HoldWarpFrame(); return; }
        EndFrame();
    }

    private void EndFrame()
    {
        PresentFrame();
        if (Pictures.Flush() != Error.Ok) throw new InvalidOperationException("The battle's VRAM pictures cannot be decoded again.");
        Clock.End(Xeno.Battle.BattleFrameCost.Elapsed(Encounter.State));
    }

    /// <summary>The frame's view: the Gears' poses, effects and drawings, the camera's last update of the frame with the
    /// scene shake, the interface with its HUD ticks, and the event's OP2B counters (8008a3ec in HUD mode 2) once per blank.</summary>
    private void PresentFrame()
    {
        PoseGears(); PresentEffects(); PresentDrawings(); Camera.StepShake(); AdvanceCamera();
        _hudTicks = Clock.HudTicks; PresentInterface();
        if (Encounter.Event is { } ev && Encounter.State.Script is { CameraMode: 2 })
            for (int tick = 0; tick < _hudTicks; tick++) ev.Tick();
    }

    /// <summary>A catch-up pass's camera update (800be8ec): the scene shake's step and 800bbab8.</summary>
    private void CatchUpCamera()
    {
        Camera.StepShake(); ReadCameraSubjects(); Playback.UpdateCamera();
    }

    /// <summary>Checks only: each queued action's receipt is acknowledged as soon as it is requested, without drawing it (as the
    /// headless disc-battle contract does), for battles whose drawings stop at an opcode the effect interpreter lacks.</summary>
    public bool AcknowledgePlayback { get; set; }
    /// <summary>The victory result screen's stage (0 summary .. 3 rewards), or -1 while it is not shown.</summary>
    public int ResultStage => _result?.Stage ?? -1;

    private bool _closed, _finalized;
    private int _leaveTicks;

    /// <summary>
    /// Battle end as the battle program runs it: the event's closing run (800713d4..80071558,
    /// <see cref="BattleEncounter.AdvanceClosing"/>), then the result program (801e252c). A silent victory and an escape need
    /// no result screen: an escape raises the fader to black over 0x28 frames and steps 0x28 frames (800b85f4); a lost
    /// battle steps two frames (801e211c). The victory result screen (EXP, levels, items)
    /// is the result program over the result interface from the disc (<see cref="AdvanceResultScreen"/>). Then the title loop
    /// returns to the field.
    /// </summary>
    private void Close()
    {
        var state = Encounter.State;
        if (!_closed)
        {
            if (!Encounter.AdvanceClosing()) return;
            _closed = true;
            Playback.BeginEndAnimation(Encounter.EndAnimation);
            if (Encounter.EndAnimation == BattleEndAnimation.Victory) FrameCamera(-1);
            else if (Encounter.EndAnimation == BattleEndAnimation.Escape) FrameCamera(0);
        }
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
            if (Encounter.EndAnimation == BattleEndAnimation.Escape)
            {
                // The fader runs 0x28 * 2 task steps (one per blank); the battle steps 0x28 drawn frames.
                if (_leaveTicks == 0 && Field.SetScreenColorEffect(new(1, 1, 1, 1), 0x28 * 2, CanvasItemMaterial.BlendModeEnum.Sub) != Error.Ok) throw new InvalidOperationException("Cannot present the escape fader.");
                if (_leaveTicks++ < 0x28) return;
            }
            var finalized = Encounter.FinalizeResults(); if (!finalized.Succeeded) throw new InvalidOperationException(finalized.Error);
            Exit = Encounter.Exit; _finalized = true; _leaveTicks = 0;
        }
        if (Exit == BattleExit.GameOver && _leaveTicks++ < DefeatFrames) return;
        GetNode<TitleLoop>("/root/TitleLoop").DiscBattleReturned(Exit);
    }
    /// <summary>The finished battle's result byte (800594d0).</summary>
    public BattleExit Exit { get; private set; }

    public override void _ExitTree()
    {
        if (Encounter != null && ReferenceEquals(Encounter.World.Battle, Encounter.State)) Encounter.World.EndBattle();
        RetireInterface();
        foreach (var asset in _assets) asset.Dispose();
        foreach (var pictures in _assetPictures.Values) foreach (var picture in pictures) picture.Dispose();
        _assetPictures.Clear(); _assets.Clear();
        // Battle end: the sets are released and the field piece returns (800790b0).
        Host?.ReleaseEventSet();
        if (_sound != null) { _sound.LeaveBattle(); if (!_starterMusic && !PreserveMusicOnExit) _sound.EndBattleMusic(); _sound = null; }
    }
}
