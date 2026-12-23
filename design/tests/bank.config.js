const base=require('./playwright.config')
module.exports={...base,testMatch:'**/bank.live.js',webServer:{command:'dotnet run --project ../../src/Bank.Tests',url:'http://127.0.0.1:53217/konti',timeout:90000}}
