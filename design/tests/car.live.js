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

// Search and McDonald's, as design/index.html. The searches go to the app, which answers from a stand-in service.
const field=page=>page.getByRole('combobox',{name:'Søg på kortet'})
const search=async(page,text)=>{await field(page).fill(text);await field(page).press('Enter')}
const said=(page,text)=>expect(page.getByRole('status').filter({hasText:text})).toBeVisible()
const center=page=>page.evaluate(()=>{const c=carMap.getCenter();return [+c.lat.toFixed(3),+c.lng.toFixed(3),carMap.getZoom()]})
// Pins or clusters inside the visible map, not merely in the document.
const visiblePins=page=>page.evaluate(()=>{const m=document.querySelector('#car-map').getBoundingClientRect()
 return [...document.querySelectorAll('.car-pin:not(.car-found),.car-cluster')].filter(e=>{const r=e.getBoundingClientRect()
  return r.right>m.left&&r.left<m.right&&r.bottom>m.top&&r.top<m.bottom}).length})
const switchOn=async(page,name)=>{await burger(page).click();await page.getByRole('checkbox',{name}).check()}
const searched=page=>{const bodies=[];page.on('request',r=>{if(r.url()===app+'/bil/soeg')bodies.push(r.postDataJSON())});return bodies}

test('the search field stands left of the menu and fits the map',async({page})=>{
 const map=await page.getByRole('region',{name:'Kort'}).boundingBox()
 const box=await page.getByRole('search').boundingBox(), menu=await burger(page).boundingBox()
 expect(box.x).toBeGreaterThanOrEqual(map.x)
 expect(box.x+box.width).toBeLessThanOrEqual(menu.x)
 expect(Math.abs(box.y-menu.y)).toBeLessThan(2)
 expect(box.width).toBeGreaterThan(200)
 await expect(page.getByRole('link',{name:'Photon'})).toBeVisible()
})

test('an address is found with Enter, shown with a marker and fitted',async({page})=>{
 const asked=searched(page)
 await search(page,'Eksempelvej 5 Eksempelby')
 await expect(page.locator('.car-found')).toHaveCount(1)
 expect(await center(page)).toEqual([55.507,11.296,17])
 await expect(page.locator('.car-popup')).toContainText('Eksempelvej 5')
 await expect(page.locator('.car-popup')).toContainText('4270 Eksempelby')
 expect(asked.at(-1).q).toBe('Eksempelvej 5 Eksempelby')
})

test('a town is fitted to its extent',async({page})=>{
 await search(page,'Eksempelby')
 await expect(page.locator('.car-found')).toHaveCount(1)
 const [lat,lng,zoom]=await center(page)
 expect(lat).toBeCloseTo(55.505,2);expect(lng).toBeCloseTo(11.29,2)
 expect(zoom).toBeGreaterThanOrEqual(11)
})

test('suggestions come while typing and are chosen by keyboard',async({page})=>{
 const asked=searched(page)
 await field(page).pressSequentially('Ek',{delay:20})
 await page.waitForTimeout(600)
 expect(asked).toEqual([])
 await field(page).pressSequentially('sempelvej',{delay:20})
 const options=page.getByRole('option')
 await expect(options).toHaveCount(1)
 expect(asked.length).toBe(1)
 await field(page).press('ArrowDown')
 await expect(options.first()).toHaveAttribute('aria-selected','true')
 await field(page).press('Escape')
 await expect(options).toHaveCount(0)
 // Typing again brings them back.
 await field(page).press('Backspace')
 await field(page).press('j')
 await expect(options).toHaveCount(1)
 await field(page).press('ArrowDown')
 await field(page).press('Enter')
 await expect(options).toHaveCount(0)
 await expect(field(page)).toHaveValue('Eksempelvej 5, 4270 Eksempelby')
 await expect(page.locator('.car-found')).toHaveCount(1)
})

test('a business name shows every match in view and can be searched again elsewhere',async({page})=>{
 await search(page,'Eksempelbutik')
 await expect(page.locator('.car-found')).toHaveCount(3)
 await said(page,'3 resultater')
 await page.locator('.car-found').first().press('Enter')
 await expect(page.locator('.car-popup')).toContainText('Eksempelgade')
 await page.keyboard.press('Escape')
 const again=page.getByRole('button',{name:'Søg i dette område'})
 await expect(again).toBeHidden()
 await page.evaluate(()=>carMap.setView([56.15,10.2],11,{animate:false}))
 await again.click()
 await expect(page.locator('.car-found')).toHaveCount(1)
 await said(page,'1 resultat')
 await expect(again).toBeHidden()
})

test('a business with no match in view moves to the nearest, and a category searches the view',async({page})=>{
 const asked=searched(page)
 await page.evaluate(()=>carMap.setView([57.4,9.9],12,{animate:false}))
 await search(page,'Eksempelbutik')
 await expect(page.locator('.car-found')).toHaveCount(3)
 await said(page,'Ingen i kortudsnittet')
 await page.evaluate(()=>carMap.setView([55.9,11],9,{animate:false}))
 await search(page,'apotek')
 await expect(page.locator('.car-found')).toHaveCount(1)
 expect(asked.at(-1).include).toBe('osm.amenity.pharmacy')
 expect(asked.at(-1).bbox).toBeTruthy()
})

test('no result, a failing service and clearing are told apart',async({page})=>{
 await search(page,'findesikke')
 await said(page,'Ingen resultater for “findesikke”')
 await expect(page.locator('.car-found')).toHaveCount(0)
 let broken=true
 await page.route(app+'/bil/soeg',route=>broken?route.fulfill({status:502,body:''}):route.continue())
 await search(page,'Eksempelby')
 await said(page,'Søgningen svarer ikke lige nu')
 broken=false
 await field(page).press('Enter')
 await expect(page.locator('.car-found')).toHaveCount(1)
 await page.getByRole('button',{name:'Ryd søgning'}).click()
 await expect(field(page)).toHaveValue('')
 await expect(field(page)).toBeFocused()
 await expect(page.locator('.car-found,.car-popup')).toHaveCount(0)
 await said(page,'Vælg et datasæt')
})

test('the McDonald’s dataset has its own pins, details and memory',async({page})=>{
 await switchOn(page,/McDonald’s/)
 await expect(page.getByText('92 restauranter')).toBeVisible()
 await expect(page.locator('.car-cluster.burger').first()).toBeVisible()
 await page.keyboard.press('Escape')
 const popup=page.locator('.car-popup')
 const open=async(name,lng)=>{await page.waitForTimeout(300);await page.evaluate(x=>carMap.setView([55.7,x],14,{animate:false}),lng)
  await page.getByRole('button',{name,exact:true}).click()}
 await open("McDonald's Eksempelby",8.9)
 await expect(popup).toContainText('Eksempelvej 10, 7000 Eksempelby')
 await expect(popup).toContainText('Man–tor 07:00–23:00, fre–søn 07:00–01:00')
 await expect(popup).toContainText('McDrive, Takeaway, Wifi')
 await expect(popup).toContainText('00 00 00 00')
 await page.keyboard.press('Escape')
 await open("McDonald's uden oplysninger",9.1)
 await expect(popup).toContainText('Ikke oplyst')
 await page.reload()
 await expect(page.locator('.car-cluster.burger').first()).toBeVisible()
 await expect(page.locator('.car-cluster:not(.burger),.car-pin.partner')).toHaveCount(0)
})

for(const [name,set,noun] of [['Clever',/Clever ladepunkter/,'ladepunkter'],['McDonald’s',/McDonald’s/,'restauranter']]){
 test(`ticking ${name} after a search in an empty area shows the nearest`,async({page})=>{
  await search(page,'Eksempelvej 5 Eksempelby')
  await expect(page.locator('.car-found')).toHaveCount(1)
  await switchOn(page,set)
  await expect.poll(()=>visiblePins(page)).toBeGreaterThan(0)
  await said(page,`Ingen ${noun} lige her, så de nærmeste vises.`)
  expect(await page.evaluate(()=>carMap.getBounds().contains([55.507,11.296]))).toBe(true)
 })
}

test('a remembered dataset with nothing near a searched address offers the nearest',async({page})=>{
 await activate(page)
 await page.reload()
 await expect(page.locator('.car-cluster').first()).toBeVisible()
 await search(page,'Eksempelvej 5 Eksempelby')
 await said(page,'Ingen ladepunkter lige her.')
 expect((await center(page))[2]).toBe(17)
 await page.getByRole('button',{name:'Vis de nærmeste'}).click()
 await expect.poll(()=>visiblePins(page)).toBeGreaterThan(0)
 await expect(page.getByRole('button',{name:'Vis de nærmeste'})).toBeHidden()
})
