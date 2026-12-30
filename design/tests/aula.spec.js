const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// Every lesson, post and message is made up.
const file=pathToFileURL(resolve('../index.html')).href
let errors

test.beforeEach(async({page})=>{
 errors=[]
 page.on('pageerror',e=>errors.push(e.message))
 await page.goto(file)
 await menu(page,'Aula').click()
})
test.afterEach(()=>expect(errors).toEqual([]))

const menu=(page,name)=>page.getByRole('navigation',{name:'Hovedmenu'}).getByRole('button',{name,exact:true})
const button=(page,name)=>page.getByRole('button',{name,exact:true})
const region=(page,name)=>page.getByRole('region',{name,exact:true})
const week=page=>region(page,'Ugen')
const day=(page,name)=>week(page).getByRole('group',{name,exact:true})
const days=page=>week(page).getByRole('group')
const next=page=>button(page,'Næste uge').click()
const previous=page=>button(page,'Forrige uge').click()
const fits=async page=>expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth)).toBeLessThanOrEqual(0)

test('the menu entry stands after Kalender and opens the page',async({page})=>{
 await expect(page.getByRole('heading',{level:1,name:'Aula'})).toBeVisible()
 await expect(menu(page,'Aula')).toHaveAttribute('aria-pressed','true')
 const names=await page.getByRole('navigation',{name:'Hovedmenu'}).getByRole('button').evaluateAll(all=>all.map(b=>b.getAttribute('aria-label')))
 expect(names.indexOf('Aula')).toBe(names.indexOf('Kalender')+1)
 await expect(page).toHaveTitle('Alfred · Aula')
 await expect(page.getByRole('heading',{level:2})).toHaveText(['Uge 51','Opslag','Beskeder'])
})

test('this week shows lessons and the week plan for each day',async({page})=>{
 await expect(week(page)).toContainText('14.–18. december 2026 · denne uge')
 await expect(days(page)).toHaveCount(5)
 const monday=day(page,'Mandag 14. december')
 await expect(monday.getByRole('list',{name:'Skema'}).getByRole('listitem')).toHaveCount(5)
 await expect(monday.getByRole('list',{name:'Skema'}).getByRole('listitem').first()).toHaveText(/08:00.*Dansk/)
 await expect(monday).toContainText('08:00–13:00')
 await expect(monday.getByRole('list',{name:'Ugeplan'}).getByRole('listitem').first()).toContainText('Dansk')
 await expect(button(page,'Denne uge')).toBeHidden()
 await expect(week(page)).not.toContainText('Lukket')
})

test('the arrows move a week at a time and Denne uge leads back',async({page})=>{
 await next(page)
 await expect(page.getByRole('heading',{level:2,name:'Uge 52'})).toBeVisible()
 await expect(week(page)).toContainText('21.–25. december 2026')
 await expect(week(page)).not.toContainText('denne uge')
 await button(page,'Forrige uge').press('Enter')
 await previous(page)
 await expect(page.getByRole('heading',{level:2,name:'Uge 50'})).toBeVisible()
 await button(page,'Denne uge').click()
 await expect(page.getByRole('heading',{level:2,name:'Uge 51'})).toBeVisible()
 await expect(button(page,'Næste uge')).toBeFocused()
})

test('closed days are marked and have no lessons',async({page})=>{
 await next(page)
 const closed=day(page,'Onsdag 23. december')
 await expect(closed).toContainText('Lukket')
 await expect(closed).toContainText('Juleferie')
 await expect(closed.getByRole('list')).toHaveCount(0)
 await expect(day(page,'Mandag 21. december').getByRole('list',{name:'Skema'})).toBeVisible()
})

test('a holiday week says so in one line',async({page})=>{
 await next(page);await next(page)
 await expect(page.getByRole('heading',{level:2,name:'Uge 53'})).toBeVisible()
 await expect(week(page)).toContainText('28. december 2026–1. januar 2027')
 await expect(week(page)).toContainText('Lukket hele ugen · Juleferie')
 await expect(days(page)).toHaveCount(0)
})

test('a week without a week plan keeps the timetable',async({page})=>{
 await next(page);await next(page);await next(page)
 await expect(page.getByRole('heading',{level:2,name:'Uge 1'})).toBeVisible()
 await expect(week(page)).toContainText('Der er ingen ugeplan for denne uge.')
 await expect(days(page)).toHaveCount(5)
 await expect(week(page).getByRole('list',{name:'Ugeplan'})).toHaveCount(0)
})

test('a week nothing was fetched for says so',async({page})=>{
 await previous(page);await previous(page)
 await expect(page.getByRole('heading',{level:2,name:'Uge 49'})).toBeVisible()
 await expect(week(page)).toContainText('Der er ikke hentet noget for denne uge.')
 await expect(days(page)).toHaveCount(0)
})

test('today is marked on a school day only',async({page})=>{
 await expect(week(page).locator('[aria-current=date]')).toHaveCount(0)
 await page.getByText('Mockup: Aulas tilstande (findes ikke i appen)').click()
 await page.getByLabel('Aula-data').selectOption({label:'Skoledag · torsdag 17. december'})
 await expect(week(page).locator('[aria-current=date]')).toHaveAccessibleName('Torsdag 17. december')
 await expect(page.getByText('TORSDAG · 17. DECEMBER 2026')).toBeVisible()
})

test('posts are listed newest first',async({page})=>{
 const posts=region(page,'Opslag').getByRole('listitem')
 await expect(posts).toHaveCount(3)
 await expect(posts.locator('h3')).toHaveText(['Julehygge fredag','Husk skiftetøj','Nyt fra legepladsen'])
 await expect(posts.first()).toContainText('17. december')
})

test('messages link to Aula without showing any text',async({page})=>{
 const messages=region(page,'Beskeder').getByRole('listitem')
 await expect(messages).toHaveCount(3)
 await expect(messages.first()).toContainText('Kontaktlæreren')
 await expect(messages.first()).toContainText('Tur i januar')
 await expect(messages.first()).toContainText('18. december')
 const links=region(page,'Beskeder').getByRole('link')
 await expect(links).toHaveCount(3)
 await expect(links.first()).toHaveAccessibleName('Åbn i Aula: Tur i januar')
 await expect(links.first()).toHaveAttribute('href',/^https:\/\/www\.aula\.dk\//)
 await expect(links.first()).toHaveAttribute('target','_blank')
 await expect(links.first()).toHaveAttribute('rel',/noopener/)
 await expect(region(page,'Beskeder')).toContainText('intet bliver markeret som læst')
})

test('posts and messages have empty states',async({page})=>{
 await page.getByText('Mockup: Aulas tilstande (findes ikke i appen)').click()
 await page.getByLabel('Aula-data').selectOption({label:'Ingen opslag og beskeder'})
 await expect(region(page,'Opslag')).toContainText('Ingen nye opslag.')
 await expect(region(page,'Beskeder')).toContainText('Ingen beskeder.')
 await expect(region(page,'Beskeder').getByRole('link')).toHaveCount(0)
})

test('leaving Aula restores the other pages and starts over',async({page})=>{
 await next(page)
 for(const [name,heading] of [['Kalender','Kalender'],['Økonomi','Konti'],['I dag',/^Godmorgen/],['Alfred',null],['Bil','Bil']]){
  await menu(page,name).click()
  await expect(week(page)).toBeHidden()
  await expect(menu(page,'Aula')).toHaveAttribute('aria-pressed','false')
  if(heading)await expect(page.getByRole('heading',{level:1})).toHaveText(heading)
 }
 await menu(page,'Aula').click()
 await expect(page.getByRole('heading',{level:2,name:'Uge 51'})).toBeVisible()
})

test('#aula opens the page, and it fits the screen',async({page})=>{
 await page.goto('about:blank')
 await page.goto(file+'#aula')
 await expect(page.getByRole('heading',{level:1,name:'Aula'})).toBeVisible()
 await fits(page)
 const [a,b]=[await day(page,'Mandag 14. december').boundingBox(),await day(page,'Tirsdag 15. december').boundingBox()]
 if(page.viewportSize().width===360)expect(b.y).toBeGreaterThanOrEqual(a.y+a.height)
 else expect(b.y).toBe(a.y)
 for(let i=0;i<4;i++){await next(page);await fits(page)}
})

test('the week, posts and messages look as reviewed',async({page})=>{
 await page.mouse.move(page.viewportSize().width-1,0)
 await page.evaluate(()=>document.activeElement.blur())
 await expect(page).toHaveScreenshot('aula-week.png',{fullPage:true})
 await next(page)
 await page.mouse.move(page.viewportSize().width-1,0)
 await page.evaluate(()=>document.activeElement.blur())
 await expect(week(page)).toHaveScreenshot('aula-closed-days.png')
})
