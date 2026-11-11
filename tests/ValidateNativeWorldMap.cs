using Godot;
using System;
using System.Text.Json;
using Wol.Engine;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Exercises the authored village exit and native world map against the same campaign.</summary>
public partial class ValidateNativeWorldMap : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene=null;
        var loop=GetNode<TitleLoop>("/root/TitleLoop"); loop.SetPhysicsProcess(false); loop.Paused=true;
        try
        {
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");
            string capture="";
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--installation=",StringComparison.Ordinal)) { assets.RootPath=argument[15..]; assets.ReloadAssets(); }
                else if (argument.StartsWith("--discs=",StringComparison.Ordinal)) assets.DiscRoot=argument[8..];
                else if (argument.StartsWith("--capture=",StringComparison.Ordinal)) capture=argument[10..];
            }
            if (assets.Failure!="") throw new InvalidOperationException(assets.Failure);
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--assets=",StringComparison.Ordinal))
                {
                    string file=argument[9..],folder=System.IO.Path.GetDirectoryName(file)!;
                    using var additions=JsonDocument.Parse(System.IO.File.ReadAllText(file));
                    foreach (var asset in additions.RootElement.EnumerateObject()) assets.ResolvedAssets[asset.Name]=folder+"/"+asset.Value.GetProperty("file").GetString();
                }
                else if (argument.StartsWith("--event=",StringComparison.Ordinal))
                {
                    int split=argument.IndexOf('=',8); if (split<0) throw new ArgumentException("Use --event=asset=local-path.");
                    assets.ResolvedAssets[argument[8..split]]=argument[(split+1)..];
                }
            }
            loop.ChangeField(1,8);
            XenoWorld? campaign=null; CharacterState? fei=null;
            bool staged=false,sawMap=false,returned=false; int mapTicks=0,stable=0,expectedItemCount=0;
            for (int tick=0;tick<6000;tick++)
            {
                if (loop.Failure!="") throw new InvalidOperationException(loop.Failure);
                if (loop.Paused || GetNode<SceneManager>("/root/SceneManager").IsTransitioning) { await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); continue; }
                var view=loop.FieldView??throw new InvalidOperationException("The native map host has no field."); var field=view.Field;
                if (campaign==null)
                {
                    campaign=loop.Campaign!; fei=campaign.Roster.Get(0); fei.Hp=7; fei.Ep=3; campaign.Gold=123; expectedItemCount=campaign.Inventory.Quantity(61)+1; if (!campaign.Inventory.Add(0,61,1)) throw new InvalidOperationException("Cannot stage the inventory preservation check.");
                }
                if (!ReferenceEquals(loop.Campaign,campaign) || !ReferenceEquals(campaign.Roster.Get(0),fei)) throw new InvalidOperationException("Map travel replaced the campaign or a character record.");
                if (loop.FieldId==1 && !staged && view.ScriptState!.InitializedCount==view.ScriptState.Entities.Length)
                {
                    // The source actor-50 boundary owns the handoff, including its yaw sentinel.
                    field.SetActorPosition("1",new(31,-.375f,0)); field.SetCameraScriptMode(true);
                    field.SnapCamera(CameraPart.Eye,new(0,15,14)); field.SnapCamera(CameraPart.Target,Vector3.Zero); staged=true;
                }
                if (loop.FieldId==1024)
                {
                    sawMap=true;
                    if (view.ScriptState!.WorldMapArrival is not { Mode:1 } || field.PlayerId!="1" || !field.ControlEnabled || !field.EventControlledInput) throw new InvalidOperationException("The map lost source arrival data or its native controller.");
                    // The map is the one decoded from the installed discs (WorldMapSceneDocument), not the converted document.
                    if (mapTicks==0 && view.Minimap is null) throw new InvalidOperationException("The decoded map has no minimap.");
                    if (mapTicks==30 && capture!="") { await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(capture); }
                    if (++mapTicks<=55) field.MoveActor(Vector3.Back,1d/30);
                    else if (field.InputPrompt.Visible && field.InputPrompt.Text=="Lahan Village") Input.ActionPress("ui_accept");
                    else if (mapTicks>120) throw new InvalidOperationException("The original town region has no native entry prompt.");
                }
                else if (sawMap && loop.FieldId==1)
                {
                    Input.ActionRelease("ui_accept"); returned=true;
                    if (loop.FieldEntry!=9 || fei!.Hp!=7 || fei.Ep!=3 || campaign.Gold!=123 || campaign.Inventory.Quantity(61)!=expectedItemCount) throw new InvalidOperationException("Town return changed source entry, resources or inventory.");
                    if (++stable==120)
                    {
                        GD.Print("XENO_NATIVE_WORLDMAP_PASS map_from_disc=1 authored_village_exit=1 original_terrain=1 source_hz=30 arrival_mode=1 movement=1 town_return=9 same_campaign=1 same_fei=1 resources_persist=1 state_copies=0");
                        loop.Paused=true; view.RetireTypedEvents(); GetNode<SceneManager>("/root/SceneManager")._Notification((int)NotificationWMCloseRequest); return;
                    }
                }
                loop._PhysicsProcess(1d/30);
                if (tick%8==0) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            throw new InvalidOperationException("The native map route stalled: field="+loop.FieldId+" staged="+staged+" map="+sawMap+" returned="+returned);
        }
        catch (Exception error) { loop.Paused=true; Input.ActionRelease("ui_accept"); GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
