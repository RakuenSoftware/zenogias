using Godot;
using System;
using System.Collections.Generic;
using System.Text.Json;
using Wol.Engine.Flow;

namespace Xeno;

public partial class FieldView : IFlowPresentation<XenoPresentation>
{
    public FlowRuntime<XenoWorld, XenoPresentation>? ScriptEvents { get; private set; }
    /// <summary>The world map's task owner while this view hosts the map.</summary>
    public WorldMapTasks? WorldMapTasks { get; private set; }

    /// <summary>
    /// Hosts the world map: no converted program and no flows. The scene state carries the party leader's entity (actor
    /// 1); the map's own owner runs every frame (<see cref="WorldMapTasks"/>). The campaign is the live one.
    /// </summary>
    public void LoadWorldMap(XenoWorld campaign, int disc, int configuration)
    {
        string host=System.FormattableString.Invariant($"{{\"schema\":1,\"presentation_hz\":30,\"catalog\":[],\"errors\":[],\"source\":{{\"field\":1024,\"worldmap\":{configuration},\"variable_signed\":{{}}}},\"worldmap_host\":{{\"disc\":{disc},\"configuration\":{configuration}}},")+
            "\"world\":{\"entities\":{\"1\":{\"enabled\":true,\"initialized\":true,\"update_tick\":0,\"flags0\":16384,\"flags4\":0,\"destination\":{\"x\":0,\"z\":0},\"dialogue_style\":{\"x\":0,\"y\":0,\"width\":0,\"height\":0,\"flags\":0}}},\"initialized_count\":1,\"requests\":{},\"input\":{\"buttons\":0,\"accumulated\":0,\"pressed\":0,\"serial\":0}}}";
        using var document=JsonDocument.Parse(host);
        LoadTypedEvents(document.RootElement,campaign);
    }

    /// <summary>Encounters are armed only when every formation the map can select here (the regions a party on foot
    /// reaches, the weight row of the current progress, 80075ecc) has an installed battle; a partial table would change
    /// the retail odds. Map battles still come from the converted battle content.</summary>
    private bool WorldMapArmed(WorldMapPackage package,XenoWorld campaign)
    {
        int row=package.EncounterRow(campaign.Variables.Read(0,false));
        foreach(int region in package.FootRegions())
        {
            int source=package.Regions[region].Source;
            for(int formation=0;formation<16;formation++)
            {
                if(package.Regions[region].Weights[row*16+formation]==0)continue;
                string key=$"battle.{source}.{formation}";
                if(!_assets.ResolvedAssets.ContainsKey(key) && !_assets.ResolvedAssets.ContainsKey(key+".parties"))return false;
            }
        }
        return true;
    }
    public XenoFieldState? ScriptState { get; private set; }
    private string[] _scriptProgramNames=[];
    private Wol.Engine.SceneManager _sceneManager=null!;
    private Action<XenoWorld,int>? _inputButtons;
    private Action<XenoWorld>? _clearInputEdges;
    private Action<XenoWorld,bool>? _writeMenuOpen;
    private Action<XenoWorld>? _advanceClock;
    private Action<XenoWorld,long>? _writePartyRevision;
    private XenoScreenSprites? _screenSprites;
    /// <summary>Publishes a party the organisation screen changed to every event that observes party membership.</summary>
    public void PartyReorganized() { if (ScriptEvents!=null && ScriptState!=null) _writePartyRevision!(ScriptEvents.World,ScriptState.PartyRevision+1); }
    private readonly Dictionary<string,(int Interact,int Contact)> _interactionPrograms = new();
    /// <summary>Install a fully bound program against the actual campaign and this rendered scene.</summary>
    public void LoadTypedEvents(JsonElement program, XenoWorld? campaign = null,FieldCheckpointState? checkpoint=null,ReadOnlySpan<int> programSlots=default)
    {
        if (ScriptEvents != null) throw new InvalidOperationException("Retire the current field program before replacing it.");
        _loop = GetNode<TitleLoop>("/root/TitleLoop"); _assets = GetNode<XenogearsAssets>("/root/XenogearsAssets");
        _sceneManager=GetNode<Wol.Engine.SceneManager>("/root/SceneManager"); _interactionPrograms.Clear();
        PrepareRigAssets(program);
        var bindings = new XenoSceneBindings(program, Field, _loop.Audio, _assets.AudioAsset, _assets.PortraitAsset, BindCharacter, BindRig,checkpoint,PartyActors,campaign,GearSlotActors) { PaletteFades=PaletteFades, WalkLayers=WalkLayers, ScreenPicture=ScreenPicture, TextureRegions=TextureRegions, Vram=Vram };
        if(Vram!=null){Vram.Complete=receipt=>ScriptEvents?.Complete(receipt)==true;Vram.Display=()=>XenoVramPictures.CaptureDisplay(Field);}
        if(Encounter==null)bindings.Field.GearGraphics=_loop.FieldGearGraphics;
        WorldMapTasks? worldMapTasks=null;
        if(program.TryGetProperty("worldmap_host",out var mapHost))
        {
            // The map's typed tables decoded from the installed disc, its owner and its tasks (no flows run on the map).
            var package=_assets.WorldMap(mapHost.GetProperty("disc").GetInt32(),mapHost.GetProperty("configuration").GetInt32());
            var owner=new WorldMapEncounters(package,WorldMapArmed(package,campaign??throw new InvalidOperationException("The world map runs on the live campaign; none is loaded.")));
            bindings.BindWorldMap(owner);
            // The map party leader walks at the retail speed (map units per 30 Hz frame, 0x8008a384), 64 map units to the metre.
            Field.MovementSpeed=package.Program.FootSpeed*30f/64f;
            var banks=new System.Collections.Generic.List<int>();
            for(int bank=0;bank<Definition.CharacterAssets.Length;bank++)if(!string.IsNullOrEmpty(Definition.CharacterAssets[bank]))banks.Add(bank);
            var mapDisc=_assets.Discs.Disc(mapHost.GetProperty("disc").GetInt32());
            worldMapTasks=bindings.BindWorldMapTasks(owner,banks.ToArray(),WorldMapTasks.Music.Load(_assets.Sound(mapDisc),mapDisc,package.Program,package.Configuration));
        }
        var catalog = program.GetProperty("catalog"); var programs = new FlowProgram<XenoWorld, XenoPresentation>[programSlots.IsEmpty?catalog.GetArrayLength():programSlots.Length]; int slot = 0;
        _scriptProgramNames=new string[programs.Length];
        while(slot<programs.Length)
        {
            var authored=catalog[programSlots.IsEmpty?slot:programSlots[slot]];
            _scriptProgramNames[slot]=authored.GetProperty("id").GetString()!;
            try { programs[slot] = FlowProgram<XenoWorld, XenoPresentation>.Compile(authored, bindings, waitSignal: slot, observerSlot: slot); }
            catch (Exception error) { throw new ArgumentException("Cannot bind installed field controller " + authored.GetProperty("id").GetString(), error); }
            slot++;
        }
        if (Encounter!=null) _battleCameraCommand=bindings.BindPresentation(program.GetProperty("battle_camera"))(campaign!);
        bindings.Seal(); _screenSprites=bindings.ScreenSprites; _inputButtons=bindings.InputButtons; _clearInputEdges=bindings.ClearInputEdges; _writeMenuOpen=bindings.WriteMenuOpen; _advanceClock=bindings.AdvanceClock; _writePartyRevision=bindings.WritePartyRevision;
        // Validate all native addresses before publishing a live program or replacing interactions.
        if (program.TryGetProperty("interactions",out var interactions)) foreach (var interaction in interactions.EnumerateObject())
        {
            int actor = int.Parse(interaction.Name, System.Globalization.CultureInfo.InvariantCulture);
            if ((uint)actor >= bindings.Field.Entities.Length || !Field.Actors.ContainsKey(interaction.Name)) throw new ArgumentException("An interaction has no installed actor.");
            bool contact = interaction.Value.TryGetProperty("contact", out var touch) && touch.GetBoolean(), interact = interaction.Value.TryGetProperty("interact", out var confirm) && confirm.GetBoolean();
            string interactId="field.interact."+interaction.Name+".2",contactId="field.interact."+interaction.Name+".3";
            int interactSlot=-1,contactSlot=-1;
            for (int index=0;index<programs.Length;index++)
            {
                if (programs[index].StartAction==interactId) interactSlot=index;
                if (programs[index].StartAction==contactId) contactSlot=index;
            }
            if (interact && interactSlot<0 || contact && contactSlot<0) throw new ArgumentException("An interaction has no installed WOL request flow.");
            _interactionPrograms.Add(interaction.Name,(interactSlot,contactSlot));
        }
        if (campaign==null) campaign=bindings.CreateCampaign(program);
        bindings.ReleaseAuthoring();
        ScriptEvents = new(campaign, programs, this, bindings.ClockObservers); ScriptState = bindings.Field; ScriptState.Events = ScriptEvents;
        if (worldMapTasks!=null) { WorldMapTasks=worldMapTasks; worldMapTasks.Start(campaign); }
        if(Encounter!=null)Encounter.State.Script=ScriptState.Cinematic;
        if (ScriptState.Shop!=null) _loop.Shop.Prepare(Field);
        Field.InteractionTargets.Clear();
        if (interactions.ValueKind==JsonValueKind.Object) foreach (var interaction in interactions.EnumerateObject())
        {
            int actor = int.Parse(interaction.Name, System.Globalization.CultureInfo.InvariantCulture);
            bool contact = interaction.Value.TryGetProperty("contact", out var touch) && touch.GetBoolean(), interact = interaction.Value.TryGetProperty("interact", out var confirm) && confirm.GetBoolean();
            var state = ScriptState;
            string targetName = interaction.Name;
            Field.InteractionTargets.Add(targetName, new(contact, interact, () => state.Entities[actor].Enabled && XenoInteractionReach.Reaches(Field, state.Entities[actor].Flags0, targetName), () => (state.Entities[actor].Flags0&0x2000)==0 || (state.Entities[actor].Flags4&0x40000)!=0 ? 699*Mathf.Tau/4096 : null));
        }
        _loop.Audio.CommandCompleted += TypedAudioCompleted;
        Field.InteractionRequested += RequestScriptInteraction;
    }
    public void RetireTypedEvents()
    {
        if (ScriptEvents == null) { RetireBattle();return; }
        Exception? failure = null;
        try
        {
            for (int slot = 0; slot < ScriptEvents.ProgramCount; slot++)
                try { ScriptEvents.Cancel(slot); } catch (Exception error) { failure ??= error; }
        }
        finally
        {
            _loop.Audio.CommandCompleted -= TypedAudioCompleted;
            for(int channel=0;channel<4;channel++)if((ScriptState!.AudioKeepMask&(1<<channel))==0)_loop.Audio.StopSound(channel);
            Field.InteractionRequested -= RequestScriptInteraction; _interactionPrograms.Clear();
            Field.InteractionTargets.Clear();
            RetireBattle();
            WorldMapTasks?.Retire(); WorldMapTasks=null;
            _scriptProgramNames=[];ScriptState!.Events = null; ScriptEvents = null; _screenSprites = null; ScriptState = null; _inputButtons=null; _clearInputEdges=null; _writeMenuOpen=null; _advanceClock=null; _writePartyRevision=null;
        }
        if (failure != null) throw new InvalidOperationException("Field retirement completed with a presentation cancellation failure.", failure);
    }
    public void SetSourceInput(int buttons)
    {
        if (ScriptEvents is { } events)
        {
            _inputButtons!(events.World,buttons);
            // A d5 mask without both rotation buttons also stops the shared scene's own camera actions.
            var orbit=ScriptState!.CameraOrbitControl; bool rotate=orbit.Enabled && (ScriptState.Input.EnabledMask&0xc)!=0;
            if (Field.CameraOrbitControlEnabled!=rotate && Field.SetCameraOrbitControl(rotate,orbit.Step,orbit.Ticks)!=Error.Ok) throw new InvalidOperationException("The camera rotation request is invalid.");
            if (Encounter!=null) { _sceneManager.RestorePresentationPoses();Encounter.SetButtons(buttons); }
        }
    }
    public void AdvanceSourceTick()
    {
        var events=ScriptEvents??throw new InvalidOperationException("The field has no source program.");
        // US800a5884: a picture leaving the screen is first drawn alone for four frames in which nothing updates.
        if (ScreenPicture is { Frozen: true } still) { still.EndTick(); return; }
        _sceneManager.RestorePresentationPoses();
        if (Encounter!=null) AdvanceBattle();
        // Retail 80078acc runs the clock (800a31e8) ahead of the frame's scripts.
        _advanceClock!(events.World);
        // 800a2070: the script runner clears the player's frame mark before the frame's scripts.
        ScriptState!.PlayerControlTick=false;
        events.AdvanceTick(); WorldMapTasks?.Frame(events.World); _screenSprites?.EndTick(); ScreenPicture?.EndTick(); if (Vram?.EndTick() is { } served && served!=Error.Ok) throw new InvalidOperationException("The live-composed VRAM pictures failed: "+served); Field.AdvancePresentation();
        if (Encounter!=null) PresentBattleHits();
        // 80078a40: the menu button is read after the frame's scripts, before its press edge is dropped.
        // 8007186c: the map loop flips the minimap word on select every frame it runs.
        if (Encounter==null && ScriptState?.WorldMap!=null) events.World.WorldMap.ToggleMinimap(ScriptState.Input.Pressed);
        if (Encounter==null && ScriptState is { } state && (state.WorldMap is { } map?map.MenuRequested(state.Input.Pressed,state.MainMenuRequested || state.MenuOpen):MainMenuState.Requested(state))) state.MainMenuRequested=true;
        _clearInputEdges!(events.World);
    }
    public System.Collections.Generic.IReadOnlyList<string> ScriptProgramNames => _scriptProgramNames;
    public virtual void Present(in PresentationReceipt receipt, in XenoPresentation command)
    {
        var events = ScriptEvents ?? throw new InvalidOperationException("The field no longer owns an event program.");
        Error error = command.Execute(events.World, receipt);
        if (error != Error.Ok) throw new InvalidOperationException("Installed field presentation failed: " + error + $" ({command.Execute.Method.DeclaringType?.FullName}.{command.Execute.Method.Name}, program {receipt.Slot} {_scriptProgramNames[receipt.Slot]}, instruction {ScriptEvents?.Instruction(receipt.Slot)}, command {receipt.Command})");
        if (receipt.Awaited && !command.OwnsCompletion) events.Complete(receipt);
    }
    public virtual void Cancel(in PresentationReceipt receipt)
    {
        _loop.Audio.Cancel(receipt); Field.CancelDialogueWait(receipt); Field.CancelActorTravel(receipt); Field.CancelActorAnimationWait(receipt); Field.CancelActorRotation(receipt); Field.CancelCameraTrack(receipt); Field.CancelCameraWait(receipt); Field.CancelActorCondition(receipt); Field.CancelRigWait(receipt); Field.CancelScreenDistortionWait(receipt); Vram?.Cancel(receipt); ScriptState?.Transition.Cancel(receipt); ScriptState?.Battling.Cancel(receipt); if (ScriptState?.Movie.Cancel(receipt)==true) _loop.CancelFieldMovie(this,receipt); if (ScriptState?.Menu.Cancel(receipt)==true) { _writeMenuOpen!(ScriptEvents!.World,false); _loop.CancelFieldMenu(this,receipt); } if (ScriptState?.Shop?.Cancel(receipt)==true) { _writeMenuOpen!(ScriptEvents!.World,false); _loop.Shop.Cancel(this,receipt); } if(ScriptState?.GearShop?.Cancel(receipt)==true) { _writeMenuOpen!(ScriptEvents!.World,false); _loop.GearShop.Cancel(this,receipt); } if(ScriptState?.PartyOrganization.Cancel(receipt)==true) { _writeMenuOpen!(ScriptEvents!.World,false); _loop.PartyOrganization.Cancel(this,receipt); } if(ScriptState?.NameEntry?.Cancel(receipt)==true) { _writeMenuOpen!(ScriptEvents!.World,false); _loop.NameEntry.Cancel(this,receipt); } ScriptState?.BattleHandoff.Cancel(receipt); ScriptState?.Cinematic?.CancelReturn(receipt);
    }
    private void TypedAudioCompleted(PresentationReceipt receipt, bool interrupted) => ScriptEvents?.Complete(receipt);
    public void RequestScriptInteraction(string actor,bool contact=false)
    {
        if (ScriptEvents==null || ScriptState!.MenuOpen || ScriptState.Transition.Phase!=FieldTransitionPhase.Idle || !_interactionPrograms.TryGetValue(actor,out var target)) return;
        int slot=contact?target.Contact:target.Interact;
        // A native contact phase only queues its bound flow. The game thread
        // drains it after native iteration, so scripts cannot invalidate that traversal.
        if (slot>=0) ScriptEvents.Start(slot);
    }
}
