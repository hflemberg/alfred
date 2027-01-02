const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// Kvitteringer · Uidentificerede billeder: one grid, most recently taken picture first. All data here is made up.
const expected=[
 ['IMG_8142.jpg','Optaget','19-12-2026','19-12-2026'],
 ['SCAN_03.jpg','Optaget','19-12-2026','19-12-2026'],
 ['SCAN_09.jpg','Optaget','18-12-2026','ukendt'],
 ['IMG_8143.jpg','Optaget','18-12-2026','17-12-2026'],
 ['SCAN_07.jpg','Optaget','16-12-2026','ukendt'],
 ['SCAN_08.jpg','Uploadet','17-12-2026','ukendt'],
 ['Faktura_demo.pdf','Uploadet','12-12-2026','12-12-2026'],
 ['Stort_bilag.pdf','Uploadet','10-12-2026','ukendt']
]
let errors

test.beforeEach(async({page})=>{
 errors=[]
 await page.clock.setFixedTime(new Date('2026-12-19T10:00:00Z'))
 page.on('pageerror',e=>errors.push(e.message))
 await page.goto(pathToFileURL(resolve('../index.html')).href)
 await page.getByRole('button',{name:'Økonomi',exact:true}).click(); await page.getByRole('tab',{name:'Kvitteringer',exact:true}).click()
 await page.getByRole('tab',{name:'Uidentificerede billeder'}).click()
 await page.mouse.move(page.viewportSize().width-4,8)
})
test.afterEach(async({page})=>{
 expect(errors).toEqual([])
 expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth)).toBeLessThanOrEqual(0)
})

const inbox=page=>page.locator('#inbox')
const cards=page=>page.locator('#inbox-list li')
const names=page=>cards(page).evaluateAll(items=>items.map(item=>item.dataset.name))

test('one grid without date headings, most recently taken first and unknown last',async({page})=>{
 expect(await names(page)).toEqual(expected.map(([name])=>name))
 await expect(inbox(page).locator('h2')).toHaveCount(0)
 await expect(inbox(page).getByRole('list')).toHaveCount(1)
 await expect(inbox(page)).toContainText('Nyeste billeder vises først. Billeder uden optagelsesdato står sidst.')
})

test('the cards fill rows from the upper left corner, left to right',async({page})=>{
 for(const width of [360,768,1024,1440]){
  await page.setViewportSize({width,height:900})
  const boxes=await cards(page).evaluateAll(items=>items.map(item=>{const r=item.getBoundingClientRect();return [Math.round(r.y),Math.round(r.x),r.width]}))
  const order=[...boxes].sort((a,b)=>a[0]-b[0]||a[1]-b[1])
  expect(boxes,'reading order at '+width).toEqual(order)
  expect(Math.max(...boxes.map(b=>b[2]))-Math.min(...boxes.map(b=>b[2])),'equal width at '+width).toBeLessThan(2)
 }
})

test('each card names when the picture was taken or uploaded and the date on the receipt, in two columns',async({page})=>{
 for(const width of [360,1024]){
  await page.setViewportSize({width,height:900})
  for(const [name,label,date,dated] of expected){
   const card=page.locator('#inbox-list li[data-name="'+name+'"]')
   await expect(card.locator('.dates dt')).toHaveText([label,'Bon dateret'])
   await expect(card.locator('.dates dd')).toHaveText([date,dated])
   await expect(card.locator('.name')).toHaveText(name)
   const lefts=await card.locator('.dates dt,.dates dd').evaluateAll(cells=>cells.map(cell=>Math.round(cell.getBoundingClientRect().x)))
   expect(lefts[0],'labels line up in '+name).toBe(lefts[2])
   expect(lefts[1],'dates line up in '+name).toBe(lefts[3])
   const box=await card.boundingBox(),dates=await card.locator('.dates').boundingBox()
   expect(dates.x+dates.width,name).toBeLessThanOrEqual(box.x+box.width)
  }
 }
})

test('a picture taken out of a receipt returns to its place by when it was taken',async({page})=>{
 await page.getByRole('tab',{name:'Kvitteringer',exact:true}).click()
 await page.getByRole('button',{name:/Åbn kvittering IMG_0416/}).click()
 await page.getByRole('button',{name:'Opløs kvitteringen'}).click()
 await page.getByRole('dialog').getByRole('button',{name:'Opløs kvitteringen'}).click()
 await expect(page.locator('#inbox-list li[data-name="IMG_0416.jpg"]')).toBeVisible()
 const list=await names(page)
 expect(list.indexOf('IMG_0416.jpg')).toBe(list.indexOf('IMG_8143.jpg')+1)
 await expect(page.locator('li[data-name="IMG_0416.jpg"] .dates dt').first()).toHaveText('Optaget')
})

test('the receipts list writes its dates as dd-MM-yyyy on one line at every width',async({page})=>{
 await page.getByRole('tab',{name:'Kvitteringer',exact:true}).click()
 const dates=page.locator('#receipt-list tbody td.date')
 const texts=await dates.allTextContents()
 expect(texts.filter(text=>text!=='Uden dato').length).toBeGreaterThan(8)
 for(const text of texts)expect(text).toMatch(/^(\d\d-\d\d-\d{4}|Uden dato)$/)
 for(const width of [360,700,701,768,1024,1440]){
  await page.setViewportSize({width,height:900})
  const bad=await dates.evaluateAll(cells=>cells.filter(cell=>{
   const range=document.createRange();range.selectNodeContents(cell)
   const lines=range.getClientRects(),next=[...cell.parentElement.children].filter(other=>other!==cell).map(other=>other.getBoundingClientRect())
   const box=lines[0]
   return lines.length!==1||cell.scrollWidth>cell.clientWidth+1||next.some(other=>box.right>other.left+1&&box.left<other.right-1&&box.bottom>other.top+1&&box.top<other.bottom-1)
  }).map(cell=>cell.textContent))
  expect(bad,'one line, clear of the other columns, at '+width).toEqual([])
  expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth),'no sideways scroll at '+width).toBeLessThanOrEqual(0)
 }
})

test('no column of the receipts list is cut off or covers another on a narrow screen',async({page})=>{
 await page.getByRole('tab',{name:'Kvitteringer',exact:true}).click()
 for(const width of [360,390,414,480]){
  await page.setViewportSize({width,height:900})
  const bad=await page.locator('#receipt-list tbody tr').evaluateAll(rows=>rows.flatMap(row=>{
   const boxes=[...row.children].map(cell=>{const range=document.createRange();range.selectNodeContents(cell);return [cell.className,range.getBoundingClientRect(),cell.getBoundingClientRect()]})
   return boxes.flatMap(([name,ink,box],i)=>[
    ink.right>box.right+1&&name+' is cut off in '+row.textContent,
    ...boxes.slice(i+1).map(([other,,next])=>ink.right>next.left+1&&ink.left<next.right-1&&ink.bottom>next.top+1&&ink.top<next.bottom-1&&name+' covers '+other+' in '+row.textContent)
   ]).filter(Boolean)
  }))
  expect(bad,'at '+width).toEqual([])
 }
})
