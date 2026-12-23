const {test,expect}=require('@playwright/test')
const {readFileSync}=require('node:fs')
const {execFileSync}=require('node:child_process')
const {livePage}=require('./live-layout')
const hosted=process.env.ALFRED_INTEGRATION_TEST==='1'
let hub
test.beforeAll(()=>{
 test.setTimeout(180000)
 if(!hosted) hub=execFileSync('dotnet',['run','--project','../../src/Receipt.Tests','--','--example','hub'],{encoding:'utf8',timeout:170000})
})
test('long names and large totals stay on screen',async({page})=>{
 const long=execFileSync('dotnet',['run','--project','../../src/Receipt.Tests','--','--example','long'],{encoding:'utf8',timeout:25000})
 await page.setContent(long.slice(long.indexOf('<!doctype')))
 await livePage(page,'Kvitteringer')
 await expect(page.getByRole('cell',{name:/1\.234\.567,89 DKK/})).toBeInViewport({ratio:1})
})
test('live navigation separates owner routes from demo settings',async({page})=>{
 const base=hosted?'https://127.0.0.1:5188':'http://preview.invalid'
 if(!hosted) await page.route('**/*',route=>{
   const demo=new URL(route.request().url()).pathname==='/'
   return route.fulfill({contentType:'text/html; charset=utf-8',body:demo?readFileSync('../index.html'):hub.slice(hub.indexOf('<!doctype'))})
 })
 await page.goto(base)
 await page.getByRole('button',{name:'Indstillinger',exact:true}).click()
 await page.getByRole('link',{name:'Åbn egne data'}).press('Enter')
 await expect(page.getByRole('heading',{name:'Egne data'})).toBeVisible()
 for(const path of ['/live/bank','/live/receipts']) await expect(page.getByRole('main').locator('a[href="'+path+'"]')).toBeVisible()
 await expect(page.getByRole('link',{name:'Demo',exact:true})).toHaveAttribute('href','/')
 // The hosted page is served with the content security policy, the routed one without.
 await livePage(page,'Egne data')
 await expect(page).toHaveScreenshot('owner-hub.png')
})
