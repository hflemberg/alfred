const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// The menu of Indstillinger: titled sections, one item shown at a time, each with its own address. All data is invented.
const mockup=pathToFileURL(resolve('../index.html')).href
const items=[
 ['Generelt','Generelt','generelt','#general-settings'],
 ['Integrationer','Aula','aula','#aula-settings'],
 ['Integrationer','Bank','bank','#bank-settings'],
 ['Integrationer','Google Drev','google-drev','#settings'],
 ['Integrationer','Google Kalender','google-kalender','#calendar-settings']
]
const names=items.map(i=>i[1])
const order=page=>expect(menu(page).getByRole('link'))
const titles=page=>expect(menu(page).getByRole('heading'))
const own=page=>page.getByRole('radio',{name:'Egen rækkefølge'})
const alphabetical=page=>page.getByRole('radio',{name:'Alfabetisk, med Generelt øverst'})
const arrange=(page,name)=>page.getByRole('button',{name,exact:true})
const menu=page=>page.getByRole('navigation',{name:'Indstillinger'})
const item=(page,name)=>menu(page).getByRole('link',{name,exact:true})
const rail=(page,name)=>page.getByRole('button',{name,exact:true})
const noSidewaysScroll=async page=>expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth)).toBeLessThanOrEqual(0)
const shows=async(page,name)=>{
 for(const [,other,,id] of items)await expect(page.locator(id))[other===name?'toBeVisible':'toBeHidden']()
 await expect(menu(page).locator('[aria-current=page]')).toHaveText(name)
}

test('the menu has two titled sections and shows one item at a time',async({page})=>{
 await page.goto(mockup)
 await rail(page,'Indstillinger').click()
 await titles(page).toHaveText(['Generelt','Integrationer'])
 await order(page).toHaveText(names)
 for(const title of ['Generelt','Integrationer']){
  const group=menu(page).getByRole('group',{name:title})
  await expect(group.getByRole('heading',{name:title})).toBeVisible()
  await expect(group.getByRole('link')).toHaveText(items.filter(i=>i[0]===title).map(i=>i[1]))
 }
 // The first item in the menu opens from the main menu.
 await shows(page,'Generelt')
 for(const [,name,hash] of items){
  await item(page,name).click()
  await shows(page,name)
  expect(new URL(page.url()).hash).toBe('#indstillinger-'+hash)
  await noSidewaysScroll(page)
 }
})

test('each item is linkable, kept on reload and reached by Back',async({page})=>{
 for(const [,name,hash] of items){
  await page.goto('about:blank')
  await page.goto(mockup+'#indstillinger-'+hash)
  await shows(page,name)
  await page.reload()
  await shows(page,name)
  await expect(page.locator('main>.title h1')).toHaveText('Indstillinger')
 }
 await item(page,'Bank').click()
 await page.goBack()
 await shows(page,'Google Kalender')
})

test('leaving Indstillinger drops the address, and the main menu opens the first item again',async({page})=>{
 await page.goto(mockup+'#indstillinger-bank')
 await rail(page,'Kalender').click()
 expect(new URL(page.url()).hash).toBe('')
 await expect(menu(page)).toBeHidden()
 await page.reload()
 await expect(menu(page)).toBeHidden()
 await rail(page,'Indstillinger').click()
 await shows(page,'Generelt')
 for(const name of ['Alfred','Aula']){
  await rail(page,name).click()
  await expect(menu(page)).toBeHidden()
 }
})

test('every item keeps its own content, and the budget account is under Generelt',async({page})=>{
 await page.goto(mockup+'#indstillinger-google-drev')
 await expect(page.locator('#settings h2').first()).toHaveText('Google Drev')
 await expect(page.getByLabel('Mappe med kvitteringer')).toBeVisible()
 await expect(page.getByRole('button',{name:'Hent billedliste fra Drev'})).toBeVisible()
 await item(page,'Bank').click()
 for(const name of ['Forny samtykke','Hent råt svar fra banken'])await expect(page.getByRole('button',{name,exact:true})).toBeVisible()
 await expect(page.getByRole('combobox',{name:'Bank',exact:true})).toBeVisible()
 await item(page,'Generelt').click()
 await expect(page.getByLabel('Budgetkonto')).toBeVisible()
})

test('Google Kalender and Aula are as the app shows them',async({page})=>{
 await page.goto(mockup+'#indstillinger-google-kalender')
 const calendar=page.locator('#calendar-settings')
 await expect(calendar).toContainText('Google Kalender er forbundet.')
 await calendar.getByRole('button',{name:'Forny Google-forbindelse'}).click()
 await expect(calendar.getByRole('button',{name:'Forny Google-forbindelse'})).toHaveAttribute('aria-busy','true')
 // Other clicks wait while it works.
 await expect(calendar.locator('button')).not.toHaveAttribute('aria-busy')
 await item(page,'Aula').click()
 const aula=page.locator('#aula-settings'),remove=aula.getByRole('button',{name:'Afbryd og slet Aula-data'})
 await expect(aula).toContainText('hentet fra Aula')
 await remove.click()
 const ask=page.getByRole('dialog',{name:'Afbryd Aula?'})
 await expect(ask).toContainText('slettes fra Alfred')
 await ask.getByRole('button',{name:'Annuller'}).click()
 await expect(remove).toBeVisible()
 await remove.click()
 await ask.getByRole('button',{name:'Slet'}).click()
 await expect(aula).toContainText('Aula er ikke tilsluttet.')
 await expect(aula).toContainText('Dobbeltklik på «Tilslut Aula»')
 await expect(remove).toHaveCount(0)
})

test('the menu stands left of the content, and above it on a narrow screen',async({page})=>{
 await page.goto(mockup+'#indstillinger-google-drev')
 const nav=await menu(page).boundingBox(),content=await page.locator('#settings').boundingBox()
 if(page.viewportSize().width>=1024)expect(nav.x+nav.width).toBeLessThanOrEqual(content.x)
 else{
  expect(nav.y+nav.height).toBeLessThanOrEqual(content.y)
  // The menu must not push the content off a phone's first screen.
  expect(content.y).toBeLessThan(450)
 }
 for(const [,name] of items)expect((await item(page,name).boundingBox()).height).toBeGreaterThanOrEqual(44)
})

test('an own order is arranged by keyboard and pointer, followed at once and kept',async({page})=>{
 await page.goto(mockup+'#indstillinger-generelt')
 await expect(alphabetical(page)).toBeChecked()
 await expect(arrange(page,'Flyt Bank op')).toBeHidden()
 await own(page).check()
 // Nothing moves until something is moved, and the ends cannot go further.
 await order(page).toHaveText(names)
 for(const name of ['Flyt Aula op','Flyt Google Kalender ned','Flyt afsnittet Generelt op','Flyt afsnittet Integrationer ned','Flyt Generelt op','Flyt Generelt ned'])
  await expect(arrange(page,name)).toBeDisabled()
 // Keyboard: focus follows the moved row, also to an end.
 await arrange(page,'Flyt Google Drev op').focus()
 await page.keyboard.press('Enter')
 await order(page).toHaveText(['Generelt','Aula','Google Drev','Bank','Google Kalender'])
 await expect(arrange(page,'Flyt Google Drev op')).toBeFocused()
 await page.keyboard.press('Space')
 await order(page).toHaveText(['Generelt','Google Drev','Aula','Bank','Google Kalender'])
 await expect(arrange(page,'Flyt Google Drev ned')).toBeFocused()
 await expect(page.locator('#menu-moved')).toHaveText('Google Drev er nu nr. 1 af 4.')
 // Pointer: the sections.
 await arrange(page,'Flyt afsnittet Integrationer op').click()
 await titles(page).toHaveText(['Integrationer','Generelt'])
 const chosen=['Google Drev','Aula','Bank','Google Kalender','Generelt']
 await order(page).toHaveText(chosen)
 await noSidewaysScroll(page)
 for(const name of ['Flyt Bank op','Flyt Bank ned']){
  const box=await arrange(page,name).boundingBox()
  expect(Math.min(box.width,box.height)).toBeGreaterThanOrEqual(44)
 }
 await page.reload()
 await order(page).toHaveText(chosen)
 await expect(own(page)).toBeChecked()
 await rail(page,'Indstillinger').click()
 await shows(page,'Google Drev')
 await page.goto(mockup+'#indstillinger')
 await shows(page,'Google Drev')
 // Alphabetical again; the own order is not lost.
 await item(page,'Generelt').click()
 await alphabetical(page).check()
 await order(page).toHaveText(names)
 await titles(page).toHaveText(['Generelt','Integrationer'])
 await expect(arrange(page,'Flyt Bank op')).toBeHidden()
 await page.reload()
 await order(page).toHaveText(names)
 await own(page).check()
 await order(page).toHaveText(chosen)
})

test('a stored order that cannot be read gives the alphabetical menu',async({page})=>{
 await page.goto(mockup)
 for(const stored of ['not json','null','{"mode":"custom","sections":5,"items":{"integrations":["gone","bank","bank"]}}']){
  await page.evaluate(value=>localStorage.setItem('alfred.settings-menu',value),stored)
  await page.goto('about:blank')
  await page.goto(mockup+'#indstillinger-generelt')
  await order(page).toHaveText(stored.startsWith('{')?['Generelt','Bank','Aula','Google Drev','Google Kalender']:names)
  await shows(page,'Generelt')
 }
})

test('the settings menu has its own darker grey ground',async({page})=>{
 await page.goto(mockup+'#indstillinger-generelt')
 const ground=await menu(page).evaluate(e=>getComputedStyle(e).backgroundColor)
 const [r,g,b]=ground.match(/[\d.]+/g).map(Number)
 expect(Math.max(r,g,b)-Math.min(r,g,b)).toBeLessThanOrEqual(12)
 expect(g).toBeLessThan(238)
 expect(g).toBeGreaterThan(200)
})

test('section titles are shown in capitals and every item has its own small icon',async({page})=>{
 await page.goto(mockup+'#indstillinger-generelt')
 for(const title of ['Generelt','Integrationer']){
  const heading=menu(page).getByRole('heading',{name:title})
  await expect(heading).toHaveText(title)
  await expect(heading).toHaveCSS('text-transform','uppercase')
 }
 const drawings=[]
 for(const name of names){
  const icon=item(page,name).locator('svg')
  await expect(icon).toHaveAttribute('aria-hidden','true')
  const box=await icon.boundingBox(),link=await item(page,name).boundingBox()
  expect([box.width,box.height]).toEqual([18,18])
  expect(box.x-link.x).toBeLessThanOrEqual(12)
  drawings.push(await icon.innerHTML())
 }
 expect(new Set(drawings).size).toBe(names.length)
 await noSidewaysScroll(page)
})

test('Generelt has a gear, and no item breaks over two lines, also when chosen',async({page})=>{
 await page.goto(mockup+'#indstillinger-generelt')
 await expect(item(page,'Generelt').locator('svg')).toHaveAttribute('data-icon','gear')
 for(const width of [360,600,700,768,1024,1440]){
  await page.setViewportSize({width,height:900})
  for(const [,name] of items){
   await item(page,name).click()
   for(const [,other] of items){
    const link=item(page,other)
    const box=await link.evaluate(element=>{const range=document.createRange();range.selectNodeContents(element.lastChild)
     return {lines:range.getClientRects().length,over:element.scrollWidth-element.clientWidth,height:element.getBoundingClientRect().height}})
    expect(box,other+' at '+width+' with '+name+' chosen').toEqual({lines:1,over:0,height:44})
   }
  }
 }
})
