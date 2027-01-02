const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// The comment of a posting, read from its icon without opening it. All data is made up.
let errors

test.beforeEach(async({page})=>{
 errors=[]
 await page.clock.setFixedTime(new Date('2026-12-19T10:00:00Z'))
 page.on('pageerror',e=>errors.push(e.message))
 await page.goto(pathToFileURL(resolve('../index.html')).href+'#konto')
})
test.afterEach(async({page})=>{
 expect(errors).toEqual([])
 expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth)).toBeLessThanOrEqual(0)
})

const written=page=>page.locator('#entries button[data-note].filled').first()
const empty=page=>page.locator('#entries button[data-note]:not(.filled)').first()
const tip=page=>page.getByRole('tooltip')
const popup=page=>page.locator('.note-pop[open]')
const inside=async page=>{
 const box=await tip(page).boundingBox(),view=page.viewportSize()
 expect(box.x).toBeGreaterThanOrEqual(0)
 expect(box.y).toBeGreaterThanOrEqual(0)
 expect(box.x+box.width).toBeLessThanOrEqual(view.width)
 expect(box.y+box.height).toBeLessThanOrEqual(view.height)
}
// Replaces the first comment through its own popup.
const write=async(page,text)=>{
 await written(page).click()
 await popup(page).getByRole('textbox').fill(text)
 await popup(page).getByRole('button',{name:'Gem'}).click()
 await expect(popup(page)).toHaveCount(0)
 await page.mouse.move(page.viewportSize().width-4,page.viewportSize().height-4)
}

test('hovering the icon of a comment shows it, with its line breaks and long text wrapped',async({page})=>{
 const long='Gaver til fødselsdagen\nog kage '+'meget '.repeat(40)+'x'.repeat(80)
 await write(page,long)
 await written(page).hover()
 await expect(tip(page)).toBeVisible()
 expect(await tip(page).locator('p').evaluate(e=>e.innerText)).toContain('fødselsdagen\nog kage')
 await expect(tip(page)).toContainText('x'.repeat(80))
 expect(await tip(page).locator('p').evaluate(e=>e.scrollWidth-e.clientWidth)).toBeLessThanOrEqual(0)
 await inside(page)
 // The browser's own tooltip would lie on top of it.
 await expect(written(page)).not.toHaveAttribute('title')
})

test('a very long comment is cut off inside the window',async({page})=>{
 await write(page,'en linje\n'.repeat(45))
 await written(page).hover()
 await inside(page)
})

test('nothing shows for a posting without a comment',async({page})=>{
 await empty(page).hover()
 await expect(tip(page)).toBeHidden()
})

test('the keyboard shows it, and the icon opens the comment as before',async({page})=>{
 await written(page).focus()
 await page.keyboard.press('Shift+Tab')
 await page.keyboard.press('Tab')
 await expect(written(page)).toBeFocused()
 await expect(tip(page)).toBeVisible()
 await expect(written(page)).toHaveAttribute('aria-describedby','tag-tip')
 await page.keyboard.press('Enter')
 await expect(popup(page)).toHaveCount(1)
 await expect(tip(page)).toBeHidden()
 await page.keyboard.press('Escape')
 await expect(popup(page)).toHaveCount(0)
 await written(page).click()
 await expect(popup(page)).toHaveCount(1)
 await expect(tip(page)).toBeHidden()
})
