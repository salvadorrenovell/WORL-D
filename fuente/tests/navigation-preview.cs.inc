        main.OpenDrawer(true,false);
        main.text.Select(0,Math.Min(5,main.text.TextLength));
        var selectionLength=main.text.SelectionLength;
        main.FoldRibbon();Application.DoEvents();
        if(main.tools.Visible||main.text.SelectionLength!=selectionLength)throw new Exception("fold lost selection");
        main.FoldRibbon();Application.DoEvents();if(!main.tools.Visible)throw new Exception("ribbon not restored");
        Console.WriteLine("OK ribbon fold and restore");
        for(int i=1;i<=4;i++){
            main.drawerMode.MoveBy(1);Application.DoEvents();
            if(main.drawerMode.SelectedIndex!=i%4||!new[]{main.summaryPane,main.referencePane,main.notesPane,main.reviewPane}[i%4].Visible)
                throw new Exception("inspector selection");
        }
        main.drawerMode.SelectedIndex=2;main.noteBox.Text="Nota de comprobación";main.drawerMode.SelectedIndex=0;
        main.text.Focus();Application.DoEvents();Snap(main,"v132/manuscrito-"+args[0]);
        Console.WriteLine("OK four inspector sections");
        foreach(bool accept in new[]{false,true}){
            using(var jumpTimer=new Timer{Interval=230}){
                int phase=0;
                jumpTimer.Tick+=(sender,e)=>{
                    var dialog=Application.OpenForms.Cast<Form>().Last();
                    var input=Descendants(dialog).OfType<TextBox>().Single(q=>!q.ReadOnly);
                    var results=Descendants(dialog).OfType<ListBox>().Single();
                    if(phase++==0){input.Text="xyz nada";return;}
                    if(phase==2){
                        if(results.Items.Count!=0||((Button)dialog.AcceptButton).Enabled)throw new Exception("empty result");
                        input.Text=accept?"última costa":"tormenta";
                        return;
                    }
                    if(results.Items.Count!=1)throw new Exception("search");
                    jumpTimer.Stop();if(accept)Snap(dialog,"v132/salto-"+args[0]);
                    if(accept)((Button)dialog.AcceptButton).PerformClick();else dialog.DialogResult=DialogResult.Cancel;
                };
                jumpTimer.Start();main.JumpToChapter();Application.DoEvents();
                if(!accept&&(main.chapter!=a||main.text.SelectionLength!=selectionLength))throw new Exception("cancel");
                if(accept&&(main.chapter!=c||main.book!=next||main.noteBox.Text!=""))throw new Exception("cross-volume");
            }
        }
        main.GoVolume(main.saga.Books[0],false);main.SetChapter(a);main.Switch("Manuscrito");Application.DoEvents();
        if(main.noteBox.Text!="Nota de comprobación")throw new Exception("source note");
        Console.WriteLine("OK cancel, no matches, cross-volume jump and return with source notes");
