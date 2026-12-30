const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// Økonomi: a month of the budget can be locked from Budget status, and the question of Opdater i budget.
// All data here is made up.
const mockup=pathToFileURL(resolve('../index.html')).href
let errors

const tab=(page,name)=>page.getByRole('tab',{name,exact:true}).click()
const open=async page=>{
 await page.goto(mockup)
 await page.getByRole('button',{name:'Økonomi',exact:true}).click()
 await tab(page,'Budget status')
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

const status=page=>page.locator('#budget-status')
const dialog=page=>page.getByRole('dialog')
const idle=page=>expect(page.locator('[aria-busy=true]')).toHaveCount(0)
const work=async locator=>{await locator.click();await idle(locator.page())}
const line=(page,name)=>status(page).locator('li').filter({has:page.locator('.name').getByText(name,{exact:true})})
const link=async(page,name,text)=>{
 await line(page,name).locator('.status button').click()
 await page.locator('#match-dialog').getByLabel('Tekst').fill(text)
 await work(page.locator('#match-dialog .choose tbody tr:not(.used) button').first())
}
const row=(page,name)=>page.locator('.bud-grid tr').filter({has:page.locator('th[scope=row]').getByText(name,{exact:true})})
const cell=(page,name,month)=>row(page,name).locator('td').nth(month-1)
const head=(page,month)=>page.locator('.bud-grid thead th').nth(month)
const lock=page=>status(page).getByRole('button',{name:'Lås budget',exact:true})
const unlock=page=>status(page).getByRole('button',{name:'Lås op',exact:true})
const type=async(page,name,month,text)=>{
 await cell(page,name,month).evaluate(e=>e.scrollIntoView({block:'center'}))
 await cell(page,name,month).getByRole('button').click()
 await cell(page,name,month).getByRole('textbox').fill(text)
 await page.keyboard.press('Enter')
}
const save=page=>page.locator('.bud-actions').getByRole('button',{name:'Gem',exact:true})

// The question of Opdater i budget.
const ask=async(page,name)=>line(page,name).getByRole('button',{name:'Opdater i budget for '+name}).click()
const facts=page=>dialog(page).locator('.bud-facts tr').evaluateAll(rows=>rows.map(r=>[...r.cells].map(c=>c.textContent)))

test('Opdater i budget shows a small table and one button, with no month names on buttons',async({page})=>{
 await link(page,'Fitness','mobil')
 await ask(page,'Fitness')
 const rows=await facts(page)
 expect(rows.map(r=>r[0])).toEqual(['Post','Måned','Beløb','Nyt beløb'])
 expect(rows[0][1]).toMatch(/^.+ - Fitness$/)
 expect(rows.slice(1).map(r=>r[1])).toEqual(['Maj 2026','Kr. −349,00','Kr. −199,00'])
 await expect(dialog(page).locator('.bud-facts th[scope=row]')).toHaveCount(4)
 await expect(dialog(page).getByRole('button')).toHaveText(['Annuller','Opdater'])
 await expect(dialog(page).getByRole('radio',{name:'Kun denne måned'})).toBeChecked()
 await expect(dialog(page).getByRole('radio',{name:'Denne og følgende måneder'})).not.toBeChecked()
 const title=await dialog(page).getByRole('heading').boundingBox(),table=await dialog(page).locator('.bud-facts').boundingBox()
 expect(table.y-title.y-title.height).toBeGreaterThanOrEqual(16)
})

test('the transfer has no section, and December has no choice',async({page})=>{
 await status(page).getByLabel('Måned').selectOption('12')
 await link(page,'Fitness','mobil')
 await ask(page,'Fitness')
 await expect(dialog(page).getByRole('radio')).toHaveCount(0)
 await expect(dialog(page).getByRole('button')).toHaveText(['Annuller','Opdater'])
 expect((await facts(page))[1]).toEqual(['Måned','Dec 2026'])
})

test('Lås budget locks the chosen month at once, and the button unlocks it again',async({page})=>{
 await lock(page).click()
 await expect(status(page).locator('.stat-lock')).toHaveAttribute('aria-busy','true')
 await idle(page)
 await expect(unlock(page)).toBeFocused()
 await status(page).getByLabel('Måned').selectOption('6')
 await expect(lock(page)).toBeVisible()
 await open(page)
 await expect(unlock(page)).toBeVisible()
 await tab(page,'Budget')
 await expect(head(page,5).locator('svg')).toHaveCount(1)
 await expect(head(page,5)).toHaveText('Maj')
 await expect(head(page,5)).toHaveAccessibleName('Maj, låst')
 await expect(page.locator('.bud-grid thead svg')).toHaveCount(1)
 const icon=await head(page,5).locator('svg').boundingBox(),text=await head(page,5).locator('.bud-month').boundingBox()
 expect(icon.x+icon.width).toBeLessThanOrEqual(text.x)
 expect(Math.abs(icon.y+icon.height/2-text.y-text.height/2)).toBeLessThan(4)
 await tab(page,'Budget status')
 await work(unlock(page))
 await tab(page,'Budget')
 await expect(page.locator('.bud-grid thead svg')).toHaveCount(0)
 await expect(cell(page,'Fitness',5).getByRole('button')).toHaveCount(1)
})

test('no cell of a locked month can be edited, and the other months still can',async({page})=>{
 await work(lock(page))
 await tab(page,'Budget')
 await expect(page.locator('.bud-grid tbody tr td:nth-child(6) button, .bud-grid tbody tr td:nth-child(6) input')).toHaveCount(0)
 await expect(cell(page,'Fitness',6).getByRole('button')).toHaveCount(1)
 // The arrow keys go past it.
 await cell(page,'Fitness',4).getByRole('button').focus()
 await page.keyboard.press('ArrowRight')
 await expect(cell(page,'Fitness',6).getByRole('button')).toBeFocused()
})

test('the popup of a cost cannot change a locked month',async({page})=>{
 await work(lock(page))
 await tab(page,'Budget')
 await page.getByRole('button',{name:'Fitness',exact:true}).click()
 await expect(dialog(page).getByRole('checkbox',{name:'Maj',exact:true})).toBeDisabled()
 await dialog(page).getByLabel('Beløb, kr.').fill('-400')
 await dialog(page).getByLabel('Gentagelse').selectOption('quarter')
 await dialog(page).getByLabel('Gentagelse').selectOption('all')
 await work(dialog(page).getByRole('button',{name:'OK'}))
 await expect(cell(page,'Fitness',5)).toHaveText('-349,00')
 await expect(cell(page,'Fitness',6)).toHaveText('-400,00')
 await page.getByRole('button',{name:'Ny udgift'}).click()
 await dialog(page).getByLabel('Navn').fill('Aviser')
 await dialog(page).getByLabel('Beløb, kr.').fill('-100')
 await work(dialog(page).getByRole('button',{name:'OK'}))
 await expect(cell(page,'Aviser',5)).toHaveText('')
 await expect(cell(page,'Aviser',6)).toHaveText('-100,00')
})

test('what would change a locked month from the Budget page is refused',async({page})=>{
 await work(lock(page))
 await tab(page,'Budget')
 const refused=async()=>{
  await expect(dialog(page).getByRole('heading')).toHaveText('Måneden er låst')
  await expect(dialog(page)).toContainText('Intet er ændret')
  await work(dialog(page).getByRole('button',{name:'Luk'}))
  await expect(dialog(page)).toHaveCount(0)
  await expect(cell(page,'Fitness',5)).toHaveText('-349,00')
 }
 // Deleting a cost, and moving it to another section.
 await page.getByRole('button',{name:'Fitness',exact:true}).click()
 await dialog(page).getByRole('button',{name:'Slet'}).click()
 await refused()
 await page.getByRole('button',{name:'Fitness',exact:true}).click()
 const section=dialog(page).getByLabel('Sektion'),other=await section.evaluate(s=>[...s.options].find(o=>!o.selected).value)
 await section.selectOption(other)
 await work(dialog(page).getByRole('button',{name:'OK'}))
 await refused()
 // Deleting its section.
 const before=await page.locator('.bud-grid tbody tr').count()
 await page.locator('.bud-grid tr.bud-section').filter({has:page.locator('xpath=following-sibling::tr[th[normalize-space()="Fitness"]]')}).last().locator('.bud-edit').click()
 await dialog(page).getByRole('button',{name:'Slet'}).click()
 await refused()
 await expect(page.locator('.bud-grid tbody tr')).toHaveCount(before)
 await page.getByRole('button',{name:'Slet år'}).click()
 await refused()
 await page.getByRole('button',{name:'Importér fra Excel'}).click()
 await dialog(page).getByLabel('Regneark').setInputFiles({name:'budget.xlsx',mimeType:'application/octet-stream',buffer:Buffer.from('x')})
 await work(dialog(page).getByRole('button',{name:'Importér'}))
 await refused()
})

test('Budget status still changes a locked month',async({page})=>{
 await link(page,'Fitness','mobil')
 await work(lock(page))
 await ask(page,'Fitness')
 await work(dialog(page).getByRole('button',{name:'Opdater',exact:true}))
 await expect(line(page,'Fitness').locator('.amount')).toHaveText('−199,00')
 await work(line(page,'Internet').getByRole('button',{name:'Slet i budget for Internet'}))
 await work(dialog(page).getByRole('button',{name:'Slet',exact:true}))
 await expect(line(page,'Internet')).toHaveCount(0)
 await status(page).getByRole('button',{name:/^Opret i budget/}).first().click()
 await expect(dialog(page).getByRole('checkbox',{name:'Maj',exact:true})).toBeEnabled()
})

test('unsaved changes in a month stay when it is locked, and can still be saved or discarded',async({page})=>{
 await tab(page,'Budget')
 await type(page,'Fitness',5,'-777')
 await tab(page,'Budget status')
 await work(lock(page))
 await tab(page,'Budget')
 await expect(cell(page,'Fitness',5)).toHaveText('-777,00')
 await expect(save(page)).toBeEnabled()
 await work(save(page))
 await tab(page,'Budget status')
 await expect(line(page,'Fitness').locator('.amount')).toHaveText('−777,00')
})
