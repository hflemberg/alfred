const base=require('./playwright.config')
module.exports={...base,testMatch:'**/pipeline.live.js',webServer:{command:'dotnet run --project ../../src/Receipt.Tests -- --browser',url:'http://127.0.0.1:53219/live/receipts',timeout:180000}}
