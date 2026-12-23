'use strict';
// The behaviour of design/index.html over pages the server has filled with real data.
const $ = (selector, root = document) => root.querySelector(selector);
const $$ = (selector, root = document) => [...root.querySelectorAll(selector)];

// Menu rail.
const rail = $('aside'), pin = $('#pin'), menu = $('#menu');
let pinned = false;
try { pinned = localStorage.getItem('alfred.pin') === 'yes'; } catch {}
function expand(open) {
 const visible = open || (pinned && innerWidth >= 850);
 rail.classList.toggle('open', visible);
 menu.setAttribute('aria-expanded', String(visible));
}
function updatePin() {
 document.body.classList.toggle('pinned', pinned);
 pin.setAttribute('aria-pressed', String(pinned));
 pin.setAttribute('aria-label', pinned ? 'Frigør menu' : 'Fastgør menu');
 pin.title = pin.getAttribute('aria-label');
 expand(pinned);
}
updatePin();
matchMedia('(min-width:850px)').onchange = () => expand(pinned);
pin.onclick = () => {
 pinned = !pinned;
 try { localStorage.setItem('alfred.pin', pinned ? 'yes' : 'no'); } catch {}
 updatePin();
};
menu.onclick = () => expand(!rail.classList.contains('open'));
rail.onpointerenter = e => { if (e.pointerType === 'mouse') expand(true); };
rail.onpointerleave = () => { if (!rail.querySelector(':focus-visible')) expand(false); };
// The mockup assigns onfocusin and onfocusout, which browsers ignore. Keyboard focus is meant to show the names.
rail.addEventListener('focusin', e => { if (e.target.matches(':focus-visible')) expand(true); });
rail.addEventListener('focusout', e => { if (!rail.contains(e.relatedTarget)) expand(false); });
document.addEventListener('pointerdown', e => { if (!rail.contains(e.target)) expand(false); });
document.addEventListener('keydown', e => { if (e.key === 'Escape') expand(false); });

// Account and group order: handles, arrow keys and dragging, stored on the server.
const list = $('#accounts'), sort = $('#sort');
if (list && sort) {
 const notice = $('#notice');
 const views = $$('.account-group', list).map(group => ({group, heading: group.previousElementSibling, links: $$('a[data-id]', group)}));
 let editing = false, drag = null;
 const draw = () => {
  for (const view of views) view.group.replaceChildren(...view.links.map((link, at) => editing ? moveRow(view, at) : link));
  // Groups move among themselves, each with its box.
  const several = views.filter(view => view.heading.dataset.group).length > 1;
  for (const view of views) {
   list.append(view.heading, view.group);
   $('.handle', view.heading)?.remove();
   if (editing && several) view.heading.prepend(handleFor(view.heading, 'Flyt gruppen ' + view.group.dataset.name,
    'h2[data-group]', () => views.indexOf(view), moveGroup, target => views.findIndex(other => other.heading === target)));
  }
 };
 const post = async body => {
  try {
   const response = await fetch('/konti/raekkefoelge', {method: 'POST', body});
   if (!response.ok) throw new Error();
  } catch { notice.textContent = 'Rækkefølgen kunne ikke gemmes.'; }
 };
 const focus = handle => {
  handle.focus({preventScroll: true});
  handle.scrollIntoView({block: 'nearest'});
 };
 async function moveGroup(from, to) {
  if (!editing || from === to || from < 0 || to < 0 || from >= views.length || to >= views.length) return;
  const [view] = views.splice(from, 1);
  views.splice(to, 0, view);
  notice.textContent = view.group.dataset.name + ' er nu nr. ' + (to + 1) + ' af ' + views.length + ' grupper.';
  draw();
  focus($('.handle', view.heading));
  await post(new URLSearchParams(views.map(item => ['group', item.heading.dataset.group])));
 }
 // A handle moves its row by arrow keys or by dragging it onto another row of the same kind.
 function handleFor(row, label, kind, position, moveTo, positionOf) {
  const handle = document.createElement('button');
  handle.className = 'handle';
  handle.textContent = '⠿';
  handle.setAttribute('aria-label', label + ' med pil op eller ned');
  handle.setAttribute('aria-keyshortcuts', 'ArrowUp ArrowDown');
  handle.onkeydown = e => {
   if (!['ArrowUp', 'ArrowDown'].includes(e.key) || drag !== null) return;
   e.preventDefault();
   moveTo(position(), position() + (e.key === 'ArrowDown' ? 1 : -1));
  };
  const destination = e => {
   const target = document.elementFromPoint(e.clientX, e.clientY)?.closest(kind);
   return target?.parentElement === row.parentElement ? target : null;
  };
  const cancel = e => {
   if (drag !== e.pointerId) return;
   $('.target', list)?.classList.remove('target');
   drag = null;
  };
  handle.onpointerdown = e => {
   if (e.button !== 0 || drag !== null) return;
   handle.setPointerCapture(e.pointerId);
   drag = e.pointerId;
  };
  handle.onpointermove = e => {
   if (drag !== e.pointerId) return;
   $('.target', list)?.classList.remove('target');
   destination(e)?.classList.add('target');
  };
  handle.onpointercancel = handle.onlostpointercapture = cancel;
  handle.onpointerup = e => {
   if (drag !== e.pointerId) return;
   const target = destination(e);
   cancel(e);
   if (target) moveTo(position(), positionOf(target));
  };
  return handle;
 }
 async function move(view, from, to) {
  if (!editing || from === to || from < 0 || to < 0 || from >= view.links.length || to >= view.links.length) return;
  const [link] = view.links.splice(from, 1);
  view.links.splice(to, 0, link);
  const name = link.dataset.name;
  notice.textContent = name + ' er nu nr. ' + (to + 1) + ' af ' + view.links.length + ' i ' + view.group.dataset.name + '.';
  draw();
  focus($('[data-id="' + link.dataset.id + '"] button', view.group));
  await post(new URLSearchParams(view.links.map(item => ['order', item.dataset.id])));
 }
 function moveRow(view, at) {
  const link = view.links[at];
  const row = document.createElement('div');
  row.className = 'move-row';
  row.dataset.id = link.dataset.id;
  row.textContent = link.dataset.name;
  if (view.links.length === 1) return row;
  row.prepend(handleFor(row, 'Flyt ' + link.dataset.name, '.move-row', () => at, (from, to) => move(view, from, to),
   target => view.links.findIndex(item => item.dataset.id === target.dataset.id)));
  return row;
 }
 sort.onclick = () => {
  editing = !editing;
  drag = null;
  sort.setAttribute('aria-pressed', String(editing));
  sort.textContent = editing ? 'Færdig' : 'Ændr rækkefølge';
  notice.textContent = editing ? 'Træk i håndtaget, eller brug piletasterne til at flytte en konto inden for gruppen eller en hel gruppe.' : '';
  draw();
 };
}

// Postings: the server filters, the page follows the fields while the owner types.
const filters = $('#filters');
if (filters) {
 let timer, request;
 const load = async () => {
  const query = new URLSearchParams([...new FormData(filters)].filter(([, value]) => value));
  const address = filters.getAttribute('action') + (query.size ? '?' + query : '');
  request?.abort();
  request = new AbortController();
  try {
   const response = await fetch(address, {signal: request.signal});
   const next = new DOMParser().parseFromString(await response.text(), 'text/html');
   $('#results').replaceWith($('#results', next));
   history.replaceState(null, '', address);
  } catch (error) { if (error.name !== 'AbortError') location.assign(address); }
 };
 filters.oninput = () => { clearTimeout(timer); timer = setTimeout(load, 250); };
 filters.onsubmit = e => { e.preventDefault(); clearTimeout(timer); load(); };
 $('#reset').onclick = e => {
  e.preventDefault();
  for (const field of $$('input,select', filters)) field.value = '';
  clearTimeout(timer);
  load();
 };
}

// Receipt tabs.
const tabs = $$('#receipt-tabs [role=tab]');
if (tabs.length) {
 const select = index => {
  tabs.forEach((tab, i) => {
   tab.setAttribute('aria-selected', String(index === i));
   tab.tabIndex = index === i ? 0 : -1;
   document.getElementById(tab.getAttribute('aria-controls')).hidden = index !== i;
  });
  history.replaceState(null, '', tabs[index].getAttribute('href'));
 };
 tabs.forEach((tab, i) => {
  tab.tabIndex = tab.getAttribute('aria-selected') === 'true' ? 0 : -1;
  tab.onclick = e => { e.preventDefault(); select(i); tab.focus(); };
  tab.onkeydown = e => {
   if (e.key === ' ') { e.preventDefault(); select(i); return; }
   if (!['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(e.key)) return;
   e.preventDefault();
   const next = e.key === 'Home' ? 0 : e.key === 'End' ? 1 : 1 - i;
   select(next);
   tabs[next].focus();
  };
 });
}

// Amounts and dates as the mockup reads them.
function amountBound(field, fallback) {
 const raw = field.value.trim();
 if (!raw) return fallback;
 if (!/^(?:\d+|\d{1,3}(?:\.\d{3})+)(?:,\d{1,2})?$/.test(raw)) return NaN;
 const value = Number(raw.replaceAll('.', '').replace(',', '.'));
 return Number.isFinite(value) ? value : NaN;
}
function dateBound(field, fallback) {
 const raw = field.value.trim();
 if (!raw) return fallback;
 const parts = raw.match(/^(\d{2})-(\d{2})-(\d{4})$/);
 if (!parts) return NaN;
 const [, day, month, year] = parts.map(Number);
 const date = new Date(Date.UTC(year, month - 1, day));
 return date.getUTCDate() === day && date.getUTCMonth() === month - 1 && date.getUTCFullYear() === year ? date.getTime() : NaN;
}

// Receipt list filters.
const receiptFilters = $('#receipt-filters');
if (receiptFilters) {
 const rows = $$('#receipt-list tbody tr');
 const fields = $$('.ranges input', receiptFilters);
 const term = $('#receipt-term'), error = $('#receipt-error');
 const filter = () => {
  const [from, to, minimum, maximum] = fields;
  const min = amountBound(minimum, 0), max = amountBound(maximum, Infinity);
  const start = dateBound(from, -Infinity), end = dateBound(to, Infinity);
  error.textContent = Number.isNaN(start) || Number.isNaN(end) ? 'Angiv en gyldig dato, fx 19-12-2026.' :
   start > end ? 'Fra-datoen må ikke ligge efter til-datoen.' :
   Number.isNaN(min) || Number.isNaN(max) ? 'Brug beløb uden fortegn, fx 1.250,50.' :
   min > max ? 'Minimumsbeløbet må ikke overstige maksimumsbeløbet.' : '';
  const byDate = from.value.trim() || to.value.trim(), byAmount = minimum.value.trim() || maximum.value.trim();
  const needle = term.value.trim().toLowerCase();
  let count = 0;
  for (const row of rows) {
   const date = row.dataset.date ? Date.parse(row.dataset.date) : NaN;
   const amount = row.dataset.amount ? Math.abs(Number(row.dataset.amount)) : NaN;
   row.hidden = !!error.textContent || !row.dataset.text.toLowerCase().includes(needle) ||
    (byDate && !(date >= start && date <= end)) || (byAmount && !(amount >= min && amount <= max));
   if (!row.hidden) count++;
  }
  $('#receipt-list').hidden = rows.length > 0 && !count;
  $('#receipt-result').textContent = error.textContent ? '' : count ?
   count + (count === 1 ? ' kvittering' : ' kvitteringer') : 'Ingen matchende kvitteringer.';
 };
 receiptFilters.oninput = filter;
 $('#receipt-reset').onclick = () => {
  for (const field of [term, ...fields]) field.value = '';
  filter();
 };
 for (const row of rows) row.onclick = e => { if (!e.target.closest('a')) $('a', row).click(); };
 filter();
}

// Unidentified pictures: the order of selection is the reading order of the receipt.
const inbox = $('#inbox'), viewer = $('#viewer'), creation = $('#creation');
if (inbox) {
 const collect = $('#collect');
 const boxes = $$('input[type=checkbox]', inbox);
 let chosen = [];
 const update = () => {
  for (const box of boxes) {
   const rank = chosen.indexOf(box) + 1;
   $('.rank', box.closest('li')).textContent = rank || '';
   box.setAttribute('aria-description', rank ? 'Billede nummer ' + rank : 'Ikke valgt');
  }
  collect.disabled = !chosen.length;
  collect.textContent = 'Opret kvittering (' + chosen.length + ')';
 };
 for (const box of boxes) box.onchange = () => {
  chosen = box.checked ? [...chosen, box] : chosen.filter(item => item !== box);
  update();
 };
 // A reload or the back button may keep boxes ticked.
 for (const box of boxes) box.checked = false;
 update();
 collect.onclick = e => {
  e.preventDefault();
  if (chosen.length && !creation.open) creation.showModal();
 };
 $('#cancel-receipt').onclick = () => creation.close();
 $('#submit-receipt').onclick = () => {
  if (!creation.open || !chosen.length) return;
  creation.close();
  for (const box of boxes) box.disabled = true;
  for (const box of chosen) {
   const value = document.createElement('input');
   value.type = 'hidden';
   value.name = 'image';
   value.value = box.value;
   inbox.append(value);
  }
  collect.disabled = true;
  inbox.submit();
 };
 for (const preview of $$('a.preview-photo[data-src]', inbox)) preview.onclick = e => {
  e.preventDefault();
  preview.focus();
  $('h2', viewer).textContent = preview.dataset.name;
  const picture = $('img', viewer);
  picture.src = preview.dataset.src;
  picture.alt = preview.dataset.name;
  $('a', viewer).href = preview.getAttribute('href');
  viewer.showModal();
  picture.parentElement.scrollTo(0, 0);
 };
 $('button', viewer).onclick = () => viewer.close();
}

// A receipt picture that cannot be fetched says why, once, instead of leaving only its file name.
let explaining = false;
async function explain(image) {
 if (explaining || !image.getAttribute('src')?.startsWith('/kvitteringer/')) return;
 explaining = true;
 try {
  const response = await fetch(image.getAttribute('src'));
  if (response.ok) { explaining = false; return; }
  const page = new DOMParser().parseFromString(await response.text(), 'text/html');
  const notice = document.createElement('p');
  notice.className = 'notice';
  notice.setAttribute('role', 'alert');
  notice.textContent = page.querySelector('.notice[role=alert]')?.textContent || 'Billederne kunne ikke hentes fra Google Drev.';
  $('main .title').after(notice);
 } catch { explaining = false; }
}
document.addEventListener('error', e => { if (e.target instanceof HTMLImageElement) explain(e.target); }, true);
// Pictures that failed before this script ran.
for (const image of $$('img[src]')) if (image.complete && !image.naturalWidth) explain(image);
