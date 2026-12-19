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
        readonly ScrollSurface viewport=new ScrollSurface{Dock=DockStyle.Fill,AutoScroll=true,BackColor=Surface.Canvas,Padding=Padding.Empty};
        readonly PaintedPanel content=new PaintedPanel{BackColor=Surface.Canvas};
        readonly PaintedPanel actions=new PaintedPanel{BackColor=Surface.Mist};
        int gap;
        readonly Label title=new Label{AutoSize=true,Font=new Font("Segoe UI",17,FontStyle.Bold),ForeColor=Surface.Ink};
        readonly Label explanation=new Label{AutoSize=true,ForeColor=Surface.Muted};
        readonly Label languageLabel=new Label{AutoSize=true,ForeColor=Surface.Navy};
        readonly StudioCombo choices=new StudioCombo{Dock=DockStyle.Top,DropDownStyle=ComboBoxStyle.DropDownList,MaxDropDownItems=8,
            Font=new Font("Segoe UI",11)};
        readonly Button accept,cancel;
        readonly bool installing,complete;
        readonly IWin32Window owner;
        bool allocating;

        readonly Version prior;
        internal SetupWindow(IWin32Window owner,bool installing,bool complete,Version prior=null){
            this.prior=prior;
            this.owner=owner;this.installing=installing;this.complete=complete;
            StartPosition=owner==null?FormStartPosition.CenterScreen:FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;
            ShowInTaskbar=owner==null;AutoScaleMode=AutoScaleMode.None;Font=new Font("Segoe UI",11);
            ClientSize=new Size(540,320);Padding=Padding.Empty;StudioPalette.Inherit(this);
            foreach(var label in new[]{title,explanation,languageLabel}){
                label.AutoSize=false;label.UseMnemonic=false;label.Dock=DockStyle.None;
            }
            content.Controls.Add(title);content.Controls.Add(explanation);
            if(!complete){
                content.Controls.Add(languageLabel);content.Controls.Add(choices);choices.Dock=DockStyle.None;
                choices.Items.AddRange(Names);choices.SelectedIndex=index;
                choices.SelectedIndexChanged+=(s,e)=>{
                    if(choices.SelectedIndex<0)return;
                    Use(Codes[choices.SelectedIndex]);UpdateCaptions();
                    if(Visible)viewport.ScrollControlIntoView(choices);
                };
            }
            accept=Surface.Button("",()=>DialogResult=DialogResult.OK,true);
            cancel=Surface.Button("",()=>DialogResult=DialogResult.Cancel);
            foreach(var button in new[]{accept,cancel}){
                button.AutoSize=false;button.UseMnemonic=false;
                ((StudioButton)button).WrapCaption=true;
                actions.Controls.Add(button);
                button.Enter+=(s,e)=>viewport.ScrollControlIntoView(button);
            }
            AcceptButton=accept;CancelButton=cancel;
            viewport.Controls.Add(content);viewport.Controls.Add(actions);Controls.Add(viewport);
            if(complete)Disposed+=(s,e)=>choices.Dispose();
            UpdateCaptions();
            Load+=(s,e)=>FitToScreen(AvailableScreen());
        }

        Rectangle AvailableScreen(){
            var window=owner as Control;
            return (window!=null&&window.IsHandleCreated?Screen.FromControl(window):
                IsHandleCreated?Screen.FromControl(this):Screen.FromPoint(Cursor.Position)).WorkingArea;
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
            string operation=Program.ActionFor(prior);
            if(complete||installing){
                string versions=(prior==null?"":(prior==new Version(0,0,0,0)?"?":prior.ToString(3))+"   →   ")+Program.Revision;
                title.Text=complete?T("Instalación verificada"):T(operation)+" · WORL-D";
                title.BackColor=Surface.Dark;title.ForeColor=Surface.ChromeInk;title.Padding=new Padding(16,12,16,12);
                explanation.Text="WORL-D   "+versions+"\r\n\r\n"+(complete?Program.InstallPath:explanation.Text);

                if(!complete&&prior!=null&&prior>Program.Release)explanation.Text+="\r\n"+T("Hay una versión más reciente instalada.");
            }
            accept.Text=T(complete?"Abrir WORL-D":installing?operation:"Aplicar");
            cancel.Text=T(complete?"Cerrar":"Cancelar");
            FitToScreen(AvailableScreen());
        }

        static int CaptionHeight(Control c,int width){
            var flags=TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.TextBoxControl;
            int available=Math.Max(1,width-c.Padding.Horizontal-4);
            var measured=TextRenderer.MeasureText(c.Text,c.Font,new Size(available,Int32.MaxValue),flags);
            return Math.Max(c.Font.Height,measured.Height)+c.Padding.Vertical+6;
        }
        int Place(Label label,int width,int y){
            int h=Math.Max(CaptionHeight(label,width),label.GetPreferredSize(new Size(width,0)).Height);
            label.SetBounds(0,y,width,h);return label.Bottom;
        }
        internal void FitToScreen(Rectangle screen){
            if(allocating)return;
            allocating=true;
            try{
                // Bounds and font metrics here are physical pixels. No second WinForms autoscale pass.
                viewport.AutoScrollPosition=Point.Empty;
                Size chrome=SizeFromClientSize(Size.Empty);
                int maxWidth=Math.Max(1,screen.Width-chrome.Width-32);
                int maxHeight=Math.Max(1,screen.Height-chrome.Height-32);
                int width=Math.Min(maxWidth,Math.Max(510,Font.Height*29));
                gap=Math.Max(6,Math.Min(width/34,Font.Height/2));
                int inset=gap*2;
                int usable=Math.Max(1,width-2*inset-SystemInformation.VerticalScrollBarWidth-4);
                int y=Place(title,usable,0)+gap;
                y=Place(explanation,usable,y)+gap;
                if(!complete){
                    y=Place(languageLabel,usable,y)+gap/2;
                    choices.SetBounds(0,y,usable,choices.PreferredHeight);y=choices.Bottom;
                    choices.DropDownWidth=Math.Max(usable,Names.Max(n=>TextRenderer.MeasureText(n,choices.Font).Width)+32);
                }
                content.SetBounds(inset,inset,usable,y);
                int requiredA=Math.Max(112,TextRenderer.MeasureText(accept.Text,accept.Font).Width+accept.Padding.Horizontal+12);
                int requiredB=Math.Max(112,TextRenderer.MeasureText(cancel.Text,cancel.Font).Width+cancel.Padding.Horizontal+12);
                bool sameLine=requiredA+requiredB+gap<=usable;
                int a=sameLine?requiredA:usable,b=sameLine?requiredB:usable;
                int h=Math.Max(40,Math.Max(CaptionHeight(accept,a),CaptionHeight(cancel,b)));
                int left=inset+usable;
                accept.SetBounds(left-a,gap,a,h);
                cancel.SetBounds(sameLine?left-a-gap-b:inset,sameLine?gap:gap*2+h,b,h);
                actions.SetBounds(0,content.Bottom+inset,width-SystemInformation.VerticalScrollBarWidth-2,cancel.Bottom+gap);
                int height=actions.Bottom;
                ClientSize=new Size(width,Math.Min(height,maxHeight));
                viewport.AutoScrollMinSize=new Size(0,height);
                PerformLayout();viewport.PerformLayout();
                if(Visible){
                    int x=Math.Max(screen.Left,Math.Min(Left,screen.Right-Width));
                    int top=Math.Max(screen.Top,Math.Min(Top,screen.Bottom-Height));
                    if(x!=Left||top!=Top)Location=new Point(x,top);
                }
            }finally{allocating=false;}
        }
        internal string SelectedCode{get{return Codes[choices.SelectedIndex];}}
        internal void VerifyLayout(){
            PerformLayout();viewport.PerformLayout();
            string info=Code+" / "+Font.Size+" pt / "+ClientSize+" / "+content.Bounds+" / "+actions.Bounds;
            if(viewport.ClientSize.Height<28||content.Bottom+gap>actions.Top||
                !actions.ClientRectangle.Contains(accept.Bounds)||!actions.ClientRectangle.Contains(cancel.Bounds)||
                accept.Bounds.IntersectsWith(cancel.Bounds)||actions.Bottom>viewport.DisplayRectangle.Bottom||
                content.Right>viewport.ClientSize.Width||actions.Right>viewport.ClientSize.Width||
                accept.Height<CaptionHeight(accept,accept.Width)||cancel.Height<CaptionHeight(cancel,cancel.Width))
                throw new InvalidDataException("SETUP_BUTTONS "+info);
            var rows=content.Controls.Cast<Control>().OrderBy(item=>item.Top).ToArray();
            for(int i=0;i<rows.Length;i++){
                var item=rows[i];
                if(item.Width<1||item.Height<1||!content.ClientRectangle.Contains(item.Bounds)||(i>0&&rows[i-1].Bottom>item.Top))
                    throw new InvalidDataException("SETUP_ROW "+i+" / "+info);
                var label=item as Label;
                if(label!=null&&label.Height<Math.Max(CaptionHeight(label,label.Width),label.GetPreferredSize(new Size(label.Width,0)).Height))
                    throw new InvalidDataException("SETUP_TEXT "+i+" / "+info);
            }
        }
    }

    internal static void VerifySetupLayout(){
        string original=Code;
        try{
            foreach(string code in Codes){
                Use(code);
                foreach(int fontSize in new[]{11,16,22}){
                    foreach(var old in new Version[]{null,new Version(1,2,0,0),Program.Release,new Version(2,0,0,0)})for(int step=0;step<3;step++){
                        using(var font=new Font("Segoe UI",fontSize))
                        using(var window=new SetupWindow(null,step==0,step==2,old)){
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

    internal static string Choose(IWin32Window owner,bool installing,Version prior=null){
        string original=Code;
        try{
            using(var form=new SetupWindow(owner,installing,false,prior)){
                var answer=owner==null?form.ShowDialog():form.ShowDialog(owner);
                return answer==DialogResult.OK?form.SelectedCode:null;
            }
        }finally{Use(original);}
    }

    internal static bool InstalledPrompt(Version prior=null){
        using(var form=new SetupWindow(null,false,true,prior))return form.ShowDialog()==DialogResult.OK;
    }

}
}
