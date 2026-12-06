"""Run the production library model and storage workflow on the portable CLR."""
import argparse
import json
from pathlib import Path
import subprocess
import tempfile

cli = argparse.ArgumentParser(description=__doc__)
cli.add_argument("--dotnet", type=Path, required=True)
cli.add_argument("--compiler", type=Path, required=True)
args = cli.parse_args()
runtime = next((args.dotnet.resolve().parent / "shared/Microsoft.NETCore.App").glob("8.*"))
root = Path(__file__).resolve().parents[1]
source = (root / "src/NovelLibrary.cs").read_text(encoding="utf-8")
# The editor's .NET Framework JSON serializer and Windows replacement routine
# are exercised in --verify-library. Here only their platform edges are adapted.
bridge = r"""
namespace WorldDesktop {
internal static class Locale {
    internal static string T(string message){return message;}
    internal static string F(string message,params object[] args){return String.Format(message,args);}
}
internal static class Model {
    internal static D Obj(params object[] entries){
        var fields=new D();for(int i=0;i<entries.Length;i+=2)fields[(string)entries[i]]=entries[i+1];return fields;
    }
    internal static string Id(){return Guid.NewGuid().ToString("N");}
    internal static string S(D row,string key){
        object raw;return row!=null&&row.TryGetValue(key,out raw)?Convert.ToString(raw,CultureInfo.InvariantCulture):"";
    }
    internal static L A(D row,string key){return (L)row[key];}
    internal static IEnumerable<D> Rows(D row,string key){return A(row,key).Cast<D>();}
    internal static string Encode(D data){return System.Text.Json.JsonSerializer.Serialize(data);}
    internal static D DecodeObject(string json){
        try{
            using(var doc=System.Text.Json.JsonDocument.Parse(json))return (D)Decode(doc.RootElement);
        }catch(System.Text.Json.JsonException error){throw new InvalidDataException(error.Message,error);}
    }
    static object Decode(System.Text.Json.JsonElement raw){
        switch(raw.ValueKind){
            case System.Text.Json.JsonValueKind.Object:return raw.EnumerateObject().ToDictionary(item=>item.Name,item=>Decode(item.Value));
            case System.Text.Json.JsonValueKind.Array:return raw.EnumerateArray().Select(Decode).ToList();
            case System.Text.Json.JsonValueKind.Number:return raw.GetInt32();
            case System.Text.Json.JsonValueKind.True:return true;
            case System.Text.Json.JsonValueKind.False:return false;
            case System.Text.Json.JsonValueKind.String:return raw.GetString();
            default:return null;
        }
    }
    internal static void Atomic(string dest,Action<string> write,bool backup){
        string temp=dest+".tmp";
        try{
            write(temp);
            if(backup)File.Copy(dest,dest+".bak",true);
            File.Move(temp,dest,true);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
internal static class ProjectStorage {
    internal static FileStream AcquireLease(string path){
        return new FileStream(path+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None,8,FileOptions.DeleteOnClose);
    }
}
static class Test {
    static void Main(string[] args){
        CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("es-ES");
        LibraryChecks.Run(args[0]);
        Console.WriteLine("OK: migración, búsqueda, sagas, orden de volúmenes, copias, relocalización, archivo y recuperación.");
    }
}
}
"""
with tempfile.TemporaryDirectory() as work:
    temp = Path(work)
    code = temp / "Test.cs"
    code.write_text(source + bridge, encoding="utf-8")
    assembly = temp / "Test.dll"
    subprocess.run([str(args.dotnet), str(args.compiler), "-nologo", "-noconfig", "-nostdlib+",
        "-langversion:5", "-out:" + str(assembly), *[f"-r:{path}" for path in runtime.glob("*.dll")], str(code)], check=True)
    (temp / "Test.runtimeconfig.json").write_text(json.dumps({
        "runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":runtime.name}}}))
    subprocess.run([str(args.dotnet), str(assembly), str(temp / "fixtures")], check=True)
