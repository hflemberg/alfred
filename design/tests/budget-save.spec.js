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

test('Gem stands right of the other buttons and is off until something is changed',async({page})=>{
 await expect(save(page)).toBeDisabled()
 await expect(unsaved(page)).toBeHidden()
 expect(await warns(page)).toBe(false)
 const buttons=page.locator('.bud-actions button')
 await expect(buttons.first()).toHaveText('Ny udgift')
 await expect(buttons.last()).toHaveText('Gem')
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

const years=page=>page.locator('#budget').getByLabel('År',{exact:true})
const choice=(page,name)=>dialog(page).getByRole('button',{name,exact:true})
const newYear=async page=>{
 await page.getByRole('button',{name:'Nyt år',exact:true}).click()
 await work(choice(page,'Gem'))
}

test('leaving a year with changes asks first, and dismissing stays',async({page})=>{
 await newYear(page)
 await expect(years(page)).toHaveValue('2027')
 await years(page).selectOption('2026')
 await type(page,'Internet',3,'-400')
 for(const dismiss of [()=>page.keyboard.press('Escape'),()=>page.mouse.click(2,2),()=>choice(page,'Annuller').click()]){
  await years(page).selectOption('2027')
  await expect(dialog(page)).toContainText('2026')
  await dismiss()
  await expect(dialog(page)).toHaveCount(0)
  await expect(years(page)).toHaveValue('2026')
  await expect(cell(page,'Internet',3)).toHaveText('-400,00')
 }
 await years(page).selectOption('2027')
 await work(choice(page,'Gem'))
 await expect(years(page)).toHaveValue('2027')
 await expect(save(page)).toBeDisabled()
 await open(page)
 await years(page).selectOption('2026')
 await expect(cell(page,'Internet',3)).toHaveText('-400,00')
})

test('the changes can be thrown away when leaving the year',async({page})=>{
 await newYear(page)
 await type(page,'Internet',3,'-400')
 await years(page).selectOption('2026')
 await choice(page,'Kassér').click()
 await expect(years(page)).toHaveValue('2026')
 await expect(save(page)).toBeDisabled()
 await years(page).selectOption('2027')
 await expect(dialog(page)).toHaveCount(0)
 await expect(cell(page,'Internet',3)).toHaveText('-299,00')
})

test('creating or copying a year asks too, and a year is created saved',async({page})=>{
 await type(page,'Internet',3,'-400')
 await newYear(page)
 await expect(dialog(page)).toContainText('2026')
 await page.keyboard.press('Escape')
 await expect(years(page).locator('option')).toHaveText(['2026'])
 await expect(save(page)).toBeEnabled()
 // Thrown away: the copy is of the saved figures.
 await newYear(page)
 await choice(page,'Kassér').click()
 await expect(years(page)).toHaveValue('2027')
 await expect(cell(page,'Internet',3)).toHaveText('-299,00')
 await expect(save(page)).toBeDisabled()
 await open(page)
 await expect(years(page).locator('option')).toHaveText(['2026','2027'])
 // Saved first: the copy has them.
 await type(page,'Internet',3,'-500')
 await page.getByRole('button',{name:'Nyt år',exact:true}).click()
 await dialog(page).getByLabel('Start med').selectOption('2026')
 await work(choice(page,'Gem'))
 await work(choice(page,'Gem'))
 await expect(years(page)).toHaveValue('2028')
 await expect(cell(page,'Internet',3)).toHaveText('-500,00')
})

test('deleting the year shown needs no other question',async({page})=>{
 await newYear(page)
 await type(page,'Internet',3,'-400')
 await page.getByRole('button',{name:'Slet år',exact:true}).click()
 await work(choice(page,'Slet'))
 await expect(dialog(page)).toHaveCount(0)
 await expect(years(page)).toHaveValue('2026')
 await expect(save(page)).toBeDisabled()
 expect(await warns(page)).toBe(false)
})

const status=page=>page.locator('#budget-status')
const line=(page,name)=>status(page).locator('li').filter({has:page.locator('.name').getByText(name,{exact:true})})
const diff=(page,name)=>line(page,name).locator('.stat-gap')
// A linked line shows no transactions until its link is removed; then another can be chosen.
const relink=async(page,name,text)=>{
 await line(page,name).getByRole('button',{name:'Vis link for '+name}).click()
 await work(page.locator('#match-dialog').getByRole('button',{name:/^Fjern link/}))
 await page.locator('#match-dialog').getByLabel('Tekst').fill(text)
 await work(page.locator('#match-dialog .choose tbody tr:not(.used) button').first())
}
const update=(page,name)=>line(page,name).getByRole('button',{name:'Opdater i budget for '+name})
const only=page=>dialog(page).getByRole('radio',{name:'Kun denne måned'})
const onward=page=>dialog(page).getByRole('radio',{name:'Denne og følgende måneder'})
const confirm=page=>dialog(page).getByRole('button',{name:'Opdater',exact:true})
const apply=async(page,name,pick=only)=>{await update(page,name).click();await pick(page).check();await work(confirm(page))}
const link=async(page,name,text)=>{
 await line(page,name).getByRole('button',{name:/postering til|link for/}).click()
 await page.locator('#match-dialog').getByLabel('Tekst').fill(text)
 await work(page.locator('#match-dialog .choose tbody tr:not(.used) button').first())
}

test('a linked line shows the difference, in a column before the button',async({page})=>{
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
 await link(page,'Streaming','fitness')
 await expect(diff(page,'Streaming').locator('.stat-sum')).toHaveText('−220,00')
 await expect(diff(page,'Streaming').locator('.stat-sum')).toHaveClass(/neg/)
 // The number alone, left in its column; the button is in the next one.
 await expect(diff(page,'Streaming')).toHaveText('−220,00')
 await expect(diff(page,'Streaming').locator('button')).toHaveCount(0)
 const [amount,far]=await Promise.all([line(page,'Streaming').locator('.amount').boundingBox(),diff(page,'Streaming').boundingBox()])
 expect(far.x>amount.x||far.y>amount.y).toBe(true)
})

test('Opdater i budget sets that month only, saves at once and keeps other changes unsaved',async({page})=>{
 await type(page,'Internet',6,'-500')
 await tab(page,'Budget status')
 await link(page,'Fitness','mobil')
 await update(page,'Fitness').click()
 await confirm(page).click()
 await expect(confirm(page)).toHaveAttribute('aria-busy','true')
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
 await type(page,'Overførsel',5,'11000')
 await work(save(page))
 await tab(page,'Budget status')
 await link(page,'Overførsel','overførsel')
 const sum=diff(page,'Overførsel').locator('.stat-sum')
 await expect(sum).toHaveClass(/pos/)
 await apply(page,'Overførsel')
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
 await apply(page,'Ejerforening')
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
 await relink(page,'Ejerforening','streaming')
 await apply(page,'Ejerforening')
 await expect(line(page,'Ejerforening').locator('.amount')).toHaveText('−149,00')
 await parts()
 await expect(row(page,'Difference')).toHaveCount(1)
 await expect(cell(page,'Ejerforening',5)).toHaveText('-149,00')
 await expect(cell(page,'Internet',6)).toHaveText('-500,00')
 await expect(save(page)).toBeEnabled()
 await open(page)
 await parts()
 await expect(cell(page,'Ejerforening',5)).toHaveText('-149,00')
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

test('Opdater i budget asks which months, and dismissing changes nothing',async({page})=>{
 await tab(page,'Budget status')
 await link(page,'Fitness','mobil')
 for(const dismiss of [()=>page.keyboard.press('Escape'),()=>page.mouse.click(2,2),()=>dialog(page).getByRole('button',{name:'Annuller'}).click()]){
  await update(page,'Fitness').click()
  await expect(only(page)).toBeVisible()
  await expect(onward(page)).toBeVisible()
  await dismiss()
  await expect(dialog(page)).toHaveCount(0)
  await expect(line(page,'Fitness').locator('.amount')).toHaveText('−349,00')
 }
 // December has no later months to ask about.
 await status(page).getByLabel('Måned').selectOption('12')
 await link(page,'Fitness','mobil')
 await update(page,'Fitness').click()
 await expect(confirm(page)).toBeVisible()
 await expect(dialog(page).getByRole('radio')).toHaveCount(0)
})

const months=async(page,name)=>(await row(page,name).locator('td').allTextContents()).slice(0,12)

test('to December: the later months that have an amount get the actual, earlier ones stay',async({page})=>{
 await type(page,'Fitness',8,'')
 await work(save(page))
 await type(page,'Internet',11,'-500')
 await tab(page,'Budget status')
 await link(page,'Fitness','mobil')
 await apply(page,'Fitness',onward)
 await tab(page,'Budget')
 expect(await months(page,'Fitness')).toEqual([...Array(4).fill('-349,00'),...Array(3).fill('-199,00'),'',...Array(4).fill('-199,00')])
 await expect(cell(page,'Internet',11)).toHaveText('-500,00')
 await expect(save(page)).toBeEnabled()
 await open(page)
 await expect(cell(page,'Fitness',12)).toHaveText('-199,00')
 await expect(cell(page,'Internet',11)).toHaveText('-299,00')
})

test('to December on a line with parts goes through Difference, month by month',async({page})=>{
 const before=await months(page,'Ejerforening')
 await tab(page,'Budget status')
 await link(page,'Ejerforening','mobil')
 await apply(page,'Ejerforening',onward)
 await tab(page,'Budget')
 const after=await months(page,'Ejerforening')
 for(let i=0;i<12;i++)expect(after[i]).toBe(i>=4&&before[i]?'-199,00':before[i])
 await page.getByRole('button',{name:'Vis underposter for Ejerforening',exact:true}).click()
 const parts=await months(page,'Difference')
 parts.forEach((text,i)=>expect(!!text).toBe(i>=4&&!!before[i]))
 expect(new Set(parts.filter(Boolean)).size).toBeGreaterThan(1)
})

test('differences stand left in their own column, and every button keeps to one line at every width',async({page})=>{
 await tab(page,'Budget status')
 await status(page).getByLabel('Måned').selectOption('3')
 await link(page,'Realkredit','mobil')
 await link(page,'Internet','fitness')
 await link(page,'Fitness','streaming')
 const done=status(page).getByRole('region',{name:'Gennemført'})
 await expect(done).not.toContainText('Difference')
 const oneLine=async(cells,label)=>{
  const shape=await cells.evaluate(e=>{
   const shown=[...e.children].map(c=>c.getBoundingClientRect()),li=e.parentElement.getBoundingClientRect()
   return {apart:Math.max(...shown.map(r=>r.top+r.height/2))-Math.min(...shown.map(r=>r.top+r.height/2)),
    inside:shown.every(r=>r.left>=li.left-1&&r.right<=li.right+1),wraps:[...e.querySelectorAll('button')].some(b=>b.getBoundingClientRect().height>40)}
  })
  expect(shape.apart,label).toBeLessThanOrEqual(2)
  expect(shape.inside,label).toBe(true)
  expect(shape.wraps,label).toBe(false)
 }
 for(const width of [360,390,600,768,900,1024,1440,1920]){
  await page.setViewportSize({width,height:900})
  const places=await done.locator('li').evaluateAll(all=>all.map(li=>{
   const box=c=>li.querySelector(c).getBoundingClientRect()
   const number=li.querySelector('.stat-gap .stat-sum').getBoundingClientRect(),button=li.querySelector('.stat-diff button').getBoundingClientRect()
   return {space:number.left-box('.amount').right,left:Math.round(number.left),cell:Math.round(box('.stat-gap').left),before:number.right<=button.left,
    apart:Math.abs(number.top+number.height/2-button.top-button.height/2),below:button.top>=number.bottom-1,tall:button.height}
  }))
  expect(places.length).toBe(3)
  expect(new Set(places.map(p=>p.left)).size,'numbers aligned at '+width).toBe(1)
  for(const place of places){
   expect(place.left-place.cell,'left in its column at '+width).toBeLessThanOrEqual(1)
   // Side by side with the amount, the two numbers stand well apart.
   if(width>900)expect(place.space,'space after the amount at '+width).toBeGreaterThanOrEqual(32)
   // Narrow screens give the button a line of its own.
   if(width>900){
    expect(place.before,String(width)).toBe(true)
    expect(place.apart,String(width)).toBeLessThanOrEqual(3)
   }else expect(place.below,String(width)).toBe(true)
   expect(place.tall,String(width)).toBeLessThanOrEqual(40)
  }
  await oneLine(status(page).getByRole('region',{name:'Uden for budget'}).locator('.stat-diff').first(),'unexpected at '+width)
  expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth),String(width)).toBeLessThanOrEqual(0)
 }
})
