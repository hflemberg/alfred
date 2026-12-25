const base=require('./playwright.config')
module.exports={...base,testMatch:'**/analyse.live.js',webServer:{command:'dotnet run --project ../../src/Analysis.Tests -- --browser',url:'http://127.0.0.1:53241/app.css',timeout:180000}}
