const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// The posting a linked one points to, read from its tag without opening it. All data is the mockup's own.
let errors

test.beforeEach(async({page})=>{
 errors=[]
 await page.clock.setFixedTime(new Date('2026-12-19T10:00:00Z'))
 page.on('pageerror',e=>errors.push(e.message))
 await page.goto(pathToFileURL(resolve('../index.html')).href+'#konto')
 // The sample link is on another account.
 await page.evaluate(()=>openAccount(transactions.find(tx=>tx.name==='Til opsparing').account))
})
test.afterEach(async({page})=>{
 expect(errors).toEqual([])
 expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth)).toBeLessThanOrEqual(0)
})

const linked=page=>page.locator('#entries button[data-link].matched').first()
const free=page=>page.locator('#entries button[data-link].none').first()
const tip=page=>page.getByRole('tooltip')
const inside=async page=>{
 const box=await tip(page).boundingBox(),view=page.viewportSize()
 expect(box.x).toBeGreaterThanOrEqual(0)
 expect(box.y).toBeGreaterThanOrEqual(0)
 expect(box.x+box.width).toBeLessThanOrEqual(view.width)
 expect(box.y+box.height).toBeLessThanOrEqual(view.height)
}

test('hovering a link shows the other posting\'s date, text and account',async({page})=>{
 const other=await linked(page).evaluate(tag=>{
  const to=transactions[transactions[Number(tag.dataset.link)].link]
  return {date:fullDate(to.day),text:to.name,account:accounts[to.account]}
 })
 await linked(page).hover()
 await expect(tip(page).locator('dt')).toHaveText(['Dato','Tekst','Konto'])
 await expect(tip(page).locator('dd')).toHaveText([other.date,other.text,other.account])
 expect(other.date).toMatch(/^\d\d-\d\d-\d{4}$/)
 await inside(page)
})

test('nothing shows for a posting without a link',async({page})=>{
 await free(page).hover()
 await expect(tip(page)).toBeHidden()
})

test('the keyboard shows it, and the tag opens as before',async({page})=>{
 await linked(page).focus()
 await page.keyboard.press('Shift+Tab')
 await page.keyboard.press('Tab')
 await expect(linked(page)).toBeFocused()
 await expect(tip(page)).toBeVisible()
 await expect(linked(page)).toHaveAttribute('aria-describedby','tag-tip')
 await page.keyboard.press('Enter')
 await expect(page.getByRole('heading',{name:'Linket postering'})).toBeVisible()
 await expect(tip(page)).toBeHidden()
 await page.getByRole('button',{name:'Luk'}).click()
 await linked(page).click()
 await expect(page.getByRole('heading',{name:'Linket postering'})).toBeVisible()
 await expect(tip(page)).toBeHidden()
})
