// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno;

/// <summary>The steps of File / Save (801cbd90) after the option: the block choice (801ca750 mode 2), the question on the
/// chosen block (801cacf8: Yes / No), the write (message 32h over the progress bar 801cff64) and "Finished" (5ch).</summary>
public enum FileSaveStage : byte { Blocks, Question, Writing, Finished, Done }
public enum FileSaveResult : byte { None, Moved, Write, Cancelled, Closed }

/// <summary>
/// File / Save's block choice and its questions over the cards the scan found (one implementation of 801cbd90's sequence; the
/// state its drawing reads). Positions 0..29 are the two cards' first fifteen blocks (801e981c: block = position, +1 from the
/// second card); a card's files take its blocks in directory order (work[32ch]+4faeh: the file of each block, ffh free, file
/// numbers card*16 + index as 801cf5e4 numbers them).
/// <list type="bullet">
/// <item>801c9d34(2): the cursor starts on the first position of a present card; with no card the save ends (message ach).</item>
/// <item>801ca750 mode 2: Right (801c9ef4 -> 801ca154) +3, Left (801ca1d4 -> 801ca408) -3, Down (801ca480 -> 801ca59c) +1,
/// Up (801ca5f0 -> 801ca6fc) -1, each only onto 0..29 of a present card; Confirm and Cancel end the choice.</item>
/// <item>801cc000..801cc184: a free block asks 5fh ("This block is free. Save?"), a block of this game's file 38h, any other
/// file is refused (c4h) and the choice goes on; No (801cc16c) goes back to the choice.</item>
/// <item>801caa38(1), the question: No first (cursor 3, 801cad3c), Left Yes (cursor 2, 801cac2c), Right No (801cac54),
/// Confirm answers, Cancel is No (801cac18).</item>
/// <item>Yes: [33ch]+2fh (the small cursors) and +bh cleared (801cc1a4), message 32h and the progress bar (801caea4: 52h = 1)
/// while the card is written; then the bar full (801cb098: 52h = 2), "Finished" (801cbfd0: 801cacf8(5ch, ffh, 0), the
/// timed message of 801caa38(0): any press or b4h frames close it).</item>
/// </list>
/// </summary>
public sealed class FileSaveChoice
{
    public const int Positions = 30, CardPositions = 15, BlocksPerCard = 16, Free = 0xff;
    public const int FreeQuestion = 0x5f, OverwriteQuestion = 0x38, SavingMessage = 0x32, FinishedMessage = 0x5c;
    /// <summary>801caa38(0)'s count of idle frames before a timed message closes (s2 = b4h).</summary>
    public const int FinishedFrames = 0xb4;
    private readonly bool[] _cards;
    private readonly int[] _files;
    public FileSaveStage Stage { get; private set; }
    /// <summary>work[32ch]+4f7ch: the chosen position.</summary>
    public int Position { get; private set; }
    /// <summary>The question's answer (801caa38's s0): Yes with cursor 2, No with cursor 3.</summary>
    public bool Yes { get; private set; }
    private int _idle;
    /// <summary>
    /// The frames 801d2f4c shows before its caller's loop reads the pad: the window's opening (801d3b00 on slot 2, bch x 40h:
    /// six calls, the frames 801d2fd8 shows) and its text's two frames (801d3274, 801d327c). Presses are lost meanwhile.
    /// </summary>
    public const int MessageOpening = 8;
    private int _message = -1;
    /// <summary>Frames shown since the current message's 801d2f4c call, before the one being drawn (0 on its first).</summary>
    public int MessageShown { get; private set; }
    /// <summary>The current message's window is open and its loop reads the pad.</summary>
    public bool MessageOpen => Message < 0 || MessageShown >= MessageOpening;

    /// <summary>One frame shown (call once per drawn frame, after drawing it): the message's window steps; while writing the
    /// write's frames step and end in "Finished" (<see cref="WritingFrames"/>).</summary>
    public void Frame()
    {
        Track(); MessageShown++;
        if (Stage == FileSaveStage.Writing && ++WritingShown >= WritingFrames) { Stage = FileSaveStage.Finished; _idle = 0; }
        Track();
    }

    /// <summary>
    /// The write's frames as retail shows them over the port's write (the oracle's file-finished, frames 215..256 after the Yes
    /// read in 214): a frame with the question gone (801cc1a4), 801d2f4c(32h)'s window opening (six calls) and its text,
    /// a frame more, then the bar filling (801d018c: work[44ch]+7b0h += +7b4h (8) each frame while [33ch]+52h = 1, back to 0
    /// past 100h: the bar runs while the card is written, not to its progress) for 32 frames (to f8h); the message's window is
    /// closed on that last frame (801d32b4), and "Finished" (801cb098: the bar full and green, 801cbfd0: message 5ch) follows.
    /// The count of the bar's frames is the write's time in the oracle (its card answers at once, as the port's save code
    /// does); a real card takes longer.
    /// </summary>
    public const int WritingFrames = 42, WritingProgressFrom = 10, WritingFillStep = 8;
    /// <summary>Frames shown since the Yes that writes (0 the first), while <see cref="FileSaveStage.Writing"/>.</summary>
    public int WritingShown { get; private set; }
    /// <summary>The bar's fill on the frame drawn (-1: not shown yet).</summary>
    public int WritingFill => Stage == FileSaveStage.Writing ? (WritingShown >= WritingProgressFrom ? (WritingShown - WritingProgressFrom) * WritingFillStep : -1) : 0x100;

    /// <summary>A new message restarts the window's opening.</summary>
    private void Track() { if (Message != _message) { _message = Message; MessageShown = 0; } }

    /// <param name="cards">Per port whether a formatted card is in it (work[32ch]+4fe4h).</param>
    /// <param name="files">Per card its files' count (they take its first blocks).</param>
    public FileSaveChoice(ReadOnlySpan<bool> cards, ReadOnlySpan<int> files)
    {
        if (cards.Length != 2 || files.Length != 2) throw new ArgumentException("File / Save chooses over the two card ports.");
        _cards = cards.ToArray(); _files = files.ToArray();
        for (int card = 0; card < 2; card++) if ((uint)_files[card] > CardPositions || (!_cards[card] && _files[card] != 0)) throw new ArgumentException($"Card {card + 1} cannot hold {_files[card]} files.");
    }

    /// <summary>801c9d34(2): false when no card is present.</summary>
    public bool Open()
    {
        for (int position = 0; position < Positions; position++)
            if (_cards[position / CardPositions]) { Position = position; Stage = FileSaveStage.Blocks; Yes = false; return true; }
        return false;
    }

    /// <summary>801e981c: the block of a position.</summary>
    public static int Block(int position) => position < CardPositions ? position : position + 1;
    /// <summary>work[32ch]+4faeh + block: the block's file (card*16 + index) or ffh.</summary>
    public int FileAt(int block)
    {
        int card = block / BlocksPerCard, index = block % BlocksPerCard;
        return card < 2 && _cards[card] && index < _files[card] ? card * BlocksPerCard + index : Free;
    }
    public bool CardPresent(int card) => _cards[card];
    /// <summary>The chosen block's file, ffh when it is free.</summary>
    public int ChosenFile => FileAt(Block(Position));
    /// <summary>The window's message (801d2f4c) shown at this step, -1 none.</summary>
    public int Message => Stage switch
    {
        FileSaveStage.Question => ChosenFile == Free ? FreeQuestion : OverwriteQuestion,
        FileSaveStage.Writing => WritingShown is >= 1 and < WritingFrames - 1 ? SavingMessage : -1,
        FileSaveStage.Finished => FinishedMessage,
        _ => -1,
    };

    /// <summary>One pad code (0 right, 1 down, 2 left, 3 up, 4 confirm, 5 cancel; others nothing).</summary>
    public FileSaveResult Press(int code)
    {
        Track();
        if (!MessageOpen) return FileSaveResult.None;
        var result = Step(code);
        Track();
        return result;
    }

    private FileSaveResult Step(int code)
    {
        switch (Stage)
        {
            case FileSaveStage.Blocks:
                int to = code switch { 0 => Position + 3, 1 => Position + 1, 2 => Position - 3, 3 => Position - 1, _ => -1 };
                if (code is >= 0 and <= 3)
                {
                    // Integer division truncates toward zero (801ca408: mult by 88888889h, sra 3): -1..-14 read card 1.
                    if (to < Positions && to >= 0 && _cards[to / CardPositions]) Position = to;
                    return FileSaveResult.Moved;
                }
                if (code == 5) { Stage = FileSaveStage.Done; return FileSaveResult.Cancelled; }
                if (code != 4) return FileSaveResult.None;
                // 801cc044: only this game's files are offered for overwriting; the port's card holds no other.
                Stage = FileSaveStage.Question; Yes = false; return FileSaveResult.Moved;
            case FileSaveStage.Question:
                if (code == 2) { Yes = true; return FileSaveResult.Moved; }
                if (code == 0) { Yes = false; return FileSaveResult.Moved; }
                if (code == 5) Yes = false;
                if (code is not (4 or 5)) return FileSaveResult.None;
                if (!Yes) { Stage = FileSaveStage.Blocks; return FileSaveResult.Moved; }
                Stage = FileSaveStage.Writing; WritingShown = 0; return FileSaveResult.Write;
            case FileSaveStage.Finished:
                if (code == 8) { if (++_idle < FinishedFrames) return FileSaveResult.None; }
                Stage = FileSaveStage.Done; return FileSaveResult.Closed;
            default: return FileSaveResult.None;
        }
    }

    /// <summary>The write's frames shown at once (no frames to show): the bar is full and "Finished" shows (801cb098, 801cbfd0).</summary>
    public void Written()
    {
        if (Stage != FileSaveStage.Writing) throw new InvalidOperationException("Nothing is being written.");
        Stage = FileSaveStage.Finished; _idle = 0; Track();
    }
}
