using System;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

/// <summary>sprite-parity [--field=N|all]: every sprite drawing the field's startup binds, decoded with its palettes read from
/// VRAM after the 80076ac0 upload (FieldSpritePlacement) and with the bank's own palettes; reports frames that differ.</summary>
internal static class SpriteParity
{
    public static int Run(string image, string which)
    {
        using var disc = XenoDisc.OpenImage(image);
        var shared = new FieldSharedResources(disc);
        int fields = 0, drawings = 0, frames = 0, differ = 0, failed = 0;
        int first = which == "all" ? 0 : int.Parse(which), last = which == "all" ? 729 : first;
        for (int field = first; field <= last; field++)
        {
            FieldSceneData data;
            try { data = FieldSceneSource.Load(disc, field, shared); } catch (Exception) { continue; }
            var host = new UnboundFieldHost();
            var vm = FieldInterpreter.ForArchive(data.Archive, new FieldVariableBank(new ScriptVariables(0, 0x400), new ScriptVariables(0x400, 0x400)), host);
            foreach (var info in FieldOpcodes.All)
                if (!vm.IsImplemented(info.Code) && info.Flow is OpcodeFlow.Next)
                    vm.Register(info.Code, machine => machine.Advance(FieldOpcodes.Decode(machine.Code, machine.Entity.Pc).Length));
            try { vm.Start(); } catch (Exception) { failed++; }
            fields++;
            var members = data.Archive.SpriteBanks.Length == 0 ? [] : FieldArchive.Members(data.Archive.SpriteBanks);
            foreach (var (actor, setup) in host.Sprites)
            {
                if ((uint)actor >= (uint)data.Archive.ObjectsCount || !data.Archive.Object(actor).Sprite) continue;
                var placement = FieldSpritePlacement.For(data.Archive, setup);
                if ((uint)placement.Member >= (uint)members.Count) continue;
                var bank = new SpriteBank(members[placement.Member].ToArray());
                placement.UploadPalettes(bank, data.Vram);
                var own = bank.SheetPictures ? new SpriteSheet(data.Vram, placement.Origin) : null;
                drawings++;
                int bad = 0;
                for (int number = 1; number <= bank.FrameCount; number++)
                {
                    SpriteFrame a, b;
                    try { a = bank.Frame(number, own, placement.Variant); } catch (Exception) { continue; }
                    b = bank.Frame(number, placement.Sheet(data.Vram), placement.Variant);
                    frames++;
                    if (!a.Image.Pixels.AsSpan().SequenceEqual(b.Image.Pixels)) bad++;
                }
                if (bad > 0) { differ++; Console.WriteLine($"  field={field} actor={actor} member={placement.Member} slot={placement.Slot} clut=({placement.Clut.X},{placement.Clut.Y}) palettes={bank.PaletteCount} frames_differ={bad}/{bank.FrameCount}"); }
            }
        }
        Console.WriteLine($"SPRITE_PARITY fields={fields} startup_failures={failed} drawings={drawings} frames={frames} drawings_differ={differ}");
        return differ == 0 ? 0 : 1;
    }
}
