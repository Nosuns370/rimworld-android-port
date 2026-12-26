package com.local.waylith.port;

import java.io.*;
import java.nio.file.Files;
import java.util.List;

public class RG108Checks {
    static void require(boolean ok,String label) {
        if(!ok) throw new AssertionError(label);
    }
    static File put(File dir,String part,String content) throws Exception {
        return RG106Checks.put(dir,part,content);
    }
    static String about(String id,String version) {
        return "<ModMetaData><modDependencies><li><packageId>other</packageId></li></modDependencies>"+
            "<packageId>"+id+"</packageId><modVersion>"+version+"</modVersion></ModMetaData>";
    }
    public static void main(String[] args) throws Exception {
        File root=Files.createTempDirectory(new File(".").toPath(),"backups").toFile();
        File vault=new File(root,"launcher/workshop-previous");
        File versions=new File(root,"versions"), mods=new File(root,"game/Mods");
        String token="0123456789abcdef0123456789abcdef";
        File mod=new File(mods,"Example");
        put(mod,"About/About.xml",about("A","2.0"));
        File update=new File(root,"incoming");
        put(update,"about/About.xml",about("A_steam","3.0"));
        require(ModIdentity.samePackage(mod,update),"valid update with nested dependencies");
        put(update,"about/About.xml",about("B","3.0"));
        require(!ModIdentity.samePackage(mod,update),"shared dependency is not a shared identity");
        put(update,"about/About.xml",about("B","3.0").replace("<packageId>B</packageId>",""));
        require(!ModIdentity.matches(update,"other"),"dependency without its own ID");
        put(update,"about/About.xml",about("A","3.0").replace("</ModMetaData>","<packageId>B</packageId></ModMetaData>"));
        require(!ModIdentity.matches(update,"A"),"ambiguous identity");
        System.out.println("PASS update identity, variants, missing and duplicate root IDs");
        File info=put(vault,token+".info",token+"\nExample\n");
        File old=new File(vault,token+".old");
        File xml=put(old,"About/About.xml",about("not-a","1.0"));
        require(ModHistory.list(vault,mod,"A").isEmpty(),"wrong package");
        put(old,"About/About.xml",about("a_steam","1.0"));
        List<ModHistory.Item> items=ModHistory.list(vault,mod,"A");
        require(items.size()==1 && items.get(0).version.equals("1.0"),"list one matching backup");
        ModHistory.Item choice=items.get(0);
        ModHistory.verify(vault,mods,mod,choice);
        put(mod,"About/About.xml",about("A","2.1"));
        boolean changed=false;
        try {ModHistory.verify(vault,mods,mod,choice);} catch(IOException e) {changed=true;}
        require(changed,"active version changed while browsing history");
        put(mod,"About/About.xml",about("A","2.0"));
        put(old,"About/About.xml",about("other","1.0"));
        boolean refused=false;
        try {ModHistory.verify(vault,mods,mod,choice);} catch(IOException e) {refused=true;}
        require(refused,"replaced after selection");
        put(old,"About/About.xml",about("A","1.0"));
        VersionMoves tx=new VersionMoves(root,versions);
        File next=new File(vault,"next.old");
        tx.begin();
        tx.move(mod,next);
        ModHistory.promote(tx,old,mod);
        new VersionMoves(root,versions).recover();
        require(xml.isFile() && info.isFile() && mod.isDirectory() && !next.exists(),"interrupted promotion");
        tx=new VersionMoves(root,versions);
        tx.begin();
        tx.move(mod,next);
        ModHistory.promote(tx,old,mod);
        tx.finish();
        require(!info.exists() && !old.exists() && next.isDirectory() &&
            Files.readAllLines(new File(mod,"About/About.xml").toPath()).get(0).contains("1.0"),"commit");
        File save=put(root,"saved.rws","test");
        String stamp=SaveOrder.stamp(save);
        require(save.setLastModified(save.lastModified()+5000) && !stamp.equals(SaveOrder.stamp(save)),"same size replace");
        System.out.println("PASS rollback, crash replay, backup and save metadata guards");
        File cfg=put(root,"config.xml","keep");
        tx=new VersionMoves(root,versions);
        tx.begin();
        tx.snapshot(cfg);
        File interrupted=new File(versions,".switch-pending/copy-0");
        Files.move(interrupted.toPath(),new File(root,"isolated-copy").toPath());
        refused=false;
        try {tx.recover();} catch(IOException e) {refused=true;}
        require(refused && cfg.isFile(),"missing copy preserves live config");
        System.out.println("PASS missing rollback snapshot leaves current config intact");
    }
}
