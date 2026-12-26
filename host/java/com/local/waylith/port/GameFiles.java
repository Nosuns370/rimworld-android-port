package com.local.waylith.port;

import android.content.Context;
import java.io.*;
import java.nio.channels.*;
import java.util.concurrent.atomic.AtomicBoolean;

/** One byte shared with the workshop's FileStream.Lock; never open a second fd in this process. */
final class GameFiles implements AutoCloseable {
    private static final AtomicBoolean held=new AtomicBoolean();
    private RandomAccessFile file;
    private FileLock lock;
    GameFiles(Context c) throws IOException {
        File base=c.getExternalFilesDir(null);
        if (base==null) throw new IOException("游戏存储不可用");
        if (!held.compareAndSet(false,true)) throw new IOException("另一个任务正在修改游戏文件");
        try {
            file=new RandomAccessFile(new File(base,".game-files.lock"),"rw");
            lock=file.getChannel().tryLock(0,1,false);
            if (lock==null) throw new IOException("请退出游戏或等待文件任务完成");
            recoverWorkshop(c);
        } catch (Exception e) {
            close();
            throw new IOException("无法准备游戏目录 · "+e.getMessage(),e);
        }
    }
    private static void recoverWorkshop(Context c) throws IOException {
        File dir=LaunchProfile.previous(c), journal=new File(dir,"pending");
        if (!journal.isFile()) return;
        String[] info=LauncherBackend.readUtf8(journal).split("\\r?\\n");
        if(info.length!=2 || !info[0].matches("[0-9a-f]{32}") || info[1].isEmpty() ||
            info[1].startsWith(".") || !new File(info[1]).getName().equals(info[1]))
            throw new IOException("工坊恢复记录异常");
        File old=new File(dir,info[0]+".old"), target=new File(LauncherBackend.modsDir(c),info[1]);
        if(!target.exists() && !old.renameTo(target)) throw new IOException("无法恢复工坊模组 "+info[1]);
        if(old.exists()) {
            if(!journal.renameTo(new File(dir,info[0]+".info"))) throw new IOException("工坊备份登记失败");
        } else if (!journal.delete()) throw new IOException("无法清理恢复记录");
        LauncherBackend.invalidateModIndexCache(c);
    }
    @Override public void close() {
        try { if(lock!=null) lock.release(); } catch (IOException ignored) {}
        try { if(file!=null) file.close(); } catch (IOException ignored) {}
        held.set(false);
    }
}
