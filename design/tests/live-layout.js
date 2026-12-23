const {expect}=require('@playwright/test')
// What every live page shares with the design: the navigation rail, one inline style block,
// no script or outside asset, and nothing that has to be scrolled sideways.
exports.livePage=async(page,current)=>{
 const rail=page.getByRole('navigation',{name:'Hovedmenu'})
 await expect(rail).toBeVisible()
 await expect(rail.getByRole('link',{name:current,exact:true})).toHaveAttribute('aria-current','page')
 expect(await page.evaluate(()=>({
  styles:document.querySelectorAll('style').length,
  assets:document.querySelectorAll('script,link,[style]').length,
  wide:document.documentElement.scrollWidth>innerWidth,
  scrolling:[...document.querySelectorAll('.table')].filter(e=>e.scrollWidth>e.clientWidth).length,
  // Only true when the content security policy let the style block apply.
  rail:getComputedStyle(document.body).paddingLeft
 }))).toEqual({styles:1,assets:0,wide:false,scrolling:0,rail:'66px'})
}
