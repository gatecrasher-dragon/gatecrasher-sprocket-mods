// Minimal minidump reader: exception record, faulting module, and stack-memory return addresses inside known modules.
using System; using System.IO; using System.Linq; using System.Text; using System.Collections.Generic;
class P {
 static void Main(string[] a){
  var b=File.ReadAllBytes(a[0]);
  uint n=BitConverter.ToUInt32(b,8), dir=BitConverter.ToUInt32(b,12);
  var mods=new List<(ulong lo,ulong hi,string name)>(); ulong exAddr=0; uint code=0; uint tid=0; ulong rsp=0; byte[] ctx=null;
  var threads=new List<(uint id,ulong stackLo,uint size,uint rva,uint ctxRva)>(); var mem=new List<(ulong lo,uint size,uint rva)>();
  for(int i=0;i<n;i++){ int o=(int)dir+i*12; uint type=BitConverter.ToUInt32(b,o), size=BitConverter.ToUInt32(b,o+4), rva=BitConverter.ToUInt32(b,o+8);
   if(type==4){ uint cnt=BitConverter.ToUInt32(b,(int)rva); for(int k=0;k<cnt;k++){ int m=(int)rva+4+k*108; ulong bas=BitConverter.ToUInt64(b,m); uint sz=BitConverter.ToUInt32(b,m+8); uint nr=BitConverter.ToUInt32(b,m+20); uint len=BitConverter.ToUInt32(b,(int)nr); string nm=Encoding.Unicode.GetString(b,(int)nr+4,(int)len); mods.Add((bas,bas+sz,Path.GetFileName(nm))); } }
   if(type==6){ tid=BitConverter.ToUInt32(b,(int)rva); code=BitConverter.ToUInt32(b,(int)rva+8); exAddr=BitConverter.ToUInt64(b,(int)rva+24); uint crva=BitConverter.ToUInt32(b,(int)rva+8+152+4); ctx=b.Skip((int)crva).Take(1232).ToArray(); rsp=BitConverter.ToUInt64(ctx,0x98); }
   if(type==3){ uint cnt=BitConverter.ToUInt32(b,(int)rva); for(int k=0;k<cnt;k++){ int t=(int)rva+4+k*48; threads.Add((BitConverter.ToUInt32(b,t),BitConverter.ToUInt64(b,t+24),BitConverter.ToUInt32(b,t+32),BitConverter.ToUInt32(b,t+36),BitConverter.ToUInt32(b,t+44))); } }
  }
  string Where(ulong x){ foreach(var m in mods) if(x>=m.lo&&x<m.hi) return $"{m.name}+0x{x-m.lo:X}"; return null; }
  Console.WriteLine($"exception 0x{code:X8} at 0x{exAddr:X} = {Where(exAddr)} thread {tid}");
  if(ctx!=null){ Console.WriteLine($"rip=0x{BitConverter.ToUInt64(ctx,0xF8):X} rsp=0x{rsp:X} rcx=0x{BitConverter.ToUInt64(ctx,0x80):X} rdx=0x{BitConverter.ToUInt64(ctx,0x88):X}"); }
  var th=threads.FirstOrDefault(t=>t.id==tid);
  if(th.size>0){ ulong lo=th.stackLo; int shown=0; for(uint off=0;off+8<=th.size && shown<60;off+=8){ ulong addr=lo+off; if(addr<rsp) continue; ulong v=BitConverter.ToUInt64(b,(int)(th.rva+off)); var w=Where(v); if(w!=null && !w.StartsWith("ntdll")&&!w.StartsWith("KERNEL")) { Console.WriteLine($"  [rsp+0x{addr-rsp:X}] 0x{v:X} {w}"); shown++; } } }
 }
}
