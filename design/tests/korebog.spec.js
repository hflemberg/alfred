const {test,expect}=require('@playwright/test')
const {resolve}=require('node:path')
const served='http://alfred.test/'
let outside

test.beforeEach(async({page})=>{
 outside=[]
 await page.route('https://**',route=>{outside.push(route.request().url());return route.abort()})
 await page.route(served+'**',route=>route.fulfill({contentType:'text/html; charset=utf-8',path:resolve('../index.html')}))
 await page.goto(served+'?k#korebog')
})

const rows=page=>page.getByRole('table',{name:'Ture'}).locator('tbody tr')
const row=(page,text)=>rows(page).filter({hasText:text})
const period=async(page,from,to)=>{await page.getByLabel('Fra dato').fill(from);await page.getByLabel('Til dato').fill(to)}
const create=async(page,{from='Prøvevej 1, 1000 Prøveby',start,to='Prøvevej 2, 1000 Prøveby',end,km='12.5',charge=''})=>{
 await page.getByRole('button',{name:'Ny tur'}).click()
 const form=page.getByRole('dialog',{name:'Ny tur'})
 await form.getByLabel('Fra sted').fill(from)
 await form.getByLabel('Fra tidspunkt').fill(start)
 await form.getByLabel('Til sted').fill(to)
 await form.getByLabel('Til tidspunkt').fill(end)
 await form.getByLabel('Afstand (km)').fill(km)
 await form.getByLabel(/Ladestand/).fill(charge)
 await form.getByRole('button',{name:'Gem'}).click()
}

test('the car, its charge and position stand above the trips',async({page})=>{
 await expect(page.getByRole('tab',{name:'Kørebog'})).toHaveAttribute('aria-selected','true')
 await expect(page.getByText('Kørebog-udkast 2')).toBeVisible()
 const car=page.getByRole('img',{name:'Volvo XC40 Recharge, hvid'})
 await expect(car).toBeVisible()
 expect(await car.evaluate(img=>img.complete&&img.naturalWidth)).toBeGreaterThan(300)
 await expect(page.getByRole('group',{name:'Bilens status'})).toContainText('64 %')
 await expect(page.getByRole('group',{name:'Bilens status'})).toContainText('Eksempelvej 12, 4270 Eksempelby')
 const image=await car.boundingBox(), table=await page.getByRole('table',{name:'Ture'}).boundingBox()
 expect(image.y+image.height).toBeLessThan(table.y)
 expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBe(page.viewportSize().width)
 for(const name of ['Fra sted','Fra tidspunkt','Til sted','Til tidspunkt','Varighed (hh:mm)','Afstand (km)'])
  await expect(page.getByRole('columnheader',{name,includeHidden:true})).toHaveCount(1)
 expect(outside).toEqual([])
})

test('the photo carries its credit and licence',async({page})=>{
 const car=page.locator('#log-car')
 await expect(car).toContainText('Foto: Alexander Migl')
 await expect(car).toContainText('baggrund fjernet')
 await expect(car.getByRole('link',{name:'Alexander Migl'})).toHaveAttribute('href',/commons\.wikimedia\.org\/wiki\/File:Volvo_XC40_Recharge_/)
 await expect(car.getByRole('link',{name:'CC BY-SA 4.0'})).toHaveAttribute('href','https://creativecommons.org/licenses/by-sa/4.0/')
 expect(outside).toEqual([])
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
 await expect(night).toContainText('18. dec. 23:40')
 await expect(night).toContainText('19. dec. 00:25')
 await expect(night).toContainText('00:45')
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
 await form.getByLabel(/Ladestand/).fill('41')
 await form.getByRole('button',{name:'Gem'}).click()
 await expect(form).toBeHidden()
 await expect(row(page,'Prøvevej 2')).toContainText('25:05')
 await expect(row(page,'Prøvevej 2')).toContainText('12,5')
 const status=page.getByRole('group',{name:'Bilens status'})
 await expect(status).toContainText('41 %')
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

test('a trip is deleted only after confirmation',async({page})=>{
 const night=row(page,'00:25')
 await night.getByRole('button',{name:/Slet turen/}).click()
 const sure=page.getByRole('dialog',{name:'Slet turen?'})
 await expect(sure).toContainText('18. dec. 23:40')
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
 await page.getByRole('tab',{name:'Lokationer'}).click()
 await expect(page.getByText('Bil-udkast 3')).toBeVisible()
 await expect(page.getByText('Kørebog-udkast 2')).toHaveCount(0)
 await page.getByRole('tab',{name:'Kørebog'}).click()
 await expect(page.getByText('Kørebog-udkast 2')).toBeVisible()
})
