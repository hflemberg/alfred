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
 await page.getByRole('button',{name:'Økonomi',exact:true}).click(); await page.getByRole('tab',{name:'Kvitteringer',exact:true}).click()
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

for(const [file,status] of [['SCAN_08.jpg','Mislykkedes'],['Stort_bilag.pdf','Kan ikke aflæses']])
 test('saving removes "'+status+'"',async({page})=>{
  await page.getByRole('tab',{name:'Uidentificerede billeder'}).click()
  await page.getByRole('button',{name:'Vis '+file,exact:true}).click()
  const view=page.locator('#receipt-view')
  await view.getByLabel('Dato',{exact:true}).fill('16-12-2026')
  await view.getByLabel('Total',{exact:true}).fill('45,00')
  await view.getByRole('button',{name:'Gem og godkend kvittering'}).click()
  await page.getByRole('tab',{name:'Kvitteringer',exact:true}).click()
  const saved=row(page,file)
  await expect(saved.locator('.status')).toHaveText('Behandlet')
  await expect(saved.locator('.amount')).toHaveText('45,00 kr.')
 })

test('leaving without saving keeps the request to check it',async({page})=>{
 const matas=row(page,'IMG_0412.png')
 await matas.getByRole('button').click()
 await page.getByRole('button',{name:'← Alle kvitteringer'}).click()
 await expect(matas.locator('.status')).toHaveText('Tjek beløb')
})

test('a saved receipt stops saying that a reading failed, also when it fails again',async({page})=>{
 const matas=row(page,'IMG_0412.png'),view=page.locator('#receipt-view'),status=view.locator('.processed')
 // Reading a picture added to the receipt fails.
 const failReading=async()=>{
  await view.getByRole('link',{name:'Aflæsning af SCAN_08.jpg'}).click()
  await page.evaluate(()=>demo.result='failed')
  await view.getByRole('button',{name:'Send og aflæs'}).click()
  await expect(view).toContainText('Aflæsningen mislykkedes')
  await view.getByRole('link',{name:'Del af kvittering →'}).click()
 }
 await matas.getByRole('button').click()
 await view.getByRole('button',{name:'+ Tilføj billede'}).click()
 const dialog=page.getByRole('dialog')
 await dialog.getByRole('checkbox',{name:'SCAN_08.jpg'}).check()
 await dialog.getByRole('button',{name:'Tilføj (1)'}).click()
 await expect(dialog).toBeHidden()
 await failReading()
 await expect(status).toHaveText('Mislykkedes')
 await view.getByRole('button',{name:'Gem',exact:true}).click()
 await expect(matas.locator('.status')).toHaveText('Behandlet')
 await matas.getByRole('button').click()
 await failReading()
 await expect(status).toHaveText('Behandlet')
})
