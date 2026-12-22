using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace AiPulse;

public static class FleetTests
{
    // A Host Agent's upload loop without its collectors: send, settle, answer a resend request, repeat until nothing is left.
    static int Deliver(FleetHub hub,RegisteredHost host,Storage source,bool understandsResend=true)
    {
        int batches=0;
        while(true)
        {
            var events=source.Events();
            if(events.Count==0){if(understandsResend&&source.QueueResend())continue;return batches;}
            var ack=hub.Ingest(host,new(host.InstallationId,events,true,understandsResend?source.AcceptedResend():null));
            source.SettleUpload(ack);batches++;
            if(understandsResend&&ack.Resend is {} resend)source.AcceptResend(resend);
        }
    }
    static async Task RestoreChecks(FleetHub hub,string hubRoot,HttpClient admin,HttpClient guest,string root,long now,Action<bool,string> Check)
    {
        var enrolled=hub.Enroll(new(hub.Pair().Code,Guid.NewGuid().ToString("N"),"Restore / host","Private LAN"));var host=hub.AuthenticateHost(enrolled.Token)!;string id=host.Id;
        using var source=new Storage(Path.Combine(root,"restore-source.db"),replication:true);
        long before=now-4*3600,after=now-1800;before=before/60*60;after=after/60*60;
        Usage Tokens(string name,long time,long input)=>new(name,"Ollama","m","s",time,input,1,0,0,0,null,null,"Completed");
        source.Sample(before,[new("cpu.load","CPU","d","%",10,"fixture")]);source.PutUsage(Tokens("before-backup",before,100));
        source.PutUsage(new("claude:session-line","Claude Code","claude","s",before,40,1,0,0,0,null,null,"Completed"));
        source.Sample(before+10,[new("cpu.load","CPU","d","%",20,"fixture")]);Deliver(hub,host,source);

        var policy=(await HubBackups.Save(admin,new(2,1,1024))).Policy;
        Check(policy==new BackupPolicy(2,1,1024)&&FleetFiles.Read<HubConfig>(Path.Combine(hubRoot,"hub.json")).BackupPolicy==policy,"Hub backup settings can be changed without editing its protected file");
        string refused="";try{await HubBackups.Save(admin,new(0,1,1024));}catch(InvalidDataException e){refused=e.Message;}
        Check(refused.StartsWith("Choose 1 to 14")&&(await HubBackups.View(admin)).Policy==policy,"Invalid backup settings are explained and change nothing");
        var view=await HubBackups.Run(admin);var listed=view.Hosts.Single(h=>h.Id==id);
        Check(listed.Files.Count==1&&listed.LastBackup>=now-120&&listed.WaitingSince==null&&!view.Running,"Back up now runs in the Hub and is listed when it is done");
        using(var a=await guest.GetAsync("/fleet/v1/backups"))using(var b=await guest.GetAsync($"/fleet/v1/backups/{id}/{listed.Files[0].Name}"))using(var c=await admin.GetAsync($"/fleet/v1/backups/{id}/..%2F..%2F..%2Fhub.json"))
        using(var agent=FleetFiles.Client(new(){Url=admin.BaseAddress!.ToString(),CertificateSha256=FleetFiles.Read<FleetConnection>(Path.Combine(hubRoot,"dashboard-connection.json")).CertificateSha256,Token=enrolled.Token}))
        using(var d=await agent.GetAsync($"/fleet/v1/backups/{id}/{listed.Files[0].Name}"))
            Check(a.StatusCode==HttpStatusCode.Unauthorized&&b.StatusCode==HttpStatusCode.Unauthorized&&d.StatusCode==HttpStatusCode.Unauthorized&&c.StatusCode==HttpStatusCode.NotFound,"Only a dashboard can download backups, and only files on the Hub's list");
        string second=Path.Combine(root,"second-copy");bool missing=false;try{await HubBackups.Copy(admin,second);}catch(DirectoryNotFoundException){missing=true;}
        Check(missing&&!Directory.Exists(second),"A second copy never creates its folder, so an unplugged drive is reported");
        Directory.CreateDirectory(second);int first=await HubBackups.Copy(admin,second),again=await HubBackups.Copy(admin,second);
        string copied=Path.Combine(HubBackups.HostFolder(second,listed),listed.Files[0].Name);Storage.VerifyBackup(copied);
        Check(first==view.Hosts.Sum(h=>h.Files.Count)&&again==0&&Path.GetFileName(Path.GetDirectoryName(copied)!)=="Restore---host-"+id[..8],"A second copy is verified, keeps host names safe as folders and copies each backup once");

        // Everything from here is delivered, so the agent's queue no longer has it.
        source.Sample(before+20,[new("cpu.load","CPU","d","%",60,"fixture")]);source.PutUsage(Tokens("after-backup",after,7));
        source.PutClaudeUsage(new("","Claude Code","claude","s",before,40,1,0,0,0,null,null,"Completed"),"request-1","claude:session-line");
        source.PutLog(new(after*1000,"ERROR","api","after backup"));source.Sample(after,[new("cpu.load","CPU","d","%",30,"fixture")]);
        var many=Enumerable.Range(0,1500).Select(i=>Tokens("many-"+i,after,1));foreach(var u in many)source.PutUsage(u);
        Deliver(hub,host,source);string installation=host.InstallationId;
        string running="";try{using var held=new FileStream(Path.Combine(hubRoot,"service.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);HubRestore.Restore(hubRoot,id);}catch(InvalidOperationException e){running=e.Message;}
        Check(running.StartsWith("The Hub is running"),"A restore is refused while the Hub service is running");

        // The same Hub in a second folder stands in for a stopped service.
        string stopped=Path.Combine(root,"stopped-hub");Directory.CreateDirectory(Path.Combine(stopped,"hosts",id,"backups"));
        foreach(var name in new[]{"hub.json","hosts.json"})File.Copy(Path.Combine(hubRoot,name),Path.Combine(stopped,name));
        long journal;using(var live=new Storage(Path.Combine(hubRoot,"hosts",id,"pulse.db"))){journal=live.JournalRange().Latest;File.Copy(live.Backup(Path.Combine(root,"live-copy")),Path.Combine(root,"live.db.gz"));}
        File.Copy(Directory.GetFiles(Path.Combine(root,"live-copy"),"*.sha256").Single(),Path.Combine(root,"live.db.gz.sha256"));
        Storage.MaterializeBackup(Path.Combine(root,"live.db.gz"),Path.Combine(stopped,"hosts",id,"pulse.db"));
        string wrong="";var other=hub.Hosts().First(h=>h.Id!=id&&h.Status!="Revoked"&&h.Name!="same-name");
        Directory.CreateDirectory(Path.Combine(stopped,"hosts",other.Id));
        try{HubRestore.Restore(stopped,other.Id,copied);}catch(InvalidDataException e){wrong=e.Message;}
        Check(wrong.StartsWith("This backup belongs to another computer")&&!File.Exists(Path.Combine(stopped,"hosts",other.Id,"pulse.db")),"One computer's backup cannot replace another's history");
        var restored=HubRestore.Restore(stopped,"restore / HOST",copied);
        Check(restored.HostId==id&&File.Exists(restored.Previous)&&restored.Since<=before,"A backup from the second copy is restored by computer name, and the replaced history is kept");
        using(var again2=new FleetHub(stopped))
        {
            var back=again2.AuthenticateHost(enrolled.Token)!;Storage Central()=>new(Path.Combine(stopped,"hosts",id,"pulse.db"));
            using(var store=Central())Check(store.Totals(0).Requests==2&&store.JournalRange().First>journal+1,"The restored history is the older one, and dashboards are told to load it again");
            source.Sample(after+60,[new("cpu.load","CPU","d","%",50,"fixture")]);
            Deliver(again2,back,source,understandsResend:false);
            Check(again2.Backups().Hosts.Single(h=>h.Id==id).WaitingSince==restored.Since,"With an older Host Agent, the Hub keeps saying that history is missing");
            source.Sample(after+61,[new("cpu.load","CPU","d","%",70,"fixture")]);
            int batches=Deliver(again2,back,source);
            using(var store=Central())
            {
                var total=store.Totals(0);var minute=store.History("cpu.load",before,before+59).Single();
                Check(batches>1&&total.Requests==1503&&total.Input==100+40+7+1500,"The Host Agent sends everything since the backup again, without counting a request twice");
                Check(minute.Average==30&&minute.Maximum==60&&store.History("cpu.load",after+60,after+119).Single().Average==60,"Minutes around the backup and after the restore have their exact averages");
                Check(store.SearchLogs(new(0,now),default).Single().Message=="after backup"&&again2.Backups().Hosts.Single(h=>h.Id==id).WaitingSince==null,"Logs come back too, and the request is closed");
            }
            Check(Deliver(again2,back,source)==0,"A finished resend is not repeated");
        }
        await HubBackups.Save(admin,new());
    }
    public static async Task<int> Run()
    {
        var lines=new List<string>();string root=Path.Combine(Paths.Root,"fleet-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        void Check(bool value,string name){if(!value)throw new InvalidOperationException(name);lines.Add("PASS: "+name);}
        try
        {
            string relayFile=Path.Combine(root,"local-relay.json");
            var relay=new UsageRelayConfig{ListenPort=21434,BackendPort=21436,LaunchBackend=true,OllamaExecutable="user-owned"};
            FleetFiles.Write(relayFile,relay);
            var reader=FleetInstaller.ReadAgentRelay(relayFile);
            Check(reader.ReadKey==relay.ReadKey&&reader.ListenPort==relay.ListenPort&&reader.BackendPort==relay.BackendPort&&
                !reader.LaunchBackend&&reader.OllamaExecutable=="","Host Agent receives the local relay connection without launching another Ollama backend");
            File.WriteAllText(relayFile,"{}");
            bool invalidRelay=false;
            try{FleetInstaller.ReadAgentRelay(relayFile);}catch(InvalidDataException){invalidRelay=true;}
            Check(invalidRelay,"Missing relay credentials fail before changes to the installed service");
            string hubRoot=Path.Combine(root,"hub");var connection=FleetFiles.InitializeHub(hubRoot);
            using var socket=new System.Net.Sockets.TcpListener(IPAddress.Loopback,0);socket.Start();int port=((IPEndPoint)socket.LocalEndpoint).Port;socket.Stop();
            var cfg=FleetFiles.Read<HubConfig>(Path.Combine(hubRoot,"hub.json"));cfg.Port=port;cfg.ListenAddress="127.0.0.1";FleetFiles.Write(Path.Combine(hubRoot,"hub.json"),cfg);connection.Url="https://localhost:"+port;
            using var hub=new FleetHub(hubRoot);using var stop=new CancellationTokenSource();var running=hub.Run(stop.Token);
            try
            {
                using var admin=FleetFiles.Client(connection);bool ready=false;
                for(int i=0;i<50;i++){try{using var r=await admin.GetAsync("/fleet/v1/hosts");if(r.IsSuccessStatusCode){ready=true;break;}}catch(HttpRequestException){}await Task.Delay(100);}
                Check(ready,"Pinned HTTPS hub starts independently of the desktop");
                var anonymous=new FleetConnection{Url=connection.Url,CertificateSha256=connection.CertificateSha256};using var guest=FleetFiles.Client(anonymous);
                using(var denied=await guest.GetAsync("/fleet/v1/hosts"))Check(denied.StatusCode==HttpStatusCode.Unauthorized,"Unauthenticated clients cannot query hosts or history");
                var bad=new FleetConnection{Url=connection.Url,CertificateSha256=new string('0',64)};using var wrongPin=FleetFiles.Client(bad);bool pinRejected=false;try{await wrongPin.GetAsync("/fleet/v1/hosts");}catch(HttpRequestException){pinRejected=true;}Check(pinRejected,"A mismatched hub certificate is rejected");
                var a=hub.Enroll(new(hub.Pair().Code,Guid.NewGuid().ToString("N"),"same-name","Private LAN"));
                string installB=Guid.NewGuid().ToString("N");var ticket=hub.Pair();var b=hub.Enroll(new(ticket.Code,installB,"same-name","VPN"));
                var retryEnrollment=hub.Enroll(new(ticket.Code,installB,"same-name","VPN"));Check(retryEnrollment==b,"A lost enrollment response can be retried by the same installation without creating a second host");
                bool codeRejected=false;try{hub.Enroll(new(ticket.Code,Guid.NewGuid().ToString("N"),"intruder","Private LAN"));}catch(UnauthorizedAccessException){codeRejected=true;}Check(codeRejected,"Pairing codes are single-use and bind a unique installation");
                using var sourceA=new Storage(Path.Combine(root,"source-a.db"),replication:true);using var sourceB=new Storage(Path.Combine(root,"source-b.db"),replication:true);
                long now=J.Now/60*60+10;sourceA.Sample(now,[new("cpu.load","CPU","same-device","%",25,"fixture")]);sourceB.Sample(now,[new("cpu.load","CPU","same-device","%",75,"fixture")]);
                sourceA.PutUsage(new("same-request","Ollama","same-model","same-session",now,10,3,0,0,0,null,null,"Completed"));sourceB.PutUsage(new("same-request","Ollama","same-model","same-session",now,50,7,0,0,0,null,null,"Completed"));
                sourceA.Session("same-session","Ollama","same-model","Working",now);sourceB.Session("same-session","Ollama","same-model","Working",now);
                var ah=hub.AuthenticateHost(a.Token)!;var bh=hub.AuthenticateHost(b.Token)!;
                // Simulate a lost ACK: resend exactly the same committed upload.
                var batchA=new IngestBatch(ah.InstallationId,sourceA.Events());var ack=hub.Ingest(ah,batchA);hub.Ingest(ah,batchA);hub.Ingest(bh,new(installB,sourceB.Events()));
                using var mirrorA=new Storage(Path.Combine(root,"mirror-a.db"));using var mirrorB=new Storage(Path.Combine(root,"mirror-b.db"));
                mirrorA.ApplyBatch("hub",hub.View(a.HostId,0)!.Events,false);mirrorB.ApplyBatch("hub",hub.View(b.HostId,0)!.Events,false);
                Check(mirrorA.Totals(now-1).Input==10&&mirrorB.Totals(now-1).Input==50&&mirrorA.History("cpu.load",now/60*60).Single().Average==25&&mirrorB.History("cpu.load",now/60*60).Single().Average==75,"Identical host/device/model/session/request names remain isolated");
                Check(mirrorA.Totals(now-1).Requests==1&&mirrorA.History("cpu.load",now/60*60).Single().Maximum==25,"Lost acknowledgements and upload replay do not double-count tokens or metrics");
                sourceA.Acknowledge(ack.Accepted);Check(sourceA.QueueInfo().Count==0,"Only committed, explicitly acknowledged events leave the durable queue");
                sourceA.Sample(now+1,[new("cpu.load","CPU","same-device","%",35,"fixture")]);sourceA.PutUsage(new("offline-request","Ollama","same-model","same-session",now+1,20,4,0,0,0,null,null,"Completed"));
                Check(hub.Hosts().Single(h=>h.Id==a.HostId).LastBackup==0&&hub.View(a.HostId,0,true)!.Host.BackupError==null,"A host without a central backup says so");
                hub.Maintain();var backedUp=hub.Hosts().Single(h=>h.Id==a.HostId);
                Check(backedUp.LastBackup>=now-60&&backedUp.BackupError==null&&backedUp.BackupCopies==1&&Storage.BackupSummary(Path.Combine(hubRoot,"hosts",a.HostId,"backups")).At>0,"The hub backs up central history and reports when");
                var queued=sourceA.Events();Check(queued.Count==2&&sourceA.QueueInfo().Bytes>0,"Disconnected collection keeps both hardware and token observations on disk");
                var restartPath=Path.Combine(root,"restart.db");using(var before=new Storage(restartPath,replication:true))before.PutUsage(new("survives","Ollama","m","s",now,7,1,0,0,0,null,null,"Completed"));
                using(var after=new Storage(restartPath,replication:true))Check(after.Events().Count==1&&after.Totals(now-1).Input==7,"Agent restart preserves unacknowledged data and identity-independent record IDs");
                hub.Ingest(ah,new(ah.InstallationId,queued));mirrorA.ApplyBatch("hub",hub.View(a.HostId,0)!.Events,false);
                Check(mirrorA.Totals(now-1).Input==30&&mirrorA.History("cpu.load",now/60*60,now+1).Single().Maximum==35,"Reconnect backfills original timestamps and exact token counts");
                // 5.0: one trace and one log search across two hosts, and an investigation answered by the hub.
                string sharedTrace=new('C',32);
                sourceA.PutTrace(new("a-span","OTLP · web","","",sharedTrace,now*1000,now*1000+900,null,null,null,null,0,0,0,"Service span",new('1',16)));
                sourceB.PutTrace(new("b-span","OTLP · api","","",sharedTrace,now*1000+100,now*1000+700,null,null,null,null,0,0,0,"Service span",new('2',16),new('1',16),true));
                sourceA.PutLog(new(now*1000,"INFO","web","request accepted"));
                sourceB.PutLog(new(now*1000+600,"ERROR","api","upstream refused",TraceId:sharedTrace,SpanId:new('2',16)));
                hub.Ingest(ah,new(ah.InstallationId,sourceA.Events(queued.Max(e=>e.Sequence))));hub.Ingest(bh,new(installB,sourceB.Events(batchA.Events.Count)));
                async Task<T> Post<T>(string path,object body){using var r=await admin.PostAsJsonAsync(path,body);r.EnsureSuccessStatusCode();return (await r.Content.ReadFromJsonAsync<T>())!;}
                var spans=(await admin.GetFromJsonAsync<List<HostSpan>>("/fleet/v1/trace/"+sharedTrace.ToLowerInvariant()))!;
                Check(spans.Select(s=>s.HostId).SequenceEqual([a.HostId,b.HostId])&&MainWindow.TraceOrder(spans).Select(o=>o.Depth).SequenceEqual([0,1]),"One trace joins the spans recorded by two hosts");
                var everywhere=await Post<List<HostLog>>("/fleet/v1/logs",new LogQuery(now-60,now+60));
                var failures=await Post<List<HostLog>>("/fleet/v1/logs",new LogQuery(now-60,now+60,"refused","ERROR"));
                var hostA=await Post<List<HostLog>>("/fleet/v1/logs",new LogQuery(now-60,now+60,Host:a.HostId));
                Check(everywhere.Count==2&&failures.Single() is {} failure&&failure.HostId==b.HostId&&failure.Entry.TraceId==sharedTrace&&hostA.Single().Entry.Source=="web","Log search covers every host and can be limited to one");
                var answered=await Post<Investigation>("/fleet/v1/investigate/"+b.HostId,new InvestigationQuery(now-300,now+60));
                Check(answered.Traces.Single().Failed&&answered.Logs.Single().Source=="api"&&answered.Metrics.Any(m=>m.Id=="cpu.load"&&m.Peak==75)&&answered.Workloads.Single().Input==50,"The hub correlates one host's metrics, usage, traces and logs without mixing in another's");
                using(var missing=await admin.PostAsJsonAsync("/fleet/v1/investigate/"+Guid.NewGuid().ToString("N"),new InvestigationQuery(now-300,now)))
                using(var invalid=await admin.PostAsJsonAsync("/fleet/v1/investigate/"+b.HostId,new InvestigationQuery(now,now-300)))
                using(var badTrace=await admin.GetAsync("/fleet/v1/trace/not-a-trace"))
                    Check(missing.StatusCode==HttpStatusCode.NotFound&&invalid.StatusCode==HttpStatusCode.BadRequest&&await badTrace.Content.ReadAsStringAsync()=="[]","Unknown hosts, reversed intervals and malformed trace IDs are refused");
                using(var agentClient=FleetFiles.Client(new(){Url=connection.Url,CertificateSha256=connection.CertificateSha256,Token=a.Token}))
                using(var guestLogs=await guest.PostAsJsonAsync("/fleet/v1/logs",new LogQuery(0,now)))
                using(var agentLogs=await agentClient.PostAsJsonAsync("/fleet/v1/logs",new LogQuery(0,now)))
                using(var agentTrace=await agentClient.GetAsync("/fleet/v1/trace/"+sharedTrace))
                    Check(new[]{guestLogs,agentLogs,agentTrace}.All(r=>r.StatusCode==HttpStatusCode.Unauthorized),"Guests and Host Agents cannot read logs or traces");
                sourceA.QueueBudgetBytes=0;bool full=false;try{sourceA.Sample(now+2,[new("not-committed","CPU","d","%",55,"fixture")]);}catch(IOException){full=true;}
                Check(full&&sourceA.History("not-committed",now-60,now+3).Count==0,"Queue exhaustion rolls back the local observation instead of silently losing replication");
                Check(FleetHub.ConnectionState(now,now,now)=="Live"&&FleetHub.ConnectionState(now,now-20,now)=="Stale"&&FleetHub.ConnectionState(now-40,now,now)=="Offline","Collector freshness and host connection status are distinct");
                var clientConnection=new FleetConnection{Url=connection.Url,CertificateSha256=connection.CertificateSha256,Token=a.Token};using var agent=FleetFiles.Client(clientConnection);
                using(var denied=await agent.GetAsync("/fleet/v1/hosts"))Check(denied.StatusCode==HttpStatusCode.Unauthorized,"An ingestion credential cannot read hosts or administer the hub");
                using(var live=await agent.PostAsJsonAsync("/fleet/v1/live",new HostSnapshot{Name="same-name",SampledAt=J.Now,Readings=[new("cpu.load","CPU","d","%",25,"fixture")],QueueCount=200}))Check(live.IsSuccessStatusCode&&hub.Hosts().Single(h=>h.Id==a.HostId).Status=="Live","Live snapshots stay current independently of a history backlog");
                using(var blocked=await guest.GetAsync("/mobile"))Check(blocked.StatusCode==HttpStatusCode.Unauthorized,"Mobile starts disabled");
                using(var issue=await admin.PostAsync("/fleet/v1/mobile/enable",null))
                {
                    issue.EnsureSuccessStatusCode();
                    using var viewer=FleetFiles.Client(anonymous);
                    viewer.DefaultRequestHeaders.Authorization=new("Bearer",await issue.Content.ReadAsStringAsync());
                    Check((await guest.GetStringAsync("/mobile")).Contains("Viewer key")&&(await guest.GetAsync("/mobile/data")).StatusCode==HttpStatusCode.Unauthorized,"Mobile shell contains no live readings without viewer credentials");
                    var mobile=await viewer.GetStringAsync("/mobile/data");
                    Check(mobile.Contains("\"cpu\":25")&&!mobile.Contains("Readings",StringComparison.OrdinalIgnoreCase)&&!mobile.Contains("fixture"),"Viewer receives live metrics without raw sensors");
                    using(var parsed=System.Text.Json.JsonDocument.Parse(mobile)){var first=parsed.RootElement.GetProperty("hosts")[0];Check(parsed.RootElement.GetProperty("incidents").GetArrayLength()==0&&first.GetProperty("cpuTrend").GetArrayLength()==60&&first.TryGetProperty("gpuTemperature",out _)&&!first.TryGetProperty("id",out _),"Viewer data has incidents and one-hour trends but no host IDs");}
                    Check((await viewer.GetAsync("/fleet/v1/hosts")).StatusCode==HttpStatusCode.Unauthorized&&(await viewer.PostAsync("/fleet/v1/mobile/enable",null)).StatusCode==HttpStatusCode.Unauthorized,"Viewer cannot administer hosts or issue keys");
                    using var revokeMobile=await admin.PostAsync("/fleet/v1/mobile/revoke",null);
                    Check((await viewer.GetAsync("/mobile/data")).StatusCode==HttpStatusCode.Unauthorized,"Revocation blocks existing keys");
                }
                var malformed=new IngestBatch(ah.InstallationId,[new(999,"execute",JsonSerializer.Serialize(new{command="must-not-run"}))]);using(var rejected=await agent.PostAsJsonAsync("/fleet/v1/ingest",malformed))Check(rejected.StatusCode==HttpStatusCode.BadRequest,"The protocol rejects arbitrary operations and unsupported telemetry");
                var registry=File.ReadAllBytes(Path.Combine(hubRoot,"hosts.json"));
                hub.Live(ah,new HostSnapshot{SampledAt=J.Now+600,AgentSentAt=J.Now+601});
                Check(hub.Hosts().Single(h=>h.Id==a.HostId).Status=="Live"&&registry.SequenceEqual(File.ReadAllBytes(Path.Combine(hubRoot,"hosts.json"))),"Skewed live heartbeats remain fresh without rewriting the registry");
                var mixed=hub.Ingest(ah,new IngestBatch(ah.InstallationId,[new(999,"sample","{}"),new(1000,"session",JsonSerializer.Serialize(new SessionPayload("after-invalid","Ollama","fixture","Working",J.Now)))],true));
                Check(mixed.Accepted.SequenceEqual(new long[]{1000})&&mixed.Rejected?.Single().Sequence==999,"Invalid records can be quarantined without blocking later observations");
                var replay=hub.Ingest(ah,new IngestBatch(ah.InstallationId,[new(999,"session",JsonSerializer.Serialize(new SessionPayload("replacement","Ollama","fixture","Working",J.Now)))],true));
                Check(replay.Accepted.Count==0&&replay.Rejected?.Single().Sequence==999,"A lost acknowledgement cannot change the outcome of a rejected event");
                hub.Revoke(a.HostId);using(var revoked=await agent.PostAsJsonAsync("/fleet/v1/live",new HostSnapshot()))Check(revoked.StatusCode==HttpStatusCode.Unauthorized,"Revocation immediately rejects that host without affecting other hosts");
                Check(hub.AuthenticateHost(b.Token)!=null,"Revoking one host preserves another host's access");
                hub.Live(bh,new HostSnapshot{Name="same-name",SampledAt=J.Now,Readings=[new("cpu.load","CPU","d","%",75,"fixture")]});
                using(var refused=await agent.GetAsync("/fleet/v1/alerting"))using(var guestRefused=await guest.PostAsJsonAsync("/fleet/v1/alerting",new AlertingChange("rule-delete","x")))
                    Check(refused.StatusCode==HttpStatusCode.Unauthorized&&guestRefused.StatusCode==HttpStatusCode.Unauthorized,"Host credentials and guests cannot read or change alert rules");
                using(var remote=new FleetDashboard(connection){SelectedHost=b.HostId})
                {
                    // No dashboard polls here: the hub service evaluates the rule on its own.
                    var rule=new AlertDefinition{Id="fleet-rule",Name="CPU busy",Host=b.HostId,Severity="Critical",Groups=[[new("cpu.load","Above",70,0)]],ClearSeconds=0,JsonLines=true};
                    var saved=await remote.ChangeAlerting(new("rule",Rule:rule),default);
                    string invalid="";try{await remote.ChangeAlerting(new("rule",Rule:rule with{Groups=[]}),default);}catch(InvalidDataException e){invalid=e.Message;}
                    Check(saved.View is {Service:true,Rules.Count:1}&&invalid.StartsWith("Add 1 to 10 conditions"),"Rules are stored in the hub and invalid ones are explained");
                    AlertingView? view=null;for(int i=0;i<100&&view?.Incidents.Any(x=>x.NotifiedAt>0)!=true;i++){hub.Live(bh,new HostSnapshot{Name="same-name",SampledAt=J.Now,Readings=[new("cpu.load","CPU","d","%",75,"fixture")]});await Task.Delay(100);view=await remote.Alerting(default);}
                    Check(view?.Incidents is [{HostId:var on,Severity:"Critical",End:0,EvidenceReady:true}]&&on==b.HostId&&Directory.GetFiles(Path.Combine(hubRoot,"exports"),"alerts-*.jsonl").Length==1,"The hub opens an incident with evidence while no dashboard evaluates it");
                    view=(await remote.ChangeAlerting(new("rule-delete",rule.Id),default)).View;Check(view.Rules.Count==0&&view.Incidents.Single().End>0,"Removing the rule ends its incident");
                }
                using(var dashboard=new FleetDashboard(connection){SelectedHost=b.HostId})
                {
                    dashboard.Start();for(int i=0;i<100&&(dashboard.SelectedMonitor?.Store.Totals(now-1).Input!=50||dashboard.SelectedMonitor?.Value("cpu.load")!=75);i++)await Task.Delay(100);
                    Check(dashboard.SelectedMonitor?.Store.Totals(now-1).Input==50&&dashboard.SelectedMonitor.Value("cpu.load")==75,"The dashboard queries and caches only the selected host's readings and token history");
                }
                bool plainRejected=false;try{FleetFiles.ValidateConnection(new(){Url="http://host:11440",CertificateSha256=connection.CertificateSha256});}catch(InvalidDataException){plainRejected=true;}Check(plainRejected,"All network profiles reject plaintext transport");
                var internet=new FleetConnection{Url=connection.Url,NetworkType="Internet",Token=connection.Token};using var publicClient=FleetFiles.Client(internet);bool untrusted=false;try{await publicClient.GetAsync("/fleet/v1/hosts");}catch(HttpRequestException){untrusted=true;}Check(untrusted,"Internet mode requires a publicly trusted certificate");
                if(OperatingSystem.IsWindows())
                {
                    bool entered=false,blocked=false;try{new MetadataAccess("S-1-5-21-1-2-3-9999").Read(()=>{entered=true;return 1;});}catch(MetadataUserUnavailableException){blocked=true;}
                    Check(blocked&&!entered,"Windows metadata reads never execute under the service identity when the configured user is unavailable or mismatched");
                }
                string legacyFile=Path.Combine(root,"legacy.db");
                using(var legacy=new Storage(legacyFile)){legacy.Sample(now,[new("legacy.cpu","CPU","d","%",42,"fixture")]);legacy.PutUsage(new("legacy-token","Ollama","legacy","s",now,123,4,0,0,0,null,null,"Completed"));}
                using(var imported=new Storage(legacyFile,replication:true))
                using(var target=new Storage(Path.Combine(root,"migrated.db")))
                {
                    imported.SeedExistingHistory();var count=imported.QueueInfo().Count;imported.SeedExistingHistory();target.ApplyBatch("migration",imported.Events(),false);
                    Check(imported.QueueInfo().Count==count&&target.Totals(now-1).Input==123&&target.History("legacy.cpu",now/60*60).Single().Average==42,"Standalone migration seeds retained minute history and exact usage once without multiplying records");
                }
                var baselineHost=hub.Enroll(new(hub.Pair().Code,Guid.NewGuid().ToString("N"),"baseline-host","Private LAN"));var baselineIdentity=hub.AuthenticateHost(baselineHost.Token)!;
                hub.Ingest(baselineIdentity,new(baselineIdentity.InstallationId,[new(1,"sample",JsonSerializer.Serialize(new SamplePayload(now,[new("baseline.cpu","CPU","d","%",40,"fixture")]))),new(2,"usage",JsonSerializer.Serialize(new Usage("base-one","Ollama","m","s",now,15,1,0,0,0,null,null,"Completed")))]));
                string transfer=Guid.NewGuid().ToString("N");
                var baselineTicket=hub.BeginBaseline(baselineHost.HostId,transfer);
                var secondTicket=hub.BeginBaseline(baselineHost.HostId);
                try
                {
                    using(var retry=await admin.PostAsJsonAsync($"/fleet/v1/baseline/{baselineHost.HostId}?transfer={transfer}",new{}))
                        Check(await retry.Content.ReadFromJsonAsync<BaselineTicket>()==baselineTicket,"Retrying a lost baseline response reuses its snapshot even when all transfer slots are filled");
                    using var emptyCache=new Storage(Path.Combine(root,"empty-chart-cache.db"));
                    using var chartDashboard=new FleetDashboard(connection);
                    var query=new FleetHistoryQuery(now/60*60,now+1,[new("CPU","baseline.cpu","#40d5ed")]);
                    var chart=await chartDashboard.ReadChartHistory(baselineHost.HostId,emptyCache,query,CancellationToken.None);
                    Check(chart.Series.Single().Points.Single().Average==40&&emptyCache.History("baseline.cpu",query.Start,query.End).Count==0,
                        "A selected chart range loads from the correct hub host even with an empty dashboard cache and all bulk transfers occupied");
                    using(var denied=await guest.PostAsJsonAsync($"/fleet/v1/history/{baselineHost.HostId}",query))
                        Check(denied.StatusCode==HttpStatusCode.Unauthorized,"Chart history requires dashboard credentials");
                    using(var invalid=await admin.PostAsJsonAsync($"/fleet/v1/history/{baselineHost.HostId}",query with{Start=query.End}))
                        Check(invalid.StatusCode==HttpStatusCode.BadRequest,"Chart history rejects invalid ranges");
                }
                finally{hub.ReleaseBaseline(baselineHost.HostId,secondTicket.Id);}
                hub.Ingest(baselineIdentity,new(baselineIdentity.InstallationId,[new(3,"usage",JsonSerializer.Serialize(new Usage("base-two","Ollama","m","s",now,5,1,0,0,0,null,null,"Completed"))),new(4,"sample",JsonSerializer.Serialize(new SamplePayload(now+1,[new("baseline.cpu","CPU","d","%",50,"fixture")])))]));
                var paged=Enumerable.Range(0,2222).Select(i=>new SyncEvent(i+5,"usage",JsonSerializer.Serialize(new Usage("paged-"+i.ToString("D4"),"Ollama","m","s",now,0,0,0,0,0,null,null,"Completed")))).ToList();
                foreach(var chunk in paged.Chunk(1000))hub.Ingest(baselineIdentity,new(baselineIdentity.InstallationId,chunk.ToList()));
                using(var baselineTarget=new Storage(Path.Combine(root,"baseline-mirror.db")))
                {
                    BaselineCursor cursor=new();bool complete=false;while(!complete){var page=hub.ReadBaseline(baselineHost.HostId,baselineTicket.Id,cursor);baselineTarget.ApplyBatch("baseline",page.Events,false);cursor=page.Next;complete=page.Complete;}
                    Check(baselineTarget.Totals(now-1).Input==15,"History snapshot stays consistent while newer observations arrive at the hub");
                    baselineTarget.ApplyBatch("live-after-snapshot",hub.View(baselineHost.HostId,baselineTicket.JournalSequence)!.Events,false);
                    Check(baselineTarget.Totals(now-1).Input==20&&baselineTarget.History("baseline.cpu",now/60*60,now+1).Single().Average==45,"Replay after a snapshot preserves exact token totals and sensor means without overlapping counts");
                }
                hub.ReleaseBaseline(baselineHost.HostId,baselineTicket.Id);
                using(var warmDashboard=new FleetDashboard(connection){SelectedHost=baselineHost.HostId})
                {
                    warmDashboard.Start();for(int i=0;i<150&&(warmDashboard.SelectedMonitor?.Store.Totals(now-1).Requests!=2224||warmDashboard.SelectedMonitor?.Store.SyncState("baseline-complete")!="yes");i++)await Task.Delay(100);
                    Check(warmDashboard.SelectedMonitor?.Store.Totals(now-1).Requests==2224,"Paged snapshots resume by stable keys across more than 2,000 identical-timestamp records");
                }
                hub.Ingest(baselineIdentity,new(baselineIdentity.InstallationId,[new(2227,"usage",JsonSerializer.Serialize(new Usage("missed-offline","Ollama","m","s",now,7,0,0,0,0,null,null,"Completed")))]));
                using(var expireJournal=new Storage(Path.Combine(hubRoot,"hosts",baselineHost.HostId,"pulse.db")))expireJournal.RetainJournal(J.Now+5*3600);
                var boundedView=hub.View(baselineHost.HostId,0)!;Check(boundedView.Events.Count==0&&boundedView.FirstSequence==boundedView.LatestSequence+1,"The four-hour delivery journal expires while its stable high-water mark survives");
                hub.Ingest(baselineIdentity,new(baselineIdentity.InstallationId,[new(2228,"usage",JsonSerializer.Serialize(new Usage("new-current","Ollama","m","s",now,4,0,0,0,0,null,null,"Completed")))]));
                using(var resumed=new FleetDashboard(connection){SelectedHost=baselineHost.HostId})
                {
                    resumed.Start();for(int i=0;i<150&&(resumed.SelectedMonitor?.Store.Totals(now-1).Input!=31||resumed.SelectedMonitor?.Store.Totals(now-1).Requests!=2226);i++)await Task.Delay(100);
                    Check(resumed.SelectedMonitor?.Store.Totals(now-1).Input==31&&resumed.SelectedMonitor.Store.Totals(now-1).Requests==2226,"An existing dashboard detects an expired replay cursor and recovers missed records from retained history");
                }
                var coldConnection=new FleetConnection{Url=connection.Url.Replace("localhost","127.0.0.1"),CertificateSha256=connection.CertificateSha256,Token=connection.Token};
                using(var coldDashboard=new FleetDashboard(coldConnection){SelectedHost=baselineHost.HostId})
                {
                    coldDashboard.Start();for(int i=0;i<150&&(coldDashboard.SelectedMonitor?.Store.Totals(now-1).Requests!=2226||coldDashboard.SelectedMonitor?.Store.SyncState("baseline-complete")!="yes");i++)await Task.Delay(100);
                    Check(coldDashboard.SelectedMonitor?.Store.Totals(now-1).Input==31&&coldDashboard.SelectedMonitor.Store.History("baseline.cpu",now/60*60,now+1).Single().Average==45,"A new dashboard obtains retained history after the old delivery journal has expired");
                }
                await RestoreChecks(hub,hubRoot,admin,guest,root,now,Check);
                string agentRoot=Path.Combine(root,"real-agent");Directory.CreateDirectory(agentRoot);string realCode=hub.Pair().Code;
                var realConfig=new HostAgentConfig{Name="Live collector test",PairingCode=realCode,Connection=new(){Url=connection.Url,CertificateSha256=connection.CertificateSha256}};
                string realFile=Path.Combine(agentRoot,"agent.json");FleetFiles.Write(realFile,realConfig);
                using var releaseSensors=new ManualResetEventSlim();
                var sensorStarting=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                using(var monitor=new MonitorService(new(){EnableGateway=false,ReadAgentUsage=false,TelemetryPort=0},Path.Combine(agentRoot,"pulse.db"),replication:true)
                {
                    OpenWindowsSensors=()=>
                    {
                        sensorStarting.TrySetResult();
                        if(!releaseSensors.Wait(TimeSpan.FromSeconds(45)))throw new TimeoutException();
                        return WindowsSensorFactory.Create();
                    }
                })
                using(var agentStop=new CancellationTokenSource())
                {
                    monitor.Store.RecordOperation(new(J.Now,"Deployment · test"));
                    monitor.Store.RecordAgentSpawn("Codex","fleet-fixture",J.Now);
                    long traceEnd=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    monitor.Store.PutTrace(new("fleet-trace","Ollama","fixture","","",traceEnd-1000,traceEnd,0.2,null,0.8,null,12,7,200,"Completed"));
                    var worker=new FleetAgent(monitor,realConfig,realFile);var workerTask=worker.Run(agentStop.Token);
                    try
                    {
                        if(OperatingSystem.IsWindows())await sensorStarting.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        bool HasOsSample()=>realConfig.HostId!=""&&hub.View(realConfig.HostId,0)?.Events.Any(e=>e.Kind=="sample"&&
                            JsonSerializer.Deserialize<SamplePayload>(e.Payload)!.Readings.Any(r=>r.Id=="ram.used"&&r.Value>0))==true;
                        for(int i=0;i<200&&!HasOsSample();i++)await Task.Delay(100);
                        Check(HasOsSample(),"A real background Host Agent sends OS hardware samples over HTTPS while optional Windows sensors are starting");
                        var received=hub.View(realConfig.HostId,0)!.Events;
                        Check(received.Any(e=>e.Kind=="operation"),"Deployment marker delivered over the live Hub protocol");
                        Check(received.Any(e=>e.Kind=="agent-spawn")&&received.Any(e=>e.Kind=="request-trace"),"Agent starts and request traces are accepted alongside hardware history in the same backlog");
                        releaseSensors.Set();
                        stop.Cancel();try{await running;}catch(OperationCanceledException){}
                        long hubStoppedAt=J.Now;
                        long OfflineSample()=>monitor.Store.Events().Where(e=>e.Kind=="sample")
                            .Select(e=>JsonSerializer.Deserialize<SamplePayload>(e.Payload)!.Time)
                            .FirstOrDefault(time=>time>hubStoppedAt);
                        for(int i=0;i<150&&OfflineSample()==0;i++)await Task.Delay(100);
                        long offlineAt=OfflineSample();
                        Check(offlineAt>0,"The actual Host Agent keeps collecting and queues a hardware sample after the hub stops");
                        using var restarted=new FleetHub(hubRoot);using var restartStop=new CancellationTokenSource();var restartedTask=restarted.Run(restartStop.Token);
                        try
                        {
                            bool ReceivedOfflineSample()=>restarted.View(realConfig.HostId,0)?.Events.Any(e=>e.Kind=="sample"&&
                                JsonSerializer.Deserialize<SamplePayload>(e.Payload)!.Time==offlineAt)==true;
                            for(int i=0;i<300&&!ReceivedOfflineSample();i++)await Task.Delay(100);
                            Check(ReceivedOfflineSample(),"The actual Host Agent reconnects after hub restart and delivers the sample queued during the outage");
                        }
                        finally{restartStop.Cancel();try{await restartedTask;}catch(OperationCanceledException){}}
                    }
                    finally{releaseSensors.Set();agentStop.Cancel();await workerTask;}
                }
                using(var cached=new FleetDashboard(connection){SelectedHost=b.HostId})
                {
                    cached.Start();Check(cached.SelectedMonitor?.Store.Totals(now-1).Input==50&&cached.SelectedMonitor.HostName=="same-name"&&!cached.SelectedMonitor.Fresh,"Restarting the dashboard while the hub is offline restores host-scoped cached history without presenting stale readings as live");
                }

            }
            finally{stop.Cancel();try{await running;}catch(OperationCanceledException){}}
            File.WriteAllLines(Path.Combine(Paths.Root,"fleet-test-results.txt"),lines);return 0;
        }
        catch(Exception e){lines.Add("FAIL: "+e);File.WriteAllLines(Path.Combine(Paths.Root,"fleet-test-results.txt"),lines);return 1;}
    }
}
