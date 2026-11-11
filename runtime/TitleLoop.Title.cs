using Godot;
using System;
using Wol.Engine.Flow;

namespace Xeno;

public partial class TitleLoop : IFlowPresentation<TitleInstruction>
{
    public TitleSequence? Title { get; private set; }
    private int? _titleHandoffMode;
    private void RetireTitle()
    {
        var title = Title; if (title == null) return;
        _titleExtraAmvNext = title.ExtraAmvNext;
        try { title.Stop(); }
        finally { Title = null; _titleHandoffMode = null; }
    }
    private void ApplyTitleHandoff()
    {
        if (_titleHandoffMode is not { } mode) return;
        _titleHandoffMode = null;
        if (mode != 0) { FieldFailed("Unbound native title handoff mode: " + mode); return; }
        RetireTitle(); EmitSignal(SignalName.NewGameRequested); Campaign=null;
        ChangeField(4);
    }
    void IFlowPresentation<TitleInstruction>.Present(in PresentationReceipt receipt, in TitleInstruction instruction)
    {
        switch (instruction.Command)
        {
            case TitleCommand.Show:
                if (GetTree().CurrentScene is not TitleScreen) _ = _scenes.ChangeScene("res://scenes/title/title.tscn", 0);
                break;
            case TitleCommand.Fade fade:
                if (GetTree().CurrentScene is not TitleScreen screen) throw new InvalidOperationException("The native title image is not ready for its source fade.");
                screen.FadeScreen(fade.In ? "in" : "out", fade.Ticks); break;
            case TitleCommand.Movie:
                _ = _scenes.ChangeScene("res://scenes/movie/boot.tscn", 0); break;
            case TitleCommand.Menu:
                if (GetTree().CurrentScene is not TitleScreen title) throw new InvalidOperationException("The native title menu is not ready.");
                title.SetMenuVisible(true); break;
            case TitleCommand.MusicStop: if (DiscFields) DiscSound().ReleaseMusic(); else Audio.StopMusic(); break;
            case TitleCommand.Handoff handoff:
                if (_titleHandoffMode != null) throw new InvalidOperationException("The title requested two application handoffs.");
                _titleHandoffMode = handoff.Mode; break;
            default: throw new InvalidOperationException("Unbound native title presentation.");
        }
    }
    void IFlowPresentation<TitleInstruction>.Cancel(in PresentationReceipt receipt)
    {
        if (GetTree().CurrentScene is TitleScreen title) title.SetMenuVisible(false);
        else if (GetTree().CurrentScene is MovieView movie) { movie.Leaving = true; if (IsInstanceValid(movie.Player)) movie.Player.Stop(); }
    }
    public async void TitleMovieFinished(PresentationReceipt receipt)
    {
        var owner = Title;
        if (owner?.Movie == null || owner.MovieReceipt != receipt) return;
        Paused = true;
        try
        {
            while (_scenes.IsTransitioning) await ToSignal(_scenes, Wol.Engine.SceneManager.SignalName.TransitionFinished);
            if (Title != owner) return;
            await _scenes.ChangeScene("res://scenes/title/title.tscn", 0);
            if (Title != owner) return;
            owner.MovieFinished(receipt); ApplyTitleHandoff();
            if (Title == owner) Paused = false;
        }
        catch (Exception error) { if (Title == owner) FieldFailed("Title movie completion failed: " + error.Message); }
    }
}
