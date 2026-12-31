const base=require('./playwright.config')
module.exports={...base,testMatch:'**/aula.live.js',webServer:{command:'dotnet run --project ../../src/Aula.Tests -- --browser',url:'http://127.0.0.1:53281/app.css',timeout:180000}}
