const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// Comments on bank transactions in the design. All data is the mockup's own.
const mockup=pathToFileURL(resolve('../index.html')).href+'#konto'
const row=(page,name)=>page.locator('#entries .listrow').filter({hasText:name})
const icon=(page,name)=>row(page,name).getByRole('button',{name:/^(Tilføj kommentar til|Kommentar til) /})
const popup=page=>page.getByRole('dialog',{name:/^Kommentar til /})
const field=page=>popup(page).getByRole('textbox',{name:'Kommentar'})
const save=page=>popup(page).getByRole('button',{name:'Gem'})
const open=page=>page.goto(mockup)

// The popup is on screen and its pointer is level with the icon, or under it where there is no room to the right.
async function pointsAt(page,name){
 const at=await icon(page,name).boundingBox(), box=await popup(page).boundingBox()
 const view=await page.evaluate(()=>document.documentElement.clientWidth)
 expect(box.x).toBeGreaterThanOrEqual(0)
 expect(box.x+box.width).toBeLessThanOrEqual(view)
 const side=await popup(page).getAttribute('data-side')
 const arrow=await popup(page).locator('.arrow').boundingBox()
 if(side==='right'){
  expect(box.x).toBeGreaterThan(at.x+at.width)
  expect(Math.abs(arrow.y+arrow.height/2-at.y-at.height/2)).toBeLessThan(3)
 }else{
  expect(Math.abs(arrow.x+arrow.width/2-at.x-at.width/2)).toBeLessThan(3)
  if(side==='below')expect(box.y).toBeGreaterThan(at.y+at.height)
  else expect(box.y+box.height).toBeLessThan(at.y)
 }
 return side
}

test('only transactions without a receipt have the icon, and it shows whether there is a comment',async({page})=>{
 await open(page)
 const rows=page.locator('#entries .listrow')
 const matched=rows.filter({has:page.getByRole('button',{name:/^Matchet med kvittering/})})
 const without=rows.filter({has:page.getByRole('button',{name:/^Tilknyt kvittering til/})})
 expect(await matched.count()).toBeGreaterThan(0)
 await expect(matched.locator('.note')).toHaveCount(0)
 await expect(without.locator('.note')).toHaveCount(await without.count())
 await expect(icon(page,'MobilePay til Mette')).toHaveClass(/filled/)
 await expect(icon(page,'MobilePay til Mette')).toHaveAttribute('title','Min del af gaven')
 await expect(icon(page,'MobilePay fra Jonas')).not.toHaveClass(/filled/)
 expect(await page.evaluate(()=>document.documentElement.scrollWidth>innerWidth)).toBe(false)
})

test('the popup points at the icon, saves with a spinner, opens prefilled and an empty field removes the comment',async({page},info)=>{
 await open(page)
 await icon(page,'MobilePay fra Jonas').click()
 await expect(field(page)).toBeFocused()
 await expect(field(page)).toHaveValue('')
 const side=await pointsAt(page,'MobilePay fra Jonas')
 // Right of the receipt tag there is seldom room beside the icon, so it opens below or above.
 expect(['below','above']).toContain(side)
 await field(page).fill('  Frokost, delt regning  ')
 await save(page).click()
 await expect(popup(page).locator('button[aria-busy=true]')).toBeVisible()
 // Nothing closes the popup while it saves.
 await page.keyboard.press('Escape')
 await expect(popup(page)).toBeVisible()
 await expect(popup(page)).toHaveCount(0)
 await expect(icon(page,'MobilePay fra Jonas')).toBeFocused()
 await expect(icon(page,'MobilePay fra Jonas')).toHaveClass(/filled/)
 await icon(page,'MobilePay fra Jonas').click()
 await expect(field(page)).toHaveValue('Frokost, delt regning')
 await field(page).fill(' ')
 await save(page).click()
 await expect(popup(page)).toHaveCount(0)
 await expect(icon(page,'MobilePay fra Jonas')).not.toHaveClass(/filled/)
})

test('Escape, a click outside and the icon again close without saving; only one popup is open',async({page})=>{
 await open(page)
 await icon(page,'MobilePay til Mette').click()
 await expect(field(page)).toHaveValue('Min del af gaven')
 await field(page).fill('Kasseret')
 await page.keyboard.press('Escape')
 await expect(popup(page)).toHaveCount(0)
 await expect(icon(page,'MobilePay til Mette')).toBeFocused()
 await icon(page,'MobilePay til Mette').click()
 await expect(field(page)).toHaveValue('Min del af gaven')
 await page.mouse.click(5,300)
 await expect(popup(page)).toHaveCount(0)
 await icon(page,'MobilePay til Mette').click()
 await icon(page,'MobilePay til Mette').click()
 await expect(popup(page)).toHaveCount(0)
 await icon(page,'MobilePay fra Jonas').click()
 await icon(page,'MobilePay til Mette').click()
 await expect(popup(page)).toHaveCount(1)
 await expect(field(page)).toHaveValue('Min del af gaven')
 await page.getByRole('button',{name:'← Alle konti'}).click()
 await expect(popup(page)).toHaveCount(0)
})

test('on a wide screen the popup opens to the right of the icon',async({page},info)=>{
 test.skip(info.project.name!=='1024')
 await page.setViewportSize({width:1920,height:900})
 await open(page)
 await icon(page,'MobilePay til Mette').click()
 const room=await icon(page,'MobilePay til Mette').evaluate(button=>document.documentElement.clientWidth-button.getBoundingClientRect().right-20)
 expect(await pointsAt(page,'MobilePay til Mette')).toBe(room>=240?'right':'below')
})

test('the popup stays on screen for the last line',async({page})=>{
 await open(page)
 const last=page.locator('#entries .listrow .note').last()
 await last.scrollIntoViewIfNeeded()
 await last.click()
 const box=await popup(page).boundingBox(), size=page.viewportSize()
 expect(box.y).toBeGreaterThanOrEqual(0)
 expect(box.y+box.height).toBeLessThanOrEqual(size.height)
})

const match=page=>page.locator('#match-dialog')
const note=page=>page.getByRole('textbox',{name:'Kommentar til kvitteringen'})
const kvittering=page=>row(page,'Kvickly').getByRole('button',{name:/^Matchet med kvittering/})
async function attach(page){
 await row(page,'Kvickly').getByRole('button',{name:/^Tilknyt kvittering til/}).click()
 await match(page).getByRole('button',{name:/^Vælg .*Kvickly/}).click()
 await expect(kvittering(page)).toBeVisible()
 await expect(row(page,'Kvickly').locator('.note')).toHaveCount(0)
}
async function detach(page){
 await kvittering(page).click()
 await match(page).getByRole('button',{name:'Fjern match'}).click()
 await expect(match(page).getByRole('button',{name:'Fjern match'})).toHaveCount(0)
 await match(page).getByRole('button',{name:'Luk'}).click()
}
async function see(page){
 await kvittering(page).click()
 await match(page).getByRole('link',{name:'Åbn kvittering'}).click()
}
async function receiptPage(page){
 await page.getByRole('button',{name:'Kvitteringer',exact:true}).first().click()
 await page.locator('#receipt-list').getByRole('button',{name:/Kvickly/}).first().click()
}
const toAccount=page=>page.getByRole('button',{name:'← Tilbage til kontoen'}).click()

test('attaching on the transaction moves its comment to the receipt, and it stays there when the match is removed',async({page})=>{
 await open(page)
 await attach(page)
 await see(page)
 await expect(note(page)).toHaveValue('Indkøb til fredagsmiddag')
 await toAccount(page)
 await detach(page)
 await expect(icon(page,'Kvickly')).not.toHaveClass(/filled/)
 await icon(page,'Kvickly').click()
 await expect(field(page)).toHaveValue('')
 await receiptPage(page)
 await expect(note(page)).toHaveValue('Indkøb til fredagsmiddag')
})

test('the moved comment is added under what the receipt says, also when typed and matched in one save',async({page})=>{
 await open(page)
 await receiptPage(page)
 await note(page).fill('Til gæsterne')
 await page.getByRole('button',{name:'Tilføj match med en bankpostering'}).click()
 await match(page).getByRole('button',{name:/^Vælg .*KVICKLY/}).click()
 await page.locator('.receipt-detail .save').click()
 await expect(note(page)).toHaveValue('Til gæsterne\nIndkøb til fredagsmiddag')
 await page.getByRole('link',{name:'Gå til posteringen'}).click()
 await expect(kvittering(page)).toBeVisible()
 await expect(row(page,'Kvickly').locator('.note')).toHaveCount(0)
 // A second comment on the freed transaction is added too, not replacing the first.
 await detach(page)
 await icon(page,'Kvickly').click()
 await field(page).fill('Delt med Mette')
 await save(page).click()
 await expect(popup(page)).toHaveCount(0)
 await attach(page)
 await see(page)
 await expect(note(page)).toHaveValue('Til gæsterne\nIndkøb til fredagsmiddag\nDelt med Mette')
})

test('the mockup control matches automatically, moves the comment and leaves removed matches alone',async({page})=>{
 await open(page)
 await page.getByText('Mockup: vis tilstande').click()
 const run=page.getByRole('button',{name:'Kør automatisk match'})
 await run.click()
 await expect(page.locator('#demo-matched')).toHaveText(/kvittering(er)? blev matchet/)
 await expect(kvittering(page)).toBeVisible()
 await expect(row(page,'Kvickly').locator('.note')).toHaveCount(0)
 await see(page)
 await expect(note(page)).toHaveValue('Indkøb til fredagsmiddag')
 await toAccount(page)
 await detach(page)
 await run.click()
 await expect(page.locator('#demo-matched')).toHaveText('Der var ingen sikre match.')
 await expect(icon(page,'Kvickly')).toBeVisible()
})

test('a matched transaction opens its receipt, and back returns to the line on the account',async({page})=>{
 await open(page)
 await row(page,'Kvickly').getByRole('button',{name:/^Tilknyt kvittering til/}).click()
 await expect(match(page).getByRole('link',{name:'Åbn kvittering'})).toHaveCount(0)
 await match(page).getByRole('button',{name:'Luk'}).click()
 await attach(page)
 await see(page)
 await expect(match(page)).toBeHidden()
 await expect(page.locator('.receipt-detail')).toBeVisible()
 await toAccount(page)
 await expect(page.locator('#entries')).toBeVisible()
 await expect(kvittering(page)).toBeFocused()
})

test('the account page with an open comment looks as reviewed',async({page})=>{
 await open(page)
 await icon(page,'MobilePay til Mette').click()
 await expect(popup(page)).toHaveScreenshot('comment-popup.png')
})

// The icon shares the receipt tag's column, so the lines keep their columns.
test('the icon follows the receipt tag, the tags stay aligned and nothing is covered, at any width',async({page},info)=>{
 await open(page)
 for(const width of info.project.name==='360'?[320,360,600]:[601,800,1024,1600]){
  await page.setViewportSize({width,height:900})
  const lines=await page.locator('#entries .listrow').evaluateAll(all=>all.map(line=>{
   const at=name=>line.querySelector(':scope>.'+name), box=element=>element.getBoundingClientRect(), row=box(line)
   // Where a part's own content may reach: its box without the room kept for the icon.
   const end=element=>box(element).right-parseFloat(getComputedStyle(element).paddingRight)
   const note=at('note')&&box(at('note'))
   const hits=note?['name','meta','status','amount'].filter(part=>{
    const other=box(at(part))
    return other.left<note.right&&end(at(part))>note.left&&other.top<note.bottom&&other.bottom>note.top
   }):[]
   const link=box(at('status').querySelector('[data-link]')), tag=box(at('status').querySelector('[data-tx]'))
   return {after:note?note.left-tag.right:null,tag:Math.round(tag.left-row.left),link:Math.round(link.left-row.left),order:link.right<=tag.left,name:box(at('name')).left-row.left,amount:row.right-box(at('amount')).right,status:row.right-box(at('status')).left,meta:box(at('meta')).left-row.left,hits,has:!!note}
  }))
  expect(lines.some(line=>line.has)&&lines.some(line=>!line.has)).toBe(true)
  for(const line of lines){
   expect(line.name,width+' px').toBeCloseTo(8,0)
   expect(line.amount,width+' px').toBeCloseTo(8,0)
   expect(line.order,width+' px').toBe(true)
   expect(line.hits,width+' px').toEqual([])
   if(line.has){
    expect(line.after,width+' px').toBeGreaterThanOrEqual(0)
    expect(line.after,width+' px').toBeLessThan(24)
   }
  }
  for(const part of ['link','tag'])expect(new Set(lines.map(line=>line[part])).size,part+' tags at '+width+' px').toBe(1)
  expect(await page.evaluate(()=>document.documentElement.scrollWidth>innerWidth),width+' px').toBe(false)
  // A narrow line sizes its right column by its own content.
  if(width>700)for(const part of ['meta','status'])expect(new Set(lines.map(line=>Math.round(line[part]))).size,part+' at '+width+' px').toBe(1)
 }
})
