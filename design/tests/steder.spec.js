const {test,expect}=require('@playwright/test')
const {resolve}=require('node:path')
const served='http://alfred.test/'
let outside

test.beforeEach(async({page})=>{
 outside=[]
 await page.route('https://**',route=>{outside.push(route.request().url());return route.abort()})
 await page.route(served+'**',route=>route.fulfill({contentType:'text/html; charset=utf-8',path:resolve('../index.html')}))
 await page.goto(served+'?s#korebog')
 await page.getByRole('tab',{name:'Kendte steder'}).click()
})

const table=page=>page.getByRole('table',{name:'Kendte steder'})
const rows=page=>table(page).locator('tbody tr')
const row=(page,text)=>rows(page).filter({hasText:text})
const fill=async(form,name,address)=>{
 await form.getByLabel('Navn').fill(name)
 await form.getByLabel('Adresse').fill(address)
 await form.getByRole('button',{name:'Gem'}).click()
}

test('the third tab lists the known places like the trips',async({page})=>{
 await expect(page.getByRole('tab')).toHaveText(['Kort','Kørebog','Kendte steder'])
 await expect(page.getByText('Kørebog-udkast 6')).toBeVisible()
 await expect(table(page).getByRole('columnheader')).toHaveText(['Navn','Adresse','Handlinger'])
 await expect(rows(page)).toHaveCount(2)
 await expect(row(page,'Arbejde').getByRole('cell').nth(1)).toHaveText('Prøvegade 4, 4200 Eksempelstad')
 await expect(row(page,'Hjem').getByRole('cell').nth(1)).toHaveText('Eksempelvej 12, 4270 Eksempelby')
 const look=await table(page).getByRole('columnheader').first().evaluate(cell=>{const c=getComputedStyle(cell);return [c.fontWeight,c.borderBottomWidth,c.backgroundColor]})
 expect(look).toEqual(['700','0px','rgb(197, 214, 244)'])
 const shades=await rows(page).evaluateAll(all=>all.map(row=>getComputedStyle(row).backgroundColor))
 expect(shades[0]).not.toBe(shades[1])
 // A name is not broken in two, and on a wide screen the actions stand side by side.
 expect(await row(page,'Arbejde').getByRole('cell').first().evaluate(cell=>{const range=document.createRange();range.selectNodeContents(cell);return range.getClientRects().length})).toBe(1)
 if(page.viewportSize().width>600){
  const [first,second]=await Promise.all(['Ret Hjem','Slet Hjem'].map(name=>page.getByRole('button',{name}).boundingBox()))
  expect(second.y).toBeCloseTo(first.y,0)
 }
 // Both actions are on the screen, also on a narrow one.
 for(const name of ['Ret Hjem','Slet Hjem'])await expect(page.getByRole('button',{name})).toBeInViewport({ratio:1})
 expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBe(page.viewportSize().width)
 expect(outside).toEqual([])
})

test('arrow, Home and End keys reach all three tabs',async({page})=>{
 const tab=name=>page.getByRole('tab',{name})
 for(const [from,key,to] of [['Kendte steder','ArrowRight','Kort'],['Kort','ArrowLeft','Kendte steder'],['Kendte steder','ArrowLeft','Kørebog'],['Kørebog','Home','Kort'],['Kort','End','Kendte steder']]){
  await tab(from).press(key)
  await expect(tab(to)).toBeFocused()
  await expect(tab(to)).toHaveAttribute('aria-selected','true')
  await expect(page.getByRole('tabpanel')).toHaveCount(1)
 }
})

test('a place is created and changed, needs both fields, and stays after a reload',async({page})=>{
 await page.getByRole('button',{name:'Nyt sted'}).click()
 const form=page.getByRole('dialog',{name:'Nyt sted'})
 await fill(form,' ','Prøvevej 1, 1000 Prøveby')
 await expect(form.getByRole('alert')).toContainText('Skriv et navn')
 await fill(form,'Sommerhus','')
 await expect(form.getByRole('alert')).toContainText('Skriv en adresse')
 await fill(form,'Sommerhus','Prøvevej 1, 1000 Prøveby')
 await expect(form).toBeHidden()
 await expect(rows(page)).toHaveCount(3)
 await page.getByRole('button',{name:'Ret Sommerhus'}).click()
 const edit=page.getByRole('dialog',{name:'Ret sted'})
 await expect(edit.getByLabel('Adresse')).toHaveValue('Prøvevej 1, 1000 Prøveby')
 await fill(edit,'Sommerhuset','Prøvevej 2, 1000 Prøveby')
 await expect(rows(page)).toHaveCount(3)
 await page.reload()
 await page.getByRole('tab',{name:'Kendte steder'}).click()
 await expect(row(page,'Sommerhuset')).toContainText('Prøvevej 2')
 await page.getByRole('button',{name:'Ret Sommerhuset'}).click()
 await edit.getByLabel('Navn').fill('Noget andet')
 await edit.getByRole('button',{name:'Annuller'}).click()
 await expect(row(page,'Noget andet')).toHaveCount(0)
})

test('a place is deleted only after a short question, and the list may be empty',async({page})=>{
 await page.getByRole('button',{name:'Slet Hjem'}).click()
 const sure=page.getByRole('dialog',{name:'Er du sikker på du vil slette stedet?'})
 await expect(sure).toHaveText(/^\s*Er du sikker på du vil slette stedet\?\s*Annuller\s*Slet\s*$/)
 await sure.getByRole('button',{name:'Annuller'}).click()
 await expect(rows(page)).toHaveCount(2)
 for(const name of ['Hjem','Arbejde']){
  await page.getByRole('button',{name:'Slet '+name}).click()
  await sure.getByRole('button',{name:'Slet'}).click()
 }
 await expect(rows(page)).toHaveCount(0)
 await expect(page.getByText('Ingen kendte steder endnu.')).toBeVisible()
 await page.reload()
 await page.getByRole('tab',{name:'Kendte steder'}).click()
 await expect(rows(page)).toHaveCount(0)
 // The trips are untouched: nothing else reads the list.
 await page.getByRole('tab',{name:'Kørebog'}).click()
 await expect(page.getByRole('table',{name:'Ture'}).locator('tbody tr')).toHaveCount(6)
})
