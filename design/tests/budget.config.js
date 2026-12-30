const base=require('./playwright.config')
module.exports={...base,testMatch:'**/budget.live.js',webServer:{command:'dotnet run --project ../../src/Budget.Tests -- --browser',url:'http://127.0.0.1:53261/app.css',timeout:180000}}
