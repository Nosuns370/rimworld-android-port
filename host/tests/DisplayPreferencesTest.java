package com.local.waylith.port;

import android.content.SharedPreferences;
import java.lang.reflect.Proxy;
import java.util.HashMap;
import java.util.Map;

public final class DisplayPreferencesTest {
    private static void require(boolean ok) { if (!ok) throw new AssertionError(); }
    public static void main(String[] args) {
        Map<String,Object> data=new HashMap<>();
        ClassLoader cl=DisplayPreferencesTest.class.getClassLoader();
        Object editor=Proxy.newProxyInstance(cl,new Class[]{SharedPreferences.Editor.class},(p,m,a)->{
            if (m.getName().startsWith("put")) data.put((String)a[0],a[1]);
            if ("remove".equals(m.getName())) data.remove(a[0]);
            return p;
        });
        SharedPreferences prefs=(SharedPreferences)Proxy.newProxyInstance(cl,new Class[]{SharedPreferences.class},
            (p,m,a)->m.getName().equals("edit")?editor:data.getOrDefault(a[0],a[1]));
        data.put("ui_style","ba");
        data.put("dark_theme",true);
        require(ThemeMode.read(prefs));
        ThemeMode.select(prefs,"default");
        require(!ThemeMode.read(prefs));
        ThemeMode.select(prefs,"ba");
        require(ThemeMode.read(prefs));
        ThemeMode.select(prefs,"gemini");
        require(!ThemeMode.read(prefs));
        ThemeMode.save(prefs,"gemini",true);
        ThemeMode.select(prefs,"default");
        require(!ThemeMode.read(prefs));
        ThemeMode.select(prefs,"gemini");
        require(ThemeMode.read(prefs));
        System.out.println("PASS independent style preferences and legacy migration");
    }
}
