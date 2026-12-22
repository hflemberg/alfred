const base=require('./playwright.config')
module.exports={...base,testMatch:'**/import.live.js',webServer:{command:'dotnet run --project ../../src/Bank.Tests -- --saved',url:'http://127.0.0.1:53218/live/bank',timeout:180000}}
