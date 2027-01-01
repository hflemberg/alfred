const {test,expect}=require('@playwright/test')
const crypto=require('node:crypto')
const {livePage}=require('./live-layout')
// The Aula page in the app, on a real database and a stand-in for Aula. The app's day is Thursday 17 December 2026.
const app='http://127.0.0.1:53281'
let errors

const set=async(page,state)=>expect((await page.request.post(app+'/test/'+state,{headers:{Origin:app}})).ok()).toBe(true)
test.beforeEach(async({page})=>{
 errors=[]
 page.on('pageerror',e=>errors.push(e.message))
 page.on('console',m=>{if(/Content Security Policy/.test(m.text()))errors.push(m.text())})
 await set(page,'reset')
})
test.afterEach(()=>expect(errors).toEqual([]))

const button=(page,name)=>page.getByRole('button',{name,exact:true})
const region=(page,name)=>page.getByRole('region',{name,exact:true})
const week=page=>region(page,'Ugen')
const day=(page,name)=>week(page).getByRole('group',{name,exact:true})
const status=page=>page.locator('#aula-status')
const open=async(page,state)=>{
 if(state)await set(page,state)
 await page.goto(app+'/aula')
 await expect(page.getByRole('heading',{level:2,name:'Uge 51'})).toBeVisible()
}
const fits=async page=>expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth)).toBeLessThanOrEqual(0)

// What the login tool on the owner's PC does with the address the app sends it to.
function sealFor(location,session){
 const url=new URL(location), publicKey=crypto.createPublicKey({key:Buffer.from(url.searchParams.get('key'),'base64url'),format:'der',type:'spki'})
 const key=crypto.randomBytes(32), iv=crypto.randomBytes(12), cipher=crypto.createCipheriv('aes-256-gcm',key,iv)
 const data=Buffer.concat([cipher.update(JSON.stringify(session)),cipher.final(),cipher.getAuthTag()])
 return {ticket:url.searchParams.get('ticket'),key:crypto.publicEncrypt({key:publicKey,oaepHash:'sha256'},key).toString('base64url'),
  iv:iv.toString('base64url'),data:data.toString('base64url')}
}

test('before a login the page is empty and says where to connect',async({page})=>{
 await open(page)
 await livePage(page,'Aula')
 await expect(status(page)).toContainText('Aula er ikke tilsluttet.')
 await expect(week(page)).toContainText('Der er ikke hentet noget for denne uge.')
 await expect(region(page,'Opslag')).toContainText('Ingen nye opslag.')
 await expect(region(page,'Beskeder')).toContainText('Ingen beskeder.')
 await expect(page.getByText('Mockup')).toHaveCount(0)
 await fits(page)
 await status(page).getByRole('link',{name:'Tilslut Aula i Indstillinger'}).click()
 await expect(page.locator('#aula-settings')).toContainText('Dobbeltklik på «Tilslut Aula»')
 await expect(button(page,'Afbryd og slet Aula-data')).toHaveCount(0)
})

test('the week, posts and messages are those fetched, as in the mockup',async({page})=>{
 await open(page,'connected')
 await livePage(page,'Aula')
 await expect(status(page)).toHaveText('Hentet fra Aula 17. december kl. 10.00.')
 await expect(week(page)).toContainText('14.–18. december 2026 · denne uge')
 await expect(week(page).getByRole('group')).toHaveCount(5)
 const monday=day(page,'Mandag 14. december')
 await expect(monday.getByRole('list',{name:'Skema'}).getByRole('listitem')).toHaveText([/08:00.*Dansk/,/09:00.*Matematik/,/10:00.*Engelsk/])
 await expect(monday).toContainText('08:00–10:45')
 await expect(monday.getByRole('list',{name:'Ugeplan'})).toContainText('Læs 15 minutter.')
 await expect(day(page,'Fredag 18. december')).toContainText('Engelsk (aflyst)')
 await expect(week(page).locator('[aria-current=date]')).toHaveAccessibleName('Torsdag 17. december')
 await expect(region(page,'Opslag').locator('h3')).toHaveText(['Julehygge fredag','Husk skiftetøj'])
 await expect(region(page,'Opslag').getByRole('listitem').first()).toContainText('Kontaktlæreren · 17. december')
 // Markup from Aula is text, and no message text is shown.
 const message=region(page,'Beskeder').getByRole('listitem')
 await expect(message.locator('h3')).toHaveText('Tur i <b>januar</b>')
 await expect(message).toContainText('16. december')
 await expect(page.getByText('Hemmelig')).toHaveCount(0)
 await expect(message.getByRole('link')).toHaveAttribute('href','https://www.aula.dk/portal/#/beskeder/3001')
 await expect(message.getByRole('link')).toHaveAccessibleName('Åbn i Aula: Tur i <b>januar</b>')
 await fits(page)
 await expect(page).toHaveScreenshot('aula-app.png',{fullPage:true})
})

test('the arrows move a week, closed weeks say so and Denne uge leads back',async({page})=>{
 await open(page,'connected')
 await expect(button(page,'Denne uge')).toBeHidden()
 await button(page,'Næste uge').press('Enter')
 await expect(page.getByRole('heading',{level:2,name:'Uge 52'})).toBeVisible()
 await expect(day(page,'Onsdag 23. december')).toContainText('Lukket')
 await expect(day(page,'Onsdag 23. december')).toContainText('Juleferie')
 await expect(week(page)).toContainText('Der er ingen ugeplan for denne uge.')
 await button(page,'Næste uge').click()
 await expect(week(page)).toContainText('Lukket hele ugen · Juleferie')
 await expect(week(page).getByRole('group')).toHaveCount(0)
 for(let i=0;i<10;i++)await button(page,'Næste uge').click()
 await expect(week(page)).toContainText('Der er ikke hentet noget for denne uge.')
 await button(page,'Denne uge').click()
 await expect(page.getByRole('heading',{level:2,name:'Uge 51'})).toBeVisible()
 await expect(button(page,'Næste uge')).toBeFocused()
})

test('a first fetch, a partial fetch and an expired login are told apart',async({page})=>{
 await open(page,'waiting')
 await expect(status(page)).toContainText('Der hentes for første gang.')
 await set(page,'reset')
 await open(page,'partial')
 await expect(status(page)).toContainText('Noget kunne ikke hentes sidst.')
 await expect(region(page,'Opslag')).toContainText('Ingen nye opslag.')
 await set(page,'reset')
 await open(page,'expired')
 await expect(status(page)).toContainText('Aula-login er udløbet. Oplysningerne er fra 17. december kl. 10.00.')
 await expect(status(page).getByRole('link',{name:'Tilslut Aula i Indstillinger'})).toBeVisible()
 await expect(day(page,'Mandag 14. december')).toContainText('Dansk')
})

test('the tool on the PC hands a login over, and only the owner\'s own page can save it',async({page})=>{
 const start=await page.request.get(app+'/aula/tilslut?port=40123',{maxRedirects:0})
 expect(start.status()).toBe(302)
 const location=start.headers().location
 expect(location).toMatch(/^http:\/\/127\.0\.0\.1:40123\/\?key=[\w-]+&ticket=[\w-]+$/)
 const sealed=sealFor(location,{refresh_token:'refresh-0',access_token:'access-0',expires_at:0,cookies:{}})
 const post=(data,origin=app)=>page.request.post(app+'/aula/tilslut',{headers:{Origin:origin},data})
 expect((await post(sealed,'https://other.invalid')).status()).toBe(403)
 expect((await post({...sealed,data:'AAAA'+sealed.data.slice(4)})).status()).toBe(400)
 expect((await post({...sealed,ticket:sealed.ticket.slice(0,-4)+'AAAA'})).status()).toBe(400)
 for(const port of ['80','70000','x'])expect((await page.request.get(app+'/aula/tilslut?port='+port,{maxRedirects:0})).status(),port).not.toBe(302)

 await page.goto(app+'/aula/tilslut')
 await expect(button(page,'Gem Aula-forbindelsen')).toBeHidden()
 await page.goto(app+'/aula/tilslut#'+new URLSearchParams(sealed))
 await expect(button(page,'Gem Aula-forbindelsen')).toBeVisible()
 await expect(page).toHaveURL(app+'/aula/tilslut')
 await fits(page)
 await button(page,'Gem Aula-forbindelsen').click()
 await expect(page.locator('#aula-connect-result')).toContainText('Aula er tilsluttet.')
 await page.getByRole('link',{name:'Gå til Aula'}).click()
 await expect(status(page)).toContainText('Aula er tilsluttet.')
})

test('disconnecting asks first and removes everything',async({page})=>{
 await set(page,'connected')
 await page.goto(app+'/indstillinger#indstillinger-aula')
 await expect(page.locator('#aula-settings')).toContainText('hentet fra Aula')
 await button(page,'Afbryd og slet Aula-data').click()
 await expect(page).toHaveScreenshot('aula-remove.png')
 await page.getByRole('dialog').getByRole('button',{name:'Annuller'}).click()
 await expect(page.getByRole('dialog')).toHaveCount(0)
 await button(page,'Afbryd og slet Aula-data').click()
 await page.getByRole('dialog').getByRole('button',{name:'Slet',exact:true}).click()
 await expect(page.locator('#aula-settings')).toContainText('Aula er ikke tilsluttet.')
 await page.goto(app+'/aula')
 await expect(region(page,'Opslag')).toContainText('Ingen nye opslag.')
 await expect(week(page)).toContainText('Der er ikke hentet noget for denne uge.')
})
