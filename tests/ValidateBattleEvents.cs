using Godot;
using System;
using System.Text.Json;
using Wol.Engine;
using Xeno.Combat;
namespace Xeno.Tests;

/// <summary>One installed battle whose event runs around native combat: the opening to its OP22, player-commanded
/// combat, the closing run at battle end and the result the retained field reads. Inputs are ordinary pad buttons.
/// Arguments: --assets-root=, --battle=FIELD:FORMATION, --expect=victory|defeat, --capture-prefix=, and either
/// --entry= (tests/validate_battle_events.py: field 15 hosts the launch, for a new campaign or an earned --world=) or --world= with
/// --field= (an earned campaign enters the field whose own script launches the battle). --chain=FIELD:FORMATION requires the
/// battle's event to queue that formation (OP24, 801e7700) and the chained battle to run before the field returns.</summary>
public partial class ValidateBattleEvents:Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);loop.Paused=true;
        try
        {
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");string entry="",battle="",prefix="",chain="";bool lose=false;int host=15;
            foreach(string argument in OS.GetCmdlineUserArgs())
            {
                if(argument.StartsWith("--assets-root=")){assets.RootPath=argument[14..].TrimEnd('/')+"/";assets.ReloadAssets();if(assets.Failure!="")throw new InvalidOperationException(assets.Failure);}
                else if(argument.StartsWith("--entry="))entry=argument[8..];
                else if(argument.StartsWith("--world=")){using var saved=JsonDocument.Parse(System.IO.File.ReadAllText(argument[8..]));loop.Campaign=XenoWorld.ReadSave(saved.RootElement);}
                else if(argument.StartsWith("--field="))host=int.Parse(argument[8..]);
                else if(argument.StartsWith("--battle="))battle=argument[9..].Replace(':','.');
                else if(argument.StartsWith("--capture-prefix="))prefix=argument[17..];
                else if(argument.StartsWith("--chain="))chain=argument[8..].Replace(':','.');
                else if(argument=="--expect=defeat")lose=true;
                else if(argument!="--expect=victory")throw new ArgumentException("Unknown argument: "+argument);
            }
            if(battle=="" || (entry=="")==(host==15))throw new ArgumentException("Supply --battle and either --entry (optionally with an earned --world) or --world with --field.");
            if(entry!="")
            {
                assets.ResolvedAssets["field.15.events"]=entry;
                foreach(string suffix in new[]{"",".combat",".cinematic"})assets.ResolvedAssets["battle.15.0"+suffix]=assets.ResolvedAssets["battle."+battle+suffix];
                // The chained formation is looked up in the launching field's table, here the host's.
                if(chain!="")foreach(string suffix in new[]{"",".combat",".cinematic"})assets.ResolvedAssets["battle.15."+chain.Split('.')[1]+suffix]=assets.ResolvedAssets["battle."+chain+suffix];
            }
            loop.ChangeField(host);bool invoked=false,sawBattle=false,combatSeen=false,haltedInCombat=false,endRequested=false,scriptedDefeat=false,hadScript=false;FieldView? source=null;BattleState? final=null;
            int inputs=0,openingTicks=0,openingDialogues=0,closingTicks=0,closingDialogues=0,combatDialogues=0,attacks=0,captures=0,resumedInCombat=0;long receipt=0;bool dialogueOpen=false;int dialogueTick=-1;
            BattleClosing closing=BattleClosing.Pending;BattleEncounter? current=null;int chained=0;string firstSummary="";BattleExit exit=default;bool cancelled=false,delivered=false;int variable0=0;
            async System.Threading.Tasks.Task Capture(string name)
            {
                if(prefix=="")return;captures++;
                await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                using var image=GetViewport().GetTexture().GetImage();image.SavePng(prefix+name+".png");
            }
            for(int tick=0;tick<60000;tick++)
            {
                if(loop.Failure!="")throw new InvalidOperationException(loop.Failure);
                if(loop.Paused || GetNode<SceneManager>("/root/SceneManager").IsTransitioning){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);continue;}
                var view=loop.FieldView!;view.Field.SetPhysicsProcess(false);
                if(!invoked && view.ScriptState!.InitializedCount==view.ScriptState.Entities.Length)
                {
                    invoked=true;source=view;loop.Campaign!.Variables.Write(BattleEncounter.FieldResultVariable,0x7777);
                    if(entry!=""){view.ScriptEvents!.Start(view.ScriptEvents.ProgramCount-1);view.ScriptEvents.Drain();}
                }
                if(entry=="" && view.Encounter==null && !sawBattle)view.Field.AdvanceDialogue();
                if(view.Encounter!=null && chained==0 && loop.NativeBattle is { } launched && launched.Field+"."+launched.Formation!=battle && entry=="" && view.Encounter!=current && current==null)throw new InvalidOperationException($"The field launched battle {launched.Field}:{launched.Formation}.");
                if(view.Encounter is { } started && started!=current)
                {
                    if(current!=null)
                    {
                        // The finished battle did not return to the field: its event queued the next formation.
                        var next=loop.NativeBattle!.Value;chained++;
                        if(chain=="" || loop.ChainedBattles!=chained || next.Formation!=int.Parse(chain.Split('.')[1]) || source!.Field.IsInsideTree())throw new InvalidOperationException($"Unexpected chained battle {next.Field}:{next.Formation} entry={next.Entry} chained={loop.ChainedBattles}.");
                        if(closing!=BattleClosing.Finished || variable0!=0xff)throw new InvalidOperationException("The first battle chained before its closing run finished.");
                        firstSummary=$"first_exit={exit} first_closing_ticks={closingTicks} first_attacks={attacks}";
                        GD.Print($"BATTLE_EVENT_CHAINED tick={tick} formation={next.Formation} entry={next.Entry} {firstSummary}");
                        closing=BattleClosing.Pending;openingTicks=0;openingDialogues=0;closingTicks=0;closingDialogues=0;combatSeen=false;haltedInCombat=false;endRequested=false;scriptedDefeat=false;receipt=0;dialogueOpen=false;
                    }
                    current=started;
                }
                if(view.Encounter is { } encounter)
                {
                    sawBattle=true;final=encounter.State;var script=final.Script;hadScript=script is { EventInstalled:true };if(!hadScript)script=null;int buttons=0;
                    bool open=view.Field.Dialogues.Count>0,opened=open && !dialogueOpen;dialogueOpen=open;
                    bool finished=final.Cycle.Stage==TurnStage.Finished;
                    if(script!=null)
                    {
                        if(script.Closing!=closing)
                        {
                            closing=script.Closing;variable0=script.Variables[0];
                            GD.Print($"BATTLE_EVENT_CLOSING stage={closing} tick={tick} phase={final.Phase} variable0={variable0} party_flags={script.Variables[16]:x},{script.Variables[17]:x},{script.Variables[18]:x} halted={script.Halted}");
                        }
                        endRequested|=script.EndRequested;scriptedDefeat|=script.ScriptedDefeat;
                        if(!finished && !script.CombatActive)
                        {
                            if(combatSeen)resumedInCombat++;else {openingTicks++;if(opened){openingDialogues++;GD.Print($"BATTLE_EVENT_OPENING_DIALOGUE tick={tick}");dialogueTick=tick;}}
                        }
                        else if(closing==BattleClosing.Running)
                        {
                            closingTicks++;if(opened){closingDialogues++;GD.Print($"BATTLE_EVENT_CLOSING_DIALOGUE tick={tick}");}
                            if(closingTicks is 120 or 600)await Capture("closing"+closingTicks);
                        }
                        else if(opened)combatDialogues++;
                        if(!combatSeen && script.CombatActive){combatSeen=true;haltedInCombat=script.Halted;GD.Print($"BATTLE_EVENT_COMBAT tick={tick} opening_ticks={openingTicks} halted={script.Halted} camera_mode={script.CameraMode}");}
                    }
                    else combatSeen=true;
                    if(dialogueTick>=0 && tick==dialogueTick+15 && open){dialogueTick=-1;await Capture("opening");}
                    if(open){if(tick%20==0)view.Field.AdvanceDialogue();} // the confirm action, as the other route validators press it
                    else if((tick&1)==0 && encounter.PlayerCanAct)
                    {
                        if(lose)encounter.Defend();
                        else {var actor=final[final.Cycle.Slot];buttons=final.Controls.AttackPage && !actor.Mounted?(final.RemainingAp>=3?0x20:final.RemainingAp>=2?0x10:0x80):0x20;inputs++;}
                    }
                    else if(finished && final.Phase==BattlePhase.Victory && tick%10==0)buttons=0x20;
                    view.SetSourceInput(buttons);
                    var playback=final.Queue.Playback;
                    if(playback.Requested!=receipt && playback.AwaitingPlayback){receipt=playback.Requested;if(playback.Current.Kind==BattleActionKind.Attack && final.Queue.Actor!.Slot<3)attacks++;}
                    if(finished && final.Phase==BattlePhase.Defeat && !lose)throw new InvalidOperationException("The player lost the battle.");
                    exit=encounter.Exit;cancelled=final.Rewards.Cancelled;delivered=final.Rewards.Delivered;
                    if(tick%1800==0)GD.Print($"BATTLE_EVENT_STATE tick={tick} phase={final.Phase} stage={final.Cycle.Stage} active={script?.CombatActive} closing={closing} effects={view.ScriptState!.Effects.Active} dialogues={view.Field.Dialogues.Count} party_hp={final[0].Hp} enemy_hp={(final[3].Filled?final[3].Hp:-1)} inputs={inputs} attacks={attacks}");
                }
                else if(sawBattle && loop.NativeBattle==null)
                {
                    // The outcome's last tick finishes the closing run, shows nothing more and retires the scene at once.
                    if(final is { Script:{ } last }){closing=last.Closing;variable0=last.Variables[0];endRequested|=last.EndRequested;scriptedDefeat|=last.ScriptedDefeat;}
                    if(final!=null){exit=(BattleExit)final.Rewards.ExitMode;cancelled=final.Rewards.Cancelled;delivered=final.Rewards.Delivered;}
                    int result=loop.Campaign!.Variables.Read(BattleEncounter.FieldResultVariable,false);
                    var expected=lose?BattleExit.ScriptedDefeat:BattleExit.Victory;
                    if(final==null || final.Phase!=(lose?BattlePhase.Defeat:BattlePhase.Victory) || exit!=expected || result!=(int)expected)throw new InvalidOperationException($"The battle returned phase={final?.Phase} exit={exit} field_result={result}.");
                    if(!lose && attacks==0)throw new InvalidOperationException("The victory bypassed player attacks.");
                    if(chain!="" && chained!=1)throw new InvalidOperationException("The queued formation did not run before the field returned.");
                    if(hadScript && (closing!=BattleClosing.Finished || variable0!=0xff || openingTicks==0))throw new InvalidOperationException($"The event did not run around combat: closing={closing} variable0={variable0} opening_ticks={openingTicks}.");
                    if(endRequested!=cancelled || cancelled && delivered || lose && delivered || lose && !scriptedDefeat)throw new InvalidOperationException("The result program disagrees with the event's end and defeat flags.");
                    if(resumedInCombat!=0 && haltedInCombat)throw new InvalidOperationException("A halted event ran during combat.");
                    GD.Print($"XENO_BATTLE_EVENT_PASS battle={battle} exit={exit} field_result={result} opening_ticks={openingTicks} opening_dialogues={openingDialogues} halted_in_combat={(haltedInCombat?1:0)} event_slices_in_combat={resumedInCombat} combat_dialogues={combatDialogues} closing_ticks={closingTicks} closing_dialogues={closingDialogues} variable0={variable0} awards_cancelled={(cancelled?1:0)} awards_delivered={(delivered?1:0)} scripted_defeat={(scriptedDefeat?1:0)} attacks={attacks} captures={captures} retained_field_return=1"+(chain!=""?$" chained_battle={chain} {firstSummary}":""));
                    GetNode<SceneManager>("/root/SceneManager")._Notification((int)NotificationWMCloseRequest);return;
                }
                loop._PhysicsProcess(1d/loop.SceneTickHz);if(tick%4==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            throw new InvalidOperationException("The battle did not return.");
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
