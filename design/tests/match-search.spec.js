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

const openPicker=async(page,store)=>{
 await openReceipt(page,store)
 await page.locator('.tag').click()
}
const amounts=page=>dialog(page).locator('tbody .amount').allTextContents()
const number=text=>Math.abs(Number(text.replace(/[^0-9,]/g,'').replace(',','.')))
const min=page=>dialog(page).getByLabel('Min. beløb (kr.)'),max=page=>dialog(page).getByLabel('Maks. beløb (kr.)')
const text=page=>dialog(page).getByRole('searchbox')

test('the receipt picker shows the same list however close a match is, with empty filters and newest first',async({page})=>{
 await receipts(page)
 const counts=[]
 // Kvickly has a transaction that fits, IKEA has none.
 for(const store of ['Kvickly','IKEA']){
  await openPicker(page,store)
  await expect(dialog(page).getByRole('columnheader')).toHaveText(['Dato','Tekst','Konto','Beløb'])
  for(const field of [min(page),max(page),text(page),dialog(page).getByRole('combobox',{name:'Konto'}),dialog(page).getByLabel('Vis')])
   await expect(field).toHaveValue('')
  counts.push(await choices(page).count())
  await expect(dialog(page).locator('tbody tr').first()).toContainText('19. dec.')
  await dialog(page).getByRole('button',{name:'Luk'}).click()
  await page.locator('#receipt-back').click()
 }
 expect(counts[0]).toBe(counts[1])
 expect(counts[0]).toBeGreaterThan(15)
})

test('account, direction, an amount interval and the bank text narrow the list together',async({page})=>{
 await receipts(page)
 await openPicker(page,'IKEA')
 // The list scrolls by itself, under the filters.
 expect(await dialog(page).locator('.found').evaluate(element=>element.scrollHeight>element.clientHeight)).toBe(true)
 await noOverflow(page)
 const all=await choices(page).count()
 // Either end may be left empty, and the sign does not count.
 await min(page).fill('1.000,00')
 for(const amount of await amounts(page))expect(number(amount)).toBeGreaterThanOrEqual(1000)
 await min(page).fill('')
 await max(page).fill('100')
 for(const amount of await amounts(page))expect(number(amount)).toBeLessThanOrEqual(100)
 expect((await amounts(page)).join()).toContain('−')
 await min(page).fill('100,00')
 await max(page).fill('100,00')
 await expect(choices(page)).toHaveCount(1)
 await min(page).fill('101')
 await expect(dialog(page).locator('.found p')).toHaveText('Minimumsbeløbet må ikke overstige maksimumsbeløbet.')
 await min(page).fill('-5')
 await expect(dialog(page).locator('.found p')).toHaveText('Brug beløb uden fortegn, fx 1.250,50.')
 await min(page).fill('')
 await max(page).fill('')
 await expect(choices(page)).toHaveCount(all)
 await dialog(page).getByRole('combobox',{name:'Konto'}).selectOption({label:'Lån til Dan'})
 await expect(choices(page)).toHaveCount(1)
 await dialog(page).getByRole('combobox',{name:'Konto'}).selectOption({label:'Alle konti'})
 await dialog(page).getByLabel('Vis').selectOption({label:'Indbetalinger'})
 for(const amount of await amounts(page))expect(amount).toContain('+')
 await dialog(page).getByLabel('Vis').selectOption({label:'Alle posteringer'})
 // The text is the bank's own; an account name or an amount is not part of it.
 for(const term of ['Lån til Dan','200,00']){
  await text(page).fill(term)
  await expect(dialog(page).locator('.found p')).toHaveText('Ingen ledige posteringer matcher søgningen.')
 }
 await text(page).fill('dankort-køb gavebutikken')
 await expect(choices(page)).toHaveCount(1)
 await expect(text(page)).toBeFocused()
 await choices(page).click()
 await expect(dialog(page)).toBeHidden()
 await expect(page.locator('.tag')).toContainText('ikke gemt')
 // The chosen one stays on top, also when the filters leave it out.
 await page.locator('.tag').click()
 await expect(dialog(page).locator('tbody tr').first()).toContainText('✓ Valgt')
 await text(page).fill('findes ikke')
 await expect(dialog(page).locator('tbody tr')).toHaveCount(1)
 await expect(dialog(page).locator('tbody tr')).toContainText('✓ Valgt')
})

test('the filters reach past the 200 that are shown',async({page})=>{
 await receipts(page)
 await page.evaluate(()=>{for(let i=0;i<300;i++)transactions.push({id:transactions.length,day:-30-i,name:i===299?'Ældste køb':'Fyld '+i,category:'Test',value:-1000-i,account:1})})
 await openPicker(page,'IKEA')
 await expect(dialog(page).locator('tbody tr')).toHaveCount(200)
 await expect(dialog(page).locator('.found p')).toHaveText('Viser de 200 nyeste. Brug filtrene for at finde flere.')
 await text(page).fill('ældste')
 await expect(choices(page)).toHaveCount(1)
 await text(page).fill('')
 await min(page).fill('1.299')
 await max(page).fill('1.299')
 await expect(choices(page)).toHaveCount(1)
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
