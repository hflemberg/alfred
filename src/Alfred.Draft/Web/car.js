// The Bil page: the map, its datasets and the two tabs, as in design/index.html.
(() => {
const car = document.querySelector('#car'), box = document.querySelector('#car-map'), status = document.querySelector('#car-status');
const menu = document.querySelector('#car-menu'), burger = document.querySelector('#car-burger');
const sets = document.querySelector('#car-sets'), clever = document.querySelector('#car-clever');
const panel = document.querySelector('#car-map-panel');
const speeds = { Standard: 'Standard', Fast: 'Hurtig', Rapid: 'Lyn' };
let layer, loading, total = 0;

const map = L.map(box, { center: [56.1, 11.2], zoom: 7, maxZoom: 19 });
window.carMap = map;
// Only the tiles of the view are asked for, as OpenStreetMap's tile policy requires.
L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', { maxZoom: 19,
  attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors' }).addTo(map);

function popup(point) {
  const content = Object.assign(document.createElement('div'), { className: 'car-popup' });
  content.append(Object.assign(document.createElement('h2'), { textContent: point.name }));
  const list = document.createElement('dl');
  const row = (term, value, missing) => list.append(Object.assign(document.createElement('dt'), { textContent: term }),
    Object.assign(document.createElement('dd'), { textContent: value || missing, className: value ? '' : 'missing' }));
  row('Adresse', point.address, 'Adresse ikke oplyst');
  row('Udbyder', point.provider === 'Clever' ? 'Clever' : point.provider + ' (partner)');
  row('Ladetyper', point.types.map(([speed, count]) => speeds[speed] + ' · ' + count + ' udtag').join(', '), 'Ikke oplyst');
  row('Stik', point.plugs.join(', '), 'Ikke oplyst');
  row('Maks. effekt', point.power ? point.power + ' kW' : '', 'Ikke oplyst');
  content.append(list);
  return content;
}

function pins(points) {
  const icon = partner => L.divIcon({ className: 'car-pin' + (partner ? ' partner' : ''), iconSize: [28, 40], iconAnchor: [14, 39], popupAnchor: [0, -34],
    html: '<svg viewBox="0 0 28 40" aria-hidden="true"><path d="M14 39C9 29 2 23 2 14a12 12 0 0 1 24 0c0 9-7 15-12 25Z"/><circle cx="14" cy="14" r="4.5" fill="#fff"/></svg>' });
  const cluster = L.markerClusterGroup({ chunkedLoading: true, showCoverageOnHover: false, maxClusterRadius: 60,
    iconCreateFunction: group => {
      const n = group.getChildCount(), size = n < 10 ? 34 : n < 100 ? 40 : n < 1000 ? 46 : 54;
      return L.divIcon({ html: String(n), className: 'car-cluster', iconSize: [size, size] });
    } });
  const own = icon(false), other = icon(true);
  // 280 as in the design, less on a map too narrow for that.
  const width = Math.min(280, map.getSize().x - 60);
  cluster.addLayers(points.map(point => L.marker([point.lat, point.lng],
    { icon: point.provider === 'Clever' ? own : other, title: point.name, alt: point.name }).bindPopup(() => popup(point), { maxWidth: width })));
  return cluster;
}

const say = text => status.textContent = text;
const hint = () => say(clever.checked ? '' : 'Vælg et datasæt i menuen ☰.');
const count = () => document.querySelector('#car-count').textContent =
  clever.checked ? total.toLocaleString('da-DK') + ' ladepunkter' : '';

async function load() {
  const response = await fetch('/bil/punkter');
  if (!response.ok) throw new Error();
  const points = await response.json();
  total = points.length;
  // Nothing fetched from the source yet: ask again the next time the dataset is switched on.
  if (points.length) layer = pins(points);
}

async function showSet() {
  if (!clever.checked) {
    map.closePopup();
    layer?.remove();
  } else if (!layer) {
    document.querySelector('#car-count').textContent = '';
    say('Henter kortet …');
    try { await (loading ??= load().finally(() => loading = null)); }
    catch {
      say('Kortet kunne ikke hentes. Kontrollér forbindelsen, og vælg Bil igen.');
      return;
    }
  }
  if (clever.checked) layer?.addTo(map);
  count();
  hint();
}

function fit() {
  if (panel.hidden) return;
  box.style.height = Math.max(320, innerHeight - (box.getBoundingClientRect().top + scrollY) - 12) + 'px';
  map.invalidateSize();
}

const openSets = open => { sets.hidden = !open; burger.setAttribute('aria-expanded', String(open)); };
burger.onclick = () => openSets(sets.hidden);
document.addEventListener('pointerdown', e => { if (!menu.contains(e.target)) openSets(false); });
car.addEventListener('keydown', e => {
  if (e.key !== 'Escape') return;
  if (!sets.hidden) { openSets(false); burger.focus(); } else map.closePopup();
});

// The datasets that are switched on are remembered in the browser.
try { clever.checked = localStorage.getItem('alfred.car.clever') === 'yes'; } catch {}
clever.onchange = () => {
  try { localStorage.setItem('alfred.car.clever', clever.checked ? 'yes' : 'no'); } catch {}
  showSet();
};

const tabs = [...car.querySelectorAll('[role=tab]')];
function choose(index) {
  tabs.forEach((tab, i) => {
    tab.setAttribute('aria-selected', String(i === index));
    tab.tabIndex = i === index ? 0 : -1;
    document.getElementById(tab.getAttribute('aria-controls')).hidden = i !== index;
  });
  openSets(false);
  fit();
}
tabs.forEach((tab, i) => {
  tab.onclick = () => choose(i);
  tab.onkeydown = e => {
    const to = { ArrowRight: (i + 1) % 2, ArrowLeft: (i + 1) % 2, Home: 0, End: 1 }[e.key];
    if (to === undefined) return;
    e.preventDefault(); choose(to); tabs[to].focus();
  };
});

addEventListener('resize', fit);
// The menu rail changes the map's width without a window resize.
new ResizeObserver(() => map.invalidateSize()).observe(box);
fit();
showSet();
})();
