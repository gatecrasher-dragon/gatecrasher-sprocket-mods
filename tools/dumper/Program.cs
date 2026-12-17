using System; using System.IO; using System.Linq; using Mono.Cecil;
class P { static void Main(string[] a){
 var dir=a[0]; var outDir=a[1]; Directory.CreateDirectory(outDir);
 var res=new DefaultAssemblyResolver(); res.AddSearchDirectory(dir);
 foreach(var f in Directory.GetFiles(dir,"*.dll")){
  var n=Path.GetFileNameWithoutExtension(f);
  if(!(n.StartsWith("Sprocket")||n=="Assembly-CSharp"||n=="DynamicGUI")) continue;
  AssemblyDefinition asm; try{asm=AssemblyDefinition.ReadAssembly(f,new ReaderParameters{AssemblyResolver=res});}catch{continue;}
  using var w=new StreamWriter(Path.Combine(outDir,n+".txt"));
  foreach(var t in asm.MainModule.GetTypes()){
   if(t.Name.StartsWith("<")||t.Name.Contains("__")&&t.Name.Contains("Il2Cpp")) {}
   w.WriteLine($"TYPE {t.FullName} : {t.BaseType?.FullName} {(t.HasInterfaces? "["+string.Join(",",t.Interfaces.Select(i=>i.InterfaceType.Name))+"]":"")}");
   foreach(var fl in t.Fields){ if(fl.Name.StartsWith("NativeFieldInfoPtr")||fl.Name.StartsWith("NativeMethodInfoPtr")) continue; w.WriteLine($"  F {(fl.IsStatic?"static ":"")}{fl.FieldType.FullName} {fl.Name}");}
   foreach(var p in t.Properties) w.WriteLine($"  P {p.PropertyType.FullName} {p.Name}");
   foreach(var m in t.Methods){ if(m.IsGetter||m.IsSetter) continue; w.WriteLine($"  M {(m.IsStatic?"static ":"")}{m.ReturnType.FullName} {m.Name}({string.Join(", ",m.Parameters.Select(p=>p.ParameterType.FullName+" "+p.Name))})");}
  }
 }
}}

