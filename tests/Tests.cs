// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.Serialization;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using App=MusicFreeMiniApp;
class Tests{
 sealed class Probe:System.Windows.Forms.Form{
    internal int changes,flags;
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct Pos{public IntPtr window,after;public int x,y,w,h,flags;}
    protected override void WndProc(ref System.Windows.Forms.Message m){
        if(m.Msg==0x0046 && m.LParam!=IntPtr.Zero){
            changes++;
            flags=((Pos)System.Runtime.InteropServices.Marshal.PtrToStructure(m.LParam,typeof(Pos))).flags;
        }
        base.WndProc(ref m);
    }
 }
 static void TestRelease(){
    using(var w=new Probe()){
        w.StartPosition=System.Windows.Forms.FormStartPosition.Manual;
        w.FormBorderStyle=System.Windows.Forms.FormBorderStyle.None;
        w.Bounds=new System.Drawing.Rectangle(250,150,420,120);
        IntPtr h=w.Handle;
        w.changes=0;
        Check(App.MoveIfNeeded(h,w.Left,w.Top)&&w.changes==0,"Release: zero native moves at final coordinates");
        Check(App.MoveIfNeeded(h,300,0)&&w.changes==1 && (w.flags&0x15)==0x15,"Dock: keep Z order, no activation, no resize");
        for(int i=1;i<=25;i++){
            if(!App.MoveIfNeeded(h,300+i,i)||(w.flags&0x15)!=0x15)throw new Exception("Drag changed Z order");
            int n=w.changes;
            if(!App.MoveIfNeeded(h,300+i,i)||w.changes!=n)throw new Exception("Duplicate final move");
        }
        Check(w.Left==325 && w.Top==25 && !w.Visible,"25 move/release cycles on hidden WinForms window");
    }
 }

 static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS  "+label);}
 static void TestSetup(){
    string root=Path.Combine(Path.GetTempPath(),"MiniDock 测试 & test "+Guid.NewGuid().ToString("N"));
    string home=Path.Combine(root,"MiniDock");
    string[] folders={Path.Combine(root,"Desktop"),Path.Combine(root,"Programs")};
    string exe=Path.Combine(home,MiniSetup.Helper);
    string player=Path.Combine(root,"MusicFree.exe");
    string original=Path.Combine(folders[0],"MusicFree.lnk");
    string extra=Path.Combine(folders[1],"MusicFree MiniDock.lnk");
    string foreign=Path.Combine(folders[1],"MusicFree.lnk");
    string source=typeof(Tests).Assembly.Location;
    foreach(string f in folders)Directory.CreateDirectory(f);
    try{
        File.Copy(source,player);
        Check(!MiniSetup.Valid(player),"Reject unrelated executable named MusicFree.exe");
        Check(MiniSetup.Find("saved",new[]{"live"},p=>true)=="saved","Reuse saved player");
        Check(MiniSetup.Find("missing",new[]{"live","shortcut"},p=>p!="missing")=="live","Rediscover moved player");
        Check(MiniSetup.Find(null,new string[0],p=>false)==null,"Missing portable player");
        MiniSetup.Shortcut(original,player,null);
        MiniSetup.Shortcut(foreign,source,null);
        Check(MiniSetup.Install(source,home,player,folders)==2,"Install into user directory");
        Check(MiniSetup.Same(MiniSetup.Shortcut(original,null,null),exe) &&
              MiniSetup.Same(MiniSetup.Shortcut(extra,null,null),exe),"Link existing and new entry");
        Check(MiniSetup.Same(MiniSetup.Shortcut(foreign,null,null),source),"Leave unrelated shortcut alone");
        Check(MiniSetup.Install(source,home,player,folders)==2 &&
            Directory.GetFiles(folders[0]).Length==1,"Repeat without duplicate shortcuts");
        MiniSetup.Uninstall(home,folders);
        Check(!File.Exists(extra)&&!File.Exists(exe)&&File.Exists(player)&&
              MiniSetup.Same(MiniSetup.Shortcut(original,null,null),player),"Uninstall restores player shortcut");
    }finally{
        foreach(string path in new[]{original,extra,foreign,player,exe,Path.Combine(home,"player.txt"),
            Path.Combine(home,"link0.txt"),Path.Combine(home,"link1.txt")}) if(File.Exists(path)) File.Delete(path);
        foreach(string path in new[]{folders[0],folders[1],home,root})
            if(Directory.Exists(path)&&Directory.GetFileSystemEntries(path).Length==0)Directory.Delete(path);
    }
 }
 [STAThread] static int Main(string[] args){
 try{
 if(args.Length==1 && args[0]=="--detect"){
    string detected=MiniSetup.Detect();
    Console.WriteLine(detected ?? "No player detected");
    return detected!=null?0:1;
 }
 TestSetup();
 TestRelease();
 var payload=System.Text.Encoding.UTF8.GetBytes("歌词");
 using(var ms=new System.IO.MemoryStream(payload)){
   Check(App.LyricService.ReadLimitedUtf8(ms,payload.Length)=="歌词","UTF-8 exact byte limit");
   ms.Position=0;
   bool rejected=false;
   try{App.LyricService.ReadLimitedUtf8(ms,payload.Length-1);}catch(System.IO.InvalidDataException){rejected=true;}
   Check(rejected,"Reject oversized response");
 }
 var t=typeof(App); const BindingFlags inst=BindingFlags.Instance|BindingFlags.NonPublic,stat=BindingFlags.Static|BindingFlags.NonPublic;
 var app=FormatterServices.GetUninitializedObject(t);
 t.GetField("clock",inst).SetValue(app,Stopwatch.StartNew());
 var parse=t.GetMethod("MainSongKey",stat);
 var match=t.GetMethod("MatchesMedia",stat);
 foreach(string raw in new[]{"测试歌曲","【Hi-Res】《测试歌曲》 - 歌手 - 原版"}){
 string label=raw+" - 测试歌手";
 string clean=App.LyricService.CleanDisplayTitle(raw);
 t.GetField("rawSongTitle",inst).SetValue(app,raw);
 t.GetField("songTitle",inst).SetValue(app,clean);
 t.GetField("currentArtist",inst).SetValue(app,"测试歌手");
 var st=new App.Stamp{Key=label,Seconds=72.0,Playing=true};
 var can=t.GetMethod("CanContinueStamp",inst);
 Check((string)parse.Invoke(null,new object[]{label})==raw+"|测试歌手","Main key "+raw.Length);
 Check((bool)can.Invoke(app,new object[]{st}) && st.Now(3.25)==75.25,"Warm start "+raw.Length);
 st.Playing=false;Check(st.Now(3.25)==72.0,"Paused "+raw.Length);
 st.Key="Other";Check(!(bool)can.Invoke(app,new object[]{st}),"Reject stale timing "+raw.Length);
 Check((bool)match.Invoke(null,new object[]{"测试歌曲",raw}),"Match source title "+raw.Length);
 }
 var q=new App.SeekQueue();var sent=new List<int>();var done=new List<int>();
 var first=new TaskCompletionSource<bool>();
 q.Submit(()=>{sent.Add(1);return first.Task;},ok=>done.Add(1));
 q.Submit(()=>{sent.Add(2);return Task.FromResult(true);},ok=>done.Add(2));
 q.Submit(()=>{sent.Add(3);return Task.FromResult(false);},ok=>done.Add(ok?3:-3));
 Check(sent.Count==1,"One in flight");first.SetResult(true);
 Check(string.Join(",",sent)=="1,3" && string.Join(",",done)=="-3","Latest wins and rejection callback");
 var next=new TaskCompletionSource<bool>();q.Submit(()=>next.Task,ok=>done.Add(4));
 q.Submit(()=>Task.FromResult(true),ok=>done.Add(5));q.Clear();next.SetResult(true);
 Check(done.Count==1,"Cancel stale replies after song change");
 q.Submit(()=>{throw new Exception("mock");},ok=>done.Add(ok?6:-6));
 Check(done[1]==-6,"Failure reported");
 var lyrics=App.LyricService.ParseLyrics("[5000,1500]<0,300,0>甲<300,1000,0>乙<1300,200,0>丙\n[6500,300]<0,300,0>丁");
 Check(lyrics.Count==2 && lyrics.Values[0].Starts[2]==6.3,"Word timestamps");
 return 0;
 }catch(Exception e){Console.Error.WriteLine(e);return 1;}
 }
}
