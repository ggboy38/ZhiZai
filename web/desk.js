import {render,colors} from "./scene.js";
const el = id => document.getElementById(id);
const keys=["code","stop","kg","length","width","height","lane"];
const header="箱号,站次,重量kg,长cm,宽cm,高cm,通道";
const columns=header.split(",");
const settings={length:"长 cm",width:"宽 cm",height:"高 cm",capacity:"载重 kg",lanes:"通道数"};
let order, plans, choice, step, examined, saving=false;
for(const [id,title] of Object.entries(settings)){
  const field=document.createElement("label");
  field.textContent=title;
  const input=document.createElement("input");
  Object.assign(input,{id:"field-"+id,type:"number",required:true,min:1});
  field.append(input);
  el("fields").append(field);
}
async function post(url,body){
  const response=await fetch(url,{method:"POST",headers:{"Content-Type":"application/json"},body:JSON.stringify(body)});
  const result=await response.json();
  if(!response.ok){
    const match=/^boxes\.(\d+)\.(\w+) (.+)$/.exec(result.detail);
    if(url==="/api/analyze"&&match&&keys.includes(match[2])){
      const col=keys.indexOf(match[2]);
      throw new Error(`第 ${Number(match[1])+2} 行「${columns[col]}」超出允许范围，${match[3]}`);
    }
    throw new Error(result.detail);
  }
  return result;
}
function readOrder(){
  const [first,...lines]=el("data").value.trimEnd().split(/\r?\n/);
  if(first.trim()!==header)throw new Error("请按模板保留表头和列顺序");
  if(!lines.length)throw new Error("请至少填写一只货箱");
  const codes=new Map();
  const boxes=lines.map((line,i)=>{
    const row=line.split(",").map(v=>v.trim());
    if(row.length!==keys.length)throw new Error(`第 ${i+2} 行应为 7 列，实际为 ${row.length} 列`);
    if(!/^[A-Za-z0-9][A-Za-z0-9_-]{0,19}$/.test(row[0]))
      throw new Error(`第 ${i+2} 行「箱号」限 1–20 位英文字母、数字、下划线或短横线，首位为字母或数字`);
    if(codes.has(row[0]))throw new Error(`第 ${i+2} 行「箱号」${row[0]} 与第 ${codes.get(row[0])} 行重复`);
    codes.set(row[0],i+2);
    for(let n=1;n<keys.length;n++){
      if(!/^[1-9]\d*$/.test(row[n])||!Number.isSafeInteger(Number(row[n])))
        throw new Error(`第 ${i+2} 行「${columns[n]}」需填写有效正整数`);
    }
    return Object.fromEntries(keys.map((key,n)=>[key,n===0?row[n]:Number(row[n])]));
  });
  return {...Object.fromEntries(Object.keys(settings).map(k=>[k,Number(el("field-"+k).value)])),boxes};
}
function fill(values,csv){
  Object.keys(settings).forEach((k,i)=>el("field-"+k).value=values[i]);
  el("data").value=csv;
  el("error").textContent="";
  el("file").value="";
}
// A delayed file read or sample fetch must never replace the latest order.
let revision=0;
function invalidateRead(){
  revision++;
  el("submit").disabled=false;
  el("error").textContent="";
}
async function loadDraft(read,values){
  const current=++revision;
  el("submit").disabled=true;
  el("error").textContent="";
  try{
    const csv=await read();
    if(current!==revision)return false;
    if(values)fill(values,csv);
    else el("data").value=csv;
    return true;
  }catch(err){
    if(current===revision){
      el("data").value="";
      el("file").value="";
      el("error").textContent=err.message;
    }
    return false;
  }finally{
    if(current===revision)el("submit").disabled=false;
  }
}
function sample(six){
  return loadDraft(async()=>{
    const r=await fetch(six?"six.csv":"route.csv");
    if(!r.ok)throw new Error("无法加载样例");
    return r.text();
  },six?[300,80,80,200,1]:[420,220,145,1800,2]);
}
el("sample").onclick=()=>sample(true);
el("multi").onclick=()=>sample(false);
el("file").onchange=e=>{
  const file=e.target.files[0];
  if(!file)return;
  loadDraft(async()=>{
    if(file.size>65536)throw new Error("CSV 请控制在 64 KB 内");
    try{return new TextDecoder("utf-8",{fatal:true}).decode(await file.arrayBuffer());}
    catch{throw new Error("无法读取 CSV，请使用 UTF-8 编码后重试");}
  });
};
el("data").oninput=()=>{invalidateRead();el("file").value="";};
el("fields").oninput=invalidateRead;
el("open").onclick=()=>{
  invalidateRead();
  if(order)fill(Object.keys(settings).map(k=>order[k]),[header,...order.boxes.map(b=>keys.map(k=>b[k]).join(","))].join("\n"));
  el("editor").showModal();
};
el("cancel").onclick=()=>{invalidateRead();el("editor").close();};
el("editor").oncancel=invalidateRead;
async function calculate(){
  if(el("submit").disabled)return;
  const draft=readOrder();
  const current=++revision;
  el("submit").disabled=true;
  try{
    const result=await post("/api/analyze",draft);
    if(current!==revision)return;
    order=draft;
    examined=result.examined;
    plans=[result.initial,...result.options];
    el("message").textContent="";
    el("editor").close();
    select(0);
  }catch(err){
    if(current===revision)throw err;
  }finally{if(current===revision)el("submit").disabled=false;}
}
el("form").onsubmit=e=>{
  e.preventDefault();
  calculate().catch(err=>el("error").textContent=err.message);
};
function select(index){
  choice=index;
  step=0;
  el("message").textContent="";
  el("save").disabled=saving;
  const plan=plans[choice];
  const stops=[...new Set(plan.events.map(e=>e.stop))];
  el("name").textContent=stops.length+" 站配送试卸";
  el("dimensions").textContent=[order.length,order.width,order.height].join(" × ")+" cm　/　"+order.lanes+" 通道";
  el("mass").textContent=plan.boxes.length+" 箱　"+plan.kg+" / "+order.capacity+" kg";
  el("legend").replaceChildren();
  for(const n of stops.slice(0,6)){
    const tag=document.createElement("span");
    tag.style.color=colors[(n-1)%colors.length];
    tag.textContent="■ 第 "+n+" 站";
    el("legend").append(tag);
  }
  if(stops.length>6)el("legend").append("…");
  el("method").textContent=examined?"枚举 "+examined+" 种排列，按挪箱次数与偏移筛选。":"各通道按送达站次倒序摆放，保留同站次序。";
  el("options").replaceChildren();
  plans.forEach((item,i)=>{
    const button=document.createElement("button");
    button.className="choice"+(i===choice?" selected":"");
    button.setAttribute("aria-pressed",i===choice);
    const name=i===0?"原始装车单":examined?"候选 "+i:"按站倒序";
    button.innerHTML="<b>"+name+"<span>"+(i===choice?"✓":"")+"</span></b><div class='stats'>"+
      [["装载率",item.utilization+"%"],["挪箱次数",item.moves],["重心偏移",item.offset+" cm"]]
      .map(([key,val])=>"<span>"+key+"<em>"+val+"</em></span>").join("")+"</div>";
    button.onclick=()=>select(i);
    el("options").append(button);
  });
  el("lanes").replaceChildren();
  for(let i=1;i<=order.lanes;i++){
    const row=document.createElement("div");
    row.textContent="通道 "+i+"　"+(plan.boxes.filter(b=>b.lane===i).map(b=>b.code).join(" → ")||"空");
    el("lanes").append(row);
  }
  const conflicts=plan.events.filter(e=>e.action==="暂移");
  el("risk").className=conflicts.length?"":"clear";
  el("risk").textContent=conflicts.length?conflicts.slice(0,5).map(e=>"第 "+e.stop+" 站需先移开 "+e.code).join("。")+(conflicts.length>5?"…":"。"):"各站均可直接取货。";
  el("station").replaceChildren(new Option("发车前","0"));
  for(const n of stops)el("station").add(new Option("第 "+n+" 站",plan.events.findIndex(e=>e.stop===n)+1));
  el("step").max=plan.events.length;
  replay(0);
}
function replay(value){
  const plan=plans[choice];
  step=Number(value);
  const event=plan.events[step-1];
  el("step").value=step;
  el("station").value=event?plan.events.findIndex(e=>e.stop===event.stop)+1:0;
  el("action").textContent=step+" / "+plan.events.length+"　"+(event?
    "第 "+event.stop+" 站　通道 "+event.lane+"　"+event.action+" "+event.code+(step===plan.events.length?"　· 试卸完成":""):
    "全部货箱就位，黄色描边标记下一箱。");
  el("back").disabled=step===0;
  el("forward").disabled=step===plan.events.length;
  render(order,plan,step);
}
el("station").onchange=e=>replay(e.target.value);
el("step").oninput=e=>replay(e.target.value);
el("back").onclick=()=>replay(step-1);
el("forward").onclick=()=>replay(step+1);
el("save").onclick=async()=>{
  const selected=plans[choice];
  saving=true;
  el("save").disabled=true;
  try{
    const {id}=await post("/api/plans",{order,choice});
    if(plans[choice]!==selected)return;
    const link=document.createElement("a");
    link.href="/api/plans/"+id+"/manifest.csv";
    link.textContent="重新下载 CSV";
    const code = document.createElement("input");
    Object.assign(code, {id: "saved-plan-id", readOnly: true, value: id});
    code.setAttribute("aria-label", "Unity 方案编号");
    code.onclick = () => code.select();
    const label = document.createElement("label");
    label.textContent = "Unity 方案编号";
    label.append(code);
    const robot=document.createElement("a");
    robot.href="robot.html?plan="+id;
    robot.textContent="生成机器人任务 →";
    el("message").replaceChildren(label, link, robot);
    link.click();
  }catch(err){el("message").textContent="保存失败，请重试。"+err.message;}
  finally{saving=false;el("save").disabled=false;}
};
sample(false).then(loaded=>{
  if(loaded)return calculate();
  if(!el("editor").open)el("message").textContent=el("error").textContent;
}).catch(err=>el("message").textContent=err.message);
