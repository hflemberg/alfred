const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// What is attached, seen from the posting without opening it. All data is the mockup's own.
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

const attached=page=>page.locator('#entries button[data-tx].matched').first()
const free=page=>page.locator('#entries button[data-tx].none').first()
const tip=page=>page.getByRole('tooltip')
const away=page=>page.mouse.move(page.viewportSize().width-4,page.viewportSize().height-4)
const inside=async page=>{
 const box=await tip(page).boundingBox(),view=page.viewportSize()
 expect(box.x).toBeGreaterThanOrEqual(0)
 expect(box.y).toBeGreaterThanOrEqual(0)
 expect(box.x+box.width).toBeLessThanOrEqual(view.width)
 expect(box.y+box.height).toBeLessThanOrEqual(view.height)
}

test('hovering an attached receipt shows shop, date and amount, inside the window',async({page})=>{
 await attached(page).hover()
 await expect(tip(page)).toBeVisible()
 await expect(tip(page).locator('dt')).toHaveText(['Butik','Dato','Beløb'])
 await expect(tip(page).locator('dd').nth(0)).not.toBeEmpty()
 await expect(tip(page).locator('dd').nth(1)).toHaveText(/^\d\d-\d\d-\d{4}$/)
 await expect(tip(page).locator('dd').nth(2)).toHaveText(/^−?[\d.]+,\d\d (kr\.|[A-Z]{3})$|^—$/)
 await expect(attached(page)).toHaveAttribute('aria-describedby','receipt-tip')
 await inside(page)
 await away(page)
 await expect(tip(page)).toBeHidden()
 await expect(attached(page)).not.toHaveAttribute('aria-describedby','receipt-tip')
})

test('the amount is in the receipt\'s own currency',async({page})=>{
 await page.evaluate(()=>{const receipt=receipts.find(item=>item.tx===Number(document.querySelector('#entries button[data-tx].matched').dataset.tx));receipt.currency='EUR';renderTransactions()})
 await attached(page).hover()
 await expect(tip(page).locator('dd').nth(2)).toHaveText(/ EUR$/)
})

test('nothing shows for a posting without a receipt',async({page})=>{
 await free(page).hover()
 await expect(tip(page)).toBeHidden()
 await free(page).focus()
 await expect(tip(page)).toBeHidden()
})

test('the keyboard shows it, Escape closes it, and the tag still opens',async({page})=>{
 // Focus that the keyboard moved.
 await attached(page).focus()
 await page.keyboard.press('Shift+Tab')
 await page.keyboard.press('Tab')
 await expect(attached(page)).toBeFocused()
 await expect(tip(page)).toBeVisible()
 await inside(page)
 await page.keyboard.press('Escape')
 await expect(tip(page)).toBeHidden()
 await page.keyboard.press('Enter')
 await expect(page.locator('#match-dialog')).toBeVisible()
 await expect(tip(page)).toBeHidden()
})

test('a click opens the receipt, also with the tooltip showing',async({page})=>{
 await attached(page).hover()
 await expect(tip(page)).toBeVisible()
 await attached(page).click()
 await expect(page.locator('#match-dialog')).toBeVisible()
 await expect(tip(page)).toBeHidden()
})
