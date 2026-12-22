using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace AiPulse;

public sealed partial class FleetHub
{
    string viewerHash="";
    long expires;
    bool MobileAllowed(bool needsKey,string key)
    {
        lock(gate)return expires>J.Now&&(!needsKey||key.Length==64&&FleetFiles.Matches(key,viewerHash));
    }

    void MapMobile(WebApplication app)
    {
        app.MapPost("/fleet/v1/mobile/enable",(HttpContext context)=>{
            context.Response.Headers.CacheControl="no-store";
            string key=FleetFiles.Secret();
            lock(gate){viewerHash=J.Hash(key);expires=J.Now+8*3600;}
            return Results.Text(key);
        });
        app.MapPost("/fleet/v1/mobile/revoke",()=>{
            lock(gate){viewerHash="";expires=0;}
            return Results.NoContent();
        });
        app.MapGet("/mobile",(HttpContext context)=>{
            context.Response.Headers["Content-Security-Policy"]="default-src 'none'; connect-src 'self'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
            context.Response.Headers["Referrer-Policy"]="no-referrer";
            return Results.Content(MobileHtml,"text/html; charset=utf-8");
        });
        app.MapGet("/mobile/data",()=>
        {
            List<(HostSummary Info,HostSnapshot? Live,Storage Store)> hosts;
            lock(gate)hosts=state.Hosts.Where(h=>!h.Revoked).Select(h=>{var info=Summary(h);return (info,info.Status=="Live"?h.Snapshot:null,Store(h));}).ToList();
            long now=J.Now,hour=now-3600,today=J.DayStart(DateTimeOffset.Now,TimeZoneInfo.Local);
            return new
            {
                version=typeof(FleetHub).Assembly.GetName().Version?.ToString(3),
                incidents=alerts.View(true).Incidents.Where(i=>i.End==0).Take(20).Select(i=>new{i.Severity,i.Rule,i.Host,i.Summary,i.Start}),
                hosts=hosts.Select(h=>
                {
                    double? Value(params string[] ids)=>ids.Select(id=>h.Live?.Readings.FirstOrDefault(r=>r.Id==id)?.Value).FirstOrDefault(v=>v.HasValue);
                    // Sixty one-minute averages. A missing minute stays null, so the line shows the gap.
                    double?[] Trend(string id){var s=h.Store.MinuteSeries(id,hour,now);return Enumerable.Range(1,60).Select(i=>s.TryGetValue((hour/60+i)*60,out var p)?(double?)Math.Round(p.Average,1):null).ToArray();}
                    return new
                    {
                        h.Info.Name,h.Info.Status,seen=h.Info.ReceivedAt,cpu=Value("cpu.load"),gpu=Value("gpu.load","gpu.engine"),ram=Value("ram.used"),ramTotal=Value("ram.total"),
                        cpuTemperature=Value("cpu.temperature"),gpuTemperature=Value("gpu.temperature"),gpuLocal=Value("gpu.local"),gpuShared=Value("gpu.shared"),
                        models=h.Live?.Models.Select(m=>m.Name).Distinct().Take(12),requests=h.Live?.ActiveRequests.Values.Sum(x=>(long)x),tokens=h.Store.TokensSince(today),
                        cpuTrend=Trend("cpu.load"),gpuTrend=Trend("gpu.load")
                    };
                }).ToList()
            };
        });
    }

    internal const string MobileHtml="""
<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1,viewport-fit=cover"><meta name="color-scheme" content="dark light"><meta name="theme-color" content="#090f1c">
<title>AI Pulse</title>
<style>
:root{--bg:#090f1c;--card:#121e32;--line:#2a3953;--ink:#f1f6ff;--soft:#a5bad8;--accent:#5ee4de;--track:#22304a;--violet:#b79bff;--amber:#f0bd6a;--red:#ff8095}
@media (prefers-color-scheme:light){:root{--bg:#f3f6fb;--card:#fff;--line:#d5dfec;--ink:#13233a;--soft:#4b617f;--accent:#0b7a80;--track:#e3eaf4;--violet:#6a45c9;--amber:#8a5700;--red:#b4233c}}
*{box-sizing:border-box}body{background:var(--bg);color:var(--ink);font:16px/1.4 system-ui;margin:0 auto;padding:max(16px,env(safe-area-inset-top)) max(16px,env(safe-area-inset-right)) 32px max(16px,env(safe-area-inset-left));max-width:720px}
header{display:flex;align-items:baseline;justify-content:space-between;gap:12px}h1{font-size:20px;margin:0}h1 b{color:var(--accent)}
#state{color:var(--soft);font-size:13px;margin:4px 0 12px}
section{border-radius:16px;background:var(--card);border:1px solid var(--line);margin:0 0 14px;padding:16px}
h2{font-size:18px;overflow-wrap:anywhere;margin:0}.head{display:flex;justify-content:space-between;gap:12px;align-items:baseline;margin-bottom:12px}
.tag{font-size:13px;color:var(--soft);white-space:nowrap}.Live{color:var(--accent)}.Stale{color:var(--amber)}.Offline{color:var(--red)}
.meters{display:grid;grid-template-columns:1fr 1fr;gap:14px 18px}.meters span,.facts span{display:block;color:var(--soft);font-size:13px}.meters small{font-size:13px;font-weight:400;color:var(--soft)}.meters strong{font-size:22px;font-variant-numeric:tabular-nums}
.bar{height:5px;border-radius:3px;background:var(--track);overflow:hidden;margin-top:4px}.bar i{display:block;height:100%;background:var(--accent)}.bar i.hot{background:var(--amber)}.bar i.max{background:var(--red)}
svg{display:block;width:100%;height:54px;margin-top:14px}path{fill:none;stroke-width:2;vector-effect:non-scaling-stroke;stroke-linejoin:round}.cpu{stroke:var(--accent)}.gpu{stroke:var(--violet)}
.key{font-size:12px;color:var(--soft);margin:4px 0 0}.key b{font-weight:600}.key .c{color:var(--accent)}.key .g{color:var(--violet)}
.facts{margin-top:12px;border-top:1px solid var(--line);padding-top:12px;display:grid;gap:8px;overflow-wrap:anywhere}
.incident{border-left:4px solid var(--amber)}.incident.Critical{border-left-color:var(--red)}.incident p{margin:4px 0 0;color:var(--soft);font-size:14px;overflow-wrap:anywhere}
form{display:grid;gap:10px;margin:20px 0}button,input{padding:13px;border:1px solid var(--line);border-radius:10px;font:inherit;width:100%;background:var(--card);color:var(--ink)}form button{background:var(--accent);color:var(--bg);font-weight:600;border:0}
#leave{width:auto;padding:6px 12px;font-size:13px;color:var(--soft)}[hidden]{display:none!important}:focus-visible{outline:3px solid var(--violet);outline-offset:2px}
</style>
<header><h1><b>AI Pulse</b></h1><button id="leave" hidden>Sign out</button></header>
<p id="state" role="status">Read-only view of your computers</p>
<form><input type="password" placeholder="Viewer key" aria-label="Viewer key" autocomplete="off" required maxlength="64"><button>Connect</button></form>
<main></main>
<script>
const $=s=>document.querySelector(s),form=$('form'),main=$('main'),line=$('#state'),leave=$('#leave');
let key='',busy=false;
const store={get(){try{return sessionStorage.getItem('viewer')||''}catch{return ''}},set(v){try{v?sessionStorage.setItem('viewer',v):sessionStorage.removeItem('viewer')}catch{}}};
function add(parent,tag,text,cls){const el=document.createElement(tag);if(text!=null)el.textContent=text;if(cls)el.className=cls;parent.append(el);return el}
const num=(v,u,d=0)=>v==null?'—':v.toFixed(d)+u;
function meter(grid,name,value,fraction,more){const box=add(grid,'div');add(box,'span',name);const v=add(box,'strong',value);if(more)add(v,'small',' '+more);if(fraction!=null){const i=add(add(box,'div',null,'bar'),'i');const p=Math.max(0,Math.min(100,fraction));i.style.width=p+'%';if(p>=90)i.className='max';else if(p>=75)i.className='hot'}}
function trend(svg,points,cls){let d='',pen=false;points.forEach((v,i)=>{if(v==null){pen=false;return}d+=(pen?'L':'M')+(i*300/59).toFixed(1)+' '+(50-Math.min(100,v)*.46).toFixed(1);pen=true});const p=document.createElementNS('http://www.w3.org/2000/svg','path');p.setAttribute('d',d);p.setAttribute('class',cls);svg.append(p)}
function ago(t){const s=Math.max(0,Date.now()/1000-t);return s<90?Math.round(s)+' s':s<5400?Math.round(s/60)+' min':s<172800?Math.round(s/3600)+' h':Math.round(s/86400)+' days'}
function show(data){
 const next=document.createDocumentFragment();
 for(const i of data.incidents){const card=add(next,'section',null,'incident '+i.severity);add(card,'h2',i.severity+' · '+i.rule);add(card,'p',i.host+' · for '+ago(i.start));add(card,'p',i.summary)}
 for(const h of data.hosts){
  const card=add(next,'section'),head=add(card,'div',null,'head');add(head,'h2',h.name);add(head,'span',h.status==='Live'?'Live':h.status+(h.seen?' · seen '+ago(h.seen)+' ago':''),'tag '+h.status);
  const grid=add(card,'div',null,'meters');
  meter(grid,'CPU',num(h.cpu,' %'),h.cpu);meter(grid,'GPU',num(h.gpu,' %'),h.gpu);
  meter(grid,'Memory',num(h.ram,' GiB',1),h.ramTotal?h.ram/h.ramTotal*100:null,h.ramTotal?'of '+h.ramTotal.toFixed(0):'');
  meter(grid,'GPU memory',num(h.gpuLocal,' GiB',1),null,h.gpuShared>=1?'+ '+h.gpuShared.toFixed(1)+' shared':'');
  if(h.cpuTemperature!=null)meter(grid,'CPU temperature',num(h.cpuTemperature,' °C'));if(h.gpuTemperature!=null)meter(grid,'GPU temperature',num(h.gpuTemperature,' °C'));
  if([...h.cpuTrend,...h.gpuTrend].some(v=>v!=null)){
   const svg=document.createElementNS('http://www.w3.org/2000/svg','svg');svg.setAttribute('viewBox','0 0 300 54');svg.setAttribute('preserveAspectRatio','none');svg.setAttribute('role','img');svg.setAttribute('aria-label','CPU and GPU load in the last hour');
   trend(svg,h.cpuTrend,'cpu');trend(svg,h.gpuTrend,'gpu');card.append(svg);const k=add(card,'p',null,'key');add(k,'b','CPU','c');k.append(' and ');add(k,'b','GPU','g');k.append(' load, last hour')}
  const facts=add(card,'div',null,'facts');
  const fact=(name,text)=>{const f=add(facts,'div');add(f,'span',name);f.append(text)};
  fact('Loaded models',h.models==null?'—':h.models.length?h.models.join(', '):'None');
  fact('Tokens today',h.tokens.toLocaleString()+(h.requests?' · '+h.requests+' active requests':''))
 }
 if(!data.hosts.length)add(add(next,'section'),'p','No computers are paired with this Hub.');
 main.replaceChildren(next);
 line.textContent=(data.incidents.length?data.incidents.length+' open incident'+(data.incidents.length>1?'s':''):'No open incidents')+' · updated '+new Date().toLocaleTimeString()
}
function signOut(text){key='';store.set('');main.replaceChildren();form.hidden=false;leave.hidden=true;line.textContent=text}
async function refresh(){
 if(!key||busy||document.hidden)return;busy=true;
 try{
  const res=await fetch('/mobile/data',{headers:{Authorization:'Bearer '+key},cache:'no-store',signal:AbortSignal.timeout(8000)});
  if(res.status===401){signOut('That key is not valid any more. Create a new one in AI Pulse, Settings.');return}
  if(!res.ok)throw Error();
  const data=await res.json();if(key){store.set(key);show(data)}
 }catch{if(key)line.textContent='Hub not reachable. Values below may be old. Trying again…'}
 finally{busy=false}
}
function connect(k){key=k.trim();if(!key)return;form.hidden=true;leave.hidden=false;line.textContent='Connecting…';refresh()}
form.onsubmit=e=>{e.preventDefault();const k=form.elements[0].value;form.reset();connect(k)};
leave.onclick=()=>signOut('Signed out');
document.addEventListener('visibilitychange',refresh);setInterval(refresh,5000);
// A link from AI Pulse carries the key after #, which browsers never send to a server. It is removed from the address at once.
const linked=/^#key=([0-9a-f]{64})$/i.exec(location.hash);if(linked)history.replaceState(null,'',location.pathname);
connect(linked?linked[1]:store.get());
</script></html>
""";
}
