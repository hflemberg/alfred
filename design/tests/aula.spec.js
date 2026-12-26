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
const today = ['I dag i skolen', 'Det skal Nora have med', 'Lektier', 'Dagens skema']
const monday = ['I skolen mandag', 'Det skal Nora have med mandag', 'Lektier', 'Skemaet mandag']
const headings = page => page.getByRole('tabpanel').getByRole('region').getByRole('heading', {level: 2})
const state = async (page, label) => {
 await page.getByText('Mockup: vis tilstande (findes ikke i appen)').filter({visible: true}).click()
 await page.getByLabel('Aula-dag').selectOption({label})
}
const still = async page => {
 await page.mouse.move(page.viewportSize().width - 1, 0)
}

test('a weekend says there is no school and offers the next school day', async ({page}) => {
 await open(page)
 await expect(page.getByRole('heading', {level: 1, name: 'Aula'})).toBeVisible()
 await expect(page.getByText('LØRDAG · 19. DECEMBER 2026')).toBeVisible()
 await expect(page.getByText('Aula-udkast 2 · Opdigtede oplysninger')).toBeVisible()
 await expect(page.getByRole('tab')).toHaveText(['Dashboard', 'Beskeder', 'Kalender'])
 await expect(page.getByRole('heading', {name: 'Det er weekend, ingen skole i dag', exact: true})).toBeVisible()
 await expect(page.getByRole('tabpanel')).toContainText('Næste skoledag er mandag 21. december')
 await expect(page.getByRole('table')).toHaveCount(0)
 await expect(card(page, 'Lektier')).toBeHidden()
})

test('the next school day is labelled with day and date, and there is a way back', async ({page}) => {
 await open(page)
 await button(page, 'Vis næste skoledag').click()
 await expect(page.getByRole('heading', {name: 'Næste skoledag: mandag 21. december'})).toBeVisible()
 await expect(button(page, 'Tilbage til i dag')).toBeFocused()
 await expect(page.getByText('LØRDAG · 19. DECEMBER 2026')).toBeVisible()
 await expect(page.getByText('ingen skole i dag')).toBeHidden()
 await expect(headings(page)).toHaveText(monday)
 await expect(card(page, 'I skolen mandag').getByRole('listitem')).toHaveCount(3)
 await expect(card(page, 'Det skal Nora have med mandag').getByRole('listitem')).toHaveText([/Idrætstøj/, /Drikkedunk/, /Biblioteksbog/])
 await expect(card(page, 'Lektier').getByRole('listitem')).toHaveCount(2)
 await expect(card(page, 'Skemaet mandag').getByRole('row')).toHaveText([/Tid.*Fag/, /08:00.*Dansk/, /08:45.*Matematik/, /09:30.*Frikvarter/, /10:00.*Engelsk/, /10:45.*Idræt/, /11:30.*Juleafslutning/])
 await page.keyboard.press('Enter')
 await expect(page.getByRole('heading', {name: 'Det er weekend, ingen skole i dag'})).toBeVisible()
 await expect(button(page, 'Vis næste skoledag')).toBeFocused()
})

test('a school day shows today, without an offer', async ({page}) => {
 await open(page)
 await state(page, 'Skoledag · mandag 21. december')
 await expect(page.getByText('MANDAG · 21. DECEMBER 2026')).toBeVisible()
 await expect(headings(page)).toHaveText(today)
 await expect(button(page, 'Vis næste skoledag')).toBeHidden()
 await expect(button(page, 'Tilbage til i dag')).toBeHidden()
})

test('a holiday has its own message and leads to the first day after it', async ({page}) => {
 await open(page)
 await state(page, 'Ferie · torsdag 24. december')
 await expect(page.getByText('TORSDAG · 24. DECEMBER 2026')).toBeVisible()
 await expect(page.getByRole('heading', {name: 'Det er juleferie, ingen skole i dag'})).toBeVisible()
 await button(page, 'Vis næste skoledag').click()
 await expect(page.getByRole('heading', {name: 'Næste skoledag: mandag 4. januar'})).toBeVisible()
 await expect(card(page, 'I skolen mandag')).toContainText('Første skoledag efter juleferien')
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
 await expect(button(page, 'Vis næste skoledag')).toBeVisible()
 await page.getByRole('tab', {name: 'Beskeder'}).click()
 await expect(button(page, 'Vis næste skoledag')).toBeHidden()
})

test('the child’s name comes from the optional local file', async ({page}) => {
 local = "window.alfredChild='Freja'"
 await open(page)
 await button(page, 'Vis næste skoledag').click()
 await expect(card(page, 'Det skal Freja have med mandag')).toBeVisible()
 await expect(page.getByRole('tabpanel')).not.toContainText('Nora')
})

test('leaving Aula restores the other pages', async ({page}) => {
 await open(page)
 await state(page, 'Skoledag · mandag 21. december')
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
 const fits = async () => expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(width)
 await fits()
 await button(page, 'Vis næste skoledag').click()
 await fits()
 const boxes = []
 for (const name of monday) boxes.push(await card(page, name).boundingBox())
 if (width === 360) for (let i = 1; i < 4; i++) expect(boxes[i].y).toBeGreaterThanOrEqual(boxes[i - 1].y + boxes[i - 1].height)
 else {
  expect(boxes[1].y).toBe(boxes[0].y)
  expect(boxes[3].y).toBe(boxes[2].y)
 }
})

test('the weekend and the next school day look as reviewed', async ({page}) => {
 await open(page)
 await still(page)
 await expect(page).toHaveScreenshot('aula-weekend.png', {fullPage: true})
 await button(page, 'Vis næste skoledag').click()
 await still(page)
 await page.evaluate(() => document.activeElement.blur())
 await expect(page).toHaveScreenshot('aula-next-day.png', {fullPage: true})
})
