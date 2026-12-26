package com.local.waylith.port;

import java.io.File;
import java.util.*;

final class ModPrepStatus {
    private ModPrepStatus() {}
    static boolean current(String stamp) {
        if (stamp == null) return false;
        int end = stamp.indexOf('\n');
        String version = (end < 0 ? stamp : stamp.substring(0, end)).trim();
        return "v16".equals(version) || "v16+deps".equals(version);
    }
    static boolean assembly(String name) {
        String lower = name.toLowerCase(Locale.US);
        return lower.endsWith(".dll") || lower.endsWith(".rimunity");
    }

    /** Same checks as ModPrep.StampHolds. No texture/sound tree traversal. */
    static boolean verified(File root, String stamp) {
        if (!current(stamp)) return false;
        try {
            String[] lines=stamp.split("\\r?\\n");
            if (lines.length<2) return false;
            boolean checkedDependencies="v16+deps".equals(lines[0].trim());
            HashMap<File,Integer> folders=new HashMap<>();
            HashSet<String> listed=new HashSet<>();
            long written=new File(root,".port17-prepared").lastModified();
            for (int i=1;i<lines.length;i++) {
                String entry=lines[i];
                int sep=entry.lastIndexOf('\t');
                if (sep<=0) return false;
                String path=entry.substring(0,sep).replace('\\','/');
                if (path.startsWith("/") || ("/"+path+"/").contains("/../") || !assembly(path)
                        || !listed.add(path)) return false;
                File f=new File(root,path);
                // Same one-time migration as ModPrep.ReadStamp, including imported archives.
                if (!checkedDependencies && ("UIRethemedMainBar.dll".equalsIgnoreCase(f.getName()) ||
                        "UIRethemedSchedule.dll".equalsIgnoreCase(f.getName()))) return false;
                if (!f.isFile() || f.length()!=Long.parseLong(entry.substring(sep+1))
                        || (written>0 && f.lastModified()>written+2000L)) return false;
                File parent=f.getParentFile();
                for (File d=parent;d!=null && !d.equals(root);d=d.getParentFile())
                    if ("RimUnityRuntime".equalsIgnoreCase(d.getName()) && new File(d,"runtime.json").isFile())
                        return false;
                folders.put(parent,folders.getOrDefault(parent,0)+1);
            }
            for (Map.Entry<File,Integer> e:folders.entrySet()) {
                String[] files=e.getKey().list();
                if (files==null) return false;
                int n=0;
                for (String name:files) if (assembly(name) && new File(e.getKey(),name).isFile()) n++;
                if (n!=e.getValue()) return false;
            }
            return true;
        } catch (RuntimeException e) {return false;}
    }
    static String owner(String name, Set<String> roots) {
        for (int pos=name.lastIndexOf('/');pos>=0;pos=name.lastIndexOf('/',pos-1)) {
            String candidate=name.substring(0,pos+1);
            if(roots.contains(candidate)) return candidate;
        }
        return roots.contains("")?"":null;
    }
    static boolean internalVersion(String prefix,Set<String> roots) {
        if(prefix.isEmpty()) return false;
        String parent=owner(prefix.substring(0,prefix.length()-1),roots);
        return parent!=null && prefix.substring(parent.length()).matches("(?i)v?1\\.[0-9]+/.*");
    }
}
