using Godot;
using System;
using System.Text.Json;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    private ScreenClipMask? _screenClip;
    public ScreenClipMask? ScreenClip => _screenClip;
    private Func<XenoWorld, XenoPresentation> BindScreen(JsonElement command)
    {
        string type = command.GetProperty("type").GetString()!; var args = command.GetProperty("args"); var scene = _scene;
        if (command.TryGetProperty("await", out var awaited) && awaited.GetBoolean()) throw new ArgumentException("A screen change uses its authored source-clock wait.");
        bool bound = command.TryGetProperty("args_from", out var operands);
        foreach (var property in args.EnumerateObject())
        {
            bool accepted = type switch
            {
                "screen.fade" => property.Name is "direction" or "ticks", "screen.background" => property.Name == "color", "screen.clip" => property.Name == "rectangle",
                "screen.color_effect" => property.Name is "color" or "opacity" or "ticks" or "blend" or "clock" or "gain" or "release_when_zero",
                "screen.prompt" => property.Name is "text" or "visible", "screen.overlay" => property.Name is "key" or "visible", _ => false
            };
            if (!accepted) throw new ArgumentException("Unbound " + type + " argument: " + property.Name);
        }
        if (bound) foreach (var property in operands.EnumerateObject())
            if (!(type == "screen.fade" && property.Name == "ticks" || type == "screen.color_effect" && property.Name is "ticks" or "opacity" or "red" or "green" or "blue" || type == "screen.background" && property.Name is "red" or "green" or "blue" || type == "screen.clip" && property.Name is "x" or "y" or "width" or "height")) throw new ArgumentException("Unbound " + type + " operand: " + property.Name);
        XenoPresentationAction apply;
        if (type=="screen.overlay")
        {
            string key=args.GetProperty("key").GetString()!;bool visible=args.GetProperty("visible").GetBoolean();
            apply=(XenoWorld _,in PresentationReceipt __)=>{if(visible)return scene.ShowScreenQuads(key);scene.HideScreenQuads(key);return Error.Ok;};
        }
        else if (type == "screen.clip")
        {
            // fe 9e: both draw environments clip every primitive of the frame to this source rectangle.
            var literal = args.GetProperty("rectangle"); if (literal.GetArrayLength() != 4) throw new ArgumentException("A screen clip needs x, y, width and height.");
            Func<XenoWorld, long> x = IntegerLiteral(literal[0]), y = IntegerLiteral(literal[1]), width = IntegerLiteral(literal[2]), height = IntegerLiteral(literal[3]);
            if (bound && operands.TryGetProperty("x", out var path)) x = IntegerPath(path);
            if (bound && operands.TryGetProperty("y", out path)) y = IntegerPath(path);
            if (bound && operands.TryGetProperty("width", out path)) width = IntegerPath(path);
            if (bound && operands.TryGetProperty("height", out path)) height = IntegerPath(path);
            var field = Field; var mask = _screenClip ??= new ScreenClipMask(scene);
            apply = (XenoWorld world, in PresentationReceipt _) =>
            {
                field.ClipX = unchecked((short)x(world)); field.ClipY = unchecked((short)y(world)); field.ClipWidth = unchecked((short)width(world)); field.ClipHeight = unchecked((short)height(world));
                mask.Show(field.ClipX, field.ClipY, field.ClipWidth, field.ClipHeight); return Error.Ok;
            };
        }
        else if (type == "screen.prompt")
        {
            string text = args.TryGetProperty("text", out var authored) ? authored.GetString()! : "";
            bool visible = !args.TryGetProperty("visible", out var flag) || flag.GetBoolean();
            apply = (XenoWorld _, in PresentationReceipt _) => { scene.SetScreenPrompt(text, visible); return Error.Ok; };
        }
        else if (type == "screen.fade")
        {
            bool fadeIn = args.GetProperty("direction").GetString() switch { "in" => true, "out" => false, _ => throw new ArgumentException("Invalid fade direction.") };
            Func<XenoWorld, long>? ticks = args.TryGetProperty("ticks", out var duration) ? IntegerLiteral(duration) : null;
            if (bound && operands.TryGetProperty("ticks", out var path)) ticks = IntegerPath(path);
            if (ticks == null) throw new ArgumentException("A screen fade needs a source duration.");
            apply = (XenoWorld world, in PresentationReceipt _) => { scene.FadeScreen(fadeIn, checked((int)ticks(world))); return Error.Ok; };
        }
        else
        {
            var literal = args.GetProperty("color"); if (literal.GetArrayLength() != 3) throw new ArgumentException("A screen color needs three channels.");
            var color = new Color(literal[0].GetSingle(), literal[1].GetSingle(), literal[2].GetSingle());
            if (!float.IsFinite(color.R) || !float.IsFinite(color.G) || !float.IsFinite(color.B)) throw new ArgumentException("A screen color must be finite.");
            Func<XenoWorld,double> red=_=>color.R,green=_=>color.G,blue=_=>color.B;
            if(bound && operands.TryGetProperty("red",out var redPath))red=NumberPath(redPath);
            if(bound && operands.TryGetProperty("green",out var greenPath))green=NumberPath(greenPath);
            if(bound && operands.TryGetProperty("blue",out var bluePath))blue=NumberPath(bluePath);
            if (type == "screen.background")
                apply = bound ? (XenoWorld world, in PresentationReceipt _) => scene.SetScreenBackground(new((float)red(world),(float)green(world),(float)blue(world)))
                    : (XenoWorld _, in PresentationReceipt _) => scene.SetScreenBackground(color);
            else
            {
                Func<XenoWorld, double> opacity = args.TryGetProperty("opacity", out var alpha) ? NumberLiteral(alpha) : static _ => 1;
                Func<XenoWorld, long>? ticks = args.TryGetProperty("ticks", out var duration) ? IntegerLiteral(duration) : null;
                if (bound && operands.TryGetProperty("opacity", out var path)) opacity = NumberPath(path);
                if (bound && operands.TryGetProperty("ticks", out path)) ticks = IntegerPath(path);
                if (ticks == null) throw new ArgumentException("A screen effect needs a source duration.");
                string blendName = args.TryGetProperty("blend", out var blendSource) ? blendSource.GetString()! : "mix";
                bool retain=blendName=="retain";
                var blend = blendName switch { "mix" => CanvasItemMaterial.BlendModeEnum.Mix, "add" or "retain" => CanvasItemMaterial.BlendModeEnum.Add, "subtract" => CanvasItemMaterial.BlendModeEnum.Sub, _ => throw new ArgumentException("Invalid screen blend mode.") };
                float gain=args.TryGetProperty("gain",out var gainValue)?gainValue.GetSingle():1;
                if(!float.IsFinite(gain) || gain<0)throw new ArgumentException("Invalid screen effect gain.");
                bool release=args.TryGetProperty("release_when_zero",out var releaseValue) && releaseValue.GetBoolean();
                bool actorClock = args.TryGetProperty("clock", out var clock) && clock.GetString() switch { "actors" => true, "presentation" => false, _ => throw new ArgumentException("Invalid screen effect clock.") };
                apply = (XenoWorld world, in PresentationReceipt _) =>
                {
                    var selected=retain && scene.HasColorEffect?scene.ColorEffectBlend:blend;
                    float selectedGain=retain && scene.HasColorEffect?scene.ColorEffectGain:gain;
                    float alpha=retain?(selected==CanvasItemMaterial.BlendModeEnum.Mix?.5f:1):(float)opacity(world);
                    return scene.SetScreenColorEffect(new((float)red(world),(float)green(world),(float)blue(world),alpha),checked((int)ticks(world)),selected,actorClock,selectedGain,release);
                };
            }
        }
        var prepared = new XenoPresentation(apply); return _ => prepared;
    }
}
