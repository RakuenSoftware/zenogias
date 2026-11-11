using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Wol.Engine.World;
using Xeno.Disc;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno.Tests;

/// <summary>
/// Renders one character and one dialogue line twice, side by side: from the disc at load time (SpriteBank, XenoFont, XenoText)
/// and from the old converter's installed files, through the same engine loaders, and compares the two halves pixel by pixel.
/// Arguments: disc image, reference folder (character-fei.json + fei-frame-NNN.png + dialogue-font.json/png), output PNG.
/// </summary>
public partial class DiscDecoderRender : Node
{
    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs(); string discPath = args[0], reference = args[1], output = args[2];
            using var disc = XenoDisc.OpenImage(discPath);
            var assets = new XenogearsAssets();
            const int Half = 240, Height = 200;
            var viewport = new SubViewport { Size = new(Half * 2, Height), TransparentBg = false, RenderTargetUpdateMode = SubViewport.UpdateMode.Always, OwnWorld3D = true }; AddChild(viewport);
            var halves = new SubViewport[2];
            // Left half: decoded from the disc. Right half: the old converter's files.
            using var decoded = assets.CharacterContent(new SpriteBank(XenoDisc.Unpack(disc.DirectoryFile(4, 3))), SpriteHost.Field);
            using var installedDefinition = Json.ParseString(System.IO.File.ReadAllText(reference + "/character-fei.json")).AsGodotDictionary();
            var installedImages = new GDictionary();
            foreach (var key in installedDefinition["frames"].AsGodotDictionary().Keys)
            {
                // The same enlargement the installed path applies (XenogearsAssets.CharacterContent -> ScaledTexture).
                using var image = Image.LoadFromFile($"{reference}/fei-frame-{int.Parse(key.AsString()):D3}.png");
                var scaling = assets.SpriteScaling; using var scaled = scaling.Enlarges ? scaling.Apply(image) : (Image)image.Duplicate(); installedImages[key] = ImageTexture.CreateFromImage(scaled);
            }
            var font = assets.FontAsset(XenoFont.Load(disc));
            Font installedFont;
            using (var fontDocument = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllBytes(reference + "/dialogue-font.json")))
            using (var fontImage = Image.LoadFromFile(reference + "/dialogue-font.png")) installedFont = Wol.Engine.Ui.BitmapFontAsset.Load(fontDocument.RootElement, fontImage, assets.TextScaling.Factor);
            var names = XenoNames.Load(disc);
            var message = XenoText.Messages(new FieldArchive(disc.Field(2)).Dialogue, slot => slot < names.Length ? names[slot] : null)[1];
            var dialogue = XenogearsAssets.Dialogue(message);
            string installedText = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(reference + "/text-2.json")).RootElement[1].GetProperty("text").GetString()!;
            for (int side = 0; side < 2; side++)
            {
                var half = halves[side] = new SubViewport { Size = new(Half, Height), TransparentBg = false, OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always }; AddChild(half);
                var field = new FieldScene(); half.AddChild(field); field.SetPhysicsProcess(false); field.SetProcess(false);
                using var document = Json.ParseString("""{"schema":1,"models":[],"objects":[{"id":0,"model":-1,"sprite":true,"position":[0,0,0]}],"walkmeshes":[]}""").AsGodotDictionary();
                if (field.LoadField(document, new()) != Error.Ok) throw new InvalidOperationException("Cannot load the empty field.");
                var error = side == 0 ? field.SetCharacter("0", decoded["definition"].AsGodotDictionary(), decoded["images"].AsGodotDictionary()) : field.SetCharacter("0", installedDefinition, installedImages);
                if (error != Error.Ok) throw new InvalidOperationException($"CharacterAsset rejected the {(side == 0 ? "decoded" : "installed")} bank: {error}.");
                field.Camera.Projection = Camera3D.ProjectionType.Orthogonal; field.Camera.Size = 3; field.Camera.Position = new(0, 0.6f, 10); field.Camera.LookAt(new(0, 0.6f, 0)); field.Camera.Current = true;
                var label = new Label { Text = side == 0 ? dialogue.Text : installedText, Position = new(8, 120), Size = new(Half - 16, 80) };
                label.AddThemeFontOverride("font", side == 0 ? font : installedFont); label.AddThemeFontSizeOverride("font_size", 11); half.AddChild(label);
            }
            for (int frame = 0; frame < 4; frame++) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); }
            using var left = halves[0].GetTexture().GetImage(); using var right = halves[1].GetTexture().GetImage();
            int differing = 0, ink = 0;
            for (int y = 0; y < Height; y++) for (int x = 0; x < Half; x++) { var a = left.GetPixel(x, y); var b = right.GetPixel(x, y); if (!a.IsEqualApprox(b)) differing++; if (a.R + a.G + a.B > 0.1f) ink++; }
            using var both = Image.CreateEmpty(Half * 2, Height, false, left.GetFormat());
            both.BlitRect(left, new(0, 0, Half, Height), new(0, 0)); both.BlitRect(right, new(0, 0, Half, Height), new(Half, 0)); both.SavePng(output);
            GD.Print($"WOL_DISC_DECODER_RENDER {(differing == 0 ? "PASS" : "FAIL")} pixels={Half * Height} drawn={ink} differing={differing} text=\"{dialogue.Text.Replace("\n", " ")}\" output={output}");
            GetTree().Quit(differing == 0 && ink > 100 ? 0 : 1);
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
