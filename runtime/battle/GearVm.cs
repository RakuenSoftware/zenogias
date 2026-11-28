// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Battle;

/// <summary>An instruction or state the Gear interpreter does not have: interpreter, opcode, operands, address.</summary>
public sealed class GearProgramException(string message) : Exception(message);

/// <summary>The interpreter's frame (800aad54's stack): set per run, read and changed by the handlers.</summary>
public sealed class GearRunFrame
{
    /// <summary>sp+138: the flags this frame's track update returned (bit 0: a track of group +3c still runs; bit 2,
    /// 8, 100h, 400h: see 20/22); -1 on the run that starts a program (800aa934).</summary>
    public int Flags;
    /// <summary>sp+140: updates this frame; 01 counts by it and clears it once it passes.</summary>
    public int Step;
    /// <summary>sp+150: run on after this instruction (0 = yield, cursor stored).</summary>
    public bool Running;
    /// <summary>sp+158: the Gear's action ended (02/03); 800b9258 runs after the cursor is stored.</summary>
    public bool ActionEnded;
    /// <summary>s5: the current instruction's offset; s3: the cursor; the opcode (fp) and argument (s6) bytes.</summary>
    public int Start, Cursor, Opcode, Argument;
    /// <summary>Left through 800adee8: the cursor is not stored (16 17 74, 14 fd).</summary>
    public bool Left;
    public byte[] Program = [];
    /// <summary>sp+148: the controller the run started on; s4: the one the instructions act on and whose cursor (+10) the
    /// run stores (1f switches it).</summary>
    public GearController? Original, Controller;

    /// <summary>800adeb8: stay on this instruction (s3 = s5) and yield.</summary>
    public void Wait() { Cursor = Start; Running = false; }
    /// <summary>u16 operand at the cursor; the cursor advances.</summary>
    public int U16()
    {
        if (Cursor < 0 || Cursor + 2 > Program.Length) throw new GearProgramException($"Gear program operand at 0x{Cursor:x} is outside the {Program.Length}-byte program (instruction 0x{Start:x}).");
        int value = Program[Cursor] | Program[Cursor + 1] << 8; Cursor += 2; return value;
    }
    public int S16() => (short)U16();
}

/// <summary>
/// The one Gear action/animation interpreter, for every Gear program on both discs: battle Gears (party battle banks,
/// enemy-set Gears) and field rigs. Retail: battle overlay 800aad54 (inline switch 800ab0d4 over table 8007056c) and
/// the field mecha module's copy (801e39f0, table 801dc040). A u16 word: opcode low byte, argument high byte; operands
/// follow (<see cref="GearProgramOpcodes"/>). Instructions run until one yields; there is no per-frame budget.
/// One handler per opcode; an opcode without one stops with <see cref="GearProgramException"/>.
/// </summary>
public sealed partial class GearVm
{
    public delegate void Handler(GearController controller, GearRunFrame frame);
    private readonly Handler?[] _handlers = new Handler?[GearProgramOpcodes.Count];
    public IGearHost Host { get; }
    /// <summary>Instructions run (for reports).</summary>
    public long Executed { get; private set; }

    public GearVm(IGearHost host)
    {
        Host = host;
        RegisterFlow(); RegisterMotion(); RegisterTracks(); RegisterBattle(); RegisterCamera(); RegisterClones(); RegisterScreen(); RegisterAttach();
    }

    partial void RegisterFlow();
    partial void RegisterMotion();
    partial void RegisterTracks();
    partial void RegisterBattle();
    partial void RegisterCamera();
    partial void RegisterClones();
    partial void RegisterScreen();
    partial void RegisterAttach();

    private void Set(int opcode, Handler handler)
    {
        if (_handlers[opcode] != null) throw new InvalidOperationException($"Gear opcode {opcode:x2} has two handlers.");
        _handlers[opcode] = handler;
    }

    public bool Implemented(int opcode) => (uint)opcode < (uint)_handlers.Length && _handlers[opcode] != null;

    /// <summary>
    /// 800aa934: start animation <paramref name="animation"/> on the controller: below 50h from the rig's program table
    /// (+08), from 50h the loaded bundle's (+0c +4, entry n-4eh); the counters (+40 +42), resume cursors (+4c +50 +54)
    /// and +23 clear, +10a = 800c3e30 (the target), then the program runs at once with flags -1 and one update.
    /// While +2b is set the request queues instead (up to five: slot +2a+n, animation +2e+n). <paramref name="source"/> (a1)
    /// is the Gear whose program tables are used (the controller itself unless named).
    /// </summary>
    public void Start(GearController controller, int animation, int target = 0, GearController? source = null)
    {
        source ??= controller;
        if (controller.U8(0x2b) != 0)
        {
            // The queue keeps the requesting Gear's slot (the program source's +20) and the animation.
            int count = controller.U8(0x2b);
            if (count < 5) controller.Set8(0x2b, ++count);
            controller.Set8(0x2a + count, source.Slot); controller.Set8(0x2e + count, animation);
            return;
        }
        var program = source.Programs(animation) ?? throw new GearProgramException($"Gear {controller.Name}: animation {animation} of {(ReferenceEquals(source, controller) ? "its" : source.Name + "'s")} programs has no program.");
        controller.Program = program; controller.Cursor = 0; controller.Animation = animation;
        controller.Set16(0x42, 0); controller.Set16(0x40, 0);
        controller.TimerResume = controller.LandingResume = controller.ConditionResume = -1;
        controller.Set8(0x23, 0); controller.Set16(0x10a, target);
        Run(controller, -1, 1, 0);
    }

    /// <summary>
    /// 800aad54: one run of the controller's program. For each of the <paramref name="extra"/>+1 integrations the root
    /// turns by its angular velocity (+70..+74 += +76..+7a; record 0 rotation += velocity &gt;&gt; 3) and moves by its
    /// velocity (+7c..+80 += +82..+86) scaled by the root scale, through the root's local matrix (80049cec), times the
    /// motion scale +1c. Then a resume cursor may take over (+4c when 800aeef8 reaches +48; +54 when the root fell
    /// below the ground; +50 when the timer +44 reaches +46), and instructions run until one yields.
    /// </summary>
    public void Run(GearController controller, int flags, int step, int extra)
    {
        if (step == 0 || controller.Cursor < 0) return;
        var skeleton = controller.Skeleton;
        for (int pass = 0; pass < extra + 1; pass++) Integrate(controller, skeleton);
        var frame = new GearRunFrame { Flags = flags, Step = step, Running = true, Program = controller.Program, Cursor = controller.Cursor };
        bool resumed = false;
        if (controller.ConditionResume >= 0 && !(controller.S16(0x48) < Condition(controller)))
        {
            frame.Cursor = controller.ConditionResume; controller.ConditionResume = -1; resumed = true;
        }
        if (!resumed && controller.LandingResume >= 0)
        {
            // 800aafe0: the ground under the root (x +5c, z +64 as s16) from the hint +1e; below it, the root lands there.
            int height = Host.LandingGround(controller, (short)skeleton.S32(0, GearSkeleton.Translation), (short)skeleton.S32(0, GearSkeleton.Translation + 8));
            if ((short)height < skeleton.S32(0, GearSkeleton.Translation + 4))
            {
                skeleton.Set32(0, GearSkeleton.Translation + 4, (short)height);
                frame.Cursor = controller.LandingResume; controller.LandingResume = -1; resumed = true;
            }
        }
        if (!resumed && controller.TimerResume >= 0)
        {
            controller.Set16(0x44, controller.U16(0x44) + step);
            if (controller.U16(0x44) >= controller.U16(0x46)) { frame.Cursor = controller.TimerResume; controller.TimerResume = -1; }
        }
        if (controller.S16(0x58) != 0) Adjust(controller);
        frame.Original = frame.Controller = controller;
        while (frame.Running)
        {
            frame.Start = frame.Cursor;
            if (frame.Cursor < 0 || frame.Cursor + 2 > frame.Program.Length) throw new GearProgramException($"Gear {controller.Name} animation {controller.Animation}: the cursor 0x{frame.Cursor:x} left the {frame.Program.Length}-byte program.");
            frame.Opcode = frame.Program[frame.Cursor]; frame.Argument = frame.Program[frame.Cursor + 1]; frame.Cursor += 2;
            if (TraceGear) Console.WriteLine($"GTRACE {frame.Controller.Name} a{frame.Controller.Animation} {frame.Start:x4}: {Convert.ToHexString(frame.Program, frame.Start, Math.Min(8, frame.Program.Length - frame.Start))} f{frame.Flags:x} s{frame.Step}");
            Step(frame.Controller, frame);
            if (frame.Left) return;
        }
        // 800adecc: the cursor goes to the controller the run acts on (s4, which 1f may have switched).
        frame.Controller.Cursor = frame.Cursor;
        frame.Controller.Program = frame.Program;
        if (frame.ActionEnded) ActionEnded(frame.Controller);
    }

    /// <summary>One decoded instruction (opcode, argument, cursor past the opcode word): its handler, or 800adeb4 for
    /// 76h and above (the instruction stays and the run yields).</summary>
    public void Step(GearController controller, GearRunFrame frame)
    {
        if (frame.Opcode >= GearProgramOpcodes.Count) { frame.Wait(); return; }
        var handler = _handlers[frame.Opcode] ?? throw Unimplemented(controller, frame);
        Executed++;
        handler(controller, frame);
    }

    private static GearProgramException Unimplemented(GearController controller, GearRunFrame frame)
    {
        var info = GearProgramOpcodes.Info(frame.Opcode);
        int end = Math.Min(frame.Program.Length, frame.Start + Math.Max(2, info.Length));
        string operands = Convert.ToHexString(frame.Program, frame.Start + 2, Math.Max(0, end - frame.Start - 2)).ToLowerInvariant();
        return new GearProgramException($"Gear action interpreter: opcode {frame.Opcode:x2} (handler {info.Handler:x8}) not implemented; argument {frame.Argument:x2}, operands {(operands.Length == 0 ? "none" : operands)}; Gear {controller.Name} animation {controller.Animation} at program offset 0x{frame.Start:x}.");
    }

    /// <summary>800aadc4..800aaf88: one root integration.</summary>
    private static void Integrate(GearController c, GearSkeleton s)
    {
        for (int axis = 0; axis < 3; axis++)
        {
            c.Set16(0x70 + axis * 2, c.U16(0x70 + axis * 2) + c.U16(0x76 + axis * 2));
            c.Set16(0x7c + axis * 2, c.U16(0x7c + axis * 2) + c.U16(0x82 + axis * 2));
        }
        for (int axis = 0; axis < 3; axis++) s.Set16(0, GearSkeleton.Rotation + axis * 2, s.U16(0, GearSkeleton.Rotation + axis * 2) + (c.S16(0x70 + axis * 2) >> 3));
        int vx = (short)(c.S16(0x7c) * s.S16(0, GearSkeleton.Scale) >> 12), vy = (short)(c.S16(0x7e) * s.S16(0, GearSkeleton.Scale + 2) >> 12), vz = (short)(c.S16(0x80) * s.S16(0, GearSkeleton.Scale + 4) >> 12);
        var moved = Xeno.Battling.BattlingMath.ApplyShort(s.Matrix(0, 0x2c), vx, vy, vz, false);
        int scale = c.MotionScale;
        s.Set32(0, GearSkeleton.Translation, s.S32(0, GearSkeleton.Translation) + (scale * moved.X >> 12));
        s.Set32(0, GearSkeleton.Translation + 4, s.S32(0, GearSkeleton.Translation + 4) + (scale * moved.Y >> 12));
        s.Set32(0, GearSkeleton.Translation + 8, s.S32(0, GearSkeleton.Translation + 8) + (scale * moved.Z >> 12));
    }


    /// <summary>800aeef8: the value the +4c condition compares with +48.</summary>
    private int Condition(GearController controller) => ConditionValue?.Invoke(controller) ?? throw new GearProgramException($"Gear {controller.Name}: the +4c condition (800aeef8) is not modelled.");
    /// <summary>800aef68: the per-frame adjustment while +58 is nonzero.</summary>
    private void Adjust(GearController controller) => (FrameAdjust ?? throw new GearProgramException($"Gear {controller.Name}: +58 is {controller.S16(0x58)}; its per-frame routine 800aef68 is not modelled."))(controller);
    /// <summary>800b9258: the action-end notification after a run whose 02/03 ended the Gear's action.</summary>
    private void ActionEnded(GearController controller) => (ActionEnd ?? throw new GearProgramException($"Gear {controller.Name}: the action end (800b9258) has no receiver."))(controller);
    /// <summary>XENO_GEAR_TRACE=1: every instruction run is printed (controller, animation, offset, bytes, flags, step).</summary>
    public static bool TraceGear = Environment.GetEnvironmentVariable("XENO_GEAR_TRACE") == "1";
    public Func<GearController, int>? ConditionValue;
    public Action<GearController>? FrameAdjust, ActionEnd;
}
