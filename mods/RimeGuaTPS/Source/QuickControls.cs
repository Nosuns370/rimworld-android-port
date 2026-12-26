using System;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimeGuaTPS
{
    public sealed partial class MobileTPS
    {
        static MobileTPS current;
        static bool quickReady, iconGrid;
        const string MainBar = "LazyFridayStudio.UIRethemed.MainBar";

        internal static bool UsesGrid(string packageId) =>
            string.Equals(packageId,MainBar,StringComparison.OrdinalIgnoreCase) ||
            string.Equals(packageId,MainBar+"_steam",StringComparison.OrdinalIgnoreCase);

        internal static bool UseIcon(int style,bool grid) => style==1 || (style==0 && grid);

        static void InstallShortcut(Harmony harmony)
        {
            try {
                // Resolve once, even if Main Bar applies its patches after this mod.
                foreach(var mod in LoadedModManager.RunningModsListForReading)
                    if(UsesGrid(mod.PackageId)) { iconGrid=true; break; }
                var entry=AccessTools.Method(typeof(PlaySettings),nameof(PlaySettings.DoPlaySettingsGlobalControls),
                    new[]{typeof(WidgetRow),typeof(bool)});
                if(entry==null) return;
                // Append to the row used by other mods. The game owns wrapping, touch scaling and reserved space.
                harmony.Patch(entry,postfix:new HarmonyMethod(typeof(MobileTPS),nameof(ShowShortcut)){priority=Priority.Last});
                quickReady=true;
                if(iconGrid) Log.Message("[RimeGuaTPS] UI Rethemed Main Bar detected, shortcut style="+prefs.shortcutStyle);
            } catch(Exception e) {
                Log.Message("[RimeGuaTPS] shortcut unavailable: "+e.Message);
            }
        }

        static void ShowShortcut(WidgetRow __0,bool __1)
        {
            if(__1 || !quickReady || !prefs.shortcut || __0==null || Current.ProgramState!=ProgramState.Playing) return;
            try {
                // Main Bar counts ButtonIcon calls to lay out its controls. It can draw
                // a hidden row and the visible flyout in the same frame. Feed each row once.
                bool clicked;
                if(UseIcon(prefs.shortcutStyle,iconGrid)) {
                    string tip=Trial.Running?"TPS+ · 正在测速":Trial.Unread?"TPS+ · 查看测速结果":"TPS+ · 工作优化、战斗倍速和测速";
                    clicked=__0.ButtonIcon(TexButton.OpenStatsReport,tip,doMouseoverSound:false);
                } else {
                    string text=Trial.Running?"测速中":Trial.Unread?"看结果":"TPS+";
                    clicked=__0.ButtonText(text,"工作优化、战斗倍速和测速",doMouseoverSound:false,fixedWidth:54f);
                }
                if(clicked && !Find.WindowStack.IsOpen<QuickPanel>()) {
                    Trial.CheckSession();
                    Find.WindowStack.Add(new QuickPanel());
                }
            } catch(Exception e) {
                quickReady=false;
                Log.Message("[RimeGuaTPS] shortcut disabled: "+e.Message);
            }
        }

        sealed class QuickPanel : Window
        {
            Vector2 scroll;
            float content;
            bool changed;
            public override Vector2 InitialSize => new Vector2(Math.Min(422f,UI.screenWidth-12f),Math.Min(430f,UI.screenHeight-12f));

            internal QuickPanel()
            {
                // Use the menu layer to preserve the current pawn or build selection.
                layer=WindowLayer.Super;
                doCloseX=closeOnClickedOutside=absorbInputAroundWindow=forcePause=true;
                Trial.Unread=false;
            }
            public override void PreClose()
            {
                base.PreClose();
                if(!changed) return;
                try { current.WriteSettings(); }
                catch(Exception ex) { Log.Warning("[RimeGuaTPS] 本次设置未保存 "+ex.Message); }
            }
            public override void DoWindowContents(Rect rect)
            {
                Widgets.Label(new Rect(4,0,rect.width-36,32),"TPS+    快捷控制");
                Rect outer=new Rect(0,36,rect.width,Math.Max(1,rect.height-36));
                var ui=current;
                ui.w=Math.Max(1,outer.width-20);
                ui.y=0;
                Widgets.BeginScrollView(outer,ref scroll,new Rect(0,0,ui.w,Math.Max(outer.height,content)));
                bool close=false;
                try {
                    if(ready && CountActive()>0) {
                        if(ui.Toggle("加快小人找工作",ref prefs.enabled)) { Apply(); changed=true; }
                        if(prefs.enabled) {
                            int choice=ui.Choose(modes,Mode);
                            if(choice!=Mode) { SelectMode(choice); changed=true; }
                            ui.Note(AutoStatus());
                        }
                    } else ui.Note("工作优化暂不可用",true);
                    if(speedReady) {
                        if(ui.Toggle("战斗保持倍速",ref prefs.keepSpeed)) changed=true;
                    } else ui.Note(speedNote,true);
                    if(Trial.Running) {
                        if(ui.ActionButton("停止测速    "+Trial.sample.Duration/1000+" / "+(Trial.Comparing?60:30)+" 秒")) Trial.Cancel();
                    } else if(ui.ActionButton(Effective?"对比开关效果    ·    60 秒":"测当前速度    ·    30 秒",true)) {
                        Trial.Start(Profile(),Effective);
                        close=Trial.Running;
                    }
                    if(!Trial.Running && Trial.Feedback!=null) ui.Note(Trial.Feedback,true,true);
                    if(ui.ActionButton("返回游戏")) close=true;
                    content=ui.y;
                    scroll.y=Math.Min(scroll.y,Math.Max(0,content-outer.height));
                } finally { Widgets.EndScrollView(); }
                if(close) Close();
            }
        }

        static void SelectMode(int mode)
        {
            prefs.conservative=mode==1;
            prefs.large=mode==2;
            Apply();
        }

        static string AutoStatus()
        {
            if(Trial.Comparing) return "正在对比，完成后自动恢复。";
            if(Mode!=0) return hints[Mode];
            if(lastSize<Index.Threshold) return "工作较少时，自动用原来的方式。";
            if(recentIndex!=null && recentIndex.Resting) return "工作频繁变化，等稳定后再加速。";
            if(recentIndex!=null && recentIndex.Expanded) return "工作较多，已自动扩大记录范围。";
            return "根据工作量自动调整，无需手动切换。";
        }
    }
}
