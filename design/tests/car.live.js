const {test,expect}=require('@playwright/test')
const {livePage}=require('./live-layout')
const {tiles,mapReady}=require('./tiles')
const app='http://127.0.0.1:53231'

let asked, outside, violations
test.beforeEach(async({page})=>{
 asked=[];outside=[];violations=[]
 await tiles(page,asked)
 page.on('request',request=>{const url=request.url();if(!url.startsWith(app)&&!url.startsWith('https://tile.openstreetmap.org/'))outside.push(url)})
 page.on('console',message=>{if(/Content Security Policy/i.test(message.text()))violations.push(message.text())})
 page.on('pageerror',error=>violations.push(error.message))
 await page.goto(app+'/bil')
 await expect(page.getByRole('link',{name:'OpenStreetMap'})).toBeVisible()
})
// Nothing but the app and the map tiles is asked for, and the content security policy blocks nothing.
test.afterEach(()=>{expect(outside.filter(url=>!url.startsWith('data:'))).toEqual([]);expect(violations).toEqual([])})

const burger=page=>page.getByRole('button',{name:'Vælg datasæt'})
const box=page=>page.getByRole('checkbox',{name:/Clever ladepunkter/})
const activate=async page=>{await burger(page).click();await box(page).check();await expect(page.locator('.car-cluster').first()).toBeVisible()}
const view=(page,lng,zoom=14)=>page.evaluate(([x,z])=>carMap.setView([55.9,x],z,{animate:false}),[lng,zoom])
const show=async(page,name,lng)=>{await view(page,lng);await page.getByRole('button',{name,exact:true}).click()}

test('the map fills the page and no dataset is on to begin with',async({page})=>{
 await expect(page.getByRole('heading',{level:1,name:'Bil'})).toBeVisible()
 await expect(page.getByRole('status').filter({hasText:'Vælg et datasæt i menuen ☰.'})).toBeVisible()
 await expect(page.locator('.car-cluster,.car-pin')).toHaveCount(0)
 await expect(page.getByRole('article')).toHaveCount(0)
 const map=await page.getByRole('region',{name:'Kort'}).boundingBox(), size=page.viewportSize()
 expect(Math.round(map.x+map.width)).toBe(size.width)
 expect(map.y+map.height).toBeGreaterThan(size.height-20)
 const menu=await burger(page).boundingBox()
 expect(size.width-menu.x-menu.width).toBeLessThan(20)
 expect(menu.y-map.y).toBeLessThan(20)
 await mapReady(page)
 await livePage(page,'Bil')
})

test('tiles come from OpenStreetMap with the site as referrer',async({page})=>{
 await mapReady(page)
 expect(asked.length).toBeGreaterThan(0)
 for(const tile of asked){
  expect(tile.url).toMatch(/^https:\/\/tile\.openstreetmap\.org\/7\/\d+\/\d+\.png$/)
  expect(tile.referer).toBe(app+'/')
 }
})

test('the dataset is switched on and off, clustered, and the menu closes',async({page})=>{
 await activate(page)
 await expect(page.getByText('403 ladepunkter',{exact:true})).toBeVisible()
 await page.keyboard.press('Escape')
 await expect(box(page)).toBeHidden()
 await expect(burger(page)).toBeFocused()
 await burger(page).click()
 await box(page).uncheck()
 await expect(page.locator('.car-cluster,.car-pin')).toHaveCount(0)
 await page.mouse.click(5,page.viewportSize().height-5)
 await expect(box(page)).toBeHidden()
})

test('a pin shows address, provider and charger types',async({page})=>{
 await activate(page)
 await page.keyboard.press('Escape')
 const popup=page.locator('.car-popup')
 await show(page,'Eksempel Clever, blandet',8.9)
 await expect(popup.getByRole('heading',{name:'Eksempel Clever, blandet'})).toBeVisible()
 await expect(popup).toContainText('Eksempelvej 1, 7000 Eksempelby')
 await expect(popup).toContainText('Standard · 4 udtag, Lyn · 2 udtag')
 await expect(popup).toContainText('Type 2, CCS')
 await expect(popup).toContainText('300 kW')
 // The popup fits the map, also on a narrow screen.
 const map=await page.getByRole('region',{name:'Kort'}).boundingBox()
 await expect.poll(async()=>{const box=await page.locator('.leaflet-popup').boundingBox();return box.x>=map.x&&box.x+box.width<=map.x+map.width}).toBe(true)
 await page.keyboard.press('Escape')
 await show(page,'Eksempel partner uden adresse',9.1)
 await expect(popup).toContainText('Adresse ikke oplyst')
 await expect(popup).toContainText('EWII (partner)')
 await expect(popup).toContainText('Hurtig · 4 udtag')
 await expect(popup).toContainText('Ikke oplyst')
 await expect(popup).not.toContainText(/ledig|optaget/i)
})

test('a pin opens from the keyboard',async({page})=>{
 await activate(page)
 await page.keyboard.press('Escape')
 await view(page,9.1)
 await page.getByRole('button',{name:'Eksempel partner uden adresse'}).press('Enter')
 await expect(page.locator('.car-popup')).toBeVisible()
})

test('Kørebog is an empty second tab',async({page})=>{
 await expect(page.getByRole('tab').first()).toHaveText('Lokationer')
 await expect(page.getByRole('tab',{name:'Lokationer'})).toHaveAttribute('aria-selected','true')
 await page.getByRole('tab',{name:'Lokationer'}).press('ArrowRight')
 await expect(page.getByRole('tab',{name:'Kørebog'})).toBeFocused()
 await expect(page.getByRole('tabpanel')).toHaveText('Indholdet er ikke besluttet endnu.')
 await expect(page.getByRole('region',{name:'Kort'})).toBeHidden()
 await page.getByRole('tab',{name:'Kørebog'}).press('Home')
 await expect(page.getByRole('region',{name:'Kort'})).toBeVisible()
})

test('the datasets that are on are remembered',async({page})=>{
 await activate(page)
 await page.reload()
 await expect(page.locator('.car-cluster').first()).toBeVisible()
 await burger(page).click()
 await expect(box(page)).toBeChecked()
 await box(page).uncheck()
 await page.reload()
 await burger(page).click()
 await expect(box(page)).not.toBeChecked()
 await expect(page.locator('.car-cluster,.car-pin')).toHaveCount(0)
})

test('points that cannot be fetched are said so, and another try works',async({page})=>{
 let fail=true
 await page.route(app+'/bil/punkter',route=>fail?route.fulfill({status:500,body:''}):route.continue())
 await burger(page).click()
 await box(page).check()
 await expect(page.getByRole('status').filter({hasText:'Kortet kunne ikke hentes.'})).toBeVisible()
 fail=false
 await box(page).uncheck()
 await box(page).check()
 await expect(page.locator('.car-cluster').first()).toBeVisible()
})

test('the map and a pin as they look',async({page})=>{
 await activate(page)
 await mapReady(page)
 await expect(page).toHaveScreenshot('car-locations.png')
 await page.keyboard.press('Escape')
 await view(page,8.9)
 await mapReady(page)
 await page.getByRole('button',{name:'Eksempel Clever, blandet',exact:true}).click()
 await expect(page.locator('.car-popup')).toBeVisible()
 await expect(page).toHaveScreenshot('car-popup.png')
})
