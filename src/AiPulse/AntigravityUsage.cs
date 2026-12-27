using Microsoft.Data.Sqlite;

namespace AiPulse;

/// <summary>
/// Counts Antigravity's tokens from the conversations it saves on this computer. Only counts, model names and times are
/// taken. The records also hold prompts and answers, which are skipped unread. Google does not document this format, so
/// a record that no longer fits is counted as an error instead of being guessed.
/// </summary>
internal sealed class AntigravityUsage(Storage db)
{
    internal const string Source="Antigravity";
    readonly Dictionary<string,DateTime> seen=[];
    int turn;
    /// <summary>Saved conversations, those still to be read, and those that had something new since the count was last started by hand.</summary>
    internal int Files{get;private set;}
    internal int Waiting{get;private set;}
    internal int News{get;set;}
    internal sealed record Turn(string Id,string Model,int Step,long Input,long Output,long Cached,long Reasoning);

    /// <summary>The folders beside the other tools' folders, so a service that reads for another user finds them too.</summary>
    internal static string[] Roots(IEnumerable<string> usageRoots,string home)
    {
        var homes=usageRoots.Select(r=>Path.TrimEndingDirectorySeparator(r)).Where(r=>Path.GetFileName(r) is "sessions" or "projects"&&Path.GetFileName(Path.GetDirectoryName(r)??"") is ".codex" or ".claude").Select(r=>Path.GetDirectoryName(Path.GetDirectoryName(r))).OfType<string>().ToList();
        if(homes.Count==0)homes.Add(home);
        return homes.Distinct().SelectMany(h=>new[]{"antigravity-cli","antigravity","antigravity-ide"}.SelectMany(a=>new[]{"conversations","implicit"}.Select(c=>Path.Combine(h,".gemini",a,c)))).ToArray();
    }
    internal void Poll(string[] roots,CancellationToken ct,Func<Func<int>,int>? asUser=null)
    {
        Func<Func<int>,int> read=asUser??(work=>work());List<(string File,DateTime At)> files=[];int broken=0;
        read(()=>
        {
            var cutoff=DateTime.UtcNow.AddDays(-db.RetentionDays);
            foreach(var root in roots.Where(Directory.Exists))
                try
                {
                    foreach(var f in Directory.EnumerateFiles(root,"*.db"))
                    {
                        // New answers wait in the file beside it until the tool tidies up.
                        var at=File.GetLastWriteTimeUtc(f);if(File.Exists(f+"-wal")&&File.GetLastWriteTimeUtc(f+"-wal") is var wal&&wal>at)at=wal;
                        if(at>cutoff)files.Add((f,at));
                    }
                }
                catch(Exception e)when(e is IOException or UnauthorizedAccessException){broken++;}
            return 0;
        });
        Files=files.Count;Waiting=0;if(files.Count==0&&broken==0)return; // not used on this computer
        var waiting=files.Where(f=>!seen.TryGetValue(f.File,out var at)||at!=f.At).OrderByDescending(f=>f.At).ToList();
        // The newest first, and one from the back, so a long history fills in while new answers stay quick.
        foreach(var (file,at) in waiting.Take(8).Concat(waiting.Skip(8+turn++%Math.Max(1,waiting.Count)).Take(1)))
        {
            ct.ThrowIfCancellationRequested();
            try{List<Usage> found=[];long next=0;read(()=>{(found,next)=ReadNew(file,db.Checkpoint(file).Offset,at);return 0;});foreach(var u in found)db.PutUsage(u);if(found.Count>0)News++;
                db.Checkpoint(file,next,"{}");if(found.Count>0)db.Session(found[^1].Session,Source,found[^1].Model,"Recent activity",found[^1].Time);seen[file]=at;}
            catch(SqliteException e)when(e.SqliteErrorCode is 5 or 6){} // busy, the next round reads it
            catch(Exception e)when(e is SqliteException or InvalidDataException or IOException or UnauthorizedAccessException){broken++;seen[file]=at;Paths.Log("antigravity",e);}
        }
        Waiting=files.Count(f=>!seen.TryGetValue(f.File,out var at)||at!=f.At);
        var c=db.TokenCoverage(J.Now).FirstOrDefault(c=>c.Source==Source);
        db.SourceState(Source,broken>0?"Read errors":c==null?"No observations":J.Now-c.LastSeen>3600?"No recent records":"Receiving",
            broken>0?$"{broken} saved conversations could not be read. Antigravity may have changed its format.":$"Counts from {files.Count} saved conversations. Prompts and answers are not read.",c?.LastSeen??0);
    }
    static (List<Usage>,long) ReadNew(string file,long from,DateTime modified)
    {
        using var source=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=file,Mode=SqliteOpenMode.ReadOnly,Pooling=false,DefaultTimeout=2}.ToString());source.Open();
        List<Usage> found=[];long next=from;string session="antigravity:"+J.Hash(Path.GetFileNameWithoutExtension(file))[..16];
        using var rows=source.CreateCommand();rows.CommandText="SELECT idx,data FROM gen_metadata WHERE idx>=$from ORDER BY idx";rows.Parameters.AddWithValue("$from",from);
        using var r=rows.ExecuteReader();
        while(r.Read())
        {
            next=r.GetInt64(0)+1;if(r.IsDBNull(1)||Parse((byte[])r[1]) is not {} t)continue; // a turn that failed has no counts
            long time=new DateTimeOffset(modified).ToUnixTimeSeconds();
            using(var step=source.CreateCommand()){step.CommandText="SELECT metadata FROM steps WHERE idx=$i";step.Parameters.AddWithValue("$i",t.Step);if(t.Step>=0&&step.ExecuteScalar() is byte[] m&&Started(m) is {} at)time=at;}
            found.Add(new("antigravity:"+(t.Id!=""?J.Hash(t.Id):session+":"+(next-1)),Source,t.Model,session,time,t.Input,t.Output,t.Cached,0,t.Reasoning,null,null,"Reported"));
        }
        return (found,next);
    }
    /// <summary>One answer of a model, or nothing when it holds no counts.</summary>
    internal static Turn? Parse(ReadOnlySpan<byte> data)
    {
        var turn=Fields(data);if(turn.Bytes(1) is not {} call)return null;
        var m=Fields(call);if(m.Bytes(4) is not {} counts)return null;
        var u=Fields(counts);long fresh=u.Number(2),cached=u.Number(5),thinking=u.Number(9),answer=u.Number(10),output=Math.Max(u.Number(3),thinking+answer);
        if(fresh+cached+output==0)return null;
        if(fresh<0||cached<0||output<0||fresh+cached+output>50_000_000)throw new InvalidDataException("Unexpected token count");
        string model=m.Text(19) is {Length:>0} id?id:m.Text(21);int step=-1;
        if(turn.Bytes(2) is {Length:>0} steps){int at=0;step=(int)Varint(steps,ref at);}else if(turn.Numbers.TryGetValue(2,out long only))step=(int)only;
        return new(u.Text(11),model==""?"Antigravity":model,step,fresh+cached,output,cached,thinking);
    }
    static long? Started(byte[] step){if(Fields(step).Bytes(1) is not {} stamp)return null;long at=Fields(stamp).Number(1);return at is >1_500_000_000 and <4_000_000_000?at:null;}

    sealed class Message
    {
        internal readonly Dictionary<int,long> Numbers=[];internal readonly Dictionary<int,byte[]> Parts=[];
        internal long Number(int field)=>Numbers.GetValueOrDefault(field);
        internal byte[]? Bytes(int field)=>Parts.GetValueOrDefault(field);
        internal string Text(int field)=>Parts.TryGetValue(field,out var b)&&b.Length<=200?System.Text.Encoding.UTF8.GetString(b):"";
    }
    static Message Fields(ReadOnlySpan<byte> b)
    {
        var m=new Message();int i=0;
        while(i<b.Length)
        {
            ulong tag=Varint(b,ref i);int field=(int)(tag>>3);
            switch(tag&7)
            {
                case 0:m.Numbers[field]=(long)Varint(b,ref i);break;
                case 1:i+=8;break;
                case 5:i+=4;break;
                case 2:ulong length=Varint(b,ref i);if(length>(ulong)(b.Length-i))throw new InvalidDataException("Cut off record");m.Parts[field]=b.Slice(i,(int)length).ToArray();i+=(int)length;break;
                default:throw new InvalidDataException("Unknown record");
            }
        }
        return i==b.Length?m:throw new InvalidDataException("Cut off record");
    }
    static ulong Varint(ReadOnlySpan<byte> b,ref int i)
    {
        ulong value=0;for(int shift=0;shift<70;shift+=7){if(i>=b.Length)break;byte x=b[i++];value|=(ulong)(x&127)<<shift;if(x<128)return value;}
        throw new InvalidDataException("Cut off number");
    }
}
