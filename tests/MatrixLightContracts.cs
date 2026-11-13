using System;
using Godot;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Runs the engine's matrix light contract from the game project (engine contracts cannot run from the engine copy):
/// <see cref="Run"/> has the same body as addons/wol_engine/scripts/MatrixLightContracts.cs.</summary>
public partial class MatrixLightContracts : Node
{
    public override void _Ready()
    {
        int code = 1;
        try { Run(this); code = 0; }
        catch (Exception error) { GD.PrintErr("WOL_MATRIX_LIGHT_CONTRACTS_FAIL " + error.Message); }
        GetTree().Quit(code);
    }

    public static void Run(Node host)
    {
        var field = new FieldScene(); host.AddChild(field); field.SetPhysicsProcess(false);
        try
        {
            using var document = Json.ParseString("""
                {"schema":1,"presentation_hz":30,"walkmeshes":[],
                 "models":[{"blocks":[{"groups":[
                   {"texture":"t","vertices":[0,0,0, 1,0,0, 0,1,0],"uv":[0,0, 1,0, 0,1],"colors":[.25,.25,.25,1, .25,.25,.25,1, .25,.25,.25,1],"normals":[0,0,1, 0,0,1, 0,1,0],"matrix_light":{"base":[1,1,1,1, 1,1,1,1, 1,1,1,1]}},
                   {"vertices":[0,0,1, 1,0,1, 0,1,1],"uv":[0,0, 1,0, 0,1],"colors":[1,0,0,1, 1,0,0,1, 1,0,0,1],"matrix_light":{"base":[.5,0,0,1, .5,0,0,1, .5,0,0,1]}},
                   {"texture":"t","blend":"add","opacity":0.25,"depth_cue":true,"vertices":[0,0,2, 1,0,2, 0,1,2],"uv":[0,0, 1,0, 0,1],"colors":[1,1,1,1, 1,1,1,1, 1,1,1,1],"matrix_light":{"base":[1,1,1,1, 1,1,1,1, 1,1,1,1]}},
                   {"texture":"t","vertices":[0,0,3, 1,0,3, 0,1,3],"uv":[0,0, 1,0, 0,1],"colors":[1,1,1,1, 1,1,1,1, 1,1,1,1]}]}]}],
                 "objects":[{"id":0,"model":0,"position":[0,0,0]},{"id":1,"model":0,"position":[2,0,0],"rotation_radians":[0,1.5707964,0]}]}
                """).AsGodotDictionary();
            using var image = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8); image.Fill(Colors.White);
            var textures = new Godot.Collections.Dictionary { ["t"] = ImageTexture.CreateFromImage(image) };
            if (field.LoadField(document, textures) != Error.Ok) throw new InvalidOperationException("The matrix light fixture did not load.");
            var mesh = (ArrayMesh)field.ModelMeshes[0];
            if ((mesh.SurfaceGetFormat(0) & Mesh.ArrayFormat.FormatCustom1) == 0 || (mesh.SurfaceGetFormat(0) & Mesh.ArrayFormat.FormatCustom0) == 0 || (mesh.SurfaceGetFormat(3) & Mesh.ArrayFormat.FormatCustom0) != 0) throw new InvalidOperationException("The base colours are not the lit surface's custom channel 0 (or the plain surface has one).");
            if (mesh.SurfaceGetArrays(0)[(int)Mesh.ArrayType.Custom1].AsFloat32Array()[9] != 1) throw new InvalidOperationException("A matrix-lit group's own normals were not kept.");
            // A base list of the wrong length is refused.
            using (var bad = Json.ParseString("""{"schema":1,"presentation_hz":30,"walkmeshes":[],"models":[{"blocks":[{"groups":[{"vertices":[0,0,0, 1,0,0, 0,1,0],"uv":[0,0, 1,0, 0,1],"colors":[1,1,1,1, 1,1,1,1, 1,1,1,1],"matrix_light":{"base":[1,1,1,1]}}]}]}],"objects":[]}""").AsGodotDictionary())
            {
                var other = new FieldScene(); host.AddChild(other);
                try { if (other.LoadField(bad, textures) != Error.InvalidData) throw new InvalidOperationException("A base list of the wrong length was taken."); }
                finally { other.QueueFree(); }
            }
            var light = new ModelMatrixLight(new Vector3(0, 0, 1), new Vector3(1, 0, 0), Vector3.Zero, new Vector3(.5f, .5f, .5f), new Vector3(1, 0, 0), Vector3.Zero, new Vector3(.25f, .25f, .25f));
            if (field.SetModelMatrixLight(light with { Back = new Vector3(float.NaN, 0, 0) }) != Error.InvalidParameter) throw new InvalidOperationException("A light with a non-finite back colour was taken.");
            if (field.SetModelMatrixLight(light) != Error.Ok) throw new InvalidOperationException("The light was refused.");
            // Two objects x three opted-in surfaces; the plain surface keeps its standard material.
            if (field.MatrixLitSurfaces != 6) throw new InvalidOperationException($"{field.MatrixLitSurfaces} surfaces lit, not 6.");
            var view = (MeshInstance3D)field.Actors["0"].GetChild(0);
            if (view.GetSurfaceOverrideMaterial(0) is not ShaderMaterial lit || view.GetSurfaceOverrideMaterial(3) != null) throw new InvalidOperationException("The opted-in surface is not lit by the matrix light, or the plain one is.");
            if ((Vector3)lit.GetShaderParameter("light_direction0") != new Vector3(0, 0, 1) || (Vector3)lit.GetShaderParameter("light_colour1") != new Vector3(1, 0, 0) || (Vector3)lit.GetShaderParameter("back_colour") != new Vector3(.25f, .25f, .25f))
                throw new InvalidOperationException("The light's directions, colours or back colour did not reach the surface.");
            if (lit.Shader.GetShaderUniformList().Count < 12) throw new InvalidOperationException($"The light shader did not compile ({lit.Shader.GetShaderUniformList().Count} uniforms).");
            if (!lit.Shader.Code.Contains("MODEL_NORMAL_MATRIX*CUSTOM1.xyz") || !lit.Shader.Code.Contains("CUSTOM0.rgb*lit*128.0") || lit.Shader.Code.Contains("COLOR"))
                throw new InvalidOperationException("The textured surface is not lit at draw time from its world normal and base colour, or keeps its vertex colours.");
            if (view.GetSurfaceOverrideMaterial(1) is not ShaderMaterial flat || !flat.Shader.Code.Contains("CUSTOM0.rgb*lit*255.0") || flat.Shader.Code.Contains("texture(")) throw new InvalidOperationException("The untextured surface does not draw its lit base colour.");
            // A cue takes the surfaces opted into both; clearing it gives them back to the light.
            if (field.SetModelDepthCue(new ModelDepthCue(Colors.White, Colors.White, 0, 0)) != Error.Ok || field.MatrixLitSurfaces != 4 || field.DepthCuedSurfaces != 2) throw new InvalidOperationException($"The cue did not take the doubly opted-in surfaces ({field.MatrixLitSurfaces} lit, {field.DepthCuedSurfaces} cued).");
            field._Process(0);
            if (field.MatrixLitSurfaces != 4 || view.GetSurfaceOverrideMaterial(2) is not ShaderMaterial cued || !cued.Shader.Code.Contains("cue_near")) throw new InvalidOperationException("The light took a cued surface back under the cue.");
            field.SetModelDepthCue(null); field._Process(0);
            if (field.MatrixLitSurfaces != 6 || field.DepthCuedSurfaces != 0) throw new InvalidOperationException("Clearing the cue did not give its surfaces back to the light.");
            // A model style prepared under the light: its own copies take the light again.
            if (field.PrepareModelStyle("1", out var styled) != Error.Ok || styled == null) throw new InvalidOperationException("The model style did not prepare under the light.");
            field._Process(0);
            if (styled.GetSurfaceOverrideMaterial(0) is not ShaderMaterial || field.MatrixLitSurfaces != 6) throw new InvalidOperationException("The prepared copies are not lit.");
            if (field.SetModelMatrixLight(null) != Error.Ok || field.MatrixLitSurfaces != 0 || view.GetSurfaceOverrideMaterial(0) != null || styled.GetSurfaceOverrideMaterial(0) is not StandardMaterial3D)
                throw new InvalidOperationException("Clearing the light did not give the surfaces their materials back.");
            GD.Print("WOL_MATRIX_LIGHT_CONTRACTS_PASS lit=6 draw_time_normal=1 base_channel=1 vertex_colours_replaced=1 cue_first=1 copies_lit=1 cleared=1");
        }
        finally { field.QueueFree(); }
    }
}
