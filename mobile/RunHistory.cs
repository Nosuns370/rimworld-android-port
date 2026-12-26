using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Globalization;
using Verse;

namespace PortMobile
{
    // Frame/tick deltas, not a second profiler. Freeze the last 30 complete seconds on "记录问题".
    internal static class RunHistory
    {
        struct Point {
            public int frames, ticks;
            public double duration, longest, work;
            public int protectedFrames, slowFrames, pausedFrames;
            public double gc;
        }
        static readonly Point[] ring=new Point[30];
        static int head, count, tick, gaps;
        static double longestGap;
        static double last, origin;
        static double gcStart;
        static Point current;
        static bool requested, recorded;
        static int stable;
        static int identity;
        static string Root => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,".."));
        static string Session => Path.Combine(Root,"launcher");
        static string BaseGame => AppContext.BaseDirectory;
        static string Normalize(string id) {
            string s=id.Trim().ToLowerInvariant();
            return s.EndsWith("_steam",StringComparison.Ordinal)?s.Substring(0,s.Length-6):s;
        }
        static bool Matches(string[] order) {
            var mods=LoadedModManager.RunningModsListForReading;
            if (order.Length!=mods.Count || order.Length==0) return false;
            for(int i=0;i<order.Length;i++)
                if(Normalize(mods[i].PackageIdPlayerFacing)!=Normalize(order[i])) return false;
            return true;
        }
        static void Atomic(string path,string data) {
            File.WriteAllText(path+".tmp",data);
            File.Move(path+".tmp",path,true);
        }
        static string GameVersion() => File.ReadAllText(Path.Combine(BaseGame,"Version.txt")).Trim().Split(' ','\n','\r')[0];
        public static void Menu() {
            if(requested) return;
            requested=true;
            try {
                Directory.CreateDirectory(Session);
                string loaded="未启用";
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies()) {
                    var identity=asm.GetName();
                    if (identity.Name=="RimeGuaTPS") {loaded=identity.Version.ToString();break;}
                }
                Atomic(Path.Combine(Session,"tps-loaded.txt"),loaded);
                string file=Path.Combine(Session,"resume-"+Environment.ProcessId+".txt");
                if (!File.Exists(file)) return;
                string[] lines=File.ReadAllLines(file);
                File.Delete(file); // Always consume before invoking the game's normal loader.
                string slotFile=Path.Combine(Session,"active-slot.txt");
                string slot=File.Exists(slotFile)?File.ReadAllText(slotFile).Trim():"";
                if(lines.Length<5 || lines[1]!=GameVersion() || lines[3]!=slot || !Matches(lines.Skip(4).ToArray()))
                    throw new IOException("游戏版本或实际加载的模组顺序已变化");
                string name=lines[0];
                if(name!=Path.GetFileName(name) || !name.EndsWith(".rws",StringComparison.OrdinalIgnoreCase)) return;
                FileInfo save=new FileInfo(Path.Combine(Root,"home/unity3d/Ludeon Studios/RimWorld by Ludeon Studios/Saves",name));
                if (!SameSave(save,lines[2])) throw new IOException("存档已变动");
                pendingFile=save;
                pendingStamp=lines[2];
                pendingSave=Path.GetFileNameWithoutExtension(name);
            } catch(Exception e) {
                Console.WriteLine("[mobile] resume skipped: "+e.Message);
                try { Messages.Message("已停止自动读档 · "+e.Message, RimWorld.MessageTypeDefOf.RejectInput,false); } catch {}
            }
        }
        static bool SameSave(FileInfo save,string stamp) {
            save.Refresh();
            return save.Exists && save.Length.ToString(CultureInfo.InvariantCulture)+"\t"+
                new DateTimeOffset(save.LastWriteTimeUtc).ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture)==stamp;
        }
        static FileInfo pendingFile;
        static string pendingStamp;
        static string pendingSave, currentSave;
        static string loading;
        static string manifest;
        static readonly object writer=new object();
        static int generation;
        static string SaveName(string name) {
            if(string.IsNullOrEmpty(name) || name!=Path.GetFileName(name)) return null;
            return name.EndsWith(".rws",StringComparison.OrdinalIgnoreCase)?name:name+".rws";
        }
        public static void Loading(string name) { loading=SaveName(name); recorded=false; stable=0; }
        public static void Ready() { currentSave=loading; loading=null; recorded=false; stable=0; }
        public static void Saved(string name) {
            currentSave=SaveName(name);
            if (recorded && currentSave!=null) QueueManifest(currentSave);
        }
        // Snapshot only game-owned values on the main thread. Resolve file metadata off-thread.
        static void QueueManifest(string name) {
            try {
                var rows=LoadedModManager.RunningModsListForReading
                    .Select(m=>(id:m.PackageIdPlayerFacing,path:m.RootDir,official:m.IsOfficialMod)).ToArray();
                int sequence=System.Threading.Interlocked.Increment(ref generation);
                System.Threading.ThreadPool.QueueUserWorkItem(_=>{
                    try { lock(writer) {
                        string v=GameVersion();
                        string slotFile=Path.Combine(Session,"active-slot.txt");
                        string slot=File.Exists(slotFile)?File.ReadAllText(slotFile).Trim():"";
                        if (manifest==null) {
                            var text=new StringBuilder();
                            text.Append(v).Append('\t').Append(slot).Append('\n');
                            foreach (var row in rows) {
                                string dir=Path.GetFileName(row.path.TrimEnd('/','\\'));
                                if (string.IsNullOrEmpty(dir) || dir.Contains('\n') || dir.Contains('\t')) return;
                                text.Append(row.id).Append('\t').Append(row.official?"Data":"Mods").Append('\t').Append(dir).Append('\n');
                                bool Add(string rel) {
                                    if(rel.Contains("..") || rel.Contains('\t') || rel.Contains('\n') || Path.IsPathRooted(rel)) return false;
                                    var f=new FileInfo(Path.Combine(row.path,rel));
                                    if(!f.Exists) return false;
                                    text.Append('\t').Append(rel).Append('\t').Append(f.Length).Append('\t')
                                        .Append(new DateTimeOffset(f.LastWriteTimeUtc).ToUnixTimeMilliseconds()).Append('\n');
                                    return true;
                                }
                                // Same lookup order as the Android importer, including case-sensitive volumes.
                                if(!Add("About/About.xml") && !Add("about/about.xml") && !Add("About/about.xml"))
                                    Add("about/About.xml");
                                Add(".workshop");
                                string stamp=Path.Combine(row.path,".port17-prepared");
                                if(File.Exists(stamp)) foreach(string line in File.ReadLines(stamp)) {
                                    int tab=line.LastIndexOf('\t');
                                    if(tab>0) Add(line.Substring(0,tab));
                                }
                            }
                            manifest=text.ToString();
                        }
                        string dirPath=Path.Combine(Session,"environments");
                        Directory.CreateDirectory(dirPath);
                        if(sequence==generation) Atomic(Path.Combine(dirPath,"last-"+v+".env"),"0\t0\n"+manifest);
                        if(name==null) return;
                        var save=new FileInfo(Path.Combine(Root,"home/unity3d/Ludeon Studios/RimWorld by Ludeon Studios/Saves",name));
                        if(save.Exists) Atomic(Path.Combine(dirPath,name+".env"),save.Length+"\t"+
                            new DateTimeOffset(save.LastWriteTimeUtc).ToUnixTimeMilliseconds()+"\n"+manifest);
                    }} catch(Exception e) { Console.WriteLine("[mobile] environment not recorded: "+e.Message); }
                });
            } catch(Exception e) { Console.WriteLine("[mobile] environment unavailable: "+e.Message); }
        }
        public static void Update() {
            if(pendingSave!=null && !LongEventHandler.AnyEventNowOrWaiting) {
                string name=pendingSave;
                pendingSave=null;
                if(Current.ProgramState==ProgramState.Entry && Find.WindowStack!=null && Find.WindowStack.Windows.Count==0) {
                    try {
                        if(!SameSave(pendingFile,pendingStamp)) {
                            Messages.Message("存档已变动，已取消自动读档。",RimWorld.MessageTypeDefOf.RejectInput,false);
                            return;
                        }
                        GameDataSaveLoader.LoadGame(name);
                    }
                    catch(Exception e) { Console.WriteLine("[mobile] resume failed: "+e); }
                } else {
                    Console.WriteLine("[mobile] resume skipped: dialog active");
                    if (Current.ProgramState==ProgramState.Entry)
                        Messages.Message("有待处理的窗口，请关闭后手动读档。",RimWorld.MessageTypeDefOf.RejectInput,false);
                }
            }
            if(Current.ProgramState!=ProgramState.Playing || Current.Game==null) {
                recorded=false; stable=0;
                return;
            }
            if(recorded) return;
            if(Find.CurrentMap==null || LongEventHandler.AnyEventNowOrWaiting) {stable=0; return;}
            if(++stable<300) return;
            recorded=true;
            QueueManifest(currentSave);
        }
        public static void Sample(double start,double end,bool protectedInput) {
            if(Current.ProgramState!=ProgramState.Playing || Find.TickManager==null) return;
            int id=System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Find.TickManager);
            int step=Find.TickManager.TicksGame;
            bool reset=id!=identity || step<tick || last==0 || end<last;
            if(reset || end-last>5) {
                if(reset) {
                    identity=id; head=count=gaps=0; longestGap=0;
                } else {
                    // Keep evidence of the period before a stall or background
                    // transition, without counting suspended time as simulation.
                    gaps++; longestGap=Math.Max(longestGap,end-last);
                }
                current=default; last=origin=end; tick=step;
                gcStart=GC.GetTotalPauseDuration().TotalMilliseconds;
                return;
            }
            current.frames++;
            if(protectedInput) current.protectedFrames++;
            if(end-last>=.05) current.slowFrames++;
            if(Find.TickManager.Paused) current.pausedFrames++;
            current.work+=Math.Max(0,end-start);
            current.longest=Math.Max(current.longest,end-last);
            last=end;
            if (end-origin<1f) return;
            double gc=GC.GetTotalPauseDuration().TotalMilliseconds;
            current.gc=gc-gcStart; gcStart=gc;
            current.ticks=step-tick; tick=step;
            current.duration=end-origin; origin=end;
            ring[head]=current; head=(head+1)%ring.Length; count=Math.Min(count+1,ring.Length);
            current=default;
        }
        internal static string Overview(bool zh) {
            int frames=0, ticks=0, slow=0, touch=0;
            double seconds=0, peak=0, gc=0, work=0;
            for (int i=count;i>0;i--) {
                Point p=ring[(head+ring.Length-i)%ring.Length];
                if(p.pausedFrames!=0) continue;
                seconds+=p.duration; ticks+=p.ticks; frames+=p.frames;
                slow+=p.slowFrames; touch+=p.protectedFrames;
                peak=Math.Max(peak,p.longest); gc+=p.gc; work+=p.work;
            }
            if(seconds==0) return zh?"请让地图运行几秒后再查看。":"Run the map for a few seconds and check again.";
            return string.Format(CultureInfo.InvariantCulture,zh?
                "最近 {0:F1} 秒 · 已排除含暂停的采样段\n游戏更新 {1:F1} 帧/秒    模拟 {2:F1} TPS\n最长间隔 {3:F1} ms    ≥50 ms 共 {4} 次\nTick 更新耗时占比 {5:F0}%    GC 暂停 {6:F1} ms\n触控保护 {7} 帧\n\n本局超过 5 秒的中断 {8} 次，最长 {9:F1} 秒（含切后台）。\n更新频率不代表屏幕实际显示帧率。":
                "Last {0:F1} s, excluding samples with pauses\nGame updates {1:F1}/s    Simulation {2:F1} TPS\nLongest interval {3:F1} ms    ≥50 ms: {4}\nTick update time {5:F0}%    GC pauses {6:F1} ms\nInput protection: {7} frames\n\nGaps over 5 s in session: {8}, longest {9:F1} s (includes background).\nUpdate rate can differ from displayed FPS.",
                seconds,frames/seconds,ticks/seconds,peak*1000,slow,work*100/seconds,gc,touch,gaps,longestGap);
        }

        public static string Summary() {
            var s=new StringBuilder(Overview(Texts.Chinese)).AppendLine().Append("近 30 个采样段，按时间正序 · 更新帧率 / TPS / 最长帧 ms / Tick 更新耗时占比 / GC 暂停 ms / ≥50ms 帧数 / 触控保护帧数 / 暂停帧数\n");
            for (int i=count;i>0;i--) {
                Point p=ring[(head+ring.Length-i)%ring.Length];
                s.AppendFormat(CultureInfo.InvariantCulture,"{0:F1} / {1:F1} / {2:F1} / {3:F0}% / {4:F1} / {5} / {6} / {7}\n",
                    p.frames/p.duration,p.ticks/p.duration,p.longest*1000,p.work*100/p.duration,p.gc,p.slowFrames,p.protectedFrames,p.pausedFrames);
            }
            return s.ToString();
        }
    }
}
