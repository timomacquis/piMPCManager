// πMPC Manager 2 - Windows interface. No WSL, no Python: Windows OpenSSH only.
// C# 5 (compiler shipped with .NET Framework 4).
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Diagnostics;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Globalization;
using WTimer=System.Windows.Forms.Timer;

static class Theme{
 public static readonly Color Ink=Color.FromArgb(25,28,34),Panel=Color.FromArgb(38,43,51),Accent=Color.FromArgb(210,47,63),Off=Color.FromArgb(32,36,43);
 public static Bitmap Logo(int size){
  var b=new Bitmap(size,size);
  using(var g=Graphics.FromImage(b)){
   g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
   float r=size*0.24f;var p=new GraphicsPath();
   p.AddArc(0,0,r*2,r*2,180,90);p.AddArc(size-1-r*2,0,r*2,r*2,270,90);p.AddArc(size-1-r*2,size-1-r*2,r*2,r*2,0,90);p.AddArc(0,size-1-r*2,r*2,r*2,90,90);p.CloseFigure();
   using(var br=new SolidBrush(Color.FromArgb(22,24,29)))g.FillPath(br,p);
   using(var pen=new Pen(Color.FromArgb(70,74,82),Math.Max(1f,size*0.025f)))g.DrawPath(pen,p);
   using(var glyph=new GraphicsPath())using(var ff=new FontFamily("Segoe UI"))using(var br=new SolidBrush(Accent)){
    glyph.AddString("π",ff,(int)FontStyle.Bold,size*0.74f,new PointF(0,0),StringFormat.GenericTypographic);
    var box=glyph.GetBounds();   // ink box: centre the drawn glyph, not the font metrics
    using(var m=new Matrix()){m.Translate((size-box.Width)/2f-box.X,(size-box.Height)/2f-box.Y);glyph.Transform(m);}
    g.FillPath(br,glyph);}
  }
  return b;
 }
}

static class Journal{
 static readonly object gate=new object();
 public static void Write(string t){
  try{lock(gate){Paths.Ensure();File.AppendAllText(Paths.LogFile,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture)+"   "+t+Environment.NewLine);}}catch{}
 }
}

// Progress window: one bar from 0 to 100 %, file names below, log above.
class ProgressForm:Form{
 readonly Label heading=new Label(),pct=new Label(),state=new Label(),file=new Label();
 readonly RichTextBox log=new RichTextBox();readonly ProgressBar bar=new ProgressBar();readonly Button close=new Button();
 readonly ConcurrentQueue<KeyValuePair<Color,string>> lines=new ConcurrentQueue<KeyValuePair<Color,string>>();
 readonly WTimer tick=new WTimer();
 double value;string stateText="Preparing…",fileText="",headText,result;Color resultColor;bool done;
 public static readonly Color Good=Color.Aquamarine,Wait=Color.Khaki,Plain=Color.WhiteSmoke,Bad=Color.Salmon;

 public ProgressForm(string title,Action<ProgressForm> work){
  Text=title;headText=title;ClientSize=new Size(800,540);StartPosition=FormStartPosition.CenterParent;BackColor=Theme.Ink;ForeColor=Color.WhiteSmoke;Font=new Font("Segoe UI",10);
  FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;Icon=ManagerForm.AppIcon;
  var logo=new PictureBox{Image=Theme.Logo(30),Left=20,Top=16,Width=30,Height=30};
  heading.SetBounds(60,16,720,32);heading.Font=new Font("Segoe UI",13,FontStyle.Bold);heading.Text=title;
  log.SetBounds(20,58,760,320);log.ReadOnly=true;log.BackColor=Theme.Panel;log.ForeColor=Plain;log.BorderStyle=BorderStyle.None;log.DetectUrls=false;log.Font=new Font("Consolas",9.5f);
  bar.SetBounds(20,392,760,14);bar.Maximum=1000;bar.Style=ProgressBarStyle.Continuous;
  pct.SetBounds(20,418,110,40);pct.Font=new Font("Segoe UI",20,FontStyle.Bold);pct.Text="0 %";
  state.SetBounds(135,418,500,24);state.Text=stateText;
  file.SetBounds(135,442,500,22);file.ForeColor=Color.LightSteelBlue;file.Font=new Font("Consolas",9.5f);
  close.SetBounds(652,480,128,38);close.Text="Close";close.Enabled=false;close.FlatStyle=FlatStyle.Flat;close.FlatAppearance.BorderSize=0;close.BackColor=Theme.Panel;close.Click+=(s,e)=>Close();
  Controls.AddRange(new Control[]{logo,heading,log,bar,pct,state,file,close});
  FormClosing+=(s,e)=>{if(!done)e.Cancel=true;};
  tick.Interval=80;tick.Tick+=(s,e)=>Flush();FormClosed+=(s,e)=>tick.Stop();
  Shown+=(s,e)=>{tick.Start();Journal.Write(title);
   var t=new Thread(()=>{
    try{work(this);}
    catch(Exception ex){Line(Bad,ex.Message);Finish(false,"Operation not completed",ex.Message);}
    finally{done=true;}});
   t.IsBackground=true;t.Start();};
 }
 public void Line(Color c,string t){lines.Enqueue(new KeyValuePair<Color,string>(c,t));Journal.Write(t);}
 public void Quiet(Color c,string t){lines.Enqueue(new KeyValuePair<Color,string>(c,t));}
 public void Progress(double p){if(p>value)value=Math.Min(p,100);}
 public void State(string s,string f){stateText=s;fileText=f??"";}
 public void Finish(bool ok,string head,string detail){
  result=detail;resultColor=ok?Good:Bad;headText=head;if(ok)value=100;Journal.Write(head+(detail!=null?" • "+detail:""));done=true;}
 public bool Succeeded{get{return resultColor==Good;}}
 void Flush(){
  KeyValuePair<Color,string> l;bool any=false;
  while(lines.TryDequeue(out l)){log.SelectionStart=log.TextLength;log.SelectionColor=l.Key;log.AppendText(DateTime.Now.ToString("HH:mm:ss")+"   "+l.Value+"\n");any=true;}
  if(any){log.SelectionStart=log.TextLength;log.ScrollToCaret();}
  bar.Value=(int)(value*10);pct.Text=((int)value)+" %";state.Text=stateText;file.Text=fileText;heading.Text=headText;
  if(done&&!close.Enabled){
   heading.ForeColor=resultColor;state.ForeColor=resultColor;state.Text=result??"";file.Text="";close.Enabled=true;close.Focus();tick.Interval=250;}
 }
}

// Operations run in the progress window thread.
static class Ops{
 class Run{public string Phase="",Result,ResultText,Error;public int Files,Total,Beats;}

 // Reads the line protocol of the device script.
 static Run Follow(LineReader lr,ProgressForm pr,Func<string,double> phaseStart,Action<Run,string> onFile,Action<Run> onBeat){
  var r=new Run();string line;
  while((line=lr.ReadLine())!=null){
   if(line=="B"){r.Beats++;if(onBeat!=null)onBeat(r);continue;}
   int sp=line.IndexOf(' ');string k=sp<0?line:line.Substring(0,sp),rest=sp<0?"":line.Substring(sp+1);
   if(k=="S"){int s2=rest.IndexOf(' ');string ph=s2<0?rest:rest.Substring(0,s2),t=s2<0?"":rest.Substring(s2+1);
    if(ph!=r.Phase){r.Phase=ph;r.Beats=0;}pr.Progress(phaseStart(ph));pr.State(t,null);
    pr.Line(t.EndsWith("…")?ProgressForm.Wait:t.StartsWith("Removing")?ProgressForm.Plain:ProgressForm.Good,t);}
   else if(k=="F"){r.Files++;onFile(r,rest);}
   else if(k=="N"){int n;if(int.TryParse(rest.Trim(),out n))r.Total=n;}
   else if(k=="E"){r.Error=rest;pr.Line(ProgressForm.Bad,rest);}
   else if(k=="R"){int s2=rest.IndexOf(' ');r.Result=s2<0?rest:rest.Substring(0,s2);r.ResultText=s2<0?"":rest.Substring(s2+1);}
   else if(line.Trim().Length>0)pr.Line(ProgressForm.Plain,line);
  }
  return r;
 }
 static void Conclude(ProgressForm pr,Run r,Exception ex,string okHead){
  if(r!=null&&r.Result=="ok"){pr.Line(ProgressForm.Good,r.ResultText);pr.Finish(true,okHead,r.ResultText);return;}
  if(r!=null&&r.Result=="rolledback"){pr.Line(ProgressForm.Bad,"Rolled back • "+r.ResultText);pr.Finish(false,"Rolled back • "+r.ResultText,r.Error??"Operation not completed");return;}
  if(r!=null&&r.Result=="failed"){pr.Line(ProgressForm.Bad,r.ResultText);pr.Finish(false,"Rollback failed • click Refresh, then Recover",r.ResultText);return;}
  if(r!=null&&r.Result==null&&r.Error!=null&&ex==null){pr.Finish(false,"Operation not completed • nothing changed",r.Error);return;}
  string why=ex!=null?ex.Message:"Connection lost";
  pr.Line(ProgressForm.Bad,why);
  pr.Finish(false,why+" • the device rolls back on its own","Click Refresh to check the device.");
 }

 // Copies an installed app into a ZIP in Documents\PiMPCManager\Backups.
 public static string Backup(string host,string folder,ProgressForm pr,double from,double to){
  pr.State("Saving "+folder+"…",null);pr.Line(ProgressForm.Wait,"Saving installed app • "+folder+"…");
  var files=new List<KeyValuePair<string,byte[]>>();var ssh=new Ssh();
  ssh.Run(host,"sh -s",Limits.Backup,s=>{var b=Script.Make("backup","","",folder,0);s.Write(b,0,b.Length);},o=>{
   var lr=new LineReader(o,ssh.Touch);var first=lr.ReadLine()??"";
   if(first.StartsWith("E "))throw new Exception(first.Substring(2));
   long kb;if(!first.StartsWith("SIZE ")||!long.TryParse(first.Substring(5).Trim(),out kb))throw new Exception("Unexpected answer from the device");
   double total=Math.Max(1,kb*1024.0);int n=0;
   Tar.Read(lr.ReadRest,(name,data,seen)=>{
    if(!name.StartsWith(folder+"/"))throw new Exception("Backup impossible • unexpected path "+name);
    files.Add(new KeyValuePair<string,byte[]>(name,data));n++;
    string rel=name.Substring(folder.Length+1);
    pr.Quiet(ProgressForm.Plain,"Saved • "+rel);pr.State("Saving • "+n+" files",rel);pr.Progress(from+(to-from)*Math.Min(0.99,seen/total));});
  });
  if(files.Count==0)throw new Exception("Empty backup");
  string name2=folder,ver="unknown";
  foreach(var key in new[]{"mpc-plugin.json","plugin.json"}){
   var hit=files.FirstOrDefault(f=>f.Key==folder+"/"+key);if(hit.Value==null)continue;
   try{var j=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Dictionary<string,object>>(Encoding.UTF8.GetString(hit.Value));
    object v;if(j.TryGetValue("version",out v)&&v!=null){ver=Convert.ToString(v,CultureInfo.InvariantCulture);if(j.TryGetValue("name",out v)&&v!=null)name2=Convert.ToString(v);break;}}catch{}}
  Func<string,string> clean=s=>Regex.Replace(s,"[<>:\"/\\\\|?*\\x00-\\x1f]","_").Trim(' ','.');
  Paths.Ensure();
  string baseName=clean(name2)+"_"+clean(ver)+"_"+DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss",CultureInfo.InvariantCulture);
  string dest=Path.Combine(Paths.Backups,baseName+".zip");int i=1;while(File.Exists(dest))dest=Path.Combine(Paths.Backups,baseName+"_"+(++i)+".zip");
  using(var z=ZipFile.Open(dest,ZipArchiveMode.Create))
   foreach(var f in files){var e=z.CreateEntry(f.Key,CompressionLevel.Optimal);using(var s=e.Open())s.Write(f.Value,0,f.Value.Length);}
  using(var z=ZipFile.OpenRead(dest))using(var h=SHA256.Create()){
   var want=files.ToDictionary(f=>f.Key,f=>Convert.ToBase64String(h.ComputeHash(f.Value)));
   bool ok=z.Entries.Count==want.Count&&z.Entries.All(e=>{string w;if(!want.TryGetValue(e.FullName,out w))return false;using(var s=e.Open()){var ms=new MemoryStream();s.CopyTo(ms);return Convert.ToBase64String(h.ComputeHash(ms.ToArray()))==w;}});
   if(!ok){try{File.Delete(dest);}catch{}throw new Exception("Invalid backup");}}
  pr.Progress(to);pr.Line(ProgressForm.Good,"Saved • "+dest);
  return dest;
 }

 // Install or update (the device script decides from the presence of the folder).
 public static void Install(string host,string zip,Package pk,bool existing,bool autosave,string verb,ProgressForm pr){
  double s0=5;
  pr.Line(ProgressForm.Wait,"Checking ZIP and ARM binary…");pr.State("Checking ZIP…",null);
  var again=Package.Open(zip);
  if(again.Digest!=pk.Digest)throw new Exception("The ZIP has changed since it was selected");
  pr.Line(ProgressForm.Good,"Archive validated • "+pk.Name+" "+pk.Version+" • "+pk.Kind);
  if(pk.Kind=="MPC Catalog")pr.Line(ProgressForm.Plain,"plugin.json created from the manifest and the XML");
  pr.Progress(3);
  if(existing&&autosave){Backup(host,pk.Folder,pr,3,15);s0=15;}
  else if(existing)pr.Line(ProgressForm.Plain,"Autosave off • installed version not saved");
  else pr.Line(ProgressForm.Plain,"New installation • "+pk.Folder);
  pr.Progress(s0);
  var entries=new List<KeyValuePair<string,byte[]>>();var index=new StringBuilder();
  using(var h=SHA256.Create())foreach(var f in again.Files){
   entries.Add(new KeyValuePair<string,byte[]>("payload/"+f.Key,f.Value));
   index.Append(BitConverter.ToString(h.ComputeHash(f.Value)).Replace("-","").ToLowerInvariant()).Append(' ').Append(f.Key).Append('\n');}
  entries.Add(new KeyValuePair<string,byte[]>("index",new UTF8Encoding(false).GetBytes(index.ToString())));
  long total;var blocks=Tar.Blocks(entries,out total);
  string stage=Script.NewStage(),dest=Device.Base+"/"+pk.Folder;
  var job=Script.Make("install",stage,dest,pk.Folder,total);
  pr.Line(ProgressForm.Wait,"Preparing temporary folder on the device…");
  var prep=new Ssh();prep.Run(host,"mkdir "+stage+" && cat > "+stage+"/job.sh",Limits.Short,s=>s.Write(job,0,job.Length),null);
  if(prep.ExitCode!=0)throw new Exception("Cannot create the temporary folder on the device • "+prep.Errors());
  pr.Line(ProgressForm.Good,"Temporary folder created • "+stage);
  pr.Line(ProgressForm.Wait,"Uploading "+Mb(total)+"…");
  var ssh=new Ssh();Run r=null;Exception ex=null;
  try{
   ssh.Run(host,"sh "+stage+"/job.sh",Limits.Operation,
    s=>Tar.Write(s,blocks,d=>{ssh.Touch();pr.Progress(s0+(60-s0)*d/(double)total);pr.State("Uploading "+Mb(d)+" / "+Mb(total),null);}),
    o=>{r=Follow(new LineReader(o,ssh.Touch),pr,
     ph=>ph=="verify"?60:ph=="stop"?85:ph=="swap"?89:ph=="start"?90:ph=="clean"?98:0,
     (run,name)=>{pr.Quiet(ProgressForm.Good,"Copied and verified • "+name);pr.State("Verified "+run.Files+" / "+again.Count,name);pr.Progress(60+25.0*run.Files/again.Count);},
     run=>{if(run.Phase=="stop")pr.Progress(85+Math.Min(3.5,run.Beats*0.1));else if(run.Phase=="start")pr.Progress(90+Math.Min(7.5,run.Beats*0.08));});});
  }catch(Exception e){ex=e;}
  if(r!=null&&r.Result=="ok"){
   pr.Line(ProgressForm.Good,r.ResultText);pr.State("Refreshing inventory…",null);
   try{
    var inv=Device.List(host);
    if(inv.Rows.Any(x=>x.Location==dest&&x.Version==pk.Version))pr.Line(ProgressForm.Good,"Presence and version confirmed in inventory");
    else pr.Line(ProgressForm.Wait,"Version not confirmed in inventory • check the app on the device");
   }catch(Exception e){pr.Line(ProgressForm.Wait,"Inventory not refreshed • "+e.Message);}
   pr.Finish(true,verb+" verified • MPC restarted","Check audio loading on the device.");return;}
  Conclude(pr,r,ex,"");
 }

 public static void Uninstall(string host,string folder,bool autosave,ProgressForm pr){
  double s0=0;string dest=Device.Base+"/"+folder;
  if(autosave){Backup(host,folder,pr,0,30);s0=30;}else pr.Line(ProgressForm.Plain,"Autosave off • app not saved");
  double span=100-s0;var ssh=new Ssh();Run r=null;Exception ex=null;
  try{
   ssh.Run(host,"sh -s",Limits.Operation,s=>{var b=Script.Make("uninstall",Script.NewStage(),dest,folder,0);s.Write(b,0,b.Length);},
    o=>{r=Follow(new LineReader(o,ssh.Touch),pr,
     ph=>ph=="stop"?s0+span*0.02:ph=="swap"?s0+span*0.12:ph=="start"?s0+span*0.15:ph=="clean"?s0+span*0.35:s0,
     (run,name)=>{pr.Quiet(ProgressForm.Plain,"Deleted • "+name);pr.State("Deleted "+run.Files+(run.Total>0?" / "+run.Total:""),name);if(run.Total>0)pr.Progress(s0+span*(0.35+0.63*run.Files/run.Total));},
     run=>{if(run.Phase=="stop")pr.Progress(s0+span*(0.02+Math.Min(0.09,run.Beats*0.003)));else if(run.Phase=="start")pr.Progress(s0+span*(0.15+Math.Min(0.19,run.Beats*0.002)));});});
  }catch(Exception e){ex=e;}
  Conclude(pr,r,ex,"Uninstalled • MPC restarted");
 }

 public static void Resolve(string host,Leftover lo,bool recover,ProgressForm pr){
  var ssh=new Ssh();Run r=null;Exception ex=null;
  try{
   ssh.Run(host,"sh -s",Limits.Operation,s=>{var b=Script.Make(recover?"recover":"discard",lo.Stage,"","",0);s.Write(b,0,b.Length);},
    o=>{r=Follow(new LineReader(o,ssh.Touch),pr,ph=>ph=="stop"?10:ph=="swap"?40:ph=="start"?50:ph=="clean"?95:0,(run,n)=>{},
     run=>{if(run.Phase=="stop")pr.Progress(10+Math.Min(25,run.Beats*0.5));else if(run.Phase=="start")pr.Progress(50+Math.Min(40,run.Beats*0.4));});});
  }catch(Exception e){ex=e;}
  Conclude(pr,r,ex,recover?"Recovered • previous state restored":"Discarded • temporary files removed");
 }
 public static string SizeText(long kb){return kb<0?"—":kb<1024?kb.ToString(CultureInfo.InvariantCulture)+" KB":Mb(kb*1024.0);}
 public static string DateText(long t){return t<=0?"—":new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddSeconds(t).ToLocalTime().ToString("yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture);}
 public static string Mb(double b){return (b/1048576.0).ToString("0.0",CultureInfo.InvariantCulture)+" MB";}
}

class ManagerForm:Form{
 public static Icon AppIcon;
 readonly TextBox ip=new TextBox();readonly CheckBox auto=new CheckBox(),autosave=new CheckBox();
 readonly Label status=new Label(),summary=new Label(),zipInfo=new Label(),stripText=new Label();
 readonly ListView list=new ListView();readonly Panel strip=new Panel(),zipBar=new Panel();
 Button bInstall,bUpdate,bSave,bRestore,bUninstall,bSelect,bConnect,bRefresh;
 readonly WTimer timer=new WTimer();
 bool busy;string active="",last="",previousNotes="",lastError="";Inventory inv;
 Package pkg;string pkgPath;readonly HashSet<string> declined=new HashSet<string>();
 string mac="";   // MAC address of the last connected device, learnt from the ARP table

 T Put<T>(Control parent,T c,int x,int y,int w,int h,string t) where T:Control{c.SetBounds(x,y,w,h);c.Text=t;c.ForeColor=ForeColor;parent.Controls.Add(c);return c;}
 Button Btn(Control parent,string t,int x,int y,int w,Action a){
  var b=Put(parent,new Button(),x,y,w,38,t);b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderSize=0;b.BackColor=Theme.Panel;b.Cursor=Cursors.Hand;b.Click+=(s,e)=>a();return b;}

 ManagerForm(){
  Text="πMPC Manager 2";Font=new Font("Segoe UI",10);BackColor=Theme.Ink;ForeColor=Color.WhiteSmoke;ClientSize=new Size(930,630);
  StartPosition=FormStartPosition.CenterScreen;FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;AutoScaleMode=AutoScaleMode.Dpi;
  try{AppIcon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);}catch{}
  if(AppIcon==null)AppIcon=Icon.FromHandle(Theme.Logo(32).GetHicon());
  Icon=AppIcon;
  Controls.Add(new PictureBox{Image=Theme.Logo(44),Left=28,Top=18,Width=44,Height=44});
  Put(this,new Label(),84,18,420,44,"MPC  /  MANAGER").Font=new Font("Segoe UI",19,FontStyle.Bold);
  Put(this,new Label(),370,34,40,20,"V2").ForeColor=Color.Gray;
  Put(this,status,410,30,492,30,"Searching for the MPC…").TextAlign=ContentAlignment.TopRight;
  Put(this,ip,28,85,176,28,"");ip.BackColor=Color.FromArgb(31,35,41);ip.BorderStyle=BorderStyle.FixedSingle;
  bConnect=Btn(this,"Connect",216,79,128,()=>Connect(ip.Text.Trim(),true));
  Put(this,auto,362,80,200,36,"Auto-detect");auto.Checked=true;auto.CheckedChanged+=(s,e)=>Save();
  bRefresh=Btn(this,"Refresh",758,79,144,()=>Connect(active==""?ip.Text.Trim():active,true));
  Put(this,summary,28,140,874,24,"INVENTORY    /    Waiting for connection").ForeColor=Color.LightSteelBlue;
  strip.SetBounds(28,168,874,40);strip.BackColor=Color.FromArgb(61,52,32);strip.Visible=false;Controls.Add(strip);
  Put(strip,stripText,12,10,600,22,"").ForeColor=Color.Khaki;
  var rec=Btn(strip,"Recover",624,4,118,()=>Resolve(true));rec.Height=32;rec.BackColor=Color.FromArgb(90,78,48);
  var dis=Btn(strip,"Discard",750,4,118,()=>Resolve(false));dis.Height=32;dis.BackColor=Color.FromArgb(90,78,48);
  list.SetBounds(28,172,874,296);list.View=View.Details;list.FullRowSelect=true;list.MultiSelect=false;list.HideSelection=false;
  list.BackColor=Theme.Panel;list.ForeColor=ForeColor;list.BorderStyle=BorderStyle.None;list.Sorting=SortOrder.Ascending;
  list.Columns.Add("App or plugin",230);list.Columns.Add("Version",80);list.Columns.Add("Location",335);
  list.Columns.Add("Size",85,HorizontalAlignment.Right);list.Columns.Add("Date",125);   // 2.1: shown as App, Version, Size, Date, Location
  list.Columns[3].DisplayIndex=2;list.Columns[4].DisplayIndex=3;
  list.SelectedIndexChanged+=(s,e)=>UpdateButtons();Controls.Add(list);
  zipBar.SetBounds(28,482,874,64);zipBar.BackColor=Theme.Panel;Controls.Add(zipBar);
  bSelect=Btn(zipBar,"Select ZIP…",12,13,126,SelectZip);bSelect.BackColor=Color.FromArgb(52,58,68);
  Put(zipBar,zipInfo,150,6,290,54,"No ZIP selected").Font=new Font("Segoe UI",9.5f);zipInfo.ForeColor=Color.Gray;
  bInstall=Btn(zipBar,"Install",448,13,110,()=>InstallOrUpdate(false,pkg,pkgPath));
  bUpdate=Btn(zipBar,"Update",566,13,196,()=>InstallOrUpdate(false,pkg,pkgPath));
  Put(zipBar,autosave,772,20,100,24,"Autosave");autosave.Checked=true;autosave.CheckedChanged+=(s,e)=>Save();
  bSave=Btn(this,"Save an app",28,562,150,SaveApp);
  bRestore=Btn(this,"Restore from ZIP…",190,562,170,Restore);
  bUninstall=Btn(this,"Uninstall",372,562,130,Uninstall);
  Btn(this,"Log",771,562,131,()=>{Paths.Ensure();if(!File.Exists(Paths.LogFile))File.WriteAllText(Paths.LogFile,"");Process.Start("notepad.exe","\""+Paths.LogFile+"\"");});
  try{var l=File.ReadAllLines(Paths.Settings);last=l.Length>0?l[0]:"";auto.Checked=l.Length<2||l[1]!="0";autosave.Checked=l.Length<3||l[2]!="0";mac=l.Length>3?l[3]:"";}catch{}
  ip.Text=last;
  timer.Interval=30000;timer.Tick+=(s,e)=>{if(auto.Checked&&!busy&&!ip.Focused)Connect("",false);};
  Shown+=(s,e)=>{timer.Start();UpdateButtons();if(auto.Checked)Connect("",false);else status.Text="Manual mode";};
  FormClosing+=(s,e)=>{if(busy){e.Cancel=true;status.Text="Operation in progress…";}};
 }
 void Save(){try{Paths.Ensure();File.WriteAllLines(Paths.Settings,new[]{last,auto.Checked?"1":"0",autosave.Checked?"1":"0",mac});}catch{}}
 void Warn(string m){MessageBox.Show(this,m,"πMPC Manager 2",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
 static string Arp(){
  var si=new ProcessStartInfo("arp.exe","-a"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
  try{using(var p=Process.Start(si)){var o=p.StandardOutput.ReadToEnd();p.WaitForExit(5000);return o;}}catch{return "";}
 }

 // Connects to a device: auto-detect (host == "") finds the last device by its MAC address, then tries the last address.
 async void Connect(string host,bool manual){
  if(busy)return;busy=true;UpdateButtons();string prev=active;
  try{
   if(active=="")status.Text=host==""?"Searching for the MPC…":"Connecting to "+host+"…";
   var targets=new List<string>();
   if(host==""){
    if(Regex.IsMatch(mac,"^[0-9a-f]{2}(-[0-9a-f]{2}){5}$"))foreach(Match m in Regex.Matches(await Task.Run(()=>Arp()),@"(?im)([0-9.]+)\s+"+mac+@"\s"))targets.Add(m.Groups[1].Value);
    if(last!="")targets.Add(last);
    if(targets.Count==0)throw new Exception("No device known yet • type its address and click Connect");
   }else targets.Add(Ssh.CheckHost(host));
   Inventory found=null;string at=null;Exception err=null;string untrusted=null;
   foreach(var h in targets.Distinct()){
    try{found=await Task.Run(()=>Device.List(h));at=h;break;}
    catch(TrustNeeded){untrusted=untrusted??h;}
    catch(Exception e){err=e;}
   }
   if(found==null&&untrusted!=null){
    var keys=await Task.Run(()=>Ssh.Probe(untrusted));
    if(keys.Count==0)throw new Exception("No SSH access on "+untrusted);
    string fp=String.Join("\n",keys.Select(k=>Ssh.Fingerprint(k)));
    if(!manual&&declined.Contains(fp))throw new Exception("Device not trusted • "+untrusted);
    var answer=MessageBox.Show(this,"Unknown device key at "+untrusted+"\n\n"+fp+"\n\nCompare this fingerprint with the one of your device the first time.\nA device whose key changes is never accepted silently.\n\nTrust this device?","πMPC Manager 2 • New device",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2);
    if(answer!=DialogResult.Yes){declined.Add(fp);throw new Exception("Device not trusted • "+untrusted);}
    Ssh.Trust(keys);Journal.Write("Device trusted • "+untrusted+" • "+fp.Replace("\n"," / "));
    found=await Task.Run(()=>Device.List(untrusted));at=untrusted;
   }
   if(found==null)throw err??new Exception("Device not found");
   inv=found;active=last=at;if(!ip.Focused||host!="")ip.Text=last;
   var seen=Regex.Match(await Task.Run(()=>Arp()),@"(?im)^\s*"+Regex.Escape(at)+@"\s+([0-9a-f]{2}(-[0-9a-f]{2}){5})\s");if(seen.Success)mac=seen.Groups[1].Value.ToLowerInvariant();
   Save();
   string old=list.SelectedItems.Count==0?"":list.SelectedItems[0].SubItems[2].Text;
   list.BeginUpdate();list.Items.Clear();
   foreach(var r in inv.Rows){var it=list.Items.Add(new ListViewItem(new[]{r.Name,r.Version,r.Location,Ops.SizeText(r.SizeKb),Ops.DateText(r.Date)}));if(r.Location==old)it.Selected=true;}
   list.EndUpdate();
   status.Text="●   "+inv.Host+" • "+inv.Arch+(inv.Mpc?"":" • no MPC")+"     /     "+active;status.ForeColor=Color.Aquamarine;
   summary.Text="INVENTORY    /    "+list.Items.Count+" items";summary.ForeColor=Color.LightSteelBlue;
   string current=String.Join(Environment.NewLine,inv.Notes);
   if(current.Length>0&&(current!=previousNotes||active!=prev))Journal.Write(current);
   previousNotes=current;
   if(inv.Pending.Count>0){summary.Text+="    •    "+inv.Pending.Count+" interrupted operation"+(inv.Pending.Count>1?"s":"")+" found";summary.ForeColor=Color.Khaki;}
   else if(inv.Notes.Count>0)summary.Text+="    •    "+inv.Notes.Last().Split('•')[0].Trim();
   lastError="";
   if(active!=prev)Journal.Write("Connected • "+status.Text.Replace("●","").Trim());
  }catch(Exception e){
   active="";inv=null;status.ForeColor=Color.Salmon;status.Text=host==""?"MPC not found":"Device not reachable";list.Items.Clear();
   summary.Text="Offline   /   You can still inspect a ZIP";summary.ForeColor=Color.LightSteelBlue;
   if(manual||e.Message!=lastError)Journal.Write(e.Message);lastError=e.Message;if(manual)Warn(e.Message);}
  finally{busy=false;UpdateButtons();}
 }

 Row Installed(Package p){return inv==null||p==null?null:inv.Rows.FirstOrDefault(r=>r.Location==Device.Base+"/"+p.Folder);}
 string SelectedFolder(){
  if(list.SelectedItems.Count!=1)return null;var loc=list.SelectedItems[0].SubItems[2].Text;
  return loc.StartsWith(Device.Base+"/")&&loc.IndexOf('/',Device.Base.Length+1)<0?loc.Substring(Device.Base.Length+1):null;}

 void UpdateButtons(){
  bool on=inv!=null&&!busy;
  strip.Visible=inv!=null&&inv.Pending.Count>0;
  list.Top=strip.Visible?214:172;list.Height=strip.Visible?254:296;
  if(strip.Visible){var lo=inv.Pending[0];string what=lo.Op=="uninstall"?"uninstall":"installation or update";
   stripText.Text="⚠   Interrupted "+what+" • "+lo.Dest.Substring(lo.Dest.LastIndexOf('/')+1)+(inv.Pending.Count>1?"   (+"+(inv.Pending.Count-1)+" more)":"");}
  bool sel=SelectedFolder()!=null;
  Light(bSave,on&&sel,false);Light(bUninstall,on&&sel,false);Light(bRestore,!busy,false);bConnect.Enabled=bRefresh.Enabled=!busy;
  foreach(Control c in strip.Controls)if(c is Button)c.Enabled=on;
  bool fits=false;Row row=null;
  if(pkg==null){zipInfo.Text="No ZIP selected";zipInfo.ForeColor=Color.Gray;}
  else{
   row=Installed(pkg);fits=inv!=null&&pkg.Fits(inv.Arch);
   string bins=(pkg.Gen1?"Gen1":"")+(pkg.Gen1&&pkg.Gen2?" + ":"")+(pkg.Gen2?"Gen2":"");
   string second=inv==null?"Offline • connect a device to install":!fits?"No "+Package.ArchName(inv.Arch)+" binary for this device":row!=null?"Installed on this device: "+row.Version:"Not installed on this device";
   zipInfo.Text=pkg.Name+"  "+pkg.Version+"  •  "+pkg.Kind+"  •  "+pkg.Count+" files  •  "+bins+"\n"+second;
   zipInfo.ForeColor=inv!=null&&!fits?Color.Salmon:Color.WhiteSmoke;}
  Light(bInstall,on&&fits&&row==null,true);
  Light(bUpdate,on&&fits&&row!=null,true);
  bUpdate.Text=row==null||pkg==null?"Update":row.Version==pkg.Version?"Reinstall  "+pkg.Version:"Update  "+row.Version+" → "+pkg.Version;
  bSelect.Enabled=!busy;
 }
 static void Light(Button b,bool on,bool accent){b.Enabled=on;b.BackColor=on?(accent?Theme.Accent:Theme.Panel):Theme.Off;}

 Package Inspect(string file){
  try{return Package.Open(file);}catch(Exception e){Journal.Write("ZIP rejected • "+file+" • "+e.Message);Warn("ZIP rejected\n\n"+e.Message);return null;}}

 async void SelectZip(){
  if(busy)return;
  using(var d=new OpenFileDialog{Filter="ZIP archives|*.zip",RestoreDirectory=true,InitialDirectory=Environment.GetFolderPath(Environment.SpecialFolder.Desktop)}){
   if(d.ShowDialog(this)!=DialogResult.OK)return;
   busy=true;UpdateButtons();zipInfo.Text="Checking ZIP…";
   var file=d.FileName;var p=await Task.Run(()=>Inspect(file));busy=false;
   if(p!=null){pkg=p;pkgPath=file;Journal.Write("ZIP selected • "+p.Name+" "+p.Version+" • "+file);
    var row=Installed(p);if(row!=null)foreach(ListViewItem it in list.Items)if(it.SubItems[2].Text==row.Location){it.Selected=true;it.EnsureVisible();}}
   UpdateButtons();}
 }

 void Operate(string title,Action<ProgressForm> work){
  busy=true;UpdateButtons();
  try{using(var f=new ProgressForm(title,work))f.ShowDialog(this);}
  finally{busy=false;var a=active;active="";Connect(a==""?last:a,false);}
 }

 void InstallOrUpdate(bool restore,Package p,string path){
  if(busy||p==null||inv==null)return;
  if(!p.Fits(inv.Arch)){Warn("No "+Package.ArchName(inv.Arch)+" binary in this ZIP.");return;}
  var row=Installed(p);bool existing=row!=null;
  string verb=restore?"Restore":existing?(row.Version==p.Version?"Reinstall":"Update"):"Installation";
  string msg=p.Name+"   •   "+p.Version+"   /   "+p.Kind+"\n"+p.Count+" files for "+Package.ArchName(inv.Arch)+"\n\n"+Device.Base+"/"+p.Folder+"\n\n"+
   "Device: "+inv.Host+"   •   "+active+"\n"+
   (existing?"Installed version "+row.Version+" will be replaced entirely by the ZIP content.\nAutosave: "+(autosave.Checked?"ON • the installed version is saved first.":"OFF • the installed version is not saved.")+"\nUser presets in Plugin Presets are kept.\n":"")+
   "MPC will be stopped and restarted automatically. Save your project before continuing.\nIf anything fails, everything placed is removed and the previous state is restored.\nOnly use a trusted source.\n\n"+
   (restore?"Restore":existing?"Update":"Install")+" this plugin and restart MPC?";
  if(MessageBox.Show(this,msg,"ZIP check",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
  string host=active;bool save=autosave.Checked;
  string title=(restore?"Restore":existing?"Update":"Install")+"  /  "+p.Name+" "+(existing&&row.Version!=p.Version?row.Version+" → ":"")+p.Version;
  Operate(title,pr=>Ops.Install(host,path,p,existing,save,verb,pr));
 }

 async void Restore(){
  if(busy)return;
  if(inv==null){Warn("Connect a device to restore a backup.");return;}
  Paths.Ensure();
  using(var d=new OpenFileDialog{Filter="ZIP archives|*.zip",InitialDirectory=Paths.Backups}){
   if(d.ShowDialog(this)!=DialogResult.OK)return;
   var file=d.FileName;busy=true;UpdateButtons();var p=await Task.Run(()=>Inspect(file));busy=false;UpdateButtons();
   if(p!=null)InstallOrUpdate(true,p,file);}
 }

 void SaveApp(){
  var folder=SelectedFolder();if(busy||inv==null||folder==null)return;string host=active;
  Operate("Save an app  /  "+folder,pr=>{var z=Ops.Backup(host,folder,pr,0,100);pr.Finish(true,"Saved • "+folder,z);});
 }

 void Uninstall(){
  var folder=SelectedFolder();if(busy||inv==null||folder==null)return;
  var item=list.SelectedItems[0];
  string msg=item.SubItems[0].Text+"   •   "+item.SubItems[1].Text+"\n"+Device.Base+"/"+folder+"\n\nDevice: "+inv.Host+"   •   "+active+"\n"+
   "Autosave: "+(autosave.Checked?"ON • the app is saved first.":"OFF • the app is not saved.")+"\n"+
   "User presets in Plugin Presets are kept.\nMPC will be stopped and restarted automatically. Save your project before continuing.\nIf anything fails, the app is put back.\n\nUninstall this app and restart MPC?";
  if(MessageBox.Show(this,msg,"Uninstall",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
  string host=active;bool save=autosave.Checked;
  Operate("Uninstall  /  "+item.SubItems[0].Text+" "+item.SubItems[1].Text,pr=>Ops.Uninstall(host,folder,save,pr));
 }

 void Resolve(bool recover){
  if(busy||inv==null||inv.Pending.Count==0)return;
  var lo=inv.Pending[0];string name=lo.Dest.Substring(lo.Dest.LastIndexOf('/')+1);
  string msg=recover?"Recover puts back the state from before the interrupted "+lo.Op+" of "+name+".":"Discard keeps the current state of "+name+", finishes the interrupted "+lo.Op+" and removes the temporary files.";
  msg+="\n\n"+lo.Stage+"\nMPC is restarted if needed.\n\nContinue?";
  if(MessageBox.Show(this,msg,recover?"Recover":"Discard",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
  string host=active;
  Operate((recover?"Recover":"Discard")+"  /  "+name,pr=>Ops.Resolve(host,lo,recover,pr));
 }

 [STAThread]static void Main(){Paths.Migrate();Application.EnableVisualStyles();Application.Run(new ManagerForm());}
}
