const {defineConfig}=require('@playwright/test')
module.exports=defineConfig({
 testMatch:'**/*.spec.js',workers:1,
 use:{locale:'da-DK',timezoneId:'Europe/Copenhagen',reducedMotion:'reduce'},
 expect:{toHaveScreenshot:{animations:'disabled'}},
 projects:[360,1024].map(width=>({name:String(width),use:{viewport:{width,height:900}}}))
})
