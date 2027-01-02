const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// Økonomi · Budget: recurring costs per month and the expected balance. All data here is made up.
const mockup=pathToFileURL(resolve('../index.html')).href
let errors

const open=async(page,url=mockup)=>{
 await page.goto(url)
 await page.getByRole('button',{name:'Økonomi',exact:true}).click()
 await page.getByRole('tab',{name:'Budget',exact:true}).click()
}
test.beforeEach(async({page})=>{
 errors=[]
 // The budget works from today's date: here it is May 2026.
 await page.clock.setFixedTime(new Date('2026-05-15T12:00:00'))
 page.on('pageerror',e=>errors.push(e.message))
 await open(page)
})
test.afterEach(async({page})=>{
 expect(errors).toEqual([])
 expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth)).toBeLessThanOrEqual(0)
})

const button=(page,name)=>page.getByRole('button',{name,exact:true})
const dialog=page=>page.getByRole('dialog')
const work=async locator=>{await locator.click();await expect(locator.page().locator('[aria-busy=true]')).toHaveCount(0)}
const row=(page,name)=>page.locator('.bud-grid tr').filter({has:page.locator('th[scope=row]').getByText(name,{exact:true})})
const cells=(page,name)=>row(page,name).locator('td').allTextContents()
const amount=text=>text.trim()?Number(text.replace(/[^\d,\-−]/g,'').replace('−','-').replace(',','.')):0
const numbers=async(page,name)=>(await cells(page,name)).map(amount)
const cell=(page,name,month)=>row(page,name).locator('td').nth(month-1)
const type=async(page,name,month,text,key='Enter')=>{
 // Clear of the rows that stay on screen.
 await cell(page,name,month).evaluate(e=>e.scrollIntoView({block:'center'}))
 await cell(page,name,month).getByRole('button').click()
 await cell(page,name,month).getByRole('textbox').fill(text)
 await page.keyboard.press(key)
}

test('the tabs are reached by click and keys',async({page})=>{
 const tabs=page.getByRole('tablist',{name:'Økonomi'}).getByRole('tab')
 await expect(tabs).toHaveText(['Konti','Analyse','Budget','Budget status','Kvitteringer',/^Uidentificerede billeder/])
 await tabs.nth(5).press('ArrowRight')
 await expect(tabs.nth(0)).toHaveAttribute('aria-selected','true')
 await expect(page.locator('#budget')).toBeHidden()
 await tabs.nth(0).press('End')
 await expect(page.getByRole('heading',{level:1})).toHaveText('Uidentificerede billeder')
 await tabs.nth(5).press('ArrowLeft')
 await tabs.nth(4).press('ArrowLeft')
 await expect(page.getByRole('heading',{level:1})).toHaveText('Budget status')
 await expect(page.locator('#budget-status')).toBeVisible()
})

test('the grid sums each cost and month, with no numbers on section rows',async({page})=>{
 await expect(page.locator('.bud-grid thead th')).toHaveText(['Post','Jan','Feb','Mar','Apr','Maj','Jun','Jul','Aug','Sep','Okt','Nov','Dec','Pr. år','Pr. md.'])
 for(const name of ['Bolig','Bil','Forsikringer','Diverse','Ikke budgetteret'])expect((await cells(page,name)).join('')).toBe('')
 const internet=await numbers(page,'Internet')
 for(const v of internet.slice(0,13))expect(v).toBeLessThan(0)
 expect(internet[12]).toBeCloseTo(internet.slice(0,12).reduce((a,b)=>a+b),2)
 expect(internet[13]).toBeCloseTo(internet[12]/12,2)
 // Every cost row and the rows outside the budget add up to the total.
 const rowsOfCosts=page.locator('.bud-grid tbody').nth(1).locator('tr:not(.bud-section):not(.bud-gap):not(.bud-subtotal)')
 const all=await rowsOfCosts.evaluateAll(rows=>rows.map(r=>[...r.cells].slice(1).map(c=>c.textContent)))
 const total=await numbers(page,'Udgifter i alt')
 for(let i=0;i<13;i++)expect(total[i]).toBeCloseTo(all.reduce((a,r)=>a+amount(r[i]),0),2)
})

test('each section ends with its sum, which cannot be typed in',async({page})=>{
 const names=['Bolig','Bil','Forsikringer','Diverse','Ikke budgetteret'],label=name=>'I alt '+name.toLowerCase()
 await expect(page.locator('.bud-subtotal th')).toHaveText(names.map(label))
 await expect(page.locator('.bud-subtotal button')).toHaveCount(0)
 const sums=await Promise.all(names.map(name=>numbers(page,label(name)))),total=await numbers(page,'Udgifter i alt')
 for(let i=0;i<14;i++)if(i!==13)expect(total[i]).toBeCloseTo(sums.reduce((a,s)=>a+s[i],0),2)
 const parts=await Promise.all(['Forsikring','Opladning','Grøn ejerafgift'].map(name=>numbers(page,name)))
 for(let i=0;i<13;i++)expect(sums[1][i]).toBeCloseTo(parts.reduce((a,p)=>a+p[i],0),2)
 // The sums stand on white, also where the amounts below zero would be coloured.
 for(const cell of [row(page,label('Bil')).locator('th'),row(page,label('Bil')).locator('td').first(),row(page,label('Bil')).locator('td').nth(12)])await expect(cell).toHaveCSS('background-color','rgb(255, 255, 255)')
 // The sum stays when the section is folded away.
 await row(page,'Bil').getByRole('button',{name:'Bil',exact:true}).click()
 expect((await numbers(page,label('Bil')))[12]).toBeCloseTo(sums[1][12],2)
})

test('blank rows part the sections, and Ikke budgetteret is always last and fixed',async({page})=>{
 const kinds=await page.locator('.bud-grid tbody tr').evaluateAll(rows=>rows.map(r=>r.classList.contains('bud-gap')?'gap':r.classList.contains('bud-section')?'section':'row'))
 // One blank row before every section heading, and no other.
 expect(kinds.filter(k=>k==='gap')).toHaveLength(5)
 kinds.forEach((kind,i)=>{if(kind==='section')expect(kinds[i-1]).toBe('gap')})
 expect(await page.locator('.bud-grid tbody tr.bud-section th').allTextContents()).toEqual(expect.arrayContaining([expect.stringContaining('Ikke budgetteret')]))
 await expect(page.locator('.bud-grid tbody tr.bud-section').last()).toContainText('Ikke budgetteret')
 await expect(button(page,'Rediger sektionen Ikke budgetteret')).toHaveCount(0)
 await expect(page.locator('.bud-outside td button')).toHaveCount(0)
 expect((await numbers(page,'Eksempel: gave'))[2]).toBe(-400)
 await button(page,'Ny udgift').click()
 await expect(dialog(page).getByLabel('Sektion').locator('option')).toHaveText(['Bolig','Bil','Forsikringer','Diverse'])
 await button(page,'Annuller').click()
 await button(page,'Ny sektion').click()
 await dialog(page).getByLabel('Navn').fill('Ikke budgetteret')
 await work(button(page,'OK'))
 await expect(dialog(page).getByRole('alert')).toContainText('faste sektion')
})

test('the balance follows transfers and costs, and a negative month is marked',async({page})=>{
 const [left,transfer,available,costs,end]=await Promise.all(['Rest fra forrige md.','Overførsel','Til rådighed','Udgifter i alt','Saldo ultimo'].map(n=>numbers(page,n)))
 for(let i=0;i<12;i++){
  expect(available[i]).toBeCloseTo(left[i]+transfer[i],2)
  expect(end[i]).toBeCloseTo(available[i]+costs[i],2)
  if(i)expect(left[i]).toBeCloseTo(end[i-1],2)
 }
 expect(end.slice(0,12).some(v=>v<0)).toBe(true)
 const marked=await row(page,'Saldo ultimo').locator('td').evaluateAll(tds=>tds.slice(0,12).map(td=>td.classList.contains('minus')))
 expect(marked).toEqual(end.slice(0,12).map(v=>v<0))
})

test('the grid has no scrolling box of its own, and keeps names, headings and balance in view',async({page,isMobile})=>{
 const box=page.locator('.bud-scroll')
 expect(await box.evaluate(e=>e.scrollHeight-e.clientHeight)).toBeLessThanOrEqual(1)
 const at=async selector=>(await page.locator(selector).first().boundingBox())
 // A low screen, so the page has to scroll.
 await page.setViewportSize({width:page.viewportSize().width,height:420})
 await box.evaluate(e=>scrollTo(0,e.getBoundingClientRect().top+scrollY+150))
 await expect.poll(async()=>(await at('.bud-grid thead th')).y).toBeGreaterThanOrEqual(-1)
 await expect.poll(async()=>(await at('.bud-grid thead th')).y).toBeLessThan(40)
 const foot=await at('.bud-grid tfoot tr:last-child th')
 expect(foot.y+foot.height).toBeLessThanOrEqual(page.viewportSize().height+1)
 const name=await at('.bud-grid tbody th')
 await box.evaluate(e=>e.scrollLeft=400)
 expect((await at('.bud-grid tbody th')).x).toBeCloseTo(name.x,0)
})

// The rows are roomy, so the page may scroll down; never sideways.
test('all twelve months and both sums fit the width of a desktop screen',async({page})=>{
 for(const [width,height] of [[1920,960],[1440,900]]){
  await page.setViewportSize({width,height})
  await expect.poll(()=>page.locator('.bud-scroll').evaluate(e=>e.scrollWidth-e.clientWidth)).toBeLessThanOrEqual(1)
  const last=await page.locator('.bud-grid thead th').last().boundingBox()
  expect(last.x+last.width).toBeLessThanOrEqual(width)
 }
})

test('the sum columns can be hidden, and the choice is remembered',async({page})=>{
 const box=page.getByLabel('Vis Pr. år og Pr. md.')
 await expect(box).toBeChecked()
 await box.uncheck()
 await expect(page.locator('.bud-total').first()).toBeHidden()
 await open(page)
 await expect(page.getByLabel('Vis Pr. år og Pr. md.')).not.toBeChecked()
 await page.getByLabel('Vis Pr. år og Pr. md.').check()
 await expect(page.locator('.bud-total').first()).toBeVisible()
})

test('a cell is typed into: the sign typed is the sign, Enter saves, Esc cancels',async({page})=>{
 const before=await numbers(page,'Saldo ultimo')
 await type(page,'Internet',3,'-400')
 expect((await numbers(page,'Internet'))[2]).toBe(-400)
 expect((await numbers(page,'Saldo ultimo'))[11]).toBeCloseTo(before[11]-101,2)
 // Enter moves to the cell below.
 await expect(cell(page,'Forsikring',3).getByRole('button')).toBeFocused()
 await type(page,'Internet',3,'999','Escape')
 expect((await numbers(page,'Internet'))[2]).toBe(-400)
 await type(page,'Internet',3,'1.250,50')
 expect((await numbers(page,'Internet'))[2]).toBe(1250.5)
 await expect(cell(page,'Internet',3)).toHaveClass(/plus/)
 await type(page,'Internet',3,'')
 expect((await cells(page,'Internet'))[2]).toBe('')
 await cell(page,'Internet',4).getByRole('button').click()
 await cell(page,'Internet',4).getByRole('textbox').fill('abc')
 await page.keyboard.press('Enter')
 await expect(cell(page,'Internet',4).getByRole('textbox')).toHaveAttribute('aria-invalid','true')
 // Clicking another cell saves the open one first.
 await cell(page,'Internet',4).getByRole('textbox').fill('-77')
 await cell(page,'Internet',5).getByRole('button').click()
 await expect(cell(page,'Internet',5).getByRole('textbox')).toBeFocused()
 expect((await cells(page,'Internet'))[3]).toBe('-77,00')
 await page.keyboard.press('Escape')
 for(const name of ['Bil','Realkredit','Udgifter i alt','Saldo ultimo','Til rådighed'])await expect(row(page,name).locator('td button')).toHaveCount(0)
})

test('the arrow keys move between cells that can be typed in, also from an open one',async({page})=>{
 const at=(name,month)=>expect(cell(page,name,month).getByRole('button')).toBeFocused()
 await cell(page,'Overførsel',1).getByRole('button').focus()
 // Down skips the computed, blank and heading rows, and costs with parts.
 await page.keyboard.press('ArrowDown');await at('El',1)
 await page.keyboard.press('ArrowRight');await at('El',2)
 await page.keyboard.press('ArrowDown');await at('Internet',2)
 await page.keyboard.press('ArrowLeft');await at('Internet',1)
 await page.keyboard.press('ArrowUp');await at('El',1)
 await page.keyboard.press('ArrowLeft');await at('El',1)
 // A digit starts typing over; an arrow saves and moves.
 await page.keyboard.type('-12')
 await page.keyboard.press('ArrowDown')
 await at('Internet',1)
 expect((await cells(page,'El'))[0]).toBe('-12,00')
 // Opened with Enter the whole value is marked: an arrow moves on at once.
 await page.keyboard.press('Enter')
 await page.keyboard.press('ArrowRight');await at('Internet',2)
 // While typing, left and right first move within the text.
 await page.keyboard.type('-45')
 await page.keyboard.press('ArrowLeft')
 await page.keyboard.type('1')
 await expect(cell(page,'Internet',2).getByRole('textbox')).toHaveValue('-415')
 await page.keyboard.press('Tab');await at('Internet',3)
 expect((await cells(page,'Internet'))[1]).toBe('-415,00')
 await page.keyboard.press('Delete')
 expect((await cells(page,'Internet'))[2]).toBe('')
 await at('Internet',3)
})

test('the cell reached by the arrow keys is not hidden behind the fixed rows',async({page})=>{
 await page.setViewportSize({width:page.viewportSize().width,height:520})
 await cell(page,'Overførsel',2).getByRole('button').focus()
 const clear=()=>page.evaluate(()=>{const e=document.activeElement,r=e.getBoundingClientRect();return e.contains(document.elementFromPoint(r.left+r.width/2,r.top+r.height/2))})
 for(const key of ['ArrowDown','ArrowUp'])for(let i=0;i<14;i++){
  await page.keyboard.press(key)
  await expect.poll(clear,key+' '+i).toBe(true)
 }
})

test('with a cell open, the first click on a button works',async({page})=>{
 await cell(page,'Internet',2).getByRole('button').click()
 await cell(page,'Internet',2).getByRole('textbox').fill('-500')
 await button(page,'Ny udgift').click()
 await expect(dialog(page)).toContainText('Ny udgift')
 await button(page,'Annuller').click()
 // The sheet is redrawn just after the popup has closed.
 await expect.poll(async()=>(await cells(page,'Internet'))[1]).toBe('-500,00')
 await cell(page,'Internet',3).getByRole('button').click()
 await cell(page,'Internet',3).getByRole('textbox').fill('-600')
 await button(page,'Vis underposter for Realkredit').click()
 await expect(row(page,'Afdrag')).toBeVisible()
 expect((await cells(page,'Internet'))[2]).toBe('-600,00')
})

test('past months can be typed in, and the balance follows',async({page})=>{
 const before=(await numbers(page,'Saldo ultimo'))[4]
 await type(page,'Internet',1,'-9.000')
 expect((await numbers(page,'Saldo ultimo'))[4]).toBeLessThan(before)
 await type(page,'Overførsel',2,'15.000')
 expect((await numbers(page,'Overførsel'))[1]).toBe(15000)
 await type(page,'Rest fra forrige md.',1,'-500')
 expect((await numbers(page,'Rest fra forrige md.'))[0]).toBe(-500)
})

test('cells are coloured by sign, as in the spreadsheet',async({page})=>{
 await expect(cell(page,'Internet',1)).toHaveCSS('background-color','rgb(251, 228, 213)')
 await expect(cell(page,'Overførsel',1)).toHaveCSS('background-color','rgb(226, 239, 217)')
 await expect(row(page,'Bil').locator('th')).toHaveCSS('background-color','rgb(242, 242, 242)')
})

test('nothing but the year bar stands above the sheet',async({page})=>{
 await expect(button(page,'Overførsel og saldo')).toHaveCount(0)
 await expect(page.locator('#budget')).not.toContainText(/Sådan regnes der|Budget-udkast|Anbefal|måneder tilbage|Saldo ved årets udgang|Laveste saldo/)
 const bar=await page.locator('.bud-bar').boundingBox(),sheet=await page.locator('.bud-scroll').boundingBox()
 expect(sheet.y-bar.y-bar.height).toBeLessThan(20)
 // Nor in December, when the year has no months left.
 await page.clock.setFixedTime(new Date('2026-12-20T12:00:00'))
 await open(page)
 await expect(page.locator('#budget')).not.toContainText(/måneder tilbage|Saldo ved årets udgang/)
})

test('the parts of a cost stand clearly to the right of it',async({page})=>{
 await button(page,'Vis underposter for Realkredit').click()
 const left=async name=>(await row(page,name).locator('th .bud-name').boundingBox()).x
 expect(await left('Afdrag')-await left('Realkredit')).toBeGreaterThanOrEqual(12)
})

test('the transfer is typed per month and a known balance replaces the calculated one',async({page})=>{
 const before=await numbers(page,'Overførsel')
 await type(page,'Overførsel',3,'abc')
 await expect(cell(page,'Overførsel',3).getByRole('textbox')).toHaveAttribute('aria-invalid','true')
 await page.keyboard.press('Escape')
 await type(page,'Overførsel',3,'15.000,50')
 const transfer=await numbers(page,'Overførsel')
 expect(transfer[2]).toBeCloseTo(15000.5,2);expect(transfer[3]).toBe(before[3])
 await type(page,'Rest fra forrige md.',5,'2500')
 expect((await numbers(page,'Rest fra forrige md.'))[4]).toBe(2500)
 await page.mouse.move(0,0)
 // A typed balance is not marked with a coloured edge.
 await expect(cell(page,'Rest fra forrige md.',5).getByRole('button')).toHaveCSS('box-shadow','none')
 await expect(cell(page,'Rest fra forrige md.',5)).toHaveCSS('box-shadow','none')
 await type(page,'Rest fra forrige md.',5,'')
 expect((await numbers(page,'Rest fra forrige md.'))[4]).not.toBe(2500)
})

test('a cost is added with its months, changed and deleted',async({page})=>{
 await button(page,'Ny udgift').click()
 await work(button(page,'OK'))
 await expect(dialog(page).getByRole('alert')).toContainText('navn')
 await dialog(page).getByLabel('Navn').fill('Prøvepost')
 await dialog(page).getByLabel('Sektion').selectOption({label:'Bil'})
 await dialog(page).getByLabel('Beløb, kr.').fill('-300')
 await expect(dialog(page).locator('.bud-sign')).toHaveText('Udgift på 300,00 kr.')
 await dialog(page).getByLabel('Gentagelse').selectOption({label:'Hvert kvartal'})
 await dialog(page).getByText('Beløb måned for måned').click()
 await dialog(page).getByLabel('Jun, kr.').fill('-450')
 await work(button(page,'OK'))
 expect((await numbers(page,'Prøvepost')).slice(0,13)).toEqual([0,0,-300,0,0,-450,0,0,-300,0,0,-300,-1350])
 await row(page,'Prøvepost').getByRole('button',{name:'Prøvepost',exact:true}).click()
 await dialog(page).getByLabel('Beløb, kr.').fill('300')
 await expect(dialog(page).locator('.bud-sign')).toHaveText('Indtægt på 300,00 kr.')
 await work(button(page,'OK'))
 expect((await numbers(page,'Prøvepost')).slice(0,13)).toEqual([0,0,300,0,0,-450,0,0,300,0,0,300,450])
 await row(page,'Prøvepost').getByRole('button',{name:'Prøvepost',exact:true}).click()
 await button(page,'Slet').click()
 await work(dialog(page).getByRole('button',{name:'Slet',exact:true}))
 await expect(row(page,'Prøvepost')).toHaveCount(0)
})

test('a cost with parts shows their sum and opens',async({page})=>{
 await expect(row(page,'Afdrag')).toHaveCount(0)
 await button(page,'Vis underposter for Realkredit').click()
 const parts=await Promise.all(['Afdrag','Bidrag og renter','Kundebonus'].map(n=>numbers(page,n))),whole=await numbers(page,'Realkredit')
 for(let i=0;i<13;i++)expect(whole[i]).toBeCloseTo(parts.reduce((a,p)=>a+p[i],0),2)
 // A first part keeps what the cost already had.
 const before=await numbers(page,'Internet')
 await button(page,'Ny udgift').click()
 await dialog(page).getByLabel('Navn').fill('Router')
 await dialog(page).getByLabel('Del af').selectOption({label:'Internet'})
 await expect(dialog(page)).toContainText('beholdes som underposten')
 await dialog(page).getByLabel('Beløb, kr.').fill('-10')
 await work(button(page,'OK'))
 expect((await numbers(page,'Internet'))[12]).toBeCloseTo(before[12]-120,2)
})

test('sections are added, renamed, folded and deleted',async({page})=>{
 await button(page,'Ny sektion').click()
 await dialog(page).getByLabel('Navn').fill('Ferie')
 await work(button(page,'OK'))
 await expect(row(page,'Ferie')).toBeVisible()
 await button(page,'Rediger sektionen Ferie').click()
 await dialog(page).getByLabel('Navn').fill('Rejser')
 await work(button(page,'OK'))
 await button(page,'Rediger sektionen Rejser').click()
 await button(page,'Slet').click()
 await work(dialog(page).getByRole('button',{name:'Slet',exact:true}))
 await expect(row(page,'Rejser')).toHaveCount(0)
 const total=await numbers(page,'Udgifter i alt')
 await row(page,'Bil').getByRole('button',{name:'Bil',exact:true}).click()
 await expect(row(page,'Opladning')).toHaveCount(0)
 expect(await numbers(page,'Udgifter i alt')).toEqual(total)
})

const yearPick=page=>page.locator('#budget').getByLabel('År',{exact:true})
const create=async(page,year,from)=>{
 await button(page,'Nyt år').click()
 await dialog(page).getByLabel('År',{exact:true}).fill(String(year))
 if(from!==undefined)await dialog(page).getByLabel('Start med').selectOption(from)
 await work(dialog(page).getByRole('button',{name:'Gem',exact:true}))
}
const removeYear=async(page,year)=>{
 await button(page,'Slet år').click()
 await expect(dialog(page)).toContainText('Slet budgettet for '+year+'?')
 await work(dialog(page).getByRole('button',{name:'Slet',exact:true}))
}

test('next year is copied from this one and starts where it ends',async({page})=>{
 const end=(await numbers(page,'Saldo ultimo'))[11]
 await create(page,2027)
 await expect(yearPick(page)).toHaveValue('2027')
 expect((await numbers(page,'Rest fra forrige md.'))[0]).toBeCloseTo(end,2)
 expect((await numbers(page,'Internet'))[0]).toBeLessThan(0)
 expect((await numbers(page,'Overførsel'))[0]).toBe(11700)
})

test('any year not there can be created, empty or copied',async({page})=>{
 await button(page,'Nyt år').click()
 await expect(dialog(page).getByLabel('År',{exact:true})).toHaveValue('2027')
 await expect(dialog(page).getByLabel('Start med')).toHaveValue('2026')
 await dialog(page).getByLabel('År',{exact:true}).fill('2026')
 await work(dialog(page).getByRole('button',{name:'Gem',exact:true}))
 await expect(dialog(page).getByRole('alert')).toContainText('findes allerede')
 await dialog(page).getByLabel('År',{exact:true}).fill('26')
 await work(dialog(page).getByRole('button',{name:'Gem',exact:true}))
 await expect(dialog(page).getByRole('alert')).toContainText('Skriv et år')
 await button(page,'Annuller').click()
 const before=(await numbers(page,'Rest fra forrige md.'))[0]
 await create(page,2024,'')
 await expect(yearPick(page).locator('option')).toHaveText(['2024','2026'])
 // An empty year has only the permanent section.
 await expect(page.locator('.bud-grid tr.bud-section')).toHaveText(['▾Ikke budgetteret'])
 await expect(row(page,'Internet')).toHaveCount(0)
 // Not the year before: 2026 keeps its own start until 2025 exists.
 await yearPick(page).selectOption('2026')
 expect((await numbers(page,'Rest fra forrige md.'))[0]).toBe(before)
 await create(page,2025,'2026')
 const end=(await numbers(page,'Saldo ultimo'))[11]
 await yearPick(page).selectOption('2026')
 expect((await numbers(page,'Rest fra forrige md.'))[0]).toBeCloseTo(end,2)
})

test('a year is deleted only after the question, and a click outside cancels',async({page})=>{
 await create(page,2027)
 await yearPick(page).selectOption('2026')
 await button(page,'Slet år').click()
 await expect(dialog(page)).toContainText('2027 begynder derefter med')
 await page.mouse.click(2,2)
 await expect(dialog(page)).toHaveCount(0)
 await expect(yearPick(page).locator('option')).toHaveText(['2026','2027'])
 await removeYear(page,2026)
 await expect(yearPick(page)).toHaveValue('2027')
 expect((await numbers(page,'Rest fra forrige md.'))[0]).toBe(0)
 await removeYear(page,2027)
 await expect(page.locator('.bud-grid')).toHaveCount(0)
 await expect(page.locator('#budget')).toContainText('Der er intet budget endnu')
 await expect(button(page,'Slet år')).toHaveCount(0)
 // The year's rows and sections went with it; the permanent section and what is outside the budget come back.
 await create(page,2026,'')
 await expect(row(page,'Internet')).toHaveCount(0)
 await expect(page.locator('.bud-grid tr.bud-section')).toHaveText(['▾Ikke budgetteret'])
 expect((await numbers(page,'Eksempel: gave'))[2]).toBe(-400)
})

test('heading and tabs stand still and keep their size between Konti, Analyse and Budget',async({page})=>{
 for(const [width,height] of [[1440,900],[1920,1000],[375,760]]){
  await page.setViewportSize({width,height})
  const places=[]
  for(const name of ['Konti','Analyse','Budget','Budget status']){
   await page.getByRole('tab',{name,exact:true}).click()
   await page.evaluate(()=>scrollTo(0,0))
   places.push(await page.evaluate(()=>{const box=e=>{const r=e.getBoundingClientRect();return [r.x,r.y,r.width,r.height].map(Math.round)};const h=document.querySelector('h1'),s=getComputedStyle(h),hb=h.getBoundingClientRect();return {heading:[Math.round(hb.x),Math.round(hb.y),Math.round(hb.height),s.fontSize,s.fontWeight,s.letterSpacing],tabs:[...document.querySelectorAll('#econ-tabs [role=tab]')].map(box)}}))
  }
  for(const other of places.slice(1)){
   expect(other.heading,String(width)).toEqual(places[0].heading)
   other.tabs.forEach((tab,i)=>tab.forEach((v,j)=>expect(Math.abs(v-places[0].tabs[i][j]),width+' tab '+i).toBeLessThanOrEqual(1)))
  }
 }
})

test('the left menu opens over the sheet, also with a cell open',async({page,isMobile})=>{
 await cell(page,'Internet',1).getByRole('button').click()
 await page.locator('.bud-scroll').evaluate(e=>scrollTo(0,e.getBoundingClientRect().top+scrollY-20))
 // The button, not the pointer alone, keeps the menu open on a touch screen.
 if(isMobile)await page.locator('#menu').click();else await page.locator('aside').hover()
 await expect(page.locator('aside')).toHaveClass(/open/)
 const covered=await page.evaluate(()=>{const r=document.querySelector('aside').getBoundingClientRect(),out=[];for(let y=5;y<innerHeight;y+=12)for(let x=70;x<r.right-4;x+=20){const at=document.elementFromPoint(x,y);if(!at?.closest('aside'))out.push([x,y,at?.tagName])}return out})
 expect(covered).toEqual([])
})

test('the local file is used when served on this PC',async({page})=>{
 const served='http://localhost:8765/'
 const local={unbudgeted:[],sections:[{id:1,name:'Prøve'}],costs:[{id:2,section:1,name:'Lokal post',amounts:{2026:{5:-12.5}}}],years:{2026:{opening:0,transfer:{5:50},known:{5:100}}}}
 await page.route(served+'**',route=>route.fulfill({contentType:'text/html; charset=utf-8',path:resolve('../index.html')}))
 await page.route(served+'local/budget.json',route=>route.fulfill({json:local}))
 await open(page,served+'?budget')
 await expect(row(page,'Lokal post')).toBeVisible()
 await expect(page.locator('.bud-grid thead th')).toHaveCount(15)
 expect((await numbers(page,'Saldo ultimo'))[4]).toBeCloseTo(137.5,2)
 expect((await cells(page,'Lokal post'))[0]).toBe('')
 await expect(row(page,'Ingen posteringer endnu')).toBeVisible()
 await expect(row(page,'Eksempel: gave')).toHaveCount(0)
 await page.route(served+'local/budget.json',route=>route.fulfill({status:404,body:''}))
 await open(page,served+'?again')
 await expect(row(page,'Internet')).toBeVisible()
})

test('the budget account is chosen under Indstillinger',async({page})=>{
 await expect(page.locator('#budget select[aria-label=Budgetkonto]')).toHaveCount(0)
 await button(page,'Indstillinger').click()
 await page.getByRole('link',{name:'Generelt',exact:true}).click()
 const account=page.getByLabel('Budgetkonto')
 await expect(account).toHaveValue('Budget')
 await account.selectOption('Løn')
 await open(page)
 await button(page,'Indstillinger').click()
 await page.getByRole('link',{name:'Generelt',exact:true}).click()
 await expect(page.getByLabel('Budgetkonto')).toHaveValue('Løn')
})

test('a sum stands only where an amount is entered, and a typed 0 counts',async({page})=>{
 const subtotals=['Bil','Ikke budgetteret'].map(name=>'I alt '+name.toLowerCase())
 // An empty month in a new year: typing in one section gives no zeros in the others.
 await button(page,'Nyt år').click()
 await dialog(page).getByLabel('Start med').selectOption({label:'Tomt budget'})
 await work(dialog(page).getByRole('button',{name:'Gem',exact:true}))
 for(const [section,cost] of [['Bolig','Internet'],['Bil','Forsikring']]){await addSection(page,section);await addCost(page,section,cost)}
 await type(page,'Internet',3,'-100')
 expect((await cells(page,'I alt bolig'))[2]).toBe('-100,00')
 expect((await cells(page,'I alt bolig'))[3]).toBe('')
 for(const name of subtotals)expect((await cells(page,name)).join('')).toBe('')
 expect((await cells(page,'Udgifter i alt'))[3]).toBe('')
 await type(page,'Forsikring',4,'0')
 expect((await cells(page,'Forsikring'))[3]).toBe('0,00')
 expect((await cells(page,'I alt bil'))[3]).toBe('0,00')
 expect((await cells(page,'I alt bil'))[12]).toBe('0,00')
 expect((await cells(page,'I alt bil'))[2]).toBe('')
})

const addSection=async(page,name)=>{
 await button(page,'Ny sektion').click()
 await dialog(page).getByLabel('Navn').fill(name)
 await work(button(page,'OK'))
}
// A cost without amounts in any month.
const addCost=async(page,section,name)=>{
 await button(page,'Ny udgift').click()
 await dialog(page).getByLabel('Navn').fill(name)
 await dialog(page).getByLabel('Sektion').selectOption({label:section})
 for(const box of await dialog(page).getByRole('checkbox').all())await box.uncheck()
 await work(button(page,'OK'))
}
const rename=async(page,open,name)=>{
 await open.click()
 await dialog(page).getByLabel('Navn').fill(name)
 await work(button(page,'OK'))
}
const names=page=>page.locator('.bud-grid tbody th').allTextContents()

test('each year has its own rows, sections and parts',async({page})=>{
 await button(page,'Vis underposter for Realkredit').click()
 const before=await names(page),internet=await cells(page,'Internet')
 await create(page,2027)
 // The copy starts alike.
 await button(page,'Vis underposter for Realkredit').click()
 expect(await names(page)).toEqual(before)
 await rename(page,button(page,'Rediger sektionen Bil'),'Transport')
 await rename(page,row(page,'Internet').locator('th .bud-name'),'Fiber')
 await rename(page,row(page,'Afdrag').locator('th .bud-name'),'Ydelse')
 await type(page,'Fiber',1,'-1')
 await addSection(page,'Ferie')
 await addCost(page,'Ferie','Fly')
 await row(page,'Streaming').locator('th .bud-name').click()
 await button(page,'Slet').click()
 await work(button(page,'Slet'))
 await expect(row(page,'Streaming')).toHaveCount(0)
 await work(button(page,'Gem'))
 await yearPick(page).selectOption('2026')
 expect(await names(page)).toEqual(before)
 expect(await cells(page,'Internet')).toEqual(internet)
 // And the other way round: a section removed in 2026 stays in 2027.
 await button(page,'Rediger sektionen Diverse').click()
 await button(page,'Slet').click()
 await work(button(page,'Slet'))
 await expect(row(page,'Fitness')).toHaveCount(0)
 await work(button(page,'Gem'))
 await yearPick(page).selectOption('2027')
 await expect(row(page,'Fitness')).toBeVisible()
 await expect(row(page,'Fiber')).toBeVisible()
})
