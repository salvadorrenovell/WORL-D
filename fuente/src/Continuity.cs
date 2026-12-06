using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using D = System.Collections.Generic.Dictionary<string,object>;
using L = System.Collections.Generic.List<object>;

namespace WorldDesktop {
internal enum ContinuityStatus { Conforms, Possible, Conflict, Undetermined }
internal sealed class ContinuityFinding {
    internal readonly D Rule, First, Second, Relief;
    internal readonly ContinuityStatus Status;
    internal readonly string Reason;
    internal ContinuityFinding(D rule,D first,D second,D relief,ContinuityStatus status,string reason){
        Rule=rule;First=first;Second=second;Relief=relief;Status=status;Reason=reason;
    }
    internal static string Label(ContinuityStatus status){
        switch(status){
            case ContinuityStatus.Conforms:return "Conforme";
            case ContinuityStatus.Possible:return "Conflicto posible";
            case ContinuityStatus.Conflict:return "Conflicto confirmado";
            default:return "Indeterminado";
        }
    }
}

internal static class Continuity {
    internal const string Rules="continuityRules";
    internal const string StatesKey="declaredStates";
    internal const string BeforeRule="precedence", OverlapRule="overlap", ExistenceRule="existence";
    internal const string KnowledgeRule="knowledge", ExclusiveStateRule="exclusive-state";
    static string S(D row,string key){return Model.S(row,key);}

    internal sealed class Period {
        internal readonly string Axis;
        internal readonly long From,To;
        internal readonly bool Uncertain;
        internal Period(string axis,long from,long to,bool uncertain){
            Axis=axis;From=from;To=to;Uncertain=uncertain;
        }
    }
    internal static bool ReadPeriod(string axis,string first,string last,string precision,out Period period){
        period=null;
        if(first==""&&last=="")return true;
        long from,to;
        if(axis==""||!Int64.TryParse(first,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out from))return false;
        to=from;
        if(last!=""&&!Int64.TryParse(last,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out to))return false;
        if(to<from||(precision=="point"&&to!=from)||(precision!="point"&&precision!="span"&&precision!="window"))return false;
        period=new Period(axis,from,to,precision=="window");return true;
    }
    internal static Period TimeOf(D ev){
        Period result;
        return ReadPeriod(S(ev,"timeAxis").Trim(),S(ev,"timeStart").Trim(),S(ev,"timeEnd").Trim(),S(ev,"timePrecision"),out result)?result:null;
    }
    internal static string DescribeTime(D ev){
        var time=TimeOf(ev);
        if(time==null)return "Fecha desconocida";
        string span=time.From==time.To?time.From.ToString(CultureInfo.InvariantCulture):
            time.From.ToString(CultureInfo.InvariantCulture)+" a "+time.To.ToString(CultureInfo.InvariantCulture);
        return time.Axis+" · "+span+(time.Uncertain?" · margen de incertidumbre":"");
    }
    internal static IEnumerable<D> ExtraStates(D record){
        return record!=null&&record.ContainsKey(StatesKey)?Model.Rows(record,StatesKey):Enumerable.Empty<D>();
    }

    internal static void ValidateStates(D record){
        if(!record.ContainsKey(StatesKey))return;
        var states=record[StatesKey] as L;
        if(states==null)throw new InvalidDataException(Locale.T("La lista de estados declarados no es válida."));
        var ids=new HashSet<string>(StringComparer.Ordinal);
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase){S(record,"declaredState").Trim()};
        foreach(var value in states){
            var row=value as D;
            if(row==null||S(row,"id")==""||!ids.Add(S(row,"id"))||
                S(row,"name").Trim()==""||!names.Add(S(row,"name").Trim())||
                new[]{"name","value","perspective","source"}.Any(key=>!row.ContainsKey(key)||!(row[key] is string))||
                S(row,"value").Trim()=="")
                throw new InvalidDataException(Locale.T("Cada estado adicional debe tener un nombre único y un valor."));
        }
    }

    static string StateValue(D record,string name){
        string primary=S(record,"declaredState").Trim();
        if(name==""||String.Equals(primary,name,StringComparison.OrdinalIgnoreCase))
            return S(record,"stateValue").Trim();
        return S(ExtraStates(record).FirstOrDefault(row=>String.Equals(
            S(row,"name").Trim(),name,StringComparison.OrdinalIgnoreCase)),"value").Trim();
    }
    internal static string RuleLabel(string kind){
        if(kind==BeforeRule)return "Causa antes de efecto";
        if(kind==OverlapRule)return "Estados sin solapamiento";
        if(kind==ExistenceRule)return "Aparición tras muerte";
        if(kind==ExclusiveStateRule)return "Valores de estado excluyentes";
        return "Revelación antes de conocimiento";
    }
    internal static IEnumerable<D> OrderedEvents(D book,bool storyOrder){
        var rows=Model.Rows(book,"events");
        if(storyOrder){
            var chapterOrder=Model.Rows(book,"chapters").Select((c,i)=>new{Id=S(c,"id"),Index=i}).ToDictionary(p=>p.Id,p=>p.Index,StringComparer.Ordinal);
            return rows.OrderBy(r=>{int i;return chapterOrder.TryGetValue(S(r,"chapter"),out i)?i:Int32.MaxValue;});
        }
        return rows.Select(r=>new{Record=r,Time=TimeOf(r)})
            .OrderBy(x=>x.Time==null).ThenBy(x=>x.Time==null?"":x.Time.Axis,StringComparer.OrdinalIgnoreCase)
            .ThenBy(x=>x.Time==null?0:x.Time.From).ThenBy(x=>x.Time==null?0:x.Time.To).Select(x=>x.Record);
    }
    internal static void ValidateRules(D book){
        object raw;if(!book.TryGetValue(Rules,out raw))return;
        var list=raw as L;if(list==null)throw new InvalidDataException(Locale.T("Lista de reglas de continuidad inválida."));
        var ids=new HashSet<string>(StringComparer.Ordinal);
        foreach(var value in list){
            var r=value as D;string kind=S(r,"kind");
            if(r==null||S(r,"id")==""||!ids.Add(S(r,"id"))||S(r,"first")==""||S(r,"second")==""||
                (kind!=BeforeRule&&kind!=OverlapRule&&kind!=KnowledgeRule&&kind!=ExistenceRule&&kind!=ExclusiveStateRule))
                throw new InvalidDataException(Locale.T("Regla de continuidad incompleta o con identificador repetido."));
        }
    }
    static bool SameAxis(Period a,Period b){return a!=null&&b!=null&&String.Equals(a.Axis,b.Axis,StringComparison.OrdinalIgnoreCase);}
    static ContinuityStatus Before(Period a,Period b){
        if(a.To<b.From)return ContinuityStatus.Conforms;
        // Exact intervals require the first to finish strictly before the second starts.
        long earliestEnd=a.Uncertain?a.From:a.To;
        long latestStart=b.Uncertain?b.To:b.From;
        if(earliestEnd>=latestStart)return ContinuityStatus.Conflict;
        return ContinuityStatus.Possible;
    }
    internal static List<ContinuityFinding> Evaluate(D book){
        if(!book.ContainsKey(Rules))return new List<ContinuityFinding>();
        var events=Model.Rows(book,"events").ToDictionary(e=>S(e,"id"),StringComparer.Ordinal);
        return Model.Rows(book,Rules).Select(rule=>EvaluateRule(rule,events)).ToList();
    }

    internal static ContinuityFinding EvaluateRule(D rule,Dictionary<string,D> events){
        D first,second,relief;
        events.TryGetValue(S(rule,"first"),out first);
        events.TryGetValue(S(rule,"second"),out second);
        events.TryGetValue(S(rule,"relief"),out relief);
        var a=TimeOf(first);var b=TimeOf(second);var c=TimeOf(relief);
        string kind=S(rule,"kind");
        ContinuityStatus status;string reason;
        if(!SameAxis(a,b)){status=ContinuityStatus.Undetermined;reason="Faltan fechas, acontecimientos o un eje temporal común.";}
        else if(kind==ExclusiveStateRule){
            string state=S(rule,"state").Trim();
            if(state==""){
                string primary=S(first,"declaredState").Trim(),other=S(second,"declaredState").Trim();
                if(String.Equals(primary,other,StringComparison.OrdinalIgnoreCase))state=primary;
            }
            string value=StateValue(first,state),otherValue=StateValue(second,state);
            if(state==""||value==""||otherValue==""){
                status=ContinuityStatus.Undetermined;reason="Declara el mismo estado y un valor en ambos acontecimientos.";
            }else if(String.Equals(value,otherValue,StringComparison.OrdinalIgnoreCase)){
                status=ContinuityStatus.Conforms;reason="Ambos acontecimientos declaran el mismo valor.";
            }else if(a.To<b.From||b.To<a.From){
                status=ContinuityStatus.Conforms;reason="Los valores distintos pertenecen a intervalos separados.";
            }else if(a.Uncertain||b.Uncertain){
                status=ContinuityStatus.Possible;reason="Los márgenes permiten que coincidan dos valores excluyentes.";
            }else{
                status=ContinuityStatus.Conflict;reason="La regla declara excluyentes dos valores vigentes en el mismo intervalo.";
            }
        }else if(kind==OverlapRule){
            if(a.To<b.From||b.To<a.From){status=ContinuityStatus.Conforms;reason="Los intervalos están separados.";}
            else if(a.Uncertain||b.Uncertain){status=ContinuityStatus.Possible;reason="Los márgenes de incertidumbre permiten coincidencia.";}
            else{status=ContinuityStatus.Conflict;reason="Los intervalos declarados se solapan.";}
        }else if(kind==ExistenceRule){
            if(b.To<a.From){status=ContinuityStatus.Conforms;reason="La aparición sucede antes de la muerte en el tiempo diegético.";}
            else if(S(rule,"relief")!=""&&!SameAxis(a,c)){status=ContinuityStatus.Undetermined;reason="El regreso declarado carece de tiempo comparable.";}
            else if(c!=null&&Before(a,c)==ContinuityStatus.Conforms&&Before(c,b)==ContinuityStatus.Conforms){
                status=ContinuityStatus.Conforms;reason="El regreso declarado sucede entre la muerte y la aparición.";
            }else if(a.To<b.From&&(c==null||Before(a,c)==ContinuityStatus.Conflict||Before(c,b)==ContinuityStatus.Conflict)){
                status=ContinuityStatus.Conflict;reason="La aparición es posterior a la muerte y falta un regreso válido entre ambas.";
            }else{status=ContinuityStatus.Possible;reason="Las fechas no establecen una secuencia inequívoca de muerte, regreso y aparición.";}
        }else{
            status=Before(a,b);reason=status==ContinuityStatus.Conforms?"El primero finaliza antes del segundo.":
                status==ContinuityStatus.Conflict?"El primero no finaliza antes del segundo.":"El margen de incertidumbre permite invertir el orden.";
        }
        return new ContinuityFinding(rule,first,second,relief,status,reason);
    }
}

internal sealed class ContinuityIndex {
    readonly D book;
    readonly Dictionary<string,D> events;
    readonly Dictionary<string,ContinuityFinding> results=new Dictionary<string,ContinuityFinding>(StringComparer.Ordinal);
    readonly Dictionary<string,string[]> dependencies=new Dictionary<string,string[]>(StringComparer.Ordinal);
    readonly Dictionary<string,HashSet<string>> dependents=new Dictionary<string,HashSet<string>>(StringComparer.Ordinal);

    internal ContinuityIndex(D book){
        this.book=book;
        events=Model.Rows(book,"events").ToDictionary(row=>Model.S(row,"id"),StringComparer.Ordinal);
        if(book.ContainsKey(Continuity.Rules))
            foreach(var rule in Model.Rows(book,Continuity.Rules))UpdateRule(rule);
    }

    internal IEnumerable<ContinuityFinding> Findings(){
        if(!book.ContainsKey(Continuity.Rules))yield break;
        foreach(var rule in Model.Rows(book,Continuity.Rules))yield return results[Model.S(rule,"id")];
    }

    internal int UpdateEvent(D record){
        string id=Model.S(record,"id");
        events[id]=record;
        HashSet<string> affected;
        if(!dependents.TryGetValue(id,out affected))return 0;
        foreach(string ruleId in affected)results[ruleId]=Continuity.EvaluateRule(results[ruleId].Rule,events);
        return affected.Count;
    }

    internal void UpdateRule(D rule){
        string id=Model.S(rule,"id");
        string[] old;
        if(dependencies.TryGetValue(id,out old)){
            foreach(string item in old){
                var rules=dependents[item];
                rules.Remove(id);
                if(rules.Count==0)dependents.Remove(item);
            }
        }
        var keys=new[]{"first","second","relief"}.Select(key=>Model.S(rule,key)).Where(key=>key!="").Distinct(StringComparer.Ordinal).ToArray();
        dependencies[id]=keys;
        foreach(string item in keys){
            HashSet<string> rules;
            if(!dependents.TryGetValue(item,out rules))dependents[item]=rules=new HashSet<string>(StringComparer.Ordinal);
            rules.Add(id);
        }
        results[id]=Continuity.EvaluateRule(rule,events);
    }
}
}
