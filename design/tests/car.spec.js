const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
const file=pathToFileURL(resolve('../index.html')).href
// The map needs a web address. This one is answered from the file, without a server.
const served='http://alfred.test/'
// Map tiles are answered locally: automated runs must not load the OpenStreetMap tile servers.
const tile=Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mN8/+v7fwAJaAPbhXg9nQAAAABJRU5ErkJggg==','base64')

// The search service is answered locally too. Every place here is made up.
const place=(name,key,value,lng,lat,more={})=>({type:'Feature',geometry:{type:'Point',coordinates:[lng,lat]},
 properties:{name,osm_key:key,osm_value:value,countrycode:'DK',...more}})
const home=place(undefined,'place','house',11.296,55.507,{street:'Eksempelvej',housenumber:'5',postcode:'4270',city:'Eksempelby'})
const shops=[['Eksempelgade 1',10.2,56.15],['Eksempelgade 2',10.4,55.4],['Eksempelgade 3',12.5,55.68]]
 .map(([street,lng,lat])=>place('Eksempelbutik','shop','electronics',lng,lat,{street,postcode:'1000',city:'Eksempelby'}))
const town=place('Eksempelby','place','town',11.29,55.5,{extent:[11.25,55.53,11.33,55.48]})
const inside=(f,bbox)=>{const [w,s,e,n]=bbox.split(',').map(Number),[x,y]=f.geometry.coordinates;return x>=w&&x<=e&&y>=s&&y<=n}
let asked, broken
const photon=page=>page.route('https://photon.komoot.io/**',async route=>{
 const query=new URL(route.request().url()).searchParams
 asked.push(Object.fromEntries(query))
 if(broken)return route.fulfill({status:503,body:''})
 const q=(query.get('q')||'').toLowerCase()
 let found=query.get('include')==='osm.amenity.pharmacy'?[place('Eksempel Apotek','amenity','pharmacy',11.0,55.9)]
  :q.startsWith('eksempelvej')?[home]:q.startsWith('eksempelbutik')?shops:q.startsWith('eksempelby')?[town]:[]
 if(query.get('bbox'))found=found.filter(f=>inside(f,query.get('bbox')))
 await route.fulfill({contentType:'application/json',headers:{'Access-Control-Allow-Origin':'*'},
  body:JSON.stringify({type:'FeatureCollection',features:found})})
})

test.beforeEach(async({page})=>{
 asked=[];broken=false
 await photon(page)
 await page.route('https://tile.openstreetmap.org/**',route=>route.fulfill({contentType:'image/png',body:tile}))
 await page.route(served,route=>route.fulfill({contentType:'text/html; charset=utf-8',path:resolve('../index.html')}))
 await page.route(served+'local/**',route=>route.fulfill({contentType:'image/svg+xml',body:'<svg xmlns="http://www.w3.org/2000/svg" width="900" height="314"/>'}))
 await open(page)
 await expect(page.getByRole('link',{name:'OpenStreetMap'})).toBeVisible()
})

const open=async(page,address=served)=>{
 await page.goto(address)
 await page.getByRole('button',{name:'Bil',exact:true}).click()
}

const activate=async(page,set=/Clever ladepunkter/)=>{
 await page.getByRole('button',{name:'Vælg datasæt'}).click()
 await page.getByRole('checkbox',{name:set}).check()
}
const field=page=>page.getByRole('combobox',{name:'Søg på kortet'})
const search=async(page,text)=>{await field(page).fill(text);await field(page).press('Enter')}
const said=(page,text)=>expect(page.getByRole('status').filter({hasText:text})).toBeVisible()
const center=page=>page.evaluate(()=>{const c=carMap.getCenter();return [+c.lat.toFixed(3),+c.lng.toFixed(3),carMap.getZoom()]})
// A popup just opened may still be panning the map, so it is given time to finish first.
const show=(page,name,lng,lat=55.9)=>page.waitForTimeout(300).then(()=>page.evaluate(([y,x])=>carMap.setView([y,x],14,{animate:false}),[lat,lng]))
 .then(()=>page.getByRole('button',{name,exact:true}).click())

test('the map fills the page and no dataset is on to begin with',async({page})=>{
 await expect(page.getByRole('heading',{level:1,name:'Bil'})).toBeVisible()
 await expect(page.getByText('Bil-udkast 3')).toBeVisible()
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

test('the second tab holds the log and the other pages are unchanged',async({page})=>{
 await expect(page.getByRole('tab').first()).toHaveText('Lokationer')
 await expect(page.getByRole('tab',{name:'Lokationer'})).toHaveAttribute('aria-selected','true')
 await page.getByRole('tab',{name:'Lokationer'}).press('ArrowRight')
 await expect(page.getByRole('tab',{name:'Kørebog'})).toBeFocused()
 await expect(page.getByRole('tabpanel').getByRole('table',{name:'Ture'})).toBeVisible()
 await page.getByRole('button',{name:'I dag'}).click()
 await expect(page.getByRole('region',{name:'Kort'})).toBeHidden()
 await expect(page.getByRole('heading',{name:'Seneste køretur'})).toBeVisible()
 await expect(page.getByText('Designudkast')).toBeVisible()
 await page.getByRole('button',{name:'Bil ↗'}).click()
 await expect(page.getByRole('tab',{name:'Kørebog'})).toHaveAttribute('aria-selected','true')
})

test('the datasets that are on are remembered',async({page})=>{
 await activate(page)
 await open(page)
 await expect(page.locator('.car-cluster').first()).toBeVisible()
 await page.getByRole('button',{name:'Vælg datasæt'}).click()
 await page.getByRole('checkbox',{name:/Clever/}).uncheck()
 await open(page)
 await page.getByRole('button',{name:'Vælg datasæt'}).click()
 await expect(page.getByRole('checkbox',{name:/Clever/})).not.toBeChecked()
})

test('opened as a file, no tiles are asked for and a notice says why',async({page})=>{
 const tiles=[]
 page.on('request',request=>request.url().includes('tile.openstreetmap.org')&&tiles.push(request.url()))
 await open(page,file)
 await expect(page.getByRole('status').filter({hasText:'åbnes som en fil'})).toBeVisible()
 await expect(page.getByRole('link',{name:'Åbn http://localhost:8765/'})).toBeVisible()
 await activate(page)
 await expect(page.locator('.car-cluster').first()).toBeVisible()
 expect(tiles).toEqual([])
})

test('the search field stands left of the menu and fits the map',async({page})=>{
 const map=await page.getByRole('region',{name:'Kort'}).boundingBox()
 const box=await page.getByRole('search').boundingBox(), burger=await page.getByRole('button',{name:'Vælg datasæt'}).boundingBox()
 expect(box.x).toBeGreaterThanOrEqual(map.x)
 expect(box.x+box.width).toBeLessThanOrEqual(burger.x)
 expect(Math.abs(box.y-burger.y)).toBeLessThan(2)
 expect(box.width).toBeGreaterThan(200)
 await expect(page.getByRole('link',{name:'Photon'})).toBeVisible()
})

test('an address is found with Enter, shown with a marker and fitted',async({page})=>{
 await search(page,'Eksempelvej 5 Eksempelby')
 await expect(page.locator('.car-found')).toHaveCount(1)
 expect(await center(page)).toEqual([55.507,11.296,17])
 await expect(page.locator('.car-popup')).toContainText('Eksempelvej 5')
 await expect(page.locator('.car-popup')).toContainText('4270 Eksempelby')
 expect(asked.at(-1).lang).toBe('default')
})

test('a town is fitted to its extent',async({page})=>{
 await search(page,'Eksempelby')
 await expect(page.locator('.car-found')).toHaveCount(1)
 const [lat,lng,zoom]=await center(page)
 expect(lat).toBeCloseTo(55.505,2);expect(lng).toBeCloseTo(11.29,2)
 expect(zoom).toBeGreaterThanOrEqual(11)
})

test('suggestions come while typing and are chosen by keyboard',async({page})=>{
 await field(page).pressSequentially('Ek',{delay:20})
 await page.waitForTimeout(600)
 expect(asked).toEqual([])
 await field(page).pressSequentially('sempelvej',{delay:20})
 const options=page.getByRole('option')
 await expect(options).toHaveCount(1)
 expect(asked.length).toBe(1)
 await field(page).press('ArrowDown')
 await expect(options.first()).toHaveAttribute('aria-selected','true')
 await field(page).press('Enter')
 await expect(options).toHaveCount(0)
 await expect(field(page)).toHaveValue('Eksempelvej 5, 4270 Eksempelby')
 await expect(page.locator('.car-found')).toHaveCount(1)
})

test('a business name shows every match in view, with details, and can be searched again elsewhere',async({page})=>{
 await search(page,'Eksempelbutik')
 await expect(page.locator('.car-found')).toHaveCount(3)
 await said(page,'3 resultater')
 const [, , zoom]=await center(page)
 expect(zoom).toBe(7)
 await page.locator('.car-found').first().press('Enter')
 await expect(page.locator('.car-popup')).toContainText('Eksempelbutik')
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

test('a business with no match in view moves to the nearest',async({page})=>{
 await page.evaluate(()=>carMap.setView([57.4,9.9],12,{animate:false}))
 await search(page,'Eksempelbutik')
 await expect(page.locator('.car-found')).toHaveCount(3)
 await said(page,'Ingen i kortudsnittet')
})

test('a category word searches the view',async({page})=>{
 await search(page,'apotek')
 await expect(page.locator('.car-found')).toHaveCount(1)
 expect(asked.at(-1).include).toBe('osm.amenity.pharmacy')
 expect(asked.at(-1).bbox).toBeTruthy()
})

test('no result, a failing service and clearing are told apart',async({page})=>{
 await search(page,'findesikke')
 await said(page,'Ingen resultater for “findesikke”')
 await expect(page.locator('.car-found')).toHaveCount(0)
 broken=true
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

test('the McDonald’s dataset has its own pins, clusters, details and memory',async({page})=>{
 await activate(page,/McDonald’s/)
 await expect(page.getByText('92 restauranter')).toBeVisible()
 await expect(page.locator('.car-cluster.burger').first()).toBeVisible()
 await page.keyboard.press('Escape')
 const popup=page.locator('.car-popup')
 await show(page,'McDonald’s Eksempelby',8.9,55.7)
 await expect(popup).toContainText('Eksempelvej 10, 7000 Eksempelby')
 await expect(popup).toContainText('Man–tor 07:00–23:00')
 await expect(popup).toContainText('McDrive, Takeaway, Wifi')
 await page.keyboard.press('Escape')
 await show(page,'McDonald’s uden oplysninger',9.1,55.7)
 await expect(popup).toContainText('Ikke oplyst')
 await open(page)
 await expect(page.locator('.car-cluster.burger').first()).toBeVisible()
 await expect(page.locator('.car-cluster:not(.burger),.car-pin.partner')).toHaveCount(0)
})

test('the address ending in #bil opens on the Bil page',async({page})=>{
 await page.route(served+'**',route=>route.fulfill({contentType:'text/html; charset=utf-8',path:resolve('../index.html')}))
 await page.goto(served+'?x#bil')
 await expect(page.getByRole('heading',{level:1,name:'Bil'})).toBeVisible()
 await expect(field(page)).toBeVisible()
})

// Pins or clusters inside the visible map, not merely in the document.
const visiblePins=page=>page.evaluate(()=>{const m=document.querySelector('#car-map').getBoundingClientRect()
 return [...document.querySelectorAll('.car-pin:not(.car-found),.car-cluster')].filter(e=>{const r=e.getBoundingClientRect()
  return r.right>m.left&&r.left<m.right&&r.bottom>m.top&&r.top<m.bottom}).length})
for(const [name,set,noun] of [['Clever',/Clever ladepunkter/,'ladepunkter'],['McDonald’s',/McDonald’s/,'restauranter']]){
 test(`ticking ${name} after a search in an empty area shows the nearest`,async({page})=>{
  await search(page,'Eksempelvej 5 Eksempelby')
  await expect(page.locator('.car-found')).toHaveCount(1)
  expect(await visiblePins(page)).toBe(0)
  await activate(page,set)
  await expect.poll(()=>visiblePins(page)).toBeGreaterThan(0)
  await said(page,`Ingen ${noun} lige her, så de nærmeste vises.`)
  // The searched address stays in view.
  expect(await page.evaluate(()=>carMap.getBounds().contains([55.507,11.296]))).toBe(true)
 })
}

test('a remembered dataset with nothing near a searched address offers the nearest',async({page})=>{
 await activate(page)
 await open(page)
 await expect(page.locator('.car-cluster').first()).toBeVisible()
 await search(page,'Eksempelvej 5 Eksempelby')
 await said(page,'Ingen ladepunkter lige her.')
 expect((await center(page))[2]).toBe(17)
 await page.getByRole('button',{name:'Vis de nærmeste'}).click()
 await expect.poll(()=>visiblePins(page)).toBeGreaterThan(0)
 await expect(page.getByRole('button',{name:'Vis de nærmeste'})).toBeHidden()
})

const mine=page=>page.locator('.car-mine')
const at=page=>page.evaluate(()=>{const p=window.carMine?.getLatLng();return p&&[+p.lat.toFixed(3),+p.lng.toFixed(3)]})

test('my car is shown by its picture where the latest trip ended, and is remembered',async({page})=>{
 await expect(mine(page)).toHaveCount(0)
 await activate(page,/Min bil/)
 await expect(mine(page).locator('img')).toHaveAttribute('src','local/xc40.png')
 // A small picture, not the full one.
 expect((await mine(page).locator('img').boundingBox()).width).toBeLessThan(70)
 await expect(page.getByRole('status').filter({hasText:'Vælg et datasæt'})).toHaveCount(0)
 expect(await at(page)).toEqual([55.52,11.3])
 // The made-up trips carry their positions, so nothing is looked up.
 expect(asked).toEqual([])
 await page.keyboard.press('Escape')
 await mine(page).press('Enter')
 await expect(page.locator('.car-popup')).toContainText('Eksempelvej 12, 4270 Eksempelby')
 await expect(page.locator('.car-popup')).toContainText('19. dec. 08:12')
 await open(page)
 await expect(mine(page)).toHaveCount(1)
 await page.getByRole('button',{name:'Vælg datasæt'}).click()
 await page.getByRole('checkbox',{name:/Min bil/}).uncheck()
 await expect(mine(page)).toHaveCount(0)
})

test('my car moves when trips are added and deleted, and an address is looked up once',async({page})=>{
 await activate(page,/Min bil/)
 await page.keyboard.press('Escape')
 await page.getByRole('tab',{name:'Kørebog'}).click()
 await page.getByRole('button',{name:'Ny tur'}).click()
 const form=page.getByRole('dialog',{name:'Ny tur'})
 await form.getByLabel('Til sted').fill('Eksempelvej 5, 4270 Eksempelby')
 await form.getByLabel('Fra tidspunkt').fill('2026-12-19T10:00')
 await form.getByLabel('Til tidspunkt').fill('2026-12-19T10:30')
 await form.getByLabel('Afstand (km)').fill('3')
 await form.getByRole('button',{name:'Gem'}).click()
 await page.getByRole('tab',{name:'Lokationer'}).click()
 await expect.poll(()=>at(page)).toEqual([55.507,11.296])
 expect(asked.length).toBe(1)
 expect(asked[0].q).toBe('Eksempelvej 5, 4270 Eksempelby')
 await open(page)
 await expect.poll(()=>at(page)).toEqual([55.507,11.296])
 expect(asked.length).toBe(1)
 await page.getByRole('tab',{name:'Kørebog'}).click()
 await page.getByRole('button',{name:/Slet turen 19\. dec\. 10:00/}).click()
 await page.getByRole('button',{name:'Slet',exact:true}).click()
 await page.getByRole('tab',{name:'Lokationer'}).click()
 await expect.poll(()=>at(page)).toEqual([55.52,11.3])
})

test('an address that is not on the map leaves no car and says so',async({page})=>{
 await page.evaluate(()=>localStorage.setItem('alfred.car.trips',JSON.stringify([{id:1,from:'A',start:'2026-12-19T09:00',to:'findesikke 1',end:'2026-12-19T09:30',km:1}])))
 await open(page)
 await activate(page,/Min bil/)
 await said(page,'Bilens position blev ikke fundet på kortet')
 await expect(mine(page)).toHaveCount(0)
})

const zoom=page=>page.evaluate(()=>carMap.getZoom())
for(const [how,press] of [['clicking',car=>car.click()],['Enter on',car=>car.press('Enter')]]){
 test(`${how} my car zooms in on the streets around it and shows its details`,async({page})=>{
  await activate(page,/Min bil/)
  await page.keyboard.press('Escape')
  expect(await zoom(page)).toBeLessThan(10)
  await press(mine(page))
  await expect.poll(()=>center(page)).toEqual([55.52,11.3,15])
  await expect(page.locator('.car-popup')).toContainText('Eksempelvej 12, 4270 Eksempelby')
 })
}

test('clicking my car never zooms out',async({page})=>{
 await activate(page,/Min bil/)
 await page.keyboard.press('Escape')
 await page.evaluate(()=>carMap.setView([55.521,11.301],17,{animate:false}))
 await mine(page).click()
 await expect.poll(()=>center(page)).toEqual([55.52,11.3,17])
})
