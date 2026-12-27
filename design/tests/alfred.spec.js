const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
const file=pathToFileURL(resolve('../index.html')).href

const menu=page=>page.getByRole('button',{name:'Alfred',exact:true})
const input=page=>page.getByRole('textbox',{name:'Besked til Alfred'})
const send=page=>page.getByRole('button',{name:'Send',exact:true})
const log=page=>page.getByRole('log',{name:'Samtale'})
const answers=page=>log(page).locator('.from-alfred .text')
const toggle=page=>page.getByRole('button',{name:'Tidligere chats'})
const list=page=>page.getByRole('navigation',{name:'Tidligere chats'})
const openList=async page=>{if(await toggle(page).getAttribute('aria-expanded')!=='true')await toggle(page).click()}
const ask=async(page,question)=>{
 await input(page).fill(question)
 await input(page).press('Enter')
 await expect(log(page)).toHaveAttribute('data-busy','false')
}
const sideways=page=>page.evaluate(()=>document.documentElement.scrollWidth-document.documentElement.clientWidth)

test.beforeEach(async({page})=>{
 await page.goto(file)
 await menu(page).click()
})

test('the menu opens a page with nothing but the chat, and leaving it restores the others',async({page})=>{
 await expect(menu(page)).toHaveAttribute('aria-pressed','true')
 await expect(page).toHaveTitle('Alfred · Alfred')
 await expect(page.locator('aside nav button[aria-pressed=true]')).toHaveCount(1)
 expect(await page.locator('main>*').evaluateAll(all=>all.filter(e=>e.getClientRects().length).map(e=>e.id))).toEqual(['alfred'])
 await expect(input(page)).toBeFocused()
 await page.getByRole('button',{name:'I dag',exact:true}).click()
 await expect(page.locator('#alfred')).toBeHidden()
 await expect(menu(page)).toHaveAttribute('aria-pressed','false')
 await expect(page.getByRole('heading',{level:1,name:'Godmorgen, Hildur'})).toBeVisible()
 await expect(page.locator('footer')).toBeVisible()
 await page.goto(file+'#alfred')
 await page.reload()
 await expect(input(page)).toBeVisible()
})

test('the input stays at the bottom while the messages scroll above it',async({page})=>{
 const atBottom=async()=>{
  const box=await input(page).boundingBox()
  expect(box.y+box.height).toBeGreaterThan(900-90)
  expect(box.y+box.height).toBeLessThanOrEqual(900)
 }
 await atBottom()
 for(let i=0;i<6;i++)await ask(page,'Spørgsmål '+i)
 await atBottom()
 expect(await page.evaluate(()=>scrollY)).toBe(0)
 expect(await log(page).evaluate(e=>e.scrollHeight>e.clientHeight&&e.scrollHeight-e.scrollTop-e.clientHeight<2)).toBe(true)
 expect(await sideways(page)).toBe(0)
})

test('Enter sends and Shift+Enter makes a new line',async({page})=>{
 await expect(send(page)).toBeDisabled()
 await input(page).fill('   ')
 await input(page).press('Enter')
 await expect(log(page).locator('.from-user')).toHaveCount(0)
 await input(page).fill('Første linje')
 await input(page).press('Shift+Enter')
 await input(page).pressSequentially('anden linje')
 await expect(input(page)).toHaveValue('Første linje\nanden linje')
 await input(page).press('Enter')
 await expect(input(page)).toHaveValue('')
 await expect(log(page).locator('.from-user .text')).toHaveText('Første linje\nanden linje',{useInnerText:true})
})

test('a thinking indicator shows, then the answer appears bit by bit',async({page})=>{
 await page.clock.install({time:new Date('2026-12-19T10:00:00')})
 await page.reload()
 await menu(page).click()
 await page.clock.pauseAt(new Date('2026-12-19T11:00:00'))
 await input(page).fill('Hvem er Arnold Schwarzenegger?')
 await send(page).click()
 await expect(page.getByRole('img',{name:'Alfred tænker'})).toBeVisible()
 await expect(log(page).locator('.from-user .text')).toBeVisible()
 await input(page).fill('Et til')
 await expect(send(page)).toBeDisabled()
 await input(page).press('Enter')
 await expect(input(page)).toHaveValue('Et til')
 await page.clock.runFor(1100)
 await expect(page.getByRole('img',{name:'Alfred tænker'})).toHaveCount(0)
 const part=await answers(page).innerText()
 expect(part.length).toBeGreaterThan(0)
 await page.clock.runFor(10000)
 const whole=await answers(page).innerText()
 expect(whole.startsWith(part)).toBe(true)
 expect(whole.length).toBeGreaterThan(part.length)
 await expect(send(page)).toBeEnabled()
})

test('the examples have their scripted answers, and anything else says it is a mockup',async({page})=>{
 // The sum is worked out from the same postings the account pages show.
 const total=await page.evaluate(()=>format(-transactions.filter(t=>t.day>0&&['Netto','Føtex','REMA 1000','Kvickly'].includes(t.name)).reduce((s,t)=>s+t.value,0)))
 expect(total).toBe('716,85')
 for(const [question,answer] of [
  ['Hvor meget har jeg brugt i supermarkeder i december?',total+' kr.'],
  ['How is the weather today','kun en mockup'],
  ['What is 2+2','2 + 2 = 4'],
  ["What was Arnold Schwarzeneggers last occupation",'guvernør i Californien'],
  ['Hvad er 12+2?','kun en mockup'],
  ['Opret en aftale i morgen','kun en mockup']
 ]){
  await ask(page,question)
  await expect(answers(page).last()).toContainText(answer)
 }
})

test('typed markup is shown as text',async({page})=>{
 await ask(page,'<img src=x onerror=alert(1)>')
 await expect(log(page).locator('.from-user .text')).toHaveText('<img src=x onerror=alert(1)>')
 await expect(log(page).locator('img[src=x]')).toHaveCount(0)
})

test('Ny chat starts over, and earlier chats can be reopened, also after a reload',async({page})=>{
 await ask(page,'What is 2+2')
 await page.getByRole('button',{name:'Ny chat'}).click()
 await expect(log(page).locator('.from-user')).toHaveCount(0)
 await expect(page.getByText('Hvad kan jeg hjælpe med?')).toBeVisible()
 await expect(input(page)).toBeFocused()
 await openList(page)
 await list(page).getByRole('button',{name:'What is 2+2',exact:true}).click()
 await expect(answers(page)).toHaveText('2 + 2 = 4.')
 await page.reload()
 await menu(page).click()
 await openList(page)
 await list(page).getByRole('button',{name:'What is 2+2',exact:true}).click()
 await expect(answers(page)).toHaveText('2 + 2 = 4.')
})

test('earlier chats are listed by date, newest first, with the open one marked',async({page})=>{
 await openList(page)
 const headings=()=>list(page).getByRole('heading',{level:3}).allTextContents()
 expect(await headings()).toEqual(['I dag','I går','Seneste 7 dage','November'])
 const titles=()=>list(page).locator('.open-chat').allTextContents()
 expect(await titles()).toEqual(['Hvor meget har jeg brugt i supermarkeder i december?','Hvad er 2+2?','Hvem er Arnold Schwarzenegger?','Hvad kan du hjælpe med?'])
 await list(page).getByRole('button',{name:'Hvem er Arnold Schwarzenegger?',exact:true}).click()
 await openList(page)
 await expect(list(page).locator('[aria-current=true]')).toHaveText('Hvem er Arnold Schwarzenegger?')
 // A new message moves its chat to the top, under today.
 await ask(page,'What is 2+2')
 expect((await titles())[0]).toBe('Hvem er Arnold Schwarzenegger?')
 await expect(list(page).getByRole('list',{name:'I dag'}).getByRole('button',{name:'Hvem er Arnold Schwarzenegger?',exact:true})).toBeVisible()
})

test('an answer finishes in its own chat',async({page})=>{
 await input(page).fill('What is 2+2')
 await input(page).press('Enter')
 await page.getByRole('button',{name:'Ny chat'}).click()
 await expect(log(page).locator('.message')).toHaveCount(0)
 await openList(page)
 await list(page).getByRole('button',{name:'What is 2+2',exact:true}).click()
 await expect(answers(page)).toHaveText('2 + 2 = 4.')
 await expect(log(page).locator('.message')).toHaveCount(2)
})

test('deleting a chat asks first',async({page})=>{
 await ask(page,'What is 2+2')
 await openList(page)
 const remove=list(page).getByRole('button',{name:'Slet chatten What is 2+2'})
 await remove.click()
 const dialog=page.getByRole('dialog',{name:'Vil du slette chatten?'})
 await dialog.getByRole('button',{name:'Annuller'}).click()
 await expect(remove).toBeVisible()
 await remove.click()
 await dialog.getByRole('button',{name:'Slet'}).click()
 await expect(dialog).toBeHidden()
 await expect(remove).toHaveCount(0)
 await expect(log(page).locator('.message')).toHaveCount(0)
})

test('the list of chats can be closed, and on a narrow screen it starts closed',async({page},info)=>{
 await openList(page)
 const heading=await list(page).getByRole('heading',{level:2}).boundingBox()
 const first=await list(page).locator('.open-chat').first().boundingBox()
 expect(heading.y).toBeLessThan(first.y)
 expect(first.width).toBeGreaterThan(150)
 await page.reload()
 await menu(page).click()
 const narrow=info.project.name==='360'
 await expect(toggle(page)).toHaveAttribute('aria-expanded',String(!narrow))
 await openList(page)
 await expect(list(page)).toBeVisible()
 expect(await sideways(page)).toBe(0)
 if(narrow){
  await page.keyboard.press('Escape')
  await expect(list(page)).toBeHidden()
  await expect(toggle(page)).toBeFocused()
  await openList(page)
  await list(page).getByRole('button',{name:'Hvad er 2+2?',exact:true}).click()
  await expect(list(page)).toBeHidden()
 }else{
  await toggle(page).click()
  await expect(list(page)).toBeHidden()
 }
})
