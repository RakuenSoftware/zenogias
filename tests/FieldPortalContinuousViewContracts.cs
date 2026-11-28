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
/// <summary>Explicit native175 tri60 control UNIT. Initial staged pose is not an earned campaign boundary.</summary>
public partial class FieldPortalContinuousViewContracts : Node
{
    TitleLoop loop=null!;string output="";string? held;List<object> samples=new();int tick;bool expectOld;bool measured;
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;int result=1;string failure="";bool dropped=false,safeWait=false,continued=false;
        try
        {
            var args=OS.GetCmdlineUserArgs();output=args.Single(x=>x.StartsWith("--output="))[9..];expectOld=args.Contains("--expect-old");Directory.CreateDirectory(output);
            loop=GetNode<TitleLoop>("/root/TitleLoop");loop.Paused=true;loop.SetPhysicsProcess(false);var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");assets.ReloadAssets();if(assets.Failure!="")throw new Exception(assets.Failure);
            var world=XenoNewGame.Create(DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1));world.Roster.SetActive([0]);world.Variables.Write(0,87);world.Variables.Write(0xc2,1);loop.Campaign=world;loop.ChangeField(175,0);
            for(int t=0;t<600;t++){await Tick(null);if(GodotObject.IsInstanceValid(loop.DiscField)&&loop.DiscField!.State!=null&&loop.DiscField.FieldId==175&&!loop.DiscField.Host.PlayerControlHeld&&t>60)break;}
            var view=loop.DiscField??throw new Exception("No native175");if(view.FieldId!=175||view.Host.PlayerControlHeld)throw new Exception("Native175 initialization did not release control");
            var originalArchive=Xeno.Disc.FieldArchive.Load(DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1),175);GD.Print("PORTAL_UNIT_ORIGINAL_ARCHIVE_SHA "+Convert.ToHexStringLower(SHA256.HashData(originalArchive.Raw)));int actor=view.Host.ControlledActor;view.Host.SetActorLayer(actor,0);view.Host.MoveActorTo(actor,new(-853<<16,324<<16,-862<<16));var body=view.Host.Actor(actor);body.Triangles[0]=60;body.Ground=body.WalkHeight=324;body.Located=new(-853<<16,324<<16,-862<<16);body.Velocity=body.Motion40=default;body.Fall=0x10000;body.Lift=0;view.Host.SetSurfaceNormal(actor,view.Host.Walkmesh!.Layers[0].Normal(60));body.Carrier=0xff;body.ModelSpeed=0;body.Direction=0x8000;var entity=view.Interpreter.Entities[actor];entity.Flags0=0x24230;entity.Flags4=0x04000400;entity.ObjectFlags=0x240;
            GD.Print("PORTAL_UNIT_INITIAL "+JsonSerializer.Serialize(new{scope="EXPLICIT_UNIT_NOT_CAMPAIGN",cards=false,worldParty=Enumerable.Range(0,3).Select(world.PartyIdentity).ToArray(),gp=87,c2=1,field=175,entry=0,actor,position=new{x=-853,y=324,z=-862},layer=0,triangle=60,flags0=entity.Flags0,flags4=entity.Flags4,objects=entity.ObjectFlags,initialMotion="zeroVelocity/zeroMotion40/fall1/lift0; explicitUNITdefault, not fullcampaignsnapshot",driverStuck=239,camera=view.Host.Camera.ViewHeading,mesh60=view.Host.Walkmesh!.Layers[0].Triangles[60],noPostStartStateWrites=true}));
            await Capture("initial-tri60");measured=true;
            var ways=new Dictionary<string,(double X,double Z)>();(double X,double Z)? aim=null;int nextNav=0,stuck=239;double best=Math.Sqrt(2245.0*2245.0+2177.0*2177.0);int waits=0;bool driverPaused=false;
            for(tick=0;tick<240;tick++)
            {
                if(GodotObject.IsInstanceValid(loop.DiscBattle))throw new Exception("Unexpected native encounter interrupted bounded navigation UNIT");
                if(!view.Host.TryActorPosition(actor,out var me))throw new Exception("Controlled actor missing");
                if(!driverPaused&&tick>=nextNav){aim=ValidateDiscOpening.NavigateAim(view.Host.Walkmesh,view.Host,view.Interpreter,me,1392,1315,0,out _);nextNav=tick+6;}
                double dx=1392-me.X/65536.0,dz=1315-me.Z/65536.0,distance=Math.Sqrt(dx*dx+dz*dz);if(distance<best-1){best=distance;stuck=0;}else stuck++;
                string? want=null;ValidateDiscOpening.CameraWays(view,ways);
                if(!driverPaused&&!ValidateDiscOpening.NavWait&&aim is {} target){dx=target.X-me.X/65536.0;dz=target.Z-me.Z/65536.0;want=Choose(view,me,ways,dx,dz,stuck);}
                if(ValidateDiscOpening.NavWait)driverPaused=true;
                samples.Add(new{tick,driverPaused,x=me.X/65536.0,y=me.Y/65536.0,z=me.Z/65536.0,triangle=body.Triangles[0],material=body.Material,velocity=new{x=body.Velocity.X,y=body.Velocity.Y,z=body.Velocity.Z},aim=aim is {} point?new{x=point.X,z=point.Z}:null,stuck,pad=want,wait=ValidateDiscOpening.NavWait,note=ValidateDiscOpening.NavigationNote});
                GD.Print("PORTAL_UNIT_FRAME "+JsonSerializer.Serialize(samples[^1]));
                if(me.Y/65536.0>350){dropped=true;await Capture("dropped");if(!expectOld)throw new Exception("Repaired driver dropped below original324 plateau");result=0;break;}
                if(driverPaused&&want==null&&Math.Abs(me.Y/65536.0-324)<1&&body.Triangles[0]==60)waits++;else waits=0;
                if(!expectOld&&waits>=121){safeWait=true;await Capture("safe-wait120");result=0;break;}
                if(!expectOld&&body.Triangles[0]!=60&&me.Y/65536.0<=324&&tick>=120){continued=true;await Capture("continued120");result=0;break;}
                await Tick(want);
            }
            if(result!=0)throw new Exception("Bound ended without expected olddrop or qualified safeWAIT/continuation");
        }
        catch(Exception e){failure=e.ToString();GD.PrintErr("PORTAL_UNIT_FAIL "+failure);if(output!="")await Capture("failure");}
        finally{if(held!=null)RouteBattlePlayer.PressInput(held,false);if(output!="")File.WriteAllText(Path.Combine(output,"receipt.json"),JsonSerializer.Serialize(new{scope="EXPLICIT_UNIT_NOT_CAMPAIGN",cards=false,expectOld,result,tick,measured,dropped,safeWait,continued,failure,samples},new JsonSerializerOptions{WriteIndented=true}));}
        GetTree().Quit(result);
    }
    // Exercise the owning repaired normal-controller helper directly; native physics remains unchanged.
    static string? Choose(DiscFieldView view,Fixed3 me,Dictionary<string,(double X,double Z)> ways,double dx,double dz,int stuck) =>
        ValidateDiscOpening.NavigationDirection(view.Host.Walkmesh,view.Host,view.Interpreter,me,ways,dx,dz,stuck);
    async System.Threading.Tasks.Task Tick(string? want){if(held!=want){if(held!=null)RouteBattlePlayer.PressInput(held,false);if(want!=null)RouteBattlePlayer.PressInput(want,true);held=want;}loop._PhysicsProcess(1.0/60);await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);if(loop.Failure!="")throw new Exception(loop.Failure);}
    async System.Threading.Tasks.Task Capture(string name){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);GetViewport().GetTexture().GetImage().SavePng(Path.Combine(output,name+".png"));}
}
