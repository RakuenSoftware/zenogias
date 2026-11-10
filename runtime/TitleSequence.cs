using System;
using System.Globalization;
using System.Text.Json;
using Wol.Engine.Flow;

namespace Xeno;

public abstract record TitleCommand
{
    public sealed record Show : TitleCommand;
    public sealed record Fade(bool In, int Ticks) : TitleCommand;
    public sealed record Movie(string Asset, int FirstFrame, int FinalFrame, bool Skippable) : TitleCommand;
    public sealed record Menu(int TimeoutTicks, int TimeoutResult, FlowResultEffect<TitleSequence, MenuAnswer> Apply) : TitleCommand;
    public sealed record Handoff(int Mode) : TitleCommand;
    public sealed record MusicStop : TitleCommand;
}
public readonly record struct TitleInstruction(TitleCommand Command);
public readonly record struct MenuAnswer(int Value);

/// <summary>Title state and UI ownership. The shared WOL runtime executes the entire translated scenario.</summary>
public sealed class TitleSequence : IFlowPresentation<TitleInstruction>
{
    public ScriptVariables Variables { get; } = new();
    public FlowRuntime<TitleSequence, TitleInstruction> Events { get; }
    public int Hz { get; }
    public bool BootDone => _bootDone;
    public bool ExtraAmvNext => _extraAmvNext;
    public bool MenuVisible => _menu != null;
    public TitleCommand.Movie? Movie => _movie;
    public PresentationReceipt MovieReceipt => _movieReceipt;
    public int MovieFrame => _movieFrame;
    private bool _bootDone, _extraAmvNext;
    private int _buttons, _menuResult, _movieFrame;
    private readonly IFlowPresentation<TitleInstruction> _display;
    private readonly Action<TitleSequence, long> _writeButtons;
    private readonly Action<TitleSequence, bool> _writeBootDone;
    private TitleCommand.Menu? _menu;
    private TitleCommand.Movie? _movie;
    private PresentationReceipt _menuReceipt, _movieReceipt;
    private long _menuDeadline;
    private bool _menuDisabled;

    public TitleSequence(JsonElement source, IFlowPresentation<TitleInstruction> display, bool extraAmvNext = false)
    {
        _display = display ?? throw new ArgumentNullException(nameof(display));
        Hz = source.GetProperty("presentation_hz").GetInt32(); if (Hz != 30) throw new ArgumentException("The source title clock must be 30 Hz.");
        var initial = source.GetProperty("world");
        _bootDone = initial.GetProperty("boot_done").GetBoolean(); _extraAmvNext = extraAmvNext;
        _buttons = initial.GetProperty("input").GetProperty("buttons").GetInt32();
        _movieFrame = initial.GetProperty("presentation").GetProperty("movie_frame").GetInt32();
        foreach (var entry in initial.GetProperty("vars").EnumerateObject()) Variables.Write(int.Parse(entry.Name, CultureInfo.InvariantCulture), entry.Value.GetInt64());
        var bindings = new Authoring(source);
        var authored = source.GetProperty("catalog"); var programs = new FlowProgram<TitleSequence, TitleInstruction>[authored.GetArrayLength()];
        for (int slot = 0; slot < programs.Length; slot++) programs[slot] = FlowProgram<TitleSequence, TitleInstruction>.Compile(authored[slot], bindings, waitSignal: slot, observerSlot: slot);
        bindings.Seal(); _writeButtons = bindings.WriteButtons; _writeBootDone = bindings.WriteBootDone;
        bindings.ReleaseAuthoring();
        Events = new(this, programs, this, bindings.ClockObservers);
    }
    public void Start(bool returnToMenu = false)
    {
        if (returnToMenu) _writeBootDone(this, true); else Events.StartAction("boot");
        Events.Drain();
    }
    public void SetInput(int buttons)
    {
        if ((uint)buttons > ushort.MaxValue) throw new ArgumentOutOfRangeException(nameof(buttons));
        _writeButtons(this, buttons); Events.Drain();
    }
    public void AdvanceTick()
    {
        Events.AdvanceTick();
        if (_menu != null && Events.Tick >= _menuDeadline) MenuSelected(_menu.TimeoutResult);
    }
    public void MenuActivity() { if (_menu != null) _menuDeadline = checked(Events.Tick + _menu.TimeoutTicks); }
    public bool MenuSelected(int value)
    {
        if (_menu == null) return false;
        var receipt = _menuReceipt;
        if (!Events.Complete(receipt, new MenuAnswer(value), _menu.Apply)) return false;
        _menu = null; _display.Cancel(receipt); Events.Drain(); return true;
    }
    public bool MovieFinished(in PresentationReceipt receipt)
    {
        if (_movie == null || receipt != _movieReceipt || !Events.Complete(receipt)) return false;
        _movie = null; _display.Cancel(receipt); Events.Drain(); return true;
    }
    public void Stop()
    {
        Exception? failure = null;
        for (int slot = 0; slot < Events.ProgramCount; slot++)
            try { Events.Cancel(slot); } catch (Exception error) { failure ??= error; }
        _movie = null; _menu = null;
        if (failure != null) throw new InvalidOperationException("Title retirement completed with a display cancellation failure.", failure);
    }
    void IFlowPresentation<TitleInstruction>.Present(in PresentationReceipt receipt, in TitleInstruction instruction)
    {
        if (instruction.Command is TitleCommand.Menu menu)
        {
            if (_menu != null || _movie != null || !receipt.Awaited) throw new InvalidOperationException("The title already owns an interactive presentation.");
            _menu = menu; _menuReceipt = receipt; _menuDeadline = checked(Events.Tick + menu.TimeoutTicks);
        }
        else if (instruction.Command is TitleCommand.Movie movie)
        {
            if (_menu != null || _movie != null || !receipt.Awaited) throw new InvalidOperationException("The title already owns an interactive presentation.");
            _movie = movie; _movieReceipt = receipt;
        }
        _display.Present(receipt, instruction);
        if (receipt.Awaited && instruction.Command is not (TitleCommand.Menu or TitleCommand.Movie)) Events.Complete(receipt);
    }
    void IFlowPresentation<TitleInstruction>.Cancel(in PresentationReceipt receipt)
    {
        if (_menu != null && _menuReceipt == receipt) _menu = null;
        if (_movie != null && _movieReceipt == receipt) _movie = null;
        _display.Cancel(receipt);
    }

    private sealed class Authoring : FlowStateSchema<TitleSequence, TitleInstruction>, IFlowCompletionBindings<TitleSequence, TitleInstruction>
    {
        public readonly Action<TitleSequence, long> WriteButtons;
        public readonly Action<TitleSequence, bool> WriteBootDone;
        public Authoring(JsonElement source) : base(static (world, slot) => world.Events?.Changed(slot))
        {
            WriteBootDone = Boolean("boot_done", static world => world._bootDone, static (world, value) => world._bootDone = value);
            Boolean("extra_amv_next", static world => world._extraAmvNext, static (world, value) => world._extraAmvNext = value);
            WriteButtons = Integer("input/buttons", static world => world._buttons, static (world, value) => world._buttons = checked((int)value));
            Integer("presentation/movie_frame", static world => world._movieFrame, static (world, value) => world._movieFrame = checked((int)value));
            // The title field (490) runs fe 50/52 like any field: 800b21d0 is the field program's menu byte, which field entry clears.
            Boolean("menu_disabled", static world => world._menuDisabled, static (world, value) => world._menuDisabled = value);
            var signed = source.GetProperty("source").GetProperty("variable_signed");
            foreach (var entry in source.GetProperty("world").GetProperty("vars").EnumerateObject())
            {
                int address = int.Parse(entry.Name, CultureInfo.InvariantCulture); bool isSigned = signed.GetProperty(entry.Name).GetBoolean();
                Integer("vars/" + entry.Name, world => world.Variables.Read(address, isSigned), (world, value) => world.Variables.Write(address, value));
            }
        }
        public override Predicate<TitleSequence> BindCondition(JsonElement condition)
        {
            if (!condition.TryGetProperty("scope", out var scope)) return base.BindCondition(condition);
            foreach (var property in condition.EnumerateObject()) if (property.Name is not ("scope" or "path" or "value" or "op")) throw new ArgumentException("Unbound title result condition: " + property.Name);
            if (scope.GetString() != "facts" || Address(condition.GetProperty("path")) != "menu_result") throw new ArgumentException("Unbound title result member.");
            int value = condition.GetProperty("value").GetInt32();
            string operation = condition.TryGetProperty("op", out var op) ? op.GetString()! : "eq";
            return operation switch { "eq" => world => world._menuResult == value, "ne" => world => world._menuResult != value, _ => throw new ArgumentException("Unbound title result comparison.") };
        }
        public Func<TitleSequence, TitleInstruction> BindPresentation(JsonElement command) => BindPresentation(command, default);
        public Func<TitleSequence, TitleInstruction> BindPresentation(JsonElement command, JsonElement completionEffects)
        {
            foreach (var property in command.EnumerateObject()) if (property.Name is not ("type" or "args" or "await")) throw new ArgumentException("Unbound title command property: " + property.Name);
            string type = command.GetProperty("type").GetString()!; var args = command.GetProperty("args");
            bool awaited = command.TryGetProperty("await", out var awaitValue) && awaitValue.GetBoolean();
            if (type is "movie.play" or "menu.open" && !awaited) throw new ArgumentException("Interactive title commands require an owned receipt.");
            if (completionEffects.ValueKind != JsonValueKind.Undefined && type != "menu.open") throw new ArgumentException("Only the title menu produces a return value.");
            foreach (var property in args.EnumerateObject())
                if (!(type switch
                {
                    "title.show" or "music.stop" => false, "screen.fade" => property.Name is "direction" or "ticks", "game.handoff" => property.Name == "mode",
                    "movie.play" => property.Name is "asset" or "frames" or "first_frame" or "file_number" or "mode" or "skippable",
                    "menu.open" => property.Name is "timeout_ticks" or "timeout_facts", _ => false
                })) throw new ArgumentException("Unbound title command argument: " + property.Name);
            TitleCommand result;
            switch (type)
            {
                case "title.show": result = new TitleCommand.Show(); break;
                case "music.stop": result = new TitleCommand.MusicStop(); break;
                case "screen.fade":
                    string direction = args.GetProperty("direction").GetString()!; int ticks = args.GetProperty("ticks").GetInt32();
                    if (direction is not ("in" or "out") || ticks < 0) throw new ArgumentException("Invalid title fade.");
                    result = new TitleCommand.Fade(direction == "in", ticks); break;
                case "movie.play":
                    int first = args.TryGetProperty("first_frame", out var start) ? start.GetInt32() : 1, last = args.TryGetProperty("frames", out var frames) ? frames.GetInt32() : 0;
                    if (first < 1 || last != 0 && last < first) throw new ArgumentException("Invalid title movie range.");
                    if (args.TryGetProperty("file_number", out var resource) && resource.GetInt32() < 0) throw new ArgumentException("Invalid title movie resource.");
                    if (args.TryGetProperty("mode", out var mode) && mode.GetInt32() < 0) throw new ArgumentException("Invalid title movie mode.");
                    result = new TitleCommand.Movie(args.GetProperty("asset").GetString()!, first, last, !args.TryGetProperty("skippable", out var skip) || skip.GetBoolean()); break;
                case "game.handoff": result = new TitleCommand.Handoff(args.GetProperty("mode").GetInt32()); break;
                case "menu.open":
                    int timeout = args.GetProperty("timeout_ticks").GetInt32(); if (timeout < 1) throw new ArgumentException("Invalid title idle timeout.");
                    var timeoutFacts = args.GetProperty("timeout_facts"); foreach (var property in timeoutFacts.EnumerateObject()) if (property.Name != "menu_result") throw new ArgumentException("Unbound title timeout result.");
                    int idle = timeoutFacts.GetProperty("menu_result").GetInt32();
                    var scriptReturn = completionEffects.ValueKind == JsonValueKind.Undefined ? null : BindResultEffects<MenuAnswer>(completionEffects, static name => name == "menu_result" ? static answer => answer.Value : throw new ArgumentException("Unbound menu answer."));
                    FlowResultEffect<TitleSequence, MenuAnswer> apply = (TitleSequence world, in MenuAnswer answer) => { world._menuResult = answer.Value; scriptReturn?.Invoke(world, answer); };
                    result = new TitleCommand.Menu(timeout, idle, apply); break;
                default: throw new ArgumentException("Unbound title command: " + type);
            }
            var instruction = new TitleInstruction(result); return _ => instruction;
        }
    }
}
