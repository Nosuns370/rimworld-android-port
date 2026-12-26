// Compile with mobile/FramePolicy.cs and the references used by PortMobile.
using System;
using System.Collections.Generic;
using System.Runtime.Loader;
using System.Reflection.Emit;
using HarmonyLib;
using PortMobile;

class FrameChecks {
    static void Require(bool ok,string label) { if(!ok) throw new Exception(label); }
    static void Main(string[] paths) {
        AssemblyLoadContext.Default.Resolving += (ctx,n) => {
            foreach (string path in paths) {
                string file=System.IO.Path.GetFullPath(System.IO.Path.Combine(path,n.Name+".dll"));
                if (System.IO.File.Exists(file)) return ctx.LoadFromAssemblyPath(file);
            }
            return null;
        };
        Check();
    }
    static void Check() {
        var method=typeof(Verse.TickManager).GetMethod("TickManagerUpdate");
        var il=PatchProcessor.GetOriginalInstructions(method);
        int n=FramePolicy.FindCap(il,false),t=FramePolicy.FindCap(il,true);
        Require(n>0 && t>0,"original limits");
        Console.WriteLine("PASS "+method.Module.ModuleVersionId+" count="+n+" time="+t);
        var extra=new List<CodeInstruction>{
            new CodeInstruction(OpCodes.Ldc_R4,2f),new CodeInstruction(OpCodes.Pop),
            new CodeInstruction(OpCodes.Ldc_R4,45.454544f),new CodeInstruction(OpCodes.Pop)};
        extra.AddRange(il);
        Require(FramePolicy.FindCap(extra,false)==n+4 && FramePolicy.FindCap(extra,true)==t+4,"other constants");
        extra.AddRange(il);
        Require(FramePolicy.FindCap(extra,false)<0 && FramePolicy.FindCap(extra,true)<0,"ambiguous");
        il[t]=new CodeInstruction(OpCodes.Call,typeof(Verse.TickManager).GetMethod("get_MeanTickTime"));
        Require(FramePolicy.FindCap(il,true)<0 && FramePolicy.FindCap(il,false)==n,"external time owner");
        double tap=FramePolicy.InputDeadline(5,0,true);
        Require(tap>5.11 && tap<5.13 && FramePolicy.InputDeadline(5.04,tap,false)==tap,"quick tap");
        Require(FramePolicy.InputDeadline(5.14,tap,false)<5.14 && FramePolicy.InputDeadline(0,tap,false)==0,"expiry and reset");
        Require(FramePolicy.DrawCost(1.1,1,0,4)==4 && FramePolicy.DrawCost(2,1,1.1,4)==0,"sleep excluded");
        Require(FramePolicy.InteractiveMs(165,20)==6 && FramePolicy.InteractiveMs(30,1)==24,"input cap");
        Console.WriteLine("PASS extra constants, duplicate guards, mod owner, tap grace, idle and resume");
    }
}
