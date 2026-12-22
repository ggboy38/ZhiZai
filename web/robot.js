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
function showStack(task){
  const pallet=el("pallet"), route=el("route-table");
  if(task.status!=="READY"){
    const reasons={COUNT_OUT_OF_RANGE:"需要 3–6 箱",NO_STABLE_STACK:"没有同时满足支撑、承重和卸货站次的两列布局"};
    const issue=reasons[task.reason]||"货箱超出工位限制 · "+task.reason;
    notify("UNREACHABLE_TARGET　"+issue,true);
    el("summary").textContent="宽 10–16 cm，长 10–18 cm，高 8–11 cm，单箱 ≤ 3 kg，每列 ≤ 6 kg。";
    return;
  }
  if(task.bulk_id){
    notify("这是一托批量作业。请在批量启动器中输入整单计划编号。");
    const link=document.createElement("a");
    link.href="bulk.html?plan="+task.bulk_id;
    link.textContent="查看整单进度";
    el("summary").replaceChildren(task.pallet+"　"+task.targets.length+" 箱　/　最高 "+task.peak_mm+" mm　",link);
  }else{
  notify("已生成码垛计划。复制上方编号到 Unity，进入 ROBOT LAB 后按 AUTO。执行时逐步检查碰撞，结束后按 SYNC 回传轨迹。");
  el("summary").textContent=`${task.targets.length} 箱　/　最高 ${task.peak_mm} mm　/　两列质量差 ${task.imbalance_kg} kg　/　预计路径 ${(task.estimated_mm/1000).toFixed(2)} m　/　搜索 ${task.states} 个状态\n这是工位码垛顺序，车辆装车清单保持原样。轨迹执行后查看下方记录。`;
  }
  pallet.hidden=false;
  for(const col of [0,1]){
    const tower=document.createElement("div");
    tower.className="tower";
    const items=task.targets.filter(b=>b.column===col);
    let above=0;
    for(const b of items.reverse()){
      const tile=document.createElement("div");
      tile.className="tier";
      const title=document.createElement("strong");
      title.textContent=`第 ${b.layer} 层　${b.code}　·　${b.kg} kg`;
      tile.append(title,`第 ${b.stop} 站卸货　/　上方载荷 ${above} kg`);
      tower.append(tile);
      above+=b.kg;
    }
    const base=document.createElement("div");
    base.className="footing";
    base.textContent=`${col?"B":"A"} 列　${above} / 6 kg`;
    tower.append(base);
    pallet.append(tower);
  }
  const head=route.createTHead().insertRow();
  for(const name of ["步骤","箱号","取料位","目标","支撑","移送高度","落位中心 XYZ / mm"]){
    const th=document.createElement("th");th.textContent=name;head.append(th);
  }
  const body=route.createTBody();
  task.targets.forEach((b,i)=>{
    const row=body.insertRow();
    for(const v of [i+1,b.code,b.source+1,(b.column?"B":"A")+b.layer,b.support||"台面",b.travel_mm+" mm",position(b.goal)])
      row.insertCell().textContent=v;
  });
}
async function select(id){
  const n=++serial;
  const task=tasks.find(t=>t.task_id===id);
  el("records").replaceChildren();
  el("pallet").replaceChildren();el("pallet").hidden=true;
  el("route-table").replaceChildren();
  if(!task){el("summary").textContent="请选择任务";return;}
  el("history").value=id;
  el("layout").value=task.layout;
  el("plan").value=task.plan_id;
  const ready=task.status==="READY";
  if(task.layout==="stack")showStack(task);
  else {
  notify(ready?"已通过工位尺寸初筛。复制方案编号到 Unity，选择同名场景执行，再用 SYNC 上传。":
    "UNREACHABLE_TARGET　该订单超出双箱工位范围。保留原箱位，可使用双箱样例。",!ready);
  el("summary").textContent=ready?"基座坐标 · XYZ / mm　　供料 → 目标\n"+
    task.targets.map(b=>b.code+"　"+b.kg+" kg　("+position(b.feed)+") → ("+position(b.goal)+")").join("\n"):
    task.targets.length+" 箱　/　每通道最多 1 箱，全工位最多 2 箱，单箱上限 3 kg";
  }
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
    new Option((t.pallet?t.pallet+' · ':'')+t.plan_id.slice(0,12)+" · "+t.layout+" · "+t.status,t.task_id)));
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
  if(el("layout").value==="stack")el("layout").value="plain";
  el("plan").value=(await api("sample",{})).id;
  await create();
});
el("batch").onclick=handle(async()=>{
  el("plan").value=(await api("batch-sample",{})).id;
  el("layout").value="stack";
  await create();
});
el("plan").onclick=()=>el("plan").select();
el("plan").value=new URLSearchParams(location.search).get("plan")||"";
handle(()=>refresh(null,!!el("plan").value))();
