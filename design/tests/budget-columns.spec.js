const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// Økonomi · Budget status: the column headers of its tables. All data here is made up.
const mockup=pathToFileURL(resolve('../index.html')).href
let errors

const openStatus=async page=>{
 await page.getByRole('button',{name:'Økonomi',exact:true}).click()
 await page.getByRole('tab',{name:'Budget status',exact:true}).click()
}
test.beforeEach(async({page})=>{
 errors=[]
 await page.clock.setFixedTime(new Date('2026-05-15T12:00:00'))
 page.on('pageerror',e=>errors.push(e.message))
 await page.goto(mockup)
 await openStatus(page)
})
test.afterEach(async({page})=>{expect(errors).toEqual([])})

const status=page=>page.locator('#budget-status')
const group=(page,name)=>status(page).getByRole('region',{name,exact:true})
const line=(page,name)=>status(page).locator('li').filter({has:page.locator('.name').getByText(name,{exact:true})})
const work=async locator=>{await locator.click();await expect(locator.page().locator('[aria-busy=true]')).toHaveCount(0)}
const link=async(page,name,text)=>{
 await line(page,name).locator('.status button').click()
 await page.locator('#match-dialog').getByLabel('Tekst').fill(text)
 await work(page.locator('#match-dialog .choose tbody tr:not(.used) button').first())
}
const headings={
 'Gennemført':['Tekst','Link','Forv. beløb','Fak. beløb','Diff.'],
 'Afventer':['Tekst','Link','Forv. beløb'],
 'Uden for budget':['Tekst','Dato','Beløb'],
 'Undertrykte':['Tekst','Dato','Beløb']
}
const fill=async page=>{
 await link(page,'Internet','fitness')
 await link(page,'Overførsel','overførsel')
 await work(group(page,'Uden for budget').getByRole('button',{name:/^Undertryk:/}).first())
 await status(page).getByRole('button',{name:/^Vis undertrykte/}).click()
}

test('each table has its headers under the section heading, none over the buttons',async({page})=>{
 await fill(page)
 await expect(status(page).getByRole('heading')).toHaveText(Object.keys(headings))
 for(const [name,texts] of Object.entries(headings))await expect(group(page,name).locator('.stat-head>*')).toHaveText(texts)
})

test('a table with no lines has no headers',async({page})=>{
 await expect(group(page,'Gennemført').locator('.stat-head')).toHaveCount(0)
})

test('Fak. beløb is what was drawn or put in, the sum of the linked transactions',async({page})=>{
 await link(page,'Internet','fitness')
 await link(page,'Overførsel','overførsel')
 await expect(line(page,'Internet').locator('.amount')).toHaveText('−299,00')
 await expect(line(page,'Internet').locator('.stat-actual')).toHaveText('−349,00')
 await expect(line(page,'Internet').locator('.stat-actual')).toHaveClass(/neg/)
 await expect(line(page,'Overførsel').locator('.stat-actual')).toHaveText('+11.700,00')
 await expect(group(page,'Afventer').locator('li .stat-actual:not(:empty)')).toHaveCount(0)
 // Saved links can hold several transactions on one line.
 await link(page,'Streaming','streaming')
 await page.evaluate(()=>{
  const links=JSON.parse(localStorage.getItem('alfred.budget.links'))
  links[0][1].push(...links.pop()[1])
  localStorage.setItem('alfred.budget.links',JSON.stringify(links))
 })
 await page.reload()
 await openStatus(page)
 await expect(line(page,'Internet').locator('.stat-actual')).toHaveText('−498,00')
})

test('under Gennemført the expected and actual amounts have the colour of text, and only the difference is coloured',async({page})=>{
 await fill(page)
 const colour=(name,cell)=>line(page,name).locator(cell).evaluate(e=>getComputedStyle(e).color)
 const text=await colour('Internet','.name')
 for(const name of ['Internet','Overførsel'])for(const cell of ['.amount','.stat-actual'])expect(await colour(name,cell),name+cell).toBe(text)
 await expect(line(page,'Internet').locator('.stat-actual')).toHaveText('−349,00')
 expect(await colour('Internet','.stat-gap .stat-sum')).not.toBe(text)
 // The other sections keep their red and green.
 expect(await group(page,'Afventer').locator('li .amount.neg').first().evaluate(e=>getComputedStyle(e).color)).not.toBe(text)
 expect(await group(page,'Uden for budget').locator('li .amount.neg').first().evaluate(e=>getComputedStyle(e).color)).not.toBe(text)
})

test('the headers stand over their columns at every width, and no button wraps',async({page})=>{
 await fill(page)
 for(const width of [360,390,600,768,900,901,1024,1440,1920]){
  await page.setViewportSize({width,height:900})
  for(const [name,texts] of Object.entries(headings)){
   const found=await group(page,name).evaluate(region=>{
    const head=region.querySelector('.stat-head'),rows=[...region.querySelectorAll('li')],off=[]
    for(const cell of head.children){
     const column=cell.classList[0],top=cell.getBoundingClientRect()
     if(cell.scrollWidth>cell.clientWidth+1)off.push(column+' header cut')
     for(const row of rows){
      const under=row.querySelector(':scope>.'+column),box=under.getBoundingClientRect()
      if(Math.abs(box.x-top.x)>1||Math.abs(box.width-top.width)>1)off.push(column+' place '+Math.round(box.x-top.x)+'/'+Math.round(box.width-top.width))
      if(getComputedStyle(under).textAlign!==getComputedStyle(cell).textAlign)off.push(column+' alignment')
      if(under.scrollWidth>under.clientWidth+1)off.push(column+' value cut: '+under.textContent)
     }
    }
    return {columns:head.children.length,off:[...new Set(off)],tall:Math.max(0,...[...region.querySelectorAll('button')].map(b=>b.getBoundingClientRect().height)),
     // A name of one word is not broken across lines.
     broken:rows.map(row=>row.querySelector('.name')).filter(cell=>{
      if(/\s/.test(cell.textContent))return false
      const range=document.createRange();range.selectNodeContents(cell);return range.getClientRects().length>1
     }).map(cell=>cell.textContent),
     above:head.getBoundingClientRect().bottom<=rows[0].getBoundingClientRect().top+1}
   })
   const at=name+' at '+width
   expect(found.columns,at).toBe(texts.length)
   expect(found.off,at).toEqual([])
   expect(found.broken,at).toEqual([])
   expect(found.above,at).toBe(true)
   expect(found.tall,at).toBeLessThanOrEqual(40)
  }
  expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth),String(width)).toBeLessThanOrEqual(0)
 }
})
