const {test,expect}=require('@playwright/test')
const {resolve}=require('node:path')
const {tiles}=require('./tiles')
const served='http://alfred.test/'
// Every address, place and position here is made up, and no service is contacted.
const near={'testvej 1, 4270 eksempelby':[55.5152,11.3121,'Testvej','1','4270'],'fjernvej 9, 4270 eksempelby':[55.5300,11.3300,'Fjernvej','9','4270'],
 'mellemvej 2, 4270 eksempelby':[55.52045,11.3,'Mellemvej','2','4270'],'nyvej 4, 4270 eksempelby':[55.5190,11.2990,'Nyvej','4','4270']}
let asked, reversed, down

test.beforeEach(async({page})=>{
 asked=[];reversed=[];down=false
 await tiles(page)
 await page.route('https://photon.komoot.io/**',async route=>{
  const url=new URL(route.request().url()), query=url.searchParams
  const answer=features=>route.fulfill({contentType:'application/json',headers:{'Access-Control-Allow-Origin':'*'},body:JSON.stringify({type:'FeatureCollection',features})})
  if(down)return route.fulfill({status:503,body:''})
  if(url.pathname.startsWith('/reverse')){
   reversed.push(Object.fromEntries(query))
   return answer([{type:'Feature',geometry:{type:'Point',coordinates:[+query.get('lon'),+query.get('lat')]},
    properties:{osm_key:'building',street:'Kortvej',housenumber:'7',postcode:'4270',city:'Eksempelby',countrycode:'DK'}}])
  }
  asked.push(query.get('q'))
  const hit=near[(query.get('q')||'').toLowerCase()]
  return answer(hit?[{type:'Feature',geometry:{type:'Point',coordinates:[hit[1],hit[0]]},
   properties:{osm_key:'building',street:hit[2],housenumber:hit[3],postcode:hit[4],city:'Eksempelby',countrycode:'DK'}}]:[])
 })
 await page.route(served+'**',route=>route.fulfill({contentType:'text/html; charset=utf-8',path:resolve('../index.html')}))
 await page.route(served+'local/**',route=>route.fulfill({contentType:'image/svg+xml',body:'<svg xmlns="http://www.w3.org/2000/svg" width="900" height="314"/>'}))
 await page.goto(served+'?s#korebog')
 await page.getByRole('tab',{name:'Kendte steder'}).click()
 await expect(page.getByRole('link',{name:'OpenStreetMap'})).toBeVisible()
})

const table=page=>page.getByRole('table',{name:'Kendte steder'})
const rows=page=>table(page).locator('tbody tr')
const row=(page,text)=>rows(page).filter({hasText:text})
const labels=page=>page.locator('.car-site-name')
const draft=page=>page.getByRole('region',{name:'Sted på kortet'})
const centre=page=>page.evaluate(()=>{const c=carMap.getCenter();return [+c.lat.toFixed(4),+c.lng.toFixed(4),carMap.getZoom()]})
const radius=(page,name)=>page.evaluate(name=>{let found;carSiteLayer.eachLayer(l=>{if(l.getTooltip().getContent()===name)found=l.getRadius()});return found},name)
const view=(page,lat,lng,zoom)=>page.evaluate(([y,x,z])=>carMap.setView([y,x],z,{animate:false}),[lat,lng,zoom])
const mapPoint=async(page,dx=0,dy=0)=>{const b=await page.locator('#car-map').boundingBox();return {x:b.x+b.width/2+dx,y:b.y+b.height/2+dy}}
const tapMap=async(page,dx,dy)=>{await page.locator('#car-map').scrollIntoViewIfNeeded();const p=await mapPoint(page,dx,dy);await page.mouse.click(p.x,p.y)}
const fill=async(scope,values)=>{for(const [label,value] of Object.entries(values))await scope.getByLabel(label,{exact:true}).fill(value)}
const address={Vej:'Testvej',Husnummer:'1',Postnummer:'4270',By:'Eksempelby'}

test('the tab has a map with every place as a circle of its size, above the table',async({page})=>{
 await expect(table(page).getByRole('columnheader')).toHaveText(['Vist navn','Adresse','Diameter (m)','Handlinger'])
 await expect(rows(page)).toHaveCount(6)
 await expect(labels(page)).toHaveText(['Arbejde','Fars hus','Hjem','Mors hus','Supermarked','Svømmehal'])
 expect(await radius(page,'Arbejde')).toBe(100)
 // The circles are really painted: their drawing layer covers the map, and the labels do not hide them.
 expect((await page.locator('#car-map .leaflet-overlay-pane svg').boundingBox()).width).toBeGreaterThanOrEqual((await page.locator('#car-map').boundingBox()).width)
 await expect(labels(page).first()).toHaveCSS('background-color','rgba(0, 0, 0, 0)')
 expect(await radius(page,'Fars hus')).toBe(50)
 await expect(row(page,'Fars hus')).toContainText('Prøvebakken 3, 4270 Eksempelby')
 await expect(row(page,'Fars hus').getByRole('cell').nth(2)).toHaveText('100')
 await expect(page.getByRole('combobox',{name:'Søg på kortet'})).toBeVisible()
 await expect(page.getByRole('button',{name:'Vælg datasæt'})).toBeHidden()
 const map=await page.getByRole('region',{name:'Kort',exact:true}).boundingBox(), list=await table(page).boundingBox()
 expect(map.y+map.height).toBeLessThan(list.y)
 expect(map.height).toBeGreaterThan(250)
 expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBe(page.viewportSize().width)
})

test('on a narrow screen the list scrolls sideways and no word is broken',async({page})=>{
 const list=page.getByRole('region',{name:'Stedliste'})
 for(const cell of await rows(page).locator('td:nth-child(2)').all())expect((await cell.boundingBox()).height).toBeLessThan(70)
 expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBe(page.viewportSize().width)
 await page.getByRole('button',{name:'Slet Hjem'}).scrollIntoViewIfNeeded()
 await expect(page.getByRole('button',{name:'Slet Hjem'})).toBeInViewport({ratio:.95})
 if(page.viewportSize().width>400)return
 const [wide,shown]=await list.evaluate(e=>[e.scrollWidth,e.clientWidth])
 expect(wide).toBeGreaterThan(shown)
})

test('the other map tab has no circles, and its view and datasets return',async({page})=>{
 await page.getByRole('tab',{name:'Kort'}).click()
 await page.getByRole('button',{name:'Vælg datasæt'}).click()
 await page.getByRole('checkbox',{name:/Min bil/}).check()
 await expect(page.locator('.car-mine')).toHaveCount(1)
 await view(page,56.15,10.2,11)
 await page.getByRole('tab',{name:'Kendte steder'}).click()
 await expect(page.locator('.car-mine')).toHaveCount(0)
 await expect(labels(page)).toHaveCount(6)
 await page.getByRole('tab',{name:'Kort'}).click()
 await expect(labels(page)).toHaveCount(0)
 await expect(page.locator('.car-mine')).toHaveCount(1)
 await expect(page.getByRole('button',{name:'Vælg datasæt'})).toBeVisible()
 // The map rounds to whole pixels.
 const [lat,lng,zoom]=await centre(page)
 expect(lat).toBeCloseTo(56.15,3);expect(lng).toBeCloseTo(10.2,3);expect(zoom).toBe(11)
})

test('choosing a row shows the place on the map',async({page})=>{
 await view(page,56.1,11.2,7)
 await row(page,'Arbejde').getByRole('cell').nth(1).click()
 await expect.poll(async()=>(await centre(page)).slice(0,2)).toEqual([55.5235,11.311])
 expect((await centre(page))[2]).toBeGreaterThanOrEqual(16)
 await view(page,56.1,11.2,7)
 await page.getByRole('button',{name:'Vis Hjem på kortet'}).press('Enter')
 await expect.poll(async()=>(await centre(page)).slice(0,2)).toEqual([55.52,11.3])
})

test('a place is drawn on the map and sized by digits or by dragging',async({page})=>{
 await view(page,55.519,11.299,17)
 await tapMap(page)
 await expect(draft(page)).toBeHidden()
 await page.getByRole('button',{name:'Tegn på kortet'}).click()
 await expect(draft(page)).toBeVisible()
 // The heading stands over the fields, not beside them.
 const [title,field]=await Promise.all([draft(page).getByRole('heading').boundingBox(),draft(page).getByLabel('Vist navn').boundingBox()])
 expect(field.y).toBeGreaterThan(title.y+title.height)
 expect(field.x).toBeCloseTo(title.x,0)
 await draft(page).getByRole('button',{name:'Gem'}).click()
 await expect(draft(page).getByRole('alert')).toContainText('Skriv et vist navn')
 await draft(page).getByLabel('Vist navn').fill('Bageren')
 await draft(page).getByRole('button',{name:'Gem'}).click()
 await expect(draft(page).getByRole('alert')).toContainText('Tryk på kortet')
 // Moving the map chooses nothing.
 await page.locator('#car-map').scrollIntoViewIfNeeded()
 const from=await mapPoint(page)
 await page.mouse.move(from.x,from.y);await page.mouse.down();await page.mouse.move(from.x+60,from.y+40,{steps:5});await page.mouse.up()
 await expect(page.locator('.car-handle')).toHaveCount(0)
 expect(reversed).toEqual([])
 await view(page,55.519,11.299,17)
 await tapMap(page)
 await expect(page.locator('.car-handle')).toHaveCount(2)
 const diameter=draft(page).getByLabel('Diameter (m)')
 await expect(diameter).toHaveValue('100')
 await expect(draft(page).getByLabel('Vej',{exact:true})).toHaveValue('Kortvej')
 await expect(draft(page).getByLabel('Husnummer')).toHaveValue('7')
 await diameter.fill('150')
 await expect(page.locator('.car-draft-size')).toHaveText('Ø 150 m')
 const edge=page.getByRole('button',{name:'Træk for at ændre størrelsen'})
 await edge.scrollIntoViewIfNeeded()
 const h=await edge.boundingBox()
 await page.mouse.move(h.x+h.width/2,h.y+h.height/2);await page.mouse.down();await page.mouse.move(h.x+h.width/2+50,h.y+h.height/2,{steps:8});await page.mouse.up()
 await expect.poll(async()=>+await diameter.inputValue()).toBeGreaterThan(200)
 await diameter.fill('5')
 await draft(page).getByRole('button',{name:'Gem'}).click()
 await expect(draft(page).getByRole('alert')).toContainText('10 til 5000')
 await diameter.fill('60')
 await draft(page).getByLabel('Vej',{exact:true}).fill('Egen vej')
 await draft(page).getByRole('button',{name:'Gem'}).click()
 await expect(draft(page)).toBeHidden()
 await expect(page.locator('.car-handle')).toHaveCount(0)
 await expect(row(page,'Bageren')).toContainText('Egen vej 7, 4270 Eksempelby')
 expect(await radius(page,'Bageren')).toBe(30)
})

test('from far out the first tap only zooms in',async({page})=>{
 await view(page,55.519,11.299,9)
 await page.getByRole('button',{name:'Tegn på kortet'}).click()
 await tapMap(page)
 await expect.poll(async()=>(await centre(page))[2]).toBe(17)
 await expect(page.locator('.car-handle')).toHaveCount(0)
 await expect(page.getByRole('status').filter({hasText:'Tryk igen'})).toBeVisible()
 await tapMap(page)
 await expect(page.locator('.car-handle')).toHaveCount(2)
 await draft(page).getByRole('button',{name:'Annuller'}).click()
 await expect(page.locator('.car-handle')).toHaveCount(0)
 await expect(rows(page)).toHaveCount(6)
})

test.describe('by touch',()=>{
 test.use({hasTouch:true})
 test('a tap sets the centre',async({page})=>{
  await view(page,55.519,11.299,17)
  await page.getByRole('button',{name:'Tegn på kortet'}).tap()
  await page.locator('#car-map').scrollIntoViewIfNeeded()
  const p=await mapPoint(page)
  await page.touchscreen.tap(p.x,p.y)
  await expect(page.locator('.car-handle')).toHaveCount(2)
  const handle=await page.locator('.car-handle').first().boundingBox()
  expect(handle.width).toBeGreaterThanOrEqual(40)
 })
})

test('Nyt sted takes an address and a diameter and finds its position',async({page})=>{
 await page.getByRole('button',{name:'Nyt sted'}).click()
 const form=page.getByRole('dialog',{name:'Nyt sted'})
 await expect(form.getByLabel('Diameter (m)')).toHaveValue('100')
 await form.getByRole('button',{name:'Gem'}).click()
 await expect(form.getByRole('alert')).toContainText('Skriv et vist navn')
 await form.getByLabel('Vist navn').fill('Fitness')
 await form.getByRole('button',{name:'Gem'}).click()
 await expect(form.getByRole('alert')).toContainText('Skriv vej, husnummer, postnummer og by')
 await fill(form,address)
 await form.getByRole('button',{name:'Gem'}).click()
 await expect(form).toBeHidden()
 expect(asked).toEqual(['Testvej 1, 4270 Eksempelby'])
 await expect(row(page,'Fitness')).toContainText('Testvej 1, 4270 Eksempelby')
 expect(await radius(page,'Fitness')).toBe(50)
 await page.reload()
 await page.getByRole('tab',{name:'Kendte steder'}).click()
 await expect(rows(page)).toHaveCount(7)
})

test('an address that is not found can be placed on the map instead',async({page})=>{
 await page.getByRole('button',{name:'Nyt sted'}).click()
 const form=page.getByRole('dialog',{name:'Nyt sted'})
 await fill(form,{'Vist navn':'Kolonihave',Vej:'Ukendtvej',Husnummer:'3',Postnummer:'4270',By:'Eksempelby','Diameter (m)':'80'})
 await form.getByRole('button',{name:'Gem'}).click()
 await expect(form.getByRole('alert')).toContainText('Adressen blev ikke fundet')
 await view(page,55.519,11.299,17)
 await form.getByRole('button',{name:'Placér på kortet'}).click()
 await expect(draft(page).getByLabel('Vist navn')).toHaveValue('Kolonihave')
 await tapMap(page)
 await expect(draft(page).getByLabel('Diameter (m)')).toHaveValue('80')
 await draft(page).getByRole('button',{name:'Gem'}).click()
 await expect(row(page,'Kolonihave')).toContainText('Ukendtvej 3, 4270 Eksempelby')
 expect(await radius(page,'Kolonihave')).toBe(40)
})

test('editing updates the circle, and only a new address is looked up',async({page})=>{
 await page.getByRole('button',{name:'Ret Hjem'}).click()
 const form=page.getByRole('dialog',{name:'Ret sted'})
 await expect(form.getByLabel('Vej',{exact:true})).toHaveValue('Eksempelvej')
 await form.getByLabel('Diameter (m)').fill('300')
 await form.getByRole('button',{name:'Gem'}).click()
 await expect(form).toBeHidden()
 expect(await radius(page,'Hjem')).toBe(150)
 expect(asked).toEqual([])
 await page.getByRole('button',{name:'Ret Hjem'}).click()
 await fill(form,address)
 await form.getByRole('button',{name:'Gem'}).click()
 await expect(row(page,'Hjem')).toContainText('Testvej 1')
 expect(asked.length).toBe(1)
 await page.getByRole('button',{name:'Ret Hjem'}).click()
 await form.getByRole('button',{name:'Flyt på kortet'}).click()
 await expect(page.locator('.car-handle')).toHaveCount(2)
 await expect(draft(page).getByLabel('Vej',{exact:true})).toHaveValue('Testvej')
 await draft(page).getByLabel('Diameter (m)').fill('50')
 await draft(page).getByRole('button',{name:'Gem'}).click()
 expect(await radius(page,'Hjem')).toBe(25)
 await expect(rows(page)).toHaveCount(6)
})

test('a place is deleted only after a short question',async({page})=>{
 await page.getByRole('button',{name:'Slet Hjem'}).click()
 const sure=page.getByRole('dialog',{name:'Er du sikker på du vil slette stedet?'})
 await expect(sure).toHaveText(/^\s*Er du sikker på du vil slette stedet\?\s*Annuller\s*Slet\s*$/)
 await sure.getByRole('button',{name:'Annuller'}).click()
 await expect(rows(page)).toHaveCount(6)
 await page.getByRole('button',{name:'Slet Hjem'}).click()
 await sure.getByRole('button',{name:'Slet'}).click()
 await expect(rows(page)).toHaveCount(5)
 await expect(labels(page)).toHaveCount(5)
})

// The trips.
const trips=page=>page.getByRole('table',{name:'Ture'}).locator('tbody tr')
const toLog=page=>page.getByRole('tab',{name:'Kørebog'}).click()
const create=async(page,to,start='2026-12-19T10:00',end='2026-12-19T10:30')=>{
 await page.getByRole('button',{name:'Ny tur'}).click()
 const form=page.getByRole('dialog',{name:'Ny tur'})
 await fill(form,{'Til sted':to,'Fra tidspunkt':start,'Til tidspunkt':end,'Afstand (km)':'3'})
 await form.getByRole('button',{name:'Gem'}).click()
}
const newest=page=>trips(page).first().getByRole('cell')
const detail=async page=>{
 await trips(page).first().getByRole('cell').nth(1).click()
 return page.getByRole('dialog',{name:/Turen/})
}

test('a trip that ends beside a known place is recorded there, and keeps the actual position too',async({page})=>{
 await toLog(page)
 const night=trips(page).filter({hasText:'18. dec. 23:40'})
 await expect(night.getByRole('cell').first()).toHaveText('Fars hus')
 await night.getByRole('button',{name:/Detaljer for turen/}).press('Enter')
 const info=page.getByRole('dialog',{name:'Turen 18. dec. 23:40'})
 const from=info.getByRole('group',{name:'Fra'})
 await expect(from).toContainText('Registreret: Fars hus')
 await expect(from).toContainText('Prøvebakken 3, 4270 Eksempelby')
 await expect(from).toContainText('55.51500, 11.31200')
 await expect(from).toContainText('Faktisk: Prøvebakken 5, 4270 Eksempelby')
 await expect(from).toContainText('55.51530, 11.31220')
 await info.getByRole('button',{name:'Luk'}).click()
 await expect(info).toBeHidden()
})

test('matching takes the nearest circle, and old trips are not rewritten',async({page})=>{
 // A second, larger circle around home: 50 m from Mellemvej, where Hjem is also inside.
 await page.evaluate(()=>{const all=carSites.read();all.push({id:99,name:'Nabohuset',street:'Mellemvej',number:'3',zip:'4270',city:'Eksempelby',lat:55.5206,lng:11.3,diameter:200});carSites.write(all)})
 await page.reload()
 await create(page,'Mellemvej 2, 4270 Eksempelby')
 await expect(newest(page).nth(2)).toHaveText('Nabohuset')
 await create(page,'Fjernvej 9, 4270 Eksempelby','2026-12-19T11:00','2026-12-19T11:30')
 await expect(newest(page).nth(2)).toHaveText('Fjernvej 9, 4270 Eksempelby')
 await expect((await detail(page)).getByRole('group',{name:'Til'})).toContainText('Registreret: som faktisk')
 await page.keyboard.press('Escape')
 await page.getByRole('tab',{name:'Kendte steder'}).click()
 await page.getByRole('button',{name:'Slet Nabohuset'}).click()
 await page.getByRole('dialog').getByRole('button',{name:'Slet'}).click()
 await toLog(page)
 await expect(trips(page).filter({hasText:'Nabohuset'})).toHaveCount(2)
})

test('a trip without coordinates yet is saved, and matched later against the places of then',async({page})=>{
 await toLog(page)
 down=true
 await create(page,'Testvej 1, 4270 Eksempelby')
 await expect(newest(page).nth(2)).toHaveText('Testvej 1, 4270 Eksempelby')
 await page.getByRole('tab',{name:'Kendte steder'}).click()
 await page.getByRole('button',{name:'Slet Fars hus'}).click()
 await page.getByRole('dialog').getByRole('button',{name:'Slet'}).click()
 down=false
 await page.reload()
 await expect(newest(page).nth(2)).toHaveText('Fars hus')
})

test('my car stands where it actually is, not at the centre of the place',async({page})=>{
 await toLog(page)
 await create(page,'Testvej 1, 4270 Eksempelby')
 await expect(newest(page).nth(2)).toHaveText('Fars hus')
 await page.getByRole('tab',{name:'Kort'}).click()
 await page.getByRole('button',{name:'Vælg datasæt'}).click()
 await page.getByRole('checkbox',{name:/Min bil/}).check()
 await expect.poll(()=>page.evaluate(()=>{const p=window.carMine?.getLatLng();return p&&[+p.lat.toFixed(4),+p.lng.toFixed(4)]})).toEqual([55.5152,11.3121])
})

test('every place has one name field, Vist navn, and a trip there is listed under it',async({page})=>{
 await page.getByRole('button',{name:'Tegn på kortet'}).click()
 await expect(draft(page).getByLabel(/navn/i)).toHaveCount(1)
 await expect(draft(page).getByLabel('Vist navn')).toBeVisible()
 await draft(page).getByRole('button',{name:'Annuller'}).click()
 await page.getByRole('button',{name:'Ret Hjem'}).click()
 const edit=page.getByRole('dialog',{name:'Ret sted'})
 await expect(edit.getByLabel(/navn/i)).toHaveCount(1)
 await edit.getByLabel('Vist navn').fill('  ')
 await edit.getByRole('button',{name:'Gem'}).click()
 await expect(edit.getByRole('alert')).toContainText('Skriv et vist navn')
 await edit.getByRole('button',{name:'Annuller'}).click()
 await page.getByRole('button',{name:'Nyt sted'}).click()
 const form=page.getByRole('dialog',{name:'Nyt sted'})
 await expect(form.getByLabel(/navn/i)).toHaveCount(1)
 await fill(form,{'Vist navn':'Dads place',...address})
 await form.getByRole('button',{name:'Gem'}).click()
 await toLog(page)
 await create(page,'Testvej 1, 4270 Eksempelby')
 await expect(newest(page).nth(2)).toHaveText('Dads place')
 await expect((await detail(page)).getByRole('group',{name:'Til'})).toContainText('Faktisk: Testvej 1, 4270 Eksempelby')
})

// Applying the known places to earlier trips.
const applyButton=page=>page.getByRole('button',{name:'Anvend på tidligere ture'})
const places=page=>page.getByRole('tab',{name:'Kendte steder'}).click()
const asks=page=>page.getByRole('dialog',{name:/ændres/})
const removePlace=async(page,name)=>{
 await page.getByRole('button',{name:'Slet '+name}).click()
 await page.getByRole('dialog').getByRole('button',{name:'Slet'}).click()
}

test('the buttons stand between the map and the table',async({page})=>{
 const map=await page.getByRole('region',{name:'Kort',exact:true}).boundingBox(), list=await table(page).boundingBox()
 for(const name of ['Tegn på kortet','Nyt sted','Anvend på tidligere ture']){
  const button=await page.getByRole('button',{name}).boundingBox()
  // Clear of the map, not crowding it.
  expect(button.y-(map.y+map.height)).toBeGreaterThanOrEqual(28)
  expect(button.y+button.height).toBeLessThanOrEqual(list.y)
 }
 expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBe(page.viewportSize().width)
})

test('with nothing to change, it only says so',async({page})=>{
 await applyButton(page).click()
 await expect(page.getByRole('status').filter({hasText:'Ingen ture ændres.'})).toBeVisible()
 await expect(page.getByRole('dialog')).toHaveCount(0)
})

test('a new place is applied to an earlier trip after a confirmation',async({page})=>{
 await toLog(page)
 await create(page,'Fjernvej 9, 4270 Eksempelby')
 await expect(newest(page).nth(2)).toHaveText('Fjernvej 9, 4270 Eksempelby')
 await places(page)
 await page.getByRole('button',{name:'Nyt sted'}).click()
 const form=page.getByRole('dialog',{name:'Nyt sted'})
 await fill(form,{'Vist navn':'Klubben',Vej:'Fjernvej',Husnummer:'9',Postnummer:'4270',By:'Eksempelby'})
 await form.getByRole('button',{name:'Gem'}).click()
 await applyButton(page).click()
 await expect(asks(page)).toContainText('2 ture ændres')
 await asks(page).getByRole('button',{name:'Annuller'}).click()
 await toLog(page)
 await expect(newest(page).nth(2)).toHaveText('Fjernvej 9, 4270 Eksempelby')
 await places(page)
 await applyButton(page).click()
 const yes=asks(page).getByRole('button',{name:'Anvend'})
 await yes.click()
 await expect(page.locator('#place-apply-yes')).toHaveAttribute('aria-busy','true')
 await expect(page.getByRole('status').filter({hasText:'2 ture er ændret.'})).toBeVisible()
 await expect(page.getByRole('dialog')).toHaveCount(0)
 await page.reload()
 await expect(newest(page).nth(2)).toHaveText('Klubben')
 // The unnamed trip of 16 December ended there too.
 await expect(trips(page).filter({hasText:'16. dec.'}).getByRole('cell').first()).toHaveText('Klubben')
 await expect((await detail(page)).getByRole('group',{name:'Til'})).toContainText('Faktisk: Fjernvej 9, 4270 Eksempelby55.53000, 11.33000')
})

test('a removed place gives earlier trips their actual location back',async({page})=>{
 await removePlace(page,'Fars hus')
 await toLog(page)
 await expect(trips(page).filter({hasText:'Fars hus'})).toHaveCount(2)
 await places(page)
 await applyButton(page).click()
 await expect(asks(page)).toContainText('2 ture ændres')
 await asks(page).getByRole('button',{name:'Anvend'}).click()
 await expect(page.getByRole('status').filter({hasText:'2 ture er ændret.'})).toBeVisible()
 await toLog(page)
 await expect(trips(page).filter({hasText:'Fars hus'})).toHaveCount(0)
 const night=trips(page).filter({hasText:'18. dec. 23:40'})
 await expect(night.getByRole('cell').first()).toHaveText('Prøvebakken 5, 4270 Eksempelby')
 await night.getByRole('button',{name:/Detaljer for turen/}).click()
 const from=page.getByRole('dialog').getByRole('group',{name:'Fra'})
 await expect(from).toContainText('Registreret: som faktisk')
 await expect(from).toContainText('55.51530, 11.31220')
})

test('a trip still waiting for coordinates is matched against the applied places',async({page})=>{
 await toLog(page)
 down=true
 await create(page,'Testvej 1, 4270 Eksempelby')
 await places(page)
 await removePlace(page,'Fars hus')
 await applyButton(page).click()
 await asks(page).getByRole('button',{name:'Anvend'}).click()
 await expect(page.getByRole('status').filter({hasText:'er ændret'})).toBeVisible()
 down=false
 await page.reload()
 await expect.poll(()=>page.evaluate(()=>JSON.parse(localStorage.getItem('alfred.car.log')).at(-1).toAt)).toEqual([55.5152,11.3121])
 await expect(newest(page).nth(2)).toHaveText('Testvej 1, 4270 Eksempelby')
})
