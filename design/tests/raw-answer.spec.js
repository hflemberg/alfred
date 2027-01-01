const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// The temporary button that downloads the bank's own answer. All data is the mockup's own.
const mockup=pathToFileURL(resolve('../index.html')).href

test('Indstillinger offers the bank\'s raw answer for a connected bank, with a spinner while it is fetched',async({page})=>{
 await page.goto(mockup)
 await page.getByRole('button',{name:'Indstillinger',exact:true}).click()
 await page.getByRole('link',{name:'Bank',exact:true}).click()
 const block=page.locator('#bank-raw'),button=block.getByRole('button',{name:'Hent råt svar fra banken'})
 await expect(block).toContainText('Alfred gemmer og importerer intet')
 await button.click()
 await expect(button).toHaveAttribute('aria-busy','true')
 await expect(block.getByRole('status')).toContainText('Simuleret')
 expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth)).toBeLessThanOrEqual(0)
 // Without a connected bank there is nothing to fetch.
 await page.getByText('Mockup: vis tilstande').click()
 await page.locator('#demo-bank').selectOption('none')
 await page.getByRole('button',{name:'Indstillinger',exact:true}).click()
 await page.getByRole('link',{name:'Bank',exact:true}).click()
 await expect(button).toHaveCount(0)
})
