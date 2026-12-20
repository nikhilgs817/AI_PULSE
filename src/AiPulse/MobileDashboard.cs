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
        app.MapGet("/mobile/data",()=>{
            lock(gate)return state.Hosts.Where(h=>!h.Revoked).Select(h=>{
                var info=Summary(h);
                var live=info.Status=="Live"?h.Snapshot:null;
                double? Value(string id)=>live?.Readings.FirstOrDefault(r=>r.Id==id)?.Value;
                return new {info.Name,info.Status,cpu=Value("cpu.load"),gpu=Value("gpu.load")??Value("gpu.engine"),
                    ram=Value("ram.used"),models=live?.Models.Count,requests=live?.ActiveRequests.Values.Sum(x=>(long)x)};
            }).ToArray();
        });
    }

    internal const string MobileHtml="""
<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>AI Pulse · Fleet</title>
<style>
body{background:#090f1c;color:#f1f6ff;font:16px system-ui;margin:auto;padding:22px;max-width:720px}
h1{font-size:22px}b{color:#5ee4de}small,p{color:#a5bad8}section{border-radius:18px;background:#121e32;border:1px solid #2a3953;margin:16px 0;padding:16px}
h2{font-size:18px;overflow-wrap:anywhere;margin:0 0 14px}div{display:grid;grid-template-columns:repeat(auto-fit,minmax(110px,1fr));gap:14px}
strong,small{display:block}strong{font-size:24px}button,input{padding:12px;border:0;border-radius:10px;font:inherit;margin:4px 0;max-width:90%}button{background:#77e3ef;color:#092439}
</style>
<h1><b>AI PULSE</b> / Fleet</h1>
<form><input type=password placeholder="Viewer key" aria-label="Viewer key" autocomplete=off required maxlength=64><button>Connect</button></form>
<p role=status>Read-only · Refreshes every 5 seconds</p><main></main>
<script>
const form=document.querySelector('form'), main=document.querySelector('main'), statusLine=document.querySelector('p');
let key='',busy=false;
function add(parent,tag,label){const el=document.createElement(tag);el.textContent=label;parent.append(el);return el}
async function refresh(){
 if(!key||busy||document.hidden)return;
 busy=true;
 try{
 const res=await fetch('/mobile/data',{headers:{Authorization:'Bearer '+key},cache:'no-store',signal:AbortSignal.timeout(4500)});
 if(res.status===401){key='';form.hidden=false;throw Error()}
 if(!res.ok)throw Error();
 const rows=await res.json();main.replaceChildren();
 for(const h of rows){
 const card=add(main,'section','');add(card,'h2',h.name+' · '+h.status);
 const grid=add(card,'div','');
 for(const [name,v,u] of [['CPU',h.cpu,'%'],['GPU',h.gpu,'%'],['RAM',h.ram,' GiB'],['Models',h.models,''],['Active requests',h.requests,'']]){
 const box=add(grid,'article','');add(box,'small',name);add(box,'strong',v==null?'—':Number(v.toFixed(1))+u)
 }}
 statusLine.textContent=rows.length+' hosts · Updated '+new Date().toLocaleTimeString();
 }catch(e){main.replaceChildren();statusLine.textContent=key?'Unavailable · retrying…':'Viewer key invalid or expired'}
 finally{busy=false}
}
form.onsubmit=e=>{e.preventDefault();key=form.elements[0].value.trim();form.reset();form.hidden=true;refresh()};
document.addEventListener('visibilitychange',()=>{main.replaceChildren();refresh()});setInterval(refresh,5000)
</script></html>
""";
}
