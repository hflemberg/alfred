const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
const {livePage}=require('./live-layout')
const app='http://127.0.0.1:53277'
const mockup=pathToFileURL(resolve('../index.html')).href

const input=page=>page.getByRole('textbox',{name:'Besked til Alfred'})
const send=page=>page.getByRole('button',{name:'Send',exact:true})
const log=page=>page.getByRole('log',{name:'Samtale'})
const questions=page=>log(page).locator('.from-user .text')
const answers=page=>log(page).locator('.from-alfred .text')
const thinking=page=>page.getByRole('img',{name:'Alfred tænker'})
const toggle=page=>page.getByRole('button',{name:'Tidligere chats'})
const list=page=>page.getByRole('navigation',{name:'Tidligere chats'})
const openList=async page=>{if(await toggle(page).getAttribute('aria-expanded')!=='true')await toggle(page).click()}
const titles=page=>page.locator('#chat-list .open-chat').allTextContents()
const post=(page,path)=>page.request.post(app+path,{headers:{Origin:app}})
const sideways=page=>page.evaluate(()=>document.documentElement.scrollWidth-document.documentElement.clientWidth)
const seeded=['Hvad bruger jeg på el?','Hvor handler jeg mest?']
const ask=async(page,question)=>{
 await input(page).fill(question)
 await input(page).press('Enter')
 await expect(log(page)).toHaveAttribute('data-busy','false')
}
// The list is filled after the page has loaded.
const open=async page=>{
 await page.goto(app+'/alfred')
 await expect(page.locator('#chat-list .open-chat').first()).toBeAttached()
}

let outside, violations
test.beforeEach(async({page})=>{
 outside=[];violations=[]
 await post(page,'/test/reset')
 page.on('request',request=>{const url=request.url();if(!url.startsWith(app)&&!url.startsWith('file:')&&!url.startsWith('data:'))outside.push(url)})
 page.on('console',message=>{if(/Content Security Policy/i.test(message.text()))violations.push(message.text())})
 page.on('pageerror',error=>violations.push(error.message))
 await open(page)
})
test.afterEach(()=>{expect(outside).toEqual([]);expect(violations).toEqual([])})

test('the page is the mockup chat with the app menu, an empty chat and no sideways scroll',async({page})=>{
 await expect(page).toHaveTitle('Alfred · Alfred')
 await expect(page.getByRole('heading',{level:1,name:'Alfred',exact:true})).toBeVisible()
 await expect(page.getByText('Hvad kan jeg hjælpe med?')).toBeVisible()
 await expect(input(page)).toBeFocused()
 await expect(send(page)).toBeDisabled()
 await expect(log(page).locator('.message')).toHaveCount(0)
 await expect(page.getByRole('navigation',{name:'Hovedmenu'}).getByRole('link').nth(1)).toHaveAccessibleName('Alfred')
 await livePage(page,'Alfred')
 expect(await sideways(page)).toBe(0)
 await expect(page).toHaveScreenshot('alfred-empty.png')
})

test('the chat has the measures and colours of the mockup',async({page},info)=>{
 const look=selector=>page.locator(selector).evaluateAll(all=>all.filter(e=>e.getClientRects().length).map(e=>{
  const s=getComputedStyle(e), box=e.getBoundingClientRect()
  return [Math.round(box.x),Math.round(box.width),Math.round(box.height),s.fontSize,s.fontWeight,s.color,s.backgroundColor,s.borderRadius,s.padding]
 }))
 const selectors=['#chat-top button','#chat-main','#chat-form .composer','#chat-input','#chat-send','#chat-empty','#chat-list h2','#chat-list h3','#chat-list .open-chat']
 const measure=async()=>{
  await openList(page)
  await page.mouse.move(page.viewportSize().width-2,2)
  const seen={}
  for(const selector of selectors) seen[selector]=(await look(selector)).slice(0,1)
  return seen
 }
 const real=await measure()
 await page.goto(mockup)
 await page.getByRole('button',{name:'Alfred',exact:true}).click()
 // The line under the box is the mockup's own marker and has no counterpart in the app.
 await page.locator('#chat-form small').evaluate(e=>e.remove())
 const wanted=await measure()
 for(const selector of selectors){
  expect(wanted[selector].length,selector).toBeGreaterThan(0)
  expect(real[selector],selector).toEqual(wanted[selector])
 }
})

test('Enter and the button send, Shift+Enter makes a new line, and the answer is saved',async({page})=>{
 await input(page).fill('   ')
 await input(page).press('Enter')
 await expect(log(page).locator('.message')).toHaveCount(0)
 await input(page).fill('Første linje')
 await input(page).press('Shift+Enter')
 await input(page).pressSequentially('anden linje')
 await input(page).press('Enter')
 await expect(input(page)).toHaveValue('')
 await expect(questions(page)).toHaveText('Første linje\nanden linje',{useInnerText:true})
 await expect(answers(page)).toHaveText('Svar: Første linje\nanden linje',{useInnerText:true})
 await input(page).fill('Hvor meget i supermarkeder?')
 await send(page).click()
 await expect(answers(page).last()).toContainText('kr. i supermarkeder.')
 await open(page)
 await openList(page)
 await list(page).getByRole('button',{name:'Første linje anden linje',exact:true}).click()
 await expect(log(page).locator('.message')).toHaveCount(4)
 await livePage(page,'Alfred')
})

test('a thinking indicator shows, then the answer appears as it arrives',async({page})=>{
 await input(page).fill('vent lidt')
 await input(page).press('Enter')
 await expect(thinking(page)).toBeVisible()
 await expect(questions(page)).toHaveText('vent lidt')
 await input(page).fill('Et til')
 await expect(send(page)).toBeDisabled()
 await input(page).press('Enter')
 await expect(input(page)).toHaveValue('Et til')
 await post(page,'/test/release')
 await expect(answers(page)).toHaveText('Første del')
 await expect(thinking(page)).toHaveCount(0)
 await expect(log(page)).toHaveAttribute('data-busy','true')
 await post(page,'/test/release')
 await expect(answers(page)).toHaveText('Første del og resten.')
 await expect(send(page)).toBeEnabled()
})

test('an answer finishes although the page was left meanwhile',async({page})=>{
 await input(page).fill('vent og gå')
 await input(page).press('Enter')
 await expect(page.locator('#chat-list .open-chat').first()).toHaveText('vent og gå')
 await open(page)
 await openList(page)
 await list(page).getByRole('button',{name:'vent og gå',exact:true}).click()
 await expect(thinking(page)).toBeVisible()
 await post(page,'/test/release')
 await post(page,'/test/release')
 await expect(answers(page)).toHaveText('Første del og resten.')
 await expect(log(page)).toHaveAttribute('data-busy','false')
})

test('markup in a question or an answer is shown as text',async({page})=>{
 await ask(page,'markup <img src=x onerror=alert(1)>')
 await expect(questions(page)).toHaveText('markup <img src=x onerror=alert(1)>')
 await expect(answers(page)).toHaveText('<img src=x onerror=alert(1)> **fed**')
 await expect(log(page).locator('img[src=x],b,strong')).toHaveCount(0)
})

test('earlier chats are listed by date, and Ny chat starts over',async({page})=>{
 await openList(page)
 const headings=()=>list(page).getByRole('heading',{level:3}).allTextContents()
 expect(await headings()).toEqual(['I går','November'])
 expect(await titles(page)).toEqual(seeded)
 await list(page).getByRole('button',{name:seeded[1],exact:true}).click()
 await expect(answers(page)).toHaveText('Et tidligere svar.')
 await openList(page)
 await expect(list(page).locator('[aria-current=true]')).toHaveText(seeded[1])
 // A new message moves its chat to the top, under today.
 await ask(page,'Og i dag?')
 expect(await headings()).toEqual(['I dag','I går'])
 expect(await titles(page)).toEqual([seeded[1],seeded[0]])
 await page.getByRole('button',{name:'Ny chat'}).click()
 await expect(log(page).locator('.message')).toHaveCount(0)
 await expect(input(page)).toBeFocused()
 await ask(page,'En ny en')
 await openList(page)
 expect((await titles(page))[0]).toBe('En ny en')
 await list(page).getByRole('button',{name:seeded[1],exact:true}).click()
 await expect(log(page).locator('.message')).toHaveCount(4)
 await openList(page)
 await expect(page).toHaveScreenshot('alfred-chat.png')
})

test('deleting a chat asks first and shows a spinner while it works',async({page})=>{
 await openList(page)
 await list(page).getByRole('button',{name:seeded[0],exact:true}).click()
 await openList(page)
 const remove=list(page).getByRole('button',{name:'Slet chatten '+seeded[0]})
 const dialog=page.getByRole('dialog',{name:'Vil du slette chatten?'})
 await remove.click()
 await dialog.getByRole('button',{name:'Annuller'}).click()
 await expect(remove).toBeVisible()
 let release
 const held=new Promise(done=>release=done)
 await page.route('**/delete',async route=>{await held;await route.continue()})
 await remove.click()
 await dialog.getByRole('button',{name:'Slet'}).click()
 await expect(dialog.locator('[aria-busy=true]')).toBeVisible()
 release()
 await expect(dialog).toBeHidden()
 await expect(remove).toHaveCount(0)
 await expect(log(page).locator('.message')).toHaveCount(0)
 await open(page)
 expect(await titles(page)).toEqual([seeded[1]])
})

test('the list of chats can be closed, and on a narrow screen it starts closed',async({page},info)=>{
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
  await list(page).getByRole('button',{name:seeded[0],exact:true}).click()
  await expect(list(page)).toBeHidden()
 }else{
  await toggle(page).click()
  await expect(list(page)).toBeHidden()
 }
})

test('a failed answer is said calmly, keeps the question, and the next one works',async({page})=>{
 await post(page,'/test/model/refuse')
 await input(page).fill('Er du der?')
 await input(page).press('Enter')
 await expect(page.getByRole('alert')).toHaveText('Alfred har for travlt lige nu. Prøv igen om lidt.')
 await expect(questions(page)).toHaveText('Er du der?')
 await expect(answers(page)).toHaveCount(0)
 await post(page,'/test/reset')
 await open(page)
 await ask(page,'afbrudt')
 await expect(page.getByRole('alert')).toHaveText('Alfred kunne ikke svare. Prøv igen.')
 await ask(page,'Igen')
 await expect(answers(page).last()).toHaveText('Svar: Igen')
 await expect(page.locator('#chat-note')).toHaveText('')
})

test('a question that never reaches the server is put back in the box',async({page})=>{
 await page.route('**/alfred/send',route=>route.abort())
 await input(page).fill('Forsvinder ikke')
 await input(page).press('Enter')
 await expect(page.getByRole('alert')).toHaveText('Alfred kunne ikke svare. Prøv igen.')
 await expect(input(page)).toHaveValue('Forsvinder ikke')
 await expect(log(page).locator('.message')).toHaveCount(0)
})

test('without a model the page says so, shows earlier chats and cannot send',async({page})=>{
 await post(page,'/test/model/off')
 await open(page)
 await expect(page.locator('#chat-empty')).toHaveText('Alfred er ikke sat op endnu.')
 await input(page).fill('Hej')
 await expect(send(page)).toBeDisabled()
 await input(page).press('Enter')
 await expect(log(page).locator('.message')).toHaveCount(0)
 await openList(page)
 await list(page).getByRole('button',{name:seeded[0],exact:true}).click()
 await expect(answers(page)).toHaveText('Et tidligere svar.')
 await expect(page.getByRole('alert')).toHaveText('Alfred er ikke sat op endnu.')
})
