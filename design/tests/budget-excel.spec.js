const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// Økonomi · Budget to and from Excel. The mockup reads and writes no file: the figures it "imports" are made up.
const mockup=pathToFileURL(resolve('../index.html')).href
let errors

const open=async page=>{
 await page.goto(mockup)
 await page.getByRole('button',{name:'Økonomi',exact:true}).click()
 await page.getByRole('tab',{name:'Budget',exact:true}).click()
}
test.beforeEach(async({page})=>{
 errors=[]
 await page.clock.setFixedTime(new Date('2026-05-15T12:00:00'))
 page.on('pageerror',e=>errors.push(e.message))
 await open(page)
})
test.afterEach(async({page})=>{
 expect(errors).toEqual([])
 expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth)).toBeLessThanOrEqual(0)
})

const dialog=page=>page.getByRole('dialog')
const work=async locator=>{await locator.click();await expect(locator.page().locator('[aria-busy=true]')).toHaveCount(0)}
const action=(page,name)=>page.locator('.bud-actions').getByRole('button',{name,exact:true})
const years=page=>page.locator('#budget').getByLabel('År',{exact:true})
const cell=(page,name,month)=>page.locator('.bud-grid tr').filter({has:page.locator('th[scope=row]').getByText(name,{exact:true})}).locator('td').nth(month-1)
const file=(page,name)=>dialog(page).getByLabel('Regneark').setInputFiles({name,mimeType:'application/octet-stream',buffer:Buffer.from('synthetic')})
const choose=async(page,year,name='budget.xlsx')=>{
 await action(page,'Importér fra Excel').click()
 await dialog(page).getByLabel('År',{exact:true}).fill(String(year))
 if(name)await file(page,name)
 await work(dialog(page).getByRole('button',{name:'Importér',exact:true}))
}

test('Ny udgift stands first and Gem last, with the Excel buttons before Ny sektion',async({page})=>{
 await expect(page.locator('.bud-actions button')).toHaveText(['Ny udgift','Importér fra Excel','Eksportér til Excel','Ny sektion','Gem'])
 const colour=name=>action(page,name).evaluate(e=>getComputedStyle(e).backgroundColor)
 expect(await colour('Ny udgift')).toBe(await colour('Ny sektion'))
 expect(await colour('Gem')).not.toBe(await colour('Ny sektion'))
})

test('a new year is imported as changes that wait for Gem',async({page})=>{
 await choose(page,2027)
 await expect(dialog(page)).toHaveCount(0)
 await expect(years(page)).toHaveValue('2027')
 await expect(action(page,'Gem')).toBeEnabled()
 await open(page)
 await expect(years(page).locator('option')).toHaveText(['2026'])
 await choose(page,2027)
 await work(action(page,'Gem'))
 await open(page)
 await expect(years(page).locator('option')).toHaveText(['2026','2027'])
})

test('an existing year is replaced only after the question',async({page})=>{
 await choose(page,2026)
 await expect(dialog(page)).toContainText('Erstat budgettet for 2026?')
 await dialog(page).getByRole('button',{name:'Annuller'}).click()
 await expect(action(page,'Gem')).toBeDisabled()
 await expect(cell(page,'Internet',1)).toHaveText('-299,00')
 await choose(page,2026)
 await work(dialog(page).getByRole('button',{name:'Erstat',exact:true}))
 await expect(cell(page,'Internet',1)).toHaveText('-319,00')
 await expect(action(page,'Gem')).toBeEnabled()
 await open(page)
 await expect(cell(page,'Internet',1)).toHaveText('-299,00')
})

test('a missing or wrongly built file, or a wrong year, changes nothing',async({page})=>{
 await choose(page,2027,'')
 await expect(dialog(page).getByRole('alert')).toContainText('Vælg en fil')
 await file(page,'noter.txt')
 await work(dialog(page).getByRole('button',{name:'Importér',exact:true}))
 await expect(dialog(page).getByRole('alert')).toContainText('ikke samme opbygning')
 await file(page,'budget.xlsx')
 await dialog(page).getByLabel('År',{exact:true}).fill('27')
 await work(dialog(page).getByRole('button',{name:'Importér',exact:true}))
 await expect(dialog(page).getByRole('alert')).toContainText('Skriv et år')
 await dialog(page).getByRole('button',{name:'Annuller'}).click()
 await expect(action(page,'Gem')).toBeDisabled()
 await expect(years(page).locator('option')).toHaveText(['2026'])
})

test('a budget can be imported when there is none',async({page})=>{
 await page.getByRole('button',{name:'Slet år',exact:true}).click()
 await work(dialog(page).getByRole('button',{name:'Slet',exact:true}))
 await expect(page.locator('.bud-actions button')).toHaveText(['Importér fra Excel','Gem'])
 await choose(page,2026)
 await expect(cell(page,'Internet',1)).toHaveText('-319,00')
})

test('export says which year and file it would be',async({page})=>{
 await action(page,'Eksportér til Excel').click()
 await expect(dialog(page)).toContainText('budget-2026.xlsx')
 await expect(dialog(page)).toContainText('formler')
 await expect(dialog(page)).toContainText('Ingen fil')
 await dialog(page).getByRole('button',{name:'Luk'}).click()
 await expect(dialog(page)).toHaveCount(0)
 await expect(action(page,'Gem')).toBeDisabled()
})

const exported=async page=>{await action(page,'Eksportér til Excel').click();return dialog(page)}

test('the export says which months it holds and what it is built like',async({page})=>{
 const all=await exported(page)
 for(const text of ['Jan–Dec','divideret med 12','Decembers budgetterede overførsel','grøn','orange','Underposter','skjult','formler'])await expect(all).toContainText(text)
 await all.getByRole('button',{name:'Luk'}).click()
 // A year that begins later: the columns start at the first month with an amount.
 await page.getByRole('button',{name:'Nyt år',exact:true}).click()
 await dialog(page).getByLabel('Start med').selectOption({label:'Tomt budget'})
 await work(dialog(page).getByRole('button',{name:'Gem',exact:true}))
 await cell(page,'Overførsel',5).getByRole('button').click()
 await cell(page,'Overførsel',5).getByRole('textbox').fill('1000')
 await page.keyboard.press('Enter')
 const later=await exported(page)
 await expect(later).toContainText('Maj–Dec')
 await expect(later).toContainText('divideret med 8')
})

test('a line with parts counts once in the expenses of July',async({page})=>{
 const number=async name=>Number((await cell(page,name,7).textContent()).replace(/\./g,'').replace(',','.'))
 await page.getByRole('button',{name:'Nyt år',exact:true}).click()
 await dialog(page).getByLabel('Start med').selectOption({label:'Tomt budget'})
 await work(dialog(page).getByRole('button',{name:'Gem',exact:true}))
 await action(page,'Ny sektion').click()
 await dialog(page).getByLabel('Navn').fill('Bolig')
 await work(dialog(page).getByRole('button',{name:'OK',exact:true}))
 const add=async(name,amount,part)=>{
  await action(page,'Ny udgift').click()
  await dialog(page).getByLabel('Navn').fill(name)
  if(part)await dialog(page).getByLabel('Del af').selectOption({label:part})
  await dialog(page).getByLabel('Beløb, kr.').fill(amount)
  await work(dialog(page).getByRole('button',{name:'OK',exact:true}))
 }
 // The first part keeps what the line had, as the part Øvrigt.
 await add('Husleje','-100')
 await add('Varme','-50','Husleje')
 await add('Internet','-10')
 expect(await number('Husleje')).toBe(-150)
 expect(await number('Udgifter i alt')).toBe(-160)
 expect(await number('I alt bolig')).toBe(-160)
})
