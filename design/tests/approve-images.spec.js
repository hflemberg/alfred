const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// Kvitteringer · Uidentificerede billeder: approving several pictures, one receipt each. All data here is made up.
// Three pictures and one PDF are read and can be approved; four files are not read.
const approvable=['IMG_8142.jpg','SCAN_03.jpg','IMG_8143.jpg','Faktura_demo.pdf'],read=4,unread=4,mockup=pathToFileURL(resolve('../index.html')).href
let errors

test.beforeEach(async({page})=>{
 errors=[]
 await page.clock.setFixedTime(new Date('2026-12-19T10:00:00Z'))
 page.on('pageerror',e=>errors.push(e.message))
 await page.goto(mockup)
 await page.getByRole('button',{name:'Kvitteringer',exact:true}).click()
 await page.getByRole('tab',{name:'Uidentificerede billeder'}).click()
})
test.afterEach(async({page})=>{
 expect(errors).toEqual([])
 expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth)).toBeLessThanOrEqual(0)
})

const inbox=page=>page.locator('#inbox')
const approve=page=>inbox(page).getByRole('button',{name:/^Godkend som kvittering \(\d+\)$/})
const collect=page=>inbox(page).locator('#collect')
const dialog=page=>page.locator('#approval')
const confirm=page=>dialog(page).getByRole('button',{name:'Godkend',exact:true})
const tick=(page,name)=>page.getByRole('checkbox',{name:'Vælg '+name}).check()
const rows=page=>page.locator('#receipt-list tbody tr')
const count=page=>page.locator('#image-count')

test('both buttons stand in the upper right corner, on one line at every width',async({page})=>{
 for(const width of [360,768,1024,1440]){
  await page.setViewportSize({width,height:900})
  const panel=await inbox(page).boundingBox(),a=await approve(page).boundingBox(),c=await collect(page).boundingBox()
  const pictures=await page.locator('#inbox-list').boundingBox()
  expect(Math.abs(a.y-c.y),'one line at '+width).toBeLessThan(1)
  expect(a.x+a.width,'side by side at '+width).toBeLessThanOrEqual(c.x)
  expect(Math.abs(panel.x+panel.width-c.x-c.width),'right edge at '+width).toBeLessThan(2)
  expect(c.y+c.height,'above the pictures at '+width).toBeLessThanOrEqual(pictures.y)
  expect(a.x).toBeGreaterThanOrEqual(panel.x)
 }
})

test('with nothing ticked every read picture is approved, after a question that counts them',async({page})=>{
 await approve(page).click()
 await expect(dialog(page).getByRole('heading')).toHaveText('Vil du oprette 4 kvitteringer?')
 await expect(dialog(page)).toContainText('Hvert billede bliver til sin egen kvittering.')
 await expect(dialog(page)).toContainText(unread+' billeder udelades, fordi de ikke er aflæst.')
 await confirm(page).click()
 await expect(confirm(page)).toHaveAttribute('aria-busy','true')
 await expect(dialog(page)).toBeHidden()
 await expect(rows(page)).toHaveCount(12+read)
 await expect(count(page)).toHaveText(String(unread))
 for(const name of approvable){
  const row=rows(page).filter({has:page.getByRole('button',{name:new RegExp('Åbn kvittering '+name)})})
  await expect(row).toContainText('1 billede')
 }
 // Each is approved as the button on the picture does it: the reading is kept, and a sum that does not fit is to be checked.
 await expect(rows(page).filter({hasText:'Min Købmand'})).toContainText('Behandlet')
 await expect(rows(page).filter({hasText:'Torvehallen'}).filter({hasText:'Tjek beløb'})).not.toHaveCount(0)
 await expect(page.locator('#receipt-list tbody tr:has(:focus)')).toHaveCount(1)
 await page.getByRole('tab',{name:'Uidentificerede billeder'}).click()
 await expect(approve(page)).toBeDisabled()
})

test('only the ticked pictures are approved, and those not read are left out',async({page})=>{
 await tick(page,'IMG_8143.jpg')
 await approve(page).click()
 await expect(dialog(page).getByRole('heading')).toHaveText('Vil du oprette 1 kvittering?')
 await expect(dialog(page)).not.toContainText('udelades')
 await dialog(page).getByRole('button',{name:'Annuller'}).click()

 const files=await inbox(page).locator('li').evaluateAll(items=>items.map(item=>item.dataset.name))
 const other=files.find(name=>!approvable.includes(name))
 await tick(page,other)
 await approve(page).click()
 await expect(dialog(page).getByRole('heading')).toHaveText('Vil du oprette 1 kvittering?')
 await expect(dialog(page)).toContainText('1 billede udelades, fordi det ikke er aflæst.')
 await confirm(page).click()
 await expect(rows(page)).toHaveCount(13)
 await expect(count(page)).toHaveText(String(read+unread-1))
 await page.getByRole('tab',{name:'Uidentificerede billeder'}).click()
 await expect(inbox(page).getByRole('checkbox',{name:'Vælg '+other})).toHaveCount(1)
 await expect(inbox(page).getByRole('checkbox',{name:'Vælg IMG_8143.jpg'})).toHaveCount(0)
})

test('cancelling changes nothing',async({page})=>{
 await tick(page,'IMG_8142.jpg')
 for(const cancel of ['Annuller','Escape']){
  await approve(page).click()
  if(cancel==='Escape')await page.keyboard.press('Escape')
  else await dialog(page).getByRole('button',{name:cancel}).click()
  await expect(dialog(page)).toBeHidden()
  await expect(approve(page)).toBeFocused()
  await expect(inbox(page).locator(':checked')).toHaveCount(1)
  await expect(count(page)).toHaveText(String(read+unread))
  await expect(rows(page)).toHaveCount(12)
 }
})

test('the button counts what will be made: the ticked read pictures, or all read ones',async({page})=>{
 const says=n=>expect(approve(page)).toHaveText('Godkend som kvittering ('+n+')')
 await says(read)
 await tick(page,'IMG_8142.jpg');await says(1)
 await tick(page,'SCAN_07.jpg');await says(1)
 await tick(page,'SCAN_03.jpg');await says(2)
 await page.getByRole('checkbox',{name:'Vælg IMG_8142.jpg'}).uncheck()
 await page.getByRole('checkbox',{name:'Vælg SCAN_03.jpg'}).uncheck();await says(0)
 await page.getByRole('checkbox',{name:'Vælg SCAN_07.jpg'}).uncheck();await says(read)
})

test('the question looks like the one for Opret kvittering, and a click outside cancels it',async({page})=>{
 const look=id=>page.locator(id).evaluate(d=>{
  const of=(e,keys)=>keys.map(k=>getComputedStyle(e)[k])
  const buttons=[...d.querySelectorAll('button')]
  return [of(d,['width','padding','borderTopWidth','borderRadius','color','backgroundColor']),of(d,['backgroundColor']),getComputedStyle(d,'::backdrop').backgroundColor,
   of(d.querySelector('.row'),['justifyContent','marginTop']),...buttons.map(b=>of(b,['backgroundColor','color','borderRadius','minHeight','fontSize']))]
 })
 await tick(page,'IMG_8142.jpg')
 await collect(page).click()
 const usual=await look('#creation')
 await page.keyboard.press('Escape')
 await approve(page).click()
 expect(await look('#approval')).toEqual(usual)
 // Inside the popup is not outside.
 await dialog(page).getByRole('heading').click()
 await expect(dialog(page)).toBeVisible()
 await page.mouse.click(3,3)
 await expect(dialog(page)).toBeHidden()
 await expect(rows(page)).toHaveCount(12)
 await expect(count(page)).toHaveText(String(read+unread))
})

test('a click outside the question for Opret kvittering cancels it too',async({page})=>{
 await tick(page,'IMG_8142.jpg')
 await collect(page).click()
 await expect(page.locator('#creation')).toBeVisible()
 await page.mouse.click(3,3)
 await expect(page.locator('#creation')).toBeHidden()
 await expect(rows(page)).toHaveCount(12)
 await expect(inbox(page).locator(':checked')).toHaveCount(1)
})

test('ticking only unread pictures leaves nothing to approve',async({page})=>{
 const files=await inbox(page).locator('li').evaluateAll(items=>items.map(item=>item.dataset.name))
 await tick(page,files.find(name=>!approvable.includes(name)))
 await expect(approve(page)).toBeDisabled()
 await expect(collect(page)).toBeEnabled()
})

test('Opret kvittering still makes one receipt of the ticked pictures, and the picture keeps its own button',async({page})=>{
 await tick(page,'IMG_8142.jpg')
 await tick(page,'SCAN_03.jpg')
 await collect(page).click()
 await page.locator('#submit-receipt').click()
 await expect(rows(page)).toHaveCount(13)
 await expect(rows(page).filter({hasText:'2 billeder'}).filter({has:page.getByRole('button',{name:/IMG_8142/})})).toHaveCount(1)
 await page.getByRole('tab',{name:'Uidentificerede billeder'}).click()
 await inbox(page).locator('li[data-name="IMG_8143.jpg"] .open').click()
 await expect(page.locator('#receipt-view').getByRole('button',{name:'Godkend IMG_8143.jpg som kvittering'})).toBeVisible()
})
