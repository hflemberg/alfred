const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// When each connection under Indstillinger expires and where it is renewed. All data is invented.
const mockup=pathToFileURL(resolve('../index.html')).href
const open=(page,item)=>page.goto(mockup+'#indstillinger-'+item)
const show=async(page,control,value)=>{
 const panel=page.locator('#demo')
 if(!await panel.getAttribute('open').then(found=>found!==null))await panel.locator('summary').click()
 await page.locator('#demo-'+control).selectOption(value)
}
const noSidewaysScroll=async page=>expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth)).toBeLessThanOrEqual(0)
// A calm box when something must be done, plain text otherwise.
const warns=async(box,role)=>{
 if(role){await expect(box).toHaveClass(/notice/);await expect(box).toHaveAttribute('role',role)}
 else await expect(box).not.toHaveClass(/notice/)
}
const states=[
 ['bank','bank','',null,['Udløb: 17-06-2027 14:05','«Forny samtykke»']],
 ['bank','bank','soon','status',['Udløb: 28-12-2026 09:30','udløber snart','«Forny samtykke»']],
 ['bank','bank','expired','alert',['Udløbet 17-12-2026 12:00','«Forny samtykke»']],
 ['google-drev','drive','',null,['Udløb: Ingen udløbsdato','tjenestekonto','intet Google-login']],
 ['google-drev','drive','folder','alert',['Alfred kan ikke åbne mappen','Del mappen','i Google Drev']],
 ['google-kalender','calendar','',null,['Udløb: Ukendt','«Forny Google-forbindelse»']],
 ['google-kalender','calendar','date',null,['Udløb: 26-12-2026 09:12','«Forny Google-forbindelse»']],
 ['google-kalender','calendar','soon','status',['Udløb: 20-12-2026 09:12','udløber snart','«Forny Google-forbindelse»']],
 ['google-kalender','calendar','expired','alert',['Udløbet 17-12-2026 09:12','«Forny Google-forbindelse»']],
 ['aula','aula','',null,['Udløb: Ingen fast dato','«Tilslut Aula» på din pc']],
 ['aula','aula','stale','status',['ikke hentet fra Aula siden 27-10-2026 06:45','to måneder','«Tilslut Aula» på din pc']],
 ['aula','aula','expired','alert',['Udløbet','«Tilslut Aula» på din pc']]
]
for(const [item,control,value,role,texts] of states)test(item+' says when it expires: '+(value||'connected'),async({page})=>{
 await open(page,item)
 if(value)await show(page,control,value)
 const box=page.locator('#'+item+'-expiry')
 await expect(box).toBeVisible()
 for(const text of texts)await expect(box).toContainText(text)
 await warns(box,role)
 await noSidewaysScroll(page)
})

test('renewing where it says clears the warning',async({page})=>{
 await open(page,'bank')
 await show(page,'bank','expired')
 await page.locator('#bank-settings').getByRole('button',{name:'Forny samtykke'}).click()
 await expect(page.locator('#bank-expiry')).toContainText('Udløb: 17-06-2027 14:05')
 await open(page,'google-kalender')
 await show(page,'calendar','expired')
 const calendar=page.locator('#calendar-settings')
 await expect(calendar.getByText('Google Kalender er forbundet.')).toBeHidden()
 await calendar.getByRole('button',{name:'Forny Google-forbindelse'}).click()
 await expect(calendar.getByText('Google Kalender er forbundet.')).toBeVisible()
 await warns(page.locator('#google-kalender-expiry'),null)
})

test('Aula says when it was last renewed, with the time',async({page})=>{
 await open(page,'aula')
 await expect(page.locator('#aula-connection')).toHaveText('Senest hentet fra Aula 19-12-2026 06:45.')
})

test('no connection, no expiry',async({page})=>{
 await open(page,'bank')
 await show(page,'bank','none')
 await expect(page.locator('#bank-expiry')).toHaveCount(0)
 await open(page,'aula')
 await page.getByRole('button',{name:'Afbryd og slet Aula-data'}).click()
 await page.getByRole('dialog',{name:'Afbryd Aula?'}).getByRole('button',{name:'Slet'}).click()
 await expect(page.locator('#aula-settings')).toContainText('Aula er ikke tilsluttet.')
 await expect(page.locator('#aula-expiry')).toBeHidden()
})
