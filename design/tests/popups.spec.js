const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// Closing popups by clicking outside them, and the receipt popup of a transaction that already has one.
const mockup=pathToFileURL(resolve('../index.html')).href
const dialog=page=>page.locator('#match-dialog')
const line=(page,name)=>page.locator('#entries .listrow').filter({hasText:name})
const choices=page=>dialog(page).getByRole('button',{name:/^Vælg /})
const outside=page=>page.mouse.click(2,2)
async function account(page){await page.goto(mockup+'#konto')}
async function match(page){
 await page.goto(mockup)
 await page.getByRole('button',{name:'Kvitteringer',exact:true}).click()
 await page.locator('#receipt-list').getByRole('button',{name:/Åbn kvittering .*IKEA/}).click()
 await page.locator('.tag').click()
}

test('a transaction with a receipt still lists every free receipt under the chosen one, with the filters',async({page})=>{
 await account(page)
 await line(page,'Gavebutikken').locator('button[data-tx]').click()
 const all=await choices(page).count()
 await dialog(page).getByRole('button',{name:/^Vælg .*JYSK/}).click()
 await line(page,'Gavebutikken').locator('button[data-tx]').click()
 for(const label of [/^Min\. beløb/,/^Maks\. beløb/]){
  await expect(dialog(page).getByLabel(label)).toBeVisible()
 }
 const min=await dialog(page).getByLabel(/^Min\. beløb/).boundingBox(),max=await dialog(page).getByLabel(/^Maks\. beløb/).boundingBox()
 expect(min.x+min.width).toBeLessThan(max.x)
 await expect(dialog(page).locator('tbody tr')).toHaveCount(all)
 await expect(dialog(page).locator('tbody tr').first()).toContainText('✓ Valgt')
 await expect(dialog(page).getByRole('button',{name:'Fjern match'})).toBeVisible()
 // Choosing another one takes its place.
 await dialog(page).getByRole('button',{name:/^Vælg .*DSB/}).click()
 await line(page,'Gavebutikken').locator('button[data-tx]').click()
 await expect(dialog(page).locator('tbody tr').first()).toContainText('DSB')
 await expect(dialog(page).locator('tbody tr')).toHaveCount(all)
})

test('every popup closes on a click outside it, but not when a drag ends there',async({page})=>{
 await page.goto(mockup)
 const ids=await page.locator('dialog').evaluateAll(all=>all.map(dialog=>dialog.id))
 expect(ids.length).toBeGreaterThan(10)
 for(const id of ids){
  const covers=await page.evaluate(id=>{
   const dialog=document.getElementById(id)
   document.body.append(dialog)
   dialog.showModal()
   const box=dialog.getBoundingClientRect()
   return box.left<=2&&box.top<=2
  },id)
  if(!covers){
   await outside(page)
   await expect(page.locator('#'+id),id).not.toHaveAttribute('open','')
  }
  await page.evaluate(id=>document.getElementById(id).close(),id)
 }
 await match(page)
 const text=await dialog(page).getByRole('searchbox').boundingBox()
 await page.mouse.move(text.x+10,text.y+text.height/2)
 await page.mouse.down()
 await page.mouse.move(2,2)
 await page.mouse.up()
 await expect(dialog(page)).toBeVisible()
 // Inside it, also on an empty spot, it stays.
 const box=await dialog(page).boundingBox()
 await page.mouse.click(box.x+5,box.y+5)
 await expect(dialog(page)).toBeVisible()
 await outside(page)
 await expect(dialog(page)).toBeHidden()
 await expect(page.locator('.tag')).not.toContainText('ikke gemt')
})

test('outside is the same as cancel, also before a delete',async({page})=>{
 await page.goto(mockup+'#alfred')
 const count=()=>page.locator('dialog#chat-delete').evaluate(dialog=>dialog.open)
 await page.evaluate(()=>document.getElementById('chat-delete').showModal())
 await outside(page)
 expect(await count()).toBe(false)
})

test('the posting popup of a receipt is wider than the others',async({page})=>{
 await account(page)
 await line(page,'Gavebutikken').locator('button[data-link]').click()
 const narrow=(await dialog(page).boundingBox()).width,view=page.viewportSize().width
 expect(narrow).toBeLessThanOrEqual(680)
 await match(page)
 const wide=(await dialog(page).boundingBox()).width
 // A phone has no room to spare; elsewhere it is clearly wider.
 if(view>=1024)expect(wide).toBeGreaterThan(narrow+150)
 else expect(wide).toBeGreaterThanOrEqual(narrow)
})
