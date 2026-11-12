using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Wol.Engine.Combat;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

internal static class XenoDomainContracts
{
    public static void Main(string[] args)
    {
        foreach (string argument in args.Where(static item => item.StartsWith("--status-cases=", StringComparison.Ordinal))) StatusContracts.Run(argument[15..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--angle-cases=", StringComparison.Ordinal))) AngleContracts.Run(argument[14..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--angle-step-cases=", StringComparison.Ordinal))) AngleStepContracts.Run(argument[19..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--battling-result-cases=", StringComparison.Ordinal))) BattlingContracts.Run(argument[24..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--battling-math-cases=", StringComparison.Ordinal))) BattlingMathContracts.Run(argument[22..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--battling-camera-cases=", StringComparison.Ordinal))) BattlingCameraContracts.Run(argument[24..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--battling-fighter-cases=", StringComparison.Ordinal))) BattlingFighterContracts.Run(argument[25..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--battling-opponent-cases=", StringComparison.Ordinal))) BattlingOpponentContracts.Run(argument[26..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--battling-table-cases=", StringComparison.Ordinal)))
            BattlingTableContracts.Run(argument[23..],args.Where(static item => item.StartsWith("--discs=", StringComparison.Ordinal)).Select(static item => item[8..]).LastOrDefault()??throw new ArgumentException("--battling-table-cases needs --discs=<disc copy root>."));
        foreach (string argument in args.Where(static item => item.StartsWith("--battling-match-cases=", StringComparison.Ordinal)))
            BattlingMatchContracts.Run(argument[23..],args.Where(static item => item.StartsWith("--discs=", StringComparison.Ordinal)).Select(static item => item[8..]).LastOrDefault()??throw new ArgumentException("--battling-match-cases needs --discs=<disc copy root>: the Battling program is read from the disc files."));
        foreach (string argument in args.Where(static item => item.StartsWith("--navigation-cases=", StringComparison.Ordinal))) NavigationContracts.Run(argument[19..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--disc-battle-menu=", StringComparison.Ordinal)))
            DiscBattleContracts.Run(argument[19..], args.Where(static item => item.StartsWith("--battle-image=", StringComparison.Ordinal)).Select(static item => item[15..]).LastOrDefault() ?? "/home/virant/dev/wol/xeno/disc1.bin", drawn: true, menu: true);
        foreach (string argument in args.Where(static item => item.StartsWith("--disc-battle-items=", StringComparison.Ordinal)))
            DiscBattleContracts.Run(argument[20..], args.Where(static item => item.StartsWith("--battle-image=", StringComparison.Ordinal)).Select(static item => item[15..]).LastOrDefault() ?? "/home/virant/dev/wol/xeno/disc1.bin", drawn: true, items: true);
        foreach (string argument in args.Where(static item => item.StartsWith("--ability-gear=", StringComparison.Ordinal)))
            AbilityGearContracts.Run(argument[15..], args.Where(static item => item.StartsWith("--battle-image=", StringComparison.Ordinal)).Select(static item => item[15..]).LastOrDefault() ?? "/home/virant/dev/wol/xeno/disc1.bin");
        foreach (string argument in args.Where(static item => item.StartsWith("--disc-battle-drawn=", StringComparison.Ordinal)))
            DiscBattleContracts.Run(argument[20..], args.Where(static item => item.StartsWith("--battle-image=", StringComparison.Ordinal)).Select(static item => item[15..]).LastOrDefault() ?? "/home/virant/dev/wol/xeno/disc1.bin", drawn: true);
        DiscBattleContracts.World = args.Where(static item => item.StartsWith("--battle-world=", StringComparison.Ordinal)).Select(static item => item[15..]).LastOrDefault();
        foreach (string argument in args.Where(static item => item.StartsWith("--disc-battle-ether=", StringComparison.Ordinal)))
            DiscBattleContracts.Run(argument[20..], args.Where(static item => item.StartsWith("--battle-image=", StringComparison.Ordinal)).Select(static item => item[15..]).LastOrDefault() ?? "/home/virant/dev/wol/xeno/disc1.bin", drawn: true, fight: true, ether: true);
        foreach (string argument in args.Where(static item => item.StartsWith("--disc-battle-player=", StringComparison.Ordinal)))
            DiscBattleContracts.Run(argument[21..], args.Where(static item => item.StartsWith("--battle-image=", StringComparison.Ordinal)).Select(static item => item[15..]).LastOrDefault() ?? "/home/virant/dev/wol/xeno/disc1.bin", drawn: true, player: true);
        foreach (string argument in args.Where(static item => item.StartsWith("--disc-battle-fight=", StringComparison.Ordinal)))
            DiscBattleContracts.Run(argument[20..], args.Where(static item => item.StartsWith("--battle-image=", StringComparison.Ordinal)).Select(static item => item[15..]).LastOrDefault() ?? "/home/virant/dev/wol/xeno/disc1.bin", drawn: true, fight: true);
        foreach (string argument in args.Where(static item => item.StartsWith("--disc-battle-inputs=", StringComparison.Ordinal)))
            DiscBattleInputContracts.Run(argument[21..], args.Where(static item => item.StartsWith("--converted-inputs=", StringComparison.Ordinal)).Select(static item => item[19..]).LastOrDefault() ?? throw new ArgumentException("--disc-battle-inputs needs --converted-inputs=<converted_inputs.py output>."), args.Where(static item => item.StartsWith("--battle-image=", StringComparison.Ordinal)).Select(static item => item[15..]).LastOrDefault() ?? "/home/virant/dev/wol/xeno/disc1.bin");
        foreach (string argument in args.Where(static item => item.StartsWith("--disc-battle=", StringComparison.Ordinal)))
            DiscBattleContracts.Run(argument[14..], args.Where(static item => item.StartsWith("--battle-image=", StringComparison.Ordinal)).Select(static item => item[15..]).LastOrDefault() ?? "/home/virant/dev/wol/xeno/disc1.bin");
        string? discs = args.Where(static item => item.StartsWith("--discs=", StringComparison.Ordinal)).Select(static item => item[8..]).LastOrDefault();
        string? worldMapImage = args.Where(static item => item.StartsWith("--worldmap-image=", StringComparison.Ordinal)).Select(static item => item[17..]).LastOrDefault();
        foreach (string argument in args.Where(static item => item.StartsWith("--disc-menus=", StringComparison.Ordinal))) DiscMenuContracts.Run(argument[13..]);
        // --save-record=SAVE.json:OUT (for the menu oracles): a route save earned by play as the save block the retail menu
        // programs read (8006d634, New Game's image with every typed field written over it).
        foreach (string argument in args.Where(static item => item.StartsWith("--save-record=", StringComparison.Ordinal))) MenuDrawContracts.SaveRecord(argument[14..], args.FirstOrDefault(static item => item.StartsWith("--disc-image=", StringComparison.Ordinal))?[13..] ?? "/home/virant/dev/wol/xeno/disc1.bin");
        foreach (string argument in args.Where(static item => item.StartsWith("--newgame-out=", StringComparison.Ordinal))) NewGameContracts.Run(argument[14..], worldMapImage == null ? discs : null, worldMapImage);
        foreach (string argument in args.Where(static item => item.StartsWith("--worldmap-export=", StringComparison.Ordinal))) WorldMapDiscContracts.Run(argument[18..], worldMapImage == null ? discs : null, worldMapImage, args.Where(static item => item.StartsWith("--worldmap-disc=", StringComparison.Ordinal)).Select(static item => int.Parse(item[16..])).LastOrDefault(1));
        foreach (string argument in args.Where(static item => item.StartsWith("--worldmap-sea=", StringComparison.Ordinal))) WorldMapSeaContracts.Run(argument[15..], discs ?? throw new ArgumentException("--worldmap-sea needs --discs=<installed disc root>: the map is decoded from the disc files."));
        foreach (string argument in args.Where(static item => item.StartsWith("--worldmap-cutscene-setups=", StringComparison.Ordinal))) WorldMapCutsceneContracts.SetUps(argument[27..], discs ?? throw new ArgumentException("--worldmap-cutscene-setups needs --discs=<installed disc root>."));
        foreach (string argument in args.Where(static item => item.StartsWith("--worldmap-playable-effects=", StringComparison.Ordinal))) WorldMapCutsceneContracts.Playable(argument[28..], discs ?? throw new ArgumentException("--worldmap-playable-effects needs --discs=<installed disc root>."));
        foreach (string argument in args.Where(static item => item.StartsWith("--worldmap-surface=", StringComparison.Ordinal))) WorldMapCutsceneContracts.Surface(argument[19..], discs ?? throw new ArgumentException("--worldmap-surface needs --discs=<installed disc root>."));
        foreach (string argument in args.Where(static item => item.StartsWith("--worldmap-sea-objects=", StringComparison.Ordinal))) WorldMapSeaObjectsContracts.Run(argument[23..], discs ?? throw new ArgumentException("--worldmap-sea-objects needs --discs=<installed disc root>."));
        foreach (string argument in args.Where(static item => item.StartsWith("--worldmap-cutscenes=", StringComparison.Ordinal))) WorldMapCutsceneContracts.Run(argument[21..], discs ?? throw new ArgumentException("--worldmap-cutscenes needs --discs=<installed disc root>: the program is read from the disc files."));
        foreach (string argument in args.Where(static item => item.StartsWith("--worldmap-gears=", StringComparison.Ordinal))) WorldMapGearContracts.Run(argument[17..], discs ?? throw new ArgumentException("--worldmap-gears needs --discs=<installed disc root>: the map is decoded from the disc files."));
        foreach (string argument in args.Where(static item => item.StartsWith("--worldmap-control-cases=", StringComparison.Ordinal))) WorldMapControlContracts.Run(argument[25..], discs ?? throw new ArgumentException("--worldmap-control-cases needs --discs=<installed disc root>: the map is decoded from the disc files."));
        foreach (string argument in args.Where(static item => item.StartsWith("--damage-application-cases=", StringComparison.Ordinal))) DamageContracts.Run(argument[27..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--entry-cases=", StringComparison.Ordinal))) EntryContracts.Run(argument[14..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--item-menu-cases=", StringComparison.Ordinal))) ItemMenuContracts.Run(argument[18..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--shop-cases=", StringComparison.Ordinal))) ShopSourceContracts.Run(argument[13..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--turn-cases=", StringComparison.Ordinal))) TurnSourceContracts.Run(argument[13..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--enemy-cases=", StringComparison.Ordinal))) EnemyDecisionContracts.Run(argument[14..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--reaction-encounter=", StringComparison.Ordinal))) ReactionContracts.RunEncounter(argument[21..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--reaction-ends-encounter=", StringComparison.Ordinal))) ReactionContracts.RunEndingEncounter(argument[26..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--encounters=", StringComparison.Ordinal))) EncounterContracts.Run(argument[13..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--escape-cases=", StringComparison.Ordinal))) EscapeContracts.Run(argument[15..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--damage-cases=", StringComparison.Ordinal))) { using var cases=JsonDocument.Parse(File.ReadAllText(argument[15..]));Xeno.Tests.DamageDisplayContracts.Run(cases.RootElement); }
        foreach (string argument in args.Where(static item => item.StartsWith("--menu-cases=", StringComparison.Ordinal))) MenuContracts.Run(argument[13..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--gear-combat-cases=", StringComparison.Ordinal))) GearCombatContracts.Run(argument[20..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--foot-deathblow-cases=", StringComparison.Ordinal))) FootDeathblowContracts.Run(argument[23..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--gear-simulation=", StringComparison.Ordinal))) GearCombatContracts.Simulate(argument[18..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--gear-hud-cases=", StringComparison.Ordinal))) GearCombatContracts.RunHud(argument[17..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--gear-fuel-line-cases=", StringComparison.Ordinal))) GearFuelLineContracts.Run(argument[23..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--gear-special-option-cases=", StringComparison.Ordinal))) GearSpecialOptionContracts.Run(argument[28..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--party-window-cases=", StringComparison.Ordinal))) PartyWindowContracts.Run(argument[21..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--gear-command-panel-cases=", StringComparison.Ordinal))) GearCommandPanelContracts.Run(argument[27..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--gear-decoration-isolation=", StringComparison.Ordinal))) GearDecorationIsolationContracts.Run(argument[28..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--main-menu-cases=", StringComparison.Ordinal))) MainMenuContracts.Run(argument[18..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--field-item-cases=", StringComparison.Ordinal))) FieldItemContracts.Run(argument[19..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--character-equipment-cases=", StringComparison.Ordinal))) CharacterEquipmentContracts.Run(argument[28..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--menu-equip-cases=", StringComparison.Ordinal))) EquipContracts.Run(argument[19..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--menu-ability-cases=", StringComparison.Ordinal))) AbilityMenuContracts.Run(argument[21..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--menu-gear-cases=", StringComparison.Ordinal))) GearMenuContracts.Run(argument[18..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--menu-panel-cases=", StringComparison.Ordinal))) MainMenuPanelContracts.Run(argument[19..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--menu-file-cases=", StringComparison.Ordinal))) MainMenuFileContracts.Run(argument[18..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--debug-item-cases=", StringComparison.Ordinal))) DebugItemContracts.Run(argument[19..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--card-cases=", StringComparison.Ordinal))) MemoryCardContracts.Run(argument[13..], args.FirstOrDefault(static item => item.StartsWith("--disc-image=", StringComparison.Ordinal))?[13..] ?? throw new ArgumentException("--card-cases needs --disc-image=<disc1.bin>."));
        foreach (string argument in args.Where(static item => item.StartsWith("--battle-counter-cases=", StringComparison.Ordinal))) BattleCounterContracts.Run(argument[23..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--turn-kind-cases=", StringComparison.Ordinal))) TurnKindContracts.Run(argument[18..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--record-save-cases=", StringComparison.Ordinal))) RecordSaveContracts.Run(argument[20..], args.FirstOrDefault(static item => item.StartsWith("--disc-image=", StringComparison.Ordinal))?[13..] ?? throw new ArgumentException("--record-save-cases needs --disc-image=<disc1.bin>."));
        foreach (string argument in args.Where(static item => item.StartsWith("--shop-retail-cases=", StringComparison.Ordinal))) ShopRetailContracts.Run(argument[20..], args.FirstOrDefault(static item => item.StartsWith("--disc-image=", StringComparison.Ordinal))?[13..] ?? throw new ArgumentException("--shop-retail-cases needs --disc-image=<disc1.bin>."));
        foreach (string argument in args.Where(static item => item.StartsWith("--menu-draw-cases=", StringComparison.Ordinal))) MenuDrawContracts.Run(argument[18..], args.FirstOrDefault(static item => item.StartsWith("--disc-image=", StringComparison.Ordinal))?[13..] ?? throw new ArgumentException("--menu-draw-cases needs --disc-image=<disc1.bin>."));
        foreach (string argument in args.Where(static item => item.StartsWith("--gear-shop-retail-cases=", StringComparison.Ordinal))) GearShopRetailContracts.Run(argument[25..], args.FirstOrDefault(static item => item.StartsWith("--disc-image=", StringComparison.Ordinal))?[13..] ?? throw new ArgumentException("--gear-shop-retail-cases needs --disc-image=<disc1.bin>."));
        foreach (string argument in args.Where(static item => item.StartsWith("--item-cases=", StringComparison.Ordinal))) ItemContracts.Run(argument[13..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--marker-cases=", StringComparison.Ordinal))) TargetMarkerContracts.Run(argument[15..]);
        foreach (string argument in args.Where(static item => item.StartsWith("--dialogue-number-cases=", StringComparison.Ordinal))) Xeno.Tests.DialogueNumberContracts.Run(argument[24..]);
        foreach(string argument in args.Where(static item=>item.StartsWith("--effect-program=",StringComparison.Ordinal)))
        {
            using var program=JsonDocument.Parse(File.ReadAllText(argument[17..]));
            var bindings=new XenoFieldBindings<int>(program.RootElement);bindings.Seal();
            Console.WriteLine($"XENO_TYPED_EFFECT_PROGRAM_PASS file={Path.GetFileName(argument[17..])} invocations={bindings.Field.Effects.Invocations.Length} motions={bindings.Field.Effects.Motions.Length}");
        }
        SaveContracts.Run();
        WorldMapTravelContracts.Run();
        StatusRecordContracts.Run();
        FieldMenuContracts.Run();
        PartyGuestContracts.Run();
        PartyOrderBattleContracts.Run();
        ShopContracts.Run();
        foreach (string argument in args.Where(static item => item.StartsWith("--title-program=", StringComparison.Ordinal))) Xeno.Tests.TitleSequenceContracts.Run(argument[16..]);
        {
            Action<XenoWorld> increment; BattleEffectMotion motion;BattleEffectOperands captured;
            using(var source=JsonDocument.Parse("""{"world":{"vars":{},"character_stats":{},"battle_effects":{"motion":{"locals":{"0":7,"15":11},"color_bytes":{"0":128,"1":64,"2":32},"display_color":{"0":1,"1":0.5,"2":0.25}},"capture":{"requested":0,"bound":{"0":{"ticks":17}}}}},"source":{"variable_signed":{}}}"""))
            using(var operation=JsonDocument.Parse("""{"op":"add","path":["battle_effects","motion","locals","0"],"value":1}"""))
            {
                var bindings=new XenoFieldBindings<int>(source.RootElement);motion=bindings.Field.Effects.Motions[0];captured=bindings.Field.Effects.Invocations[0].Bound[0];increment=bindings.BindEffect(operation.RootElement);bindings.Seal();
            }
            var effectWorld=new XenoWorld();for(int warm=0;warm<64;warm++)increment(effectWorld);
            long motionBytes=0;
            for(int stage=0;stage<2;stage++)
            {
                long before=GC.GetAllocatedBytesForCurrentThread();for(int tick=0;tick<10000;tick++)increment(effectWorld);
                motionBytes=GC.GetAllocatedBytesForCurrentThread()-before;
            }
            if(motion.ColorBytes[0]!=128 || motion.DisplayColor[2]!=.25 || captured.Ticks!=17 || motionBytes!=0 || motion.Locals.Length!=16 || motion.Locals[0]!=20071 || motion.Locals[15]!=11)throw new Exception("Effect motion locals lost their typed owner or allocate: "+motionBytes);
            Console.WriteLine("XENO_TYPED_EFFECT_MOTION_LOCALS_PASS source_slots=16 actual_owner=1 released_json=1 runtime_bytes=0");
        }
        {
            // Event OP3E (801e95e4): the routine is released at the walk's first cycle callback (drawing op 82,
            // 800c1e5c, calling 801e93e8) or when the walk's drawing has ended; OP3F only at the drawing's end.
            using var source=JsonDocument.Parse("""{"world":{"vars":{},"character_stats":{},"battle_effects":{"walk":{"requested":0,"running":0,"completed":0,"cycles":0}}},"source":{"variable_signed":{}}}""");
            using var start=JsonDocument.Parse("""{"op":"add","path":["battle_effects","walk","requested"],"value":1}""");
            using var enter=JsonDocument.Parse("""{"op":"copy","path":["battle_effects","walk","running"],"value_path":["battle_effects","walk","requested"]}""");
            using var reset=JsonDocument.Parse("""{"op":"set","path":["battle_effects","walk","cycles"],"value":0}""");
            using var cycle=JsonDocument.Parse("""{"op":"add","path":["battle_effects","walk","cycles"],"value":1}""");
            using var end=JsonDocument.Parse("""{"op":"copy","path":["battle_effects","walk","completed"],"value_path":["battle_effects","walk","running"]}""");
            using var walk=JsonDocument.Parse("""{"any":[{"path":["battle_effects","walk","completed"],"op":"gte","value_path":["battle_effects","walk","requested"]},{"all":[{"path":["battle_effects","walk","running"],"value_path":["battle_effects","walk","requested"]},{"path":["battle_effects","walk","cycles"],"op":"gt","value":0}]}]}""");
            using var jump=JsonDocument.Parse("""{"path":["battle_effects","walk","completed"],"op":"gte","value_path":["battle_effects","walk","requested"]}""");
            var bindings=new XenoFieldBindings<int>(source.RootElement);var invocation=bindings.Field.Effects.Invocations[0];
            Action<XenoWorld> Started=bindings.BindEffect(start.RootElement),Entered=bindings.BindEffect(enter.RootElement),Reset=bindings.BindEffect(reset.RootElement),Cycled=bindings.BindEffect(cycle.RootElement),Ended=bindings.BindEffect(end.RootElement);
            var walkReleased=bindings.BindCondition(walk.RootElement);var jumpReleased=bindings.BindCondition(jump.RootElement);bindings.Seal();
            var travel=new XenoWorld();
            Cycled(travel);Started(travel);
            if(walkReleased(travel) || jumpReleased(travel))throw new Exception("A stale cycle released a travel before its drawing started.");
            Entered(travel);Reset(travel);
            if(walkReleased(travel))throw new Exception("A walk released the routine before its first cycle.");
            Cycled(travel);
            if(!walkReleased(travel) || jumpReleased(travel) || invocation.Cycles!=1)throw new Exception("The first walk cycle did not release OP3E, or released OP3F.");
            Started(travel);Entered(travel);Reset(travel);Ended(travel);
            if(!walkReleased(travel) || !jumpReleased(travel))throw new Exception("A finished drawing did not release its routine.");
            Console.WriteLine("XENO_EVENT_SPRITE_TRAVEL_WAIT_PASS first_cycle_releases_walk=1 drawing_end_releases=1 stale_cycle_ignored=1 typed_cycles=1");
        }
        var variables = new ScriptVariables(); variables.Write(0, 65535); variables.Write(2046, 0x8000);
        if (variables.Read(0, false) != 65535 || variables.Read(0, true) != -1 || variables.Read(2046, true) != -32768) throw new Exception("Script word reads lost their original signedness.");
        bool unalignedRejected = false; try { variables.Write(1, 7); } catch (ArgumentOutOfRangeException) { unalignedRejected = true; }
        if (!unalignedRejected || variables.Read(0, false) != 65535) throw new Exception("Unaligned script storage changed a source word.");
        long variableBytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            variables.Write(1024, 64);
            long variableAllocated = GC.GetAllocatedBytesForCurrentThread();
            for (int index = 0; index < 10000; index++) variables.Write(1024, variables.Read(1024, false) + 1);
            variableBytes = GC.GetAllocatedBytesForCurrentThread() - variableAllocated;
        }
        if (variableBytes != 0 || variables.Read(1024, false) != 10064) throw new Exception($"Source script variables allocate or interpret a property path: {variableBytes} bytes, value={variables.Read(1024, false)}.");
        Console.WriteLine("XENO_TYPED_VARIABLES_PASS bytes=2048 runtime_bytes=0 signed_unsigned_views=1 unaligned_rejected=1");

        Action<XenoWorld> fieldHit;
        using (var program = JsonDocument.Parse("""{"world":{"vars":{"1024":0},"character_stats":{"0":{"hp":100}}},"source":{"variable_signed":{"1024":true}}}"""))
        using (var operation = JsonDocument.Parse("""{"op":"add","path":["character_stats","0","hp"],"value":-7}"""))
        {
            var fieldBindings = new XenoFieldBindings<int>(program.RootElement); fieldHit = fieldBindings.BindEffect(operation.RootElement);
        }
        var campaign = new XenoWorld(); var fieldFei = new CharacterState(0) { Hp = 100 };
        campaign.Roster.AddInactive(fieldFei); campaign.Roster.AddInactive(new(2)); campaign.Roster.SetActive(new[] { 0 });foreach(var fielded in campaign.Roster.Active)fielded.Available=true;
        fieldHit(campaign); campaign.Roster.SetActive(new[] { 2 });foreach(var fielded in campaign.Roster.Active)fielded.Available=true; fieldHit(campaign);
        if (fieldFei.Hp != 86 || !ReferenceEquals(fieldFei, campaign.Roster.Get(0))) throw new Exception("Compiled field effects lost the canonical inactive roster record.");
        Console.WriteLine("XENO_TYPED_FIELD_BINDINGS_PASS released_source=1 canonical_active_inactive=1 persistent_story_words=1");
        {
            XenoFieldState fieldA,fieldB; Action<XenoWorld> incrementA,incrementB,globalWrite; Predicate<XenoWorld> globalRead;
            using (var source=JsonDocument.Parse("""{"source":{"variable_signed":{"0":true,"1024":true}},"world":{"vars":{"0":0,"1024":3},"character_stats":{}}}"""))
            using (var operations=JsonDocument.Parse("""[{"op":"add","path":["vars","1024"],"value":1},{"op":"set","path":["vars","0"],"value":7},{"path":["vars","0"],"value":7}]"""))
            {
                var first=new XenoFieldBindings<int>(source.RootElement); var second=new XenoFieldBindings<int>(source.RootElement);
                fieldA=first.Field; fieldB=second.Field; incrementA=first.BindEffect(operations.RootElement[0]); incrementB=second.BindEffect(operations.RootElement[0]);
                globalWrite=first.BindEffect(operations.RootElement[1]); globalRead=second.BindCondition(operations.RootElement[2]); first.Seal(); second.Seal();
            }
            incrementA(campaign); globalWrite(campaign);
            if (fieldA.Variables.Read(1024,true)!=4 || fieldB.Variables.Read(1024,true)!=3 || !globalRead(campaign) ||
                campaign.Variables.Words.Length!=512 || fieldA.Variables.Words.Length!=512 || fieldB.Variables.Words.Length!=512)
                throw new Exception("Scene-local script storage aliases another scene or duplicates the campaign word bank.");
            bool foreignRejected=false; try { campaign.Variables.Write(1024,99); } catch (ArgumentOutOfRangeException) { foreignRejected=true; }
            if (!foreignRejected || fieldA.Variables.Read(1024,true)!=4) throw new Exception("Campaign storage accepted a shadow field-local word.");
            long beforeScope=GC.GetAllocatedBytesForCurrentThread();
            for (int iteration=0;iteration<10000;iteration++) { incrementA(campaign); incrementB(campaign); }
            long scopeBytes=GC.GetAllocatedBytesForCurrentThread()-beforeScope;
            if (scopeBytes!=0 || fieldA.Variables.Read(1024,true)!=10004 || fieldB.Variables.Read(1024,true)!=10003 || !globalRead(campaign)) throw new Exception("Scoped word access allocates, copies, or restores another scene's state.");
            Console.WriteLine($"XENO_TYPED_VARIABLE_SCOPES_PASS runtime_bytes={scopeBytes} global_bytes=1024 field_local_bytes=1024 retained_fields=2 same_globals=1 independent_owners=1 no_save_restore_copy=1 foreign_range_rejected=1 released_json=1");
        }
        {
            Action<XenoWorld> join, leave, leaveSlot, available, unavailable; Predicate<XenoWorld> full;
            using (var source = JsonDocument.Parse("""{"world":{"vars":{},"character_stats":{}},"source":{"variable_signed":{}}}"""))
            using (var operations = JsonDocument.Parse("""[{"op":"array_add","path":["party"],"value":2,"unique":true,"maximum_count":3},{"op":"array_remove","path":["party"],"value":2},{"op":"array_remove","path":["party"],"value_path":["party","1"]},{"op":"array_add","path":["available_party"],"value":2,"unique":true},{"op":"array_remove","path":["available_party"],"value":2},{"path":["party"],"op":"size_gte","value":3}]"""))
            {
                var bindings = new XenoFieldBindings<int>(source.RootElement);
                join = bindings.BindEffect(operations.RootElement[0]); leave = bindings.BindEffect(operations.RootElement[1]); leaveSlot = bindings.BindEffect(operations.RootElement[2]);
                available = bindings.BindEffect(operations.RootElement[3]); unavailable = bindings.BindEffect(operations.RootElement[4]); full = bindings.BindCondition(operations.RootElement[5]); bindings.Seal();
            }
            campaign.Roster.SetActive(new[] { 0 });foreach(var fielded in campaign.Roster.Active)fielded.Available=true; var citan = campaign.Roster.Get(2); citan.Mounted = true;
            join(campaign); available(campaign); available(campaign);
            if (!ReferenceEquals(campaign.Roster.Active[1], citan) || citan.Mounted || !citan.Available || full(campaign)) throw new Exception("Typed party admission copied a member or retained its old mounted state.");
            leaveSlot(campaign); leaveSlot(campaign); unavailable(campaign);
            if (campaign.Roster.Active.Count != 1 || !ReferenceEquals(campaign.Roster.Get(2), citan) || citan.Available || fieldFei.Hp != 86) throw new Exception("Typed party removal detached stats or mishandled an empty slot.");
            for (int warm = 0; warm < 64; warm++) { join(campaign); leave(campaign); available(campaign); unavailable(campaign); }
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int iteration = 0; iteration < 10000; iteration++) { join(campaign); leave(campaign); available(campaign); unavailable(campaign); }
            long membershipBytes = GC.GetAllocatedBytesForCurrentThread() - before;
            if (membershipBytes != 0 || campaign.Roster.Active.Count != 1 || !ReferenceEquals(campaign.Roster.Get(2), citan)) throw new Exception("Party membership allocates or rebuilds stat records: " + membershipBytes);
            campaign.Roster.AddInactive(new(1)); campaign.Roster.SetActive(new[] { 0, 1, 2 });foreach(var fielded in campaign.Roster.Active)fielded.Available=true;
            if (!full(campaign)) throw new Exception("The native full-party branch cannot observe actual roster capacity.");
            join(campaign); if (campaign.Roster.Active.Count != 3 || !ReferenceEquals(campaign.Roster.Active[2], citan)) throw new Exception("A full-party admission replaced live membership.");
            Console.WriteLine($"XENO_TYPED_PARTY_MEMBERSHIP_PASS runtime_bytes={membershipBytes} actual_records=1 empty_slot=1 canonical_availability=1 no_roster_rebuild=1");
        }
        foreach (string fieldProgram in args.Where(static arg => arg.StartsWith("--field-program=", StringComparison.Ordinal)))
        {
            using var program = JsonDocument.Parse(File.ReadAllText(fieldProgram[16..]));
            InventoryContracts.Run(program.RootElement);
            var fieldBindings = new XenoFieldBindings<int>(program.RootElement); var imported = fieldBindings.CreateCampaign(program.RootElement);
            foreach (var character in program.RootElement.GetProperty("world").GetProperty("character_stats").EnumerateObject())
                if (imported.Roster.Get(int.Parse(character.Name)).Hp != character.Value.GetProperty("hp").GetInt64()) throw new Exception("Owned campaign import changed a character's HP.");
            using (var availableSource = JsonDocument.Parse("""{"path":["available_party"],"op":"contains","value":0}"""))
            {
                var available = fieldBindings.BindCondition(availableSource.RootElement);
                for (int warm = 0; warm < 64; warm++) if (!available(imported)) throw new Exception("The available roster view lost Fei.");
                long availabilityStart = GC.GetAllocatedBytesForCurrentThread();
                for (int iteration = 0; iteration < 10000; iteration++) if (!available(imported)) throw new Exception("The available roster view diverged from its actual records.");
                if (GC.GetAllocatedBytesForCurrentThread() != availabilityStart) throw new Exception("Available-party predicates boxed a roster enumerator.");
            }
            int importedGears=0;
            foreach(var character in program.RootElement.GetProperty("world").GetProperty("character_stats").EnumerateObject())
            {
                var stats=character.Value;if(!stats.TryGetProperty("gear_hp",out var hp))continue;
                var gear=imported.Roster.Get(int.Parse(character.Name)).Gear;
                if(gear.Hp!=hp.GetInt64() || gear.MaxHp!=stats.GetProperty("gear_max_hp").GetInt64() || gear.Fuel!=stats.GetProperty("gear_fuel").GetInt64() || gear.MaxFuel!=stats.GetProperty("gear_max_fuel").GetInt64() || gear.Status7c!=stats.GetProperty("gear_status7c").GetInt32() || gear.Agility!=stats.GetProperty("gear_agility").GetInt32())throw new Exception("Owned kernel Gear import changed source resources or readiness.");
                foreach(var stat in stats.EnumerateObject())
                {
                    if(stat.Name.StartsWith("gear_accessory_",StringComparison.Ordinal) && int.TryParse(stat.Name[15..],out int accessorySlot))
                    {if(gear.Accessories[accessorySlot]!=stat.Value.GetInt32())throw new Exception("Kernel import changed Gear accessory identity.");continue;}
                    if(stat.Name.StartsWith("gear_status_duration_",StringComparison.Ordinal))
                    {if(gear.StatusDurations[int.Parse(stat.Name[21..])]!=stat.Value.GetInt32())throw new Exception("Kernel import changed Gear condition duration.");continue;}
                    if(stat.Name=="gear_command_flags")
                    {if(imported.Roster.Get(int.Parse(character.Name)).GearCommandFlags!=stat.Value.GetInt32())throw new Exception("Kernel import changed pilot Gear command flags.");continue;}
                    if(!stat.Name.StartsWith("gear_",StringComparison.Ordinal))continue;
                    string member=string.Concat(stat.Name[5..].Split('_').Select(static word=>char.ToUpperInvariant(word[0])+word[1..]));
                    if(Convert.ToInt64(typeof(GearState).GetField(member)?.GetValue(gear)??typeof(GearState).GetProperty(member)?.GetValue(gear)??throw new Exception("Unknown imported Gear field: "+member))!=stat.Value.GetInt64())throw new Exception("Kernel import changed Gear combat field: "+stat.Name);
                }
                importedGears++;
            }
            var initialActor = imported.Roster.Active[0]; var ownedBattle = imported.BeginBattle();
            if (!ReferenceEquals(initialActor, ownedBattle[0].Character) || !ReferenceEquals(initialActor.Gear,ownedBattle[0].Character.Gear)) throw new Exception("Owned campaign import created an encounter stat copy.");
            if(importedGears>0)Console.WriteLine($"XENO_KERNEL_GEAR_IMPORT_PASS records={importedGears} canonical_roster=1 current_max_fuel_u16=1 readiness_u8=1");
            imported.EndBattle();
            var pureControllers = program.RootElement.GetProperty("catalog").EnumerateArray().Where(static flow => flow.GetProperty("id").GetString() != "field.source_tick" && flow.GetProperty("nodes").EnumerateObject().All(static node => node.Value.GetProperty("transitions").EnumerateArray().All(static edge => ((edge.TryGetProperty("automatic", out var automatic) && automatic.GetBoolean()) || (edge.TryGetProperty("action", out var action) && action.GetString() == "event.complete")) && (!edge.TryGetProperty("commands", out var commands) || commands.EnumerateArray().All(static command => command.GetProperty("type").GetString() == "wait")) && (!edge.TryGetProperty("effects", out var effects) || effects.EnumerateArray().All(static effect => !effect.TryGetProperty("scope", out _) && effect.GetProperty("op").GetString() is "set" or "copy" or "add" or "math" or "wave" && (!effect.TryGetProperty("path", out var path) || path.GetArrayLength() == 0 || path[0].GetString() != "presentation")))))).ToArray();
            var flowPrograms = new Wol.Engine.Flow.FlowProgram<XenoWorld, int>[pureControllers.Length];
            for (int slot = 0; slot < pureControllers.Length; slot++)
                try { flowPrograms[slot] = Wol.Engine.Flow.FlowProgram<XenoWorld, int>.Compile(pureControllers[slot], fieldBindings, waitSignal: slot, observerSlot: slot); }
                catch (Exception error) { throw new Exception("Cannot bind original controller " + pureControllers[slot].GetProperty("id").GetString(), error); }
            fieldBindings.Seal();
            var sceneEvents = new Wol.Engine.Flow.FlowRuntime<XenoWorld, int>(imported, flowPrograms, new FieldLogicPresentation(), fieldBindings.ClockObservers); fieldBindings.Field.Events = sceneEvents;
            sceneEvents.Drain();
            foreach (int originalActor in new[] { 15, 16, 17, 18, 63 }) if (!fieldBindings.Field.Entities[originalActor].Initialized) throw new Exception("An original model or empty initializer did not complete.");
            if (fieldBindings.Field.InitializedCount != 5) throw new Exception("Original initializers failed in the shared typed runtime or ran twice.");
            sceneEvents.Drain(); if (fieldBindings.Field.InitializedCount != 5) throw new Exception("Original initializers restarted without a request.");
            // Ready-state fixture for original idle controllers; this does not stand in for the unconverted render initializers.
            int idleSlot = Array.FindIndex(pureControllers, static controller => controller.GetProperty("id").GetString() == "field.1.actor.10.script.1");
            if (idleSlot >= 0)
            {
                fieldBindings.Field.FirstTick = true; fieldBindings.Field.InitializedCount = fieldBindings.Field.Entities.Length;
                sceneEvents.AdvanceTick();
                if (sceneEvents.Status(idleSlot) != Wol.Engine.Flow.FlowStatus.Delayed) throw new Exception("The original idle controller did not own its source delay.");
                for (int tick = 0; tick < 10; tick++) sceneEvents.AdvanceTick();
                if (sceneEvents.Status(idleSlot) != Wol.Engine.Flow.FlowStatus.Delayed) throw new Exception("The original eleven-tick wait ended early.");
                sceneEvents.AdvanceTick(); if (sceneEvents.Status(idleSlot) != Wol.Engine.Flow.FlowStatus.Complete) throw new Exception("The original eleven-tick wait required a synthetic completion action.");
                long sceneBytes = 0;
                for (int stage = 0; stage < 2; stage++)
                {
                    long sceneAllocated = GC.GetAllocatedBytesForCurrentThread();
                    for (int tick = 0; tick < 4096; tick++) sceneEvents.AdvanceTick();
                    sceneBytes = GC.GetAllocatedBytesForCurrentThread() - sceneAllocated;
                }
                if (sceneBytes != 0) throw new Exception("Original idle controllers allocate runtime state: " + sceneBytes);
                Console.WriteLine($"XENO_TYPED_OWNED_IDLE_PASS runtime_bytes={sceneBytes} original_wait_ticks=11 ready_fixture=1 indexed_clocks=1 no_completion_actions=1");
            }
            Console.WriteLine($"XENO_TYPED_OWNED_CONTROLLERS_PASS controllers={pureControllers.Length} original_initializers=5 presentation_excluded=1 shared_runtime=1");
            Console.WriteLine($"XENO_TYPED_OWNED_CAMPAIGN_PASS characters={imported.Roster.Active.Count + imported.Roster.Inactive.Count} active={imported.Roster.Active.Count} inventory_categories={imported.Inventory.Categories.Length} canonical_encounter=1");
        }
        BattleContracts.Run();
        ReactionContracts.Run();
        BattleClosingContracts.Run();
        BattleChainContracts.Run();
        EscortContracts.Run();
        EnemyDecisionContracts.RunState();
        var world = new XenoWorld(); var fei = new CharacterState(0) { Hp = 100, MaxHp = 100 };
        world.Roster.AddInactive(fei); world.Roster.AddInactive(new(2)); world.Roster.SetActive(new[] { 0 });foreach(var fielded in world.Roster.Active)fielded.Available=true;
        var battle = world.BeginBattle(); battle[3].SetEnemy(new(20) { Hp = 40, MaxHp = 100 });
        var executor = new CommandExecutor<XenoWorld, CombatCommand>(new XenogearsCombatRules());
        var apply = new CombatCommand(CombatOperation.ApplyDamage);
        battle.Damage[0] = new() { Type = 0, Amount = 3 };
        if (!executor.ExecuteImmediate(world, apply).Succeeded || fei.Hp != 97 || !ReferenceEquals(world.Roster.Active[0], battle[0].Character)) throw new Exception("Battle has a second character database.");
        for (int i = 0; i < 32; i++) executor.ExecuteImmediate(world, apply);
        fei.Hp = 1000000; fei.Status7c = 0;
        // Measured twice, the second pass decides (as the idle-controller check above): the first pass may be where the runtime
        // tiers up the CoreLib methods the path calls (call-counting threshold after its 100 ms delay, whose timing depends on
        // what ran before, e.g. --disc-battle-drawn), runtime work that is not the damage application's.
        long bytes = 0;
        for (int pass = 0; pass < 2; pass++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++) { fei.Hp = 100; fei.Status7c = 0; executor.ExecuteImmediate(world, apply); }
            bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            if (bytes != 0 && pass == 0) Console.WriteLine($"XENO_DAMAGE_ALLOCATION_FIRST_PASS bytes={bytes}");
        }
        if (bytes != 0) throw new Exception("Damage application allocates: " + bytes);
        var oldTarget = battle[3]; world.EndBattle(); var nextBattle = world.BeginBattle();
        var stale = new CombatCommand(CombatOperation.Physical, nextBattle[0], oldTarget, Power: 5);
        if (executor.ExecuteImmediate(world, stale).Succeeded) throw new Exception("An old encounter actor was accepted.");
        world.EndBattle();
        if (!ReferenceEquals(world.Roster.Get(0), fei)) throw new Exception("Encounter exit replaced the campaign record.");
        Console.WriteLine($"XENO_TYPED_STATE_PASS damage_bytes={bytes} canonical_roster=1 stale_encounter_rejected=1");

        foreach (string file in args)
        {
            if(file.StartsWith("--gear-equipment=",StringComparison.Ordinal)) { GearEquipmentContracts.Run(file[17..]);continue; }
            if(file.StartsWith("--dialogue-number-cases=",StringComparison.Ordinal) || file.StartsWith("--worldmap-control-cases=",StringComparison.Ordinal) || file.StartsWith("--worldmap-gears=",StringComparison.Ordinal) || file.StartsWith("--worldmap-playable-effects=",StringComparison.Ordinal) || file.StartsWith("--worldmap-cutscenes=",StringComparison.Ordinal) || file.StartsWith("--worldmap-surface=",StringComparison.Ordinal) || file.StartsWith("--worldmap-cutscene-setups=",StringComparison.Ordinal) || file.StartsWith("--worldmap-sea=",StringComparison.Ordinal) || file.StartsWith("--worldmap-sea-objects=",StringComparison.Ordinal) || file.StartsWith("--discs=",StringComparison.Ordinal) || file.StartsWith("--worldmap-export=",StringComparison.Ordinal) || file.StartsWith("--worldmap-image=",StringComparison.Ordinal) || file.StartsWith("--worldmap-disc=",StringComparison.Ordinal) || file.StartsWith("--newgame-out=",StringComparison.Ordinal) || file.StartsWith("--disc-menus=",StringComparison.Ordinal) || file.StartsWith("--shop-retail-cases=",StringComparison.Ordinal) || file.StartsWith("--card-cases=",StringComparison.Ordinal) || file.StartsWith("--record-save-cases=",StringComparison.Ordinal) || file.StartsWith("--battle-counter-cases=",StringComparison.Ordinal) || file.StartsWith("--turn-kind-cases=",StringComparison.Ordinal) || file.StartsWith("--gear-shop-retail-cases=",StringComparison.Ordinal) || file.StartsWith("--menu-draw-cases=",StringComparison.Ordinal) || file.StartsWith("--disc-image=",StringComparison.Ordinal) || file.StartsWith("--save-record=",StringComparison.Ordinal))continue;
            if(file.StartsWith("--gear-decoration-isolation=",StringComparison.Ordinal))continue;
            if(file.StartsWith("--disc-battle=",StringComparison.Ordinal) || file.StartsWith("--disc-battle-inputs=",StringComparison.Ordinal) || file.StartsWith("--disc-battle-fight=",StringComparison.Ordinal) || file.StartsWith("--disc-battle-player=",StringComparison.Ordinal) || file.StartsWith("--disc-battle-ether=",StringComparison.Ordinal) || file.StartsWith("--battle-world=",StringComparison.Ordinal) || file.StartsWith("--converted-inputs=",StringComparison.Ordinal) || file.StartsWith("--disc-battle-drawn=",StringComparison.Ordinal) || file.StartsWith("--battle-image=",StringComparison.Ordinal) || file.StartsWith("--ability-gear=",StringComparison.Ordinal))continue;
            if(file.StartsWith("--reaction-encounter=",StringComparison.Ordinal) || file.StartsWith("--reaction-ends-encounter=",StringComparison.Ordinal))continue;
            if(file.StartsWith("--main-menu-cases=",StringComparison.Ordinal) || file.StartsWith("--field-item-cases=",StringComparison.Ordinal) || file.StartsWith("--character-equipment-cases=",StringComparison.Ordinal) || file.StartsWith("--menu-equip-cases=",StringComparison.Ordinal) || file.StartsWith("--menu-ability-cases=",StringComparison.Ordinal) || file.StartsWith("--menu-gear-cases=",StringComparison.Ordinal) || file.StartsWith("--menu-panel-cases=",StringComparison.Ordinal) || file.StartsWith("--menu-file-cases=",StringComparison.Ordinal) || file.StartsWith("--debug-item-cases=",StringComparison.Ordinal))continue;
            if (file.StartsWith("--effect-program=",StringComparison.Ordinal) || file.StartsWith("--battling-result-cases=", StringComparison.Ordinal) || file.StartsWith("--battling-math-cases=", StringComparison.Ordinal) || file.StartsWith("--battling-fighter-cases=", StringComparison.Ordinal) || file.StartsWith("--battling-camera-cases=", StringComparison.Ordinal) || file.StartsWith("--turn-cases=", StringComparison.Ordinal) || file.StartsWith("--shop-cases=", StringComparison.Ordinal) || file.StartsWith("--angle-cases=", StringComparison.Ordinal) || file.StartsWith("--angle-step-cases=", StringComparison.Ordinal) || file.StartsWith("--item-menu-cases=", StringComparison.Ordinal) || file.StartsWith("--entry-cases=", StringComparison.Ordinal) || file.StartsWith("--damage-application-cases=", StringComparison.Ordinal) || file.StartsWith("--navigation-cases=", StringComparison.Ordinal) || file.StartsWith("--status-cases=", StringComparison.Ordinal) || file.StartsWith("--marker-cases=", StringComparison.Ordinal) || file.StartsWith("--item-cases=", StringComparison.Ordinal) || file.StartsWith("--menu-cases=", StringComparison.Ordinal) || file.StartsWith("--gear-combat-cases=", StringComparison.Ordinal) || file.StartsWith("--gear-simulation=", StringComparison.Ordinal) || file.StartsWith("--gear-hud-cases=", StringComparison.Ordinal) || file.StartsWith("--damage-cases=", StringComparison.Ordinal) || file.StartsWith("--escape-cases=", StringComparison.Ordinal) || file.StartsWith("--encounters=", StringComparison.Ordinal) || file.StartsWith("--enemy-cases=", StringComparison.Ordinal) || file.StartsWith("--field-program=", StringComparison.Ordinal) || file.StartsWith("--title-program=", StringComparison.Ordinal) || file.StartsWith("--gear-fuel-line-cases=", StringComparison.Ordinal) || file.StartsWith("--gear-special-option-cases=", StringComparison.Ordinal) || file.StartsWith("--party-window-cases=", StringComparison.Ordinal) || file.StartsWith("--gear-command-panel-cases=", StringComparison.Ordinal) || file.StartsWith("--battling-match-cases=", StringComparison.Ordinal) || file.StartsWith("--battling-table-cases=", StringComparison.Ordinal) || file.StartsWith("--battling-opponent-cases=", StringComparison.Ordinal)) continue;
            if (Path.GetFileName(file).StartsWith("readiness", StringComparison.Ordinal)) { ReadinessContracts.Run(file); continue; }
            if (Path.GetFileName(file).StartsWith("result", StringComparison.Ordinal)) { RewardContracts.Run(file); continue; }
            using var fixture = JsonDocument.Parse(File.ReadAllText(file)); int cases = 0, assertions = 0; long physicalBytes=0;
            foreach (var test in fixture.RootElement.GetProperty("cases").EnumerateArray())
            {
                var input = test.GetProperty("world"); var sourceBattle = input.GetProperty("battle");
                var state = new XenoWorld { RandomSeed = input.GetProperty("random_seed").GetUInt32() };
                var encounter = state.BeginBattle();
                foreach (var entry in input.GetProperty("battle_slots").EnumerateObject())
                {
                    int slot = int.Parse(entry.Name); if (slot >= BattleState.SlotCount) continue;
                    var actor = new CharacterState(slot); var source = entry.Value;
                    // This is a test-fixture import boundary. Reflection never participates in game execution.
                    foreach (var field in source.EnumerateObject())
                    {
                        string name = string.Concat(field.Name.Split('_').Select(static word => char.ToUpperInvariant(word[0]) + word[1..]));
                        if (field.Name=="status_timers") { foreach (var timer in field.Value.EnumerateObject()) actor.StatusTimers[int.Parse(timer.Name)]=timer.Value.GetInt32(); continue; }
                        if (typeof(CharacterState).GetField(name) is { } target)
                            target.SetValue(actor, target.FieldType == typeof(long) ? (object)field.Value.GetInt64() : target.FieldType == typeof(uint) ? (object)field.Value.GetUInt32() : target.FieldType == typeof(bool) ? (object)field.Value.GetBoolean() : field.Value.GetInt32());
                        else if (typeof(CharacterState).GetProperty(name) is { CanWrite: true } property && property.PropertyType == typeof(int))
                            property.SetValue(actor, field.Value.GetInt32());
                    }
                    foreach(var gearField in source.EnumerateObject())
                    {
                        if(!gearField.Name.StartsWith("gear_",StringComparison.Ordinal))continue;
                        if(gearField.Name.StartsWith("gear_accessory_",StringComparison.Ordinal) && int.TryParse(gearField.Name[15..],out int gearAccessory)){actor.Gear.Accessories[gearAccessory]=gearField.Value.GetInt32();continue;}
                        if(gearField.Name.StartsWith("gear_status_duration_",StringComparison.Ordinal)){actor.Gear.StatusDurations[int.Parse(gearField.Name[21..])]=gearField.Value.GetInt32();continue;}
                        string gearName=string.Concat(gearField.Name[5..].Split('_').Select(static word=>char.ToUpperInvariant(word[0])+word[1..]));
                        if(typeof(GearState).GetField(gearName) is { FieldType: var type } gearMember && type==typeof(int)) gearMember.SetValue(actor.Gear,gearField.Value.GetInt32());
                        else if(typeof(GearState).GetProperty(gearName) is {CanWrite:true,PropertyType:var propertyType} gearProperty && propertyType==typeof(int))gearProperty.SetValue(actor.Gear,gearField.Value.GetInt32());
                    }
                    actor.Gear.Hp = source.GetProperty("gear_hp").GetInt64(); actor.Gear.MaxHp = source.GetProperty("gear_max_hp").GetInt64();
                    actor.Gear.Status7c = source.GetProperty("gear_status7c").GetInt32(); actor.Gear.Fuel = source.GetProperty("fuel").GetInt64(); actor.Gear.MaxFuel = source.GetProperty("max_fuel").GetInt64();
                    if (slot < 3) state.Roster.AddInactive(actor); else if (source.GetProperty("filled").GetBoolean()) encounter[slot].SetEnemy(actor);
                    encounter[slot].Hidden = source.GetProperty("hidden").GetBoolean();
                    if (source.TryGetProperty("gear_defence_loss", out var defenceLoss)) encounter[slot].GearDefenceLoss = defenceLoss.GetInt32();
                    encounter[slot].Row = source.GetProperty("row").GetInt32(); encounter[slot].Member = source.GetProperty("member").GetInt32();
                    var packet = sourceBattle.GetProperty("damage").GetProperty(entry.Name);
                    encounter.Damage[slot] = new() { Type = packet.GetProperty("type").GetInt32(), Amount = packet.GetProperty("amount").GetInt64() };
                }
                state.Roster.SetActive(new[] { 0, 1, 2 });foreach(var fielded in state.Roster.Active)fielded.Available=true;
                for (int slot = 0; slot < 3; slot++) encounter[slot].BindParty(slot);
                foreach (var row in input.GetProperty("battle_formations").EnumerateObject())
                    encounter.Formations[int.Parse(row.Name)] = new() { Count = row.Value.GetProperty("count").GetInt32(), MemberMask = row.Value.GetProperty("member_mask").GetInt32() };
                encounter.HealBaseStats = sourceBattle.GetProperty("heal_base_stats").GetBoolean();
                int attacker = sourceBattle.GetProperty("attack_actor").GetInt32(), targetSlot = sourceBattle.GetProperty("attack_target").GetInt32(), attackId = sourceBattle.GetProperty("attack_id").GetInt32();
                var catalog = fixture.RootElement.GetProperty("catalogs").GetProperty(test.GetProperty("catalog_id").GetString()!);
                bool physical = false, post = false;
                foreach (var flow in catalog.EnumerateArray())
                {
                    var id = flow.GetProperty("id").GetString();
                    string identity = $"battle.rules.physical.{attacker}.{targetSlot}.{attackId}";
                    int character = input.GetProperty("battle_slots").GetProperty(attacker.ToString()).TryGetProperty("character", out var characterId) ? characterId.GetInt32() : attacker;
                    if (id != identity && id != identity + ".character." + character) continue;
                    if (encounter[attacker].Character.CommandLoadout is 4 or 7) break;
                    var parameters = flow.GetProperty("parameters");
                    var command = new CombatCommand(parameters.TryGetProperty("operation",out var operation)?Enum.Parse<CombatOperation>(operation.GetString()!):CombatOperation.Physical, encounter[attacker], encounter[targetSlot], Accuracy:parameters.TryGetProperty("accuracy",out var accuracy)?accuracy.GetInt32():0, AccuracyMode:parameters.TryGetProperty("accuracy_mode",out var accuracyMode)?accuracyMode.GetInt32():0,StatSelector:parameters.TryGetProperty("stat_selector",out var statSelector)?statSelector.GetInt32():0, Power: parameters.GetProperty("power").GetInt32(), HitModifier: parameters.GetProperty("hit_modifier").GetInt32(), Party: parameters.GetProperty("party").GetBoolean(),AttackFlags:parameters.TryGetProperty("attack_flags",out var flags)?flags.GetInt32():0,PowerComponents:parameters.TryGetProperty("power_components",out var components)?components.GetInt32():0,PowerMode:parameters.TryGetProperty("power_mode",out var powerMode)?powerMode.GetInt32():0,DefenceMode:parameters.TryGetProperty("defence_mode",out var defenceMode)?defenceMode.GetInt32():0,Element:parameters.TryGetProperty("element",out var element)?element.GetInt32():0,Group:parameters.TryGetProperty("group",out var statusGroup)?statusGroup.GetInt32():0,Mask:parameters.TryGetProperty("resist_mask",out var resistMask)?resistMask.GetInt32():parameters.TryGetProperty("mask",out var statusMask)?statusMask.GetInt32():0);
                    long beforePhysical=GC.GetAllocatedBytesForCurrentThread();
                    var result = executor.ExecuteImmediate(state, command);physicalBytes+=GC.GetAllocatedBytesForCurrentThread()-beforePhysical; if (!result.Succeeded) throw new Exception(result.Error);
                    physical = true; break;
                }
                if (physical)
                {
                    foreach (var flow in catalog.EnumerateArray())
                    {
                        if (flow.GetProperty("id").GetString() != $"battle.rules.post.{attacker}.{targetSlot}.{attackId}") continue;
                        var parameters = flow.GetProperty("parameters");
                        var command = new CombatCommand(CombatOperation.PostAttack, encounter[attacker], encounter[targetSlot], Party: parameters.GetProperty("party").GetBoolean(), Distinct: parameters.GetProperty("distinct").GetBoolean(), AttackFlags: parameters.TryGetProperty("attack_flags", out var postFlags) ? postFlags.GetInt32() & 0x800 : 0, Group: parameters.TryGetProperty("group", out var postGroup) ? postGroup.GetInt32() : 0, Mask: parameters.TryGetProperty("mask", out var postMask) ? postMask.GetInt32() : 0);
                        var result = executor.ExecuteImmediate(state, command); if (!result.Succeeded) throw new Exception(result.Error);
                        post = true; break;
                    }
                    if (!executor.ExecuteImmediate(state, apply).Succeeded) throw new Exception("Damage application failed.");
                }
                foreach (var expected in test.GetProperty("expected").EnumerateArray())
                {
                    var path = expected.GetProperty("path"); string section = path[0].GetString()!; long actual;
                    if (section == "random_seed") actual = state.RandomSeed;
                    else if (section == "battle_slots")
                    {
                        var participant = encounter[int.Parse(path[1].GetString()!)];
                        if (path[2].GetString() == "gear_defence_loss") actual = participant.GearDefenceLoss;
                        else if (!participant.Filled) actual = input.GetProperty("battle_slots").GetProperty(path[1].GetString()!).GetProperty(path[2].GetString()!).GetInt64();
                        else
                        {
                            var actor = participant.Character;
                            actual = path[2].GetString() switch { "max_hp"=>actor.MaxHp,"gear_max_hp"=>actor.Gear.MaxHp,"gear_hp"=>actor.Gear.Hp, "hp" => actor.Hp, "status7c" => actor.Status7c, "status80" => actor.Status80,"status84"=>actor.Status84,"status88"=>actor.Status88,"status8c"=>actor.Status8c, "commands_enabled" => actor.CommandsEnabled, "kill_tracker" => actor.KillTracker,"gear_status7c"=>actor.Gear.Status7c,"gear_status80"=>actor.Gear.Status80,"gear_status82"=>actor.Gear.Status82,"gear_status84"=>actor.Gear.Status84,"gear_status86"=>actor.Gear.Status86,"stop_ticks"=>actor.StopTicks,"fuel"=>actor.Gear.Fuel,"status_timers"=>actor.StatusTimers[int.Parse(path[3].GetString()!)], _ => throw new Exception("Unhandled arithmetic assertion.") };
                        }
                    }
                    else if (section == "battle" && path[1].GetString() == "damage")
                    {
                        var packet = encounter.Damage[int.Parse(path[2].GetString()!)]; actual = path[3].GetString() == "type" ? packet.Type : packet.Amount;
                    }
                    else if(section=="battle" && path[1].GetString()=="recovery_mask")actual=encounter.RecoveryMask;
                    else continue; // Event lifecycle is verified by the shared scheduler contracts.
                    long value = expected.GetProperty("value").GetInt64();
                    if (actual != value) throw new Exception($"{test.GetProperty("name").GetString()} {path}: expected {value}, actual {actual}, physical={physical}, post={post}.");
                    assertions++;
                }
                cases++;
            }
            if(physicalBytes!=0)throw new Exception("Physical command allocated "+physicalBytes+" bytes.");
            Console.WriteLine($"XENO_TYPED_PHYSICAL_PASS cases={cases} assertions={assertions} runtime_bytes={physicalBytes} fixture={Path.GetFileName(file)}");
        }
    }
}

internal sealed class FieldLogicPresentation : Wol.Engine.Flow.IFlowPresentation<int>
{
    public void Present(in Wol.Engine.Flow.PresentationReceipt receipt, in int command) => throw new Exception("A pure original script unexpectedly presented a command.");
    public void Cancel(in Wol.Engine.Flow.PresentationReceipt receipt) => throw new Exception("A pure original script unexpectedly retained a presentation receipt.");
}
