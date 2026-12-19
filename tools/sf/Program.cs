using System.Text;
class SF {
  public string Path; public byte[] B; public long DataOff; public bool BE; public int Ver;
  public List<(int cls, short scriptIdx, byte[] scriptId)> Types = new();
  public List<(long pid, long start, uint size, int type)> Objs = new();
  public List<(int file, long pid)> Scripts = new();
  public List<string> Externals = new();
  int p;
  uint U32(){ var v = BE ? (uint)(B[p]<<24|B[p+1]<<16|B[p+2]<<8|B[p+3]) : BitConverter.ToUInt32(B,p); p+=4; return v; }
  long I64(){ long v; if(BE){ v=0; for(int i=0;i<8;i++) v=(v<<8)|B[p+i]; } else v=BitConverter.ToInt64(B,p); p+=8; return v; }
  short I16(){ var v = BE ? (short)(B[p]<<8|B[p+1]) : BitConverter.ToInt16(B,p); p+=2; return v; }
  string CStr(){ int s=p; while(B[p]!=0) p++; var r=Encoding.UTF8.GetString(B,s,p-s); p++; return r; }
  void Align(){ while(p%4!=0) p++; }
  public SF(string path){ Path=path; B=File.ReadAllBytes(path); BE=true; p=8; Ver=(int)U32(); p=16; byte endian=B[p]; p+=4;
    if(Ver>=22){ U32(); I64(); DataOff=I64(); I64(); } else { BE=true; p=12; DataOff=U32(); p=20; }
    BE = endian!=0;
    CStr(); U32(); bool tt=B[p++]!=0; int tc=(int)U32();
    if(tt) throw new Exception("typetree present");
    for(int i=0;i<tc;i++){ int cls=(int)U32(); p++; short si=I16(); byte[] sid=null; if(cls==114){ sid=B[p..(p+16)]; p+=16;} p+=16; Types.Add((cls,si,sid)); }
    int oc=(int)U32();
    for(int i=0;i<oc;i++){ Align(); long pid=I64(); long st=I64(); uint sz=U32(); int ty=(int)U32(); Objs.Add((pid,st,sz,ty)); }
    int sc=(int)U32(); for(int i=0;i<sc;i++){ int fi=(int)U32(); Align(); long id=I64(); Scripts.Add((fi,id)); }
    int ec=(int)U32(); for(int i=0;i<ec;i++){ CStr(); p+=16; U32(); Externals.Add(CStr()); }
  }
  public int Cls(int typeIdx)=>Types[typeIdx].cls;
  public ReadOnlySpan<byte> Data(int i)=>B.AsSpan((int)(DataOff+Objs[i].start),(int)Objs[i].size);
}
static class P {
  static string RStr(ReadOnlySpan<byte> d, ref int o){ int n=BitConverter.ToInt32(d[o..]); o+=4; var s=Encoding.UTF8.GetString(d.Slice(o,n)); o+=n; while(o%4!=0) o++; return s; }
  static Dictionary<(string,long),string> scriptNames=new();
  static SF Load(string dir,string name){ var f=System.IO.Path.Combine(dir,name); return File.Exists(f)? new SF(f):null; }
  static string ScriptName(string dir, SF sf, int scriptIdx){
    if(scriptIdx<0||scriptIdx>=sf.Scripts.Count) return "?";
    var (fi,pid)=sf.Scripts[scriptIdx]; string file = fi==0? System.IO.Path.GetFileName(sf.Path) : System.IO.Path.GetFileName(sf.Externals[fi-1]);
    if(scriptNames.TryGetValue((file,pid),out var n)) return n;
    var tsf=Load(dir,file); if(tsf==null) return file+":"+pid;
    for(int i=0;i<tsf.Objs.Count;i++) if(tsf.Cls(tsf.Objs[i].type)==115){ var d=tsf.Data(i); int o=0; var nm=RStr(d,ref o); o+=4; o+=16; var cn=RStr(d,ref o); var ns=RStr(d,ref o); var asm=RStr(d,ref o); scriptNames[(file,tsf.Objs[i].pid)]=(ns.Length>0?ns+".":"")+cn+" ["+asm+"]"; }
    return scriptNames.TryGetValue((file,pid),out n)? n : file+":"+pid;
  }
  static void Main(string[] a){
    string dir=a[0]; string mode=a[1];
    if(mode=="golayers"){ Q.GoLayers(dir,a[2],int.Parse(a[3])); return; }
    if(mode=="summary"){ foreach(var name in a.Skip(2)){ var sf=new SF(System.IO.Path.Combine(dir,name)); Console.WriteLine($"=== {name} ver={sf.Ver} objs={sf.Objs.Count} externals={string.Join(",",sf.Externals)}");
        var counts=new Dictionary<string,int>();
        foreach(var o in sf.Objs){ var t=sf.Types[o.type]; string k= t.cls==114? "MB:"+ScriptName(dir,sf,t.scriptIdx) : "cls"+t.cls; counts[k]=counts.GetValueOrDefault(k)+1; }
        foreach(var kv in counts.OrderBy(k=>k.Key)) Console.WriteLine($"  {kv.Value,6} {kv.Key}"); } }
    if(mode=="dumpcls"){ var sf=new SF(System.IO.Path.Combine(dir,a[2])); int cls=int.Parse(a[3]); int max=a.Length>4?int.Parse(a[4]):256;
      for(int i=0;i<sf.Objs.Count;i++) if(sf.Cls(sf.Objs[i].type)==cls){ var d=sf.Data(i); Console.WriteLine($"-- pid {sf.Objs[i].pid} size {d.Length}"); Console.WriteLine(Convert.ToHexString(d[..Math.Min(max,d.Length)])); } }
    if(mode=="dumpmb"){ var sf=new SF(System.IO.Path.Combine(dir,a[2])); string want=a[3]; int max=a.Length>4?int.Parse(a[4]):256;
      for(int i=0;i<sf.Objs.Count;i++){ var t=sf.Types[sf.Objs[i].type]; if(t.cls!=114) continue; var n=ScriptName(dir,sf,t.scriptIdx); if(!n.Contains(want)) continue; var d=sf.Data(i); Console.WriteLine($"-- {n} pid {sf.Objs[i].pid} size {d.Length}"); Console.WriteLine(Convert.ToHexString(d[..Math.Min(max,d.Length)])); } }
    if(mode=="terraindata"){ foreach(var name in a.Skip(2)){ var sf=new SF(System.IO.Path.Combine(dir,name));
      for(int i=0;i<sf.Objs.Count;i++) if(sf.Cls(sf.Objs[i].type)==156){ var d=sf.Data(i); int o=0; var nm=RStr(d,ref o);
        Console.WriteLine($"== {name} TerrainData '{nm}' pid {sf.Objs[i].pid} size {d.Length}");
        for(int k=0;k+4<=d.Length;k+=4){ int v=BitConverter.ToInt32(d[k..]); foreach(int r in new[]{129,257,513,1025,2049,4097}) if(v==r*r){ Console.WriteLine($"  heights count {v} (res {r}) at {k}"); }
        }
        // after heights array (shorts), scan for resolution + scale
        for(int k=0;k+16<=d.Length;k+=4){ int v=BitConverter.ToInt32(d[k..]); if(new[]{129,257,513,1025,2049,4097}.Contains(v)){ float x=BitConverter.ToSingle(d[(k+8)..]),y=BitConverter.ToSingle(d[(k+12)..]),z=BitConverter.ToSingle(d[(k+16)..]); if(x>0.01&&x<1000&&y>1&&y<10000&&z>0.01&&z<1000) Console.WriteLine($"  res? {v} at {k}, next floats {x} {y} {z} (levels {BitConverter.ToInt32(d[(k+4)..])})"); } }
      } } }
  }
}
static class Q { public static void GoLayers(string dir,string file,int cls){ var sf=new SF(System.IO.Path.Combine(dir,file)); var map=new Dictionary<long,int>(); for(int i=0;i<sf.Objs.Count;i++) map[sf.Objs[i].pid]=i;
  for(int i=0;i<sf.Objs.Count;i++){ if(sf.Cls(sf.Objs[i].type)!=1) continue; var d=sf.Data(i); int n=BitConverter.ToInt32(d); int o=4; bool has=false; for(int c=0;c<n;c++){ int fid=BitConverter.ToInt32(d[o..]); long pid=BitConverter.ToInt64(d[(o+4)..]); o+=12; if(fid==0&&map.TryGetValue(pid,out var j)&&sf.Cls(sf.Objs[j].type)==cls) has=true; }
   if(!has) continue; int layer=BitConverter.ToInt32(d[o..]); o+=4; int ln=BitConverter.ToInt32(d[o..]); var name=System.Text.Encoding.UTF8.GetString(d.Slice(o+4,ln)); Console.WriteLine($"{file} GO '{name}' layer {layer}"); } } }
