        [System.Runtime.InteropServices.DllImport("libX11.so.6")] static extern IntPtr XOpenDisplay(IntPtr name);
        [System.Runtime.InteropServices.DllImport("libX11.so.6")] static extern int XFlush(IntPtr d);
        [System.Runtime.InteropServices.DllImport("libXtst.so.6")] static extern int XTestFakeMotionEvent(IntPtr d,int screen,int x,int y,int ms);
        [System.Runtime.InteropServices.DllImport("libXtst.so.6")] static extern int XTestFakeButtonEvent(IntPtr d,int key,bool pressed,int ms);
        [System.Runtime.InteropServices.DllImport("libXtst.so.6")] static extern int XTestFakeKeyEvent(IntPtr d,int key,bool pressed,int ms);
        internal void Probe(){
            var d=XOpenDisplay(IntPtr.Zero);
            Action pump=()=>{XFlush(d);for(int r=0;r<6;r++){System.Threading.Thread.Sleep(15);Application.DoEvents();}};
            var a=mounted[0].Editor;var b=mounted[2].Editor;
            a.Focus();pump();
            var from=a.PointToScreen(a.GetPositionFromCharIndex(2));var to=b.PointToScreen(b.GetPositionFromCharIndex(3));
            Console.WriteLine("positions "+from+" "+to);
            XTestFakeMotionEvent(d,0,from.X,from.Y+4,0);pump();
            XTestFakeButtonEvent(d,1,true,0);pump();
            for(int j=1;j<=6;j++){
                XTestFakeMotionEvent(d,0,from.X+(to.X-from.X)*j/6,from.Y+4+(to.Y-from.Y)*j/6,0);pump();
                Console.WriteLine("drag "+dragIndex+" "+dragEnd+" "+dragCaret);
            }
            XTestFakeButtonEvent(d,1,false,0);pump();
            Console.WriteLine("range "+passage.Count+" focus "+manuscript.ContainsFocus);
            if(passage.Count!=3)throw new Exception("Mouse failed");
            Console.WriteLine("text "+PassageText());
            XTestFakeKeyEvent(d,38,true,0);XTestFakeKeyEvent(d,38,false,0);pump();
            Console.WriteLine("typed "+Draft.Text(session[0])+" / "+Draft.Text(session[2]));
            if(passage.Count>0||!Draft.Text(session[0]).EndsWith("a"))throw new Exception("Keyboard failed");
            Console.WriteLine("active "+active.Focused+" canUndo "+active.CanUndo+" focus "+manuscript.ContainsFocus+" pending "+pending.Count);
            XTestFakeKeyEvent(d,37,true,0);XTestFakeKeyEvent(d,52,true,0);XTestFakeKeyEvent(d,52,false,0);XTestFakeKeyEvent(d,37,false,0);pump();
            if(!Draft.Text(session[0]).Contains("lluvia")||!Draft.Text(session[2]).StartsWith("Fin"))throw new Exception("Ctrl Z failed");
            Console.WriteLine("OK Ctrl Z");
            var origin=mounted[0].Editor;
            origin.Focus();origin.Select(2,2);
            string original=Draft.Text(session[0]);bool dialogSeen=false;
            using(var t=new Timer{Interval=80}){
                t.Tick+=(sender,args)=>{
                    var dlg=Application.OpenForms.OfType<Input>().FirstOrDefault();
                    if(dlg==null)return;
                    var field=Descendants(dlg).OfType<TextBox>().First();
                    dialogSeen=field.Text==original.Substring(2,2);field.Text="ñÁ";
                    t.Stop();dlg.DialogResult=DialogResult.OK;
                };
                t.Start();
                XTestFakeKeyEvent(d,68,true,0);XTestFakeKeyEvent(d,68,false,0);pump();pump();
            }
            if(!dialogSeen||Draft.Text(session[0])!=original.Remove(2,2).Insert(2,"ñÁ"))throw new Exception("F2 dialogue");
            UndoPassage();
            if(Draft.Text(session[0])!=original)throw new Exception("Undo dialogue");
            Console.WriteLine("OK F2 edit and undo");
        }
        internal void ProbeLong(){
            var d=XOpenDisplay(IntPtr.Zero);
            Action pump=()=>{XFlush(d);for(int r=0;r<6;r++){System.Threading.Thread.Sleep(15);Application.DoEvents();}};
            var a=mounted[0].Editor;
            a.Focus();pump();
            var from=a.PointToScreen(a.GetPositionFromCharIndex(2));
            var to=manuscript.PointToScreen(new Point(105,manuscript.Height-2));
            XTestFakeMotionEvent(d,0,from.X,from.Y+4,0);pump();
            XTestFakeButtonEvent(d,1,true,0);pump();
            XTestFakeMotionEvent(d,0,to.X,to.Y,0);
            for(int j=0;j<20;j++)pump();
            Console.WriteLine("viewport page "+page+" index "+dragEnd+" recycled "+a.IsDisposed);
            XTestFakeButtonEvent(d,1,false,0);pump();
            if(passage.Count<4||!PassageText().StartsWith("ueba"))throw new Exception("long drag failed");
            Console.WriteLine("OK long selection "+passage.Count+" scenes");
            ResetPassage();Page(2);pump();
            if(!a.IsDisposed)throw new Exception("Retained drag origin");
            Page(-100);pump();
        }
        internal void ProbeEdges(Form frame){
            var d=XOpenDisplay(IntPtr.Zero);
            Action pump=()=>{XFlush(d);for(int r=0;r<5;r++){System.Threading.Thread.Sleep(15);Application.DoEvents();}};
            Action<Control,Point,bool> drag=(grip,goal,escape)=>{
                var origin=grip.PointToScreen(new Point(34,grip.Height/2));
                var target=deskSplit.PointToScreen(goal);
                XTestFakeMotionEvent(d,0,origin.X,origin.Y,0);pump();
                XTestFakeButtonEvent(d,1,true,0);pump();
                XTestFakeMotionEvent(d,0,target.X,target.Y,0);pump();
                if(!dockHint.Visible||dockHint.Bounds!=DockBounds(HitEdge(goal)))throw new Exception("Dock preview "+goal);
                if(escape){XTestFakeKeyEvent(d,9,true,0);XTestFakeKeyEvent(d,9,false,0);pump();}
                XTestFakeButtonEvent(d,1,false,0);pump();
                if(dockHint.Visible||dockGrip!=null)throw new Exception("Leaked docking preview");
            };
            frame.Bounds=new Rectangle(50,90,480,400);frame.Activate();pump();
            int w=deskSplit.Width,h=deskSplit.Height;
            var floatingGrip=frame.Controls.Find("DockHandle",true).Single();
            drag(floatingGrip,new Point(w-8,h/2),true);
            if(frame.IsDisposed)throw new Exception("Cancelled docking");
            drag(floatingGrip,new Point(w-8,h/2),false);
            if(!frame.IsDisposed||panelEdge!=DockStyle.Right)throw new Exception("Right edge");
            var header=side.Controls.Find("DockHandle",true).Single();
            drag(header,new Point(w/2,h-8),false);
            if(panelEdge!=DockStyle.Bottom)throw new Exception("Bottom edge");
            drag(header,new Point(8,h/2),false);
            if(panelEdge!=DockStyle.Left)throw new Exception("Left edge");
            drag(header,new Point(w/2,8),false);
            if(panelEdge!=DockStyle.Top)throw new Exception("Top edge");
            Console.WriteLine("OK mouse docking four edges, preview and Escape");
        }
        internal static void ProbeBoard(){
            var d=XOpenDisplay(IntPtr.Zero);
            Action pump=()=>{XFlush(d);for(int r=0;r<5;r++){System.Threading.Thread.Sleep(15);Application.DoEvents();}};
            using(var frm=new Form{Size=new Size(1040,690),StartPosition=FormStartPosition.CenterScreen,Text="WORL-D"}){
                StudioPalette.Inherit(frm);
                var canvas=new StoryBoardSurface{Dock=DockStyle.Fill};
                frm.Controls.Add(canvas);frm.Show();pump();
                var book=Model.New("Test");
                var docs=new[]{"La carta del farero","La segunda llave","El muelle vacío"}.Select(x=>Model.Chapter(x,"Acto I")).ToList();
                docs[0]["synopsis"]="Clara descubre la antigua dirección de su padre.";
                docs[1]["synopsis"]="El sello encaja en el hueco de la caja.";
                docs[2]["synopsis"]="Una barca regresa sin tripulación.";
                var ids=docs.Select(Draft.Id).ToArray();
                var relationship=new NarrativeEdge("s",ids[0],ids[1],EdgeKind.Typed,"anticipa");
                for(int i=0;i<3;i++)StoryBoardSettings.StoreLocation(book,ids[i],new Point(42+320*i,70));
                var frame=Model.Obj("id","f","name","El secreto del puerto","kind","frame","members",new L{ids[0],ids[1]},"hidden","0","rgb",0x4568b6);
                StoryBoardSettings.ApplySpace(book,StoryBoardSettings.GroupEdit(book,"f",frame));
                Action redraw=()=>canvas.Display(book,docs,new List<NarrativeEdge>{relationship},2,100,true);
                int moves=0;canvas.MoveBatch=batch=>{moves++;StoryBoardSettings.ApplySpace(book,StoryBoardSettings.Move(book,batch));redraw();};
                redraw();pump();
                Action<int,int> move=(x,y)=>{var pt=canvas.PointToScreen(new Point(x,y));XTestFakeMotionEvent(d,0,pt.X,pt.Y,0);pump();};
                Action<bool> click=down=>{XTestFakeButtonEvent(d,1,down,0);pump();};
                Action<int,bool> key=(n,down)=>{XTestFakeKeyEvent(d,n,down,0);pump();};
                move(110,120);click(true);click(false);
                key(37,true);move(405,125);click(true);click(false);key(37,false);
                if(canvas.Selection().Length!=2)throw new Exception("Ctrl selection");
                move(105,119);click(true);move(105,376);click(false);
                if(moves!=1||StoryBoardSettings.Location(book,ids[0]).Value.Y<300||
                    StoryBoardSettings.Location(book,ids[1]).Value.Y!=StoryBoardSettings.Location(book,ids[0]).Value.Y)
                    throw new Exception("Group motion "+moves);
                move(960,590);click(true);click(false);
                move(73,310);click(true);click(false);
                if(canvas.Selection().Length!=2)throw new Exception("Frame caption selection");
                move(950,600);click(true);click(false);
                key(50,true);move(20,290);click(true);move(650,570);click(false);key(50,false);
                if(canvas.Selection().Length!=2)throw new Exception("Box selection");
                using(var bitmap=new Bitmap(frm.Width,frm.Height)){
                    using(var g=Graphics.FromImage(bitmap))g.CopyFromScreen(frm.Location,Point.Empty,bitmap.Size);
                    bitmap.Save("frame-preview.png");
                }
                move(100,385);click(true);move(420,128);click(false);
                if(moves!=1)throw new Exception("Collision changed card positions");
                Console.WriteLine("OK board Ctrl selection, group drag, box and collision");
                frm.Close();
            }
        }
        internal void ProbeInventory(D scene,D owner){
            var gold=Model.Entry("Oro","Objetos");
            Model.A(volume,"entries").Add(gold);
            Read(new List<D>{scene});scene["povId"]=Id(owner);
            using(var timer=new Timer{Interval=170}){
                int step=0;
                timer.Tick+=(sender,e)=>{
                    var dlg=Application.OpenForms.Cast<Form>().Last();
                    var stage=step++;
                    if(stage==0){
                        dlg.BeginInvoke((Action)(()=>Descendants(dlg).OfType<Button>().Single(btn=>btn.AccessibleName==T("Recurso")).PerformClick()));
                    }else if(stage==1){
                        var pick=Descendants(dlg).OfType<ListBox>().Single();
                        pick.SelectedIndex=1;dlg.DialogResult=DialogResult.OK;
                    }else{
                        timer.Stop();
                        foreach(var box in Descendants(dlg).OfType<TextBox>())box.Text=box.AccessibleName==T("Cantidad")?"17":"4";
                        dlg.DialogResult=DialogResult.OK;
                    }
                };
                timer.Start();EditMovement(null,"gain");
            }
            var m=Draft.Moves(scene).Single();
            if((int)m["units"]!=17||Draft.Day(scene)!=4||V(m,"asset")!=Id(gold)||V(m,"who")!=Id(owner))
                throw new InvalidDataException("Inventory picker");
            CloseSide();Model.A(volume,"entries").Remove(gold);
            foreach(string k in new[]{"worldMoves","storyDay","povId"})scene.Remove(k);
            Console.WriteLine("OK inventory form, owner, picker, day and quantity");
        }
        sealed class SpeechFixture {
            public int Count{get{return 1;}}
            public SpeechFixture GetVoices(string required,string optional){return this;}
            public SpeechFixture Item(int index){return this;}
            public string GetDescription(int language){return "Test";}
            public object Voice{get;set;}
            public int Rate{get;set;}
            internal bool paused,done;
            internal readonly List<string> spoken=new List<string>();
            public void Pause(){paused=true;}
            public void Resume(){paused=false;}
            public void Speak(string value,int flags){
                if(flags!=19)throw new InvalidDataException("Expected literal speech");
                spoken.Add(value);done=false;
            }
            public bool WaitUntilDone(int delay){return done;}
        }
        internal void ProbeSpeech(){
            var source=new SpeechFixture();
            using(var speaker=new Narrator(source))
            using(var timer=new Timer{Interval=300}){
                int step=0;
                timer.Tick+=(sender,e)=>{
                    var dlg=Application.OpenForms.Cast<Form>().Last();
                    Action<string> click=name=>Descendants(dlg).OfType<Button>().Single(btn=>btn.Text==T(name)).PerformClick();
                    switch(step++){
                        case 0:click("Reproducir");break;
                        case 1:click("Pausa");if(!source.paused)throw new Exception("pause");break;
                        case 2:Descendants(dlg).OfType<NumericUpDown>().Single().Value=3;click("Reanudar");source.done=true;break;
                        case 3:if(source.paused||source.Rate!=3||source.spoken.Last()!="Fin")throw new Exception("rate, resume, advance");click("Anterior");break;
                        case 4:click("Detener");timer.Stop();dlg.Close();break;
                    }
                };
                timer.Start();Reader(this,new List<string>{"<speak>Uno</speak>","Fin"},speaker);
            }
            if(source.spoken.First()!="<speak>Uno</speak>"||source.spoken.Last()!=""||source.spoken.Count(x=>x=="<speak>Uno</speak>")!=2)
                throw new Exception("speech stop or restart");
            Console.WriteLine("OK speech controls with simulated voice");
        }
        internal void ProbeReview(D node){
            var original=new D(node);
            node["html"]=Model.Html("Un río azul y frío.");node.Remove("nativeRtf");node["revisions"]=new L();
            Draft.Version(node,"Primera");
            node["html"]=Model.Html("Un río gris y tibio.");
            Read(new List<D>{node});Application.DoEvents();
            using(var timer=new Timer{Interval=300}){
                int step=0;
                timer.Tick+=(sender,e)=>{
                    var dlg=Application.OpenForms.Cast<Form>().Last();
                    if(step++==0){
                        Descendants(dlg).OfType<ListBox>().Single().SelectedIndex=0;
                        dlg.DialogResult=DialogResult.OK;
                    }else{
                        timer.Stop();
                        var strip=Descendants(dlg).OfType<ReviewStrip>().Single();
                        if(strip.Current==null||strip.Current.A!=7)throw new InvalidDataException("Review selection");
                        using(var image=new Bitmap(dlg.Width,dlg.Height)){
                            using(var g=Graphics.FromImage(image))g.CopyFromScreen(dlg.Location,Point.Empty,image.Size);
                            image.Save("review-preview.png");
                        }
                        Descendants(dlg).OfType<Button>().Single(btn=>btn.Text==T("Recuperar selección")).PerformClick();
                    }
                };
                timer.Start();ReviewNode();
            }
            if(Draft.Text(node)!="Un río azul y tibio."||Model.A(node,"revisions").Count!=2)
                throw new InvalidDataException("Selective restore");
            node.Clear();foreach(var pair in original)node[pair.Key]=pair.Value;
            Read(new List<D>{node});
            Console.WriteLine("OK selective word restore, preserves independent edit and history");
        }
        internal void ProbeResearch(D scene,D other){
            Read(new List<D>{scene});Application.DoEvents();
            var source=Research.Link(other,Model.Obj("name","Atlas del puerto","author","María Montes","year","1998",
                "tags","Cartografía · Navegación","key","ref:"+Model.Id()));
            Research.Link(other,Model.Obj("name","Diario de navegación","author","Elena Ríos","year","1927","key","ref:"+Model.Id()));
            using(var timer=new Timer{Interval=300}){
                int step=0;
                timer.Tick+=(sender,e)=>{
                    var dlg=Application.OpenForms.Cast<Form>().Last();
                    Action<string> click=name=>Descendants(dlg).OfType<Button>().Single(b=>b.Text==T(name)).PerformClick();
                    switch(step++){
                        case 0:
                            var filter=Descendants(dlg).OfType<TextBox>().Single();
                            filter.Text="Montes";if(Descendants(dlg).OfType<DataGridView>().Single().Rows.Count!=1)throw new Exception("Research search");
                            click("Vincular");break;
                        case 1:dlg.BeginInvoke((Action)(()=>click("Nueva cita")));break;
                        case 2:
                            foreach(var box in Descendants(dlg).OfType<TextBox>()){
                                box.Text=box.AccessibleName==T("Página o tiempo")?"p. 32":box.AccessibleName==T("Cita")?"Al amanecer, la luz alcanzaba el muelle.":"Comprobar el rumbo en la segunda escena.";
                            }
                            dlg.DialogResult=DialogResult.OK;break;
                        case 3:
                            Descendants(dlg).OfType<CheckBox>().Single().Checked=false;
                            Descendants(dlg).OfType<DataGridView>().Single().CurrentCell=Descendants(dlg).OfType<DataGridView>().Single().Rows[1].Cells[0];
                            break;
                        default:
                            timer.Stop();
                            using(var image=new Bitmap(dlg.Width,dlg.Height)){
                                using(var g=Graphics.FromImage(image))g.CopyFromScreen(dlg.Location,Point.Empty,image.Size);
                                image.Save("research-preview.png");
                            }
                            dlg.Close();break;
                    }
                };
                timer.Start();Resources();
            }
            if(Research.Quotes(source).Any()||Research.Quotes(Research.Links(scene).Single()).Single()["locator"].ToString()!="p. 32")
                throw new InvalidDataException("Local quotation");
            scene.Remove("bibliography");other.Remove("bibliography");
            Console.WriteLine("OK research desk, filter, cross-volume link and scene citation");
        }
        internal void ProbePlanner(D scene,D other){
            var original=new D(volume);
            volume["bookGoal"]=80000;volume["deadline"]=WritingActivity.DateKey(DateTime.Today.AddDays(80));volume["dayGoal"]=1200;
            WritingPlan.Schedule(volume,31,WritingActivity.DateKey(DateTime.Today.AddDays(3)));
            volume["workDays"]=new L();
            for(int i=1;i<=28;i++)if(i%7!=0){
                Draft.Track(volume,830+i*10,DateTime.Today.AddDays(-i));WritingActivity.Record(volume,DateTime.Today.AddDays(-i).AddHours(10),1800);
            }
            var peerBook=host.saga.Owner(other);
            var priorPeer=new D(peerBook);peerBook["bookGoal"]=1;
            using(var edit=new Timer{Interval=300}){
                edit.Tick+=(sender,e)=>{
                    edit.Stop();
                    var dlg=Application.OpenForms.Cast<Form>().Last();
                    var days=Descendants(dlg).OfType<CheckBox>().ToList();
                    if(days.Count!=7||days.Count(b=>b.Checked)!=5)throw new Exception("plan mask not loaded");
                    days[5].Checked=true;
                    Descendants(dlg).OfType<TextBox>().Single(b=>b.AccessibleName==T("Palabras del libro")).Text="82000";
                    dlg.DialogResult=DialogResult.OK;
                };
                edit.Start();
                if(!EditPlan(volume,this)||WritingPlan.Week(volume)!=63||WritingActivity.Number(volume,"bookGoal")!=82000)
                    throw new Exception("goal editor failed");
            }
            using(var timer=new Timer{Interval=310}){
                int step=0;
                timer.Tick+=(sender,e)=>{
                    var dlg=Application.OpenForms.Cast<Form>().Last();
                    var grid=Descendants(dlg).OfType<DataGridView>().Single();
                    var mode=Descendants(dlg).OfType<ComboBox>().Single(b=>b.AccessibleName==T("Vista"));
                    Action<string> snap=file=>{
                        using(var image=new Bitmap(dlg.Width,dlg.Height)){
                            using(var g=Graphics.FromImage(image))g.CopyFromScreen(dlg.Location,Point.Empty,image.Size);
                            image.Save(file+".png");
                        }
                    };
                    switch(step++){
                        case 0:
                            if(grid.Rows.Count!=28)throw new Exception("plan rows");
                            snap("plan-preview");mode.SelectedIndex=1;break;
                        case 1:
                            if(grid.Rows.Count!=28)throw new Exception("history rows");
                            snap("plan-trend");mode.SelectedIndex=3;break;
                        case 2:
                            if(grid.Rows.Count!=2||Convert.ToInt64(grid.Rows[1].Cells[3].Value)!=0||
                                Convert.ToInt64(grid.Rows[0].Cells[3].Value)!=82000-Convert.ToInt64(grid.Rows[0].Cells[1].Value))
                                throw new Exception("saga rows or independent deficits");
                            mode.SelectedIndex=2;Descendants(dlg).OfType<CheckBox>().Single().Checked=true;break;
                        case 3:
                            if(grid.Rows.Cast<DataGridViewRow>().Any(r=>r.Tag==other))throw new Exception("volume scope");
                            dlg.Size=new Size(740,540);break;
                        default:
                            snap("plan-small");timer.Stop();dlg.Close();break;
                    }
                };
                timer.Start();Planner();
            }
            volume.Clear();foreach(var pair in original)volume[pair.Key]=pair.Value;
            peerBook.Clear();foreach(var pair in priorPeer)peerBook[pair.Key]=pair.Value;
            Console.WriteLine("OK writing plan, goals, schedule, activity, saga, pending and narrow layout");
        }
        internal void ProbeDesigner(){
            using(var timer=new Timer{Interval=340}){
                int step=0;
                timer.Tick+=(sender,e)=>{
                    var dlg=Application.OpenForms.OfType<AtlasWindow>().Last();
                    var controls=Descendants(dlg).ToList();
                    switch(step++){
                        case 0:
                            if(!controls.OfType<ComboBox>().Any(c=>c.Items.Count==5&&c.Items[4].ToString().Contains("Final Draft")))throw new Exception("formats");
                            var method=typeof(AtlasWindow).GetMethod("ProcessCmdKey",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
                            foreach(var key in new[]{Keys.PageUp,Keys.PageDown,Keys.PageDown}){
                                if(!(bool)method.Invoke(dlg,new object[]{new Message(),Keys.Control|key}))throw new Exception("section navigation");
                            }
                            if(!controls.OfType<ListBox>().Any(c=>c.SelectedIndex==1&&c.AccessibleName==T("Secciones")))throw new Exception("section focus");
                            Console.WriteLine("OK designer keyboard section navigation");
                            break;
                        case 1:
                            controls.OfType<Button>().First(c=>c.Visible&&c.Text==T("Marcar todos")).PerformClick();
                            dlg.SelectPage(2);break;
                        case 2:
                            controls.OfType<Button>().First(c=>c.Visible&&c.Text==T("Aplicar plantilla")).PerformClick();
                            break;
                        case 3:
                            if(!controls.OfType<Label>().Any(c=>c.Text.Contains("148 × 210")))throw new Exception("preset size");
                            using(var image=new Bitmap(dlg.ClientSize.Width,dlg.ClientSize.Height)){
                                using(var g=Graphics.FromImage(image))g.CopyFromScreen(dlg.PointToScreen(Point.Empty),Point.Empty,image.Size);
                                image.Save("edition-preview.png");
                            }
                            dlg.SelectPage(3);break;
                        case 4:
                            foreach(var option in controls.OfType<CheckBox>().Where(c=>c.Visible))option.Checked=true;
                            dlg.SelectPage(4);break;
                        case 5:dlg.SelectPage(5);break;
                        case 6:
                            controls.OfType<Button>().First(c=>c.Visible&&c.Text==T("Actualizar vista previa")).PerformClick();
                            if(!controls.OfType<TextBox>().Any(c=>c.Visible&&c.Text.Contains("1   ")))throw new Exception("preview "+dlg.Feedback.Text);
                            timer.Stop();dlg.DialogResult=DialogResult.Cancel;break;
                    }
                };
                timer.Start();host.DesignEdition(this);
            }
            Console.WriteLine("OK designer scope, presets, preview and cancel");
        }
