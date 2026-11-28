// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using System.Security.Cryptography;
using Xeno.Field;
namespace Xeno.Tests;
/// <summary>Explicit staged173 FLAT UNIT. After setup only normal run/direction pads, NO JUMP; encounters are inconclusive.</summary>
public partial class Field173FlatViewContracts:Node
{
    TitleLoop loop=null!;string output="";string? held;int tick;List<object> samples=new();
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        int result=1;string failure="",which="";bool airborne=false,above=false,landed=false,encounter=false;int landedTriangle=-1;double landedX=0,landedY=0,landedZ=0;
        try
        {
            var args=OS.GetCmdlineUserArgs();output=args.Single(x=>x.StartsWith("--output="))[9..];which=args.Single(x=>x.StartsWith("--jump-case="))[12..];Directory.CreateDirectory(output);
            var c=(X:-82,Y:-722,Z:-560,Tri:27,TX:61,TY:-722,TZ:-560,TargetTri:29);
            loop=GetNode<TitleLoop>("/root/TitleLoop");loop.Paused=true;loop.SetPhysicsProcess(false);var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");assets.ReloadAssets();if(assets.Failure!="")throw new Exception(assets.Failure);
            var world=XenoNewGame.Create(DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1));world.Roster.SetActive([0]);world.Variables.Write(0,87);world.Variables.Write(0xc2,1);loop.Campaign=world;loop.ChangeField(173,0);
            for(int t=0;t<600;t++){await Tick(null);if(GodotObject.IsInstanceValid(loop.DiscField)&&loop.DiscField!.State!=null&&loop.DiscField.FieldId==173&&!loop.DiscField.Host.PlayerControlHeld&&t>60)break;}
            var view=loop.DiscField??throw new Exception("No native173");if(view.FieldId!=173||view.Host.PlayerControlHeld)throw new Exception("Native173 initialization did not release control");int actor=view.Host.ControlledActor;
            var mesh=view.Host.Walkmesh!;if(mesh.Layers[0].Height(c.Tri,c.X,c.Z)!=c.Y||mesh.Layers[0].Height(c.TargetTri,c.TX,c.TZ)!=c.TY||mesh.Materials[mesh.Layers[0].Triangles[c.Tri].Material]!=0||mesh.Materials[mesh.Layers[0].Triangles[c.TargetTri].Material]!=0)throw new Exception("Source flat endpoint assumptions differ from original173");
            view.Host.SetActorLayer(actor,0);view.Host.MoveActorTo(actor,new(c.X<<16,c.Y<<16,c.Z<<16));var body=view.Host.Actor(actor);body.Triangles[0]=(short)c.Tri;body.Ground=body.WalkHeight=(short)c.Y;body.Located=new(c.X<<16,c.Y<<16,c.Z<<16);body.Velocity=body.Motion40=default;body.Fall=0x10000;body.Lift=0;body.ModelSpeed=0;body.Carrier=0xff;body.Radius=16;body.Height=96;body.Direction=0x8000;view.Host.SetSurfaceNormal(actor,mesh.Layers[0].Normal(c.Tri));var e=view.Interpreter.Entities[actor];e.Flags0=0x24230;e.Flags4=0x04000400;e.ObjectFlags=0x240;
            var archive=Xeno.Disc.FieldArchive.Load(DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1),173);
            GD.Print("FLAT_UNIT_INITIAL "+JsonSerializer.Serialize(new{scope="EXPLICIT_UNIT_NOT_CAMPAIGN",cards=false,which,worldParty=Enumerable.Range(0,3).Select(world.PartyIdentity).ToArray(),gp=87,c2=1,field=173,actor,start=new{x=c.X,y=c.Y,z=c.Z,triangle=c.Tri},target=new{x=c.TX,y=c.TY,z=c.TZ,triangle=c.TargetTri},layer=0,drawings=view.State!.PartyDrawings.ToArray(),spriteBank=view.Host.SpriteTask(actor) is {} sprite?Convert.ToHexStringLower(SHA256.HashData(sprite.Code)):null,radius=16,height=96,flags0=e.Flags0,flags4=e.Flags4,objects=e.ObjectFlags,camera=view.Host.Camera.ViewHeading,originalArchive=Convert.ToHexStringLower(SHA256.HashData(archive.Raw)),initialMotion="zeroVelocity/zeroMotion40/fall1/lift0; explicitUNITdefaults",recipe="NOJUMP: camera-aware ordinarydirection towardtarget+run untilwithin8XZ, thenneutral; nativewalking/Slide only",postStartWrites=false}));
            await Capture("initial");var ways=new Dictionary<string,(double X,double Z)>();int settled=0;
            for(tick=0;tick<360;tick++)
            {
                if(GodotObject.IsInstanceValid(loop.DiscBattle)){encounter=true;result=2;await Capture("real-encounter-inconclusive");break;}
                if(!view.Host.TryActorPosition(actor,out var me))throw new Exception("Controlled actor missing");double x=me.X/65536.0,y=me.Y/65536.0,z=me.Z/65536.0;double dx=c.TX-x,dz=c.TZ-z,dist=Math.Sqrt(dx*dx+dz*dz);uint flags=e.Flags0;
                airborne|=(flags&0x1800)!=0;above|=y<c.Y-4;bool grounded=(flags&0x1800)==0&&Math.Abs(y-body.Ground)<0.01;
                if(dist<=8&&grounded&&!landed){landed=true;landedTriangle=body.Triangles[0];landedX=x;landedY=y;landedZ=z;await Capture("first-landing");if(Math.Abs(y-c.TY)>1||dist>16)throw new Exception($"Nativefirstlanding missed target:({x},{y},{z}) tri{landedTriangle}/distance{dist}");}
                string? want=null;if(!landed){ValidateDiscOpening.CameraWays(view,ways);if(dist>8)want=ValidateDiscOpening.AimButton(ways,dx,dz);if(want!=null)want+="+ui_cancel";}
                var queryBody=new FieldWalkSurface.Body{Flags0=e.Flags0,Flags4=e.Flags4,Layer=0,Position=me,WalkHeight=body.WalkHeight,Elevation=body.Ground};Array.Copy(body.Triangles,queryBody.Triangles,4);var surface=new FieldWalkSurface(mesh,view.Host.Ratan2);var eastStep=new Fixed3(6<<16,0,0);int eastCheck=surface.CheckStep(queryBody,eastStep,-(short)view.Host.Ratan2(0,6<<16)&0xfff,true,false);var targetStep=new Fixed3((c.TX<<16)-me.X,0,(c.TZ<<16)-me.Z);int targetCheck=surface.CheckStep(queryBody,targetStep,-(short)view.Host.Ratan2(targetStep.Z,targetStep.X)&0xfff,true,false);
                samples.Add(new{tick,x,y,z,eastCheck,targetCheck,triangle=body.Triangles[0],ground=body.Ground,material=body.Material,flags0=flags,velocity=new{x=body.Velocity.X,y=body.Velocity.Y,z=body.Velocity.Z},lift=body.Lift,distance=dist,pad=want,airborne,above,grounded});GD.Print("FLAT_UNIT_FRAME "+JsonSerializer.Serialize(samples[^1]));

                if(landed){if(!grounded||Math.Abs(y-c.TY)>1)throw new Exception("Native landing did not remain on target flat height");settled++;if(settled>=121){result=0;await Capture("landed-neutral120");break;}}
                await Tick(want);
            }
            if(result!=0&&result!=2)throw new Exception("Bounded normal jump did not finish qualified landing");
        }
        catch(Exception ex){failure=ex.ToString();GD.PrintErr("FLAT_UNIT_FAIL "+failure);if(output!="")await Capture("failure");}
        finally{if(held!=null)RouteBattlePlayer.PressInput(held,false);if(output!="")File.WriteAllText(Path.Combine(output,"receipt.json"),JsonSerializer.Serialize(new{scope="EXPLICIT_UNIT_NOT_CAMPAIGN",cards=false,which,result,tick,airborne,above,landed,encounter,landedTriangle,landing=new{x=landedX,y=landedY,z=landedZ},failure,samples},new JsonSerializerOptions{WriteIndented=true}));}
        GetTree().Quit(result);
    }
    async System.Threading.Tasks.Task Tick(string? want){if(held!=want){if(held!=null)RouteBattlePlayer.PressInput(held,false);if(want!=null)RouteBattlePlayer.PressInput(want,true);held=want;}loop._PhysicsProcess(1.0/60);await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);if(loop.Failure!="")throw new Exception(loop.Failure);}
    async System.Threading.Tasks.Task Capture(string name){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);GetViewport().GetTexture().GetImage().SavePng(Path.Combine(output,name+".png"));}
}
