using System.Collections.Generic;
using System.Linq;

namespace Xeno.Tests;

public sealed partial class RouteBattlePlayer
{
    /// <summary>A workshop customer using the currently displayed Gear resources. The caller sends the returned action
    /// through Input and owns every scene tick. Only full affordable fuel/HP service is accepted; equipment and partial
    /// spending decisions stop for the route owner.</summary>
    public sealed class GearShopPlayer
    {
        private readonly HashSet<int> _finished = [];
        private int _frames;
        public string Decision { get; private set; } = "";
        public int PilotsChecked => _finished.Count;

        public string? Step(GearShopState state, bool opening)
        {
            if (!state.IsOpen || opening || Decision != "" || _frames++ % 4 != 0) return null;
            var pilot = state.Pilot!; var gear = pilot.Gear;
            if (state.Question is { } question)
            {
                switch (question.Answer)
                {
                    case GearShopAnswer.Refuel:
                        if (question.Total is not { } total || total > state.Campaign!.Gold)
                        {
                            Decision = $"Gear service pilot={pilot.Id} hp={gear.Hp}/{gear.MaxHp} fuel={gear.Fuel}/{gear.MaxFuel} cost={question.Total} gold={state.Campaign!.Gold}: full refuel is unaffordable; choose whether to spend partially.";
                            return null;
                        }
                        return question.Yes ? "ui_accept" : "ui_left";
                    case GearShopAnswer.Restore: return question.Yes ? "ui_accept" : "ui_left";
                    case GearShopAnswer.None: return "ui_accept";
                    default:
                        Decision = $"Gear service encountered a separate decision: {question.Answer}, message={question.Message:x2}.";
                        return null;
                }
            }
            if (state.List != null || state.Sale != null)
            {
                Decision = "Gear service encountered an equipment list or sale; purchases and equipment changes require a route decision.";
                return null;
            }
            if (state.Refuelling) return null;
            if (gear.Hp == gear.MaxHp && gear.Fuel == gear.MaxFuel) _finished.Add(pilot.Id);
            if (state.Listed().Any(p => !_finished.Contains(p.Id)))
            {
                // R1 changes the visible workshop pilot; it does not alter campaign party membership.
                if (_finished.Contains(pilot.Id)) return "ui_page_down";
                if (!state.Options) return state.Selection == 3 ? "ui_accept" : "ui_up";
                if (state.Selection != 3) return "ui_cancel";
                return state.Option == 3 ? "ui_accept" : "ui_up";
            }
            if (state.Options) return "ui_cancel";
            return state.Selection == 0 ? "ui_accept" : "ui_down";
        }
    }
}
