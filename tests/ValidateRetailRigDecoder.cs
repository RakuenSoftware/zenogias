using Godot;
using System;
using System.Buffers.Binary;
using System.IO;
using System.Text.Json;

namespace Xeno.Tests;

/// <summary>Optional owned-disc oracle: run the retail integer track decoder in the shared sandbox.</summary>
public partial class ValidateRetailRigDecoder : Node
{
    public override void _Ready()
    {
        try
        {
            string root = ""; foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--reference=")) root = arg[12..];
            using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(Path.Combine(root, "jobs.json")));
            byte[] code = System.IO.File.ReadAllBytes(Path.Combine(root, "overlay.bin")); int checks = 0, failures = 0;
            foreach (var job in doc.RootElement.EnumerateArray())
            {
                using var sandbox = ClassDB.Instantiate("NativePs1AudioSandbox").AsGodotObject();
                sandbox.Call("write_memory", 0x8006faf0L, code); sandbox.Call("add_return", 0x800a23e8L, 0);
                string name = job.GetProperty("name").GetString()!;
                sandbox.Call("write_memory", 0x80100000L, System.IO.File.ReadAllBytes(Path.Combine(root, name + "-bones.bin")));
                sandbox.Call("write_memory", 0x80110000L, System.IO.File.ReadAllBytes(Path.Combine(root, name + "-tracks.bin")));
                sandbox.Call("write_memory", 0x80140000L, System.IO.File.ReadAllBytes(Path.Combine(root, name + "-pose.bin")));
                int count = job.GetProperty("bones").GetInt32(), tick = 0;
                foreach (var sample in job.GetProperty("samples").EnumerateArray())
                {
                    sandbox.Call("call", 0x800a0838L, new int[] { unchecked((int)0x80120000), unchecked((int)0x80100000), 0, 1 }, 1_000_000L);
                    string error = sandbox.Call("get_last_error").AsString(); if (error != "") throw new InvalidOperationException(name + ": " + error);
                    byte[] state = sandbox.Call("read_memory", 0x80100000L, (count + 1) * 0x7c).AsByteArray(); int bone = 0;
                    foreach (var pose in sample.EnumerateArray())
                    {
                        for (int axis = 0; axis < 3; axis++)
                        {
                            int expected = pose[axis].GetInt32() & 65535; int actual = BinaryPrimitives.ReadUInt16LittleEndian(state.AsSpan((bone + 1) * 0x7c + 0x54 + axis * 2)); checks++;
                            if (actual != expected && failures++ < 12) GD.Print($"RETAIL_RIG_MISMATCH rig={name} tick={tick} bone={bone} axis={axis} expected={expected} actual={actual}");
                        }
                        bone++;
                    }
                    tick++;
                }
            }
            if (failures > 0) throw new InvalidOperationException($"Retail rotation samples differ: {failures}/{checks}");
            GD.Print($"XENO_RETAIL_RIG_DECODER_PASS rotations={checks}"); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
