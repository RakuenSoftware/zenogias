using System;
using System.Collections.Generic;
using System.Linq;

namespace Xeno.Tests;

public sealed partial class RouteBattlePlayer
{
    /// <summary>A workshop customer using the currently displayed Gear resources. The caller sends the returned action
    /// through Input and owns every scene tick. Only full affordable fuel/HP service is accepted; equipment and partial
    /// spending decisions stop for the route owner. Optional explicit pilot/engine and pilot/armor and pilot/frame plans buy those upgrades before service.</summary>
    public sealed class GearShopPlayer
    {
        private readonly HashSet<int> _finished = [];
        private int _frames;
        private readonly int _enginePilot,_targetEngine,_armorPilot,_targetArmor,_framePilot,_targetFrame;
        private bool _engineDone,_armorDone,_frameDone;
        public GearShopPlayer(int pilotId=-1,int targetEngineId=0,int armorPilot=-1,int targetArmor=0,int framePilot=-1,int targetFrame=0)
        {
            if(pilotId < -1 || pilotId>=11 || pilotId>=0 && (targetEngineId<=0 || targetEngineId>=150))throw new ArgumentOutOfRangeException(nameof(targetEngineId));
            if(armorPilot < -1 || armorPilot>=11 || armorPilot>=0 && (targetArmor<=0 || targetArmor>=150))throw new ArgumentOutOfRangeException(nameof(targetArmor));
            if(framePilot < -1 || framePilot>=11 || framePilot>=0 && (targetFrame<=0 || targetFrame>=180))throw new ArgumentOutOfRangeException(nameof(targetFrame));
            _framePilot=framePilot;_targetFrame=targetFrame;
            _enginePilot=pilotId;_targetEngine=targetEngineId;_armorPilot=armorPilot;_targetArmor=targetArmor;
        }
        public string Decision { get; private set; } = "";
        public int PilotsChecked => _finished.Count;

        private string? Upgrade(GearShopState state,GearPartKind kind,int plannedPilot,int targetItem)
        {
            var pilot=state.Pilot!;var world=state.Campaign!;
            string part=kind==GearPartKind.Engine?"engine":kind==GearPartKind.Frame?"frame":"armor";
            if(!state.Listed().Any(p=>p.Id==plannedPilot)) { Decision=$"Planned {part} pilot {plannedPilot} is not listed by this merchant.";return null; }
            if(state.Sale!=null) { Decision=$"Planned {part} upgrade encountered an unrelated sale.";return null; }
            if(pilot.Id!=plannedPilot)
            {
                if(state.List!=null || state.Question!=null){Decision=$"Planned {part} upgrade encountered another pilot's pending transaction.";return null;}
                return "ui_page_down";
            }
            if(targetItem>=(kind==GearPartKind.Engine?state.Equipment.Engines.Length:kind==GearPartKind.Frame?state.Equipment.Frames.Length:state.Equipment.Armour.Length) || !state.Merchant.Stock.ToArray().Any(e=>e.Kind==kind && e.Item==targetItem) || !state.Admits(kind,targetItem,pilot.Gear.Id))
            {Decision=$"Planned {part} {targetItem} is not offered for pilot {plannedPilot}.";return null;}
            bool improves=kind==GearPartKind.Engine
                ? state.Equipment.Engines[targetItem].Output>state.Equipment.Engines[pilot.Gear.EngineId].Output
                : kind==GearPartKind.Frame ? state.Equipment.Frames[targetItem].MaxHp>state.Equipment.Frames[pilot.Gear.FrameId].MaxHp
                : state.Equipment.Armour[targetItem].Defence>state.Equipment.Armour[pilot.Gear.ArmourId].Defence && state.Equipment.Armour[targetItem].EtherDefence>=state.Equipment.Armour[pilot.Gear.ArmourId].EtherDefence;
            if(!improves){Decision=$"Planned {part} {targetItem} does not improve pilot {plannedPilot}'s equipment.";return null;}
            int price=state.Price(kind,targetItem);
            // Native 801d2b74 requires the full price before the existing part's trade-in is credited.
            if(world.Gold<(uint)price){Decision=$"Planned {part} {targetItem} needs full price {price}, gold={world.Gold}; no partial purchase.";return null;}
            if(state.List is { } list)
            {
                if(!list.Tune || list.Kind!=(int)kind){Decision=$"Planned {part} upgrade encountered an unrelated equipment list.";return null;}
                int row=Array.IndexOf(list.Items,targetItem);if(row<0){Decision=$"Planned {part} is absent from the displayed list.";return null;}
                int index=list.Scroll+list.Cursor;
                if(index!=row)return row>index?"ui_down":"ui_up";
                if(!state.RowBright(row) || list.Cost!=(uint)price || list.TradeIn!=state.TradeIn(kind) || list.Left!=world.Gold-list.Cost+list.TradeIn)
                {Decision=$"Planned {part} price or trade-in does not match the displayed transaction.";return null;}
                if(state.Question is { } question)
                {
                    if(question.Answer!=GearShopAnswer.Purchase || !question.Cursor){Decision=$"Planned {part} upgrade encountered an unexpected question.";return null;}
                    return question.Yes?"ui_accept":"ui_left";
                }
                return "ui_accept";
            }
            if(state.Question!=null){Decision=$"Planned {part} upgrade encountered an unrelated question.";return null;}
            if(!state.Options)return state.Selection==3?"ui_accept":"ui_up";
            if(state.Selection!=3)return "ui_cancel";
            return state.Option==(int)kind?"ui_accept":"ui_up";
        }

        public string? Step(GearShopState state, bool opening)
        {
            if (!state.IsOpen || opening || Decision != "" || _frames++ % 4 != 0) return null;
            var pilot = state.Pilot!; var gear = pilot.Gear;
            if(_enginePilot>=0 && !_engineDone)
            {
                if(state.Campaign!.Roster.TryGet(_enginePilot,out var planned) && planned.Gear.EngineId==_targetEngine && state.Question==null)_engineDone=true;
                else return Upgrade(state,GearPartKind.Engine,_enginePilot,_targetEngine);
            }
            if(_armorPilot>=0 && !_armorDone)
            {
                if(state.Campaign!.Roster.TryGet(_armorPilot,out var planned) && planned.Gear.ArmourId==_targetArmor && state.Question==null)_armorDone=true;
                else return Upgrade(state,GearPartKind.Armour,_armorPilot,_targetArmor);
            }
            if(_framePilot>=0 && !_frameDone)
            {
                if(state.Campaign!.Roster.TryGet(_framePilot,out var planned) && planned.Gear.FrameId==_targetFrame && state.Question==null)_frameDone=true;
                else return Upgrade(state,GearPartKind.Frame,_framePilot,_targetFrame);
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
