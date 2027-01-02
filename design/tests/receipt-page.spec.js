const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// The receipt page's pictures and the receipt list's date and currency filters. All data is the mockup's own.
const mockup=pathToFileURL(resolve('../index.html')).href
async function receipts(page){
 await page.goto(mockup)
 await page.getByRole('button',{name:'Økonomi',exact:true}).click(); await page.getByRole('tab',{name:'Kvitteringer',exact:true}).click()
}
const openReceipt=(page,store)=>page.locator('#receipt-list').getByRole('button',{name:new RegExp('Åbn kvittering .*'+store)}).first().click()
const rows=page=>page.locator('#receipt-list tbody tr:not([hidden])')
const shown=page=>page.locator('#receipt-view .picture:visible')

test('the pictures stand beside the information on a wide screen and above it on a narrow one',async({page})=>{
 for(const [width,beside] of [[1440,true],[1024,true],[390,false]]){
  await page.setViewportSize({width,height:900})
  await receipts(page)
  await openReceipt(page,'Kvickly')
  const picture=await page.locator('#receipt-view .photo').boundingBox(),values=await page.locator('#receipt-view .receipt-detail>div:not(.photo)').boundingBox()
  if(beside){
   expect(picture.x).toBeGreaterThanOrEqual(values.x+values.width)
   // Wide enough to read without enlarging. At 1024 the item lines, each on one row, take the room first,
   // so the picture is narrower there and a press enlarges it.
   expect((await shown(page).boundingBox()).width).toBeGreaterThan(width>=1440?390:200)
  }else expect(values.y).toBeGreaterThanOrEqual(picture.y+picture.height)
  expect(await page.evaluate(()=>document.documentElement.scrollWidth>innerWidth)).toBe(false)
  // All four values are readable in full.
  expect(await page.getByLabel('Dato',{exact:true}).evaluate(field=>field.scrollWidth>field.clientWidth)).toBe(false)
 }
})

test('several pictures show one at a time, turned by arrows, and the shown one enlarges',async({page})=>{
 await receipts(page)
 await openReceipt(page,'Kvickly')
 const next=page.getByRole('button',{name:'Næste billede'}),nav=page.locator('.shot-nav')
 await expect(shown(page)).toHaveCount(1)
 await expect(nav).toContainText('1 af 2')
 expect((await next.boundingBox()).height).toBeGreaterThanOrEqual(44)
 await next.click()
 await expect(nav).toContainText('2 af 2')
 await expect(shown(page)).toHaveAccessibleName('Vis IMG_0431.jpg stort')
 await expect(next).toBeFocused()
 await shown(page).click()
 await expect(page.locator('#viewer')).toContainText('IMG_0431.jpg')
 await page.locator('#viewer').getByRole('button',{name:'Luk'}).click()
 await next.click()
 await expect(nav).toContainText('1 af 2')
 await page.getByRole('button',{name:'Forrige billede'}).click()
 await expect(nav).toContainText('2 af 2')
 // A moved picture stays the one shown.
 await page.getByRole('button',{name:'Flyt tidligere: IMG_0431.jpg'}).click()
 await expect(nav).toContainText('1 af 2')
 await expect(shown(page)).toHaveAccessibleName('Vis IMG_0431.jpg stort')
 await page.locator('#receipt-back').click()
 await openReceipt(page,'IKEA')
 await expect(nav).toHaveCount(0)
 await expect(shown(page)).toHaveCount(1)
})

test('a date is typed or picked in a calendar, in the Danish form either way',async({page})=>{
 await receipts(page)
 await page.locator('#receipt-toggle').click()
 const all=await rows(page).count(),from=page.locator('#receipt-fromDate'),calendar=page.locator('#receipt-filter-body').getByLabel('Vælg fra-dato i kalender')
 await expect(calendar).toHaveAttribute('type','date')
 await calendar.fill('2026-12-18')
 await expect(from).toHaveValue('18-12-2026')
 expect(await rows(page).count()).toBeLessThan(all)
 await from.fill('01-12-2026')
 // The receipt without a date is left out by any date.
 await expect(rows(page)).toHaveCount(all-1)
 // The calendar opens on what is typed.
 await calendar.focus()
 await expect(calendar).toHaveValue('2026-12-01')
 await calendar.fill('')
 await expect(from).toHaveValue('')
 await from.fill('31-02-2026')
 await expect(page.locator('#receipt-error')).toHaveText('Angiv en gyldig dato, fx 19-12-2026.')
})

test('the currency is found by typing its code or name and narrows the receipts',async({page})=>{
 await receipts(page)
 await page.locator('#receipt-toggle').click()
 const all=await rows(page).count(),field=page.getByRole('combobox',{name:'Valuta'}),options=page.locator('#receipt-currencies').getByRole('option')
 await expect(field).toHaveValue('Alle')
 await field.click()
 expect(await options.count()).toBeGreaterThan(150)
 await expect(options.nth(1)).toHaveText('DKK – dansk krone')
 await field.pressSequentially('schweiz')
 await expect(options).toHaveText(['CHF – schweizerfranc'])
 await field.fill('eur')
 await field.press('Enter')
 await expect(field).toHaveValue('EUR – euro')
 await expect(rows(page)).toHaveCount(1)
 await expect(rows(page)).toContainText('Café Berlin')
 await field.click()
 await field.fill('findes ikke')
 await field.press('Escape')
 await expect(field).toHaveValue('EUR – euro')
 await page.locator('#receipt-toggle').click()
 await expect(page.locator('#receipt-summary')).toHaveText('Filtre aktive: EUR')
 await page.locator('#receipt-toggle').click()
 await field.click()
 await options.filter({hasText:'DKK'}).click()
 expect(await rows(page).count()).toBeLessThan(all)
 await page.locator('#receipt-reset').click()
 await expect(field).toHaveValue('Alle')
 await expect(rows(page)).toHaveCount(all)
})
