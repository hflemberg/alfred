const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// The Valuta field decides the currency of everything the receipt page says about the receipt. All data is made up.
let errors

test.beforeEach(async({page})=>{
 errors=[]
 await page.clock.setFixedTime(new Date('2026-12-19T10:00:00Z'))
 page.on('pageerror',e=>errors.push(e.message))
 await page.goto(pathToFileURL(resolve('../index.html')).href)
 await page.getByRole('button',{name:'Økonomi',exact:true}).click(); await page.getByRole('tab',{name:'Kvitteringer',exact:true}).click()
})
test.afterEach(()=>expect(errors).toEqual([]))

const view=page=>page.locator('#receipt-view')
const field=(page,name)=>view(page).getByLabel(name,{exact:true})
const sum=page=>view(page).locator('table.lines tfoot .amount')
const inbox=page=>page.getByRole('tab',{name:'Uidentificerede billeder'}).click()
const review=async page=>{await inbox(page);await page.getByRole('button',{name:'Vis IMG_8143.jpg',exact:true}).click()}

test('the review page shows the line total in the currency being typed',async({page})=>{
 await review(page)
 await expect(sum(page)).toHaveText('57,50 kr.')
 await field(page,'Valuta').fill('eur')
 await expect(sum(page)).toHaveText('57,50 EUR')
 await field(page,'Total').fill('60,00')
 await expect(sum(page)).toHaveText('57,50 EURKvitteringen: 60,00 EUR')
 // A half typed code decides nothing yet; an empty field is Danish kroner.
 await field(page,'Valuta').fill('SE')
 await expect(sum(page)).toHaveText('57,50 EURKvitteringen: 60,00 EUR')
 await field(page,'Valuta').fill('SEK')
 await expect(sum(page)).toHaveText('57,50 SEKKvitteringen: 60,00 SEK')
 await field(page,'Valuta').fill('')
 await expect(sum(page)).toHaveText('57,50 kr.Kvitteringen: 60,00 kr.')
})

test('the saved currency is shown in the list, on the receipt and on the match',async({page})=>{
 await review(page)
 await view(page).getByRole('button',{name:'Gem og godkend kvittering'}).click()
 await page.getByRole('tab',{name:'Kvitteringer',exact:true}).click()
 const open=page.locator('#receipt-list tbody').getByRole('button',{name:/Åbn kvittering [^,]*IMG_8143/})
 await open.click()
 await view(page).getByRole('button',{name:'Tilføj match med en bankpostering'}).click()
 await page.getByRole('dialog').getByRole('button',{name:/^Vælg /}).first().click()
 await expect(page.getByRole('dialog')).toBeHidden()
 await expect(view(page).locator('.booked')).toHaveCount(0)
 await field(page,'Valuta').fill('EUR')
 await expect(sum(page)).toHaveText('57,50 EUR')
 await expect(view(page).locator('.booked')).toHaveText(/^Bogført .* kr\.$/)
 await field(page,'Valuta').fill('DKK')
 await expect(view(page).locator('.booked')).toHaveCount(0)
 await field(page,'Valuta').fill('EUR')
 await view(page).getByRole('button',{name:'Gem',exact:true}).click()
 await expect(open).toHaveAccessibleName(/57,50 EUR$/)
 await open.click()
 await expect(field(page,'Valuta')).toHaveValue('EUR')
 await expect(sum(page)).toHaveText('57,50 EUR')
})
