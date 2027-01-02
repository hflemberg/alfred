const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// Økonomi · Budget status: what is expected on the budget account in a month. All data here is made up.
const mockup=pathToFileURL(resolve('../index.html')).href
let errors

test.beforeEach(async({page})=>{
 errors=[]
 await page.clock.setFixedTime(new Date('2026-05-15T12:00:00'))
 page.on('pageerror',e=>errors.push(e.message))
 await page.goto(mockup)
 await page.getByRole('button',{name:'Økonomi',exact:true}).click()
 await page.getByRole('tab',{name:'Budget status',exact:true}).click()
})
test.afterEach(async({page})=>{
 expect(errors).toEqual([])
 expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth)).toBeLessThanOrEqual(0)
})

const status=page=>page.locator('#budget-status')
const rows=page=>status(page).locator('li')
const row=(page,name)=>rows(page).filter({has:page.locator('.name').getByText(name,{exact:true})})
const dialog=page=>page.locator('#match-dialog')
const work=async locator=>{await locator.click();await expect(locator.page().locator('[aria-busy=true]')).toHaveCount(0)}

// The transactions of a line are seen in its popup.
const linkedOf=async(page,name)=>{
 await row(page,name).locator('.status button').click()
 return dialog(page).locator('.stat-have')
}
const closePopup=page=>dialog(page).getByRole('button',{name:'Luk'}).click()

test('today is chosen, and each budgeted cost of the month is one signed line',async({page})=>{
 await expect(page.getByRole('heading',{level:1})).toHaveText('Budget status')
 await expect(status(page).getByLabel('År')).toHaveValue('2026')
 await expect(status(page).getByLabel('Måned')).toHaveValue('5')
 await expect(status(page).getByLabel('Måned').locator('option')).toHaveCount(12)
 await expect(row(page,'Internet').locator('.amount')).toHaveText('−299,00')
 await expect(row(page,'Internet').locator('.amount')).toHaveClass(/neg/)
 await expect(row(page,'Overførsel').locator('.amount')).toHaveClass(/pos/)
 // A cost with parts is one line; nothing without an amount is listed, and there is no column of text.
 await expect(status(page).getByRole('region',{name:'Afventer'}).locator('li .meta')).toHaveCount(0)
 await expect(row(page,'Varmeafregning')).toHaveCount(0)
 await expect(row(page,'Realkredit')).toHaveCount(0)
 await status(page).getByLabel('Måned').selectOption('3')
 await expect(row(page,'Realkredit')).toHaveCount(1)
})

test('the dropdowns stand to the right and list every budget year',async({page})=>{
 const bar=await status(page).locator('.stat-bar').boundingBox(),month=await status(page).getByLabel('Måned').boundingBox(),year=await status(page).getByLabel('År').boundingBox()
 expect(bar.x+bar.width-month.x-month.width).toBeLessThan(2)
 expect(year.x).toBeLessThan(month.x)
 await expect(status(page).getByLabel('År').locator('option')).toHaveText(['2026'])
})

const pickFirst=async(page,line,text)=>{
 await row(page,line).locator('.status button').click()
 await dialog(page).getByLabel('Tekst').fill(text)
 await work(dialog(page).locator('.choose tbody tr:not(.used) button').first())
}

test('a line is linked to a transaction, which then cannot be used elsewhere',async({page})=>{
 await row(page,'Internet').locator('.status button').click()
 await expect(dialog(page).getByLabel('Fra dato')).toHaveValue('24-04-2026')
 await expect(dialog(page).getByLabel('Til dato')).toHaveValue('07-06-2026')
 await dialog(page).getByLabel('Tekst').fill('internet')
 await work(dialog(page).locator('.choose tbody button').first())
 await expect(dialog(page)).toBeHidden()
 await expect(row(page,'Internet').locator('.status button')).toHaveText('✓ Link')
 // Taken: shown with where it is used, and not choosable.
 await row(page,'Fitness').locator('.status button').click()
 await dialog(page).getByLabel('Tekst').fill('internet')
 await expect(dialog(page).locator('tr.used').first()).toContainText('Brugt på Internet, maj 2026')
 await expect(dialog(page).locator('tr.used button').first()).toBeDisabled()
})

test('a linked line shows its transaction and account only, and Fjern link brings the transactions back',async({page})=>{
 await pickFirst(page,'Internet','internet')
 await row(page,'Internet').locator('.status button').click()
 await expect(dialog(page).locator('.stat-have')).toContainText('Betalingsservice Internet · −299,00')
 await expect(dialog(page).locator('.stat-have')).toContainText('Konto: Budget')
 await expect(dialog(page).locator('.choose')).toHaveCount(0)
 await expect(dialog(page).getByLabel('Tekst')).toHaveCount(0)
 await expect(dialog(page).getByRole('button')).toHaveText(['Luk','Fjern link'])
 await work(dialog(page).getByRole('button',{name:/^Fjern link/}))
 await expect(dialog(page)).toBeVisible()
 await expect(dialog(page).locator('.stat-have')).toHaveCount(0)
 await expect(dialog(page).locator('.choose tbody tr').first()).toBeVisible()
 await expect(row(page,'Internet').locator('.status button')).toHaveText('+ Link')
 await dialog(page).getByLabel('Tekst').fill('mobil')
 await work(dialog(page).locator('.choose tbody button').first())
 await expect(dialog(page)).toBeHidden()
 await expect(await linkedOf(page,'Internet')).toContainText('Mobilregning')
})

// Several on one line can no longer be made here, but saved ones are still shown.
test('several linked transactions are listed with their accounts, each with its own Fjern link',async({page})=>{
 await pickFirst(page,'Fitness','fitness')
 await pickFirst(page,'Streaming','streaming')
 await page.evaluate(()=>{
  const links=JSON.parse(localStorage.getItem('alfred.budget.links'))
  links[0][1].push(...links.pop()[1])
  localStorage.setItem('alfred.budget.links',JSON.stringify(links))
 })
 await page.reload()
 await page.getByRole('button',{name:'Økonomi',exact:true}).click()
 await page.getByRole('tab',{name:'Budget status',exact:true}).click()
 const have=await linkedOf(page,'Fitness')
 await expect(have).toHaveCount(2)
 await expect(have.getByRole('button',{name:/^Fjern link/})).toHaveCount(2)
 for(const one of await have.all())await expect(one).toContainText('Konto: Budget')
 await expect(dialog(page).locator('.choose')).toHaveCount(0)
 await work(have.first().getByRole('button'))
 await expect(have).toHaveCount(1)
 await expect(dialog(page).locator('.choose tbody tr').first()).toBeVisible()
 await closePopup(page)
 // Opened again it shows the one that is left, without the transactions.
 await expect(await linkedOf(page,'Fitness')).toHaveCount(1)
 await expect(dialog(page).locator('.choose')).toHaveCount(0)
})

test('the dates, amounts and direction narrow the transactions',async({page})=>{
 await row(page,'Internet').locator('.status button').click()
 const found=dialog(page).locator('.choose tbody tr')
 await dialog(page).getByLabel('Vis').selectOption('1')
 await expect(found.first()).toContainText('+')
 await dialog(page).getByLabel('Vis').selectOption('')
 await dialog(page).getByLabel('Min. beløb').fill('299')
 await dialog(page).getByLabel('Maks. beløb').fill('299')
 for(const text of await found.allTextContents())expect(text).toContain('299,00')
 await dialog(page).getByLabel('Fra dato').fill('32-13-2026')
 await expect(dialog(page)).toContainText('dd-mm-åååå.')
})

test('the account chosen under Indstillinger is the one searched',async({page})=>{
 await page.getByRole('button',{name:'Indstillinger',exact:true}).click()
 await page.getByRole('link',{name:'Generelt',exact:true}).click()
 await page.getByLabel('Budgetkonto').selectOption('Løn')
 await page.getByRole('button',{name:'Økonomi',exact:true}).click()
 await page.getByRole('tab',{name:'Budget status',exact:true}).click()
 await row(page,'Internet').locator('.status button').click()
 await expect(dialog(page)).toContainText('Ingen posteringer på kontoen matcher.')
})

test('the four tabs are one size and stay put',async({page})=>{
 const tabs=page.getByRole('tablist',{name:'Økonomi'}).getByRole('tab')
 await expect(tabs).toHaveText(['Konti','Analyse','Budget','Budget status','Kvitteringer',/^Uidentificerede billeder/])
 const boxes=await Promise.all([0,1,2,3].map(i=>tabs.nth(i).boundingBox()))
 for(const box of boxes){expect(box.width).toBeCloseTo(boxes[0].width,0);expect(box.height).toBeCloseTo(boxes[0].height,0)}
})

const group=(page,name)=>status(page).getByRole('region',{name,exact:true})
const link=async(page,line,text)=>{
 await row(page,line).locator('.status button').click()
 await dialog(page).getByLabel('Tekst').fill(text)
 await work(dialog(page).locator('.choose tbody tr:not(.used) button').first())
}
const unlink=async(page,line)=>{
 await row(page,line).locator('.status button').click()
 await work(dialog(page).getByRole('button',{name:/^Fjern link/}).first())
 await dialog(page).getByRole('button',{name:'Luk'}).click()
}
const inGroup=(page,name,line)=>group(page,name).locator('.name').getByText(line,{exact:true})

test('a line stands under Afventer until it has a linked transaction',async({page})=>{
 await expect(status(page).getByRole('heading')).toHaveText(['Gennemført','Afventer','Uden for budget'])
 await expect(group(page,'Gennemført').locator('li')).toHaveCount(0)
 const total=await group(page,'Afventer').locator('li').count()
 await link(page,'Internet','internet')
 await expect(inGroup(page,'Gennemført','Internet')).toBeVisible()
 await expect(inGroup(page,'Afventer','Internet')).toHaveCount(0)
 await unlink(page,'Internet')
 await expect(inGroup(page,'Afventer','Internet')).toBeVisible()
 await expect(group(page,'Afventer').locator('li')).toHaveCount(total)
})

test('the lines are those of the chosen year, and its links go with it',async({page})=>{
 const budget=()=>page.getByRole('tab',{name:'Budget',exact:true}).click()
 const back=()=>page.getByRole('tab',{name:'Budget status',exact:true}).click()
 const year=()=>page.locator('#budget').getByLabel('År',{exact:true})
 const create=async()=>{
  await page.getByRole('button',{name:'Nyt år',exact:true}).click()
  await work(page.getByRole('dialog').getByRole('button',{name:'Gem',exact:true}))
 }
 await budget();await create()
 await page.locator('.bud-grid th .bud-name').getByText('Internet',{exact:true}).click()
 await page.getByRole('dialog').getByLabel('Navn').fill('Fiber')
 await work(page.getByRole('button',{name:'OK',exact:true}))
 await work(page.locator('.bud-actions').getByRole('button',{name:'Gem',exact:true}))
 await back()
 await expect(row(page,'Internet')).toBeVisible()
 await status(page).getByLabel('År').selectOption('2027')
 await expect(row(page,'Fiber')).toBeVisible()
 await expect(row(page,'Internet')).toHaveCount(0)
 await status(page).getByLabel('Måned').selectOption('1')
 await link(page,'Fiber','internet')
 await expect(inGroup(page,'Gennemført','Fiber')).toBeVisible()
 await budget()
 await year().selectOption('2027')
 await page.getByRole('button',{name:'Slet år',exact:true}).click()
 await work(page.getByRole('dialog').getByRole('button',{name:'Slet',exact:true}))
 await create()
 await back()
 await status(page).getByLabel('År').selectOption('2027')
 await expect(group(page,'Gennemført').locator('li')).toHaveCount(0)
})
