const {chromium}=require('playwright')
const assert=require('node:assert/strict')
const {spawn}=require('node:child_process')
const server=spawn(process.env.PYTHON||'python',['-m','uvicorn','app.main:app','--port','18785'],{windowsHide:true,stdio:'inherit'})
;(async()=>{
 let browser
 try {
  browser=await chromium.launch({headless:true,executablePath:process.env.CHROME})
  const page=await browser.newPage({viewport:{width:1440,height:966}})
  const errors=[]
  page.on('pageerror',e=>errors.push(e.message))
  for(let i=0;i<50;i++){
    if(await fetch('http://127.0.0.1:18785/api/v2/episodes').then(r=>r.ok).catch(()=>false))break
    await new Promise(r=>setTimeout(r,250))
  }
  await page.goto('http://127.0.0.1:18785/')
  await page.selectOption('#kind','correct')
  await page.waitForFunction(()=>document.querySelector('#heading').innerText.includes('失败纠正'))
  await page.waitForFunction(()=>document.querySelector('#overview').readyState>=2)
  await page.locator('#events button').first().click()
  assert.match(await page.innerText('#state'),/ALIGN_CUP/)
  await page.click('#play')
  await page.waitForFunction(()=>document.querySelector('#overview').currentTime>3.5)
  await page.click('#play')
  await page.locator('#events button').first().click()
  await page.waitForFunction(()=>[...document.querySelectorAll('video')].every(v=>!v.seeking&&v.readyState>=2))
  await page.screenshot({path:'local-data/studio.png',fullPage:true})
  await page.click('#geometry summary')
  if(process.env.ZHIZAI_TEST_REVIEWS==='1'){
    await page.fill('[name="reviewer"]','qa')
    await page.fill('[name="reason"]','检查拒抓')
    await page.fill('[name="start"]','90')
    await page.fill('[name="end"]','91')
    await page.click('#review button')
    await page.waitForFunction(()=>document.querySelector('#verdict').innerText.includes('检查拒抓'))
    await page.click('#revisions summary')
    await page.locator('#decisions button').first().click()
    assert.equal(await page.inputValue('#seek'),'90')
  }
  await page.locator('#orbit').press('ArrowRight')
  await page.click('#create')
  await page.selectOption('#taskKind','orient')
  assert.equal(await page.inputValue('#yaw'),'30')
  await page.click('#cancel')
  await page.setViewportSize({width:390,height:840})
  assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth))
  assert.deepEqual(errors,[])
  console.log('STUDIO_BROWSER_OK')
 }finally{if(browser)await browser.close();server.kill()}
})().catch(e=>{console.error(e);process.exitCode=1})
