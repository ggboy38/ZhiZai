const canvas = document.querySelector("canvas");
const ctx = canvas.getContext("2d");
let yaw = -0.44, pitch = 0.55, zoom = 1, current, anchor;
export const colors = ["#047e78", "#c66a20", "#4566b4", "#89569e", "#65753a"];

export function render(order, plan, step) {
  current = {order, plan, step};
  paint();
}

function paint(){
  if (!current) return;
  const {order,plan,step} = current;
  const {width:w,height:h} = canvas.getBoundingClientRect();
  const dpr = window.devicePixelRatio || 1;
  canvas.width = w*dpr;
  canvas.height = h*dpr;
  ctx.scale(dpr,dpr);
  const c=Math.cos(yaw), s=Math.sin(yaw), a=Math.sin(pitch), b=Math.cos(pitch);
  const L=order.length, W=order.width, H=order.height;
  const scale = zoom*Math.min((w-70)/(Math.abs(c)*L+Math.abs(s)*W),
    (h-94)/(a*(Math.abs(s)*L+Math.abs(c)*W)+b*H));
  function project([x,y,z]){
    x-=L/2; y-=W/2; z-=H/2;
    return [w/2+scale*(c*x-s*y),h/2+scale*(a*(s*x+c*y)-b*z)];
  }
  function path(points, fill, stroke, size=1){
    ctx.beginPath();
    points.map(project).forEach(([x,y])=>ctx.lineTo(x,y));
    if(fill){ctx.closePath();ctx.fillStyle=fill;ctx.fill();}
    if(stroke){ctx.strokeStyle=stroke;ctx.lineWidth=size;ctx.stroke();}
  }
  function label(text,position,color,size=13){
    const [x,y]=project(position);
    ctx.fillStyle=color;
    ctx.font="bold "+size+"px Microsoft YaHei, sans-serif";
    ctx.textAlign="center";
    ctx.fillText(text,x,y+4);
  }
  const floor = [[0,0,0],[L,0,0],[L,W,0],[0,W,0]];
  path(floor,"#c2d0d8","#78909d");
  for(let x=0;x<L;x+=25) path([[x,0,0],[x,W,0]],null,"#dce5ea");
  for(let i=1;i<order.lanes;i++){
    const y=W*i/order.lanes;
    path([[0,y,0],[L,y,0]],null,"white",3);
  }
  path([[L,0,0],[L,W,0]],null,"#e57425",5);
  const visible=new Set(plan.boxes.map(box=>box.code));
  for (const e of plan.events.slice(0,step)){
    if(e.action==="放回") visible.add(e.code);
    else visible.delete(e.code);
  }
  const next=plan.events[step];
  const boxes=plan.boxes.filter(box=>visible.has(box.code));
  boxes.sort((u,v)=>(s>=0?u.x-v.x:v.x-u.x) * (u.lane===v.lane?1:0) ||
    (c>=0?u.lane-v.lane:v.lane-u.lane));
  for(const box of boxes){
    const {x,width,length,height,code,lane,stop}=box;
    const y=(lane-.5)*W/order.lanes-width/2;
    const bottom=[[x,y,0],[x+length,y,0],[x+length,y+width,0],[x,y+width,0]];
    const top=bottom.map(([u,v])=>[u,v,height]);
    const color=colors[(stop-1)%colors.length];
    const active=next?.code===code;
    const border=active?"#ffdc66":"#ffffffcc";
    const face=(i,j)=>[bottom[i],bottom[j],top[j],top[i]];
    for(const [i,j,tint] of [[s>=0?1:3,s>=0?2:0,"#071f383f"],[c>=0?2:0,c>=0?3:1,"#101f301a"]]){
      path(face(i,j),color);
      path(face(i,j),tint,border,active?3:1);
    }
    path(top,color,border,active?3:1);
    path(top,"#ffffff17");
    if(length*scale>18) label(code,[x+length/2,y+width/2,height],"white",Math.min(16,Math.max(9,length*scale/(code.length+1))));
  }
  ctx.setLineDash([5,5]);
  for(const pt of floor) path([pt,[pt[0],pt[1],H]],null,"#48647475");
  const roof=floor.map(([x,y])=>[x,y,H]);
  path([...roof,roof[0]],null,"#48647475");
  ctx.setLineDash([]);
  const [tx,ty]=project([L,W/2,0]);
  const tagX=Math.max(23,Math.min(w-23,tx+32*c));
  const tagY=Math.max(15,Math.min(h-15,ty+32*s));
  ctx.fillStyle="#91400c";
  ctx.fillRect(tagX-22,tagY-12,44,24);
  ctx.fillStyle="white";
  ctx.font="bold 12px Microsoft YaHei, sans-serif";
  ctx.textAlign="center";
  ctx.fillText("尾门",tagX,tagY+4);
}
canvas.onpointerdown=e=>{
  anchor=[e.clientX,e.clientY,yaw,pitch];
  canvas.setPointerCapture(e.pointerId);
};
canvas.onpointermove=e=>{
  if(!anchor)return;
  yaw=anchor[2]+(e.clientX-anchor[0])*.008;
  pitch=Math.max(.15,Math.min(Math.PI/2,anchor[3]+(e.clientY-anchor[1])*.008));
  paint();
};
canvas.onlostpointercapture=()=>{anchor=null;};
canvas.onwheel=e=>{
  e.preventDefault();
  zoom=Math.min(2.3,Math.max(.6,zoom*Math.exp(-e.deltaY*.001)));
  paint();
};
document.querySelector("#view").onclick=()=>{yaw=0;pitch=Math.PI/2;zoom=1;paint();};
document.querySelector("#reset").onclick=()=>{yaw=-.44;pitch=.55;zoom=1;paint();};
new ResizeObserver(paint).observe(canvas);
