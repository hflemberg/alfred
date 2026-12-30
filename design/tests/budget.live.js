const {test,expect}=require('@playwright/test')
const {livePage}=require('./live-layout')
// Økonomi · Budget and Budget status in the app, on a real database with made-up accounts. The app's day is 15 May 2026.
const app='http://127.0.0.1:53261'
let errors

test.beforeEach(async({page})=>{
 errors=[]
 page.on('pageerror',e=>errors.push(e.message))
 page.on('console',m=>{if(/Content Security Policy/.test(m.text()))errors.push(m.text())})
 expect((await page.request.post(app+'/test/reset',{headers:{Origin:app}})).ok()).toBe(true)
})
test.afterEach(()=>expect(errors).toEqual([]))

const button=(page,name)=>page.getByRole('button',{name,exact:true})
const dialog=page=>page.getByRole('dialog')
const work=async locator=>{await locator.click();await expect(locator.page().locator('[aria-busy=true]')).toHaveCount(0)}
const tab=(page,name)=>page.getByRole('tab',{name,exact:true}).click()
// Everything typed has reached the server.
const settled=page=>expect(page.locator('#budget[aria-busy]')).toHaveCount(0)
const open=async(page,hash='#budget')=>{
 await page.goto(app+'/konti'+hash)
 await expect(page.locator(hash==='#budget'?'#budget .bud-bar':'#budget-status :is(.stat-bar,.ledger)').first()).toBeVisible()
}
const reload=async(page,hash)=>{await settled(page);await page.goto('about:blank');await open(page,hash)}
const row=(page,name)=>page.locator('.bud-grid tr').filter({has:page.locator('th[scope=row]').getByText(name,{exact:true})})
const cell=(page,name,month)=>row(page,name).locator('td').nth(month-1)
const type=async(page,name,month,text)=>{
 await cell(page,name,month).evaluate(e=>e.scrollIntoView({block:'center'}))
 await cell(page,name,month).getByRole('button').click()
 await cell(page,name,month).getByRole('textbox').fill(text)
 await page.keyboard.press('Enter')
 await expect(cell(page,name,month).getByRole('button')).toBeVisible()
}
const newYear=async(page,from)=>{
 await button(page,'Nyt år').click()
 if(from!==undefined)await dialog(page).getByLabel('Start med').selectOption(from)
 await work(button(page,'Gem'))
 await expect(dialog(page)).toHaveCount(0)
}
const addSection=async(page,name)=>{
 await button(page,'Ny sektion').click()
 await dialog(page).getByLabel('Navn').fill(name)
 await work(button(page,'Gem'))
}
const addCost=async(page,section,name,amount,parent)=>{
 await button(page,'Ny udgift').click()
 await dialog(page).getByLabel('Navn').fill(name)
 await dialog(page).getByLabel('Sektion').selectOption({label:section})
 if(parent)await dialog(page).getByLabel('Del af').selectOption({label:parent})
 await dialog(page).getByLabel('Beløb, kr.').fill(amount)
 await work(button(page,'Gem'))
 await expect(dialog(page)).toHaveCount(0)
}
// A year 2026 with one section, a cost with a part and a transfer in May.
const budget=async page=>{
 await open(page)
 await newYear(page)
 await addSection(page,'Bolig')
 await addCost(page,'Bolig','Internet','-299')
 await addCost(page,'Bolig','Husleje','-150')
 await type(page,'Overførsel',5,'500')
 await settled(page)
}
const status=page=>page.locator('#budget-status')
const line=(page,name)=>status(page).locator('li').filter({has:page.locator('.name').getByText(name,{exact:true})})
const group=(page,name)=>status(page).getByRole('region',{name,exact:true})
const link=async(page,name,text)=>{
 await line(page,name).getByRole('button').click()
 await dialog(page).getByLabel('Tekst').fill(text)
 await work(dialog(page).locator('.choose tbody tr:not(.used) button').first())
 await expect(dialog(page)).toHaveCount(0)
}

test('the app starts without a budget, and without anything made up',async({page})=>{
 await open(page)
 await expect(page.getByRole('tab')).toHaveText(['Konti','Analyse','Budget','Budget status'])
 await expect(page.getByRole('heading',{level:1})).toHaveText('Budget')
 await expect(page.locator('#budget')).toContainText('Der er intet budget endnu')
 await expect(page.locator('#budget')).not.toContainText(/Eksempel|udkast/)
 await tab(page,'Budget status')
 await expect(status(page)).toContainText('Der er intet budget endnu')
 await tab(page,'Konti')
 await expect(page.locator('#budget')).toBeHidden()
 await expect(status(page)).toBeHidden()
 await page.getByRole('tab',{name:'Konti'}).press('End')
 await expect(page.getByRole('heading',{level:1})).toHaveText('Budget status')
})

test('years, sections, costs, parts and typed figures are kept',async({page},info)=>{
 await budget(page)
 await addCost(page,'Bolig','Afdrag','-100','Husleje')
 await type(page,'Internet',6,'0')
 await type(page,'Rest fra forrige md.',1,'250')
 await reload(page,'#budget')
 await expect(cell(page,'Internet',5)).toHaveText('-299,00')
 await expect(cell(page,'Internet',6)).toHaveText('0,00')
 await expect(cell(page,'Overførsel',5)).toHaveText('500,00')
 await expect(cell(page,'Rest fra forrige md.',1)).toHaveText('250,00')
 await button(page,'Vis underposter for Husleje').click()
 await expect(cell(page,'Afdrag',5)).toHaveText('-100,00')
 await expect(cell(page,'Øvrigt',5)).toHaveText('-150,00')
 await livePage(page,'Økonomi')
 await page.mouse.move(300,20)
 await expect(page).toHaveScreenshot('budget.png',{fullPage:true})
 // A copy is its own year.
 await newYear(page)
 await button(page,'Rediger sektionen Bolig').click()
 await dialog(page).getByLabel('Navn').fill('Hjem')
 await work(button(page,'Gem'))
 await row(page,'Internet').locator('th .bud-name').click()
 await button(page,'Slet').click()
 await work(button(page,'Slet'))
 await reload(page,'#budget')
 const year=page.locator('#budget').getByLabel('År',{exact:true})
 await year.selectOption('2027')
 await expect(row(page,'Hjem')).toBeVisible()
 await expect(row(page,'Internet')).toHaveCount(0)
 await year.selectOption('2026')
 await expect(row(page,'Bolig')).toBeVisible()
 await expect(row(page,'Internet')).toBeVisible()
 await button(page,'Slet år').click()
 await work(button(page,'Slet'))
 await reload(page,'#budget')
 await expect(year.locator('option')).toHaveText(['2027'])
})

test('a line is linked to a real posting, kept, used once and unlinked',async({page},info)=>{
 await budget(page)
 await open(page,'#budgetstatus')
 await expect(status(page).getByLabel('Måned')).toHaveValue('5')
 await expect(group(page,'Afventer').locator('li')).toHaveCount(3)
 await line(page,'Internet').getByRole('button').click()
 await expect(dialog(page).getByLabel('Fra dato')).toHaveValue('24-04-2026')
 // Only the budget account, within the dates.
 await expect(dialog(page).locator('.choose tbody tr')).toHaveCount(3)
 await dialog(page).getByRole('button',{name:'Luk'}).click()
 await link(page,'Internet','abonnement')
 await reload(page,'#budgetstatus')
 await expect(group(page,'Gennemført').locator('li')).toHaveCount(1)
 await expect(line(page,'Internet')).toContainText('Testnet abonnement · −299,00')
 await link(page,'Internet','husleje')
 await line(page,'Husleje').getByRole('button').click()
 await dialog(page).getByLabel('Tekst').fill('abonnement')
 await expect(dialog(page).locator('tr.used')).toContainText('Brugt på Internet, maj 2026')
 await expect(dialog(page).locator('tr.used button')).toBeDisabled()
 await dialog(page).getByRole('button',{name:'Luk'}).click()
 await link(page,'Overførsel','budget')
 await expect(group(page,'Gennemført').locator('li')).toHaveCount(2)
 await livePage(page,'Økonomi')
 await page.mouse.move(300,20)
 await expect(page).toHaveScreenshot('budget-status.png',{fullPage:true})
 for(let i=0;i<2;i++){
  await line(page,'Internet').getByRole('button').click()
  await work(dialog(page).getByRole('button',{name:/^Fjern link/}).first())
  await dialog(page).getByRole('button',{name:'Luk'}).click()
 }
 await reload(page,'#budgetstatus')
 await expect(group(page,'Gennemført').locator('li')).toHaveCount(1)
 await expect(group(page,'Afventer').locator('li')).toHaveCount(2)
})

test('the budget account is chosen under Indstillinger and kept',async({page})=>{
 await budget(page)
 await page.goto(app+'/indstillinger')
 const choice=page.getByLabel('Budgetkonto')
 await expect(choice.locator('option:checked')).toHaveText('Budget')
 const saved=page.waitForResponse(response=>response.url().endsWith('/konti/budget/account'))
 await choice.selectOption({label:'Løn'})
 await saved
 await page.reload()
 await expect(choice.locator('option:checked')).toHaveText('Løn')
 await livePage(page,'Indstillinger')
 await open(page,'#budgetstatus')
 await line(page,'Internet').getByRole('button').click()
 await expect(dialog(page).locator('.choose tbody tr')).toHaveCount(1)
 await expect(dialog(page).locator('.choose tbody tr')).toContainText('Testløn')
})

test('a page that is behind does not overwrite, and says so',async({page,context})=>{
 await budget(page)
 const other=await context.newPage()
 await open(other)
 await type(other,'Internet',1,'-10')
 await settled(other)
 await type(page,'Internet',2,'-20')
 await expect(page.locator('#budget [role=alert]')).toContainText('ændret et andet sted')
 await expect(cell(page,'Internet',1)).toHaveText('-10,00')
 await expect(cell(page,'Internet',2)).toHaveText('-299,00')
})
