// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using J = Xeno.Tests.RouteBattlePlayer.InputJournal;

namespace Xeno.Tests.Domain;

/// <summary>Append-only journal protocol contracts, independent of Godot and the route planner. Every fixture lives in
/// one unique temporary directory; no campaign, copied disc, user input or save file is involved.</summary>
internal static class InputJournalContracts
{
    public static void Run()
    {
        string root = Path.Combine(Path.GetTempPath(), "xeno-input-journal-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            int checks = 0, cases = 0;
            void Check(bool value, string message) { checks++; if (!value) throw new Exception(message); }
            (string, J, List<string>) New(string content = "", bool create = true)
            {
                string file = Path.Combine(root, $"journal-{++cases}.txt"); if (File.Exists(file)) File.Delete(file);
                if (create) File.WriteAllText(file, content);
                var messages = new List<string>(); return (file, new J(file, messages.Add), messages);
            }
            void Bad(J journal, string message)
            {
                try { journal.Step(out _); throw new Exception("Accepted " + message); }
                catch (InvalidDataException) { checks++; }
            }
            void Frame(J journal, bool owns, string? action, string message)
            {
                bool actual = journal.Step(out var got); Check(actual == owns && got == action, $"{message}: owns={actual}, action={got}");
            }
            {
                var (file, j, log) = New(create: false); Frame(j, false, null, "absent initial file");
                File.WriteAllText(file, "1 up 2\n2 none 2\n3 right+accept 1\n");
                Frame(j, true, "ui_up", "first duration frame"); Frame(j, true, "ui_up", "second duration frame");
                Frame(j, true, null, "none first owns"); Frame(j, true, null, "none second owns");
                Frame(j, true, "ui_right+ui_accept", "combination one frame"); Frame(j, false, null, "exhausted");
                Frame(j, false, null, "no replay");
                Check(log.Count(s => s.StartsWith("start")) == 3 && log.Count(s => s.StartsWith("complete")) == 3, "exact start/completion counts");
                File.AppendAllText(file, "7 left 1\n"); Frame(j, true, "ui_left", "append later increasing ID"); Frame(j, false, null, "append exhausted");
            }
            {
                var (file, j, _) = New("1 up 3\n2 ac"); Frame(j, true, "ui_up", "partial tail ignored");
                File.WriteAllText(file, "1 up 3\n2 down 1"); // incomplete tail may be replaced before acceptance.
                Frame(j, true, "ui_up", "unfinished replacement ignored");
                File.AppendAllText(file, "\n"); Frame(j, true, "ui_up", "append preserves active duration");
                Frame(j, true, "ui_down", "completed replacement queued"); Frame(j, false, null, "tail complete exhausted");
            }
            {
                var (file, j, _) = New("1 up 2\n"); Frame(j, true, "ui_up", "pause first");
                // Simulate arbitrary menu/battle time with no Step calls: duration must remain unchanged.
                File.AppendAllText(file, "2 down 1\n"); Frame(j, true, "ui_up", "pause does not consume");
                Frame(j, true, "ui_down", "queue continues after pause"); Frame(j, false, null, "pause final");
            }
            {
                var (file, j, _) = New("1 up 1\n"); Frame(j, true, "ui_up", "accepted prefix");
                File.WriteAllText(file, "1 up 1\n2 left 1\n3 INVALID 2\n"); Bad(j, "non-atomic invalid batch");
                File.WriteAllText(file, "1 up 1\n2 down 1\n"); Frame(j, true, "ui_down", "invalid batch enqueued no valid fragment"); Frame(j, false, null, "atomic recovery exhausted");
            }
            foreach (string line in new[] { "0 up 1", "-1 up 1", "1 up 0", "1 up -1", "1 up 36001", "1 up 2147483648", "2147483648 up 1", "1 unknown 1", "1 up+up 1", "1 up+ 1", "1 +up 1", "1 none+up 1", "1 none 1 extra", "1 up", "1 up +1" })
            {
                var (_, j, _) = New(line + "\n"); Bad(j, line);
            }
            {
                var (file, j, _) = New("1 up 1\n1 down 1\n"); Bad(j, "same batch duplicate ID");
                File.WriteAllText(file, "1 down 1\n"); Frame(j, true, "ui_down", "duplicate batch was atomic");
                File.AppendAllText(file, "1 left 1\n"); Bad(j, "cross batch duplicate ID");
            }
            foreach (string change in new[] { "", "1 down 1\n", "1 up 1", "# rewritten\n1 up 1\n" })
            {
                var (file, j, _) = New("1 up 1\n"); Frame(j, true, "ui_up", "rewrite base"); File.WriteAllText(file, change); Bad(j, "accepted prefix change/truncation");
            }
            {
                var (file, j, _) = New("1 up 1\n"); Frame(j, true, "ui_up", "removal base"); File.Delete(file); Bad(j, "removed journal");
            }
            {
                var (file, j, _) = New("1 up 1\n"); Frame(j, true, "ui_up", "atomic replacement base");
                string next = file + ".new"; File.WriteAllText(next, "1 up 1\n2 left 1\n"); File.Move(next, file, true);
                Frame(j, true, "ui_left", "byte-identical prefix atomic inode replacement allowed"); Frame(j, false, null, "replacement did not replay prefix");
            }
            {
                var (_, j, _) = New("# comment\r\n\r\n  1\tjump+menu+camera_left+camera_right+cancel 1\r\n");
                Frame(j, true, "field_jump+battle_medium+field_camera_left+field_camera_right+ui_cancel", "remaining aliases CRLF whitespace"); Frame(j, false, null, "comments ignored");
            }
            {
                var (_, j, _) = New("1 none 36000\n");
                for (int i = 0; i < 36000; i++) Frame(j, true, null, "maximum legal duration");
                Frame(j, false, null, "max exact completion");
            }
            {
                var (file, j, _) = New("1 up+jump 68\n2 none 120\n");
                byte[] before = File.ReadAllBytes(file);
                J.ValidateFile(file);
                Check(before.AsSpan().SequenceEqual(File.ReadAllBytes(file)), "preflight leaves journal bytes unchanged");
                Frame(j, true, "ui_up+field_jump", "preflight does not apply or consume input");
                foreach (string invalid in new[] { "1 up 2\n2 up+field_jump 68\n", "1 up+jump 68" })
                {
                    File.WriteAllText(file, invalid);
                    try { J.ValidateFile(file); throw new Exception("Preflight accepted invalid upload"); }
                    catch (InvalidDataException) { checks++; }
                    Check(File.ReadAllText(file) == invalid, "failed preflight leaves upload unchanged");
                }
            }
            Console.WriteLine($"XENO_INPUT_JOURNAL_CONTRACTS cases={cases} checks={checks} failed=0");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
