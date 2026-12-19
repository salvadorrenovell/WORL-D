"""Portable integration tests of the production saga model, graph, file I/O and SQLite.
Adapts the JSON serializer and SQLite library name. No UI, RTF renderer or Word layout.
"""
from pathlib import Path
import tempfile,subprocess,argparse,json
cli=argparse.ArgumentParser(description=__doc__)
cli.add_argument("--dotnet",type=Path,required=True)
cli.add_argument("--compiler",type=Path,required=True)
args=cli.parse_args()
runtime=next((args.dotnet.resolve().parent/"shared/Microsoft.NETCore.App").glob("8.*"))
src=Path(__file__).resolve().parents[1]/"src"
def read(name):return (src/name).read_text(encoding="utf-8")
def cut(s,a,b):return s[s.index(a):s.index(b,s.index(a))]
bridge=read("../tests/library-portable.py")
model=read("Model.cs").replace("using System.Windows.Forms;","").replace("using System.Web.Script.Serialization;","using System.Globalization;")
model=model[:model.index(" public static void Docx(")]+"}\n"+cut(model,"internal static class Catalog","namespace WorldDesktop")
model=model.replace(cut(model," static JavaScriptSerializer Serializer"," static void Require"),cut(bridge,"    internal static string Encode","    internal static void Atomic"))
model=model.replace(cut(model," internal static D DecodeObject(string json){\n    var value=Normalize"," public static D Read"),"")
model=model.replace("    ManuscriptReplacement.ValidateStored(book);","").replace("WordFloating.Key",'"floatingImages"')
glue='using System; using System.Collections.Generic; using System.Drawing; using System.IO; using System.Linq; using System.Globalization; using D=System.Collections.Generic.Dictionary<string,object>; using L=System.Collections.Generic.List<object>; namespace WorldDesktop {\n'
glue+=cut(bridge,"internal static class Locale","internal static class Model")
glue+=cut(read("StoryBoard.cs"),"internal static class StoryBoardSettings","internal sealed class StoryBoardSurface")
glue+=cut(read("Outline.cs"),"internal sealed class ChapterOutline","internal partial class Studio")
glue+=cut(read("Footnotes.cs"),"internal static class Footnotes","internal sealed class WordFootnotes")
glue+=r"""
static class StudioPalette {internal static Dto Current=new Dto();internal class Dto {internal string Key="light";}}
static class Test {
 static void Check(bool success,string label){
    if(!success)throw new Exception(label);
    Console.WriteLine("OK "+label);
 }
 static void Reject(Action operation,string label){
    try{operation();}catch(InvalidDataException){Check(true,label);return;}
    throw new Exception("Accepted "+label);
 }
 static string Id(D d){return Model.S(d,"id");}
 static void Main(string[] args){
    {
        var ed_one=Model.New("I");var series=SagaDocument.Start("Dúo",ed_one);var ed_two=series.Add("II");
        var c1=Draft.Add(ed_one,null,"Capítulo","Luz");var c2=Draft.Add(ed_two,null,"Capítulo","Fin");
        var omitted=Draft.Add(ed_one,null,"Escena","Secreto");omitted["omit"]="1";
        var term=Model.Entry("Río","Lugares");term["publicDefinition"]="水 & sol";term["note"]="privado";
        var ed_hidden=Model.Entry("Clave","Objetos");ed_hidden["publicDefinition"]="privado";
        Model.A(ed_one,"entries").AddRange(new object[]{term,ed_hidden});
        ed_one["chapterPattern"]="{n}. {title}";ed_one["volumePattern"]="{volume} {book}";
        ed_one["dividerPages"]="1";c1["note"]="privado";
        ed_one["paragraphStyles"]=new L{Model.Obj("name","Cita")};ed_two["paragraphStyles"]=new L{Model.Obj("name","Cita")};
        c2["roles"]=new L{"Cita"};
        var before=Model.Encode(series.Pack());
        var chosen=new HashSet<string>{Id(c1),Id(c2)};var approved=new HashSet<string>{Id(term)};
        var publication=PublicationPlan.Build(ed_one,series.Books,chosen,approved);
        var pages=Draft.Nodes(publication);
        Check(pages.Count==5&&Model.Name(pages[1])=="1. Luz"&&Model.Name(pages[3])=="2. Fin","saga reading order and continuous numbers");
        Check(!Model.Encode(publication).Contains("privado")&&Draft.Text(pages[4]).Contains("水"),"only public approved glossary");
        Check((string)Model.A(pages[3],"roles")[0]=="Cita 2"&&Model.Encode(series.Pack())==before,"detached style collision remapping");
        ed_one["resetNumbers"]="1";
        Check(Model.Name(Draft.Nodes(PublicationPlan.Build(ed_one,series.Books,chosen,new HashSet<string>()))[3])=="1. Fin","volume restart");
        chosen.Add(Id(omitted));
        Reject(()=>PublicationPlan.Build(ed_one,series.Books,chosen,approved),"omitted document rejected");
        Reject(()=>PublicationPlan.Heading("{bogus}","a","b",1,1),"invalid token");
    }

    {
        var vol=Model.New("Primer día");var roads=SagaDocument.Start("Rutas",vol);var last=roads.Add("Segundo día");
        var ana=Model.Entry("Ana","Personajes");var bo=Model.Entry("Bo","Personajes");
        var gold=Model.Entry("Oro","Objetos");var east=Model.Entry("Este","Lugares");var west=Model.Entry("Oeste","Lugares");
        var people=new[]{ana,bo,gold,east,west};Model.A(vol,"entries").AddRange(people);
        var start=Draft.Add(vol,null,"Escena","Salida");var finish=Draft.Add(last,null,"Escena","Regreso");
        var fork=Draft.Add(last,null,"Escena","Otra vida");
        start["storyDay"]="-1";start["timeline"]="23:45";
        finish["storyDay"]=fork["storyDay"]="0";finish["timeline"]=fork["timeline"]="00:15";
        finish["worldLine"]="Azul";fork["worldLine"]="Roja";
        Func<string,D,int,D,D,D> movement=(type,owner,units,from,to)=>Model.Obj("kind",type,"who",Id(owner),"units",units,
            "from",Id(from),"to",Id(to),"asset",type=="trip"?"":Id(gold));
        Model.A(start,"worldMoves").Add(movement("trip",ana,30,east,west));
        Model.A(start,"worldMoves").Add(movement("gain",ana,12,null,null));
        Model.A(start,"worldMoves").Add(movement("give",ana,8,null,bo));
        Model.A(finish,"worldMoves").Add(movement("use",bo,8,null,null));
        Model.A(finish,"worldMoves").Add(movement("trip",ana,25,west,east));
        Model.A(fork,"worldMoves").Add(movement("use",bo,7,null,null));
        var documents=roads.Chapters.ToList();
        var report=Draft.World(documents,people,null,finish);
        Check(report.Issues.Count==0&&report.Summary.Any(lineText=>lineText.Contains("00:40"))&&report.Summary.Any(lineText=>lineText.Contains("Bo")&&lineText.EndsWith(" 0")),"exact overnight arrival and transfer across volumes");
        Check(!Draft.World(documents,people).Issues.Any()&&Draft.World(documents,people,null,fork).Summary.Any(lineText=>lineText.Contains("Bo")&&lineText.EndsWith(" 1")),"common stock shared, branches isolated");
        Check(Draft.World(new List<D>{finish,start},people).Issues.Count==0,"flashback sorted by world time");
        finish["timeline"]="00:14";
        Check(Draft.World(documents,people).Issues.Single().Source==start,"one minute collision points to earlier volume");
        finish["timeline"]="00:15";
        var journey=Draft.Moves(finish).Last();journey["from"]=Id(east);journey["to"]=Id(west);
        Check(Draft.World(documents,people).Issues.Single().Scene==finish,"route origin must match previous destination");
        journey["from"]=Id(west);journey["to"]=Id(east);
        var debit=Draft.Moves(finish).First();debit["units"]=9;
        Check(Draft.World(documents,people).Issues.Single().Reason.Contains("-1"),"inventory underflow reported");
        debit["units"]=8;
        Check(Draft.World(documents,people,new HashSet<string>{Id(finish)}).Issues.Single().Reason.Contains("-8"),"publication selection cannot spend omitted inventory");
        Draft.Fact(ana,start,"rol","Guardia",null);Draft.Fact(ana,finish,"rol","Reina",null);
        Draft.Fact(ana,finish,"mapa","leído",bo);Draft.Fact(ana,finish,"mapa","leído",null)["observer"]="reader";
        Check(Model.S(Draft.AsOf(ana,fork,documents,"").Single(),"value")=="Guardia"&&!Draft.AsOf(ana,fork,documents,"reader").Any()&&!Draft.AsOf(ana,fork,documents,Id(bo)).Any(),"alternate knowledge does not leak");
        Draft.SetNeeds(documents,fork,new[]{Id(finish)});
        Check(Draft.CheckOrder(documents).Single().Source==finish,"preparation in different timeline");
        var restoredRoads=SagaDocument.Read(Model.Read(Model.Encode(roads.Pack())));
        Check(Draft.Line(restoredRoads.Chapters.Last())=="Roja"&&!Draft.World(restoredRoads.Chapters.ToList(),Model.Rows(restoredRoads.Current,"entries")).Issues.Any(),"saga ledger and timeline round trip");
        Reject(()=>new EntryDeletion(vol,gold,null,false,false,documents),"protect referenced resource");
        debit["units"]=0;Reject(()=>Draft.Validate(last),"reject nonpositive movement");debit["units"]=8;
        finish["timeline"]="madrugada";Check(Draft.World(documents,people).Issues.Single().Scene==finish,"missing departure time detected");
    }
    {
        var monday=new DateTime(2024,2,26);
        var projectPlan=Model.New("Plan");
        projectPlan["deadline"]="2024-03-03";projectPlan["bookGoal"]=1000;
        WritingPlan.Schedule(projectPlan,31,"2024-02-29, 2024-02-29\n2024-03-03");
        var plan=new WritingPlan(projectPlan,monday,1);
        Check(plan.Days==4&&plan.Needed==250&&plan.Finish(4)==monday.AddDays(4),"working days, leap day and duplicate holidays");
        Check(Enumerable.Range(0,7).Sum(i=>plan.Quota(monday.AddDays(i)))==999&&plan.Quota(monday.AddDays(3))==0,"rounded agenda exactly conserves target");
        Draft.Track(projectPlan,100,monday);
        plan=new WritingPlan(projectPlan,monday,101);
        Check(plan.Needed==250&&plan.TodayLeft==150&&plan.Quota(monday.AddDays(1))==250,"day target stable after writing");
        Draft.Track(projectPlan,300,monday);
        plan=new WritingPlan(projectPlan,monday,401);
        Check(plan.TodayLeft==0&&Enumerable.Range(0,7).Sum(i=>plan.Quota(monday.AddDays(i)))==599,"above target reduces remaining quotas");
        Check(plan.Estimate==null,"no forecast without history");
        for(int i=1;i<=28;i++)if(i<4)Draft.Track(projectPlan,200,monday.AddDays(-i));
        Draft.Track(projectPlan,500,monday.AddDays(-29));Draft.Track(projectPlan,10000,monday.AddDays(1));
        plan=new WritingPlan(projectPlan,monday,401);
        Check(plan.ActiveDays==3&&plan.SampleDays==20&&plan.Pace==30&&plan.PreviousNet==500&&plan.Estimate.HasValue,"two closed periods exclude current and future days");
        var again=Model.Read(Model.Encode(projectPlan));
        Check(WritingPlan.Week(again)==31&&WritingPlan.Breaks(again).Count==2,"weekly plan and exceptions persist");
        var beforePlan=Model.Encode(projectPlan);
        Reject(()=>WritingPlan.Schedule(projectPlan,0,""),"empty work week rejected");
        Reject(()=>WritingPlan.Schedule(projectPlan,31,"2024-02-30"),"invalid holiday rejected");
        Check(beforePlan==Model.Encode(projectPlan),"invalid schedule preserves prior data");
        Check(new WritingPlan(projectPlan,monday.AddDays(5),401).Days==0&&new WritingPlan(projectPlan,monday.AddDays(9),401).Days==0,"weekend only or overdue deadline");
        Check(new WritingPlan(projectPlan,monday,1200).Left==0,"completed volume has no negative deficit");
        int allocations=0;
        for(int mask=1;mask<=127;mask++){
            var simulated=Model.New("X");WritingPlan.Schedule(simulated,mask,"2024-03-02 2024-03-08");
            simulated["deadline"]="2024-03-22";simulated["bookGoal"]=1057;
            var forecast=new WritingPlan(simulated,monday,241);
            var expectedDays=Enumerable.Range(0,26).Select(index=>monday.AddDays(index)).Where(forecast.Working).ToArray();
            if(forecast.Days!=expectedDays.Length||forecast.Finish(forecast.Days)!=expectedDays.Last()||
                expectedDays.Sum(dueDate=>forecast.Quota(dueDate))!=816)throw new Exception("plan mask "+mask);
            allocations++;
        }
        Check(allocations==127,"all 127 weekday masks against day-by-day enumeration");
        var clockBook=Model.New("Tiempo");var meter=new SessionMeter();int pendingSeconds;
        var midnight=monday.AddDays(1);long secondTicks=TimeSpan.TicksPerSecond;
        meter.Reset(0,midnight.AddSeconds(-8));
        Check(meter.Commit(clockBook,secondTicks*8,midnight,120,false,out pendingSeconds)==0&&pendingSeconds==8,"timer pending interval");
        Check(meter.Commit(clockBook,secondTicks*16,midnight.AddSeconds(8),120,false,out pendingSeconds)==16&&WritingActivity.Range(clockBook,monday,midnight)[2]==8,"session splits at midnight");
        Check(meter.Commit(clockBook,secondTicks*20,midnight.AddHours(3),104,false,out pendingSeconds)==4,"forward clock jump grants no extra time");
        Check(meter.Commit(clockBook,secondTicks*23,midnight,100,false,out pendingSeconds)==3,"clock rollback keeps elapsed time");
        meter.Anchor(secondTicks*500,midnight.AddMinutes(10));
        Check(meter.Commit(clockBook,secondTicks*520,midnight.AddMinutes(10).AddSeconds(20),5,false,out pendingSeconds)==5&&WritingActivity.Range(clockBook,monday,midnight.AddDays(1))[2]==28,"pause excluded and final interval capped");
        meter.Reset(0,monday);
        meter.Commit(clockBook,secondTicks*6/10,monday.AddMilliseconds(600),99,true,out pendingSeconds);
        meter.Anchor(secondTicks*100,monday.AddHours(1));
        Check(meter.Commit(clockBook,secondTicks*100+secondTicks*4/10,monday.AddHours(1).AddMilliseconds(400),99,true,out pendingSeconds)==1,"subsecond remainder across pause");
    }
    string file=Path.Combine(args[0],"Saga.world");
    var one=Model.New("La isla");var project=SagaDocument.Start("El archipiélago",one);
    var two=project.Add("海 · नील");var three=project.Add("Último");
    var hero=Model.Entry("Elena","Personajes");var thing=Model.Entry("Marea","Fenómenos");
    Model.A(one,"entries").Add(hero);Model.A(two,"entries").Add(thing);
    Model.A(two,"cats").Add(new L{"Fenómenos","Layers","abc123","",new L{Model.Obj("key","nota","label","Nota","kind","text")}});
    Model.Fields(thing)["nota"]="Salitre";Model.A(thing,"links").Add(Id(hero));
    var a=Model.Chapter("Inicio","I");var b=Model.Chapter("Inicio","II");
    a["html"]="<p>Primer libro</p>";b["html"]="<p>第二章</p>";
    Model.A(one,"chapters").Add(a);Model.A(two,"chapters").Add(b);
    Model.A(hero,"chapters").Add(Id(a));Model.A(hero,"chapters").Add(Id(b));
    Model.A(three,"events").Add(Model.Obj("id",Model.Id(),"title","Encuentro","chapter",Id(a),"participants",new L{Id(hero)}));
    Model.A(two,"relationEdges").Add(Model.Obj("id",Model.Id(),"from",Id(a),"to",Id(b),"type","anticipa","direction","forward"));
    two["paper"]="A5";one["paper"]="6x9";
    StoryBoardSettings.StoreLocation(two,Id(a),new Point(30,40));
    StoryBoardSettings.StoreColor(two,"kind/Typed",Color.Red);
    StoryBoardSettings.SaveView(two,"Saga",StoryBoardView.Create("",0,4,1,0,0,0,"",""));
    project.Publish(two);project.Move(three,0);project.Current=two;
    Check(Model.A(three,"entries").Count==2&&project.Owner(a)==one&&project.Owner(b)==two,"shared universe, local manuscripts");
    var packed=project.Pack();
    string hash=Model.Save(packed,file,false);
    var opened=SagaDocument.Read(Model.Load(file));
    var x=opened.Books[1];var y=opened.Books[2];
    Check(opened.Current==y&&Model.Name(opened.Books[0])=="Último"&&Model.Name(y)=="海 · नील","volume order, active volume and Unicode");
    Check(Model.S(x,"paper")=="6x9"&&Model.S(y,"paper")=="A5"&&Model.A(x,"chapters").Count==1&&Model.S(Model.Rows(y,"chapters").Single(),"html")=="<p>第二章</p>","independent content and publication settings");
    Check(x["entries"]==y["entries"]&&Model.Schema(x,"Fenómenos").Count==1&&Model.S(Model.Fields(Model.Rows(y,"entries").Last()),"nota")=="Salitre","custom schema and fields preserved");
    var graph=new NarrativeGraph(opened.Universe(x));
    Check(graph.NodeCount==5&&!graph.Broken.Any()&&graph.Incident(Id(a),EdgeDirection.Both).Count()==3,"cross-volume chapter edges, events and character appearances");
    Check(StoryBoardSettings.Location(x,Id(a))==new Point(30,40)&&StoryBoardSettings.Views(y).Single().Key=="Saga","shared board and column layout");
    var board=Model.New("Plan");
    var frame=Model.Obj("id","f","name","Misterio 東京","kind","frame","members",new L{Id(a),Id(b)},"hidden","0","rgb",0x4568b6);
    var layer=Model.Obj("id","l","name","Secretos","kind","layer","members",new L{Id(hero),Id(b)},"hidden","1","rgb",0x4568b6);
    StoryBoardSettings.ApplySpace(board,StoryBoardSettings.GroupEdit(board,"f",frame));
    StoryBoardSettings.ApplySpace(board,StoryBoardSettings.GroupEdit(board,"l",layer));
    Check(StoryBoardSettings.Hidden(board).SetEquals(new[]{Id(hero),Id(b)}),"layer visibility does not hide unrelated frame members");
    var pairPositions=new Dictionary<string,Point>{{Id(a),new Point(30,40)},{Id(b),new Point(360,40)}};
    StoryBoardSettings.ApplySpace(board,StoryBoardSettings.Move(board,pairPositions));
    var oldSpace=StoryBoardSettings.Space(board);
    var savedView=StoryBoardView.Create("",0,2,1,0,0,0,"","");
    savedView["space"]=oldSpace;StoryBoardSettings.SaveView(board,"A",savedView);
    pairPositions[Id(a)]=new Point(110,90);pairPositions[Id(b)]=new Point(440,90);
    StoryBoardSettings.ApplySpace(board,StoryBoardSettings.Move(board,pairPositions));
    StoryBoardSettings.ApplySpace(board,StoryBoardSettings.GroupEdit(board,"l",null));
    var boardAgain=Model.Read(Model.Encode(board));
    var snap=(D)StoryBoardSettings.Views(boardAgain).Single().Value["space"];
    var currentBoard=StoryBoardSettings.Space(boardAgain);
    Check(StoryBoardSettings.Differences(snap,currentBoard,"positions").Count()==2&&StoryBoardSettings.Differences(snap,currentBoard,"groups").Single()=="l","named board comparison survives reload");
    var reversedFrame=new D(frame);reversedFrame["members"]=new L{Id(b),Id(a)};
    var sameMembers=StoryBoardSettings.GroupEdit(boardAgain,"f",reversedFrame);
    Check(!StoryBoardSettings.Differences(currentBoard,sameMembers,"groups").Any(),"frame membership independent of insertion order");
    reversedFrame["rgb"]=0x001122;
    Check(StoryBoardSettings.Differences(currentBoard,sameMembers,"groups").Single()=="f","frame colour comparison");
    var dense=new Dictionary<string,Point>();
    for(int i=0;i<20000;i++)dense.Add(i.ToString(),new Point(30+i,40));
    var beforeMove=StoryBoardSettings.Move(Model.New("A"),dense);
    dense["19999"]=new Point(88,99);
    var afterMove=StoryBoardSettings.Move(Model.New("B"),dense);
    Check(StoryBoardSettings.Differences(beforeMove,afterMove,"positions").Single()=="19999","one moved card among 20000 positions");
    StoryBoardSettings.ApplySpace(boardAgain,snap);
    Check(StoryBoardSettings.Location(boardAgain,Id(a))==new Point(30,40)&&StoryBoardSettings.Location(boardAgain,Id(b))==new Point(360,40)&&StoryBoardSettings.Hidden(boardAgain).Count==2,"restore whole spatial layout without modifying view");
    string unchanged=Model.Encode(boardAgain);pairPositions[Id(b)]=new Point(-1,34);
    Reject(()=>StoryBoardSettings.ApplySpace(boardAgain,StoryBoardSettings.Move(boardAgain,pairPositions)),"invalid group move rejected");
    var duplicateGroup=new D(frame);duplicateGroup["members"]=new L{Id(a),Id(a)};
    Reject(()=>StoryBoardSettings.ApplySpace(boardAgain,StoryBoardSettings.GroupEdit(boardAgain,"f",duplicateGroup)),"duplicate membership rejected");
    Check(Model.Encode(boardAgain)==unchanged,"failed spatial edits leave the board intact");
    var deleteTest=SagaDocument.Read(Model.Load(file));var origin=deleteTest.Books[0];
    var original=Model.Rows(origin,"entries").First();var substitute=Model.Entry("Sofía","Personajes");
    Model.A(origin,"entries").Add(substitute);
    new EntryDeletion(origin,original,substitute,true,false,deleteTest.Chapters).Apply();
    Check(Model.A(substitute,"chapters").Count==2,"merge retains appearances in both manuscripts");
    var undo=EntryDeletion.Undo(origin,deleteTest.Chapters);
    Check(Model.A(undo,"chapters").Count==2&&Model.A(substitute,"chapters").Count==0,"undo restores multi-volume bindings");
    Reject(()=>opened.Add("LA ISLA"),"duplicate volume title");
    Reject(()=>opened.Move(x,8),"invalid position");
    var bad=Model.Load(file);
    Model.A(Model.Rows(bad,"volumes").First(),"chapterIds").Add(Id(a));
    Reject(()=>Model.Validate(bad),"chapter owned by two books");
    bad=Model.Load(file);Model.A(Model.Rows(bad,"volumes").Last(),"chapterIds").Clear();
    Reject(()=>Model.Validate(bad),"orphan chapter");
    bad=Model.Load(file);bad["current"]="missing";
    Reject(()=>Model.Validate(bad),"unknown active volume");
    Model.Rows(x,"entries").First()["name"]="Elena II";
    Check(Model.Name(Model.Rows(y,"entries").First())=="Elena II","edit propagates to all windows");
    ProjectStorage.CaptureRecovery(opened.Pack(),file,hash).GetAwaiter().GetResult();
    var recovery=Model.Load(file+ProjectStorage.RecoverySuffix);
    Check(RecoveryJournal.IsJournal(file+ProjectStorage.RecoverySuffix)&&Model.S(recovery,ProjectStorage.RecoveryBaseKey)==hash&&
        Model.Name(Model.Rows(SagaDocument.Read(recovery).Current,"entries").First())=="Elena II","SQLite crash recovery");
    Model.Save(opened.Pack(),file,true);
    Check(Model.Name(Model.Rows(SagaDocument.Read(Model.Load(file+".bak")).Current,"entries").First())=="Elena","previous full saga backup");
    bool refused=false;try{ProjectStorage.Commit(packed,file,hash,true);}catch(ProjectConflictException){refused=true;}
    Check(refused,"external save conflict");
    var incremental=file+".incremental";
    ProjectStorage.CommitIncremental(ProjectStorage.PrepareCommit(opened.Pack()),incremental,null,false);
    Check(SagaDocument.Read(Model.Load(incremental)).Books.Count==3,"incremental project");
    for(int i=0;i<9;i++){
        var volume=opened.Add("Vol "+i);
        for(int j=0;j<90;j++)Model.A(volume,"chapters").Add(Model.Chapter("C"+j,"III"));
    }
    Model.Save(opened.Pack(),file,true);
    var heavy=SagaDocument.Read(Model.Load(file));
    Check(heavy.Chapters.Count()==812&&heavy.Books.Count==12,"12 volumes and 812 chapters");
    var draft=Model.New("Escenas");var lead=Model.Entry("Sofía","Personajes");Model.A(draft,"entries").Add(lead);
    var root=Draft.Add(draft,null,"Acto","I");var ch=Draft.Add(draft,root,"Capítulo","Isla");
    var clue=Draft.Add(draft,ch,"Escena","Luz");var branch=Draft.Add(draft,ch,"Escena","Faro");
    var part=Draft.Add(draft,branch,"Fragmento","Carta");var finale=Draft.Add(draft,null,"Capítulo","Fin");
    part["html"]=Model.Html("á 漢字 हिन्दी 👋\n\nSegundo párrafo.");Model.A(lead,"chapters").Add(Id(part));
    branch["requires"]=Id(clue);branch["storyDay"]=2;clue["storyDay"]=5;finale["storyDay"]=8;
    var state=Draft.Capture(draft);Draft.Move(draft,branch,clue,-1);
    Check(Draft.Alerts(Draft.Nodes(draft)).Count()==1&&Draft.Nodes(draft)[3]==part,"preorder, dependencies, nested branch");
    var prior=Model.Encode(draft);
    Reject(()=>Draft.Move(draft,root,part,0),"reject move onto descendant");
    Check(Model.Encode(draft)==prior,"failed move is atomic");
    Draft.Restore(draft,state);Check(!Draft.Alerts(Draft.Nodes(draft)).Any(),"restore structure");
    Draft.Move(draft,branch,finale,0);
    Check(Draft.Parent(branch)==Id(finale)&&Draft.Nodes(draft).Last()==part&&Draft.Arc(Draft.Nodes(draft),lead).Single()==part,"reparent retains appearance");
    Draft.Restore(draft,state);
    var alt=Draft.Duplicate(draft,branch);var altPart=Draft.Branch(Draft.Nodes(draft),alt).Last();
    Check(Draft.Parent(altPart)==Id(alt)&&!Draft.Included(altPart)&&Draft.Text(altPart)==Draft.Text(part),"alternative branch isolated");
    Draft.Version(part,"v1");part["html"]=Model.Html("Borrador");Draft.RestoreContent(part,Model.Rows(part,"revisions").First());
    Check(Draft.Text(part)==Draft.Text(altPart)&&Model.A(part,"revisions").Count==2,"Unicode restore preserves displaced version");
    Draft.Fact(lead,clue,"rol","Guardia",null);Draft.Fact(lead,branch,"rol","Recluta",null);
    Draft.Fact(lead,clue,"secreto","recibido",lead);
    Draft.Fact(lead,clue,"carta","revelada",null)["observer"]="reader";
    var sequence=Draft.Nodes(draft);
    Check(Model.S(Draft.AsOf(lead,finale,sequence,"").Single(),"value")=="Guardia"&&Model.S(Draft.AsOf(lead,branch,sequence,"").Single(),"value")=="Recluta","flashback independent of reading order");
    Check(Draft.AsOf(lead,branch,sequence,Id(lead)).Count==0&&Draft.AsOf(lead,branch,sequence,"reader").Count==1,"reader and character knowledge differ");
    var morning=Model.Chapter("Mañana","");var night=Model.Chapter("Noche","");
    morning["storyDay"]=night["storyDay"]=1;morning["timeline"]="9:30";night["timeline"]="21:45";
    var hidden=Model.Entry("El testamento","Objetos");Draft.Fact(hidden,night,"sello","abierto",lead);
    Check(Draft.AsOf(hidden,morning,new List<D>{night,morning},Id(lead)).Count==0,"later knowledge on the same day stays hidden");
    Draft.Track(draft,10,DateTime.Today);Draft.Track(draft,-4,DateTime.Today);
    var restored=Model.Read(Model.Encode(draft));var day=Model.Rows(restored,"workDays").Single();
    Check(Model.S(day,"added")=="10"&&Model.S(day,"removed")=="4"&&Draft.Nodes(restored).Count==8,"daily totals and hierarchy survive reopening");
    var invalid=Draft.Nodes(restored)[0];invalid["parentId"]=Id(invalid);
    Reject(()=>Model.Validate(restored),"reject malformed hierarchy");
    var witness=Model.Entry("El testigo","Personajes");Model.A(draft,"entries").Add(witness);
    var substitutePov=Model.Entry("Ana","Personajes");Model.A(draft,"entries").Add(substitutePov);
    part["povId"]=Id(witness);
    new EntryDeletion(draft,witness,substitutePov,true,false).Apply();
    Model.Validate(draft);Check(Model.S(part,"povId")==Id(substitutePov),"POV follows entry merge");
    EntryDeletion.Undo(draft);Check(Model.S(part,"povId")==Id(witness),"recover previous POV");
    Check(new NarrativeGraph(draft).Incident(Id(branch),EdgeDirection.Incoming).Count()>=2,"hierarchy and prerequisite on the board");
    var asset=Path.Combine(args[0],"fichero.txt");File.WriteAllText(asset,"Párrafo de investigación");
    var key=Model.Hash(asset).Replace("-","")+".txt";var folder=Path.Combine(args[0],"WORL-D.media");
    ProjectMedia.Add(asset,folder,key);Model.A(part,"resources").Add(Model.Obj("key",key,"name","nota"));
    var files=ProjectMedia.Keys(Draft.Nodes(draft));var dest=Path.Combine(args[0],"copia","destino.world");
    ProjectMedia.Transfer(files,file,dest);
    var target=Path.Combine(args[0],"copia","WORL-D.media",key);
    Check(File.ReadAllText(target)==File.ReadAllText(asset),"verified Save As resource migration");
    File.WriteAllText(target,"diferente");
    bool preserved=false;try{ProjectMedia.Transfer(files,file,dest);}catch(IOException){preserved=true;}
    Check(preserved&&File.ReadAllText(target)=="diferente","conflicting resource not overwritten");
    {
        var research=Model.New("Biblioteca");var collection=SagaDocument.Start("Mapas",research);
        var continuation=collection.Add("Norte");
        var intro=Draft.Add(research,null,"Escena","La entrada");var exitScene=Draft.Add(continuation,null,"Escena","La salida");
        var monograph=Model.Obj("name","Atlas del mar 日本語","author","Rosa Pérez","year","2020","identifier","10.1234/atlas","key","ref:"+Model.Id(),"notes","privado");
        var firstLink=Research.Link(intro,monograph);
        var quotation=Model.Obj("locator","p. 7","quote","El faro","note","privado");
        Model.A(firstLink,"citations").Add(quotation);
        var otherLink=Research.Link(exitScene,firstLink);
        Check(otherLink==Research.Link(exitScene,firstLink)&&!Research.Quotes(otherLink).Any(),"cross-volume source reuse without duplicate links or leaked quotes");
        Check(Research.Citation(firstLink,quotation)=="«El faro» (Rosa Pérez, 2020, p. 7)","formatted citation and locator");
        Check(ProjectMedia.Keys(collection.Chapters).Length==0,"manual sources require no external attachment");
        var docSource=Research.Link(intro,Model.Obj("key",key,"name","Cuaderno"));
        Research.Link(exitScene,docSource);
        var reread=SagaDocument.Read(Model.Read(Model.Encode(collection.Pack())));
        var libraryRows=Research.Sources(reread.Chapters);
        Check(libraryRows.Count==2&&ProjectMedia.Keys(reread.Chapters).Single()==key,"bibliography and media deduplicate across saga after reload");
        Check(Research.Quotes(Research.Links(reread.Chapters.First()).Single(r=>Research.Manual(Research.Key(r)))).Count()==1,"citation survives saga round trip");
        string outputRis=Research.Export(libraryRows,true);
        Check(outputRis.Contains("DO  - 10.1234/atlas")&&outputRis.Contains("TI  - Atlas del mar 日本語")&&!outputRis.Contains("privado")&&!Research.Export(libraryRows,false).Contains("privado"),"RIS and text bibliography omit private notes");
        var attack=new D(monograph);attack["name"]="Título\r\nER  - injected";
        Check(!Research.Export(new[]{attack},true).Contains("\nER  - injected"),"line breaks cannot add RIS fields");
        Check(Research.Verified(file,key)==Path.Combine(folder,key),"verified resource resolution");
        Reject(()=>Research.Verified(file,"../file.txt"),"reject relative media path");
        bool caught=false;try{Research.Verified(dest,key);}catch(IOException){caught=true;}
        Check(caught,"detect media change on opening");
        quotation["note"]="";quotation["quote"]="";
        Reject(()=>Draft.Validate(research),"empty citation rejected");
        quotation["quote"]="Texto";firstLink["key"]="ref:../../";
        Reject(()=>Draft.Validate(research),"reject malformed manual reference");
    }
    Check(!ProjectMedia.Valid("../relativo.txt"),"invalid resource rejected");
    Check(Draft.Count("東京 mi-casa del río")==5,"Unicode and compound word count");
    var arc=SagaDocument.Start("Ruta",draft);var ending=arc.Add("Retorno");
    var reveal=Draft.Add(ending,null,"Escena","Revelación");
    Draft.SetNeeds(arc.Chapters.ToList(),reveal,new[]{Id(branch),Id(clue),Id(clue)});
    Check(Draft.Needs(reveal).Count()==2&&Draft.CheckOrder(arc.Chapters.ToList()).Count()==0,"multiple cross-volume prerequisites");
    var priorState=Model.Encode(clue);
    Reject(()=>Draft.SetNeeds(arc.Chapters.ToList(),clue,new[]{Id(reveal)}),"circular preparation rejected");
    Check(Model.Encode(clue)==priorState,"dependency conflict preserves prior selection");
    var oneOnly=new HashSet<string>{Id(reveal)};
    Check(Draft.CheckOrder(arc.Chapters.ToList(),oneOnly).Count()==2,"publication checks selected prerequisites");
    arc.Move(ending,0);
    Check(Draft.CheckOrder(arc.Chapters.ToList()).Count()==2,"volume order invalidates two prerequisites");
    arc.Move(ending,1);
    var packedSeries=arc.Pack();var sourcePath=Path.Combine(args[0],"version.world");
    Model.Save(packedSeries,sourcePath,false);
    var fileHash=Model.Hash(sourcePath);
    var vault=ProjectVault.Write(sourcePath,"Primera 海",ProjectStorage.PrepareCommit(packedSeries),files);
    var another=ProjectVault.Write(sourcePath,"Segunda",ProjectStorage.PrepareCommit(packedSeries),files);
    Check(ProjectVault.List(sourcePath).Length==2&&Directory.GetFiles(Path.Combine(ProjectVault.Folder(sourcePath),"WORL-D.media")).Length==1,"full snapshots deduplicate media");
    File.Delete(Path.Combine(folder,key));
    var recoveredPath=Path.Combine(args[0],"recuperado","versión.world");
    ProjectVault.Recover(vault,recoveredPath);
    var complete=SagaDocument.Read(Model.Load(recoveredPath));
    Check(complete.Books.Count==2&&Draft.Needs(Draft.Nodes(complete.Books[1]).Single()).Count()==2&&
        Model.Rows(complete.Current,"entries").Any(e=>Id(e)==Id(lead))&&File.ReadAllText(Path.Combine(args[0],"recuperado","WORL-D.media",key))==File.ReadAllText(asset),
        "recover manuscripts, dependencies, shared universe and media without live assets");
    bool blocked=false;
    try{ProjectVault.Recover(vault,sourcePath);}catch(IOException){blocked=true;}
    Check(blocked&&Model.Hash(sourcePath)==fileHash,"recovery cannot overwrite working project");
    File.AppendAllText(another," ");
    Reject(()=>ProjectVault.Read(another),"tampering detected on parseable version");
    File.WriteAllText(Path.Combine(ProjectVault.Folder(sourcePath),"WORL-D.media",key),"alterado");
    string broken=Path.Combine(args[0],"sinmedios","fallo.world");
    blocked=false;try{ProjectVault.Recover(vault,broken);}catch(IOException){blocked=true;}
    Check(blocked&&!File.Exists(broken)&&Model.Hash(sourcePath)==fileHash,"corrupt media prevents incomplete project publication");
    var logbook=Model.New("Calendario");var jan=new DateTime(2024,1,1);
    WritingActivity.Record(logbook,jan.AddSeconds(15.7),45);
    Draft.Track(logbook,30,jan);Draft.Track(logbook,-6,jan);
    WritingActivity.Record(logbook,new DateTime(2024,3,1),90);
    logbook=Model.Read(Model.Encode(logbook));
    Check(WritingActivity.Monday(jan.AddDays(6))==jan&&WritingActivity.Range(logbook,jan,jan.AddDays(7)).SequenceEqual(new[]{30,6,15}),"Monday week, year boundary and word deltas survive reload");
    Check(WritingActivity.Range(logbook,jan.AddDays(-1),jan)[2]==30&&WritingActivity.Range(logbook,jan.AddMonths(1),jan.AddMonths(2))[2]==90,"midnight split and leap month");
    Check(WritingActivity.Csv(logbook).Contains("2024-01-01;30;6;24;15"),"activity CSV with net words and seconds");
    Model.Rows(logbook,"workDays").First()["date"]="2024-02-31";
    blocked=false;try{Model.Read(Model.Encode(logbook));}catch(InvalidDataException){blocked=true;}
    Check(blocked,"invalid calendar date rejected");
    var novel=Model.New("S0");var big=SagaDocument.Start("Stress",novel);
    string sample=String.Join(" ",Enumerable.Repeat("puerto",600));
    for(int vol=0;vol<20;vol++){
        var bk=vol==0?novel:big.Add("S"+vol);var section=Draft.Add(bk,null,"Capítulo","A");
        for(int i=0;i<250;i++){
            var item=Model.Chapter("E"+i,"");item["parentId"]=Id(section);item["kind"]="Escena";item["html"]=Model.Html(sample);Model.A(bk,"chapters").Add(item);
        }
    }
    var refs=Enumerable.Range(0,10000).Select(i=>Model.Entry("F"+i,"Personajes")).ToArray();
    Model.A(novel,"entries").AddRange(refs.Cast<object>());
    for(int i=0;i<refs.Length;i++)for(int j=1;j<=5;j++)Model.A(refs[i],"links").Add(Id(refs[(i+j)%refs.Length]));
    var stamp=System.Diagnostics.Stopwatch.StartNew();
    string largeFile=Path.Combine(args[0],"Stress.world");Model.Save(big.Pack(),largeFile,false);
    var roundtrip=SagaDocument.Read(Model.Load(largeFile));
    Check(roundtrip.Books.Count==20&&roundtrip.Chapters.Count(n=>Draft.Kind(n)=="Escena"&&Draft.Text(n)==sample)==5000&&
        Model.Rows(roundtrip.Current,"entries").Sum(n=>Model.A(n,"links").Count)==50000,"3M words, 20 books, 5000 scenes, 10000 entries, 50000 links (model only)");
    Console.WriteLine("Stress round trip ms="+stamp.ElapsedMilliseconds+" bytes="+new FileInfo(largeFile).Length);
    var lookupTimer=System.Diagnostics.Stopwatch.StartNew();
    var orderedLabels=roundtrip.Chapters.Select(doc=>Model.Name(roundtrip.Owner(doc))+"  /  "+Model.Name(doc)).ToArray();
    long scanTicks=lookupTimer.ElapsedTicks;
    lookupTimer.Restart();
    var dialogIndex=roundtrip.ChapterLabels();
    var fastLabels=roundtrip.Chapters.Select(doc=>dialogIndex[doc]).ToArray();
    long indexTicks=lookupTimer.ElapsedTicks;
    Check(orderedLabels.SequenceEqual(fastLabels),"same volume and title for every row of the large selection");
    Console.WriteLine("Selection labels scan ticks="+scanTicks+" indexed ticks="+indexTicks+" Hz="+System.Diagnostics.Stopwatch.Frequency);


 }
}
}
"""
with tempfile.TemporaryDirectory() as work:
    temp=Path(work)
    assembly=temp/"Saga.dll"
    files={"Model.cs":model,"Test.cs":glue,"RecoveryJournal.cs":read("RecoveryJournal.cs").replace("winsqlite3.dll","libsqlite3.so.0")}
    files["Model.cs"]=files["Model.cs"].replace("return raw.GetInt32();","return raw.TryGetInt32(out int i)?(object)i:raw.GetInt64();").replace("out int i","out i").replace("case System.Text.Json.JsonValueKind.Number:","case System.Text.Json.JsonValueKind.Number:int i;")
    for name,data in files.items():(temp/name).write_text(data,encoding="utf-8")
    subprocess.run([str(args.dotnet),str(args.compiler),"-nologo","-noconfig","-nostdlib+","-langversion:5","-out:"+str(assembly),
            *[f"-r:{path}" for path in runtime.glob("*.dll")],*map(str,temp.glob("*.cs")),
            *[str(src/(n+".cs")) for n in ("NarrativeDraft","SagaDocument","NarrativeGraph","ProjectStorage","Continuity")]],check=True)
    (temp/"Saga.runtimeconfig.json").write_text(json.dumps({"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":runtime.name}}}))
    subprocess.run([str(args.dotnet),str(assembly),str(temp)],check=True)
