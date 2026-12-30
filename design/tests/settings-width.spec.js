const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
const mockup=pathToFileURL(resolve('../index.html')).href

test('every section of Indstillinger is as wide as the page',async({page})=>{
 await page.goto(mockup)
 await page.getByRole('button',{name:'Indstillinger',exact:true}).click()
 const inside=await page.locator('main').evaluate(e=>{const s=getComputedStyle(e);return e.clientWidth-parseFloat(s.paddingLeft)-parseFloat(s.paddingRight)})
 for(const id of ['#settings','#bank-settings','#budget-settings'])expect(Math.abs((await page.locator(id).boundingBox()).width-inside)).toBeLessThanOrEqual(1)
 expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth)).toBeLessThanOrEqual(0)
})
