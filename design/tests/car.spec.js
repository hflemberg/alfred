const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
const mockup=pathToFileURL(resolve('../index.html')).href
// Map tiles are answered locally: automated runs must not load the OpenStreetMap tile servers.
const tile=Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mN8/+v7fwAJaAPbhXg9nQAAAABJRU5ErkJggg==','base64')

test.beforeEach(async({page})=>{
 await page.route('https://tile.openstreetmap.org/**',route=>route.fulfill({contentType:'image/png',body:tile}))
 await page.goto(mockup)
 await page.getByRole('button',{name:'Bil',exact:true}).click()
 await expect(page.getByRole('link',{name:'OpenStreetMap'})).toBeVisible()
})

const activate=async page=>{
 await page.getByRole('button',{name:'Vælg datasæt'}).click()
 await page.getByRole('checkbox',{name:/Clever ladepunkter/}).check()
}
const show=(page,name,lng)=>page.evaluate(x=>carMap.setView([55.9,x],14,{animate:false}),lng)
 .then(()=>page.getByRole('button',{name,exact:true}).click())

test('the map fills the page and no dataset is on to begin with',async({page})=>{
 await expect(page.getByRole('heading',{level:1,name:'Bil'})).toBeVisible()
 await expect(page.getByText('Bil-udkast 1')).toBeVisible()
 await expect(page.getByRole('status').filter({hasText:'Vælg et datasæt'})).toBeVisible()
 await expect(page.locator('.car-cluster,.car-pin')).toHaveCount(0)
 const map=await page.getByRole('region',{name:'Kort'}).boundingBox(), view=page.viewportSize()
 expect(Math.round(map.x+map.width)).toBe(view.width)
 expect(map.y+map.height).toBeGreaterThan(view.height-20)
 expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBe(view.width)
 const burger=await page.getByRole('button',{name:'Vælg datasæt'}).boundingBox()
 expect(view.width-burger.x-burger.width).toBeLessThan(20)
 expect(burger.y-map.y).toBeLessThan(20)
})

test('the dataset is switched on and off, clustered, and the menu closes',async({page})=>{
 await activate(page)
 await expect(page.getByText('5.403 ladepunkter')).toBeVisible()
 await expect(page.locator('.car-cluster').first()).toBeVisible()
 await page.keyboard.press('Escape')
 await expect(page.getByRole('checkbox',{name:/Clever/})).toBeHidden()
 await expect(page.getByRole('button',{name:'Vælg datasæt'})).toBeFocused()
 await page.getByRole('button',{name:'Vælg datasæt'}).click()
 await page.getByRole('checkbox',{name:/Clever/}).uncheck()
 await expect(page.locator('.car-cluster,.car-pin')).toHaveCount(0)
})

test('a pin shows address, provider and charger types',async({page})=>{
 await activate(page)
 await page.keyboard.press('Escape')
 const popup=page.locator('.car-popup')
 await show(page,'Eksempel Clever, blandet',8.9)
 await expect(popup).toContainText('Eksempelvej 1, 7000 Eksempelby')
 await expect(popup).toContainText('Standard · 4 udtag, Lyn · 2 udtag')
 await expect(popup).toContainText('Type 2, CCS')
 await show(page,'Eksempel partner uden adresse',9.1)
 await expect(popup).toContainText('Adresse ikke oplyst')
 await expect(popup).toContainText('EWII (partner)')
 await expect(popup).not.toContainText(/ledig|optaget/i)
})

test('a pin opens from the keyboard',async({page})=>{
 await activate(page)
 await page.keyboard.press('Escape')
 await page.evaluate(()=>carMap.setView([55.9,9.1],14,{animate:false}))
 await page.getByRole('button',{name:'Eksempel partner uden adresse'}).press('Enter')
 await expect(page.locator('.car-popup')).toBeVisible()
})

test('the second tab is empty and the other pages are unchanged',async({page})=>{
 await page.getByRole('tab',{name:'Kort'}).press('ArrowRight')
 await expect(page.getByRole('tab',{name:'Fane 2'})).toBeFocused()
 await expect(page.getByRole('tabpanel')).toHaveText('Indholdet er ikke besluttet endnu.')
 await page.getByRole('button',{name:'I dag'}).click()
 await expect(page.getByRole('region',{name:'Kort'})).toBeHidden()
 await expect(page.getByRole('heading',{name:'Seneste køretur'})).toBeVisible()
 await expect(page.getByText('Designudkast')).toBeVisible()
 await page.getByRole('button',{name:'Bil ↗'}).click()
 await expect(page.getByRole('tab',{name:'Fane 2'})).toHaveAttribute('aria-selected','true')
})
