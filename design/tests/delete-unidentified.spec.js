const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// Deleting a receipt that is not approved yet, which also removes its pictures from Google Drive. All data is made up.
let errors

test.beforeEach(async({page})=>{
 errors=[]
 await page.clock.setFixedTime(new Date('2026-12-19T10:00:00Z'))
 page.on('pageerror',e=>errors.push(e.message))
 await page.goto(pathToFileURL(resolve('../index.html')).href)
 await page.getByRole('button',{name:'Økonomi',exact:true}).click(); await page.getByRole('tab',{name:'Kvitteringer',exact:true}).click()
 await page.getByRole('tab',{name:'Uidentificerede billeder'}).click()
})
test.afterEach(async({page})=>{
 expect(errors).toEqual([])
 expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth)).toBeLessThanOrEqual(0)
})

const view=page=>page.locator('#receipt-view')
const cards=page=>page.locator('#inbox-list li')
const card=(page,name)=>page.locator('#inbox-list li[data-name="'+name+'"]')
const open=(page,name)=>page.getByRole('button',{name:'Vis '+name,exact:true}).click()
const remove=page=>view(page).getByRole('button',{name:'Slet kvittering'})
const dialog=page=>page.getByRole('dialog')

test('asks first, and cancel or a click outside changes nothing',async({page})=>{
 const before=await cards(page).count()
 await open(page,'IMG_8143.jpg')
 await remove(page).click()
 await expect(dialog(page).getByRole('heading')).toHaveText('Slet kvitteringen?')
 await expect(dialog(page).locator('p')).toHaveText('Billedet flyttes til mappen "Slettet" i Google Drev. Det, du har skrevet på kvitteringen, slettes for altid.')
 await expect(dialog(page).getByRole('button',{name:'Annuller'})).toBeFocused()
 await dialog(page).getByRole('button',{name:'Annuller'}).click()
 await expect(dialog(page)).toBeHidden()
 await remove(page).click()
 // Beside the popup, on the shade.
 await page.mouse.click(page.viewportSize().width-4,page.viewportSize().height-4)
 await expect(dialog(page)).toBeHidden()
 await page.getByRole('button',{name:'← Uidentificerede billeder'}).click()
 await expect(cards(page)).toHaveCount(before)
})

test('deleting shows a spinner, then the picture is gone from the list',async({page})=>{
 const before=await cards(page).count()
 await open(page,'IMG_8143.jpg')
 // Something typed and not saved is not asked about again.
 await view(page).getByLabel('Butik',{exact:true}).fill('Noget andet')
 await remove(page).click()
 const go=dialog(page).getByRole('button',{name:'Slet',exact:true})
 await go.click()
 await expect(dialog(page).locator('[aria-busy=true]')).toBeVisible()
 await expect(dialog(page)).toBeHidden()
 await expect(cards(page)).toHaveCount(before-1)
 await expect(card(page,'IMG_8143.jpg')).toHaveCount(0)
 await expect(page.locator('#image-count')).toHaveText(String(before-1))
})

test('a receipt of several pictures deletes all of them, and says how many',async({page})=>{
 const before=await cards(page).count()
 await open(page,'IMG_8143.jpg')
 await view(page).getByRole('button',{name:'+ Tilføj billede'}).click()
 await dialog(page).getByRole('checkbox',{name:'SCAN_07.jpg'}).check()
 await dialog(page).getByRole('button',{name:'Tilføj (1)'}).click()
 await expect(dialog(page)).toBeHidden()
 await remove(page).click()
 await expect(dialog(page).locator('p')).toHaveText('Alle 2 billeder flyttes til mappen "Slettet" i Google Drev. Det, du har skrevet på kvitteringen, slettes for altid.')
 await dialog(page).getByRole('button',{name:'Slet',exact:true}).click()
 await expect(card(page,'IMG_8143.jpg')).toHaveCount(0)
 await expect(card(page,'SCAN_07.jpg')).toHaveCount(0)
 await expect(cards(page)).toHaveCount(before-2)
})

test('a picture that cannot be moved stays, with the reason',async({page})=>{
 const before=await cards(page).count()
 await page.evaluate(()=>{const drive=document.getElementById('demo-drive');drive.value='move';drive.dispatchEvent(new Event('change',{bubbles:true}))})
 await page.getByRole('tab',{name:'Uidentificerede billeder'}).click()
 await open(page,'IMG_8143.jpg')
 await remove(page).click()
 await dialog(page).getByRole('button',{name:'Slet',exact:true}).click()
 await expect(view(page).getByRole('alert')).toHaveText('Kvitteringen blev ikke slettet. Billedet kunne ikke flyttes til mappen "Slettet" i Google Drev. Kontrollér, at mappen findes, og at Alfreds tjenestekonto er redaktør på kvitteringsmappen.')
 await expect(dialog(page)).toBeHidden()
 await page.getByRole('button',{name:'← Uidentificerede billeder'}).click()
 await expect(cards(page)).toHaveCount(before)
})

test('an approved receipt has no delete button',async({page})=>{
 await page.getByRole('tab',{name:'Kvitteringer',exact:true}).click()
 await page.locator('#receipt-list tbody').getByRole('button',{name:/Åbn kvittering [^,]*IMG_0416/}).click()
 await expect(view(page).getByRole('button',{name:'Opløs kvitteringen'})).toBeVisible()
 await expect(remove(page)).toHaveCount(0)
})
