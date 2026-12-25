const base=require('./playwright.config')
module.exports={...base,testMatch:'**/car.live.js',webServer:{command:'dotnet run --project ../../src/Car.Tests -- --browser',url:'http://127.0.0.1:53231/car.css',timeout:180000}}
