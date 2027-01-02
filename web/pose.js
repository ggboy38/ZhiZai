// State viewer uses Unity's base axes, quaternion order and link lengths.
function drawPose(state,task,azimuth){
  const canvas=document.getElementById('pose')
  const c=canvas.getContext('2d')
  const add=(a,b)=>a.map((v,i)=>v+b[i])
  const mul=([x,y,z,w],[i,j,k,s])=>[w*i+x*s+y*k-z*j,w*j+y*s+z*i-x*k,w*k+z*s+x*j-y*i,w*s-x*i-y*j-z*k]
  function rot(q,v){return mul(mul(q,[...v,0]),[-q[0],-q[1],-q[2],q[3]]).slice(0,3)}
  const cos=Math.cos(azimuth),sin=Math.sin(azimuth)
  function project([x,y,z]){
    z-=.35
    return [400+510*(x*cos+z*sin),250-510*(.83*y+.49*(z*cos-x*sin))]
  }
  function line(a,b,color,w){
    c.beginPath();c.strokeStyle=color;c.lineWidth=w
    c.moveTo(...project(a));c.lineTo(...project(b));c.stroke()
  }
  function box(p,q,d,color){
    const points=Array.from({length:8},(_,i)=>add(p,rot(q,d.map((v,j)=>(i&(1<<j)?1:-1)*v*.5))))
    points.forEach((pt,i)=>[1,2,4].forEach(k=>{if(!(i&k))line(pt,points[i+k],color,2)}))
  }
  c.fillStyle='#f4f7fc';c.fillRect(0,0,800,350)
  c.lineCap='round'
  for(let i=-6;i<=6;i++){
    line([i*.1,0,0],[i*.1,0,.7],'#d4dfed',1)
    if(i>=0)line([-.6,0,i*.1],[.6,0,i*.1],'#d4dfed',1)
  }
  const id=[0,0,0,1]
  if(task.barrier)box([0,.12,.4],id,[.04,.24,.2],'#c75038')
  const a=task.yaw*Math.PI/360
  box([.325,task.size[1]/2,.42],[0,Math.sin(a),0,Math.cos(a)],task.size,'#92a9c8')
  let q=id,p=[0,0,0]
  const axes=[[0,1,0],[-1,0,0],[-1,0,0],[-1,0,0],[0,1,0],[0,0,1]]
  const links=[[0,.23,0],[0,0,.43],[0,0,.4],[0,0,0],[0,0,0],[0,-.12,0]]
  state.q.forEach((v,i)=>{
    q=mul(q,[...axes[i].map(k=>k*Math.sin(v/2)),Math.cos(v/2)])
    const end=add(p,rot(q,links[i]))
    line(p,end,'#223852',i===5?8:20)
    line(p,end,i===5?'#4b92b9':'#fc8526',i===5?4:13)
    c.beginPath();c.arc(...project(p),8,0,2*Math.PI);c.fillStyle='#293e59';c.fill()
    p=end
  })
  box(state.cargo.slice(0,3),state.cargo.slice(3),task.size,state.held?'#007d6a':'#155bd8')
  c.fillStyle='#124ed2';c.beginPath();c.arc(...project(p),5,0,2*Math.PI);c.fill()
}
