const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
const mockup=pathToFileURL(resolve('../index.html')).href

test('every item of Indstillinger is as wide as the room beside its menu',async({page})=>{
 await page.goto(mockup)
 await page.getByRole('button',{name:'Indstillinger',exact:true}).click()
 const inside=(await page.locator('#settings-content').boundingBox()).width
 for(const [name,id] of [['Google Drev','#settings'],['Google Kalender','#calendar-settings'],['Bank','#bank-settings'],['Aula','#aula-settings'],['Generelt','#general-settings']]){
  await page.getByRole('navigation',{name:'Indstillinger'}).getByRole('link',{name,exact:true}).click()
  await expect(page.locator(id)).toBeVisible()
  expect(Math.abs((await page.locator(id).boundingBox()).width-inside),id).toBeLessThanOrEqual(1)
 }
 expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth)).toBeLessThanOrEqual(0)
})
