using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace WorldDesktop {
internal sealed class StudioPalette {
    internal readonly string Key,Name;
    internal readonly Color Ink,Muted,Line,Mist,Tint,Navy,Dark,Canary,Canvas,Active,Error,ChromeInk,ChromeHover,Desk,Field,Divider;
    StudioPalette(string key,string name,params int[] colors){
        Key=key;Name=name;
        var palette=colors.Select(rgb=>Color.FromArgb(255,(rgb>>16)&255,(rgb>>8)&255,rgb&255)).ToArray();
        Ink=palette[0];Muted=palette[1];Line=palette[2];Mist=palette[3];Tint=palette[4];Navy=palette[5];
        Dark=palette[6];Canary=palette[7];Canvas=palette[8];Active=palette[9];Error=palette[10];
        ChromeInk=palette[11];ChromeHover=palette[12];Desk=palette[13];Field=palette[14];Divider=palette[15];
    }
    internal static readonly StudioPalette[] Choices={
        new StudioPalette("light","Claro",0x212936,0x535e6f,0xcbcfda,0xf2f4f8,0xe4eafa,0x394f83,
            0x292f39,0xf0df8d,0xffffff,0x394f83,0x912a43,0xf7f8fb,0x3f495a,0xe2e6ef,0xfcfdff,0xaab4c7),
        new StudioPalette("dark","Oscuro",0xeceef3,0xbcc4d0,0x414a59,0x1b2028,0x333d4e,0xb7caff,
            0x141920,0xead68a,0x252c36,0x405889,0xffacb9,0xf6f7fa,0x323d4b,0x202630,0x2d3542,0x647185),
        new StudioPalette("sakura","Sakura",0x362a33,0x685563,0xdfd2d9,0xf3eef1,0xf5dfeb,0x814361,
            0xf0dfe8,0xeeabc8,0xfffcfe,0x86445f,0x95294e,0x4a2d3e,0xeacbdc,0xeadfe6,0xfffaff,0xb889a1)
    };
    internal static StudioPalette Current{get;private set;}
    static StudioPalette(){Current=Choices[0];}
    internal static void Use(string key){Current=Choices.FirstOrDefault(item=>item.Key==key)??Choices[0];}
    internal static void Initialize(bool testing){
        if(testing){Use(Environment.GetEnvironmentVariable("WD_QA_THEME"));return;}
        try{
            using(var registry=Registry.CurrentUser.OpenSubKey(Locale.RegistryPath))
                if(registry!=null)Use(registry.GetValue("Tema") as string);
        }catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}catch(System.IO.IOException){}
    }
    internal static void Save(string key){
        using(var registry=Registry.CurrentUser.CreateSubKey(Locale.RegistryPath))registry.SetValue("Tema",key,RegistryValueKind.String);
    }

    internal static void TextField(Control control){
        control.BackColor=Surface.Field;control.ForeColor=Surface.Ink;
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int bytes);
    static int NativeColor(Color color){return color.R|(color.G<<8)|(color.B<<16);}
    static void ApplyTitleBar(Form window){
        int dark=Current.Key=="dark"?1:0;
        int caption=NativeColor(Current.Dark),ink=NativeColor(Current.ChromeInk);
        try{
            DwmSetWindowAttribute(window.Handle,20,ref dark,4);
            DwmSetWindowAttribute(window.Handle,35,ref caption,4);
            DwmSetWindowAttribute(window.Handle,36,ref ink,4);
        }catch(DllNotFoundException){}catch(EntryPointNotFoundException){}
    }

    internal static void Inherit(Form window){
        window.BackColor=Surface.Mist;window.ForeColor=Surface.Ink;
        if(!SystemInformation.HighContrast)window.HandleCreated+=(s,e)=>ApplyTitleBar(window);
    }
}

internal sealed class ThemePreview : PaintedPanel {
    internal StudioPalette Palette{get;set;}
    internal ThemePreview(){Dock=DockStyle.Top;Height=150;Margin=new Padding(0,6,0,9);AccessibleName=Locale.T("Vista previa del tema");}
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);
        var p=Palette??StudioPalette.Current;var g=e.Graphics;var area=Rectangle.Inflate(ClientRectangle,-2,-2);
        if(area.Width<250||area.Height<100)return;
        Surface.Fill(g,area,p.Mist,9);
        var bar=new Rectangle(area.X,area.Y,area.Width,34);
        Surface.Fill(g,bar,p.Dark,8);
        var nav=new Rectangle(area.X+10,bar.Bottom+9,Math.Min(112,area.Width/3),area.Height-53);
        Surface.Fill(g,nav,p.Canvas,7);
        var section=new Rectangle(nav.X+7,nav.Y+7,nav.Width-14,28);
        Surface.Fill(g,section,p.Active,5);
        var desk=new Rectangle(nav.Right+8,nav.Top,area.Right-nav.Right-17,nav.Height);
        Surface.Fill(g,desk,p.Desk,7);
        var paper=new Rectangle(desk.X+10,desk.Y+9,Math.Max(1,desk.Width-20),Math.Max(1,desk.Height-18));
        Surface.Fill(g,paper,p.Canvas,5);
        var flags=TextFormatFlags.NoPrefix|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis;
        TextRenderer.DrawText(g,"WORL-D",Font,Rectangle.Inflate(bar,-12,0),p.ChromeInk,flags);
        TextRenderer.DrawText(g,Locale.T("Manuscrito"),Font,Rectangle.Inflate(section,-6,0),Color.White,flags);
        TextRenderer.DrawText(g,Locale.T("Vista previa"),Font,new Rectangle(paper.X+9,paper.Y+3,Math.Max(1,paper.Width-18),24),p.Ink,flags);
        using(var line=new Pen(p.Line)){
            for(int i=1;i<=3;i++)g.DrawLine(line,paper.X+10,paper.Y+22+i*8,paper.X+Math.Max(12,paper.Width-i*16),paper.Y+22+i*8);
        }
    }
}

internal partial class Studio {
    void AppearanceOptions(){
        using(var dialog=new AtlasWindow(Locale.T("Tema de la interfaz"),Locale.T("Aplicar"))){
            var page=dialog.Section("Apariencia");
            var list=AtlasUi.Choice(StudioPalette.Choices.Select(item=>item.Name),StudioPalette.Current.Name);
            AtlasUi.Field(page,"Tema",list);
            var preview=new ThemePreview();AtlasUi.Add(page,preview);
            var swatches=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Top,WrapContents=true,Padding=new Padding(0,6,0,9)};
            AtlasUi.Add(page,swatches);
            foreach(string role in new[]{"Fondo","Panel","Selección","Acento"}){
                var block=new Label{Text=Locale.T(role),MinimumSize=new Size(90,35),AutoSize=true,
                    Padding=new Padding(12,9,12,9),Margin=new Padding(0,0,6,6),UseMnemonic=false};
                swatches.Controls.Add(block);
            }
            Action update=()=>{
                var p=StudioPalette.Choices[list.SelectedIndex];preview.Palette=p;preview.Invalidate();
                Color[] backgrounds={p.Mist,p.Canvas,p.Active,p.Canary};
                Color[] foregrounds={p.Ink,p.Ink,Color.White,Surface.AccentInk};
                for(int i=0;i<swatches.Controls.Count;i++){
                    swatches.Controls[i].BackColor=backgrounds[i];swatches.Controls[i].ForeColor=foregrounds[i];
                }
            };
            list.SelectedIndexChanged+=(s,e)=>update();update();
            AtlasUi.Add(page,new Label{AutoSize=true,Text=Locale.T("El tema se aplicará cuando vuelvas a abrir WORL-D.")});
            dialog.SelectPage(0);dialog.Commit=()=>true;
            if(dialog.ShowDialog(this)==DialogResult.OK)StudioPalette.Save(StudioPalette.Choices[list.SelectedIndex].Key);
        }
    }
}
}
