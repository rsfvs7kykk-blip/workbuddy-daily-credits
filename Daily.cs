using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Automation;
using System.Threading;
using System.Windows.Forms;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

public static class Buddy {
 static readonly string Home=Environment.GetEnvironmentVariable("WORKBUDDY_HOME") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","WorkBuddy");
 static string LogDir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BuddyDailyCheck");
 static string LogPath=Path.Combine(LogDir,"记录.txt");
 static string Day { get {return DateTime.UtcNow.AddHours(8).ToString("yyyy-MM-dd");} }
 static string Flag { get {return Path.Combine(LogDir,Day+".state");} }
 static readonly object gate=new object();
 static void Log(string t){
   lock(gate){Directory.CreateDirectory(LogDir);File.AppendAllText(LogPath,DateTime.UtcNow.AddHours(8).ToString("yyyy-MM-dd HH:mm:ss  ")+t+Environment.NewLine,Encoding.UTF8);}
 }
 class Card {
   public string title="", body="",action="";
   public int actions;
   public AutomationElement el;
   public bool ready;
   public bool mixed;
   public string Result(){
     if(mixed)return "内容不明确";
     if(title!="Buddy加油站")return "其他活动";
     if(actions==1 && (action=="今日已领取"||action=="今日已领"||action=="已领取"))return "已领";
     if(actions!=1||action!="立即领取"||!ready)return "不可领取";
     if(!Regex.IsMatch(body,@"^每日可领100积分([，,]有效期为领取之日起1个月)?[。！!]?\z"))return "活动规则不匹配";
     return "符合条件";
   }
 }
 static string Clean(string s){return Regex.Replace(s,@"[\s\u200B\uFEFF]","");}
 static AutomationElement window,card;
 static IntPtr hwnd;
 [DllImport("user32.dll")]static extern bool IsIconic(IntPtr h);
 [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")]static extern bool SetProcessDPIAware();
 [DllImport("user32.dll")]static extern IntPtr OpenInputDesktop(uint f,bool i,uint a);
 [DllImport("user32.dll")]static extern bool CloseDesktop(IntPtr h);
 [DllImport("user32.dll")]static extern bool ShowWindowAsync(IntPtr window,int cmd);
 [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
 static bool Awake(){IntPtr d=OpenInputDesktop(0,false,0x0100);if(d==IntPtr.Zero)return false;CloseDesktop(d);return true;}
 static Process Target(){
   var list=new List<Process>();
   foreach(var p in Process.GetProcessesByName("WorkBuddy-app")){
     if(p.MainWindowHandle==IntPtr.Zero||p.MainWindowTitle!="WorkBuddy")continue;
     string path=p.MainModule.FileName;
     if(!path.StartsWith(Home+@"\versions\",StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(path).Equals("WorkBuddy-app.exe",StringComparison.OrdinalIgnoreCase))continue;
     list.Add(p);
   }
   return list.Count==1?list[0]:null;
 }
 static bool Within(AutomationElement e){
   var r=e.Current.BoundingRectangle;var w=window.Current.BoundingRectangle;
   return !r.IsEmpty&&r.Width>0&&r.Height>0&&r.Left>=w.Left-3&&r.Right<=w.Left+w.Width*0.49&&r.Top>w.Top+w.Height*.41&&r.Bottom<=w.Bottom+4&&!e.Current.IsOffscreen;
 }
 static bool Locate(){
   var b=window.FindFirst(TreeScope.Descendants,new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),new OrCondition(new string[]{"立即领取","去邀约","立即投稿","立即前往","今日已领","今日已领取","已领取","活动通知","Buddy加油站","成长计划"}.Select(s=>(System.Windows.Automation.Condition)new PropertyCondition(AutomationElement.NameProperty,s)).ToArray())));
   if(b==null||!Within(b))return false;
   var walker=TreeWalker.ControlViewWalker;
   for(int k=0;k<5;k++){
     b=walker.GetParent(b);if(b==null||!Within(b))break;
     if(b.Current.BoundingRectangle.Height<60)continue;
     if(b.FindFirst(TreeScope.Descendants,new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),new PropertyCondition(AutomationElement.NameProperty,"关闭")))!=null){card=b;return true;}
   }
   return false;
 }
 static Card Read(){
   var r=new Card();
   if(card==null||!Within(card)||IsIconic(hwnd)||!IsWindowVisible(hwnd))return r;
   var items=card.FindAll(TreeScope.Descendants,new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Text),new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button)));
   bool close=false;
   foreach(AutomationElement e in items){
      var c=e.Current;if(c.IsOffscreen||c.BoundingRectangle.IsEmpty)continue;
      string n=Clean(c.Name);
      if(c.ControlType==ControlType.Text){
         if(r.title=="")r.title=n;else r.body+=n;
      }else if(n=="关闭")close=true;
      else if(c.BoundingRectangle.Width>24 && c.BoundingRectangle.Height>12){
          r.actions++;r.action=n;r.el=e;r.ready=c.IsEnabled&&Within(e)&&(bool)e.GetCurrentPropertyValue(AutomationElement.IsInvokePatternAvailableProperty);
      }
   }
   r.mixed=!close||items.Count>24;
   return r;
 }
 static string Describe(Card c){
   string s=c.Result();
   if(s!="其他活动")return s;
   switch(c.action){case "立即投稿":case "去邀约":case "立即前往":return "跳过："+c.action;default:return "未识别到每日活动";}
 }
 static string scan(bool live){
   string date=Day,flag=Flag;
   if(live&&File.Exists(flag))return File.ReadAllText(flag);

   if(live&&!System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable())return "网络未连接，将稍后重试";
   if(!Awake())return "桌面不可用，稍后再试";
   var p=Target();
   if(p==null&&live&&!Process.GetProcessesByName("WorkBuddy-app").Any()&&File.Exists(Home+@"\WorkBuddy.exe")){
     Process.Start(Home+@"\WorkBuddy.exe");Thread.Sleep(8000);p=Target();
   }
   if(p==null)return "请打开并登录 WorkBuddy";
   hwnd=p.MainWindowHandle;
   bool restore=live&&IsIconic(hwnd)&&IsWindowVisible(hwnd);
   if(restore){ShowWindowAsync(hwnd,4);Thread.Sleep(1500);}
   if(IsIconic(hwnd)||!IsWindowVisible(hwnd))return "WorkBuddy 已最小化或隐藏，请展开窗口";
   try{
   window=AutomationElement.FromHandle(hwnd);card=null;
   if(!Locate())return "未定位到活动卡片，未操作";
   var end=DateTime.UtcNow.AddSeconds(26);
   string prev="",seen="";int count=0;
   while(DateTime.UtcNow<end){
      var a=Read();string d=Describe(a);
      if(prev!=d){Log(d);prev=d;count++;if(!seen.Contains(d))seen+=d+"  ";}
      if(live&&a.Result()=="已领"){File.WriteAllText(flag,"今日已领");return "今日已领";}
      if(live&&a.Result()=="符合条件"){
         Thread.Sleep(380);
         var b=Read();
         if(b.Result()!="符合条件"||!Automation.Compare(a.el,b.el)||!Awake())continue;
         object item;
         if(!b.el.TryGetCurrentPattern(InvokePattern.Pattern,out item))continue;
         if(date!=Day||File.Exists(flag)||IsIconic(hwnd)||p.HasExited||p.MainWindowHandle!=hwnd)return "状态改变，未操作";
         var last=Read();
         if(last.Result()!="符合条件"||!Automation.Compare(last.el,b.el)||b.el.Current.Name!="立即领取"||!b.el.Current.IsEnabled||!Within(b.el))continue;
         using(var sw=new StreamWriter(new FileStream(flag,FileMode.CreateNew,FileAccess.Write,FileShare.None)))sw.Write("已尝试，未确认。今天停止自动重试，请手动核对");
         if(date!=Day||!Awake()||!Within(b.el)||!b.el.Current.IsEnabled||b.el.Current.Name!="立即领取")return "状态改变，已停止";
         ((InvokePattern)item).Invoke();
         Log("已调用领取按钮一次，等待确认");
         for(int j=0;j<22;j++){
            Thread.Sleep(350);
            var c=Read();
            if(c.Result()=="已领"||c.title=="领取成功"||c.action=="领取成功"||c.body.Contains("领取成功")){
                File.WriteAllText(flag,"领取成功");return "领取成功";
            }
         }
         return File.ReadAllText(flag);
      }
      Thread.Sleep(650);
   }
   return (live?"本轮未点击，未找到可领取项":"只读检查结束，未点击")+"。"+seen;
   }finally{if(restore&&!p.HasExited&&p.MainWindowHandle==hwnd&&GetForegroundWindow()!=hwnd)ShowWindowAsync(hwnd,7);}
 }
 static string Run(bool live){
   using(var m=new Mutex(false,@"Local\BuddyDailyReadOrClaimV1")){
      try{if(!m.WaitOne(0))return "另一个检查正在运行";}catch(AbandonedMutexException){}
      try{
        Log(live?"开始领取检查":"只读测试开始");
        string s=scan(live);Log(s);return s;
      }catch(Exception ex){string t="已安全停止："+ex.GetType().Name+(File.Exists(Flag)?"。请查看今日记录":"。未触发领取");Log(t);return t;}
      finally{m.ReleaseMutex();}
   }
 }
 static void Test(){
   string text="每日可领100积分，有效期为领取之日起1个月";
   Func<string,string,string,bool,int,string> f=(h,b,a,r,n)=>new Card{title=h,body=Clean(b),action=a,ready=r,actions=n}.Result();
   string h1="Buddy加油站",a1="立即领取";
   var checks=new bool[]{
    f(h1,text,a1,true,1)=="符合条件", f(h1,"每日可领 100 积分",a1,true,1)=="符合条件",
    f(h1,text,"已领取",false,1)=="已领", f(h1,text,"领取中",true,1)!="符合条件",
    f(h1,text,"去邀约",true,1)!="符合条件",f(h1,text,"立即投稿",true,1)!="符合条件",
    f(h1,text,"立即前往",true,1)!="符合条件",f(h1,text,a1,false,1)!="符合条件",
    f(h1,text,a1,true,2)!="符合条件",f(h1,text+"需付费",a1,true,1)!="符合条件",
    f(h1,"每日可领1000积分",a1,true,1)!="符合条件",f("邀好友",text,a1,true,1)!="符合条件",
    f(h1,text,"购买积分",true,1)!="符合条件",f("","","",false,0)!="符合条件"
   };if(!checks.All(t=>t))throw new Exception("test failed");Console.WriteLine("PASS "+checks.Length+"/"+checks.Length);
 }
 static string startup=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup),"WorkBuddy 每日积分.lnk");
 static void Auto(bool enable){
    dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));dynamic link=shell.CreateShortcut(startup);
    if(File.Exists(startup)&&link.TargetPath!=Application.ExecutablePath)throw new Exception("存在其他同名快捷方式");
    if(enable){link.TargetPath=Application.ExecutablePath;link.Arguments="--daily";link.WorkingDirectory=Application.StartupPath;link.Description="WorkBuddy 每日免费积分检查，9时起重试";link.Save();}
    else if(File.Exists(startup))File.Delete(startup);
 }
 static EventWaitHandle requestOpen;
 static bool busy=false;
 static bool daily;
 static System.Windows.Forms.Timer timer;
 static NotifyIcon icon;
 static Form form;
 static Label status;
 static Button claim,check;
 static DateTime next=DateTime.MinValue;
 static void Refresh(){if(!busy)status.Text=File.Exists(Flag)?File.ReadAllText(Flag):"待检查。今天没有本工具的领取记录。";}
 static void Start(bool live){
   if(busy)return;busy=true;claim.Enabled=check.Enabled=false;
   status.Text=live?"正在核对每日活动，请保持 WorkBuddy 展开…":"只读采样中，不会点击。约需半分钟至两分钟…";
   var t=new Thread(delegate(){
      string result;
      try{result=Run(live);}catch{result="记录不可写，请检查目录权限";}
      try{form.BeginInvoke((Action)delegate{busy=false;claim.Enabled=check.Enabled=true;status.Text=result;if(live&&result.Contains("未确认"))icon.ShowBalloonTip(12000,"WorkBuddy 积分",result,ToolTipIcon.Warning);next=DateTime.UtcNow.AddMinutes(60);});}catch{}
   });t.IsBackground=true;t.SetApartmentState(ApartmentState.MTA);t.Start();
 }
 static void Tick(){
   var cn=DateTime.UtcNow.AddHours(8);
   if(!daily||busy||cn.Hour<9||DateTime.UtcNow<next||File.Exists(Flag)||!Awake()||!System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable())return;
   Start(true);
 }
 static void Show(){form.Show();form.WindowState=FormWindowState.Normal;form.Activate();}
 [STAThread]public static void Main(string[] args){
   SetProcessDPIAware();
   if(args.Contains("--test")){Test();return;}
   if(args.Contains("--inspect")){Run(false);return;}
   bool background=args.Contains("--daily");
   using(var m=new Mutex(true,@"Local\BuddyDailyWindowV1",out created)){
     requestOpen=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\BuddyDailyOpenWindowV1");
     if(!created){if(!background)requestOpen.Set();return;}
     Application.EnableVisualStyles();Directory.CreateDirectory(LogDir);
     form=new Form{Text="WorkBuddy 每日积分",ClientSize=new Size(570,330),StartPosition=FormStartPosition.CenterScreen,FormBorderStyle=FormBorderStyle.FixedSingle,MaximizeBox=false,BackColor=Color.White,Font=new Font("Microsoft YaHei UI",10),AutoScaleMode=AutoScaleMode.Dpi};
     Label header=new Label{Text="每日 100 积分",Left=22,Top=17,Width=520,Height=40,Font=new Font("Microsoft YaHei UI",16,FontStyle.Bold),ForeColor=Color.Teal};
     status=new Label{Left=24,Top=65,Width=520,Height=68,BackColor=Color.AliceBlue,Padding=new Padding(6)};
     check=new Button{Text="只读检查",Left=24,Top=144,Width=146,Height=39};
     claim=new Button{Text="检查并领取一次",Left=181,Top=144,Width=180,Height=39};
     Button log=new Button{Text="查看记录",Left=372,Top=144,Width=162,Height=39};
     daily=File.Exists(startup);
     var cb=new CheckBox{Text="登录 Windows 后自动运行，每天 9 点起检查",Left=23,Top=196,Height=31,Width=530,Checked=daily};
     var info=new Label{Text="仅识别免费活动，绝不按坐标点击。无结果时每小时再检查。请保持桌面解锁、WorkBuddy 已登录。开启自动后关闭窗口将收至托盘。",Left=24,Top=238,Width=521,Height=82};
     form.Controls.AddRange(new Control[]{header,status,check,claim,log,cb,info});Refresh();
     claim.Click+=delegate{Start(true);};check.Click+=delegate{Start(false);};
     log.Click+=delegate{if(!File.Exists(LogPath))Log("首次查看");Process.Start("notepad.exe","\""+LogPath+"\"");};
     cb.Click+=delegate{try{Auto(cb.Checked);daily=cb.Checked;Log(daily?"已开启登录自启":"已关闭登录自启");}catch(Exception ex){cb.Checked=daily;MessageBox.Show(ex.Message);}};
     icon=new NotifyIcon{Text="WorkBuddy 每日积分",Icon=SystemIcons.Information,Visible=true};
     icon.DoubleClick+=delegate{Show();};var menu=new ContextMenuStrip();
     menu.Items.Add("打开每日积分",null,delegate{Show();});menu.Items.Add("退出本次运行",null,delegate{daily=false;form.Close();});icon.ContextMenuStrip=menu;
     form.FormClosing+=delegate(object sender,FormClosingEventArgs e){if(daily&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;form.Hide();}};
     var popup=new System.Windows.Forms.Timer{Interval=800};popup.Tick+=delegate{if(requestOpen.WaitOne(0))Show();};popup.Start();
     timer=new System.Windows.Forms.Timer{Interval=60000};timer.Tick+=delegate{Tick();};timer.Start();Log(daily?"工具运行中，已开启每日检查":"工具运行中，手动模式");
     form.Shown+=delegate{if(background)form.Hide();Tick();};
     Application.Run(form);icon.Dispose();
   }
 }
 static bool created;
}


