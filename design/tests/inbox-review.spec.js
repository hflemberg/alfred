const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// Reviewing and correcting a picture on the receipt page before it is approved. All data here is made up.
let errors

test.beforeEach(async({page})=>{
 errors=[]
 await page.clock.setFixedTime(new Date('2026-12-19T10:00:00Z'))
 page.on('pageerror',e=>errors.push(e.message))
 await page.goto(pathToFileURL(resolve('../index.html')).href)
 await page.getByRole('button',{name:'Kvitteringer',exact:true}).click()
 await page.getByRole('tab',{name:'Uidentificerede billeder'}).click()
 await page.mouse.move(page.viewportSize().width-4,8)
})
test.afterEach(async({page})=>{
 expect(errors).toEqual([])
 expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth)).toBeLessThanOrEqual(0)
})

const view=page=>page.locator('#receipt-view')
const open=(page,name)=>page.getByRole('button',{name:'Vis '+name,exact:true}).click()
const back=page=>page.getByRole('button',{name:'← Uidentificerede billeder'}).click()
const approve=page=>view(page).getByRole('button',{name:'Gem og godkend kvittering'}).click()
const card=(page,name)=>page.locator('#inbox-list li[data-name="'+name+'"]')
const rows=page=>page.locator('#receipt-list tbody tr')
const field=(page,name)=>view(page).getByLabel(name,{exact:true})

test('the picture opens the receipt page with what was read filled in',async({page})=>{
 await open(page,'IMG_8143.jpg')
 await expect(field(page,'Butik')).toHaveValue('Min Købmand')
 await expect(field(page,'Dato')).toHaveValue('17-12-2026')
 await expect(field(page,'Total')).toHaveValue('57,50')
 await expect(field(page,'Valuta')).toHaveValue('DKK')
 await expect(view(page).getByLabel('Kommentar til kvitteringen')).toBeVisible()
 await expect(view(page).getByLabel('Vare: Kaffe')).toHaveValue('Kaffe')
 await expect(view(page).getByRole('button',{name:'Vis IMG_8143.jpg stort'})).toBeVisible()
 await expect(view(page)).toContainText('Aflæsningen er usikker.')
 // It is not a receipt yet: nothing to dissolve. Pictures can be added.
 await expect(view(page).getByRole('button',{name:'Opløs kvitteringen'})).toHaveCount(0)
 await expect(view(page).getByRole('button',{name:'+ Tilføj billede'})).toBeVisible()
 // One button saves and approves.
 await expect(view(page).locator('.save-row button')).toHaveText(['Gem og godkend kvittering'])
})

test('matching is shown as unavailable until the receipt is approved',async({page})=>{
 await open(page,'IMG_8143.jpg')
 await expect(view(page).getByRole('button',{name:'Match med en postering'})).toBeDisabled()
 await expect(view(page)).toContainText('Kan matches, når kvitteringen er godkendt.')
 await approve(page)
 await expect(view(page).getByRole('button',{name:'Tilføj match med en bankpostering'})).toBeEnabled()
 await expect(view(page)).not.toContainText('Kan matches, når')
})

test('one button saves the corrections and approves, and they carry over',async({page})=>{
 await open(page,'IMG_8143.jpg')
 await field(page,'Butik').fill('Rettet Købmand')
 await field(page,'Dato').fill('16-12-2026')
 await field(page,'Total').fill('60,00')
 await view(page).getByLabel('Kommentar til kvitteringen').fill('Til gæster')
 await view(page).getByLabel('Beløb for Ris').fill('21,00')
 await approve(page)
 await expect(field(page,'Butik')).toHaveValue('Rettet Købmand')
 await expect(field(page,'Total')).toHaveValue('60,00')
 await expect(view(page).getByLabel('Beløb for Ris')).toHaveValue('21,00')
 await expect(view(page).getByLabel('Kommentar til kvitteringen')).toHaveValue('Til gæster')
 // It is a receipt now, so its button saves only.
 await expect(view(page).locator('.save-row button')).toHaveText(['Gem'])
 await page.getByRole('button',{name:'← Alle kvitteringer'}).click()
 await expect(rows(page)).toHaveCount(13)
 await expect(rows(page).filter({hasText:'Rettet Købmand'})).toContainText('16-12-2026')
 await page.getByRole('button',{name:/Åbn kvittering IMG_0416/}).click()
 await expect(view(page).locator('.save-row button')).toHaveText(['Gem'])
 await page.getByRole('button',{name:'← Alle kvitteringer'}).click()
 await page.getByRole('tab',{name:'Uidentificerede billeder'}).click()
 await expect(card(page,'IMG_8143.jpg')).toHaveCount(0)
})

test('the button approves also when nothing was changed',async({page})=>{
 await open(page,'IMG_8143.jpg')
 await approve(page)
 await expect(field(page,'Butik')).toHaveValue('Min Købmand')
 await expect(view(page).locator('.save-row button')).toHaveText(['Gem'])
 await page.getByRole('button',{name:'← Alle kvitteringer'}).click()
 await expect(rows(page)).toHaveCount(13)
})

test('a value that cannot be understood is refused and nothing is approved',async({page})=>{
 await open(page,'IMG_8142.jpg')
 await field(page,'Dato').fill('i går')
 await approve(page)
 await expect(view(page).getByRole('alert').first()).toContainText('dd-mm-åååå')
 await expect(view(page).locator('.save-row button')).toHaveText(['Gem og godkend kvittering'])
 await field(page,'Dato').fill('19-12-2026')
 await field(page,'Total').fill('69,00')
 await approve(page)
 await expect(field(page,'Total')).toHaveValue('69,00')
 await page.getByRole('button',{name:'← Alle kvitteringer'}).click()
 await expect(rows(page).filter({hasText:'Torvehallen'}).filter({hasText:'69,00'})).toHaveCount(1)
})

test('a picture with nothing read has empty fields, which can be filled in or left empty',async({page})=>{
 await open(page,'SCAN_08.jpg')
 for(const name of ['Butik','Dato','Total'])await expect(field(page,name)).toHaveValue('')
 await expect(view(page)).toContainText('Mislykkedes')
 await view(page).getByRole('link',{name:'Aflæsning af SCAN_08.jpg'}).click()
 await view(page).getByRole('link',{name:'Til kvitteringen →'}).click()
 await field(page,'Butik').fill('Kiosken')
 await field(page,'Total').fill('25,00')
 await approve(page)
 await expect(field(page,'Butik')).toHaveValue('Kiosken')
 await page.getByRole('button',{name:'← Alle kvitteringer'}).click()
 await page.getByRole('tab',{name:'Uidentificerede billeder'}).click()
 // Nothing is required: an empty one can be approved too.
 await open(page,'SCAN_07.jpg')
 await approve(page)
 await page.getByRole('button',{name:'← Alle kvitteringer'}).click()
 await expect(rows(page)).toHaveCount(14)
})

test('a PDF shows its pages and a link, and says what was not read',async({page})=>{
 await open(page,'Faktura_demo.pdf')
 await expect(view(page).locator('.pdf img')).toHaveCount(3)
 await expect(view(page).getByRole('link',{name:'Åbn PDF'})).toBeVisible()
 await expect(view(page)).toContainText("PDF'en har 3 sider. Kun de første 2 aflæses.")
 await expect(field(page,'Butik')).toHaveValue('Demo El')
 await back(page)
 await open(page,'Stort_bilag.pdf')
 await expect(view(page)).toContainText('Filen kan ikke aflæses.')
 await expect(field(page,'Total')).toHaveValue('')
})

test('typing is never saved without approving',async({page})=>{
 await open(page,'IMG_8142.jpg')
 await field(page,'Butik').fill('Andet')
 await back(page)
 const asked=page.getByRole('dialog')
 await expect(asked.getByRole('button')).toHaveText(['Bliv her','Kassér'])
 await asked.getByRole('button',{name:'Kassér'}).click()
 await expect(page.getByRole('button',{name:'Vis IMG_8142.jpg'})).toBeFocused()
 await expect(card(page,'IMG_8142.jpg')).toContainText('Torvehallen')
 await open(page,'IMG_8142.jpg')
 await expect(field(page,'Butik')).toHaveValue('Torvehallen')
 // A receipt keeps its three choices.
 await back(page)
 await page.getByRole('tab',{name:'Kvitteringer',exact:true}).click()
 await page.getByRole('button',{name:/Åbn kvittering IMG_0416/}).click()
 await field(page,'Butik').fill('Andet')
 await page.getByRole('button',{name:'← Alle kvitteringer'}).click()
 await expect(asked.getByRole('button')).toHaveText(['Bliv her','Kassér','Gem og fortsæt'])
})

const add=async(page,...names)=>{
 await view(page).getByRole('button',{name:'+ Tilføj billede'}).click()
 const popup=page.getByRole('dialog')
 for(const name of names)await popup.getByRole('checkbox',{name}).check()
 await popup.getByRole('button',{name:'Tilføj ('+names.length+')'}).click()
 await expect(popup).toBeHidden()
}

test('the list has no buttons and nothing to tick; a card opens the page',async({page})=>{
 const inbox=page.locator('#inbox')
 await expect(inbox.getByRole('button',{name:/Godkend som kvittering|Opret kvittering/})).toHaveCount(0)
 await expect(inbox.getByRole('checkbox')).toHaveCount(0)
 await expect(page.locator('#inbox .rank,#creation,#approval')).toHaveCount(0)
 await expect(inbox).not.toContainText('Markér')
 // Anywhere on the card, also the white area under the name.
 const box=await card(page,'SCAN_03.jpg').boundingBox()
 await card(page,'SCAN_03.jpg').click({position:{x:box.width/2,y:box.height-8},force:true})
 await expect(field(page,'Butik')).toBeVisible()
})

test('pictures added on the page leave the list, and the receipt still waits',async({page})=>{
 await open(page,'IMG_8142.jpg')
 await field(page,'Butik').fill('Samlet')
 await add(page,'SCAN_03.jpg')
 await expect(view(page).getByRole('heading',{name:'Én kvittering · 2 billeder'})).toBeVisible()
 // Adding does not disturb what is typed.
 await expect(field(page,'Butik')).toHaveValue('Samlet')
 await expect(view(page).locator('.save-row button')).toHaveText(['Gem og godkend kvittering'])
 await page.getByRole('button',{name:'← Uidentificerede billeder'}).click()
 await page.getByRole('dialog').getByRole('button',{name:'Kassér'}).click()
 await expect(card(page,'SCAN_03.jpg')).toHaveCount(0)
 await expect(card(page,'IMG_8142.jpg')).toContainText('2 billeder')
 await expect(page.locator('#image-count')).toHaveText('7')
 await expect(rows(page)).toHaveCount(12)
 await open(page,'IMG_8142.jpg')
 await approve(page)
 await page.getByRole('button',{name:'← Alle kvitteringer'}).click()
 await expect(rows(page)).toHaveCount(13)
 await expect(rows(page).filter({has:page.getByRole('button',{name:/IMG_8142/})})).toContainText('2 billeder')
})

test('a picture taken out before approval returns to the list, also the first one',async({page})=>{
 await open(page,'IMG_8142.jpg')
 await add(page,'SCAN_03.jpg','IMG_8143.jpg')
 await expect(page.locator('#image-count')).toHaveText('6')
 await view(page).getByRole('button',{name:'Forrige billede'}).click()
 await view(page).getByRole('button',{name:'Tag ud: IMG_8142.jpg'}).click()
 await page.getByRole('dialog').getByRole('button',{name:'Tag ud'}).click()
 await expect(view(page).getByRole('heading',{name:'Én kvittering · 2 billeder'})).toBeVisible()
 await expect(page.locator('#image-count')).toHaveText('7')
 await back(page)
 await expect(card(page,'IMG_8142.jpg')).not.toContainText('billeder')
 await expect(card(page,'SCAN_03.jpg')).toContainText('2 billeder')
 await expect(card(page,'IMG_8143.jpg')).toHaveCount(0)
})

for(const from of ['a picture that is not approved','an approved receipt'])test('the date has the date picker on '+from+', and can still be typed',async({page})=>{
 const approved=from==='an approved receipt'
 if(approved){
  await page.getByRole('tab',{name:'Kvitteringer',exact:true}).click()
  await page.getByRole('button',{name:/Åbn kvittering IMG_0416/}).click()
 }else await open(page,'IMG_8143.jpg')
 const date=field(page,'Dato'),picker=view(page).getByLabel('Vælg kvitterings-dato i kalender')
 const before=await date.inputValue()
 expect(before).toMatch(/^\d\d-\d\d-2026$/)
 // The picker opens on the written date and writes dd-MM-yyyy back.
 await picker.focus()
 await expect(picker).toHaveValue(before.split('-').reverse().join('-'))
 await picker.fill('2026-12-03')
 await expect(date).toHaveValue('03-12-2026')
 await date.fill('04-12-2026')
 await picker.focus()
 await expect(picker).toHaveValue('2026-12-04')
 await view(page).locator('.save-row button').click()
 await expect(field(page,'Dato')).toHaveValue('04-12-2026')
})

test('a date that was not read stays empty in the field and the picker',async({page})=>{
 await open(page,'SCAN_08.jpg')
 const picker=view(page).getByLabel('Vælg kvitterings-dato i kalender')
 await expect(field(page,'Dato')).toHaveValue('')
 await picker.focus()
 await expect(picker).toHaveValue('')
 await expect(field(page,'Dato')).toHaveValue('')
 await approve(page)
 await expect(field(page,'Dato')).toHaveValue('')
 await expect(view(page).locator('.title-line')).toContainText('uden dato')
})

test('the whole date can be read in its field at every width',async({page})=>{
 await open(page,'IMG_8143.jpg')
 for(const width of [360,414,600,768,1024,1440]){
  await page.setViewportSize({width,height:900})
  expect(await field(page,'Dato').evaluate(input=>input.scrollWidth-input.clientWidth),'at '+width).toBeLessThanOrEqual(0)
 }
})
