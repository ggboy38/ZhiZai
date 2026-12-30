import {scene,color,reset} from "./bulk-scene.js";
const $=id=>document.getElementById(id);
const kg=g=>+(g/1000).toFixed(3)+" kg";
const make=(kind,words)=>{const node=document.createElement(kind);node.textContent=words;return node};
const fields={
 vehicle:{length:"长 mm",width:"宽 mm",height:"高 mm",capacity:"载重 g",count:"可用车数",door_width:"门宽 mm",door_height:"门高 mm",gap_x:"排间隙 mm",gap_y:"列间隙 mm"},
 pallet:{length:"长 mm",width:"宽 mm",deck:"托板高 mm",tare:"托重 g",payload:"净载 g",max_height:"含托限高 mm",layers:"最大层数"}
};
const header="箱号,站次,长mm,宽mm,高mm,毛重g,最大上载g,水平旋转,允许吸取";
const keys=["code","stop","length","width","height","grams","limit","rotate","vacuum"];
let order,plan,truck=0,step=0,selected="",focus=false,key="",busy=false;
async function api(path,data){
 const res=await fetch("/api/v2/"+path,data?{method:"POST",headers:{"Content-Type":"application/json"},body:JSON.stringify(data)}:{});
 if(!res.ok)throw Error((await res.json()).detail||"请检查服务状态");
 return res.json();
}
function guard(fn){return async()=>{
 if(busy)return;
 busy=true; $("error").textContent=$("status").textContent="";
 for(const id of ["commit","preset","edit"])$(id).disabled=true;
 try{await fn()}catch(e){$($("config").open?"error":"status").textContent=e.message}
 finally{busy=false;$("edit").disabled=$("preset").disabled=false;$("commit").disabled=!plan||!!plan.missing.length||!!key}
}}
function showRoute(t){
 const panel=$("routePanel");
 panel.hidden=!t?.paths?.length;
 if(panel.hidden)return;
 const choose=$("piece");
 choose.replaceChildren(...t.paths.map((p,i)=>new Option("第 "+(i+1)+" 箱　"+p.code,i)));
 choose.onchange=()=>{
   const r=t.paths[+choose.value],a=t.items.find(b=>b.code===r.code),map=$("pathMap");
   map.replaceChildren();
   function mark(tag,attrs){
     const node=document.createElementNS("http://www.w3.org/2000/svg",tag);
     for(const [k,v] of Object.entries(attrs))node.setAttribute(k,v);
     map.append(node);
   }
   const rect=(x,y,width,height,fill)=>mark("rect",{x,y,width,height,fill,rx:12});
   rect(0,0,1200,1000,"#c7d5dd");rect(2000,50,900,900,"#b9ced3");
   for(const b of order.barriers){
     const w=b.right-b.left,h=b.high-b.low;
     mark("rect",{x:b.left-a.length/2-30,y:b.low-a.width/2-30,width:w+a.length+60,height:h+a.width+60,fill:"#f6a75522",stroke:"#d38928","stroke-width":10,"stroke-dasharray":"32 20"});
     rect(b.left,b.low,w,h,"#b75831");
   }
   rect(a.x,a.y,a.length,a.width,"#389987");
   mark("polyline",{points:r.points.map(p=>p.join(",")).join(" "),stroke:"#086559","stroke-width":19,fill:"none"});
   for(const [cx,cy] of r.points)mark("circle",{cx,cy,r:31,fill:"#fff",stroke:"#076458","stroke-width":13});
   $("routeTitle").textContent=t.id+"　"+a.code+"　"+kg(a.grams);
   $("routeData").textContent="吸盘移送高度 "+r.height+" mm　转向 "+(a.rotated?90:0)+"°　落位第 "+a.layer+" 层";
   $("dockInfo").textContent="第 "+t.truck+" 车　托盘前缘距尾门 "+(order.vehicle.length-t.x)+" mm";
 };
 choose.onchange();
}
function draw(){
 $("routePanel").hidden=true;
 const route=plan.routes[truck];
 if(!route){$("board").hidden=true;return}
 const info=route.steps[step], v=order.vehicle;
 const remaining=plan.pallets.filter(p=>p.truck===route.truck&&p.stop>info.stop);
 const t=remaining.find(a=>a.id===selected)||remaining[0];
 selected=t?.id||"";showRoute(t);
 if(!t)focus=false;
 $("tray").replaceChildren(...remaining.map(x=>new Option(x.id,x.id)));
 $("tray").value=selected;$("tray").disabled=!t;
 $("focus").textContent=focus?"整车查看":"单托放大";$("focus").disabled=!t;
 $("items").replaceChildren();
 $("meta").textContent=t?"第 "+t.stop+" 站　/　含托 "+kg(t.grams)+"　/　高 "+t.height+" mm":"本车已卸空";
 $("dispatch").textContent=!t?"可返回发车状态查看装车顺序。":order.gantry?(t.paths?"龙门预检通过　可查看下方绕行路径":"整单未装完，等待龙门预检"):t.robot?"机器人候选　进入 Unity 后校验可达性与路径":"转人工　托型、吸附许可、箱数或规格超出工位范围";
 if(t && order.gantry){
   const lane=order.feed_lane===undefined?0:order.feed_lane;
   const rail=t.items.filter(a=>a.grams<=6000 && a.height<=340 && (a.rotated?a.width:a.length)<=550 && (a.rotated?a.length:a.width)<=480);
   $("dispatch").textContent+="　"+["标准供料","升降挡板","狭窄侧通道","封闭测试"][lane]+"　六轴候选 "+rail.length+" 箱，直供 "+(t.items.length-rail.length)+" 箱。六轴轨迹由 Unity 复验。";
   const aperture=Math.min(v.height,v.door_height||v.height);
   const limit=Math.min(1600,order.pallet.max_height,aperture-30);
   $("meta").textContent+="　含托上限 "+limit+" mm　扣除 30 mm 后门洞余量 "+(aperture-t.height-30)+" mm";
 }
 for(const a of (t?.items||[])){
   const row=make("div","");row.style.setProperty("--c",color(t.stop));
   row.append(make("b",a.code+"　"+kg(a.grams)),make("small",[a.length,a.width,a.height].join(" × ")+" mm　"+a.layer+" 层"+(a.rotated?"　旋转 90°":"")),make("small","支撑　"+(a.support||"托板")+"　上载 "+kg(t.items.filter(z=>z.column===a.column&&z.z>a.z).reduce((n,z)=>n+z.grams,0))));
   $("items").append(row);
 }
 $("dimensions").textContent=[v.length,v.width,v.height].join(" × ")+" mm";
 $("metrics").replaceChildren();
 for(const [name,value] of [["余箱 / 托数",info.boxes+" / "+info.pallets],["含托重量",kg(info.grams)],["纵向重心",info.center?Math.round(info.center[0]*10)/10+" mm":"—"],["横向偏移",info.center?Math.round(Math.abs(info.center[1]-v.width/2)*10)/10+" mm":"—"]]){
   const div=make("div","");div.append(make("small",name),make("b",value));$("metrics").append(div);
 }
 $("event").textContent=step?"已卸 "+info.unload.length+" 托　"+info.unload.slice(0,5).join(" → ")+(info.unload.length>5?" …":""):"按站点查看卸货后的剩余载荷";
 $("event").title=info.unload.join(" → ");
 $("timeline").replaceChildren();$("legend").replaceChildren();
 route.steps.forEach((r,i)=>{
   const button=make("button",i?"第 "+r.stop+" 站":"发车");
   button.setAttribute("aria-pressed",i===step);
   button.onclick=()=>{step=i;focus=false;draw()};$("timeline").append(button);
   if(i&&i<9){const tag=make("span",r.stop+" 站");tag.style.setProperty("--color",color(r.stop));$("legend").append(tag)}
 });
 scene({trays:remaining,order,selected,step:info,focus,pick:id=>{if(id){selected=id;draw()}}});
}
function show(o,p,id=""){
 clearTimeout(poll);$("runs").textContent="";$("directRun").hidden=true;
 order=o;plan=p;truck=step=0;selected="";focus=false;key=id;
 $("title").textContent=(o.gantry?"龙门入车 · ":"")+o.boxes.length+" 箱批量配载";
 const sizes=new Set(o.boxes.map(b=>[b.length,b.width,b.height].join(","))).size;
 $("sub").textContent=sizes+" 种尺寸　/　"+new Set(o.boxes.map(b=>b.stop)).size+" 站　/　"+p.pallets.length+" 托　/　"+p.routes.length+" 车　　"+o.reference;
 $("truck").replaceChildren(...p.routes.map(r=>new Option("第 "+r.truck+" 车",r.truck-1)));
 $("missing").hidden=!p.missing.length;
 $("why").textContent=p.missing.length+" 箱未装入，调整车辆或托盘参数后重新配载";
 $("errors").textContent=p.missing.map(m=>m.code+"　"+m.reason).join("\n");
 $("status").textContent=p.missing.length?"有未装货箱，当前方案不能确认。详见下方明细。":"";
 $("scores").replaceChildren();
 for(const candidate of p.comparison){
    const row=$("scores").insertRow(),best=candidate.strategy===p.strategy;
    if(best)row.className="best";
    [candidate.strategy+(best?"　已选":""),...candidate.score.slice(0,4),candidate.score[4].toFixed(1)+" mm"].forEach(v=>row.insertCell().textContent=v)
 }
 $("board").hidden=false;$("receipt").hidden=!key;
 $("preset").value=o.reference.startsWith("demo-")?o.reference.slice(5):"";
 history.replaceState(null,"",key?"?plan="+key:location.pathname);
 reset();draw();
}
async function sample(){
 const id=$("preset").value||"mixed";
 const o=await api(id==="portal"?"gantry-sample":id==="general"?"distribution":"sample?count="+(id==="fleet"?500:100)+"&seed="+(id==="a100"?0:17));
 o.reference="demo-"+id;
 show(o,await api("preview",o));
}
let poll;
async function progress(){
 const id=key;
 if(!id)return;
 clearTimeout(poll);
 $("headset").hidden=!order.gantry;
 if(order.gantry){
  const link={mode:"dock",url:location.origin,id};
  $("headset").href="data:application/json;charset=utf-8,"+encodeURIComponent(JSON.stringify(link));
  $("headset").title="本机访问时需用 ADB 反向转发服务端口。上传前核对计划编号。";
 }
 $("manifest").href="/api/v2/plans/"+id+"/manifest.csv";$("key").textContent=id;
 $("receipt").hidden=false;
 let pending=true;
 try{
   const q=await api("plans/"+id+"/progress");
   if(key!==id)return;
   if(q.successor){
     const current=await api("plans/"+q.successor);
     if(key!==id)return;
     history.replaceState(null,"","?plan="+q.successor);
     show(current.order,current.result,q.successor);
     $("status").textContent="托位已调整，已同步新计划";
     await progress();
     return;
   }
   $("directRun").hidden=!q.direct;
   if(q.direct){
     const d=q.direct;
     $("directRun").textContent="直装仿真复核 · 第 "+d.truck+" 车　"+d.count+" 箱　"+d.columns+" 列　最高 "+d.layers+" 层　变更 "+d.modified+" 箱　原单未覆盖 "+d.remaining+" 箱　不计入整托验收";
   }
   pending=q.pending.length>0;
   $("runs").textContent="已验收 "+q.verified+" / "+q.count+" 箱　人工处理 "+q.manual.length+" 托　"+(pending?"待执行 "+q.pending[0]:q.manual.length?"待人工交接":"整单仿真完成");
 }catch{
   if(key===id)$("runs").textContent="连接中断，正在重试";
 }finally{
   if(key===id && pending){
     clearTimeout(poll);
     poll=setTimeout(progress,5000);
   }
 }
}
$("commit").onclick=guard(async()=>{
 key=(await api("confirm",order)).id;history.replaceState(null,"","?plan="+key);await progress()
});
$("refresh").onclick=guard(progress);
$("copy").onclick=guard(async()=>{await navigator.clipboard.writeText(key);$("status").textContent="已复制，可粘贴到机器人批量启动程序。"});
$("tray").onchange=()=>{selected=$("tray").value;draw()};
$("truck").onchange=()=>{truck=+$("truck").value;step=0;focus=false;draw()};
$("focus").onclick=()=>{focus=!focus;reset();draw()};
$("reset").onclick=()=>reset();$("view").onclick=()=>reset(true);
$("preset").onchange=guard(sample);
$("edit").onclick=()=>{
 if(!order)return;
 $("ref").value=order.reference;$("fixture").value=order.gantry?"2":+order.pallet.fixture;
 $("feedLane").value=order.feed_lane===undefined?"0":String(order.feed_lane);
 $("fixture").onchange=()=>{$("feedLane").hidden=$("gate").hidden=$("fixture").value!=="2"};
 $("gate").value=order.gantry?"keep":"normal";$("fixture").onchange();
 for(const [group,schema] of Object.entries(fields)){
   $(group).replaceChildren();
   for(const [prop,name] of Object.entries(schema)){
     const label=make("label",name),input=make("input","");
     input.type="number";input.min=prop.startsWith("gap")?0:1;
     input.id=group+"-"+prop;input.value=order[group][prop]??"";
     input.required=!prop.startsWith("door");input.placeholder="同车厢";
     label.append(input);$(group).append(label);
   }
 }
 $("csv").value=[header,...order.boxes.map(b=>keys.map(k=>typeof b[k]==="boolean"?+b[k]:b[k]).join(","))].join("\n");
 $("template").href="data:text/csv;charset=utf-8,%EF%BB%BF"+encodeURIComponent($("csv").value);
 $("error").textContent="";$("file").value="";$("config").showModal();
};
$("file").onchange=guard(async()=>{
 const file=$("file").files[0];if(!file)return;
 if(file.size>131072)throw Error("文件过大，限 128 KB");
 $("csv").value=new TextDecoder("utf-8",{fatal:true}).decode(await file.arrayBuffer())
});
$("close").onclick=()=>$("config").close();
$("form").onsubmit=e=>{
 e.preventDefault();guard(async()=>{
   const o={reference:$("ref").value,gantry:$("fixture").value==="2",pallet:{fixture:$("fixture").value==="1"},vehicle:{}};
   if(o.gantry){
     o.feed_lane=Number($("feedLane").value);
     const mode=$("gate").value;
     o.barriers=mode==="keep"?order.barriers:[{left:1480,right:1660,low:mode==="normal"?220:-900,high:mode==="closed"?1900:780}];
   }
   for(const [group,schema] of Object.entries(fields))for(const k in schema){
     const input=$(group+"-"+k);o[group][k]=input.value===""?null:+input.value;
   }
   const [head,...lines]=$("csv").value.trim().split(/\r?\n/);
   if(head!==header)throw Error("请使用下载的 CSV 表头与单位");
   const used=new Set();
   o.boxes=lines.map((s,i)=>{
     const a=s.split(",").map(x=>x.trim());
     if(a.length!==keys.length||!a[0]||a.slice(1).some(x=>!/^\d+$/.test(x))||a.slice(-2).some(x=>! /^[01]$/.test(x)))throw Error("第 "+(i+2)+" 行格式错误，尺寸与重量需为整数，开关填 0 或 1");
     if(used.has(a[0]))throw Error("第 "+(i+2)+" 行箱号重复");
     used.add(a[0]);
     return Object.fromEntries(keys.map((k,j)=>[k,j===0?a[j]:j>=7?!!+a[j]:+a[j]]))
   });
   const result=await api("preview",o);
   if(result.missing.length===o.boxes.length && result.missing.every(m=>m.reason.includes("龙门通道")))throw Error("载货路径封闭，允许的纸箱朝向均无法通过");
   show(o,result);$("preset").value="";$("config").close();
 })()
};
guard(async()=>{
 const id=new URLSearchParams(location.search).get("plan");
 if(!id)return sample();
 if(!/^[0-9a-f]{64}$/.test(id))throw Error("订单编号格式错误，请重新选择样例。");
 const r=await api("plans/"+id);show(r.order,r.result,id);await progress()
})();
