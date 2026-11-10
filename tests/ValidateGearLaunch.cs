using Godot;
using System;
using System.Text.Json;
using System.Threading.Tasks;
using Wol.Engine.Flow;

namespace Xeno.Tests;

/// <summary>fe ae, the Gear launch of the dig fields, on an installed field: the original initializer enables it, the
/// pad's jump button launches the mounted Gear with its bank's animation 4, a second press after the counter re-launches
/// it in mid-air, an earlier press does nothing, and a held direction moves it at the animation's own speed.</summary>
public partial class ValidateGearLaunch:FieldView
{
    public override async void _Ready()
    {
        try
        {
            var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);loop.Paused=true;
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");string? fixture=null,capture=null;
            foreach(string argument in OS.GetCmdlineUserArgs())
            {
                if(argument.StartsWith("--assets-root=")){assets.RootPath=argument[14..].TrimEnd('/')+"/";assets.ReloadAssets();}
                else if(argument.StartsWith("--fixture="))fixture=argument[10..];
                else if(argument.StartsWith("--capture-prefix="))capture=argument[17..];
                else if(argument.StartsWith("--assets="))
                {
                    string file=argument[9..],folder=System.IO.Path.GetDirectoryName(file)!;using var manifest=JsonDocument.Parse(System.IO.File.ReadAllText(file));
                    foreach(var asset in manifest.RootElement.EnumerateObject())assets.ResolvedAssets[asset.Name]=System.IO.Path.Combine(folder,asset.Value.GetProperty("file").GetString()!);
                }
            }
            if(fixture==null || assets.Failure!="")throw new InvalidOperationException("Supply an installation and the converted launch-field fixture.");
            using var program=JsonDocument.Parse(System.IO.File.ReadAllText(fixture));var check=program.RootElement.GetProperty("gear_launch");
            int fieldId=check.GetProperty("field").GetInt32();loop.FieldId=fieldId;loop.FieldEntry=check.GetProperty("entry").GetInt32();
            using var content=assets.FieldContent(fieldId);using var document=content["document"].AsGodotDictionary();using var textures=content["textures"].AsGodotDictionary();
            Definition=new(document);Field=new();AddChild(Field);Field.SetPhysicsProcess(false);
            if(Field.LoadField(document,textures)!=Error.Ok)throw new InvalidOperationException("Cannot load the original field drawing.");
            // FieldView._Ready: a field outside a battle starts with the pad enabled; its scripts take it away.
            Field.ControlEnabled=true;
            int[] selected=[];
            if(check.TryGetProperty("controllers",out var controllers)){selected=new int[controllers.GetArrayLength()];int next=0;foreach(var controller in controllers.EnumerateArray())selected[next++]=controller.GetInt32();}
            LoadTypedEvents(program.RootElement,programSlots:selected);var events=ScriptEvents!;var state=ScriptState!;events.Drain();
            int settled=0;
            for(;settled<900 && !(state.InitializedCount==state.Entities.Length && Field.ControlEnabled && Field.PlayerId!="" && Field.Dialogues.Count==0 && settled>60);settled++){SetSourceInput(0);AdvanceSourceTick();}
            if(!Field.ControlEnabled || Field.PlayerId=="")throw new InvalidOperationException($"The field did not hand the pad to a body: initialized {state.InitializedCount}/{state.Entities.Length} control={Field.ControlEnabled} player={Field.PlayerId} camera_script={Field.CameraScriptMode} dialogues={Field.Dialogues.Count}.");
            var launch=state.Launch;string player=Field.PlayerId;var body=Field.Actors[player];
            if(launch.Enabled!=1 || launch.Animation!=4 || launch.Ticks!=16 || launch.Counter!=0)throw new InvalidOperationException($"The original fe ae registers: enabled={launch.Enabled} animation={launch.Animation} ticks={launch.Ticks} counter={launch.Counter}.");
            if(!state.GearGraphics || !Field.CharacterDefinitions[player].Animations["idle.4"][0].Drawing.Asset.StartsWith("graphics/character.field-gear-",StringComparison.Ordinal))throw new InvalidOperationException("The controlled body is not the mounted Gear drawing.");
            var flight=CharacterLaunches.Find(Field.CharacterDefinitions[player],"animation.4")??throw new InvalidOperationException("The installed Gear bank has no launch animation.");
            if(flight.TakeoffTicks!=3 || flight.VelocityPerTick!=.21875 || flight.GravityPerTick!=.0078125 || flight.SpeedScale[0]!=128f/24 || flight.SpeedScale[^1]!=68f/24)throw new InvalidOperationException($"The installed launch differs from Gear bank animation 4: {flight}.");
            if(capture!=null)await Capture(capture+"-ground.png");
            // Stand still, press once: a vertical launch.
            float ground=body.Position.Y;var heights=new System.Collections.Generic.List<float>();
            SetSourceInput(0x80);AdvanceSourceTick();
            var jump=Field.PlayerJump;
            if(!jump.Active || jump.Animation!="animation.4" || jump.TakeoffTicks!=3 || jump.VelocityPerTick!=.21875 || Field.ActorForcedAnimations.GetValueOrDefault(player)!="animation.4")throw new InvalidOperationException($"The press did not launch: active={jump.Active} animation={jump.Animation} takeoff={jump.TakeoffTicks}.");
            if(launch.Counter!=15)throw new InvalidOperationException("The launch did not load the counter: "+launch.Counter);
            heights.Add(body.Position.Y-ground);
            int tick=1;
            // A press before the counter runs out is ignored (8009f86c).
            for(;tick<16;tick++){SetSourceInput(tick==6?0x80:0);AdvanceSourceTick();heights.Add(body.Position.Y-ground);}
            if(launch.Counter!=0 || Field.PlayerJump.TakeoffTicks!=3)throw new InvalidOperationException($"An early press restarted the launch or the counter did not run out: counter={launch.Counter}.");
            // The single launch so far follows the animation: three takeoff frames, then -56 under a quarter gravity.
            for(int index=0;index<heights.Count;index++)
            {
                double t=Math.Max(0,index+1-3.0),expected=t*.21875-.5*.0078125*t*(t-1);
                if(Math.Abs(heights[index]-expected)>.0005)throw new InvalidOperationException($"Launch height at frame {index}: {heights[index]} expected {expected}.");
            }
            float restartHeight=body.Position.Y-ground;
            // The counter is zero: a mid-air press restarts the animation, which clears the velocity.
            SetSourceInput(0x80);AdvanceSourceTick();tick++;
            if(!launch.Restarted || Field.PlayerJump.VelocityPerTick!=0 || launch.Counter!=15)throw new InvalidOperationException("A mid-air press after the counter did not restart the launch.");
            float apex=0,singleApex=0;
            for(int index=0;index<heights.Count;index++)singleApex=Math.Max(singleApex,heights[index]);
            var restart=new System.Collections.Generic.List<float>{body.Position.Y-ground};
            for(int frame=0;frame<6;frame++){SetSourceInput(0);AdvanceSourceTick();tick++;restart.Add(body.Position.Y-ground);}
            // The restart frame and the two after it fall from zero velocity (y += v; v += g: 0, -g, -3g), then a1 lifts again.
            double[] fall=[0,-.0078125,-.0234375];
            for(int index=0;index<fall.Length;index++)if(Math.Abs(restart[index]-restartHeight-fall[index])>.0005)throw new InvalidOperationException($"Mid-air restart frame {index}: {restart[index]-restartHeight} expected {fall[index]}.");
            if(Math.Abs(restart[3]-restart[2]-.21875)>.0005)throw new InvalidOperationException($"The restarted launch did not take off again: {restart[2]} -> {restart[3]}.");
            if(capture!=null)await Capture(capture+"-air.png");
            int air=tick;bool landed=false;
            for(;tick<air+240;tick++)
            {
                SetSourceInput(0);AdvanceSourceTick();apex=Math.Max(apex,body.Position.Y-ground);
                if(!Field.PlayerJump.Active){landed=true;break;}
            }
            // The pad controller sees the landing on its next frame.
            SetSourceInput(0);AdvanceSourceTick();
            if(!landed || Math.Abs(body.Position.Y-ground)>.001f || launch.Flight!=null || Field.ActorForcedAnimations.ContainsKey(player))throw new InvalidOperationException($"The launch did not land: active={Field.PlayerJump.Active} height={body.Position.Y-ground}.");
            if(apex<=singleApex+.5f)throw new InvalidOperationException($"The mid-air launch did not climb above a single launch: {apex} vs {singleApex}.");
            // A held direction: walk, then launch while holding it. The launch moves at its own speed (a0 70, a5 10:
            // 128 against the walk animation's 24) until a5 lowers it.
            // Up walks into the exit prompt at the entrance; try it last.
            int[] directions=[0x4000,0x2000,0x8000,0x1000];float ratio=0;int used=0;float walkStep=Field.MovementSpeed/(float)Field.PresentationHz;
            foreach(int direction in directions)
            {
                for(int frame=0;frame<20;frame++){SetSourceInput(0);AdvanceSourceTick();}
                // From rest: the press frame moves the body at the launch's first speed in the held direction.
                var start=body.Position;int triangle=Field.PlayerTriangle;SetSourceInput(direction|0x80);AdvanceSourceTick();
                var launched=body.Position-start;launched.Y=0;bool started=Field.PlayerJump.Active && Field.PlayerJump.Animation=="animation.4";
                for(int frame=0;frame<240 && Field.PlayerJump.Active;frame++){SetSourceInput(direction);AdvanceSourceTick();}
                if(Field.Dialogues.Count!=0)throw new InvalidOperationException($"Holding {direction:x} opened a field dialogue.");
                float measured=launched.Length()/walkStep;
                GD.Print($"GEAR_LAUNCH_STEP direction={direction:x} started={started} triangle={triangle} launched={launched.Length():F5} walk_step={walkStep:F5} ratio={measured:F4}");
                if(started && Math.Abs(measured-128f/24)<.01f){ratio=measured;used=direction;break;}
            }
            if(used==0)throw new InvalidOperationException("No pad direction gave an unobstructed launch step at the animation's speed.");
            RetireTypedEvents();
            GD.Print($"XENO_GEAR_LAUNCH_PASS field={fieldId} player={player} registers=1/4/16 takeoff_frames=3 velocity=0.21875 gravity=0.0078125 apex_before_restart={singleApex:F3} early_press_ignored=1 midair_restart_tick=16 restart_fall=0,-g,-3g relaunch_apex={apex:F3} landed=1 launch_to_walk_step={ratio:F3} direction={used:x} load_ticks={settled}");
            GetTree().Quit();
        }
        catch(Exception error)
        {
            if(ScriptEvents!=null)for(int index=0;index<ScriptProgramNames.Count;index++)if(ScriptEvents.Status(index)==FlowStatus.Faulted)GD.PushError($"Faulted original controller {ScriptProgramNames[index]} at instruction {ScriptEvents.Instruction(index)}.");
            GD.PushError(error.ToString());GetTree().Quit(1);
        }
    }

    private async Task Capture(string path)
    {
        if(DisplayServer.GetName()=="headless")return;
        for(int frame=0;frame<3;frame++)await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
        using var image=GetViewport().GetTexture().GetImage();image.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)image.LinearToSrgb();
        if(image.SavePng(path)!=Error.Ok)throw new InvalidOperationException("Cannot save the capture "+path);
    }
}
