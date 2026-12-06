using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using D = System.Collections.Generic.Dictionary<string,object>;

namespace WorldDesktop {
internal sealed class ProjectVersionException : IOException {
    internal ProjectVersionException(string version)
        : base("La novela usa el formato "+version+". Ábrela con una edición compatible de WORL-D.") {}
}

internal sealed class ProjectConflictException : IOException {
    internal ProjectConflictException()
        : base("El archivo cambió fuera del editor. Usa Guardar como con un nombre distinto.") {}
}

internal static class ProjectStorage {
    internal const string RecoverySuffix = ".recovery";
    internal const string RecoveryJournalSuffix = RecoverySuffix + "-journal";
    internal const string BackupSuffix = ".bak";
    internal const string OlderBackupSuffix = ".bak.2";
    internal const string LeaseSuffix = ".lock";
    internal const string RecoveryBaseKey = "recoveryBaseHash";
    internal static readonly string[] Sidecars = {RecoverySuffix, RecoveryJournalSuffix, BackupSuffix, OlderBackupSuffix, LeaseSuffix,
        "-journal","-wal","-shm"};

    const int MaxProjectBytes = 128 * 1024 * 1024;
    static readonly UTF8Encoding Encoding = new UTF8Encoding(false, true);

    internal static FileStream AcquireLease(string path){
        try {
            return new FileStream(path + LeaseSuffix, FileMode.OpenOrCreate, FileAccess.ReadWrite,
                FileShare.None, 8, FileOptions.DeleteOnClose);
        } catch(IOException ex) {
            throw new IOException(Locale.T("El proyecto está abierto en otra instancia o su carpeta no permite escribir."),ex);
        }
    }

    internal static string HashIfPresent(string path){
        try { return Model.Hash(path); }
        catch(FileNotFoundException) { return null; }
    }

    static void CheckJsonSize(string json){
        if(Encoding.GetByteCount(json) > MaxProjectBytes)
            throw new InvalidDataException(Locale.T("El proyecto supera 128 MiB. El archivo guardado se conserva."));
    }

    internal static void CheckSize(D project){CheckJsonSize(Model.Encode(project));}

    static byte[] Serialize(D project){
        string json = Model.Encode(project);
        CheckJsonSize(json);
        return Encoding.GetBytes(json);
    }

    static string Digest(byte[] bytes){
        using(var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes));
    }

    // expected is null only when the target must not exist. The caller holds its project lease.
    internal static string Commit(D project,string path,string expected,bool rotate,Action<string> checkpoint=null,Action backupDelayed=null){
        return CommitPrepared(PrepareCommit(project),path,expected,rotate,checkpoint,backupDelayed);
    }

    internal static byte[] PrepareCommit(D project){
        Model.Validate(project);
        return Serialize(project);
    }

    internal static string CommitPrepared(byte[] bytes,string path,string expected,bool rotate,Action<string> checkpoint=null,Action backupDelayed=null){
        string digest = Digest(bytes);
        string stagedBackup = null;
        try {
            if(rotate && expected!=null)stagedBackup=StageBackup(path);
            bool rotated=Model.Atomic(path, temp => File.WriteAllBytes(temp, bytes), rotate && expected != null,
                () => {
                    RequireVersion(path, expected);
                    if(checkpoint!=null)checkpoint("save-before-publish");
                }, expected != null);
            if(checkpoint!=null)checkpoint("save-after-publish");
            if(rotated&&stagedBackup!=null)PromoteBackup(stagedBackup,path + OlderBackupSuffix);
            if(!rotated&&backupDelayed!=null)backupDelayed();
            if(checkpoint!=null)checkpoint("save-after-rotation");
            return digest;
        }finally{
            if(stagedBackup!=null)TryDelete(stagedBackup);
        }
    }

    // The .world extension stays the same. A new copy opts in to SQLite, and
    // subsequent saves keep its format and update only the changed records.
    internal static string CommitIncremental(byte[] bytes,string path,string expected,bool rotate,Action<string> checkpoint=null,Action backupDelayed=null){
        if(!RecoveryJournal.Available())
            throw new IOException(Locale.T("Este Windows necesita su componente SQLite para guardar una novela incremental."));
        var write=RecoveryJournal.Prepare(Model.Read(Encoding.GetString(bytes)),path,checkpoint);
        string previous=null,older=null;
        try{
            RequireVersion(path,expected);
            if(rotate&&expected!=null){
                older=StageBackup(path);
                previous=StageCopy(path,expected);
            }
            RequireVersion(path,expected);
            write();
            if(previous!=null&&!PromoteBackup(previous,path+BackupSuffix)){
                System.Diagnostics.Trace.TraceWarning("Guardado confirmado. Copia anterior conservada en «{0}».",previous);
                previous=null;
                if(backupDelayed!=null)backupDelayed();
            }else if(older!=null){
                PromoteBackup(older,path+OlderBackupSuffix);
            }
            return Model.Hash(path);
        }finally{
            if(previous!=null)TryDelete(previous);
            if(older!=null)TryDelete(older);
        }
    }

    static void RequireVersion(string path,string expected){
        if(!String.Equals(HashIfPresent(path), expected, StringComparison.Ordinal))
            throw new ProjectConflictException();
    }

    static string StageBackup(string path){
        string backup=path+BackupSuffix;
        D ignored;string digest,reason;
        if(!TryLoad(backup,out ignored,out digest,out reason))return null;
        return StageCopy(backup,digest);
    }

    static string StageCopy(string source,string digest){
        string stage=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(source)),".wd-rescue-"+Model.Id()+".tmp");
        Model.Atomic(stage,temp=>{
            File.Copy(source,temp);
            if(Model.Hash(temp)!=digest)throw new IOException(Locale.T("El respaldo cambió mientras se copiaba."));
        },false);
        return stage;
    }

    static bool PromoteBackup(string stage,string older){
        // The primary commit is already durable. A failed secondary rotation must
        // leave its existing generation intact and must not report that commit as failed.
        try{
            if(File.Exists(older))Model.ReplacePreservingOriginal(stage,older);
            else File.Move(stage,older);
            return true;
        }catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
    }

    static void TryDelete(string path){
        try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
    }

    internal static bool TryLoad(string path,out D project,out string digest,out string message,bool rejectFuture=false){
        project=null;digest=null;message="";
        try { project=Load(path,out digest);return true; }
        catch(Exception ex) {
            if(rejectFuture&&ex is ProjectVersionException)throw;
            if(!(ex is IOException || ex is ArgumentException || ex is InvalidOperationException ||
                 ex is InvalidCastException || ex is UnauthorizedAccessException || ex is FormatException ||
                 ex is InvalidDataException || ex is NullReferenceException || ex is DllNotFoundException || ex is EntryPointNotFoundException))throw;
            message=ex.Message;return false;
        }
    }

    internal static D Load(string path,out string digest){
        if(RecoveryJournal.IsJournal(path)){
            var journal=RecoveryJournal.Load(path);
            digest=Model.Hash(path);
            return journal;
        }
        using(var file = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
            if(file.Length > MaxProjectBytes)throw new InvalidDataException(Locale.T("El proyecto supera 128 MiB."));
            using(var sha = SHA256.Create())digest=BitConverter.ToString(sha.ComputeHash(file));
            file.Position=0;
            using(var reader = new StreamReader(file,Encoding,true))return Model.Read(reader.ReadToEnd());
        }
    }

    internal static Task CaptureRecovery(D project,string path,string baseDigest,Action<string> checkpoint=null){
        var snapshot=new D(project);snapshot[RecoveryBaseKey]=baseDigest;
        string destination=path+RecoverySuffix;
        if(RecoveryJournal.Available())return Task.Run(RecoveryJournal.Prepare(snapshot,destination,checkpoint));
        byte[] bytes=Serialize(snapshot);
        return Task.Run(() => {
            if(RecoveryJournal.IsJournal(destination))
                throw new IOException(Locale.T("Este Windows necesita SQLite para actualizar la recuperación existente."));
            Model.Atomic(destination,temp=>File.WriteAllBytes(temp,bytes),false);
        });
    }

    internal static bool HasDifferentContent(D candidate,D saved){
        var snapshot=new D(candidate);snapshot.Remove(RecoveryBaseKey);
        return !SameValue(snapshot,saved);
    }

    static bool SameValue(object left,object right){
        var a=left as D;var b=right as D;
        if(a!=null&&b!=null){
            if(a.Count!=b.Count)return false;
            foreach(var pair in a){
                object value;
                if(!b.TryGetValue(pair.Key,out value)||!SameValue(pair.Value,value))return false;
            }
            return true;
        }
        var x=left as System.Collections.Generic.List<object>;var y=right as System.Collections.Generic.List<object>;
        if(x!=null&&y!=null){
            if(x.Count!=y.Count)return false;
            for(int i=0;i<x.Count;i++)if(!SameValue(x[i],y[i]))return false;
            return true;
        }
        return Object.Equals(left,right);
    }

    internal static void ClearRecovery(string path){
        if(path==null)return;
        try {
            File.Delete(path+RecoverySuffix);
            File.Delete(path+RecoveryJournalSuffix);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
}
}
