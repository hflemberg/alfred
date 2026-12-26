// The Bil page: the map, its datasets, the car and the tabs, as in design/index.html.
(() => {
const car = document.querySelector('#car'), box = document.querySelector('#car-map'), status = document.querySelector('#car-status');
const menu = document.querySelector('#car-menu'), burger = document.querySelector('#car-burger');
const sets = document.querySelector('#car-sets');
const panel = document.querySelector('#car-map-panel');
const q = document.querySelector('#car-q'), clear = document.querySelector('#car-clear'), list = document.querySelector('#car-suggest');
const area = document.querySelector('#car-area'), search = document.querySelector('#car-search');
const speeds = { Standard: 'Standard', Fast: 'Hurtig', Rapid: 'Lyn' };
const own = document.querySelector('#car-own');
// Kendte steder borrows the map and its search; the map then shows the places instead of the datasets and the car.
let inPlaces = false, kept, ownMarker;

const map = L.map(box, { center: [56.1, 11.2], zoom: 7, maxZoom: 19, zoomControl: false });
window.carMap = map;
// As on Google Maps, the zoom buttons sit at the bottom, out of the search field's way.
L.control.zoom({ position: 'bottomright', zoomInTitle: 'Zoom ind', zoomOutTitle: 'Zoom ud' }).addTo(map);
// Only the tiles of the view are asked for, as OpenStreetMap's tile policy requires.
L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', { maxZoom: 19,
  attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors' }).addTo(map);
map.attributionControl.addAttribution('Søgning: <a href="https://photon.komoot.io">Photon</a>');

// 280 as in the design, less on a map too narrow for that.
const width = () => Math.min(280, map.getSize().x - 60);
function details(name, rows) {
  const content = Object.assign(document.createElement('div'), { className: 'car-popup' });
  content.append(Object.assign(document.createElement('h2'), { textContent: name }));
  const values = document.createElement('dl');
  for (const [term, value, missing] of rows) if (value || missing) values.append(Object.assign(document.createElement('dt'), { textContent: term }),
    Object.assign(document.createElement('dd'), { textContent: value || missing, className: value ? '' : 'missing' }));
  content.append(values);
  return content;
}
const chargePopup = point => details(point.name, [['Adresse', point.address, 'Adresse ikke oplyst'],
  ['Udbyder', point.provider === 'Clever' ? 'Clever' : point.provider + ' (partner)'],
  ['Ladetyper', point.types.map(([speed, count]) => speeds[speed] + ' · ' + count + ' udtag').join(', '), 'Ikke oplyst'],
  ['Stik', point.plugs.join(', '), 'Ikke oplyst'], ['Maks. effekt', point.power ? point.power + ' kW' : '', 'Ikke oplyst']]);
const restaurantPopup = place => details(place.name, [['Adresse', place.address, 'Ikke oplyst'], ['Åbningstider', place.hours, 'Ikke oplyst'],
  ['Service', place.services.join(', '), 'Ikke oplyst'], ['Telefon', place.phone, 'Ikke oplyst']]);

const icon = kind => L.divIcon({ className: 'car-pin ' + kind, iconSize: [28, 40], iconAnchor: [14, 39], popupAnchor: [0, -34],
  html: '<svg viewBox="0 0 28 40" aria-hidden="true"><path d="M14 39C9 29 2 23 2 14a12 12 0 0 1 24 0c0 9-7 15-12 25Z"/><circle cx="14" cy="14" r="4.5" fill="#fff"/></svg>' });
const marker = (point, kind, content) => L.marker([point.lat, point.lng], { icon: icon(kind), title: point.name, alt: point.name })
  .bindPopup(() => content(point), { maxWidth: width() });

// Each dataset is switched on by itself, fetched the first time, and clusters its own pins.
const datasets = [
  { key: 'clever', box: document.querySelector('#car-clever'), count: '#car-count', noun: 'ladepunkter', url: '/bil/punkter', style: '',
    popup: chargePopup, pin: point => point.provider === 'Clever' ? '' : 'partner' },
  { key: 'mcdonalds', box: document.querySelector('#car-mcdonalds'), count: '#car-mcdonalds-count', noun: 'restauranter', url: '/bil/restauranter',
    style: 'burger', popup: restaurantPopup, pin: () => 'burger', credit: 'Restauranter: Fødevarestyrelsen og OpenStreetMap' }
];
function cluster(set) {
  const group = L.markerClusterGroup({ chunkedLoading: true, showCoverageOnHover: false, maxClusterRadius: 60,
    iconCreateFunction: found => {
      const n = found.getChildCount(), size = n < 10 ? 34 : n < 100 ? 40 : n < 1000 ? 46 : 54;
      return L.divIcon({ html: String(n), className: 'car-cluster ' + set.style, iconSize: [size, size] });
    } });
  group.addLayers(set.items.map(item => marker(item, set.pin(item), set.popup)));
  return group;
}

const say = (...text) => status.replaceChildren(...text);
let found, last, run = 0;
const hint = () => say(inPlaces || own.checked || datasets.some(set => set.box.checked) || found?.getLayers().length ? '' : 'Vælg et datasæt i menuen ☰.');
const count = set => document.querySelector(set.count).textContent =
  set.box.checked && set.items ? set.items.length.toLocaleString('da-DK') + ' ' + set.noun : '';

async function load(set) {
  const response = await fetch(set.url);
  if (!response.ok) throw new Error();
  set.items = await response.json();
  // Nothing fetched from the source yet: ask again the next time the dataset is switched on.
  if (set.items.length) set.layer = cluster(set);
}

async function showSet(set) {
  if (!set.box.checked || inPlaces) {
    if (set.layer && map.hasLayer(set.layer)) {
      map.closePopup();
      set.layer.remove();
      if (set.credit) map.attributionControl.removeAttribution(set.credit);
    }
  } else if (!set.layer) {
    document.querySelector(set.count).textContent = '';
    say('Henter kortet …');
    try { await (set.loading ??= load(set).finally(() => set.loading = null)); }
    catch {
      say('Kortet kunne ikke hentes. Kontrollér forbindelsen, og vælg Bil igen.');
      return;
    }
  }
  if (set.box.checked && !inPlaces && set.layer && !map.hasLayer(set.layer)) {
    set.layer.addTo(map);
    if (set.credit) map.attributionControl.addAttribution(set.credit);
  }
  count(set);
  hint();
}

// Charge points and restaurants can be far from where the map is zoomed in. Say so, never just show nothing.
const nothingHere = set => set.box.checked && set.items?.length > 0 && !set.items.some(item => map.getBounds().contains([item.lat, item.lng]));
function nearest(set) {
  const from = map.getCenter(), near = [...set.items].sort((a, b) => map.distance(from, a) - map.distance(from, b)).slice(0, 3);
  map.fitBounds([from, ...near.map(item => [item.lat, item.lng])], { maxZoom: 14, padding: [50, 70], animate: false });
}
function offerNearest() {
  const set = !inPlaces && datasets.find(nothingHere);
  if (!set) { say(''); return; }
  say('Ingen ' + set.noun + ' lige her. ', Object.assign(document.createElement('button'), { type: 'button', textContent: 'Vis de nærmeste',
    onclick: () => { map.closePopup(); nearest(set); say(''); } }));
}

function fit() {
  // On the places tab the map has the style sheet's height.
  if (inPlaces) { box.style.height = ''; map.invalidateSize(); return; }
  if (panel.hidden) return;
  box.style.height = Math.max(320, innerHeight - (box.getBoundingClientRect().top + scrollY) - 12) + 'px';
  map.invalidateSize();
}

const openSets = open => { sets.hidden = !open; burger.setAttribute('aria-expanded', String(open)); };
burger.onclick = () => { closeList(); openSets(sets.hidden); };
document.addEventListener('pointerdown', e => {
  if (!menu.contains(e.target)) openSets(false);
  if (!search.contains(e.target)) closeList();
});
car.addEventListener('keydown', e => {
  if (e.key !== 'Escape') return;
  if (!sets.hidden) { openSets(false); burger.focus(); } else map.closePopup();
});

// The datasets that are switched on are remembered in the browser.
for (const set of datasets) {
  try { set.box.checked = localStorage.getItem('alfred.car.' + set.key) === 'yes'; } catch {}
  set.box.onchange = async () => {
    try { localStorage.setItem('alfred.car.' + set.key, set.box.checked ? 'yes' : 'no'); } catch {}
    await showSet(set);
    // Ticking a box must show something.
    if (nothingHere(set)) { nearest(set); say('Ingen ' + set.noun + ' lige her, så de nærmeste vises.'); }
  };
}

// My car: one position, where the latest trip ended. It follows the log while it is switched on.
function dropOwn() { ownMarker?.remove(); ownMarker = window.carMine = undefined; }
function showOwn() {
  const now = window.carPosition;
  document.querySelector('#car-own-note').textContent = own.checked && now ? now.address || 'Afventer adresse' : '';
  if (!own.checked || !now || inPlaces) { dropOwn(); return; }
  if (!now.point) {
    dropOwn();
    say(now.notFound ? 'Bilens position blev ikke fundet på kortet.' : 'Bilens position kunne ikke slås op lige nu.');
    return;
  }
  if (ownMarker) ownMarker.setLatLng(now.point);
  else {
    ownMarker = window.carMine = L.marker(now.point, { title: 'Min bil', alt: 'Min bil', zIndexOffset: 1000,
      icon: L.divIcon({ className: 'car-mine', html: '<img src="/bil/bil.png" alt="">', iconSize: [66, 30], iconAnchor: [33, 15], popupAnchor: [0, -16] }) })
      .bindPopup(() => details('Min bil', [['Adresse', window.carPosition.address, 'Afventer adresse'], ['Ved ankomst', window.carPosition.when]]), { maxWidth: width() })
      .addTo(map);
    const picture = ownMarker.getElement().querySelector('img');
    picture.onerror = () => picture.replaceWith('Bil');
    // A click, or Enter, shows the streets around the car. A closer view is kept.
    const near = () => map.setView(ownMarker.getLatLng(), Math.max(map.getZoom(), 15), { animate: false });
    ownMarker.on('click', near).on('keypress', e => { if (e.originalEvent.key === 'Enter') near(); });
  }
  if (box.offsetParent && !map.getBounds().contains(now.point)) map.setView(now.point, Math.max(map.getZoom(), 12), { animate: false });
}
try { own.checked = localStorage.getItem('alfred.car.own') === 'yes'; } catch {}
own.onchange = () => {
  try { localStorage.setItem('alfred.car.own', own.checked ? 'yes' : 'no'); } catch {}
  hint(); showOwn();
};
addEventListener('carposition', showOwn);
window.carSay = text => say(text);

// Search. The app asks the search service, so the service never sees the owner.
let pause, asking, options = [], active = -1;
async function photon(query, signal) {
  const response = await fetch('/bil/soeg', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(query), signal });
  if (!response.ok) throw new Error();
  return (await response.json()).features.map(place);
}
// What the map shows, so that nearby places come first.
const bias = () => {
  const { lat, lng } = map.getCenter().wrap();
  return { lat: +lat.toFixed(3), lon: +lng.toFixed(3), zoom: Math.round(map.getZoom()) };
};
const view = () => {
  const b = map.getBounds();
  return [b.getWest(), b.getSouth(), b.getEast(), b.getNorth()].map(x => x.toFixed(5)).join(',');
};
// Words that mean a kind of place, not a name.
const kinds = { tankstation: 'amenity.fuel', tankstationer: 'amenity.fuel', benzin: 'amenity.fuel', apotek: 'amenity.pharmacy',
  apoteker: 'amenity.pharmacy', supermarked: 'shop.supermarket', supermarkeder: 'shop.supermarket', bager: 'shop.bakery', bagere: 'shop.bakery',
  restaurant: 'amenity.restaurant', restauranter: 'amenity.restaurant', 'café': 'amenity.cafe', cafe: 'amenity.cafe', cafeer: 'amenity.cafe',
  parkering: 'amenity.parking', hotel: 'tourism.hotel', hoteller: 'tourism.hotel', 'hæveautomat': 'amenity.atm', toilet: 'amenity.toilets',
  toiletter: 'amenity.toilets', sygehus: 'amenity.hospital', hospital: 'amenity.hospital', ladestander: 'amenity.charging_station' };
const businesses = ['shop', 'amenity', 'tourism', 'leisure', 'office', 'craft', 'healthcare'];
function place({ geometry: { coordinates: [lng, lat] }, properties: p }) {
  const street = [p.street, p.housenumber].filter(Boolean).join(' '), town = [p.postcode, p.city].filter(Boolean).join(' ');
  const name = p.name || street || town || p.country || '';
  const address = [p.name ? street : '', town === name ? '' : town, p.countrycode === 'DK' ? '' : p.country].filter(Boolean).join(', ');
  return { name, address, lat, lng, extent: p.extent, house: !p.name && p.housenumber ? street : '',
    poi: !!p.name && businesses.includes(p.osm_key) };
}
const fold = text => text.toLocaleLowerCase('da-DK').replace(/[^\p{L}\p{N}]/gu, '');
const label = hit => hit.address ? hit.name + ', ' + hit.address : hit.name;
const hitPopup = hit => details(hit.name, [['Adresse', hit.address, '']]);

function closeList() {
  clearTimeout(pause); asking?.abort();
  list.hidden = true; list.replaceChildren(); options = []; active = -1;
  q.setAttribute('aria-expanded', 'false'); q.removeAttribute('aria-activedescendant');
}
function highlight(index) {
  active = index;
  [...list.children].forEach((item, i) => item.setAttribute('aria-selected', String(i === index)));
  if (index < 0) q.removeAttribute('aria-activedescendant');
  else { q.setAttribute('aria-activedescendant', list.children[index].id); list.children[index].scrollIntoView({ block: 'nearest' }); }
}
function pickHit(hit) {
  closeList(); run++; q.value = label(hit); clear.hidden = false; last = undefined;
  go(hit);
}
// Suggestions while typing: after a pause, from three letters, and only the newest request counts.
q.addEventListener('input', e => {
  clear.hidden = !q.value; closeList();
  const text = q.value.trim();
  if (text.length < 3 || e.isComposing) return;
  pause = setTimeout(async () => {
    asking = new AbortController();
    try {
      const hits = await photon({ q: text, limit: 6, ...bias() }, asking.signal);
      if (q.value.trim() !== text || document.activeElement !== q) return;
      options = hits;
      list.replaceChildren(...hits.map((hit, i) => {
        const item = Object.assign(document.createElement('li'), { id: 'car-option-' + i, textContent: hit.name });
        item.setAttribute('role', 'option'); item.setAttribute('aria-selected', 'false');
        item.append(Object.assign(document.createElement('small'), { textContent: hit.address }));
        item.onpointerdown = event => event.preventDefault();
        item.onclick = () => pickHit(hit);
        return item;
      }));
      list.hidden = !hits.length; q.setAttribute('aria-expanded', String(!!hits.length));
    } catch { /* Only suggestions: Enter searches and says what is wrong. */ }
  }, 400);
});
q.onkeydown = e => {
  if (e.isComposing) return;
  if ((e.key === 'ArrowDown' || e.key === 'ArrowUp') && options.length) {
    e.preventDefault();
    // Past either end the typed text is current again.
    const step = e.key === 'ArrowDown' ? 1 : -1;
    highlight((active + step + options.length + 2) % (options.length + 1) - 1);
  } else if (e.key === 'Enter') {
    e.preventDefault();
    if (active >= 0) pickHit(options[active]); else searchNow();
  } else if (e.key === 'Escape') {
    e.preventDefault(); e.stopPropagation();
    if (!list.hidden) closeList(); else reset();
  } else if (e.key === 'Tab') closeList();
};

function forget() {
  map.closePopup(); found?.clearLayers(); area.hidden = true;
}
function mark(hits) {
  forget();
  found ??= L.layerGroup().addTo(map);
  return hits.map(hit => marker(hit, 'found car-found', hitPopup).addTo(found));
}
// One place: marker, a view that fits it, and its details.
function go(hit) {
  const [pin] = mark([hit]);
  if (hit.extent) { const [w, n, e, s] = hit.extent; map.fitBounds([[s, w], [n, e]], { maxZoom: 17, animate: false }); }
  else map.setView([hit.lat, hit.lng], 17, { animate: false });
  pin.openPopup();
  offerNearest();
}
const results = n => n + (n === 1 ? ' resultat' : ' resultater');
// Every match of a name or a kind within the map. The service gives at most 50.
async function searchArea(current, widen) {
  say('Søger …'); area.hidden = true;
  const match = hits => current.name ? hits.filter(hit => fold(hit.name).includes(fold(current.name))) : hits;
  const hits = await photon({ ...current.query, limit: 50, ...bias(), bbox: view() });
  if (current.run !== run) return;
  let shown = match(hits), note = hits.length >= 50 ? ' De 50 første vises, zoom ind for at få resten.' : '';
  if (!shown.length && widen) {
    // Nothing here: go to the nearest, as a map search does.
    shown = match(await photon({ ...current.query, limit: 50, ...bias() }));
    if (current.run !== run) return;
    if (shown.length) {
      const near = [...shown].sort((a, b) => map.distance(map.getCenter(), a) - map.distance(map.getCenter(), b)).slice(0, 3);
      map.fitBounds(near.map(hit => [hit.lat, hit.lng]), { maxZoom: 14, padding: [50, 70], animate: false });
      note = ' Ingen i kortudsnittet, så de nærmeste vises.';
    }
  }
  mark(shown);
  last = { ...current, center: map.getCenter(), zoom: map.getZoom() };
  say(shown.length ? results(shown.length) + ' for “' + current.text + '”.' + note : 'Ingen resultater for “' + current.text + '” i dette område.');
}
async function searchNow() {
  const text = q.value.trim();
  closeList();
  if (!text) return;
  const mine = ++run, kind = kinds[text.toLocaleLowerCase('da-DK')];
  forget(); last = undefined; say('Søger …');
  try {
    if (kind) return await searchArea({ run: mine, text, query: { include: 'osm.' + kind } });
    const hits = await photon({ q: text, limit: 10, ...bias() });
    if (mine !== run) return;
    const top = hits[0];
    if (!top) { say('Ingen resultater for “' + text + '”.'); return; }
    // A business name shows every branch; anything else is one place.
    if (top.poi && fold(top.name).includes(fold(text))) return await searchArea({ run: mine, text, name: text, query: { q: text } }, true);
    // The same street and number in several towns: show them all to choose from.
    const same = top.house ? hits.filter(hit => hit.house === top.house) : [];
    if (same.length > 1) {
      mark(same);
      map.fitBounds(same.map(hit => [hit.lat, hit.lng]), { maxZoom: 15, padding: [50, 70], animate: false });
      say(results(same.length) + ' for “' + text + '”. Vælg en på kortet, eller skriv by eller postnummer.');
      return;
    }
    go(top);
  } catch {
    if (mine === run) say('Søgningen svarer ikke lige nu. Prøv igen.');
  }
}
// After the map has been moved, the same search can be run for what is now shown.
map.on('moveend', () => {
  if (!last) return;
  const moved = map.getZoom() !== last.zoom
    || map.latLngToContainerPoint(last.center).distanceTo(map.getSize().divideBy(2)) > Math.min(map.getSize().x, map.getSize().y) / 4;
  area.hidden = !moved;
});
area.onclick = async () => {
  const current = { ...last, run: ++run };
  map.closePopup();
  try { await searchArea(current); }
  catch { if (current.run === run) { say('Søgningen svarer ikke lige nu. Prøv igen.'); area.hidden = false; } }
};
function reset() {
  closeList(); run++; last = undefined; q.value = ''; clear.hidden = true;
  forget(); hint();
}
clear.onclick = () => { reset(); q.focus(); };
document.querySelector('#car-go').onclick = () => searchNow();

const tabs = [...car.querySelectorAll('[role=tab]')];
function choose(index) {
  tabs.forEach((tab, i) => {
    tab.setAttribute('aria-selected', String(i === index));
    tab.tabIndex = i === index ? 0 : -1;
    document.getElementById(tab.getAttribute('aria-controls')).hidden = i !== index;
  });
  openSets(false);
  closeList();
  setPlaces(index === 2);
  fit();
  if (index === 1) dispatchEvent(new Event('carlog'));
}
// Each of the two map tabs keeps its own view.
function setPlaces(on) {
  if (on === inPlaces) return;
  const holder = document.querySelector('#car-map-box');
  reset();
  if (on) kept = { center: map.getCenter(), zoom: map.getZoom() };
  inPlaces = on;
  document.querySelector(on ? '#place-map' : '#car-map-panel').append(holder);
  holder.classList.toggle('places', on);
  datasets.forEach(showSet); showOwn(); hint();
  fit();
  if (!on) map.setView(kept.center, kept.zoom, { animate: false });
  dispatchEvent(new CustomEvent('carplaces', { detail: on }));
}
tabs.forEach((tab, i) => {
  tab.onclick = () => choose(i);
  tab.onkeydown = e => {
    const to = { ArrowRight: (i + 1) % tabs.length, ArrowLeft: (i + tabs.length - 1) % tabs.length, Home: 0, End: tabs.length - 1 }[e.key];
    if (to === undefined) return;
    e.preventDefault(); choose(to); tabs[to].focus();
  };
});

addEventListener('resize', fit);
// The menu rail changes the map's width without a window resize.
new ResizeObserver(() => map.invalidateSize()).observe(box);
fit();
datasets.forEach(showSet);
// The addresses of the two other tabs. The log's script listens before it is opened.
document.addEventListener('DOMContentLoaded', () => {
  const at = { '#korebog': 1, '#steder': 2 }[location.hash];
  if (at) choose(at);
});
})();
