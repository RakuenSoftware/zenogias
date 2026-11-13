using System;
using System.Collections.Generic;
using System.Linq;

namespace Xeno.Tests;

public sealed partial class RouteBattlePlayer
{
    /// <summary>A workshop customer using the currently displayed Gear resources. The caller sends the returned action
    /// through Input and owns every scene tick. Only full affordable fuel/HP service is accepted; equipment and partial
    /// spending decisions stop for the route owner. An optional explicit pilot/engine plan buys only that upgrade before service.</summary>
    public sealed class GearShopPlayer
    {
        private readonly HashSet<int> _finished = [];
        private int _frames;
        private readonly int _enginePilot=-1,_targetEngine=-1;
        private bool _engineDone;
        public GearShopPlayer() { }
        public GearShopPlayer(int pilotId,int targetEngineId)
        {
            if((uint)pilotId>=11 || targetEngineId<=0 || targetEngineId>=150)throw new ArgumentOutOfRangeException(nameof(targetEngineId));
            _enginePilot=pilotId;_targetEngine=targetEngineId;
        }
        public string Decision { get; private set; } = "";
        public int PilotsChecked => _finished.Count;

        private string? UpgradeEngine(GearShopState state)
        {
            var pilot=state.Pilot!;var world=state.Campaign!;
            if(!state.Listed().Any(p=>p.Id==_enginePilot)) { Decision=$"Planned engine pilot {_enginePilot} is not listed by this merchant.";return null; }
            if(state.Sale!=null) { Decision="Planned engine upgrade encountered an unrelated sale.";return null; }
            if(pilot.Id!=_enginePilot)
            {
                if(state.List!=null || state.Question!=null){Decision="Planned engine upgrade encountered another pilot's pending transaction.";return null;}
                return "ui_page_down";
            }
            if(_targetEngine>=state.Equipment.Engines.Length || !state.Merchant.Stock.ToArray().Any(e=>e.Kind==GearPartKind.Engine && e.Item==_targetEngine) || !state.Admits(GearPartKind.Engine,_targetEngine,pilot.Gear.Id))
            {Decision=$"Planned engine {_targetEngine} is not offered for pilot {_enginePilot}.";return null;}
            var target=state.Equipment.Engines[_targetEngine];var current=state.Equipment.Engines[pilot.Gear.EngineId];
            if(target.Output<=current.Output){Decision=$"Planned engine {_targetEngine} does not improve pilot {_enginePilot}'s output.";return null;}
            // Native 801d2b74 requires the full price before the existing part's trade-in is credited.
            if(world.Gold<(uint)target.Price){Decision=$"Planned engine {_targetEngine} needs full price {target.Price}, gold={world.Gold}; no partial purchase.";return null;}
            if(state.List is { } list)
            {
                if(!list.Tune || list.Kind!=(int)GearPartKind.Engine){Decision="Planned engine upgrade encountered an unrelated equipment list.";return null;}
                int row=Array.IndexOf(list.Items,_targetEngine);if(row<0){Decision="Planned engine is absent from the displayed list.";return null;}
                int index=list.Scroll+list.Cursor;
                if(index!=row)return row>index?"ui_down":"ui_up";
                if(!state.RowBright(row) || list.Cost!=(uint)target.Price || list.TradeIn!=state.TradeIn(GearPartKind.Engine) || list.Left!=world.Gold-list.Cost+list.TradeIn)
                {Decision="Planned engine price or trade-in does not match the displayed transaction.";return null;}
                if(state.Question is { } question)
                {
                    if(question.Answer!=GearShopAnswer.Purchase || !question.Cursor){Decision="Planned engine upgrade encountered an unexpected question.";return null;}
                    return question.Yes?"ui_accept":"ui_left";
                }
                return "ui_accept";
            }
            if(state.Question!=null){Decision="Planned engine upgrade encountered an unrelated question.";return null;}
            if(!state.Options)return state.Selection==3?"ui_accept":"ui_up";
            if(state.Selection!=3)return "ui_cancel";
            return state.Option==2?"ui_accept":"ui_up";
        }

        public string? Step(GearShopState state, bool opening)
        {
            if (!state.IsOpen || opening || Decision != "" || _frames++ % 4 != 0) return null;
            var pilot = state.Pilot!; var gear = pilot.Gear;
            if(_enginePilot>=0 && !_engineDone)
            {
                if(state.Campaign!.Roster.TryGet(_enginePilot,out var planned) && planned.Gear.EngineId==_targetEngine && state.Question==null)_engineDone=true;
                else return UpgradeEngine(state);
            }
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
