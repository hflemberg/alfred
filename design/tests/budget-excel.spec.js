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

test('the Excel buttons stand between Gem and Ny sektion',async({page})=>{
 await expect(page.locator('.bud-actions button')).toHaveText(['Gem','Importér fra Excel','Eksportér til Excel','Ny sektion','Ny udgift'])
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
 await expect(page.locator('.bud-actions button')).toHaveText(['Gem','Importér fra Excel'])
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
