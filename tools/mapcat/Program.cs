using System.Text;
using System.Numerics;

record Ref(SF F, int I){ public long Pid=>F.Objs[I].pid; public int Cls=>F.Cls(F.Objs[I].type); public string Key=>System.IO.Path.GetFileName(F.Path)+":"+Pid; }

static class W {
  public static string Dir;
  static Dictionary<string,SF> files=new(StringComparer.OrdinalIgnoreCase);
  static Dictionary<SF,Dictionary<long,int>> idx=new();
  public static SF Get(string name){ name=System.IO.Path.GetFileName(name); if(files.TryGetValue(name,out var f)) return f; var p=System.IO.Path.Combine(Dir,name); f= File.Exists(p)? new SF(p):null; files[name]=f; if(f!=null){ var d=new Dictionary<long,int>(); for(int i=0;i<f.Objs.Count;i++) d[f.Objs[i].pid]=i; idx[f]=d; } return f; }
  public static Ref Resolve(SF from,int fid,long pid){ if(pid==0) return null; SF t; if(fid==0) t=from; else { if(fid<0||fid>from.Externals.Count) return null; t=Get(from.Externals[fid-1]); } if(t==null) return null; return idx[t].TryGetValue(pid,out var i)? new Ref(t,i):null; }
  public static Ref RP(SF from, ReadOnlySpan<byte> d, int o){ if(o+12>d.Length) return null; return Resolve(from,BitConverter.ToInt32(d[o..]),BitConverter.ToInt64(d[(o+4)..])); }
  public static string RStr(ReadOnlySpan<byte> d, ref int o){ int n=BitConverter.ToInt32(d[o..]); o+=4; if(n<0||n>d.Length-o) throw new Exception("bad str"); var s=Encoding.UTF8.GetString(d.Slice(o,n)); o+=n; while(o%4!=0) o++; return s; }
  public static string Name(Ref r){ if(r==null) return "null"; var d=r.F.Data(r.I); int o=0; try{ if(r.Cls==1){ int n=BitConverter.ToInt32(d); o=4+n*12+4; } return RStr(d,ref o);}catch{return "?";} }
  static Dictionary<string,string> scriptNames=new();
  public static string Script(Ref mb){ var d=mb.F.Data(mb.I); var s=RP(mb.F,d,16); if(s==null) return "?"; if(scriptNames.TryGetValue(s.Key,out var n)) return n; var sd=s.F.Data(s.I); int o=0; RStr(sd,ref o); o+=4; o+=16; var cn=RStr(sd,ref o); var ns=RStr(sd,ref o); n=(ns.Length>0?ns+".":"")+cn; scriptNames[s.Key]=n; return n; }
  // --- GameObject
  public static (List<Ref> comps,int layer,string name,bool active) GO(Ref g){ var d=g.F.Data(g.I); int n=BitConverter.ToInt32(d); var l=new List<Ref>(); int o=4; for(int c=0;c<n;c++){ var r=RP(g.F,d,o); if(r!=null) l.Add(r); o+=12; } int layer=BitConverter.ToInt32(d[o..]); o+=4; var name=RStr(d,ref o); o+=2; bool act=d[o]!=0; return (l,layer,name,act); }
  public static Ref CompGO(Ref c)=>RP(c.F,c.F.Data(c.I),0);
  // Transform: go(12) rot(16) pos(12) scale(12) children vec, father
  public static (Quaternion rot, Vector3 pos, Vector3 scale, List<Ref> children, Ref father) TR(Ref t){ var d=t.F.Data(t.I); int o=12; var q=new Quaternion(F(d,o),F(d,o+4),F(d,o+8),F(d,o+12)); o+=16; var p=new Vector3(F(d,o),F(d,o+4),F(d,o+8)); o+=12; var s=new Vector3(F(d,o),F(d,o+4),F(d,o+8)); o+=12; int n=BitConverter.ToInt32(d[o..]); o+=4; var ch=new List<Ref>(); for(int i=0;i<n;i++){ var r=RP(t.F,d,o); if(r!=null) ch.Add(r); o+=12; } var fa=RP(t.F,d,o); return (q,p,s,ch,fa); }
  public static float F(ReadOnlySpan<byte> d,int o)=>BitConverter.ToSingle(d[o..]);
  // Mesh bounds from submeshes
  static Dictionary<string,(string,Vector3,Vector3,int)> meshCache=new();
  public static (string name, Vector3 min, Vector3 max, int verts) Mesh(Ref m){ if(meshCache.TryGetValue(m.Key,out var c)) return c; var d=m.F.Data(m.I); int o=0; var name=RStr(d,ref o); int n=BitConverter.ToInt32(d[o..]); o+=4; var mn=new Vector3(float.MaxValue); var mx=new Vector3(float.MinValue); int vc=0;
    for(int i=0;i<n && i<256;i++){ int b=o+i*48; vc+=BitConverter.ToInt32(d[(b+20)..]); var ce=new Vector3(F(d,b+24),F(d,b+28),F(d,b+32)); var ex=new Vector3(F(d,b+36),F(d,b+40),F(d,b+44)); mn=Vector3.Min(mn,ce-ex); mx=Vector3.Max(mx,ce+ex); }
    c=(name,mn,mx,vc); meshCache[m.Key]=c; return c; }
  // find vector<PPtr> of class cls (materials) heuristically
  public static List<Ref> FindPPtrVec(Ref comp,int cls,int start=12){ var d=comp.F.Data(comp.I); for(int o=start;o+4<=d.Length;o+=4){ int n=BitConverter.ToInt32(d[o..]); if(n<1||n>32||o+4+n*12>d.Length) continue; var l=new List<Ref>(); bool ok=true; for(int i=0;i<n;i++){ var r=RP(comp.F,d,o+4+i*12); if(r==null||r.Cls!=cls){ ok=false; break;} l.Add(r);} if(ok) return l; } return new(); }
  public static Ref FindPPtr(Ref comp,int cls,int start=12){ var d=comp.F.Data(comp.I); for(int o=start;o+12<=d.Length;o+=4){ var r=RP(comp.F,d,o); if(r!=null&&r.Cls==cls) return r; } return null; }
  static Dictionary<string,string> shaderCache=new();
  public static string ShaderName(Ref mat){ var d=mat.F.Data(mat.I); int o=0; RStr(d,ref o); var s=RP(mat.F,d,o); if(s==null) return "?"; if(shaderCache.TryGetValue(s.Key,out var n)) return n; var sd=s.F.Data(s.I); n="?";
    // scan for a plausible shader name string
    for(int k=0;k+8<sd.Length && k<400000;k+=4){ int len=BitConverter.ToInt32(sd[k..]); if(len<4||len>80||k+4+len>sd.Length) continue; bool ok=true; for(int j=0;j<len;j++){ byte b=sd[k+4+j]; if(b<32||b>126){ok=false;break;} } if(!ok) continue; var str=Encoding.ASCII.GetString(sd.Slice(k+4,len)); if(str.Contains((char)47) && !str.Contains((char)61) && !str.Contains((char)40) && char.IsLetter(str[0])){ n=str; break; } }
    shaderCache[s.Key]=n; return n; }
}

static class Prog {
  static void Main(string[] a){ W.Dir=a[0]; var mode=a[1];
    if(mode=="tree") Tree(a[2]);
    else if(mode=="names") Names(a[2],int.Parse(a[3]));
    else if(mode=="classes") Classes(a[2]); else if(mode=="terrain") Terr.Scan(a[2]); else if(mode=="terrain2") Terr2.Run(a[2]); else if(mode=="props") Props.Print(a[2]); else if(mode=="res") Res.Run(); else if(mode=="meshflags") MeshFlags.Run(a[2],a[3]); else if(mode=="rootgos") RootGos.Run(a[2]); else if(mode=="mbrefs") MbRefs.Run(a[2],a[3]); else if(mode=="findgo") FindGo.Run(a.Skip(2).ToArray()); else if(mode=="hex"){ var f=W.Get(a[2]); var r=W.Resolve(f,0,long.Parse(a[3])); var d=r.F.Data(r.I); int s=int.Parse(a[4]), n=int.Parse(a[5]); for(int k=s;k<Math.Min(d.Length,s+n);k+=16) Console.WriteLine(k.ToString().PadLeft(8)+" "+Convert.ToHexString(d.Slice(k,Math.Min(16,d.Length-k)))); }
  }
  static void Classes(string file){ var f=W.Get(file); var c=new Dictionary<int,int>(); foreach(var o in f.Objs){ int k=f.Cls(o.type); c[k]=c.GetValueOrDefault(k)+1; } foreach(var kv in c.OrderBy(x=>x.Key)) Console.WriteLine($"{kv.Key} {kv.Value}"); Console.WriteLine("ext: "+string.Join(", ",f.Externals)); }
  static void Names(string file,int cls){ var f=W.Get(file); for(int i=0;i<f.Objs.Count;i++) if(f.Cls(f.Objs[i].type)==cls) Console.WriteLine($"{f.Objs[i].pid}\t{W.Name(new Ref(f,i))}"); }
  public static string Desc(Ref c){
    switch(c.Cls){
      case 4: return "";
      case 33: { var m=W.RP(c.F,c.F.Data(c.I),12); if(m==null) return "MF(null)"; var (n,mn,mx,v)=W.Mesh(m); var s=mx-mn; return $"MF({n} {s.X:0.#}x{s.Y:0.#}x{s.Z:0.#} v{v} @{System.IO.Path.GetFileName(m.F.Path)})"; }
      case 23: case 137: { var mats=W.FindPPtrVec(c,21); return (c.Cls==23?"MR":"SMR")+"["+string.Join(",",mats.Select(m=>W.Name(m)+"<"+W.ShaderName(m)+">"))+"]"; }
      case 64: { var m=W.RP(c.F,c.F.Data(c.I),52); return "MeshCol("+(m==null?"null":W.Name(m))+")"; }
      case 65: { var d=c.F.Data(c.I); return $"Box{(d[36]!=0?"Trig":"")}({W.F(d,44):0.#}x{W.F(d,48):0.#}x{W.F(d,52):0.#})"; }
      case 135: return "SphereCol"; case 136: return "CapsCol";
      case 54: return "RB"; case 205: return "LODGroup"; case 208: return "NavObstacle";
      case 218: return "Terrain"; case 154: return "TerrainCol";
      case 114: return "MB:"+W.Script(c);
      default: return "cls"+c.Cls;
    }
  }
  static void Tree(string file){ var f=W.Get(file);
    for(int i=0;i<f.Objs.Count;i++){ if(f.Cls(f.Objs[i].type)!=4) continue; var t=new Ref(f,i); var tr=W.TR(t); if(tr.father!=null) continue; Walk(t,0); } }
  public static void WalkPub(Ref t,int d)=>Walk(t,d);
  static void Walk(Ref t,int depth){ var tr=W.TR(t); var go=W.CompGO(t); var g=W.GO(go);
    var comps=string.Join(" ",g.comps.Select(Desc).Where(s=>s!=""));
    Console.WriteLine($"{new string(' ',depth*2)}{g.name} L{g.layer}{(g.active?"":" OFF")} p({tr.pos.X:0},{tr.pos.Y:0},{tr.pos.Z:0}) s{tr.scale.X:0.##} {comps}");
    foreach(var c in tr.children) Walk(c,depth+1); }
}
static class Terr {
  public static void Scan(string file){ var f=W.Get(file);
    for(int i=0;i<f.Objs.Count;i++){ if(f.Cls(f.Objs[i].type)!=218) continue; var t=new Ref(f,i); var go=W.GO(W.CompGO(t)); var td=W.FindPPtr(t,156,12); if(td==null){ Console.WriteLine($"Terrain {go.name}: no TD"); continue; }
      var d=td.F.Data(td.I); Console.WriteLine($"== Terrain GO '{go.name}' active={go.active} TD '{W.Name(td)}' @{System.IO.Path.GetFileName(td.F.Path)} size {d.Length}");
      int o=0; W.RStr(d,ref o); int nl=BitConverter.ToInt32(d[o..]); o+=4; for(int k=0;k<nl;k++){ var l=W.RP(td.F,d,o); o+=12; Console.WriteLine($"   layer {k}: {(l==null?"null":W.Name(l)+" cls"+l.Cls)}"); }
      for(int k=o;k+12<=d.Length;k+=4){ int fid=BitConverter.ToInt32(d[k..]); if(fid<0||fid>td.F.Externals.Count) continue; long pid=BitConverter.ToInt64(d[(k+4)..]); if(pid==0) continue; var r=W.Resolve(td.F,fid,pid); if(r==null) continue; if(r.Cls is 1 or 28 or 48 or 21 or 1953259897) Console.WriteLine($"   @{k} cls{r.Cls} {W.Name(r)} ({fid}:{pid})"); }
    } }
}
static class Terr2 {
  static bool GoOrNull(SF f,ReadOnlySpan<byte> d,int o,int cls,out Ref r){ r=null; int fid=BitConverter.ToInt32(d[o..]); long pid=BitConverter.ToInt64(d[(o+4)..]); if(fid==0&&pid==0) return true; r=W.Resolve(f,fid,pid); return r!=null&&r.Cls==cls; }
  public record Info(string Name,string File,List<string> Layers,List<(string go,string tex)> Details,List<(string go,int count)> Trees,int TreeTotal);
  public static Info Parse(Ref td){ var d=td.F.Data(td.I); var f=td.F; int o=0; var name=W.RStr(d,ref o); int nl=BitConverter.ToInt32(d[o..]); o+=4; var layers=new List<string>(); for(int k=0;k<nl;k++){ var l=W.RP(f,d,o); o+=12; layers.Add(l==null?"null":LayerDesc(l)); }
    var det=new List<(string,string)>(); int detEnd=o;
    for(int k=o;k+4+116<=d.Length;k+=4){ int n=BitConverter.ToInt32(d[k..]); if(n<1||n>64||k+4+n*116>d.Length) continue; bool ok=true; var tmp=new List<(string,string)>(); for(int j=0;j<n&&ok;j++){ int b=k+4+j*116; if(!GoOrNull(f,d,b,1,out var g)||!GoOrNull(f,d,b+12,28,out var t)||(g==null&&t==null)){ok=false;break;} float w=W.F(d,b+24); if(!(w>0&&w<100)){ok=false;break;} tmp.Add((g==null?"-":W.Name(g),t==null?"-":W.Name(t))); } if(ok){ det=tmp; detEnd=k+4+n*116; break; } }
    var trees=new List<(string,int)>(); int total=0;
    for(int k=detEnd;k+4+20<=d.Length;k+=4){ int n=BitConverter.ToInt32(d[k..]); if(n<1||n>256||k+4+n*20>d.Length) continue; bool ok=true; var tmp=new List<Ref>(); for(int j=0;j<n;j++){ int b=k+4+j*20; if(!GoOrNull(f,d,b,1,out var g)||g==null){ok=false;break;} float bf=W.F(d,b+12); if(!(bf>=0&&bf<100)){ok=false;break;} tmp.Add(g);} if(!ok) continue;
      // tree instances before
      var counts=new int[n]; int found=-1; for(int N=(k-4)/36; N>=1; N--){ if(BitConverter.ToInt32(d[(k-4-36*N)..])==N){ int s0=k-36*N; bool v=true; for(int j=0;j<N;j++){ int ix=BitConverter.ToInt32(d[(s0+j*36+32)..]); float px=W.F(d,s0+j*36); if(ix<0||ix>=n||!(px>=-0.01f&&px<=1.01f)){v=false;break;} } if(v){found=N;break;} } }
      if(found>0){ int s=k-36*found; for(int j=0;j<found;j++){ int ix=BitConverter.ToInt32(d[(s+j*36+32)..]); if(ix>=0&&ix<n) counts[ix]++; } total=found; }
      for(int j=0;j<n;j++) trees.Add((W.Name(tmp[j]),counts[j])); break; }
    return new Info(name,System.IO.Path.GetFileName(f.Path),layers,det,trees,total); }
  static string LayerDesc(Ref l){ var d=l.F.Data(l.I); int o=0; var n=W.RStr(d,ref o); var dif=W.RP(l.F,d,o); var nrm=W.RP(l.F,d,o+12); var msk=W.RP(l.F,d,o+24); float ts=W.F(d,o+36); return $"{n} (diffuse {(dif==null?"-":W.Name(dif))}, normal {(nrm==null?"-":W.Name(nrm))}, mask {(msk==null?"-":W.Name(msk))}, tile {ts:0.#}m)"; }
  public static void Run(string file){ var f=W.Get(file);
    for(int i=0;i<f.Objs.Count;i++){ if(f.Cls(f.Objs[i].type)!=218) continue; var t=new Ref(f,i); var go=W.GO(W.CompGO(t)); var td=W.FindPPtr(t,156,12); if(td==null) continue; var info=Parse(td);
      Console.WriteLine($"== {go.name} active={go.active} TD '{info.Name}' @{info.File}");
      foreach(var l in info.Layers) Console.WriteLine("  L "+l);
      foreach(var x in info.Details) Console.WriteLine($"  D {x.go} | {x.tex}");
      foreach(var x in info.Trees) Console.WriteLine($"  T {x.go} x{x.count}");
      Console.WriteLine($"  trees total {info.TreeTotal}"); } }
}
class PropAgg { public string Name; public int Count, Active; public HashSet<int> Layers=new(); public Dictionary<string,int> Comps=new(); public Dictionary<string,int> Parents=new();
  public HashSet<string> Meshes=new(), Mats=new(), MeshFiles=new(); public Vector3 SizeMin=new(float.MaxValue), SizeMax=new(float.MinValue); public float ScMin=float.MaxValue, ScMax=0; public bool Batched; public int Children; public Dictionary<string,int> Names=new(); public List<Vector3> Pos=new(); }
static class Props {
  static readonly string[] SkipMB={"Mission","GameMode","SpawnPoint","WorldBounds","Stage","Objective","VehicleSpawner","GameController","PlayerControl","VehicleDesigner","Camera","Canvas","UI.","TMPro"};
  static readonly string[] NoRecMB={"Volume","Reflection","LightData","EnvironmentController","WindController","Artillery","AudioSource","PeriodicAudio","NavMeshSurface","StaticLightingSky","LensFlare"};
  public static string Norm(string n){ n=System.Text.RegularExpressions.Regex.Replace(n,@"\s*\(\d+\)$",""); n=System.Text.RegularExpressions.Regex.Replace(n,@"\s*\(\d+\)$",""); return n.Trim(); }
  static bool Interesting(Ref go,out List<string> tags){ var g=W.GO(go); tags=new(); foreach(var c in g.comps){ switch(c.Cls){ case 33: case 23: case 137: tags.Add("R"); break; case 64: tags.Add("MeshCol"); break; case 65: { var d=c.F.Data(c.I); tags.Add(d[36]!=0?"BoxTrig":"Box"); break; } case 135: tags.Add("SphereCol"); break; case 136: tags.Add("CapsCol"); break; case 205: tags.Add("LODGroup"); break; case 208: tags.Add("NavObstacle"); break; case 54: tags.Add("RB"); break; case 218: tags.Add("Terrain"); break; case 114: { var s=W.Script(c); tags.Add("MB:"+s); break; } } } return tags.Any(t=>t=="R"||t.Contains("Col")||t=="Box"||t=="BoxTrig"||t=="LODGroup"||t=="RB"||t.Contains("HardObstacle")||t.Contains("SoftObstacle")||t.Contains("Destruct")||t.Contains("RAM")||t.Contains("NavMeshModifier")||t.Contains("FluidDrag")||t.Contains("ObjectsPool")||t.Contains("MineField")||t.Contains("ObjectArrayGenerator")||t.Contains("DecalProjector")); }
  public static Dictionary<string,PropAgg> Run(string file){ var f=W.Get(file); var agg=new Dictionary<string,PropAgg>(); var containers=new Dictionary<string,int>();
    for(int i=0;i<f.Objs.Count;i++){ if(f.Cls(f.Objs[i].type)!=4) continue; var t=new Ref(f,i); if(W.TR(t).father!=null) continue; Walk(t,"<root>",agg,containers,Matrix4x4.Identity); }
    return agg; }
  static void Walk(Ref t,string parent,Dictionary<string,PropAgg> agg,Dictionary<string,int> containers,Matrix4x4 parentWorld){ var tr=W.TR(t); var go=W.CompGO(t); var g=W.GO(go);
    var local=Matrix4x4.CreateScale(tr.scale)*Matrix4x4.CreateFromQuaternion(tr.rot)*Matrix4x4.CreateTranslation(tr.pos); var world=local*parentWorld;
    if(g.layer==5) return; List<string> tags;
    bool inter=Interesting(go,out tags);
    if(tags.Any(x=>x.StartsWith("MB:")&&SkipMB.Any(s=>x.Contains(s)))) return;
    if(tags.Contains("Terrain")) return;
    if(tags.Any(x=>x.StartsWith("MB:")&&NoRecMB.Any(s=>x.Contains(s)))) inter=false;
    if(!inter && tags.Contains("NavObstacle") && tr.children.Count==0) inter=true;
    if(!inter && g.name.StartsWith("prefab",StringComparison.OrdinalIgnoreCase) && tr.children.Count>0) inter=true;
    if(!inter){ foreach(var c in tr.children) Walk(c,Norm(g.name),agg,containers,world); return; }
    var a=new PropAgg{Name=Norm(g.name)};
    a.Count++; if(g.active) a.Active++; a.Parents[parent]=a.Parents.GetValueOrDefault(parent)+1; a.Children=Math.Max(a.Children,tr.children.Count);
    var wp=Vector3.Transform(Vector3.Zero,world); a.Pos.Add(wp);
    float sc=tr.scale.X; a.ScMin=Math.Min(a.ScMin,sc); a.ScMax=Math.Max(a.ScMax,sc);
    var comps=new HashSet<string>(); Collect(t,Matrix4x4.Identity,a,comps,true);
    foreach(var c in comps) a.Comps[c]=1; Merge(agg,a); }
  public static string Norm2(string n){ string p; do{ p=n; n=System.Text.RegularExpressions.Regex.Replace(Norm(n),@"[_ ]?\d+$","").Trim(); }while(n!=p); return n; }
  static void Merge(Dictionary<string,PropAgg> agg,PropAgg a){ var rm=a.Meshes.Where(m=>!m.StartsWith("col:")).OrderBy(x=>x).ToList(); var key= rm.Count>0? string.Join("|",rm) : a.Meshes.Count>0? string.Join("|",a.Meshes.OrderBy(x=>x)) : "name:"+Norm2(a.Name)+(a.Batched?"|B":"");
    if(!agg.TryGetValue(key,out var b)){ a.Names[a.Name]=1; agg[key]=a; return; }
    b.Count+=a.Count; b.Active+=a.Active; b.Names[a.Name]=b.Names.GetValueOrDefault(a.Name)+1; foreach(var l in a.Layers) b.Layers.Add(l); foreach(var kv in a.Comps) b.Comps[kv.Key]=b.Comps.GetValueOrDefault(kv.Key)+kv.Value; foreach(var kv in a.Parents) b.Parents[kv.Key]=b.Parents.GetValueOrDefault(kv.Key)+kv.Value; foreach(var m in a.Meshes) b.Meshes.Add(m); foreach(var m in a.Mats) b.Mats.Add(m); foreach(var m in a.MeshFiles) b.MeshFiles.Add(m); b.SizeMin=Vector3.Min(b.SizeMin,a.SizeMin); b.SizeMax=Vector3.Max(b.SizeMax,a.SizeMax); b.ScMin=Math.Min(b.ScMin,a.ScMin); b.ScMax=Math.Max(b.ScMax,a.ScMax); b.Batched|=a.Batched; b.Pos.AddRange(a.Pos); }
  static void Collect(Ref t,Matrix4x4 rel,PropAgg a,HashSet<string> comps,bool isRoot){ var tr=W.TR(t); var g=W.GO(W.CompGO(t)); a.Layers.Add(g.layer);
    var local= isRoot? Matrix4x4.Identity : Matrix4x4.CreateScale(tr.scale)*Matrix4x4.CreateFromQuaternion(tr.rot)*Matrix4x4.CreateTranslation(tr.pos); var m=local*rel;
    foreach(var c in g.comps){ switch(c.Cls){
      case 33: { var mr=W.RP(c.F,c.F.Data(c.I),12); if(mr==null) break; var (n,mn,mx,v)=W.Mesh(mr); if(n.StartsWith("Combined Mesh")){ a.Batched=true; break; } a.Meshes.Add(n); a.MeshFiles.Add(System.IO.Path.GetFileName(mr.F.Path)); if(!n.Contains("LOD")||n.Contains("LOD0")||true){ foreach(var cr in Corners(mn,mx)){ var p=Vector3.Transform(cr,m); a.SizeMin=Vector3.Min(a.SizeMin,p); a.SizeMax=Vector3.Max(a.SizeMax,p);} } break; }
      case 23: case 137: foreach(var mat in W.FindPPtrVec(c,21)) a.Mats.Add(W.Name(mat)+" <"+W.ShaderName(mat)+">"); break;
      case 64: { var mm=W.RP(c.F,c.F.Data(c.I),52); comps.Add((c.F.Data(c.I)[44]!=0?"ConvexMeshCol":"MeshCol")+(mm!=null&&W.Name(mm).StartsWith("Combined")?"(batched)":"")); if(mm!=null&&!W.Name(mm).StartsWith("Combined")){ var (n,mn,mx,v)=W.Mesh(mm); a.Meshes.Add("col:"+n); } break; }
      case 65: { var d=c.F.Data(c.I); comps.Add(d[36]!=0?"BoxTrig":"Box"); var sz=new Vector3(W.F(d,44),W.F(d,48),W.F(d,52)); var ce=new Vector3(W.F(d,56),W.F(d,60),W.F(d,64)); foreach(var cr in Corners(ce-sz/2,ce+sz/2)){ var p=Vector3.Transform(cr,m); a.SizeMin=Vector3.Min(a.SizeMin,p); a.SizeMax=Vector3.Max(a.SizeMax,p);} break; }
      case 135: comps.Add("SphereCol"); break; case 136: comps.Add("CapsCol"); break; case 205: comps.Add("LODGroup"); break; case 208: comps.Add("NavObstacle"); break; case 54: comps.Add("RB"); break;
      case 114: { var s=W.Script(c); if(!s.Contains("HDAdditional")) comps.Add(s.Split('.').Last()); break; }
      case 4: break; default: if(c.Cls!=4&&c.Cls!=33) comps.Add("cls"+c.Cls); break; } }
    foreach(var ch in tr.children) Collect(ch,m,a,comps,false); }
  static IEnumerable<Vector3> Corners(Vector3 a,Vector3 b){ for(int i=0;i<8;i++) yield return new Vector3((i&1)!=0?a.X:b.X,(i&2)!=0?a.Y:b.Y,(i&4)!=0?a.Z:b.Z); }
  public static void Print(string file){ var agg=Run(file);
    foreach(var a in agg.Values.OrderByDescending(x=>x.Count)){ var s=a.SizeMax-a.SizeMin; string size= a.SizeMin.X==float.MaxValue? "?" : $"{s.X:0.#}x{s.Y:0.#}x{s.Z:0.#}";
      var dn=a.Names.GroupBy(kv=>Norm2(kv.Key)).OrderByDescending(gq=>gq.Sum(kv=>kv.Value)).Select(gq=>gq.Key).ToList(); Console.WriteLine($"{string.Join(" / ",dn.Take(3))}{(dn.Count>3?" /…":"")}\tx{a.Count}{(a.Active<a.Count?$" ({a.Count-a.Active} off)":"")}\tsize {size}{(a.ScMax-a.ScMin>0.01||Math.Abs(a.ScMax-1)>0.01?$" scale {a.ScMin:0.##}-{a.ScMax:0.##}":"")}\tL[{string.Join(",",a.Layers.OrderBy(x=>x))}]\t{string.Join(" ",a.Comps.Select(kv=>kv.Key+(kv.Value<a.Count?$"({kv.Value})":"")))}{(a.Batched?" BATCHED":"")}\tparents[{string.Join(", ",a.Parents.OrderByDescending(p=>p.Value).Take(3).Select(p=>p.Key+":"+p.Value))}]\tmeshes[{string.Join(", ",a.Meshes.Take(5))}{(a.Meshes.Count>5?",…":"")}] @{string.Join(",",a.MeshFiles)}\tmats[{string.Join("; ",a.Mats.Take(4))}]"); } }
}
static class FindGo {
  public static void Run(string[] names){ var files=new List<string>(); for(int n=0;n<=28;n++) files.Add($"sharedassets{n}.assets"); files.Add("resources.assets"); for(int n=17;n<=28;n++) files.Add($"level{n}");
    var want=new HashSet<string>(names);
    foreach(var fn in files){ var f=W.Get(fn); if(f==null) continue; for(int i=0;i<f.Objs.Count;i++){ if(f.Cls(f.Objs[i].type)!=1) continue; var g=new Ref(f,i); string nm; try{ nm=W.GO(g).name; }catch{continue;} if(!want.Contains(nm)) continue; var t=W.GO(g).comps.FirstOrDefault(c=>c.Cls==4); if(t==null||W.TR(t).father!=null) continue; Console.WriteLine($"##### {nm} in {fn}"); Prog.WalkPub(t,1); } } }
}
static class Res { public static void Run(){ var f=W.Get("globalgamemanagers"); for(int i=0;i<f.Objs.Count;i++){ if(f.Cls(f.Objs[i].type)!=147) continue; var d=f.Data(i); int o=0; int n=BitConverter.ToInt32(d); o=4; for(int k=0;k<n;k++){ var s=W.RStr(d,ref o); var r=W.RP(f,d,o); o+=12; Console.WriteLine($"{s}\t{(r==null?"?":"cls"+r.Cls+" "+System.IO.Path.GetFileName(r.F.Path))}"); } } } }
static class MbRefs { public static void Run(string file,string want){ var f=W.Get(file); for(int i=0;i<f.Objs.Count;i++){ if(f.Cls(f.Objs[i].type)!=114) continue; var r=new Ref(f,i); var s=W.Script(r); if(!s.Contains(want)) continue; var d=f.Data(i); var hits=new Dictionary<string,int>(); for(int k=28;k+12<=d.Length;k+=4){ int fid=BitConverter.ToInt32(d[k..]); if(fid<0||fid>f.Externals.Count) continue; long pid=BitConverter.ToInt64(d[(k+4)..]); if(pid==0) continue; var t=W.Resolve(f,fid,pid); if(t==null) continue; if(t.Cls is 1 or 21 or 43 or 1953259897 or 28){ var key="cls"+t.Cls+" "+W.Name(t); hits[key]=hits.GetValueOrDefault(key)+1; } } Console.WriteLine($"-- {s} pid {f.Objs[i].pid} size {d.Length}: "+string.Join(", ",hits.Select(h=>h.Key+(h.Value>1?"×"+h.Value:"")))); } } }
static class RootGos { public static void Run(string file){ var f=W.Get(file); for(int i=0;i<f.Objs.Count;i++){ if(f.Cls(f.Objs[i].type)!=1) continue; var g=W.GO(new Ref(f,i)); var t=g.comps.FirstOrDefault(c=>c.Cls==4); if(t==null||W.TR(t).father!=null) continue; Console.WriteLine($"{file}\t{g.name}"); } } }
static class MeshFlags { public static void Run(string file,string filter){ var f=W.Get(file); for(int i=0;i<f.Objs.Count;i++){ if(f.Cls(f.Objs[i].type)!=43) continue; var d=f.Data(i); int o=0; var n=W.RStr(d,ref o); if(!n.Contains(filter)) continue; int sm=BitConverter.ToInt32(d[o..]); o+=4+sm*48; var ints=new List<int>(); for(int k=0;k<9;k++){ ints.Add(BitConverter.ToInt32(d[(o+k*4)..])); } int b=o+36; Console.WriteLine($"{n}: submeshes {sm} tail ints [{string.Join(",",ints)}] bytes comp={d[b]} readable={d[b+1]} keepV={d[b+2]} keepI={d[b+3]}"); } } }
