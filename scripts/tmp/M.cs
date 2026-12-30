using System;using System.Linq;using System.Diagnostics;using System.Collections.Generic;using System.Threading.Tasks;using System.Windows.Automation;using ScreenTime;
static class M{
 static string Mem(){using(var p=Process.GetCurrentProcess())return String.Format("private {0:0.0} MB, handles {1}, managed {2:0} MB",p.PrivateMemorySize64/1048576.0,p.HandleCount,GC.GetTotalMemory(false)/1048576.0);}
 static void Full(){for(int i=0;i<3;i++){GC.Collect();GC.WaitForPendingFinalizers();}GC.Collect();}
 static int Level(AutomationElement node,List<AutomationElement> found,int depth){
  if(depth>12||found.Count>=300||node.Cached.ControlType==ControlType.Document)return 0;
  found.Add(node);
  foreach(AutomationElement c in node.FindAll(TreeScope.Children,Automation.ControlViewCondition)){if(found.Count>=300)break;Level(c,found,depth+1);}
  return found.Count;}
 static BrowserWindow W=new BrowserWindow();static DateTime clock=DateTime.UtcNow;static string last="";
 static int Kept(string app,IntPtr h,bool check){uint pid=1;clock=clock.AddSeconds(2);AutomationElement bar;var m=W.Read(h,pid,app,check,clock,out bar);object p;string v="none";if(bar!=null&&bar.TryGetCurrentPattern(ValuePattern.Pattern,out p))v=((ValuePattern)p).Current.Value;last=m+" bar="+v+" scans="+W.Scans;return W.Scans;}
 static int Read(string mode,string app,IntPtr h){
  if(mode=="current"||mode=="sta"){var l=BrowserPrivacy.NativeControls(h);BrowserPrivacy.Inspect(app,l);return l.Count;}
  if(mode=="kept")return Kept(app,h,true);
  if(mode=="keptprivate")return Kept(app,h,false);
  if(mode=="walk")return BrowserPrivacy.NativeControls(h).Count;
  if(mode=="root"){for(int i=0;i<100;i++)AutomationElement.FromHandle(h);return 100;}
  if(mode=="prop"){var e=AutomationElement.FromHandle(h);for(int i=0;i<200;i++){var x=e.Current.Name;}return 200;}
  if(mode=="type"){var e=AutomationElement.FromHandle(h);for(int i=0;i<200;i++){var x=e.Current.ControlType;}return 200;}
  if(mode=="child"){var e=AutomationElement.FromHandle(h);for(int i=0;i<100;i++)TreeWalker.ControlViewWalker.GetFirstChild(e);return 100;}
  if(mode=="cached"){var q=new CacheRequest{TreeScope=TreeScope.Element,TreeFilter=Automation.ControlViewCondition};q.Add(AutomationElement.ControlTypeProperty);q.Add(AutomationElement.NameProperty);q.Add(AutomationElement.AutomationIdProperty);q.Add(AutomationElement.HelpTextProperty);
   using(q.Activate())return Level(AutomationElement.FromHandle(h),new List<AutomationElement>(),0)+0;}
  throw new Exception(mode);}
 [STAThread] static void Main(string[] a){string app=a[0],mode=a[1];
  IntPtr h=IntPtr.Zero;for(int t=0;t<80&&h==IntPtr.Zero;t++){System.Threading.Thread.Sleep(500);foreach(var p in Process.GetProcessesByName(app))if(p.MainWindowHandle!=IntPtr.Zero)h=p.MainWindowHandle;}
  if(h==IntPtr.Zero){Console.WriteLine("R {0} {1}: no window",app,mode);return;}
  System.Threading.Thread.Sleep(8000);var w=Stopwatch.StartNew();int errors=0,n=0,i=0;double start=0;
  for(;w.Elapsed.TotalSeconds<60&&i<3600;i++){
   try{n=mode=="sta"?Read(mode,app,h):Task.Run(()=>Read(mode,app,h)).Result;}catch(Exception e){errors++;if(errors==1)Console.WriteLine("R "+app+" "+mode+" first error "+e.GetBaseException().Message);
     foreach(var p in Process.GetProcessesByName(app))if(p.MainWindowHandle!=IntPtr.Zero)h=p.MainWindowHandle;System.Threading.Thread.Sleep(200);}
   if(i==60||i%200==0){Full();Console.WriteLine("R {0} {1,-7} {2,5} reads: {3}, items {4}, errors {5}, {6:0}s",app,mode,i,Mem(),n,errors,w.Elapsed.TotalSeconds);}}
  Full();Console.WriteLine("R {0} {1,-7} {2,5} reads END: {3}, items {4}, errors {5} {6}",app,mode,i,Mem(),n,errors,last);
 }}
