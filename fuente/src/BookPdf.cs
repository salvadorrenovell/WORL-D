using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace WorldDesktop {
internal sealed class BookInterior {
    internal readonly string Key,Name,Paper;
    internal readonly int Margin,Heading;
    internal readonly bool Centered,Header;
    BookInterior(string key,string name,string paper,int margin,int heading,bool centered,bool header){
        Key=key;Name=name;Paper=paper;Margin=margin;Heading=heading;Centered=centered;Header=header;
    }
    internal static readonly BookInterior[] Choices={
        new BookInterior("novel","Novela clásica","A5",20,18,true,false),
        new BookInterior("compact","Lectura compacta","A5",15,15,false,true),
        new BookInterior("editorial","Manuscrito editorial","A4",28,20,false,true),
        new BookInterior("trade-eu","Libro 15 × 21 cm","150x210",20,18,true,false),
        new BookInterior("trade-us","Libro 6 × 9 pulgadas","6x9",20,18,true,false)
    };
    internal static BookInterior Get(D book){return Choices.FirstOrDefault(item=>item.Key==Model.S(book,"interior"));}
    internal void Apply(D book){
        book["interior"]=Key;book["paper"]=Paper;book["marginMm"]=Margin;
        foreach(string key in BookPage.MarginKeys)book.Remove(key);
        book["pageHeader"]=Header?Model.Name(book):"";
        book["pageNumbers"]=true;
    }
}

internal partial class Studio {
    void ChooseBookInterior(){
        using(var form=new AtlasWindow(Locale.T("Plantillas de interior"),Locale.T("Aplicar"))){
            var page=form.Section("Composición del libro");
            var list=AtlasUi.Choice(BookInterior.Choices.Select(item=>item.Name),
                BookInterior.Get(book)==null?"":BookInterior.Get(book).Name);
            AtlasUi.Field(page,"Plantilla de interior",list);
            var details=new Label{AutoSize=true,ForeColor=Surface.Muted};
            AtlasUi.Add(page,details);
            Action describe=()=>{
                var item=BookInterior.Choices[list.SelectedIndex];
                details.Text=Locale.F("{0} · márgenes de {1} mm · títulos de {2} puntos",Locale.T(BookPage.Papers[Array.IndexOf(BookPage.PaperKeys,item.Paper)]),item.Margin,item.Heading);
            };
            list.SelectedIndexChanged+=(s,e)=>describe();describe();
            AtlasUi.Add(page,new Label{AutoSize=true,Text=Locale.T("Puedes ajustar el papel y los márgenes después de aplicar la plantilla.")});
            form.Commit=()=>true;form.SelectPage(0);
            if(form.ShowDialog(this)!=DialogResult.OK)return;
            BookInterior.Choices[list.SelectedIndex].Apply(book);Changed();RefreshDesk();
        }
    }
}
}
