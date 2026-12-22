const canvas=document.querySelector("canvas"), c=canvas.getContext("2d");
const palette=["#238e82","#4983bf","#e59846","#8c72b8","#a45a51","#669643","#409cad"];
export const color=n=>palette[(n-1)%palette.length];
let yaw=.36, pitch=.53,zoom=1,state,drag,hits=[];
export function scene(record){state=record;paint();}
export function reset(top=false){yaw=top?0:.36;pitch=top?Math.PI/2:.53;zoom=1;paint();}
function paint(){
 if(!state)return;
 const {trays,order,selected,focus,step}=state;
 const v=order.vehicle,p=order.pallet;
 const list=focus?trays.filter(t=>t.id===selected):trays;
 const width=canvas.clientWidth,height=canvas.clientHeight;
 if(!width||!height)return;
 const ratio=Math.min(devicePixelRatio||1,2);
 canvas.width=width*ratio;canvas.height=height*ratio;c.scale(ratio,ratio);hits=[];
 const [L,W,H]=focus?[p.length,p.width,list[0]?.height||p.max_height]:[v.length,v.width,Math.min(v.height,Math.max(p.max_height,...list.map(t=>t.height)))];
 const u=Math.cos(yaw),s=Math.sin(yaw),a=Math.sin(pitch),b=Math.cos(pitch);
 const scale=zoom*Math.min((width-64)/(L*u+W*s),(height-96)/(a*(s*L+u*W)+b*H));
 function at(x,y,z){
   x-=L/2;y-=W/2;z-=H/2;
   return [width/2+scale*(x*u-y*s),height/2+scale*(a*(x*s+y*u)-z*b)];
 }
 function shape(points,fill,stroke="#ffffff88",w=.8,close=true){
   const path=new Path2D();
   for(const [x,y] of points.map(q=>at(...q)))path.lineTo(x,y);
   if(close)path.closePath();
   if(fill){c.fillStyle=fill;c.fill(path)}
   if(stroke){c.lineWidth=w;c.strokeStyle=stroke;c.stroke(path)}
   return path;
 }
 const flat=(x,y,z,l,d)=>[[x,y,z],[x+l,y,z],[x+l,y+d,z],[x,y+d,z]];
 function text(label,x,y,col,size=12){
   c.font="bold "+size+"px Microsoft YaHei, sans-serif";c.fillStyle=col;c.textAlign="center";c.fillText(label,x,y);
 }
 function prism(x,y,z,l,d,h,tint,active,id,label){
   const bottom=flat(x,y,z,l,d),top=flat(x,y,z+h,l,d);
   const line=active?"#f9cb53":"#ffffffbd";
   for(const [i,j,shade] of [[1,2,"#07273350"],[2,3,"#0a27372b"]]){
     const pts=[bottom[i],bottom[j],top[j],top[i]];
     shape(pts,tint,null);hits.push([shape(pts,shade,line,active?1.8:.75),id]);
   }
   hits.push([shape(top,tint,line,active?1.8:.85),id]);
   if(!label)return;
   shape(flat(x+.43*l,y,z+h,l*.14,d),"#ffffff32",null);
   if(l*scale>65&&d*scale>62){
     const [px,py]=at(x+l*.5,y+d*.5,z+h);
     text(label,px,py+4,"white",Math.min(14,Math.floor(l*scale/label.length*1.5)));
   }
 }
 if(!focus){
   shape(flat(0,0,0,L,W),"#c4d3dc","#748c9a",1.6);
   for(let i=1;i<10;i++)shape([[i*L/10,0,0],[i*L/10,W,0]],null,"#f7fafc",1,false);
   shape([[L,0,0],[L,W,0]],null,"#df703b",5,false);
   const [tx,ty]=at(L,W/2,0);
   text("尾门",Math.min(tx+28,width-20),ty+14,"#a14921");
 }
 for(const t of [...list].sort((l,r)=>l.x-r.x||l.y-r.y)){
    const x=focus?0:t.x,y=focus?0:t.y,active=t.id===selected;
    prism(x,y,0,p.length,p.width,p.deck,"#a68761",active,t.id);
    for(const i of [...t.items].sort((l,r)=>l.z-r.z||l.x-r.x||l.y-r.y)){
      prism(x+i.x,y+i.y,i.z,i.length,i.width,i.height,color(t.stop),active,t.id,i.code);
    }
 }
 if(!focus&&step.center){
    const [x,y]=at(step.center[0],step.center[1],H+12/scale);
    c.fillStyle="#102d40";c.beginPath();c.arc(x,y,8,0,Math.PI*2);c.fill();
    c.strokeStyle="white";c.lineWidth=2;c.stroke();
    c.fillStyle="#fff";c.fillRect(x-4,y-1,8,2);c.fillRect(x-1,y-4,2,8);
    text("余货重心投影",x,y-15,"#13374a");
 }
 if(!list.length)text("本车已卸空",width/2,height/2,"#254553",20);
}
canvas.onpointerdown=e=>{drag=[e.clientX,e.clientY,yaw,pitch];canvas.setPointerCapture(e.pointerId)};
canvas.onpointermove=e=>{
 if(!drag)return;
 yaw=Math.max(0,Math.min(1.52,drag[2]+.005*(e.clientX-drag[0])));
 pitch=Math.max(.18,Math.min(Math.PI/2,drag[3]+.006*(e.clientY-drag[1])));
 paint();
};
canvas.onpointerup=e=>{
 if(!drag||Math.hypot(e.clientX-drag[0],e.clientY-drag[1])>5)return;
 const x=e.offsetX*canvas.width/canvas.clientWidth,y=e.offsetY*canvas.height/canvas.clientHeight;
 for(let k=hits.length-1;k>=0;k--)if(c.isPointInPath(hits[k][0],x,y)){state.pick(hits[k][1]);break;}
};
canvas.onlostpointercapture=()=>drag=null;
canvas.onwheel=e=>{e.preventDefault();zoom=Math.max(.7,Math.min(2.4,zoom*Math.exp(-e.deltaY*.001)));paint()};
new ResizeObserver(paint).observe(canvas);
