using System;
using System.Linq;

namespace Xeno.Tests.FieldVm;

internal static class Program
{
    public static int Main(string[] args)
    {
        string disc1 = "/home/virant/dev/wol/xeno/disc1.bin", disc2 = "/home/virant/dev/wol/xeno/disc2.bin";
        string Option(string name, string fallback) => args.FirstOrDefault(a => a.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..] ?? fallback;
        disc1 = Option("--disc1", disc1); disc2 = Option("--disc2", disc2);
        string mode = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)) ?? "unit";
        switch (mode)
        {
            case "archives": return ArchiveChecks.Run(new[] { disc1, disc2 });
            case "dump": return Dump.Run(Option("--disc", "1") == "2" ? disc2 : disc1, int.Parse(Option("--field", "0")), Convert.ToInt32(Option("--pc", "0"), 16), int.Parse(Option("--count", "40")));
            case "scan": return OpcodeScanner.Run(new[] { disc1, disc2 }, Option("--report", "/home/virant/dev/wol/xeno-agents/OPCODES_FIELD.md"), static code => false);
            default: Console.Error.WriteLine($"Unknown mode {mode}."); return 2;
        }
    }
}
