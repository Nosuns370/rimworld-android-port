package com.local.waylith.port;

import java.io.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.util.*;

/** Read the same archive pairs produced by Workshop and whole-folder imports.
 * Never use a dependency's nested packageId as the identity of a backup. */
final class ModHistory {
    private ModHistory() {}
    static final class Item {
        final File info,backup;
        final String id,folder,version,activeVersion;
        final long date,activeTime,backupTime;
        private Item(File info,File backup,File current,ModIdentity.Metadata m,String activeVersion) {
            this.activeVersion=activeVersion;
            this.info=info;this.backup=backup;folder=current.getName();
            id=m.id;version=m.version;date=info.lastModified();
            activeTime=current.lastModified();backupTime=backup.lastModified();
        }
    }
    private static Item check(File vault,File info,File current,ModIdentity.Metadata active) throws IOException {
        if(!info.getName().matches("[a-f0-9]{32}\\.info") || !info.isFile() || info.length()>2048 ||
           !info.getCanonicalFile().equals(new File(vault.getCanonicalFile(),info.getName()))) return null;
        List<String> lines=Files.readAllLines(info.toPath(),StandardCharsets.UTF_8);
        if(lines.size()!=2 || !info.getName().equals(lines.get(0)+".info") || !current.getName().equals(lines.get(1))) return null;
        File old=new File(vault,lines.get(0)+".old");
        if(!old.isDirectory() || !old.getCanonicalFile().equals(new File(vault.getCanonicalFile(),old.getName()))) return null;
        ModIdentity.Metadata m=ModIdentity.read(old);
        return m.id.equals(active.id) ? new Item(info,old,current,m,active.version) : null;
    }
    static List<Item> list(File vault,File current,String id) throws IOException {
        ModIdentity.Metadata active=ModIdentity.read(current);
        if(!active.id.equals(ModIdentity.key(id))) throw new IOException("当前模组已变动，请刷新");
        List<Item> items=new ArrayList<>();
        File[] files=vault.listFiles((d,n)->n.endsWith(".info"));
        if(files!=null) for(File f:files) {
            try {
                Item item=check(vault,f,current,active);
                if(item!=null) items.add(item);
            } catch(IOException ignored) { /* Incomplete archives are not offered. */ }
        }
        items.sort((a,b)->Long.compare(b.date,a.date));
        return items;
    }
    static void verify(File vault,File mods,File current,Item selected) throws IOException {
        Item now=check(vault,selected.info,current,ModIdentity.read(current));
        if(now==null || current.getName().startsWith(".") ||
           !current.getCanonicalFile().equals(new File(mods.getCanonicalFile(),selected.folder)) ||
           !now.id.equals(selected.id) || !now.activeVersion.equals(selected.activeVersion) ||
           now.date!=selected.date || now.activeTime!=selected.activeTime ||
           now.backupTime!=selected.backupTime || !now.version.equals(selected.version))
            throw new IOException("文件已经变化，请重新选择备份");
    }
    // The journal restores both files if the process stops before commit.
    static void promote(VersionMoves tx,File backup,File dest) throws IOException {
        String name=backup.getName();
        if(!name.matches("[a-f0-9]{32}\\.old")) throw new IOException("备份目录无效");
        File info=new File(backup.getParentFile(),name.substring(0,32)+".info");
        if(!info.isFile()) throw new IOException("备份记录已变动");
        tx.snapshot(info);
        tx.move(backup,dest);
        if(!info.delete()) throw new IOException("无法更新备份记录");
    }
}
