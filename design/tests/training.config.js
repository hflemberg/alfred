const base=require('./playwright.config')
module.exports={...base,testMatch:'**/training.live.js',webServer:{command:'dotnet run --project ../../src/Training.Tests -- --browser',url:'http://127.0.0.1:53252/training.css',timeout:180000}}
