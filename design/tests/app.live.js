const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
const {livePage}=require('./live-layout')
const {tiles,mapReady}=require('./tiles')
const app='http://127.0.0.1:53217'
const mockup=pathToFileURL(resolve('../index.html')).href
const sections=[['I dag','/','Godmorgen, Hildur','today'],['Alfred','/alfred','Alfred','alfred'],['Kalender','/kalender','Kalender','calendar'],['Aula','/aula','Aula','aula-empty'],['Økonomi','/konti','Konti','accounts-empty'],
 ['Træning','/traening','Træning','training'],['Bil','/bil','Bil','car'],['Økonomi','/kvitteringer','Kvitteringer','receipts-empty'],
 ['Indstillinger','/indstillinger','Indstillinger','settings']]
// Names, appointments, amounts and places that exist only as examples in the mockup.
const demo=/Alex|Torvehall|Familiemiddag|Styrketræning|Østerbro|Lyngby|København|Frederiksberg|8\.460|15\.000|6\.540|72,5|14,2|112,6|Netto|Matas|REMA|Eksempeldata|Fiktive|Demo/

// The Bil page has a map. Its tiles are answered locally.
test.beforeEach(async({page})=>{await tiles(page)})

const menu=page=>page.locator('aside nav > *').evaluateAll(all=>all.map(e=>[e.getAttribute('aria-label'),e.querySelector('svg').innerHTML.replace(/\s*\/?>(<\/\w+>)?/g,'>')]))
// The heading and date line are as wide as their text, which differs, so only their left edge counts.
const look=(page,selector)=>page.locator(selector).evaluateAll((all,text)=>all.filter(e=>e.offsetParent!==null||getComputedStyle(e).position==='fixed').map(e=>{
 const s=getComputedStyle(e), box=e.getBoundingClientRect()
 return [Math.round(box.x),text?0:Math.round(box.width),s.fontSize,s.fontWeight,s.color,s.backgroundColor,s.borderRadius,s.padding]
}),selector.startsWith('.title')||selector==='article h2')
const compare=async(page,prepare,selectors)=>{
 const seen={}
 for(const [name,address] of [['mockup',mockup],['app',app]]){
  await page.goto(address==='' ? app : address)
  await prepare(page,name)
  seen[name]={}
  for(const selector of selectors) seen[name][selector]=await look(page,selector)
 }
 for(const selector of selectors){
  expect(seen.mockup[selector].length,selector).toBeGreaterThan(0)
  expect(seen.app[selector],selector).toEqual(seen.mockup[selector])
 }
}

test('the menu is the mockup menu on every section',async({page})=>{
 await page.goto(mockup)
 const wanted=await menu(page)
 for(const [name,path,heading] of sections){
  await page.goto(app+path)
  expect(await menu(page),path).toEqual(wanted)
  await expect(page.getByRole('heading',{level:1,name:heading,exact:true})).toBeVisible()
  await livePage(page,name)
 }
})

test('menu button, pin, keyboard and Escape behave as in the mockup',async({page})=>{
 await page.goto(app)
 const rail=page.locator('aside'), button=page.getByRole('button',{name:'Vis eller skjul menu'})
 // A mouse click would first hover the rail open, so the button's own action is sent alone, as a tap does.
 await button.dispatchEvent('click')
 await expect(button).toHaveAttribute('aria-expanded','true')
 await page.keyboard.press('Escape')
 await expect(button).toHaveAttribute('aria-expanded','false')
 // Keyboard focus opens the rail, and Escape closes it again.
 await page.reload()
 await page.keyboard.press('Tab')
 await expect(rail).toHaveClass('open')
 await page.keyboard.press('Escape')
 await expect(rail).not.toHaveClass('open')
 await button.press('Enter')
 await expect(rail).toHaveClass('open')
 await page.getByRole('button',{name:'Fastgør menu'}).click()
 await page.goto(app+'/bil')
 await expect(page.getByRole('button',{name:'Frigør menu'})).toHaveAttribute('aria-pressed','true')
 await page.getByRole('link',{name:'Kalender',exact:true}).click()
 await expect(page).toHaveURL(app+'/kalender')
})

test('frame, cards and settings have the mockup measures and colours',async({page})=>{
 await compare(page,async()=>{},['aside','main','.title h1','.title small:first-child','section','article','article h2','article strong','article details'])
 await compare(page,async(page,name)=>{
  await page.getByRole(name==='app'?'link':'button',{name:'Indstillinger',exact:true}).click()
  // One settings card is shown at a time.
  await page.getByRole('link',{name:'Google Drev',exact:true}).click()
 },
  ['.title h1','#settings h2','#settings label','#folder'])
})

test('Indstillinger shows one panel at a time, each as wide as the others',async({page})=>{
 await page.goto(app+'/indstillinger')
 const items=[['Generelt','#budget-settings'],['Aula','#aula-settings'],['Bank','#bank-settings'],['Google Drev','#settings'],['Google Kalender','#calendar-settings']]
 await expect(page.getByRole('navigation',{name:'Indstillinger'}).getByRole('link')).toHaveText(items.map(item=>item[0]))
 await expect(page).toHaveURL(app+'/indstillinger#indstillinger-generelt')
 const widths=[]
 for(const [name,panel] of items){
  await page.getByRole('navigation',{name:'Indstillinger'}).getByRole('link',{name,exact:true}).click()
  await expect(page.locator(panel)).toBeVisible()
  await expect(page.locator('#settings-content > :visible')).toHaveCount(1)
  widths.push((await page.locator(panel).boundingBox()).width)
  expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth)).toBeLessThanOrEqual(0)
 }
 expect(Math.max(...widths)-Math.min(...widths)).toBeLessThanOrEqual(1)
 await expect(page.locator('#google-drev-expiry')).toContainText('Ingen udløbsdato')
 // Nothing is connected, so there is no other expiry to tell.
 await expect(page.locator('.expiry')).toHaveCount(1)
})

test('the menu in Indstillinger is arranged and kept by the app',async({page})=>{
 const menu=page.getByRole('navigation',{name:'Indstillinger'}).getByRole('link')
 const alphabetical=['Generelt','Aula','Bank','Google Drev','Google Kalender']
 await page.goto(app+'/indstillinger#indstillinger-generelt')
 const saved=()=>page.waitForResponse(response=>response.url().endsWith('/indstillinger/menu')&&response.status()===204)
 let answer=saved()
 await page.getByLabel('Egen rækkefølge').check()
 await answer
 answer=saved()
 await page.getByRole('button',{name:'Flyt Bank op'}).click()
 await answer
 await page.reload()
 await expect(menu).toHaveText(['Generelt','Bank','Aula','Google Drev','Google Kalender'])
 // Back as it was, so the next run starts from the same order.
 answer=saved()
 await page.getByRole('button',{name:'Flyt Bank ned'}).click()
 await answer
 answer=saved()
 await page.getByLabel('Alfabetisk, med Generelt øverst').check()
 await answer
 await page.reload()
 await expect(menu).toHaveText(alphabetical)
})

test('the mockup and the app greet the owner by first name, also after a visit to another section',async({page})=>{
 for(const [address,role] of [[mockup,'button'],[app,'link']]){
  await page.goto(address)
  const greeting=page.getByRole('heading',{level:1,name:'Godmorgen, Hildur',exact:true})
  await expect(greeting).toBeVisible()
  await page.getByRole(role,{name:'Træning',exact:true}).click()
  await page.getByRole(role,{name:'I dag',exact:true}).click()
  await expect(greeting).toBeVisible()
 }
})

test('nothing shows example data and undeveloped controls do nothing',async({page})=>{
 for(const [,path] of sections){
  await page.goto(app+path)
  expect(await page.getByRole('main').innerText(),path).not.toMatch(demo)
 }
 await page.goto(app)
 await expect(page.getByRole('article')).toHaveCount(4)
 for(const card of await page.getByRole('article').all()){
  // No figure in a value: the dates and the month are real.
  const values=await card.locator('strong, .item').allInnerTexts()
  expect(values.join(' ')).not.toMatch(/\d/)
 }
 await expect(page.locator('article svg path, article svg circle, .bars i')).toHaveCount(0)
 await page.getByRole('article').filter({hasText:'Bænkpres'}).getByRole('link',{name:'Træning ↗'}).click()
 await expect(page.getByRole('heading',{level:1,name:'Træning'})).toBeVisible()
 await expect(page.getByText('Ingen træningspas endnu.')).toBeVisible()
 await page.goto(app+'/konti')
 await expect(page.getByRole('button',{name:/Opdater konti fra banken/})).toBeDisabled()
 await expect(page.getByRole('button',{name:'Gruppér'})).toBeDisabled()
 await expect(page.getByRole('button',{name:'Forbind via Enable Banking'})).toHaveCount(0)
 await page.getByRole('link',{name:'Tilslut din bank i Indstillinger'}).click()
 await expect(page).toHaveURL(app+'/indstillinger#bank-settings')
 await expect(page.getByRole('button',{name:'Forbind via Enable Banking'})).toBeVisible()
 // No Drive is connected here, so there is nothing to choose between.
 await page.getByRole('link',{name:'Google Drev',exact:true}).click()
 await expect(page.getByLabel('Mappe med kvitteringer')).toBeDisabled()
})

const economy=['Konti','Analyse','Budget','Budget status','Kvitteringer','Uidentificerede billeder']
const bar=page=>page.getByRole('tablist',{name:'Økonomi'})
const chosen=async(page,name,address)=>{
 await expect(page).toHaveURL(app+address)
 await expect(page.getByRole('heading',{level:1})).toHaveText(name)
 await expect(bar(page).getByRole('tab',{selected:true})).toHaveCount(1)
 await expect(bar(page).getByRole('tab',{selected:true})).toHaveText(new RegExp('^'+name))
 await expect(page.getByRole('navigation',{name:'Hovedmenu'}).getByRole('link',{name:'Økonomi'})).toHaveAttribute('aria-current','page')
}
const pages=[['Konti','/konti'],['Analyse','/konti#analyse'],['Budget','/konti#budget'],['Budget status','/konti#budgetstatus'],
 ['Kvitteringer','/kvitteringer'],['Uidentificerede billeder','/kvitteringer/uidentificerede']]

test('Økonomi holds six tabs, and each leads to its page from any other',async({page})=>{
 await page.goto(app+'/konti')
 await expect(page.getByRole('navigation',{name:'Hovedmenu'}).getByRole('link',{name:'Kvitteringer'})).toHaveCount(0)
 for(const from of [0,4]){
  await page.goto(app+pages[from][1])
  await expect(bar(page).getByRole('tab')).toHaveText([...economy.slice(0,5),/^Uidentificerede billeder ?\d*$/])
  for(const [name,address] of [...pages.slice(from+1),...pages.slice(0,from+1)]){
   await bar(page).getByRole('tab',{name:new RegExp('^'+name+(name==='Budget'?'$':''))}).click()
   await chosen(page,name,address)
  }
 }
 // An old address still opens its tab.
 await page.goto(app+'/live/receipts/unidentified')
 await chosen(page,'Uidentificerede billeder','/kvitteringer/uidentificerede')
})

test('the arrow keys run through all six, and another page opens only when asked for',async({page})=>{
 await page.goto(app+'/konti')
 const tab=name=>bar(page).getByRole('tab',{name,exact:true})
 await tab('Konti').focus()
 await page.keyboard.press('End')
 await expect(bar(page).getByRole('tab',{name:/^Uidentificerede/})).toBeFocused()
 await page.keyboard.press('ArrowLeft')
 await expect(tab('Kvitteringer')).toBeFocused()
 await expect(page).toHaveURL(app+'/konti')
 await page.keyboard.press('Enter')
 await chosen(page,'Kvitteringer','/kvitteringer')
 await tab('Kvitteringer').focus()
 await page.keyboard.press('ArrowLeft')
 await expect(tab('Budget status')).toBeFocused()
 await page.keyboard.press('Space')
 await chosen(page,'Budget status','/konti#budgetstatus')
})

test('all six tabs fit the window',async({page})=>{
 for(const [,address] of [pages[0],pages[4]]){
  await page.goto(app+address)
  for(const each of await bar(page).getByRole('tab').all()){
   const box=await each.boundingBox()
   expect(box.x+box.width).toBeLessThanOrEqual(page.viewportSize().width+.5)
   expect(box.height).toBeGreaterThanOrEqual(44)
   expect(await each.evaluate(e=>e.scrollWidth<=e.clientWidth?'':e.textContent)).toBe('')
  }
  await livePage(page,'Økonomi')
 }
})

test('the receipt section has the mockup tabs, filters and columns when empty',async({page})=>{
 await page.goto(app+'/kvitteringer')
 await expect(page.getByRole('columnheader')).toHaveText(['Dato','Butiksnavn','Filtype','Billeder og bank','Status','Totalbeløb'])
 await expect(page.getByText('Ingen matchende kvitteringer.')).toBeVisible()
 const images=page.getByRole('tab',{name:'Uidentificerede billeder'})
 await page.getByRole('tab',{name:'Kvitteringer',exact:true}).focus()
 await page.keyboard.press('ArrowRight')
 await expect(images).toBeFocused()
 await expect(images).toHaveAttribute('aria-selected','true')
 await expect(page.getByText('Ingen uidentificerede billeder.')).toBeVisible()
 await expect(page).toHaveURL(app+'/kvitteringer/uidentificerede')
})

test('old addresses move and writes from elsewhere are refused',async({request})=>{
 for(const [from,to] of [['/live','/'],['/live/bank','/konti'],['/live/bank/accounts/3?type=in','/konti/3?type=in'],
  ['/live/receipts','/kvitteringer'],['/live/receipts/unidentified','/kvitteringer/uidentificerede'],['/live/receipts/r/4','/kvitteringer/r/4'],
  ['/live/receipts/drive?cursor=a','/kvitteringer/drev?cursor=a'],['/index.html','/']]){
  const response=await request.get(app+from,{maxRedirects:0})
  expect([response.status(),response.headers().location],from).toEqual([302,to])
 }
 const policy=(await request.get(app+'/')).headers()['content-security-policy']
 expect(policy).toContain("script-src 'self'")
 expect(policy).not.toContain('unsafe')
 for(const origin of ['https://other.invalid','null'])
  expect((await request.post(app+'/konti/connect',{headers:{Origin:origin},form:{bank:'Testbank'}})).status()).toBe(403)
})

for(const [,path,,name] of sections){
 test(name+' as it looks without data',async({page})=>{
  await page.goto(app+path)
  if(path==='/bil')await mapReady(page)
  if(path==='/traening')await expect(page.getByText('Ingen træningspas endnu.')).toBeVisible()
  await expect(page).toHaveScreenshot(name+'.png',{fullPage:true})
 })
}
