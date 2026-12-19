using System;
using System.Collections.Generic;
using System.Globalization;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using D=System.Collections.Generic.Dictionary<string,object>;
using L=System.Collections.Generic.List<object>;

namespace WorldDesktop {
internal sealed class ChapterOutline {
    const string Journal="chapterOutlineChange";
    static readonly string[] Fields={"title","act","state","goal","synopsis"};

    internal sealed class Row {
        internal readonly D Record;
        internal readonly string Id;
        internal readonly D Before,Edits=new D();
        internal Row(D chapter){
            Record=chapter;Id=Model.S(chapter,"id");
            Before=Fields.Where(key=>chapter.ContainsKey(key)).ToDictionary(key=>key,key=>chapter[key]);
        }
        internal string Read(string key){
            return Model.S(Edits.ContainsKey(key)?Edits:Before,key);
        }
        internal void Edit(string key,string value){
            if(!Fields.Contains(key))throw new ArgumentException(Locale.T("Campo de escaleta desconocido."),"key");
            if(key!="synopsis")value=value.Trim();
            if(value==Model.S(Before,key))Edits.Remove(key);
            else Edits[key]=value;
        }
    }

    readonly D book;
    readonly List<Row> order;
    readonly string[] original;
    internal IEnumerable<Row> Rows {get{return order;}}
    internal bool Reordered {get{return !order.Select(row=>row.Id).SequenceEqual(original);}}
    internal bool HasChanges {get{return order.Any(row=>row.Edits.Count!=0)||Reordered;}}
    internal ChapterOutline(D book){
        this.book=book;order=Model.Rows(book,"chapters").Select(chapter=>new Row(chapter)).ToList();
        original=order.Select(row=>row.Id).ToArray();
    }
    internal int Position(Row row){return order.IndexOf(row);}
    internal void Move(Row from,Row anchor,bool after){
        if(from==null||anchor==null||from==anchor||!order.Contains(from)||!order.Contains(anchor))return;
        order.Remove(from);order.Insert(order.IndexOf(anchor)+(after?1:0),from);
    }
    internal void MoveTo(Row row,int position){
        if(position<0||position>=order.Count||!order.Remove(row))return;
        order.Insert(position,row);
    }
    static string Id(D row){return Model.S(row,"id");}
    static bool Same(D expected,D current,string key){
        object old,next;
        return expected.TryGetValue(key,out old)==current.TryGetValue(key,out next)&&Object.Equals(old,next);
    }
    static object Value(Row row,string key){
        string value=row.Read(key);
        if(key=="title"&&String.IsNullOrWhiteSpace(value))throw new InvalidDataException(Locale.F("Escribe un título para «{0}».", Model.Name(row.Record)));
        if(key!="goal")return value;
        int goal;
        if(!Int32.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out goal)||goal<0)
            throw new InvalidDataException(Locale.F("Introduce un objetivo entero de cero o más palabras en «{0}».", Model.Name(row.Record)));
        return goal;
    }
    internal void Apply(){
        if(!HasChanges)return;
        var current=Model.Rows(book,"chapters").ToArray();
        if(!current.Select(Id).SequenceEqual(original)||!new HashSet<D>(current).SetEquals(order.Select(row=>row.Record)))
            throw new InvalidDataException(Locale.T("La lista de capítulos cambió mientras se preparaba la escaleta."));
        var patches=new L();
        var projectedRows=new List<object>();
        foreach(var row in order){
            if(row.Edits.Count==0){projectedRows.Add(row.Record);continue;}
            var before=new D();var after=new D();var projected=new D(row.Record);
            foreach(string key in row.Edits.Keys){
                if(!Same(row.Before,row.Record,key))throw new InvalidDataException(Locale.T("Un dato del capítulo cambió desde que abriste la escaleta."));
                if(row.Before.ContainsKey(key))before[key]=row.Before[key];
                after[key]=projected[key]=Value(row,key);
            }
            patches.Add(Model.Obj("id",row.Id,"before",before,"after",after));projectedRows.Add(projected);
        }
        var saved=Model.Obj("patches",patches);
        if(Reordered){
            saved["beforeOrder"]=original.Cast<object>().ToList();
            saved["afterOrder"]=order.Select(row=>(object)row.Id).ToList();
        }
        var projection=new D(book);projection["chapters"]=projectedRows;projection[Journal]=saved;
        Draft.Depths(projectedRows.Cast<D>());
        ValidateStored(projection);ProjectStorage.CheckSize(projection);
        var records=current.ToDictionary(Id,StringComparer.Ordinal);
        foreach(D patch in patches)
            foreach(var pair in (D)patch["after"])records[Id(patch)][pair.Key]=pair.Value;
        if(Reordered)book["chapters"]=order.Select(row=>(object)row.Record).ToList();
        book[Journal]=saved;
    }

    internal static D Last(D book){
        object saved;
        return book!=null&&book.TryGetValue(Journal,out saved)?saved as D:null;
    }
    internal static void Undo(D book){
        var saved=Last(book);
        if(saved==null)throw new InvalidDataException(Locale.T("Todavía no hay cambios de escaleta para deshacer."));
        var current=Model.Rows(book,"chapters").ToArray();
        var records=current.ToDictionary(Id,StringComparer.Ordinal);
        if(saved.ContainsKey("afterOrder")&&!current.Select(Id).SequenceEqual(Model.A(saved,"afterOrder").Cast<string>()))
            throw new InvalidDataException(Locale.T("El orden o la lista de capítulos cambió desde la última edición de escaleta."));
        foreach(var patch in Model.Rows(saved,"patches")){
            D record;
            if(!records.TryGetValue(Id(patch),out record)||((D)patch["after"]).Keys.Any(key=>!Same((D)patch["after"],record,key)))
                throw new InvalidDataException(Locale.T("Un dato afectado cambió después de la escaleta."));
        }
        if(saved.ContainsKey("beforeOrder"))Draft.Depths(Model.A(saved,"beforeOrder").Cast<string>().Select(id=>records[id]));
        foreach(var patch in Model.Rows(saved,"patches")){
            var record=records[Id(patch)];var before=(D)patch["before"];
            foreach(string key in ((D)patch["after"]).Keys){
                object value;
                if(before.TryGetValue(key,out value))record[key]=value;
                else record.Remove(key);
            }
        }
        if(saved.ContainsKey("beforeOrder"))book["chapters"]=Model.A(saved,"beforeOrder").Cast<string>().Select(id=>(object)records[id]).ToList();
        book.Remove(Journal);
    }
    internal static void ValidateStored(D book){
        if(!book.ContainsKey(Journal))return;
        var saved=Last(book);
        if(saved==null||!saved.ContainsKey("patches")||!(saved["patches"] is L))
            throw new InvalidDataException(Locale.T("Historial de escaleta inválido."));
        var ids=new HashSet<string>(StringComparer.Ordinal);
        foreach(var item in Model.A(saved,"patches")){
            var patch=item as D;string id=Id(patch);object old,next;
            if(id==""||!ids.Add(id)||!patch.TryGetValue("before",out old)||!(old is D)||!patch.TryGetValue("after",out next)||!(next is D))
                throw new InvalidDataException(Locale.T("Cambios de capítulo en la escaleta inválidos."));
            var before=(D)old;var after=(D)next;
            if(after.Count==0||before.Keys.Any(key=>!after.ContainsKey(key))||after.Any(pair=>
                !Fields.Contains(pair.Key)||(pair.Key=="goal"?!(pair.Value is int)||(int)pair.Value<0:!(pair.Value is string))))
                throw new InvalidDataException(Locale.T("Datos de escaleta inválidos."));
        }
        if(saved.ContainsKey("beforeOrder")||saved.ContainsKey("afterOrder")){
            if(!saved.ContainsKey("beforeOrder")||!saved.ContainsKey("afterOrder")||!(saved["beforeOrder"] is L)||!(saved["afterOrder"] is L))
                throw new InvalidDataException(Locale.T("Orden guardado de escaleta inválido."));
            var before=Model.A(saved,"beforeOrder");var after=Model.A(saved,"afterOrder");
            if(before.Any(value=>!(value is string)||String.IsNullOrEmpty((string)value))||
                after.Any(value=>!(value is string)||String.IsNullOrEmpty((string)value))||
                before.Count!=after.Count||new HashSet<object>(before).Count!=before.Count||
                !new HashSet<object>(before).SetEquals(after))throw new InvalidDataException(Locale.T("El orden guardado contiene capítulos ausentes o repetidos."));
        }
    }
}

internal partial class Studio {
    void UndoOutline(){
        if(ChapterOutline.Last(book)==null){MessageBox.Show(this,Locale.T("Todavía no hay cambios de escaleta para deshacer."));return;}
        if(MessageBox.Show(this,Locale.T("¿Recuperar el orden y los datos anteriores al último cambio de escaleta?"),
            Locale.T("Deshacer cambio de escaleta"),MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK)return;
        Sync();ChapterOutline.Undo(book);Changed();RefreshView();
    }

    void OpenOutline(){
        if(book==null)return;
        Sync();
        var draft=new ChapterOutline(book);
        if(!draft.Rows.Any()){MessageBox.Show(this,Locale.T("Añade un capítulo para empezar la escaleta."),Locale.T("Escaleta"));return;}
        var words=draft.Rows.ToDictionary(row=>row.Id,row=>WordPattern.Matches(Model.Plain(S(row.Record,"html"))).Count,StringComparer.Ordinal);
        var eventCounts=Model.Rows(book,"events").GroupBy(row=>S(row,"chapter"),StringComparer.Ordinal)
            .ToDictionary(group=>group.Key,group=>group.Count(),StringComparer.Ordinal);
        D opened=null;
        using(var form=WorkspaceDialog(Locale.F("Escaleta de {0}", S(book,"name"))))
        using(var grid=ResultGrid()){
            form.MinimumSize=new Size(795,460);
            form.Size=new Size(1120,680);
            var splitView=new StudioSplit{Dock=DockStyle.Fill,Width=1000,Panel1MinSize=360,Panel2MinSize=240,SplitterDistance=640,SplitterWidth=8};
            splitView.Panel1.Controls.Add(grid);
            var inspector=new ScrollSurface{Dock=DockStyle.Fill,AutoScroll=true,BackColor=Surface.Canvas};
            var detail=AtlasUi.Stack();
            inspector.Controls.Add(detail);splitView.Panel2.Controls.Add(inspector);
            var heading=AtlasUi.Title(Locale.T("Capítulo"),17);
            var title=AtlasUi.TextField("",false);var act=AtlasUi.TextField("",false);var state=AtlasUi.TextField("",false);
            var goal=AtlasUi.TextField("",false);var synopsis=AtlasUi.TextField("",true);
            synopsis.Height=130;
            var chapterProgress=new Label{AutoSize=true,ForeColor=Surface.Muted};
            var meter=new ProgressBar{Dock=DockStyle.Top,Height=9,Maximum=100,AccessibleName=Locale.T("Progreso del capítulo")};
            AtlasUi.Add(detail,heading);AtlasUi.Add(detail,chapterProgress);AtlasUi.Add(detail,meter);
            AtlasUi.Field(detail,"Título",title);AtlasUi.Field(detail,"Acto o parte",act);
            AtlasUi.Field(detail,"Estado",state);AtlasUi.Field(detail,"Objetivo en palabras",goal);
            AtlasUi.Field(detail,"Sinopsis",synopsis);
            var editors=new[]{Tuple.Create("title",title),Tuple.Create("act",act),Tuple.Create("state",state),
                Tuple.Create("goal",goal),Tuple.Create("synopsis",synopsis)};

            var filters=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(5,5,5,8)};
            var query=new TextBox{Width=235,AccessibleName=Locale.T("Buscar en títulos y sinopsis")};
            var parts=new StudioCombo{DropDownStyle=ComboBoxStyle.DropDownList,Width=160,AccessibleName=Locale.T("Filtrar por acto o parte")};
            var states=new StudioCombo{DropDownStyle=ComboBoxStyle.DropDownList,Width=155,AccessibleName=Locale.T("Filtrar por estado")};
            filters.Controls.Add(new Label{Text=Locale.T("Buscar capítulos"),AutoSize=true,Margin=new Padding(6,7,5,0)});
            filters.Controls.Add(query);filters.Controls.Add(parts);filters.Controls.Add(states);
            var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,Padding=new Padding(5,8,5,0)};
            var stats=new Label{AutoSize=true,UseMnemonic=false,Margin=new Padding(8,9,4,0)};
            var visible=new List<ChapterOutline.Row>();
            string[] partValues=new string[0],stateValues=new string[0];
            bool binding=false,refreshing=false;
            grid.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.None;
            grid.RowTemplate.Height=Math.Max(30,form.Font.Height+13);
            grid.Columns.Add(new DataGridViewTextBoxColumn{HeaderText=Locale.T("Orden"),Width=66,SortMode=DataGridViewColumnSortMode.NotSortable});
            foreach(var column in new[]{Tuple.Create("Capítulo",210f),Tuple.Create("Acto o parte",118f),
                Tuple.Create("Estado",106f),Tuple.Create("Palabras",85f)}){
                grid.Columns.Add(new DataGridViewTextBoxColumn{HeaderText=column.Item1,AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill,
                    MinimumWidth=68,FillWeight=column.Item2,SortMode=DataGridViewColumnSortMode.NotSortable});
            }
            grid.VirtualMode=true;grid.AllowDrop=true;grid.AccessibleName=Locale.T("Orden de capítulos de la novela");
            Func<ChapterOutline.Row> selected=()=>{
                var row=grid.CurrentRow;
                return row==null||row.Index>=visible.Count?null:visible[row.Index];
            };
            grid.CellValueNeeded+=(s,e)=>{
                if(e.RowIndex<0||e.RowIndex>=visible.Count)return;
                var item=visible[e.RowIndex];
                switch(e.ColumnIndex){
                    case 0:e.Value=draft.Position(item)+1;break;
                    case 1:e.Value=item.Read("title");break;
                    case 2:e.Value=item.Read("act");break;
                    case 3:e.Value=item.Read("state");break;
                    case 4:e.Value=words[item.Id].ToString("N0");break;
                }
            };

            Action<ChapterOutline.Row> render=null;
            Action reloadFilters=null;
            Action update=null;
            Func<bool> commit=()=>{
                try{form.UseWaitCursor=true;draft.Apply();}
                catch(InvalidDataException error){MessageBox.Show(form,error.Message,Locale.T("Escaleta"));return false;}
                catch(InvalidOperationException error){MessageBox.Show(form,error.Message,Locale.T("Escaleta"));return false;}
                finally{form.UseWaitCursor=false;}
                draft=new ChapterOutline(book);Changed();return true;
            };
            var apply=Surface.Button("Aplicar cambios",()=>{
                var active=selected();string id=active==null?"":active.Id;
                if(!commit())return;
                RefreshView();
                reloadFilters();render(draft.Rows.FirstOrDefault(row=>row.Id==id));
            },true);
            Action open=()=>{
                var active=selected();
                if(active==null)return;
                if(draft.HasChanges&&!commit())return;
                opened=active.Record;form.Close();
            };
            var openButton=ActionButton("Abrir capítulo",open);
            Action navigate=()=>{
                if(draft.HasChanges&&MessageBox.Show(form,Locale.T("¿Aplicar los cambios pendientes y abrir el capítulo?"),
                    Locale.T("Abrir capítulo"),MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK)return;
                open();
            };
            Action<int> step=delta=>{
                var active=selected();int i=visible.IndexOf(active),next=i+delta;
                if(i<0||next<0||next>=visible.Count)return;
                draft.Move(active,visible[next],delta>0);render(active);
            };
            var earlier=ActionButton("Subir",()=>step(-1));var later=ActionButton("Bajar",()=>step(1));
            var go=ActionButton("Mover a posición…",()=>{
                var active=selected();if(active==null)return;
                int count=draft.Rows.Count();
                string value=Input.Ask(form,Locale.T("Mover capítulo"),"Posición en la novela (1–"+count+")",(draft.Position(active)+1).ToString());
                if(value==null)return;
                int position;
                if(!Int32.TryParse(value,out position)||position<1||position>count){MessageBox.Show(form,Locale.F("Elige una posición entre 1 y {0}.", count));return;}
                draft.MoveTo(active,position-1);render(active);
            });
            var close=ActionButton("Cerrar",()=>form.Close());form.CancelButton=close;
            footer.Controls.Add(apply);footer.Controls.Add(openButton);footer.Controls.Add(earlier);footer.Controls.Add(later);
            footer.Controls.Add(go);footer.Controls.Add(close);footer.Controls.Add(stats);

            update=()=>{
                var active=selected();
                bool changed=draft.HasChanges;
                apply.Enabled=changed;openButton.Enabled=active!=null;
                openButton.Text=changed?Locale.T("Aplicar y abrir"):Locale.T("Abrir capítulo");
                int i=visible.IndexOf(active);
                earlier.Enabled=i>0;later.Enabled=i>=0&&i<visible.Count-1;
                go.Enabled=active!=null&&words.Count>1;
                stats.Text=Locale.F("{0} de {1} capítulos · {2} palabras{3}", visible.Count, words.Count, words.Values.Sum(value=>(long)value).ToString("N0"), (changed?" · Cambios pendientes":""));
                int target=0,events=0;
                bool hasTarget=active!=null&&Int32.TryParse(active.Read("goal"),out target)&&target>0;
                if(active!=null)eventCounts.TryGetValue(active.Id,out events);
                long actual=active==null?0:words[active.Id];
                chapterProgress.Text=active==null?Locale.T("Selecciona un capítulo."):
                    Locale.F("{0}{1} palabras · {2} acontecimientos", actual.ToString("N0"), (hasTarget?" de "+active.Read("goal"):""), events);
                meter.Visible=hasTarget;
                if(hasTarget)meter.Value=(int)Math.Min(100L,actual*100L/target);
            };
            Action bind=()=>{
                var active=selected();binding=true;
                try{
                    heading.Text=active==null?Locale.T("Capítulo"):Locale.F("Capítulo {0}", (draft.Position(active)+1));
                    foreach(var editor in editors){
                        editor.Item2.Enabled=active!=null;editor.Item2.Text=active==null?"":active.Read(editor.Item1);
                        editor.Item2.ClearUndo();
                    }
                }finally{binding=false;}
                update();
            };
            foreach(var editor in editors){
                var control=editor.Item2;string key=editor.Item1;
                control.TextChanged+=(s,e)=>{
                    var active=selected();
                    if(binding||active==null)return;
                    active.Edit(key,control.Text);grid.InvalidateRow(grid.CurrentRow.Index);update();
                };
            }
            reloadFilters=()=>{
                refreshing=true;
                try{
                    string oldPart=parts.SelectedIndex>0?partValues[parts.SelectedIndex-1]:null;
                    string oldState=states.SelectedIndex>0?stateValues[states.SelectedIndex-1]:null;
                    partValues=draft.Rows.Select(row=>row.Read("act")).Distinct().OrderBy(value=>value).ToArray();
                    stateValues=draft.Rows.Select(row=>row.Read("state")).Distinct().OrderBy(value=>value).ToArray();
                    parts.Items.Clear();parts.Items.Add("Todas las partes");parts.Items.AddRange(partValues.Select(value=>value==""?"Sin parte":value).ToArray());
                    states.Items.Clear();states.Items.Add("Todos los estados");states.Items.AddRange(stateValues.Select(value=>value==""?"Sin estado":value).ToArray());
                    parts.SelectedIndex=Array.IndexOf(partValues,oldPart)+1;
                    states.SelectedIndex=Array.IndexOf(stateValues,oldState)+1;
                }finally{refreshing=false;}
            };
            render=keep=>{
                refreshing=true;
                try{
                    string term=query.Text.Trim();
                    grid.RowCount=0;
                    visible=draft.Rows.Where(row=>(parts.SelectedIndex<=0||row.Read("act")==partValues[parts.SelectedIndex-1])&&
                        (states.SelectedIndex<=0||row.Read("state")==stateValues[states.SelectedIndex-1])&&
                        (term==""||ContainsText(row.Read("title"),term)||ContainsText(row.Read("synopsis"),term))).ToList();
                    grid.RowCount=visible.Count;
                    if(visible.Count>0)grid.CurrentCell=grid.Rows[Math.Max(0,visible.IndexOf(keep))].Cells[1];
                }finally{refreshing=false;}
                bind();
            };
            query.TextChanged+=(s,e)=>render(selected());
            parts.SelectedIndexChanged+=(s,e)=>{if(!refreshing)render(selected());};
            states.SelectedIndexChanged+=(s,e)=>{if(!refreshing)render(selected());};
            grid.CurrentCellChanged+=(s,e)=>{if(!refreshing)bind();};
            grid.CellDoubleClick+=(s,e)=>{if(e.RowIndex>=0)navigate();};
            grid.KeyDown+=(s,e)=>{
                if(e.Alt&&(e.KeyCode==Keys.Up||e.KeyCode==Keys.Down)){e.SuppressKeyPress=true;step(e.KeyCode==Keys.Up?-1:1);}
                else if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;navigate();}
            };
            EnableOutlineDrag(grid,()=>visible,(row,anchor,after)=>{draft.Move(row,anchor,after);render(row);});
            form.FormClosing+=(s,e)=>{
                if(opened==null&&draft.HasChanges&&MessageBox.Show(form,Locale.T("¿Descartar los cambios pendientes de la escaleta?"),
                    Locale.T("Cerrar escaleta"),MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)e.Cancel=true;
            };
            form.Controls.Add(splitView);form.Controls.Add(footer);form.Controls.Add(filters);
            reloadFilters();render(draft.Rows.FirstOrDefault(row=>row.Record==chapter));
            form.ActiveControl=query;form.ShowDialog(this);
        }
        if(opened!=null){SetChapter(opened);Switch("Manuscrito");text.Focus();}
    }

    static void EnableOutlineDrag(DataGridView grid,Func<List<ChapterOutline.Row>> rows,
        Action<ChapterOutline.Row,ChapterOutline.Row,bool> move){
        const string format="WORL-D.ChapterOrder";
        Point start=Point.Empty;ChapterOutline.Row dragging=null;int line=-1;
        Func<DragEventArgs,Tuple<ChapterOutline.Row,ChapterOutline.Row,bool,int>> target=e=>{
            if(!e.Data.GetDataPresent(format,false))return null;
            var list=rows();string id=e.Data.GetData(format,false) as string;
            var source=list.FirstOrDefault(row=>row.Id==id);
            var location=grid.PointToClient(new Point(e.X,e.Y));
            var hit=grid.HitTest(location.X,location.Y);
            if(source==null||hit.RowIndex<0||hit.RowIndex>=list.Count||list[hit.RowIndex]==source)return null;
            var bounds=grid.GetRowDisplayRectangle(hit.RowIndex,false);
            bool after=location.Y>=bounds.Top+bounds.Height/2;
            return Tuple.Create(source,list[hit.RowIndex],after,after?bounds.Bottom-1:bounds.Top);
        };
        grid.MouseDown+=(s,e)=>{
            var hit=grid.HitTest(e.X,e.Y);start=e.Location;
            dragging=e.Button==MouseButtons.Left&&hit.RowIndex>=0&&hit.RowIndex<rows().Count?rows()[hit.RowIndex]:null;
        };
        grid.MouseMove+=(s,e)=>{
            if(dragging==null||e.Button!=MouseButtons.Left)return;
            var bounds=new Rectangle(start.X-SystemInformation.DragSize.Width/2,start.Y-SystemInformation.DragSize.Height/2,
                SystemInformation.DragSize.Width,SystemInformation.DragSize.Height);
            if(bounds.Contains(e.Location))return;
            var data=new DataObject();data.SetData(format,false,dragging.Id);dragging=null;
            grid.DoDragDrop(data,DragDropEffects.Move);
        };
        DragEventHandler preview=(s,e)=>{
            var hovered=target(e);e.Effect=hovered==null?DragDropEffects.None:DragDropEffects.Move;
            int marker=hovered==null?-1:hovered.Item4;
            if(marker!=line){line=marker;grid.Invalidate();}
        };
        grid.DragEnter+=preview;grid.DragOver+=preview;
        grid.DragLeave+=(s,e)=>{line=-1;grid.Invalidate();};
        grid.DragDrop+=(s,e)=>{
            var destination=target(e);line=-1;grid.Invalidate();
            if(destination!=null)move(destination.Item1,destination.Item2,destination.Item3);
        };
        grid.Paint+=(s,e)=>{
            if(line<0)return;
            using(var pen=new Pen(Surface.Navy,3))e.Graphics.DrawLine(pen,1,line,grid.ClientSize.Width-3,line);
        };
    }
}
}
