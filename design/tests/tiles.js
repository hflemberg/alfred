// Map tiles are answered locally: automated runs must not load the OpenStreetMap tile servers.
const tile=Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mN8/+v7fwAJaAPbhXg9nQAAAABJRU5ErkJggg==','base64')
exports.tiles=(page,seen)=>page.route('https://tile.openstreetmap.org/**',async route=>{
 seen?.push({url:route.request().url(),referer:(await route.request().allHeaders()).referer})
 await route.fulfill({contentType:'image/png',body:tile})
})
// The pictures of the view are in place and nothing is still moving.
exports.mapReady=page=>page.waitForFunction(()=>{
 const all=[...document.querySelectorAll('.leaflet-tile')]
 return all.length>0&&all.every(t=>t.classList.contains('leaflet-tile-loaded')&&getComputedStyle(t).opacity==='1')
})
