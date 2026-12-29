const {test,expect}=require('@playwright/test')
const {pathToFileURL}=require('node:url')
const {resolve}=require('node:path')
// The account page: each with/without pair of filters is shown as one group.
const mockup=pathToFileURL(resolve('../index.html')).href
const topics=[['Kvittering','kvittering'],['Kategori','kategori'],['Link','link'],['Kommentar','kommentar']]

test.beforeEach(async({page})=>{
 await page.goto(mockup+'#konto')
 await page.locator('#filter-toggle').click()
})

test('each with and without pair is one named group, set apart from the others',async({page})=>{
 const groups=page.locator('#filter-box').getByRole('group')
 await expect(groups).toHaveCount(4)
 const frames=[]
 for(const [name,topic] of topics){
  const group=page.locator('#filter-box').getByRole('group',{name,exact:true})
  await expect(group.getByRole('checkbox')).toHaveCount(2)
  await expect(group.getByLabel('Kun uden '+topic)).toBeVisible()
  await expect(group.getByLabel('Kun med '+topic)).toBeVisible()
  // A soft box, without a border or a visible title.
  await expect(group).toHaveCSS('background-color','rgb(241, 245, 252)')
  await expect(group).toHaveCSS('border-top-style','none')
  await expect(group.getByText(name,{exact:true})).toHaveCount(0)
  frames.push(await group.boundingBox())
 }
 for(const [i,a] of frames.entries())for(const b of frames.slice(i+1))
  expect(a.x+a.width<=b.x||b.x+b.width<=a.x||a.y+a.height<=b.y||b.y+b.height<=a.y).toBe(true)
 expect(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth)).toBeLessThanOrEqual(0)
})

test('a pair excludes itself, pairs combine, and the reset clears them',async({page})=>{
 const tick=name=>page.getByLabel(name)
 await tick('Kun uden kvittering').check()
 await tick('Kun med kvittering').check()
 await expect(tick('Kun uden kvittering')).not.toBeChecked()
 await tick('Kun med kategori').check()
 await expect(tick('Kun med kvittering')).toBeChecked()
 await expect(page.locator('#filter-summary')).toContainText('Kun med kvittering · Kun med kategori')
 await page.getByRole('button',{name:'Nulstil filtre'}).click()
 await expect(page.locator('#filter-box .ticks input:checked')).toHaveCount(0)
})
