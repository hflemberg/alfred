const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// Økonomi · Budget is saved on request, and Budget status can move a difference into the budget. All data here is made up.
const mockup=pathToFileURL(resolve('../index.html')).href
let errors

const tab=(page,name)=>page.getByRole('tab',{name,exact:true}).click()
const open=async page=>{
 await page.goto(mockup)
 await page.getByRole('button',{name:'Økonomi',exact:true}).click()
 await tab(page,'Budget')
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
const idle=page=>expect(page.locator('[aria-busy=true]')).toHaveCount(0)
const work=async locator=>{await locator.click();await idle(locator.page())}
const save=page=>page.locator('.bud-actions').getByRole('button',{name:'Gem',exact:true})
const unsaved=page=>page.locator('.bud-unsaved')
const row=(page,name)=>page.locator('.bud-grid tr').filter({has:page.locator('th[scope=row]').getByText(name,{exact:true})})
const cell=(page,name,month)=>row(page,name).locator('td').nth(month-1)
const type=async(page,name,month,text,key='Enter')=>{
 await cell(page,name,month).evaluate(e=>e.scrollIntoView({block:'center'}))
 await cell(page,name,month).getByRole('button').click()
 await cell(page,name,month).getByRole('textbox').fill(text)
 if(key)await page.keyboard.press(key)
}
// Would the browser ask before leaving?
const warns=page=>page.evaluate(()=>{const e=new Event('beforeunload',{cancelable:true});dispatchEvent(e);return e.defaultPrevented})

test('Gem stands left of the other buttons and is off until something is changed',async({page})=>{
 await expect(save(page)).toBeDisabled()
 await expect(unsaved(page)).toBeHidden()
 expect(await warns(page)).toBe(false)
 const buttons=page.locator('.bud-actions button')
 await expect(buttons.first()).toHaveText('Gem')
 await expect(buttons.last()).toHaveText('Ny udgift')
 const x=await Promise.all([0,1].map(async i=>(await buttons.nth(i).boundingBox()).x))
 expect(x[0]).toBeLessThan(x[1])
})

test('a change waits for Gem: it survives a reload only when saved',async({page})=>{
 await type(page,'Internet',3,'-400')
 await expect(save(page)).toBeEnabled()
 await expect(unsaved(page)).toHaveText('Ikke gemte ændringer')
 expect(await warns(page)).toBe(true)
 await open(page)
 await expect(cell(page,'Internet',3)).toHaveText('-299,00')
 await type(page,'Internet',3,'-400')
 await save(page).click()
 await expect(save(page)).toHaveAttribute('aria-busy','true')
 await idle(page)
 await expect(save(page)).toBeDisabled()
 await expect(unsaved(page)).toBeHidden()
 expect(await warns(page)).toBe(false)
 await open(page)
 await expect(cell(page,'Internet',3)).toHaveText('-400,00')
})

test('typing the old amount back leaves nothing to save',async({page})=>{
 await type(page,'Internet',3,'-400')
 await type(page,'Internet',3,'-299')
 await expect(save(page)).toBeDisabled()
})

test('Gem takes a cell that is still open with it',async({page})=>{
 await type(page,'Internet',3,'-401',null)
 await expect(save(page)).toBeEnabled()
 expect(await warns(page)).toBe(true)
 await work(save(page))
 await open(page)
 await expect(cell(page,'Internet',3)).toHaveText('-401,00')
})

test('costs and sections wait for Gem too',async({page})=>{
 await page.getByRole('button',{name:'Ny sektion',exact:true}).click()
 await dialog(page).getByLabel('Navn').fill('Ferie')
 await work(dialog(page).getByRole('button',{name:'OK',exact:true}))
 await expect(row(page,'Ferie')).toBeVisible()
 await expect(save(page)).toBeEnabled()
 await open(page)
 await expect(row(page,'Ferie')).toHaveCount(0)
})

test('unsaved changes stay when moving between pages and years',async({page})=>{
 await type(page,'Internet',3,'-400')
 await tab(page,'Budget status');await tab(page,'Konti')
 await page.getByRole('button',{name:'Indstillinger',exact:true}).click()
 await page.getByRole('button',{name:'Økonomi',exact:true}).click()
 await tab(page,'Budget')
 await expect(cell(page,'Internet',3)).toHaveText('-400,00')
 await expect(save(page)).toBeEnabled()
})

test('creating and deleting a year happen at once and leave other changes unsaved',async({page})=>{
 await type(page,'Internet',3,'-400')
 await page.getByRole('button',{name:'Nyt år',exact:true}).click()
 await work(dialog(page).getByRole('button',{name:'Gem',exact:true}))
 await expect(save(page)).toBeEnabled()
 await open(page)
 const years=page.locator('#budget').getByLabel('År',{exact:true})
 await expect(years.locator('option')).toHaveText(['2026','2027'])
 await expect(cell(page,'Internet',3)).toHaveText('-299,00')
 await type(page,'Internet',3,'-400')
 await years.selectOption('2027')
 await page.getByRole('button',{name:'Slet år',exact:true}).click()
 await work(dialog(page).getByRole('button',{name:'Slet',exact:true}))
 await expect(cell(page,'Internet',3)).toHaveText('-400,00')
 await expect(save(page)).toBeEnabled()
 await open(page)
 await expect(years.locator('option')).toHaveText(['2026'])
})

const status=page=>page.locator('#budget-status')
const line=(page,name)=>status(page).locator('li').filter({has:page.locator('.name').getByText(name,{exact:true})})
const diff=(page,name)=>line(page,name).locator('.stat-diff')
const update=(page,name)=>line(page,name).getByRole('button',{name:'Opdater i budget for '+name})
const link=async(page,name,text)=>{
 await line(page,name).getByRole('button',{name:/postering til|link for/}).click()
 await page.locator('#match-dialog').getByLabel('Tekst').fill(text)
 await work(page.locator('#match-dialog .choose tbody tr:not(.used) button').first())
}

test('a linked line shows the difference, in the far right column',async({page})=>{
 await tab(page,'Budget status')
 await expect(diff(page,'Fitness').locator('.stat-sum')).toHaveCount(0)
 await link(page,'Internet','internet')
 await expect(diff(page,'Internet')).toContainText('0,00')
 await expect(update(page,'Internet')).toHaveCount(0)
 // Less was paid than budgeted: in favour, so plus and green.
 await link(page,'Fitness','mobil')
 await expect(diff(page,'Fitness').locator('.stat-sum')).toHaveText('+150,00')
 await expect(diff(page,'Fitness').locator('.stat-sum')).toHaveClass(/pos/)
 await expect(update(page,'Fitness')).toHaveText('Opdater i budget')
 // More was paid: minus.
 await link(page,'Internet','fitness')
 await expect(diff(page,'Internet').locator('.stat-sum')).toHaveText('−349,00')
 await expect(diff(page,'Internet').locator('.stat-sum')).toHaveClass(/neg/)
 const [amount,far]=await Promise.all([line(page,'Internet').locator('.amount').boundingBox(),diff(page,'Internet').boundingBox()])
 expect(far.x+far.width).toBeGreaterThanOrEqual(amount.x+amount.width-1)
 expect(far.x>amount.x||far.y>amount.y).toBe(true)
})

test('Opdater i budget sets that month only, saves at once and keeps other changes unsaved',async({page})=>{
 await type(page,'Internet',6,'-500')
 await tab(page,'Budget status')
 await link(page,'Fitness','mobil')
 await update(page,'Fitness').click()
 await expect(update(page,'Fitness')).toHaveAttribute('aria-busy','true')
 await idle(page)
 await expect(diff(page,'Fitness').locator('.stat-sum')).toHaveText('0,00')
 await expect(update(page,'Fitness')).toHaveCount(0)
 await expect(line(page,'Fitness').locator('.amount')).toHaveText('−199,00')
 await tab(page,'Budget')
 await expect(cell(page,'Fitness',5)).toHaveText('-199,00')
 await expect(cell(page,'Fitness',6)).toHaveText('-349,00')
 await expect(cell(page,'Internet',6)).toHaveText('-500,00')
 await expect(save(page)).toBeEnabled()
 await open(page)
 await expect(cell(page,'Fitness',5)).toHaveText('-199,00')
 await expect(cell(page,'Internet',6)).toHaveText('-299,00')
 await tab(page,'Budget status')
 await expect(diff(page,'Fitness').locator('.stat-sum')).toHaveText('0,00')
})

test('an income line is updated in the same way',async({page})=>{
 await tab(page,'Budget status')
 await link(page,'Overførsel','overførsel')
 await link(page,'Overførsel','overførsel')
 const sum=diff(page,'Overførsel').locator('.stat-sum')
 await expect(sum).toHaveClass(/pos/)
 await work(update(page,'Overførsel'))
 await expect(sum).toHaveText('0,00')
 await tab(page,'Budget')
 await expect(save(page)).toBeDisabled()
})

test('a line with parts puts the difference in the sub-line Difference and stays their sum',async({page})=>{
 await type(page,'Internet',6,'-500')
 const parts=async()=>{
  await tab(page,'Budget')
  const fold=page.getByRole('button',{name:'Vis underposter for Ejerforening',exact:true})
  if(await fold.count())await fold.click()
 }
 const texts=name=>row(page,name).locator('td').allTextContents()
 await parts()
 const before=await texts('Varme aconto'),whole=await texts('Ejerforening')
 await tab(page,'Budget status')
 await link(page,'Ejerforening','mobil')
 await work(update(page,'Ejerforening'))
 await expect(diff(page,'Ejerforening').locator('.stat-sum')).toHaveText('0,00')
 await expect(line(page,'Ejerforening').locator('.amount')).toHaveText('−199,00')
 await parts()
 await expect(cell(page,'Ejerforening',5)).toHaveText('-199,00')
 await expect(row(page,'Difference')).toHaveCount(1)
 await expect(cell(page,'Difference',6)).toHaveText('')
 expect(await texts('Varme aconto')).toEqual(before)
 expect((await texts('Ejerforening'))[5]).toBe(whole[5])
 // The same sub-line takes the next difference.
 await tab(page,'Budget status')
 await link(page,'Ejerforening','streaming')
 await work(update(page,'Ejerforening'))
 await expect(line(page,'Ejerforening').locator('.amount')).toHaveText('−348,00')
 await parts()
 await expect(row(page,'Difference')).toHaveCount(1)
 await expect(cell(page,'Ejerforening',5)).toHaveText('-348,00')
 await expect(cell(page,'Internet',6)).toHaveText('-500,00')
 await expect(save(page)).toBeEnabled()
 await open(page)
 await parts()
 await expect(cell(page,'Ejerforening',5)).toHaveText('-348,00')
 await expect(cell(page,'Internet',6)).toHaveText('-299,00')
})

test('Budget status shows the saved budget, not changes that are not saved yet',async({page})=>{
 await type(page,'Internet',5,'-500')
 await tab(page,'Budget status')
 await expect(line(page,'Internet').locator('.amount')).toHaveText('−299,00')
 await tab(page,'Budget')
 await work(save(page))
 await tab(page,'Budget status')
 await expect(line(page,'Internet').locator('.amount')).toHaveText('−500,00')
})
