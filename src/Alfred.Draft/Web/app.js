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

// The Gruppér mode, as in the mockup: groups, own names and order are edited in place on a draft of what the server
// put on the form. Gem sends the whole draft; Annuller and leaving the page discard it.
const editor = $('#group-editor');
if (editor?.dataset.state) {
 const list = $('#accounts'), notice = $('#notice'), groupButton = $('#group-button');
 const cancelGroups = $('#cancel-groups'), saveGroups = $('#save-groups');
 const defaultName = 'Konti';
 let state = JSON.parse(editor.dataset.state), draft = null, drag = null, added = 0;
 const make = (tag, properties = {}, ...children) => {
  const element = Object.assign(document.createElement(tag), properties);
  element.append(...children);
  return element;
 };
 const bankName = id => state.accounts[id].bank;
 const accountName = id => draft.names[id].trim() || bankName(id);
 const shownName = group => group.name.trim() || (group.fallback ? defaultName : 'Ny gruppe');
 // Reordering works on the draft, so Gem and Annuller cover the order too.
 const reorder = (items, from, to) => {
  if (from === to || from < 0 || to < 0 || from >= items.length || to >= items.length) return false;
  items.splice(to, 0, ...items.splice(from, 1));
  return true;
 };
 const focusHandle = selector => {
  const handle = $(selector, editor);
  handle.focus({preventScroll: true});
  handle.scrollIntoView({block: 'nearest'});
 };
 const move = (section, from, to) => {
  const group = draft.layout[section], id = group.ids[from];
  if (!reorder(group.ids, from, to)) return;
  notice.textContent = accountName(id) + ' er nu nr. ' + (to + 1) + ' af ' + group.ids.length + ' i ' + shownName(group) + '.';
  draw();
  focusHandle('.edit-row[data-id="' + id + '"] .handle');
 };
 const moveGroup = (from, to) => {
  const group = draft.layout[from];
  if (!reorder(draft.layout, from, to)) return;
  notice.textContent = 'Gruppen ' + shownName(group) + ' er nu nr. ' + (to + 1) + ' af ' + draft.layout.length + '.';
  draw();
  focusHandle('.edit-group:nth-child(' + (to + 1) + ') .group-head .handle');
 };
 // One handle for accounts and groups: arrow keys, or drag it onto a sibling.
 const moveHandle = (item, selector, label, moveBy, moveTo) => {
  const handle = make('button', {type: 'button', className: 'handle', textContent: '⠿'});
  handle.setAttribute('aria-label', label);
  handle.setAttribute('aria-keyshortcuts', 'ArrowUp ArrowDown');
  handle.onkeydown = e => {
   if (!['ArrowUp', 'ArrowDown'].includes(e.key) || drag !== null) return;
   e.preventDefault();
   moveBy(e.key === 'ArrowDown' ? 1 : -1);
  };
  const destination = e => {
   const target = document.elementFromPoint(e.clientX, e.clientY)?.closest(selector);
   return target?.parentElement === item.parentElement ? target : null;
  };
  const cancel = e => {
   if (drag !== e.pointerId) return;
   $('.target', editor)?.classList.remove('target');
   drag = null;
  };
  handle.onpointerdown = e => {
   if (e.button !== 0 || drag !== null) return;
   handle.setPointerCapture(e.pointerId);
   drag = e.pointerId;
  };
  handle.onpointermove = e => {
   if (drag !== e.pointerId) return;
   // Scroll at the edges, so a long list can be dragged through.
   if (e.clientY < 60) window.scrollBy(0, -20);
   else if (e.clientY > innerHeight - 60) window.scrollBy(0, 20);
   $('.target', editor)?.classList.remove('target');
   destination(e)?.classList.add('target');
  };
  handle.onpointercancel = handle.onlostpointercapture = cancel;
  handle.onpointerup = e => {
   if (drag !== e.pointerId) return;
   const target = destination(e);
   cancel(e);
   if (target) moveTo([...item.parentElement.children].filter(child => child.matches(selector)).indexOf(target));
  };
  return handle;
 };
 const draw = () => {
  editor.replaceChildren();
  if (!draft) return;
  const groupList = make('div');
  editor.append(groupList);
  for (const [section, group] of draft.layout.entries()) {
   const name = make('input', {value: group.name, maxLength: 60, placeholder: group.fallback ? defaultName : 'Navn på gruppen', className: 'group-name'});
   const handleLabel = () => 'Flyt gruppen ' + shownName(group) + ' med pil op eller ned';
   const stepLabel = step => 'Flyt gruppen ' + shownName(group) + (step < 0 ? ' op' : ' ned');
   name.oninput = () => {
    group.name = name.value;
    for (const option of $$('option[value="' + section + '"]', editor)) option.textContent = shownName(group);
    $('.handle', head)?.setAttribute('aria-label', handleLabel());
    $('[aria-label^="Slet"]', head)?.setAttribute('aria-label', 'Slet gruppen ' + shownName(group));
    for (const button of $$('[data-step]', head)) button.setAttribute('aria-label', stepLabel(Number(button.dataset.step)));
   };
   const controls = make('div', {className: 'group-controls'});
   for (const step of [-1, 1]) {
    const button = make('button', {type: 'button', textContent: step < 0 ? '↑' : '↓', disabled: !draft.layout[section + step]});
    button.dataset.step = step;
    button.setAttribute('aria-label', stepLabel(step));
    button.onclick = () => {
     moveGroup(section, section + step);
     const moved = $$('.edit-group', editor)[section + step];
     ($('[data-step="' + step + '"]:enabled', moved) || $('[data-step]:enabled', moved)).focus();
    };
    controls.append(button);
   }
   const head = make('div', {className: 'group-head'}, make('label', {}, 'Gruppenavn', name));
   head.append(controls);
   if (group.fallback) controls.append(make('small', {}, 'Standardgruppe'));
   else {
    const remove = make('button', {type: 'button', textContent: 'Slet gruppe'});
    remove.setAttribute('aria-label', 'Slet gruppen ' + shownName(group));
    remove.onclick = () => {
     const fallback = draft.layout.find(other => other.fallback);
     fallback.ids.push(...group.ids);
     draft.layout.splice(section, 1);
     if (!group.key.startsWith('new')) draft.deleted.push(group.key);
     notice.textContent = shownName(group) + ' er slettet.' + (group.ids.length ? ' Kontiene er flyttet til ' + shownName(fallback) + '.' : '');
     draw();
     $$('.group-name', editor)[Math.min(section, draft.layout.length - 1)].focus();
    };
    controls.append(remove);
   }
   const box = make('div', {className: 'account-group'});
   for (const [pos, id] of group.ids.entries()) {
    const account = make('input', {value: draft.names[id], maxLength: 60, placeholder: bankName(id)});
    account.setAttribute('aria-label', 'Navn på ' + bankName(id));
    account.oninput = () => draft.names[id] = account.value;
    const choice = make('select', {}, ...draft.layout.map((other, i) => make('option', {value: String(i), textContent: shownName(other), selected: i === section})));
    choice.setAttribute('aria-label', 'Gruppe for ' + bankName(id));
    choice.dataset.id = id;
    choice.onchange = () => {
     const target = draft.layout[Number(choice.value)];
     group.ids.splice(group.ids.indexOf(id), 1);
     target.ids.push(id);
     notice.textContent = accountName(id) + ' er flyttet til ' + shownName(target) + '.';
     draw();
     $('select[data-id="' + id + '"]', editor).focus();
    };
    const row = make('div', {className: 'edit-row'}, account, choice, make('output', {textContent: state.accounts[id].balance}),
     make('small', {}, 'Bankens navn: ' + bankName(id)));
    row.dataset.id = id;
    if (group.ids.length > 1) row.prepend(moveHandle(row, '.edit-row', 'Flyt ' + bankName(id) + ' med pil op eller ned',
     step => move(section, pos, pos + step), to => move(section, pos, to)));
    box.append(row);
   }
   if (!group.ids.length) box.append(make('small', {className: 'edit-empty'}, 'Ingen konti i gruppen.'));
   const block = make('div', {className: 'edit-group'}, head, box);
   if (draft.layout.length > 1) head.prepend(moveHandle(block, '.edit-group', handleLabel(),
    step => moveGroup(section, section + step), to => moveGroup(section, to)));
   groupList.append(block);
  }
  const add = make('button', {type: 'button', id: 'add-group', textContent: '+ Tilføj gruppe'});
  add.onclick = () => {
   draft.layout.push({key: 'new' + ++added, name: '', ids: []});
   draw();
   $$('.group-name', editor).at(-1).focus();
  };
  editor.append(add);
 };
 const setGrouping = active => {
  drag = null;
  draft = active ? {
   layout: state.groups.map(group => ({key: String(group.id), name: group.name, fallback: group.fallback, ids: [...group.ids]})),
   names: Object.fromEntries(Object.entries(state.accounts).map(([id, account]) => [id, account.name])),
   deleted: []
  } : null;
  editor.hidden = !active;
  list.hidden = active;
  groupButton.hidden = active;
  cancelGroups.hidden = saveGroups.hidden = !active;
  notice.textContent = active ? 'Træk i håndtaget, eller brug pilene til at flytte en gruppe eller en konto i gruppen. Ændringerne gemmes først, når du vælger Gem.' : '';
  draw();
 };
 const closeGrouping = message => {
  setGrouping(false);
  notice.textContent = message;
  groupButton.focus();
 };
 // Nothing can be changed while a save is on its way.
 const busy = on => { editor.inert = on; cancelGroups.disabled = saveGroups.disabled = on; };
 groupButton.onclick = () => {
  setGrouping(true);
  $('input', editor).focus();
 };
 cancelGroups.onclick = () => closeGrouping('');
 editor.onsubmit = async e => {
  e.preventDefault();
  if (!draft || saveGroups.disabled) return;
  const names = draft.layout.map(group => group.name.trim() || (group.fallback ? defaultName : ''));
  const lower = names.map(name => name.toLocaleLowerCase('da-DK'));
  const bad = names.findIndex((name, i) => !name || lower.indexOf(lower[i]) !== i);
  if (bad >= 0) {
   notice.textContent = names[bad] ? 'To grupper kan ikke begge hedde ' + names[bad] + '.' : 'Giv gruppen et navn, eller slet den.';
   $$('.group-name', editor)[bad].focus();
   return;
  }
  const body = new URLSearchParams();
  for (const [i, group] of draft.layout.entries()) {
   body.append('group', group.key);
   body.append('group-' + group.key + '-name', names[i]);
   for (const id of group.ids) {
    body.append('members-' + group.key, id);
    // The bank's name itself is sent as none, so a later change by the bank still shows.
    const own = draft.names[id].trim();
    body.append('account-' + id + '-name', own === bankName(id) ? '' : own);
   }
  }
  for (const key of draft.deleted) body.append('deleted', key);
  busy(true);
  let error = 'Ændringerne kunne ikke gemmes. Prøv igen.', saved = false;
  try {
   const response = await fetch('/konti/grupper', {method: 'POST', body});
   if (response.status === 400) error = await response.text() || error;
   saved = response.ok;
  } catch {}
  if (!saved) {
   busy(false);
   notice.textContent = error;
   return;
  }
  // The list is drawn from what the server now holds.
  try {
   const response = await fetch('/konti');
   const next = new DOMParser().parseFromString(await response.text(), 'text/html');
   state = JSON.parse($('#group-editor', next).dataset.state);
   list.replaceChildren(...$('#accounts', next).childNodes);
  } catch { location.reload(); return; }
  busy(false);
  closeGrouping('Grupper, navne og rækkefølge er gemt.');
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
