using Godot;
using System;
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
                foreach(string suffix in new[]{"",".combat",".cinematic"})assets.ResolvedAssets["battle.15.0"+suffix]=assets.ResolvedAssets["battle."+battle+suffix];
            }
            bool mixed=Array.Exists(OS.GetCmdlineUserArgs(),static argument=>argument=="--mixed");
            bool captured=false;int lastPlaybackTick=0;int partyAttacked=0,partyLanded=0,crossFormHits=0;CharacterState? citan=null;long unusedGearFuel=0;
            loop.ChangeField(15);bool invoked=false,sawBattle=false;FieldView? source=null;CharacterState? fei=null;int attacks=0;long initialFuel=0,receipt=0;BattleState? final=null;
            for(int tick=0;tick<30000;tick++)
            {
                if(loop.Failure!="")throw new InvalidOperationException(loop.Failure);
                if(loop.Paused || GetNode<SceneManager>("/root/SceneManager").IsTransitioning) {await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);continue;}
                var view=loop.FieldView!;view.Field.SetPhysicsProcess(false);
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
                    int buttons=0;if((tick&1)==0 && encounter.PlayerCanAct)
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
                            GD.Print($"BATTLE_STRIKE actor={final.Queue.Actor!.Slot} target={playback.Current.Target} damage={playback.Current.Impact[playback.Current.Target].Amount} kind={playback.Current.Impact[playback.Current.Target].Type}");}
                    }
                    if(playback.AwaitingPlayback && tick-lastPlaybackTick>2400)throw new InvalidOperationException($"Drawing stalled: actor={final.Queue.Actor!.Slot} kind={playback.Current.Kind} receipt={receipt}.");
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
                    GD.Print($"XENO_GEAR_ENCOUNTER_PASS battle={battle} pilot={pilot} gear={fei.Gear.Id} player_input=1 attacks={attacks} fuel_spent={initialFuel-fei.Gear.Fuel} canonical_pilot=1 retained_field_return=1 original_results=1");
                    GetNode<SceneManager>("/root/SceneManager")._Notification((int)NotificationWMCloseRequest);return;
                }
                loop._PhysicsProcess(1d/loop.SceneTickHz);if(tick%4==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            throw new InvalidOperationException("The original Gear encounter did not return after player attacks.");
        }
        catch(Exception error) {GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
