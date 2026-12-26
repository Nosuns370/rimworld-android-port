using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimeGuaTPS
{
    public sealed partial class MobileTPS
    {
        static bool fxReady, valueReady;
        static string fxStatus="待重启", valueStatus="待重启";
        static long dropped, reused;
        static int frame=-1, emitted;
        static readonly Dictionary<Thing,float> prices=new Dictionary<Thing,float>(ReferenceEqualityComparer.Instance);
        static int depth;
        static readonly MethodInfo[] extra=new MethodInfo[3];

        static bool ClearOfOthers(MethodInfo m)
        {
            if(m==null) return false;
            var owners=Harmony.GetPatchInfo(m)?.Owners;
            return owners==null || owners.Count==0 || (owners.Count==1 && owners.Contains(Owner));
        }

        static void InstallCombat(Harmony h)
        {
            if(prefs.effects) try {
                extra[0]=AccessTools.Method(typeof(FleckManager),"CreateFleck",new[]{typeof(FleckCreationData)});
                if(ClearOfOthers(extra[0]) && extra[0].ReturnType==typeof(void)) {
                    h.Patch(extra[0],prefix:new HarmonyMethod(typeof(MobileTPS),nameof(Emit)));
                    fxReady=true;
                }
                fxStatus=fxReady?"运行中":"其他模组已接管";
            } catch(Exception e){fxStatus="接入失败"; Log.Message("[RimeGuaTPS] "+e.Message);}
            if(prefs.valuation) try {
                extra[1]=AccessTools.Method(typeof(StealAIUtility),"TotalMarketValueAround",new[]{typeof(List<Pawn>)});
                extra[2]=AccessTools.Method(typeof(StealAIUtility),"GetValue",new[]{typeof(Thing)});
                if(ClearOfOthers(extra[1]) && ClearOfOthers(extra[2]) &&
                    extra[1].ReturnType==typeof(float) && extra[2].ReturnType==typeof(float)) {
                    h.Patch(extra[1],prefix:new HarmonyMethod(typeof(MobileTPS),nameof(OpenScan)),
                        finalizer:new HarmonyMethod(typeof(MobileTPS),nameof(CloseScan)));
                    h.Patch(extra[2],prefix:new HarmonyMethod(typeof(MobileTPS),nameof(Price)),
                        postfix:new HarmonyMethod(typeof(MobileTPS),nameof(Remember)));
                    valueReady=true;
                }
                valueStatus=valueReady?"运行中":"其他模组已接管";
            } catch(Exception e){valueStatus="接入失败"; Log.Message("[RimeGuaTPS] "+e.Message);}
            Log.Message("[RimeGuaTPS] effects="+fxReady+" valuation="+valueReady);
        }

        internal static bool AllowParticle(int now,int limit)
        {
            if(frame!=now){frame=now;emitted=0;}
            if(emitted>=limit){dropped++;return false;}
            emitted++;
            return true;
        }

        static bool Emit(FleckCreationData __0)
        {
            if(!fxReady || !prefs.effects || Environment.CurrentManagedThreadId!=thread ||
                Current.ProgramState!=ProgramState.Playing) return true;
            var d=__0.def;
            if(d==null || (d!=FleckDefOf.DustPuff && d!=FleckDefOf.DustPuffThick &&
                d!=FleckDefOf.MicroSparks && d!=FleckDefOf.MicroSparksFast)) return true;
            return AllowParticle(Time.frameCount,prefs.lightFx?32:64);
        }

        static void OpenScan(out bool __state)
        {
            __state=valueReady && prefs.valuation && Environment.CurrentManagedThreadId==thread &&
                Current.ProgramState==ProgramState.Playing;
            if(__state) depth++;
        }
        static void CloseScan(bool __state)
        {
            if(__state && --depth==0) prices.Clear();
        }
        static bool Price(Thing __0,ref float __result)
        {
            if(depth!=1 || __0==null || Environment.CurrentManagedThreadId!=thread ||
                !prices.TryGetValue(__0,out float value)) return true;
            __result=value;
            reused++;
            return false;
        }
        static void Remember(Thing __0,float __result)
        {
            if(depth==1 && __0!=null && Environment.CurrentManagedThreadId==thread && prices.Count<512)
                prices.TryAdd(__0,__result);
        }

        static bool OwnsOnly(MethodInfo m)
        {
            try {
                var owners=Harmony.GetPatchInfo(m)?.Owners;
                return owners!=null && owners.Count==1 && owners.Contains(Owner);
            } catch { return false; }
        }
    }
}
