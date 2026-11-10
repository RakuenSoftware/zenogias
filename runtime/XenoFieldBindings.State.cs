using System;
using System.Globalization;
using System.Text.Json;

namespace Xeno;

public partial class XenoFieldBindings<TPresentation> where TPresentation : struct
{
    private void RegisterFieldState(JsonElement program)
    {
        var field = Field;
        Integer("audio_keep_mask",_=>field.AudioKeepMask,(_,value)=>field.AudioKeepMask=unchecked((ushort)value));
        Integer("presentation/sound_radius",_=>field.SoundRadius??0x3ff,(_,value)=>field.SoundRadius=value is >0 and <=short.MaxValue?(int)value:throw new ArgumentOutOfRangeException(nameof(value),"Invalid positional sound radius."));
        Integer("party_move_instant",_=>field.PartyMoveInstant,(_,value)=>field.PartyMoveInstant=unchecked((ushort)value));
        Integer("presentation/player_speed_scale",_=>field.PlayerSpeedScale,(_,value)=>field.PlayerSpeedScale=unchecked((short)value));
        Integer("clock/mode",static world=>world.ClockMode,static (world,value)=>world.ClockMode=unchecked((int)value));
        Integer("clock/ticks",static world=>world.ClockTicks,static (world,value)=>world.ClockTicks=unchecked((int)value));
        Integer("presentation/menu_override",_=>field.MenuOverride,(_,value)=>field.MenuOverride=unchecked((short)value));
        Integer("presentation/sound_listener",_=>field.SoundListener,(_,value)=>field.SoundListener=value is >=0 and <=2?(int)value:throw new ArgumentOutOfRangeException(nameof(value),"Unknown sound listener."));
        IntegerSequence("script_registers",world=>world.ScriptRegisters.Length,(world,index)=>world.ScriptRegisters[index],(world,index,value)=>world.ScriptRegisters[index]=unchecked((ushort)value));
        for(int register=0;register<5;register++)IntegerElement("script_registers/"+register.ToString(CultureInfo.InvariantCulture),"script_registers",register);
        IntegerSequence("ammunition_counters",world=>world.AmmunitionCounters.Length,(world,index)=>world.AmmunitionCounters[index],(world,index,value)=>world.AmmunitionCounters[index]=checked((byte)value));
        for(int counter=0;counter<96;counter++)IntegerElement("ammunition_counters/"+counter.ToString(CultureInfo.InvariantCulture),"ammunition_counters",counter);
        Integer("audio_bank",_=>field.AudioBank,(_,value)=>field.AudioBank=checked((int)value));
        ReadOnlyInteger("_event_clock", _ => field.Events?.Tick ?? 0, advancesWithEventClock: true);
        Integer("party_load/character",_=>field.StagedPartyCharacter,(_,value)=>field.StagedPartyCharacter=value is >=0 and <11 or 0xff?(int)value:throw new ArgumentOutOfRangeException(nameof(value),"Invalid staged party character."));
        ReadOnlyBoolean("gear_graphics",_=>field.GearGraphics);
        ReadDependency("gear_graphics","_event_clock");
        Integer("initialized_count", _ => field.InitializedCount, (_, value) => field.InitializedCount = checked((int)value));
        Integer("request_order", _ => field.RequestOrder, (_, value) => field.RequestOrder = checked((int)value));
        Integer("screen_transition/requested",_=>field.ScreenTransitionRequested,(_,value)=>field.ScreenTransitionRequested=checked((int)value));
        Integer("screen_transition/running",_=>field.ScreenTransitionRunning,(_,value)=>field.ScreenTransitionRunning=checked((int)value));
        Integer("screen_transition/completed",_=>field.ScreenTransitionCompleted,(_,value)=>field.ScreenTransitionCompleted=checked((int)value));
        Integer("screen_transition/ticks",_=>field.ScreenTransitionTicks,(_,value)=>field.ScreenTransitionTicks=checked((int)value));
        Integer("menu_mode", _ => field.MenuMode, (_, value) => field.MenuMode = checked((int)value));
        Integer("party_frame_mask", world => world.PartyFrameMask, (world, value) => world.PartyFrameMask = unchecked((uint)value));
        Boolean("first_tick", _ => field.FirstTick, (_, value) => field.FirstTick = value);
        WriteMenuOpen=Boolean("menu_open", _ => field.MenuOpen, (_, value) => field.MenuOpen = value);
        Boolean("menu_disabled",_=>field.MenuDisabled,(_,value)=>field.MenuDisabled=value);
        Integer("saved_entry",_=>field.SavedEntry,(_,value)=>field.SavedEntry=checked((ushort)value));
        WritePartyRevision=Integer("party_revision",_=>field.PartyRevision,(_,value)=>field.PartyRevision=unchecked((int)value));
        Boolean("pause_disabled",_=>field.PauseDisabled,(_,value)=>field.PauseDisabled=value);
        RegisterAuthoredRegisters();
        ReadOnlyInteger("presentation/movie_frame", _ => field.Movie.Frame);
        Record("presentation/shared_geometry",static world=>world.GeometryRegisters,static (world,value)=>world.GeometryRegisters=value,FieldGeometryRegisters.Load);
        ReadDependency("presentation/movie_frame", "_event_clock");
        Boolean("encounters_enabled", _ => field.EncountersEnabled, (_, value) => field.EncountersEnabled = value);
        Boolean("battle_transition/pending", _ => field.BattlePending, (_, value) => field.BattlePending = value);
        var buttonsWrite=Integer("input/buttons", _ => field.Input.Buttons, (_, value) => field.Input.Buttons=checked((int)value));
        var accumulatedWrite=Integer("input/accumulated", _ => field.Input.Accumulated, (_, value) => field.Input.Accumulated = checked((int)value));
        var pressedWrite=Integer("input/pressed", _ => field.Input.Pressed, (_, value) => field.Input.Pressed = checked((int)value));
        var serialWrite=Integer("input/serial", _ => field.Input.Serial, (_, value) => field.Input.Serial = value);
        // d5 (80092628) stores the raw operand at 800b217a; the next pad read (80074754) applies it.
        Integer("input/enabled_mask", _ => field.Input.EnabledMask, (_, value) => field.Input.EnabledMask = value is >=0 and <=ushort.MaxValue ? (int)value : throw new ArgumentOutOfRangeException(nameof(value),"A button mask is one pad word."));
        InputButtons=(world,raw)=>
        {
            if ((uint)raw>ushort.MaxValue) throw new ArgumentOutOfRangeException(nameof(raw));
            int mask=field.Input.EnabledMask,buttons=raw&mask,previous=field.Input.Buttons,edges=raw&~field.Input.Raw&mask;
            field.Input.Raw=raw;
            pressedWrite(world,field.Input.Pressed|edges);
            accumulatedWrite(world,field.Input.Accumulated|buttons);
            if (previous!=buttons) serialWrite(world,checked(field.Input.Serial+1));
            buttonsWrite(world,buttons);
        };
        ClearInputEdges=world=>pressedWrite(world,0);
        Alias("encounters/buttons", "input/buttons");
        Integer("encounters/period", _ => field.Encounters.Period, (_, value) => field.Encounters.Period = checked((int)value));
        Integer("encounters/count", _ => field.Encounters.Count, (_, value) => field.Encounters.Count = checked((int)value));
        Integer("encounters/index", _ => field.Encounters.Index, (_, value) => field.Encounters.Index = checked((int)value));
        Integer("encounters/candidate", _ => field.Encounters.Candidate, (_, value) => field.Encounters.Candidate = checked((int)value));
        Integer("encounters/span", _ => field.Encounters.Span, (_, value) => field.Encounters.Span = checked((int)value));
        Integer("encounters/found", _ => field.Encounters.Found, (_, value) => field.Encounters.Found = checked((int)value));
        Integer("encounters/roll",_=>field.Encounters.Roll,(_,value)=>field.Encounters.Roll=checked((int)value));
        Integer("encounters/selected",_=>field.Encounters.Selected,(_,value)=>field.Encounters.Selected=checked((int)value));
        Integer("encounters/countdown", _ => field.Encounters.Countdown, (_, value) => field.Encounters.Countdown = checked((int)value));
        Integer("encounters/requested", _ => field.Encounters.Requested, (_, value) => field.Encounters.Requested = checked((int)value));
        Integer("encounters/running",_=>field.Encounters.Running,(_,value)=>field.Encounters.Running=checked((int)value));
        IntegerSequence("encounters/timers",_=>field.Encounters.Timers.Length,(_,index)=>field.Encounters.Timers[index],(_,index,value)=>field.Encounters.Timers[index]=checked((ushort)value));
        Integer("encounters/completed", _ => field.Encounters.Completed, (_, value) => field.Encounters.Completed = checked((int)value));
        Boolean("encounters/reset_requested", _ => field.Encounters.ResetRequested, (_, value) => field.Encounters.ResetRequested = value);
        Boolean("checkpoint/pending", _ => field.Checkpoint.Pending, (_, value) => field.Checkpoint.Pending = value);
        Integer("checkpoint/layer", _ => field.Checkpoint.Layer, (_, value) => field.Checkpoint.Layer = checked((int)value));
        Number("checkpoint/heading", _ => field.Checkpoint.Heading, (_, value) => field.Checkpoint.Heading = value);
        Number("checkpoint/camera_sector", _ => field.Checkpoint.CameraSector, (_, value) => field.Checkpoint.CameraSector = value);
        Number("checkpoint/position/x", _ => field.Checkpoint.Position.X, (_, value) => field.Checkpoint.Position.X = (float)value);
        Number("checkpoint/position/y", _ => field.Checkpoint.Position.Y, (_, value) => field.Checkpoint.Position.Y = (float)value);
        Number("checkpoint/position/z", _ => field.Checkpoint.Position.Z, (_, value) => field.Checkpoint.Position.Z = (float)value);
        var world = program.GetProperty("world");
        if (world.TryGetProperty("entities", out var entities))
            foreach (var entity in entities.EnumerateObject())
            {
                int id = int.Parse(entity.Name, CultureInfo.InvariantCulture); string prefix = "entities/" + entity.Name + "/";
                Boolean(prefix + "initialized", _ => field.Entities[id].Initialized, (_, value) => field.Entities[id].Initialized = value);
                Boolean(prefix + "query_visible", _ => field.Entities[id].QueryVisible, (_, value) => field.Entities[id].QueryVisible = value);
                Boolean(prefix + "surface_contact", _ => field.Entities[id].SurfaceContact, (_, value) => field.Entities[id].SurfaceContact = value);
                for(int axis=0;axis<3;axis++) {int component=axis;Number(prefix+"query_color/"+"rgb"[axis],_=>field.Entities[id].QueryColor[component],(_,value)=>{var color=field.Entities[id].QueryColor;color[component]=(float)value;field.Entities[id].QueryColor=color;});}
                Integer(prefix+"query_material",_=>field.Entities[id].QueryMaterial,(_,value)=>field.Entities[id].QueryMaterial=checked((int)value));
                Integer(prefix+"query_coordinate",_=>field.Entities[id].QueryCoordinate,(_,value)=>field.Entities[id].QueryCoordinate=checked((int)value));
                Integer(prefix+"query_target_coordinate",_=>field.Entities[id].QueryTargetCoordinate,(_,value)=>field.Entities[id].QueryTargetCoordinate=checked((int)value));
                Integer(prefix+"query_value",_=>field.Entities[id].QueryValue,(_,value)=>field.Entities[id].QueryValue=checked((int)value));
                Integer(prefix+"turn_angle",_=>field.Entities[id].TurnAngle,(_,value)=>field.Entities[id].TurnAngle=checked((int)value));
                Integer(prefix+"turn_direction",_=>field.Entities[id].TurnDirection,(_,value)=>field.Entities[id].TurnDirection=checked((int)value));
                Integer(prefix+"turn_clamp",_=>field.Entities[id].TurnClamp,(_,value)=>field.Entities[id].TurnClamp=checked((int)value));
                ReadOnlyInteger(prefix+"query_root",_=>field.SquareRoot(field.Entities[id].QueryValue));
                ReadDependency(prefix+"query_root",prefix+"query_value");
                Boolean(prefix + "enabled", _ => field.Entities[id].Enabled, (_, value) => field.Entities[id].Enabled = value);
                Integer(prefix + "inventory_slot", _ => field.Entities[id].InventorySlot, (_, value) => field.Entities[id].InventorySlot = checked((int)value));
                Integer(prefix + "inventory_free", _ => field.Entities[id].InventoryFree, (_, value) => field.Entities[id].InventoryFree = checked((int)value));
                Integer(prefix + "item_query", _ => field.Entities[id].ItemQuery, (_, value) => field.Entities[id].ItemQuery = checked((int)value));
                Integer(prefix + "item_count", _ => field.Entities[id].ItemCount, (_, value) => field.Entities[id].ItemCount = checked((int)value));
                Integer(prefix + "gold_operand", _ => field.Entities[id].GoldOperand, (_, value) => field.Entities[id].GoldOperand = checked((int)value));
                Integer(prefix + "party_slot_index", _ => field.Entities[id].PartySlotIndex, (_, value) => field.Entities[id].PartySlotIndex = checked((int)value));
                Integer(prefix + "update_tick", _ => field.Entities[id].UpdateTick, (_, value) => field.Entities[id].UpdateTick = value);
                Integer(prefix + "script_generation", _ => field.Entities[id].ScriptGeneration, (_, value) => field.Entities[id].ScriptGeneration = checked((int)value));
                Integer(prefix + "flags0", _ => field.Entities[id].Flags0, (_, value) => field.Entities[id].Flags0 = unchecked((uint)value));
                Number(prefix + "forced_elevation", _ => field.Entities[id].ForcedElevation, (_, value) => field.Entities[id].ForcedElevation = value);
                Number(prefix + "base_height", _ => field.Entities[id].BaseHeight, (_, value) => field.Entities[id].BaseHeight = value);
                Integer(prefix + "flags4", _ => field.Entities[id].Flags4, (_, value) => field.Entities[id].Flags4 = unchecked((uint)value));
                ReadDependency(prefix+"enabled",prefix+"flags0"); ReadDependency(prefix+"flags0",prefix+"enabled");
                Number(prefix + "destination/x", _ => field.Entities[id].Destination.X, (_, value) => field.Entities[id].Destination.X = (float)value);
                Number(prefix + "destination/y", _ => field.Entities[id].Destination.Y, (_, value) => field.Entities[id].Destination.Y = (float)value);
                Number(prefix + "destination/z", _ => field.Entities[id].Destination.Z, (_, value) => field.Entities[id].Destination.Z = (float)value);
                Integer(prefix + "destination/ticks", _ => field.Entities[id].DestinationTicks, (_, value) => field.Entities[id].DestinationTicks = checked((int)value));
                Number(prefix + "dialogue_style/x", _ => field.Entities[id].Dialogue.X, (_, value) => field.Entities[id].Dialogue.X = value);
                Number(prefix + "dialogue_style/y", _ => field.Entities[id].Dialogue.Y, (_, value) => field.Entities[id].Dialogue.Y = value);
                Number(prefix + "dialogue_style/width", _ => field.Entities[id].Dialogue.Width, (_, value) => field.Entities[id].Dialogue.Width = value);
                Number(prefix + "dialogue_style/height", _ => field.Entities[id].Dialogue.Height, (_, value) => field.Entities[id].Dialogue.Height = value);
                Integer(prefix + "dialogue_style/flags", _ => field.Entities[id].Dialogue.Flags, (_, value) => field.Entities[id].Dialogue.Flags = unchecked((uint)value));
                Record(prefix + "dialogue_style", _ => field.Entities[id].Dialogue, (_, value) => field.Entities[id].Dialogue = value,
                    FieldDialogueStyle.Load, prefix + "dialogue_style/x", prefix + "dialogue_style/y", prefix + "dialogue_style/width", prefix + "dialogue_style/height", prefix + "dialogue_style/flags");
            }
        if (world.TryGetProperty("requests", out var requests))
            foreach (var request in requests.EnumerateObject())
            {
                int id = field.RequestAddress(request.Name); string prefix = "requests/" + request.Name + "/";
                Integer(prefix + "generation", _ => field.Requests[id].Generation, (_, value) => field.Requests[id].Generation = checked((int)value));
                Integer(prefix + "requested", _ => field.Requests[id].Requested, (_, value) => field.Requests[id].Requested = checked((int)value));
                Integer(prefix + "running", _ => field.Requests[id].Running, (_, value) => field.Requests[id].Running = checked((int)value));
                Integer(prefix + "completed", _ => field.Requests[id].Completed, (_, value) => field.Requests[id].Completed = checked((int)value));
                Integer(prefix + "priority", _ => field.Requests[id].Priority, (_, value) => field.Requests[id].Priority = checked((int)value));
                Integer(prefix + "order", _ => field.Requests[id].Order, (_, value) => field.Requests[id].Order = checked((int)value));
            }
    }
}
