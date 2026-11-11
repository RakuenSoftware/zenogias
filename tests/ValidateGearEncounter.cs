using Godot;
using System;
using System.Linq;
using System.Text.Json;
using Wol.Engine;
using Xeno.Combat;
namespace Xeno.Tests;

/// <summary>Player-controlled original Gear encounter through the production scene handoff and retained field return.</summary>
public partial class ValidateGearEncounter:Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);loop.Paused=true;
        try
        {
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");
            // --battle=<field>.<formation> and --pilot=<character> qualify another installed Gear roster's slot 0.
            // --world=<earned save> fights with the party at story strength; --progress=<min>..<max> states the story
            // window (variable 0) that save must be in. Without --world the scene keeps the New Game campaign.
            string battle="2.2";int pilot=0;string? worldPath=null;int minimumProgress=-1,maximumProgress=-1;
            foreach(string argument in OS.GetCmdlineUserArgs())
            {
                if(argument.StartsWith("--assets-root=")) {assets.RootPath=argument[14..].TrimEnd('/')+"/";assets.ReloadAssets();if(assets.Failure!="")throw new InvalidOperationException(assets.Failure);}
                else if(argument.StartsWith("--battle="))battle=argument[9..];
                else if(argument.StartsWith("--pilot="))pilot=int.Parse(argument[8..],System.Globalization.CultureInfo.InvariantCulture);
                // --world=<earned save>: the roster (Gear parts, learned Deathblows, resources) a route save earned by play.
                else if(argument.StartsWith("--world="))worldPath=argument[8..];
                else if(argument.StartsWith("--progress="))
                {
                    var range=argument[11..].Split("..");if(range.Length!=2)throw new ArgumentException("--progress takes <min>..<max>.");
                    minimumProgress=int.Parse(range[0],System.Globalization.CultureInfo.InvariantCulture);maximumProgress=int.Parse(range[1],System.Globalization.CultureInfo.InvariantCulture);
                }
            }
            if(worldPath!=null)
            {
                using(var save=JsonDocument.Parse(System.IO.File.ReadAllText(worldPath)))loop.Campaign=XenoWorld.ReadSave(save.RootElement);
                long progress=loop.Campaign.Variables.Read(0,false);
                if(minimumProgress>=0 && (progress<minimumProgress || progress>maximumProgress))throw new InvalidOperationException($"The earned save is at story progress {progress}, outside {minimumProgress}..{maximumProgress} for battle {battle}.");
                GD.Print($"XENO_GEAR_ENCOUNTER_WORLD progress={progress} party={string.Join(',',System.Linq.Enumerable.Select(loop.Campaign.Roster.Active,static member=>member.Id))}");
            }
            else if(minimumProgress>=0)throw new ArgumentException("--progress needs the earned save (--world).");
            foreach(string argument in OS.GetCmdlineUserArgs())if(argument.StartsWith("--assets="))
            {
                string file=argument[9..],folder=System.IO.Path.GetDirectoryName(file)!;
                using var manifest=JsonDocument.Parse(System.IO.File.ReadAllText(file));
                foreach(var asset in manifest.RootElement.EnumerateObject())assets.ResolvedAssets[asset.Name]=System.IO.Path.Combine(folder,asset.Value.GetProperty("file").GetString()!);
                assets.ResolvedAssets["field.15.events"]=System.IO.Path.Combine(folder,"gear-entry.json");
                // Every installed key of the formation (a per-ordering install adds .parties and .party.<order>) moves to the host's launch.
                foreach(var key in System.Linq.Enumerable.ToArray(assets.ResolvedAssets.Keys))if(key=="battle."+battle || key.StartsWith("battle."+battle+".",StringComparison.Ordinal))assets.ResolvedAssets["battle.15.0"+key[("battle."+battle).Length..]]=assets.ResolvedAssets[key];
            }
            bool mixed=Array.Exists(OS.GetCmdlineUserArgs(),static argument=>argument=="--mixed");
            // --route-player: the route validator's visible-state Gear player (levels, learned Deathblows, Wild Smile, Charge).
            bool routePlayer=Array.Exists(OS.GetCmdlineUserArgs(),static argument=>argument=="--route-player");int tickBudget=30000;
            foreach(string argument in OS.GetCmdlineUserArgs())if(argument.StartsWith("--ticks="))tickBudget=int.Parse(argument[8..],System.Globalization.CultureInfo.InvariantCulture);
            // --booster: the second party slot opens its first turn with Booster (page 15h) like a player would;
            // --capture-prefix=<path> saves the HUD on the first command ring and on the first turn-end fuel result.
            bool booster=Array.Exists(OS.GetCmdlineUserArgs(),static argument=>argument=="--booster");int boosterStage=0,drains=0;long boosterFuel=0;bool hudShot=false,drainShot=false;
            // --special-options: on the first mounted turn of slot 0 the player opens Special Options (page 18h), confirms the
            // entry under the cursor, walks the cursor to the last entry and cancels back to the ring (8008cfb8).
            bool specialOptions=Array.Exists(OS.GetCmdlineUserArgs(),static argument=>argument=="--special-options");int specialStage=0,specialWait=0,specialListed=0,specialRefusals=0;
            string capturePrefix="";foreach(string argument in OS.GetCmdlineUserArgs())if(argument.StartsWith("--capture-prefix="))capturePrefix=argument[17..];
            // --decoration-hold=<ticks>: on the first mounted command ring the player waits that long without input (menu time);
            // the cockpit decoration (80088b80) keeps running and <prefix>-decoration<i>.png is saved at each quarter. The battle
            // seed must not move while waiting: the decoration rolls its own generator (docs/BOOT_RUNTIME.md).
            int decorationHold=0,decorationStage=0,decorationStart=0,decorationShots=0;uint decorationSeed=0;
            foreach(string argument in OS.GetCmdlineUserArgs())if(argument.StartsWith("--decoration-hold="))decorationHold=int.Parse(argument[18..],System.Globalization.CultureInfo.InvariantCulture);
            // --expect-order=<c0,c1,..>: the formation is linked once per party slot order (MountedPartyChoice). The scene checks
            // that the live packed party opened its own ordering (key, seated pilots, each slot's active rig), lets slot 0 strike
            // under player input, captures the drawing (--capture=<png>) and passes without fighting on to the result.
            int[]? expectOrder=null;string orderCapture="";
            foreach(string argument in OS.GetCmdlineUserArgs())
            {
                if(argument.StartsWith("--expect-order="))expectOrder=System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(argument[15..].Split(','),static value=>int.Parse(value,System.Globalization.CultureInfo.InvariantCulture)));
                else if(argument.StartsWith("--capture="))orderCapture=argument[10..];
            }
            int orderCaptureTick=-1;bool orderChecked=false;
            bool captured=false;int lastPlaybackTick=0;int partyAttacked=0,partyLanded=0,crossFormHits=0,struckTerms=0;var deathblowShots=new System.Collections.Generic.HashSet<int>();var pendingShots=new System.Collections.Generic.List<(int Tick,int Action)>();int deathblowDelay=120;
            foreach(string argument in OS.GetCmdlineUserArgs())if(argument.StartsWith("--deathblow-delay="))deathblowDelay=int.Parse(argument[18..],System.Globalization.CultureInfo.InvariantCulture);CharacterState? citan=null;long unusedGearFuel=0;
            loop.ChangeField(15);bool invoked=false,sawBattle=false;FieldView? source=null;CharacterState? fei=null;int attacks=0;long initialFuel=0,receipt=0;BattleState? final=null;
            for(int tick=0;tick<tickBudget;tick++)
            {
                if(loop.Failure!="")throw new InvalidOperationException(loop.Failure);
                if(loop.Paused || GetNode<SceneManager>("/root/SceneManager").IsTransitioning) {await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);continue;}
                // A lost encounter leaves for game over: there is no field view to return to.
                if(loop.FieldView is not { } view)
                {
                    if(sawBattle)throw new InvalidOperationException($"The encounter ended without a field return: phase={final?.Phase} attacks={attacks} party_hp={(final==null?"":string.Join('/',new[]{0,1,2}.Select(slot=>final[slot].Filled?final[slot].Hp:0)))}.");
                    await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);continue;
                }
                view.Field.SetPhysicsProcess(false);
                if(!invoked && view.ScriptState!.InitializedCount==view.ScriptState.Entities.Length)
                {
                    invoked=true;source=view;fei=loop.Campaign!.Roster.Get(pilot);initialFuel=fei.Gear.Fuel;
                    if(mixed) {citan=loop.Campaign.Roster.Get(2);unusedGearFuel=citan.Gear.Fuel;}
                    foreach(string argument in OS.GetCmdlineUserArgs())if(argument.StartsWith("--world-out="))
                    {
                        using var output=System.IO.File.Create(argument[12..]);using var writer=new Utf8JsonWriter(output);loop.Campaign!.WriteSave(writer);
                    }

                    view.ScriptEvents!.Start(view.ScriptEvents.ProgramCount-1);view.ScriptEvents.Drain();
                }
                if(view.Encounter is { } encounter)
                {
                    sawBattle=true;final=encounter.State;
                    if(expectOrder!=null && !orderChecked && encounter.PlayerCanAct)
                    {
                        orderChecked=true;
                        // A per-ordering install opens the ordering's own key; a per-(slot, Gear) install opens the one battle,
                        // whose slots activate the live pilots' Gear banks.
                        string expectedKey=assets.ResolvedAssets.ContainsKey("battle.15.0.parties")?"battle.15.0.party."+string.Join('-',expectOrder):"battle.15.0";
                        if(loop.NativeBattleKey!=expectedKey)throw new InvalidOperationException($"The live party opened {loop.NativeBattleKey}, not {expectedKey}.");
                        for(int slot=0;slot<3;slot++)
                        {
                            if(slot>=expectOrder.Length){if(final[slot].Filled)throw new InvalidOperationException($"Slot {slot} is filled past the ordering.");continue;}
                            var seated=final[slot];if(!seated.Filled || seated.Character.Id!=expectOrder[slot] || !seated.Mounted)throw new InvalidOperationException($"Slot {slot} does not seat mounted character {expectOrder[slot]}.");
                            int gearId=seated.Character.Gear.Id;string rig=$"battle-{battle.Replace('.','-')}-"+(gearId==0?"weltall":"gear"+gearId);
                            if(!view.Field.Rigs.TryGetValue(slot.ToString(System.Globalization.CultureInfo.InvariantCulture),out var active) || active.Bank!=rig)throw new InvalidOperationException($"Slot {slot} shows {(active==null?"no rig":active.Bank)}, not {rig}.");
                        }
                        GD.Print($"XENO_PARTY_ORDER_SEATED key={loop.NativeBattleKey} linking={(loop.NativeBattleKey.Contains(".party.")?"ordering":"slot")} order={string.Join(',',expectOrder)} gears={string.Join(',',System.Linq.Enumerable.Select(System.Linq.Enumerable.Range(0,expectOrder.Length),slot=>final[slot].Character.Gear.Id))}");
                    }
                    if(expectOrder!=null && orderCaptureTick<0 && (partyAttacked&1)!=0)orderCaptureTick=tick+deathblowDelay;
                    if(expectOrder!=null && orderCaptureTick>=0 && tick>=orderCaptureTick && tick%4==0)
                    {
                        if(orderCapture!=""){await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var image=GetViewport().GetTexture().GetImage();image.SavePng(orderCapture);}
                        GD.Print($"XENO_PARTY_ORDER_ENCOUNTER_PASS key={loop.NativeBattleKey} order={string.Join(',',expectOrder)} pilot_slot0={final[0].Character.Id} slot0_struck=1 attacks={attacks} player_input=1 capture={(orderCapture==""?"none":orderCapture)}");
                        GetNode<SceneManager>("/root/SceneManager")._Notification((int)NotificationWMCloseRequest);return;
                    }
                    if(!ReferenceEquals(fei,final[0].Character) || !final[0].Mounted)throw new InvalidOperationException("Gear entry detached the canonical pilot.");
                    if(mixed && (!ReferenceEquals(citan,final[1].Character) || final[1].Mounted || !final[3].Filled || final[3].Mounted || !final[4].Mounted))throw new InvalidOperationException("The scene lost an individual combatant's form.");
                    if(mixed && !captured && encounter.PlayerCanAct)
                    {
                        captured=true;
                        foreach(string argument in OS.GetCmdlineUserArgs())if(argument.StartsWith("--capture="))
                        {
                            await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                            using var image=GetViewport().GetTexture().GetImage();image.SavePng(argument[10..]);
                        }
                    }
                    if(mixed && encounter.PlayerCanAct && ((crossFormHits&24)!=24 || final.Cycle.Slot==1 && (partyLanded&2)!=0))encounter.Defend();
                    // A scripted opening or closing (battle events) shows dialogue: confirm it as the route validators do.
                    if(view.Field.Dialogues.Count>0 && tick%20==0)view.Field.AdvanceDialogue();
                    if(capturePrefix!="" && !hudShot && encounter.PlayerCanAct && final.Controls.Menu==0x10 && tick%4==0)
                    {
                        hudShot=true;await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                        using var image=GetViewport().GetTexture().GetImage();image.SavePng(capturePrefix+"-hud.png");GD.Print($"GEAR_HUD_CAPTURE file={capturePrefix}-hud.png slot={final.Cycle.Slot}");
                    }
                    for(int slot=0;slot<3;slot++)if((final.Displays.ActiveMask&(1<<slot))!=0 && final.Displays[slot].Kind==10 && final.Displays[slot].Age==1)
                    {
                        drains++;GD.Print($"GEAR_FUEL_DRAIN slot={slot} amount={final.Displays[slot].Amount} fuel={final[slot].Character.Gear.Fuel}/{final[slot].Character.Gear.MaxFuel}");
                        if(capturePrefix!="" && !drainShot && tick%4==0){drainShot=true;await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var image=GetViewport().GetTexture().GetImage();image.SavePng(capturePrefix+"-drain.png");}
                    }
                    for(int shot=pendingShots.Count-1;shot>=0;shot--)if(tick>=pendingShots[shot].Tick && tick%4==0)
                    {
                        int animation=pendingShots[shot].Action;pendingShots.RemoveAt(shot);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                        using var image=GetViewport().GetTexture().GetImage();image.SavePng($"{capturePrefix}-action{animation}.png");GD.Print($"GEAR_ACTION_CAPTURE action={animation} file={capturePrefix}-action{animation}.png");
                    }
                    bool holding=false;
                    if(decorationHold>0 && decorationStage==0 && encounter.PlayerCanAct && final[final.Cycle.Slot].Mounted && final.Controls.Menu==0x10 && final.Selection.Stage==BattleSelectionStage.Idle)
                    {
                        decorationStage=1;decorationStart=tick;decorationSeed=encounter.World.RandomSeed;
                    }
                    if(decorationStage==1)
                    {
                        holding=true;
                        if(!encounter.PlayerCanAct || final.Controls.Menu!=0x10)throw new InvalidOperationException("The command ring closed while the player waited.");
                        if(encounter.World.RandomSeed!=decorationSeed)throw new InvalidOperationException($"The battle seed moved while the player waited in the menu: {decorationSeed:x8} -> {encounter.World.RandomSeed:x8} after {tick-decorationStart} ticks.");
                        if(capturePrefix!="" && tick-decorationStart>=(decorationShots+1)*decorationHold/4)
                        {
                            decorationShots++;await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                            using var image=GetViewport().GetTexture().GetImage();image.SavePng($"{capturePrefix}-decoration{decorationShots}.png");GD.Print($"GEAR_DECORATION_CAPTURE file={capturePrefix}-decoration{decorationShots}.png waited={tick-decorationStart}");
                        }
                        if(tick-decorationStart>=decorationHold){decorationStage=2;GD.Print($"GEAR_DECORATION_HOLD ticks={tick-decorationStart} slot={final.Cycle.Slot} battle_seed={decorationSeed:x8} unchanged=1");}
                    }
                    int buttons=0;
                    if(booster && boosterStage<2 && (tick&1)==0 && encounter.PlayerCanAct && final.Cycle.Slot==1 && final[1].Mounted)
                    {
                        if(boosterStage==0 && final.Controls.Menu==0x10){buttons=0x2000;boosterStage=1;}
                        else if(boosterStage==1 && final.Controls.Menu==0x15){buttons=0x20;boosterStage=2;boosterFuel=final[1].Character.Gear.Fuel;GD.Print($"GEAR_BOOSTER_ON slot=1 fuel={boosterFuel} status80={final[1].Character.Gear.Status80:x}");}
                        else if(boosterStage==1)throw new InvalidOperationException($"Booster page is not reachable: menu={final.Controls.Menu:x} disabled={final[1].Character.CommandsEnabled:x}.");
                    }
                    else if(specialOptions && specialStage<9 && (tick&1)==0 && encounter.PlayerCanAct && final.Cycle.Slot==0 && final[0].Mounted)
                    {
                        var selection=final.Selection;bool open=selection.Kind==BattleSelectionKind.SpecialOptions && selection.Stage==BattleSelectionStage.List;
                        switch(specialStage)
                        {
                            case 0 when selection.Stage==BattleSelectionStage.Idle && final.Controls.Menu==0x10:buttons=0x1000;specialStage=1;break;
                            case 1:if(final.Controls.Menu!=0x13)throw new InvalidOperationException($"Ether page not reached: menu={final.Controls.Menu:x}.");buttons=0x1000;specialStage=2;break;
                            case 2:if(final.Controls.Menu!=0x18)throw new InvalidOperationException($"Special Options page not reached: menu={final.Controls.Menu:x} disabled={final[0].Character.CommandsEnabled:x}.");buttons=0x20;specialStage=3;break;
                            case 3:
                                if(!open)throw new InvalidOperationException("Confirm on page 18h did not open the Special Options list.");
                                if(++specialWait<8)break;
                                for(int option=0;option<4;option++)if(encounter.SpecialOptionListed(option))specialListed++;
                                if(capturePrefix!=""){await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var image=GetViewport().GetTexture().GetImage();image.SavePng(capturePrefix+"-special.png");}
                                specialRefusals=encounter.SpecialOptionRefusals;buttons=0x20;specialStage=4;specialWait=0;break;
                            case 4:
                                if(selection.Stage==BattleSelectionStage.Targeting){buttons=0x40;break;} // a listed entry opened the target selector: back to the list
                                if(!open)throw new InvalidOperationException("The Special Options list closed on confirm.");
                                if(!encounter.SpecialOptionListed(0) && encounter.SpecialOptionRefusals!=specialRefusals+1)throw new InvalidOperationException("8008cde4 accepted an unlisted Special Option.");
                                buttons=0x4000;specialStage=5;break;
                            case 5 or 6 or 7:buttons=0x4000;specialStage++;break;
                            case 8:
                                if(selection.Cursor!=3)throw new InvalidOperationException($"The Special Options cursor did not stop on the last entry: {selection.Cursor}.");
                                if(++specialWait<8)break;
                                if(capturePrefix!=""){await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var image=GetViewport().GetTexture().GetImage();image.SavePng(capturePrefix+"-special-last.png");}
                                buttons=0x40;specialStage=9;break;
                        }
                        if(specialStage==9 && buttons==0x40)GD.Print($"GEAR_SPECIAL_OPTIONS_OPENED listed={specialListed} refusals={encounter.SpecialOptionRefusals} fuel={final[0].Character.Gear.Fuel} learned={final[0].Character.GearCommandFlags:x} commands={final[0].Character.CommandsEnabled:x}");
                    }
                    else if(specialOptions && specialStage==9 && (tick&1)==0 && encounter.PlayerCanAct)
                    {
                        if(final.Selection.Stage!=BattleSelectionStage.Idle || final.Controls.Menu!=0x18 || !final.Controls.Ready)throw new InvalidOperationException("Cancel did not return to page 18h.");
                        specialStage=10;GD.Print("GEAR_SPECIAL_OPTIONS_CANCELLED page=18");
                    }
                    else if(routePlayer && (tick&1)==0 && encounter.PlayerCanAct && final[final.Cycle.Slot].Mounted)buttons=ValidateTransport.GearCommand(encounter);
                    else if((tick&1)==0 && encounter.PlayerCanAct)
                    {
                        if(mixed && final.Controls.AttackPage && !final.FormationCommitted)
                        {
                            int target=final.Cycle.Slot==0 && encounter.IsPlayerTarget(3)?3:4;
                            if(encounter.IsPlayerTarget(target))final.SelectedTarget=target;
                        }
                        // The Gear policy a player would use (ValidateTransport.GearCommand): build an attack level, spend it
                        // on the strongest learned Deathblow and Charge when fuel runs short.
                        buttons=mixed?(final.Controls.AttackPage?(final.Cycle.Slot==0?0x20:0x80):0x20):final[final.Cycle.Slot].Mounted?ValidateTransport.GearCommand(encounter):final.Controls.AttackPage?0x80:0x20;
                    }
                    else if(final.Phase==BattlePhase.Victory && tick%10==0)buttons=0x20;
                    if(holding)buttons=0;
                    view.SetSourceInput(buttons);
                    if(final.Phase==BattlePhase.Defeat)
                    {
                        var party=new System.Text.StringBuilder();
                        for(int slot=0;slot<3;slot++)if(final[slot].Filled)party.Append($" slot{slot}=character{final[slot].Character.Id}{(final[slot].Guest?"(guest)":"")}:{final[slot].Hp}/{final[slot].MaxHp}");
                        var enemies=new System.Text.StringBuilder();
                        for(int slot=3;slot<BattleState.SlotCount;slot++)if(final[slot].Filled)enemies.Append($" slot{slot}:{final[slot].Hp}/{final[slot].MaxHp}");
                        throw new InvalidOperationException($"The party was defeated in battle {battle} after {attacks} attacks:{party} enemies:{enemies}.");
                    }
                    var playback=final.Queue.Playback;if(playback.Requested!=receipt && playback.AwaitingPlayback)
                    {
                        receipt=playback.Requested;lastPlaybackTick=tick;if(playback.Current.Kind==BattleActionKind.Attack) {attacks++;
                            int actor=final.Queue.Actor!.Slot,target=playback.Current.Target;if(actor<3) {partyAttacked|=1<<actor;if(playback.Current.Impact[target].Amount>0)partyLanded|=1<<actor;}
                            if(final[actor].Mounted!=final[target].Mounted)crossFormHits|=1<<actor;
                            GD.Print($"BATTLE_STRIKE actor={final.Queue.Actor!.Slot} target={playback.Current.Target} damage={playback.Current.Impact[playback.Current.Target].Amount} kind={playback.Current.Impact[playback.Current.Target].Type} record={playback.Current.DamageRecord} action={playback.Current.Animation}");
                            // Party Gear actions past the basic attacks (Deathblows, Wild Smile) are captured mid-drawing, once per action.
                            if(capturePrefix!="" && actor<3 && final[actor].Mounted && playback.Current.Animation>=35 && !deathblowShots.Contains(playback.Current.Animation)){deathblowShots.Add(playback.Current.Animation);pendingShots.Add((tick+deathblowDelay,playback.Current.Animation));}
                            if((struckTerms&(1<<actor))==0 && final[actor].Mounted && final[target].Mounted)
                            {
                                struckTerms|=1<<actor;var ag=final[actor].Character.Gear;var tg=final[target].Character.Gear;
                                GD.Print($"GEAR_STRIKE_TERMS actor={actor} gear={ag.Id} engine={ag.EngineId} output={ag.EngineOutput} scale={ag.PowerScale} attr56={ag.Attribute56} target_gear={tg.Id} armour={tg.Armour} armour_bonus={tg.ArmourBonus}");
                            }}
                    }
                    if(playback.AwaitingPlayback && tick-lastPlaybackTick>2400)throw new InvalidOperationException($"Drawing stalled: actor={final.Queue.Actor!.Slot} kind={playback.Current.Kind} receipt={receipt} effects_active={view.ScriptState!.Effects.Active} gears={string.Join(";",System.Linq.Enumerable.Select(view.ScriptState!.Cinematic!.Gears,g=>g==null?"-":$"ready={g.Ready},defer={g.Defer},busy={g.Busy},gen={g.Generation}/{g.Initialized}/{g.Done},ticket={g.Ticket}/{g.CompletedTicket},owner={g.Owner},queue=[{string.Join("|",System.Linq.Enumerable.Select(g.Queue,q=>q.Variant+":"+q.Action+":"+q.Ticket))}]"))} flows={(view.ScriptEvents==null?"":string.Join(",",System.Linq.Enumerable.Select(System.Linq.Enumerable.Where(System.Linq.Enumerable.Range(0,view.ScriptEvents.ProgramCount),slot=>view.ScriptEvents.Status(slot) is Wol.Engine.Flow.FlowStatus.Running or Wol.Engine.Flow.FlowStatus.Delayed or Wol.Engine.Flow.FlowStatus.AwaitingPresentation or Wol.Engine.Flow.FlowStatus.AwaitingSignal),slot=>view.ScriptProgramNames[slot]+"@"+view.ScriptEvents.Instruction(slot)+view.ScriptEvents.Status(slot))))}.");
                    if(tick%600==0 && playback.AwaitingPlayback)
                    {
                        var gears=view.ScriptState!.Cinematic!.Gears;var g=(uint)final.Cycle.Slot<(uint)gears.Length?gears[final.Cycle.Slot]:null; // On-foot enemies own no Gear record.
                        if(g!=null)
                        GD.Print($"BATTLE_STATE phase={final.Phase} cycle={final.Cycle.Stage} slot={final.Cycle.Slot} playback={playback.Requested}/{playback.Completed} action={playback.Current.Kind} pos={final[final.Cycle.Slot].Position} owner={g.Owner} busy={g.Busy} target={g.Target} snapshot={g.TargetSnapshot} callbacks=d:{g.Distance.Active}/{g.Distance.Ready}/{g.Distance.Consumed} g:{g.Ground.Active}/{g.Ground.Ready}/{g.Ground.Consumed} t:{g.Timer.Active}/{g.Timer.Ready}/{g.Timer.Consumed} fuel={fei!.Gear.Fuel}");
                        
                    }
                }
                else if(sawBattle && final is { Phase:BattlePhase.Defeat })throw new InvalidOperationException($"The party was defeated in battle {battle} after {attacks} attacks (the encounter closed on its defeat).");
                else if(sawBattle && ReferenceEquals(view,source))
                {
                    if(final is not { Phase:BattlePhase.Victory } || !final.Rewards.Finalized || attacks==0 || fei!.Gear.Fuel>=initialFuel)throw new InvalidOperationException("Gear victory bypassed attacks, fuel or original results.");
                    if(mixed && (partyLanded!=3 || partyAttacked!=3 || (crossFormHits&3)!=3 || (crossFormHits&24)!=24 || citan!.Gear.Fuel!=unusedGearFuel))throw new InvalidOperationException($"Mixed scene did not exercise its shared actors: party={partyAttacked} cross_form={crossFormHits}.");
                    if(mixed)GD.Print($"XENO_MIXED_SCENE_PASS mounted_party=1 on_foot_party=1 mounted_enemy=1 on_foot_enemy=1 cross_form_actors={crossFormHits} original_drawings=1 shared_results=1 retained_field_return=1");
                    if(booster && (boosterStage!=2 || drains==0))throw new InvalidOperationException("The Booster was not engaged or drained no fuel at a turn end.");
                    if(specialOptions && specialStage!=10)throw new InvalidOperationException("The Special Options list was never opened and cancelled.");
                    if(decorationHold>0 && decorationStage!=2)throw new InvalidOperationException("The player never waited on a mounted command ring.");
                    GD.Print($"XENO_GEAR_ENCOUNTER_PASS booster={(booster?1:0)} special_options={(specialOptions?1:0)} decoration_hold={decorationHold} fuel_drains={drains} battle={battle} pilot={pilot} gear={fei.Gear.Id} player_input=1 attacks={attacks} fuel_spent={initialFuel-fei.Gear.Fuel} canonical_pilot=1 retained_field_return=1 original_results=1");
                    GetNode<SceneManager>("/root/SceneManager")._Notification((int)NotificationWMCloseRequest);return;
                }
                loop._PhysicsProcess(1d/loop.SceneTickHz);if(tick%4==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            throw new InvalidOperationException("The original Gear encounter did not return after player attacks.");
        }
        catch(Exception error) {GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
