// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Xeno.Tests;

public sealed partial class RouteBattlePlayer
{
    /// <summary>The same ordinary button names for route steps and appended input commands.</summary>
    internal static string? PadAction(string token)
    {
        string? action = null;
        if (token != "none")
        {
            var buttons = new List<string>();
            foreach (string button in token.Split('+'))
            {
                string mapped = button switch
                {
                    "up" => "ui_up", "right" => "ui_right", "down" => "ui_down", "left" => "ui_left",
                    "accept" => "ui_accept", "cancel" => "ui_cancel", "jump" => "field_jump", "menu" => "battle_medium",
                    "camera_left" => "field_camera_left", "camera_right" => "field_camera_right",
                    // L2 / R2 (the Gear dismount pair on a Gear field), Start and Select, as project.godot names them.
                    "l2" => "field_l2", "r2" => "field_r2", "start" => "field_start", "select" => "field_select",
                    _ => throw new InvalidDataException("Unsupported journal pad action: " + button),
                };
                if (buttons.Contains(mapped)) throw new InvalidDataException("Repeated journal button: " + button);
                buttons.Add(mapped);
            }
            action = string.Join('+', buttons);
        }
        return action;
    }

    /// <summary>Append-only field/map pad journal: ID ACTION TICKS, one newline-terminated record per command.
    /// IDs increase; durations are 1..36000 applied 60 Hz driver steps. None holds no buttons. '+' combines buttons.
    /// Only input is returned; the existing caller owns Input events, the game clock and route progress.</summary>
    public sealed class InputJournal(string path, Action<string> log)
    {
        /// <summary>Read-only preflight for a complete upload. Uses the live journal's parser without
        /// applying input or advancing its clock; unfinished records are rejected before transport.</summary>
        public static void ValidateFile(string path)
        {
            string text = File.ReadAllText(path);
            if (text.Length > 0 && !text.EndsWith('\n'))
                throw new InvalidDataException("A complete input journal must end with a newline: " + path);
            new InputJournal(path, _ => { }).Accept(text);
        }

        private readonly Queue<(int Id, string? Action, int Ticks)> _pending = new();
        private string _prefix = "";
        private bool _seen;
        private int _lastId, _remaining, _activeId;
        private string? _action;

        public bool Step(out string? action)
        {
            Read();
            if (_remaining == 0)
            {
                if (_activeId != 0) { log($"complete id={_activeId}"); _activeId = 0; }
                if (_pending.Count == 0) { action = null; return false; }
                var command = _pending.Dequeue();
                _activeId = command.Id; _action = command.Action; _remaining = command.Ticks;
                log($"start id={_activeId} action={_action ?? "none"} ticks={_remaining}");
            }
            _remaining--; action = _action; return true;
        }

        private void Read()
        {
            if (!File.Exists(path))
            {
                if (_seen) throw new InvalidDataException("Input journal was removed after opening: " + path);
                return;
            }
            Accept(File.ReadAllText(path));
        }

        private void Accept(string text)
        {
            _seen = true;
            if (!text.StartsWith(_prefix, StringComparison.Ordinal)) throw new InvalidDataException("Input journal must only be appended; its accepted prefix changed: " + path);
            int end = text.LastIndexOf('\n') + 1;
            if (end <= _prefix.Length) return;
            // Validate the whole completed append before committing any commands from it.
            var appended = new List<(int Id, string? Action, int Ticks)>(); int last = _lastId;
            foreach (string raw in text[_prefix.Length..end].Split('\n'))
            {
                string line = raw.Trim(); if (line.Length == 0 || line.StartsWith('#')) continue;
                var words = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length != 3 || !int.TryParse(words[0], NumberStyles.None, CultureInfo.InvariantCulture, out int id) || id <= last ||
                    !int.TryParse(words[2], NumberStyles.None, CultureInfo.InvariantCulture, out int ticks) || ticks is < 1 or > 36000)
                    throw new InvalidDataException("Expected increasing ID, pad action and 1..36000 ticks: " + line);
                string? action = PadAction(words[1]);
                appended.Add((id, action, ticks)); last = id;
            }
            foreach (var command in appended) _pending.Enqueue(command);
            _prefix = text[..end]; _lastId = last;
        }
    }
}
