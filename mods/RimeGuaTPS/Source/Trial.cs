using System;
using HarmonyLib;
using Verse;

namespace RimeGuaTPS
{
    // Optional read-only sampling. No TickManager patches and no data in saves.
    internal static class Trial
    {
        static System.WeakReference<TickManager> source;
        static bool installed, comparing, bypass;
        // Keep the comparison branch equally cheap during both legs. A new
        // save is checked at each frame boundary, not during every pawn query.
        internal static bool Bypass => bypass;
        internal static void CheckSession()
        {
            if (Running && (Current.ProgramState!=ProgramState.Playing || Current.Game==null ||
                !source.TryGetTarget(out var manager) || manager!=Find.TickManager)) Cancel();
        }
        internal static string Summary, Feedback;
        internal static bool Unread;
        static void Report(string message)
        {
            Feedback=message;
            Unread=true;
        }
        internal static bool Comparing => Running && comparing;
        internal static readonly Pair pair = new Pair();

        internal sealed class Pair
        {
            // A-B-B-A balances gradual changes in load. Use actual elapsed time per leg.
            long onTicks, offTicks, onTime, offTime;
            long startSkips, startCost;
            int slowOn, slowOff;
            long peakOn, peakOff;
            internal int Leg {get; private set;}
            internal bool Off => Leg==0 || Leg==3;
            internal double OnRate => onTime==0 ? 0 : 1000.0*onTicks/onTime;
            internal double OffRate => offTime==0 ? 0 : 1000.0*offTicks/offTime;
            internal void Reset()
            {
                Leg=0;
                onTicks=offTicks=onTime=offTime=0;
                startSkips=MobileTPS.Skips;
                startCost=MobileBudget.buildTicks;
                slowOn=slowOff=0;
                peakOn=peakOff=0;
            }
            internal bool Add(long ms,long ticks)
            {
                if (Off) {
                    offTicks+=ticks; offTime+=ms;
                    if(ms>=50) slowOff++;
                    peakOff=Math.Max(ms,peakOff);
                } else {
                    onTicks+=ticks; onTime+=ms;
                    if(ms>=50) slowOn++;
                    peakOn=Math.Max(ms,peakOn);
                }
                if (onTime+offTime >= (Leg+1)*15000L) Leg++;
                return Leg>=4;
            }
            internal string Describe(int target)
            {
                long skips=Math.Max(0,MobileTPS.Skips-startSkips);
                double ms=Math.Max(0,MobileBudget.buildTicks-startCost)*1000.0/System.Diagnostics.Stopwatch.Frequency;
                return Describe(target,skips,ms,MobileBudget.adaptive);
            }
            internal string Describe(int target,long skips,double ms,bool measured)
            {
                double delta=OnRate-OffRate;
                string hint=skips==0?"本轮未跳过查询，无法判断优化收益。":
                    OnRate>=target*.98 && OffRate>=target*.98 ? "两边都接近满速。" :
                    Math.Abs(delta)<Math.Max(1.0,OffRate*.03) ? "两边速度接近。" :
                    delta>0 ? "这轮开启时更快。" : "这轮关闭时更快，可试试少干预。";
                return "开启 "+OnRate.ToString("F1")+"    关闭 "+OffRate.ToString("F1")+"    目标 "+target+" TPS\n"+
                    "≥50 ms 更新间隔    开 "+slowOn+" 次 / 关 "+slowOff+" 次\n"+
                    "最长间隔    开 "+peakOn+" ms / 关 "+peakOff+" ms\n"+
                    "少查 "+skips.ToString("N0")+" 次"+(measured?"    建索引 "+ms.ToString("F1")+" ms":"")+"\n"+hint;
            }
        }
        static string label;
        internal static string Last, Previous, Notice = "开始后关闭菜单，保持同一视角和倍速。";
        internal static bool Running => source != null;
        internal static readonly Sample sample = new Sample();

        internal sealed class Sample
        {
            long previousMs;
            int previousTick;
            bool continuous;
            internal int Speed { get; private set; }
            internal int Target { get; private set; }
            internal long Duration { get; private set; }
            internal long Ticks { get; private set; }

            internal void Reset()
            {
                Speed = -1;
                Target = 0;
                Duration = Ticks = 0;
                continuous = false;
            }
            internal bool Add(long now, int tick, int speed, bool paused, int rate)
            {
                if (paused) { continuous = false; return true; }
                if (Speed < 0) { Speed = speed; Target = rate; }
                if (Speed != speed || Target != rate || rate <= 0) return false;
                if (continuous) {
                    long delta = now - previousMs;
                    int step = tick - previousTick;
                    if (delta < 0 || delta > 2500 || step < 0) return false;
                    Duration += delta;
                    Ticks += step;
                }
                previousMs = now;
                previousTick = tick;
                continuous = true;
                return true;
            }
        }

        // UpdatePlay returns void. Independent, parameterless UI postfixes (e.g.
        // UI Rethemed Architect and Saves) can run alongside our read-only sample.
        // Keep the exclusive checks on reservation and combat methods unchanged.
        internal static bool CanObserve(Patches patches)
        {
            if(patches==null) return true;
            if(patches.Prefixes.Count!=0 || patches.Transpilers.Count!=0 || patches.Finalizers.Count!=0 ||
                patches.InnerPrefixes.Count!=0 || patches.InnerPostfixes.Count!=0 || patches.InnerFinalizers.Count!=0)
                return false;
            foreach(var patch in patches.Postfixes) {
                var m=patch.PatchMethod;
                if(m==null || !m.IsStatic || m.ReturnType!=typeof(void) || m.GetParameters().Length!=0) return false;
            }
            return true;
        }

        internal static void Start(string profile, bool compare=false)
        {
            if (Current.ProgramState != ProgramState.Playing || Current.Game == null) {
                Notice = "请先进入存档。"; return;
            }
            try {
                var update = AccessTools.Method(typeof(Game), nameof(Game.UpdatePlay), Type.EmptyTypes);
                if(update==null || update.ReturnType!=typeof(void) || !CanObserve(Harmony.GetPatchInfo(update))) {
                    Notice = "其他模组可能已接管测速所需功能，暂时无法测速。"; Report(Notice); return;
                }
                if (!installed) {
                    new Harmony("rimegua.mobile.tps.sample").Patch(update,
                        postfix:new HarmonyMethod(typeof(Trial), nameof(Observe)){priority=Priority.Last});
                    installed = true;
                }
                Unread=false; Feedback=null;
                label = profile;
                comparing=compare;
                pair.Reset();
                bypass=compare;
                sample.Reset();
                source = new System.WeakReference<TickManager>(Find.TickManager);
                Notice = "关闭菜单，保持相同倍速。暂停时不计时。";
            } catch (Exception e) { Failed(e); }
        }

        static void Observe()
        {
            if (!Running) return;
            try {
                if (Current.ProgramState != ProgramState.Playing || Current.Game==null || !source.TryGetTarget(out var tm) || tm != Find.TickManager) {
                    Cancel(); return;
                }
                bool paused = tm.Paused;
                // Do not include the long menu frame in either time window.
                // Forced slowdown and colony sleep can change the target even at the same speed setting.
                int rate = paused ? 0 : (int)Math.Round(60.0 * tm.TickRateMultiplier);
                long oldTime=sample.Duration, oldTicks=sample.Ticks;
                if (!sample.Add(Environment.TickCount64, tm.TicksGame, (int)tm.CurTimeSpeed, paused, rate)) {
                    Cancel();
                    Notice = "游戏变速或长时间中断，请重新测速。"; Report(Notice);
                    return;
                }
                if (comparing) {
                    bool complete=pair.Add(sample.Duration-oldTime,sample.Ticks-oldTicks);
                    bypass=pair.Off;
                    if(!complete) return;
                    Summary=label+"  ·  "+pair.Describe(sample.Target);
                    Stop();
                    Report(Summary);
                    Notice="对比完成。战斗和温度都会影响结果，建议多测几次。";
                    Log.Message("[RimeGuaTPS] "+Summary);
                    return;
                }
                if (sample.Duration < 30000) return;
                Previous = Last;
                Last = label + "  ·  " + (1000.0 * sample.Ticks / sample.Duration).ToString("F1")
                    + " / " + sample.Target + " TPS";
                Notice = "测量完成。更换策略后可再测一轮。";
                Stop();
                Report(Last);
                Log.Message("[RimeGuaTPS] " + Last + " ticks=" + sample.Ticks + " ms=" + sample.Duration);
            } catch (Exception e) { Failed(e); }
        }

        static void Stop()
        {
            bypass=comparing=false;
            source=null;
        }

        static void Failed(Exception e)
        {
            Stop();
            Notice = "本次测量不可用，详见日志。"; Report(Notice);
            Log.Message("[RimeGuaTPS] sample unavailable " + e.Message);
        }
        internal static void Cancel()
        {
            if (!Running) return;
            Stop();
            Notice = "本轮已取消，之前的结果仍保留。"; Feedback=Notice;
        }
    }
}
