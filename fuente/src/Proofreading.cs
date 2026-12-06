using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace WorldDesktop {
internal static class Proofreading {
    internal static readonly string[] Names={"Español","English","Français","Italiano","हिन्दी","日本語","简体中文","繁體中文"};
    internal static readonly string[] Codes={"es","en","fr","it","hi","ja","zh-Hans","zh-Hant"};
    static readonly string[][] Dialects={
        new[]{"es-ES","es-MX"}, new[]{"en-GB","en-US"}, new[]{"fr-FR","fr-CA"}, new[]{"it-IT"},
        new[]{"hi-IN"}, new[]{"ja-JP"}, new[]{"zh-CN","zh-SG","zh-Hans"},new[]{"zh-TW","zh-HK","zh-Hant"}
    };

    [ComImport,Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Factory {
        IEnumString SupportedLanguages();
        [return:MarshalAs(UnmanagedType.Bool)] bool IsSupported([MarshalAs(UnmanagedType.LPWStr)]string tag);
        Checker Create([MarshalAs(UnmanagedType.LPWStr)]string tag);
    }
    [ComImport,Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Checker {
        [return:MarshalAs(UnmanagedType.LPWStr)] string LanguageTag();
        ErrorList Check([MarshalAs(UnmanagedType.LPWStr)]string text);
        IEnumString Suggest([MarshalAs(UnmanagedType.LPWStr)]string word);
    }
    [ComImport,Guid("803E3BD4-2828-4410-8290-418D1D73C762"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ErrorList {
        [PreserveSig] int Next(out SpellError error);
    }
    [ComImport,Guid("B7C82D61-FBE8-4B47-9B27-6C0D2E0DE0A3"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface SpellError {
        uint Start();
        uint Length();
        int Action();
        [return:MarshalAs(UnmanagedType.LPWStr)] string Replacement();
    }

    internal sealed class Issue {
        internal readonly int Start,Length;
        internal readonly string Source,Rule;
        internal readonly string[] Suggestions;
        internal Issue(int start,string source,string rule,params string[] suggestions){
            Start=start;Length=source.Length;Source=source;Rule=rule;Suggestions=suggestions;
        }
    }

    internal sealed class Result {
        internal string Dictionary="";
        internal readonly List<Issue> Issues=new List<Issue>();
    }

    static void Release(object instance){if(instance!=null&&Marshal.IsComObject(instance))Marshal.ReleaseComObject(instance);}
    static IEnumerable<string> Suggestions(Checker checker,string word){
        IEnumString values=null;
        try{
            values=checker.Suggest(word);if(values==null)yield break;
            var buffer=new string[1];
            for(int i=0;i<8&&values.Next(1,buffer,IntPtr.Zero)==0;i++)yield return buffer[0];
        }finally{Release(values);}
    }
    static void CheckSlice(Checker checker,string slice,int start,List<Issue> issues,CancellationToken cancel){
        ErrorList errors=null;
        try{
            errors=checker.Check(slice);if(errors==null)return;
            SpellError error;
            while(errors.Next(out error)==0&&error!=null){
                try{
                    cancel.ThrowIfCancellationRequested();
                    long offset=error.Start(),length=error.Length();
                    if(length==0||offset+length>slice.Length)continue;
                    string word=slice.Substring((int)offset,(int)length);
                    int action=error.Action();
                    string[] options;
                    if(action==1)options=Suggestions(checker,word).Where(value=>value!=null).Distinct().ToArray();
                    else if(action==2)options=new[]{error.Replacement()??""};
                    else if(action==3)options=new[]{""};
                    else continue;
                    issues.Add(new Issue(start+(int)offset,word,"Ortografía",options));
                    if(issues.Count>=2000)return;
                }finally{Release(error);}
            }
        }finally{Release(errors);}
    }

    static readonly Regex RepeatedSpace=new Regex(@"(?<=\S) {2,}(?=\S)",RegexOptions.CultureInvariant);
    static readonly Regex RepeatedWord=new Regex(@"(?<![\p{L}\p{M}])([\p{L}\p{M}]{2,}) +\1(?![\p{L}\p{M}])",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex RepeatedMarks=new Regex(@"([。；、，：])\1+",RegexOptions.CultureInvariant);
    internal static IEnumerable<Issue> Typography(string text,int language){
        foreach(Match space in RepeatedSpace.Matches(text))yield return new Issue(space.Index,space.Value,"Espacios repetidos"," ");
        if(language<=4){
            foreach(Match word in RepeatedWord.Matches(text))
                yield return new Issue(word.Index,word.Value,"Palabra repetida",word.Groups[1].Value);
        }else{
            foreach(Match mark in RepeatedMarks.Matches(text))
                yield return new Issue(mark.Index,mark.Value,"Puntuación repetida",mark.Groups[1].Value);
        }
    }

    internal static Result Review(string text,int language,bool spelling,bool typography,CancellationToken cancel){
        var result=new Result();
        if(spelling){
            Factory factory=null;Checker checker=null;
            try{
                factory=(Factory)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC"),true));
                foreach(string tag in Dialects[language]){
                    if(!factory.IsSupported(tag))continue;
                    checker=factory.Create(tag);result.Dictionary=tag;break;
                }
                if(checker!=null){
                    for(int start=0;start<text.Length&&result.Issues.Count<2000;){
                        cancel.ThrowIfCancellationRequested();
                        int end=Math.Min(start+3000,text.Length);
                        if(end<text.Length){
                            int cut=text.LastIndexOfAny(new[]{' ','\t','\n','\u0007','。','、'},end-1,end-start);
                            if(cut>start)end=cut+1;
                            else if(Char.IsHighSurrogate(text[end-1]))end--;
                        }
                        string part=text.Substring(start,end-start).Replace('\uFFF9',' ').Replace('\uFFFB',' ')
                            .Replace('\uFFFC',' ').Replace('\u0007',' ').Replace('\0',' ');
                        CheckSlice(checker,part,start,result.Issues,cancel);
                        start=end;
                    }
                    result.Issues.RemoveAll(issue=>String.CompareOrdinal(text,issue.Start,issue.Source,0,issue.Length)!=0);
                }
            }catch(COMException){
                result.Dictionary="";result.Issues.Clear();
            }finally{Release(checker);Release(factory);}
        }
        if(typography)
            foreach(var issue in Typography(text,language).Take(2000)){
                cancel.ThrowIfCancellationRequested();result.Issues.Add(issue);
            }
        result.Issues.Sort((a,b)=>a.Start.CompareTo(b.Start));
        return result;
    }
}

internal partial class Studio {
    void SpellReview(){
        if(chapter==null)return;
        Switch("Manuscrito");
        using(var form=WorkspaceDialog(Locale.T("Ortografía y revisión")))
        using(var working=new CancellationTokenSource()){
            form.Size=new System.Drawing.Size(850,580);form.MinimumSize=new System.Drawing.Size(640,420);
            var layout=AtlasUi.Stack();
            var scroll=new ScrollSurface{Dock=DockStyle.Fill,AutoScroll=true,BackColor=Surface.Canvas};
            scroll.Controls.Add(layout);
            var language=AtlasUi.Choice(Proofreading.Names,Proofreading.Names[Array.IndexOf(Proofreading.Codes,Locale.Code)],false);
            AtlasUi.Field(layout,"Idioma de revisión",language);
            var types=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Top,WrapContents=true};
            var spelling=new CheckBox{Text=Locale.T("Ortografía"),AutoSize=true,Checked=true};
            var typography=new CheckBox{Text=Locale.T("Tipografía"),AutoSize=true,Checked=true};
            types.Controls.Add(spelling);types.Controls.Add(typography);AtlasUi.Add(layout,types);
            var status=new Label{AutoSize=true,ForeColor=Surface.Muted};AtlasUi.Add(layout,status);
            var context=AtlasUi.TextField("",true);
            context.ReadOnly=true;context.Height=78;AtlasUi.Field(layout,"Pasaje",context);
            var choice=new StudioCombo{Dock=DockStyle.Top,DropDownStyle=ComboBoxStyle.DropDownList};
            AtlasUi.Field(layout,"Sugerencias",choice);
            var replacement=AtlasUi.TextField("",false);AtlasUi.Field(layout,"Sustitución",replacement);
            var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,WrapContents=true,Padding=new Padding(8)};
            form.Controls.Add(scroll);form.Controls.Add(footer);
            scroll.ClientSizeChanged+=(s,e)=>status.MaximumSize=new System.Drawing.Size(Math.Max(80,scroll.ClientSize.Width-58),0);
            Proofreading.Result result=null;
            int current=0;bool running=false,checkpoint=false,closed=false;
            string source="";
            var next=Surface.Button("Siguiente",()=>{});
            var replace=Surface.Button("Sustituir",()=>{},true);
            var check=Surface.Button("Revisar capítulo",()=>{});
            var close=Surface.Button("Cerrar",()=>form.Close());form.CancelButton=close;
            foreach(var control in new[]{check,replace,next,close})footer.Controls.Add(control);
            Action render=()=>{
                next.Enabled=replace.Enabled=!running&&result!=null&&current<result.Issues.Count;
                check.Enabled=!running;
                bool issue=next.Enabled;
                choice.Items.Clear();replacement.Text="";context.Text="";
                if(!issue)return;
                var item=result.Issues[current];
                int left=Math.Max(0,item.Start-80),right=Math.Min(source.Length,item.Start+item.Length+80);
                context.Text=source.Substring(left,right-left);
                context.Select(item.Start-left,item.Length);
                text.Select(item.Start,item.Length);text.ScrollToCaret();
                choice.Items.AddRange(item.Suggestions);
                if(choice.Items.Count>0)choice.SelectedIndex=0;
                else replacement.Text=item.Source;
                status.Text=Locale.F("{0} de {1} · {2}",current+1,result.Issues.Count,Locale.T(item.Rule))+
                    Environment.NewLine+DictionaryMessage(result,spelling.Checked);
            };
            Action run=async ()=>{
                if(running)return;
                running=true;language.Enabled=spelling.Enabled=typography.Enabled=false;
                status.Text=Locale.T("Revisando el capítulo…");render();
                source=text.Text;
                int index=language.SelectedIndex;bool lexical=spelling.Checked,mechanical=typography.Checked;
                try{
                    var token=working.Token;
                    var found=await Task.Run(()=>Proofreading.Review(source,index,lexical,mechanical,token),token);
                    if(closed)return;
                    result=found;current=0;
                    status.Text=DictionaryMessage(result,lexical)+Environment.NewLine+
                        Locale.F("{0} resultados de revisión",result.Issues.Count);
                }catch(OperationCanceledException){}
                catch(Exception error){if(!closed){status.Text=error.Message;result=null;}}
                finally{if(!closed){running=false;language.Enabled=spelling.Enabled=typography.Enabled=true;render();}}
            };
            choice.SelectedIndexChanged+=(s,e)=>{if(choice.SelectedIndex>=0)replacement.Text=Convert.ToString(choice.SelectedItem);};
            check.Click+=(s,e)=>run();
            language.SelectedIndexChanged+=(s,e)=>run();spelling.CheckedChanged+=(s,e)=>run();typography.CheckedChanged+=(s,e)=>run();
            next.Click+=(s,e)=>{
                current++;
                if(current>=result.Issues.Count)status.Text=Locale.T("Fin de la revisión")+Environment.NewLine+DictionaryMessage(result,spelling.Checked);
                render();
            };
            replace.Click+=(s,e)=>Safe(()=>{
                var item=result.Issues[current];
                if(source!=text.Text)throw new System.IO.IOException(Locale.T("El texto ha cambiado"));
                if(replacement.Text!=item.Source){
                    if(!checkpoint){Take("Antes de la revisión");checkpoint=true;}
                    text.Select(item.Start,item.Length);text.SelectedText=replacement.Text;
                    int delta=replacement.Text.Length-item.Length;
                    source=text.Text;
                    for(int i=result.Issues.Count-1;i>current;i--){
                        var other=result.Issues[i];
                        if(other.Start<item.Start+item.Length)result.Issues.RemoveAt(i);
                        else result.Issues[i]=new Proofreading.Issue(other.Start+delta,other.Source,other.Rule,other.Suggestions);
                    }
                }
                next.PerformClick();
            });
            form.FormClosed+=(s,e)=>{closed=true;working.Cancel();};
            form.Shown+=(s,e)=>run();form.ShowDialog(this);
        }
    }

    static string DictionaryMessage(Proofreading.Result result,bool spelling){
        if(!spelling)return Locale.T("Ortografía desactivada.");
        return result.Dictionary==""?Locale.T("Windows no tiene un diccionario ortográfico para este idioma. La revisión tipográfica sigue disponible."):
            Locale.F("Diccionario local de Windows · {0}",result.Dictionary);
    }
}
}
