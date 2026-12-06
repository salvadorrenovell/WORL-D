using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using D=System.Collections.Generic.Dictionary<string,object>;
using L=System.Collections.Generic.List<object>;

namespace WorldDesktop {
internal static class MarkdownImport {
    const int FileLimit=8*1024*1024;
    static readonly TimeSpan PatternLimit=TimeSpan.FromSeconds(1);
    static Regex Pattern(string expression){return new Regex(expression,RegexOptions.CultureInvariant,PatternLimit);}
    static readonly Regex Heading=Pattern(@"^ {0,3}(#{1,6})[ \t]+(.*)$");
    static readonly Regex ClosingHeading=Pattern(@"[ \t]+#+[ \t]*$");
    static readonly Regex Setext=Pattern(@"^ {0,3}(=+|-+)[ \t]*$");
    static readonly Regex Fence=Pattern(@"^ {0,3}(\x60{3,}|~{3,})(.*)$");
    static readonly Regex ListItem=Pattern(@"^([ \t]{0,20})([-+*]|\d{1,9}[.)])[ \t]+(.+)$");
    static readonly Regex Quote=Pattern(@"^ {0,3}>[ \t]?(.*)$");
    static readonly Regex Rule=Pattern(@"^ {0,3}(?:(?:\*[ \t]*){3,}|(?:-[ \t]*){3,}|(?:_[ \t]*){3,})$");
    static readonly Regex Delimiter=Pattern(@"^:?-{3,}:?$");
    static readonly Regex Inline=Pattern(@"\\([\\\x60*_[\]{}()#+.!|>~-])|(\x60+)(.+?)\2|!?\[([^\]\r\n]{1,2048})\]\(([^)\r\n]{1,4096})\)|(\*\*|__|~~|\*|_)(?=\S)(.+?)(?<=\S)\6");
    const string RtfHeader=@"{\rtf1\ansi\deff0\uc1{\fonttbl{\f0 Georgia;}{\f1 Consolas;}}\f0\fs26 ";

    internal sealed class Chapter {
        internal readonly string Title,Rtf;
        internal Chapter(string title,string body){Title=title;Rtf=RtfHeader+body+"}";}
    }

    static string LimitedRead(string path){
        using(var stream=File.OpenRead(path)){
            if(stream.Length>FileLimit)throw new InvalidDataException(Locale.T("El Markdown supera el límite de 8 MiB."));
            var data=new byte[(int)stream.Length];
            int offset=0;
            while(offset<data.Length){
                int got=stream.Read(data,offset,data.Length-offset);
                if(got==0)throw new IOException(Locale.T("El archivo Markdown cambió durante la lectura."));
                offset+=got;
            }
            if(stream.ReadByte()>=0)throw new IOException(Locale.T("El archivo Markdown cambió durante la lectura."));
            try{
                if(data.Length>=2&&data[0]==255&&data[1]==254)return new UnicodeEncoding(false,false,true).GetString(data,2,data.Length-2);
                if(data.Length>=2&&data[0]==254&&data[1]==255)return new UnicodeEncoding(true,false,true).GetString(data,2,data.Length-2);
                return new UTF8Encoding(false,true).GetString(data).TrimStart('\ufeff');
            }catch(DecoderFallbackException error){
                throw new InvalidDataException(Locale.T("Guarda el Markdown como UTF-8 y vuelve a importarlo."),error);
            }
        }
    }

    static string Escape(string value){
        var output=new StringBuilder(value.Length+16);
        foreach(char ch in value){
            if(ch=='\\'||ch=='{'||ch=='}')output.Append('\\').Append(ch);
            else if(ch=='\t')output.Append(@"\tab ");
            else if(ch>=32&&ch<127)output.Append(ch);
            else if(ch>=32&&ch!='\ufff9'&&ch!='\ufffb'&&ch!='\ufffc')
                output.Append(@"\u").Append(((short)ch).ToString(CultureInfo.InvariantCulture)).Append('?');
        }
        return output.ToString();
    }

    static string Format(string value,int depth=0){
        if(depth>=6||value.Length>32768)return Escape(value);
        int start=0;
        var output=new StringBuilder(value.Length+16);
        foreach(Match token in Inline.Matches(value)){
            // Preserve underscores inside words.
            if(token.Groups[6].Value.StartsWith("_",StringComparison.Ordinal)&&
                (token.Index>0&&Char.IsLetterOrDigit(value[token.Index-1])||
                token.Index+token.Length<value.Length&&Char.IsLetterOrDigit(value[token.Index+token.Length])))continue;
            output.Append(Escape(value.Substring(start,token.Index-start)));
            if(token.Groups[1].Success)output.Append(Escape(token.Groups[1].Value));
            else if(token.Groups[2].Success)output.Append(@"{\f1 ").Append(Escape(token.Groups[3].Value)).Append('}');
            else if(token.Groups[4].Success){
                output.Append(Format(token.Groups[4].Value,depth+1));
                string target=token.Groups[5].Value.Trim();
                if(target!="")output.Append(" (").Append(Escape(target)).Append(')');
            }
            else{
                string marker=token.Groups[6].Value;
                string style=marker=="~~"?"strike":marker.Length==2?"b":"i";
                output.Append("{\\").Append(style).Append(' ').Append(Format(token.Groups[7].Value,depth+1)).Append('}');
            }
            start=token.Index+token.Length;
        }
        return output.Append(Escape(value.Substring(start))).ToString();
    }

    static string TitleText(string name){
        return Inline.Replace(name,m=>m.Groups[1].Success?m.Groups[1].Value:m.Groups[3].Success?m.Groups[3].Value:
            m.Groups[4].Success?m.Groups[4].Value:m.Groups[7].Value).Trim();
    }

    static string[] Cells(string line){
        string trim=line.Trim();
        if(trim.StartsWith("|",StringComparison.Ordinal))trim=trim.Substring(1);
        if(trim.EndsWith("|",StringComparison.Ordinal)&&!trim.EndsWith(@"\|",StringComparison.Ordinal))trim=trim.Substring(0,trim.Length-1);
        return Regex.Split(trim,@"(?<!\\)\|").Select(cell=>cell.Trim()).ToArray();
    }
    static void Paragraph(StringBuilder body,string rtf,string controls=""){
        body.Append(@"\pard\plain\f0\fs26\sa105").Append(controls).Append(' ').Append(rtf).Append(@"\par ");
    }

    internal static IList<Chapter> Parse(string source,string stem,int splitLevel,int available){
        if(source.IndexOf('\0')>=0)throw new InvalidDataException(Locale.T("Selecciona un archivo Markdown de texto."));
        var lines=source.Replace("\r\n","\n").Replace('\r','\n').Split('\n');
        var result=new List<Chapter>();var body=new StringBuilder();var paragraph=new StringBuilder();
        string title=stem,closingFence=null;
        bool explicitHeading=false;
        Action flush=()=>{
            if(paragraph.Length==0)return;
            Paragraph(body,Format(paragraph.ToString()));paragraph.Clear();
        };
        Action finish=()=>{
            result.Add(new Chapter(title,body.ToString()));body.Clear();
            if(result.Count>2000)throw new InvalidDataException(Locale.T("El Markdown supera el límite de 2000 capítulos."));
        };
        for(int i=0;i<lines.Length;i++){
            string line=lines[i];var fence=Fence.Match(line);
            if(closingFence!=null){
                if(fence.Success&&fence.Groups[1].Value[0]==closingFence[0]&&
                    fence.Groups[1].Length>=closingFence.Length&&fence.Groups[2].Value.Trim()=="")closingFence=null;
                else Paragraph(body,Escape(line),@"\f1\fs21\li270\sa0");
                continue;
            }
            if(fence.Success){flush();closingFence=fence.Groups[1].Value;continue;}
            if(String.IsNullOrWhiteSpace(line)){flush();continue;}
            var heading=Heading.Match(line);
            int level=heading.Success?heading.Groups[1].Length:0;
            string caption=heading.Success?ClosingHeading.Replace(heading.Groups[2].Value,"").TrimEnd():"";
            if(level==0&&paragraph.Length==0&&i+1<lines.Length&&Setext.IsMatch(lines[i+1])&&
                !ListItem.IsMatch(line)&&!Quote.IsMatch(line)&&!Rule.IsMatch(line)&&!line.StartsWith("    ",StringComparison.Ordinal)){
                level=lines[++i].Trim()[0]=='='?1:2;caption=line.Trim();
            }
            if(level!=0){
                flush();
                if(level==splitLevel&&TitleText(caption)!=""){
                    if(explicitHeading||body.Length>0)finish();
                    title=TitleText(caption);explicitHeading=true;
                }else Paragraph(body,Format(caption),@"\keepn\b\fs"+Math.Max(25,41-level*3)+@"\sb180");
                continue;
            }
            if(line.IndexOf('|')>=0&&i+1<lines.Length&&lines[i+1].IndexOf('|')>=0){
                var columns=Cells(line);var delimiters=Cells(lines[i+1]);
                if(columns.Length==delimiters.Length&&columns.Length>1&&delimiters.All(cell=>Delimiter.IsMatch(cell))){
                    flush();i++;
                    var rows=new List<string[]>{columns};
                    while(i+1<lines.Length&&lines[i+1].IndexOf('|')>=0&&!String.IsNullOrWhiteSpace(lines[i+1])){
                        var cells=Cells(lines[++i]);
                        rows.Add(Enumerable.Range(0,columns.Length).Select(index=>index<cells.Length?cells[index]:"").ToArray());
                        if(cells.Length>columns.Length)rows[rows.Count-1][columns.Length-1]=String.Join(" | ",cells.Skip(columns.Length-1));
                        if(rows.Count>ManuscriptTables.MaxRows||rows.Count*columns.Length>ManuscriptTables.MaxCells)
                            throw new InvalidDataException(Locale.T("La tabla Markdown supera el tamaño admitido."));
                    }
                    if(columns.Length>ManuscriptTables.MaxColumns||available/columns.Length<480){
                        foreach(var cells in rows)Paragraph(body,String.Join(@" \tab ",cells.Select(cell=>Format(cell))));
                    }else{
                        int[] widths=Enumerable.Range(0,columns.Length).Select(n=>available/columns.Length+(n<available%columns.Length?1:0)).ToArray();
                        foreach(var row in rows)ManuscriptTables.RtfRow(body,widths,cell=>body.Append(@"\plain\f0\fs24 ").Append(Format(row[cell])));
                    }
                    continue;
                }
            }
            if(Rule.IsMatch(line)){flush();Paragraph(body,Escape("⁂"),@"\qc");continue;}
            var list=ListItem.Match(line);var quote=Quote.Match(line);
            if(list.Success){
                flush();
                string marker=list.Groups[2].Value;
                int indent=350+Math.Min(6,list.Groups[1].Length/2)*210;
                Paragraph(body,Escape(marker.Length==1?"•":marker)+@"\tab "+Format(list.Groups[3].Value),@"\li"+indent+@"\fi-260\tx"+indent);
            }else if(quote.Success){flush();Paragraph(body,Format(quote.Groups[1].Value),@"\li420\i");}
            else if(line.StartsWith("    ",StringComparison.Ordinal)||line.StartsWith("\t",StringComparison.Ordinal)){
                flush();Paragraph(body,Escape(line.Substring(line[0]=='\t'?1:4)),@"\f1\fs21\li270\sa0");
            }else{
                if(paragraph.Length>0)paragraph.Append(' ');
                paragraph.Append(line.Trim());
            }
        }
        flush();
        if(body.Length>0||explicitHeading)finish();
        if(result.Count==0)throw new InvalidDataException(Locale.T("El archivo Markdown está vacío."));
        return result;
    }

    internal static IList<Chapter> Read(string path,int splitLevel,int available){
        return Parse(LimitedRead(path),Path.GetFileNameWithoutExtension(path),splitLevel,available);
    }
}

internal partial class Studio {
    void ImportMarkdown(){
        string file=ChoosePath(false,"Markdown (*.md;*.markdown)|*.md;*.markdown","md");
        if(file==null)return;
        using(var form=new AtlasWindow(Locale.T("Importar Markdown"),Locale.T("Importar"))){
            var page=form.Section("División en capítulos");
            var list=AtlasUi.Choice(new[]{"Un capítulo por título de nivel 1","Un capítulo por título de nivel 2","Archivo completo en un capítulo"},"");
            AtlasUi.Field(page,"Crear capítulos",list);
            AtlasUi.Add(page,new Label{AutoSize=true,Text=Locale.T("El importador conserva el texto y su formato básico. Los enlaces e imágenes Markdown se incorporan como texto.")});
            form.SelectPage(0);form.Commit=()=>true;
            if(form.ShowDialog(this)!=DialogResult.OK)return;
            int mode=list.SelectedIndex==2?0:list.SelectedIndex+1;
            var parsed=MarkdownImport.Read(file,mode,ManuscriptTables.Available(new BookPage(book)));
            var chapters=new List<D>();
            using(var editor=new RichTextBox{MaxLength=Int32.MaxValue})
                foreach(var item in parsed){
                    var record=Model.Chapter(item.Title,"");
                    editor.Rtf=item.Rtf;record["nativeRtf"]=editor.Rtf;
                    record["html"]=Model.Html(ImagePositions.Text(editor));chapters.Add(record);
                }
            Sync();
            var combined=new L(A(book,"chapters"));combined.AddRange(chapters.Cast<object>());
            var projected=new D(book);projected["chapters"]=combined;
            ProjectStorage.CheckSize(projected);
            book["chapters"]=combined;SetChapter(chapters[0]);Switch("Manuscrito");Changed();
        }
    }
}
}
