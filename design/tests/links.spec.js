const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// Links between two bank transactions in the design. All data is the mockup's own.
const mockup=pathToFileURL(resolve('../index.html')).href+'#konto'
const row=(page,name)=>page.locator('#entries .listrow').filter({hasText:name})
const tag=(page,name)=>row(page,name).locator('button[data-link]')
const dialog=page=>page.locator('#match-dialog')
const account=page=>dialog(page).getByLabel('Konto')
const choices=page=>dialog(page).getByRole('button',{name:/^Vælg /})
const close=page=>dialog(page).getByRole('button',{name:'Luk'}).click()
const open=page=>page.goto(mockup)
async function linkGift(page){
 await tag(page,'Gavebutikken').click()
 await account(page).selectOption({label:'Løn'})
 await dialog(page).getByRole('button',{name:/MobilePay fra Mette/}).click()
 await expect(dialog(page)).toBeHidden()
}

test('every line has the link tag before the receipt tag, and linked pairs show it filled',async({page})=>{
 await open(page)
 const lines=page.locator('#entries .listrow')
 await expect(lines.locator('button[data-link]')).toHaveCount(await lines.count())
 await expect(tag(page,'Gavebutikken')).toHaveText('+ Link')
 await expect(tag(page,'Gavebutikken')).toHaveClass(/none/)
 expect(await tag(page,'Gavebutikken').evaluate(button=>button.nextElementSibling.dataset.tx!==undefined)).toBe(true)
 expect(await page.evaluate(()=>document.documentElement.scrollWidth>innerWidth)).toBe(false)
})

test('the popup lists the same account first, another on request, and never the line itself or a linked one',async({page})=>{
 await open(page)
 await tag(page,'Gavebutikken').click()
 await expect(dialog(page).getByRole('heading',{name:'Tilknyt postering'})).toBeVisible()
 await expect(account(page).locator('option:checked')).toHaveText('Mad & husholdning')
 await expect(dialog(page).getByRole('columnheader')).toHaveText(['Dato','Tekst','Beløb'])
 await expect(dialog(page).getByRole('button',{name:/MobilePay til Mette/})).toBeVisible()
 await expect(dialog(page).getByRole('button',{name:/Gavebutikken/})).toHaveCount(0)
 await account(page).focus()
 await account(page).selectOption({label:'Løn'})
 await expect(account(page)).toBeFocused()
 await expect(dialog(page).getByRole('button',{name:/MobilePay fra Mette/})).toBeVisible()
 await expect(dialog(page).getByRole('button',{name:/MobilePay til Mette/})).toHaveCount(0)
 // Already linked to the savings account.
 await expect(dialog(page).getByRole('button',{name:/Til opsparing/})).toHaveCount(0)
 await account(page).selectOption({label:'Lån til Dan'})
 await expect(choices(page)).toHaveCount(1)
 const box=await dialog(page).boundingBox()
 expect(box.x).toBeGreaterThanOrEqual(0)
 expect(box.x+box.width).toBeLessThanOrEqual(page.viewportSize().width)
 expect(await dialog(page).evaluate(element=>element.scrollWidth>element.clientWidth)).toBe(false)
})

test('choosing one links both ways, the other can be visited and removing clears both',async({page})=>{
 await open(page)
 await linkGift(page)
 await expect(tag(page,'Gavebutikken')).toHaveText('✓ Link')
 await expect(tag(page,'Gavebutikken')).toBeFocused()
 await tag(page,'Gavebutikken').click()
 await expect(dialog(page).getByRole('heading',{name:'Linket postering'})).toBeVisible()
 await expect(dialog(page).getByRole('columnheader')).toHaveText(['Dato','Tekst','Konto','Beløb'])
 await expect(dialog(page).locator('tbody tr')).toContainText(['MobilePay fra Mette'])
 await expect(dialog(page).locator('tbody tr')).toContainText(['Løn'])
 await expect(dialog(page).locator('tbody tr')).toContainText(['+50,00'])
 await dialog(page).getByRole('link',{name:'Gå til posteringen'}).click()
 await expect(dialog(page)).toBeHidden()
 await expect(page.locator('#total')).toContainText('Løn')
 await expect(row(page,'MobilePay fra Mette')).toHaveClass(/flash/)
 await expect(tag(page,'MobilePay fra Mette')).toBeFocused()
 await expect(tag(page,'MobilePay fra Mette')).toHaveText('✓ Link')
 await tag(page,'MobilePay fra Mette').click()
 await expect(dialog(page).locator('tbody tr')).toContainText(['Gavebutikken'])
 await dialog(page).getByRole('button',{name:'Fjern link'}).click()
 await expect(dialog(page).getByRole('button',{name:'Fjern link'})).toHaveCount(0)
 await close(page)
 await expect(tag(page,'MobilePay fra Mette')).toHaveText('+ Link')
 await tag(page,'MobilePay fra Mette').click()
 await account(page).selectOption({label:'Mad & husholdning'})
 await expect(dialog(page).getByRole('button',{name:/Gavebutikken/})).toBeVisible()
})

test('a line with a receipt can be linked too',async({page})=>{
 await open(page)
 const matched=page.locator('#entries .listrow').filter({has:page.getByRole('button',{name:/^Matchet med kvittering/})}).first()
 await matched.locator('button[data-link]').click()
 await choices(page).first().click()
 await expect(dialog(page)).toBeHidden()
 await expect(matched.locator('button[data-link]')).toHaveText('✓ Link')
 await expect(matched.getByRole('button',{name:/^Matchet med kvittering/})).toBeVisible()
})

test('the link popup looks as reviewed',async({page})=>{
 await open(page)
 await tag(page,'Gavebutikken').click()
 await account(page).selectOption({label:'Løn'})
 await expect(dialog(page)).toHaveScreenshot('link-popup.png')
})

test('every popup that lists receipts or postings shades every second line, and hover and choice stay visible',async({page})=>{
 await open(page)
 const shade='rgb(220, 232, 252)', plain='rgba(0, 0, 0, 0)', hover='rgb(197, 216, 248)', chosen='rgb(223, 244, 239)'
 const lines=dialog(page).locator('tbody tr')
 const check=async()=>{
  await page.mouse.move(0,0)
  await expect(lines.nth(1)).toBeVisible()
  await expect(lines.nth(0)).toHaveCSS('background-color',shade)
  await expect(lines.nth(1)).toHaveCSS('background-color',plain)
  for(const i of [0,1]){
   await lines.nth(i).hover()
   await expect(lines.nth(i)).toHaveCSS('background-color',hover)
  }
 }
 // Linking.
 await tag(page,'Gavebutikken').click()
 await check()
 await close(page)
 // One line alone is not shaded, and the chosen one keeps its own colour.
 await row(page,'Kvickly').getByRole('button',{name:/^Tilknyt kvittering til/}).click()
 await page.mouse.move(0,0)
 await expect(lines).toHaveCount(1)
 await expect(lines.first()).toHaveCSS('background-color',plain)
 await choices(page).first().click()
 await expect(dialog(page)).toBeHidden()
 await row(page,'Kvickly').getByRole('button',{name:/^Matchet med kvittering/}).click()
 await page.mouse.move(0,0)
 await expect(lines.first()).toHaveCSS('background-color',chosen)
 await close(page)
 // The example data gives two receipts to choose between, and two postings for one receipt.
 for(const name of ['Magasin','Bageren']){
  await row(page,name).getByRole('button',{name:/^Tilknyt kvittering til/}).click()
  await check()
  await close(page)
 }
 await page.getByRole('button',{name:'Kvitteringer',exact:true}).first().click()
 await page.locator('#receipt-list').getByRole('button',{name:/Bageren/}).last().click()
 await page.getByRole('button',{name:/Tilføj match|Skift eller fjern/}).click()
 await expect(dialog(page).getByRole('heading',{name:'Vælg postering'})).toBeVisible()
 await check()
})
