const base = require('./playwright.config')
module.exports = {
 ...base,
 testMatch: '**/calendar.live.js',
 webServer: {
  command: 'dotnet run --project ../../src/Calendar.Tests -- --browser',
  url: 'http://127.0.0.1:53264/kalender',
  timeout: 180000
 }
}
