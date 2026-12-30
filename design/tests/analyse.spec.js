const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
const file=pathToFileURL(resolve('../index.html')).href

test.beforeEach(async({page})=>{
 await page.goto(file)
 await page.getByRole('button',{name:'Økonomi',exact:true}).click()
 await page.getByRole('tab',{name:'Analyse'}).click()
})

const choose=(page,name)=>page.getByRole('group',{name:'Periode'}).getByRole('button',{name,exact:true}).click()
const setToday=async(page,date)=>{
 await page.getByText('Mockup: skift dags dato').click()
 await page.getByLabel('Dags dato',{exact:true}).fill(date)
}
const dates=page=>page.locator('#analysis .analysis-total .dates')
const previous=page=>page.locator('#analysis .analysis-total .previous')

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
  ['Sidste uge','Man. 21. dec. – Søn. 27. dec. 2026','Man. 14. dec. – Søn. 20. dec. 2026'],
  ['Denne måned','Fre. 1. jan. 2027','Tirs. 1. dec. 2026'],
  ['Sidste måned','Tirs. 1. dec. – Tors. 31. dec. 2026','Søn. 1. nov. – Man. 30. nov. 2026'],
  ['I år','Fre. 1. jan. 2027','Tors. 1. jan. 2026'],
  ['Sidste år','Tors. 1. jan. – Tors. 31. dec. 2026','Ons. 1. jan. – Ons. 31. dec. 2025']]]
}
for(const [name,[today,cases]] of Object.entries(periods))test('calendar periods '+name,async({page})=>{
 await setToday(page,today)
 for(const [label,now,before] of cases){
  await choose(page,label)
  await expect(dates(page),label).toHaveText(now,{ignoreCase:true})
  await expect(previous(page),label).toContainText(before,{ignoreCase:true})
 }
})

test('a month is compared with the whole end of a shorter month',async({page})=>{
 await setToday(page,'2026-03-31')
 await choose(page,'Denne måned')
 await expect(previous(page)).toContainText('1. feb. – Lør. 28. feb. 2026',{ignoreCase:true})
})

test('custom dates show the period just before, and reject bad input',async({page})=>{
 await expect(page.locator('#analysis-from')).toBeHidden()
 await choose(page,'Vælg datoer')
 await expect(page.getByRole('alert').filter({hasText:'Udfyld begge datoer.'})).toBeVisible()
 await page.locator('#analysis-from').fill('10-11-2026')
 await page.locator('#analysis-to').fill('01-11-2026')
 await expect(page.getByText('Fra-datoen må ikke ligge efter til-datoen.')).toBeVisible()
 await page.locator('#analysis-to').fill('19-11-2026')
 await expect(previous(page)).toContainText('31. okt. – Man. 9. nov. 2026',{ignoreCase:true})
})

const amounts=texts=>texts.map(t=>Number(t.replace('−','-').replace(/[^\d,-]/g,'').replace(',','.')))
test('group amounts add up to the total, and drill down reaches single expenses',async({page})=>{
 await choose(page,'Sidste måned')
 const values=await page.locator('#analysis [data-group]>.line .value').evaluateAll(all=>all.map(e=>e.firstChild.textContent))
 const [total]=amounts([await page.locator('#analysis .analysis-total strong').textContent()])
 expect(amounts(values).reduce((a,b)=>a+b,0)).toBeCloseTo(total,1)
 await page.getByRole('button',{name:/^Mad & husholdning/}).click()
 await expect(page.getByRole('button',{name:/^Rengøringsartikler/})).toBeVisible()
 await page.getByRole('button',{name:/^Madvarer/}).click()
 await expect(page.locator('#analysis li').first()).toContainText('Betalt fra Mad & husholdning')
 await expect(page.getByRole('heading',{name:'Udvikling pr. dag · Madvarer'})).toBeVisible()
})

test('a category can be changed for one expense or made a rule for the merchant',async({page})=>{
 await choose(page,'Sidste måned')
 const unsorted=page.locator('#analysis [data-group="Ikke kategoriseret"]')
 await unsorted.getByRole('button').first().click()
 const person=unsorted.locator('li').filter({hasText:'MobilePay: Person A'})
 const count=await person.count()
 expect(count).toBeGreaterThan(1)
 await person.first().getByRole('button').click()
 await page.getByRole('combobox',{name:'Kategori',exact:true}).selectOption('Andet')
 await page.getByRole('button',{name:'Gem',exact:true}).click()
 await expect(person).toHaveCount(count-1)
 await person.first().getByRole('button').click()
 await page.getByRole('combobox',{name:'Kategori',exact:true}).selectOption('Børn, legetøj & gaver')
 await page.getByRole('checkbox',{name:/Gør det til en regel/}).check()
 await page.getByRole('button',{name:'Gem',exact:true}).click()
 await expect(person).toHaveCount(0)
 await page.getByText('Dine regler (1)').click()
 await page.getByRole('button',{name:'Fjern reglen for MobilePay: Person A'}).click()
 await expect(person).toHaveCount(count)
})

test('keyboard, the way back to Konti, and no sideways scroll',async({page})=>{
 await page.getByRole('button',{name:/^Mad & husholdning/}).press('Enter')
 await page.getByRole('button',{name:/^Café & restaurant/}).press('Enter')
 await expect(page.locator('#analysis li').first()).toBeVisible()
 for(const name of ['I år','Sidste uge']){
  await choose(page,name)
  expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth)).toBeLessThanOrEqual(0)
 }
 await page.getByRole('tab',{name:'Analyse'}).press('ArrowLeft')
 await expect(page.getByRole('heading',{level:1,name:'Konti'})).toBeVisible()
 await expect(page.locator('#analysis')).toBeHidden()
 await page.locator('#accounts button').first().click()
 await expect(page.getByRole('tablist',{name:'Økonomi'})).toBeHidden()
 await page.getByRole('button',{name:'I dag',exact:true}).click()
 await expect(page.locator('#analysis')).toBeHidden()
 await expect(page.getByRole('tablist',{name:'Økonomi'})).toBeHidden()
})
