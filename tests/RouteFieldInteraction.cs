using Xeno.Field;
namespace Xeno.Tests;
/// <summary>Observed native actor interaction lifetime, shared by the route driver and isolated input fixtures.</summary>
internal sealed class RouteFieldInteraction
{
 private FieldInterpreter? _interpreter;
 private int _point=-1,_actor=-1;
 private FieldInterpreter? _previous;private int _previousActor=-1;private bool _previousContact;
 public bool WaitingForPrevious { get; private set; }
 public bool Started { get; private set; }
 public void Reset(){_interpreter=null;_previous=null;_point=_actor=_previousActor=-1;Started=false;WaitingForPrevious=false;}
 // A menu can close before its caller resumes FE87/00. A consecutive same-owner point must first drain that caller.
 public void AfterMenu(FieldInterpreter interpreter,int actor,bool contact){Reset();_previous=interpreter;_previousActor=actor;_previousContact=contact;}
 private static bool Running(FieldInterpreter interpreter,int actor,bool contact)
 {
  foreach(var slot in interpreter.Entities[actor].Slots)
   if(!slot.IsFree&&(contact?slot.Script==3&&slot.Priority==4:slot.Script==2&&slot.Priority==3))return true;
  return false;
 }
 /// <summary>TalkContact starts script2/priority3 or contact3/priority4 (80083fe4); native00 retires that slot.
 /// Windows are attributed by their owner, never the current PC, message, story flag or a fitted delay.</summary>
 public bool Observe(FieldInterpreter interpreter,int point,int actor,bool menuOpen,bool contact=false)
 {
  if(!ReferenceEquals(_interpreter,interpreter)||_point!=point||_actor!=actor)
  {_interpreter=interpreter;_point=point;_actor=actor;Started=false;}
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
  Started|=running||window;
  return Started&&!running&&!window&&!menuOpen&&!interpreter.Host.PlayerControlHeld;
 }
}
