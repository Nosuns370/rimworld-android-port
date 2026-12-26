using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimeGuaTPS
{
    public sealed partial class MobileTPS
    {
        static MethodInfo speedGetter, raidMethod;
        static bool speedReady, raidReady, checkingDanger;
        static string speedNote="未启用";
        static readonly SpeedWindow window=new SpeedWindow();

        // Do not change CurTimeSpeed, the pause state or another mod's speed multiplier.
        internal sealed class SpeedWindow
        {
            readonly System.WeakReference<TimeSlower> source=new System.WeakReference<TimeSlower>(null);
            int checkedAt=-1, raidUntil=-1;
            bool combat;
            void Select(TimeSlower timer)
            {
                if(source.TryGetTarget(out var prior) && ReferenceEquals(timer,prior)) return;
                source.SetTarget(timer);
                raidUntil=checkedAt=-1;
                combat=false;
            }
            internal void Raid(TimeSlower timer,int tick)
            {
                Select(timer);
                // The vanilla raid letter can arrive before DangerWatcher refreshes.
                raidUntil=tick+240;
            }
            internal bool Cached(TimeSlower timer,int tick,out bool danger)
            {
                Select(timer);
                if(tick<raidUntil) {danger=true;return true;}
                danger=combat;
                return tick==checkedAt;
            }
            internal void Record(int tick,bool danger)
            {
                checkedAt=tick;
                combat=danger;
            }
            internal void ClearRaid() { raidUntil=-1; }
        }

        static void InstallSpeed(Harmony h)
        {
            try {
                speedGetter=AccessTools.PropertyGetter(typeof(TimeSlower),nameof(TimeSlower.ForcedNormalSpeed));
                if(speedGetter==null || speedGetter.ReturnType!=typeof(bool)) {
                    speedNote="此游戏版本不支持";return;
                }
                if(!ClearOfOthers(speedGetter)) {speedNote="其他模组已接管战斗速度";return;}
                h.Patch(speedGetter,postfix:new HarmonyMethod(typeof(MobileTPS),nameof(KeepSpeed)));
                speedReady=true;
                speedNote="已启用";
            } catch(Exception ex) {
                speedNote="未能接入，沿用原版速度";
                Log.Message("[RimeGuaTPS] combat speed unavailable "+ex.Message);
                return;
            }
            try {
                raidMethod=typeof(IncidentWorker_RaidEnemy).GetMethod("TryExecuteWorker",
                    BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.DeclaredOnly,null,new[]{typeof(IncidentParms)},null);
                if(raidMethod!=null && raidMethod.ReturnType==typeof(bool) && ClearOfOthers(raidMethod)) {
                    h.Patch(raidMethod,postfix:new HarmonyMethod(typeof(MobileTPS),nameof(OnRaid)));
                    raidReady=true;
                }
            } catch(Exception ex) {Log.Message("[RimeGuaTPS] raid notification unavailable "+ex.Message);}
            Log.Message("[RimeGuaTPS] keepCombatSpeed="+prefs.keepSpeed+" raidNotice="+raidReady);
        }

        static void OnRaid(bool __result,IncidentParms __0)
        {
            if(!__result || !speedReady || !raidReady || !prefs.keepSpeed ||
               Environment.CurrentManagedThreadId!=thread || Current.ProgramState!=ProgramState.Playing ||
               Current.Game==null || __0==null || __0.silent) return;
            var tm=Find.TickManager;
            if(tm?.slower!=null) window.Raid(tm.slower,tm.TicksGame);
        }

        static void KeepSpeed(TimeSlower __instance,ref bool __result)
        {
            if(!__result || !speedReady || !prefs.keepSpeed || checkingDanger ||
               Environment.CurrentManagedThreadId!=thread || Current.ProgramState!=ProgramState.Playing ||
               Current.Game==null) return;
            try {
                var tm=Find.TickManager;
                if(tm==null || !ReferenceEquals(tm.slower,__instance)) return;
                int tick=tm.TicksGame;
                if(!window.Cached(__instance,tick,out bool danger)) {
                    checkingDanger=true;
                    var maps=Find.Maps;
                    if(maps==null || Faction.OfPlayerSilentFail==null) return;
                    danger=false;
                    for(int i=0;i<maps.Count;i++) {
                        var watcher=maps[i]?.dangerWatcher;
                        if(watcher!=null && watcher.DangerRating!=StoryDanger.None) {
                            danger=true;break;
                        }
                    }
                    window.Record(tick,danger);
                }
                if(danger) __result=false;
            } catch(Exception ex) {
                speedReady=false;
                speedNote="战斗检测异常，已恢复原版速度";
                Log.Message("[RimeGuaTPS] combat speed fallback "+ex.Message);
            } finally {checkingDanger=false;}
        }
    }
}
