// πMPC Manager 2 - engine: SSH through Windows OpenSSH, ZIP checks, tar streams.
// C# 5 (compiler shipped with .NET Framework 4).
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Diagnostics;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Web.Script.Serialization;
using D=System.Collections.Generic.Dictionary<string,object>;

class TrustNeeded:Exception{public TrustNeeded(string m):base(m){}}

static class Paths{
 public static readonly string Data=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PiMPCManager");
 public static readonly string Docs=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"PiMPCManager");
 public static string Backups{get{return Path.Combine(Docs,"Backups");}}
 public static string LogFile{get{return Path.Combine(Docs,"Log.txt");}}
 public static string Settings{get{return Path.Combine(Data,"settings.ini");}}
 public static string KnownHosts{get{return Path.Combine(Data,"known_hosts");}}
 public static string Pending{get{return Path.Combine(Data,"pending_hosts");}}
 // One-time move of the folders used before the rename (PiForceManager).
 public static void Migrate(){
  foreach(var pair in new[]{new[]{Data,Path.Combine(Path.GetDirectoryName(Data),"PiForceManager")},new[]{Docs,Path.Combine(Path.GetDirectoryName(Docs),"PiForceManager")}})
   try{if(!Directory.Exists(pair[0])&&Directory.Exists(pair[1]))Directory.Move(pair[1],pair[0]);}catch{}
 }
 public static void Ensure(){Directory.CreateDirectory(Data);Directory.CreateDirectory(Docs);Directory.CreateDirectory(Backups);}
}

static class Limits{
 public const int Idle=120;          // seconds without any sign of life
 public const int Short=30;          // inventory, small commands
 public const int Backup=240;        // total for a backup
 public const int Operation=720;     // total for install, update, uninstall, recovery
}

// One ssh.exe process with an inactivity watchdog.
class Ssh{
 public static string Exe(){
  string w=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
  foreach(var p in new[]{Path.Combine(w,@"System32\OpenSSH\ssh.exe"),Path.Combine(w,@"Sysnative\OpenSSH\ssh.exe")})if(File.Exists(p))return p;
  foreach(var dir in (Environment.GetEnvironmentVariable("PATH")??"").Split(';')){
   try{var p=Path.Combine(dir.Trim(),"ssh.exe");if(File.Exists(p))return p;}catch{}}
  throw new Exception("OpenSSH Client missing • Settings › Apps › Optional features › OpenSSH Client");
 }
 static string Q(string p){return "\""+p.Replace("\\","/")+"\"";}
 static string Config(bool probe){
  Paths.Ensure();
  string file=Path.Combine(Paths.Data,probe?"ssh_probe_config":"ssh_config");
  var t="Host *\n User root\n BatchMode yes\n HostKeyAlias trusted-device\n UpdateHostKeys no\n ConnectTimeout 6\n ServerAliveInterval 15\n ServerAliveCountMax 8\n LogLevel ERROR\n"+
   (probe?" StrictHostKeyChecking accept-new\n UserKnownHostsFile "+Q(Paths.Pending)+"\n":" StrictHostKeyChecking yes\n UserKnownHostsFile "+Q(Paths.KnownHosts)+"\n");
  File.WriteAllText(file,t,new UTF8Encoding(false));
  if(!File.Exists(Paths.KnownHosts))File.WriteAllText(Paths.KnownHosts,"");
  return file;
 }
 public static string CheckHost(string host){
  host=(host??"").Trim();
  if(!Regex.IsMatch(host,@"^[A-Za-z0-9][A-Za-z0-9.\-]{0,252}$"))throw new Exception("Invalid address");
  return host;
 }

 Process p;long last;string reason;readonly StringBuilder err=new StringBuilder();
 public void Touch(){Interlocked.Exchange(ref last,DateTime.UtcNow.Ticks);}

 // Runs a remote command. write fills stdin (then closed), read consumes stdout.
 public void Run(string host,string command,int total,Action<Stream> write,Action<Stream> read,bool probe=false){
  var si=new ProcessStartInfo(Exe(),"-F "+"\""+Config(probe)+"\""+" -T "+CheckHost(host)+" \""+command+"\""){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
  p=Process.Start(si);Touch();
  p.ErrorDataReceived+=(s,e)=>{if(e.Data!=null)lock(err)err.AppendLine(e.Data);};p.BeginErrorReadLine();
  var started=DateTime.UtcNow;bool over=false;
  var dog=new Thread(()=>{
   while(!over){Thread.Sleep(500);
    if((DateTime.UtcNow-new DateTime(Interlocked.Read(ref last))).TotalSeconds>Limits.Idle)reason="No response for "+Limits.Idle+" s";
    else if((DateTime.UtcNow-started).TotalSeconds>total)reason="Time limit of "+total+" s reached";
    if(reason!=null){try{p.Kill();}catch{}return;}}});
  dog.IsBackground=true;dog.Start();
  Exception wex=null;
  var writer=new Thread(()=>{try{var s=p.StandardInput.BaseStream;if(write!=null)write(s);s.Flush();s.Close();}catch(Exception e){wex=e;try{p.StandardInput.Close();}catch{}}});
  writer.IsBackground=true;writer.Start();
  try{
   var o=p.StandardOutput.BaseStream;
   if(read!=null)read(o);
   var sink=new byte[4096];while(o.Read(sink,0,sink.Length)>0)Touch();
   p.WaitForExit();writer.Join(2000);
  }catch(Exception){
   if(reason!=null)throw new Exception(reason);
   throw;}
  finally{over=true;try{if(!p.HasExited)p.Kill();}catch{}}
  if(reason!=null)throw new Exception(reason);
  if(p.ExitCode==255){
   string e;lock(err)e=err.ToString().Trim();
   if(probe)return;
   if(Regex.IsMatch(e,"Host key verification failed|IDENTIFICATION HAS CHANGED|host key is known|No .* host key",RegexOptions.IgnoreCase))throw new TrustNeeded(e);
   if(Regex.IsMatch(e,"Permission denied",RegexOptions.IgnoreCase))throw new Exception("SSH login refused on "+host+" (root access required)");
   if(Regex.IsMatch(e,"timed out|refused|unreachable|No route|Could not resolve",RegexOptions.IgnoreCase))throw new Exception("No SSH access on "+host);
   throw new Exception(e.Length>0?e:"SSH connection failed");
  }
 }
 public string Errors(){lock(err)return err.ToString().Trim();}
 public int ExitCode{get{return p.ExitCode;}}

 // Collects the device key without logging in, for the trust dialog.
 public static List<string> Probe(string host){
  Paths.Ensure();File.WriteAllText(Paths.Pending,"");
  try{new Ssh().Run(host,"true",Limits.Short,null,null,true);}catch{}
  return File.ReadAllLines(Paths.Pending).Where(l=>l.Trim().Length>0&&!l.StartsWith("#")).ToList();
 }
 public static string Fingerprint(string line){
  var f=line.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
  using(var h=SHA256.Create())return f[1].ToUpperInvariant().Replace("SSH-","")+"   SHA256:"+Convert.ToBase64String(h.ComputeHash(Convert.FromBase64String(f[2]))).TrimEnd('=');
 }
 public static void Trust(List<string> lines){File.AppendAllText(Paths.KnownHosts,String.Join("\n",lines)+"\n");}
}

// Reads text lines from a byte stream (UTF-8) without over-reading.
class LineReader{
 readonly Stream s;readonly Action touch;readonly byte[] buf=new byte[8192];int pos,len;
 public LineReader(Stream s,Action touch){this.s=s;this.touch=touch;}
 public string ReadLine(){
  var ms=new MemoryStream();
  while(true){
   if(pos>=len){len=s.Read(buf,0,buf.Length);pos=0;if(len<=0){len=0;return ms.Length>0?Encoding.UTF8.GetString(ms.ToArray()):null;}touch();}
   byte b=buf[pos++];if(b==10)return Encoding.UTF8.GetString(ms.ToArray()).TrimEnd('\r');ms.WriteByte(b);}
 }
 public int ReadRest(byte[] dst,int off,int count){
  if(pos<len){int n=Math.Min(count,len-pos);Buffer.BlockCopy(buf,pos,dst,off,n);pos+=n;return n;}
  int r=s.Read(dst,off,count);if(r>0)touch();return r;}
}

static class Script{
 static string body;
 public static string Body{get{
  if(body==null)using(var st=typeof(Script).Assembly.GetManifestResourceStream("force-script.sh"))using(var r=new StreamReader(st,Encoding.UTF8))body=r.ReadToEnd().Replace("\r","");
  return body;}}
 public static string Q(string v){return "'"+(v??"").Replace("'","'\\''")+"'";}
 public static byte[] Make(string op,string stage,string dest,string folder,long bytes){
  var h="OP="+Q(op)+"\nS="+Q(stage)+"\nD="+Q(dest)+"\nF="+Q(folder)+"\nBYTES="+bytes+"\n";
  return new UTF8Encoding(false).GetBytes(h+Body);
 }
 public static string NewStage(){return "/sdcard/.fm2-"+Guid.NewGuid().ToString("N");}
}

class Row{public string Name,Version,Location;public long SizeKb=-1,Date;}   // 2.1: folder size (KB) and modification time (Unix seconds)
class Leftover{public string Stage,Op,Dest;}
class Inventory{
 public string Host,Arch;public bool Mpc;public List<Row> Rows=new List<Row>();public List<Leftover> Pending=new List<Leftover>();
 public List<string> Notes=new List<string>();
}

static class Device{
 public const string Base="/sdcard/VST2 Plugins";

 public static Inventory List(string host){
  var ms=new MemoryStream();var ssh=new Ssh();
  ssh.Run(host,"sh -s",Limits.Short,s=>{var b=Script.Make("inventory","","","",0);s.Write(b,0,b.Length);},o=>o.CopyTo(ms));
  var f=Encoding.UTF8.GetString(ms.ToArray()).Split('\0');
  var inv=new Inventory();var js=new JavaScriptSerializer();
  for(int i=0;i<f.Length;){
   string k=f[i];
   if(k=="H"&&i+3<f.Length){inv.Host=f[i+1];inv.Arch=f[i+2];inv.Mpc=f[i+3]=="1";i+=4;}
   else if(k=="L"&&i+3<f.Length){inv.Pending.Add(new Leftover{Stage=f[i+1],Op=f[i+2],Dest=f[i+3]});i+=4;}
   else if(k=="C"&&i+1<f.Length){inv.Notes.Add("Temporary files cleaned up • "+f[i+1]);i+=2;}
   else if(k=="X"&&i+1<f.Length){inv.Notes.Add("Cleanup incomplete • "+f[i+1]);i+=2;}
   else if(k=="V"&&i+1<f.Length){inv.Notes.Add("Version 1 temporary folder left untouched • "+f[i+1]);i+=2;}
   else if(k=="A"&&i+4<f.Length){
    string d=f[i+1],m=f[i+2],name=null,ver=null;long kb,dt;
    if(!long.TryParse(f[i+3],NumberStyles.Integer,CultureInfo.InvariantCulture,out kb))kb=-1;
    if(!long.TryParse(f[i+4],NumberStyles.Integer,CultureInfo.InvariantCulture,out dt))dt=0;
    i+=5;
    try{var j=js.Deserialize<D>(m);object v;if(j.TryGetValue("name",out v))name=Convert.ToString(v);if(j.TryGetValue("version",out v))ver=Convert.ToString(v);}
    catch{foreach(Match x in Regex.Matches(m,@"^ADDIN_(NAME|VERSION)=(.*)$",RegexOptions.Multiline)){var val=x.Groups[2].Value.Trim().Trim('"');if(x.Groups[1].Value=="NAME")name=val;else ver=val;}}
    inv.Rows.Add(new Row{Name=String.IsNullOrEmpty(name)?d.Substring(d.LastIndexOf('/')+1):name,Version=String.IsNullOrEmpty(ver)?"—":ver,Location=d,SizeKb=kb,Date=dt});}
   else i++;
  }
  if(inv.Host==null)throw new Exception("Unexpected answer from the device");
  return inv;
 }
}

// A checked package, ready to upload.
class Package{
 public string Name,Version,Folder,Kind,Digest;public int Count;
 public bool Gen1,Gen2;
 public SortedDictionary<string,byte[]> Files=new SortedDictionary<string,byte[]>(StringComparer.Ordinal);

 static void Check(bool ok,string m){if(!ok)throw new Exception(m);}
 static string Safe(string s){
  Check(!String.IsNullOrEmpty(s)&&s.Length<1024&&!s.Contains("\\")&&!Regex.IsMatch(s,"[\\x00-\\x1f]")&&s.Split('/').All(x=>x!=""&&x!="."&&x!=".."),"Invalid path");
  return s;}
 static string Leaf(string s){Check(!Safe(s).Contains("/")&&!s.StartsWith(".")&&!s.StartsWith("-"),"Invalid folder name");return s;}
 static string Hex(byte[] b){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(b)).Replace("-","").ToLowerInvariant();}
 static string Str(D d,string k){object v;return d.TryGetValue(k,out v)&&v!=null?Convert.ToString(v,System.Globalization.CultureInfo.InvariantCulture):null;}

 static Dictionary<string,byte[]> ReadZip(string path){
  var files=new Dictionary<string,byte[]>(StringComparer.Ordinal);var seen=new HashSet<string>();long size=0;
  using(var z=ZipFile.OpenRead(path)){
   Check(z.Entries.Count<20000,"Archive too large");
   foreach(var e in z.Entries){
    string n=e.FullName.Replace('\\','/').TrimEnd('/');if(n.Length==0)continue;Safe(n);
    Check(((e.ExternalAttributes>>16)&0xF000)!=0xA000&&seen.Add(n.ToLowerInvariant()),"Link or duplicate");
    if(e.FullName.EndsWith("/"))continue;
    size+=e.Length;Check(size<300000000,"Archive too large");
    using(var s=e.Open()){var ms=new MemoryStream();s.CopyTo(ms);files[n]=ms.ToArray();}
   }}
  return files;
 }
 static bool Elf(byte[] b,bool gen2){
  if(b==null||b.Length<20||b[0]!=0x7f||b[1]!='E'||b[2]!='L'||b[3]!='F'||b[5]!=1||b[16]!=3||b[17]!=0)return false;
  return gen2?b[4]==2&&b[18]==0xB7&&b[19]==0:b[4]==1&&b[18]==0x28&&b[19]==0;
 }

 public static Package Open(string path){
  var js=new JavaScriptSerializer();var f=ReadZip(path);var pk=new Package();
  var roots=f.Keys.Where(k=>k.Split('/').Last()=="mpc-plugin.json"&&!("/"+k).Contains("/portable/")).Select(k=>k.Substring(0,k.Length-15)).ToList();
  D meta;
  if(roots.Count>0&&!f.ContainsKey(roots[0]+"plugin.json")&&Str(js.Deserialize<D>(Encoding.UTF8.GetString(f[roots[0]+"mpc-plugin.json"])),"layout")=="portable"){
   Check(roots.Count==1,"Multiple manifests");
   string r=roots[0];var m=js.Deserialize<D>(Encoding.UTF8.GetString(f[r+"mpc-plugin.json"]));
   Check(Str(m,"arch")=="armv7"&&Str(m,"schema")=="1","Incompatible architecture or schema");
   string folder=Leaf(Str(m,"skin")),so=Leaf(Str(m,"so"));
   Check(Str(m,"folder")=="portable/"+folder,"Inconsistent portable folder");
   if(f.ContainsKey(r+"SHA256SUMS")){
    var hashes=new Dictionary<string,string>();
    foreach(var line in Encoding.UTF8.GetString(f[r+"SHA256SUMS"]).Split('\n')){
     var l=line.Trim();if(l.Length==0)continue;var parts=l.Split(new[]{' ','\t'},2,StringSplitOptions.RemoveEmptyEntries);
     string n=parts[1].Trim();if(n.StartsWith("*"))n=n.Substring(1);if(n.StartsWith("./"))n=n.Substring(2);hashes[r+n]=parts[0].ToLowerInvariant();}
    var actual=f.Where(kv=>kv.Key.StartsWith(r)&&kv.Key!=r+"SHA256SUMS").ToDictionary(kv=>kv.Key,kv=>Hex(kv.Value));
    Check(hashes.Count==actual.Count&&hashes.All(kv=>actual.ContainsKey(kv.Key)&&actual[kv.Key]==kv.Value),"SHA-256 check failed");}
   string prefix=r+Str(m,"folder")+"/";
   foreach(var kv in f)if(kv.Key.StartsWith(prefix))pk.Files[kv.Key.Substring(prefix.Length)]=kv.Value;
   Check(pk.Files.ContainsKey("plugin-meta.xml"),"plugin-meta.xml missing");
   var xml=pk.Files["plugin-meta.xml"];Check(xml.Length<200000&&!Encoding.UTF8.GetString(xml).Contains("<!"),"XML rejected");
   var doc=new System.Xml.XmlDocument{XmlResolver=null};doc.LoadXml(Encoding.UTF8.GetString(xml).TrimStart('\uFEFF'));var a=doc.DocumentElement;
   string uid=Str(m,"uid").ToLowerInvariant();if(uid.StartsWith("0x"))uid=uid.Substring(2);
   string xuid=a.GetAttribute("uid").ToLowerInvariant();if(xuid.StartsWith("0x"))xuid=xuid.Substring(2);
   Check(Regex.IsMatch(uid,"^[a-f0-9]{1,8}$")&&xuid==uid&&a.GetAttribute("file").Split('/').Last()==so,"Inconsistent ID or binary");
   var pj=new D();
   pj["name"]=Str(m,"name");pj["manufacturer"]=Str(m,"manufacturer");pj["uid"]="0x"+uid;pj["format"]="vst2";pj["kind"]=Str(m,"kind");
   pj["version"]=a.HasAttribute("version")?a.GetAttribute("version"):Str(m,"version");pj["category"]=a.GetAttribute("category");
   pj["numInputs"]=int.Parse(a.GetAttribute("numInputs"));pj["numOutputs"]=int.Parse(a.GetAttribute("numOutputs"));pj["file32"]=so;
   pk.Files["plugin.json"]=new UTF8Encoding(false).GetBytes(js.Serialize(pj));
   pk.Files["mpc-plugin.json"]=f[r+"mpc-plugin.json"];
   pk.Kind="MPC Catalog";pk.Version=Str(m,"version");pk.Folder=folder;meta=pj;
  }else{
   var keys=f.Keys.Where(k=>k.EndsWith("/plugin.json")&&k.Count(c=>c=='/')==1).ToList();
   Check(keys.Count==1,"Unrecognized format. Select a portable ARMv7 ZIP or a VST2 ZIP.");
   string folder=Leaf(keys[0].Split('/')[0]);
   foreach(var kv in f)if(kv.Key.StartsWith(folder+"/"))pk.Files[kv.Key.Substring(folder.Length+1)]=kv.Value;
   meta=js.Deserialize<D>(Encoding.UTF8.GetString(pk.Files["plugin.json"]));
   string ver=Str(meta,"version");
   if(pk.Files.ContainsKey("mpc-plugin.json")){try{var mm=js.Deserialize<D>(Encoding.UTF8.GetString(pk.Files["mpc-plugin.json"]));ver=Str(mm,"version")??ver;}catch{}}
   pk.Kind="VST2";pk.Version=ver;pk.Folder=folder;
  }
  Func<string,byte[]> bin=k=>{string v=Str(meta,k);if(v==null)return null;Safe(v);byte[] b;return pk.Files.TryGetValue(v,out b)?b:null;};
  bool has32=Str(meta,"file32")!=null,has64=Str(meta,"file64")!=null;
  pk.Gen1=Elf(has32?bin("file32"):(!has64?bin("file"):null),false);
  pk.Gen2=Elf(has64?bin("file64"):(!has32?bin("file"):null),true);
  Check(pk.Gen1||pk.Gen2,"No valid ARM binary (32-bit Gen1 or 64-bit Gen2) in this ZIP");
  pk.Name=Str(meta,"name")??pk.Folder;pk.Version=pk.Version??"—";pk.Count=pk.Files.Count;
  using(var h=SHA256.Create())using(var st=File.OpenRead(path))pk.Digest=BitConverter.ToString(h.ComputeHash(st)).Replace("-","");
  return pk;
 }
 public bool Fits(string arch){return arch=="aarch64"?Gen2:arch!=null&&arch.StartsWith("armv7")?Gen1:false;}
 public static string ArchName(string arch){return arch=="aarch64"?"Gen2 (64-bit)":arch!=null&&arch.StartsWith("armv7")?"Gen1 (32-bit)":(arch??"unknown")+" (unsupported)";}
}

// Minimal GNU tar writer and reader.
static class Tar{
 static void Octal(byte[] h,int off,int len,long v){var s=Convert.ToString(v,8).PadLeft(len-1,'0');Encoding.ASCII.GetBytes(s,0,s.Length,h,off);}
 static byte[] Header(byte[] name,long size,int mode,char type){
  var h=new byte[512];Buffer.BlockCopy(name,0,h,0,Math.Min(name.Length,100));
  Octal(h,100,8,mode);Octal(h,108,8,0);Octal(h,116,8,0);Octal(h,124,12,size);
  Octal(h,136,12,(long)(DateTime.UtcNow-new DateTime(1970,1,1)).TotalSeconds);
  for(int i=148;i<156;i++)h[i]=32;h[156]=(byte)type;Encoding.ASCII.GetBytes("ustar  \0",0,8,h,257);
  long sum=0;foreach(var b in h)sum+=b;var c=Convert.ToString(sum,8).PadLeft(6,'0');Encoding.ASCII.GetBytes(c,0,6,h,148);h[154]=0;h[155]=32;
  return h;
 }
 static long Pad(long n){return (512-n%512)%512;}
 public static List<KeyValuePair<byte[],byte[]>> Blocks(List<KeyValuePair<string,byte[]>> files,out long total){
  var list=new List<KeyValuePair<byte[],byte[]>>();total=0;
  foreach(var kv in files){
   var name=Encoding.UTF8.GetBytes(kv.Key);var head=new MemoryStream();
   if(name.Length>99){var ln=new byte[name.Length+1];Buffer.BlockCopy(name,0,ln,0,name.Length);
    head.Write(Header(Encoding.ASCII.GetBytes("././@LongLink"),ln.Length,420,'L'),0,512);head.Write(ln,0,ln.Length);head.Write(new byte[Pad(ln.Length)],0,(int)Pad(ln.Length));}
   head.Write(Header(name,kv.Value.Length,kv.Key.EndsWith(".so")?493:420,'0'),0,512);
   list.Add(new KeyValuePair<byte[],byte[]>(head.ToArray(),kv.Value));
   total+=head.Length+kv.Value.Length+Pad(kv.Value.Length);}
  total+=1024;return list;
 }
 public static void Write(Stream s,List<KeyValuePair<byte[],byte[]>> blocks,Action<long> sent){
  long done=0;
  foreach(var b in blocks){
   s.Write(b.Key,0,b.Key.Length);done+=b.Key.Length;
   for(int o=0;o<b.Value.Length;o+=65536){int n=Math.Min(65536,b.Value.Length-o);s.Write(b.Value,o,n);done+=n;sent(done);}
   int p=(int)Pad(b.Value.Length);if(p>0){s.Write(new byte[p],0,p);done+=p;}sent(done);}
  s.Write(new byte[1024],0,1024);done+=1024;sent(done);
 }
 static int Fill(Func<byte[],int,int,int> read,byte[] b,int n){int o=0;while(o<n){int r=read(b,o,n-o);if(r<=0)break;o+=r;}return o;}
 static string Cstr(byte[] h,int off,int len){int e=off;while(e<off+len&&h[e]!=0)e++;return Encoding.UTF8.GetString(h,off,e-off);}
 // Reads regular files; calls got(name,data,bytesSoFar). Rejects links.
 public static void Read(Func<byte[],int,int,int> read,Action<string,byte[],long> got){
  var h=new byte[512];string longName=null;long seen=0;
  while(true){
   if(Fill(read,h,512)<512)throw new Exception("Backup stream interrupted");seen+=512;
   if(h.All(b=>b==0))return;
   long size=Convert.ToInt64(Cstr(h,124,12).Trim().Length==0?"0":Cstr(h,124,12).Trim(),8);
   char type=(char)h[156];
   var data=new byte[size];if(Fill(read,data,(int)size)<size)throw new Exception("Backup stream interrupted");
   var pad=new byte[Pad(size)];Fill(read,pad,pad.Length);seen+=size+pad.Length;
   if(type=='L'){longName=Encoding.UTF8.GetString(data).TrimEnd('\0');continue;}
   if(type=='x'){var mx=Regex.Match(Encoding.UTF8.GetString(data),@"\d+ path=([^\n]*)\n");if(mx.Success)longName=mx.Groups[1].Value;continue;}
   if(type=='g')continue;
   string name=longName??Cstr(h,0,100);longName=null;
   string prefix=Cstr(h,345,155);if(prefix.Length>0&&Cstr(h,257,5)=="ustar")name=prefix+"/"+name;
   if(type=='5')continue;
   if(type!='0'&&type!='\0')throw new Exception("Backup impossible • link or special file: "+name);
   got(name,data,seen);
  }
 }
}
