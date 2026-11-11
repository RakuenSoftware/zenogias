using Godot;
using System;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Walkmesh layers as the field mover uses them: 8007c9ec stops a body at a 0x800000 triangle only on layer 0
/// (WalkSurface.BlocksUnwalkable from the converted "unwalkable_blocks"), the crossed triangle has no height on its layer,
/// and the layer selection (XenoWalkLayers, 80084b88) moves the body to the surface below it, as Fei leaves the 74 lift.</summary>
public partial class WalkLayerContracts : Node
{
    private const double Tick = 1d / 30;
    private const string Layers = """[{"vertices":[[-10,0,-10],[0,0,-10],[0,0,0],[-10,0,0],[10,0,-10],[10,0,0],[0,0,10],[-10,0,10],[10,0,10]],"triangles":[{"vertices":[0,2,1],"walkable":true,"material":0,"neighbours":[1,3,-1]},{"vertices":[0,3,2],"walkable":true,"material":0,"neighbours":[-1,4,0]},{"vertices":[1,5,4],"walkable":false,"material":8388608,"neighbours":[3,-1,-1]},{"vertices":[1,2,5],"walkable":false,"material":8388608,"neighbours":[0,6,2]},{"vertices":[3,6,2],"walkable":true,"material":0,"neighbours":[5,7,1]},{"vertices":[3,7,6],"walkable":true,"material":0,"neighbours":[-1,-1,4]},{"vertices":[2,8,5],"walkable":true,"material":0,"neighbours":[7,-1,3]},{"vertices":[2,6,8],"walkable":true,"material":0,"neighbours":[4,-1,6]}],"unwalkable_blocks":true},{"vertices":[[-10,1,0],[0,1,0],[0,1,10],[-10,1,10],[10,1,0],[10,1,10]],"triangles":[{"vertices":[0,2,1],"walkable":true,"material":0,"neighbours":[1,3,-1]},{"vertices":[0,3,2],"walkable":true,"material":0,"neighbours":[-1,-1,0]},{"vertices":[1,5,4],"walkable":false,"material":8388608,"neighbours":[3,-1,-1]},{"vertices":[1,2,5],"walkable":false,"material":8388608,"neighbours":[0,-1,2]}],"unwalkable_blocks":false},{"vertices":[[-10,-5,-10],[0,-5,-10],[0,-5,0],[-10,-5,0]],"triangles":[{"vertices":[0,2,1],"walkable":true,"material":0,"neighbours":[1,-1,-1]},{"vertices":[0,3,2],"walkable":true,"material":0,"neighbours":[-1,-1,0]}],"unwalkable_blocks":true}]""";
    public override void _Ready()
    {
        try { Run(); GetTree().Quit(); }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
    private void Run()
    {
        var field = new FieldScene(); AddChild(field); field.SetPhysicsProcess(false);
        using var document = Json.ParseString("{\"schema\":1,\"presentation_hz\":30,\"objects\":[{\"id\":0,\"position\":[-2,0,-5],\"sprite\":true}],\"models\":[],\"walkmeshes\":" + Layers + "}").AsGodotDictionary();
        using (var textures = new Godot.Collections.Dictionary()) { var loaded = field.LoadField(document, textures); if (loaded != Error.Ok) throw new Exception("Contract geometry did not load: " + loaded); }
        using var pixels = Image.CreateEmpty(2, 2, false, Image.Format.Rgba8); pixels.Fill(Colors.White);
        using var definition = Json.ParseString("""{"schema":1,"frames":{"1":{"size":[2,2],"offset":[0,1]}},"animations":{}}""").AsGodotDictionary();
        using (var animations = definition["animations"].AsGodotDictionary())
            for (int view = 0; view < 5; view++) foreach (string name in new[] { "idle", "walk" }) animations[name + "." + view] = Json.ParseString("""[{"frame":1,"ticks":100}]""").AsGodotArray();
        using var images = new Godot.Collections.Dictionary { ["1"] = ImageTexture.CreateFromImage(pixels) };
        if (field.SetCharacter("0", definition, images) != Error.Ok) throw new Exception("The body did not take its character.");
        if (!field.WalkmeshLayers[0].BlocksUnwalkable || field.WalkmeshLayers[1].BlocksUnwalkable) throw new Exception("The converted per-layer blocking was not loaded.");
        var selection = XenoWalkLayers.Load(document); var body = field.Actors["0"];
        if (field.AttachPlayer("0", field.WalkmeshLayers[0], 0) != Error.Ok) throw new Exception("The body could not attach.");
        field.ControlEnabled = true; field.CameraScriptMode = true;
        // Layer 0: the unwalkable quarter (x > 0, z < 0) stops the body.
        field.SetActorPosition("0", new(-2, 0, -5)); field.PlayerTriangle = field.SurfacePosition(body.Position, -1, field.WalkmeshLayers[0]).Triangle;
        for (int tick = 0; tick < 90; tick++) field.MoveActor(Vector3.Right, Tick);
        if (body.Position.X > .001f) throw new Exception("Layer 0 let the body onto an unwalkable triangle: " + body.Position);
        // Layer 1 (y 1 over z > 0): the same material does not stop the body; a projection looking for unwalkable
        // triangles still finds it, and the selection then drops the body to layer 0, the only surface left under it.
        field.SetActorPosition("0", new(-2, 1, 5));
        if (field.SetActorWalkmesh("0", 1) != Error.Ok) throw new Exception("The body could not take layer 1.");
        field.PlayerTriangle = field.SurfacePosition(body.Position, -1, field.WalkmeshLayers[1]).Triangle;
        if (selection.Select(field, "0", false) != 1) throw new Exception("The body left a walkable layer-1 surface.");
        for (int tick = 0; tick < 90 && body.Position.X < 3; tick++) field.MoveActor(Vector3.Right, Tick);
        if (body.Position.X < 3) throw new Exception("Layer 1 stopped the body at an unwalkable triangle: " + body.Position);
        if (!field.SurfacePosition(body.Position, -1, field.WalkmeshLayers[1], new(InvertWalkable: true)).Ok) throw new Exception("The unwalkable triangle is no longer found as such.");
        if (selection.Select(field, "0", false) != 0 || field.ActorWalkmeshes.GetValueOrDefault("0") != 0 || Math.Abs(body.Position.Y) > .001f) throw new Exception("The layer selection did not drop the body to layer 0: " + body.Position);
        GD.Print("XENO_WALK_LAYER_CONTRACT_OK layer0_blocks=1 layer1_crosses=1 invert_query=1 drop_to_layer0=1");
    }
}
