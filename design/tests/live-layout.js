const {expect}=require('@playwright/test')
const {readFileSync}=require('node:fs')
const web='../../src/Alfred.Draft/Web/'
// For pages rendered by a test example, which have no server to fetch the style sheet and script from.
exports.assets=async page=>{
 await page.route('**/app.css',route=>route.fulfill({contentType:'text/css',body:readFileSync(web+'mockup.css','utf8')+readFileSync(web+'app.css','utf8')}))
 await page.route('**/app.js',route=>route.fulfill({contentType:'text/javascript',body:readFileSync(web+'app.js','utf8')}))
}
// What every page shares with the design: the menu, only the app's own style sheet and script,
// and no sideways scroll of the page itself.
// Leaflet positions its map with style properties set by script, which the policy allows. Markup with them is not.
exports.livePage=async(page,current)=>{
 const rail=page.getByRole('navigation',{name:'Hovedmenu'})
 await expect(rail).toBeVisible()
 await expect(rail.getByRole('link')).toHaveCount(8)
 await expect(rail.getByRole('link',{name:current,exact:true})).toHaveAttribute('aria-current','page')
 expect(await page.evaluate(()=>({
  inline:document.querySelectorAll('style,script:not([src]),[style]:not([style=""],#car-map,#car-map *,#analysis *,#chat-input,.bud-grid th,.bud-grid td)').length,
  wide:document.documentElement.scrollWidth>innerWidth,
  // Only true when the style sheet was allowed to apply.
  rail:getComputedStyle(document.body).paddingLeft
 }))).toEqual({inline:0,wide:false,rail:'66px'})
}
