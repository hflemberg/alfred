const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// "Antal" and "Stk. pris" on the item lines. All data is the mockup's own.
let errors

test.beforeEach(async({page})=>{
 errors=[]
 await page.clock.setFixedTime(new Date('2026-12-19T10:00:00Z'))
 page.on('pageerror',e=>errors.push(e.message))
 await page.goto(pathToFileURL(resolve('../index.html')).href)
 await page.getByRole('button',{name:'Økonomi',exact:true}).click()
 await page.getByRole('tab',{name:'Kvitteringer',exact:true}).click()
})
test.afterEach(()=>expect(errors).toEqual([]))

const view=page=>page.locator('#receipt-view')
const open=(page,store)=>page.locator('#receipt-list').getByRole('button',{name:new RegExp('Åbn kvittering .*'+store)}).first().click()
const qty=(page,item)=>view(page).getByLabel('Antal for '+item,{exact:true})
const price=(page,item)=>view(page).getByLabel('Stk. pris for '+item,{exact:true})
const amount=(page,item)=>view(page).getByLabel('Beløb for '+item,{exact:true})
const line=async(page,item,values)=>{
 await expect(qty(page,item)).toHaveValue(values[0])
 await expect(price(page,item)).toHaveValue(values[1])
 await expect(amount(page,item)).toHaveValue(values[2])
}
const total=page=>view(page).locator('table.lines tfoot .amount')
const save=async page=>{
 await view(page).getByRole('button',{name:'Gem',exact:true}).click()
 await expect(page.locator('#receipt-list')).toBeVisible()
}

test('Alfred fills quantity and unit price from what the receipt states',async({page})=>{
 await open(page,'REMA 1000')
 // Nothing stated: one, at the amount of the line.
 await line(page,'Kylling',['1','49,00','49,00'])
 // A quantity without a unit price: the amount shared out.
 await line(page,'Ris',['3','6,65','19,95'])
 // A unit price that the amount is a whole multiple of.
 await line(page,'Peberfrugt',['2','7,00','14,00'])
 // A unit price it is no multiple of: one, at the amount.
 await line(page,'Yoghurt',['1','22,50','22,50'])
})

test('weighed goods have decimals, and discount and deposit lines keep their own amount',async({page})=>{
 await open(page,'Føtex')
 await line(page,'Æbler',['0,815','26,99','22,00'])
 await page.getByRole('button',{name:'← Alle kvitteringer'}).click()
 await open(page,'Kvickly')
 await line(page,'Pant',['2','1,50','3,00'])
 await line(page,'Rabat',['1','-10,00','-10,00'])
})

test('both can be corrected, and Beløb and the sum stay as they are',async({page})=>{
 await open(page,'REMA 1000')
 const before=await total(page).textContent()
 await qty(page,'Kylling').fill('2')
 await price(page,'Kylling').fill('30')
 await expect(amount(page,'Kylling')).toHaveValue('49,00')
 await expect(total(page)).toHaveText(before)
 await save(page)
 await open(page,'REMA 1000')
 await line(page,'Kylling',['2','30,00','49,00'])
 // A changed amount leaves the two alone too.
 await amount(page,'Kylling').fill('50')
 await expect(qty(page,'Kylling')).toHaveValue('2')
 await expect(price(page,'Kylling')).toHaveValue('30,00')
})

test('a value that cannot be read stops Gem, and an empty one is filled again',async({page})=>{
 await open(page,'REMA 1000')
 for(const bad of ['0','to','1,2345']){
  await qty(page,'Kylling').fill(bad)
  await view(page).getByRole('button',{name:'Gem',exact:true}).click()
  await expect(qty(page,'Kylling')).toHaveAttribute('aria-invalid','true')
  await expect(view(page).getByRole('alert')).toContainText('Antal')
 }
 await qty(page,'Kylling').fill('')
 await price(page,'Kylling').fill('')
 await view(page).getByRole('button',{name:'+ Tilføj linje'}).click()
 await view(page).getByLabel('Vare: ny linje',{exact:true}).fill('Pose')
 await amount(page,'Pose').fill('4')
 await save(page)
 await open(page,'REMA 1000')
 await line(page,'Kylling',['1','49,00','49,00'])
 await line(page,'Pose',['1','4,00','4,00'])
})

test('the review page of a picture has the same columns',async({page})=>{
 await page.getByRole('tab',{name:'Uidentificerede billeder'}).click()
 await page.getByRole('button',{name:'Vis IMG_8143.jpg',exact:true}).click()
 const head=view(page).locator('table.lines thead th')
 await expect(head).toHaveText(['Vare','Kommentar','Antal','Stk. pris','Beløb'])
 const quantities=view(page).getByLabel(/^Antal for /),amounts=view(page).getByLabel(/^Beløb for /),prices=view(page).getByLabel(/^Stk\. pris for /)
 expect(await quantities.count()).toBeGreaterThan(0)
 for(let i=0;i<await quantities.count();i++){
  await expect(quantities.nth(i)).toHaveValue('1')
  await expect(prices.nth(i)).toHaveValue(await amounts.nth(i).inputValue())
 }
})

test('the lines can be read and reached at every width',async({page},info)=>{
 const widths=info.project.name==='360'?[320,360,600]:[800,1024,1600]
 for(const width of widths){
  await page.setViewportSize({width,height:900})
  await page.getByRole('tab',{name:'Kvitteringer',exact:true}).click()
  await open(page,'Kvickly')
  expect(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),width).toBe(true)
  const table=await view(page).locator('table.lines').boundingBox()
  const foot=view(page).locator('table.lines tfoot')
  expect(Math.abs((await foot.locator('.line-item').boundingBox()).y-(await foot.locator('.amount').boundingBox()).y),width+' the total stays on the line of I alt').toBeLessThanOrEqual(2)
  for(const field of await view(page).locator('table.lines tbody :is(input,textarea)').all()){
   const box=await field.boundingBox()
   expect(box.x,width).toBeGreaterThanOrEqual(table.x-1)
   expect(box.x+box.width,width).toBeLessThanOrEqual(table.x+table.width+1)
   // The whole value shows.
   expect(await field.evaluate(e=>e.tagName==='TEXTAREA'||e.scrollWidth<=e.clientWidth),width+' '+await field.inputValue()).toBe(true)
  }
  await page.getByRole('button',{name:'← Alle kvitteringer'}).click()
 }
})

test('on a desktop a line is one row, also with the picture beside the form',async({page},info)=>{
 test.skip(info.project.name==='360','desktop widths')
 const oneRow=async(width,picture)=>{
  const form=await view(page).locator('table.lines').boundingBox()
  expect((await picture.boundingBox()).x,width+' picture beside').toBeGreaterThanOrEqual(form.x+form.width)
  expect((await picture.boundingBox()).width,width+' picture').toBeGreaterThanOrEqual(200)
  await expect(view(page).locator('table.lines thead th')).toHaveText(['Vare','Kommentar','Antal','Stk. pris','Beløb'])
  for(const line of await view(page).locator('table.lines tbody tr').all()){
   const boxes=await Promise.all((await line.locator('input,textarea,button').all()).map(field=>field.boundingBox()))
   expect(boxes).toHaveLength(6)
   expect(Math.max(...boxes.map(b=>b.y))-Math.min(...boxes.map(b=>b.y)),width+' one row').toBeLessThanOrEqual(8)
   for(let i=1;i<boxes.length;i++)expect(boxes[i].x,width+' order').toBeGreaterThanOrEqual(boxes[i-1].x+boxes[i-1].width)
  }
  expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth),width).toBeLessThanOrEqual(0)
 }
 for(const width of [1024,1280,1440,1920]){
  await page.setViewportSize({width,height:900})
  await page.getByRole('tab',{name:'Kvitteringer',exact:true}).click()
  await open(page,'Kvickly')
  await oneRow(width,view(page).locator('.photo'))
  await page.getByRole('button',{name:'← Alle kvitteringer'}).click()
  await page.getByRole('tab',{name:'Uidentificerede billeder'}).click()
  await page.getByRole('button',{name:'Vis IMG_8143.jpg',exact:true}).click()
  await oneRow(width,view(page).locator('.photo'))
  await page.getByRole('button',{name:'← Uidentificerede billeder'}).click()
 }
})
