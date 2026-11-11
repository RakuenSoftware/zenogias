using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using Wol.Engine.World;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno.Tests;

/// <summary>Renders converted field assets straight from a converter output folder, without an installation.</summary>
/// <remarks>
/// Arguments: --assets=FILE or --disc=IMAGE (decode the field from the disc at load time), (asset key to {file}, as the converters return it), --field=N,
/// --character=ID:ACTOR:ANIMATION (repeatable; binds `character.ID` to field actor ACTOR),
/// --focus=ACTOR, --ticks=N, --every=K, --capture=PREFIX (writes PREFIX-TTTT.png every K ticks), --tints=ACTOR:R,G,B:R2,G2,B2.
/// The run fails when the field or a character does not load, so a capture always shows converted data.
/// </remarks>
public partial class RenderFieldAssets : FieldView
{
    private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);

    private Variant Json(string key)
    {
        if (!_files.TryGetValue(key, out var path)) throw new InvalidOperationException("Missing converted asset " + key);
        return Godot.Json.ParseString(FileAccess.GetFileAsString(path));
    }

    private ImageTexture Texture(string key)
    {
        if (!_files.TryGetValue(key, out var path)) throw new InvalidOperationException("Missing converted image " + key);
        using var image = new Image();
        if (image.LoadPngFromBuffer(FileAccess.GetFileAsBytes(path)) != Error.Ok) throw new InvalidOperationException("Cannot decode " + path);
        return ImageTexture.CreateFromImage(image);
    }

    public override void _UnhandledInput(InputEvent @event) { }

    public override async void _Ready()
    {
        try
        {
            GetNode<TitleLoop>("/root/TitleLoop").Paused = true;
            int fieldId = 0, ticks = 60, every = 10; string capture = "", focus = ""; var characters = new List<string[]>();
            foreach (string arg in OS.GetCmdlineUserArgs())
            {
                if (arg.StartsWith("--assets=", StringComparison.Ordinal))
                {
                    string file = arg[9..], folder = System.IO.Path.GetDirectoryName(file)!;
                    using var manifest = JsonDocument.Parse(System.IO.File.ReadAllText(file));
                    foreach (var entry in manifest.RootElement.EnumerateObject()) _files[entry.Name] = folder + "/" + entry.Value.GetProperty("file").GetString();
                }
                else if (arg.StartsWith("--field=", StringComparison.Ordinal)) fieldId = int.Parse(arg[8..], CultureInfo.InvariantCulture);
                else if (arg.StartsWith("--ticks=", StringComparison.Ordinal)) ticks = int.Parse(arg[8..], CultureInfo.InvariantCulture);
                else if (arg.StartsWith("--every=", StringComparison.Ordinal)) every = int.Parse(arg[8..], CultureInfo.InvariantCulture);
                else if (arg.StartsWith("--capture=", StringComparison.Ordinal)) capture = arg[10..];
                else if (arg.StartsWith("--focus=", StringComparison.Ordinal)) focus = arg[8..];
                else if (arg.StartsWith("--character=", StringComparison.Ordinal)) characters.Add(arg[12..].Split(':'));
            }
            GDictionary document, textures;
            string disc = Array.Find(OS.GetCmdlineUserArgs(), arg => arg.StartsWith("--disc=", StringComparison.Ordinal))?[7..] ?? "";
            if (disc != "")
            {
                // --disc=IMAGE: the field decoded from the original files at load time instead of a converter folder.
                using var source = Xeno.Disc.XenoDisc.OpenImage(disc);
                // --battle=B with --disc: the arena of formation B of the field's encounter block instead of the field.
                string battle = Array.Find(OS.GetCmdlineUserArgs(), arg => arg.StartsWith("--battle=", StringComparison.Ordinal))?[9..] ?? "";
                (document, textures) = battle != ""
                    ? FieldDiscDocument.BuildArena(Xeno.Disc.BattleArenaSource.Load(source, Xeno.Disc.BattleArenaSource.Formation(Xeno.Disc.FieldArchive.Load(source, fieldId).Encounters, int.Parse(battle, CultureInfo.InvariantCulture))))
                    : FieldDiscDocument.Build(Xeno.Disc.FieldSceneSource.Load(source, fieldId, new Xeno.Disc.FieldSharedResources(source)));
            }
            else
            {
                document = Json("field." + fieldId).AsGodotDictionary(); textures = new GDictionary();
                foreach (var pair in document["textures"].AsGodotDictionary()) textures[pair.Key] = Texture(pair.Value.AsString());
            }
            var field = Field = new FieldScene(); AddChild(field); field.SetPhysicsProcess(false);
            if (field.LoadField(document, textures) != Error.Ok) throw new InvalidOperationException("Converted field " + fieldId + " failed to load.");
            using var emptyDefinition = new GDictionary(); Definition = new(emptyDefinition);
            foreach (var parts in characters)
            {
                if (parts.Length != 3) throw new InvalidOperationException("--character needs ID:ACTOR:ANIMATION.");
                var definition = Json("character." + parts[0]).AsGodotDictionary(); var images = new GDictionary();
                foreach (var frame in definition["frames"].AsGodotDictionary())
                {
                    images[frame.Key] = Texture(frame.Value.AsGodotDictionary()["asset"].AsString());
                    // Layered drawings: one picture per layer (image key FRAME.layer.N).
                    if (frame.Value.AsGodotDictionary().TryGetValue("layers", out var layers)) for (int index = 0; index < layers.AsGodotArray().Count; index++) images[frame.Key.AsString() + ".layer." + index] = Texture(layers.AsGodotArray()[index].AsString());
                }
                if (field.SetCharacter(parts[1], definition, images) != Error.Ok) throw new InvalidOperationException("Character " + parts[0] + " did not bind to actor " + parts[1] + ".");
                if (field.SetActorAnimation(parts[1], parts[2]) != Error.Ok) throw new InvalidOperationException("Animation " + parts[2] + " is not available on " + parts[0] + ".");
            }
            field.PrepareEnvironment(); if (field.SetAmbientLight(Colors.White, false) != Error.Ok) throw new InvalidOperationException("Cannot light the field.");
            foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--tints=", StringComparison.Ordinal))
            {
                // --tints=ACTOR:R,G,B:R2,G2,B2 sets the primary and secondary sprite tints (the fe 5f/9a colours / 128).
                var parts = arg[8..].Split(':'); var first = Array.ConvertAll(parts[1].Split(','), value => double.Parse(value, CultureInfo.InvariantCulture)); var second = Array.ConvertAll(parts[2].Split(','), value => double.Parse(value, CultureInfo.InvariantCulture));
                if (field.ApplySpriteStyle(parts[0], new() { Red = first[0], Green = first[1], Blue = first[2], SecondRed = second[0], SecondGreen = second[1], SecondBlue = second[2] }) != Error.Ok) throw new InvalidOperationException("Cannot tint actor " + parts[0] + ".");
            }
            foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--rig=", StringComparison.Ordinal))
            {
                // --rig=ID:ACTOR:PLAN binds converted rig.ID to an actor and plays one of its plans.
                var parts = arg[6..].Split(':'); var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets");
                foreach (var pair in _files) assets.ResolvedAssets[pair.Key] = pair.Value;
                var rig = assets.RigContent(parts[0]) ?? throw new InvalidOperationException("Converted rig " + parts[0] + " did not load.");
                if (field.PrepareRigBank(parts[1], parts[0], rig.Scene, rig.Plans) != Error.Ok || field.ActivateRig(field.RigBanks[(parts[1], parts[0])]) != Error.Ok) throw new InvalidOperationException("Cannot bind rig " + parts[0] + ".");
                if (field.PlayRigAnimation(parts[1], rig.Plans[parts[2]]) != Error.Ok) throw new InvalidOperationException("Rig plan " + parts[2] + " did not play.");
            }
            foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--position=", StringComparison.Ordinal))
            {
                // --position=ACTOR:x,y,z moves an actor to a chosen point (actors placed by events start at their header spot).
                var parts = arg[11..].Split(':'); var v = parts[1].Split(',');
                field.Actors[parts[0]].Position = new(float.Parse(v[0], CultureInfo.InvariantCulture), float.Parse(v[1], CultureInfo.InvariantCulture), float.Parse(v[2], CultureInfo.InvariantCulture));
            }
            var eyeOffset = new Vector3(0, 6, 10);
            foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--eye=", StringComparison.Ordinal)) { var v = arg[6..].Split(','); eyeOffset = new(float.Parse(v[0], CultureInfo.InvariantCulture), float.Parse(v[1], CultureInfo.InvariantCulture), float.Parse(v[2], CultureInfo.InvariantCulture)); }
            var target = focus != "" ? field.Actors[focus].Position : field.HasBounds ? field.Bounds.GetCenter() : Vector3.Zero;
            field.SnapCamera(CameraPart.Target, target); field.SnapCamera(CameraPart.Eye, target + eyeOffset);
            int captured = 0; var stripTextures = new List<string>();
            foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--strips=", StringComparison.Ordinal))
                foreach (string id in arg[9..].Split(','))
                {
                    if (field.StartTextureStripAnimation(id) != Error.Ok) throw new InvalidOperationException("Texture strip " + id + " did not start.");
                    foreach (var drawing in document["texture_strips"].AsGodotDictionary()[id].AsGodotDictionary()["drawings"].AsGodotArray()) stripTextures.Add(drawing.AsGodotDictionary()["texture"].AsString());
                }
            foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--patches=", StringComparison.Ordinal))
            {
                // Texture copies applied in command order, as the field's events would; each step saves the pictures drawn into.
                var regions = XenoTextureRegions.Load(field, document, textures) ?? throw new InvalidOperationException("The field has no texture regions.");
                int step = 0;
                foreach (string patch in arg[10..].Split(','))
                {
                    if (regions.Apply(patch) != Error.Ok) throw new InvalidOperationException("Texture patch " + patch + " failed.");
                    step++;
                    if (capture == "") continue;
                    foreach (var pair in textures) if (pair.Value.AsGodotObject() is Texture2D texture && regions.Pixels(texture) is { } pixels) { pixels.SavePng($"{capture}-patch{step:00}-{pair.Key.AsString()}.png"); captured++; }
                }
            }
            for (int tick = 0; tick <= ticks; tick++)
            {
                if (tick > 0) field.AdvancePresentation();
                field._PhysicsProcess(1d / 60);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (capture == "" || tick % every != 0 || DisplayServer.GetName() == "headless") continue;
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb();
                image.SavePng($"{capture}-{tick:0000}.png"); captured++;
                foreach (string texture in stripTextures) { using var drawn = field.TextureStripTexture(texture)?.GetImage() ?? throw new InvalidOperationException("No strip surface for " + texture); drawn.SavePng($"{capture}-strip-{tick:0000}-{texture}.png"); }
            }
            GD.Print($"XENO_RENDER_FIELD_ASSETS_PASS field={fieldId} characters={characters.Count} captures={captured}");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
