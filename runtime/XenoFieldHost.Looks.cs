using System.Collections.Generic;
using Godot;
using Wol.Engine.World;
using Xeno.Battle;
using Xeno.Field;

namespace Xeno;

/// <summary>
/// The colour, semi-transparency and drawing form of the field's sprite actors, as the actor draw pass hands them to the
/// sprite primitives each frame (80075b44 -> 800761f8..800762f8). Without the depth cue (800b218e clear) 80075b08 gives the
/// sprite the actor's first colour triple (+0xfc, 80021b98: task +0x28..+0x2a, +0x2b bit 0 cleared) before the ordinary
/// draw (8001e298). The dd forms (+0x134 bits 5..6) instead draw the part above the lift (+0xee) in the first triple
/// (bit 5: 80075b08(+0xfc), 8001e2f8 -> 8001ee88) and the part below it in the second (bit 6: 80075b08(+0xff),
/// 8001e368 -> 8001f1d4). The primitives' look (<see cref="SpritePrimitiveLook"/>: colour, raw texels, fe 5e's blend)
/// goes to the engine sprite as its style; the part drawn as its clip.
/// </summary>
public sealed partial class XenoFieldHost
{
    private readonly Dictionary<int, (SpritePrimitiveLook Look, int Form, short Lift, int Second)> _shownLooks = new();
    private readonly HashSet<int> _clipPrepared = new();

    /// <summary>80021b98: the colour bytes +0x28..+0x2a, the raw bit +0x2b bit 0 cleared.</summary>
    private static void Tint(BattleEffectTask task, byte[] colours, int first)
    {
        task.Set8(0x28, colours[first]); task.Set8(0x29, colours[first + 1]); task.Set8(0x2a, colours[first + 2]);
        task.Set8(0x2b, task.U8(0x2b) & 0xfe);
    }

    private void PresentLooks()
    {
        bool cued = Lighting.Fog != 0;   // 800b218e: 80075b08 leaves the colours (the depth cue draws them)
        foreach (var (actor, task) in _spriteTasks)
        {
            var words = Actor(actor); int form = words.SpriteDrawMode & 3;
            if (words.Animation is 0xffde or 0xffdf)
            {
                // 80076118..800761d4: the two-layer draw (the sprite twice, +3d efh with the first triple, f7h with the second).
                Report($"layers{actor}", $"layers actor={actor} animation={words.Animation:x4} reason=\"the two-layer draw of animations ffde / ffdf (80076118) is not presented\"");
                continue;
            }
            if (!cued)
            {
                if (form == 0 || (form & 1) != 0) Tint(task, words.Colours, 0);
                if ((form & 2) != 0) Tint(task, words.Colours, 3);
            }
            else
            {
                // 800760ac (800b2357 clear: field init 800708e8, only fe d8 sets it): DPCS of the cue colour at the sprite's depth.
                var (red, green, blue) = SpriteDepthCue(actor);
                Tint(task, [red, green, blue], 0);
            }
            var look = SpritePrimitiveLook.Of(task);
            int second = words.Colours[3] | words.Colours[4] << 8 | words.Colours[5] << 16;
            var key = (look, form, words.SpriteLift, second);
            if (_shownLooks.TryGetValue(actor, out var shown) && shown == key) continue;
            if (form == 3)
            {
                Report($"forms{actor}", $"forms actor={actor} lift={words.SpriteLift} reason=\"both dd parts (+0x134 bits 5 and 6: above the lift in the first colours, below it in the second) need two drawings of one sprite\"");
                continue;
            }
            string id = Id(actor);
            var style = new SpriteStyle();
            if (form == 2)
            {
                // The lower part: the engine draws a clip side 2 in the second tint; the look's colour is that triple.
                (look with { Red = 0x80, Green = 0x80, Blue = 0x80 }).Apply(style);
                style.SecondRed = look.Raw ? 1 : look.Red / 128.0; style.SecondGreen = look.Raw ? 1 : look.Green / 128.0; style.SecondBlue = look.Raw ? 1 : look.Blue / 128.0;
            }
            else look.Apply(style);
            var applied = Scene.ApplySpriteStyle(id, style);
            if (applied == Error.DoesNotExist) continue;   // no engine sprite drawing (a model object)
            if (applied != Error.Ok) throw new System.InvalidOperationException($"Field actor {actor}: the engine refused its sprite look {look} ({applied}).");
            if (form != 0 || _clipPrepared.Contains(actor))
            {
                if (_clipPrepared.Add(actor) && Scene.PrepareActorPresentation(id) != Error.Ok) throw new System.InvalidOperationException($"Field actor {actor} has no presentation for its drawing form.");
                var clipped = Scene.SetSpriteClip(id, form, words.SpriteLift);
                if (clipped != Error.Ok) throw new System.InvalidOperationException($"Field actor {actor}: the engine refused drawing form {form} at lift {words.SpriteLift} ({clipped}).");
            }
            _shownLooks[actor] = key;
        }
    }
}
