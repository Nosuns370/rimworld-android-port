using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace PortMobile
{
    // No engine state here: the same policy can be checked against game IL offline.
    internal static class FramePolicy
    {
        internal const double InputGrace = .120;
        internal static double InputDeadline(double now, double until, bool active)
            => active ? now + InputGrace : until > now + InputGrace ? 0 : until;

        // Frame interval minus last observed UI work. Never count the sleep
        // until the next frame as draw time when a repaint callback is missing.
        internal static float DrawCost(double now, double last, double paint, float previous)
        {
            if (last < 0 || now < last || now-last > .5) return 0f;
            if (paint <= last || paint > now) return previous;
            float cost = (float)((paint-last)*1000);
            return previous <= 0 ? cost : previous + (cost-previous)*.25f;
        }

        internal static float InteractiveMs(int rate, float draw)
            => Math.Clamp(1000f / Math.Max(30,rate) - draw, 6f, 24f);

        // A mod can insert other 2f or 45.45f constants. Match the consumer,
        // and leave either limit to its owner if the match isn't unique.
        internal static int FindCap(IList<CodeInstruction> code, bool time)
        {
            int match = -1;
            for (int i=2; i+1<code.Count; ++i) {
                if (code[i].opcode!=OpCodes.Ldc_R4 || !(code[i].operand is float value)) continue;
                if (time) {
                    if (!(value>45.4f && value<45.5f) || code[i-1].opcode!=OpCodes.Conv_R4 ||
                        !(code[i-2].operand is MethodInfo clock) ||
                        clock.DeclaringType!=typeof(System.Diagnostics.Stopwatch) ||
                        clock.Name!="get_ElapsedMilliseconds" ||
                        (code[i+1].opcode!=OpCodes.Bgt && code[i+1].opcode!=OpCodes.Bgt_S)) continue;
                } else {
                    if (value!=2f || i<3 || i+2>=code.Count ||
                        code[i-3].opcode!=OpCodes.Ldfld || !(code[i-3].operand is FieldInfo field) ||
                        field.Name!="ticksThisFrame" || field.FieldType!=typeof(int) ||
                        code[i-2].opcode!=OpCodes.Conv_R4 || code[i+1].opcode!=OpCodes.Mul ||
                        (code[i+2].opcode!=OpCodes.Blt && code[i+2].opcode!=OpCodes.Blt_S)) continue;
                }
                if (match!=-1) return -1;
                match=i;
            }
            return match;
        }
    }
}
