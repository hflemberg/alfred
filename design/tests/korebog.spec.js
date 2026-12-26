const {test,expect}=require('@playwright/test')
const {resolve}=require('node:path')
const served='http://alfred.test/'
let outside
// The owner's picture of the car is not in the repository. A made-up one of the same size stands in.
const picture='<svg xmlns="http://www.w3.org/2000/svg" width="900" height="314"><rect width="900" height="314" fill="#ccd"/></svg>'

test.beforeEach(async({page})=>{
 outside=[]
 await page.route('https://**',route=>{outside.push(route.request().url());return route.abort()})
 await page.route(served+'**',route=>route.fulfill({contentType:'text/html; charset=utf-8',path:resolve('../index.html')}))
 await page.route(served+'local/**',route=>route.fulfill({contentType:'image/svg+xml',body:picture}))
 await page.goto(served+'?k#korebog')
})

const rows=page=>page.getByRole('table',{name:'Ture'}).locator('tbody tr')
const filters=page=>page.getByRole('button',{name:'Søg og filtrér'})
const row=(page,text)=>rows(page).filter({hasText:text})
const period=async(page,from,to)=>{
 if(await filters(page).getAttribute('aria-expanded')==='false')await filters(page).click()
 await page.getByLabel('Fra dato').fill(from);await page.getByLabel('Til dato').fill(to)}
const create=async(page,{from='Prøvevej 1, 1000 Prøveby',start,to='Prøvevej 2, 1000 Prøveby',end,km='12.5'})=>{
 await page.getByRole('button',{name:'Ny tur'}).click()
 const form=page.getByRole('dialog',{name:'Ny tur'})
 await form.getByLabel('Fra sted').fill(from)
 await form.getByLabel('Fra tidspunkt').fill(start)
 await form.getByLabel('Til sted').fill(to)
 await form.getByLabel('Til tidspunkt').fill(end)
 await form.getByLabel('Afstand (km)').fill(km)
 await form.getByRole('button',{name:'Gem'}).click()
}

test('the car, its charge and position stand above the trips',async({page})=>{
 await expect(page.getByRole('tab',{name:'Kørebog'})).toHaveAttribute('aria-selected','true')
 await expect(page.getByText('Kørebog-udkast 6')).toBeVisible()
 const car=page.getByRole('img',{name:'Volvo XC40 Recharge, hvid'})
 await expect(car).toHaveAttribute('src','local/xc40.png')
 expect(await car.evaluate(img=>img.complete&&img.naturalWidth)).toBeGreaterThan(300)
 // Room around the picture, and no credit beside it.
 const card=await page.locator('#log-car').boundingBox(), image=await car.boundingBox()
 expect(image.x-card.x).toBeGreaterThanOrEqual(24)
 expect(image.y-card.y).toBeGreaterThanOrEqual(24)
 await expect(page.locator('#log-car')).not.toContainText(/Foto|CC BY/)
 const status=page.getByRole('group',{name:'Bilens status'})
 await expect(status).toContainText('64 %')
 await expect(status).toContainText('Opdigtet tal')
 await expect(status).toContainText('Eksempelvej 12, 4270 Eksempelby')
 expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBe(page.viewportSize().width)
 expect(outside).toEqual([])
})

test('the search box is collapsed and apart from the table, which looks like the receipts',async({page})=>{
 await expect(filters(page)).toHaveAttribute('aria-expanded','false')
 await expect(page.getByLabel('Fra dato')).toBeHidden()
 await expect(page.getByText('Filtre aktive: fra 19. nov. · til 19. dec.')).toBeVisible()
 await filters(page).click()
 await expect(page.getByLabel('Fra dato')).toBeVisible()
 await expect(page.getByText('Filtre aktive')).toBeHidden()
 const search=await page.locator('#log-filter').boundingBox(), list=await page.locator('#log-list').boundingBox()
 expect(list.y).toBeGreaterThan(search.y+search.height)
 await expect(page.locator('#log-list')).toHaveClass(/ledger listbox/)
 const shades=await rows(page).evaluateAll(all=>all.map(row=>getComputedStyle(row).backgroundColor))
 expect(shades[0]).not.toBe(shades[1])
 shades.forEach((shade,i)=>expect(shade).toBe(shades[i%2]))
 await page.getByRole('button',{name:'Nulstil filtre'}).click()
 await expect(page.getByLabel('Fra dato')).toHaveValue('2026-11-19')
})

const headers=['Fra sted','Fra tidspunkt','Til sted','Til tidspunkt','Varighed','Afstand (km)']

test('each trip is one line with every value under its own header',async({page})=>{
 const table=page.getByRole('table',{name:'Ture'})
 const heads=table.getByRole('columnheader')
 await expect(heads).toHaveText([...headers,'Slet'])
 for(const name of headers)await expect(table.getByRole('columnheader',{name})).toBeVisible()
 const cells=rows(page).first().getByRole('cell')
 await expect(cells).toHaveText(['Eksempelvej 12, 4270 Eksempelby','19. dec. 08:01','Eksempelvej 12, 4270 Eksempelby','19. dec. 08:12','00:11','4,3','Slet'])
 // Every value is set in the same type size.
 expect(new Set(await cells.evaluateAll(all=>all.slice(0,6).map(cell=>getComputedStyle(cell).fontSize)))).toEqual(new Set(['14px']))
 const boxes=async set=>Promise.all((await set.all()).map(cell=>cell.boundingBox()))
 const above=await boxes(heads), below=await boxes(cells)
 below.forEach((cell,i)=>{
  expect(cell.x).toBeCloseTo(above[i].x,0);expect(cell.width).toBeCloseTo(above[i].width,0)
  expect(cell.y).toBeCloseTo(below[0].y,0)
  expect(cell.height).toBeLessThan(60)
 })
 // The text of a value starts, or for the distance ends, where its header does.
 const edge=(set,side)=>set.evaluate((cell,side)=>{const range=document.createRange();range.selectNodeContents(cell);return range.getBoundingClientRect()[side]},side)
 for(const [i,side] of [[0,'left'],[1,'left'],[2,'left'],[3,'left'],[4,'left'],[5,'right']])
  expect(await edge(cells.nth(i),side)).toBeCloseTo(await edge(heads.nth(i),side),0)
})

test('the headers stand out and the places are in normal weight',async({page})=>{
 const look=set=>set.evaluateAll(all=>all.map(cell=>{const c=getComputedStyle(cell);return [c.fontWeight,c.fontSize,c.color,c.borderBottomWidth,c.backgroundColor].join(' ')}))
 const table=page.getByRole('table',{name:'Ture'})
 expect(new Set(await look(table.getByRole('columnheader').filter({hasNotText:'Slet'})))).toEqual(new Set(['700 13px rgb(20, 44, 82) 0px rgb(197, 214, 244)']))
 const shaded=await rows(page).evaluateAll(all=>all.slice(0,2).map(row=>getComputedStyle(row).backgroundColor))
 expect(shaded).not.toContain('rgb(197, 214, 244)')
 const weights=await rows(page).first().getByRole('cell').evaluateAll(all=>all.slice(0,6).map(cell=>getComputedStyle(cell).fontWeight))
 expect(weights).toEqual(Array(6).fill('400'))
})

test('a narrow screen scrolls the list, not the page',async({page})=>{
 const list=page.getByRole('region',{name:'Turliste'})
 const [wide,shown]=await list.evaluate(e=>[e.scrollWidth,e.clientWidth])
 expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBe(page.viewportSize().width)
 if(page.viewportSize().width>400)return
 expect(wide).toBeGreaterThan(shown)
 await list.focus()
 await expect(list).toBeFocused()
 await page.keyboard.press('ArrowRight')
 await expect.poll(()=>list.evaluate(e=>e.scrollLeft)).toBeGreaterThan(0)
 await rows(page).first().getByRole('button',{name:/Slet turen/}).click()
 await expect(page.getByRole('dialog')).toBeVisible()
})

test('the period filters the trips by the day they began',async({page})=>{
 await expect(page.getByLabel('Fra dato')).toHaveValue('2026-11-19')
 await expect(page.getByLabel('Til dato')).toHaveValue('2026-12-19')
 await expect(rows(page)).toHaveCount(6)
 await period(page,'2026-12-18','2026-12-18')
 await expect(rows(page)).toHaveCount(2)
 await expect(page.getByRole('status').filter({hasText:'2 ture'})).toBeVisible()
 await period(page,'2026-12-19','2026-12-18')
 await expect(rows(page)).toHaveCount(0)
 await expect(page.getByRole('status').filter({hasText:'Fra-dato skal være før til-dato'})).toBeVisible()
 await period(page,'2025-01-01','2025-01-02')
 await expect(page.getByRole('status').filter({hasText:'Ingen ture i perioden'})).toBeVisible()
 await period(page,'','')
 await expect(rows(page)).toHaveCount(7)
})

test('a trip over midnight has its duration, and one without addresses is listed',async({page})=>{
 const night=row(page,'00:25')
 await expect(night.getByRole('cell')).toContainText(['Testtorvet 1','18. dec. 23:40','Eksempelvej 12','19. dec. 00:25','00:45','31,9'])
 await expect(row(page,'Afventer adresse')).toHaveCount(1)
 await expect(row(page,'Afventer adresse').getByText('Afventer adresse')).toHaveCount(2)
 await expect(row(page,'Afventer adresse')).toContainText('00:33')
})

test('a trip is created, moves the position and stays after a reload',async({page})=>{
 await create(page,{start:'2026-12-19T09:00',end:'2026-12-19T09:00'})
 const form=page.getByRole('dialog',{name:'Ny tur'})
 await expect(form.getByRole('alert')).toContainText('Til tidspunkt skal være efter fra tidspunkt')
 await form.getByLabel('Til tidspunkt').fill('2026-12-20T10:05')
 await expect(form).toContainText('25:05')
 await expect(form.getByLabel(/Ladestand/)).toHaveCount(0)
 await form.getByRole('button',{name:'Gem'}).click()
 await expect(form).toBeHidden()
 await expect(row(page,'Prøvevej 2')).toContainText('25:05')
 await expect(row(page,'Prøvevej 2')).toContainText('12,5')
 const status=page.getByRole('group',{name:'Bilens status'})
 await expect(status).toContainText('64 %')
 await expect(status).toContainText('Prøvevej 2, 1000 Prøveby')
 await page.reload()
 await expect(row(page,'Prøvevej 2')).toHaveCount(1)
})

test('a later day widens the period, and cancelling creates nothing',async({page})=>{
 await create(page,{start:'2026-12-21T08:00',end:'2026-12-21T08:20'})
 await expect(page.getByLabel('Til dato')).toHaveValue('2026-12-21')
 await expect(rows(page)).toHaveCount(7)
 await page.getByRole('button',{name:'Ny tur'}).click()
 await page.getByRole('dialog').getByRole('button',{name:'Annuller'}).click()
 await expect(rows(page)).toHaveCount(7)
})

test('a trip is deleted only after confirmation, which asks just that',async({page})=>{
 const night=row(page,'00:25')
 await night.getByRole('button',{name:/Slet turen/}).click()
 const sure=page.getByRole('dialog',{name:'Er du sikker på du vil slette turen?'})
 await expect(sure).toHaveText(/^\s*Er du sikker på du vil slette turen\?\s*Annuller\s*Slet\s*$/)
 await sure.getByRole('button',{name:'Annuller'}).click()
 await expect(night).toHaveCount(1)
 await night.getByRole('button',{name:/Slet turen/}).click()
 await sure.getByRole('button',{name:'Slet'}).click()
 await expect(night).toHaveCount(0)
 await expect(rows(page)).toHaveCount(5)
 await page.reload()
 await expect(rows(page)).toHaveCount(5)
})

test('the map tab keeps its own mark',async({page})=>{
 await page.getByRole('tab',{name:'Kort'}).click()
 await expect(page.getByText('Bil-udkast 3')).toBeVisible()
 await expect(page.getByText('Kørebog-udkast 6')).toHaveCount(0)
 await page.getByRole('tab',{name:'Kørebog'}).click()
 await expect(page.getByText('Kørebog-udkast 6')).toBeVisible()
})
