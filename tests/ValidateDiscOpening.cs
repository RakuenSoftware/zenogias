// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Xeno.Field;

namespace Xeno.Tests;

/// <summary>
/// New Game on the disc path: the title as installed, then the fields loaded from the copied disc
/// and run by the field interpreter at 30 Hz, driven like a player with real input (Godot input actions that the title
/// loop reads into the pad word): confirm is tapped while a dialogue window is up, and the held directions of
/// <c>--walk</c> are pressed while none is. Prints the windows, field changes, a summary of where every actor's script
/// waits when nothing changes for a while, and the first stop (an opcode not yet implemented names itself).
/// Args: --disc-root=PATH --ticks=N [--capture=PATH (a .png per window, field and stop: PATH-NN.png)]
/// [--walk=DIR:TICKS,... (DIR up/down/left/right/none; the schedule runs while no window is up, the last entry repeats)]
/// [--play (no --walk: hold up/right/down/left in turn, three seconds each, repeating)]. A battle the field starts (an
/// encounter, 71 / fe 84) is reported and ends the run. Presses go through Input.ParseInputEvent (events and held state).
/// </summary>
public partial class ValidateDiscOpening : Node
{
    private static readonly Dictionary<string, string> Directions = new() { ["up"] = "ui_up", ["down"] = "ui_down", ["left"] = "ui_left", ["right"] = "ui_right" };
    private string _capture = ""; private int _captures;

    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int code = 1;
        try
        {
            // --route=FIELD:X:Z[:t],...: goal-directed walking as a player steers. In each field the player first learns which
            // way each direction button walks (12 ticks each), then holds the button (or pair) whose walk points most toward
            // the next point of that field; ":t" taps circle on arrival (talk / examine). A field change moves on to the next
            // point named for the new field.
            var route = new List<(int Field, int X, int Z, bool Talk)>(); var worldPaths = new Dictionary<int, (int Field, int Entry, int X, int Z)>(); var worldLandings = new HashSet<int>(); var worldObjects = new HashSet<int>(); int landPresses = 0; List<(int X, int Z)>? pathPoints = null; int pathStep = -1, pathAt = 0; var routePads = new Dictionary<int, (string? Action, int Ticks, int? Heading)>(); var routeKeys = new Dictionary<int, List<string>>(); var keysPressed = new HashSet<int>(); var padUntil = new Dictionary<int, (int Actor, char Axis, bool Less, int Value)>(); var padNear = new Dictionary<int, (int Actor, int X, int Z, int Tolerance)>(); var padOn = new Dictionary<int, (int Actor, int X, int Z)>(); int padPoint = -1, padLeft = 0; var grinds = new Dictionary<int, (int Level, int Wins, int Heading, int Swing, int MaxTicks, (int X, int Z)? Point)>(); int grindPoint = -1, grindStart = 0, grindVictoriesAt = 0, victories = 0, grindHeading = 0, grindLeft = 0, grindPhase = 0; Fixed3 grindHome = default, grindFrom = default; (bool Foot, bool Gear) grindEscape = default; int routeIndexStart = 0, grindMinMedicine = 0; var resumeOnly = new HashSet<int>(); var againAnchors = new HashSet<int>(); var againCounts = new Dictionary<int, int>(); int dumpField = -1, traceFrom = -1, traceActor = 10, traceEvery = 30, traceField = -1, actorsEvery = 600; int routeIndex = 0, learnField = -1, learnTick = 0, arrivedTicks = 0, facing = 0; var contacts = new HashSet<int>(); var walkAwayTalks = new HashSet<int>(); var jumps = new HashSet<int>(); var hops = new Dictionary<int, int>(); var pointTolerances = new Dictionary<int, int>(); var hopHolds = new Dictionary<int, int>(); var hopPressFrames = new Dictionary<int, int>(); bool jumpHeld = false, jumpWant = false;
            var learned = new Dictionary<string, (double X, double Z)>(); Fixed3 learnFrom = default; double bestDistance = double.MaxValue; int nearPoint = -1; int stuck = 0, bestPath = int.MaxValue; int etherRetry = 0, etherTries = 0; bool autoEquipped = false, merchantsDumped = false, progressScanned = false; var yielder = new RouteFieldYield(); var unstick = new RouteFieldUnstick(); Fixed3 stillAt = default; int stillTicks = 0, unstickPoint = -1, unstickTries = 0; double yieldUnstickBest = double.MaxValue;
            string[] buttons = ["ui_up", "ui_right", "ui_down", "ui_left"];
            int ticks = 1800; var walk = new List<(string? Action, int Ticks)>(); string[] skips = []; bool battles = false, inBattle = false, cautiousBattles = false; int battleStart = 0;
            // Campaign saves the run earns (--save-dir=DIR, never the player's user://saves): a route step FIELD:save writes the
            // next memory-card slot there once the player has control in that field. --continue=N starts from slot N instead of
            // New Game, chosen on the title's load screen (Continue, the slot list) as a player loads it, and the route resumes
            // after its N-th save step.
            // --resume-save=N separates the chronological save mark from the physical Continue slot after an overwrite.
            // --save-slot=N chooses that existing slot on the real File / Save screen; without it, use the first free slot.
            string saveDir = "", inputFile = "", manualUiInputFile = ""; int continueSlot = 0, resumeSave = 0, saveSlot = 0, saves = 0;
            // --end-after-route: the run ends 300 frames after its last route step (a final capture of where it stands).
            bool endAfterRoute = false; int routeDoneTick = -1;
            int untilDiscChange = 0; bool discBoundaryReached = false;
            // --frames=N [--frames-from=T] [--frames-to=T]: a capture every N ticks of the run (PATH-NN-tTICK.png), in fields,
            // battles and on the map alike, to set beside footage at matching moments.
            int frameEvery = 0, framesFrom = 0, framesTo = int.MaxValue;
            // --read=N: the player reads: while a dialogue window is up, confirm is pressed only once its text has stood still
            // for N frames (every page is shown, logged and captured, as a player reading the footage's pages does).
            int readTicks = 0;
            // Optional zero-based answers, in the order dialogue choices appear. The driver reads the cursor and presses
            // down to the requested row; it never writes the window's answer or any campaign state.
            var answers = new Queue<int>();
            // --party=SPEC[,SPEC...]: one plan per party-organisation screen (fe 56 / fe cf), in order. SPEC is "keep" (leave
            // with the shown party, the default once the list is used up) or the wanted members' character ids joined by '+'
            // (0 Fei, 1 Elly, 2 Citan, 3 Bart, 4 Billy, 5 Rico, ...); the screen only exchanges a shown member with one of the
            // first six reserve rows, so a plan names as many members as the screen shows.
            var partyPlans = new Queue<int[]?>();
            var analysisMenus = new Queue<(int Request, int Parameter)>(); int analysisMenuTick = 0;
            var analysisRecruits = new List<int>(); int[]? analysisParty = null; bool analysisMounted = false, analysisNoEncounters = false;
            var analysisGearAccessories = new List<(int Pilot, int Slot, int Item)>(); var analysisGearBank = new List<(int Item, int Count)>(); var analysisGearParts = new List<(int Pilot, char Kind, int Item)>(); string? analysisWorldOut = null; uint? analysisSeed = null; var analysisItems = new List<(int Item, int Count)>(); var analysisEquip = new List<(int Character, int Row, int Item)>();
            var analysisSets = new List<(int Variable, int Value)>(); var analysisLevels = new Dictionary<int, int>(); (int Field, int Formation)? analysisLevelBattle = null; (int Field, int Entry)? analysisField = null; (int X, int Z, int Y)? analysisYggdrasil = null;
            var answerReadPause = new RouteDialogueReadPause();
            bool run = false, dash = false; // Default normal Cross preference; FIELD:run / FIELD:walk override it from that route point.
            var gearAccessoryPurchases = new List<(int Item, int Target)>(); var gearEquipPlan = new List<(int Pilot, int Slot, int Item)>();
            var medicine = new List<(int Item, int Target)>(); int enginePilot = -1, engineTarget = 0, armorPilot = -1, armorTarget = 0, framePilot = -1, frameTarget = 0, sellItem = 0, sellKeep = 0;
            var equipmentPlan = new List<(int Character, int Row, int Item)>();
            bool heals = true, navigate = false; string materialDump = ""; var dumpedFields = new HashSet<int>(); bool modelSurfaces = false; int modelSurfacesEvery = 0; var surfacedFields = new HashSet<int>(); int healRetry = 0, saveTries = 0, confirmTicks = 4, navTick = 0; (double X, double Z)? navAim = null; (int, int) navGoal = (0, 0); RouteFieldTrigger.Goal? navQuadGoal = null; int navQuadStep = -1, navTalkStep = -1;
            foreach (string arg in OS.GetCmdlineUserArgs())
            {
                if (arg.StartsWith("--ticks=", StringComparison.Ordinal)) ticks = int.Parse(arg[8..]);
                else if (arg.StartsWith("--capture=", StringComparison.Ordinal)) _capture = arg[10..];
                else if (arg.StartsWith("--skip=", StringComparison.Ordinal)) skips = arg[7..].Split(',');
                else if (arg == "--battles") battles = true;
                else if (arg == "--cautious-battles") cautiousBattles = true;
                else if (arg == "--end-after-route") endAfterRoute = true;
                else if (arg.StartsWith("--until-disc-change=", StringComparison.Ordinal)) untilDiscChange = int.Parse(arg[20..]);
                else if (arg.StartsWith("--read=", StringComparison.Ordinal)) readTicks = int.Parse(arg[7..]);
                else if (arg.StartsWith("--choices=", StringComparison.Ordinal))
                    foreach (string answer in arg[10..].Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (!int.TryParse(answer, out int row) || row < 0) throw new ArgumentException("Bad --choices answer: " + answer);
                        answers.Enqueue(row);
                    }
                // Analysis only (never a route result): --analysis-set=VAR:VALUE[,...] (VAR a hex byte offset, VALUE decimal)
                // writes campaign variables once after the start, and --analysis-field=FIELD:ENTRY then enters that field, to
                // exercise a later route leg's driver steps from an earlier save.
                else if (arg.StartsWith("--analysis-set=", StringComparison.Ordinal))
                    foreach (string pair in arg[15..].Split(',', StringSplitOptions.RemoveEmptyEntries)) { var kv = pair.Split(':'); analysisSets.Add((Convert.ToInt32(kv[0], 16), int.Parse(kv[1]))); }
                // --analysis-menu=REQUEST:PARAMETER[,...] raises those field menu requests (1 = party organisation) one after
                // another once the field has control, as ValidateDiscTitle --menus does, so their route menu players run.
                else if (arg.StartsWith("--analysis-menu=", StringComparison.Ordinal))
                    foreach (string pair in arg[16..].Split(',', StringSplitOptions.RemoveEmptyEntries)) { var kv = pair.Split(':'); analysisMenus.Enqueue((int.Parse(kv[0]), kv.Length > 1 ? int.Parse(kv[1]) : 0)); }
                // --analysis-recruit=ID[,...]: marks roster characters recruited (Available) so a raised party screen lists them.
                // --analysis-party=ID[+ID..]: before the field change every active member leaves and these join in order (as
                // fe 19 / fe 18 do), so the started field seats the story's party (a locked leader the party screen keeps).
                // --analysis-mounted: before the field change the active members sit in their Gears (the rider state a Gear field's
                // SEAT-IN-GEAR leaves for the fields after it), for starts inside a Gear dungeon.
                else if (arg == "--analysis-mounted") analysisMounted = true;
                // --analysis-no-encounters: the field's encounter weights read zero every tick (FieldEncounters.Weights, as a
                // field whose encounter section has none), so a due timer chooses no formation; scripted battles still start.
                // Rehearsal only.
                else if (arg == "--analysis-no-encounters") analysisNoEncounters = true;
                // --analysis-level=ID:LEVEL[,...] with --analysis-level-battle=FIELD.FORMATION (analysis only): before the field
                // change each listed character is raised to LEVEL through the original Result stages (AnalysisLevels.Train:
                // threshold experience, ApplyLevels' retail rolls, level-gated unlocks) on one encounter of that formation, then rested (HP/EP full).
                else if (arg.StartsWith("--analysis-level=", StringComparison.Ordinal))
                    foreach (string pair in arg[17..].Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var kv = pair.Split(':');
                        if (kv.Length != 2 || !int.TryParse(kv[0], out int who) || !int.TryParse(kv[1], out int toLevel) || who is < 0 or > 10 || toLevel is < 2 or > 99)
                            throw new ArgumentException("--analysis-level=ID:LEVEL[,...] requires character0..10 and level2..99.");
                        analysisLevels[who] = toLevel;
                    }
                else if (arg.StartsWith("--analysis-level-battle=", StringComparison.Ordinal)) { var fb = arg[24..].Split('.'); analysisLevelBattle = (int.Parse(fb[0]), int.Parse(fb[1])); }
                else if (arg.StartsWith("--analysis-party=", StringComparison.Ordinal)) analysisParty = Array.ConvertAll(arg[17..].Split('+'), int.Parse);
                else if (arg.StartsWith("--analysis-recruit=", StringComparison.Ordinal)) foreach (string id in arg[19..].Split(',', StringSplitOptions.RemoveEmptyEntries)) analysisRecruits.Add(int.Parse(id));
                // --analysis-gear-accessory=PILOT:SLOT:ITEM[,...]: puts Gear accessory ITEM in the pilot's Gear accessory slot 0..2
                // and recalculates the Gear as the Gear Equip screen's confirm does (801e3ecc: its accessory routine also adds the
                // Ether amplifier byte, 801e44d8, which the shop's recalculation never adds), e.g. a Frame HP part for Fix Frame HP.
                else if (arg.StartsWith("--analysis-gear-accessory=", StringComparison.Ordinal))
                    foreach (string entry in arg[26..].Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var kv = entry.Split(':');
                        if (kv.Length != 3 || !int.TryParse(kv[0], out int pilot) || !int.TryParse(kv[1], out int accessorySlot) || !int.TryParse(kv[2], out int accessory) || pilot is < 0 or > 10 || accessorySlot is < 0 or > 2 || accessory is < 0 or > 149)
                            throw new ArgumentException("--analysis-gear-accessory=PILOT:SLOT:ITEM requires pilot0..10, slot0..2 and accessory0..149.");
                        analysisGearAccessories.Add((pilot, accessorySlot, accessory));
                    }
                // --analysis-gear-part=PILOT:KIND:ITEM[,...] (analysis only): fits Gear part ITEM of KIND e (engine), a (armour) or f
                // (frame) to the pilot's Gear and recalculates it (as a merchant's Tune-up does), to rehearse a fight with parts a
                // player could have bought by then; the route itself buys them (--gear-engine / --gear-armor / --gear-frame).
                else if (arg.StartsWith("--analysis-gear-part=", StringComparison.Ordinal))
                    foreach (string entry in arg[21..].Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var kv = entry.Split(':');
                        if (kv.Length != 3 || !int.TryParse(kv[0], out int pilot) || kv[1] is not ("e" or "a" or "f") || !int.TryParse(kv[2], out int part) || pilot is < 0 or > 10 || part is < 1 or > 179 || kv[1] != "f" && part > 149)
                            throw new ArgumentException("--analysis-gear-part=PILOT:KIND:ITEM requires pilot0..10, kind e/a/f and a part 1..149 (frame 1..179).");
                        analysisGearParts.Add((pilot, kv[1][0], part));
                    }
                // --analysis-world-out=PATH (analysis only): once the analysis state is applied, the campaign is written as a
                // world save (XenoWorld.WriteSave), the --world=PATH input of validate_disc_battle, so a rehearsal party can fight
                // one formation standalone.
                else if (arg.StartsWith("--analysis-world-out=", StringComparison.Ordinal)) analysisWorldOut = arg[21..];
                // --analysis-item=ITEM:COUNT[,...] (analysis only): consumables (item bag, category 0) added as a planned purchase would.
                else if (arg.StartsWith("--analysis-item=", StringComparison.Ordinal))
                    foreach (string entry in arg[16..].Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var kv = entry.Split(':');
                        if (kv.Length != 2 || !int.TryParse(kv[0], out int bagItem) || !int.TryParse(kv[1], out int bagCount) || bagItem is < 1 or > 47 || bagCount is < 1 or > 99)
                            throw new ArgumentException("--analysis-item=ITEM:COUNT requires item1..47 and count1..99.");
                        analysisItems.Add((bagItem, bagCount));
                    }
                // --analysis-seed=HEX (analysis only): the campaign's one random generator (XenoWorld.RandomSeed, 8003fa38) is set
                // to HEX with the other analysis state, so one rehearsal can be repeated over several seeds.
                else if (arg.StartsWith("--analysis-seed=", StringComparison.Ordinal)) analysisSeed = Convert.ToUInt32(arg[16..], 16);
                // --analysis-gear-bank=ITEM:COUNT[,...]: puts Gear accessories in the Gear parts bank (bank 4), as a purchase would.
                else if (arg.StartsWith("--analysis-gear-bank=", StringComparison.Ordinal))
                    foreach (string entry in arg[21..].Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var kv = entry.Split(':');
                        if (kv.Length != 2 || !int.TryParse(kv[0], out int bankItem) || !int.TryParse(kv[1], out int bankCount) || bankItem is < 1 or > 149 || bankCount is < 1 or > 99)
                            throw new ArgumentException("--analysis-gear-bank=ITEM:COUNT requires accessory1..149 and count1..99.");
                        analysisGearBank.Add((bankItem, bankCount));
                    }
                // --analysis-equip=CHARACTER:ROW:ITEM[,...] (analysis only): the character wears ITEM in Equip row ROW (0 weapon
                // 1..99, 1..3 accessory 1..199) and its record is recalculated (801e36d4, as the Equip screen's confirm does),
                // for rehearsing a battle with the gear a route would buy earlier.
                else if (arg.StartsWith("--analysis-equip=", StringComparison.Ordinal))
                    foreach (string entry in arg[17..].Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var kv = entry.Split(':');
                        if (kv.Length != 3 || !int.TryParse(kv[0], out int wearer) || !int.TryParse(kv[1], out int equipRow) || !int.TryParse(kv[2], out int equipItem) ||
                            wearer is < 0 or > 10 || equipRow is < 0 or > 3 || equipItem is < 1 or > 199 || equipRow == 0 && equipItem >= 100)
                            throw new ArgumentException("--analysis-equip=CHARACTER:ROW:ITEM requires character0..10, row0..3, and weapon1..99 or accessory1..199.");
                        analysisEquip.Add((wearer, equipRow, equipItem));
                    }
                // --analysis-yggdrasil=X:Z[:Y] (analysis only): the campaign's saved Yggdrasil place (+0x182c..+0x1830, map units), where
                // the next "launch" arrival (op 56 position 0x0fff) starts the vessel, as a rehearsal of a leg whose start an
                // earlier leg leaves.
                else if (arg.StartsWith("--analysis-yggdrasil=", StringComparison.Ordinal)) { var p = arg[21..].Split(':'); analysisYggdrasil = (int.Parse(p[0]), int.Parse(p[1]), p.Length > 2 ? int.Parse(p[2]) : 0); }
                else if (arg.StartsWith("--analysis-field=", StringComparison.Ordinal)) { var fe = arg[17..].Split(':'); analysisField = (int.Parse(fe[0]), fe.Length > 1 ? int.Parse(fe[1]) : 0); }
                else if (arg.StartsWith("--party=", StringComparison.Ordinal))
                    foreach (string plan in arg[8..].Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (plan == "keep") { partyPlans.Enqueue(null); continue; }
                        var members = Array.ConvertAll(plan.Split('+'), id => int.TryParse(id, out int member) && member is >= 0 and < PartyOrganizationState.Characters ? member : throw new ArgumentException("Bad --party member: " + plan));
                        if (members.Length is < 1 or > PartyOrganizationState.PartySlots || members.Distinct().Count() != members.Length) throw new ArgumentException("A --party plan names 1..3 distinct members: " + plan);
                        partyPlans.Enqueue(members);
                    }
                else if (arg.StartsWith("--frames=", StringComparison.Ordinal)) frameEvery = int.Parse(arg[9..]);
                else if (arg.StartsWith("--frames-from=", StringComparison.Ordinal)) framesFrom = int.Parse(arg[14..]);
                else if (arg.StartsWith("--frames-to=", StringComparison.Ordinal)) framesTo = int.Parse(arg[12..]);
                else if (arg == "--no-menu-heal") heals = false;
                // --navigate: route points are walked to over the walkmesh (NavigateAim) instead of straight at them; the
                // routes written for straight walking (fields 1..21) keep it off.
                else if (arg == "--navigate") navigate = true;
                else if (arg == "--model-surfaces") modelSurfaces = true;
                else if (arg.StartsWith("--model-surfaces-every=", StringComparison.Ordinal)) { modelSurfaces = true; modelSurfacesEvery = int.Parse(arg["--model-surfaces-every=".Length..]); }   // the model-surface dump again every N ticks (32-unit cells)
                // --dump-materials=DIR: the live walkmesh material words of each field once the player first has control
                // there (DIR/fFIELD-materials.txt), for the route planning tools (scripts rewrite them with 80).
                else if (arg.StartsWith("--dump-materials=", StringComparison.Ordinal)) materialDump = arg[17..];
                else if (arg == "--no-navigate") navigate = false;
                else if (arg == "--run") run = true;
                else if (arg.StartsWith("--sell-surplus=", StringComparison.Ordinal))
                {
                    var plan = arg[15..].Split(':');
                    if (plan.Length != 2 || !int.TryParse(plan[0], out sellItem) || !int.TryParse(plan[1], out sellKeep) || sellItem is < 1 or > 255 || sellKeep is < 0 or > 99)
                        throw new ArgumentException("--sell-surplus=ITEM:KEEP_STOCK requires bag item1..255 and stock0..99.");
                }
                else if(arg.StartsWith("--gear-frame=",StringComparison.Ordinal))
                {
                    var plan=arg[13..].Split(':');
                    if(plan.Length!=2 || !int.TryParse(plan[0],out framePilot) || !int.TryParse(plan[1],out frameTarget) || framePilot is <0 or >10 || frameTarget is <1 or >179)
                        throw new ArgumentException("--gear-frame=PILOT:FRAME requires pilot0..10 and frame1..179.");
                }
                else if(arg.StartsWith("--gear-armor=",StringComparison.Ordinal))
                {
                    var plan=arg[13..].Split(':');
                    if(plan.Length!=2 || !int.TryParse(plan[0],out armorPilot) || !int.TryParse(plan[1],out armorTarget) || armorPilot is <0 or >10 || armorTarget is <1 or >149)
                        throw new ArgumentException("--gear-armor=PILOT:ARMOR requires pilot0..10 and armor1..149.");
                }
                else if (arg.StartsWith("--foot-equip=", StringComparison.Ordinal))
                {
                    var plan = arg[13..].Split(':');
                    if (plan.Length != 3 || !int.TryParse(plan[0], out int character) || !int.TryParse(plan[1], out int row) || !int.TryParse(plan[2], out int item) ||
                        character is < 0 or > 10 || row is < 0 or > 3 || item is < 1 or > 199 || row == 0 && item >= 100)
                        throw new ArgumentException("--foot-equip=CHARACTER:ROW:ITEM requires character0..10, row0..3, and a listed weapon1..99 or accessory1..199.");
                    equipmentPlan.Add((character, row, item));
                }
                else if(arg.StartsWith("--gear-engine=",StringComparison.Ordinal))
                {
                    var plan=arg[14..].Split(':');
                    if(plan.Length!=2 || !int.TryParse(plan[0],out enginePilot) || !int.TryParse(plan[1],out engineTarget) || enginePilot is <0 or >10 || engineTarget is <1 or >149)
                        throw new ArgumentException("--gear-engine=PILOT:ENGINE requires pilot0..10 and engine1..149.");
                }
                // --buy-gear-accessory=ITEM:TARGET_STOCK[,...]: Gear accessories (bank 4, e.g. Frame HP10..90 = 90..94) a player buys
                // on a Gear merchant's Buy / Parts list up to a stock target, at the merchant that lists them.
                else if (arg.StartsWith("--buy-gear-accessory=", StringComparison.Ordinal))
                    foreach (string entry in arg[21..].Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var plan = entry.Split(':');
                        if (plan.Length != 2 || !int.TryParse(plan[0], out int partItem) || !int.TryParse(plan[1], out int partTarget) || partItem is < 1 or > 149 || partTarget is < 1 or > 99 || gearAccessoryPurchases.Exists(p => p.Item == partItem))
                            throw new ArgumentException("--buy-gear-accessory=ITEM:TARGET_STOCK[,...] requires distinct accessories 1..149 and stock 1..99.");
                        gearAccessoryPurchases.Add((partItem, partTarget));
                    }
                // --gear-equip=PILOT:SLOT:ITEM[,...]: once the bank holds ITEM, the main menu's Gear / Equip fits it to the pilot's Gear
                // accessory row SLOT (0..2), pad-driven at the next field control.
                else if (arg.StartsWith("--gear-equip=", StringComparison.Ordinal))
                    foreach (string entry in arg[13..].Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var plan = entry.Split(':');
                        if (plan.Length != 3 || !int.TryParse(plan[0], out int equipPilot) || !int.TryParse(plan[1], out int equipSlot) || !int.TryParse(plan[2], out int equipItem) || equipPilot is < 0 or > 10 || equipSlot is < 0 or > 2 || equipItem is < 1 or > 149)
                            throw new ArgumentException("--gear-equip=PILOT:SLOT:ITEM[,...] requires pilot0..10, accessory slot0..2 and accessory1..149.");
                        gearEquipPlan.Add((equipPilot, equipSlot, equipItem));
                    }
                else if (arg.StartsWith("--buy-medicine=", StringComparison.Ordinal))
                {
                    // --buy-medicine=ITEM:TARGET_STOCK[,ITEM:TARGET_STOCK...]: one basket, one confirmed purchase.
                    foreach (string entry in arg[15..].Split(','))
                    {
                        var plan = entry.Split(':');
                        if (plan.Length != 2 || !int.TryParse(plan[0], out int medicineItem) || !int.TryParse(plan[1], out int medicineTarget) ||
                            medicineItem is < 1 or > 47 || medicineTarget is < 1 or > 99 || medicine.Exists(p => p.Item == medicineItem))
                            throw new ArgumentException("--buy-medicine=ITEM:TARGET_STOCK[,...] requires distinct item1..47 and stock1..99.");
                        medicine.Add((medicineItem, medicineTarget));
                    }
                }
                // --buy-gear=aID:COUNT|wID:COUNT[,...]: character accessories (a) or weapons (w) a player buys at the merchant
                // that stocks them, up to COUNT in the bag; one basket, one confirmed purchase per merchant.
                else if (arg.StartsWith("--buy-gear=", StringComparison.Ordinal))
                {
                    foreach (string entry in arg[11..].Split(','))
                    {
                        var plan = entry.Split(':');
                        int bank = plan.Length == 2 && plan[0].Length > 1 ? plan[0][0] switch { 'w' => 1, 'a' => 2, _ => 0 } : 0;
                        if (bank == 0 || !int.TryParse(plan[0][1..], out int gearId) || !int.TryParse(plan[1], out int gearCount) || gearId is < 1 or > 199 || gearCount is < 1 or > 99 || medicine.Exists(p => p.Item == (bank << 8 | gearId)))
                            throw new ArgumentException("--buy-gear=aID:COUNT|wID:COUNT[,...] requires distinct accessories/weapons 1..199 and counts 1..99.");
                        medicine.Add((bank << 8 | gearId, gearCount));
                    }
                }
                // --dump-windows=F (analysis only): with each window capture in field F, every drawn node (FootageDriver --dump-at).
                else if (arg.StartsWith("--dump-windows=", StringComparison.Ordinal)) dumpField = int.Parse(arg[15..]);
                // --confirm-ticks=N: how many 60 Hz ticks each confirm tap is held (4 by default, as a player's press).
                else if (arg.StartsWith("--confirm-ticks=", StringComparison.Ordinal)) confirmTicks = int.Parse(arg[16..]);
                else if (arg == "--escape-all") RouteBattlePlayer.EscapeAll = true;
                // --grind-escape=F,...: during a grind step, escape battles of these formation indexes (retail Escape still applies).
                // --grind-min-medicine=N: a grind step also ends (moving on to the route's next step, e.g. its save) once the bag holds
                // fewer than N field-usable HP items (item record +0xa bit 0x8000, the same test the menu heal uses), so a player
                // stops grinding before fighting with nothing left to cure with.
                else if (arg.StartsWith("--grind-min-medicine=", StringComparison.Ordinal)) grindMinMedicine = int.Parse(arg[21..]);
                else if (arg.StartsWith("--grind-escape=", StringComparison.Ordinal)) { foreach (string f in arg[15..].Split(',', StringSplitOptions.RemoveEmptyEntries)) RouteBattlePlayer.GrindEscape.Add(int.Parse(f)); }
                // --escape-all-gear: --escape-all also runs from Gear battles whose ring leaves Escape enabled (page 17h).
                else if (arg == "--escape-all-gear") RouteBattlePlayer.EscapeAllGear = true;
                else if (arg == "--gear-basic-only") GearPlayer.BasicOnly = true;
                // --gear-tactics / --gear-bank / --gear-booster-reserve=S / --gear-repair-danger=F: the long-fight Gear policy (GearPlayer.Tactics,
                // RouteBattlePlayer.GearRepairDanger); the same switches as validate_disc_battle --route-player.
                else if (arg == "--gear-tactics" || arg == "--gear-bank" || arg.StartsWith("--gear-booster-reserve=", StringComparison.Ordinal) || arg.StartsWith("--gear-repair-danger=", StringComparison.Ordinal)) RouteBattlePlayer.Option(arg);
                // --gear-upgrades=KIND:PILOT:ITEM[,...]: more Tune-up purchases (e engine, a armor, f frame) at the next Gear merchant.
                else if (arg.StartsWith("--gear-upgrades=", StringComparison.Ordinal))
                    foreach (string entry in arg[16..].Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var kv = entry.Split(':');
                        if (kv.Length != 3 || kv[0] is not ("e" or "a" or "f")) throw new ArgumentException("--gear-upgrades=KIND:PILOT:ITEM with KIND e, a or f: " + entry);
                        RouteBattlePlayer.GearShopPlayer.ExtraUpgrades.Add((kv[0] == "e" ? GearPartKind.Engine : kv[0] == "a" ? GearPartKind.Armour : GearPartKind.Frame, int.Parse(kv[1]), int.Parse(kv[2])));
                    }
                else if (arg == "--auto-equip") AutoEquip = true;
                // --boss-policy: on-foot focus fire, Deathblow/Combo AP plan, heal under the biggest hit seen, revive when the
                // member can outlast a group hit (RouteBattlePlayer.Boss.cs).
                else if (arg == "--boss-policy") RouteBattlePlayer.BossPolicy = true;
                // --boss-support[=N]: the boss policy's support items (RouteBattlePlayer.BossSupport).
                else if (arg.StartsWith("--boss-", StringComparison.Ordinal) && RouteBattlePlayer.Option(arg)) { }
                else if (arg.StartsWith("--heal-share=", StringComparison.Ordinal)) RouteBattlePlayer.HealShare = double.Parse(arg[13..], System.Globalization.CultureInfo.InvariantCulture);
                else if (arg.StartsWith("--heal-below=", StringComparison.Ordinal)) RouteBattlePlayer.HealBelow = int.Parse(arg[13..]);
                // --gear-heal-share=S / --gear-heal-below=HP: a mounted member's Gear is repaired on a Gear turn under S of its
                // frame HP or under HP (Gear repair Ether, else Fix Frame HP); --gear-heal-share=0 turns it off.
                else if (arg.StartsWith("--gear-heal-share=", StringComparison.Ordinal)) RouteBattlePlayer.GearHealShare = double.Parse(arg[18..], System.Globalization.CultureInfo.InvariantCulture);
                else if (arg.StartsWith("--gear-heal-below=", StringComparison.Ordinal)) RouteBattlePlayer.GearHealBelow = int.Parse(arg[18..]);
                // --gear-repair-fuel-reserve=N: fuel a Gear keeps after paying for Fix Frame HP.
                else if (arg.StartsWith("--gear-repair-fuel-reserve=", StringComparison.Ordinal)) RouteBattlePlayer.GearRepairFuelReserve = int.Parse(arg[27..]);
                // --gear-repair-attacks=N: Fix Frame HP keeps at least N strongest basic attacks' fuel (default 2; 0 drops it).
                else if (arg.StartsWith("--gear-repair-attacks=", StringComparison.Ordinal)) RouteBattlePlayer.GearRepairAttacks = int.Parse(arg[22..]);
                else if (arg == "--no-offensive-ether") RouteBattlePlayer.NoOffensiveEther = true;
                else if (arg == "--dump-battle") DumpBattle = true;
                // --battle-trace (diagnostic): BattleTrace's per-frame log of turns, actions, HP/EP/status words and readiness,
                // the same log the Godot-free simulator prints with --battle-trace, so the two can be diffed.
                else if (arg == "--battle-trace") TraceBattles = true;
                else if (arg == "--battle-trace-steps") TraceBattles = BattleTrace.Steps = true;
                // --battle-world-out=DIR (diagnostic): the campaign as each battle is requested, before the battle loads, written
                // as DIR/battle-N.json (the simulator's --battle-world), so a route battle can be replayed without Godot.
                else if (arg.StartsWith("--battle-world-out=", StringComparison.Ordinal)) BattleWorldOut = arg[19..];
                else if (arg == "--dump-merchants") DumpMerchants = true;
                else if (arg.StartsWith("--scan-var=")) foreach (var v in arg["--scan-var=".Length..].Split(',')) ScanVariables.Add(Convert.ToInt32(v, 16));
                else if (arg.StartsWith("--scan-bytes=")) foreach (var pattern in arg["--scan-bytes=".Length..].Split(',')) ScanBytes.Add(Convert.FromHexString(pattern));
                else if (arg.StartsWith("--dump-script=")) { var spec = arg["--dump-script=".Length..].Split(':'); foreach (var actorText in spec[1].Split(',')) DumpScripts.Add((int.Parse(spec[0]), int.Parse(actorText))); }
                else if (arg.StartsWith("--scan-progress=")) { var range = arg["--scan-progress=".Length..].Split(':'); ScanProgress = (int.Parse(range[0]), int.Parse(range[1])); }
                // --ether-reserve-heals=N: EP kept for N cheapest HP cures before any damaging or accuracy-down Ether (default 1).
                else if (arg.StartsWith("--ether-reserve-heals=", StringComparison.Ordinal)) RouteBattlePlayer.EtherReserveHeals = int.Parse(arg[22..]);
                else if (arg.StartsWith("--escape-share=", StringComparison.Ordinal)) RouteBattlePlayer.EscapeShare = double.Parse(arg[15..], System.Globalization.CultureInfo.InvariantCulture);
                else if (arg.StartsWith("--save-dir=", StringComparison.Ordinal)) saveDir = arg[11..];
                else if (arg.StartsWith("--continue=", StringComparison.Ordinal)) continueSlot = int.Parse(arg[11..]);
                else if (arg.StartsWith("--resume-save=", StringComparison.Ordinal)) resumeSave = int.Parse(arg[14..]);
                else if (arg.StartsWith("--save-slot=", StringComparison.Ordinal)) saveSlot = int.Parse(arg[12..]);
                else if (arg.StartsWith("--input-file=", StringComparison.Ordinal)) inputFile = arg[13..];
                else if (arg.StartsWith("--manual-ui-input-file=", StringComparison.Ordinal)) manualUiInputFile = arg[23..];
                else if (arg.StartsWith("--trace-from=", StringComparison.Ordinal)) traceFrom = int.Parse(arg[13..]);
                else if (arg.StartsWith("--trace-field=", StringComparison.Ordinal)) traceField = int.Parse(arg[14..]);
                else if (arg.StartsWith("--trace-actor=", StringComparison.Ordinal)) traceActor = int.Parse(arg[14..]);
                else if (arg.StartsWith("--trace-every=", StringComparison.Ordinal)) traceEvery = int.Parse(arg[14..]);
                else if (arg.StartsWith("--actors-every=", StringComparison.Ordinal)) actorsEvery = int.Parse(arg[15..]);   // the actors line: every actor's (x,y,z), rotation and +4 flags
                else if (arg.StartsWith("--route=", StringComparison.Ordinal))
                    foreach (string step in arg[8..].Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var parts = step.Split(':');
                        int? pointTolerance=ParsePointTolerance(parts,parts.Length>=3 && int.TryParse(parts[1],out _) && int.TryParse(parts[2],out _));
                        // FIELD:save:aN saves at the field's save point, actor N, as a player does: walks up to it and talks
                        // (its script raises the main menu with Save listed: fe 99 00, fe 55), then File / Save to the first
                        // free block. FIELD:save on the world map opens the menu with the menu button (saving is offered there).
                        if (parts[1] == "save")
                        {
                            if (parts.Length > 2 && parts[2].StartsWith('a')) route.Add((int.Parse(parts[0]), int.MinValue + int.Parse(parts[2][1..]), 0, true));
                            route.Add((int.Parse(parts[0]), SaveStep, 0, false)); continue;
                        }
                        // FIELD:heading:AAA:TICKS[:run][:jump][:accept] uses world heading AAA (hex), mapped through the live camera; :accept
                            // FIELD:pad:ACTION:TICKS:aN:on:X:Z ends it at the first tick model-surface actor N (+4 0x80, a turning floor)
                            // covers (X, Z) (80083288 on its current matrix): a player waiting at the edge for the platform to come by.
                            if (parts.Length == 8)
                            {
                                if (parts[4].Length < 2 || parts[4][0] != 'a' || !int.TryParse(parts[4][1..], out int onActor) || parts[5] != "on" ||
                                    !int.TryParse(parts[6], out int onX) || !int.TryParse(parts[7], out int onZ) || !int.TryParse(parts[3], out int onTicks) || onTicks is < 1 or > 36000)
                                    throw new ArgumentException("FIELD:pad:ACTION:TICKS:aN:on:X:Z needs a model-surface actor and a point: " + step);
                                route.Add((int.Parse(parts[0]), PadStep, 0, false));
                                routePads[route.Count - 1] = (RouteBattlePlayer.PadAction(parts[2]), onTicks, null);
                                padOn[route.Count - 1] = (onActor, onX, onZ);
                                continue;
                            }
                        // holds circle with it (a touch box whose script tests a held circle as the body walks in).
                        if (parts[1] == "heading")
                        {
                            if (parts.Length < 4 || !int.TryParse(parts[2], System.Globalization.NumberStyles.HexNumber, null, out int heading) || heading is < 0 or > 0xfff ||
                                !int.TryParse(parts[3], out int duration) || duration is < 1 or > 36000)
                                throw new ArgumentException("FIELD:heading:AAA:TICKS requires heading000..fff and 1..36000 ticks.");
                            var modifiers = new List<string>();
                            foreach (string modifier in parts[4..]) modifiers.Add(modifier switch { "run" => "cancel", "jump" => "jump", "accept" => "accept", _ => throw new ArgumentException("Heading step supports only :run, :jump and :accept.") });
                            route.Add((int.Parse(parts[0]), PadStep, 0, false));
                            routePads[route.Count - 1] = (RouteBattlePlayer.PadAction(modifiers.Count == 0 ? "none" : string.Join('+', modifiers)), duration, heading); continue;
                        }
                        // FIELD:grind:LEVEL[:X:Z][:hAAA][:sTICKS][:mMINUTES] / FIELD:grind:wWINS[...]: levelling as a player does it.
                        // With X:Z the player walks to that point and back to where the step began, over and over (choose two
                        // points joined by open floor, away from doors and scene triggers). Without it, from where
                        // the step begins the player walks out along heading AAA (hex, default 000) for TICKS controlled ticks (default
                        // 40), back to the start, then out the opposite way, and so on (a swing that does not move turns the next one by
                        // 200h), so the field's own random encounters (f7 / 80079288) start battles, which are fought, not escaped
                        // (--escape-all and --escape-all-gear are suspended for the step). It ends when every active member's level is
                        // at least LEVEL, or after WINS victories; past MINUTES (default 120) of game ticks it stops the route. Nothing
                        // is injected: experience comes only from the battles won. Place it where the floor is free around the start.
                        // FIELD:ep restores every active member's EP from the bag through the main menu's Items, as a player does
                        // before a hard fight: an item the field menu can use with the EP flag (0x4000, Rosesol and the like) on each
                        // member short of max EP until full or none is left (MenuHeal), then HP the same way for anyone under 90%.
                        if (parts[1] == "ep") { route.Add((int.Parse(parts[0]), EtherStep, 0, false)); continue; }
                        if (parts[1] == "grind")
                        {
                            if (parts.Length < 3) throw new ArgumentException("FIELD:grind:LEVEL or FIELD:grind:wWINS requires a target: " + step);
                            int level = 0, wins = 0, heading = 0, swing = 40, minutes = 120; (int X, int Z)? point = null;
                            if (parts[2].StartsWith('w') ? !int.TryParse(parts[2][1..], out wins) || wins is < 1 or > 999 : !int.TryParse(parts[2], out level) || level is < 2 or > 99)
                                throw new ArgumentException("FIELD:grind needs a level 2..99 or wWINS 1..999: " + step);
                            int first = 3;
                            if (parts.Length >= 5 && int.TryParse(parts[3], out int pointX) && int.TryParse(parts[4], out int pointZ)) { point = (pointX, pointZ); first = 5; }
                            foreach (string modifier in parts[first..])
                            {
                                bool ok = modifier.Length > 1 && modifier[0] switch
                                {
                                    'h' => int.TryParse(modifier[1..], System.Globalization.NumberStyles.HexNumber, null, out heading) && heading is >= 0 and <= 0xfff,
                                    's' => int.TryParse(modifier[1..], out swing) && swing is >= 4 and <= 600,
                                    'm' => int.TryParse(modifier[1..], out minutes) && minutes is >= 1 and <= 1440,
                                    _ => false,
                                };
                                if (!ok) throw new ArgumentException("FIELD:grind modifiers are hAAA (heading), sTICKS (4..600) and mMINUTES (1..1440): " + step);
                            }
                            route.Add((int.Parse(parts[0]), GrindStep, 0, false));
                            grinds[route.Count - 1] = (level, wins, heading, swing, minutes * 3600, point); continue;
                        }
                        // FIELD:pad:ACTION:TICKS applies ordinary input for that many controlled 60 Hz ticks.
                        // FIELD:pad:ACTION:TICKS:aN:AXIS<V (or AXIS>V; AXIS x, y or z) ends the step early, at the first tick the
                        // player sees actor N's x or z past V (a moving object to time a press against, as a player watches it).
                        // FIELD:pad:ACTION:TICKS:aN:near:X:Z:TOL ends it at the first tick actor N stands within TOL of (X, Z): a
                        // carrier (a turning floor, a lift) or a moving actor reaching the place a following jump is timed for;
                        // the controlled actor's own number watches where its carrier takes it.
                        if (parts[1] == "pad")
                        {
                            if (parts.Length is not (4 or 6 or 7 or 9) || !int.TryParse(parts[3], out int duration) || duration is < 1 or > 36000)
                                throw new ArgumentException("FIELD:pad:ACTION:TICKS[:aN:AXIS<V | :aN:near:X:Z:TOL | :aN:pc:HHHH] requires 1..36000 ticks.");
                            route.Add((int.Parse(parts[0]), PadStep, 0, false));
                            routePads[route.Count - 1] = (RouteBattlePlayer.PadAction(parts[2]), duration, null);
                            if (parts.Length == 7 && parts[5] == "pc")
                            {
                                // FIELD:pad:ACTION:TICKS:aN:pc:HHHH ends the step the first tick actor N's running script arrives at
                                // HHHH (hex) after the step saw it elsewhere: the start of another actor's state a player times
                                // against (a hazard's wait, a lift's stop).
                                if (parts[4].Length < 2 || parts[4][0] != 'a' || !int.TryParse(parts[4][1..], out int pcActor) ||
                                    !int.TryParse(parts[6], System.Globalization.NumberStyles.HexNumber, null, out int pcWatch))
                                    throw new ArgumentException("FIELD:pad:ACTION:TICKS:aN:pc:HHHH needs an actor and a hex script address: " + step);
                                padPc[route.Count - 1] = (pcActor, pcWatch);
                            }
                            if (parts.Length == 9)
                            {
                                if (parts[4].Length < 2 || parts[4][0] != 'a' || !int.TryParse(parts[4][1..], out int nearActor) || parts[5] != "near" ||
                                    !int.TryParse(parts[6], out int nearX) || !int.TryParse(parts[7], out int nearZ) || !int.TryParse(parts[8], out int nearTolerance) || nearTolerance < 1)
                                    throw new ArgumentException("FIELD:pad:ACTION:TICKS:aN:near:X:Z:TOL needs an actor, a point and a positive tolerance: " + step);
                                padNear[route.Count - 1] = (nearActor, nearX, nearZ, nearTolerance);
                            }
                            if (parts.Length == 6)
                            {
                                var watch = System.Text.RegularExpressions.Regex.Match(parts[4] + ":" + parts[5], @"^a(\d+):([xyz])([<>])(-?\d+)$");
                                if (!watch.Success) throw new ArgumentException("FIELD:pad:ACTION:TICKS:aN:AXIS<V needs an actor, x, y or z, < or > and a value: " + step);
                                padUntil[route.Count - 1] = (int.Parse(watch.Groups[1].Value), watch.Groups[2].Value[0], watch.Groups[3].Value == "<", int.Parse(watch.Groups[4].Value));
                            }
                            continue;
                        }
                        // FIELD:run / FIELD:walk change only the normal Cross preference from this point.
                        // Explicit heading :run modifiers and precision/hop policies retain their own input ownership.
                        // FIELD:dash holds Cross on every walking leg, also close to a waypoint (a player fleeing a chaser who is
                        // as fast as the run, as at a robot chase, never lets go of the run button).
                        if (parts[1] is "run" or "walk" or "dash")
                        {
                            if (parts.Length != 2) throw new ArgumentException("Speed intent supports only FIELD:run, FIELD:walk or FIELD:dash.");
                            route.Add((int.Parse(parts[0]), SpeedStep, parts[1] switch { "run" => 1, "dash" => 2, _ => 0 }, false)); continue;
                        }
                        // FIELD:keys:K1.K2...: a talk step right before it (FIELD:aN:t) holds the player in a script that reads the pad
                        // itself (a code console: 31 / 32 test held buttons). Once that talk runs with no dialogue window open and no
                        // queued choice showing, the keys (pad tokens: up, down, left, right, accept, cancel, ...) are pressed in order,
                        // each held 6 ticks and released 44, and the driver's own confirm presses are withheld meanwhile.
                        if (parts[1] == "keys")
                        {
                            if (parts.Length != 3) throw new ArgumentException("FIELD:keys:K1.K2... names its keys with dots: " + step);
                            var keyList = new List<string>();
                            foreach (string key in parts[2].Split('.', StringSplitOptions.RemoveEmptyEntries)) keyList.Add(RouteBattlePlayer.PadAction(key) ?? throw new ArgumentException("A keys step presses buttons, not none: " + step));
                            if (route.Count == 0 || route[^1].Field != int.Parse(parts[0]) || !route[^1].Talk || route[^1].X >= 0) throw new ArgumentException("FIELD:keys must follow a FIELD:aN:t talk step of the same field: " + step);
                            route.Add((int.Parse(parts[0]), KeysStep, 0, false)); routeKeys[route.Count - 1] = keyList; continue;
                        }
                        if (parts[1] == "pass") { route.Add((int.Parse(parts[0]), PassStep, 0, false)); continue; }
                        // FIELD:nav turns the walkmesh navigation on from this step (the forest and later fields' routes are
                        // goals, not hand-walked points).
                        if (parts[1] == "nav") { route.Add((int.Parse(parts[0]), NavStep, 0, false)); continue; }
                        // FIELD:direct steers subsequent field points directly until FIELD:nav resumes mesh navigation.
                        if (parts[1] == "direct") { route.Add((int.Parse(parts[0]), DirectStep, 0, false)); continue; }
                        // FIELD:cam:N turns the field camera as a player does with L1 / R1: N presses of field_camera_right (N > 0)
                        // or of field_camera_left (N < 0), one octant each, before walking on (the footage's player turns it).
                        if (parts[1] == "cam") { route.Add((int.Parse(parts[0]), CameraStep, int.Parse(parts[2]), false)); continue; }
                        // FIELD:aN[:t] talks to actor N; :t:walkaway explicitly walks on after its owned dialogue/control release
                        // even if the gatekeeper keeps Talk2 alive while waiting for the player to pass. :c awaits native contact.
                        // FIELD:qN[:t] steers to the middle of the field's trigger quad N (archive section 8: an exit or a
                        // scene's floor area), as a player walks into a doorway.
                        // 1024:to:FIELD[:eENTRY][:t] / 1024:path:X:Z[:t]: on the world map, plan a path from wherever the party,
                        // Gear or ship stands when the step begins (RouteWorldMapPath, the live mover's own terrain test) to the
                        // exit of the active group that leads to FIELD (inside its rectangle) or to X:Z, then steer it waypoint
                        // by waypoint; :t confirms there (an exit is entered with circle).
                        // 1024:land:FIELD[:eENTRY]: aboard the Yggdrasil, steer to the nearest place where the party can leave it
                        // (RouteWorldMapPath.PlanLanding: the disembark search finds a heading and the Gear walks from there to the
                        // foot/Gear exit leading to FIELD), stop, and press cross until the party stands in its Gears.
                        // 1024:object:FIELD[:t]: steer to the moving object (the Thames, the drift) whose exit leads to FIELD, up to
                        // its cylinder's rim where the vessel's test shows that exit (8008e078); :t confirms it.
                        if (parts[1] is "to" or "path" or "land" or "object")
                        {
                            int goalField = -1, goalEntry = -1, goalX = 0, goalZ = 0; int rest;
                            if (parts[1] == "land") worldLandings.Add(route.Count);
                            if (parts[1] == "object") worldObjects.Add(route.Count);
                            if (parts[1] is "to" or "land" or "object")
                            {
                                if (parts.Length < 3 || !int.TryParse(parts[2], out goalField)) throw new ArgumentException("World route step needs 1024:to:FIELD[:eENTRY][:t]: " + step);
                                rest = 3;
                                if (parts.Length > 3 && parts[3].Length > 1 && parts[3][0] == 'e') { goalEntry = int.Parse(parts[3][1..]); rest = 4; }
                            }
                            else
                            {
                                if (parts.Length < 4 || !int.TryParse(parts[2], out goalX) || !int.TryParse(parts[3], out goalZ)) throw new ArgumentException("World route step needs 1024:path:X:Z[:t]: " + step);
                                rest = 4;
                            }
                            if (int.Parse(parts[0]) != TitleLoop.WorldMapField || parts.Length > rest + 1 || parts.Length == rest + 1 && parts[rest] != "t") throw new ArgumentException("Bad world route step: " + step);
                            route.Add((TitleLoop.WorldMapField, goalX, goalZ, parts.Length == rest + 1));
                            worldPaths[route.Count - 1] = (goalField, goalEntry, goalX, goalZ); continue;
                        }
                        if (parts[1].StartsWith('q')) { route.Add((int.Parse(parts[0]), QuadTarget + int.Parse(parts[1][1..]), 0, parts.Length > 2 && parts[2] == "t")); continue; }
                        if (parts[1].StartsWith('a'))
                        {
                            bool contact = parts.Length > 2 && parts[2] == "c";
                            route.Add((int.Parse(parts[0]), int.MinValue + int.Parse(parts[1][1..]), 0, contact || parts.Length > 2 && parts[2] == "t"));
                            if (contact) contacts.Add(route.Count - 1);
                            if (Array.IndexOf(parts, "walkaway") >= 0)
                            {
                                if (contact || parts.Length < 4 || parts[2] != "t" || parts[3] != "walkaway" || parts.Length != 4) throw new ArgumentException("Walk-away requires FIELD:aN:t:walkaway");
                                walkAwayTalks.Add(route.Count - 1);
                            }
                        }
                        else route.Add((int.Parse(parts[0]), int.Parse(parts[1]), int.Parse(parts[2]), parts.Length > 3 && parts[3] == "t"));
                        // FIELD:X:Z:tolNN changes only coordinate arrival distance (strictly less than NN); :dNN remains hop duration.
                        if(pointTolerance is { } tolerance)pointTolerances[route.Count-1]=tolerance;
                        // FIELD:X:Z:j jumps (field_jump, pad 0x80) while steering the last stretch to the point: a gap the walk cannot cross.
                        if (parts.Length > 3 && Array.IndexOf(parts, "j", 3) >= 0) jumps.Add(route.Count - 1);
                        // FIELD:X:Z:hAAA: at the point the player holds the direction of heading AAA (hex, as the screen's
                        // buttons give it) and jumps three times (field frames 4, 26 and 48 of 90), the retail jump the
                        // planning tool (tests/fieldvm/retail_jump_explore.py) found to join two walk regions.
                        foreach (string part in parts) if (part.Length > 1 && part[0] == 'h' && int.TryParse(part[1..], System.Globalization.NumberStyles.HexNumber, null, out int heading)) hops[route.Count - 1] = heading;
                        // FIELD:X:Z:hAAA:dNN: one jump (field frame 4) with the direction held only NN field frames, through
                        // the air, then let go so the body stays where it lands (route8-work/tools/jumpsearch.py's jumps).
                        foreach (string part in parts) if (part.Length > 1 && part[0] == 'd' && int.TryParse(part[1..], out int hold)) hopHolds[route.Count - 1] = hold;
                        // FIELD:X:Z:hAAA:dNN:pNN: choose the jump's field frame (default 4), so an already walking
                        // approach can jump before reaching a steep surface rather than using a standing launch's timing.
                        foreach (string part in parts) if (part.Length > 1 && part[0] == 'p' && int.TryParse(part[1..], out int pressFrame)) hopPressFrames[route.Count - 1] = pressFrame;
                        // FIELD:X:Z:r is walked only by a run continued from the save before it (a load resumes at the save
                        // record's entry, not where the run that saved stood).
                        if (parts.Length > 3 && Array.IndexOf(parts, "r", 3) >= 0) resumeOnly.Add(route.Count - 1);
                        // FIELD:X:Z:again marks where a player starts a climb over again: when a later coordinate point of the same
                        // field (no other field between) cannot be reached, the route returns to this point (at most 8 times), as a
                        // player whose Gear slid back down a slope walks back to the bottom step and tries the jumps once more.
                        if (parts.Length > 3 && Array.IndexOf(parts, "again", 3) >= 0) againAnchors.Add(route.Count - 1);
                    }
                else if (arg.StartsWith("--walk=", StringComparison.Ordinal))
                    foreach (string step in arg[7..].Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var parts = step.Split(':');
                        if (parts.Length != 2 || !(parts[0] == "none" || Directions.ContainsKey(parts[0])) || !int.TryParse(parts[1], out int count) || count <= 0) throw new ArgumentException("Bad --walk step: " + step);
                        walk.Add((parts[0] == "none" ? null : Directions[parts[0]], count));
                    }
            }
            if (manualUiInputFile != "" && inputFile != "" && System.IO.Path.GetFullPath(manualUiInputFile) == System.IO.Path.GetFullPath(inputFile)) throw new ArgumentException("Manual UI and field/map journals must be separate files.");
            if (untilDiscChange is < 0 or > 2) throw new ArgumentException("--until-disc-change names disc1 or2;0 disables the endpoint.");
            if (untilDiscChange > 0) endAfterRoute = true;
            if ((continueSlot > 0 || untilDiscChange > 0 || route.Exists(step => step.X == SaveStep)) && saveDir == "") throw new ArgumentException("Saves, --continue and disc-change endpoints need --save-dir (the player's own saves are never used).");
            if (continueSlot is < 0 or > TitleLoop.SaveSlots) throw new ArgumentException("--continue names a slot 1.." + TitleLoop.SaveSlots);
            if (saveSlot is < 0 or > TitleLoop.SaveSlots) throw new ArgumentException("--save-slot names a slot 1.." + TitleLoop.SaveSlots);
            if (resumeSave < 0 || resumeSave > 0 && continueSlot == 0) throw new ArgumentException("--resume-save needs --continue and a positive save ordinal.");
            if (continueSlot > 0)
            {
                int ordinal = resumeSave > 0 ? resumeSave : continueSlot;
                int marks = 0;
                while (routeIndexStart < route.Count && marks < ordinal) if (route[routeIndexStart++].X == SaveStep) marks++;
                if (marks < ordinal) throw new ArgumentException($"Resume save {ordinal}: the route has only {marks} save steps.");
                saves = ordinal;
            }
            bool cycle = false;
            if (walk.Count == 0 && Array.Exists(OS.GetCmdlineUserArgs(), a => a == "--play")) { cycle = true; foreach (var d in new[] { "ui_up", "ui_right", "ui_down", "ui_left" }) walk.Add((d, 90)); }
            static void Press(string action, bool pressed) { RouteBattlePlayer.PressInput(action,pressed); }
            static void BattlingPad(ushort pad)
            {
                foreach (var (button, action) in new (ushort, string)[] { (0x1000, "ui_up"), (0x2000, "ui_right"), (0x4000, "ui_down"), (0x8000, "ui_left"), (0x10, "battle_medium"), (0x20, "ui_accept"), (0x800, "field_start") })
                    Press(action, (pad & button) != 0);
            }
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.SetPhysicsProcess(false);
            if (saveDir != "") { System.IO.Directory.CreateDirectory(saveDir); loop.SaveRoot = saveDir; }
            // Analysis only: --skip=NAME,... advances over those unimplemented (other lanes') opcodes and reports each count;
            // a run with skips is not a route result.
            var skipped = new SortedDictionary<string, int>();
            if (skips.Length > 0)
                DiscFieldView.InterpreterCreated = vm =>
                {
                    foreach (var info in Xeno.Field.FieldOpcodes.All)
                        if (Array.IndexOf(skips, info.Name) >= 0 && !vm.IsImplemented(info.Code) && info.Flow == Xeno.Field.OpcodeFlow.Next)
                        {
                            string name = info.Name;
                            vm.Register(info.Code, machine => { if (!skipped.ContainsKey(name)) GD.Print($"DISC_OPENING skip first {name} field={loop.FieldId}"); skipped[name] = skipped.GetValueOrDefault(name) + 1; machine.Advance(Xeno.Field.FieldOpcodes.Decode(machine.Code, machine.Entity.Pc).Length); });
                        }
                };
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); assets.ReloadAssets(); if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            loop.ReturnToTitle(); bool selected = false; int screenTicks = 0;
            for (int tick = 0; tick < 3600 && !selected; tick++)
            {
                // The disc title (field 490): confirm until its script raises the load screen, then New Game there (the
                // cursor up to it, confirm), as a player does; the run starts once field 4 is entered.
                // Continue/New Game may request a different installed disc before the title can finish
                // selection. This startup UI owner is separate from the later terminal save player, whose
                // stop-at-boundary contract requires its own newly completed matching save receipt.
                // Continue/New Game switch to the card's installed disc without a prompt. A reload-only run that
                // asked for the disc boundary ends on that switch; it has no newly written save, so the campaign
                // endpoint below still requires that separate receipt.
                if (continueSlot > 0 && untilDiscChange > 0 && loop.DiscSwitches > 0 && loop.DiscNumber == untilDiscChange)
                {
                    if (loop.Failure != "" || skips.Length > 0 || routeIndexStart != route.Count)
                        throw new InvalidOperationException("The startup disc boundary needs a completed reload-only route.");
                    GD.Print($"DISC_OPENING startup_disc_boundary continued_slot={continueSlot} disc={loop.DiscNumber} seamless=1 route_step={routeIndexStart} reload_only=1");
                    await Capture("startup-disc-boundary");
                    GetTree().Quit(0);
                    return;
                }
                if (loop.DiscLoadScreenOpen)
                {
                    screenTicks++;
                    if (screenTicks == 1) { Input.ActionRelease("ui_accept"); GD.Print("DISC_OPENING load_screen open"); }
                    if (continueSlot > 0)
                    {
                        // Continue (the focused button), then the slot list: down to slot N, confirm.
                        int step = screenTicks / 20, phase = screenTicks % 20;
                        string? key = step == 1 ? "ui_accept" : step >= 2 && step < continueSlot + 1 ? "ui_down" : step == continueSlot + 1 ? "ui_accept" : null;
                        if (key != null && phase == 0) Press(key, true);
                        if (key != null && phase == 2) Press(key, false);
                    }
                    else
                    {
                    if (screenTicks % 40 == 20) Press(screenTicks == 20 ? "ui_up" : "ui_accept", true);
                    if (screenTicks % 40 == 22) Press(screenTicks == 22 ? "ui_up" : "ui_accept", false);
                    }
                    loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    continue;
                }
                if (continueSlot > 0 ? loop.FieldId != TitleLoop.TitleField && loop.FieldId >= 0 && (IsInstanceValid(loop.DiscField) || IsInstanceValid(loop.WorldMapView)) : loop.FieldId == 4 && IsInstanceValid(loop.DiscField)) { selected = true; break; }
                if (continueSlot > 0 && screenTicks > 0 && !loop.DiscLoadScreenOpen) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); loop._PhysicsProcess(1.0 / 60); continue; }
                if (GetTree().Paused) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); continue; }
                if (tick % 16 < 2) Input.ActionPress("ui_accept"); else Input.ActionRelease("ui_accept");
                loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            Input.ActionRelease("ui_accept");
            if (!selected) throw new InvalidOperationException("New Game was not reached on the title.");
            // The title field (490) plays the opening movie after New Game (fe 60 / fe 61) and leaves through fe 83: confirm
            // taps skip the movie, as a player does.
            for (int tick = 0; tick < 36000 && loop.FieldId == TitleLoop.TitleField && loop.Failure == ""; tick++)
            {
                if (tick % 16 < 2) Input.ActionPress("ui_accept"); else Input.ActionRelease("ui_accept");
                loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            Input.ActionRelease("ui_accept");
            GD.Print(continueSlot > 0 ? $"DISC_OPENING continued slot={continueSlot} field={loop.FieldId} field_word={loop.FieldWord:x4} entry={loop.FieldEntry} route_step={routeIndexStart}" : "DISC_OPENING new_game selected");
            routeIndex = routeIndexStart;
            if (analysisLevels.Count > 0 && analysisLevelBattle == null) throw new ArgumentException("--analysis-level needs --analysis-level-battle=FIELD.FORMATION.");
            bool analysisPending = analysisLevels.Count > 0 || analysisSets.Count > 0 || analysisField != null || analysisParty != null || analysisMounted || analysisYggdrasil != null || analysisRecruits.Count > 0 || analysisGearAccessories.Count > 0 || analysisGearBank.Count > 0 || analysisEquip.Count > 0 || analysisGearParts.Count > 0 || analysisWorldOut != null || analysisSeed != null || analysisItems.Count > 0;
            // --scan-var: every script store into a scanned variable, with the storing actor and pc.
            if (ScanVariables.Count > 0)
                Xeno.Field.FieldInterpreter.StoreWatch = (actor, pc, variable, value) =>
                { if (ScanVariables.Contains(variable)) GD.Print($"DISC_OPENING store var {variable:x3}={value} (0x{value & 0xffff:x4}) field={loop.FieldId} a{actor}@{pc:x4}"); };
            DiscFieldView? lastView = null; string shown = "", pending = ""; int settled = 0; int confirmAge = 0, walkStep = 0, walkLeft = walk.Count > 0 ? walk[0].Ticks : 0, quiet = 0;
            string? held = null; long lastSignature = 0; RouteBattlePlayer? battlePlayer = null; UnreachableFootPlayer? unreachablePlayer = null; long lastProgress = -1; var watchedValues = new Dictionary<int, long>(); Xeno.Combat.BattleEncounter? battleOf = null; int routeField = -1;
            var passedViews = new HashSet<ulong>(); int choicePoint = -1;
            var interaction = new RouteFieldInteraction();
            BattlingMode? battlingMode = null; RouteBattlePlayer.BattlingPlayer? battlingPlayer = null;
            Xeno.Battling.BattlingMatch? battlingMatch = null; int battlingWait = 0;
            int inputTick = 0, inputWaitPoint = -1, navWaitNoted = -1; bool inputOwned = false;
            ulong navigationView = 0; bool manualUiOwned = false;
            var journal = inputFile == "" ? null : new RouteBattlePlayer.InputJournal(inputFile,
                message => GD.Print($"DISC_OPENING input tick={inputTick} field={loop.FieldId} point={routeIndex} {message}"));
            var manualUiJournal = manualUiInputFile == "" ? null : new RouteBattlePlayer.InputJournal(manualUiInputFile,
                message => GD.Print($"DISC_OPENING manual_ui_input tick={inputTick} field={loop.FieldId} point={routeIndex} {message}"));
            var discSavePlayer = untilDiscChange > 0 ? new DiscSavePlayer(saveSlot > 0 ? saveSlot - 1 : (int?)null, untilDiscChange) : null;
            string discSaveDescription = "";
            // --battle-world-out: the campaign as each battle is entered, before its entry's own state (the standard entry's
            // pieces and their rand()), which the simulator's --battle-world replays with --battle-entry.
            if (BattleWorldOut != null)
                loop.DiscBattleEntering = (requested, request) =>
                {
                    System.IO.Directory.CreateDirectory(BattleWorldOut);
                    string path = System.IO.Path.Combine(BattleWorldOut, $"battle-{++_battleWorlds}.json");
                    using (var stream = System.IO.File.Create(path)) using (var writer = new System.Text.Json.Utf8JsonWriter(stream)) requested.WriteSave(writer);
                    GD.Print($"DISC_OPENING battle_world {path} battle={request.Field}.{request.Formation} seed={requested.RandomSeed:x8} entry={(int)request.Entry}");
                };
            for (int tick = 0; tick < ticks; tick++)
            {
                inputTick = tick;
                // Analysis only: once the started field has stood under the player's control for a while (its music and
                // scripts settled), write the variables and change field.
                if (analysisNoEncounters && IsInstanceValid(loop.DiscField)) Array.Clear(loop.DiscField!.Host.Encounters.Weights);
                if (analysisPending && tick >= 240 && IsInstanceValid(loop.DiscField) && loop.DiscField!.State.Control.PlayerHold == 0 && loop.DiscField.Host.PlayerControlTicked && !loop.Paused)
                {
                    analysisPending = false;
                    if (loop.Campaign is not { } analysed) throw new InvalidOperationException("Analysis state needs a campaign.");
                    foreach (int id in analysisRecruits) { analysed.Roster.Get(id).Available = true; GD.Print($"DISC_OPENING analysis_only recruit {id} tick={tick}"); }
                    foreach (var (variable, value) in analysisSets) { analysed.Variables.Write(variable, value); GD.Print($"DISC_OPENING analysis_only set var {variable:x3}={value} tick={tick}"); }
                    foreach (var (bankItem, bankCount) in analysisGearBank)
                    {
                        var bank = analysed.Inventory.Categories[4]; int free = -1, stocked = -1;
                        for (int stack = 0; stack < bank.Length; stack++) { if (bank[stack].Item == bankItem) stocked = stack; else if (bank[stack].Item == 0 && free < 0) free = stack; }
                        if (stocked >= 0) bank[stocked].Quantity = Math.Min(99, bank[stocked].Quantity + bankCount); else if (free >= 0) bank[free] = new() { Item = bankItem, Quantity = bankCount };
                        GD.Print($"DISC_OPENING analysis_only gear bank item={bankItem} count={analysed.Inventory.Quantity(4 << 8 | bankItem)} tick={tick}");
                    }
                    // Parts first (a merchant's Tune-up recalculates without the Ether amplifier byte), then the accessories (the
                    // main menu's Gear Equip), as a player buys and then fits them.
                    foreach (var (pilot, kind, part) in analysisGearParts)
                    {
                        var member = analysed.Roster.Get(pilot); var catalog = DiscMenuCatalogs.For(loop.Disc).GearEquipment; var gear = member.Gear;
                        catalog.InitializeEquipment(gear);
                        if (kind == 'e') gear.EngineId = part; else if (kind == 'a') gear.ArmourId = part; else gear.FrameId = part;
                        catalog.Recalculate(member); if (kind == 'e') gear.Fuel = gear.MaxFuel; if (kind == 'f') gear.Hp = gear.MaxHp;
                        GD.Print($"DISC_OPENING analysis_only gear part pilot={pilot} kind={kind} item={part} ({(kind == 'e' ? catalog.Engines[part].Name : kind == 'a' ? catalog.Armour[part].Name : catalog.Frames[part].Name)}) output={gear.EngineOutput} armour={gear.Armour} hp={gear.Hp}/{gear.MaxHp} fuel={gear.Fuel}/{gear.MaxFuel} accessories={string.Join('/', gear.Accessories)} gold={analysed.Gold} tick={tick}");
                    }
                    foreach (var (pilot, accessorySlot, accessory) in analysisGearAccessories)
                    {
                        var member = analysed.Roster.Get(pilot); var catalog = DiscMenuCatalogs.For(loop.Disc).GearEquipment;
                        catalog.InitializeEquipment(member.Gear); member.Gear.Accessories[accessorySlot] = accessory; catalog.Recalculate(member); catalog.RecalculateMenu(analysed, member.Gear, false);
                        GD.Print($"DISC_OPENING analysis_only gear accessory pilot={pilot} slot={accessorySlot} item={accessory} ({catalog.Accessories[accessory].Name}) special_options={member.Gear.SpecialOptions} command_flags=0x{member.GearCommandFlags:x4} hp={member.Gear.Hp}/{member.Gear.MaxHp} ether_amp={member.Gear.FrameAttribute9e + member.Gear.Attribute54} tick={tick}");
                    }
                    foreach (var (wearer, equipRow, equipItem) in analysisEquip)
                    {
                        var member = analysed.Roster.Get(wearer); var equipment = DiscMenuCatalogs.For(loop.Disc).MainMenu.Equipment;
                        // The Equip menu's own candidate rules (CharacterEquipRules.Candidates, 801de970 / 801dea48): the wearer bit,
                        // a weapon class below 5 and no ammunition in row 0, and an accessory's exclusive group either clear, shared
                        // with the row's current item, or worn in no row. A rehearsal never wears what the menu cannot fit.
                        if (equipRow == 0)
                        {
                            var weapon = equipment.Weapons[equipItem];
                            if ((weapon.Mask & 1 << wearer) == 0 || weapon.Class >= 5 || equipItem >= XenoWorld.FirstAmmunition)
                                throw new ArgumentException($"--analysis-equip: the Equip menu does not list weapon {equipItem} ({weapon.Name}) for character {wearer} (801de970).");
                        }
                        else
                        {
                            var accessory = equipment.Accessories[equipItem]; int own = equipment.Accessories[member.Accessories[equipRow - 1]].Group, worn = 0;
                            foreach (int wornItem in member.Accessories) worn |= equipment.Accessories[wornItem].Group;
                            if ((accessory.Mask & 1 << wearer) == 0 || accessory.Group != 0 && (own & accessory.Group) == 0 && (worn & accessory.Group) != 0)
                                throw new ArgumentException($"--analysis-equip: the Equip menu does not list accessory {equipItem} ({accessory.Name}) for character {wearer} row {equipRow} (801dea48: group 0x{accessory.Group:x}, row holds {member.Accessories[equipRow - 1]}, worn groups 0x{worn:x}).");
                        }
                        if (equipRow == 0) member.WeaponId = equipItem; else member.Accessories[equipRow - 1] = equipItem;
                        equipment.Recalculate(member);
                        GD.Print($"DISC_OPENING analysis_only equip character={wearer} row={equipRow} item={equipItem} ({(equipRow == 0 ? equipment.Weapons[equipItem].Name : equipment.Accessories[equipItem].Name)}) shown={CharacterEquipmentCatalog.Display(member)} tick={tick}");
                    }
                    if (analysisYggdrasil is { } ygg)
                    {
                        var travel = analysed.WorldMap; travel.YggdrasilX = (ushort)ygg.X; travel.YggdrasilZ = (ushort)ygg.Z; travel.YggdrasilY = unchecked((ushort)ygg.Y);
                        GD.Print($"DISC_OPENING analysis_only yggdrasil place=({ygg.X},{ygg.Y},{ygg.Z}) tick={tick}");
                    }
                    if (analysisParty != null)
                    {
                        foreach (int id in analysed.Roster.Active.Select(member => member.Id).ToArray()) analysed.LeaveParty(id);
                        foreach (int id in analysisParty) { analysed.Roster.Get(id).Available = true; analysed.JoinParty(id); }
                        // As after the party organization (8007a338 clears 8004f31c, 8001b044 restages): the next field init
                        // decodes the slots from the new party list instead of drawing the new members from the old buffers.
                        loop.FieldPartySpriteBanks.InvalidateMode();
                        GD.Print($"DISC_OPENING analysis_only party {string.Join('+', analysed.Roster.Active.Select(member => member.Id))} tick={tick}");
                    }
                    if (analysisLevels.Count > 0 && analysisLevelBattle is { } levelBattle)
                    {
                        AnalysisLevels.Train(analysed, loop.Disc, analysisLevels, levelBattle.Field, levelBattle.Formation);
                        foreach (var (who, _) in analysisLevels) { var m = analysed.Roster.Get(who); m.Hp = m.MaxHp; m.Ep = m.MaxEp; GD.Print($"DISC_OPENING analysis_only level character={who} level={m.Level} exp={m.PhysicalExp} hp={m.Hp}/{m.MaxHp} ep={m.Ep}/{m.MaxEp} atk={m.Attack} def={m.Defence} eth={m.Ether} abilities={m.Abilities0:x4}/{m.Abilities1:x4} tick={tick}"); }
                    }
                    foreach (var (bagItem, bagCount) in analysisItems)
                    {
                        if (!analysed.Inventory.Add(0, bagItem, bagCount)) throw new InvalidOperationException($"--analysis-item: the item bag has no room for item {bagItem}.");
                        GD.Print($"DISC_OPENING analysis_only item {bagItem} count={analysed.Inventory.Quantity(bagItem)} tick={tick}");
                    }
                    if (analysisSeed is { } seed) { analysed.RandomSeed = seed; GD.Print($"DISC_OPENING analysis_only seed={seed:x8} tick={tick}"); }
                    if (analysisMounted)
                        foreach (var member in analysed.Roster.Active) { member.Mounted = true; GD.Print($"DISC_OPENING analysis_only mounted {member.Id} gear={member.Gear.Id} tick={tick}"); }
                    if (analysisWorldOut != null)
                    {
                        using (var stream = System.IO.File.Create(analysisWorldOut)) using (var writer = new System.Text.Json.Utf8JsonWriter(stream)) analysed.WriteSave(writer);
                        GD.Print($"DISC_OPENING analysis_only world written {analysisWorldOut} tick={tick}");
                    }
                    if (analysisField is { } jump) { loop.ChangeField(jump.Field, jump.Entry); GD.Print($"DISC_OPENING analysis_only field={jump.Field} entry={jump.Entry} tick={tick}"); }
                }
                if (!analysisPending && analysisMenus.Count > 0 && tick >= analysisMenuTick && IsInstanceValid(loop.DiscField) && loop.DiscField!.State.Control.PlayerHold == 0 &&
                    loop.DiscField.Host.PlayerControlTicked && !loop.Paused && !loop.DiscMenuOpen && !loop.MainMenu.IsOpen && !loop.DiscField.Host.WindowsOpen)
                {
                    var (request, parameter) = analysisMenus.Dequeue(); analysisMenuTick = tick + 180;
                    loop.DiscField.State.Menus.Parameter = parameter; loop.DiscField.State.Menus.Raise(request);
                    GD.Print($"DISC_OPENING analysis_only menu request={request} parameter={parameter} tick={tick}");
                }
                // Explicit ordinary pad takeover. A drained queue holds neutral through its native menu/battle,
                // so automatic cancel/save cannot steal inventory/shop control between appended commands.
                bool manualUiBattle = loop.DiscBattle != null || loop.DiscBattleFormation >= 0 && !IsInstanceValid(loop.DiscField);
                bool manualUiEligible = !loop.Paused && !GetTree().Paused && loop.ActiveBattling == null &&
                    !loop.SavePromptOpen && !loop.SaveSlotsWriting &&
                    (manualUiBattle || IsInstanceValid(loop.DiscField) || IsInstanceValid(loop.WorldMapView));
                string? manualUiAction = null;
                bool manualUiQueued = manualUiEligible && manualUiJournal != null && manualUiJournal.Step(out manualUiAction);
                bool manualUiOwns = manualUiEligible && (manualUiQueued || manualUiOwned && (loop.MainMenu.IsOpen || loop.DiscMenuOpen || manualUiBattle));
                // Release and re-press in one Godot frame can collapse an edge: reserve a full neutral handoff frame.
                bool manualUiRelease = manualUiOwned && !manualUiOwns;
                bool manualUiPadOwner = manualUiOwns || manualUiRelease;
                if (manualUiOwns != manualUiOwned)
                {
                    if (held != null) { Press(held, false); held = null; }
                    if (jumpHeld) { Press("field_jump", false); jumpHeld = false; }
                    jumpWant = false;
                    GD.Print($"DISC_OPENING manual_ui_owner tick={tick} field={loop.FieldId} point={routeIndex} active={manualUiOwns}");
                    if (!manualUiOwns)
                    {
                        learnField = -1; navTick = 0; arrivedTicks = facing = stuck = 0; bestDistance = double.MaxValue;
                        // Re-observe the current native battle UI after manual commands rather than replay an old plan.
                        // These are helper intent counters only; native encounter/queue/resources are untouched.
                        if (battlePlayer is { } previous)
                        {
                            battlePlayer = new RouteBattlePlayer(line => GD.Print($"DISC_OPENING battle_player tick={tick} {line}"))
                            { Turns = previous.Turns, Attacks = previous.Attacks, Deathblows = previous.Deathblows,
                              Items = previous.Items, Ethers = previous.Ethers, Escapes = previous.Escapes, Ends = previous.Ends, GearRepairs = previous.GearRepairs };
                            unreachablePlayer = new UnreachableFootPlayer(line => GD.Print($"DISC_OPENING battle_player tick={tick} {line}"));
                        }
                    }
                    manualUiOwned = manualUiOwns;
                }
                // Observe native target ownership even while FE54/dialogue/menu holds the controls. Retire a
                // finished interaction before another ambient confirm can start the same actor again.
                if (!manualUiPadOwner && IsInstanceValid(loop.DiscField) && routeIndex < route.Count &&
                    route[routeIndex].Field == loop.DiscField!.FieldId && route[routeIndex].Talk &&
                    route[routeIndex].X < int.MinValue + 256)
                {
                    int owner = route[routeIndex].X - int.MinValue;
                    if (interaction.Observe(loop.DiscField.Interpreter, routeIndex, owner, loop.DiscMenuOpen || loop.MainMenu.IsOpen, contacts.Contains(routeIndex), walkAwayTalks.Contains(routeIndex)))
                    {
                        if (held != null) { Press(held, false); held = null; }
                        GD.Print($"DISC_OPENING route reached field={loop.FieldId} point={routeIndex} actor={owner} interaction=complete tick={tick}");
                        bool walkAway = walkAwayTalks.Contains(routeIndex);
                        routeIndex++; navTick = 0; arrivedTicks = facing = stuck = 0; bestDistance = double.MaxValue;
                        if (walkAway) interaction.AfterMenu(loop.DiscField.Interpreter, owner, false); else interaction.Reset();
                    }
                }
                else if (!manualUiPadOwner && IsInstanceValid(loop.DiscField)) interaction.Reset();
                // The journal owns only ordinary field/map input. Battle and menu players keep their existing clocks;
                // queued durations pause during those handoffs. The route planner pauses while manually steering; actual field visits are still observed.
                bool inputEligible = !manualUiPadOwner && !inBattle && battlingPlayer == null && !loop.Paused && !GetTree().Paused && loop.ActiveBattling == null && loop.DiscBattle == null &&
                    !(loop.DiscBattleFormation >= 0 && !IsInstanceValid(loop.DiscField)) && !loop.MainMenu.IsOpen && !loop.DiscMenuOpen &&
                    (IsInstanceValid(loop.DiscField) || IsInstanceValid(loop.WorldMapView));
                string? queuedAction = null;
                bool queued = inputEligible && journal != null && journal.Step(out queuedAction);
                if (!queued && inputOwned)
                {
                    if (held != null) { Press(held, false); held = null; }
                    inputOwned = false; inputWaitPoint = -1; NavWait = false; learnField = -1; navTick = 0; arrivedTicks = facing = stuck = 0; bestDistance = double.MaxValue;
                    GD.Print($"DISC_OPENING input released tick={tick} field={loop.FieldId} point={routeIndex}");
                }
                if (loop.ActiveBattling is { } battlingRequest)
                {
                    if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (!battles) throw new InvalidOperationException("The route reached Battling without --battles.");
                    if (held != null) { Press(held, false); held = null; }
                    if (jumpHeld) { Press("field_jump", false); jumpHeld = false; }
                    jumpWant = false;
                    if (battlingPlayer == null)
                    {
                        BattlingPad(0);
                        foreach (var node in GetTree().Root.FindChildren("*", "", true, false))
                            if (node is BattlingMode candidate && candidate.Session != null) { battlingMode = candidate; break; }
                        if (battlingMode == null)
                        {
                            if (++battlingWait > 600) throw new InvalidOperationException("The requested Battling program did not start.");
                            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); continue;
                        }
                        battlingMode.Driven = true; battlingPlayer = new RouteBattlePlayer.BattlingPlayer(); battlingMatch = battlingMode.Match;
                        GD.Print($"DISC_OPENING battling start launch={battlingRequest.Launch} rule={battlingRequest.Rule} gears={battlingRequest.PlayerGear}:{battlingRequest.OpponentGear} rounds={battlingRequest.Rounds} level={battlingRequest.Level} tick={tick}");
                    }
                    // The mode alone advances the native program and reads real held input actions.
                    // ScriptedPads stays null; the shared player chooses the next normal pad mask.
                    if (!battlingMode!.Finished) { BattlingPad(battlingPlayer.Step(battlingMode.Session)); battlingMode.Step(); }
                    else BattlingPad(0);
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); continue;
                }
                if (battlingPlayer != null)
                {
                    BattlingPad(0);
                    if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (!IsInstanceValid(loop.DiscField)) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); continue; }
                    if (!battlingMode!.Finished) throw new InvalidOperationException("The field resumed before the Battling program finished.");
                    GD.Print($"DISC_OPENING battling end frames={battlingMode!.Frames} wins={battlingMatch!.FirstWins}:{battlingMatch.SecondWins} result=0x{battlingMatch.Result:x2} field={loop.FieldId} tick={tick}");
                    battlingMode = null; battlingPlayer = null; battlingMatch = null; battlingWait = 0; learnField = -1;
                }
                int entered = IsInstanceValid(loop.DiscField) ? loop.DiscField!.FieldId
                    : IsInstanceValid(loop.WorldMapView) && loop.WorldMapView!.Tasks != null ? TitleLoop.WorldMapField : -1;
                ulong enteredView = entered < 0 ? 0 : IsInstanceValid(loop.DiscField)
                    ? loop.DiscField!.GetInstanceId() : loop.WorldMapView!.GetInstanceId();
                // Navigation belongs to this actual scene instance, including same-ID reloads. A retained field's
                // temporary battle suspension has enteredView=0 and keeps its cache until that same view resumes.
                if (enteredView != 0 && enteredView != navigationView)
                {
                    // A talk whose scene reloads its own field (the same field id, a new scene instance) has been answered:
                    // the step is done once the reload owns input, as when it leaves for another field.
                    // A walk-in door (no window) counts once this step's approach came within 160 units of the actor.
                    if (navigationView != 0 && entered >= 0 && entered == routeField && routeIndex < route.Count && route[routeIndex].Field == entered &&
                        route[routeIndex].Talk && route[routeIndex].X < int.MinValue + 256 && (interaction.Started || choicePoint == routeIndex || nearPoint == routeIndex))
                    {
                        GD.Print($"DISC_OPENING route talk answered across reload field={entered} point={routeIndex} tick={tick}");
                        interaction.Reset(); routeIndex++; arrivedTicks = 0; facing = 0; bestDistance = double.MaxValue; stuck = 0;
                    }
                    navigationView = enteredView;
                    navAim = null; NavJump = NavWait = false; NavNote = ""; navQuadGoal = null; navQuadStep = navTalkStep = -1;
                    navTick = 0; navGoal = default; learnField = -1; learnTick = 0;
                }
                if (entered >= 0 && entered != routeField)
                {
                    int departed = routeField; routeField = entered;
                    // A new scene owns input now. Retire the departing actor's receipt, including field→map.
                    // A retained field's temporary battle suspension has entered=-1 and keeps its receipt.
                    interaction.Reset();
                    // A doorway can fire before its approach/talk step finishes. Only discard those departing-field
                    // steps on a real departure; never search past an unvisited room to a later revisit.
                    int next = routeIndex;
                    while (next < route.Count && route[next].Field == departed) next++;
                    if (next > routeIndex && next < route.Count && route[next].Field == entered)
                    {
                        for (int point = routeIndex; point < next; point++)
                            if (route[point].X == SaveStep || route[point].X == PassStep || route[point].X == CameraStep || route[point].X == GrindStep || hops.ContainsKey(point))
                                throw new InvalidOperationException($"Left field {departed} before required route point {point}.");
                        GD.Print($"DISC_OPENING route departed field={departed} entered={entered} navigation_points={next - routeIndex} tick={tick}");
                        routeIndex = next; learnField = -1; arrivedTicks = 0; facing = 0; bestDistance = double.MaxValue; stuck = 0;
                    }
                }
                // A second pass of the same field requires its actual reload. Battle returns retain the view;
                // a same-ID field reload creates a new instance and can satisfy the next visit.
                if (enteredView != 0 && !passedViews.Contains(enteredView) && routeIndex < route.Count && route[routeIndex].Field == entered && route[routeIndex].X == PassStep)
                {
                    GD.Print($"DISC_OPENING route visited field={entered} view={enteredView} point={routeIndex} tick={tick}");
                    passedViews.Add(enteredView); routeIndex++;
                }
                if (inputWaitPoint >= 0 && inputWaitPoint != routeIndex) inputWaitPoint = -1;
                if (frameEvery > 0 && tick >= framesFrom && tick <= framesTo && (tick - framesFrom) % frameEvery == 0) await Capture($"t{tick}");
                // Observe real field movement even while the journal owns the pad. This must precede its
                // early continue so held input, control holds and material changes remain visible.
                if (IsInstanceValid(loop.DiscField))
                {
                    var view = loop.DiscField!;
                    if (tick % traceEvery == 0 && (traceFrom >= 0 && tick >= traceFrom || view.FieldId == traceField))
                        foreach (int traced in new[] { view.Host.ControlledActor, traceActor })
                        {
                            if ((uint)traced >= (uint)view.Interpreter.Entities.Length) continue;
                            var e = view.Interpreter.Entities[traced]; var w = view.Host.Actor(traced);
                            view.Host.TryActorPosition(traced, out var tp);
                            string spritePrimary = view.Host.SpriteTask(traced)?.Primary is { } bank ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bank.Data)).ToLowerInvariant() : "none";
                            string mountedSlots = string.Join(",", System.Linq.Enumerable.Select(System.Linq.Enumerable.Range(0, 3), slot => loop.Campaign?.PartyRecord(slot)?.Mounted == true ? 1 : 0));
                            GD.Print($"DISC_OPENING trace tick={tick} field_word={view.State.Control.Field:x4} hold={view.State.Control.PlayerHold} control_ticked={view.Host.PlayerControlTicked} frame_vblanks={view.FrameVblanks} view_heading={view.Host.Camera.ViewHeading:x} actor={traced} at=({tp.X >> 16},{tp.Y >> 16},{tp.Z >> 16}) f0={e.Flags0:x8} f4={e.Flags4:x8} obj={e.ObjectFlags:x4} dir={w.Direction:x4} d106={w.Direction106:x4} vel=({w.Velocity.X:x},{w.Velocity.Z:x}) motion40=({w.Motion40.X:x},{w.Motion40.Z:x}) speed18={w.ModelSpeed:x} anim={w.Animation} walkanim={w.WalkAnimation} idle={w.IdleAnimation} spd76={w.AnimationSpeed:x} mat={w.Material:x} drawing_metadata={w.Drawing.BankMember:x}/{w.DrawnAsMember} sprite_primary={spritePrimary} mounted_slots=[{mountedSlots}] party_drawings=[{string.Join(",", view.State.PartyDrawings)}] player_still={view.Interpreter.StillFrames} fall={w.Fall:x} r={w.Radius} h={w.Height} wd={w.Width}x{w.Depth} fwd=({w.ForwardX},{w.ForwardZ}) pc={e.Pc:x4} pad={view.State.Input.Buttons:x} layer={view.Host.ActorLayer(traced)} tri=[{string.Join(",", w.Triangles)}] ground={w.Ground} mask={view.State.Input.MoveMask:x} carrier={w.Carrier:x}{(view.Host.SpriteTask(traced) is { } jt && (e.Flags0 & 0x1800) != 0 ? $" task={Convert.ToHexString(jt.Record)} travel={(jt.Travel is { } tr ? Convert.ToHexString(tr) : "none")} header={jt.Header:x} cursor={jt.Cursor:x}" : "")}");
                        }
                }
                if (IsInstanceValid(loop.WorldMapView) && loop.WorldMapView!.State?.WorldMap is { } observedMap &&
                    tick % traceEvery == 0 && (traceFrom >= 0 && tick >= traceFrom || traceField == TitleLoop.WorldMapField))
                {
                    var ship = observedMap.Ship;
                    int name = ship?.ShownName ?? -1;
                    string label = (uint)name < (uint)observedMap.Package.Names.Length ? observedMap.Package.Names[name]?.Replace("\n", " ") ?? "" : "";
                    GD.Print($"DISC_OPENING map tick={tick} field=1024 configuration={observedMap.Package.Configuration} party=({observedMap.X >> 12},{observedMap.Z >> 12}) camera={observedMap.Camera?.Yaw} exit_group={observedMap.ExitGroup} ship=({ship?.X >> 12},{ship?.Y >> 12},{ship?.Z >> 12}) state={ship?.State} shown_name={name} label=\"{label}\" record={ship?.Record} object_name={ship?.ObjectExit?.Name} dock_field={ship?.DockExit?.Field} dock_entry={ship?.DockExit?.Entry} docked={ship?.Docked} saved_yggdrasil=({loop.Campaign?.WorldMap.YggdrasilX},{(short?)loop.Campaign?.WorldMap.YggdrasilY},{loop.Campaign?.WorldMap.YggdrasilZ}) travel=0x{loop.Campaign?.WorldMap.Flags:x4} input=0x{loop.WorldMapView.State.Input.Buttons:x}");
                }
                if (queued)
                {
                    if (!inputOwned) GD.Print($"DISC_OPENING input acquired tick={tick} field={loop.FieldId} point={routeIndex}");
                    inputOwned = true;
                    if (jumpHeld) { Press("field_jump", false); jumpHeld = false; }
                    jumpWant = false;
                    if (queuedAction != held) { if (held != null) Press(held, false); if (queuedAction != null) Press(queuedAction, true); held = queuedAction; }
                    if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); continue;
                }
                if (loop.DiscBattle != null || loop.DiscBattleFormation >= 0 && !IsInstanceValid(loop.DiscField))
                {
                    if (!battles) { GD.Print($"DISC_OPENING battle field={loop.FieldId} formation={loop.DiscBattleFormation} tick={tick}"); break; }
                    // --battles: the battle plays with the same player (confirm taps), as the battle lanes' host runs it.
                    if (!inBattle)
                    {
                        inBattle = true; battleStart = tick; GD.Print($"DISC_OPENING battle field={loop.FieldId} formation={loop.DiscBattleFormation} tick={tick}");
                        RouteBattlePlayer.CurrentFormation = loop.DiscBattleFormation;
                        // The party the battle starts from: each member's HP and, mounted, its Gear's HP and fuel.
                        if (loop.Campaign != null)
                            for (int k = 0; k < loop.Campaign.PartyCount; k++)
                                if (loop.Campaign.PartyRecord(k) is { } member)
                                    GD.Print($"DISC_OPENING battle_party slot={k} character={member.Id} hp={member.Hp}/{member.MaxHp} ep={member.Ep}/{member.MaxEp} level={member.Level} mounted={member.Mounted} gear={member.Gear.Id} gear_hp={member.Gear.Hp}/{member.Gear.MaxHp} fuel={member.Gear.Fuel}/{member.Gear.MaxFuel} abilities={member.Abilities0:x4}/{member.Abilities1:x4}/{member.Abilities2:x4}/{member.Abilities3:x4} frame={((loop.Campaign.PartyFrameMask >> member.Id) & 1)}");
                    }
                    if ((tick - battleStart) % 600 == 300) await Capture("battle");
                    if (loop.Failure != "") { GD.Print("DISC_OPENING stop battle reason=" + loop.Failure.Split('\n')[0]); await Capture("stop"); break; }
                    // The battle player (RouteBattlePlayer): the ring's commands, heals, Deathblows, by pad presses only.
                    string? tap;
                    if (IsInstanceValid(loop.DiscBattle) && loop.DiscBattle!.Encounter is { } encounter)
                    {
                        if (DumpBattle && battleOf != encounter) DumpBattleSource(loop, encounter);
                        if (TraceBattles) { if (_battleTrace == null) { var trace = _battleTrace = new BattleTrace(line => GD.Print("DISC_OPENING " + line)); loop.Campaign!.RandomDrawn = _ => trace.Drawn(); } _battleTrace.Observe(encounter, loop.Campaign!.RandomSeed); }
                        if (battlePlayer == null || battleOf != encounter) { battlePlayer = new RouteBattlePlayer(line => GD.Print($"DISC_OPENING battle_player tick={tick} {line}")); battleOf = encounter; unreachablePlayer = new UnreachableFootPlayer(line => GD.Print($"DISC_OPENING battle_player tick={tick} {line}")); }
                        tap = manualUiPadOwner ? manualUiAction : cautiousBattles ? unreachablePlayer!.Override(encounter,battlePlayer,()=>battlePlayer.Step(encounter,loop.DiscBattle.PresentedAction))
                            : battlePlayer.Step(encounter,loop.DiscBattle.PresentedAction);
                    }
                    else if (manualUiPadOwner) tap = manualUiAction;
                    else { confirmAge++; tap = confirmAge % 12 < RouteBattlePlayer.Tap ? "ui_accept" : null; }
                    if (tap != held) { if (held != null) Press(held, false); if (tap != null) Press(tap, true); held = tap; }
                    if (tick % 60 == 0) GD.Print($"DISC_OPENING tick={tick} battle formation={loop.DiscBattleFormation}");
                    if (tick % 600 == 0 && IsInstanceValid(loop.DiscBattle) && loop.DiscBattle!.Encounter is { } tracedBattle)
                    {
                        var state = tracedBattle.State; var queue = state.Queue;
                        GD.Print($"DISC_OPENING battle_state tick={tick} cycle={state.Cycle.Requested}/{state.Cycle.Completed} slot={state.Cycle.Slot} phase={state.Phase} ap={state.RemainingAp} queue={queue.Requested}/{queue.Running}/{queue.Completed} program={queue.Program} native_deathblows_current_turn={state.DeathblowsTriggered} menu={state.Controls.Menu} selection={state.Selection.Stage} can_act={tracedBattle.PlayerCanAct} input_codes=[{string.Join(",", state.InputCodes.AsSpan(0, state.InputCount).ToArray())}] playback={queue.Playback.Index}/{queue.Playback.Count} waiting={queue.Playback.AwaitingPlayback} detail=\"{loop.DiscBattle.Playback.Describe()}\"");
                    }
                    loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    continue;
                }
                if (inBattle)
                {
                    inBattle = false;
                    if (loop.Campaign != null) GD.Print($"DISC_OPENING battle_result field={loop.FieldId} progress={loop.Campaign.Variables.Read(0, false)} " + string.Join(" ", System.Linq.Enumerable.Select(System.Linq.Enumerable.Range(0, loop.Campaign.PartyCount), k => loop.Campaign.PartyRecord(k) is { } c ? $"{c.Id}:{c.Hp}/{c.MaxHp} abilities={c.Abilities0:x4}/{c.Abilities1:x4}/{c.Abilities2:x4}/{c.Abilities3:x4}{(c.Mounted ? $" gear {c.Gear.Hp}/{c.Gear.MaxHp}" : "")}" : "-")));
                    string party = loop.Campaign == null ? "" : string.Join(" ", System.Linq.Enumerable.Select(System.Linq.Enumerable.Range(0, loop.Campaign.PartyCount), k => loop.Campaign.PartyRecord(k) is { } c ? $"{c.Hp}/{c.MaxHp}" : "-"));
                    GD.Print($"DISC_OPENING battle end tick={tick} field={loop.FieldId} party={party}" + (battlePlayer == null ? "" : $" turns={battlePlayer.Turns} inputs={battlePlayer.Attacks} planned_deathblows={battlePlayer.Deathblows} native_deathblows_current_turn={battleOf?.State.DeathblowsTriggered ?? 0} items={battlePlayer.Items} ethers={battlePlayer.Ethers} escapes={battlePlayer.Escapes} combo_ends={battlePlayer.Ends} gear_repairs={battlePlayer.GearRepairs}"));
                    if (loop.Campaign is { } grown)
                    {
                        var bagShown = System.Linq.Enumerable.Select(grown.Inventory.Categories, (bank, k) => $"c{k}:" + string.Join(",", System.Linq.Enumerable.Select(System.Linq.Enumerable.Where(bank, s => s.Item > 0 && s.Quantity > 0), s => $"{s.Item}x{s.Quantity}")));
                        GD.Print($"DISC_OPENING growth levels={string.Join(" ", System.Linq.Enumerable.Select(System.Linq.Enumerable.Range(0, grown.PartyCount), k => grown.PartyRecord(k) is { } c ? $"{c.Level}:{c.PhysicalExp}:ep{c.Ep}/{c.MaxEp}:atk{c.Attack}+{c.AttackBonus}:def{c.Defence}+{c.DefenceBonus}:arm{c.Armour}:wpn{c.WeaponId}:acc{string.Join('/', c.Accessories)}" : "-"))} bag=[{string.Join(" ", bagShown)}]");
                    }
                    if (battleOf?.State.Phase == Xeno.Combat.BattlePhase.Victory) victories++;
                    battlePlayer = null; battleOf = null;
                    if (loop.FieldId < 0 || loop.FieldId == TitleLoop.TitleField) { GD.Print($"DISC_OPENING game_over tick={tick}"); await Capture("game-over"); throw new InvalidOperationException("The route ended in game over."); }
                }
                if (manualUiPadOwner)
                {
                    if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    // Native departure and battle lifecycle observations above still run. Route interaction/save
                    // bookkeeping below waits, including a planned save while ordinary inventory use is in progress.
                    if (manualUiAction != held)
                    { if (held != null) Press(held, false); if (manualUiAction != null) Press(manualUiAction, true); held = manualUiAction; }
                    loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    continue;
                }
                // The main menu up on the field or the map: at a save step (or the talk to the save point before it) the
                // player saves (File / Save); a menu nothing on the route asked for is cancelled out of.
                int savePoint = routeIndex;
                while (savePoint < route.Count && route[savePoint].Field == loop.FieldId && route[savePoint].X is NavStep or DirectStep or CameraStep or SpeedStep) savePoint++;
                bool plannedSave = savePoint < route.Count && route[savePoint].Field == loop.FieldId &&
                    (route[savePoint].X == SaveStep || savePoint + 1 < route.Count && route[savePoint + 1].Field == loop.FieldId && route[savePoint + 1].X == SaveStep && route[savePoint].X < int.MinValue + 256);
                if (loop.MainMenu.IsOpen && loop.Failure == "")
                {
                    if (held != null) { Press(held, false); held = null; }
                    bool saving = RouteFieldInteraction.ShouldSaveMenu(savePoint == routeIndex && plannedSave, loop.MainMenu.State.RequestMode);
                    if (!saving) { GD.Print($"DISC_OPENING menu opened off the route field={loop.FieldId} tick={tick}: cancelled"); for (int tap = 0; tap < 10 && loop.MainMenu.IsOpen; tap++) { await Tap(loop, "ui_cancel"); await Step(loop, 10); } continue; }
                    if (route[routeIndex].X != SaveStep) routeIndex++;
                    if (heals && LowestMember(loop, out int restSlot) is { } resting && resting.Hp * 10 < resting.MaxHp * 9)
                    {
                        long hp = resting.Hp, ep = resting.Ep;
                        string used = await MenuHeal(loop, resting, restSlot);
                        GD.Print($"DISC_OPENING save_menu_heal tick={tick} field={loop.FieldId} {used} hp={hp}->{resting.Hp}/{resting.MaxHp} ep={ep}->{resting.Ep}/{resting.MaxEp}");
                    }
                    var before = new byte[]?[TitleLoop.SaveSlots];
                    for (int slot = 0; slot < before.Length; slot++) before[slot] = loop.CardFile(slot);
                    var (written, result) = await MenuSave(loop, saveSlot - 1, equipmentPlan);
                    if (written < 0 || loop.CardFile(written) is not { } saved || before[written] is { } previous && previous.AsSpan().SequenceEqual(saved))
                        throw new InvalidOperationException($"Route save {saves + 1} failed in field {loop.FieldId}: {result} (menu status \"{loop.MainMenu.Status}\")");
                    for (int slot = 0; slot < before.Length; slot++)
                        if (slot != written && !(before[slot] ?? []).AsSpan().SequenceEqual(loop.CardFile(slot) ?? []))
                            throw new InvalidOperationException($"Saving slot {written + 1} also changed slot {slot + 1}.");
                    var savedWorld = TitleLoop.ReadCard(saved, DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1));
                    if (loop.Campaign is not { } live || savedWorld.Resume.Field != live.Resume.Field || savedWorld.Resume.Entry != live.Resume.Entry || savedWorld.Variables.Read(0, false) != live.Variables.Read(0, false))
                        throw new InvalidOperationException($"Slot {written + 1} does not contain the current route checkpoint.");
                    saves++; saveTries = 0;
                    GD.Print($"DISC_OPENING save slot={written + 1} save={saves} field={loop.FieldId} entry={loop.FieldEntry} progress={loop.Campaign?.Variables.Read(0, false)} tick={tick} ({result})");
                    routeIndex++; learnField = -1; arrivedTicks = 0; facing = 0;
                    while (resumeOnly.Contains(routeIndex)) routeIndex++;
                    continue;
                }
                if (loop.Failure != "")
                {
                    GD.Print("DISC_OPENING stop field=" + loop.FieldId + " executed=" + (IsInstanceValid(loop.DiscField) ? loop.DiscField!.Interpreter.Executed : 0) + " reason=" + loop.Failure.Split('\n')[0]);
                    await Capture("stop");
                    break;
                }
                bool window = false;
                // Story progress (campaign variable 0, the word every field's scripts test): each change, as the story moves.
                if (loop.Campaign != null && loop.Campaign.Variables.Read(0, false) is var progress && progress != lastProgress)
                { GD.Print($"DISC_OPENING progress {lastProgress}->{progress} field={loop.FieldId} tick={tick}"); lastProgress = progress; }
                // --scan-var: each scanned variable's value, at the start and on every change.
                if (loop.Campaign != null)
                    foreach (int watched in ScanVariables)
                        if (watched < 0x400 && loop.Campaign.Variables.Read(watched, false) is var watchedValue && watchedValue != watchedValues.GetValueOrDefault(watched, long.MinValue))
                        { GD.Print($"DISC_OPENING var {watched:x3} {watchedValues.GetValueOrDefault(watched, long.MinValue)}->{watchedValue} (0x{watchedValue & 0xffff:x4}) field={loop.FieldId} tick={tick}"); watchedValues[watched] = watchedValue; }
                if (IsInstanceValid(loop.DiscField))
                {
                    var view = loop.DiscField!;
                    if (view != lastView)
                    {
                        lastView = view; shown = ""; quiet = 0;
                        GD.Print($"DISC_OPENING field={view.FieldId} field_word={view.State.Control.Field:x4} entry={loop.FieldEntry} actors={view.Interpreter.Entities.Length} startup_executed={view.Interpreter.Executed} tick={tick}");
                        // Trigger quads (exits and scene floor areas) with their centers, for planning FIELD:qN steps.
                        var quads = new List<string>();
                        for (int q = 0; view.Host.TriggerBlock != null && (q + 1) * FieldInterpreter.TriggerQuadSize <= view.Host.TriggerBlock.Length; q++)
                        { var c = RouteFieldTrigger.Center(view.Host.TriggerBlock, q); quads.Add($"q{q}:({c.X},{c.Z})"); }
                        GD.Print($"DISC_OPENING quads field={view.FieldId} " + string.Join(" ", quads));
                    }
                    if (tick % actorsEvery == 0)
                    {
                        var at = new List<string>();
                        for (int actor = 0; actor < view.Interpreter.Entities.Length; actor++) if (view.Host.TryActorPosition(actor, out var q)) at.Add($"{actor}:({q.X >> 16},{q.Y >> 16},{q.Z >> 16})r={view.Host.Actor(actor).RotationX:x}/{view.Host.Actor(actor).RotationY:x}/{view.Host.Actor(actor).RotationZ:x}f4={view.Interpreter.Entities[actor].Flags4:x}@{view.Interpreter.Entities[actor].Pc:x4}");
                        GD.Print($"DISC_OPENING actors tick={tick} field={view.FieldId} " + string.Join(" ", at));
                    }
                    if (tick % 60 == 0) GD.Print($"DISC_OPENING tick={tick} field={view.FieldId} executed={view.Interpreter.Executed} player={view.Host.ControlledActor}:{(view.Host.TryActorPosition(view.Host.ControlledActor, out var me0) ? $"({me0.X >> 16},{me0.Y >> 16},{me0.Z >> 16})" : "-")} paused={loop.Paused}/{GetTree().Paused} menu={loop.DiscMenuOpen} hold={view.State.Control.PlayerHold} held=0x{view.State.Input.Buttons:x} camera mode={view.State.Camera.Mode} actor={view.State.Camera.Actor} eye={view.State.Camera.EyeDrawn.Integer} target={view.State.Camera.TargetDrawn.Integer} goal={view.State.Camera.TargetGoal.Integer} pitch={view.State.Camera.Pitch} distance={view.State.Camera.Distance} heading={view.State.Camera.Heading} area=({view.State.Camera.AreaX},{view.State.Camera.AreaZ},{view.State.Camera.AreaWidth},{view.State.Camera.AreaDepth})");
                    window = view.Host.WindowsOpen;
                    // The dialogue windows (8009c5a8 -> the window model -> the presenter): once their text has stood still for 20
                    // frames (typed out, waiting for the player), what they show, with a capture.
                    var texts = new List<string>();
                    foreach (var (index, text, box) in view.Host.OpenWindows()) texts.Add($"window{index} text=\"{text.Replace("\n", " ")}\" box=({box.X}, {box.Y})/({box.Width}, {box.Height})");
                    string now = string.Join(" | ", texts);
                    if (now != pending)
                    {
                        // A window confirmed away before its text stood still for 20 frames is still logged, with the text it
                        // had last when it closed.
                        if (pending != "" && pending != shown && !pending.Contains("text=\"\"", StringComparison.Ordinal) && now == "")
                        { shown = pending; GD.Print($"DISC_OPENING dialogue tick={tick} field={view.FieldId} {pending} (closed)"); }
                        pending = now; settled = 0;
                    }
                    else if (++settled == 20 && window && now != shown && !now.Contains("text=\"\"", StringComparison.Ordinal))
                    {
                        shown = now; GD.Print($"DISC_OPENING dialogue tick={tick} field={view.FieldId} {now}");
                        await Capture("window");
                        if (dumpField == view.FieldId) FootageDriver.Dump(GetTree().Root, tick);
                    }
                    // Where the scripts wait: a summary when the state signature has not changed for 300 frames.
                    long signature = Signature(view);
                    if (signature != lastSignature) { lastSignature = signature; quiet = 0; }
                    else if (++quiet == 300) { GD.Print($"DISC_OPENING waiting tick={tick} field={view.FieldId} window={window} {Waits(view)}"); await Capture("waiting"); }
                }
                if (discSavePlayer != null)
                {
                    bool ownsSaveInput = DiscSavePlayer.OwnsInput(loop);
                    // The call after the slots close validates the card actually written by the normal UI.
                    string? action = discSavePlayer.Step(loop);
                    if (discSavePlayer.Decision != "") throw new InvalidOperationException(discSavePlayer.Decision);
                    if (discSavePlayer.Description != discSaveDescription)
                    {
                        discSaveDescription = discSavePlayer.Description;
                        GD.Print($"DISC_OPENING disc_save tick={tick} field={loop.FieldId} {discSaveDescription}");
                    }
                    if (discSavePlayer.StopAtBoundary)
                    {
                        if (routeIndex < route.Count || skipped.Count > 0) throw new InvalidOperationException("The disc boundary arrived before the required route was complete.");
                        if (held != null) { Press(held, false); held = null; }
                        if (jumpHeld) { Press("field_jump", false); jumpHeld = false; }
                        discBoundaryReached = true; routeDoneTick = tick;
                        GD.Print($"DISC_OPENING route done tick={tick} field={loop.FieldId} progress={loop.Campaign?.Variables.Read(0, false)} disc_boundary={untilDiscChange} slot={discSavePlayer.SavedSlot + 1}");
                        await Capture("disc-change"); break; // The run ends on the seamless switch to the next disc.
                    }
                    if (ownsSaveInput)
                    {
                        if (held != null) { Press(held, false); held = null; }
                        if (jumpHeld) { Press("field_jump", false); jumpHeld = false; }
                        jumpWant = false;
                        if (action != null) Press(action, true);
                        await Step(loop);
                        if (action != null) Press(action, false);
                        continue;
                    }
                }
                if (loop.DiscMenuOpen && !loop.MainMenu.IsOpen)
                {
                    var menuField = loop.DiscField;
                    // A talk point's successful menu is the interaction's receipt. Waiting for sixty more
                    // field confirm ticks would talk to the same merchant again as soon as its menu closes.
                    int menuTalkPoint = IsInstanceValid(menuField) && routeIndex < route.Count && arrivedTicks > 0 &&
                        route[routeIndex].Field == loop.FieldId && route[routeIndex].Talk
                        ? routeIndex : -1;
                    if (held != null) { Press(held, false); held = null; }
                    if (jumpHeld) { Press("field_jump", false); jumpHeld = false; }
                    jumpWant = false;
                    var menuPlayer = new RouteBattlePlayer.DiscMenuPlayer(medicine.ToArray(), enginePilot, engineTarget, sellItem, sellKeep, armorPilot, armorTarget, framePilot, frameTarget, partyPlans, gearAccessoryPurchases.ToArray());
                    for (int frame = 0; loop.DiscMenuOpen; frame++)
                    {
                        if (frame >= 2400) throw new InvalidOperationException("The field menu did not finish within 2400 frames.");
                        string? action = menuPlayer.Step(loop);
                        if (action != null && loop.GearShop.IsOpen && frame < 2400) { var gs = loop.GearShop.State!; GD.Print($"DISC_OPENING gear_action frame={frame} action={action} pilot={gs.Pilot?.Id} options={gs.Options} selection={gs.Selection} option={gs.Option} list={(gs.List != null)} question={gs.Question?.Answer}"); }
                        if (frame == 0) { GD.Print($"DISC_OPENING menu start field={loop.FieldId} {menuPlayer.Description}"); await Capture("disc-menu"); }
                        if (menuPlayer.Decision != "") throw new InvalidOperationException(menuPlayer.Decision);
                        if (action != null) Press(action, true);
                        await Step(loop);
                        if (action != null) Press(action, false);
                        if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    }
                    menuPlayer.Finish(loop);
                    if (menuPlayer.Decision != "") throw new InvalidOperationException(menuPlayer.Decision);
                    GD.Print($"DISC_OPENING menu end field={loop.FieldId} {menuPlayer.Description}");
                    if (menuTalkPoint == routeIndex && ReferenceEquals(menuField, loop.DiscField))
                    {
                        GD.Print($"DISC_OPENING route reached field={loop.FieldId} point={routeIndex} menu_interaction=complete tick={tick}");
                        if (route[routeIndex].X < int.MinValue + 256 && routeIndex + 1 < route.Count &&
                            route[routeIndex + 1].Field == route[routeIndex].Field && route[routeIndex + 1].Talk &&
                            route[routeIndex + 1].X == route[routeIndex].X)
                            interaction.AfterMenu(menuField!.Interpreter, route[routeIndex].X - int.MinValue, contacts.Contains(routeIndex));
                        routeIndex++;
                    }
                    await Capture("disc-menu-closed"); learnField = -1; navTick = 0; arrivedTicks = facing = stuck = 0; bestDistance = double.MaxValue;
                    continue;
                }
                // A native label can be open while the player is still free to walk. Do not turn a
                // scheduled movement into an early Circle on an intermediate doorway label.
                bool scheduledPad = false, movementOwnsInput = false;
                if (IsInstanceValid(loop.DiscField) && routeIndex < route.Count &&
                    route[routeIndex].Field == loop.DiscField!.FieldId && inputWaitPoint != routeIndex)
                {
                    int step = route[routeIndex].X;
                    scheduledPad = step == PadStep;
                    bool scheduledMovement = step != SaveStep && step != PassStep && step != CameraStep;
                    movementOwnsInput = RouteDialogueReadPause.MovementOwnsInput(loop.DiscField.Host.DialogueWindows,
                        scheduledMovement, !loop.Paused && !GetTree().Paused && !loop.DiscMenuOpen &&
                        loop.DiscField.State.Control.PlayerHold == 0, interaction.Started || interaction.WaitingForPrevious ||
                        route[routeIndex].Talk && step < int.MinValue + 256, loop.DiscField.Host.PlayerControlTicked);
                }
                // Timed movement is continuous through a noncontrolling popup and its close. Ordinary
                // navigation still keeps the post-close drain before a later interaction can press Circle.
                bool movementReadsWindow = movementOwnsInput && (window || scheduledPad);
                // A window closes after the scripts/ActorFrame pass. Give its caller neutral native frames
                // to consume that close before ambient Circle can retire and re-open the same Talk in one pass.
                // This also applies after the last queued answer and to ordinary non-choice dialogue.
                if (IsInstanceValid(loop.DiscField) && answerReadPause.ObserveClosed(
                    loop.DiscField!.Host.DialogueWindows, loop.DiscField.Host.DialogueFrames) && !movementReadsWindow)
                {
                    if (held != null) { Press(held, false); held = null; }
                    if (jumpHeld) { Press("field_jump", false); jumpHeld = false; }
                    jumpWant = false; confirmAge = 0;
                    await Step(loop);
                    continue;
                }
                // Own queued choices through their confirm press. Native scripts reuse the same window record for
                // nested questions, so object identity cannot distinguish a newly opened choice from the previous one.
                FieldDialogueWindow? choiceWindow = null;
                if (IsInstanceValid(loop.DiscField))
                    foreach (var candidate in loop.DiscField!.Host.DialogueWindows.Windows)
                        if (candidate.Closing == 0 && candidate.Choice == 0 && candidate.Age == 0)
                        { choiceWindow = candidate; break; }
                if (choiceWindow != null && answers.Count > 0)
                {
                    answerReadPause.Observe(choiceWindow);
                    if (held != null) { Press(held, false); held = null; }
                    confirmAge = 0;
                    // Suppress general text advancement while the foreground choice is opening.
                    if (choiceWindow.Transition != 0)
                    {
                        await Step(loop);
                        continue;
                    }
                    // Let the native pad reader observe the release before a fresh row-zero confirm.
                    await Step(loop, 4);
                    int answer = answers.Peek();
                    if (answer >= choiceWindow.ChoiceCount) throw new ArgumentException($"Choice row {answer} exceeds {choiceWindow.ChoiceCount} answers in field {loop.FieldId}.");
                    for (int attempts = 0; choiceWindow.ChoiceCursor != answer && attempts < choiceWindow.ChoiceCount; attempts++) await Tap(loop, "ui_down");
                    if (choiceWindow.ChoiceCursor != answer) throw new InvalidOperationException($"Dialogue cursor did not reach row {answer} in field {loop.FieldId}.");
                    GD.Print($"DISC_OPENING choice field={loop.FieldId} row={answer} tick={tick}");
                    choicePoint = routeIndex;
                    await Tap(loop, "ui_accept");
                    answers.Dequeue();
                    continue;
                }
                if (answers.Count > 0 && !movementReadsWindow && IsInstanceValid(loop.DiscField))
                {
                    FieldDialogueWindow? foreground = null;
                    foreach (var candidate in loop.DiscField!.Host.DialogueWindows.Windows)
                        if (candidate.Closing == 0 && candidate.Age == 0) { foreground = candidate; break; }
                    int reading = answerReadPause.Observe(foreground);
                    if (reading != 0)
                    {
                        if (held != null) { Press(held, false); held = null; }
                        if (jumpHeld) { Press("field_jump", false); jumpHeld = false; }
                        confirmAge = 0;
                        await Step(loop, reading == 2 ? Math.Max(2, loop.DiscField!.FrameVblanks) * 2 : 1);
                        continue;
                    }
                }
                // FIELD:keys after a held talk: the script reads the pad itself, so the keys go in while no window is open.
                if (IsInstanceValid(loop.DiscField) && routeIndex + 1 < route.Count && route[routeIndex + 1].X == KeysStep && !keysPressed.Contains(routeIndex + 1) &&
                    route[routeIndex].Field == loop.FieldId && route[routeIndex + 1].Field == loop.FieldId && loop.DiscField!.State.Control.PlayerHold != 0 &&
                    !loop.Paused && !loop.DiscMenuOpen && (choiceWindow == null || answers.Count == 0))
                {
                    bool open = false;
                    foreach (var candidate in loop.DiscField.Host.DialogueWindows.Windows) if (candidate.Closing == 0 && candidate.Age == 0) open = true;
                    if (!open && interaction.Started)
                    {
                        if (held != null) { Press(held, false); held = null; }
                        if (jumpHeld) { Press("field_jump", false); jumpHeld = false; }
                        jumpWant = false; confirmAge = 0;
                        await Step(loop, 20);
                        foreach (string key in routeKeys[routeIndex + 1])
                        {
                            Press(key, true); await Step(loop, 6); Press(key, false); await Step(loop, 44);
                            GD.Print($"DISC_OPENING route key field={loop.FieldId} point={routeIndex + 1} key={key} tick={tick}");
                        }
                        keysPressed.Add(routeIndex + 1);
                        continue;
                    }
                    if (!open) { confirmAge = 0; await Step(loop); continue; }
                }
                // The player: tap confirm while a window is up (two frames down, then up), else follow the walk schedule.
                string? want = null; bool plannedPad = false;
                // A player taps confirm through windows and scenes that wait for a button; with control and a walk
                // schedule, the schedule's direction is held instead.
                bool onMap = !IsInstanceValid(loop.DiscField) && IsInstanceValid(loop.WorldMapView) && loop.WorldMapView!.Tasks != null;
                bool control = (!window || movementOwnsInput) && !loop.Paused && !GetTree().Paused && !loop.DiscMenuOpen &&
                    (IsInstanceValid(loop.DiscField) && loop.DiscField!.State.Control.PlayerHold == 0 || onMap);
                // A scene took control away: the camera may have turned, so the player learns the buttons again.
                if (!control && IsInstanceValid(loop.DiscField) && loop.DiscField!.State.Control.PlayerHold != 0)
                {
                    learnField = -1;
                    // A navigation wait raised in the frames before a scene took control is not the player's last word:
                    // once the scene ends the step is planned again (otherwise the scene's dialogue is never confirmed).
                    inputWaitPoint = -1;
                }
                bool walking = control && walk.Count > 0 && inputWaitPoint != routeIndex;
                // Between battles a player eats from the bag what the main menu's Items can use on the field (Hob-Jerky and
                // the like: availability 0x80, HP flag 0x8000) once the leader is under three quarters of its HP: the menu button, Items, the
                // stack, confirm twice, confirm on the member, then cancel out (MenuHeal).
                // --dump-merchants: once, every item merchant's stock with what an equipment row gives and who wears it.
                if (control && DumpMerchants && !merchantsDumped)
                {
                    merchantsDumped = true; var catalogs = DiscMenuCatalogs.For(loop.Disc); var menuCatalog = catalogs.MainMenu;
                    for (int m = 0; m < catalogs.Merchants.Length; m++)
                    {
                        var rows = new List<string>();
                        foreach (var entry in catalogs.Merchants[m].Stock)
                        {
                            int category = entry.Item >> 8, id = entry.Item & 255;
                            string what = category switch
                            {
                                0 when id < menuCatalog.Items.Length => menuCatalog.Items[id].Name,
                                1 when id < menuCatalog.Equipment.Weapons.Length => $"{menuCatalog.Equipment.Weapons[id].Name}/pow{menuCatalog.Equipment.Weapons[id].Power}/mask{menuCatalog.Equipment.Weapons[id].Mask:x}",
                                2 when id < menuCatalog.Equipment.Accessories.Length => $"{menuCatalog.Equipment.Accessories[id].Name}/arm{menuCatalog.Equipment.Accessories[id].Armour}/eff{menuCatalog.Equipment.Accessories[id].Effect}:{menuCatalog.Equipment.Accessories[id].Value}/amt{menuCatalog.Equipment.Accessories[id].Amount}:{menuCatalog.Equipment.Accessories[id].Select:x}/grp{menuCatalog.Equipment.Accessories[id].Group:x}/mask{menuCatalog.Equipment.Accessories[id].Mask:x}",
                                _ => "?"
                            };
                            rows.Add($"{category}:{id}={what}@{entry.Price}");
                        }
                        if (rows.Count > 0) GD.Print($"DISC_OPENING merchant {m}: {string.Join(" | ", rows)}");
                    }
                    var worn = new List<string>();
                    for (int a = 1; a < menuCatalog.Equipment.Accessories.Length; a++) { var acc = menuCatalog.Equipment.Accessories[a]; if (acc.Name != "") worn.Add($"{a}={acc.Name}/arm{acc.Armour}/grp{acc.Group:x}/mask{acc.Mask:x}"); }
                    GD.Print($"DISC_OPENING accessories {string.Join(" | ", worn)}");
                    GD.Print($"DISC_OPENING gold={loop.Campaign?.Gold}");
                    // Which actor of which field opens each merchant: fe 59 with an immediate operand (bit 15) in its scanScript.
                    for (int scanField = 0; scanField < 800; scanField++)
                    {
                        Xeno.Disc.FieldArchive scanArchive;
                        try { scanArchive = Xeno.Disc.FieldArchive.Load(loop.Disc, scanField); } catch { continue; }
                        Xeno.Field.FieldScript scanScript;
                        try { scanScript = new Xeno.Field.FieldScript(scanArchive.Script); } catch { continue; }
                        var scanCode = scanScript.Code.Span; var scanFound = new List<string>();
                        for (int scanPc = 0; scanPc + 3 < scanCode.Length; scanPc++)
                        {
                            if (scanCode[scanPc] != 0xfe || scanCode[scanPc + 1] != 0x59) continue;
                            int scanWord = scanCode[scanPc + 2] | scanCode[scanPc + 3] << 8; if ((scanWord & 0x8000) == 0) continue;
                            int scanOwner = -1, scanOwnerEntry = -1;
                            for (int scanActor = 0; scanActor < scanScript.ActorCount; scanActor++) for (int scanSlot = 0; scanSlot < Xeno.Field.FieldScript.SlotsPerActor; scanSlot++) { int scanEntry = scanScript.Entry(scanActor, scanSlot); if (scanEntry <= scanPc && scanEntry > scanOwnerEntry) { scanOwnerEntry = scanEntry; scanOwner = scanActor; } }
                            scanFound.Add($"a{scanOwner}:m{scanWord & 0xff}");
                        }
                        if (scanFound.Count > 0) GD.Print($"DISC_OPENING merchant_actors field={scanField} {string.Join(" ", scanFound)}");
                    }
                }
                // --scan-progress=LO:HI: once, every field script's tests (02 var0 const ctrl) and stores (35 var0 const ctrl) of
                // story progress (variable 0) against a constant in LO..HI, with the owning actor and slot, then how often
                // each constant is tested against it across all fields.
                if (control && ScanProgress is { } progressRange && !progressScanned)
                {
                    progressScanned = true; int scannedFields = 0; var seen = new SortedDictionary<int, int>();
                    for (int scanField = 0; scanField < 800; scanField++)
                    {
                        Xeno.Disc.FieldArchive scanArchive;
                        try { scanArchive = Xeno.Disc.FieldArchive.Load(loop.Disc, scanField); } catch { continue; }
                        Xeno.Field.FieldScript scanScript;
                        try { scanScript = new Xeno.Field.FieldScript(scanArchive.Script); } catch { continue; }
                        scannedFields++; var scanCode = scanScript.Code.Span; var scanFound = new List<string>();
                        for (int scanPc = 0; scanPc + 5 < scanCode.Length; scanPc++)
                        {
                            byte op = scanCode[scanPc]; if (op != 0x02 && op != 0x35 || scanCode[scanPc + 1] != 0 || scanCode[scanPc + 2] != 0) continue;
                            int scanControl = scanCode[scanPc + 5], scanValue = (short)(scanCode[scanPc + 3] | scanCode[scanPc + 4] << 8);
                            if (op == 0x02 && (scanControl & 0xf0) != 0x40 || op == 0x35 && (scanControl & 0x40) == 0) continue;
                            if (op == 0x02) seen[scanValue] = seen.GetValueOrDefault(scanValue) + 1;
                            if (scanValue < progressRange.Lo || scanValue > progressRange.Hi) continue;
                            int scanOwner = -1, scanOwnerSlot = -1, scanOwnerEntry = -1;
                            for (int scanActor = 0; scanActor < scanScript.ActorCount; scanActor++) for (int scanSlot = 0; scanSlot < Xeno.Field.FieldScript.SlotsPerActor; scanSlot++) { int scanEntry = scanScript.Entry(scanActor, scanSlot); if (scanEntry <= scanPc && scanEntry > scanOwnerEntry) { scanOwnerEntry = scanEntry; scanOwner = scanActor; scanOwnerSlot = scanSlot; } }
                            string what = op == 0x35 ? "set" : (scanControl & 0xf) switch { 0 => "==", 1 => "!=", 2 => ">", 3 => "<", 4 => ">=", 5 => "<=", _ => $"c{scanControl & 0xf}" };
                            scanFound.Add($"a{scanOwner}s{scanOwnerSlot}@{scanPc:x4}:{what}{scanValue}");
                        }
                        if (scanFound.Count > 0) GD.Print($"DISC_OPENING progress_refs field={scanField} {string.Join(" ", scanFound)}");
                    }
                    GD.Print($"DISC_OPENING progress_scan fields={scannedFields} tests=" + string.Join(" ", seen.Select(kv => $"{kv.Key}x{kv.Value}")));
                    // --scan-bytes=HEX[,HEX]: every field script offset holding those bytes, with the owning actor and slot.
                    foreach (var pattern in ScanBytes)
                        for (int bytesField = 0; bytesField < 800; bytesField++)
                        {
                            Xeno.Field.FieldScript bytesScript;
                            try { bytesScript = new Xeno.Field.FieldScript(Xeno.Disc.FieldArchive.Load(loop.Disc, bytesField).Script); } catch { continue; }
                            var bytesCode = bytesScript.Code.Span; var bytesFound = new List<string>();
                            for (int at = bytesCode.IndexOf(pattern); at >= 0; at = bytesCode[(at + 1)..].IndexOf(pattern) is var more && more >= 0 ? at + 1 + more : -1)
                            {
                                int owner = -1, ownerSlot = -1, ownerEntry = -1;
                                for (int actor = 0; actor < bytesScript.ActorCount; actor++) for (int slot = 0; slot < Xeno.Field.FieldScript.SlotsPerActor; slot++) { int entry = bytesScript.Entry(actor, slot); if (entry <= at && entry > ownerEntry) { ownerEntry = entry; owner = actor; ownerSlot = slot; } }
                                bytesFound.Add($"a{owner}s{ownerSlot}@{at:x4}");
                            }
                            if (bytesFound.Count > 0) GD.Print($"DISC_OPENING bytes {Convert.ToHexString(pattern)} field={bytesField} {string.Join(" ", bytesFound)}");
                        }
                    // --dump-script=FIELD:ACTOR[,ACTOR]: those actors' slots as decoded instructions (pc, opcode, operand bytes,
                    // the opcode's note), each slot up to the next slot's entry or 1500 instructions.
                    foreach (var (dumpScriptField, dumpScriptActor) in DumpScripts)
                    {
                        Xeno.Field.FieldScript dumpScript;
                        try { dumpScript = new Xeno.Field.FieldScript(Xeno.Disc.FieldArchive.Load(loop.Disc, dumpScriptField).Script); } catch (Exception failure) { GD.Print($"DISC_OPENING script field={dumpScriptField} unreadable: {failure.Message}"); continue; }
                        var dumpCode = dumpScript.Code.Span; var entries = new SortedSet<int>();
                        for (int actor = 0; actor < dumpScript.ActorCount; actor++) for (int slot = 0; slot < Xeno.Field.FieldScript.SlotsPerActor; slot++) entries.Add(dumpScript.Entry(actor, slot));
                        for (int slot = 0; slot < Xeno.Field.FieldScript.SlotsPerActor; slot++)
                        {
                            int pc = dumpScript.Entry(dumpScriptActor, slot);
                            if (slot > 0 && pc == dumpScript.Entry(dumpScriptActor, 0)) continue;
                            int end = entries.GetViewBetween(pc + 1, int.MaxValue).Min is var next && next > pc ? next : dumpCode.Length;
                            GD.Print($"DISC_OPENING script field={dumpScriptField} a{dumpScriptActor}s{slot} @{pc:x4}..{end:x4}");
                            for (int count = 0; count < 1500 && pc < end && pc < dumpCode.Length; count++)
                            {
                                Xeno.Field.FieldInstruction instruction;
                                try { instruction = Xeno.Field.FieldOpcodes.Decode(dumpCode, pc); } catch (Exception failure) { GD.Print($"DISC_OPENING script   {pc:x4} ?? {failure.Message.Split('\n')[0]}"); break; }
                                string bytes = Convert.ToHexString(dumpCode.Slice(pc, Math.Min(instruction.Length, dumpCode.Length - pc)));
                                string note = instruction.Opcode.Note.Length > 60 ? instruction.Opcode.Note[..60] : instruction.Opcode.Note;
                                GD.Print($"DISC_OPENING script   {pc:x4} {instruction.Opcode.Name} {bytes} {instruction.Opcode.Flow} {note}");
                                pc = instruction.Next;
                            }
                        }
                    }
                    // --scan-var=0xNNN[,...]: every test (02), store/arithmetic (35..3f) and packed bit set/clear (fe 0a / fe 0b) of
                    // those variables in every field, with the owning actor and slot.
                    foreach (int variable in ScanVariables)
                        for (int scanField = 0; scanField < 800; scanField++)
                        {
                            Xeno.Field.FieldScript varScript;
                            try { varScript = new Xeno.Field.FieldScript(Xeno.Disc.FieldArchive.Load(loop.Disc, scanField).Script); } catch { continue; }
                            var varCode = varScript.Code.Span; var varFound = new List<string>();
                            for (int pc = 0; pc + 5 < varCode.Length; pc++)
                            {
                                byte op = varCode[pc]; string? what = null;
                                if ((op == 0x02 || op >= 0x35 && op <= 0x3f) && (varCode[pc + 1] | varCode[pc + 2] << 8) == variable)
                                    what = op == 0x02 ? $"if{varCode[pc + 5]:x2}:{(short)(varCode[pc + 3] | varCode[pc + 4] << 8)}" : $"op{op:x2}:{(short)(varCode[pc + 3] | varCode[pc + 4] << 8)}";
                                else if (op == 0xfe && (varCode[pc + 1] == 0x0a || varCode[pc + 1] == 0x0b) && (varCode[pc + 2] | varCode[pc + 3] << 8) >> 4 == variable)
                                    what = $"{(varCode[pc + 1] == 0x0a ? "setbit" : "clrbit")}{(varCode[pc + 2] & 15)}";
                                if (what == null) continue;
                                int owner = -1, ownerSlot = -1, ownerEntry = -1;
                                for (int actor = 0; actor < varScript.ActorCount; actor++) for (int slot = 0; slot < Xeno.Field.FieldScript.SlotsPerActor; slot++) { int entry = varScript.Entry(actor, slot); if (entry <= pc && entry > ownerEntry) { ownerEntry = entry; owner = actor; ownerSlot = slot; } }
                                varFound.Add($"a{owner}s{ownerSlot}@{pc:x4}:{what}");
                            }
                            if (varFound.Count > 0) GD.Print($"DISC_OPENING var_refs var={variable:x3} field={scanField} {string.Join(" ", varFound)}");
                        }
                }
                // --gear-equip: a planned Gear accessory the bank now holds is fitted through the main menu's Gear / Equip.
                if (control && !window && !onMap && gearEquipPlan.Count > 0 && learnField == loop.FieldId && !loop.DiscField!.State.MenuDisabled && loop.Campaign is { } equipCampaign &&
                    gearEquipPlan.FindIndex(plan => equipCampaign.Inventory.Quantity(4 << 8 | plan.Item) > 0 && equipCampaign.Roster.Active.Any(member => member.Id == plan.Pilot && member.Gear.Id >= 0)) is int equipIndex and >= 0)
                {
                    if (held != null) { Press(held, false); held = null; }
                    var plan = gearEquipPlan[equipIndex]; gearEquipPlan.RemoveAt(equipIndex);
                    string fitted = await MenuGearEquip(loop, plan.Pilot, plan.Slot, plan.Item);
                    var pilotGear = equipCampaign.Roster.Get(plan.Pilot).Gear;
                    GD.Print($"DISC_OPENING gear_equip pilot={plan.Pilot} slot={plan.Slot} item={plan.Item} result={fitted} accessories={string.Join(',', pilotGear.Accessories)} special_options={pilotGear.SpecialOptions} command_flags=0x{equipCampaign.Roster.Get(plan.Pilot).GearCommandFlags:x4} tick={tick}");
                    if (pilotGear.Accessories[plan.Slot] != plan.Item) throw new InvalidOperationException($"The Gear Equip screen did not fit accessory {plan.Item} to pilot {plan.Pilot} slot {plan.Slot}: {fitted}");
                    continue;
                }
                // --auto-equip: once, at the first field control, the party wears the best gear it carries.
                if (control && !window && !onMap && AutoEquip && !autoEquipped && learnField == loop.FieldId && !loop.DiscField!.State.MenuDisabled)
                {
                    if (held != null) { Press(held, false); held = null; }
                    autoEquipped = true; await MenuEquipBest(loop);
                    continue;
                }
                if (control && !window && !onMap && routeIndex < route.Count && route[routeIndex].X == EtherStep && route[routeIndex].Field == loop.FieldId)
                {
                    if (held != null) { Press(held, false); held = null; }
                    if (tick < etherRetry) { await Step(loop); continue; }
                    bool opened = !loop.DiscField!.State.MenuDisabled;
                    for (int slot = 0; slot < 3 && opened; slot++)
                        if (loop.Campaign?.PartyRecord(slot) is { MaxHp: > 0 } member && member.Ep < member.MaxEp)
                        {
                            long before = member.Ep; string used = await MenuHeal(loop, member, slot, ether: true);
                            GD.Print($"DISC_OPENING menu_ep tick={tick} field={loop.FieldId} slot={slot} character={member.Id} {used} ep={before}->{member.Ep}/{member.MaxEp}");
                            if (used == "menu did not open") { opened = false; break; }
                        }
                    // ... and HP for anyone under 90% (MenuHeal's own stop), so the fight starts full.
                    for (int slot = 0; slot < 3 && opened; slot++)
                        if (loop.Campaign?.PartyRecord(slot) is { MaxHp: > 0, Hp: > 0 } member && member.Hp * 10 < member.MaxHp * 9)
                        {
                            long before = member.Hp; string used = await MenuHeal(loop, member, slot);
                            GD.Print($"DISC_OPENING menu_heal tick={tick} field={loop.FieldId} slot={slot} {used} hp={before}->{member.Hp}/{member.MaxHp}");
                            if (used == "menu did not open") { opened = false; break; }
                        }
                    // The menu button is refused while the field's script holds it (a scene): the player tries again a moment later.
                    if (!opened && ++etherTries < 30) { etherRetry = tick + 120; continue; }
                    etherTries = 0; etherRetry = 0; routeIndex++;
                    continue;
                }
                // While a grind step runs (it leaves the buttons unlearned after each battle) the player still cures between fights,
                // HP as above and, when a member is under a quarter of its EP, EP from the bag (the grind's Ethers are its
                // answer to foes that shrug off blows).
                if (control && !window && !onMap && heals && !plannedSave && grindPoint == routeIndex && !loop.DiscField!.State.MenuDisabled && tick >= etherRetry)
                {
                    for (int slot = 0; slot < 3; slot++)
                        if (loop.Campaign?.PartyRecord(slot) is { MaxHp: > 0, Hp: > 0 } member && member.Ep * 4 < member.MaxEp)
                        {
                            if (held != null) { Press(held, false); held = null; }
                            long before = member.Ep; string used = await MenuHeal(loop, member, slot, ether: true);
                            GD.Print($"DISC_OPENING menu_ep tick={tick} field={loop.FieldId} slot={slot} character={member.Id} {used} ep={before}->{member.Ep}/{member.MaxEp}");
                            if (member.Ep * 4 < member.MaxEp) { etherRetry = tick + 3600; break; }
                        }
                }
                if (control && !window && !onMap && heals && !plannedSave && (learnField == loop.FieldId || grindPoint == routeIndex) && !loop.DiscField!.State.MenuDisabled && LowestMember(loop, out int healSlot) is { } leader && leader.Hp * 4 < leader.MaxHp * 3 && tick >= healRetry)
                {
                    if (held != null) { Press(held, false); held = null; }
                    long before = leader.Hp; string used = await MenuHeal(loop, leader, healSlot);
                    GD.Print($"DISC_OPENING menu_heal tick={tick} field={loop.FieldId} slot={healSlot} {used} hp={before}->{leader.Hp}/{leader.MaxHp}");
                    healRetry = leader.Hp * 4 < leader.MaxHp * 3 ? tick + 3600 : 0;
                    continue;
                }
                // --model-surfaces: once per field, every actor that is a model surface (+4 0x80, 80083288) with the area its
                // polygons cover (a 16-unit grid around it) and its top's range, for the route planning tools.
                if (control && modelSurfaces && IsInstanceValid(loop.DiscField) && (surfacedFields.Add(loop.DiscField!.FieldId) || (modelSurfacesEvery > 0 && tick % modelSurfacesEvery == 0)))
                {
                    var mv = loop.DiscField!;
                    for (int a = 0; a < mv.Interpreter.Entities.Length; a++)
                    {
                        var e = mv.Interpreter.Entities[a];
                        if ((e.Flags4 & 0x80) == 0 || !mv.Host.TryActorPosition(a, out var ap)) continue;
                        int cx = ap.X >> 16, cz = ap.Z >> 16, minX = int.MaxValue, maxX = int.MinValue, minZ = int.MaxValue, maxZ = int.MinValue, lo = int.MaxValue, hi = int.MinValue, hits = 0;
                        var cells = new List<string>();
                        for (int gx = cx - 1024; gx <= cx + 1024; gx += 16)
                            for (int gz = cz - 1024; gz <= cz + 1024; gz += 16)
                            {
                                bool on; int t;
                                try { on = mv.Interpreter.ModelSurface(a, gx, gz, out t, out _, recordScratch: false); } catch { on = false; t = 0; }
                                if (!on) continue;
                                hits++; minX = Math.Min(minX, gx); maxX = Math.Max(maxX, gx); minZ = Math.Min(minZ, gz); maxZ = Math.Max(maxZ, gz); lo = Math.Min(lo, t); hi = Math.Max(hi, t);
                                if (gx % (modelSurfacesEvery > 0 ? 32 : 64) == 0 && gz % (modelSurfacesEvery > 0 ? 32 : 64) == 0) cells.Add($"{gx},{gz},{t}");
                            }
                        GD.Print($"DISC_OPENING model_surface tick={tick} field={mv.FieldId} actor={a} rot=({mv.Host.Actor(a).RotationX:x},{mv.Host.Actor(a).RotationY:x},{mv.Host.Actor(a).RotationZ:x}) at=({cx},{ap.Y >> 16},{cz}) f0={e.Flags0:x} f4={e.Flags4:x} hits={hits} x={minX}..{maxX} z={minZ}..{maxZ} top={lo}..{hi} cells={string.Join(";", cells)}");
                    }
                }
                if (control && materialDump != "" && IsInstanceValid(loop.DiscField) && loop.DiscField!.Host.Walkmesh is { } liveMesh && dumpedFields.Add(loop.DiscField.FieldId))
                {
                    System.IO.Directory.CreateDirectory(materialDump);
                    System.IO.File.WriteAllText(System.IO.Path.Combine(materialDump, $"f{loop.DiscField.FieldId}-materials.txt"), string.Join(" ", System.Linq.Enumerable.Select(liveMesh.Materials, m => m.ToString())));
                    GD.Print($"DISC_OPENING materials dumped field={loop.DiscField.FieldId} tick={tick}");
                }
                if (control && routeIndex < route.Count && inputWaitPoint != routeIndex && route[routeIndex].X != PassStep)
                {
                    if (interaction.Started || interaction.WaitingForPrevious) { want = null; jumpWant = false; goto RouteInputChosen; }
                    // The scene the player walks: a disc field (the controlled actor), or the world map (field 0x400: the party's
                    // map position, 4096 to a unit, the world-map owner's).
                    var view = IsInstanceValid(loop.DiscField) ? loop.DiscField : null; int field = view?.FieldId ?? TitleLoop.WorldMapField;
                    Fixed3 me = default; bool located = view != null ? view.Host.TryActorPosition(view.Host.ControlledActor, out me)
                        : loop.WorldMapView!.State?.WorldMap is { } map && (me = new Fixed3((int)(map.X * 16L), 0, (int)(map.Z * 16L))) == me;
                    if (route[routeIndex].Field == field && route[routeIndex].X == GrindStep && view != null && located)
                    {
                        var grind = grinds[routeIndex]; var members = loop.Campaign!.Roster.Active.ToArray();
                        int lowest = members.Length == 0 ? 0 : members.Min(member => member.Level);
                        string levels = string.Join(" ", members.Select(member => $"{member.Id}:{member.Level}:{member.PhysicalExp}"));
                        if (grindPoint != routeIndex)
                        {
                            grindPoint = routeIndex; grindStart = tick; grindVictoriesAt = victories; grindHeading = grind.Heading; grindLeft = grind.Swing; grindPhase = 0; grindHome = grindFrom = me;
                            grindEscape = (RouteBattlePlayer.EscapeAll, RouteBattlePlayer.EscapeAllGear); RouteBattlePlayer.EscapeAll = RouteBattlePlayer.EscapeAllGear = false; RouteBattlePlayer.Grinding = true;
                            GD.Print($"DISC_OPENING grind start field={field} point={routeIndex} target={(grind.Level > 0 ? $"level {grind.Level}" : $"{grind.Wins} wins")} levels={levels} gold={loop.Campaign.Gold} at=({me.X >> 16},{me.Z >> 16}) tick={tick}");
                        }
                        int medicineLeft = grindMinMedicine > 0 ? HpMedicine(loop) : int.MaxValue;
                        if ((grind.Level > 0 ? lowest >= grind.Level : victories - grindVictoriesAt >= grind.Wins) || medicineLeft < grindMinMedicine)
                        {
                            (RouteBattlePlayer.EscapeAll, RouteBattlePlayer.EscapeAllGear) = grindEscape; RouteBattlePlayer.Grinding = false;
                            GD.Print($"DISC_OPENING grind done field={field} point={routeIndex} victories={victories - grindVictoriesAt} levels={levels} gold={loop.Campaign.Gold} ticks={tick - grindStart} tick={tick}" + (medicineLeft < grindMinMedicine ? $" medicine={medicineLeft}<{grindMinMedicine}" : ""));
                            routeIndex++; grindPoint = -1; navTick = 0; arrivedTicks = facing = stuck = 0; bestDistance = double.MaxValue; plannedPad = true; walking = false;
                            goto RouteInputChosen;
                        }
                        if (tick - grindStart > grind.MaxTicks)
                            throw new InvalidOperationException($"Grind at field {field} point {routeIndex} passed its {grind.MaxTicks}-tick limit: levels {levels}, {victories - grindVictoriesAt} victories.");
                        static double Apart(Fixed3 a, Fixed3 b) => Math.Sqrt(Math.Pow((a.X >> 16) - (b.X >> 16), 2) + Math.Pow((a.Z >> 16) - (b.Z >> 16), 2));
                        static int HeadingTo(Fixed3 from, int x, int z) => (int)Math.Round(Math.Atan2(-(z - (from.Z >> 16)), x - (from.X >> 16)) * 2048 / Math.PI) & 0xfff;
                        if (grind.Point is { } far)
                        {
                            // Between the start and the point: phase 0 walks to the point, phase 1 back to the start. A leg that
                            // does not arrive within six swings turns back, so a blocked line cannot hold the route forever.
                            var goal = grindPhase == 0 ? new Fixed3(far.X << 16, 0, far.Z << 16) : grindHome;
                            if (Apart(me, goal) < 24 || --grindLeft <= -5 * grind.Swing)
                            {
                                if (grindLeft <= -5 * grind.Swing) GD.Print($"DISC_OPENING grind leg did not arrive field={field} point={routeIndex} at=({me.X >> 16},{me.Z >> 16}) goal=({goal.X >> 16},{goal.Z >> 16}) tick={tick}");
                                grindPhase ^= 1; grindLeft = grind.Swing; goal = grindPhase == 0 ? new Fixed3(far.X << 16, 0, far.Z << 16) : grindHome;
                            }
                            if (jumpHeld) { Press("field_jump", false); jumpHeld = false; }
                            int aim = HeadingTo(me, goal.X >> 16, goal.Z >> 16);
                            want = HeadingButton(view, aim); jumpWant = false; plannedPad = true; walking = false;
                            if (tick % 600 == 0) GD.Print($"DISC_OPENING grind field={field} point={routeIndex} victories={victories - grindVictoriesAt} levels={levels} heading={aim:x} at=({me.X >> 16},{me.Z >> 16}) encounters={view.Host.Encounters.Period}/{view.Host.Encounters.Count} tick={tick}");
                            goto RouteInputChosen;
                        }
                        // Out along the heading for the swing, then back to the start; a swing that did not move turns the next.
                        if (--grindLeft <= 0 || grindPhase == 1 && Apart(me, grindHome) < 24)
                        {
                            if (grindPhase == 0) { grindHeading = (grindHeading + (Apart(me, grindFrom) >= 16 ? 0x800 : 0x200)) & 0xfff; grindPhase = 1; grindLeft = grind.Swing * 2; }
                            else { grindPhase = 0; grindLeft = grind.Swing; grindFrom = me; }
                        }
                        int toward = grindPhase == 0 ? grindHeading
                            : (int)Math.Round(Math.Atan2(-((grindHome.Z >> 16) - (me.Z >> 16)), (grindHome.X >> 16) - (me.X >> 16)) * 2048 / Math.PI) & 0xfff;
                        if (jumpHeld) { Press("field_jump", false); jumpHeld = false; }
                        want = HeadingButton(view, toward); jumpWant = false; plannedPad = true; walking = false;
                        if (tick % 600 == 0) GD.Print($"DISC_OPENING grind field={field} point={routeIndex} victories={victories - grindVictoriesAt} levels={levels} heading={toward:x} at=({me.X >> 16},{me.Z >> 16}) encounters={view.Host.Encounters.Period}/{view.Host.Encounters.Count} tick={tick}");
                        goto RouteInputChosen;
                    }
                    if (route[routeIndex].Field == field && route[routeIndex].X == PadStep)
                    {
                        var command = routePads[routeIndex];
                        string? action = command.Action;
                        if (command.Heading is { } heading)
                        {
                            string direction;
                            if (view != null) direction = HeadingButton(view, heading);
                            else
                            {
                                var worldOwner = loop.WorldMapView?.State?.WorldMap ?? throw new InvalidOperationException("World-heading steps require the live map owner.");
                                direction = RouteWorldMapHeading.Button(worldOwner.Package.Controls ?? throw new InvalidOperationException("The map has no native control rules."),
                                    (worldOwner.Camera ?? throw new InvalidOperationException("The map camera has not started.")).Yaw, heading);
                            }
                            action = direction + (action == null ? "" : "+" + action);
                        }
                        if (padPoint != routeIndex)
                        {
                            padPoint = routeIndex; padLeft = command.Ticks;
                            GD.Print($"DISC_OPENING route pad start field={field} point={routeIndex} action={action ?? "none"} heading={command.Heading?.ToString("x") ?? "pad"} ticks={padLeft} frame_vblanks={view?.FrameVblanks} tick={tick}");
                        }
                        if (jumpHeld) { Press("field_jump", false); jumpHeld = false; }
                        jumpWant = false; want = action; plannedPad = true; walking = false;
                        bool watched = false;
                        if (padUntil.TryGetValue(routeIndex, out var until) && view != null && view.Host.TryActorPosition(until.Actor, out var watchedAt))
                        {
                            int coordinate = (until.Axis == 'x' ? watchedAt.X : until.Axis == 'y' ? watchedAt.Y : watchedAt.Z) >> 16;   // y: the feet (up is negative)
                            if (until.Less ? coordinate < until.Value : coordinate > until.Value)
                            {
                                watched = true;
                                GD.Print($"DISC_OPENING route pad watched field={field} point={routeIndex} actor={until.Actor} {until.Axis}={coordinate} tick={tick}");
                            }
                        }
                        if (padNear.TryGetValue(routeIndex, out var near) && view != null && view.Host.TryActorPosition(near.Actor, out var nearAt))
                        {
                            long ndx = (nearAt.X >> 16) - near.X, ndz = (nearAt.Z >> 16) - near.Z;
                            if (ndx * ndx + ndz * ndz <= (long)near.Tolerance * near.Tolerance)
                            {
                                watched = true;
                                GD.Print($"DISC_OPENING route pad watched field={field} point={routeIndex} actor={near.Actor} at=({nearAt.X >> 16},{nearAt.Y >> 16},{nearAt.Z >> 16}) near=({near.X},{near.Z}) tick={tick}");
                            }
                        }
                        if (padOn.TryGetValue(routeIndex, out var on) && view != null && (uint)on.Actor < (uint)view.Interpreter.Entities.Length &&
                            (view.Interpreter.Entities[on.Actor].Flags4 & 0x80) != 0 && view.Interpreter.ModelSurface(on.Actor, on.X, on.Z, out int onTop, out _, recordScratch: false))
                        {
                            watched = true;
                            GD.Print($"DISC_OPENING route pad watched field={field} point={routeIndex} actor={on.Actor} on=({on.X},{on.Z}) top={onTop} tick={tick}");
                        }
                        if (padPc.TryGetValue(routeIndex, out var pcWait) && view != null && (uint)pcWait.Actor < (uint)view.Interpreter.Entities.Length
                            && PcArrived(view.Interpreter.Entities[pcWait.Actor].Current.Pc == pcWait.Pc, routeIndex))
                        {
                            watched = true;
                            GD.Print($"DISC_OPENING route pad watched field={field} point={routeIndex} actor={pcWait.Actor} pc={pcWait.Pc:x4} tick={tick}");
                        }
                        if (watched || --padLeft == 0)
                        {
                            GD.Print($"DISC_OPENING route pad applied field={field} point={routeIndex} ticks={command.Ticks} tick={tick}");
                            routeIndex++; padPoint = -1; navTick = 0; arrivedTicks = facing = stuck = 0; bestDistance = double.MaxValue;
                        }
                        goto RouteInputChosen;
                    }
                    if (route[routeIndex].Field == field && route[routeIndex].X == CameraStep)
                    {
                        if (held != null) { Press(held, false); held = null; }
                        int turns = route[routeIndex].Z; string button = turns > 0 ? "field_camera_right" : "field_camera_left";
                        for (int turn = 0; turn < Math.Abs(turns); turn++) { Press(button, true); await Step(loop, 8); Press(button, false); await Step(loop, 40); }
                        GD.Print($"DISC_OPENING route camera field={field} turns={turns} tick={tick} heading={view?.State.Camera.Heading}");
                        routeIndex++; learnField = -1; continue;
                    }
                    if (route[routeIndex].Field == field && route[routeIndex].X == KeysStep)
                    {
                        if (!keysPressed.Contains(routeIndex)) throw new InvalidOperationException($"Route keys step {routeIndex} in field {field} was reached without its talk holding the player.");
                        routeIndex++; continue;
                    }
                    if (route[routeIndex].Field == field && route[routeIndex].X == SpeedStep)
                    {
                        if (held != null) { Press(held, false); held = null; }
                        run = route[routeIndex].Z != 0; dash = route[routeIndex].Z == 2;
                        routeIndex++; GD.Print($"DISC_OPENING route speed {(dash ? "dash" : run ? "run" : "walk")} field={field} tick={tick}"); continue;
                    }
                    if (route[routeIndex].Field == field && route[routeIndex].X is NavStep or DirectStep)
                    {
                        navigate = route[routeIndex].X == NavStep; NavJump = NavWait = false; navAim = null; navTick = 0;
                        routeIndex++; GD.Print($"DISC_OPENING route navigation {(navigate ? "on" : "off")} field={field} tick={tick}"); continue;
                    }
                    if (route[routeIndex].Field == field && located && route[routeIndex].X == SaveStep)
                    {
                        // The section ends here. In a field the talk to the save point before this step should have raised
                        // the menu (handled above when it opens): it did not, so the player walks up and talks again. On the
                        // world map the menu button opens the menu, where Save is listed.
                        if (held != null) { Press(held, false); held = null; }
                        if (view != null)
                        {
                            if (routeIndex > 0 && RouteFieldInteraction.CanRetrySavePoint(route[routeIndex - 1], field))
                            {
                                if (++saveTries > 6) throw new InvalidOperationException($"Route save {saves + 1}: the menu with Save did not open in field {field}.");
                                routeIndex--; arrivedTicks = 0; facing = 0; bestDistance = double.MaxValue; stuck = 0;
                                GD.Print($"DISC_OPENING save point talk again field={field} tick={tick}");
                                continue;
                            }
                            // An automatic story Save keeps its point while original scripts raise the menu.
                            // Fall through to the ordinary input/frame path; no retry can own a retired Pass.
                        }
                        else
                        {
                            if (++saveTries > 6) throw new InvalidOperationException($"Route save {saves + 1}: the menu with Save did not open in field {field}.");
                            await Tap(loop, "battle_medium");
                            for (int frame = 0; frame < 120 && !loop.MainMenu.IsOpen; frame++) await Step(loop);
                            continue;
                        }
                    }
                    else if (route[routeIndex].Field == field && located)
                    {
                        walking = false; confirmAge = 0;
                        // In a field the player reads the camera on the screen: each direction button walks the way the pad
                        // table names (800adf68 / 800adf88) less the view heading (800af98c), as a7 turns it (8009f6a4..);
                        // the world map's buttons are learned by walking.
                        if (view != null && learnField != field) { learnField = field; learnTick = 0; bestDistance = double.MaxValue; stuck = 0; GD.Print($"DISC_OPENING route field={field} buttons from the camera tick={tick}"); }
                        if (view != null) CameraWays(view, learned);
                        // The flying Yggdrasil turns and speeds up on its own buttons (RouteWorldMapFlight): no walk to learn.
                        var flyingShip = view == null ? RouteWorldMapFlight.Flying(loop.WorldMapView?.State?.WorldMap) : null;
                        // A map whose pad moves nobody now (the hull rising, landing or sinking, a Gear walking out of or into it) is
                        // not learned from: the buttons are learned again once the party (on foot, in its Gear or aboard) answers.
                        bool mapBusy = view == null && flyingShip == null && loop.WorldMapView?.State?.WorldMap is { } busyMap &&
                            !(busyMap.Gear is { State: 1 } || busyMap.Gear == null && busyMap.Ship is null or { State: 1 or 3 or 4 });
                        if (mapBusy && !worldLandings.Contains(routeIndex)) { want = null; goto RouteInputChosen; }
                        if (learnField != field && flyingShip == null && !mapBusy)
                        {
                            if (learnTick == 0) { learned.Clear(); GD.Print($"DISC_OPENING route learn field={field} tick={tick}"); }
                            int phase = learnTick / 6; want = buttons[phase];
                            if (learnTick % 6 == 1) learnFrom = me;
                            if (learnTick % 6 == 5)
                            {
                                // The way the character faces while the button is held (its walk direction +0x104, as a player
                                // sees it turn), so a step slid along a wall does not mislead the learning; the distance
                                // moved when it stands.
                                int heading = view?.Host.Actor(view.Host.ControlledActor).Direction ?? 0x8000;
                                learned[buttons[phase]] = (heading & 0x8000) == 0
                                    ? (10 * Math.Cos((heading & 0xfff) * Math.PI / 2048), -10 * Math.Sin((heading & 0xfff) * Math.PI / 2048))
                                    : ((me.X - learnFrom.X) / 65536.0, (me.Z - learnFrom.Z) / 65536.0);
                            }
                            if (++learnTick == 24)
                            {
                                // A sample taken across a jump of the position (the scene still placing the body), or one in which
                                // the body did not turn or move (the field still paused at its entry), is no walk: learn again.
                                if (System.Linq.Enumerable.Any(learned.Values, way => way.X * way.X + way.Z * way.Z > 200 * 200 || way.X * way.X + way.Z * way.Z < 0.25)) { learnTick = 0; GD.Print($"DISC_OPENING route relearn field={field} tick={tick}"); goto Learned; }
                                learnField = field; learnTick = 0; bestDistance = double.MaxValue; stuck = 0;
                                foreach (var (a, b) in new[] { (0, 1), (1, 2), (2, 3), (3, 0) }) learned[buttons[a] + "+" + buttons[b]] = (learned[buttons[a]].X + learned[buttons[b]].X, learned[buttons[a]].Z + learned[buttons[b]].Z);
                                GD.Print($"DISC_OPENING route learned field={field} " + string.Join(" ", System.Linq.Enumerable.Select(learned, pair => $"{pair.Key}=({pair.Value.X:0.#},{pair.Value.Z:0.#})")));
                            }
                            Learned:;
                        }
                        else
                        {
                            var (_, gx0, gz0, talk) = route[routeIndex]; double actorArrival = 56; bool boxTalk = false, boxReached = false, roundTalk = false;
                            if (view == null && worldPaths.TryGetValue(routeIndex, out var worldGoal) && loop.WorldMapView!.State?.WorldMap is { } pathMap)
                            {
                                (int X, int Z) here = (me.X >> 16, me.Z >> 16);
                                if (pathStep != routeIndex || pathPoints == null)
                                {
                                    (int X, int Z, int W, int D)? rect = null; (int X, int Z) pathTarget = (worldGoal.X, worldGoal.Z);
                                    if (worldObjects.Contains(routeIndex))
                                    {
                                        var body = RouteWorldMapPath.ObjectCylinder(pathMap, worldGoal.Field)
                                            ?? throw new InvalidOperationException($"World map configuration {pathMap.Package.Configuration} has no moving object leading to field {worldGoal.Field}.");
                                        // At its centre: the vessel's own test stops it at the rim (8008c040 hit 2) and shows the exit in the
                                        // 0x10-unit band outside (hit 1, 8008e078).
                                        pathTarget = (body.X, body.Z);
                                    }
                                    else if (worldGoal.Field >= 0)
                                    {
                                        // A landing's exit is one the party walks into: the Gear group (1), else the foot group (0).
                                        bool landing = worldLandings.Contains(routeIndex);
                                        var exit = (landing ? RouteWorldMapPath.Exit(pathMap, worldGoal.Field, worldGoal.Entry, 1) ?? RouteWorldMapPath.Exit(pathMap, worldGoal.Field, worldGoal.Entry, 0)
                                                : RouteWorldMapPath.Exit(pathMap, worldGoal.Field, worldGoal.Entry))
                                            ?? throw new InvalidOperationException($"World map configuration {pathMap.Package.Configuration} group {(landing ? "1/0" : pathMap.ExitGroup.ToString())} has no exit to field {worldGoal.Field}{(worldGoal.Entry >= 0 ? $" entry {worldGoal.Entry}" : "")}.");
                                        rect = (exit.X, exit.Z, exit.Width, exit.Depth); pathTarget = (exit.X + exit.Width / 2, exit.Z + exit.Depth / 2);
                                    }
                                    // The moving objects' cylinders stop the vessel as terrain does (the ship and the Gears test them, 8008c040).
                                    // The flying hull turns wide: its cylinders are passed a hull's width further off.
                                    int ownRadius = pathMap.Ship is { State: 2 } ? 0x80 : pathMap.Ship is { State: not 1 } ? 0x40 : pathMap.Package.Controls?.GearRadius ?? 0x40;
                                    string pathNote;
                                    if (worldLandings.Contains(routeIndex))
                                    {
                                        if (pathMap.Ship is not { State: 2 or 3 or 4 } vessel) throw new InvalidOperationException($"Route point {routeIndex} lands from the Yggdrasil, but the party is not aboard (ship state {pathMap.Ship?.State}).");
                                        pathPoints = RouteWorldMapPath.PlanLanding(pathMap.Package, RouteWorldMapPath.Mover(pathMap), vessel.State == 2, here, rect!.Value, out pathNote, RouteWorldMapPath.Obstacles(pathMap, ownRadius));
                                    }
                                    else
                                    {
                                        var avoid = RouteWorldMapPath.Obstacles(pathMap, ownRadius);
                                        // The object approached is not avoided: its rim is the goal.
                                        if (worldObjects.Contains(routeIndex) && RouteWorldMapPath.ObjectCylinder(pathMap, worldGoal.Field) is { } approached) avoid.RemoveAll(o => o.X == approached.X && o.Z == approached.Z);
                                        pathPoints = RouteWorldMapPath.Plan(pathMap.Package, RouteWorldMapPath.Mover(pathMap), here, pathTarget, rect, out pathNote, avoid);
                                    }
                                    GD.Print($"DISC_OPENING world_path point={routeIndex} configuration={pathMap.Package.Configuration} group={pathMap.ExitGroup} from=({here.X},{here.Z}) target=({pathTarget.X},{pathTarget.Z}){(rect is { } goalRect ? $" rect=({goalRect.X},{goalRect.Z},{goalRect.W}x{goalRect.D})" : "")} {pathNote} tick={tick}");
                                    if (pathPoints == null) throw new InvalidOperationException($"No world-map path for route point {routeIndex}: {pathNote}");
                                    pathStep = routeIndex; pathAt = 0; bestDistance = double.MaxValue; stuck = 0;
                                }
                                while (pathAt < pathPoints.Count - 1 && Math.Abs(pathPoints[pathAt].X - here.X) + Math.Abs(pathPoints[pathAt].Z - here.Z) < (flyingShip != null ? RouteWorldMapFlight.PassReach : 32))
                                { pathAt++; bestDistance = double.MaxValue; stuck = 0; GD.Print($"DISC_OPENING world_path waypoint point={routeIndex} next={pathAt}/{pathPoints.Count} at=({here.X},{here.Z}) tick={tick}"); }
                                if (flyingShip != null)
                                {
                                    int farthest = RouteWorldMapFlight.FarthestClear(pathPoints, pathAt, (here.X, here.Z), RouteWorldMapPath.Obstacles(pathMap, 0x80));
                                    if (farthest != pathAt) { pathAt = farthest; bestDistance = double.MaxValue; stuck = 0; GD.Print($"DISC_OPENING world_path flight aims at point={routeIndex} next={pathAt}/{pathPoints.Count} at=({here.X},{here.Z}) tick={tick}"); }
                                }
                                (gx0, gz0) = pathPoints[pathAt];
                            }
                            if (gx0 < int.MinValue + 256 && view != null && view.Host.TryActorPosition(gx0 - int.MinValue, out var target))
                            {
                                // The actor's talk point (its position plus its forward words +0x60 / +0x64, 8008399c): where a
                                // player faces a door or a person to talk.
                                var words = view.Host.Actor(gx0 - int.MinValue);
                                // Stand inside a round actor's native talk reach, with eight units of approach margin.
                                // Large scenery (beds, boulders) can be contacted without walking into its collision body.
                                if ((view.Interpreter.Entities[gx0 - int.MinValue].Flags0 & 0x2000) == 0)
                                    actorArrival = Math.Max(8, view.Host.Actor(view.Host.ControlledActor).Radius + words.Radius + 24);
                                boxTalk = talk && (view.Interpreter.Entities[gx0 - int.MinValue].Flags0 & 0x2000) != 0 && !contacts.Contains(routeIndex);
                                if (boxTalk) boxReached = RouteFieldTalk.BoxReached(view.Host, gx0 - int.MinValue, me);
                                roundTalk = talk && !boxTalk && !contacts.Contains(routeIndex);
                                if (contacts.Contains(routeIndex)) actorArrival = 0; // contact starts at the native body's edge before its center
                                gx0 = (target.X >> 16) + words.ForwardX; gz0 = (target.Z >> 16) + words.ForwardZ;
                            }
                            int quad = gx0 >= QuadTarget && gx0 < QuadTarget + 256 ? gx0 - QuadTarget : -1;
                            if (quad >= 0 && view != null) (gx0, gz0) = RouteFieldTrigger.Center(view.Host.TriggerBlock, quad);
                            if (view != null && (navigate || quad >= 0) && !jumps.Contains(routeIndex))
                            {
                                if (tick >= navTick || navGoal != (gx0, gz0) || quad >= 0 && navQuadStep != routeIndex)
                                {
                                    var previousGoal = navQuadGoal;
                                    navTalkStep = roundTalk ? routeIndex : -1;
                                    navAim = NavigateAim(view.Host.Walkmesh, view.Host, view.Interpreter, me, gx0, gz0, quad, out navQuadGoal,
                                        boxTalk ? route[routeIndex].X - int.MinValue : -1, roundTalk ? route[routeIndex].X - int.MinValue : -1);
                                    if (quad >= 0 && (navQuadStep != routeIndex || previousGoal != navQuadGoal))
                                    {
                                        GD.Print($"DISC_OPENING trigger_goal field={field} quad={quad} {NavNote}"); navQuadStep = routeIndex;
                                    }
                                    navTick = tick + 6; navGoal = (gx0, gz0);
                                }
                                if (NavWait && journal == null)
                                {
                                    // Without an input journal nobody answers a WAIT: the player holds still and the next graph
                                    // query (six ticks on) looks again, as while a script carries the body (a lift ride).
                                    want = null; jumpWant = false; walking = false;
                                    if (navWaitNoted != routeIndex) { navWaitNoted = routeIndex; GD.Print($"DISC_OPENING route holding field={field} point={routeIndex} at=({me.X >> 16},{me.Z >> 16}) tick={tick} nav {NavNote}"); }
                                    goto RouteInputChosen;
                                }
                                if (NavWait)
                                {
                                    inputWaitPoint = routeIndex; want = null; jumpWant = false; walking = false;
                                    GD.Print($"DISC_OPENING route awaiting input field={field} point={routeIndex} at=({me.X >> 16},{me.Z >> 16}) tick={tick} nav {NavNote}");
                                    await Capture("navigation-wait");
                                    goto RouteInputChosen;
                                }
                                if (quad >= 0 && navQuadGoal is { } goal) { gx0 = goal.X; gz0 = goal.Z; }
                            }
                            double gx = gx0 - me.X / 65536.0, gz = gz0 - me.Z / 65536.0, distance = Math.Sqrt(gx * gx + gz * gz);
                            if (view != null) yielder.Observe(field, routeIndex, tick, me);
                            double aimDx = gx, aimDz = gz;
                            if (view != null && navigate && !jumps.Contains(routeIndex) && navAim is { } aim)
                            { aimDx = aim.X - me.X / 65536.0; aimDz = aim.Z - me.Z / 65536.0; }
                            bool inQuad = quad >= 0 && view != null && RouteFieldTrigger.Contains(view.Host.TriggerBlock, quad,
                                me.X >> 16, me.Y >> 16, me.Z >> 16, view.Host.Actor(view.Host.ControlledActor).Height,
                                navQuadGoal?.Height ?? RouteFieldTrigger.Mode(view.Interpreter.Script, quad) is RouteFieldTrigger.HeightMode.Height or RouteFieldTrigger.HeightMode.Mixed);
                            // Progress is the straight distance or, while navigating, a shorter walkmesh path: a detour around a channel or
                            // across a bridge leads away from the goal while still advancing along the planned path.
                            if (bestDistance == double.MaxValue) bestPath = int.MaxValue;
                            bool pathProgress = navigate && NavPathTriangles >= 0 && NavPathTriangles < bestPath;
                            if (pathProgress) bestPath = NavPathTriangles;
                            if (distance <= 160) nearPoint = routeIndex; if (distance < bestDistance - 1) { bestDistance = distance; stuck = 0; } else if (pathProgress) stuck = 0; else if (++stuck == 240) { if (view == null && pathStep == routeIndex) { pathStep = -1; GD.Print($"DISC_OPENING world_path replan point={routeIndex} tick={tick}"); }  GD.Print($"DISC_OPENING route stuck field={field} point={routeIndex} at=({me.X >> 16},{me.Z >> 16}) goal=({gx0},{gz0}) distance={distance:0} tick={tick} nav {NavNote}"); if (materialDump != "" && view?.Host.Walkmesh is { } stuckMesh) System.IO.File.WriteAllText(System.IO.Path.Combine(materialDump, $"f{field}-materials-stuck{tick}.txt"), string.Join(" ", System.Linq.Enumerable.Select(stuckMesh.Materials, m => m.ToString()))); await Capture("stuck"); }
                            // An actor to talk to: within reach, the player still walks at it for a few frames so the character
                            // turns to face it (the talk check looks in front of the character), as a player does.
                            bool actorTarget = route[routeIndex].X < int.MinValue + 256;
                            bool roundFallback = roundTalk && navigate && !jumps.Contains(routeIndex) && navTalkStep == routeIndex && navQuadGoal is { } roundGoal && (roundGoal.X != gx0 || roundGoal.Z != gz0);
                            if (roundFallback) actorArrival = Math.Max(1, RouteFieldTalk.RoundReach(view!.Host, route[routeIndex].X - int.MinValue) - 1);
                            bool actorReached = boxTalk ? boxReached : roundFallback
                                ? RouteFieldTalk.RoundReached(view!.Host, route[routeIndex].X - int.MinValue, me, 1) : distance < actorArrival;
                            bool facingActor = actorTarget && actorReached && facing < 8;
                            string? flightWant = null;
                            // At the object's rim its exit shows (8008e078): the step is there, whatever the planned point.
                            bool objectShown = view == null && worldObjects.Contains(routeIndex) && loop.WorldMapView!.State?.WorldMap?.Ship is { ObjectExit: { } shownObject } && shownObject.Field == worldPaths[routeIndex].Field;
                            if (objectShown) { distance = 0; stuck = 0; }
                            if (view == null && worldLandings.Contains(routeIndex) && landPresses > 0) { distance = 0; stuck = 0; }   // the landing goes on away from its point
                            if (flyingShip != null)
                            {
                                bool lastPoint = !worldPaths.ContainsKey(routeIndex) || pathPoints == null || pathAt >= pathPoints.Count - 1;
                                var flightMap = loop.WorldMapView!.State!.WorldMap!;
                                // An object's cylinder reaches up only so far (8008c040 tests the heights): the hull comes down to it.
                                int? flightLift = worldObjects.Contains(routeIndex) && RouteWorldMapPath.ObjectCylinder(flightMap, worldPaths[routeIndex].Field) != null
                                    ? RouteWorldMapFlight.ObjectLift : null;
                                flightWant = RouteWorldMapFlight.Steer(flyingShip, gx, gz, lastPoint, RouteWorldMapPath.Obstacles(flightMap, 0x40), out bool flown, out string flightNote, flightLift, flightMap.Package);
                                // The goal is reached only at rest; on the way the wide turns are progress, not a stall.
                                distance = flown || objectShown ? 0 : Math.Max(distance, 13); if (flyingShip.Speed != 0) stuck = 0;
                                if (worldLandings.Contains(routeIndex) && landPresses > 0) distance = 0;
                                if (RouteWorldMapFlight.Replan) { RouteWorldMapFlight.Replan = false; pathStep = -1; GD.Print($"DISC_OPENING world_path replan point={routeIndex} after a turn away from a cylinder tick={tick}"); }
                                if (tick % 60 == 0) GD.Print($"DISC_OPENING route flight point={routeIndex} at=({me.X >> 16},{me.Z >> 16}) goal=({gx0},{gz0}) {flightNote} want={flightWant ?? "none"} tick={tick}");
                            }
                            if (facingActor)
                            {
                                facing++; distance = actorArrival;
                                // Once in talk range, face the original interaction point. The navigation path may
                                // point away while skirting a wall around a hotspot inside the actor's geometry.
                                aimDx = gx; aimDz = gz;
                            }
                            // A planned jump needs a precise launch point: a few units can change the landing surface.
                            if ((quad >= 0 ? inQuad : actorTarget ? actorReached && !facingActor : PointArrivalReached(distance,field==TitleLoop.WorldMapField,hops.ContainsKey(routeIndex),pointTolerances.TryGetValue(routeIndex,out int pointTolerance)?pointTolerance:null)) || stuck > 1200 && !facingActor)
                            {
                                if (stuck > 1200 && journal != null)
                                {
                                    inputWaitPoint = routeIndex; want = null; jumpWant = false;
                                    GD.Print($"DISC_OPENING route awaiting input field={field} point={routeIndex} at=({me.X >> 16},{me.Z >> 16}) tick={tick}");
                                    await Capture("input-wait");
                                }
                                else if (talk && interaction.Started) want = null; // windows/choices keep their existing input owner
                                else if (contacts.Contains(routeIndex)) want = null;
                                // A landing: at rest on the landing place, cross (8008eec4 at sea, 80091364 in flight) until the hull
                                // goes down; the step ends when the party stands in its Gears beside the parked hull.
                                else if (worldLandings.Contains(routeIndex) && view == null && stuck <= 1200 && loop.WorldMapView!.State?.WorldMap is { } landMap)
                                {
                                    var hull = landMap.Ship;
                                    if (hull is { State: 2 or 3 or 4 })
                                    {
                                        if (++landPresses > 900) throw new InvalidOperationException($"Route point {routeIndex}: cross at the landing place ({me.X >> 16},{me.Z >> 16}) did not land the Yggdrasil (state {hull.State}).");
                                        want = landPresses % 12 < 4 ? "ui_cancel" : null;
                                    }
                                    else if (hull is { State: 1 } && landMap.Gear is { State: 1 })   // the walk-out done: the Gear drives (exit group 1)
                                    {
                                        GD.Print($"DISC_OPENING route landed field={field} point={routeIndex} hull=({hull.X >> 12},{hull.Z >> 12}) party=({landMap.X >> 12},{landMap.Z >> 12}) heading={hull.DisembarkHeading:x} tick={tick}");
                                        routeIndex++; landPresses = 0; learnField = -1; arrivedTicks = 0; facing = 0; bestDistance = double.MaxValue; stuck = 0; want = null;
                                    }
                                    else want = null;
                                }
                                // Explicit actor goals finish only through their observed interaction (or native scene/menu handoff).
                                // Position plus repeated Circle is not evidence that an inactive target accepted Talk.
                                else if (talk && RouteFieldInteraction.AwaitUnobservedTalk(actorTarget, ref arrivedTicks)) want = arrivedTicks % 12 < confirmTicks ? "ui_accept" : null;
                                else
                                {
                                    GD.Print($"DISC_OPENING route {(stuck > 1200 ? "gave up" : "reached")} field={field} point={routeIndex} at=({me.X >> 16},{me.Z >> 16}) tick={tick}");
                                    if (stuck > 1200 && AgainAnchor(route, againAnchors, routeIndex, field) is int again && againCounts.GetValueOrDefault(again) < 8)
                                    {
                                        againCounts[again] = againCounts.GetValueOrDefault(again) + 1;
                                        GD.Print($"DISC_OPENING route again field={field} point={routeIndex} from={again} try={againCounts[again]} tick={tick}");
                                        routeIndex = again; arrivedTicks = 0; facing = 0; bestDistance = double.MaxValue; stuck = 0; want = null; jumpWant = false;
                                        goto RouteInputChosen;
                                    }
                                    if (stuck > 1200) throw new InvalidOperationException($"Route point {routeIndex} in field {field} could not be reached.");
                                    if (view != null && hops.TryGetValue(routeIndex, out int hopHeading))
                                    {
                                        if (held != null) { Press(held, false); held = null; }
                                        string landed = await Hop(loop, view, hopHeading, hopHolds.TryGetValue(routeIndex, out int hopHold) ? hopHold : -1, hopPressFrames.TryGetValue(routeIndex, out int hopPressFrame) ? hopPressFrame : 4);
                                        GD.Print($"DISC_OPENING route hop field={field} point={routeIndex} heading={hopHeading:x} {landed}");
                                    }
                                    // Confirm a native doorway label only after entering the intended quad,
                                    // never merely because a different label opened along its approach.
                                    if (quad >= 0 && inQuad && window && movementOwnsInput) want = "ui_accept";
                                    routeIndex++; arrivedTicks = 0; facing = 0; bestDistance = double.MaxValue; stuck = 0; }
                            }
                            else if ((quad >= 0 || boxTalk && navigate) && navQuadGoal == null) { want = null; }
                            else
                            {
                                want = flyingShip != null ? flightWant : AimButton(learned, aimDx, aimDz) ?? want;
                                if (navigate && view != null && !facingActor &&
                                    !hops.ContainsKey(routeIndex) && !jumps.Contains(routeIndex) && !NavJump)
                                {
                                    int targetActor = actorTarget ? route[routeIndex].X - int.MinValue : -1;
                                    // A solid actor in the way (a script patrol stops while the player stands in its footprint):
                                    // step back along the walked trail and let it pass, as a player does.
                                    bool YieldTo(string reason)
                                    {
                                        int blocker = RouteFieldYield.Ahead(view.Host, view.Interpreter, me, aimDx, aimDz);
                                        if (blocker < 0 || blocker == targetActor || !yielder.Begin(view.Host, blocker, me, aimDx, aimDz)) return false;
                                        GD.Print($"DISC_OPENING route yield start field={field} point={routeIndex} at=({me.X >> 16},{me.Z >> 16}) blocker={blocker} reason={reason} retreat=({yielder.Retreat.X:0},{yielder.Retreat.Z:0}) tick={tick}");
                                        return true;
                                    }
                                    // The native position, not the walkmesh model, decides whether a held direction moves the body.
                                    if (Math.Abs((me.X - stillAt.X) >> 16) < 2 && Math.Abs((me.Z - stillAt.Z) >> 16) < 2) stillTicks++; else { stillAt = me; stillTicks = 0; }
                                    if (unstickPoint != routeIndex) { unstickPoint = routeIndex; unstickTries = 0; }
                                    bool Unstick(double ax, double az, string reason)
                                    {
                                        if (unstick.Active || unstickTries >= 6) return false;
                                        unstick.Begin(learned, ax, az, me); if (!unstick.Active) return false;
                                        unstickTries++; GD.Print($"DISC_OPENING route unstick start field={field} point={routeIndex} at=({me.X >> 16},{me.Z >> 16}) reason={reason} tick={tick}");
                                        return true;
                                    }
                                    if (!yielder.Active && !unstick.Active && stuck >= 240 && !YieldTo("stuck") && stillTicks >= 60) Unstick(aimDx, aimDz, "stuck");
                                    // Probing past a wall while yielding still runs the yield's clocks; the probe ends once the yield
                                    // holds (retreat reached, timed out or the blocker passed) or carries the body away from the retreat.
                                    if (unstick.Active && yielder.Active)
                                    {
                                        var back = yielder.Step(view.Host, me, out bool yieldDone, out string yieldNote);
                                        double rdx = yielder.Retreat.X - me.X / 65536.0, rdz = yielder.Retreat.Z - me.Z / 65536.0, rd = Math.Sqrt(rdx * rdx + rdz * rdz);
                                        if (rd < yieldUnstickBest) yieldUnstickBest = rd;
                                        if (back == null || yieldDone || rd > yieldUnstickBest + 16)
                                        {
                                            unstick.Cancel(); yieldUnstickBest = double.MaxValue;
                                            GD.Print($"DISC_OPENING route unstick cancelled for yield field={field} at=({me.X >> 16},{me.Z >> 16}) retreat_distance={rd:0} {(yieldDone ? yieldNote : "")} tick={tick}");
                                            if (yieldDone) { bestDistance = double.MaxValue; navTick = 0; navAim = null; GD.Print($"DISC_OPENING route yield end field={field} point={routeIndex} at=({me.X >> 16},{me.Z >> 16}) {yieldNote} tick={tick}"); }
                                            want = null; stuck = 0; goto RouteInputChosen;
                                        }
                                    }
                                    if (unstick.Active)
                                    {
                                        want = unstick.Step(me, out string unstickNote);
                                        if (unstickNote != "") GD.Print($"DISC_OPENING route {unstickNote} field={field} at=({me.X >> 16},{me.Z >> 16}) tick={tick}");
                                        if (unstickNote.StartsWith("unstick chose", StringComparison.Ordinal)) stuck = 0;
                                        if (!unstick.Active) { navTick = 0; navAim = null; bestDistance = double.MaxValue; }
                                        goto RouteInputChosen;
                                    }
                                    if (yielder.Active)
                                    {
                                        var back = yielder.Step(view.Host, me, out bool yieldDone, out string yieldNote);
                                        want = null;
                                        if (back is { } way)
                                        {
                                            // Retreat over the walkmesh path (the corridor may join the trail only through stairs).
                                            var retreat = yielder.Retreat;
                                            var retreatAim = NavigateAim(view.Host.Walkmesh, view.Host, view.Interpreter, me, (int)retreat.X, (int)retreat.Z, -1, out _);
                                            if (!NavWait)
                                            {
                                                double rx = retreatAim is { } r ? r.X - me.X / 65536.0 : way.X, rz = retreatAim is { } r2 ? r2.Z - me.Z / 65536.0 : way.Z;
                                                want = NavigationDirection(view.Host.Walkmesh, view.Host, view.Interpreter, me, learned, rx, rz, 0, -1);
                                                if (tick % 120 == 0) GD.Print($"DISC_OPENING route yield steer field={field} at=({me.X >> 16},{me.Z >> 16}) want={want ?? "none"} tick={tick} nav {NavNote}");
                                                if (stillTicks >= 60 && Unstick(rx, rz, "yield-retreat")) { stuck = 0; yieldUnstickBest = double.MaxValue; goto RouteInputChosen; }
                                            }
                                            else if (tick % 120 == 0) GD.Print($"DISC_OPENING route yield wait field={field} at=({me.X >> 16},{me.Z >> 16}) tick={tick} nav {NavNote}");
                                            NavWait = false;
                                        }
                                        stuck = 0;
                                        if (yieldDone) { bestDistance = double.MaxValue; navTick = 0; navAim = null; GD.Print($"DISC_OPENING route yield end field={field} point={routeIndex} at=({me.X >> 16},{me.Z >> 16}) {yieldNote} tick={tick}"); }
                                        goto RouteInputChosen;
                                    }
                                    want = NavigationDirection(view.Host.Walkmesh, view.Host, view.Interpreter, me,
                                        learned, aimDx, aimDz, stuck, targetActor);
                                    if (NavWait && YieldTo("navigation-wait")) { NavWait = false; want = null; stuck = 0; goto RouteInputChosen; }
                                    if (NavWait && Unstick(aimDx, aimDz, "navigation-wait")) { NavWait = false; want = null; goto RouteInputChosen; }
                                    if (NavWait)
                                    {
                                        inputWaitPoint = routeIndex; want = null; jumpWant = false; walking = false;
                                        GD.Print($"DISC_OPENING route awaiting input field={field} point={routeIndex} at=({me.X >> 16},{me.Z >> 16}) tick={tick} nav {NavNote}");
                                        await Capture("navigation-wait"); goto RouteInputChosen;
                                    }
                                }
                                // Cross is the original run button (80082bb8). Keep the opted-in stride on a push
                                // surface: walking may lose ground to its current even beside a navigation portal.
                                // On flat ground release before precision points; a stride can persist one field frame.
                                if (run && view != null && want != null && !actorTarget &&
                                    !hops.ContainsKey(routeIndex) && !jumps.Contains(routeIndex) &&
                                    (!navigate || !NavJump) &&
                                    ((view.Host.Actor(view.Host.ControlledActor).Material & 0xc000) != 0 ||
                                        dash || distance > 128 && aimDx * aimDx + aimDz * aimDz > 128 * 128) &&
                                    (view.Interpreter.Entities[view.Host.ControlledActor].ObjectFlags & 0xf80) == 0x200)
                                    want += "+ui_cancel";
                                // A :j point jumps within 130 units, or from as far as 260 once the walk stops closing in (a ledge lip or wall
                                // short of the gap holds the body back, as a player then jumps from where they stand).
                                jumpWant = (jumps.Contains(routeIndex) && (distance < 130 || stuck > 60 && distance < 260) || navigate && view != null && NavJump) && tick % 6 < 3;
                            }
                        }
                    }
                }
                RouteInputChosen:
                if (walking)
                {
                    confirmAge = 0; want = walk[walkStep].Action;
                    if (--walkLeft <= 0 && (walkStep < walk.Count - 1 || cycle)) { walkStep = (walkStep + 1) % walk.Count; walkLeft = walk[walkStep].Ticks; GD.Print($"DISC_OPENING walk step={walkStep} {walk[walkStep].Action ?? "none"} tick={tick}"); }
                }
                // A field frame lasts 2 + d6-mode vblanks and reads the pad once (800c2694): a confirm held 4 ticks spans a read
                // at d6 mode 1 (3 vblanks), where a 2-tick tap in a 12-tick cycle can fall between reads every time.
                // A held-input step (FIELD:pad / FIELD:heading) the field's own script interrupts by taking control for a
                // moment (15 .. 14, e.g. a door shaking when the party runs into it) is not a scene to tap through: with no
                // window up, no blind circle tap is made (a stray circle there starts the touched actor's talk script 2)
                else if (!plannedPad && want == null && inputWaitPoint != routeIndex && !(endAfterRoute && route.Count > 0 && routeIndex >= route.Count && control) && !(control && routeIndex < route.Count && route[routeIndex].Field == (IsInstanceValid(loop.DiscField) ? loop.DiscField!.FieldId : TitleLoop.WorldMapField))
                    && !(!window && routeIndex < route.Count && route[routeIndex].X == PadStep && IsInstanceValid(loop.DiscField) && route[routeIndex].Field == loop.DiscField!.FieldId)) { confirmAge++; if (confirmAge % 12 < confirmTicks && (readTicks == 0 || !window || settled >= readTicks)) want = "ui_accept"; }
                // ... and the step's buttons stay as they were held (not released and pressed again): the step's remaining
                // ticks resume once control returns, and a release there would give the script's actor a second press edge
                // (a switch pressed once with pad:accept:4 would start its talk script twice).
                else if (!plannedPad && want == null && !window && padPoint == routeIndex && routeIndex < route.Count && route[routeIndex].X == PadStep && IsInstanceValid(loop.DiscField) && route[routeIndex].Field == loop.DiscField!.FieldId) want = held;
                if (want != held) { if (held != null) Press(held, false); if (want != null) Press(want, true); held = want; }
                if (untilDiscChange == 0 && endAfterRoute && route.Count > 0 && routeIndex >= route.Count)
                {
                    if (routeDoneTick < 0) { routeDoneTick = tick; GD.Print($"DISC_OPENING route done tick={tick} field={loop.FieldId} progress={loop.Campaign?.Variables.Read(0, false)}"); }
                    else if (tick - routeDoneTick >= 300) break;
                }
                if (jumpWant != jumpHeld) { Press("field_jump", jumpWant); jumpHeld = jumpWant; }
                jumpWant = false;
                loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            if (held != null) Press(held, false);
            if (IsInstanceValid(loop.DiscField)) GD.Print($"DISC_OPENING end field={loop.DiscField!.FieldId} {Waits(loop.DiscField)}");
            if (skipped.Count > 0) GD.Print("DISC_OPENING skipped (analysis only) " + string.Join(" ", System.Linq.Enumerable.Select(skipped, pair => $"{pair.Key}x{pair.Value}")));
            await Capture("end");
            if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
            if (untilDiscChange > 0 && !discBoundaryReached) throw new InvalidOperationException($"The required disc-change boundary {untilDiscChange} was not reached.");
            if (endAfterRoute && (routeDoneTick < 0 || routeIndex < route.Count || skipped.Count > 0))
                throw new InvalidOperationException($"Route incomplete: reached {routeIndex}/{route.Count} steps; skipped {skipped.Count} opcode kinds.");
            code = 0;
        }
        catch (Exception error) { GD.PrintErr("DISC_OPENING error " + error); }
        GetTree().Quit(code);
    }

    private const int SaveStep = int.MaxValue, PassStep = int.MaxValue - 1, NavStep = int.MaxValue - 2, CameraStep = int.MaxValue - 3, DirectStep = int.MaxValue - 4, PadStep = int.MaxValue - 5, SpeedStep = int.MaxValue - 6, KeysStep = int.MaxValue - 7, GrindStep = int.MaxValue - 8, EtherStep = int.MaxValue - 9, QuadTarget = int.MinValue + 512;

    /// <summary>One frame of the run while a macro presses buttons (the title loop at 60 Hz, as the main loop drives it).</summary>
    private async System.Threading.Tasks.Task Step(TitleLoop loop, int frames = 1)
    {
        for (int frame = 0; frame < frames; frame++) { loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    }
    private async System.Threading.Tasks.Task Tap(TitleLoop loop, string action)
    {
        // The menu's openings and closings (top level, an entry's build and slide, its close) act on no press: wait them out.
        var menu = loop.MainMenu;
        for (int frame = 0; frame < 900 && menu.IsOpen && (menu.Opening || menu.Entering || menu.Closing); frame++) await Step(loop);
        RouteBattlePlayer.PressInput(action,true); await Step(loop, 4);
        RouteBattlePlayer.PressInput(action,false); await Step(loop, 4);
    }

    /// <summary>The party member (slot 0..2) with the lowest HP share, the one a player heals first.</summary>
    private static CharacterState? LowestMember(TitleLoop loop, out int slot)
    {
        slot = -1; CharacterState? lowest = null;
        for (int member = 0; member < 3; member++)
            if (loop.Campaign?.PartyRecord(member) is { MaxHp: > 0 } record && (lowest == null || record.Hp * lowest.MaxHp < lowest.Hp * record.MaxHp)) { lowest = record; slot = member; }
        return lowest;
    }

    /// <summary>--auto-equip: at the first field control and at every save, each member wears the best gear the bags hold.</summary>
    private static bool AutoEquip, DumpMerchants;
    private static (int Lo, int Hi)? ScanProgress;
    private static bool DumpBattle, TraceBattles;
    private static string? BattleWorldOut;
    private static int _battleWorlds;
    private BattleTrace? _battleTrace;

    /// <summary>--dump-battle: at each battle's start, its formation row, battle event program and every enemy type's AI
    /// programs (turn, 1, reaction, end of turn) as four-byte instructions up to the first end byte (fd / ff).</summary>
    private static void DumpBattleSource(TitleLoop loop, Xeno.Combat.BattleEncounter encounter)
    {
        if (loop.DiscBattleRequest is not { } request) return;
        var row = Xeno.Disc.BattleArenaSource.Formation(request.EncounterBlock(loop.Disc), request.Formation);
        var formation = new Xeno.Disc.BattleFormation(row);
        GD.Print($"DISC_OPENING battle_source field={request.Field} formation={request.Formation} row={Convert.ToHexString(row)} flags={formation.Flags:x2} event_enabled={formation.EventEnabled} event={formation.Event} enemy_set={formation.EnemySet} event_program={(encounter.EventProgram is { } installed ? installed.File.Length : -1)} event_messages={encounter.EventMessages.Length}");
        if (encounter.EventProgram is { } eventProgram) GD.Print($"DISC_OPENING battle_event_bytes {Convert.ToHexString(eventProgram.File.Span)}");
        var script = new Xeno.Combat.EnemyAiScript(loop.Disc.DirectoryFile(Xeno.Disc.BattleSource.EnemyDirectory, formation.EnemySet * 2));
        for (int type = 0; type < Xeno.Combat.EnemyAiScript.Types; type++)
            for (int program = 0; program < 4; program++)
            {
                int start; try { start = script.Start(type, program); } catch { continue; }
                if (start < 0) continue;
                var code = script.Code; var words = new List<string>();
                for (int pc = start; pc + 4 <= code.Length && words.Count < 400; pc += 4)
                {
                    words.Add($"{pc:x4}:{code[pc]:x2}{code[pc + 1]:x2}{code[pc + 2]:x2}{code[pc + 3]:x2}");
                    if (code[pc] is 0xfd or 0xff) break;
                }
                GD.Print($"DISC_OPENING battle_ai type={type} program={program} " + string.Join(" ", words));
            }
    }
    private static readonly List<int> ScanVariables = new();
    private static readonly List<(int Field, int Actor)> DumpScripts = new();
    private static readonly List<byte[]> ScanBytes = new();

    /// <summary>How a player weighs the Equip screen's shown values when comparing candidates.</summary>
    private static int EquipScore(CharacterDisplayStats shown) =>
        shown.Attack * 3 + shown.Defence * 2 + shown.Agility * 2 + shown.Ether + shown.EtherDefence + shown.Hit + shown.Evade;

    /// <summary>
    /// The main menu's Equip as a player compares gear: for every listed member and each of the four rows, open the
    /// candidate list, move the cursor over every candidate (the screen previews it through the original recalculation and
    /// shows the values), and confirm the one whose shown values score best when it beats what the row holds; otherwise
    /// cancel, which restores the row. Opens the menu with the menu button when it is not already open.
    /// </summary>
    private async System.Threading.Tasks.Task MenuEquipBest(TitleLoop loop)
    {
        var menu = loop.MainMenu; bool alreadyOpen = menu.IsOpen;
        if (!alreadyOpen) await Tap(loop, "battle_medium");
        for (int frame = 0; frame < 120 && !menu.IsOpen; frame++) await Step(loop);
        if (!menu.IsOpen) { GD.Print("DISC_OPENING auto_equip menu did not open"); return; }
        for (int frame = 0; frame < 900 && menu.Opening; frame++) await Step(loop);
        for (int tap = 0; tap < 10 && menu.State.Cursor != (int)MainMenuEntry.Equip; tap++) await Tap(loop, "ui_up");
        await Tap(loop, "ui_accept");
        for (int frame = 0; frame < 120 && menu.Equip == null; frame++) await Step(loop);
        if (menu.Equip is not { } screen) { GD.Print("DISC_OPENING auto_equip Equip did not open"); }
        else
        {
            async System.Threading.Tasks.Task Settle() { for (int frame = 0; frame < 30 && screen.Settling; frame++) await Step(loop); }
            var seen = new HashSet<int>();
            for (int member = 0; member < MainMenuState.PartySlots && seen.Add(screen.Character.Id); member++)
            {
                await Settle();
                if (screen.Page != 0) { await Tap(loop, "ui_left"); await Settle(); }
                for (int row = 0; row < CharacterEquipRules.Rows; row++)
                {
                    for (int tap = 0; tap < CharacterEquipRules.Rows && screen.Row != row; tap++) await Tap(loop, "ui_down");
                    await Settle();
                    if (screen.Page != 0 || screen.Row != row) continue;
                    int held = screen.Equipped(row);
                    await Tap(loop, "ui_accept"); await Settle();
                    if (!screen.ListOpen) continue;
                    int before = EquipScore(screen.Before), best = -1, bestScore = before;
                    for (int index = 0; index < screen.Count; index++)
                    {
                        for (int tap = 0; tap < CharacterEquipRules.Listed && screen.Top + screen.Cursor != index; tap++) { await Tap(loop, screen.Top + screen.Cursor < index ? "ui_down" : "ui_up"); await Settle(); }
                        if (screen.Top + screen.Cursor != index) break;
                        int score = EquipScore(screen.Shown);
                        if (score > bestScore) { bestScore = score; best = index; }
                    }
                    if (best >= 0)
                    {
                        for (int tap = 0; tap < CharacterEquipRules.Listed && screen.Top + screen.Cursor != best; tap++) { await Tap(loop, screen.Top + screen.Cursor < best ? "ui_down" : "ui_up"); await Settle(); }
                        await Tap(loop, "ui_accept"); await Settle();
                        if (screen.Page != 0) { await Tap(loop, "ui_left"); await Settle(); }
                        GD.Print($"DISC_OPENING auto_equip character={screen.Character.Id} row={row} item={held}->{screen.Equipped(row)} score={before}->{bestScore} attack={screen.Shown.Attack} defence={screen.Shown.Defence} ether_defence={screen.Shown.EtherDefence} agility={screen.Shown.Agility}");
                    }
                    else { await Tap(loop, "ui_cancel"); await Settle(); }
                }
                await Tap(loop, "ui_page_down"); await Settle();
            }
            for (int tap = 0; tap < 4 && menu.Equip != null; tap++) { await Tap(loop, "ui_cancel"); await Step(loop, 10); }
        }
        for (int tap = 0; tap < 10 && menu.IsOpen && !alreadyOpen; tap++) { await Tap(loop, "ui_cancel"); await Step(loop, 10); }
        for (int frame = 0; frame < 120 && menu.IsOpen && !alreadyOpen; frame++) await Step(loop);
    }

    /// <summary>
    /// The main menu's Gear / Equip as a player fits a Gear accessory: the menu button, the cursor up to Gear, confirm (the
    /// Gear entry starts on the first member with a Gear, on Equip), Page Down to the pilot, confirm on Equip, down to the
    /// accessory row (rows 1..3 below the weapon), confirm to open the candidates (a blank row first), down to the part,
    /// confirm; then cancel out to the field.
    /// </summary>
    private async System.Threading.Tasks.Task<string> MenuGearEquip(TitleLoop loop, int pilot, int slot, int item)
    {
        var menu = loop.MainMenu; bool alreadyOpen = menu.IsOpen; string result = "fitted";
        if (!alreadyOpen) await Tap(loop, "battle_medium");
        for (int frame = 0; frame < 120 && !menu.IsOpen; frame++) await Step(loop);
        if (!menu.IsOpen) return "the menu did not open";
        for (int frame = 0; frame < 900 && menu.Opening; frame++) await Step(loop);
        for (int tap = 0; tap < 10 && menu.State.Cursor != (int)MainMenuEntry.Gear; tap++) await Tap(loop, "ui_up");
        await Tap(loop, "ui_accept");
        for (int frame = 0; frame < 120 && menu.GearScreen == null; frame++) await Step(loop);
        if (menu.GearScreen is not { } gear) result = "the Gear entry did not open";
        else
        {
            for (int tap = 0; tap < MainMenuState.PartySlots && gear.Character.Id != pilot; tap++) await Tap(loop, "ui_page_down");
            for (int tap = 0; tap < GearMenuCatalog.Options && gear.Option != GearOption.Equip; tap++) await Tap(loop, "ui_down");
            if (gear.Character.Id != pilot) result = $"pilot {pilot} is not listed by the Gear entry";
            else
            {
                await Tap(loop, "ui_accept");
                for (int frame = 0; frame < 120 && menu.GearEquip == null; frame++) await Step(loop);
                if (menu.GearEquip is not { } screen) result = "Gear Equip did not open";
                else
                {
                    if (screen.Page != 0) await Tap(loop, "ui_left");
                    for (int tap = 0; tap < GearEquipRules.Rows && screen.Row != slot + 1; tap++) await Tap(loop, "ui_down");
                    if (screen.Page != 0 || screen.Row != slot + 1) result = "the accessory row could not be selected";
                    else if (screen.Equipped(slot + 1) != item)
                    {
                        await Tap(loop, "ui_accept");
                        int index = -1;
                        if (screen.ListOpen) for (int candidate = 0; candidate < screen.Count; candidate++) if (screen.Candidate(candidate) == item) { index = candidate; break; }
                        if (index < 0) { result = $"accessory {item} is not a listed candidate"; if (screen.ListOpen) await Tap(loop, "ui_cancel"); }
                        else
                        {
                            for (int tap = 0; tap < 200 && screen.Top + screen.Cursor != index; tap++) await Tap(loop, screen.Top + screen.Cursor < index ? "ui_down" : "ui_up");
                            await Tap(loop, "ui_accept");
                        }
                    }
                }
            }
        }
        for (int tap = 0; tap < 10 && menu.IsOpen && !alreadyOpen; tap++) { await Tap(loop, "ui_cancel"); await Step(loop, 10); }
        for (int frame = 0; frame < 120 && menu.IsOpen && !alreadyOpen; frame++) await Step(loop);
        return result;
    }

    /// <summary>
    /// The main menu's Items as a player uses it on the field: the menu button (pad 0x10), the cursor up to Items, confirm;
    /// on the bag (two cells a row: right +1, down +2) the first stack the screen can use that restores HP, confirm to mark
    /// it and again to use it, confirm on the member (the leader, where targeting starts) until the leader is over 90% or
    /// the stack is gone; then cancel out. Returns what was used.
    /// </summary>
    /// <summary>The bag's field-usable HP items (record +6 bit 0x80, +0xa bit 0x8000: what <see cref="MenuHeal"/> picks from).</summary>
    private static int HpMedicine(TitleLoop loop)
    {
        var items = DiscMenuCatalogs.For(loop.Disc).MainMenu.Items; int count = 0;
        foreach (var stack in loop.Campaign!.Inventory.Categories[ItemsScreenState.Bank])
            if (stack.Item > 0 && stack.Item < items.Length && stack.Quantity > 0 && (items[stack.Item].Availability & 0x80) != 0 && (items[stack.Item].Flags & 0x8000) != 0) count += stack.Quantity;
        return count;
    }

    private async System.Threading.Tasks.Task<string> MenuHeal(TitleLoop loop, CharacterState leader, int slot = 0, bool ether = false)
    {
        var menu = loop.MainMenu; string used = "nothing"; bool alreadyOpen = menu.IsOpen;
        if (!alreadyOpen) await Tap(loop, "battle_medium");
        for (int frame = 0; frame < 120 && !menu.IsOpen; frame++) await Step(loop);
        if (!menu.IsOpen) return "menu did not open";
        for (int frame = 0; frame < 900 && menu.Opening; frame++) await Step(loop);
        for (int tap = 0; tap < 10 && menu.State.Cursor != (int)MainMenuEntry.Items; tap++) await Tap(loop, "ui_up");
        await Tap(loop, "ui_accept");
        for (int frame = 0; frame < 120 && menu.Items == null; frame++) await Step(loop);
        if (menu.Items is { } items)
        {
            int target = -1;
            for (int index = 0; index < loop.Campaign!.Inventory.Categories[ItemsScreenState.Bank].Length && target < 0; index++)
                if (items.Stack(index).Quantity > 0 && items.Usable(index) && (items.Item(index).Flags & (ether ? 0x4000 : 0x8000)) != 0) target = index;
            if (target >= 0)
            {
                used = items.Item(target).Name;
                for (int tap = 0; tap < 200 && items.Index != target; tap++)
                    await Tap(loop, target - items.Index >= 2 ? "ui_down" : target > items.Index ? "ui_right" : items.Index - target >= 2 ? "ui_up" : "ui_left");
                await Tap(loop, "ui_accept"); await Tap(loop, "ui_accept");
                // Targeting starts on the leader; the pad steps through the party to the member being healed.
                for (int tap = 0; tap < 6 && items.Targeting && items.Member != slot; tap++) await Tap(loop, tap < 3 ? "ui_down" : "ui_up");
                for (int tap = 0; tap < 12 && items.Targeting && items.Member == slot && (ether ? leader.Ep < leader.MaxEp : leader.Hp * 10 < leader.MaxHp * 9) && items.Stack(target).Quantity > 0; tap++) { await Tap(loop, "ui_accept"); await Step(loop, 20); }
            }
        }
        for (int tap = 0; tap < 10 && menu.IsOpen && (!alreadyOpen || menu.Items != null); tap++) { await Tap(loop, "ui_cancel"); await Step(loop, 10); }
        for (int frame = 0; frame < 120 && menu.IsOpen && !alreadyOpen; frame++) await Step(loop);
        return used;
    }

    /// <summary>
    /// File / Save on the open main menu as a player saves: the cursor to File, confirm (Save is listed and preselected
    /// while the fe 99 word or the world map offers it), confirm; on the blocks down to the requested existing file or the
    /// first free one, confirm, Left (Yes) on the question, confirm; "Finished" closes by itself; then cancel out of the menu.
    /// </summary>
    private async System.Threading.Tasks.Task<(int Slot, string Result)> MenuSave(TitleLoop loop, int requestedSlot, IReadOnlyList<(int Character, int Row, int Item)> equipment)
    {
        var menu = loop.MainMenu; string outcome = ""; int written = -1;
        var occupied = new List<int>();
        int free = -1;
        for (int slot = 0; slot < TitleLoop.SaveSlots; slot++)
            if (loop.CardFile(slot) != null) occupied.Add(slot); else if (!loop.Occupied(slot) && free < 0) free = slot;
        int chosen = requestedSlot >= 0 ? requestedSlot : free;
        int position = occupied.IndexOf(chosen);
        if (chosen < 0) return (-1, "the card is full; choose --save-slot to overwrite a checkpoint");
        if (position < 0)
        {
            if (chosen != free) return (-1, "a free block uses the first unused slot; --save-slot must name an existing slot or the first free one");
            position = occupied.Count;
        }
        for (int frame = 0; frame < 900 && menu.Opening; frame++) await Step(loop);
        if (AutoEquip) await MenuEquipBest(loop);
        if (equipment.Count > 0)
        {
            for (int tap = 0; tap < 10 && menu.State.Cursor != (int)MainMenuEntry.Equip; tap++) await Tap(loop, "ui_up");
            await Tap(loop, "ui_accept");
            for (int frame = 0; frame < 120 && menu.Equip == null; frame++) await Step(loop);
            if (menu.Equip is not { } screen) throw new InvalidOperationException("The requested equipment screen did not open.");
            foreach (var plan in equipment)
            {
                for (int tap = 0; tap < MainMenuState.PartySlots && screen.Character.Id != plan.Character; tap++) await Tap(loop, "ui_page_down");
                if (screen.Character.Id != plan.Character) throw new InvalidOperationException($"Character {plan.Character} is not listed in Equip.");
                if (screen.Page != 0) await Tap(loop, "ui_left");
                for (int tap = 0; tap < CharacterEquipRules.Rows && screen.Row != plan.Row; tap++) await Tap(loop, "ui_down");
                if (screen.Page != 0 || screen.Row != plan.Row) throw new InvalidOperationException("The requested equipment row could not be selected.");
                int previous = screen.Equipped(plan.Row);
                if (previous != plan.Item)
                {
                    await Tap(loop, "ui_accept");
                    if (!screen.ListOpen) throw new InvalidOperationException("The equipment candidate list did not open.");
                    int index = -1;
                    for (int candidate = 0; candidate < screen.Count; candidate++) if (screen.Candidate(candidate) == plan.Item) { index = candidate; break; }
                    if (index < 0) throw new InvalidOperationException($"Item {plan.Item} is not an owned, eligible Equip candidate for character {plan.Character}, row {plan.Row}.");
                    for (int tap = 0; tap < CharacterEquipRules.Listed && screen.Top + screen.Cursor != index; tap++) await Tap(loop, screen.Top + screen.Cursor < index ? "ui_down" : "ui_up");
                    if (screen.Top + screen.Cursor != index) throw new InvalidOperationException("The requested equipment candidate could not be selected.");
                    await Tap(loop, "ui_accept");
                    if (screen.ListOpen || screen.Equipped(plan.Row) != plan.Item) throw new InvalidOperationException("Equip did not commit the requested item through its normal confirm.");
                }
                GD.Print($"DISC_OPENING menu_equip character={plan.Character} row={plan.Row} item={previous}->{screen.Equipped(plan.Row)} weapon_power={screen.Character.PowerTrait0} attack={screen.Shown.Attack} defence={screen.Shown.Defence}");
            }
            await Tap(loop, "ui_cancel");
            if (menu.Equip != null || !menu.IsOpen) throw new InvalidOperationException("Equip did not return to the open save-point menu.");
        }
        for (int tap = 0; tap < 10 && menu.State.Cursor != (int)MainMenuEntry.File; tap++) await Tap(loop, "ui_up");
        await Tap(loop, "ui_accept");
        for (int frame = 0; frame < 120 && menu.FileScreen == null; frame++) await Step(loop);
        if (menu.FileScreen is not { } file) outcome = "File did not open";
        else if (file.Option != FileOption.Save) outcome = "Save is not listed";
        else
        {
            await Tap(loop, "ui_accept");
            for (int frame = 0; frame < 120 && menu.SaveChoice == null; frame++) await Step(loop);
            if (menu.SaveChoice is not { } save) outcome = "the blocks did not open";
            else
            {
                for (int tap = 0; tap < FileSaveChoice.Positions && save.Stage == FileSaveStage.Blocks && save.Position != position; tap++) await Tap(loop, save.Position < position ? "ui_down" : "ui_up");
                if (save.Stage != FileSaveStage.Blocks || save.Position != position) throw new InvalidOperationException($"Save block {position} could not be selected.");
                await Tap(loop, "ui_accept");
                for (int frame = 0; frame < 60 && !save.MessageOpen; frame++) await Step(loop);
                GD.Print($"DISC_OPENING save_question slot={chosen + 1} block={position} message={save.Message:x} overwrite={save.ChosenFile != FileSaveChoice.Free}");
                await Tap(loop, "ui_left");
                await Tap(loop, "ui_accept");
                for (int frame = 0; frame < 600 && menu.SaveChoice != null; frame++) await Step(loop);
                outcome = menu.SaveChoice == null ? "saved: " + menu.Status : "the save did not finish (stage " + save.Stage + ")";
                if (menu.SaveChoice == null && menu.Status == "Saved.") written = chosen;
            }
        }
        for (int tap = 0; tap < 10 && menu.IsOpen; tap++) { await Tap(loop, "ui_cancel"); await Step(loop, 10); }
        for (int frame = 0; frame < 120 && menu.IsOpen; frame++) await Step(loop);
        return (written, outcome);
    }

    /// <summary>The walk of each direction button and pair as the screen shows it: a7's direction (the pad table entry less the
    /// view heading, 8009f6a4..), as the vector the learning formula reads a heading with.</summary>
    internal static void CameraWays(DiscFieldView view, Dictionary<string, (double X, double Z)> ways)
    {
        ways.Clear();
        var host = view.Host; int table = host.AlternatePadDirections ? Xeno.Field.FieldInterpreter.AlternatePadDirections : Xeno.Field.FieldInterpreter.PadDirections;
        foreach (var (name, pad) in new[] { ("ui_up", 0x1000), ("ui_right", 0x2000), ("ui_down", 0x4000), ("ui_left", 0x8000), ("ui_up+ui_right", 0x3000), ("ui_right+ui_down", 0x6000), ("ui_down+ui_left", 0xc000), ("ui_left+ui_up", 0x9000) })
        {
            int direction = host.OverlayHalf(table + 2 * ((pad >> 12) ^ 0xf));
            if ((direction & 0x8000) != 0) continue;
            int heading = (direction - host.Camera.ViewHeading) & 0xfff;
            ways[name] = (10 * Math.Cos(heading * Math.PI / 2048), -10 * Math.Sin(heading * Math.PI / 2048));
        }
    }

    /// <summary>
    /// The way to (gx, gz) over the controlled actor's walkmesh layer: A* over the walkable triangles' neighbours (centroid
    /// distances), then the farthest of the next twelve edge midpoints of the path reachable in a straight line inside the
    /// path's triangles. NavWait distinguishes a blocked plan from direct steering; blocked plans pause ordinary input.
    /// </summary>
    private static string NavNote = "";
    /// <summary>Walkmesh triangles left on the last planned path, -1 when no path was planned.</summary>
    private static int NavPathTriangles = -1;
    private readonly record struct NavigationPortal(Xeno.Field.IFieldHost Host, int Actor, int From, int To, (double X, double Z) Point, (double X, double Z) Into, int[] Nodes, bool Targeted = false);
    private static NavigationPortal? _navPortal;
    /// <summary>The next steps of the path climb a steep triangle: the player jumps.</summary>
    private static bool NavJump;
    internal static bool NavWait { get; private set; }
    private static Xeno.Disc.FieldWalkmesh? _navMesh;
    private static Dictionary<int, List<int>> _navCross = new();

    /// <summary>
    /// The way to (gx, gz) as a player who knows the room walks it: A* over the walkmesh's body layers (all but the last,
    /// the camera's) as one graph of (layer, triangle) nodes. A triangle leads to its neighbours on its layer and to the
    /// triangles of the other layers over its centre within 12 units of its height (the move takes the layer whose surface
    /// meets the feet, 80084f18..). The walk's stops are kept: the body's movement classes (+0 bits 8..10) against the
    /// material's bits 5..7 and 0x800000 (the move refuses both on any layer, 80084eb0), and a steep triangle (0x400000) more than 10 units above (the slide
    /// 80082620 takes the body back down). The aim is the farthest of the next points (edge midpoints on the actor's layer,
    /// up to the first change of layer) in a straight line inside the path's triangles, the body's width either side.
    /// Null when the goal is under the actor or no path is known (the walk then heads straight).
    /// </summary>
    internal static (double X, double Z)? NavigateAim(Xeno.Disc.FieldWalkmesh? mesh, Xeno.Field.IFieldHost host, Xeno.Field.FieldInterpreter interpreter, Fixed3 me, int gx, int gz, int quad, out RouteFieldTrigger.Goal? resolvedQuad, int boxTarget = -1, int roundTarget = -1)
    {
        int approachTarget = boxTarget >= 0 ? boxTarget : roundTarget;
        NavNote = "no walkmesh"; NavPathTriangles = -1; NavJump = NavWait = false; _navPortal = null; resolvedQuad = null;
        (double X, double Z)? Wait(string reason) { NavWait = true; NavNote += " " + reason; return null; }
        int controlled = host.ControlledActor, layer = host.ActorLayer(controlled);
        if (mesh == null || mesh.Layers.Length < 2 || (uint)layer >= (uint)mesh.Layers.Length - 1) return Wait("no navigation surface");
        int bodies = mesh.Layers.Length - 1;
        (double X, double Y, double Z) Vertex(int l, int index) { var v = mesh.Layers[l].Vertices; return (v[index * 3], v[index * 3 + 1], v[index * 3 + 2]); }
        Xeno.Disc.WalkmeshTriangle Tri(int node) => mesh.Layers[node >> 16].Triangles[node & 0xffff];
        (double X, double Y, double Z) Centroid(int node)
        {
            var w = Tri(node); int l = node >> 16; var a = Vertex(l, w.A); var b = Vertex(l, w.B); var c = Vertex(l, w.C);
            return ((a.X + b.X + c.X) / 3, (a.Y + b.Y + c.Y) / 3, (a.Z + b.Z + c.Z) / 3);
        }
        bool Inside(int node, double px, double pz)
        {
            var w = Tri(node); int l = node >> 16;
            double Side(int i, int j) { var p = Vertex(l, i); var q = Vertex(l, j); return (q.X - p.X) * (pz - p.Z) - (q.Z - p.Z) * (px - p.X); }
            double s1 = Side(w.A, w.B), s2 = Side(w.B, w.C), s3 = Side(w.C, w.A);
            return (s1 >= 0 && s2 >= 0 && s3 >= 0) || (s1 <= 0 && s2 <= 0 && s3 <= 0);
        }
        double HeightAt(int node, double px, double pz) => mesh.Layers[node >> 16].Height(node & 0xffff, (int)px, (int)pz);
        if (_navMesh != mesh)
        {
            _navMesh = mesh; _navCross = new();
            for (int l = 0; l < bodies; l++)
                for (int t = 0; t < mesh.Layers[l].Triangles.Length; t++)
                {
                    int node = l << 16 | t; var c = Centroid(node); var list = new List<int>();
                    for (int l2 = 0; l2 < bodies; l2++)
                        if (l2 != l)
                            for (int t2 = 0; t2 < mesh.Layers[l2].Triangles.Length; t2++)
                            {
                                int other = l2 << 16 | t2;
                                if (Inside(other, c.X, c.Z) && HeightAt(other, c.X, c.Z) - c.Y is >= -12 and <= 40) list.Add(other);
                            }
                    if (list.Count > 0) _navCross[node] = list;
                }
        }
        double x = me.X >> 16, z = me.Z >> 16;
        var held = host.Actor(controlled).Triangles;
        int startTri = layer < held.Length ? held[layer] : -1, start = layer << 16 | (startTri & 0xffff);
        if ((uint)startTri >= (uint)mesh.Layers[layer].Triangles.Length || !Inside(start, x, z))
        {
            startTri = mesh.Layers[layer].Surface((int)x, (int)z, out _);
            if (startTri < 0) return Wait("actor off navigation surface");
            start = layer << 16 | startTri;
        }
        int actorStart = start;
        var goals = new HashSet<int>();
        Dictionary<int, RouteFieldTrigger.Goal>? quadGoals = null;
        var mode = RouteFieldTrigger.HeightMode.Unknown;
        if (quad >= 0)
        {
            mode = RouteFieldTrigger.Mode(interpreter.Script, quad);
            quadGoals = RouteFieldTrigger.Candidates(mesh.Layers, host.TriggerBlock, quad, host.Actor(controlled).Height, mode);
            // Preserve the old center whenever it is valid and reachable; other interiors are fallback goals.
            foreach (var pair in quadGoals) if (pair.Value.X == gx && pair.Value.Z == gz) goals.Add(pair.Key);
            if (goals.Count == 0) goals.UnionWith(quadGoals.Keys);
        }
        else if (approachTarget >= 0)
        {
            quadGoals = RouteFieldTalk.Candidates(mesh.Layers, host, approachTarget, roundTarget >= 0);
            foreach (var pair in quadGoals) if (pair.Value.X == gx && pair.Value.Z == gz) goals.Add(pair.Key);
            if (goals.Count == 0) goals.UnionWith(quadGoals.Keys);
        }
        else for (int l = 0; l < bodies; l++) for (int t = 0; t < mesh.Layers[l].Triangles.Length; t++) if (Inside(l << 16 | t, gx, gz)) goals.Add(l << 16 | t);
        NavNote = $"layer={layer}/{mesh.Layers.Length} start={start & 0xffff} goals={goals.Count}";
        if (quad >= 0) NavNote += $" quad={quad} height={mode} interiors={quadGoals!.Count}";
        if (approachTarget >= 0) NavNote += $" {(roundTarget >= 0 ? "round" : "box")}={approachTarget} interiors={quadGoals!.Count}";
        var body = interpreter.Entities[controlled]; uint walkFlags = body.Flags0;
        for (int slot = 1; slot <= 2; slot++)
        {
            int member = host.PartyActor(slot);
            if (member != 0xff && (uint)member < (uint)interpreter.Entities.Length) walkFlags |= interpreter.Entities[member].Flags0 & 0x600;
        }
        uint classes = (walkFlags >> 8) & 7;
        uint Word(int node) { int index = Tri(node).Material; return index < mesh.Materials.Length ? mesh.Materials[index] : 0x800000; }
        bool Free(int l) => host.PartyActorsSuspended || ((body.Flags4 >> ((l + 3) & 31)) & 1) != 0;
        var surface = interpreter.WalkSurface ?? new Xeno.Field.FieldWalkSurface(mesh, host.Ratan2);
        var crossingBody = new Xeno.Field.FieldWalkSurface.Body { Flags0 = walkFlags, Flags4 = body.Flags4 };
        bool ground = (walkFlags & 0x41800) == 0 && host.Actor(controlled).Carrier == 0xff;
        bool Crossing(int from, double fx, double fz, (double X, double Z) to, int? feet = null)
        {
            int l = from >> 16, sx = (int)(fx * 65536), sz = (int)(fz * 65536);
            crossingBody.Layer = l; crossingBody.Triangles[l] = (short)from;
            int y = feet ?? mesh.Layers[l].Height(from & 0xffff, sx >> 16, sz >> 16);
            crossingBody.Position = new(sx, y << 16, sz);
            var step = new Fixed3(unchecked((int)(to.X * 65536) - sx), 0, unchecked((int)(to.Z * 65536) - sz));
            int direction = step.X != 0 || step.Z != 0 ? -(short)host.Ratan2(step.Z, step.X) & 0xfff : host.Actor(controlled).Direction106 & 0xfff;
            return surface.CheckStep(crossingBody, step, direction, ground, host.PartyActorsSuspended) == 0;
        }
        (double X, double Z)? AlignOrWait()
        {
            var c = Centroid(actorStart);
            if ((c.X != x || c.Z != z) && Crossing(actorStart, x, z, (c.X, c.Z), me.Y >> 16))
            { NavNote += $" align=({c.X:0},{c.Z:0})"; return (c.X, c.Z); }
            return Wait("no admitted walking segment");
        }
        // The live walk itself where the one-chord admission refuses: the native ground step (8007bac0 with its probes and
        // 8007b6c4's wall slide) frame by frame at a walking stride, on the body's layer, its triangle followed by the move's
        // surface walk (8007d3d4) and refused where the move refuses (80084eb0: the classes or 0x800000). Stairs, ramps and
        // bends the live walk climbs along their walls are admitted; a slip or steep surface (0x420000, 80082620 pushes the
        // body back) is not, nor a walk that stops gaining on the point.
        bool Walked(int from, double fx, double fz, (double X, double Z) to, int? feet = null, int goal = -1)
        {
            const int Stride = 4;
            int l = from >> 16; var t = (short)(from & 0xffff);
            var walker = new Xeno.Field.FieldWalkSurface.Body { Flags0 = walkFlags & ~0x4000000u, Flags4 = body.Flags4, Layer = l };
            walker.Triangles[l] = t;
            int px = (int)(fx * 65536), pz = (int)(fz * 65536), py = feet ?? mesh.Layers[l].Height(t, px >> 16, pz >> 16);
            walker.Position = new(px, py << 16, pz); walker.WalkHeight = (short)py; walker.Material = (int)surface.MaterialOf(l, t);
            double Left() { double dx = to.X - walker.Position.X / 65536.0, dz = to.Z - walker.Position.Z / 65536.0; return Math.Sqrt(dx * dx + dz * dz); }
            bool diag = System.Environment.GetEnvironmentVariable("XENO_NAVDIAG") == "1";
            bool No(string why) { if (diag) GD.Print($"NAVDIAG walked {from >> 16}:{from & 0xffff} -> ({to.X:0},{to.Z:0}) goal={goal & 0xffff} fail {why} at=({walker.Position.X >> 16},{walker.Position.Y >> 16},{walker.Position.Z >> 16}) tri={walker.Triangles[l]}"); return false; }
            double best = Left(); int limit = (int)(best / Stride * 3) + 16, idle = 0;
            for (int frame = 0; frame < limit; frame++)
            {
                double left = Left();
                if (goal >= 0 ? (l << 16 | (ushort)walker.Triangles[l]) == goal && left <= 2 * Stride || left < 1 : left <= Stride) return true;
                int aim = -(short)host.Ratan2((int)((to.Z * 65536 - walker.Position.Z) / 16), (int)((to.X * 65536 - walker.Position.X) / 16)) & 0xfff;
                double stride = Math.Min(Stride, left);
                // As a player steers along a wall: the heading at the point, else the nearest of up to 45 degrees either side
                // whose native step goes on (the walk refuses a step whose probes and slide all meet the wall).
                Fixed3 step = default; int heading = aim; bool stepped = false;
                foreach (int turn in new[] { 0, -0x100, 0x100, -0x200, 0x200 })
                {
                    heading = (aim + turn) & 0xfff;
                    step = new Fixed3((int)(Xeno.Battling.BattlingMath.Cos(heading) * stride * 16) & ~0xfff, 0, (int)(-Xeno.Battling.BattlingMath.Sin(heading) * stride * 16) & ~0xfff);
                    var edge = default(Xeno.Field.FieldWalkSurface.Edge);
                    walker.Flags0 = walkFlags & ~0x4000000u;
                    if (surface.Step(walker, ref step, heading, true, host.PartyActorsSuspended, ref edge) == 0 && (step.X != 0 || step.Z != 0)) { stepped = true; break; }
                }
                if (!stepped) return No($"step h={aim:x}");
                walker.Velocity = step;
                if (surface.LayerSurface(walker, l, host.PartyActorsSuspended, out _, out _, out short next, out _) != 0) return No("surface");
                uint m = surface.MaterialOf(l, next);
                if (!Free(l) && ((classes & (m >> 5)) != 0 || (m & 0x800000) != 0)) return No($"material {next}:{m:x}");
                if ((m & 0x420000) != 0 && !Free(l)) return No($"slope {next}:{m:x}");
                walker.Position = new(unchecked(walker.Position.X + step.X), walker.WalkHeight << 16, unchecked(walker.Position.Z + step.Z));
                walker.Triangles[l] = next; walker.Material = (int)m;
                double now = Left();
                if (now < best - 0.5) { best = now; idle = 0; } else if (++idle > 12) return No("stalled");
            }
            return No("limit");
        }
        // A change of layer by walking, as the move chooses it (80084a40..80084e44): the body steps on its own layer toward
        // the other triangle (8007bac0); every body layer gives its surface under the step (8007d3d4; a layer +4 bits 0..2
        // free has none, one the walk leaves keeps the layer); the heights sorted from the highest (two bubble passes over
        // three); a body above its own surface takes the highest surface not above its feet, else keeps its layer; a
        // step-on triangle (material 4) lifts it one surface; a refused material (classes, 0x800000) refuses the move.
        // Surfaces of equal height never trade a standing body (feet on its own layer keep it).
        bool LayerWalked(int from, int to)
        {
            const int Stride = 4;
            int la = from >> 16, lb = to >> 16;
            var a = Centroid(from); var b = Centroid(to);
            var walker = new Xeno.Field.FieldWalkSurface.Body { Flags0 = walkFlags & ~0x4000000u, Flags4 = body.Flags4, Layer = la };
            for (int l = 0; l < bodies && l < 4; l++) walker.Triangles[l] = (short)Math.Max(0, mesh.Layers[l].Surface((int)a.X, (int)a.Z, out _));
            walker.Triangles[la] = (short)(from & 0xffff);
            int feet = (int)HeightAt(from, a.X, a.Z);
            walker.Position = new((int)(a.X * 65536), feet << 16, (int)(a.Z * 65536)); walker.WalkHeight = (short)feet;
            double length = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z));
            int limit = (int)(length / Stride) + 8;
            Span<int> top = stackalloc int[4], order = stackalloc int[4];
            var found = new short[4];
            for (int frame = 0; frame < limit; frame++)
            {
                double dx = b.X - walker.Position.X / 65536.0, dz = b.Z - walker.Position.Z / 65536.0, left = Math.Sqrt(dx * dx + dz * dz);
                int aim = -(short)host.Ratan2((int)(dz * 4096), (int)(dx * 4096)) & 0xfff;
                double stride = Math.Max(1, Math.Min(Stride, left));
                Fixed3 step = default; bool stepped = false;
                foreach (int turn in new[] { 0, -0x100, 0x100 })
                {
                    int heading = (aim + turn) & 0xfff;
                    step = new Fixed3((int)(Xeno.Battling.BattlingMath.Cos(heading) * stride * 16) & ~0xfff, 0, (int)(-Xeno.Battling.BattlingMath.Sin(heading) * stride * 16) & ~0xfff);
                    var edge = default(Xeno.Field.FieldWalkSurface.Edge);
                    walker.Layer = la; walker.Flags0 = walkFlags & ~0x4000000u;
                    if (surface.Step(walker, ref step, heading, true, host.PartyActorsSuspended, ref edge) == 0 && (step.X != 0 || step.Z != 0)) { stepped = true; break; }
                }
                if (!stepped) return false;
                walker.Velocity = step;
                int scanned = 0;
                for (int l = 0; l < 4; l++) { top[l] = 0x7fffffff; order[l] = l; }
                for (; scanned < bodies && scanned < 4; scanned++)
                {
                    if (surface.LayerSurface(walker, scanned, host.PartyActorsSuspended, out int t, out _, out short tri, out _) != 0) break;
                    top[scanned] = t; found[scanned] = tri;
                }
                for (int l = 0; l < 3; l++) if ((body.Flags4 & (1u << l)) != 0) top[l] = 0x7fffffff;
                int layer = la;
                if (scanned == bodies)
                {
                    int own = top[la];
                    for (int pass = 0; pass < 2; pass++)
                        for (int i = 0; i < 2; i++)
                            if (top[i + 1] < top[i]) { (top[i], top[i + 1]) = (top[i + 1], top[i]); (order[i], order[i + 1]) = (order[i + 1], order[i]); }
                    int s0 = 0;
                    if (feet < own) { while (s0 < bodies && top[s0] < feet) s0++; if (s0 < bodies) layer = order[s0]; }
                    else while (s0 < bodies && order[s0] != layer) s0++;
                    for (int l = 0; l < bodies && l < 4; l++) walker.Triangles[l] = found[l];
                    uint stand = surface.MaterialOf(layer, walker.Triangles[layer]);
                    if (!Free(layer) && (stand & 4) != 0 && s0 != 0 && s0 <= bodies) { layer = order[s0 - 1]; stand = surface.MaterialOf(layer, walker.Triangles[layer]); }
                    if (!Free(layer) && ((classes & (stand >> 5)) != 0 || (stand & 0x800000) != 0)) return false;
                    for (int i = 0; i < 3; i++) if (order[i] == layer && top[i] != 0x7fffffff) feet = top[i];
                }
                walker.Position = new(unchecked(walker.Position.X + step.X), feet << 16, unchecked(walker.Position.Z + step.Z));
                walker.WalkHeight = (short)feet;
                if (layer == lb) return true;
                la = layer; walker.Layer = la;
            }
            return false;
        }
        bool walkEdges = false;
        bool Blocked(int node)
        {
            // Native Commit masks movement-class layers even when their material checks are free.
            if (approachTarget >= 0 && (body.Flags4 & (1u << (node >> 16))) != 0) return true;
            if (Free(node >> 16)) return false;
            uint m = Word(node); return (classes & (m >> 5)) != 0 || (m & 0x800000) != 0;
        }
        if (approachTarget >= 0)
        {
            foreach (int node in System.Linq.Enumerable.ToArray(quadGoals!.Keys))
                if (Blocked(node)) { quadGoals.Remove(node); goals.Remove(node); }
            if (goals.Count == 0) goals.UnionWith(quadGoals.Keys);
        }
        if (goals.Count == 0) { if (quad >= 0) NavNote += " no grounded trigger interior"; return Wait("no admitted goal"); }
        if (goals.Contains(start))
        {
            if (approachTarget >= 0 && Blocked(start)) return Wait("blocked actor approach");
            RouteFieldTrigger.Goal? currentGoal = quadGoals != null ? quadGoals[start] : null;
            var end = currentGoal is { } goal ? ((double)goal.X, (double)goal.Z) : ((double)gx, (double)gz);
            if (Crossing(actorStart, x, z, end, me.Y >> 16)) { resolvedQuad = currentGoal; return end; }
            // Being inside a goal triangle does not prove that its chosen interior is reachable from the actual feet.
            // Search the other native interiors instead of repeatedly aligning to this triangle's centre.
            if (quadGoals == null || quadGoals.Count == 1) { resolvedQuad = currentGoal; return AlignOrWait(); }
            quadGoals.Remove(start); goals.Remove(start);
            if (goals.Count == 0) goals.UnionWith(quadGoals.Keys);
            NavNote += " rejected-current-goal";
        }
        // A change of layer (80084a40): the body keeps its layer while its feet stand on it; it takes a lower surface when it
        // is above its own (walking off), the one above when its triangle steps on (material bit 4), and the highest not
        // above its feet in the air (a jump, 0x80). 0 free, 1 a jump (up to 48 units), -1 not taken.
        // Walking only: a steep climb or a higher surface is not taken (the retail jumps that join regions are the route's
        // own ":j" steps, found with the retail jump oracle: route8-work/tools/jumpexplore.py).
        var portalEdges = new Dictionary<(int From, int To), (double X, double Z)>();
        bool SharedPortal(int from, int to, out (double X, double Z) portal)
        {
            portal = default;
            if (from >> 16 != to >> 16) return false;
            var w = Tri(from); int next = to & 0xffff, l = from >> 16;
            (int a, int b) = w.AB == next ? (w.A, w.B) : w.BC == next ? (w.B, w.C) : w.CA == next ? (w.C, w.A) : (-1, -1);
            if (a < 0) return false;
            var p = Vertex(l, a); var q = Vertex(l, b);
            portal = ((p.X + q.X) / 2, (p.Z + q.Z) / 2);
            return true;
        }
        bool recoverPortals = false;
        int Climb(int from, int to)
        {
            if (from >> 16 == to >> 16)
            {
                var a = Centroid(from); var b = Centroid(to);
                double fx = from == actorStart ? x : (int)a.X, fz = from == actorStart ? z : (int)a.Z;
                int? feet = from == actorStart ? me.Y >> 16 : null;
                var end = ((double)(int)b.X, (double)(int)b.Z);
                if (Crossing(from, fx, fz, end, feet)) return 0;
                // The last pass: the live walk (native step with its wall slide, frame by frame) carries the body across.
                if (walkEdges && Walked(from, fx, fz, end, feet, to)) return 0;
                // Adjacent triangles need not form a convex polygon. A rejected centroid chord does not
                // reject their shared doorway: keep the turn only when both native-probed legs admit it.
                if (!recoverPortals || !SharedPortal(from, to, out var portal) || !Crossing(from, fx, fz, portal, feet)) return -1;
                crossingBody.Velocity = new(unchecked((int)(portal.X * 65536) - crossingBody.Position.X), 0,
                    unchecked((int)(portal.Z * 65536) - crossingBody.Position.Z));
                if (surface.LayerSurface(crossingBody, from >> 16, host.PartyActorsSuspended,
                    out _, out _, out short atPortal, out _) != 0 || atPortal != (from & 0xffff) && atPortal != (to & 0xffff)) return -1;
                int portalNode = (from & unchecked((int)0xffff0000)) | (ushort)atPortal;
                if (!Crossing(portalNode, portal.X, portal.Z, end)) return -1;
                portalEdges[(from, to)] = portal;
                return 0;
            }
            double rise = Centroid(from).Y - Centroid(to).Y;
            if (rise > 2 && (Word(from) & 4) == 0) return -1;
            // The move takes the other layer only by its own choice (80084a40): the walk must carry the body there.
            return LayerWalked(from, to) ? 0 : -1;
        }
        IEnumerable<int> Next(int node)
        {
            var w = Tri(node); int l = node >> 16, count = mesh.Layers[l].Triangles.Length;
            foreach (int n in new int[] { w.AB, w.BC, w.CA }) if (n >= 0 && n < count) yield return l << 16 | n;
            if (_navCross.TryGetValue(node, out var cross)) foreach (int other in cross) yield return other;
        }
        var cost = new Dictionary<int, double> { [start] = 0 }; var from = new Dictionary<int, int>(); var open = new PriorityQueue<int, double>();
        int reached = -1;
        for (int pass = 0; pass < 3; pass++)
        {
            open.Enqueue(start, 0);
            while (open.TryDequeue(out int node, out _))
            {
                if (goals.Contains(node)) { reached = node; break; }
                var c = Centroid(node);
                foreach (int n in Next(node))
                {
                    if (Blocked(n)) continue;
                    int climb = Climb(node, n); if (climb < 0) continue;
                    var cn = Centroid(n);
                    double length = Math.Sqrt((cn.X - c.X) * (cn.X - c.X) + (cn.Z - c.Z) * (cn.Z - c.Z));
                    if (portalEdges.TryGetValue((node, n), out var portal))
                    {
                        double sx = node == actorStart ? x : (int)c.X, sz = node == actorStart ? z : (int)c.Z;
                        length = Math.Sqrt((portal.X - sx) * (portal.X - sx) + (portal.Z - sz) * (portal.Z - sz))
                            + Math.Sqrt((cn.X - portal.X) * (cn.X - portal.X) + (cn.Z - portal.Z) * (cn.Z - portal.Z));
                    }
                    double step = cost[node] + length + 1 + climb * 60;
                    if (cost.TryGetValue(n, out double known) && known <= step) continue;
                    cost[n] = step; from[n] = node;
                    open.Enqueue(n, step + Math.Sqrt((cn.X - gx) * (cn.X - gx) + (cn.Z - gz) * (cn.Z - gz)));
                }
            }
            if (reached >= 0 || quadGoals != null && RouteFieldTrigger.ReachableFallback(quadGoals, cost) >= 0) break;
            // Preserve a route already admitted by the direct graph. Shared portals repair a disconnected goal;
            // they must not replace a known route with a shorter boundary-sensitive turn.
            if (pass == 0) recoverPortals = true;
            // Then the live walk admits what the one-chord probes refuse (stairs, ramps, walls the walk slides along).
            if (pass == 1) walkEdges = true;
            if (pass < 2) { cost.Clear(); cost[start] = 0; from.Clear(); open.Clear(); portalEdges.Clear(); }
        }
        NavNote += $" classes={classes} f0={body.Flags0:x} f4={body.Flags4:x}{(walkEdges ? " walk-pass" : "")} searched={cost.Count} reached={(reached < 0 ? "-" : $"{reached >> 16}:{reached & 0xffff}")}";
        if (quadGoals != null)
        {
            if (reached < 0)
            {
                reached = RouteFieldTrigger.ReachableFallback(quadGoals, cost);
            }
            if (reached < 0) { NavNote += " no reachable grounded trigger interior"; return AlignOrWait(); }
            resolvedQuad = quadGoals[reached]; gx = resolvedQuad.Value.X; gz = resolvedQuad.Value.Z;
            goals.Add(reached);
            NavNote += $" trigger-goal=({gx},{gz}) height-test={resolvedQuad.Value.Height}";
        }
        if (reached < 0)
        {
            // The goal is not on the walk (an actor standing on a closed surface, a quad over a wall): the player walks to
            // the reachable triangle nearest it, then straight at it.
            double nearest = double.MaxValue;
            foreach (int node in cost.Keys) { var c = Centroid(node); double d = (c.X - gx) * (c.X - gx) + (c.Z - gz) * (c.Z - gz); if (d < nearest) { nearest = d; reached = node; } }
            NavNote += $" nearest={reached >> 16}:{reached & 0xffff}";
            if (reached < 0 || reached == start) return AlignOrWait();
        }
        var path = new List<int> { reached };
        while (path[^1] != start) path.Add(from[path[^1]]);
        path.Reverse();
        // The points: each shared edge's midpoint on the actor's layer; a change of layer ends them with the centre of the
        // triangle it starts from; the goal when it is reached first.
        var points = new List<(double X, double Z)>(); var onPath = new HashSet<int>(); bool changes = false;
        NavigationPortal? firstPortal = null;
        // Layer changes under the actor (it already stands where the other surface meets its feet): the path goes on from
        // the last of them, on that layer.
        int first = 0;
        while (first + 1 < path.Count && path[first + 1] >> 16 != path[first] >> 16 && Inside(path[first + 1], x, z))
        {
            if (Climb(path[first], path[first + 1]) == 1)
            {
                // Under the surface it jumps to: jump while walking on toward the far side of that triangle.
                NavJump = true; var onto = Centroid(path[Math.Min(first + 2, path.Count - 1)]);
                NavNote += $" path={path.Count} jump-onto={path[first + 1] >> 16}:{path[first + 1] & 0xffff}";
                return (onto.X, onto.Z);
            }
            first++;
        }
        start = path[first]; layer = start >> 16;
        for (int k = first; k + 1 < path.Count && points.Count < 12; k++)
        {
            onPath.Add(path[k]);
            if (path[k + 1] >> 16 != path[k] >> 16)
            {
                var c = Centroid(path[k]); points.Add((c.X, c.Z)); changes = true;
                // A jump up to the other surface: pressed once the actor is near the triangle it jumps from.
                if (Climb(path[k], path[k + 1]) == 1 && Math.Sqrt((c.X - x) * (c.X - x) + (c.Z - z) * (c.Z - z)) < 48) NavJump = true;
                break;
            }
            if (portalEdges.TryGetValue((path[k], path[k + 1]), out var portal))
            {
                // Do not smooth past a recovered turn until native movement crosses its shared edge.
                points.Add(portal); onPath.Add(path[k + 1]); changes = true;
                if (k == first) { var portalCenter = Centroid(path[k + 1]); firstPortal = new(host, controlled, path[k], path[k + 1], portal, (portalCenter.X, portalCenter.Z), path.Skip(first).Take(13).ToArray()); }
                NavNote += $" portal={path[k] >> 16}:{path[k] & 0xffff}->{path[k + 1] & 0xffff}";
                break;
            }
            var w = Tri(path[k]); int next = path[k + 1] & 0xffff, l = path[k] >> 16;
            (int a, int b) = w.AB == next ? (w.A, w.B) : w.BC == next ? (w.B, w.C) : (w.C, w.A);
            var pa = Vertex(l, a); var pb = Vertex(l, b);
            points.Add(((pa.X + pb.X) / 2, (pa.Z + pb.Z) / 2));
            if (k == first) { var portalCenter = Centroid(path[k + 1]); firstPortal = new(host, controlled, path[k], path[k + 1], points[^1], (portalCenter.X, portalCenter.Z), path.Skip(first).Take(13).ToArray()); }
        }
        if (!changes && points.Count < 12) { onPath.Add(path[^1]); var end = goals.Contains(path[^1]) ? (X: (double)gx, Z: (double)gz) : (Centroid(path[^1]).X, Centroid(path[^1]).Z); points.Add(end); }
        NavPathTriangles = path.Count;
        NavNote += $" path={path.Count}{(NavJump ? " jump" : "")} next=[{string.Join(",", System.Linq.Enumerable.Select(System.Linq.Enumerable.Take(path, 4), n => $"{n >> 16}:{n & 0xffff}"))}]";
        bool Line(double fx, double fz, (double X, double Z) to)
        {
            int t = start, previous = -1;
            if (!Inside(t, fx, fz))
            {
                if (!Crossing(start, x, z, (fx, fz), me.Y >> 16)) return false;
                t = -1; foreach (int n in Next(start)) if (n >> 16 == layer && onPath.Contains(n) && Inside(n, fx, fz)) t = n;
                if (t < 0) return false;
            }
            if (!Crossing(t, fx, fz, to, fx == x && fz == z ? me.Y >> 16 : null)) return false;
            for (int steps = 0; steps < 256; steps++)
            {
                if (Inside(t, to.X, to.Z)) return true;
                var w = Tri(t); int next = -2;
                foreach (var (i, j, n) in new[] { (w.A, w.B, (int)w.AB), (w.B, w.C, (int)w.BC), (w.C, w.A, (int)w.CA) })
                {
                    int node = n < 0 ? -1 : layer << 16 | n;
                    if (node == previous) continue;
                    var p = Vertex(layer, i); var q = Vertex(layer, j);
                    double d1 = (q.X - p.X) * (fz - p.Z) - (q.Z - p.Z) * (fx - p.X), d2 = (q.X - p.X) * (to.Z - p.Z) - (q.Z - p.Z) * (to.X - p.X);
                    double d3 = (to.X - fx) * (p.Z - fz) - (to.Z - fz) * (p.X - fx), d4 = (to.X - fx) * (q.Z - fz) - (to.Z - fz) * (q.X - fx);
                    if ((d1 >= 0) != (d2 >= 0) && (d3 >= 0) != (d4 >= 0)) { next = node; break; }
                }
                if (next < 0 || !onPath.Contains(next)) return false;
                previous = t; t = next;
            }
            return false;
        }
        bool Clear((double X, double Z) to)
        {
            double dx = to.X - x, dz = to.Z - z, length = Math.Sqrt(dx * dx + dz * dz);
            if (length < 1) return true;
            double ox = -dz / length * 12, oz = dx / length * 12;
            return Line(x, z, to) && Line(x + ox, z + oz, (to.X + ox, to.Z + oz)) && Line(x - ox, z - oz, (to.X - ox, to.Z - oz));
        }
        // At a point already (a stair or ramp's foot, where the one-chord probes admit nothing farther), the live walk
        // reaches on toward a farther point along its walls.
        (double X, double Z)? WalkedAhead(int chosen)
        {
            double cx = points[chosen].X - x, cz = points[chosen].Z - z;
            if (cx * cx + cz * cz > 64) return null;
            for (int k = points.Count - 1; k > chosen; k--)
                if (Walked(actorStart, x, z, points[k], me.Y >> 16)) { _navPortal = null; NavNote += $" walked-ahead={k}:({points[k].X:0},{points[k].Z:0})"; return points[k]; }
            return null;
        }
        for (int k = points.Count - 1; k >= 0; k--) if (Clear(points[k])) { if (WalkedAhead(k) is { } ahead) return ahead; _navPortal = firstPortal is { } selectedPortal ? selectedPortal with { Targeted = k == 0 } : null; NavNote += $" aim={k}:({points[k].X:0},{points[k].Z:0})"; return points[k]; }
        for (int k = points.Count - 1; k >= 0; k--) if (Line(x, z, points[k])) { if (WalkedAhead(k) is { } ahead) return ahead; _navPortal = firstPortal is { } selectedPortal ? selectedPortal with { Targeted = k == 0 } : null; NavNote += $" narrow={k}:({points[k].X:0},{points[k].Z:0})"; return points[k]; }
        var into = Centroid(path[Math.Min(1, path.Count - 1)]);
        if (Crossing(actorStart, x, z, (into.X, into.Z), me.Y >> 16))
        { NavNote += $" centroid=({into.X:0},{into.Z:0})"; return (into.X, into.Z); }
        // The live walk reaches a next point along its walls (a stair or ramp the probes refuse as one chord).
        for (int k = points.Count - 1; k >= 0; k--)
            if (Walked(actorStart, x, z, points[k], me.Y >> 16))
            { NavNote += $" walked={k}:({points[k].X:0},{points[k].Z:0})"; return points[k]; }
        if (path.Count > 1 && Walked(actorStart, x, z, (into.X, into.Z), me.Y >> 16, path[1]))
        { NavNote += $" walked-centroid=({into.X:0},{into.Z:0})"; return (into.X, into.Z); }
        return AlignOrWait();
    }

    /// <summary>Ordinary steering after the graph query. A portal is a crossing, not a point to oscillate around;
    /// a stuck detour must pass the native finite-step query before it can replace the preferred direction.</summary>
    internal static string? NavigationDirection(Xeno.Disc.FieldWalkmesh? mesh, Xeno.Field.IFieldHost host,
        Xeno.Field.FieldInterpreter vm, Fixed3 position, IReadOnlyDictionary<string, (double X, double Z)> ways,
        double aimX, double aimZ, int stuck, int targetActor = -1)
    {
        string? selected = AimButton(ways, aimX, aimZ);
        if (selected == null || mesh == null) return selected;
        int actor = host.ControlledActor, layer = host.ActorLayer(actor); var entity = vm.Entities[actor]; var words = host.Actor(actor);
        if ((uint)layer >= (uint)mesh.Layers.Length - 1 || (entity.Flags0 & 0x41800) != 0 || words.Carrier != 0xff) return selected;
        uint flags = entity.Flags0;
        for (int slot = 1; slot <= 2; slot++) { int member = host.PartyActor(slot); if (member != 0xff && (uint)member < (uint)vm.Entities.Length) flags |= vm.Entities[member].Flags0 & 0x600; }
        var surface = vm.WalkSurface ?? new Xeno.Field.FieldWalkSurface(mesh, host.Ratan2);
        bool StepFor(string button, out Fixed3 step, out int heading)
        {
            step = default; heading = 0;
            if (!ways.TryGetValue(button, out var way) || words.Motion40 != default || (words.Material & 0x42c000) != 0) return false;
            // Invert CameraWays' integer heading, then project 80081f80's velocity without its model writes.
            heading = (int)Math.Round(Math.Atan2(-way.Z, way.X) * 2048 / Math.PI) & 0xfff;
            int rate;
            if ((entity.ObjectFlags & 0x40) == 0) rate = 0x40000;
            else if ((entity.Flags4 & 0x2000) != 0) { if ((entity.Flags4 & 0x20000) != 0) return false; rate = 0x80000; }
            else if ((entity.Flags4 & 0x80000) != 0) rate = 0x40000;
            else
            {
                if (words.ModelRate == 0) return false;
                int speed = (words.ModelSpeed >> 4 << 8) / words.ModelRate;
                int x = unchecked((Xeno.Battling.BattlingMath.Cos(heading) >> 2) * speed) >> 6;
                int z = unchecked(-((Xeno.Battling.BattlingMath.Sin(heading) >> 2) * speed)) >> 6;
                step = new(x & ~0xfff, 0, z & ~0xfff); return true;
            }
            if (words.AnimationSpeed == 0) return false;
            int stride = ((rate / words.AnimationSpeed) >> 8) << 5;
            step = new(unchecked((Xeno.Battling.BattlingMath.Cos(heading) * stride >> 12) * words.ScaleX) & ~0xfff, 0,
                unchecked((-(Xeno.Battling.BattlingMath.Sin(heading) * stride) >> 12) * words.ScaleZ) & ~0xfff);
            return true;
        }
        bool allowSliding = false;
        bool Admitted(string button, bool stable, out int next, out Fixed3 resolved)
        {
            next = -1; resolved = default;
            if (!StepFor(button, out var step, out int heading)) return false;
            if ((words.Material & 0x100) != 0) step = new(step.X >> 1, step.Y, step.Z >> 1);
            var body = new Xeno.Field.FieldWalkSurface.Body { Flags0 = flags, Flags4 = entity.Flags4, Layer = layer,
                Position = position, Velocity = step, WalkHeight = words.WalkHeight, Material = words.Material, Triangles = (short[])words.Triangles.Clone() };
            if (surface.CheckStep(body, step, heading, true, host.PartyActorsSuspended) != 0)
            {
                if (!allowSliding) return false;
                var edge = default(Xeno.Field.FieldWalkSurface.Edge);
                var requested = step;
                if (surface.Step(body, ref step, heading, true, host.PartyActorsSuspended, ref edge) != 0 ||
                    (step.X == 0 && step.Z == 0) || (double)step.X * requested.X + (double)step.Z * requested.Z <= 0) return false;
            }
            // Geometry-query outputs only: commit neither flags nor walk height to the actor.
            body.Velocity = resolved = step;
            if (surface.LayerSurface(body, layer, host.PartyActorsSuspended, out _, out _, out short triangle, out _) != 0) return false;
            next = layer << 16 | (ushort)triangle;
            uint material = surface.MaterialOf(layer, triangle);
            // 80082620 adds a down-slope motion and sets the stand bit: a grounded pad does not control a steep surface.
            return !stable || host.PartyActorsSuspended || (entity.Flags4 & (1u << (layer + 3))) != 0 || (material & 0x400000) == 0;
        }
        // Per-direction admission detail for the portal WAIT note: stride, pre-slide check, slide result and landing.
        string DiagnoseStep(string button)
        {
            if (!StepFor(button, out var step, out int heading)) return $"{button}:nostride(mat={words.Material:x})";
            if ((words.Material & 0x100) != 0) step = new(step.X >> 1, step.Y, step.Z >> 1);
            var body = new Xeno.Field.FieldWalkSurface.Body { Flags0 = flags, Flags4 = entity.Flags4, Layer = layer,
                Position = position, Velocity = step, WalkHeight = words.WalkHeight, Material = words.Material, Triangles = (short[])words.Triangles.Clone() };
            int check = surface.CheckStep(body, step, heading, true, host.PartyActorsSuspended);
            var slid = step; var edge = default(Xeno.Field.FieldWalkSurface.Edge);
            int slide = surface.Step(body, ref slid, heading, true, host.PartyActorsSuspended, ref edge);
            body.Velocity = check == 0 ? step : slid;
            int layerResult = surface.LayerSurface(body, layer, host.PartyActorsSuspended, out _, out _, out short triangle, out _);
            uint material = layerResult == 0 ? surface.MaterialOf(layer, triangle) : 0;
            return $"{button}:h{heading:x}/step({step.X >> 12},{step.Z >> 12})/check{check}/slide{slide}({slid.X >> 12},{slid.Z >> 12})/layer{layerResult}/tri{triangle}/mat{material:x}";
        }
        if (_navPortal is { } portal && ReferenceEquals(portal.Host, host) && portal.Actor == actor && portal.From >> 16 == layer)
        {
            int current = layer << 16 | (ushort)words.Triangles[layer];
            bool Owned(int node) => Array.IndexOf(portal.Nodes, node) >= 0;
            if (!Owned(current) || portal.Targeted && current != portal.From && current != portal.To)
            { NavNote += " portal ownership advanced; pause until the next graph query"; return null; }
            if (!StepFor(selected, out var strideStep, out _))
            { NavWait = true; NavNote += " portal pad motion is not known; WAIT"; return null; }
            double px = portal.Point.X - position.X / 65536.0, pz = portal.Point.Z - position.Z / 65536.0;
            double length2 = (double)strideStep.X * strideStep.X + (double)strideStep.Z * strideStep.Z;
            // Native 80082bb8 starts the requested walk animation after its current-velocity step;
            // the sprite VM later supplies speed. This issues an ordinary pad only, not a crossing proof.
            if (length2 == 0 && current == portal.From)
            { NavNote += " portal animation-start pad"; return selected; }
            bool across = portal.Targeted && current == portal.To;
            bool near = portal.Targeted && length2 > 0 && (px * px + pz * pz) * 65536 * 65536 <= length2;
            bool admitted = Admitted(selected, true, out int preferredNext, out _) && Owned(preferredNext);
            if (near || across || !admitted)
            {
                string? continuation = null; double score = double.MinValue;
                double dx = near || across ? portal.Into.X - position.X / 65536.0 : aimX;
                double dz = near || across ? portal.Into.Z - position.Z / 65536.0 : aimZ;
                bool advance = near || across || preferredNext >= 0 && Owned(preferredNext) && preferredNext != current;
                // Keep every existing strictly admitted direction unchanged. Native wall sliding repairs only
                // the case where the original finite-pad search found no owned continuation. A last pass accepts an
                // admitted stride that stays in the current triangle: near a portal one stride (about five units) can
                // fall short of the shared edge, and the next stride crosses it.
                for (int pass = 0; pass < 3 && continuation == null; pass++)
                {
                    allowSliding = pass != 0; bool requireAdvance = pass < 2;
                    foreach (var pair in ways)
                    {
                        if (!Admitted(pair.Key, true, out int next, out var resolved)) continue;
                        double rx = pass == 0 || resolved == default ? pair.Value.X : resolved.X;
                        double rz = pass == 0 || resolved == default ? pair.Value.Z : resolved.Z;
                        double length = Math.Sqrt(rx * rx + rz * rz);
                        if (length == 0) continue;
                        double dot = (rx * dx + rz * dz) / length;
                        if (dot <= 0 || dot <= score || !Owned(next) ||
                            requireAdvance && advance && next == current || across && next == portal.From) continue;
                        continuation = pair.Key; score = dot;
                    }
                }
                if (continuation == null)
                {
                    if (across) { NavNote += " portal crossed; pause until the next graph query"; return null; }
                    NavWait = true; NavNote += " portal has no admitted controlled pad continuation; WAIT";
                    NavNote += $" current={current & 0xffff} near={near} owned=[{string.Join(",", portal.Nodes.Select(n => n & 0xffff))}] into=({portal.Into.X:0},{portal.Into.Z:0})";
                    foreach (var pair in ways) NavNote += " " + DiagnoseStep(pair.Key);
                    return null;
                }
                NavNote += $" portal-continuation={continuation}"; return continuation;
            }
        }
        if (stuck >= 240 && stuck % 240 < 40)
        {
            int side = (stuck / 240) % 2 == 1 ? 1 : -1;
            string? detour = AimButton(ways, -aimZ * side + aimX * 0.2, aimX * side + aimZ * 0.2);
            if (detour != null && Admitted(detour, true, out _, out _)) { selected = detour; NavNote += $" admitted-detour={detour}"; }
        }
        string? around = RouteFieldAvoidance.Alternative(host, vm, mesh, position, ways, selected, aimX, aimZ, targetActor, out _);
        if (around != null && Admitted(around, true, out _, out _)) { selected = around; NavNote += $" admitted-avoidance={around}"; }
        return selected;
    }

    /// <summary>FIELD:pad:...:aN:pc:HHHH watches, by route step (one run per process).</summary>
    private static readonly Dictionary<int, (int Actor, int Pc)> padPc = new();
    private static int _pcWatchStep = -1; private static bool _pcWatchAway;
    /// <summary>The pc watch fires on arrival: true the first tick the address is reached after the step saw it elsewhere.</summary>
    private static bool PcArrived(bool at, int step)
    {
        if (_pcWatchStep != step) { _pcWatchStep = step; _pcWatchAway = false; }
        if (!at) { _pcWatchAway = true; return false; }
        return _pcWatchAway;
    }

    internal static string? AimButton(IReadOnlyDictionary<string, (double X, double Z)> ways, double aimX, double aimZ)
    {
        string? selected = null; double best = double.MinValue;
        foreach (var (button, way) in ways)
        {
            double length = Math.Sqrt(way.X * way.X + way.Z * way.Z); if (length < 1e-6) continue;
            double score = (way.X * aimX + way.Z * aimZ) / length;
            if (score > best) { best = score; selected = button; }
        }
        return selected;
    }
    internal static string NavigationNote => NavNote;

    // One world-heading to pad-direction owner for fixed hops and scheduled input steps.
    private static string HeadingButton(DiscFieldView view, int heading)
    {
        var ways = new Dictionary<string, (double X, double Z)>(); CameraWays(view, ways);
        string button = "ui_up"; double best = double.MaxValue;
        double hx = Math.Cos(heading * Math.PI / 2048), hz = -Math.Sin(heading * Math.PI / 2048);
        foreach (var (name, way) in ways)
        {
            double length = Math.Sqrt(way.X * way.X + way.Z * way.Z); if (length < 1e-6) continue;
            double miss = 1 - (way.X * hx + way.Z * hz) / length;
            if (miss < best) { best = miss; button = name; }
        }
        return button;
    }

    /// <summary>The hop: the button whose walk heading (a7: pad table less the view heading) is nearest the heading is held for
    /// 90 field frames, the jump (0x80) pressed through field frames 4, 26 and 48; with <paramref name="hold"/> >= 0 the jump is
    /// pressed once and the button let go after <paramref name="hold"/> frames of 100. <paramref name="pressFrame"/> selects
    /// the first jump frame (default 4); the triple jumps are22frames apart. Returns where the body stands after.</summary>
    private async System.Threading.Tasks.Task<string> Hop(TitleLoop loop, DiscFieldView view, int heading, int hold = -1, int pressFrame = 4)
    {
        string button = HeadingButton(view, heading);
        static void Hold(string action, bool pressed) { RouteBattlePlayer.PressInput(action,pressed); }
        Hold(button, true); bool holding = true;
        for (int frame = 0; frame < (hold >= 0 ? 100 : 90) && IsInstanceValid(view); frame++)
        {
            if (hold >= 0 && frame == hold && holding) { Hold(button, false); holding = false; }
            bool jump = frame == pressFrame || hold < 0 && (frame == pressFrame + 22 || frame == pressFrame + 44);
            if (jump) Hold("field_jump", true);
            int vblanks = Math.Max(2, view.FrameVblanks);
            await Step(loop, vblanks);
            if ((frame == pressFrame || frame == pressFrame + 1 || frame is 0 or 4 or 5 or 24 or 70) && IsInstanceValid(view))
            {
                int controlled = view.Host.ControlledActor; var words = view.Host.Actor(controlled);
                view.Host.TryActorPosition(controlled, out var here);
                var nearby = new List<string>();
                for (int actor = 0; actor < view.Interpreter.Entities.Length; actor++)
                    if (actor != controlled && view.Host.TryActorPosition(actor, out var other) && Math.Abs((other.X - here.X) / 65536.0) < 128 && Math.Abs((other.Z - here.Z) / 65536.0) < 128)
                        nearby.Add($"{actor}:({other.X >> 16},{other.Y >> 16},{other.Z >> 16})");
                GD.Print($"DISC_OPENING hop_frame frame={frame} vblanks={vblanks} requested={heading:x} view={view.Host.Camera.ViewHeading:x} button={button} pad={view.State.Input.Buttons:x} at=({here.X >> 16},{here.Y >> 16},{here.Z >> 16}) layer={view.Host.ActorLayer(controlled)} tri=[{string.Join(",", words.Triangles)}] mat={words.Material:x} dir={words.Direction:x} anim={words.Animation} nearby={string.Join(" ", nearby)}");
            }
            if (jump) Hold("field_jump", false);
        }
        if (holding) Hold(button, false);
        await Step(loop, 2);
        if (!IsInstanceValid(view)) return "field left";
        view.Host.TryActorPosition(view.Host.ControlledActor, out var at);
        return $"button={button} at=({at.X >> 16},{at.Y >> 16},{at.Z >> 16}) layer={view.Host.ActorLayer(view.Host.ControlledActor)}";
    }

    private static long Signature(DiscFieldView view)
    {
        long hash = System.Linq.Enumerable.Count(view.Host.OpenWindows());
        foreach (var entity in view.Interpreter.Entities) hash = hash * 31 + entity.Pc * 7 + entity.CurrentSlot;
        return hash;
    }

    /// <summary>Each scheduled actor's running slot and the opcode at its PC.</summary>
    private static string Waits(DiscFieldView view)
    {
        var parts = new List<string>(); var code = view.Interpreter.Code;
        for (int actor = 0; actor < view.Interpreter.Entities.Length; actor++)
        {
            var entity = view.Interpreter.Entities[actor];
            if ((entity.ObjectFlags & 0xf00) == 0 || (entity.Flags4 & 0x100000) != 0 || entity.Pc >= code.Length) continue;
            var info = FieldOpcodes.At(code, entity.Pc);
            parts.Add($"a{actor}:s{entity.CurrentSlot}@{entity.Pc:x4}={(info.Code >= 0x100 ? "fe" + (info.Code & 0xff).ToString("x2") : info.Code.ToString("x2"))}");
        }
        return string.Join(" ", parts);
    }

    // BEGIN PURE UNREACHABLE FOOT POLICY
    internal enum UnreachableFootAction { Ordinary, Ether, Escape, Guard }
    internal readonly record struct UnreachableFootTechnique(int Ability,int Cost,int Descriptor,bool Available,bool Damage,bool FeedbackAllowed);
    internal readonly record struct UnreachableFootPlan(UnreachableFootAction Action,int Ability=-1,int Target=-1);
    internal static class UnreachableFootPolicy
    {
        private const int Opponents=((1<<11)-1)&~7;
        public static bool RingPage(int menu)=>menu is 1 or 2 or 3 or 4 or 7 or 8 or 9 or 10;
        public static bool Ready(bool playerCanAct,bool mounted,bool ready,bool idle,bool committed,bool actorCanAttack,int visible) =>
            playerCanAct && !mounted && ready && idle && !committed && actorCanAttack && visible!=0 && (visible&~Opponents)==0;
        public static bool Eligible(bool playerCanAct,bool mounted,bool ready,bool idle,bool committed,bool actorCanAttack,int visible,int physical) =>
            Ready(playerCanAct,mounted,ready,idle,committed,actorCanAttack,visible) && physical==0;
        public static bool Outnumbered(int visible,int livingParty,bool escapeEnabled) =>
            visible!=0 && (visible&~Opponents)==0 && livingParty!=0 && (livingParty&~7)==0 && escapeEnabled &&
            System.Numerics.BitOperations.PopCount((uint)visible)>System.Numerics.BitOperations.PopCount((uint)livingParty);
        public static UnreachableFootPlan Select(int visible,int selectable,long ep,int reserve,bool retreatFirst,bool escapeEnabled,ReadOnlySpan<UnreachableFootTechnique> techniques)
        {
            if(visible==0 || (visible&~Opponents)!=0)return new(UnreachableFootAction.Ordinary);
            if(retreatFirst && escapeEnabled)return new(UnreachableFootAction.Escape);
            if((selectable&~visible)!=0)return new(UnreachableFootAction.Ordinary);
            int target=-1;for(int slot=3;slot<11;slot++)if((selectable&(1<<slot))!=0){target=slot;break;}
            int ability=-1,cost=int.MaxValue;
            foreach(var candidate in techniques)
            {
                bool opponent=(candidate.Descriptor&0xf000)==0x1000 || (candidate.Descriptor&0xf007)==0x3000;
                if(target<0 || candidate.Ability is <0 or >15 || !candidate.Available || !candidate.Damage || !candidate.FeedbackAllowed || !opponent || (candidate.Descriptor&~0xf001)!=0 ||
                   candidate.Cost<0 || reserve<0 || ep<(long)candidate.Cost+reserve)continue;
                if(candidate.Cost<cost || candidate.Cost==cost && candidate.Ability<ability){ability=candidate.Ability;cost=candidate.Cost;}
            }
            if(ability>=0)return new(UnreachableFootAction.Ether,ability,target);
            return new(escapeEnabled?UnreachableFootAction.Escape:UnreachableFootAction.Guard);
        }
    }
    // END PURE UNREACHABLE FOOT POLICY

    /// <summary>The latest FIELD:X:Z:again point at or before <paramref name="index"/> with only points of
    /// <paramref name="field"/> from it to <paramref name="index"/>; null without one.</summary>
    internal static int? AgainAnchor(List<(int Field, int X, int Z, bool Talk)> route, HashSet<int> anchors, int index, int field)
    {
        for (int i = index; i >= 0 && i < route.Count && route[i].Field == field; i--) if (anchors.Contains(i)) return i;
        return null;
    }

    // BEGIN PURE POINT TOLERANCE POLICY
    internal static int? ParsePointTolerance(string[] parts,bool coordinate)
    {
        int? result=null;
        foreach(string part in parts)
        {
            if(!part.StartsWith("tol",StringComparison.Ordinal))continue;
            if(!coordinate || result.HasValue || !int.TryParse(part.AsSpan(3),System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out int tolerance) || tolerance is <1 or >32)
                throw new ArgumentException("Coordinate :tolNN requires one integer1..32; actor/quad goals keep native arrival checks.");
            result=tolerance;
        }
        return result;
    }
    internal static bool PointArrivalReached(double distance,bool worldMap,bool hopping,int? tolerance) =>
        distance < (tolerance ?? (worldMap ? 12 : hopping ? 4 : 8));
    // END PURE POINT TOLERANCE POLICY

    /// <summary>Ordinary ring input when an uncommitted foot Attack has no native reachable opponent.
    /// Opted-in visible outnumbering retreats first. Otherwise only a refused Approach is replaced; normal recovery keeps priority.</summary>
    private sealed class UnreachableFootPlayer(Action<string> log)
    {
        private readonly RouteFootEtherPolicy _feedback=new();
        private readonly RouteTargetNavigation _targets=new();
        private long _turn=-1;private int _slot=-1,_ability=-1,_target=-1,_tries,_hold,_rest;
        private string? _button;private UnreachableFootAction _action;
        public string? Override(Xeno.Combat.BattleEncounter encounter,RouteBattlePlayer normal,Func<string?> normalInput)
        {
            var state=encounter.State;_feedback.Observe(encounter);
            if(_turn>=0 && (state.Cycle.Requested!=_turn || state.Cycle.Slot!=_slot || state.Cycle.Completed>=_turn))
            {
                log($"unreachable fallback native phase returned cycle={state.Cycle.Requested}/{state.Cycle.Completed} slot={state.Cycle.Slot}");
                _turn=-1;_hold=_rest=0;_button=null;_targets.Reset();
            }
            if(_turn<0)
            {
                if(state.Cycle.Slot is <0 or >2)return normalInput();
                var actor=state[state.Cycle.Slot];int visible=0,selectable=0,physical=0,livingParty=0;
                for(int slot=0;slot<Xeno.Combat.BattleState.SlotCount;slot++)
                {
                    var member=state[slot];bool alive=member.Filled && !member.Hidden && member.Hp>0;
                    if(slot<3){if(alive)livingParty|=1<<slot;continue;}
                    if(alive)visible|=1<<slot;
                    if(alive && state.AbilityTargets.Candidate(member,false))selectable|=1<<slot;
                    if(encounter.IsPlayerTarget(slot))physical|=1<<slot;
                }
                bool actorCanAttack=actor.Filled && actor.Hp>0 && (actor.Status7c&0xc002)==0;
                bool ready=UnreachableFootPolicy.Ready(encounter.PlayerCanAct,actor.Mounted,state.Controls.Ready,
                    state.Selection.Stage==Xeno.Combat.BattleSelectionStage.Idle,state.FormationCommitted,actorCanAttack,visible) && UnreachableFootPolicy.RingPage(state.Controls.Menu);
                bool retreat=ready && !RouteBattlePlayer.Grinding && UnreachableFootPolicy.Outnumbered(visible,livingParty,(actor.CommandTable&0x80)==0);
                if(!retreat)
                {
                    // Preserve normal healing/revival/Ether decisions. Replace only its exact impossible Approach input.
                    string? normalTap=normalInput();
                    if(normalTap!="ui_accept" || !state.Controls.AttackCommand || !ready || physical!=0)return normalTap;
                }
                var techniques=encounter.Techniques;int reserve=int.MaxValue;
                for(int ability=0;ability<techniques.Length;ability++)
                    if(techniques[ability] is { } cure && encounter.TechniqueAvailable(ability) && (cure.Descriptor&0x9000)==0 && encounter.TechniqueRestoresHp(ability))
                        reserve=Math.Min(reserve,cure.Cost);
                if(reserve==int.MaxValue)reserve=0;
                var candidates=new UnreachableFootTechnique[techniques.Length];
                for(int ability=0;ability<techniques.Length;ability++)
                    if(techniques[ability] is { } t)candidates[ability]=new(ability,t.Cost,t.Descriptor,(actor.CommandTable&0x20)==0 && encounter.TechniqueAvailable(ability),encounter.TechniqueDealsEtherDamage(ability),_feedback.Allowed(actor.Slot,ability));
                var plan=UnreachableFootPolicy.Select(visible,selectable,actor.Character.Ep,reserve,retreat,(actor.CommandTable&0x80)==0,candidates);
                if(plan.Action==UnreachableFootAction.Ordinary)return normalInput();
                if(retreat)normal.Turns++;
                _turn=state.Cycle.Requested;_slot=actor.Slot;_action=plan.Action;_ability=plan.Ability;_target=plan.Target;
                _tries=_hold=_rest=0;_button=null;_targets.Reset();
                if(_action==UnreachableFootAction.Ether){normal.Ethers++;_feedback.Arm(_slot,_ability,techniques[_ability]!.Value.Record);}
                else if(_action==UnreachableFootAction.Escape)normal.Escapes++;
                log($"unreachable fallback slot={_slot} visible=0x{visible:x} party=0x{livingParty:x} physical=0x{physical:x} outnumbered={retreat} action={_action} ability={_ability} target={_target} ep={actor.Character.Ep} reserve={reserve}");
            }
            // A queued cast/return or enemy reaction owns its normal clock; never replace it with another command.
            if(!encounter.PlayerCanAct){_hold=_rest=0;_button=null;return null;}
            if(_hold>0){_hold--;return _button;}
            if(_rest>0){_rest--;return null;}
            var selection=state.Selection;
            if(selection.Stage==Xeno.Combat.BattleSelectionStage.List)
            {
                if(_action!=UnreachableFootAction.Ether || selection.Kind!=Xeno.Combat.BattleSelectionKind.Techniques)return Press("ui_cancel");
                if(++_tries>40 || !encounter.TechniqueAvailable(_ability)){RejectEther(encounter,normal);return Press("ui_cancel");}
                int index=selection.Scroll*2+selection.Cursor,delta=_ability-index;
                return Press(delta==0?"ui_accept":delta>=2?"ui_down":delta==1?"ui_right":delta<=-2?"ui_up":"ui_left");
            }
            if(selection.Stage==Xeno.Combat.BattleSelectionStage.Targeting)
            {
                if(_action!=UnreachableFootAction.Ether)return Press("ui_cancel");
                int mask=(selection.Descriptor&7)!=0?state.AbilityTargets.Mask:1<<selection.Target;
                if(RouteFootEtherPolicy.ValidTarget(selection.Target,mask))return Press("ui_accept");
                int direction=_targets.Next(selection.Target,_target,state.AbilityTargets.Mask);
                if(direction<0 || ++_tries>80){RejectEther(encounter,normal);return Press("ui_cancel");}
                return Press(direction switch{0=>"ui_right",1=>"ui_down",2=>"ui_left",_=>"ui_up"});
            }
            int goal=_action==UnreachableFootAction.Ether?4:_action==UnreachableFootAction.Escape?9:3;
            if(state.Controls.Menu==goal)
            {
                if(++_tries>8 && _action!=UnreachableFootAction.Guard){RejectEther(encounter,normal);return null;}
                return Press("ui_accept");
            }
            int next=RingDirection(state.Controls.Menu,goal,state[state.Cycle.Slot].CommandTable);
            if(next<0)
            {
                // An unavailable ordinary escape/technique falls back to native Defend, never to the same impossible Attack.
                _action=UnreachableFootAction.Guard;_tries=0;log("unreachable fallback command unavailable: native Defend");return null;
            }
            return Press(next switch{0=>"ui_right",1=>"ui_down",2=>"ui_left",_=>"ui_up"});
        }
        private void RejectEther(Xeno.Combat.BattleEncounter encounter,RouteBattlePlayer normal)
        {
            _feedback.Disarm();
            bool escape=(encounter.State[encounter.State.Cycle.Slot].CommandTable&0x80)==0 && _action!=UnreachableFootAction.Escape;
            _action=escape?UnreachableFootAction.Escape:UnreachableFootAction.Guard;_tries=0;_targets.Reset();
            if(escape)normal.Escapes++;
            log($"unreachable fallback selector unavailable: native {_action}");
        }
        private string Press(string button){_button=button;_hold=RouteBattlePlayer.Tap-1;_rest=3;return button;}
        private static int RingDirection(int current,int goal,int disabled)
        {
            var first=new Dictionary<int,int>{{current,-1}};var queue=new Queue<int>();queue.Enqueue(current);
            while(queue.Count>0)
            {
                int menu=queue.Dequeue();
                foreach(var entry in Xeno.Disc.BattleEncounterSource.MenuRoutes)
                {
                    if(entry.Menu!=menu)continue;
                    for(int direction=0;direction<4;direction++)
                    {
                        var route=entry.Directions[direction];int destination=route[0];
                        if(route[1]!=0 && (disabled&route[1])!=0)
                        {
                            if(route.Length<4 || route[3]!=0 && (disabled&route[3])!=0)continue;
                            destination=route[2];
                        }
                        if(first.ContainsKey(destination))continue;
                        int step=menu==current?direction:first[menu];if(destination==goal)return step;
                        first[destination]=step;queue.Enqueue(destination);
                    }
                }
            }
            return -1;
        }
    }

    private async System.Threading.Tasks.Task Capture(string what)
    {
        if (_capture == "" || DisplayServer.GetName() == "headless") return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = ViewportCapture.Take(GetViewport());
        string path = _capture.EndsWith(".png", StringComparison.Ordinal) ? _capture[..^4] : _capture;
        path = $"{path}-{++_captures:d2}-{what}.png";
        image.SavePng(path); GD.Print("DISC_OPENING capture " + path);
    }
}
