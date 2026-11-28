// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Linq;
using Xeno.Disc;
using Xeno.Field;
namespace Xeno.Tests.Domain;
internal static class FieldRoundTalkContracts
{
    public static void Run(string image)
    {
        byte[] script = new byte[0x84 + 128 + 1]; BitConverter.GetBytes(2).CopyTo(script, 0x80);
        var host = new UnboundFieldHost { ControlledActor = 0, PressedButtons = 0x20, Atan2 = static (_, _) => 0 };
        var vm = new FieldInterpreter(new FieldScript(script), new FieldVariableBank(new ScriptVariables(), new ScriptVariables()), host);
        host.Actor(0).Radius = 16; host.Actor(0).Height = 96; host.Actor(0).Carrier = 255; host.Actor(0).Direction106 = 0;
        host.Actor(1).Radius = 80; host.Actor(1).Height = 96; host.Positions[1] = default;
        int checks = 0;
        void Check(int x, int y, int z, bool expected)
        {
            var point = host.Positions[0] = new(x << 16, y << 16, z << 16);
            foreach (var slot in vm.Entities[1].Slots) slot.Reset();
            bool arrival = RouteFieldTalk.RoundReached(host, 1, point); vm.TalkContact(0);
            bool native = vm.Entities[1].Slots.Any(s => s.Script == 2 && s.Priority == 3);
            if (arrival != expected || native != expected) throw new Exception($"RoundTalk {x},{y},{z}: arrival={arrival} native={native} expected={expected}");
            checks++;
        }
        Check(-127, 0, 0, true); Check(-128, 0, 0, false); Check(-90, 0, -90, true); Check(-91, 0, -91, false);
        Check(-127, 96, 0, true); Check(-127, 97, 0, false); Check(-127, -96, 0, true); Check(-127, -97, 0, false);
        if (RouteFieldTalk.RoundReached(host, 1, new(-127 << 16, 0, 0), 1) || !RouteFieldTalk.RoundReached(host, 1, new(-126 << 16, 0, 0), 1)) throw new Exception("Conservative strict127 boundary changed");
        host.Actor(1).ForwardX = -100; host.Actor(1).ForwardZ = 25;
        Check(-227, 0, 25, true); Check(-228, 0, 25, false);
        host.Actor(1).ForwardX = 0; host.Actor(1).ForwardZ = 0;
        WalkmeshLayer Floor(short y) => new() { Vertices = [0,y,0,0,y,100,100,y,100,100,y,0], Triangles = [new(0,1,2,-1,-1,1,0,0,0),new(0,2,3,0,-1,-1,0,0,0)] };
        host.Positions[1] = new(50 << 16, 0, 50 << 16);
        var valid = RouteFieldTalk.Candidates([Floor(0),Floor(0)], host, 1, true);
        if (valid.Count != 2 || valid.Values.Any(g => g.X != 50 || g.Z != 50)) throw new Exception("Round centre success path changed");
        host.Positions[1] = new(210 << 16, 0, 50 << 16);
        var fallback = RouteFieldTalk.Candidates([Floor(-104),Floor(0),Floor(0)], host, 1, true);
        if (fallback.Count == 0 || fallback.Keys.Any(n => n >> 16 != 1) || fallback.Values.Any(g => !RouteFieldTalk.RoundReached(host, 1, new(g.X << 16, 0, g.Z << 16), 2))) throw new Exception("Round fallback admitted wrong layer/height or lost native radius");
        host.Positions[1] = new(500 << 16, 0, 50 << 16);
        if (RouteFieldTalk.Candidates([Floor(0),Floor(0)], host, 1, true).Count != 0) throw new Exception("Distant round actor received an approach");
        // Original booth17 has a void centre and a very narrow native Talk annulus beside the counter.
        using var disc = XenoDisc.OpenImage(image); var mesh = new FieldWalkmesh(FieldArchive.Load(disc, 131).Walkmesh);
        host.Positions[1] = new(704 << 16, 0, -604 << 16);
        var booth = RouteFieldTalk.Candidates(mesh.Layers, host, 1, true);
        if (!booth.TryGetValue(29, out var goal) || booth.Keys.Any(n => n >> 16 != 0) || !RouteFieldTalk.RoundReached(host, 1, new(goal.X << 16, 0, goal.Z << 16), 2)) throw new Exception("Original booth annulus was lost or camera/closed height admitted");
        foreach (var (x,z) in new[] {(618,-692),(621,-694),(638,-712),(628,-702),(607,-683)})
            if (!RouteFieldTalk.RoundReached(host, 1, new(x << 16, 0, z << 16), 1)) throw new Exception("Native physically qualified booth stop is rejected");
        Console.WriteLine($"FIELD_ROUND_TALK checks={checks} original_talkcontact=matched booth_goal={goal.X},{goal.Z} old120_rejected=1 native128_admitted=1");
    }
}
