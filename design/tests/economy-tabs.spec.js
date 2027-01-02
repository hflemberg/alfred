const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
const mockup=pathToFileURL(resolve('../index.html')).href
const names=['Konti','Analyse','Budget','Budget status','Kvitteringer','Uidentificerede billeder']
const bar=page=>page.getByRole('tablist',{name:'Økonomi'})
const tab=(page,name)=>bar(page).getByRole('tab',{name,exact:name!=='Uidentificerede billeder'})
const rail=(page,name)=>page.getByRole('navigation',{name:'Hovedmenu'}).getByRole('button',{name,exact:true})
const title=page=>page.getByRole('heading',{level:1})
const chosen=async(page,name)=>{
 await expect(bar(page).getByRole('tab',{selected:true})).toHaveCount(1)
 await expect(tab(page,name)).toHaveAttribute('aria-selected','true')
 await expect(title(page)).toHaveText(name)
 await expect(rail(page,'Økonomi')).toHaveAttribute('aria-pressed','true')
}
test.beforeEach(async({page})=>{
 await page.goto(mockup)
 await rail(page,'Økonomi').click()
})

test('Økonomi holds six tabs, and the menu has no receipt section',async({page})=>{
 await expect(rail(page,'Kvitteringer')).toHaveCount(0)
 await expect(bar(page).getByRole('tab')).toHaveText([...names.slice(0,5),/^Uidentificerede billeder ?\d+$/])
 await chosen(page,'Konti')
})

test('every tab opens its own page from any other',async({page})=>{
 for(const name of ['Kvitteringer','Uidentificerede billeder','Budget','Kvitteringer','Konti','Uidentificerede billeder','Analyse','Budget status']){
  await tab(page,name).click()
  await chosen(page,name)
  await expect(bar(page)).toHaveCount(1)
 }
 await rail(page,'I dag').click()
 await expect(bar(page)).toBeHidden()
 await rail(page,'Økonomi').click()
 await chosen(page,'Konti')
 await expect(page.locator('#receipts')).toBeHidden()
})

test('the arrow keys run through all six',async({page})=>{
 await tab(page,'Konti').focus()
 for(const name of [...names.slice(1),'Konti']){
  await page.keyboard.press('ArrowRight')
  await expect(tab(page,name)).toBeFocused()
  await chosen(page,name)
 }
 await page.keyboard.press('End')
 await chosen(page,'Uidentificerede billeder')
 await page.keyboard.press('ArrowLeft')
 await chosen(page,'Kvitteringer')
 await page.keyboard.press('Home')
 await chosen(page,'Konti')
})

test('an opened receipt keeps Økonomi marked and hides the tabs until it is left',async({page})=>{
 await tab(page,'Kvitteringer').click()
 await page.locator('#receipt-list .open').first().click()
 await expect(bar(page)).toBeHidden()
 await expect(rail(page,'Økonomi')).toHaveAttribute('aria-pressed','true')
 await page.getByRole('button',{name:'← Alle kvitteringer'}).click()
 await chosen(page,'Kvitteringer')
})

test('a picture that is opened reads Kvitteringer, and its own tab again when left',async({page})=>{
 await tab(page,'Uidentificerede billeder').click()
 await page.locator('#inbox-list .preview-photo').first().click()
 await expect(title(page)).toHaveText('Kvitteringer')
 await page.getByRole('button',{name:'← Uidentificerede billeder'}).click()
 await chosen(page,'Uidentificerede billeder')
})

test('the button under the Drive folder leads to the receipts',async({page})=>{
 await rail(page,'Indstillinger').click()
 await expect(rail(page,'Indstillinger')).toHaveAttribute('aria-pressed','true')
 await page.getByRole('link',{name:'Google Drev'}).click()
 await page.getByRole('button',{name:'Vis kvitteringer →'}).click()
 await chosen(page,'Kvitteringer')
})

test('the four tabs of the accounts stay the same size',async({page})=>{
 const boxes=await Promise.all([0,1,2,3].map(i=>bar(page).getByRole('tab').nth(i).boundingBox()))
 for(const box of boxes)expect(box.width).toBeCloseTo(boxes[0].width,0)
})

test('all six tabs fit the window',async({page})=>{
 for(const size of [page.viewportSize().width,820]){
 await page.setViewportSize({width:size,height:900})
 for(const name of ['Konti','Kvitteringer','Budget']){
  await tab(page,name).click()
  const width=page.viewportSize().width
  for(const each of await bar(page).getByRole('tab').all()){
   const box=await each.boundingBox()
   expect(box.x).toBeGreaterThanOrEqual(0)
   expect(box.x+box.width).toBeLessThanOrEqual(width+.5)
   expect(box.height).toBeGreaterThanOrEqual(44)
   // No word is cut or broken across lines.
   expect(await each.evaluate(e=>e.scrollWidth<=e.clientWidth?'':e.textContent+' '+e.scrollWidth+'>'+e.clientWidth)).toBe('')
  }
  if(name!=='Budget')expect(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth)).toBe(true)
 }
 }
})
