// SPDX-License-Identifier: AGPL-3.0-only
using Xeno.Field;
namespace Xeno.Tests;
/// <summary>Observed native actor interaction lifetime, shared by the route driver and isolated input fixtures.</summary>
internal sealed class RouteFieldInteraction
{
 private FieldInterpreter? _interpreter;
 private int _point=-1,_actor=-1;
 private FieldInterpreter? _previous;private int _previousActor=-1;private bool _previousContact;
 // Numeric/map Talk retains its legacy timed arrival. An explicit actor needs an observed receipt;
 // an inactive actor can have a perfectly reachable talk box without ever accepting Circle.
 public static bool AwaitUnobservedTalk(bool explicitActor, ref int arrivedTicks)
 {
  arrivedTicks++;
  return explicitActor || arrivedTicks < 60;
 }
 /// <summary>Route intent cannot turn an equipment menu into a save menu. FE55 snapshots the native
 /// FE99 parameter; File lists Save only when that copied low byte is nonzero.</summary>
 public static bool ShouldSaveMenu(bool requested, int requestMode) => requested && (requestMode & 0xff) != 0;
 // Only the actor interaction immediately before this Save belongs to its retry. Story menus
 // arrive asynchronously; a preceding Pass/navigation point must remain retired.
 public static bool CanRetrySavePoint((int Field,int X,int Z,bool Talk) previous,int field) =>
  previous.Field==field && previous.Talk && previous.X<int.MinValue+256;
 public bool WaitingForPrevious { get; private set; }
 public bool Started { get; private set; }
 private bool _slotStarted,_talkStarted,_windowSeen;
 public void Reset(){_interpreter=null;_previous=null;_point=_actor=_previousActor=-1;Started=false;_slotStarted=_talkStarted=_windowSeen=false;WaitingForPrevious=false;}
 // A menu or explicit dialogue release can finish before its caller reaches00. Drain it before a same-owner point.
 public void AfterMenu(FieldInterpreter interpreter,int actor,bool contact){Reset();_previous=interpreter;_previousActor=actor;_previousContact=contact;}
 private static bool Running(FieldInterpreter interpreter,int actor,bool contact)
 {
  foreach(var slot in interpreter.Entities[actor].Slots)
   if(!slot.IsFree&&(contact?slot.Script==3&&slot.Priority==4:slot.Script==2&&slot.Priority==3))return true;
  return false;
 }
 /// <summary>TalkContact starts script2/priority3 or contact3/priority4 (80083fe4); native00 retires that slot.
 /// Windows are attributed by their owner, never the current PC, message, story flag or a fitted delay.</summary>
 public bool Observe(FieldInterpreter interpreter,int point,int actor,bool menuOpen,bool contact=false,bool walkAway=false)
 {
  if(!ReferenceEquals(_interpreter,interpreter)||_point!=point||_actor!=actor)
  {_interpreter=interpreter;_point=point;_actor=actor;Started=false;_slotStarted=_talkStarted=_windowSeen=false;}
  if((uint)actor>=(uint)interpreter.Entities.Length)return false;
  if(_previous!=null)
  {
   WaitingForPrevious=ReferenceEquals(_previous,interpreter)&&_previousActor==actor&&
    (Running(interpreter,actor,_previousContact)||interpreter.Host.DialogueWindows.Find(actor)>=0||menuOpen||interpreter.Host.PlayerControlHeld);
   if(WaitingForPrevious)return false;
   _previous=null;
  }
  bool running=Running(interpreter,actor,contact);
  bool window=interpreter.Host.DialogueWindows.Find(actor)>=0;
  _slotStarted|=running;
  Started=_slotStarted||window;
  _talkStarted|=running&&!contact;
  _windowSeen|=window&&_talkStarted;
  // Explicit player intent for scripts that keep Talk2 alive until the player has walked through.
  // A window alone is insufficient: require the real Talk slot, an owned window episode, and native control release.
  bool ended=walkAway&&!contact?_talkStarted&&_windowSeen:!running;
  // An admitted Talk may delegate its dialogue to another actor before its own slot ends.
  // Keep that native window in the same input episode; a stale window alone is not admission.
  bool anyWindow=false;
  foreach(var open in interpreter.Host.DialogueWindows.Windows) if(open.Closing==0){anyWindow=true;break;}
  return _slotStarted&&ended&&!anyWindow&&!menuOpen&&!interpreter.Host.PlayerControlHeld;
 }
}
