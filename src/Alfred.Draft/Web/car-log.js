// The Kørebog and Kendte steder tabs, as in design/index.html. The app stores, looks up and matches; this shows it.
(() => {
const find = id => document.getElementById(id);
const part = (tag, className, text) => Object.assign(document.createElement(tag), { className, textContent: text });
const post = (address, body, signal) => fetch(address, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body), signal });
async function get(address) {
  const response = await fetch(address);
  if (!response.ok) throw new Error();
  return response.json();
}

// The log.
const form = find('trip-form'), dialog = find('trip-dialog'), sure = find('trip-delete'), body = document.querySelector('#log-trips tbody');
const from = find('log-from'), to = find('log-to'), add = find('log-new'), summary = find('log-summary');
// Times are Danish clock times, as the app sends them. Today is the app's date too.
let trips = [], today;
const picture = find('log-picture');
// Without the picture its text stands in its place.
const textOnly = () => picture.removeAttribute('width');
picture.onerror = textOnly;
if (picture.complete && !picture.naturalWidth) textOnly();

const at = value => new Date(value + 'Z');
const day = value => at(value).toLocaleDateString('da-DK', { day: 'numeric', month: 'short', timeZone: 'UTC' })
  + (value.startsWith(today.slice(0, 4)) ? '' : ' ' + value.slice(0, 4));
const when = value => day(value) + ' ' + value.slice(11);
const duration = minutes => String(Math.floor(minutes / 60)).padStart(2, '0') + ':' + String(minutes % 60).padStart(2, '0');
const km = value => value.toLocaleString('da-DK', { minimumFractionDigits: 1, maximumFractionDigits: 1 });
const recorded = (trip, end) => trip[end].known?.name || trip[end].address || 'Afventer adresse';
const latest = () => [...trips].sort((a, b) => b.end.localeCompare(a.end))[0];

// The last month up to today.
function standard() {
  const [year, month, date] = today.split('-').map(Number);
  const before = new Date(Date.UTC(year, month - 2, Math.min(date, new Date(Date.UTC(year, month - 1, 0)).getUTCDate())));
  from.value = before.toISOString().slice(0, 10); to.value = today;
}
function status() {
  // Where the car is, is where the latest trip ended.
  const last = latest();
  find('log-position').textContent = last ? recorded(last, 'to') : 'Ukendt';
  find('log-updated').textContent = last ? (last.to.known ? 'Faktisk: ' + (last.to.address || 'Afventer adresse') + ' · ' : '') + 'Ved ankomst ' + when(last.end) : '';
  // The car is where it actually stands, also inside a known place.
  window.carPosition = last ? { address: last.to.address, point: last.to.lat === null ? null : [last.to.lat, last.to.lng], notFound: last.to.notFound, when: when(last.end) } : null;
  dispatchEvent(new Event('carposition'));
}
function list() {
  const wrong = from.value && to.value && from.value > to.value;
  const shown = wrong ? [] : trips.filter(t => (!from.value || t.start.slice(0, 10) >= from.value) && (!to.value || t.start.slice(0, 10) <= to.value));
  body.replaceChildren();
  shown.forEach((t, i) => {
    const row = body.insertRow();
    row.className = i % 2 ? 'listrow band' : 'listrow';
    const cell = (className, text) => { const td = row.insertCell(); td.className = className; td.textContent = text || ''; return td; };
    const place = (end, open) => {
      const text = recorded(t, end), td = cell(t[end].known || t[end].address ? 'place' : 'place pending', '');
      if (!open) { td.textContent = text; return; }
      const link = part('button', 'link', text);
      link.type = 'button';
      link.setAttribute('aria-label', 'Detaljer for turen ' + when(t.start) + ': ' + text);
      td.append(link);
    };
    place('from', true); cell('time', when(t.start));
    place('to'); cell('time', when(t.end));
    row.onclick = e => { if (!e.target.closest('.del')) show(t); };
    cell('duration', duration(t.minutes));
    cell('number', km(t.km));
    const button = part('button', '', 'Slet');
    button.type = 'button';
    button.setAttribute('aria-label', 'Slet turen ' + when(t.start));
    button.onclick = () => ask(t);
    cell('del').append(button);
  });
  summary.textContent = wrong ? 'Fra-dato skal være før til-dato.'
    : shown.length ? shown.length + (shown.length === 1 ? ' tur' : ' ture') + ' · ' + km(shown.reduce((sum, t) => sum + t.km, 0)) + ' km' : 'Ingen ture i perioden.';
  status();
}
const toggle = find('log-toggle'), active = find('log-active');
function summarise() {
  const parts = [from.value && 'fra ' + day(from.value + 'T00:00'), to.value && 'til ' + day(to.value + 'T00:00')].filter(Boolean);
  active.hidden = !parts.length || toggle.getAttribute('aria-expanded') === 'true';
  active.textContent = parts.length ? 'Filtre aktive: ' + parts.join(' · ') : '';
}
async function loadTrips() {
  try {
    const data = await get('/bil/ture');
    const first = !today;
    today = data.today; trips = data.trips;
    if (first) standard();
    list(); summarise();
  } catch {
    summary.textContent = 'Turene kunne ikke hentes. Genindlæs siden.';
  }
}
toggle.onclick = () => {
  const open = toggle.getAttribute('aria-expanded') !== 'true';
  toggle.setAttribute('aria-expanded', String(open));
  find('log-filter-body').hidden = !open;
  if (today) summarise();
};
from.onchange = to.onchange = from.oninput = to.oninput = () => { if (today) { list(); summarise(); } };
find('log-reset').onclick = () => { if (today) { standard(); list(); summarise(); } };

const coords = end => end.lat === null || end.lat === undefined ? (end.notFound ? 'Adressen blev ikke fundet' : 'Koordinater afventer')
  : end.lat.toFixed(5) + ', ' + end.lng.toFixed(5);
function show(t) {
  find('trip-info-title').textContent = 'Turen ' + when(t.start);
  find('trip-info-body').replaceChildren(...[['from', 'Fra'], ['to', 'Til']].map(([end, name]) => {
    const group = part('div', '', ''), known = t[end].known;
    group.setAttribute('role', 'group'); group.setAttribute('aria-label', name);
    const line = (text, small) => { const p = part('p', '', text); for (const s of small) p.append(part('small', '', s)); return p; };
    group.append(part('h3', '', name),
      known ? line('Registreret: ' + known.name, [known.address, coords(known)]) : line('Registreret: som faktisk', []),
      line('Faktisk: ' + (t[end].address || 'Afventer adresse'), [coords(t[end])]));
    return group;
  }));
  find('trip-info').showModal();
}
find('trip-info-close').onclick = () => find('trip-info').close();

let doomed;
function ask(t) {
  doomed = t;
  sure.showModal(); find('trip-keep').focus();
}
find('trip-keep').onclick = () => sure.close();
find('trip-remove').onclick = e => work(e.currentTarget, async () => {
  let gone = false;
  try { const response = await post('/bil/ture/' + doomed.id + '/slet', {}); gone = response.ok || response.status === 404; } catch {}
  sure.close();
  await loadTrips();
  if (!gone) summary.textContent = 'Turen kunne ikke slettes. Prøv igen.';
  add.focus();
});

const field = name => form.elements[name];
const isTime = value => /^\d{4}-\d\d-\d\dT\d\d:\d\d$/.test(value);
function preview() {
  const start = field('start').value, end = field('end').value;
  find('trip-duration').textContent = isTime(start) && isTime(end) && end > start ? duration(Math.round((at(end) - at(start)) / 60000)) : '—';
  find('trip-error').textContent = '';
}
form.oninput = preview;
add.onclick = () => {
  form.reset(); preview();
  // Starting where the car is.
  field('from').value = latest()?.to.address || '';
  dialog.showModal(); field('from').focus();
};
find('trip-cancel').onclick = () => dialog.close();
form.onsubmit = e => {
  e.preventDefault();
  const value = name => field(name).value.trim();
  const distance = field('km').valueAsNumber;
  const fail = (text, name) => { find('trip-error').textContent = text; if (name) field(name).focus(); };
  if (!value('from')) return fail('Skriv fra sted.', 'from');
  if (!isTime(value('start'))) return fail('Vælg fra tidspunkt.', 'start');
  if (!value('to')) return fail('Skriv til sted.', 'to');
  if (!isTime(value('end'))) return fail('Vælg til tidspunkt.', 'end');
  if (value('end') <= value('start')) return fail('Til tidspunkt skal være efter fra tidspunkt.', 'end');
  if (!(distance > 0 && distance <= 3000)) return fail('Skriv afstanden i km.', 'km');
  work(find('trip-save'), async () => {
    let response;
    try { response = await post('/bil/ture', { from: value('from'), start: value('start'), to: value('to'), end: value('end'), km: distance }); } catch {}
    if (!response?.ok) {
      const answer = await response?.json().catch(() => null);
      return fail(answer?.error || 'Turen kunne ikke gemmes. Prøv igen.');
    }
    dialog.close();
    // A new trip is always shown, so the period is widened to its day.
    const date = value('start').slice(0, 10);
    if (from.value && date < from.value) from.value = date;
    if (to.value && date > to.value) to.value = date;
    await loadTrips();
  });
};

// Known places: a form, or a circle drawn on the map.
const placeForm = find('place-form'), placeDialog = find('place-dialog'), placeSure = find('place-delete'), draft = find('place-draft');
const placeBody = document.querySelector('#place-list tbody'), onmap = find('place-onmap'), gem = find('place-save');
const input = name => placeForm.elements[name], parts = ['street', 'number', 'zip', 'city'];
const address = p => [[p.street, p.number].filter(Boolean).join(' '), [p.zip, p.city].filter(Boolean).join(' ')].filter(Boolean).join(', ');
let places = [], chosen, onMap = false, centre = null, layer, circle, handles = [], shown = false, fitted = false, run = 0, saving, typed = new Set();
const map = () => window.carMap;
const size = () => { const n = input('diameter').valueAsNumber; return Number.isInteger(n) && n >= 10 && n <= 5000 ? n : null; };
const fail = (text, name) => { find('place-error').textContent = text; if (name) input(name).focus(); };
const byName = () => [...places].sort((a, b) => a.name.localeCompare(b.name, 'da'));

function draw() {
  if (!layer) return;
  layer.clearLayers();
  // The labels come in the order of the list.
  for (const p of byName()) if (!(onMap && p.id === chosen?.id)) L.circle([p.lat, p.lng], { radius: p.diameter / 2, interactive: false, weight: 2, color: '#285dc3', fillOpacity: .14 })
    .bindTooltip(part('span', '', p.name), { permanent: true, direction: 'center', className: 'car-site-name' }).addTo(layer);
}
// The circles are on the map only while this tab has it.
function place() {
  layer ??= window.carSiteLayer = L.layerGroup();
  if (!layer.listening) { layer.listening = true; map().on('click', tap); }
  if (!shown) { layer.remove(); return; }
  layer.addTo(map()); draw();
  if (!fitted && places.length) {
    fitted = true;
    map().fitBounds(places.map(p => L.latLng(p.lat, p.lng).toBounds(p.diameter)), { maxZoom: 16, padding: [30, 30], animate: false });
  }
}
function listPlaces() {
  placeBody.replaceChildren();
  byName().forEach((p, i) => {
    const row = placeBody.insertRow();
    row.className = i % 2 ? 'listrow band' : 'listrow';
    const name = Object.assign(document.createElement('button'), { type: 'button', className: 'link', textContent: p.name });
    name.setAttribute('aria-label', 'Vis ' + p.name + ' på kortet');
    row.insertCell().append(name);
    row.insertCell().textContent = address(p) || 'Ingen adresse';
    Object.assign(row.insertCell(), { className: 'number', textContent: p.diameter });
    const actions = row.insertCell(); actions.className = 'actions';
    for (const [text, act, kind] of [['Ret', open, ''], ['Slet', askPlace, 'remove']]) {
      const button = Object.assign(document.createElement('button'), { type: 'button', textContent: text, className: kind, onclick: () => act(p) });
      button.setAttribute('aria-label', text + ' ' + p.name);
      actions.append(button);
    }
    row.onclick = e => { if (!e.target.closest('.actions')) see(p); };
  });
  find('place-empty').hidden = places.length > 0;
  draw();
}
async function loadPlaces() {
  try {
    places = (await get('/bil/steder')).places;
    listPlaces();
    place();
  } catch {
    find('place-applied').textContent = 'Stederne kunne ikke hentes. Genindlæs siden.';
  }
}
function see(p) {
  map().fitBounds(L.latLng(p.lat, p.lng).toBounds(p.diameter * 1.5), { maxZoom: 17, animate: false });
  find('place-map').scrollIntoView({ block: 'nearest' });
}
function fill(p) {
  placeForm.reset(); find('place-error').textContent = '';
  input('diameter').value = p?.diameter ?? 100;
  if (p) { input('label').value = p.name; for (const name of parts) input(name).value = p[name] || ''; }
}
// The one form stands in a dialog, or beneath the map while the circle is drawn.
function open(p) {
  end();
  chosen = p; fill(p);
  find('place-title').textContent = p ? 'Ret sted' : 'Nyt sted';
  placeDialog.append(placeForm);
  onmap.hidden = !p; onmap.textContent = 'Flyt på kortet';
  placeDialog.showModal(); input('label').focus();
}
function askPlace(p) { chosen = p; placeSure.showModal(); find('place-keep').focus(); }
function begin() {
  onMap = true; centre = null;
  typed = new Set(parts.filter(name => input(name).value.trim()));
  find('place-draft-title').textContent = chosen ? 'Flyt ' + chosen.name : 'Nyt sted på kortet';
  find('place-error').textContent = '';
  draft.append(placeForm); draft.hidden = false;
  draw();
}
// A save or lookup that is still under way no longer counts.
function forgetWaiting() {
  run++; saving?.abort(); saving = undefined; gem.removeAttribute('aria-busy');
}
function end() {
  forgetWaiting(); onMap = false; draft.hidden = true;
  circle?.remove(); handles.forEach(h => h.remove()); circle = undefined; handles = [];
  draw();
}
const east = () => L.latLng(centre.lat, centre.lng + (size() ?? 100) / 2 / (111320 * Math.cos(centre.lat * Math.PI / 180)));
function grow() {
  const metres = size();
  if (!circle || metres === null) return;
  circle.setRadius(metres / 2);
  circle.setTooltipContent('Ø ' + metres + ' m');
}
async function lookUp() {
  const turn = ++run;
  let hit;
  try {
    const at = centre.wrap(), response = await post('/bil/adresse', { lat: at.lat, lng: at.lng });
    if (response.status === 200) hit = await response.json();
  } catch {}
  if (turn !== run || !onMap || !hit) return;
  for (const name of parts) if (!typed.has(name)) input(name).value = hit[name] || '';
}
function setCentre(to, ask = true) {
  centre = L.latLng(to);
  if (!circle) {
    circle = L.circle(centre, { radius: 50, interactive: false, weight: 2, color: '#174eae', dashArray: '6 4', fillOpacity: .2 })
      .bindTooltip('', { permanent: true, direction: 'bottom', offset: [0, 16], className: 'car-draft-size' }).addTo(map());
    const handle = (kind, title) => L.marker(centre, { draggable: true, title, alt: title, zIndexOffset: 2000,
      icon: L.divIcon({ className: 'car-handle ' + kind, iconSize: [44, 44] }) }).addTo(map());
    handles = [handle('middle', 'Træk for at flytte'), handle('edge', 'Træk for at ændre størrelsen')];
    handles[0].on('drag', () => { centre = handles[0].getLatLng(); circle.setLatLng(centre); handles[1].setLatLng(east()); }).on('dragend', lookUp);
    handles[1].on('drag', () => {
      input('diameter').value = Math.min(5000, Math.max(10, Math.round(2 * map().distance(centre, handles[1].getLatLng())))); grow();
    }).on('dragend', () => handles[1].setLatLng(east()));
  }
  circle.setLatLng(centre); handles[0].setLatLng(centre); handles[1].setLatLng(east()); grow();
  find('place-error').textContent = '';
  if (ask) lookUp();
}
// A tap or click, never a drag, chooses the middle. From far out it first zooms in, so the choice is exact.
function tap(e) {
  if (!onMap || !shown) return;
  if (map().getZoom() < 15) { map().setView(e.latlng, 17, { animate: false }); window.carSay('Tryk igen der, hvor midten skal være.'); return; }
  window.carSay('');
  setCentre(e.latlng);
}
find('place-new').onclick = () => open();
find('place-draw').onclick = () => { end(); chosen = undefined; fill(); begin(); find('place-map').scrollIntoView({ block: 'start' }); };
onmap.onclick = () => {
  forgetWaiting(); placeDialog.close(); begin();
  find('place-map').scrollIntoView({ block: 'start' });
  if (chosen) { setCentre([chosen.lat, chosen.lng], false); map().setView(centre, 17, { animate: false }); }
};
find('place-cancel').onclick = () => { if (onMap) end(); else placeDialog.close(); };
// The dialog closes both when cancelled and by Escape, and also just before the form moves under the map.
placeDialog.addEventListener('close', () => { if (!onMap) forgetWaiting(); });
find('place-keep').onclick = () => placeSure.close();
placeForm.oninput = e => {
  find('place-error').textContent = '';
  if (parts.includes(e.target.name)) typed.add(e.target.name);
  if (e.target.name === 'diameter' && onMap && centre) { grow(); handles[1].setLatLng(east()); }
};
placeForm.onsubmit = async e => {
  e.preventDefault();
  if (gem.hasAttribute('aria-busy')) return;
  const name = input('label').value.trim(), diameter = size();
  const values = { id: chosen?.id ?? null, name, ...Object.fromEntries(parts.map(key => [key, input(key).value.trim()])), diameter };
  if (!name) return fail('Skriv et vist navn.', 'label');
  if (diameter === null) return fail('Diameteren skal være et helt tal fra 10 til 5000 m.', 'diameter');
  if (onMap) {
    if (!centre) return fail('Tryk på kortet for at vælge midten.');
    const at = centre.wrap();
    Object.assign(values, { lat: at.lat, lng: at.lng });
  } else if (!(chosen && parts.every(key => values[key] === (chosen[key] || ''))) && !parts.every(key => values[key])) {
    return fail('Skriv vej, husnummer, postnummer og by.', parts.find(key => !values[key]));
  }
  const turn = ++run;
  saving = new AbortController();
  gem.setAttribute('aria-busy', 'true');
  let response, answer;
  try { response = await post('/bil/steder', values, saving.signal); answer = await response.json(); } catch {}
  if (turn !== run) return;
  gem.removeAttribute('aria-busy');
  if (!response?.ok) {
    if (response?.status === 422 || response?.status === 503) { onmap.hidden = false; onmap.textContent = 'Placér på kortet'; }
    return fail(answer?.error || 'Stedet kunne ikke gemmes. Prøv igen.');
  }
  if (onMap) end(); else placeDialog.close();
  chosen = undefined;
  await loadPlaces();
};
const asking = find('place-apply-dialog'), applied = find('place-applied');
const count = n => n + (n === 1 ? ' tur' : ' ture');
const apply = async save => {
  const response = await post('/bil/steder/anvend', { apply: save });
  if (!response.ok) throw new Error();
  return (await response.json()).changed;
};
const failedToApply = () => { applied.textContent = 'Stederne kunne ikke anvendes. Prøv igen.'; };
find('place-apply').onclick = e => work(e.currentTarget, async () => {
  end();
  applied.textContent = '';
  try {
    const n = await apply(false);
    // Nothing recorded changes, so there is nothing to ask. Trips that wait still get the places of now.
    if (!n) { await apply(true); applied.textContent = 'Ingen ture ændres.'; return; }
    find('place-apply-text').textContent = count(n) + ' ændres. Vil du anvende de kendte steder?';
    asking.showModal(); find('place-apply-no').focus();
  } catch { failedToApply(); }
});
find('place-apply-no').onclick = () => asking.close();
find('place-apply-yes').onclick = e => work(e.currentTarget, async () => {
  try {
    const n = await apply(true);
    await loadTrips();
    applied.textContent = count(n) + ' er ændret.';
  } catch { failedToApply(); }
  asking.close();
  find('place-apply').focus();
});
find('place-remove').onclick = e => work(e.currentTarget, async () => {
  let gone = false;
  try { const response = await post('/bil/steder/' + chosen.id + '/slet', {}); gone = response.ok || response.status === 404; } catch {}
  placeSure.close(); end(); chosen = undefined;
  await loadPlaces();
  if (!gone) applied.textContent = 'Stedet kunne ikke slettes. Prøv igen.';
  find('place-new').focus();
});

addEventListener('carplaces', e => {
  shown = e.detail;
  if (!shown) end();
  place();
});
// Positions looked up since the page was loaded show when the log is opened again.
addEventListener('carlog', loadTrips);
addEventListener('online', loadTrips);
loadPlaces();
loadTrips();
})();
