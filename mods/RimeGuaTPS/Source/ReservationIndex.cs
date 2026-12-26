using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Verse;
using R = Verse.AI.ReservationManager.Reservation;

namespace RimeGuaTPS
{
    // Only negative results are conclusive. Never expose a partially built bitset.
    internal sealed class Index
    {
        internal static readonly bool Arm = RuntimeInformation.ProcessArchitecture == Architecture.Arm64;
        internal static int Threshold, Delay, Batch, Words;
        static bool automatic;
        internal static long Builds, Deferred, Interrupted, Indexed;
        internal static void Configure(Options options, bool arm)
        {
            automatic = !options.conservative && !options.large;
            bool large = options.large && !options.conservative;
            Words = large ? 256 : arm ? 64 : 128;
            Threshold = options.conservative ? 96 : large ? 128 : arm ? 48 : 32;
            Delay = (arm ? 8 : 6) + (options.conservative ? 12 : 0);
            Batch = options.sliced ? (options.conservative ? 48 : arm ? 96 : 192) : int.MaxValue;
        }

        ulong[] bits;
        int poorBuilds, hold;
        internal bool Resting => hold>0;
        internal bool Expanded => bits!=null && bits.Length>Words;
        int stamp, count, queries, cursor, penalty, misses;
        bool complete;


        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static uint Hash(LocalTargetInfo value)
        {
            // Thing equality is reference equality. A mod can override GetHashCode
            // or change thingIDNumber while this reservation still exists.
            uint x = unchecked((uint)(value.HasThing
                ? RuntimeHelpers.GetHashCode(value.Thing) : value.GetHashCode()));
            x ^= x >> 16;
            x = unchecked(x * 0x7feb352du);
            return x ^ (x >> 15);
        }

        // Keep a small working set. At most 4 KiB per map in automatic mode.
        internal static int Capacity(int size) => !automatic ? Words :
            size>=768 ? 512 : size>=384 ? 256 : size>=192 ? 128 : Words;

        internal bool Absent(List<R> list, int version, LocalTargetInfo target)
        {
            if (stamp != version || count != list.Count) {
                if (cursor > 0) {
                    if (!complete) Interrupted++;
                    bool poor=!complete || misses<4;
                    penalty=poor ? Math.Min(32,penalty+8) : Math.Max(0,penalty-8);
                    // Only this map backs off. Repeated invalidations during the rest
                    // period cannot prolong it; a stable burst ends it early.
                    if(automatic) {
                        poorBuilds=poor?poorBuilds+1:0;
                        if(poorBuilds>=3) { hold=256; poorBuilds=0; }
                    }
                }
                stamp = version;
                count = list.Count;
                cursor = queries = misses = 0;
                complete = false;
            }
            if (!complete) {
                if (queries < 128) ++queries;
                if(hold>0) {
                    if(queries<64) {hold--; Deferred++; return false;}
                    hold=0;
                }
                if (queries < Delay + penalty) { Deferred++; return false; }
                int available = MobileBudget.Take(Math.Min(count - cursor, Batch));
                if (available == 0) { Deferred++; return false; }
                long start=MobileBudget.StartBatch();
                if(cursor==0) {
                    // Grow once per map. Reuse the larger array if the colony shrinks.
                    int words=Capacity(count);
                    if(bits==null || bits.Length<words) bits=new ulong[words];
                    else Array.Clear(bits,0,bits.Length);
                }
                int end = cursor + available;
                Indexed += end - cursor;
                while (cursor < end) {
                    var r = list[cursor++];
                    if (r == null) { MobileBudget.FinishBatch(start); cursor = queries = 0; Deferred++; return false; }
                    uint h = Hash(r.Target);
                    // Two independent bit positions within one word, one memory access.
                    bits[(h >> 6) & (uint)(bits.Length - 1)] |= (1UL << (int)(h & 63)) | (1UL << (int)(h >> 26));
                }
                MobileBudget.FinishBatch(start);
                if (cursor < count) { Deferred++; return false; }
                complete = true;
                Builds++;
            }
            uint key = Hash(target);
            ulong mask=(1UL << (int)(key & 63)) | (1UL << (int)(key >> 26));
            if ((bits[(key >> 6) & (uint)(bits.Length - 1)] & mask)==mask) return false;
            if (misses<4) misses++;
            return true;
        }
    }
}
