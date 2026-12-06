using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using D=System.Collections.Generic.Dictionary<string,object>;
using L=System.Collections.Generic.List<object>;

namespace WorldDesktop {
internal static class StoryStructure {
    internal static readonly string[] Names={"Tres actos","Cinco actos","Relato episódico"};
    static readonly string[][] Parts={
        new[]{"Planteamiento","Confrontación","Resolución"},
        new[]{"Exposición","Acción ascendente","Punto de giro","Acción descendente","Desenlace"},
        new[]{"Primer episodio","Segundo episodio","Tercer episodio"}
    };
    static readonly string[][] Beats={
        new[]{"Detonante","Decisión difícil","Clímax"},
        new[]{"Situación inicial","Complicación","Cambio de rumbo","Consecuencias","Cierre"},
        new[]{"Entrada y conflicto","Variación y contraste","Convergencia y cierre"}
    };
    static readonly string[][] Prompts={
        new[]{"¿Qué rompe el equilibrio y obliga a actuar?","¿Qué debe arriesgar el protagonista para avanzar?","¿Qué cambia después de la decisión final?"},
        new[]{"¿Qué orden existe al principio?","¿Qué obstáculo altera el plan?","¿Qué cambia la dirección del relato?","¿Qué consecuencias hay que afrontar?","¿Qué queda resuelto y qué permanece abierto?"},
        new[]{"¿Qué conflicto abre el episodio?","¿Cómo se complica o se contrasta el conflicto?","¿Qué hilos se encuentran al final?"}
    };

    internal static IList<D> Create(int index){
        return Parts[index].Select((part,i)=>{
            var record=Model.Chapter(Locale.T(Beats[index][i]),Locale.T(part));
            record["synopsis"]=Locale.T(Prompts[index][i]);
            return record;
        }).ToList();
    }
}

internal partial class Studio {
    void ApplyStoryStructure(){
        using(var form=new AtlasWindow(Locale.T("Plantillas de estructura"),Locale.T("Añadir capítulos"))){
            var page=form.Section("Estructura narrativa");
            var options=AtlasUi.Choice(StoryStructure.Names,StoryStructure.Names[0]);
            AtlasUi.Field(page,"Plantilla de estructura",options);
            var preview=AtlasUi.TextField("",true);
            preview.ReadOnly=true;preview.Height=180;
            AtlasUi.Field(page,"Vista previa",preview);
            AtlasUi.Add(page,new Label{AutoSize=true,Text=Locale.T("Los capítulos guía se añaden al final del manuscrito. Puedes cambiar sus títulos, partes y sinopsis.")});
            Action describe=()=>preview.Text=String.Join(Environment.NewLine+Environment.NewLine,StoryStructure.Create(options.SelectedIndex)
                .Select(chapter=>S(chapter,"act")+" · "+S(chapter,"title")+Environment.NewLine+S(chapter,"synopsis")));
            options.SelectedIndexChanged+=(s,e)=>describe();describe();
            form.Commit=()=>true;form.SelectPage(0);
            if(form.ShowDialog(this)!=DialogResult.OK)return;
            Sync();
            var scaffold=StoryStructure.Create(options.SelectedIndex);
            var projected=new D(book);
            var chapters=new L(A(book,"chapters"));chapters.AddRange(scaffold.Cast<object>());projected["chapters"]=chapters;
            ProjectStorage.CheckSize(projected);
            book["chapters"]=chapters;SetChapter(scaffold[0]);Switch("Manuscrito");Changed();
        }
    }
}
}
