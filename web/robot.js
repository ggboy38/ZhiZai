const el=id=>document.getElementById(id);
const base="/api/robotics/";
let tasks=[], serial=0;
async function api(path,body){
  const response=await fetch(base+path,body?{method:"POST",headers:{"Content-Type":"application/json"},body:JSON.stringify(body)}:{});
  const data=await response.json();
  if(!response.ok) throw Error(data.detail||"请求失败");
  return data;
}
const modes={auto:"自动",test:"脚本测试",vr:"VR",desktop:"桌面",replay:"回放",policy:"实验策略"};
const position=v=>v?v.map(x=>Math.round(1000*x)).join(", "):"—";
function notify(text,bad=false){
  el("note").textContent=text;
  el("note").classList.toggle("bad",bad);
}
async function select(id){
  const n=++serial;
  const task=tasks.find(t=>t.task_id===id);
  el("records").replaceChildren();
  if(!task)return;
  el("history").value=id;
  el("layout").value=task.layout;
  el("plan").value=task.plan_id;
  const ready=task.status==="READY";
  notify(ready?"已通过工位尺寸初筛。复制方案编号到 Unity，选择同名场景执行，再用 SYNC 上传。":
    "UNREACHABLE_TARGET　该订单超出双箱工位范围。保留原箱位，可使用双箱样例。",!ready);
  el("summary").textContent=ready?"基座坐标 · XYZ / mm　　供料 → 目标\n"+
    task.targets.map(b=>b.code+"　"+b.kg+" kg　("+position(b.feed)+") → ("+position(b.goal)+")").join("\n"):
    task.targets.length+" 箱　/　每通道最多 1 箱，全工位最多 2 箱，单箱上限 3 kg";
  const runs=await api("tasks/"+id+"/runs");
  if(n!==serial)return;
  for(const r of runs){
    const row=el("records").insertRow();
    for(const val of [r.created,modes[r.mode],r.success?"通过":r.reason,r.placed,(r.ticks/30).toFixed(1)+" s",
      r.path_m.toFixed(2)+" m",r.blocks,r.takeovers]) row.insertCell().textContent=val;
    const last=row.insertCell();
    if(r.download){
      const a=document.createElement("a");
      a.href=base+"demonstrations/"+r.id;a.download=r.id+".json";a.textContent="下载 JSON";last.append(a);
    }else last.textContent="—";
  }
  if(!runs.length){
    const td=el("records").insertRow().insertCell();td.colSpan=9;
    td.textContent=ready?"尚未上传执行记录":"任务不可执行";
  }
}
async function refresh(active,blank=false){
  tasks=await api("tasks?limit=100");
  if(active&&!tasks.some(t=>t.task_id===active))tasks.unshift(await api("tasks/"+active));
  el("history").replaceChildren(new Option("选择任务",""),...tasks.map(t=>
    new Option(t.plan_id.slice(0,12)+" · "+t.layout+" · "+t.status,t.task_id)));
  if(!blank)await select(active||tasks[0]?.task_id);
}
async function create(){
  const plan_id=el("plan").value.trim();
  if(!/^[a-f0-9]{64}$/.test(plan_id)) throw Error("请填写完整的 64 位方案编号");
  const task=await api("tasks",{plan_id,layout:el("layout").value});
  await refresh(task.task_id);
}
function handle(f){return async()=>{try{await f();}catch(e){notify(e.message,true);}};}
el("history").onchange=handle(()=>select(el("history").value));
el("refresh").onclick=handle(()=>refresh(el("history").value));
el("create").onclick=handle(create);
el("sample").onclick=handle(async()=>{
  el("plan").value=(await api("sample",{})).id;
  await create();
});
el("plan").onclick=()=>el("plan").select();
el("plan").value=new URLSearchParams(location.search).get("plan")||"";
handle(()=>refresh(null,!!el("plan").value))();
