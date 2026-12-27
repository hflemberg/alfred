const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// Finding a match when nothing fits, searching links, comment keys and the kept receipt list. All data is the mockup's own.
const mockup=pathToFileURL(resolve('../index.html')).href
const dialog=page=>page.locator('#match-dialog')
const choices=page=>dialog(page).getByRole('button',{name:/^Vælg /})
const search=page=>dialog(page).getByLabel('Søg')
const noOverflow=async page=>{
 expect(await dialog(page).evaluate(element=>element.scrollWidth>element.clientWidth)).toBe(false)
 expect(await dialog(page).locator('.found').evaluate(element=>element.scrollWidth>element.clientWidth)).toBe(false)
}
async function receipts(page){
 await page.goto(mockup)
 await page.getByRole('button',{name:'Kvitteringer',exact:true}).click()
}
const openReceipt=(page,store)=>page.locator('#receipt-list').getByRole('button',{name:new RegExp('Åbn kvittering .*'+store)}).click()
async function account(page){
 await page.goto(mockup+'#konto')
}
const line=(page,name)=>page.locator('#entries .listrow').filter({hasText:name})

test('a receipt that nothing fits lists every free posting, with filters that narrow it',async({page})=>{
 await receipts(page)
 await openReceipt(page,'IKEA')
 await page.getByRole('button',{name:'Tilføj match med en bankpostering'}).click()
 await expect(dialog(page)).not.toContainText('passer')
 await expect(dialog(page).getByRole('columnheader')).toHaveText(['Dato','Tekst','Konto','Beløb'])
 const all=await choices(page).count()
 expect(all).toBeGreaterThan(15)
 // The list scrolls by itself, under the filters.
 expect(await dialog(page).locator('.found').evaluate(element=>element.scrollHeight>element.clientHeight)).toBe(true)
 await noOverflow(page)
 await dialog(page).getByRole('combobox',{name:'Konto'}).selectOption({label:'Lån til Dan'})
 await expect(choices(page)).toHaveCount(1)
 await dialog(page).getByRole('combobox',{name:'Konto'}).selectOption({label:'Alle konti'})
 await dialog(page).getByLabel('Vis').selectOption({label:'Indbetalinger'})
 for(const amount of await dialog(page).locator('tbody .amount').allTextContents())expect(amount).toContain('+')
 await dialog(page).getByLabel('Vis').selectOption({label:'Udbetalinger'})
 for(const amount of await dialog(page).locator('tbody .amount').allTextContents())expect(amount).toContain('−')
 await search(page).fill('husleje')
 await expect(dialog(page).locator('p')).toHaveText(['Ingen ledige posteringer matcher søgningen.'])
 await search(page).fill('gavebutikken')
 await expect(choices(page)).toHaveCount(1)
 await expect(search(page)).toBeFocused()
 await choices(page).click()
 await expect(dialog(page)).toBeHidden()
 await expect(page.locator('.tag')).toContainText('ikke gemt')
})

test('a posting that nothing fits lists every free receipt, narrowed by search and money back',async({page})=>{
 await account(page)
 await line(page,'Gavebutikken').locator('button[data-tx]').click()
 await expect(dialog(page)).not.toContainText('passer')
 await expect(dialog(page).getByLabel('Konto')).toHaveCount(0)
 await expect(dialog(page).getByRole('columnheader')).toHaveText(['Dato','Butik','Beløb'])
 expect(await choices(page).count()).toBeGreaterThan(5)
 await noOverflow(page)
 await dialog(page).getByLabel('Vis').selectOption({label:'Indbetalinger'})
 await expect(dialog(page).locator('tbody .what')).toHaveText(['Magasin','Magasin'])
 await dialog(page).getByLabel('Vis').selectOption({label:'Alle kvitteringer'})
 await search(page).fill('jysk')
 await expect(choices(page)).toHaveCount(1)
 await choices(page).click()
 await expect(dialog(page)).toBeHidden()
 await line(page,'Gavebutikken').locator('button[data-tx]').click()
 await expect(dialog(page).locator('tbody .what')).toContainText('JYSK')
})

test('a posting that something fits still lists only that',async({page})=>{
 await account(page)
 await line(page,'Kvickly').locator('button[data-tx]').click()
 await expect(choices(page)).toHaveCount(1)
 await expect(search(page)).toHaveCount(0)
})

test('the link popup can be searched within its account and direction',async({page})=>{
 await account(page)
 await line(page,'Gavebutikken').locator('button[data-link]').click()
 await search(page).fill('mobilepay')
 await expect(choices(page)).toHaveCount(2)
 await dialog(page).getByLabel('Vis').selectOption({label:'Udbetalinger'})
 await expect(choices(page)).toHaveCount(1)
 await search(page).fill('findes ikke')
 await expect(dialog(page).locator('p')).toHaveText(['Ingen ledige posteringer matcher søgningen.'])
 await search(page).fill('200,00')
 await expect(choices(page)).toHaveCount(1)
 await noOverflow(page)
})

test('Enter saves a comment on a posting and Shift+Enter makes a new line',async({page})=>{
 await account(page)
 await page.getByRole('button',{name:/^Tilføj kommentar til .*Gavebutikken/}).click()
 const area=page.getByRole('textbox',{name:'Kommentar'})
 await area.pressSequentially('Første')
 await area.press('Shift+Enter')
 await area.pressSequentially('Anden')
 await expect(area).toHaveValue('Første\nAnden')
 await area.press('Enter')
 await expect(area).toHaveCount(0)
 await page.getByRole('button',{name:/^Kommentar til .*Gavebutikken/}).click()
 await expect(area).toHaveValue('Første\nAnden')
})

test('after matching and saving, the receipt list keeps its filter and scroll position',async({page})=>{
 await page.setViewportSize({width:page.viewportSize().width,height:500})
 await receipts(page)
 await page.locator('#receipt-toggle').click()
 await page.locator('#receipt-term').fill('img')
 const rows=page.locator('#receipt-list tbody tr:not([hidden])'),count=await rows.count()
 await openRowAndReturn('Kvickly','Gem')
 await openRowAndReturn('Café Berlin','Gem og fortsæt')
 async function openRowAndReturn(store,how){
  const button=page.locator('#receipt-list').getByRole('button',{name:new RegExp('Åbn kvittering .*'+store)}).first()
  await button.evaluate(element=>element.scrollIntoView({block:'center'}))
  const before=await page.evaluate(()=>scrollY)
  expect(before).toBeGreaterThan(0)
  await button.click()
  await page.locator('.tag').click()
  await choices(page).first().click()
  if(how==='Gem'){
   await page.getByRole('button',{name:'Gem',exact:true}).click()
    await expect(page.getByRole('link',{name:'Gå til posteringen'})).toBeVisible()
   await page.locator('#receipt-back').click()
  }else{
   await page.locator('#receipt-back').click()
   await page.getByRole('button',{name:how}).click()
  }
  await expect(page.locator('#receipt-term')).toHaveValue('img')
  await expect(rows).toHaveCount(count)
  await expect.poll(()=>page.evaluate(()=>scrollY)).toBe(before)
 }
})
