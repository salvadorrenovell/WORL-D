using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using System.Collections.Generic;
namespace WorldDesktop{
class WordQA{
 static void Main(){
 XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
 int failed=0;
 foreach(string layout in new[]{"compact","pretty","tab","run","different","bookmark","literal"}){
 var p=new XElement(w+"p");var revisions=new WordRevisions(w);
 revisions.Emit(p,Model.Obj("author","Edición","before","río","after","mar"),x=>x.Add(new XElement(w+"r",new XElement(w+"t","rí")),new XElement(w+"r",new XElement(w+"t","o"))));
 var ins=p.Element(w+"ins");
 if(layout=="different")ins.SetAttributeValue(w+"author","Otra");
 if(layout=="run")ins.AddBeforeSelf(new XElement(w+"r",new XElement(w+"t"," ")));
 if(layout=="bookmark")ins.AddBeforeSelf(new XElement(w+"bookmarkStart"));
 if(layout=="literal")ins.AddBeforeSelf("texto");
 if(layout=="tab")ins.AddBeforeSelf("\r\n\t");
 revisions.Emit(p,Model.Obj("author","Edición","before","","after"," ¡Adiós!"),x=>{});
 var doc=new XElement(w+"document",new XElement(w+"body",p));
 string xml=doc.ToString(layout=="pretty"?SaveOptions.None:SaveOptions.DisableFormatting);
 using(var reader=System.Xml.XmlReader.Create(new StringReader(xml))){
 var loaded=XDocument.Load(reader);
 var changes=WordRevisions.PrepareImport(loaded,w,new List<string>()).Values.ToArray();
 bool joined=layout=="pretty"||layout=="compact"||layout=="tab";
 bool ok=changes.Length==(joined?2:3)&&changes.Any(c=>Model.S(c,"before")=="río"&&Model.S(c,"after")==(joined?"mar":"")&&Model.S(c,"author")=="Edición")&&changes.Any(c=>Model.S(c,"after")==" ¡Adiós!");
 Console.WriteLine(layout+" "+changes.Length+" "+ok);if(!ok)failed++;
 }
 }
 Environment.ExitCode=failed;
 }
}}
