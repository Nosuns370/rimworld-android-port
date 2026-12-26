package com.local.waylith.port;

import java.io.*;
import java.util.Locale;
import javax.xml.parsers.SAXParserFactory;
import org.xml.sax.*;
import org.xml.sax.helpers.DefaultHandler;

/** Destructive operations must never identify a mod by a nested dependency or by a regex fallback. */
final class ModIdentity {
    private ModIdentity() {}
    static final class Metadata extends DefaultHandler {
        String id="",version="";
        int depth;
        boolean hasId;
        final StringBuilder text=new StringBuilder();
        @Override public InputSource resolveEntity(String a,String b) throws SAXException {
            throw new SAXException("外部引用不可用");
        }
        @Override public void startElement(String uri,String local,String name,Attributes a) throws SAXException {
            depth++;
            if(name.isEmpty()) name=local;
            if(depth==1 && !"ModMetaData".equalsIgnoreCase(name)) throw new SAXException("无效的模组信息");
            text.setLength(0);
        }
        @Override public void characters(char[] ch,int start,int size) {
            if(depth==2 && text.length()<=1024) text.append(ch,start,Math.min(size,1025-text.length()));
        }
        @Override public void endElement(String uri,String local,String name) throws SAXException {
            if(name.isEmpty()) name=local;
            if(depth==2) {
                if("packageId".equalsIgnoreCase(name)) {
                    if(hasId) throw new SAXException("重复的模组 ID");
                    hasId=true;
                    if(text.length()>1024) throw new SAXException("模组 ID 过长");
                    id=key(text.toString());
                } else if("modVersion".equalsIgnoreCase(name)) version=text.toString().trim();
            }
            depth--;
        }
    }
    static String key(String id) {
        String s=id==null?"":id.trim().toLowerCase(Locale.ROOT);
        return s.endsWith("_steam")?s.substring(0,s.length()-6):s;
    }
    static File about(File root) {
        for(String rel:new String[]{"About/About.xml","about/about.xml","About/about.xml","about/About.xml"}) {
            File f=new File(root,rel);
            if(f.isFile()) return f;
        }
        return null;
    }
    static Metadata parse(InputStream in) throws IOException {
        Metadata m=new Metadata();
        try {
            SAXParserFactory.newInstance().newSAXParser().parse(in,m);
        } catch(Exception e) {throw new IOException("无法核对模组信息",e);}
        if(m.id.isEmpty()) throw new IOException("缺少可用的模组 ID");
        return m;
    }
    static Metadata read(File root) throws IOException {
        File f=about(root);
        if(f!=null) {
            if(f.length()>2097152 || !f.getCanonicalPath().startsWith(root.getCanonicalPath()+File.separator))
                throw new IOException("无法核对模组信息");
            try(InputStream in=new BufferedInputStream(new FileInputStream(f))) {
                return parse(in);
            }
        }
        throw new IOException("缺少可用的模组 ID");
    }
    static boolean matches(File root,String id) {
        try {return read(root).id.equals(key(id));} catch(IOException e) {return false;}
    }
    static boolean samePackage(File a,File b) throws IOException {
        return read(a).id.equals(read(b).id);
    }
}
