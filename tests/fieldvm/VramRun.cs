using System;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

/// <summary>vram --field=N --frames=K: the field's scripts on a host whose VRAM calls write the field's own loaded VRAM
/// (PsxVram); reports the words that changed and the pictures of the field's picture set that read them.</summary>
internal static class VramRun
{
    private sealed class Host : UnboundFieldHost
    {
        public readonly PsxVram Vram;
        public Host(PsxVram vram) : base(0xff, 0xff, 0xff) { Vram = vram; }
        public override void MoveImage(int x, int y, int width, int height, int dx, int dy) { base.MoveImage(x, y, width, height, dx, dy); Vram.Move((short)x, (short)y, (short)width, (short)height, dx, dy); }
        public override void ClearImage(int x, int y, int width, int height, int red, int green, int blue) { base.ClearImage(x, y, width, height, red, green, blue); Vram.Fill(x, y, width, height, red, green, blue); }
        public override ushort[] StoreImage(int x, int y, int width, int height) { base.StoreImage(x, y, width, height); return Vram.Read(x, y, width, height); }
        public override void LoadImage(int x, int y, int width, int height, ushort[] words) { base.LoadImage(x, y, width, height, words); Vram.Write(x, y, width, height, words); }
    }

    public static int Run(string image, int field, int frames)
    {
        using var disc = XenoDisc.OpenImage(image);
        var data = FieldSceneSource.Load(disc, field, new FieldSharedResources(disc));
        var before = (ushort[])data.Vram.Words.Clone();
        var host = new Host(data.Vram);
        var vm = FieldInterpreter.ForArchive(data.Archive, new FieldVariableBank(new ScriptVariables(0, 0x400), new ScriptVariables(0x400, 0x400)), host);
        foreach (var info in FieldOpcodes.All)
            if (!vm.IsImplemented(info.Code) && info.Flow is OpcodeFlow.Next)
                vm.Register(info.Code, machine => machine.Advance(FieldOpcodes.Decode(machine.Code, machine.Entity.Pc).Length));
        vm.Start();
        var startWords = (ushort[])data.Vram.Words.Clone();
        int changedLow = 0;
        for (int frame = 0; frame < frames; frame++)
        {
            var previous = (ushort[])data.Vram.Words.Clone();
            vm.Frame(); host.Pictures.Frame(host);
            for (int i = 0; i < previous.Length; i++) if ((previous[i] ^ data.Vram.Words[i]) != 0) { changedLow++; }
        }
        int changed = 0, left = 1024, top = 512, right = 0, bottom = 0, low15 = 0;
        for (int i = 0; i < startWords.Length; i++)
            if (startWords[i] != data.Vram.Words[i]) { changed++; if (((startWords[i] ^ data.Vram.Words[i]) & 0x7fff) != 0) low15++; int x = i % 1024, y = i / 1024; left = Math.Min(left, x); top = Math.Min(top, y); right = Math.Max(right, x + 1); bottom = Math.Max(bottom, y + 1); }
        int pictures = 0;
        foreach (string key in data.Textures.Order)
        {
            bool reads = false;
            foreach (var (x, y, w, h) in data.Textures.Reads(key)) reads |= x < right && left < x + w && y < bottom && top < y + h;
            if (!reads) continue;
            var a = data.Textures.Pictures[key]; var b = data.Textures.Render(key);
            if (!a.Pixels.AsSpan().SequenceEqual(b.Pixels)) { pictures++; Console.WriteLine($"  changed picture {key}"); }
        }
        Console.WriteLine($"VRAM_RUN field={field} frames={frames} calls={host.VramCalls.Count} changed_words={changed} (low 15 bits {low15}) box=({left},{top})-({right},{bottom}) word_changes_per_frame_total={changedLow} pictures_changed={pictures}");
        return 0;
    }
}
