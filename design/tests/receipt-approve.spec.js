const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// "Gem" on a receipt is the owner's approval: nothing asks to be checked afterwards. All data is made up.
let errors

test.beforeEach(async({page})=>{
 errors=[]
 await page.clock.setFixedTime(new Date('2026-12-19T10:00:00Z'))
 page.on('pageerror',e=>errors.push(e.message))
 await page.goto(pathToFileURL(resolve('../index.html')).href)
 await page.getByRole('button',{name:'Kvitteringer',exact:true}).click()
})
test.afterEach(()=>expect(errors).toEqual([]))

const row=(page,file)=>page.locator('#receipt-list tbody tr').filter({has:page.getByRole('button',{name:new RegExp('Åbn kvittering [^,]*'+file.replace('.','\\.'))})})
const asking=page=>page.locator('#receipt-list tbody .status').filter({hasText:'Tjek beløb'})

test('saving a receipt unchanged removes the request to check it and shows its amount',async({page})=>{
 const matas=row(page,'IMG_0412.png'),view=page.locator('#receipt-view')
 await expect(matas.locator('.status')).toHaveText('Tjek beløb')
 await expect(matas.locator('.amount')).toHaveText('—')
 const others=await asking(page).count()
 await matas.getByRole('button').click()
 await expect(view.locator('.processed')).toHaveText('Tjek beløb')
 await expect(view).toContainText('Kontrollér summen på billedet')
 const total=await view.getByLabel('Total',{exact:true}).inputValue()
 await view.getByRole('button',{name:'Gem',exact:true}).click()
 await expect(matas.locator('.status')).toHaveText('Behandlet')
 await expect(matas.locator('.amount')).toHaveText(total+' kr.')
 // Only the saved one.
 await expect(asking(page)).toHaveCount(others-1)
 await matas.getByRole('button').click()
 await expect(view.locator('.processed')).toHaveText('Behandlet')
 await expect(view).not.toContainText('Kontrollér')
})

test('leaving without saving keeps the request to check it',async({page})=>{
 const matas=row(page,'IMG_0412.png')
 await matas.getByRole('button').click()
 await page.getByRole('button',{name:'← Alle kvitteringer'}).click()
 await expect(matas.locator('.status')).toHaveText('Tjek beløb')
})
