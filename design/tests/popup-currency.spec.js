const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// The Valuta filter in the popup that chooses a receipt. Postings have no currency to filter on.
const mockup=pathToFileURL(resolve('../index.html')).href
const dialog=page=>page.locator('#match-dialog')
const valuta=page=>dialog(page).getByRole('combobox',{name:'Valuta'})
const rows=page=>dialog(page).locator('tbody tr')
const reset=page=>dialog(page).getByRole('button',{name:'Nulstil filtre'})
async function pick(page,term){
 await valuta(page).click()
 await valuta(page).fill(term)
 await valuta(page).press('Enter')
}

test('the receipts for a posting can be narrowed to one currency',async({page})=>{
 await page.goto(mockup+'#konto')
 await page.locator('#entries .listrow').filter({hasText:'Gavebutikken'}).locator('button[data-tx]').click()
 await expect(valuta(page)).toHaveValue('Alle')
 const all=await rows(page).count()
 await pick(page,'eur')
 await expect(valuta(page)).toHaveValue(/^EUR – /)
 await expect(dialog(page).locator('tbody .what')).toHaveText(['Café Berlin'])
 await reset(page).click()
 await expect(valuta(page)).toHaveValue('Alle')
 await expect(rows(page)).toHaveCount(all)
 await pick(page,'nok')
 await expect(dialog(page).locator('.found p')).toHaveText('Ingen ledige kvitteringer matcher søgningen.')
 // Escape closes the list first and the popup after it.
 await valuta(page).click()
 await valuta(page).press('Escape')
 await expect(dialog(page)).toBeVisible()
 await valuta(page).press('Escape')
 await expect(dialog(page)).toBeHidden()
})

test('the posting popup of a receipt has no currency field, as the bank gives none for a purchase',async({page})=>{
 await page.goto(mockup)
 await page.getByRole('button',{name:'Økonomi',exact:true}).click(); await page.getByRole('tab',{name:'Kvitteringer',exact:true}).click()
 await page.locator('#receipt-list').getByRole('button',{name:/Åbn kvittering .*IKEA/}).click()
 await page.locator('.tag').click()
 await expect(reset(page)).toBeVisible()
 await expect(valuta(page)).toHaveCount(0)
})
