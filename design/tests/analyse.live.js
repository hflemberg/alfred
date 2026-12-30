const {test,expect}=require('@playwright/test')
const {livePage}=require('./live-layout')
const app='http://127.0.0.1:53241'
// The host's clock is 16 December 2026, and its data is made up.
test.beforeEach(async({page,request})=>{
 expect((await request.post(app+'/test/reset',{headers:{Origin:app}})).status()).toBe(200)
 await page.goto(app+'/konti#analyse')
 await expect(page.locator('#analysis .analysis-total')).toBeVisible()
})

const choose=(page,name)=>page.getByRole('group',{name:'Periode'}).getByRole('button',{name,exact:true}).click()
const dates=page=>page.locator('#analysis .analysis-total .dates')
const previous=page=>page.locator('#analysis .analysis-total .previous')
const total=page=>page.locator('#analysis .analysis-total strong')
const group=(page,name)=>page.locator(`#analysis [data-group="${name}"]`)
const open=(page,name)=>page.locator('#analysis .line').filter({has:page.locator('.name',{hasText:name})}).first().click()
const amounts=texts=>texts.map(t=>Number(t.replace('−','-').replace(/[^\d,-]/g,'').replace(',','.')))
const item=(page,text)=>page.locator('#analysis-result li').filter({hasText:text})
const save=page=>page.getByRole('button',{name:'Gem',exact:true}).click()
const pick=(page,name)=>page.getByLabel('Kategori',{exact:true}).selectOption({label:name})

test('tabs switch between accounts and analysis, by click and keys',async({page})=>{
 await livePage(page,'Økonomi')
 await expect(page.getByRole('heading',{level:1,name:'Analyse'})).toBeVisible()
 await expect(page.locator('#sync')).toBeHidden()
 await page.getByRole('tab',{name:'Analyse'}).press('ArrowLeft')
 await expect(page.getByRole('heading',{level:1,name:'Konti'})).toBeVisible()
 await expect(page.locator('#analysis')).toBeHidden()
 await expect(page.locator('#sync')).toBeVisible()
 await page.getByRole('button',{name:'Gruppér'}).click()
 await expect(page.getByRole('tablist',{name:'Økonomi'})).toBeHidden()
 await page.getByRole('button',{name:'Annuller'}).click()
 await page.getByRole('tab',{name:'Konti'}).press('ArrowRight')
 await expect(page.locator('#analysis')).toBeVisible()
 await page.getByRole('tab',{name:'Analyse'}).press('Home')
 await page.locator('#accounts a').first().click()
 await expect(page.getByRole('tablist',{name:'Økonomi'})).toHaveCount(0)
})

// Name, today, period dates, comparison dates.
const periods={
 'on a Wednesday':['2026-12-16',[
  ['I dag','Ons. 16. dec. 2026','Tirs. 15. dec. 2026'],
  ['I går','Tirs. 15. dec. 2026','Man. 14. dec. 2026'],
  ['Denne uge','Man. 14. dec. – Ons. 16. dec. 2026','Man. 7. dec. – Ons. 9. dec. 2026'],
  ['Sidste uge','Man. 7. dec. – Søn. 13. dec. 2026','Man. 30. nov. – Søn. 6. dec. 2026'],
  ['Denne måned','Tirs. 1. dec. – Ons. 16. dec. 2026','Søn. 1. nov. – Man. 16. nov. 2026'],
  ['Sidste måned','Søn. 1. nov. – Man. 30. nov. 2026','Tors. 1. okt. – Lør. 31. okt. 2026'],
  ['I år','Tors. 1. jan. – Ons. 16. dec. 2026','Ons. 1. jan. – Tirs. 16. dec. 2025'],
  ['Sidste år','Ons. 1. jan. – Ons. 31. dec. 2025','Man. 1. jan. – Tirs. 31. dec. 2024']]],
 'on 1 January':['2027-01-01',[
  ['I går','Tors. 31. dec. 2026','Ons. 30. dec. 2026'],
  ['Denne uge','Man. 28. dec. 2026 – Fre. 1. jan. 2027','Man. 21. dec. – Fre. 25. dec. 2026'],
  ['Denne måned','Fre. 1. jan. 2027','Tirs. 1. dec. 2026'],
  ['I år','Fre. 1. jan. 2027','Tors. 1. jan. 2026'],
  ['Sidste år','Tors. 1. jan. – Tors. 31. dec. 2026','Ons. 1. jan. – Ons. 31. dec. 2025']]],
 'at the end of March':['2026-03-31',[['Denne måned','Søn. 1. mar. – Tirs. 31. mar. 2026','Søn. 1. feb. – Lør. 28. feb. 2026']]]
}
const onDay=async(page,today)=>{
 await page.route('**/konti/analyse/data',async route=>{
  const response=await route.fetch()
  await route.fulfill({response,json:{...await response.json(),today}})
 })
 await page.reload()
 await expect(page.locator('#analysis .analysis-total')).toBeVisible()
}
for(const [name,[today,cases]] of Object.entries(periods))test('calendar periods '+name,async({page})=>{
 await onDay(page,today)
 for(const [label,now,before] of cases){
  await choose(page,label)
  await expect(dates(page),label).toHaveText(now,{ignoreCase:true})
  await expect(previous(page),label).toContainText(before,{ignoreCase:true})
 }
})

test('custom dates show the period just before, and reject bad input',async({page})=>{
 await expect(page.locator('#analysis-from')).toBeHidden()
 await choose(page,'Vælg datoer')
 await expect(page.getByRole('alert').filter({hasText:'Udfyld begge datoer.'})).toBeVisible()
 await page.locator('#analysis-from').fill('10-12-2026')
 await page.locator('#analysis-to').fill('01-12-2026')
 await expect(page.getByText('Fra-datoen må ikke ligge efter til-datoen.')).toBeVisible()
 await page.locator('#analysis-to').fill('32-12-2026')
 await expect(page.getByText('Angiv en gyldig dato, fx 19-12-2026.')).toBeVisible()
 await page.locator('#analysis-to').fill('16-12-2026')
 await expect(previous(page)).toContainText('3. dec. – Ons. 9. dec. 2026',{ignoreCase:true})
})

test('group amounts add up, and drill down reaches expenses and receipt lines',async({page})=>{
 await choose(page,'Denne måned')
 const values=await page.locator('#analysis [data-group]>.line .value').evaluateAll(all=>all.map(e=>e.firstChild.textContent))
 expect(amounts(values).reduce((a,b)=>a+b,0)).toBeCloseTo(amounts([await total(page).textContent()])[0],1)
 await expect(group(page,'Mad & husholdning')).toContainText('konto: Mad & husholdning')
 await open(page,'Mad & husholdning')
 await open(page,'Madvarer')
 await expect(item(page,'Netto').first()).toContainText('Betalt fra Mad & husholdning')
 await expect(item(page,'Fra kvittering').first()).toContainText('del af 100,00 kr.')
 await expect(page.getByRole('heading',{name:'Udvikling pr. dag · Madvarer'})).toBeVisible()
 await expect(page.locator('#analysis .chart button').first()).toHaveAttribute('aria-label',/: /)
 // Transfers, savings and income are not expenses.
 await expect(page.locator('#analysis')).not.toContainText('Til Budget')
 await expect(page.locator('#analysis .analysis-total')).not.toContainText('−')
})

test('one expense can be recategorised, and it stays after a reload',async({page})=>{
 await choose(page,'Denne måned')
 await open(page,'Ikke kategoriseret')
 const person=item(page,'Person A')
 await expect(person).toHaveCount(2)
 await person.first().getByRole('button').click()
 await pick(page,'Andet')
 await save(page)
 await expect(page.getByRole('dialog')).toBeHidden()
 await expect(person).toHaveCount(1)
 await page.reload()
 await choose(page,'Denne måned')
 await open(page,'Diverse')
 await open(page,'Andet')
 await expect(item(page,'Person A')).toHaveCount(1)
})

test('a rule categorises the merchant and can be removed',async({page})=>{
 await choose(page,'Denne måned')
 await open(page,'Ikke kategoriseret')
 const person=item(page,'Person A')
 await person.first().getByRole('button').click()
 await pick(page,'Børn, legetøj & gaver')
 await page.getByRole('checkbox',{name:'Gør det til en regel for Person A (2 posteringer og fremtidige)'}).check()
 await save(page)
 await expect(page.getByRole('dialog')).toBeHidden()
 await expect(person).toHaveCount(0)
 await page.reload()
 await page.getByText('Dine regler (1)').click()
 await page.getByRole('button',{name:'Fjern reglen for Person A'}).click()
 await expect(page.getByText('Dine regler (0)')).toBeVisible()
 await choose(page,'Denne måned')
 await open(page,'Ikke kategoriseret')
 await expect(person).toHaveCount(2)
})

test('a receipt line is changed alone',async({page})=>{
 await choose(page,'Denne måned')
 await open(page,'Mad & husholdning')
 await open(page,'Madvarer')
 const line=item(page,'Opvaskemiddel')
 await line.getByRole('button').click()
 await expect(page.getByRole('dialog')).toContainText('Ændrer kun denne varelinje fra kvitteringen.')
 await expect(page.getByRole('checkbox')).toHaveCount(0)
 await pick(page,'Rengøringsartikler')
 await save(page)
 await expect(page.getByRole('dialog')).toBeHidden()
 await page.reload()
 await choose(page,'Denne måned')
 await open(page,'Mad & husholdning')
 await open(page,'Rengøringsartikler')
 await expect(item(page,'Opvaskemiddel')).toHaveCount(1)
 await open(page,'Madvarer')
 await expect(item(page,'Opvaskemiddel')).toHaveCount(0)
 await expect(item(page,'Rugbrød')).toHaveCount(1)
})

test('a failed save keeps the dialog and says so',async({page})=>{
 await choose(page,'Denne måned')
 await open(page,'Ikke kategoriseret')
 await page.route('**/konti/analyse/category',route=>route.fulfill({status:500,body:''}))
 await item(page,'Person A').first().getByRole('button').click()
 await pick(page,'Andet')
 await save(page)
 await expect(page.getByRole('dialog')).toContainText('Ændringerne kunne ikke gemmes. Prøv igen.')
 await page.getByRole('button',{name:'Annuller'}).click()
 await expect(item(page,'Person A')).toHaveCount(2)
})

test('a failed load can be tried again',async({page})=>{
 await page.route('**/konti/analyse/data',route=>route.fulfill({status:500,body:''}))
 await page.reload()
 await expect(page.locator('#analysis')).toContainText('Forbruget kunne ikke hentes.')
 await page.unroute('**/konti/analyse/data')
 await page.getByRole('button',{name:'Prøv igen'}).click()
 await expect(page.locator('#analysis .analysis-total')).toBeVisible()
})

test('keyboard drill down, looks and no sideways scroll',async({page})=>{
 await choose(page,'Denne måned')
 await page.getByRole('button',{name:/^Mad & husholdning/}).press('Enter')
 await page.getByRole('button',{name:/^Madvarer/}).press('Enter')
 await expect(page.locator('#analysis li').first()).toBeVisible()
 await livePage(page,'Økonomi')
 await expect(page).toHaveScreenshot('analyse.png',{fullPage:true})
 for(const name of ['I år','Sidste uge']){
  await choose(page,name)
  expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth)).toBeLessThanOrEqual(0)
 }
})
