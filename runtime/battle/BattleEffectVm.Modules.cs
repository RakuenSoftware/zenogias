// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Security.Cryptography;

namespace Xeno.Battle;

/// <summary>
/// A battle module drawing: a kernel task a module routine created (8001d1d8 with the module's own tick and draw), a child
/// of the effect task that called it, released with its parent's children (8001ce74). It runs no effect program.
/// </summary>
public abstract class BattleModuleDrawing
{
    /// <summary>The module's tick (kernel +08), once per battle frame; true when the task ends itself (its +0c).</summary>
    public abstract bool Tick();
    /// <summary>What the module's draw (kernel +04) writes into task state before it draws (once per battle frame, in the
    /// frame's draw pass); nothing by default.</summary>
    public virtual void Draw() { }
}

/// <summary>
/// Module 2's wave (entry 801fc53c, tick 801fc000, draw 801fc020): the effect task's current sprite piece is drawn in
/// horizontal strips of four lines, each strip shifted along x by rsin(phase) * amplitude &gt;&gt; 12 (8003f8b0). From strip to
/// strip the phase grows by the step (+44, kept &lt;&lt; 8; the step itself grows by +48 / 256) and the amplitude (+3c, kept
/// &lt;&lt; 8) by +40 / 256; each frame the starting phase (+4c) grows by <see cref="Speed"/> (+50).
/// </summary>
public sealed class BattleWaveDrawing(BattleEffectTask sprite, int phase, int amplitude, int amplitudeStep, int phaseStep, int phaseStepGrowth, int speed) : BattleModuleDrawing
{
    public readonly BattleEffectTask Sprite = sprite;
    /// <summary>+4c, +3c, +40, +44, +48, +50 of the module task.</summary>
    public int Phase = phase;
    public readonly int Amplitude = amplitude, AmplitudeStep = amplitudeStep, PhaseStep = phaseStep, PhaseStepGrowth = phaseStepGrowth, Speed = speed;
    /// <summary>801fc000: +4c += +50.</summary>
    public override bool Tick() { Phase += Speed; return false; }
}

public sealed partial class BattleEffectVm
{
    /// <summary>800591b3: the module the last attached set names (80022224: bits 6..11 of its animation table's first
    /// halfword, when not 0, while 800591ad marks a battle); 800591b2: the module loaded at 801fc000.</summary>
    public int ModuleWanted, ModuleLoaded;
    /// <summary>8005a474: the set record a cast's ability set (800b7f28) and a prepared Gear bundle's drawing (800ab414)
    /// take; 8006be10: the common effect bank's record (bound by the battle loader, 801e6e48 of file 2615: origin (380h, 0),
    /// CLUT (0, 1d1h); the Gears' timeline effects draw through it).</summary>
    public readonly SpriteSetRecord FrameSetRecord = new(), CommonSetRecord = new();
    /// <summary>The battle module files (retail directory 0x0c, file module + 2; the engine's directory 14, file module).</summary>
    public Func<int, byte[]>? ModuleFile;
    private byte[]? _module;

    /// <summary>Frame set record 8005a474, the one the kernel binder 80022224 fills for these callers: a Gear bundle's drawing
    /// bank when 05 prepares it (800ab3e4..800ab414), the ability resource when it is cast (800b7f28), and a part of a
    /// resource 800c0fac registers that is neither "seds" nor "wds " (800c10b4). A Gear timeline effect whose +12 is set
    /// draws from it (800ae634).</summary>
    public Xeno.Disc.SpriteBank? BoundSet;

    /// <summary>80022224's module note for a set a task attaches (800222bc).</summary>
    public void NoteAttach(Xeno.Disc.SpriteBank? set)
    {
        if (set == null) return;
        int module = set.U16(set.AnimationTable) >> 6 & 0x3f;
        if (module != 0) ModuleWanted = module;
    }

    /// <summary>800beb04 (each battle frame 800bea48, and the cast 800b7f30): a module other than the loaded one is read to
    /// 801fc000 (directory 0x0c, file module + 2).</summary>
    public void LoadModule()
    {
        if (ModuleWanted == ModuleLoaded) return;
        ModuleLoaded = ModuleWanted;
        _module = ModuleLoaded == 0 ? null : (ModuleFile ?? throw new BattleEffectException($"Battle module {ModuleLoaded} is due (800beb04) and the interpreter has no module files."))(ModuleLoaded);
    }

    /// <summary>The module 2 file, matched whole (1508 bytes: the wave's entry, tick and draw 801fc000..801fc5e0).</summary>
    private const string WaveModule = "0d975d1f4e0aea2ebaf942bc66b00670d782ed12b3efec9b2c6b062f63504c05";

    /// <summary>A byte of the loaded module's file (its data, 801fc000 + offset).</summary>
    private int ModuleByte(int offset) => (_module ?? throw new BattleEffectException("A battle module's data is read while no module is loaded at 801fc000 (800591b2 = 0)."))[offset];

    private string ModuleIdentity()
    {
        var code = _module ?? throw new BattleEffectException("A battle module routine is called while no module is loaded at 801fc000 (800591b2 = 0).");
        return Convert.ToHexString(SHA256.HashData(code)).ToLowerInvariant();
    }

    private static void RegisterModules()
    {
        // sub 19 800b4960 -> 800b6b98: the six bytes at operand + s16 call 801fc53c of the loaded module with (task, b0 << 4,
        // b1, s8 b2 << 3, b3 << 3, s8 b4 << 3, b5).
        RegisterSub(static (vm, task, at, o) =>
        {
            int record = o.At + o.S16(0); var d = o.Data;
            if (vm.ModuleIdentity() != WaveModule) throw new BattleEffectException($"Battle effect f9 19 on {task.Name} calls 801fc53c of module {vm.ModuleLoaded}, whose code is not module 2's wave (the routine at that address is not ported).");
            var wave = new BattleWaveDrawing(task, d[record] << 4, d[record + 1], (sbyte)d[record + 2] << 3, d[record + 3] << 3, (sbyte)d[record + 4] << 3, d[record + 5]);
            vm.StartModuleDrawing(task, wave, "wave");
        }, 0x19);
    }

    /// <summary>8001d1d8 from a module entry: a kernel task (parent = the calling task's kernel object +6c) with the module's
    /// tick and draw and no end callback.</summary>
    private void StartModuleDrawing(BattleEffectTask parent, BattleModuleDrawing drawing, string name)
    {
        var child = new BattleEffectTask { Name = $"{parent.Name}/module {ModuleLoaded} {name}", Parent = parent, Ticker = BattleEffectTicker.ModuleDrawing, ModuleDrawing = drawing };
        parent.Children.Add(child); Add(child); CountModule(name);
        Host.Spawned(child);
    }
    /// <summary>Module drawings started (waves, stretches, trails, shatters, warps).</summary>
    public int ModuleDrawingsStarted { get; private set; }
    /// <summary>Module drawings started by kind (reports).</summary>
    public readonly System.Collections.Generic.SortedDictionary<string, int> ModuleKinds = new(StringComparer.Ordinal);
    private void CountModule(string name) { ModuleDrawingsStarted++; ModuleKinds.TryGetValue(name, out int count); ModuleKinds[name] = count + 1; }
}
