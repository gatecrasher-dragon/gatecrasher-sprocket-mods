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
