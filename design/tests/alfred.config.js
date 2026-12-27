const base=require('./playwright.config')
module.exports={...base,testMatch:'**/alfred.live.js',webServer:{command:'dotnet run --project ../../src/Alfred.Tests -- --browser',url:'http://127.0.0.1:53277/alfred.css',timeout:180000}}
