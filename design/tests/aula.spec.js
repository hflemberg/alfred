const {test, expect} = require('@playwright/test')
const {resolve} = require('node:path')

// Served from the file, so the optional local/aula.js can be answered here: the owner's own file never
// reaches a test or a screenshot. Every name and school day is made up.
const served = 'http://alfred.test/'
const button = (scope, name) => scope.getByRole('button', {name, exact: true})
let local

test.beforeEach(async ({page}) => {
 local = null
 await page.route(served + '**', route => {
  const path = new URL(route.request().url()).pathname
  if (path === '/') return route.fulfill({contentType: 'text/html; charset=utf-8', path: resolve(__dirname, '../index.html')})
  if (path === '/local/aula.js' && local) return route.fulfill({contentType: 'text/javascript; charset=utf-8', body: local})
  return route.fulfill({status: 404, body: ''})
 })
})

const open = async page => {
 await page.goto(served)
 await button(page.getByRole('navigation', {name: 'Hovedmenu'}), 'Aula').click()
}
const card = (page, name) => page.getByRole('region', {name, exact: true})
const cards = ['I dag i skolen', 'Det skal Nora have med', 'Lektier', 'Dagens skema']

test('the menu opens Aula with three tabs and the four answers on Dashboard', async ({page}) => {
 await open(page)
 await expect(page.getByRole('heading', {level: 1, name: 'Aula'})).toBeVisible()
 await expect(page.getByText('FREDAG · 18. DECEMBER 2026')).toBeVisible()
 await expect(page.getByText('Aula-udkast 1 · Opdigtede oplysninger')).toBeVisible()
 await expect(page.getByRole('tab')).toHaveText(['Dashboard', 'Beskeder', 'Kalender'])
 await expect(page.getByRole('tab', {name: 'Dashboard'})).toHaveAttribute('aria-selected', 'true')
 await expect(page.getByRole('tabpanel').getByRole('heading', {level: 2})).toHaveText(cards)
 await expect(card(page, 'I dag i skolen').getByRole('listitem')).toHaveCount(3)
 await expect(card(page, 'Det skal Nora have med').getByRole('listitem')).toHaveText([/Idrætstøj/, /Drikkedunk/, /Biblioteksbog/])
 await expect(card(page, 'Lektier').getByRole('listitem')).toHaveCount(2)
 await expect(card(page, 'Lektier')).toContainText('Til mandag 4. januar')
 const lessons = card(page, 'Dagens skema').getByRole('row')
 await expect(lessons).toHaveText([/Tid.*Fag/, /08:00.*Dansk/, /08:45.*Matematik/, /09:30.*Frikvarter/, /10:00.*Engelsk/, /10:45.*Idræt/, /11:30.*Juleafslutning/])
})

test('Beskeder and Kalender only say they come later, by mouse and keyboard', async ({page}) => {
 await open(page)
 await page.getByRole('tab', {name: 'Dashboard'}).press('ArrowRight')
 await expect(page.getByRole('tab', {name: 'Beskeder'})).toBeFocused()
 await expect(page.getByRole('tabpanel')).toHaveText('Beskeder kommer senere.')
 await page.keyboard.press('ArrowRight')
 await expect(page.getByRole('tabpanel')).toHaveText('Kalender kommer senere.')
 await page.keyboard.press('ArrowRight')
 await expect(page.getByRole('tab', {name: 'Dashboard'})).toBeFocused()
 await page.keyboard.press('End')
 await expect(page.getByRole('tab', {name: 'Kalender'})).toBeFocused()
 await page.keyboard.press('Home')
 await expect(card(page, 'Lektier')).toBeVisible()
 await page.getByRole('tab', {name: 'Beskeder'}).click()
 await expect(card(page, 'Lektier')).toBeHidden()
})

test('the child’s name comes from the optional local file', async ({page}) => {
 local = "window.alfredChild='Freja'"
 await open(page)
 await expect(card(page, 'Det skal Freja have med')).toBeVisible()
 await expect(page.getByRole('tabpanel')).not.toContainText('Nora')
})

test('leaving Aula restores the other pages', async ({page}) => {
 await open(page)
 const menu = page.getByRole('navigation', {name: 'Hovedmenu'})
 await expect(button(menu, 'Aula')).toHaveAttribute('aria-pressed', 'true')
 await expect(button(menu, 'I dag')).toHaveAttribute('aria-pressed', 'false')
 await button(menu, 'I dag').click()
 await expect(page.getByRole('tablist', {name: 'Aula'})).toBeHidden()
 await expect(button(menu, 'Aula')).toHaveAttribute('aria-pressed', 'false')
 await expect(page.getByRole('heading', {level: 1})).toHaveText('Godmorgen, Alex')
 await expect(page.getByText('LØRDAG · 19. DECEMBER 2026')).toBeVisible()
 await expect(page.getByRole('heading', {name: 'Dagens aftaler'})).toBeVisible()
 for (const [name, heading] of [['Kalender', 'Kalender'], ['Bil', 'Bil'], ['Økonomi', 'Konti']]) {
  await button(menu, 'Aula').click()
  await button(menu, name).click()
  await expect(page.getByRole('heading', {level: 1})).toHaveText(heading)
  await expect(page.getByRole('tablist', {name: 'Aula'})).toBeHidden()
 }
})

test('#aula opens the page, and it fits the screen', async ({page}) => {
 await page.goto(served + '#aula')
 await expect(page.getByRole('heading', {level: 1, name: 'Aula'})).toBeVisible()
 const width = page.viewportSize().width
 expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(width)
 const boxes = []
 for (const name of cards) boxes.push(await card(page, name).boundingBox())
 if (width === 360) for (let i = 1; i < 4; i++) expect(boxes[i].y).toBeGreaterThanOrEqual(boxes[i - 1].y + boxes[i - 1].height)
 else {
  expect(boxes[1].y).toBe(boxes[0].y)
  expect(boxes[3].y).toBe(boxes[2].y)
 }
})

test('the dashboard looks as reviewed', async ({page}) => {
 await open(page)
 await page.mouse.move(page.viewportSize().width - 1, 0)
 await expect(page).toHaveScreenshot('aula-dashboard.png', {fullPage: true})
})
