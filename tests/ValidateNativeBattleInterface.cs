using Godot;
using System;
using System.Collections.Generic;
using System.Text.Json;
using Wol.Engine.World;
using Xeno.Combat;

namespace Xeno.Tests;

/// <summary>Retail glyph packets compared with the native battle interface, without an event runtime.</summary>
public partial class ValidateNativeBattleInterface : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.Paused=true;loop.SetPhysicsProcess(false);
        try
        {
            string file="",capture="";foreach (string argument in OS.GetCmdlineUserArgs()) { if (argument.StartsWith("--program=",StringComparison.Ordinal)) file=argument[10..];if (argument.StartsWith("--capture=",StringComparison.Ordinal)) capture=argument[10..]; }
            using var fixture=JsonDocument.Parse(System.IO.File.ReadAllText(file));var source=fixture.RootElement;
            DamageDisplayContracts.Run(source);
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");string manifest=source.GetProperty("assets").GetString()!,folder=System.IO.Path.GetDirectoryName(manifest)!;
            using (var additions=JsonDocument.Parse(System.IO.File.ReadAllText(manifest))) foreach (var asset in additions.RootElement.EnumerateObject()) assets.ResolvedAssets[asset.Name]=folder+"/"+asset.Value.GetProperty("file").GetString();
            using var content=assets.FieldContent("battle.15.0");using var document=content["document"].AsGodotDictionary();using var textures=content["textures"].AsGodotDictionary();
            var definition=new FieldDefinition(document);var field=new FieldScene();AddChild(field);field.SetPhysicsProcess(false);
            if (field.LoadField(document,textures)!=Error.Ok) throw new Exception("Native battle UI geometry did not load.");
            field.ControlEnabled=false;field.SetCameraScriptMode(true);field.PrepareEnvironment();field.SetAmbientLight(Colors.White,false);
            field.Camera.SetFrustum(224f*.05f/512f,new(0,52f*.05f/512f),.05f,2000);
            using (var camera=document["camera"].AsGodotDictionary()) foreach (string component in new[]{"eye","target"})
            {
                using var point=camera[component].AsGodotArray();field.SnapCamera(component=="eye"?CameraPart.Eye:CameraPart.Target,new(point[0].AsSingle(),point[1].AsSingle(),point[2].AsSingle()));
            }
            using var normalSource=JsonDocument.Parse(Godot.FileAccess.GetFileAsString(assets.ResolvedAssets[definition.BattleInterface]));
            using var resultSource=JsonDocument.Parse(Godot.FileAccess.GetFileAsString(assets.ResolvedAssets[definition.ResultInterface]));
            // --disc-interface: both interfaces decoded from the copied disc (BattleInterfaceSource) instead of the converted documents.
            bool fromDisc=Array.IndexOf(OS.GetCmdlineUserArgs(),"--disc-interface")>=0;BattleInterface normal,results;
            if(fromDisc)
            {
                var disc=DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);var font=Xeno.Disc.XenoFont.Load(disc);
                int set=new Xeno.Disc.BattleFormation(Xeno.Disc.BattleArenaSource.Formation(Xeno.Disc.FieldArchive.Load(disc,15).Encounters,0)).EnemySet;
                normal=new BattleInterface(field,Xeno.Disc.BattleInterfaceSource.Combat(disc,set,new Dictionary<int,int>(),font));results=new BattleInterface(field,Xeno.Disc.BattleInterfaceSource.Result(disc,font));
                GD.Print($"XENO_NATIVE_BATTLE_INTERFACE_SOURCE disc enemy_set={set}");
            }
            else
            {
                normal=new BattleInterface(field,normalSource.RootElement,assets.ResolvedAssets);
                results=new BattleInterface(field,resultSource.RootElement,assets.ResolvedAssets);
            }
            using var disposeNormal=normal;using var disposeResults=results;
            // The disc interface names its textures by what they are: glyph crops battle[.result].ui.SSSS-CCCC-u-v-w-h, labels
            // names.ID, portraits portrait.N, bars bar.N; the fixture names the converted files.
            string Key(string converted)
            {
                if(!fromDisc)return converted;
                foreach(var (from,to) in new[]{("graphics/battle.ui.texture-","battle.ui."),("graphics/battle.result.ui.texture-","battle.result.ui."),("graphics/battle.result.portrait.","portrait."),("graphics/battle.result.bar.","bar."),("graphics/battle.result.names.","names.")})
                    if(converted.StartsWith(from,StringComparison.Ordinal))return to+converted[from.Length..];
                var names=System.Text.RegularExpressions.Regex.Match(converted,@"^graphics/battle\.names\.\d+\.(.*)$");
                return names.Success?"names."+names.Groups[1].Value:converted;
            }
            int menus=0,items=0,resultCases=0,names=0;int[] mapping=[];
            foreach (var test in source.GetProperty("menu_cases").EnumerateArray())
            {
                mapping=test.GetProperty("mapping").Deserialize<int[]>()!;
                if (normal.DrawMenu("test.menu",test.GetProperty("menu").GetInt32(),mapping,test.GetProperty("disabled").GetInt32())!=Error.Ok) throw new Exception("Native original menu rejected its source mapping.");
                var drawings=field.ScreenQuads["test.menu"].Drawings;var expected=test.GetProperty("rectangles");int visible=0;foreach (var drawing in drawings) if (drawing.Visible) visible++;
                if (visible!=expected.GetArrayLength()) throw new Exception("Native menu changed its original glyph count.");
                int index=0;
                foreach (var rectangle in expected.EnumerateArray())
                {
                    var quad=drawings[index++];var point=rectangle.GetProperty("offset");var size=rectangle.GetProperty("size");float shade=rectangle.GetProperty("brightness").GetSingle();
                    if (!quad.Visible || quad.Position!=new Vector2(point[0].GetSingle(),point[1].GetSingle()) || quad.Size!=new Vector2(size[0].GetSingle(),size[1].GetSingle()) || !quad.Modulate.IsEqualApprox(new(shade,shade,shade,1))) throw new Exception("Native menu differs from original coordinates, ordering or command-mask shading.");
                }
                menus++;
            }
            for (int warm=0;warm<32;warm++) normal.DrawMenu("test.menu",1,mapping,0);
            long before=GC.GetAllocatedBytesForCurrentThread();
            for (int repeat=0;repeat<1024;repeat++) if (normal.DrawMenu("test.menu",1,mapping,(repeat&1)==0?0:65535)!=Error.Ok) throw new Exception("Native menu redraw failed.");
            long menuBytes=GC.GetAllocatedBytesForCurrentThread()-before;if (menuBytes!=0) throw new Exception("Native command menu redraw allocated "+menuBytes+" bytes.");
            foreach (var test in source.GetProperty("name_cases").EnumerateArray())
            {
                int name=test.GetProperty("name").GetInt32();var size=test.GetProperty("size");
                if (normal.DrawAttackName(1,name)!=Error.Ok) throw new Exception("Native attack name failed.");
                var quad=field.ScreenQuads["battle.attack_name.1"].Drawings[0];
                if (quad.Position!=new Vector2(154-size[0].GetInt32()/2,202) || quad.Size!=new Vector2(size[0].GetSingle(),size[1].GetSingle())) throw new Exception("Native name centering differs from the original.");names++;
            }
            normal.DrawAttackName(1,0,false);
            var inventory=new InventoryState { Categories=[new ItemStack[150]] };
            foreach (var test in source.GetProperty("item_cases").EnumerateArray())
            {
                var args=test.GetProperty("args");var order=args.GetProperty("order").Deserialize<int[]>()!;
                Array.Clear(inventory.Categories[0]);foreach (var quantity in args.GetProperty("quantities").EnumerateObject()) inventory.Add(0,int.Parse(quantity.Name),quantity.Value.GetInt32());
                if (normal.DrawItems("test.items",order,inventory,args.GetProperty("cursor").GetInt32(),args.GetProperty("scroll").GetInt32(),args.GetProperty("pointer").GetInt32())!=Error.Ok) throw new Exception("Native item list rejected its original projection.");
                var drawings=field.ScreenQuads["test.items"].Drawings;var matched=new HashSet<ulong>();int visible=0;foreach (var quad in drawings) if (quad.Visible) visible++;
                foreach (var label in test.GetProperty("labels").EnumerateArray())
                {
                    var point=label.GetProperty("position");var size=label.GetProperty("size");string texture=Key(label.GetProperty("texture").GetString()!);bool found=false;
                    foreach (var quad in drawings)
                    {
                        if (!quad.Visible || matched.Contains(quad.GetInstanceId()) || quad.Position!=new Vector2(point[0].GetSingle(),point[1].GetSingle()) || quad.Size!=new Vector2(size[0].GetSingle(),size[1].GetSingle()) || quad.Texture.ResourceName!=texture) continue;
                        matched.Add(quad.GetInstanceId());found=true;break;
                    }
                    if (!found) throw new Exception("Native item raster differs from the original: "+texture);
                }
                if (visible!=matched.Count+36) throw new Exception("Native item borders, pointer, scrollbar or fills differ from the original.");items++;
            }
            int damageCases=0,damageSamples=0;
            foreach (var test in source.GetProperty("cases").EnumerateArray())
            {
                var origin=test.GetProperty("origin");var position=new System.Numerics.Vector3(origin[0].GetSingle(),origin[1].GetSingle(),origin[2].GetSingle());bool mirrored=test.GetProperty("mirrored").GetBoolean();
                var displays=new BattleDamageDisplays();displays.Begin(3,test.GetProperty("kind").GetInt32(),test.GetProperty("amount").GetInt32(),position,mirrored);int tick=0;
                foreach (var sample in test.GetProperty("samples").EnumerateArray())
                {
                    if (test.TryGetProperty("restart",out var restart) && tick==restart.GetProperty("tick").GetInt32()) displays.Begin(3,restart.GetProperty("type").GetInt32(),restart.GetProperty("amount").GetInt32(),position,mirrored);
                    else if (tick>0) displays.AdvanceTick();
                    ref readonly var popup=ref displays[3];
                    if (popup.Active)
                    {
                        var tint=new Color(popup.Red/128f,popup.Green/128f,popup.Blue/128f,popup.Opacity);
                        if (normal.DrawDamage("test.damage","3",popup.Kind,(uint)popup.Amount,Vector2.Zero,tint)!=Error.Ok) throw new Exception("Native damage drawing failed.");
                        var displayed=field.ScreenQuads["test.damage"];var anchor=displayed.Anchor.GlobalPosition;
                        if (field.MoveScreenQuads("test.damage",new Vector3(popup.Position.X,popup.Position.Y,popup.Position.Z)-anchor)!=Error.Ok) throw new Exception("Native damage anchor movement failed.");
                        var rectangles=sample.TryGetProperty("rectangles",out var replacement)?replacement:test.GetProperty("rectangles");int visible=0;foreach (var quad in displayed.Drawings) if (quad.Visible) visible++;
                        if (visible!=rectangles.GetArrayLength()) throw new Exception("Native decimal formatter changed its original tile count.");
                        int index=0;foreach (var rectangle in rectangles.EnumerateArray())
                        {
                            var quad=displayed.Drawings[index++];var point=rectangle.GetProperty("offset");var size=rectangle.GetProperty("size");
                            if (quad.Position!=new Vector2(point[0].GetSingle(),point[1].GetSingle()) || quad.Size!=new Vector2(size[0].GetSingle(),size[1].GetSingle()) || !quad.Modulate.IsEqualApprox(tint)) throw new Exception("Native damage tile differs from original order, position, dimensions or color.");
                        }
                    }
                    else field.HideScreenQuads("test.damage");
                    damageSamples++;tick++;
                }
                field._Process(0);if (field.ScreenQuads["test.damage"].Control.Visible) throw new Exception("A completed hit number reappeared during interpolation.");damageCases++;
            }
            foreach (var test in source.GetProperty("result_cases").EnumerateArray())
            {
                Error rendered;
                if (test.TryGetProperty("args",out var args)) rendered=results.DrawNotice("test.result",new(0,args.GetProperty("kind").GetInt32(),args.GetProperty("ability").GetInt32(),args.GetProperty("character").GetInt32()));
                else
                {
                    var prior=test.GetProperty("before");var after=test.GetProperty("after");
                    var actor=new CharacterState(0) { MaxHp=after.GetProperty("max_hp").GetInt64(),MaxEp=after.GetProperty("max_ep").GetInt64(),Attack=after.GetProperty("attack").GetInt32(),Hit=after.GetProperty("hit").GetInt32(),Defence=after.GetProperty("defence").GetInt32(),Evade=after.GetProperty("evade").GetInt32(),Ether=after.GetProperty("ether").GetInt32(),EtherDefence=after.GetProperty("ether_defence").GetInt32(),Agility=after.GetProperty("agility").GetInt32() };
                    var growth=new BattleGrowthDelta { MaxHp=(int)actor.MaxHp-prior.GetProperty("max_hp").GetInt32(),MaxEp=(int)actor.MaxEp-prior.GetProperty("max_ep").GetInt32(),Attack=actor.Attack-prior.GetProperty("attack").GetInt32(),Hit=actor.Hit-prior.GetProperty("hit").GetInt32(),Defence=actor.Defence-prior.GetProperty("defence").GetInt32(),Evade=actor.Evade-prior.GetProperty("evade").GetInt32(),Ether=actor.Ether-prior.GetProperty("ether").GetInt32(),EtherDefence=actor.EtherDefence-prior.GetProperty("ether_defence").GetInt32(),Agility=actor.Agility-prior.GetProperty("agility").GetInt32() };
                    rendered=results.DrawProgression("test.result",0,actor,growth);
                }
                if (rendered!=Error.Ok) throw new Exception("Native Result drawing failed: "+rendered);
                var drawings=field.ScreenQuads["test.result"].Drawings;var matched=new HashSet<ulong>();int visible=0;foreach (var quad in drawings) if (quad.Visible) visible++;
                foreach (string group in new[]{"rectangles","bars"}) foreach (var rectangle in test.GetProperty(group).EnumerateArray())
                {
                    var point=rectangle.GetProperty("position");var size=rectangle.GetProperty("size");string texture=Key(rectangle.GetProperty("texture").GetString()!);var tint=Colors.White;
                    if (rectangle.TryGetProperty("color",out var channels)) tint=new(channels[0].GetSingle(),channels[1].GetSingle(),channels[2].GetSingle(),channels[3].GetSingle());
                    bool found=false;foreach (var quad in drawings)
                    {
                        if (!quad.Visible || matched.Contains(quad.GetInstanceId()) || quad.Position!=new Vector2(point[0].GetSingle(),point[1].GetSingle()) || quad.Size!=new Vector2(size[0].GetSingle(),size[1].GetSingle()) || quad.Texture.ResourceName!=texture || !quad.Modulate.IsEqualApprox(tint)) continue;
                        if (rectangle.TryGetProperty("flip_x",out var flipX) && (quad.FlipH!=flipX.GetBoolean() || quad.FlipV!=rectangle.GetProperty("flip_y").GetBoolean())) continue;
                        matched.Add(quad.GetInstanceId());found=true;break;
                    }
                    if (!found) throw new Exception("Native Result differs from the original packet: "+rectangle);
                }
                if (visible!=matched.Count+13) throw new Exception("Native Result border or fill count differs from the original.");resultCases++;
            }
            field.HideScreenQuads("test.result");field.HideScreenQuads("test.items");mapping=source.GetProperty("menu_cases")[0].GetProperty("mapping").Deserialize<int[]>()!;normal.DrawMenu("test.menu",1,mapping,0);field._Process(0);
            if (field.ScreenQuads["test.result"].Control.Visible || field.ScreenQuads["test.items"].Control.Visible) throw new Exception("Hidden native battle canvases reappeared during presentation interpolation.");
            if (capture!="")
            {
                await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                using var image=GetViewport().GetTexture().GetImage();image.Convert(Image.Format.Rgba8);if (GetViewport().UseHdr2D) image.LinearToSrgb();image.SavePng(capture);
            }
            GD.Print($"XENO_NATIVE_BATTLE_INTERFACE_PASS menus={menus} names={names} item_lists={items} results={resultCases} damage_cases={damageCases} damage_samples={damageSamples} menu_redraw_bytes={menuBytes} native_glyph_atlas=1 pooled_controls=1 source_coordinates=1 source_shading=1 original_order=1 runtime_graphs=0 parsed_ui_state=0");GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString());GetTree().Quit(1); }
    }
}
