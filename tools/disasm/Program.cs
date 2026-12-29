using System; using System.Linq; using System.IO; using LibCpp2IL; using AssetRipper.Primitives;
using Iced.Intel;
class P { static void Main(string[] a){
 var root=a[0];
 LibCpp2IlMain.Settings.AllowManualMetadataAndCodeRegInput=false;
 bool ok=LibCpp2IlMain.LoadFromFile(Path.Combine(root,"GameAssembly.dll"), Path.Combine(root,@"Sprocket_Data\il2cpp_data\Metadata\global-metadata.dat"), UnityVersion.Parse("6000.3.21f1"));
 Console.WriteLine("loaded "+ok);
 var md=LibCpp2IlMain.TheMetadata; var bin=LibCpp2IlMain.Binary;
 var filters=a.Skip(1).ToArray(); var names=new System.Collections.Generic.Dictionary<ulong,string>(); foreach(var tt in md.typeDefs) foreach(var mm in tt.Methods ?? Array.Empty<LibCpp2IL.Metadata.Il2CppMethodDefinition>()) { if(mm.MethodPointer!=0 && !names.ContainsKey(mm.MethodPointer)) names[mm.MethodPointer]=tt.FullName+"::"+mm.Name; }
 if(filters.Length>0 && filters[0]=="FIELDS"){ foreach(var tt in md.typeDefs){ if(!filters.Skip(1).Any(f=>tt.FullName.EndsWith(f))) continue; Console.WriteLine("== "+tt.FullName); var fi=tt.FieldInfos; if(fi==null) continue; foreach(var f in fi){ Console.WriteLine("  "+string.Join(" | ",f.GetType().GetFields().Select(x=>x.Name+"="+x.GetValue(f)).Concat(f.GetType().GetProperties().Select(x=>{try{return x.Name+"="+x.GetValue(f);}catch{return x.Name+"=?";}})))); } } return; }
 if(filters.Length>0 && filters[0]=="RVADATA"){ object sec=md.metadataHeader.GetType().GetField("fieldAndParameterDefaultValueData").GetValue(md.metadataHeader); Console.WriteLine("sec: "+string.Join(",",sec.GetType().GetFields().Select(x=>x.Name+"="+x.GetValue(sec)))); var mGet=md.GetType().GetMethods().Where(x=>x.Name.StartsWith("GetFieldDefault")).ToArray(); foreach(var mm in mGet) Console.WriteLine("sig: "+mm); foreach(var tt in md.typeDefs){ if(!tt.FullName.Contains("PrivateImplementationDetails")) continue; var fi=tt.FieldInfos; if(fi==null) continue; foreach(var f in fi){ var nm=f.Field.Name; if(!filters.Skip(1).Any(x=>nm.StartsWith(x))) continue; object fdv=null; foreach(var mm in mGet){ var ps=mm.GetParameters(); if(ps.Length==1 && ps[0].ParameterType.IsInstanceOfType(f.Field)){ fdv=mm.Invoke(md,new object[]{f.Field}); } } Console.WriteLine(nm+" fdv="+(fdv==null?"null":string.Join(",",fdv.GetType().GetFields().Select(x=>x.Name+"="+x.GetValue(fdv))))); } } return; }
 if(filters.Length>0 && filters[0]=="LIST"){ foreach(var kv in names.OrderBy(k=>k.Value)) if(filters.Skip(1).All(f=>kv.Value.Contains(f))) Console.WriteLine($"0x{kv.Key:X} {kv.Value}"); return; }
 if(filters.Length>0 && filters[0]=="WHERE"){ var st=names.Keys.OrderBy(x=>x).ToArray(); foreach(var f in filters.Skip(1)){ ulong va=Convert.ToUInt64(f,16); if(va<0x180000000UL) va+=0x180000000UL; int k=Array.BinarySearch(st,va); if(k<0) k=~k-1; Console.WriteLine(k>=0?$"0x{va:X} in {names[st[k]]} (+0x{va-st[k]:X}, start 0x{st[k]:X}; next method at 0x{(k+1<st.Length?st[k+1]:0):X})":$"0x{va:X} ?"); } return; }
 if(filters.Length>0 && filters[0]=="STRVA"){ var bytes=bin.GetRawBinaryContent(); foreach(var f in filters.Skip(1)){ long off=(long)bin.MapVirtualAddressToRaw(Convert.ToUInt64(f,16)); int e=(int)off; while(bytes[e]!=0) e++; Console.WriteLine(f+" = "+System.Text.Encoding.ASCII.GetString(bytes,(int)off,e-(int)off)); } return; }
 if(filters.Length>0 && filters[0]=="XREF"){ var bytes=bin.GetRawBinaryContent(); var starts=names.Keys.OrderBy(x=>x).ToArray(); foreach(var f in filters.Skip(1)){ ulong target=names.First(kv=>kv.Value.EndsWith(f)).Key; Console.WriteLine("== callers of "+names[target]); ulong tRaw=(ulong)bin.MapVirtualAddressToRaw(target); long delta=(long)target-(long)tRaw; for(long i=0;i<bytes.Length-5;i++){ if(bytes[i]!=0xE8) continue; long rel=BitConverter.ToInt32(bytes,(int)i+1); ulong dst=(ulong)(i+5+rel); if(dst!=tRaw) continue; ulong va=(ulong)(i+delta); int k=Array.BinarySearch(starts,va); if(k<0) k=~k-1; Console.WriteLine($"  0x{va:X} in {(k>=0?names[starts[k]]:"?")}"); } } return; }
 if(filters.Length>0 && filters[0]=="DBL"){ var bytes=bin.GetRawBinaryContent(); foreach(var f in filters.Skip(1)){ long off=(long)bin.MapVirtualAddressToRaw(Convert.ToUInt64(f,16)); Console.WriteLine(f+" = "+BitConverter.ToDouble(bytes,(int)off)+"  (as float "+BitConverter.ToSingle(bytes,(int)off)+")"); } return; }
 if(filters.Length>0 && filters[0].StartsWith("FLOATVA")){ var bytes=bin.GetRawBinaryContent(); foreach(var f in filters){ ulong va=Convert.ToUInt64(f.Substring(7),16); long off=(long)bin.MapVirtualAddressToRaw(va); Console.WriteLine(f+" = "+BitConverter.ToSingle(bytes,(int)off)); } return; }
 if(filters.Length>0 && filters[0].StartsWith("RAWVA")){ foreach(var f in filters){ ulong va=Convert.ToUInt64(f.Substring(5),16); Console.WriteLine("===== RAW 0x"+va.ToString("X")); var bytes=bin.GetRawBinaryContent(); long off=(long)bin.MapVirtualAddressToRaw(va); var code=new byte[600]; Array.Copy(bytes,off,code,0,600); var dec=Decoder.Create(64,new ByteArrayCodeReader(code)); dec.IP=va; var fmt=new IntelFormatter(); var sb=new StringOutput(); for(int i=0;i<60;i++){ var ins=dec.Decode(); fmt.Format(ins,sb); string ann=""; if(ins.Mnemonic==Mnemonic.Call && ins.Op0Kind==OpKind.NearBranch64 && names.TryGetValue(ins.NearBranch64,out var nm)) ann="   ; "+nm; Console.WriteLine($"{ins.IP:X}  {sb.ToStringAndReset()}{ann}"); if(ins.Mnemonic==Mnemonic.Int3) break; } } return; }
 foreach(var t in md.typeDefs){
  var tn=t.FullName;
  foreach(var m in t.Methods ?? Array.Empty<LibCpp2IL.Metadata.Il2CppMethodDefinition>()){
   var full=tn+"::"+m.Name;
   if(!filters.Any(f=>full.EndsWith(f))) continue;
   ulong va=m.MethodPointer;
   Console.WriteLine($"===== {full} VA=0x{va:X}");
   if(va==0) continue;
   var bytes=bin.GetRawBinaryContent(); long off=(long)bin.MapVirtualAddressToRaw(va);
   var code=new byte[16000]; Array.Copy(bytes,off,code,0,Math.Min(16000,bytes.Length-off));
   var dec=Decoder.Create(64,new ByteArrayCodeReader(code)); dec.IP=va;
   var fmt=new IntelFormatter(); var sb=new StringOutput(); int n=0;
   while(dec.IP<va+(ulong)code.Length && n<6000){ var ins=dec.Decode(); fmt.Format(ins,sb); string ann=""; if(ins.Mnemonic==Mnemonic.Call && ins.Op0Kind==OpKind.NearBranch64 && names.TryGetValue(ins.NearBranch64,out var nm)) ann="   ; "+nm; Console.WriteLine($"{ins.IP:X}  {sb.ToStringAndReset()}{ann}"); n++; if(ins.Mnemonic==Mnemonic.Int3 && n>3) break; }
  }
 }
}}








