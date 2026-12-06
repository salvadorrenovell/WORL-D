using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace WorldDesktop {
internal static class Locale {
    internal const string RegistryPath=@"Software\WORL-D\Escritorio", RegistryValue="Idioma";
    static readonly string[] Codes={"es","en","fr","it","hi","ja","zh-Hans","zh-Hant"};
    static readonly string[] Names={"Español","English","Français","Italiano","हिन्दी","日本語","简体中文","繁體中文"};
    static readonly Lazy<Dictionary<string,string[]>> Text=new Lazy<Dictionary<string,string[]>>(ReadCatalog);
    static int index;
    internal static string Code{get{return Codes[index];}}

    static Dictionary<string,string[]> ReadCatalog(){
        using(var stream=typeof(Locale).Assembly.GetManifestResourceStream("WorldLanguages"))
        using(var reader=new StreamReader(stream)){
            return new JavaScriptSerializer{MaxJsonLength=16*1024*1024}
                .Deserialize<Dictionary<string,string[]>>(reader.ReadToEnd());
        }
    }

    internal static void Initialize(bool spanish){
        if(spanish){Use("es");return;}
        var culture=CultureInfo.CurrentUICulture;
        string preferred=culture.Name;
        if(preferred.StartsWith("zh-",StringComparison.OrdinalIgnoreCase)){
            preferred=new[]{"zh-TW","zh-HK","zh-MO","zh-Hant"}.Contains(preferred,StringComparer.OrdinalIgnoreCase)
                ?"zh-Hant":"zh-Hans";
        }else preferred=culture.TwoLetterISOLanguageName;
        string stored=null;
        try{using(var key=Registry.CurrentUser.OpenSubKey(RegistryPath)){
            if(key!=null)stored=key.GetValue(RegistryValue) as string;
        }}catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}catch(IOException){}
        Use(stored??preferred);
    }

    internal static void Use(string code){
        int next=Array.FindIndex(Codes,item=>String.Equals(code,item,StringComparison.OrdinalIgnoreCase));
        index=Math.Max(0,next);
        Thread.CurrentThread.CurrentUICulture=CultureInfo.GetCultureInfo(Code);
    }

    internal static void Save(string code){
        if(!Codes.Contains(code,StringComparer.Ordinal))throw new ArgumentException(Locale.T("Idioma desconocido."));
        using(var key=Registry.CurrentUser.CreateSubKey(RegistryPath))key.SetValue(RegistryValue,code,RegistryValueKind.String);
    }

    internal static string T(string source){
        string[] values;
        if(index==0||String.IsNullOrEmpty(source)||!Text.Value.TryGetValue(source,out values)||values.Length!=Codes.Length-1)
            return source;
        return String.IsNullOrEmpty(values[index-1])?source:values[index-1];
    }

    internal static string F(string source, params object[] values){
        return String.Format(CultureInfo.CurrentCulture,T(source),values??new object[]{null});
    }

    internal static void Verify(){
        string original=Code;
        try{
            for(int n=0;n<Codes.Length;n++){
                Use(Codes[n]);
                string title=T("Instalar WORL-D");
                if(String.IsNullOrEmpty(title)||(n>0&&title=="Instalar WORL-D"))
                    throw new InvalidDataException("Falta el título del instalador en "+Code+".");
                foreach(var key in Text.Value.Keys)
                    if(key.Contains("{0}"))F(key,0,1,2,3,4,5,6,7,8,9);
            }
        }finally{Use(original);}
    }

    sealed class SetupWindow : Form {
        readonly ScrollSurface viewport=new ScrollSurface{Dock=DockStyle.Fill,AutoScroll=true,BackColor=Surface.Canvas,Padding=new Padding(16,16,16,12)};
        readonly TableLayoutPanel content=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,
            AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,RowCount=0,BackColor=Surface.Canvas};
        readonly FlowLayoutPanel actions=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,
            AutoSizeMode=AutoSizeMode.GrowAndShrink,FlowDirection=FlowDirection.RightToLeft,WrapContents=true};
        readonly Label title=new Label{AutoSize=true,Font=new Font("Segoe UI",17,FontStyle.Bold),ForeColor=Surface.Ink};
        readonly Label explanation=new Label{AutoSize=true,ForeColor=Surface.Muted};
        readonly Label languageLabel=new Label{AutoSize=true,ForeColor=Surface.Navy};
        readonly StudioCombo choices=new StudioCombo{Dock=DockStyle.Top,DropDownStyle=ComboBoxStyle.DropDownList,MaxDropDownItems=8,
            Font=new Font("Segoe UI",11)};
        readonly Button accept,cancel;
        readonly bool installing,complete;
        readonly IWin32Window owner;
        bool allocating;

        internal SetupWindow(IWin32Window owner,bool installing,bool complete){
            this.owner=owner;this.installing=installing;this.complete=complete;
            StartPosition=owner==null?FormStartPosition.CenterScreen:FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;
            ShowInTaskbar=owner==null;AutoScaleMode=AutoScaleMode.Font;Font=new Font("Segoe UI",11);
            ClientSize=new Size(540,320);Padding=new Padding(20);StudioPalette.Inherit(this);
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            title.Margin=new Padding(0,0,0,12);
            explanation.Margin=new Padding(0,0,0,20);
            languageLabel.Margin=new Padding(0,0,0,6);choices.Margin=new Padding(0);
            AddRow(title);
            if(!complete){
                AddRow(explanation);AddRow(languageLabel);AddRow(choices);
                choices.Items.AddRange(Names);choices.SelectedIndex=index;
                choices.SelectedIndexChanged+=(s,e)=>{
                    if(choices.SelectedIndex<0)return;
                    Use(Codes[choices.SelectedIndex]);UpdateCaptions();
                };
            }
            viewport.Controls.Add(content);
            accept=Surface.Button("",()=>DialogResult=DialogResult.OK,true);
            cancel=Surface.Button("",()=>DialogResult=DialogResult.Cancel);
            accept.MinimumSize=cancel.MinimumSize=new Size(112,38);
            actions.Padding=new Padding(0,14,0,0);actions.Controls.Add(accept);actions.Controls.Add(cancel);
            AcceptButton=accept;CancelButton=cancel;

            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Margin=Padding.Empty};
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(viewport,0,0);layout.Controls.Add(actions,0,1);Controls.Add(layout);
            viewport.ClientSizeChanged+=(s,e)=>{
                if(!allocating)WrapLabels(Math.Max(1,viewport.ClientSize.Width-viewport.Padding.Horizontal-20));
            };
            UpdateCaptions();
            Load+=(s,e)=>FitToScreen(AvailableScreen());
        }

        void AddRow(Control child){
            var i=content.RowCount++;content.RowStyles.Add(new RowStyle(SizeType.AutoSize));content.Controls.Add(child,0,i);
        }

        Rectangle AvailableScreen(){
            var window=owner as Control;
            return (window!=null&&window.IsHandleCreated?Screen.FromControl(window):
                IsHandleCreated?Screen.FromControl(this):Screen.FromPoint(Cursor.Position)).WorkingArea;
        }

        void WrapLabels(int width){
            foreach(var label in new[]{title,explanation,languageLabel})label.MaximumSize=new Size(width,0);
        }

        void UpdateCaptions(){
            Text=complete?"WORL-D":T(installing?"Instalar WORL-D":"Idioma de la aplicación");
            title.Text=complete?T("WORL-D ya está instalado."):Text;
            if(!complete){
                explanation.Text=T(installing?"Elige el idioma de la instalación y de WORL-D. Puedes cambiarlo después en Opciones.":
                    "El idioma se aplicará cuando vuelvas a abrir WORL-D.");
                languageLabel.Text=T("Idioma de la aplicación");
                choices.AccessibleName=languageLabel.Text;
            }
            accept.Text=T(complete?"Abrir WORL-D":installing?"Instalar":"Aplicar");
            cancel.Text=T(complete?"Cerrar":"Cancelar");
            FitToScreen(AvailableScreen());
        }

        internal void FitToScreen(Rectangle screen){
            if(allocating)return;
            allocating=true;
            try{
                Size chrome=SizeFromClientSize(Size.Empty);
                int maxWidth=Math.Max(1,screen.Width-chrome.Width-40);
                int maxHeight=Math.Max(1,screen.Height-chrome.Height-40);
                int width=Math.Min(maxWidth,Math.Max(490,Font.Height*29));
                int innerWidth=Math.Max(1,width-Padding.Horizontal-8);
                int bodyWidth=Math.Max(1,innerWidth-viewport.Padding.Horizontal-20);
                WrapLabels(bodyWidth);
                int bodyHeight=content.GetPreferredSize(new Size(bodyWidth,0)).Height+viewport.Padding.Vertical;
                int footerHeight=actions.GetPreferredSize(new Size(innerWidth,0)).Height;
                int preferred=bodyHeight+footerHeight+Padding.Vertical+20;
                ClientSize=new Size(width,Math.Min(maxHeight,Math.Max(preferred,complete?162:252)));
                PerformLayout();
                if(Visible){
                    int left=Math.Max(screen.Left,Math.Min(Left,screen.Right-Width));
                    int top=Math.Max(screen.Top,Math.Min(Top,screen.Bottom-Height));
                    if(left!=Left||top!=Top)Location=new Point(left,top);
                }
            }finally{allocating=false;}
        }

        internal string SelectedCode{get{return Codes[choices.SelectedIndex];}}
        internal void VerifyLayout(){
            PerformLayout();viewport.PerformLayout();content.PerformLayout();actions.PerformLayout();
            if(viewport.ClientSize.Height<28||viewport.Bounds.Bottom>actions.Top||
                !actions.ClientRectangle.Contains(accept.Bounds)||!actions.ClientRectangle.Contains(cancel.Bounds)||
                accept.Bounds.IntersectsWith(cancel.Bounds))
                throw new InvalidDataException("Los botones de instalación y la zona de contenido se solapan.");
            var rows=content.Controls.Cast<Control>().OrderBy(item=>item.Top).ToArray();
            for(int i=0;i<rows.Length;i++){
                if(rows[i].Width<1||rows[i].Height<1||(i>0&&rows[i-1].Bottom>rows[i].Top))
                    throw new InvalidDataException("Una fila del instalador no tiene espacio para su contenido.");
            }
            foreach(var label in rows.OfType<Label>()){
                if(label.Height<label.GetPreferredSize(new Size(label.Width,0)).Height)
                    throw new InvalidDataException("El texto traducido del instalador queda recortado.");
            }
        }
    }

    internal static void VerifySetupLayout(){
        string original=Code;
        try{
            foreach(string code in Codes){
                Use(code);
                foreach(int fontSize in new[]{11,16,22}){
                    for(int step=0;step<3;step++){
                        using(var font=new Font("Segoe UI",fontSize))
                        using(var window=new SetupWindow(null,step==0,step==2)){
                            window.Font=font;
                            window.FitToScreen(new Rectangle(0,0,960,640));
                            window.VerifyLayout();
                            window.FitToScreen(new Rectangle(0,0,600,370));
                            window.VerifyLayout();
                        }
                    }
                }
            }
        }finally{Use(original);}
    }

    internal static string Choose(IWin32Window owner,bool installing){
        string original=Code;
        try{
            using(var form=new SetupWindow(owner,installing,false)){
                var answer=owner==null?form.ShowDialog():form.ShowDialog(owner);
                return answer==DialogResult.OK?form.SelectedCode:null;
            }
        }finally{Use(original);}
    }

    internal static bool InstalledPrompt(){
        using(var form=new SetupWindow(null,false,true))return form.ShowDialog()==DialogResult.OK;
    }

}
}
