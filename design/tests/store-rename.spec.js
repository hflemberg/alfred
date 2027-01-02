const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// Renaming a store on all the receipts shown. All data is made up.
let errors

test.beforeEach(async({page})=>{
 errors=[]
 await page.clock.setFixedTime(new Date('2026-12-19T10:00:00Z'))
 page.on('pageerror',e=>errors.push(e.message))
 await page.goto(pathToFileURL(resolve('../index.html')).href)
 await page.getByRole('button',{name:'Økonomi',exact:true}).click(); await page.getByRole('tab',{name:'Kvitteringer',exact:true}).click()
})
test.afterEach(async({page})=>{
 expect(errors).toEqual([])
 expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth)).toBeLessThanOrEqual(0)
})

const form=page=>page.locator('#store-rename')
const from=page=>form(page).getByLabel('Butik, der skal omdøbes')
const to=page=>form(page).getByLabel('Nyt butiksnavn')
const update=page=>form(page).getByRole('button',{name:'Opdater'})
const dialog=page=>page.getByRole('dialog')
const row=(page,file)=>page.getByRole('button',{name:new RegExp('^Åbn kvittering '+file.replace('.','\\.')+',')})
const names=page=>from(page).locator('option').allTextContents()
const filter=async(page,label,value)=>{
 const toggle=page.locator('#receipt-toggle')
 if(await toggle.getAttribute('aria-expanded')==='false')await toggle.click()
 await page.locator('#receipt-filter-body').getByLabel(label).first().fill(value)
}
const rename=async(page,old,name)=>{ await from(page).selectOption(old); await to(page).fill(name); await update(page).click() }

test('the choices are the store names of the receipts shown, each once',async({page})=>{
 const all=await names(page)
 expect(all[0]).toBe('Vælg butik')
 expect(all.filter(name=>name==='Bageren')).toHaveLength(1)
 expect(all.slice(1)).toEqual([...all.slice(1)].sort((a,b)=>a.localeCompare(b,'da')))
 expect(all).toContain('Café Berlin')
 expect(all).not.toContain('—')
 await filter(page,'Søg på filnavn eller butik','bage')
 expect(await names(page)).toEqual(['Vælg butik','Bageren'])
 await filter(page,'Søg på filnavn eller butik','findes ikke')
 await expect(form(page)).toBeHidden()
})

test('Opdater waits for a store and a new name',async({page})=>{
 await expect(update(page)).toBeDisabled()
 await to(page).fill('Byens Bager')
 await expect(update(page)).toBeDisabled()
 await from(page).selectOption('Bageren')
 await expect(update(page)).toBeEnabled()
 await to(page).fill('   ')
 await expect(update(page)).toBeDisabled()
 // The same name changes nothing.
 await to(page).fill(' Bageren ')
 await expect(update(page)).toBeDisabled()
})

test('asks first with the number of receipts, and cancel or a click outside changes nothing',async({page})=>{
 await rename(page,'Bageren','Byens Bager')
 await expect(dialog(page).getByRole('heading')).toHaveText('Omdøb butik?')
 await expect(dialog(page).locator('p')).toHaveText('Omdøb 2 kvitteringer fra "Bageren" til "Byens Bager"?')
 await expect(dialog(page).getByRole('button',{name:'Annuller'})).toBeFocused()
 await dialog(page).getByRole('button',{name:'Annuller'}).click()
 await expect(dialog(page)).toBeHidden()
 await update(page).click()
 await page.mouse.click(4,page.viewportSize().height-4)
 await expect(dialog(page)).toBeHidden()
 await expect(row(page,'IMG_0399.jpg')).toHaveText('Bageren')
 await expect(row(page,'IMG_0401.jpg')).toHaveText('Bageren')
 await expect(to(page)).toHaveValue('Byens Bager')
})

test('renames them all after a spinner, and list, choices and receipt page follow',async({page})=>{
 await to(page).fill('  Byens Bager ')
 await from(page).selectOption('Bageren')
 await to(page).press('Enter')
 await dialog(page).getByRole('button',{name:'Omdøb',exact:true}).click()
 await expect(dialog(page).locator('[aria-busy=true]')).toBeVisible()
 await expect(dialog(page)).toBeHidden()
 await expect(row(page,'IMG_0399.jpg')).toHaveText('Byens Bager')
 await expect(row(page,'IMG_0401.jpg')).toHaveText('Byens Bager')
 expect(await names(page)).toContain('Byens Bager')
 expect(await names(page)).not.toContain('Bageren')
 await expect(from(page)).toHaveValue('')
 await expect(to(page)).toHaveValue('')
 await filter(page,'Søg på filnavn eller butik','byens')
 await expect(page.locator('#receipt-result')).toHaveText('2 kvitteringer')
 await row(page,'IMG_0399.jpg').click()
 await expect(page.locator('#receipt-view').getByLabel('Butik',{exact:true})).toHaveValue('Byens Bager')
})

test('only the receipts shown are renamed',async({page})=>{
 await filter(page,'Fra og med','15-12-2026')
 await rename(page,'Bageren','Byens Bager')
 await expect(dialog(page).locator('p')).toHaveText('Omdøb 1 kvittering fra "Bageren" til "Byens Bager"?')
 await dialog(page).getByRole('button',{name:'Omdøb',exact:true}).click()
 await expect(row(page,'IMG_0401.jpg')).toHaveText('Byens Bager')
 await page.locator('#receipt-reset').click()
 await expect(row(page,'IMG_0399.jpg')).toHaveText('Bageren')
 await expect(row(page,'IMG_0401.jpg')).toHaveText('Byens Bager')
})

test('only the name changes: a receipt to be checked still is',async({page})=>{
 const status=page.locator('#receipt-list tr',{has:row(page,'IMG_0412.png')}).locator('.status')
 const before=await status.textContent()
 await rename(page,'Matas','Matas City')
 await dialog(page).getByRole('button',{name:'Omdøb',exact:true}).click()
 await expect(row(page,'IMG_0412.png')).toHaveText('Matas City')
 await expect(status).toHaveText(before)
})

test('the form is under the table and fits every width',async({page},info)=>{
 for(const width of info.project.name==='360'?[320,360,600]:[800,1024,1600]){
  await page.setViewportSize({width,height:900})
  const table=await page.locator('#receipt-list').boundingBox()
  const boxes=await Promise.all([from(page),to(page),update(page)].map(part=>part.boundingBox()))
  for(const box of boxes){
   expect(box.y).toBeGreaterThanOrEqual(table.y+table.height)
   expect(box.x+box.width).toBeLessThanOrEqual(width)
  }
  // From a tablet up the three stand on one line, in this order.
  if(width>=600){
   expect(Math.max(...boxes.map(b=>b.y+b.height))-Math.min(...boxes.map(b=>b.y+b.height))).toBeLessThanOrEqual(2)
   expect(boxes[0].x<boxes[1].x&&boxes[1].x<boxes[2].x).toBe(true)
  }
  expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth)).toBeLessThanOrEqual(0)
 }
})
