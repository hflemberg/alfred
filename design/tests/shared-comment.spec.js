const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// One comment on a receipt, shown on the receipt and on its transaction, and the way from the transaction to the
// receipt and back. All data is the mockup's own.
const mockup=pathToFileURL(resolve('../index.html')).href+'#konto'
let errors

test.beforeEach(async({page})=>{
 errors=[]
 page.on('pageerror',e=>errors.push(e.message))
 await page.goto(mockup)
})
test.afterEach(async({page})=>{
 expect(errors).toEqual([])
 expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth)).toBeLessThanOrEqual(0)
})

// The mockup has Føtex lines both with and without a receipt; the one with is meant.
const row=(page,name)=>{
 const all=page.locator('#entries .listrow').filter({hasText:name})
 return name==='Føtex'?all.filter({has:page.getByRole('button',{name:/^Matchet med kvittering/})}):all
}
const icon=(page,name)=>row(page,name).first().getByRole('button',{name:/^(Tilføj kommentar til|Kommentar til) /})
const tag=(page,name)=>row(page,name).first().getByRole('button',{name:/^(Matchet med|Tilknyt) kvittering/})
const popup=page=>page.getByRole('dialog',{name:/^Kommentar til /})
const field=page=>popup(page).getByRole('textbox',{name:'Kommentar'})
const match=page=>page.locator('#match-dialog')
const note=page=>page.getByRole('textbox',{name:'Kommentar til kvitteringen'})
const openReceipt=page=>match(page).getByRole('button',{name:'Åbn kvittering'})
const back=page=>page.getByRole('button',{name:'← Tilbage til posteringerne'})
async function comment(page,name,text){
 await icon(page,name).click()
 await field(page).fill(text)
 await popup(page).getByRole('button',{name:'Gem'}).click()
 await expect(popup(page)).toHaveCount(0)
}
async function toReceipt(page,name){
 await tag(page,name).click()
 await openReceipt(page).click()
}
async function save(page){
 await page.locator('.receipt-detail .save').click()
 await expect(page.locator('[aria-busy=true]')).toHaveCount(0)
}

test('the comment of an attached receipt is shown on its transaction',async({page})=>{
 await tag(page,'Kvickly').click()
 await match(page).getByRole('button',{name:/^Vælg .*Kvickly/}).click()
 await expect(tag(page,'Kvickly')).toHaveText('✓ Kvittering')
 await expect(icon(page,'Kvickly')).toHaveClass(/filled/)
 await icon(page,'Kvickly').hover();await expect(page.getByRole('tooltip')).toHaveText('Indkøb til fredagsmiddag')
 await icon(page,'Kvickly').click()
 await expect(field(page)).toHaveValue('Indkøb til fredagsmiddag')
})

test('it is changed from either place, and both show the change',async({page})=>{
 await expect(icon(page,'Føtex')).not.toHaveClass(/filled/)
 await comment(page,'Føtex','Skrevet på posteringen')
 await expect(icon(page,'Føtex')).toBeFocused()
 await icon(page,'Føtex').hover();await expect(page.getByRole('tooltip')).toHaveText('Skrevet på posteringen')
 await toReceipt(page,'Føtex')
 await expect(note(page)).toHaveValue('Skrevet på posteringen')
 await note(page).fill('Rettet på kvitteringen')
 await save(page)
 await icon(page,'Føtex').hover();await expect(page.getByRole('tooltip')).toHaveText('Rettet på kvitteringen')
 await comment(page,'Føtex','')
 await expect(icon(page,'Føtex')).not.toHaveClass(/filled/)
 await toReceipt(page,'Føtex')
 await expect(note(page)).toHaveValue('')
})

test('a receipt takes a longer comment than a transaction without one',async({page})=>{
 await icon(page,'Føtex').click()
 await expect(field(page)).toHaveAttribute('maxlength','10000')
 await page.keyboard.press('Escape')
 await tag(page,'Kvickly').scrollIntoViewIfNeeded()
 await icon(page,'Kvickly').click()
 await expect(field(page)).toHaveAttribute('maxlength','500')
})

test('the filter for comments counts the comment on the receipt',async({page})=>{
 await comment(page,'Føtex','Til gæsterne')
 await page.getByRole('button',{name:'Søg og filtrér'}).click()
 await page.getByRole('checkbox',{name:'Kun med kommentar'}).check()
 await expect(row(page,'Føtex')).toHaveCount(1)
})

test('Åbn kvittering stands next to Fjern match, and back returns to the list as it was',async({page})=>{
 await page.getByRole('button',{name:'Søg og filtrér'}).click()
 await page.getByRole('checkbox',{name:'Kun med kvittering'}).check()
 await page.getByRole('searchbox').first().fill('a')
 const names=await page.locator('#entries .listrow .name').allTextContents()
 await page.setViewportSize({width:page.viewportSize().width,height:500})
 const button=page.locator('#entries .listrow').last().getByRole('button',{name:/^Matchet med kvittering/})
 await button.scrollIntoViewIfNeeded()
 const at=await page.evaluate(()=>scrollY), name=await button.getAttribute('aria-label')
 expect(at).toBeGreaterThan(0)
 await button.click()
 const open=await openReceipt(page).boundingBox(), remove=await match(page).getByRole('button',{name:'Fjern match'}).boundingBox()
 expect(Math.abs(open.y-remove.y)).toBeLessThan(1)
 expect(remove.x-open.x-open.width).toBeGreaterThanOrEqual(0)
 expect(remove.x-open.x-open.width).toBeLessThan(20)
 await openReceipt(page).click()
 await expect(match(page)).toBeHidden()
 await expect(page.getByRole('heading',{level:1})).toHaveText('Kvitteringer')
 await expect(back(page)).toBeFocused()
 await expect(page.locator('#receipt-view .receipt-detail')).toBeVisible()
 await back(page).click()
 await expect(page.getByRole('heading',{level:1})).toHaveText('Konti')
 await expect(page.getByRole('checkbox',{name:'Kun med kvittering'})).toBeChecked()
 await expect(page.getByRole('searchbox').first()).toHaveValue('a')
 await expect(page.locator('#entries .listrow .name')).toHaveText(names)
 await expect.poll(()=>page.evaluate(()=>scrollY)).toBe(at)
 await expect(page.getByRole('button',{name,exact:true})).toBeFocused()
})

test('Gem on a receipt opened from a posting returns to the postings',async({page})=>{
 const button=page.locator('#entries .listrow').getByRole('button',{name:/^Matchet med kvittering/}).first()
 await button.scrollIntoViewIfNeeded()
 const name=await button.getAttribute('aria-label')
 await button.click()
 await openReceipt(page).click()
 await page.locator('#receipt-view .save-row button').click()
 await expect(page.getByRole('heading',{level:1})).toHaveText('Konti')
 await expect(page.getByRole('button',{name,exact:true})).toBeFocused()
})
