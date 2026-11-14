using System;
using Xeno.Battle;
using Xeno.Combat;
namespace Xeno.Tests.Domain;
/// <summary>Original allocator/free and Spawn flag matrix; native receipts in item8b/*count-native.json.</summary>
internal static class KernelTaskCountContracts
{
 private sealed class Host:IBattleEffectHost
 {
  public int Random()=>0;public int ActionResult(BattleEffectTask t)=>throw new Exception();public bool ComboActive=>false;
  public void Drew(BattleEffectTask t){}public void Spawned(BattleEffectTask t){}public void HitCue(BattleEffectTask t){}public int Character(int s)=>0;
  public (int,int) Home(int s)=>(0,0);public void FrameCamera(int m){}public void StopSound(BattleEffectTask t,object b,int s){}
  public void GearAnimation(int a,int b,int c){}public void Fade(int a,int b,int c,int d,int e){}public void Shake(int a,int b,int c,int d){}
  public void Sound(BattleEffectTask t,object b,int s,uint r){}public void Released(BattleEffectTask t){}public BattleEffectTask? SlotSprite(int s)=>null;
 }
 public static void Run()
 {
  foreach(bool open in new[]{false,true})foreach(bool parentMarked in new[]{false,true}){
   var vm=new BattleEffectVm(new Host()){CountTasks=open,CountedTasks=7};var child=new BattleEffectTask();vm.Add(child);
   if(child.Counted!=open||vm.CountedTasks!=(open?8:7))throw new Exception("8001cc18 global allocation matrix");
   // Parent's allocation mark is intentionally not an allocator input (native matrix includes both).
   _=parentMarked;
  }
  foreach(int count in new[]{0,5}){
   var vm=new BattleEffectVm(new Host());vm.OpenTaskCount();var old=new BattleEffectTask();vm.Add(old);vm.CloseTaskCount();vm.OpenTaskCount();vm.CountedTasks=count;vm.Release(old);
   if(unchecked((uint)vm.CountedTasks)!=unchecked((uint)(count-1)))throw new Exception("8001ce04 old marked free");
   if(count==0){vm.Add(new BattleEffectTask());if(vm.CountedTasks!=0)throw new Exception("Kernel uint wrap back to zero");}
  }
  byte[] bank=[0,1,4,0,0,0,0x8e];
  foreach(bool open in new[]{false,true})foreach(bool status in new[]{false,true}){
   var vm=new BattleEffectVm(new Host()){CountTasks=open};var parent=new BattleEffectTask();parent.Initialize();if(status)parent.Set32(0xb0,0x100);
   var child=vm.Spawn(parent,bank,0);
   if(vm.CountTasks!=open||child.Counted!=(open&&!status)||((child.U32(0xb0)&0x100)!=0)!=status)throw new Exception("80023b84 native count suppression/restore matrix");
   bool failed=false;try{vm.Spawn(parent,[],0);}catch(IndexOutOfRangeException){failed=true;}
   if(!failed||vm.CountTasks!=open)throw new Exception("Spawn exception did not restore incoming count flag");
   byte[] camera=[0,0x42,4,0,0,0,0x8e];failed=false;try{vm.Spawn(parent,camera,0);}catch(BattleEffectException){failed=true;}
   if(!failed||vm.CountTasks!=open)throw new Exception("TypeStart exception did not restore incoming count flag");
  }
  var countVm=new BattleEffectVm(new Host());var displays=new BattleDamageDisplays{Random=()=>0,CountWindow=()=>countVm.CountWindow,CountChange=d=>countVm.CountedTasks=unchecked(countVm.CountedTasks+d)};countVm.Objects=displays;
  countVm.OpenTaskCount();displays.Begin(0,0,10,new(),driver:false);displays.Begin(0,0,11,new(),driver:false);
  if(countVm.CountedTasks!=1)throw new Exception("Replacement did not free before allocate");
  long serial=displays[0].Serial;countVm.CloseTaskCount();countVm.OpenTaskCount();displays.Cancel(0,serial);
  if(countVm.CountedTasks!=-1)throw new Exception("Popup old-window cancel did not decrement current counter");
  displays.Begin(0,0,12,new(),driver:false);if(countVm.CountedTasks!=0)throw new Exception("Popup allocation did not wrap counter to zero");displays.Cancel(0,displays[0].Serial);
  countVm.OpenTaskCount();displays.Begin(0,0,10,new());if(countVm.CountedTasks!=2||countVm.PendingTasks!=1)throw new Exception("Total must count, and only total is allowed");
  displays.AdvanceTick();if(countVm.CountedTasks!=3)throw new Exception("Total copy not counted");
  displays.EndTotal();for(int i=0;i<90;i++)displays.AdvanceTick();if(countVm.CountedTasks!=0)throw new Exception("Popup/copy expiry not freed exactly once");
  countVm.OpenTaskCount();displays.Begin(0,0,1,new());countVm.CloseTaskCount();countVm.OpenTaskCount();displays.EndTotal();
  if(countVm.CountedTasks!=-1)throw new Exception("Old total free did not decrement new counter");displays.Cancel(0,displays[0].Serial);
  Console.WriteLine("XENO_KERNEL_COUNT_PASS allocator4 spawn4 oldfree2 wrap=1 popup_replace_cancel_expire=1 copy_expire=1 total_cross_reset=1 exception_restore=1");
 }
}
