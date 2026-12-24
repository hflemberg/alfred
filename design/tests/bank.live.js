const {test,expect}=require('@playwright/test')
const {livePage}=require('./live-layout')
const host='http://127.0.0.1:53217'
const bank=host+'/konti'
const callbackAddress=host+'/live/bank/callback'
test('read-only consent binds state to browser and lists Danish bank data', async({page,request})=>{
  await page.goto(bank)
  await livePage(page,'Økonomi')
  await expect(page).toHaveScreenshot('bank-directory.png',{fullPage:true})
  await page.getByLabel('Bank',{exact:true}).selectOption('Testbank')
  await page.route('https://enablebanking.com/**',r=>r.fulfill({body:'mock'}))
  await page.getByRole('button',{name:'Forbind via Enable Banking'}).click()
  await page.waitForURL('https://enablebanking.com/**')
  const state=new URL(page.url()).searchParams.get('state')
  const callback=callbackAddress+'?code=demo&state='+state
  expect((await request.get(callback)).status()).toBe(400)
  await page.goto(callback)
  await expect(page.getByText('Budget <Test>')).toBeVisible()
  expect(await page.content()).not.toContain('secret-uid')
  await expect(page.getByText(/1\.000,20 kr\./)).toBeVisible()
  await livePage(page,'Økonomi')
  await expect(page).toHaveScreenshot('bank-accounts.png')
  await page.getByRole('button',{name:/Budget/}).click()
  await expect(page.getByText('Testbutik')).toBeVisible()
  await expect(page.getByText(/−12,34/)).toBeVisible()
  await livePage(page,'Økonomi')
  await expect(page).toHaveScreenshot('bank-transactions.png')
  expect((await page.request.get(callback)).status()).toBe(400)
})
