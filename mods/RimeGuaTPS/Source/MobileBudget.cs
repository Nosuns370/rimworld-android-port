using System;
using Verse;

namespace RimeGuaTPS
{
    // Shared by all maps. Only charged while building, never on completed lookups.
    internal static class MobileBudget
    {
        internal static bool adaptive, burst;
        internal static int limit, used;
        internal static long waits, bursts;
        static int lastTick;
        static bool started, flexible;
        internal static long resumed;
        static int denied, ceiling;
        static long elapsed, allowance;
        internal static long timedOut, buildTicks, shortened;
        static int lastBatchSize, sliceLimit;
        private static readonly System.WeakReference<TickManager> session=new System.WeakReference<TickManager>(null);
        internal static long StartBatch() => adaptive && started ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        internal static void FinishBatch(long start) {
            if (start==0) return;
            long took=System.Diagnostics.Stopwatch.GetTimestamp()-start;
            buildTicks+=took;
            elapsed+=took;
            // Reduce the next slice after an overrun. Recover gradually, only
            // after a cheap full slice; a tiny tail is not representative.
            if (!adaptive || lastBatchSize<1) return;
            if (took>allowance && lastBatchSize>=16)
                sliceLimit=Math.Max(8,lastBatchSize/2);
            else if (took<allowance/2 && lastBatchSize==sliceLimit && sliceLimit<Index.Batch)
                sliceLimit=Math.Min(Index.Batch,sliceLimit+8);
        }
        internal static void Reset(Options o)
        {
            adaptive=o.sliced && o.adaptive;
            burst=o.sliced && o.burst;
            flexible=adaptive && !o.conservative;
            started=false;
            sliceLimit=Index.Batch;
            lastBatchSize=0;
            session.SetTarget(null);
            used=limit=0;
            elapsed=0; allowance=long.MaxValue;
        }

        internal static int Take(int requested)
        {
            if ((!adaptive && !burst) || Current.Game == null) return requested;
            var tm=Find.TickManager;
            if (tm==null) return requested;
            int now=tm.TicksGame;
            if (!session.TryGetTarget(out var old) || old!=tm) {
                session.SetTarget(tm);
                started=false;
                sliceLimit=Index.Batch;
            }
            if (!started || now!=lastTick) {
                // Don't call TickRateMultiplier: it can run colony-wide checks.
                float target = tm.CurTimeSpeed == TimeSpeed.Normal ? 16.67f :
                    tm.CurTimeSpeed == TimeSpeed.Fast ? 5.56f :
                    tm.CurTimeSpeed == TimeSpeed.Ultrafast ? 1.11f : 2.78f;
                Begin(now,tm.MeanTickTime,target);
            }
            return Charge(requested);
        }

        internal static void Begin(int now,float ms,float target)
        {
            lastTick=now;
            started=true;
            used=denied=0;
            elapsed=0;
            // Keep index construction below 2% of this speed's step budget. One slice can overrun.
            allowance=Math.Max(1L,(long)(System.Diagnostics.Stopwatch.Frequency*Math.Min(.0002,target*.00002)));
            ceiling=Index.Batch*(ms>=target*.85f?1:ms>=target*.6f?3:10);
            limit=adaptive && ms>=target*.85f ? Index.Batch :
                adaptive && ms>=target*.6f ? Index.Batch*2 : Index.Batch*4;
        }

        internal static int Charge(int requested)
        {
            // A busy tick can issue hundreds of reads before the next tick.
            // Let sustained demand earn another short slice, with a global ceiling.
            if (adaptive && elapsed>=allowance) { timedOut++; return 0; }
            if (flexible && used>=limit && limit<ceiling && ++denied>=4) {
                limit+=Index.Batch;
                denied=0;
                resumed++;
            }
            int n=Math.Min(requested,Math.Max(0,limit-used));
            if (burst && used>=Index.Batch && n>Index.Batch/2) {
                n=Index.Batch/2;
                bursts++;
            }
            if(adaptive && n>sliceLimit) { n=sliceLimit; shortened++; }
            lastBatchSize=n;
            used+=n;
            if(n==0) waits++;
            return n;
        }
    }
}
