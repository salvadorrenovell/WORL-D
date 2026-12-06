using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using D = System.Collections.Generic.Dictionary<string,object>;
using L = System.Collections.Generic.List<object>;

namespace WorldDesktop {
internal static class RecoveryJournal {
    // The full recovery state is kept locally, independent of the primary .world file.
    const string Create = "CREATE TABLE snapshot (collection INTEGER NOT NULL, id TEXT NOT NULL, ordinal INTEGER NOT NULL, payload TEXT NOT NULL, PRIMARY KEY(collection,id))";
    const string Rows = "SELECT collection,id,ordinal,payload FROM snapshot ORDER BY collection,ordinal";
    const string Put = "INSERT OR REPLACE INTO snapshot(collection,id,ordinal,payload) VALUES(?1,?2,?3,?4)";
    const string Delete = "DELETE FROM snapshot WHERE collection=?1 AND id=?2";
    const string Begin = "BEGIN IMMEDIATE", End = "COMMIT", Abort = "ROLLBACK";
    const int ApplicationId = 1464095300, SchemaVersion = 1;
    static readonly byte[] Magic = Encoding.ASCII.GetBytes("SQLite format 3\0");
    static readonly UTF8Encoding Utf8 = new UTF8Encoding(false,true);
    static readonly string[] Collections = {"chapters","entries","events"};

    internal static bool IsJournal(string path){
        try {
            using(var file = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){
                foreach(byte b in Magic)if(file.ReadByte()!=b)return false;
                return true;
            }
        }catch(FileNotFoundException){return false;}
    }

    internal static bool Available(){
        try{return Native.sqlite3_libversion_number()>0;}
        catch(DllNotFoundException){return false;}
        catch(EntryPointNotFoundException){return false;}
    }

    sealed class Row {
        internal readonly int Collection,Ordinal;
        internal readonly string Id,Payload;
        internal Row(int collection,string id,int ordinal,string payload){
            Collection=collection;Id=id;Ordinal=ordinal;Payload=payload;
        }
        internal string Key{get{return Collection.ToString(System.Globalization.CultureInfo.InvariantCulture)+":"+Id;}}
    }

    internal static Action Prepare(D snapshot,string file,Action<string> checkpoint=null){
        var header=new D(snapshot);
        var rows=new List<Row>();
        for(int i=0;i<Collections.Length;i++){
            int ordinal=0;
            foreach(var record in Model.Rows(snapshot,Collections[i]))
                rows.Add(new Row(i+1,Model.S(record,"id"),ordinal++,Model.Encode(record)));
            header.Remove(Collections[i]);
        }
        rows.Add(new Row(0,"",0,Model.Encode(header)));
        if(rows.Sum(r=>(long)Utf8.GetByteCount(r.Payload))>128L*1024*1024)
            throw new InvalidDataException(Locale.T("La recuperación supera el límite de tamaño."));
        if(rows.Select(r=>r.Key).Distinct(StringComparer.Ordinal).Count()!=rows.Count)
            throw new InvalidDataException(Locale.T("Hay identificadores duplicados en la recuperación."));
        return ()=> Store(file,rows,checkpoint);
    }

    static void CheckSchema(Database db){
        if(db.Number("PRAGMA application_id")!=ApplicationId || db.Number("PRAGMA user_version")!=SchemaVersion)
            throw new InvalidDataException(Locale.T("La copia de recuperación SQLite utiliza un formato desconocido."));
    }

    static void Store(string path,IList<Row> desired,Action<string> checkpoint){
        if(IsJournal(path)){
            StoreDatabase(path,desired,false,checkpoint);
            return;
        }
        if(!File.Exists(path))File.Delete(path+"-journal");
        Model.Atomic(path,temp=>StoreDatabase(temp,desired,true,null),false,
            checkpoint==null?(Action)null:()=>checkpoint("recovery-before-migration"));
        if(checkpoint!=null)checkpoint("recovery-after-migration");
    }

    static void StoreDatabase(string path,IList<Row> desired,bool create,Action<string> checkpoint){
        using(var db=new Database(path,create)){
            if(!create)CheckSchema(db);
            db.Execute("PRAGMA journal_mode=DELETE");
            db.Execute("PRAGMA synchronous=FULL");
            db.Execute(Begin);
            try {
                if(create){
                    db.Execute(Create);
                    db.Execute("PRAGMA application_id="+ApplicationId);
                    db.Execute("PRAGMA user_version="+SchemaVersion);
                }
                var existing=new Dictionary<string,Row>(StringComparer.Ordinal);
                if(!create)foreach(var row in ReadRows(db))existing.Add(row.Key,row);
                using(var put=db.Prepare(Put)){
                    foreach(var next in desired){
                        Row previous;
                        if(existing.TryGetValue(next.Key,out previous)){
                            existing.Remove(next.Key);
                            if(previous.Ordinal==next.Ordinal&&previous.Payload==next.Payload)continue;
                        }
                        put.Integer(1,next.Collection);put.Text(2,next.Id);put.Integer(3,next.Ordinal);put.Text(4,next.Payload);
                        put.Run();put.Reset();
                    }
                }
                using(var delete=db.Prepare(Delete)){
                    foreach(var old in existing.Values){
                        delete.Integer(1,old.Collection);delete.Text(2,old.Id);delete.Run();delete.Reset();
                    }
                }
                if(checkpoint!=null)checkpoint("recovery-before-commit");
                db.Execute(End);
            }catch{
                try {db.Execute(Abort);}catch(IOException){}
                throw;
            }
            if(checkpoint!=null)checkpoint("recovery-after-commit");
        }
    }

    static IEnumerable<Row> ReadRows(Database db){
        using(var statement=db.Prepare(Rows)){
            while(statement.Next()){
                yield return new Row(statement.Integer(0),statement.Text(1),statement.Integer(2),statement.Text(3));
            }
        }
    }

    internal static D Load(string path){
        using(var db=new Database(path,false)){
            CheckSchema(db);
            db.Execute("BEGIN");
            D header=null;
            var collections=Collections.Select(name=>new L()).ToArray();
            int size=0;
            foreach(var row in ReadRows(db)){
                checked{size+=Utf8.GetByteCount(row.Payload);}
                if(size>128*1024*1024)throw new InvalidDataException(Locale.T("La recuperación supera el límite de tamaño."));
                var record=Model.DecodeObject(row.Payload);
                if(row.Collection==0){
                    if(header!=null||row.Id!=""||row.Ordinal!=0)throw new InvalidDataException(Locale.T("Cabecera de recuperación incorrecta."));
                    header=record;
                }else{
                    if(row.Collection<1||row.Collection>collections.Length)throw new InvalidDataException(Locale.T("Colección de recuperación desconocida."));
                    var list=collections[row.Collection-1];
                    if(row.Ordinal!=list.Count||row.Id!=Model.S(record,"id"))
                        throw new InvalidDataException(Locale.T("Orden o identificador incorrecto en la recuperación."));
                    list.Add(record);
                }
            }
            if(header==null)throw new InvalidDataException(Locale.T("Falta la cabecera de la recuperación."));
            for(int i=0;i<Collections.Length;i++)header[Collections[i]]=collections[i];
            Model.Validate(header);
            db.Execute(End);
            return header;
        }
    }

    sealed class Database : IDisposable {
        IntPtr handle;
        internal Database(string path,bool create){
            // RW allows SQLite to roll back a hot journal after interruption.
            // No CREATE flag is used for an existing recovery.
            int status=Native.sqlite3_open_v2(CString(path),out handle,create?6:2,IntPtr.Zero);
            if(status==0)status=Native.sqlite3_busy_timeout(handle,1500);
            if(status!=0){var error=Error(status);Dispose();throw error;}
        }
        internal Statement Prepare(string sql){return new Statement(this,handle,sql);}
        internal void Execute(string sql){using(var stmt=Prepare(sql)){while(stmt.Next()){} }}
        internal int Number(string sql){using(var stmt=Prepare(sql)){if(!stmt.Next())throw new InvalidDataException(Locale.T("Falta un valor SQLite."));return stmt.Integer(0);}}
        internal void Check(int status){if(status!=0)throw Error(status);}
        internal IOException Error(int code){
            string message=handle==IntPtr.Zero?"":Marshal.PtrToStringAnsi(Native.sqlite3_errmsg(handle));
            return new IOException(Locale.F("Recuperación SQLite ({0}): {1}", code, message));
        }
        public void Dispose(){if(handle!=IntPtr.Zero){Native.sqlite3_close(handle);handle=IntPtr.Zero;}}
    }

    static byte[] CString(string text){return Utf8.GetBytes(text+"\0");}
    sealed class Statement : IDisposable {
        readonly Database db;
        IntPtr handle;
        internal Statement(Database owner,IntPtr connection,string sql){
            db=owner;db.Check(Native.sqlite3_prepare_v2(connection,CString(sql),-1,out handle,IntPtr.Zero));
        }
        internal bool Next(){
            int status=Native.sqlite3_step(handle);
            if(status==100)return true;
            if(status==101)return false;
            throw db.Error(status);
        }
        internal void Run(){if(Next())throw new InvalidDataException(Locale.T("Resultado inesperado de SQLite."));}
        internal void Reset(){db.Check(Native.sqlite3_reset(handle));}
        internal void Integer(int index,int value){db.Check(Native.sqlite3_bind_int(handle,index,value));}
        internal int Integer(int index){return Native.sqlite3_column_int(handle,index);}
        internal void Text(int index,string value){
            byte[] bytes=CString(value);
            db.Check(Native.sqlite3_bind_text(handle,index,bytes,bytes.Length-1,new IntPtr(-1)));
        }
        internal string Text(int index){
            IntPtr pointer=Native.sqlite3_column_text(handle,index);
            int length=Native.sqlite3_column_bytes(handle,index);
            if(pointer==IntPtr.Zero)throw new InvalidDataException(Locale.T("Valor vacío en la recuperación."));
            byte[] bytes=new byte[length];if(length>0)Marshal.Copy(pointer,bytes,0,length);
            return Utf8.GetString(bytes);
        }
        public void Dispose(){if(handle!=IntPtr.Zero){Native.sqlite3_finalize(handle);handle=IntPtr.Zero;}}
    }

    static class Native {
        const string Library = "winsqlite3.dll";
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] internal static extern int sqlite3_libversion_number();
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] internal static extern int sqlite3_open_v2(byte[] path,out IntPtr db,int flags,IntPtr vfs);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] internal static extern int sqlite3_close(IntPtr db);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] internal static extern int sqlite3_busy_timeout(IntPtr db,int milliseconds);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] internal static extern IntPtr sqlite3_errmsg(IntPtr db);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] internal static extern int sqlite3_prepare_v2(IntPtr db,byte[] sql,int length,out IntPtr statement,IntPtr tail);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] internal static extern int sqlite3_step(IntPtr statement);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] internal static extern int sqlite3_reset(IntPtr statement);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] internal static extern int sqlite3_finalize(IntPtr statement);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] internal static extern int sqlite3_bind_int(IntPtr statement,int index,int value);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] internal static extern int sqlite3_bind_text(IntPtr statement,int index,byte[] value,int length,IntPtr destroy);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] internal static extern int sqlite3_column_int(IntPtr statement,int index);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] internal static extern IntPtr sqlite3_column_text(IntPtr statement,int index);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)] internal static extern int sqlite3_column_bytes(IntPtr statement,int index);
    }
}
}
