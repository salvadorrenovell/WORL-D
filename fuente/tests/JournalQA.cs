using System;
using System.IO;
using System.Linq;
using D=System.Collections.Generic.Dictionary<string,object>;
using L=System.Collections.Generic.List<object>;
namespace WorldDesktop {
internal class JournalQA {
 static string Hash(D value){using(var sha=System.Security.Cryptography.SHA256.Create())return Convert.ToBase64String(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(Model.Encode(value))));}
 static void Main(){
 var t=typeof(ManuscriptReplacement);
 var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static;
 var snapshot=t.GetMethod("Snapshot",flags);var stamp=t.GetMethod("Stamp",flags);
 int n=0;
 foreach(bool old in new[]{false,true})foreach(bool rich in new[]{false,true})foreach(string op in new[]{"replacement","image","table","proposal"}){
 var book=Model.New("Test");var c=Model.Chapter("Test","I");Model.A(book,"chapters").Add(c);
 c["html"]=Model.Html("Antes");if(rich)c["nativeRtf"]=@"{\rtf1 Antes}";
 c["roles"]=new L{"Cuerpo"}; c["comments"]=new L{Model.Obj("text","Test")};
 var before=(D)snapshot.Invoke(null,new object[]{c});
 c["html"]=Model.Html("Después");c["nativeRtf"]=@"{\rtf1 Despues}";
 var state=new D(before);state["html"]=c["html"];state["nativeRtf"]=c["nativeRtf"];
 var after=old?Hash(state):(string)stamp.Invoke(null,new object[]{state});
 book["manuscriptReplacement"]=Model.Obj("operation",op,"chapters",new L{Model.Obj("id",c["id"],"before",before,"after",after,"matches",1)});
 string path=Path.Combine(Path.GetTempPath(),Model.Id()+".world");
 try{Model.Save(book,path,false);book=Model.Load(path);}finally{File.Delete(path);}
 c=Model.Rows(book,"chapters").Single();
 foreach(string key in new[]{"html","nativeRtf","roles","comments"}){
 var original=c[key];c[key]=original is L?(object)new L():"cambio";
 string prior=Model.Encode(book);bool rejected=false;
 try{ManuscriptReplacement.Undo(book);}catch(InvalidDataException){rejected=true;}
 if(!rejected||prior!=Model.Encode(book))throw new Exception("overwrite "+key);
 c[key]=original;
 }
 var now=(D)snapshot.Invoke(null,new object[]{c});
 Console.WriteLine(op+" legacy="+old+" rich="+rich+" "+String.Join(",",state.Keys)+" vs "+String.Join(",",now.Keys));
 ManuscriptReplacement.Undo(book);
 if(Model.Encode((D)snapshot.Invoke(null,new object[]{c}))!=Model.Encode(before))throw new Exception("restore");
 n++;
 }
 Console.WriteLine("OK "+n+" restores and "+n*4+" stale edits blocked");
 }
}}
