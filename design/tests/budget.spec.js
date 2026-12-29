const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// Økonomi · Budget: recurring costs per month and the expected balance. All data here is made up.
const mockup=pathToFileURL(resolve('../index.html')).href
let errors

const open=async(page,url=mockup)=>{
 await page.goto(url)
 await page.getByRole('button',{name:'Økonomi',exact:true}).click()
 await page.getByRole('tab',{name:'Budget',exact:true}).click()
}
test.beforeEach(async({page})=>{
 errors=[]
 page.on('pageerror',e=>errors.push(e.message))
 await open(page)
})
test.afterEach(async({page})=>{
 expect(errors).toEqual([])
 expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth)).toBeLessThanOrEqual(0)
})

const button=(page,name)=>page.getByRole('button',{name,exact:true})
const dialog=page=>page.getByRole('dialog')
const work=async locator=>{await locator.click();await expect(locator.page().locator('[aria-busy=true]')).toHaveCount(0)}
const row=(page,name)=>page.locator('.bud-grid tr').filter({has:page.locator('th[scope=row]').getByText(name,{exact:true})})
const cells=(page,name)=>row(page,name).locator('td').allTextContents()
const amount=text=>text.trim()?Number(text.replace(/[^\d,\-−]/g,'').replace('−','-').replace(',','.')):0
const numbers=async(page,name)=>(await cells(page,name)).map(amount)

test('the three tabs are reached by click and keys',async({page})=>{
 const tabs=page.getByRole('tablist',{name:'Økonomi'}).getByRole('tab')
 await expect(tabs).toHaveText(['Konti','Analyse','Budget'])
 await tabs.nth(2).press('ArrowRight')
 await expect(tabs.nth(0)).toHaveAttribute('aria-selected','true')
 await expect(page.locator('#budget')).toBeHidden()
 await tabs.nth(0).press('End')
 await expect(page.getByRole('heading',{level:1})).toHaveText('Budget')
 await expect(page.locator('.bud-grid')).toBeVisible()
})

test('the grid sums each cost, section and month',async({page})=>{
 await expect(page.locator('.bud-grid thead th')).toHaveText(['Post','Jan','Feb','Mar','Apr','Maj','Jun','Jul','Aug','Sep','Okt','Nov','Dec','Pr. år','Pr. md.'])
 for(const name of ['Bolig','Bil','Forsikringer','Diverse'])await expect(row(page,name)).toBeVisible()
 const internet=await numbers(page,'Internet')
 expect(internet[12]).toBeCloseTo(internet.slice(0,12).reduce((a,b)=>a+b),2)
 expect(internet[13]).toBeCloseTo(internet[12]/12,2)
 const names=['Forsikring','Opladning','Grøn ejerafgift'],parts=await Promise.all(names.map(n=>numbers(page,n))),section=await numbers(page,'Bil')
 for(let i=0;i<13;i++)expect(section[i]).toBeCloseTo(parts.reduce((a,p)=>a+p[i],0),2)
 const total=await numbers(page,'Udgifter i alt'),sections=await Promise.all(['Bolig','Bil','Forsikringer','Diverse'].map(n=>numbers(page,n)))
 for(let i=0;i<13;i++)expect(total[i]).toBeCloseTo(sections.reduce((a,p)=>a+p[i],0),2)
})

test('the balance follows transfers and costs, and a negative month is marked',async({page})=>{
 const [left,transfer,available,costs,end]=await Promise.all(['Rest fra forrige md.','Overførsel','Til rådighed','Udgifter i alt','Saldo ultimo'].map(n=>numbers(page,n)))
 for(let i=0;i<12;i++){
  expect(available[i]).toBeCloseTo(left[i]+transfer[i],2)
  expect(end[i]).toBeCloseTo(available[i]-costs[i],2)
  if(i)expect(left[i]).toBeCloseTo(end[i-1],2)
 }
 expect(end.slice(0,12).some(v=>v<0)).toBe(true)
 const marked=await row(page,'Saldo ultimo').locator('td').evaluateAll(tds=>tds.slice(0,12).map(td=>td.classList.contains('under')))
 expect(marked).toEqual(end.slice(0,12).map(v=>v<0))
 await expect(page.locator('.bud-summary')).toContainText('Laveste saldo')
})

test('the headings, names and balance stay in view while the grid scrolls',async({page})=>{
 const box=page.locator('.bud-scroll')
 await box.scrollIntoViewIfNeeded()
 const at=async selector=>(await page.locator(selector).first().boundingBox())
 const before={head:await at('.bud-grid thead th'),name:await at('.bud-grid tbody th'),foot:await at('.bud-grid tfoot tr:last-child th')}
 await box.evaluate(e=>e.scrollTo(400,120))
 const after={head:await at('.bud-grid thead th'),name:await at('.bud-grid tbody th'),foot:await at('.bud-grid tfoot tr:last-child th')}
 expect(after.head.x).toBeCloseTo(before.head.x,0);expect(after.head.y).toBeCloseTo(before.head.y,0)
 expect(after.name.x).toBeCloseTo(before.name.x,0)
 expect(after.foot.y).toBeCloseTo(before.foot.y,0)
 const frame=await box.boundingBox()
 expect(frame.height).toBeLessThanOrEqual(page.viewportSize().height)
})

test('the transfer is set per month and a known balance replaces the calculated one',async({page})=>{
 await expect(page.getByLabel('Budgetkonto')).toHaveValue('Budget')
 await expect(page.getByLabel('Budgetkonto').locator('option')).toContainText(['Budget','Løn','Opsparing'])
 await row(page,'Overførsel').getByRole('button').nth(2).click()
 await expect(dialog(page).getByLabel('Måned',{exact:true})).toHaveValue('3')
 await dialog(page).getByLabel('Overførsel, kr.').fill('abc')
 await work(button(page,'Gem'))
 await expect(dialog(page).getByRole('alert')).toContainText('Skriv et beløb')
 await dialog(page).getByLabel('Overførsel, kr.').fill('15.000,50')
 await work(button(page,'Gem'))
 let transfer=await numbers(page,'Overførsel')
 expect(transfer[1]).not.toBeCloseTo(15000.5,2)
 for(const i of [2,11])expect(transfer[i]).toBeCloseTo(15000.5,2)
 await button(page,'Overførsel og saldo').click()
 await dialog(page).getByLabel('Måned',{exact:true}).selectOption('5')
 await dialog(page).getByLabel('Kun denne måned').check()
 await dialog(page).getByLabel('Overførsel, kr.').fill('100')
 await dialog(page).getByLabel('Kendt saldo ved månedens start, kr.').fill('2500')
 await work(button(page,'Gem'))
 transfer=await numbers(page,'Overførsel')
 expect(transfer[4]).toBe(100);expect(transfer[5]).toBeCloseTo(15000.5,2)
 expect((await numbers(page,'Rest fra forrige md.'))[4]).toBe(2500)
 await expect(row(page,'Rest fra forrige md.').locator('td').nth(4)).toHaveClass(/known/)
})

test('a cost is added with its months, changed and deleted',async({page})=>{
 await button(page,'Ny udgift').click()
 await work(button(page,'Gem'))
 await expect(dialog(page).getByRole('alert')).toContainText('navn')
 await dialog(page).getByLabel('Navn').fill('Prøvepost')
 await dialog(page).getByLabel('Sektion').selectOption({label:'Bil'})
 await dialog(page).getByLabel('Beløb, kr.').fill('300')
 await dialog(page).getByLabel('Gentagelse').selectOption({label:'Hvert kvartal'})
 await dialog(page).getByText('Beløb måned for måned').click()
 await dialog(page).getByLabel('Jun, kr.').fill('450')
 await work(button(page,'Gem'))
 expect((await numbers(page,'Prøvepost')).slice(0,13)).toEqual([0,0,300,0,0,450,0,0,300,0,0,300,1350])
 await row(page,'Prøvepost').getByRole('button').click()
 await dialog(page).getByLabel('Fradrag (penge tilbage)').check()
 await work(button(page,'Gem'))
 expect((await numbers(page,'Prøvepost'))[12]).toBe(-1350)
 await row(page,'Prøvepost').getByRole('button').click()
 await button(page,'Slet').click()
 await work(dialog(page).getByRole('button',{name:'Slet',exact:true}))
 await expect(row(page,'Prøvepost')).toHaveCount(0)
})

test('a cost with parts shows their sum and opens',async({page})=>{
 await expect(row(page,'Afdrag')).toHaveCount(0)
 await button(page,'Vis underposter for Realkredit').click()
 const parts=await Promise.all(['Afdrag','Bidrag og renter','Kundebonus'].map(n=>numbers(page,n))),whole=await numbers(page,'Realkredit')
 for(let i=0;i<13;i++)expect(whole[i]).toBeCloseTo(parts.reduce((a,p)=>a+p[i],0),2)
 // A first part keeps what the cost already had.
 const before=await numbers(page,'Internet')
 await button(page,'Ny udgift').click()
 await dialog(page).getByLabel('Navn').fill('Router')
 await dialog(page).getByLabel('Del af').selectOption({label:'Internet'})
 await expect(dialog(page)).toContainText('beholdes som underposten')
 await dialog(page).getByLabel('Beløb, kr.').fill('10')
 await work(button(page,'Gem'))
 expect((await numbers(page,'Internet'))[12]).toBeCloseTo(before[12]+120,2)
})

test('sections are added, renamed, folded and deleted',async({page})=>{
 await button(page,'Ny sektion').click()
 await dialog(page).getByLabel('Navn').fill('Ferie')
 await work(button(page,'Gem'))
 await expect(row(page,'Ferie')).toBeVisible()
 await button(page,'Rediger sektionen Ferie').click()
 await dialog(page).getByLabel('Navn').fill('Rejser')
 await work(button(page,'Gem'))
 await button(page,'Rediger sektionen Rejser').click()
 await button(page,'Slet').click()
 await work(dialog(page).getByRole('button',{name:'Slet',exact:true}))
 await expect(row(page,'Rejser')).toHaveCount(0)
 const sum=await numbers(page,'Bil')
 await row(page,'Bil').getByRole('button',{name:'Bil',exact:true}).click()
 await expect(row(page,'Opladning')).toHaveCount(0)
 expect(await numbers(page,'Bil')).toEqual(sum)
})

test('next year is copied from this one',async({page})=>{
 const year=page.getByLabel('År',{exact:true})
 const end=(await numbers(page,'Saldo ultimo'))[11]
 await year.selectOption('2027')
 await expect(page.locator('.bud-grid')).toHaveCount(0)
 await work(button(page,'Kopiér fra 2026'))
 expect((await numbers(page,'Rest fra forrige md.'))[0]).toBeCloseTo(end,2)
 await expect(row(page,'Internet')).toBeVisible()
})

test('the local file is used when served on this PC',async({page})=>{
 const served='http://localhost:8765/'
 const local={account:'Løn',sections:[{id:1,name:'Prøve'}],costs:[{id:2,section:1,name:'Lokal post',amounts:{2026:{5:12.5}}}],years:{2026:{start:5,opening:100,transfer:{5:50},known:{}}}}
 await page.route(served+'**',route=>route.fulfill({contentType:'text/html; charset=utf-8',path:resolve('../index.html')}))
 await page.route(served+'local/budget.json',route=>route.fulfill({json:local}))
 await open(page,served+'?budget')
 await expect(row(page,'Lokal post')).toBeVisible()
 await expect(page.locator('.bud-grid thead th').nth(1)).toHaveText('Maj')
 expect((await numbers(page,'Saldo ultimo'))[0]).toBeCloseTo(137.5,2)
 await expect(page.getByLabel('Budgetkonto')).toHaveValue('Løn')
 await expect(page.locator('#budget')).toContainText('Egne tal fra denne pc')
 await page.route(served+'local/budget.json',route=>route.fulfill({status:404,body:''}))
 await open(page,served+'?again')
 await expect(row(page,'Internet')).toBeVisible()
})
