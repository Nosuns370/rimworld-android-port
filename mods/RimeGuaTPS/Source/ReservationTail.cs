using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using Verse.AI;

namespace RimeGuaTPS
{
    public sealed partial class MobileTPS
    {
        const int Tail = 7;
        static bool tailInstalled;
        static bool Selected(int id) => id==Tail ? prefs.tail : id<CoreCount || prefs.extended;

        internal static MethodInfo CanReserveMethod() => typeof(ReservationManager).GetMethod(
            "CanReserve",BindingFlags.Instance|BindingFlags.Public|BindingFlags.DeclaredOnly,null,
            new[]{typeof(Pawn),typeof(LocalTargetInfo),typeof(int),typeof(int),typeof(ReservationLayerDef),typeof(bool)},null);

        static void InstallTail(Harmony h)
        {
            if (!prefs.tail) return;
            try {
                var m=targets[Tail]=CanReserveMethod();
                if(m==null || m.ReturnType!=typeof(bool)) { reason[Tail]="版本不匹配"; return; }
                if(Harmony.GetPatchInfo(m)?.Owners.Count>0) { reason[Tail]="其他模组已接管"; return; }
                h.Patch(m,transpiler:new HarmonyMethod(typeof(MobileTPS),nameof(GuardTail)){priority=Priority.Last});
                active[Tail]=tailInstalled && OwnsOnly(m);
                if(!active[Tail]) reason[Tail]="检查结构不匹配或存在其他补丁";
                Log.Message("[RimeGuaTPS] optional CanReserve scan="+active[Tail]);
            } catch(Exception e) {
                active[Tail]=false;
                reason[Tail]="接入失败，沿用原检查";
                Log.Message("[RimeGuaTPS] CanReserve left alone: "+e.Message);
            }
        }

        // Only the final loop is optional. Every check before tmpReservers.Clear
        // (including physical reservations and building interaction cells) still runs.
        // Check the known 1.7 body shape; never search for an arbitrary true return.
        internal static bool MatchesTail(List<CodeInstruction> code)
        {
            if(code.Count!=243 || code.Exists(i=>i.blocks.Count!=0)) return false;
            bool Member(int at,Type type,string name) => code[at].operand is MemberInfo m &&
                m.DeclaringType==type && m.Name==name;
            bool Jump(int from,int to) => code[from].operand is Label label && code[to].labels.Contains(label);
            Type manager=typeof(ReservationManager), reservation=typeof(ReservationManager.Reservation);
            Type list=typeof(List<ReservationManager.Reservation>);
            return Member(155,manager,"tmpReservers") && Member(156,typeof(List<Pawn>),"Clear") &&
                code[157].opcode==OpCodes.Ldc_I4_0 && code[157].labels.Count==0 &&
                code[163].opcode==OpCodes.Br && Jump(163,236) &&
                Member(165,manager,"reservations") && Member(167,list,"get_Item") &&
                Member(170,reservation,"get_Target") && code[171].opcode==OpCodes.Ldarg_2 &&
                Member(172,typeof(LocalTargetInfo),"op_Inequality") &&
                code[173].opcode==OpCodes.Brtrue && Jump(173,232) &&
                Member(191,manager,"RespectsReservationsOf") &&
                Member(238,manager,"reservations") && Member(239,list,"get_Count") &&
                code[240].opcode==OpCodes.Blt && Jump(240,164) &&
                code[61].opcode==OpCodes.Brtrue && Jump(61,241) &&
                code[241].opcode==OpCodes.Ldc_I4_1 && code[242].opcode==OpCodes.Ret;
        }

        internal static IEnumerable<CodeInstruction> GuardTail(IEnumerable<CodeInstruction> instructions)
        {
            var code=new List<CodeInstruction>(instructions);
            tailInstalled=false;
            if(!MatchesTail(code)) return code;
            var method=AccessTools.Method(typeof(MobileTPS),nameof(EmptyTarget));
            if(method==null) return code;
            object success=code[61].operand;
            code.InsertRange(157,new[] {
                new CodeInstruction(OpCodes.Ldarg_0),new CodeInstruction(OpCodes.Ldarg_2),
                new CodeInstruction(OpCodes.Call,method),new CodeInstruction(OpCodes.Brtrue,success)
            });
            tailInstalled=true;
            return code;
        }

        static bool EmptyTarget(ReservationManager manager,LocalTargetInfo target)
            => tailInstalled && Skip(manager,target,Tail);
    }
}
