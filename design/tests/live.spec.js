const {test,expect}=require('@playwright/test')
const {readFileSync}=require('node:fs')
test('live navigation separates owner routes from demo settings',async({page})=>{
 const hosted=process.env.ALFRED_INTEGRATION_TEST==='1'
 const base=hosted?'https://127.0.0.1:5188':'http://preview.invalid'
 if(!hosted) await page.route('**/*',route=>{
   const file=new URL(route.request().url()).pathname==='/'?'../index.html':'../../src/Alfred.Draft/live.html'
   return route.fulfill({contentType:'text/html',body:readFileSync(file)})
 })
 await page.goto(base)
 await page.getByRole('button',{name:'Indstillinger',exact:true}).click()
 await page.getByRole('link',{name:'Åbn egne data'}).press('Enter')
 await expect(page.getByRole('heading',{name:'Egne data'})).toBeVisible()
 for(const path of ['/live/bank','/live/receipts','/']) await expect(page.locator('a[href="'+path+'"]')).toBeVisible()
 await expect(page).toHaveScreenshot('owner-hub.png')
})
