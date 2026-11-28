// SPDX-License-Identifier: AGPL-3.0-only
using Xeno.Battling;

namespace Xeno.Tests;

public sealed partial class RouteBattlePlayer
{
    /// <summary>The same normal-pad Battling player for standalone checks and the chronological route. Reads only the
    /// current screen/program state; returns held buttons. The caller owns the session clock and never writes an outcome.</summary>
    public sealed class BattlingPlayer(bool menuTutorial = false, int practiceFrames = 900, bool observeOnly = false)
    {
        private static readonly ushort[] Directions = [0x1000, 0x2000, 0x4000, 0x8000, 0x3000, 0x6000, 0xc000, 0x9000];
        private int _direction, _trial, _trialStart, _best = int.MaxValue;
        private bool _settled;
        public bool SawTutorialList { get; private set; }
        public bool SawMenu { get; private set; }
        public bool SawEvent { get; private set; }
        public bool SawReplay { get; private set; }
        public bool SawVictory { get; private set; }
        public bool SawResult { get; private set; }
        public bool TutorialFromMenu { get; private set; }
        public int EventFrames { get; private set; }
        public int ResultFrames { get; private set; }
        public int AttackStrings { get; private set; }

        private static ushort Tap(int frame, ushort button) => frame % 4 == 0 ? button : (ushort)0;

        public ushort Step(BattlingSession session)
        {
            var match = session.Match; var script = session.Script; var menu = session.Menu;
            int frame = session.Frames;
            SawReplay |= match.Program == 4; SawVictory |= match.Program == 8; SawResult |= match.Program == 6;
            if (observeOnly) return 0;
            if (match.Program == 7)
            {
                TutorialFromMenu |= session.Request.Launch == BattlingLaunch.Menu;
                if (script.LessonList)
                {
                    SawTutorialList = true;
                    // The native lesson list's last line returns to the field or the launching menu.
                    if (script.LessonCursor != 7) return Tap(frame, 0x4000);
                }
                return Tap(frame, 0x20);
            }
            if (session.MenuLoop || match.Program == 0)
            {
                SawMenu = true;
                if (menu.Current == BattlingMenu.Main)
                {
                    int goal = menuTutorial && !TutorialFromMenu ? 3 : 4; // TUTORIAL, then EXIT; route default EXIT.
                    if (menu.Menus[menu.Current].Cursor != goal) return Tap(frame, 0x4000);
                }
                else if (menu.Current == BattlingMenu.PracticeMenu && menu.Menus[menu.Current].Cursor != 3)
                    return Tap(frame, 0x4000); // EXIT PRACTICE MODE.
                // The launch's gear/select screens accept their currently highlighted legal entry.
                return Tap(frame, 0x20);
            }
            if (match.Program == 6) return ResultFrames++ > 40 ? Tap(frame, 0x20) : (ushort)0;
            if (match.State.EventRunning != 0)
            {
                SawEvent = true; EventFrames++;
                return Tap(frame, 0x20);
            }
            if (match.Program == 1)
            {
                if (match.State.GameKind == 4 && frame >= practiceFrames) return Tap(frame, 0x800);
                return Fight(match, frame);
            }
            // Preserve the bout player's existing two-frame confirm rhythm between rounds. Changing it changes the
            // native frame/random sequence, even though the same attack strategy is used once the next round starts.
            return session.Request.Rule == BattlingRule.Bout && session.Request.Launch == BattlingLaunch.Bout
                ? frame % 2 == 0 ? (ushort)0x20 : (ushort)0
                : Tap(frame, 0x20);
        }

        private ushort Fight(BattlingMatch match, int frame)
        {
            int distance = match.State.DistanceXZ;
            if (distance > 0x1c0)
            {
                // Learn the direction that closes the visible separation, and periodically try again as the opponent moves.
                if (!_settled && frame - _trialStart >= 20)
                {
                    if (distance < _best) { _best = distance; _direction = _trial; }
                    _trial++; _trialStart = frame;
                    if (_trial == Directions.Length) { _settled = true; _trial = _direction; }
                }
                ushort held = Directions[_settled ? _direction : _trial];
                if (_settled && frame % 240 == 0) { _settled = false; _trial = 0; _trialStart = frame; _best = int.MaxValue; }
                return held;
            }
            int phase = frame % 12;
            if (phase == 0) { AttackStrings++; return 0x10; }
            return phase == 4 ? (ushort)0x10 : phase == 8 ? (ushort)0x20 : (ushort)0;
        }
    }
}
