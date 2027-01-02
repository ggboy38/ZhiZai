const $=id=>document.getElementById(id)
const names={pick:'基础取放',orient:'定向放置',avoid:'障碍绕行',correct:'失败纠正',success:'直接成功',corrected:'纠正后成功',aborted:'主动中止',failed:'任务失败',script:'脚本验证',desktop:'桌面',pico:'PICO',pass:'通过',pending:'待审核',return:'退回',isolate:'隔离',hold:'保持',move:'移动',close:'吸取',open:'释放',human:'人工',assist:'辅助'}
for(const id of ['kind','taskKind','outcome']){
  for(const key of id==='outcome'?['success','corrected','failed','aborted']:['pick','orient','avoid','correct']){
    $(id).add(new Option(names[key],key))
  }
}
let queryVersion=0,offset=0, selected, clip, playing=false, frame=0, token=0, snapshot
const media=[$('overview'),$('wrist')]
async function api(path,body){
  const response=await fetch('/api/v2/'+path,body?{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(body)}:{})
  const data=await response.json()
  if(!response.ok)throw Error(typeof data.detail==='string'?data.detail:'请核对输入参数')
  return data
}
window.addEventListener('unhandledrejection',e=>{$('message').textContent=e.reason.message})
function stop(){playing=false;$('play').textContent='播放';media.forEach(v=>v.pause())}
function draw(i,sync=true){
  frame=Math.max(0,Math.min(clip.frames.length-1,i))
  const f=clip.frames[frame]
  if($('geometry').open)drawPose(frame===0?clip.initial:clip.frames[frame-1].after,clip.task,+$('orbit').value*Math.PI/180)
  $('seek').value=frame
  $('clock').textContent=(frame/30).toFixed(2)+' s · '+frame
  if(sync&&selected.media)media.forEach(v=>v.currentTime=frame/30)
  $('state').textContent=names[f.owner]+' · '+names[f.op]+'　'+(f.fault||'已执行')+'　动作后'+(f.after.held?'持物':'空载')+'　J1–J6（°） '+f.after.q.map(x=>(x*180/Math.PI).toFixed(1)).join(' / ')
  $('state').className=f.fault?'bad':''
  const ctx=$('plot').getContext('2d')
  ctx.putImageData(snapshot,0,0)
  ctx.fillStyle='#15243e';ctx.fillRect(frame*900/clip.frames.length,0,2,116)
}
function seek(i){stop();draw(i)}
function plot(){
  const c=$('plot').getContext('2d')
  c.clearRect(0,0,900,116)
  ;['#0557ef','#079599','#e87121','#7653bc','#d83b70','#8595ae'].forEach((color,j)=>{
    c.beginPath();c.strokeStyle=color;c.lineWidth=2
    clip.frames.forEach((f,i)=>c.lineTo(900*i/clip.frames.length,58-17*f.after.q[j]))
    c.stroke()
  })
  snapshot=c.getImageData(0,0,900,116)
}
$('play').onclick=async()=>{
  if(playing){stop();return}
  if(frame===clip.frames.length-1)draw(0)
  playing=true;$('play').textContent='暂停'
  const rate=+$('speed').value
  if(selected.media){
    media.forEach(v=>v.playbackRate=rate)
    try{await Promise.all(media.map(v=>v.play()))}catch(e){stop();throw e}
  }
  const start=performance.now(),initial=frame,t=token
  function tick(){
    if(!playing||token!==t)return
    const pos=selected.media?media[0].currentTime*30:initial+(performance.now()-start)*.03*rate
    if(selected.media&&Math.abs(media[0].currentTime-media[1].currentTime)>.05)media[1].currentTime=media[0].currentTime
    draw(Math.floor(pos),false)
    if(frame>=clip.frames.length-1)stop();else requestAnimationFrame(tick)
  }
  tick()
}
$('geometry').ontoggle=$('orbit').oninput=()=>{if(clip&&clip.frames.length)draw(frame,false)}
$('speed').onchange=stop
$('seek').oninput=e=>seek(+e.target.value)
$('back').onclick=()=>seek(frame-1)
$('forward').onclick=()=>seek(frame+1)
async function openRow(row){
  const t=++token
  stop()
  $('panel').hidden=$('reviewBox').hidden=true
  const path='episodes/'+row.id
  const [data,reviews]=await Promise.all([api(path),api(path+'/reviews')])
  if(t!==token)return
  if(reviews.length)row.review=reviews[0]
  selected=row;clip=data
  $('revisions').open=false
  $('revisions').hidden=!reviews.length
  $('decisions').replaceChildren()
  for(const r of reviews){
    const line=document.createElement('p')
    line.textContent=['第 '+r.revision+' 次',r.reviewer,names[r.decision],r.reason].join(' · ')
    if(row.count){
      const step=document.createElement('button')
      step.textContent='查看第 '+r.start+' 至 '+((r.end??row.count)-1)+' 步'
      step.onclick=()=>{seek(r.start);$('screens').scrollIntoView({block:'center'})}
      line.append(step)
    }
    $('decisions').append(line)
  }
  $('review').elements.reason.value=''
  $('review').elements.decision.value='return'
  document.querySelectorAll('#list button').forEach(b=>b.classList.toggle('selected',b.dataset.id===row.id))
  $('heading').textContent=names[row.kind]+'　/　'+names[row.outcome]
  $('info').textContent=[row.model,row.actor,names[row.source],row.count+' 步',row.media?'双视角 · 离线生成':'等待渲染',...row.issues].join('　')
  $('verdict').textContent=[names[row.review.decision],row.review.reviewer,row.review.reason].filter(Boolean).join(' · ')
  $('reviewBox').hidden=false
  $('review').elements.end.value=row.count
  $('review').elements.start.value=0
  $('download').href='/api/v2/episodes/'+row.id
  $('download').download=row.id+'.json'
  if(!row.count)return
  $('screens').hidden=!row.media
  for(const v of media){v.removeAttribute('src');if(row.media)v.src='/api/v2/episodes/'+row.id+'/media/'+v.id}
  $('panel').hidden=false
  $('events').replaceChildren()
  function event(i,label){
    const b=document.createElement('button');b.textContent=(i/30).toFixed(2)+'s '+label
    b.onclick=()=>seek(i);$('events').append(b)
  }
  clip.frames.forEach((f,i)=>{if(f.fault||['open','close'].includes(f.op))event(i,names[f.op]+' '+f.fault)})
  clip.events.forEach(e=>event(e.step,names[e.name]||e.name))
  $('seek').max=clip.frames.length-1
  plot();draw(0)
}
async function refresh(id){
  const version=++queryVersion
  const query=new URLSearchParams({offset,limit:8})
  for(const k of ['kind','outcome','source','actor'])query.set(k,$(k).value)
  const r=await api('episodes?'+query)
  if(version!==queryVersion)return
  $('total').textContent=r.total
  $('summary').textContent='当前筛选　'+r.total+' 条记录　 /　人工审核通过 '+r.qualified+' 条，导出后核验'
  $('list').replaceChildren()
  for(const d of r.items){
    const b=document.createElement('button');b.dataset.id=d.id
    b.textContent=names[d.kind]+'　'+names[d.outcome]
    const span=document.createElement('span')
    span.textContent=names[d.source]+' · '+d.id.slice(0,8)+' · '+names[d.review.decision]
    b.append(span);b.onclick=()=>openRow(d);$('list').append(b)
  }
  $('prev').disabled=!offset;$('next').disabled=offset+8>=r.total;$('page').textContent=1+offset/8
  if(r.items.length)await openRow(r.items.find(x=>x.id===id)||r.items[0])
  else{token++;stop();$('heading').textContent='暂无采集记录';$('info').textContent='发布任务后，在工作站选择 FETCH 并开始录制。';$('panel').hidden=$('reviewBox').hidden=true}
}
for(const k of ['kind','outcome','source','actor'])$(k).onchange=()=>{offset=0;refresh()}
$('prev').onclick=()=>{offset-=8;refresh()}
$('next').onclick=()=>{offset+=8;refresh()}
$('refresh').onclick=()=>refresh(selected?.id)
$('review').onsubmit=async e=>{
  e.preventDefault()
  const body=Object.fromEntries(new FormData(e.target))
  body.start=+body.start;body.end=+body.end;body.revision=selected.review.revision
  const id=selected.id
  await api('episodes/'+id+'/reviews',body)
  if(selected.id!==id)return
  $('message').textContent='质检已保存';await refresh(selected.id)
}
$('create').onclick=()=>$('dialog').showModal()
$('cancel').onclick=()=>$('dialog').close()
$('taskKind').onchange=()=>$('yaw').value=$('taskKind').value==='orient'?30:0
$('task').onsubmit=async e=>{
  e.preventDefault()
  const body=Object.fromEntries(new FormData(e.target))
  for(const k of ['x','z','yaw'])body[k]=+body[k]
  $('dialog').close()
  const task=await api('tasks',body)
  $('message').textContent='已发布 '+names[task.kind]+' · '+task.id.slice(0,8)+'，请在工作站选择 FETCH'
}
refresh()

async function watch(id){
  const r=await api('jobs/'+id)
  const label=$('progress')
  if(r.status==='running'){
    label.textContent='处理中 · '+id.slice(0,8)
    setTimeout(()=>watch(id),2500)
  }else if(r.status==='failed'){
    label.textContent='处理失败，请检查 local-data/studio/jobs/'+id+' 下的日志'
  }else if(r.download){
    const a=document.createElement('a')
    a.href='/api/v2/jobs/'+id+'/download'
    a.textContent='读回校验通过 · 下载双格式数据包'
    label.replaceChildren(a)
  }else{label.textContent='画面校验完成';refresh(selected?.id)}
}
async function run(action,category='accepted'){
  $('message').textContent=''
  const r=await api('jobs',{action,category})
  localStorage.setItem('job',r.id)
  await watch(r.id)
}
$('exports').onclick=()=>$('exportBox').showModal()
$('cancelExport').onclick=()=>$('exportBox').close()
$('render').onclick=()=>run('render')
$('beginExport').onclick=()=>{
  $('exportBox').close()
  const cat=$('category').value
  return cat==='fixtures'?run('fixtures'):run('export',cat)
}
if(localStorage.getItem('job'))watch(localStorage.getItem('job'))
