const {test,expect}=require('@playwright/test')
const {livePage}=require('./live-layout')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
const host='http://127.0.0.1:53218'
const bank=host+'/konti'
const settings=host+'/indstillinger'
// Every synthetic provider identifier starts with "secret-".
// Replaces the import and consent moments with fixed ones, so screenshots need no masks.
const fixTimes=async page=>{
 expect((await page.request.post(host+'/test/times',{headers:{Origin:host}})).status()).toBe(200)
 await page.reload()
}
const post=async(request,path)=>expect((await request.post(host+path,{headers:{Origin:host}})).status()).toBe(200)
const noIdentifiers=async page=>expect(await page.content()).not.toContain('secret-')
const fits=page=>livePage(page,'Økonomi')
const shot=(page,name)=>expect(page).toHaveScreenshot(name+'.png',{fullPage:true})
const budget=page=>page.getByRole('link',{name:/Budget/})
const posting=(page,text)=>page.locator('#entries .listrow').filter({hasText:text})
// The search box starts closed, as in the design, and stays open while a filter is set.
async function openFilters(page){
 const toggle=page.getByRole('button',{name:'Søg og filtrér'})
 if(await toggle.getAttribute('aria-expanded')==='false') await toggle.click()
}
const notices=page=>page.locator('.notice')

async function approve(page,click){
 await page.route('https://enablebanking.com/**',r=>r.fulfill({body:'mock'}))
 await click()
 await page.waitForURL('https://enablebanking.com/**')
 const state=new URL(page.url()).searchParams.get('state')
 await page.goto(host+'/live/bank/callback?code=demo&state='+state)
 await expect(page).toHaveURL(bank)
}
async function connect(page){
 await page.getByLabel('Bank',{exact:true}).selectOption('Testbank')
 await approve(page,()=>page.getByRole('button',{name:'Forbind via Enable Banking'}).click())
}
// Connecting and renewing are only in the settings; elsewhere a link leads there.
async function renew(page){
 await page.goto(settings+'#indstillinger-bank')
 await approve(page,()=>page.getByRole('button',{name:'Forny samtykke'}).click())
}
const renewLink=page=>page.getByRole('link',{name:'Forny samtykke i Indstillinger'})
// The previous viewport may have left a connection behind.
async function connected(page){
 await page.goto(bank)
 if(await budget(page).count()) return
 await page.goto(settings+'#indstillinger-bank')
 await connect(page)
}

test('persistent consent, daily replay and filtered bookings',async({page})=>{
 // The settings always offer the connection.
 await page.goto(settings+'#indstillinger-bank')
 await connect(page)
 await expect(budget(page)).toContainText('1.000,20 kr.')
 await fixTimes(page)
 await fits(page)
 // Only what the owner has to act on is shown beside the list.
 await expect(page.getByRole('button',{name:'Forbind via Enable Banking'})).toHaveCount(0)
 await shot(page,'saved-accounts')
 await noIdentifiers(page)
 await page.context().clearCookies()
 await page.goto(bank)
 await budget(page).click()
 await expect(page.getByRole('heading',{level:1,name:'Konti'})).toBeVisible()
 await expect(page.locator('#total')).toContainText('kr. 1.000,20')
 await expect(posting(page,'Testbutik')).toHaveCount(1)
 await expect(posting(page,'Side to')).toHaveCount(1)
 await expect(posting(page,'Testbutik')).toContainText('−12,34')
 await fits(page)
 await shot(page,'saved-postings')
 await noIdentifiers(page)
 await openFilters(page)
 // The list follows the fields while they are typed.
 await page.getByLabel('Fra og med').fill('03-01-2026')
 await expect(posting(page,'Testbutik')).toHaveCount(0)
 await expect(posting(page,'Side to')).toHaveCount(1)
 await expect(page).toHaveURL(/from=03-01-2026/)
 await page.getByLabel('Fra og med').fill('32-01-2026')
 await expect(page.locator('#errors')).toContainText('gyldig dato')
 await expect(page.locator('#entries .listrow')).toHaveCount(0)
 await page.getByRole('link',{name:'Nulstil filtre'}).click()
 await expect(posting(page,'Testbutik')).toHaveCount(1)
 await page.getByLabel('Maks. beløb (kr.)').fill('12,34')
 await expect(posting(page,'Side to')).toHaveCount(0)
 await expect(posting(page,'Testbutik')).toHaveCount(1)
 await page.getByLabel('Maks. beløb (kr.)').fill('')
 await page.getByLabel('Betalingsretning').selectOption('Indbetalinger')
 await expect(page.getByText('Ingen matchende posteringer')).toBeVisible()
 await page.getByLabel('Søg i posteringer').press('Enter')
 await fits(page)
 await page.getByRole('link',{name:'← Alle konti'}).click()
 await expect(budget(page)).toBeVisible()
})

const button=(page,name)=>page.getByRole('button',{name,exact:true})
const notice=page=>page.locator('#notice')
const rows=page=>page.locator('#accounts .account-group a')
const headings=page=>page.locator('#accounts h2')
const groupNames=page=>page.getByLabel('Gruppenavn')
const editedOrder=page=>groupNames(page).evaluateAll(all=>all.map(input=>input.value))
const group=page=>button(page,'Gruppér').click()
async function save(page){
 await button(page,'Gem').click()
 // The save is only read aloud; nothing is written on the page.
 await expect(button(page,'Gruppér')).toBeFocused()
 await expect(notice(page)).toHaveText('')
}
// Two accounts without own names, in the default group, Budget first or second as the other viewport left them.
async function plain(page,request){
 await connected(page)
 await post(request,'/test/second')
 await post(request,'/test/plain')
 await page.goto(bank)
}

test('the owner changes the account order and the server keeps it',async({page,request})=>{
 await plain(page,request)
 await group(page)
 if((await page.locator('.edit-row input').first().inputValue()).startsWith('Opsparing'))
  await button(page,'Flyt Opsparing (ferie) med pil op eller ned').press('ArrowDown')
 await save(page)
 await expect(rows(page).first()).toContainText('Budget <Test>')
 const writes=[]
 page.on('request',r=>{ if(r.method()==='POST') writes.push(r.url()) })
 await group(page)
 const handle=button(page,'Flyt Budget <Test> med pil op eller ned')
 await handle.press('ArrowDown')
 await expect(notice(page)).toHaveText('Budget <Test> er nu nr. 2 af 2 i Konti.')
 await expect(handle).toBeFocused()
 await button(page,'Annuller').click()
 await expect(rows(page).first()).toContainText('Budget <Test>')
 expect(writes).toEqual([])
 await group(page)
 await handle.press('ArrowDown')
 await save(page)
 await expect(rows(page).first()).toContainText('Opsparing (ferie)')
 await page.reload()
 await expect(rows(page).first()).toContainText('Opsparing (ferie)')
 // Drag it back.
 await group(page)
 await button(page,'Flyt Budget <Test> med pil op eller ned').dragTo(page.locator('.edit-row').first())
 await save(page)
 await page.reload()
 await expect(rows(page).first()).toContainText('Budget <Test>')
})

test('expired consent asks for renewal and keeps saved postings',async({page,request})=>{
 await connected(page)
 await post(request,'/test/expire')
 await page.goto(bank)
 await expect(notices(page)).toContainText('Samtykket er udløbet')
 await expect(page.getByRole('button',{name:'Forny samtykke'})).toHaveCount(0)
 await fixTimes(page)
 await fits(page)
 await shot(page,'saved-renewal')
 await noIdentifiers(page)
 await page.goto(host)
 await livePage(page,'I dag')
 await renewLink(page).click()
 await expect(page).toHaveURL(settings+'#bank-settings')
 await expect(page.locator('#bank-settings')).toContainText('Samtykket er udløbet')
 await livePage(page,'Indstillinger')
 await page.evaluate(()=>scrollTo(0,0))
 await shot(page,'settings-renewal')
 await page.goto(bank)
 await budget(page).click()
 await expect(renewLink(page)).toBeVisible()
 await expect(posting(page,'Testbutik')).toHaveCount(1)
 await openFilters(page)
 await page.getByLabel('Søg i posteringer').fill('findes ikke')
 await expect(page.getByText('Ingen matchende posteringer')).toBeVisible()
 await page.goto(bank)
 await renew(page)
 await expect(notices(page)).toHaveCount(0)
 await page.goto(host)
 await expect(notices(page)).toHaveCount(0)
 await page.goto(bank)
 await expect(budget(page)).toHaveCount(1)
 await budget(page).click()
 await expect(posting(page,'Testbutik')).toHaveCount(1)
})

test('incomplete import is shown and a new consent completes it',async({page,request})=>{
 await connected(page)
 await post(request,'/test/partial/true')
 await page.goto(bank)
 await budget(page).click()
 await expect(notices(page)).toContainText('Historikken kan være ufuldstændig')
 await expect(notices(page)).toContainText('Mindst 1 postering kunne ikke læses')
 await expect(renewLink(page)).toBeVisible()
 await expect(page.getByRole('button',{name:'Forny samtykke'})).toHaveCount(0)
 await expect(posting(page,'Testbutik')).toHaveCount(1)
 await expect(page.getByText('Udenlandsk')).toHaveCount(0)
 await fits(page)
 await shot(page,'saved-incomplete')
 await noIdentifiers(page)
 await post(request,'/test/partial/false')
 await renewLink(page).click()
 await expect(page).toHaveURL(settings+'#bank-settings')
 await renew(page)
 await budget(page).click()
 await expect(posting(page,'Side to')).toHaveCount(1)
 await expect(notices(page)).toHaveCount(0)
})

const update=page=>page.getByRole('button',{name:'Opdater konti fra banken'})
test('Opdater fetches from the bank now, without doubles or lost comments, and says what happened',async({page,request})=>{
 await plain(page,request)
 const answer=page.locator('.notice')
 const press=async mode=>{
  await post(request,'/test/bank/'+mode)
  await page.goto(bank)
  await update(page).click()
  // The answer is said once: the address is clean again.
  await expect(page).toHaveURL(bank)
  await expect(update(page)).not.toHaveAttribute('aria-busy','true')
 }
 await budget(page).click()
 await page.getByRole('button',{name:/^(Tilføj kommentar|Kommentar) til Testbutik/}).click()
 await page.getByRole('textbox',{name:/Kommentar/}).fill('Bliver stående')
 await page.getByRole('textbox',{name:/Kommentar/}).press('Enter')
 await expect(page.getByRole('button',{name:/^Kommentar til Testbutik/})).toBeVisible()

 // The browser's own headers tell the bank that the owner is there.
 await page.setExtraHTTPHeaders({'X-Forwarded-For':'203.0.113.7:50123'})
 await press('newer')
 await expect(answer).toContainText('Testbank: Opdateret med de nyeste data fra banken.')
 const present=await (await request.get(host+'/test/present')).json()
 expect(present['Psu-Ip-Address']).toBe('203.0.113.7')
 expect(present['Psu-User-Agent']).toContain('Mozilla')
 await page.setExtraHTTPHeaders({})
 await budget(page).click()
 await expect(posting(page,'Ny butik')).toHaveCount(1)
 await expect(posting(page,'Testbutik')).toHaveCount(1)
 await expect(posting(page,'Side to')).toHaveCount(1)
 await expect(page.getByRole('button',{name:/^Kommentar til Testbutik/})).toBeVisible()

 // Without a public address nothing is sent about the browser.
 await press('plain')
 expect(await (await request.get(host+'/test/present')).json()).toEqual({})
 await press('recent')
 await expect(answer).toContainText('under et minut siden')
 await press('running')
 await expect(answer).toContainText('hentes stadig')
 await press('limit')
 await expect(answer).toContainText('tillader ikke flere opdateringer')
 await press('refuse')
 await expect(answer).toContainText('afviste opdateringen')
 await expect(rows(page)).toHaveCount(2)
 // The button still works after a refusal.
 await press('plain')
 await expect(answer).toContainText('Opdateret med de nyeste data')
 await press('expired')
 await expect(answer).toContainText('Samtykket er udløbet')
 await fits(page)
 await approve(page,()=>page.getByRole('button',{name:'Forny samtykke'}).click())
 await expect(answer).toHaveCount(0)
 expect((await request.post(host+'/konti/opdater',{headers:{Origin:'https://other.invalid'}})).status()).toBe(403)
 await post(request,'/test/bank/clean')
})

const raw=page=>page.getByRole('button',{name:'Hent råt svar fra banken'})
test('the raw answer of the bank is downloaded as one file, and nothing is imported',async({page,request})=>{
 await plain(page,request)
 await post(request,'/test/bank/plain')
 const download=async()=>{
  await page.goto(settings+'#indstillinger-bank')
  const [file,response]=await Promise.all([page.waitForEvent('download'),page.waitForResponse(host+'/konti/raa'),raw(page).click()])
  expect(response.headers()['cache-control']).toContain('no-store')
  expect(file.suggestedFilename()).toMatch(/^bank-raasvar-\d{4}-\d{2}-\d{2}-\d{4}\.json$/)
  await expect(raw(page)).not.toHaveAttribute('aria-busy','true')
  return require('node:fs').readFileSync(await file.path(),'utf8')
 }
 await page.setExtraHTTPHeaders({'X-Forwarded-For':'203.0.113.7:50123'})
 const text=await download()
 expect((await (await request.get(host+'/test/present')).json())['Psu-Ip-Address']).toBe('203.0.113.7')
 await page.setExtraHTTPHeaders({})
 // The bank's own text, spacing and escapes included.
 expect(text).toContain('"status":"PDNG", "transaction_amount"')
 expect(text).toContain('Reserveret k\\u00f8b')
 const answers=JSON.parse(text).accounts[0].responses
 expect(answers.map(a=>[a.request.replace(/\d{4}-\d{2}-\d{2}/,'<date>'),a.page,a.status])).toEqual([
  ['balances',1,200],
  ['transactions?date_from=<date>',1,200],
  ['transactions?date_from=<date>',2,200],
  ['transactions?date_from=<date>&transaction_status=PDNG',1,200],
  ['transactions?date_from=<date>&transaction_status=HOLD',1,422]])
 expect(answers[4].body).toEqual({error:'WRONG_REQUEST_PARAMETERS'})
 // Nothing from the fetch is kept: the reserved purchase is not among the postings.
 await page.goto(bank)
 await budget(page).click()
 await expect(page.locator('#entries')).not.toContainText('42,50')

 await page.goto(settings+'#indstillinger-bank')
 const refused=async(mode,words)=>{
  await post(request,'/test/bank/'+mode)
  await raw(page).click()
  await expect(page.locator('#bank-raw [role=alert]')).toHaveText(words)
  await expect(raw(page)).not.toHaveAttribute('aria-busy','true')
 }
 await refused('limit','Banken tillader ikke flere forespørgsler lige nu. Prøv igen senere.')
 await refused('refuse','Banken kunne ikke give et svar. Prøv igen senere.')
 await refused('expired','Samtykket hos banken er udløbet. Vælg Forny samtykke, og prøv igen.')
 await livePage(page,'Indstillinger')
 expect((await request.post(host+'/konti/raa',{headers:{Origin:'https://other.invalid'}})).status()).toBe(403)
 await post(request,'/test/bank/clean')
 await approve(page,()=>page.getByRole('button',{name:'Forny samtykke'}).click())
})

const organise=bank+'/grupper'
const mockup=pathToFileURL(resolve('../index.html')).href
async function newGroup(page,name){
 await button(page,'+ Tilføj gruppe').click()
 await expect(groupNames(page).last()).toBeFocused()
 await groupNames(page).last().fill(name)
}
const named=(page,account)=>page.getByLabel('Navn på '+account,{exact:true})
const chosen=(page,account)=>page.getByLabel('Gruppe for '+account,{exact:true})

test('the owner groups and renames accounts in place',async({page,request})=>{
 await plain(page,request)
 await expect(headings(page)).toHaveText(['Konti'])
 await group(page)
 await expect(groupNames(page).first()).toBeFocused()
 await expect(groupNames(page).first()).toHaveValue('Konti')
 await expect(page.locator('#accounts')).toBeHidden()
 await newGroup(page,'Hverdagsforbrug')
 await newGroup(page,'Opsparing')
 await expect(page.getByText('Ingen konti i gruppen.')).toHaveCount(2)
 await named(page,'Budget <Test>').fill('Budget')
 await chosen(page,'Budget <Test>').selectOption('Hverdagsforbrug')
 await named(page,'Opsparing (ferie)').fill('Ferie')
 await chosen(page,'Opsparing (ferie)').selectOption('Opsparing')
 await expect(page.getByText('Bankens navn: Budget <Test>')).toBeVisible()
 await fits(page)
 await noIdentifiers(page)
 await page.mouse.move(page.viewportSize().width-1,0)
 await shot(page,'saved-organise')
 // Enter in a field saves, from the keyboard alone.
 await named(page,'Opsparing (ferie)').press('Enter')
 await expect(headings(page)).toHaveText(['Hverdagsforbrug','Opsparing'])
 await expect(rows(page)).toHaveText([/^Budget\s*0000 0000000001\s*1\.000,20 kr\.$/,/^Ferie\s*0000 0000000002\s*2\.500,00 kr\.$/])
 await fixTimes(page)
 await expect(headings(page)).toHaveText(['Hverdagsforbrug','Opsparing'])
 await fits(page)
 await shot(page,'saved-groups')
 // The own name follows the account.
 await budget(page).click()
 await expect(page.locator('#total')).toContainText('Budget')
 await expect(page.locator('#total')).not.toContainText('<Test>')

 // Groups move by button, arrow keys and dragging, the empty default group too.
 await page.goto(bank)
 await group(page)
 expect(await editedOrder(page)).toEqual(['Konti','Hverdagsforbrug','Opsparing'])
 await expect(button(page,'Flyt gruppen Konti op')).toBeDisabled()
 await button(page,'Flyt gruppen Konti ned').click()
 await expect(button(page,'Flyt gruppen Konti ned')).toBeFocused()
 await button(page,'Flyt gruppen Opsparing med pil op eller ned').press('ArrowUp')
 await expect(notice(page)).toHaveText('Gruppen Opsparing er nu nr. 2 af 3.')
 await button(page,'Flyt gruppen Opsparing med pil op eller ned').dragTo(page.locator('.group-head').first())
 expect(await editedOrder(page)).toEqual(['Opsparing','Hverdagsforbrug','Konti'])
 await groupNames(page).last().fill('Øvrige')
 await save(page)
 await page.reload()
 await group(page)
 expect(await editedOrder(page)).toEqual(['Opsparing','Hverdagsforbrug','Øvrige'])

 // A refused or failed save keeps what was typed.
 await newGroup(page,'opsparing')
 await button(page,'Gem').click()
 await expect(notice(page)).toHaveText('To grupper kan ikke begge hedde opsparing.')
 await expect(groupNames(page).last()).toBeFocused()
 await groupNames(page).last().fill('')
 await button(page,'Gem').click()
 await expect(notice(page)).toHaveText('Giv gruppen et navn, eller slet den.')
 await groupNames(page).last().fill('Ny')
 await page.route(organise,route=>route.abort())
 await button(page,'Gem').click()
 await expect(notice(page)).toHaveText('Ændringerne kunne ikke gemmes. Prøv igen.')
 await expect(groupNames(page).last()).toHaveValue('Ny')
 await page.unroute(organise)
 // Deleting a group keeps its account, and an emptied name is the bank's again.
 await button(page,'Slet gruppen Opsparing').click()
 await expect(notice(page)).toHaveText('Opsparing er slettet. Kontiene er flyttet til Øvrige.')
 await named(page,'Budget <Test>').fill('')
 await save(page)
 await page.reload()
 await expect(headings(page)).toHaveText(['Hverdagsforbrug','Øvrige'])
 await expect(rows(page)).toHaveCount(2)
 await expect(budget(page)).toContainText('Budget <Test>')

 for(const origin of ['https://other.invalid','null'])
  expect((await request.post(organise,{headers:{Origin:origin},form:{group:'1'}})).status()).toBe(403)
 for(const form of [{group:'1','group-1-name':'Konti'},{group:'999999'},{deleted:'1'}]){
  const refused=await request.post(organise,{headers:{Origin:host},form})
  expect(refused.status()).toBe(400)
  expect(await refused.text()).not.toBe('')
 }
 await page.reload()
 await expect(headings(page)).toHaveText(['Hverdagsforbrug','Øvrige'])
 await post(request,'/test/plain')
})

test('the editor has the looks of the design',async({page,request})=>{
 await plain(page,request)
 const parts=['.group-head label','#group-editor .group-name','.group-controls button:not(:disabled)','.edit-row input',
  '.edit-row select','.edit-row output','.edit-row small','#group-editor button.handle','#group-editor .account-group',
  '#add-group','#cancel-groups','#save-groups']
 const looks=async()=>{
  await page.mouse.move(page.viewportSize().width-1,0)
  const seen={}
  for(const part of parts) seen[part]=await page.locator(part).first().evaluate(element=>{
   const s=getComputedStyle(element)
   return [s.fontSize,s.fontWeight,s.color,s.backgroundColor,s.borderRadius,s.padding,s.minHeight]
  })
  return seen
 }
 await group(page)
 // Two groups, so the arrows and the group handles are there.
 await newGroup(page,'Ny')
 const app=await looks()
 await fits(page)
 await page.goto(mockup)
 await button(page,'Økonomi').click()
 await group(page)
 expect(app).toEqual(await looks())
})

test('nothing can be typed while the groups are saved',async({page,request})=>{
 await plain(page,request)
 await group(page)
 let release
 const gate=new Promise(done=>release=done)
 await page.route('**/konti/grupper',async route=>{ await gate; await route.continue() })
 await button(page,'Gem').click()
 await expect(page.locator('#group-editor')).toHaveAttribute('inert','')
 release()
 await expect(button(page,'Gruppér')).toBeFocused()
})

test('the answer from the bank needs the browser that started the consent and works once',async({page,request})=>{
 await page.goto(settings+'#indstillinger-bank')
 await page.getByLabel('Bank',{exact:true}).selectOption('Testbank')
 await page.route('https://enablebanking.com/**',r=>r.fulfill({body:'mock'}))
 await page.getByRole('button',{name:'Forbind via Enable Banking'}).click()
 await page.waitForURL('https://enablebanking.com/**')
 const callback=host+'/live/bank/callback?code=demo&state='+new URL(page.url()).searchParams.get('state')
 expect((await request.get(callback)).status()).toBe(400)
 await page.goto(callback)
 await expect(page).toHaveURL(bank)
 await noIdentifiers(page)
 const replay=await page.goto(callback)
 expect(replay.status()).toBe(400)
 await expect(page.getByRole('alert')).toContainText('udløbet eller annulleret')
 await expect(page.getByRole('link',{name:'Tilslut din bank i Indstillinger'})).toBeVisible()
 await page.getByRole('link',{name:'Prøv igen'}).click()
 await expect(page).toHaveURL(bank)
})
