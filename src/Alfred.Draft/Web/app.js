'use strict';
// The behaviour of design/index.html over pages the server has filled with real data.
const $ = (selector, root = document) => root.querySelector(selector);
const $$ = (selector, root = document) => [...root.querySelectorAll(selector)];
const make = (tag, properties = {}, ...children) => {
 const element = Object.assign(document.createElement(tag), properties);
 element.append(...children);
 return element;
};

// A button that does work turns into a spinner until the server answers. All other clicks wait meanwhile, so nothing
// runs twice or overtakes it.
let running = false;
document.addEventListener('click', e => { if (running) { e.preventDefault(); e.stopImmediatePropagation(); } }, true);
document.addEventListener('cancel', e => { if (running) e.preventDefault(); }, true);
// A click outside an open popup closes it, as Escape does: nothing in it is saved. A press that started inside it does not.
{
 const outside = e => {
  if (!(e.target instanceof HTMLDialogElement)) return false;
  const box = e.target.getBoundingClientRect();
  return e.clientX < box.left || e.clientX > box.right || e.clientY < box.top || e.clientY > box.bottom;
 };
 let pressed = null;
 document.addEventListener('pointerdown', e => { pressed = outside(e) ? e.target : null; }, true);
 document.addEventListener('click', e => {
  if (pressed && pressed === e.target && outside(e) && e.target.dispatchEvent(new Event('cancel', {cancelable: true}))) e.target.close();
  pressed = null;
 }, true);
 // Safari on a phone only sends the click on the backdrop when the body listens for clicks.
 document.body.addEventListener('click', () => {});
}
function busy(button) {
 running = true;
 button.setAttribute('aria-busy', 'true');
 button.setAttribute('aria-disabled', 'true');
 const note = make('span', {className: 'busy-note'});
 note.setAttribute('role', 'status');
 (button.closest('dialog') || document.body).append(note);
 note.textContent = 'Arbejder …';
 return () => {
  running = false;
  button.removeAttribute('aria-busy');
  button.removeAttribute('aria-disabled');
  note.remove();
 };
}
async function work(button, task) {
 if (running) return;
 const done = busy(button);
 try { return await task(); } finally { done(); }
}
// Read aloud only: the screen already shows the result.
function announce(text) {
 const note = make('span', {className: 'busy-note'});
 note.setAttribute('role', 'status');
 (document.querySelector('dialog[open]') || document.body).append(note);
 setTimeout(() => note.textContent = text, 50);
 setTimeout(() => note.remove(), 3000);
}
// Temporary: the bank's raw answer is saved as a file. A refusal is said beside the button.
addEventListener('click', async e => {
 const button = e.target.closest?.('button[data-raw-answer]');
 if (!button) return;
 const file = await work(button, async () => {
  const block = button.parentElement;
  block.querySelector('[role=alert]')?.remove();
  let said = 'Svaret kunne ikke hentes. Genindlæs siden, og prøv igen.';
  try {
   const answer = await fetch('/konti/raa', {method: 'POST'});
   const name = /filename=([\w.-]+)/.exec(answer.headers.get('Content-Disposition') || '')?.[1];
   if (answer.ok && name) return {name, content: await answer.blob()};
   if (answer.headers.get('Content-Type')?.startsWith('text/plain')) said = await answer.text();
  } catch {}
  const note = make('p', {className: 'notice', textContent: said});
  note.setAttribute('role', 'alert');
  block.append(note);
 });
 if (!file) return;
 // Saved once the spinner is gone: while something runs, every click is stopped, this one too.
 const link = make('a', {href: URL.createObjectURL(file.content), download: file.name});
 document.body.append(link);
 link.click();
 link.remove();
 setTimeout(() => URL.revokeObjectURL(link.href), 60000);
 announce('Filen er hentet.');
});
// A form that leaves the page spins until the next one arrives.
addEventListener('submit', e => { if (!e.defaultPrevented && e.submitter?.hasAttribute('data-op')) busy(e.submitter); });
addEventListener('pageshow', e => { if (e.persisted && running) location.reload(); });
// A post whose answer is a page, or a short text that says why it was refused.
async function send(address, body) {
 try {
  const response = await fetch(address, {method: 'POST', body});
  const text = await response.text();
  const plain = response.headers.get('content-type')?.startsWith('text/plain');
  return {ok: response.ok, text: plain ? text : '', page: plain || !text ? null : new DOMParser().parseFromString(text, 'text/html')};
 } catch { return {ok: false, text: '', page: null}; }
}
const failure = 'Ændringerne kunne ikke gemmes. Prøv igen.';

// What "Opdater" answered is said once: a reload shows the list as it is.
if (location.search.startsWith('?opdatering=')) history.replaceState(null, '', location.pathname + location.hash);

// The viewer shows one picture at full size.
const viewer = $('#viewer');
if (viewer) {
 $('button', viewer).onclick = () => viewer.close();
 document.addEventListener('click', e => {
  const source = e.target.closest('[data-src]');
  if (!source) return;
  e.preventDefault();
  source.focus();
  $('h2', viewer).textContent = source.dataset.name;
  const picture = $('img', viewer);
  picture.src = source.dataset.src;
  picture.alt = source.dataset.name;
  viewer.showModal();
  picture.parentElement.scrollTo(0, 0);
 });
}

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
     make('small', {}, 'Bankens navn: ' + bankName(id) + (state.accounts[id].number ? ' · Kontonr. ' + state.accounts[id].number : '')));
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
  if ($('#econ-tabs')) $('#econ-tabs').hidden = active;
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
 const lock = on => { editor.inert = on; cancelGroups.disabled = saveGroups.disabled = on; };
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
  lock(true);
  const done = busy(saveGroups);
  let error = failure, saved = false;
  try {
   const response = await fetch('/konti/grupper', {method: 'POST', body});
   if (response.status === 400) error = await response.text() || error;
   saved = response.ok;
  } catch {}
  if (!saved) {
   done();
   lock(false);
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
  done();
  lock(false);
  closeGrouping('');
  announce('Gemt');
 };
}

// The calendar beside a date field writes into the text field, which keeps the Danish form and can still be typed in.
{
 const written = picker => $('input', picker.closest('.date-field'));
 const fill = e => {
  if (!e.target.matches?.('.native-date')) return;
  const parts = written(e.target).value.trim().match(/^(\d{2})-(\d{2})-(\d{4})$/);
  e.target.value = parts ? parts[3] + '-' + parts[2] + '-' + parts[1] : '';
 };
 const picked = e => {
  if (!e.target.matches?.('.native-date')) return;
  const text = written(e.target), date = e.target.value.split('-').reverse().join('-');
  if (text.value === date) return;
  text.value = date;
  text.dispatchEvent(new Event('input', {bubbles: true}));
 };
 document.addEventListener('pointerdown', fill, true);
 document.addEventListener('focus', fill, true);
 document.addEventListener('click', e => { if (e.target.matches('.native-date')) try { e.target.showPicker(); } catch {} });
 document.addEventListener('input', picked, true);
 document.addEventListener('change', picked, true);
}

// Of several pictures one shows, turned by the arrows under them, which go round.
function turnPictures(figures, counter, step) {
 const at = (figures.findIndex(figure => !figure.hidden) + step + figures.length) % figures.length;
 figures.forEach((figure, i) => figure.hidden = i !== at);
 $('.picture-frame', figures[at]).scrollTop = 0;
 counter.textContent = (at + 1) + ' af ' + figures.length;
}

// A PDF is drawn on the page, one sheet under the other: a phone shows only the first page of an embedded file.
// PDF.js is the app's own copy, fetched only when there is a PDF to show. It draws; nothing in the file is run.
const pdfjs = '/pdfjs/6.5.438/';
let pdfLibrary;
const loadPdfLibrary = () => pdfLibrary ||= import(pdfjs + 'pdf.min.mjs').then(library => {
 library.GlobalWorkerOptions.workerSrc = pdfjs + 'pdf.worker.min.mjs';
 return library;
});
async function drawPdf(box) {
 box.dataset.drawn = '';
 const say = text => box.replaceChildren(make('p', {textContent: text}));
 say('Henter PDF’en …');
 try {
  const library = await loadPdfLibrary();
  // No WebAssembly and no forms: the content security policy stays as it is.
  const file = await library.getDocument({url: box.dataset.pdf, enableXfa: false, useWasm: false, useSystemFonts: false,
   wasmUrl: pdfjs, standardFontDataUrl: pdfjs}).promise;
  // A sheet is drawn when it comes near the view, so a long file does not fill a phone's memory.
  const near = new IntersectionObserver(entries => {
   for (const {isIntersecting, target} of entries) {
    if (!isIntersecting) continue;
    near.unobserve(target);
    target.draw().catch(() => target.replaceWith(make('p', {textContent: 'Siden kunne ikke vises. Brug Åbn PDF.'})));
   }
  }, {rootMargin: '600px'});
  const sheets = [];
  for (let number = 1; number <= file.numPages; number++) {
   const page = await file.getPage(number), size = page.getViewport({scale: 1});
   const sheet = make('canvas', {width: Math.round(size.width), height: Math.round(size.height)});
   sheet.setAttribute('role', 'img');
   sheet.setAttribute('aria-label', 'Side ' + number + ' af ' + file.numPages + ' i ' + box.dataset.name);
   sheet.draw = async () => {
    const view = page.getViewport({scale: Math.min(600, sheet.clientWidth || 600) * Math.min(devicePixelRatio, 2) / size.width});
    sheet.width = Math.round(view.width);
    sheet.height = Math.round(view.height);
    await page.render({canvas: sheet, viewport: view}).promise;
    sheet.dataset.drawn = '';
   };
   sheets.push(sheet);
  }
  box.replaceChildren(...sheets);
  sheets.forEach(sheet => near.observe(sheet));
 } catch { say('PDF’en kan ikke vises her. Brug Åbn PDF.'); }
}
{
 const drawAll = () => { for (const box of $$('[data-pdf]:not([data-drawn])')) drawPdf(box); };
 new MutationObserver(drawAll).observe(document.body, {childList: true, subtree: true});
 drawAll();
}

// A search box that starts closed and, closed, still says what narrows the list.
// Every currency in use (ISO 4217), the usual ones first. A receipt without one counts as Danish kroner.
const usualCurrencies = ['DKK', 'EUR', 'SEK', 'NOK', 'GBP', 'USD', 'CHF', 'PLN', 'ISK'];
const currencies = [...usualCurrencies, ...('AED AFN ALL AMD AOA ARS AUD AWG AZN BAM BBD BDT BHD BIF BMD BND BOB BRL BSD BTN BWP BYN BZD CAD CDF CLP CNY COP CRC CUP CVE CZK DJF DOP DZD EGP ERN ETB FJD FKP GEL GHS GIP GMD GNF GTQ GYD HKD HNL HTG HUF IDR ILS INR IQD IRR JMD JOD JPY KES KGS KHR KMF KPW KRW KWD KYD KZT LAK LBP LKR LRD LSL LYD MAD MDL MGA MKD MMK MNT MOP MRU MUR MVR MWK MXN MYR MZN NAD NGN NIO NPR NZD OMR PAB PEN PGK PHP PKR PYG QAR RON RSD RUB RWF SAR SBD SCR SDG SGD SHP SLE SOS SRD SSP STN SVC SYP SZL THB TJS TMT TND TOP TRY TTD TWD TZS UAH UGX UYU UZS VED VES VND VUV WST XAF XCD XCG XOF XPF YER ZAR ZMW ZWG').split(' ')];
const currencyNames = new Intl.DisplayNames('da', {type: 'currency'});
const currencyLabel = code => code ? code + ' – ' + currencyNames.of(code) : 'Alle';
// A field that finds a currency by its code or name. Its value is the code, or nothing for all of them.
function currencyCombo(box, changed) {
 const field = $('[role=combobox]', box), list = $('ul', box), sent = $('input[type=hidden]', box);
 let code = '', at = 0;
 const close = () => {
  list.hidden = true;
  field.setAttribute('aria-expanded', 'false');
  field.removeAttribute('aria-activedescendant');
  field.value = currencyLabel(code);
 };
 const combo = {
  get value() { return code; },
  set value(next) { code = next; if (sent) sent.value = next; close(); },
  get selectedOptions() { return [{textContent: code}]; }
 };
 const pick = next => { combo.value = next; changed(); };
 const mark = to => {
  const options = $$('[role=option]', list);
  if (!options.length) return;
  at = (to + options.length) % options.length;
  options.forEach((option, i) => option.setAttribute('aria-selected', String(i === at)));
  field.setAttribute('aria-activedescendant', options[at].id);
  options[at].scrollIntoView({block: 'nearest'});
 };
 const open = term => {
  const needle = term.trim().toLowerCase();
  const found = ['', ...currencies].filter(each => !needle || each.toLowerCase().startsWith(needle) ||
   (each && currencyLabel(each).toLowerCase().includes(needle)));
  list.replaceChildren(...(found.length ? found.map(each => {
   const option = make('li', {id: list.id + '-' + (each || 'all'), textContent: currencyLabel(each)});
   option.setAttribute('role', 'option');
   option.onmousedown = e => e.preventDefault();
   option.onclick = () => pick(each);
   option.dataset.code = each;
   return option;
  }) : [make('li', {textContent: 'Ingen valuta passer.'})]));
  list.hidden = false;
  field.setAttribute('aria-expanded', 'true');
  mark(0);
 };
 field.onfocus = field.onclick = () => { field.select(); open(''); };
 field.oninput = e => { e.stopPropagation(); open(field.value); };
 field.onblur = close;
 field.onkeydown = e => {
  if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
   e.preventDefault();
   if (list.hidden) open(''); else mark(at + (e.key === 'ArrowDown' ? 1 : -1));
  } else if (e.key === 'Enter' && !list.hidden) {
   e.preventDefault();
   const option = $('[aria-selected=true]', list);
   if (option) pick(option.dataset.code);
  } else if (e.key === 'Escape' && !list.hidden) {
   e.preventDefault();
   close();
  }
 };
 close();
 return combo;
}

function filterBox(prefix, body, fields, unit = () => ' kr.') {
 const [term, flow, from, to, minimum, maximum, ...ticks] = fields;
 const toggle = $('#' + prefix + '-toggle'), summary = $('#' + prefix + '-summary');
 const box = {
  isOpen: () => toggle.getAttribute('aria-expanded') === 'true',
  open(open) {
   toggle.setAttribute('aria-expanded', String(open));
   $(body).hidden = !open;
   box.summarise();
  },
  summarise() {
   const active = [
    term.value.trim() && '”' + term.value.trim() + '”',
    flow?.value && flow.selectedOptions[0].textContent,
    from.value.trim() && 'fra ' + from.value.trim(),
    to.value.trim() && 'til ' + to.value.trim(),
    minimum.value.trim() && 'min. ' + minimum.value.trim() + unit(),
    maximum.value.trim() && 'maks. ' + maximum.value.trim() + unit(),
    ...ticks.map(tick => tick.checked && tick.parentElement.textContent.trim())
   ].filter(Boolean);
   summary.hidden = !active.length || box.isOpen();
   summary.textContent = active.length ? 'Filtre aktive: ' + active.join(' · ') : '';
  }
 };
 toggle.onclick = () => box.open(!box.isOpen());
 return box;
}

// A popup's filters read its list again from the server. Only the list is replaced, so typing goes on.
function narrow(dialog, path, filled) {
 let listing, currency;
 const read = async () => {
  listing?.abort();
  listing = new AbortController();
  const query = new URLSearchParams($$('.choose-filters [name]', dialog).map(field => [field.name, field.value]).filter(([, value]) => value));
  try {
   const response = await fetch(path() + '?' + query, {signal: listing.signal});
   const next = $('.found', new DOMParser().parseFromString(await response.text(), 'text/html'));
   if (!response.ok || !next || !$('.found', dialog)) return;
   $('.found', dialog).replaceWith(next);
   filled?.(next);
  } catch (error) { if (error.name !== 'AbortError') throw error; }
 };
 dialog.addEventListener('input', e => { if (e.target.closest('.choose-filters')) read(); });
 // Reset goes back to what the popup opened with. What is already chosen is not a filter and stays.
 dialog.addEventListener('click', e => {
  if (!e.target.closest('.filter-reset')) return;
  for (const field of $$('.choose-filters select', dialog))
   field.selectedIndex = Math.max(0, [...field.options].findIndex(option => option.defaultSelected));
  for (const field of $$('.choose-filters input:not([type=hidden]):not([role=combobox])', dialog)) field.value = field.defaultValue;
  if (currency && $('.combo', dialog)) currency.value = '';
  read();
 });
 // Called when the popup has new fields.
 return () => {
  const box = $('.choose-filters .combo', dialog);
  currency = box && currencyCombo(box, read);
 };
}

// Postings: the server filters, the page follows the fields while the owner types.
const filters = $('#filters');
if (filters) {
 let timer, request;
 const ticks = $$('.ticks input', filters);
 const box = filterBox('filter', '#filter-body', [...['#query', '#flow', '#fromDate', '#toDate', '#minimum', '#maximum'].map(id => $(id)), ...ticks]);
 // Ticks come in pairs that together would show nothing, so ticking one clears the other of the pair.
 ticks.forEach((tick, i) => tick.oninput = () => { if (tick.checked) ticks[i ^ 1].checked = false; });
 const show = async address => {
  request?.abort();
  request = new AbortController();
  try {
   const response = await fetch(address, {signal: request.signal});
   const next = new DOMParser().parseFromString(await response.text(), 'text/html');
   $('#results').replaceWith($('#results', next));
   $('#errors').replaceWith($('#errors', next));
   history.replaceState(null, '', address);
  } catch (error) { if (error.name !== 'AbortError') location.assign(address); }
 };
 // The pages of the list. The server cuts them; the list is read again with the page or the size asked for.
 const turnTo = async page => {
  const query = new URLSearchParams(location.search);
  if (page > 1) query.set('page', page); else query.delete('page');
  await show(location.pathname + (query.size ? '?' + query : ''));
 };
 const jump = async field => {
  const pages = Number($('#pager').dataset.pages), shown = Number(field.dataset.number), typed = field.value.trim();
  if (!/^\d+$/.test(typed)) { field.value = shown; announce('Skriv et sidetal fra 1 til ' + pages + '.'); return; }
  const to = Math.max(1, Math.min(Number(typed), pages));
  const said = (to === Number(typed) ? '' : 'Der er ' + pages + ' sider. ') + 'Side ' + to + ' af ' + pages + '.';
  if (to === shown) field.value = shown;
  else {
   field.dataset.number = field.value = to;
   await turnTo(to);
   $('#list-box').scrollIntoView();
   $('#pager .jump input')?.focus({preventScroll: true});
  }
  announce(said);
 };
 document.addEventListener('change', e => { if (e.target.matches('#pager .jump input')) jump(e.target); });
 document.addEventListener('keydown', e => {
  if (e.key !== 'Enter' || !e.target.matches('#pager .jump input')) return;
  e.preventDefault();
  jump(e.target);
 });
 document.addEventListener('focusin', e => { if (e.target.matches('#pager .jump input')) e.target.select(); });
 document.addEventListener('click', e => {
  const control = e.target.closest('#pager button');
  if (!control) return;
  const {page, size} = control.dataset;
  work(control, async () => {
   if (size) {
    document.cookie = 'alfred-page-size=' + size + '; Max-Age=31536000; Path=/konti; SameSite=Lax' + (location.protocol === 'https:' ? '; Secure' : '');
    await turnTo(1);
    $('#pager [aria-pressed=true]')?.focus();
   } else {
    await turnTo(Number(page));
    $('#list-box').scrollIntoView();
   }
  });
 });
 const load = () => {
  const query = new URLSearchParams([...new FormData(filters)].filter(([, value]) => value));
  box.summarise();
  return show(filters.getAttribute('action') + (query.size ? '?' + query : ''));
 };
 filters.oninput = () => { clearTimeout(timer); box.summarise(); timer = setTimeout(load, 250); };
 filters.onsubmit = e => { e.preventDefault(); clearTimeout(timer); load(); };
 $('#reset').onclick = e => {
  e.preventDefault();
  for (const field of $$('input,select', filters))
   if (field.type === 'checkbox') field.checked = false; else field.value = '';
  clearTimeout(timer);
  load();
 };

 // Coming back in the browser, the list stands where it was left.
 const button = id => $('#entries button[data-tx="' + id + '"]');
 const tag = (kind, id) => $('#entries button[data-' + kind + '="' + id + '"]');
 const focused = /^#(show-)?(tx|link)-(\d+)$/.exec(location.hash);
 if (focused && !focused[1]) tag(focused[2], focused[3])?.focus();
 // Brought to the middle, and it flashes.
 const flash = found => {
  const row = found.closest('li');
  found.focus({preventScroll: true});
  row.scrollIntoView({block: 'center'});
  row.classList.add('flash');
  setTimeout(() => row.classList.remove('flash'), 1800);
 };
 // Back from a receipt opened from a posting: the list stands as it was, with the posting's receipt tag in focus.
 if (location.hash === '#tilbage') {
  history.replaceState(null, '', location.pathname + location.search);
  let from = null;
  try { from = JSON.parse(sessionStorage.getItem('alfred.fromPosting')); sessionStorage.removeItem('alfred.fromPosting'); } catch {}
  if (from) addEventListener('load', () => setTimeout(() => {
   scrollTo(0, from.y);
   (tag('tx', from.tx) || $('#filter-toggle')).focus({preventScroll: true});
  }));
 }
 // Asked for from a receipt: the posting is brought to the middle and flashes. A reload does not do it again.
 if (focused?.[1]) addEventListener('load', () => setTimeout(() => {
  const found = tag(focused[2], focused[3]);
  history.replaceState(null, '', location.pathname + location.search + '#' + focused[2] + '-' + focused[3]);
  if (found) flash(found);
 }));

 // One dialog for all: a posting's receipt ('match'), its link ('link') and its category ('category').
 const dialog = $('#match-dialog');
 let current = null, kind = 'match';
 const open = async (id, what = 'match') => {
  const response = await fetch('/konti/postings/' + id + '/' + what);
  if (!response.ok) return;
  dialog.innerHTML = await response.text();
  [current, kind] = [id, what];
  fields();
  if (!dialog.open) dialog.showModal();
  $('.close, [data-cancel]', dialog).focus();
 };
 const addresses = {match: 'tx', link: 'link', category: 'category'};
 const fields = narrow(dialog, () => '/konti/postings/' + current + '/' + kind);
 const change = async (control, action, fields, said) => {
  const id = current;
  const result = await work(control, async () => {
   const answer = await send('/konti/postings/' + id + '/' + action, new URLSearchParams(fields));
   // The list is read again as it was, so the page and its filters stay.
   await show(location.pathname + location.search);
   // A new match, link or category closes the popup. A removed match or link leaves it open on what is free.
   if (!['match', 'link', 'category'].includes(action) || !answer.ok) await open(id, kind);
   return answer;
  });
  if (!result) return;
  if (result.ok) {
   if (['match', 'link', 'category'].includes(action)) dialog.close();
   announce(said);
  }
  else dialog.append(make('p', {className: 'line-error', textContent: result.text || failure}));
 };
 document.addEventListener('click', e => {
  const pick = e.target.closest('#entries button[data-tx], #entries button[data-link], #entries button[data-category]');
  if (!pick) return;
  const {tx, link, category} = pick.dataset;
  work(pick, () => open(category || link || tx, category ? 'category' : link ? 'link' : 'match'));
 });
 // The row may have left a filtered list by the time the popup closes.
 let leaving = false;
 dialog.addEventListener('close', () => {
  if (!leaving) (tag(addresses[kind], current) || $('#filter-toggle')).focus();
  leaving = false;
 });
 // What a tag or the comment icon holds, shown beside it while the pointer or the keyboard is on it. It takes no
 // clicks itself, and the button works as before.
 // It is only in the page while it shows.
 const tip = make('div', {id: 'tag-tip', className: 'note-pop'});
 tip.setAttribute('role', 'tooltip');
 let tipped = null;
 const holder = target => target.closest?.('#entries button[data-facts], #entries button[data-comment]');
 const hideTip = () => {
  tip.remove();
  tipped?.removeAttribute('aria-describedby');
  tipped = null;
 };
 // Above the tag where there is room, otherwise below it, and always inside the window.
 const placeTip = () => {
  if (!tipped) return;
  if (!tipped.isConnected) return hideTip();
  const at = tipped.getBoundingClientRect(), view = document.documentElement.clientWidth;
  const width = tip.offsetWidth, height = tip.offsetHeight;
  const left = Math.max(8, Math.min(at.left + at.width / 2 - width / 2, view - width - 8));
  const top = at.top - height - 8 >= 8 ? at.top - height - 8 : Math.min(at.bottom + 8, innerHeight - height - 8);
  tip.style.left = Math.round(left + scrollX) + 'px';
  tip.style.top = Math.round(top + scrollY) + 'px';
 };
 const showTip = button => {
  hideTip();
  // Not over the box the button itself has open.
  if (button.getAttribute('aria-expanded') === 'true') return;
  const {facts, comment} = button.dataset;
  tip.replaceChildren(facts
   ? make('dl', {}, ...JSON.parse(facts).flatMap(([name, value]) => [make('dt', {textContent: name}), make('dd', {textContent: value})]))
   : make('p', {textContent: comment}));
  tipped = button;
  button.setAttribute('aria-describedby', 'tag-tip');
  document.body.append(tip);
  placeTip();
 };
 document.addEventListener('pointerover', e => {
  const button = holder(e.target);
  if (button && button !== tipped && e.pointerType !== 'touch') showTip(button);
 });
 document.addEventListener('pointerout', e => { if (tipped && holder(e.target) === tipped && !tipped.contains(e.relatedTarget)) hideTip(); });
 // Focus given back after a popup closes by pointer shows nothing.
 document.addEventListener('focusin', e => {
  const button = holder(e.target);
  if (button && button.matches(':focus-visible')) showTip(button);
 });
 document.addEventListener('focusout', e => { if (e.target === tipped) hideTip(); });
 document.addEventListener('click', e => { if (holder(e.target)) hideTip(); });
 document.addEventListener('keydown', e => { if (e.key === 'Escape') hideTip(); });
 addEventListener('resize', placeTip);
 addEventListener('scroll', placeTip, {passive: true, capture: true});
 // The comment of a posting without a receipt, in a small box beside its icon.
 let pop = null;
 const closeNote = () => {
  if (!pop) return;
  const {box, id} = pop;
  pop = null;
  const inside = box.contains(document.activeElement);
  box.remove();
  tag('note', id)?.setAttribute('aria-expanded', 'false');
  if (inside) tag('note', id)?.focus();
 };
 // To the right of the icon where there is room, otherwise below it or above it, always on screen.
 const placeNote = () => {
  if (!pop) return;
  const {box, arrow} = pop, icon = tag('note', pop.id);
  if (!icon) return closeNote();
  const at = icon.getBoundingClientRect(), view = document.documentElement.clientWidth;
  const room = view - at.right - 20, side = room >= 240;
  const width = Math.min(300, side ? room : view - 16);
  box.style.width = width + 'px';
  const height = box.offsetHeight, x = at.left + at.width / 2, y = at.top + at.height / 2;
  const clamp = (value, low, high) => Math.max(low, Math.min(value, high));
  let left, top;
  if (side) {
   left = at.right + 12;
   top = clamp(y - 36, 8, innerHeight - height - 8);
   arrow.style.left = '';
   arrow.style.top = clamp(y - top - 7, 8, height - 22) + 'px';
   box.dataset.side = 'right';
  } else {
   const over = at.bottom + 10 + height > innerHeight - 8 && at.top - 10 - height >= 8;
   left = clamp(x - width / 2, 8, view - width - 8);
   top = over ? at.top - 10 - height : at.bottom + 10;
   arrow.style.top = '';
   arrow.style.left = clamp(x - left - 7, 8, width - 22) + 'px';
   box.dataset.side = over ? 'above' : 'below';
  }
  box.style.left = Math.round(left + scrollX) + 'px';
  box.style.top = Math.round(top + scrollY) + 'px';
 };
 const openNote = icon => {
  const id = icon.dataset.note;
  const arrow = make('span', {className: 'arrow'});
  const {receipt, revision} = icon.dataset;
  const area = make('textarea', {rows: 3, maxLength: receipt ? 10000 : 500, value: icon.dataset.comment || '', placeholder: 'Skriv en kommentar'});
  area.setAttribute('aria-label', 'Kommentar');
  const save = make('button', {type: 'button', textContent: 'Gem'});
  save.dataset.op = '';
  // Enter saves; Shift+Enter is a new line.
  area.onkeydown = e => {
   if (e.key !== 'Enter' || e.shiftKey || e.isComposing) return;
   e.preventDefault();
   if (!e.repeat && !running) save.click();
  };
  const box = make('dialog', {className: 'note-pop'}, arrow, area, make('div', {className: 'save-row'}, save));
  box.setAttribute('aria-label', 'Kommentar til ' + icon.dataset.text);
  save.onclick = async () => {
   const text = area.value.trim();
   const result = await work(save, async () => {
    const answer = await send('/konti/postings/' + id + '/comment', new URLSearchParams(receipt ? {comment: text, receipt, revision} : {comment: text}));
    if (answer.ok) await show(location.pathname + location.search);
    return answer;
   });
   if (!result) return;
   if (!result.ok) {
    $('.line-error', box)?.remove();
    box.append(make('p', {className: 'line-error', textContent: result.text || failure}));
    return placeNote();
   }
   closeNote();
   tag('note', id)?.focus();
   announce(text ? 'Kommentaren er gemt.' : 'Kommentaren er fjernet.');
  };
  box.addEventListener('focusout', e => {
   if (!running && e.relatedTarget && !box.contains(e.relatedTarget) && !e.relatedTarget.closest('.note')) closeNote();
  });
  // Showing a dialog scrolls to it, so it starts inside the view.
  box.style.left = scrollX + 'px';
  box.style.top = scrollY + 'px';
  document.body.append(box);
  box.show();
  icon.setAttribute('aria-expanded', 'true');
  pop = {box, id, arrow};
  placeNote();
  area.focus({preventScroll: true});
  area.setSelectionRange(area.value.length, area.value.length);
 };
 document.addEventListener('click', e => {
  const icon = e.target.closest('#entries button[data-note]');
  if (!icon || running) return;
  const same = pop?.id === icon.dataset.note;
  closeNote();
  if (!same) openNote(icon);
 });
 addEventListener('resize', placeNote);
 document.addEventListener('pointerdown', e => {
  if (pop && !running && !pop.box.contains(e.target) && !e.target.closest?.('#entries .note')) closeNote();
 }, true);
 document.addEventListener('keydown', e => {
  if (e.key !== 'Escape' || !pop || running) return;
  e.preventDefault();
  const id = pop.id;
  closeNote();
  tag('note', id)?.focus();
 });
 dialog.addEventListener('click', e => {
  // The receipt's page leads back to the postings as they are now: account, filters, page and scroll.
  if (e.target.closest('a[data-open]')) {
   try { sessionStorage.setItem('alfred.fromPosting', JSON.stringify({href: location.pathname + location.search, y: scrollY, tx: current})); } catch {}
   return;
  }
  const go = e.target.closest('a[data-go]');
  if (go) {
   // A line on the page being read is shown where it is. Otherwise the link loads the page that holds it.
   const found = tag('link', go.dataset.go);
   if (!found) return;
   e.preventDefault();
   leaving = true;
   dialog.close();
   flash(found);
   return;
  }
  // A row of the table is chosen as a whole.
  const control = e.target.closest('button') || e.target.closest('.choose tbody tr')?.querySelector('button');
  if (!control) return;
  if (control.classList.contains('close') || 'cancel' in control.dataset) { dialog.close(); return; }
  const {receipt, revision, other, turn, set} = control.dataset;
  if (turn) {
   turnPictures($$('.attached figure', dialog), $('.shot-nav span', dialog), Number(turn));
  } else if (kind === 'category') {
   e.preventDefault();
   if (set !== undefined) change(control, 'category', {category: set}, set ? 'Kategorien vælges automatisk igen.' : 'Kategorien er fjernet.');
   else {
    const chosen = $('select', dialog);
    if (!chosen.value || chosen.value === chosen.dataset.current) dialog.close();
    else change(control, 'category', {category: chosen.value}, 'Kategorien er gemt.');
   }
  } else if (kind === 'link') {
   if (control.classList.contains('unlink')) change(control, 'unlink', {}, 'Linket er fjernet.');
   else if (other) change(control, 'link', {other}, 'Linket er gemt.');
   else if (control.closest('tr.current')) dialog.close();
  } else if (control.classList.contains('unlink')) {
   change(control, 'unmatch', {receipt, revision}, 'Matchet er fjernet. Det bliver ikke matchet automatisk igen.');
  } else if (receipt) change(control, 'match', {receipt, revision}, 'Matchet er gemt.');
 });
}

// The receipt folder is saved as soon as it is chosen. Nothing else is started until the server has answered.
const folder = $('#folder');
if (folder && !folder.disabled) {
 let kept = folder.value;
 folder.onchange = async () => {
  const status = $('#folder-status');
  running = folder.disabled = true;
  status.textContent = 'Gemmer …';
  const result = await send('/kvitteringer/folder', new URLSearchParams({folder: folder.value}));
  running = folder.disabled = false;
  if (result.ok) {
   kept = folder.value;
   status.textContent = 'Mappevalget er gemt.';
  } else {
   folder.value = kept;
   status.textContent = result.text || failure;
  }
  folder.focus();
 };
}

// Receipt tabs: the last two of Økonomi. The other four are links to the account page, and so are these two when
// the receipts could not be fetched.
const tabs = $$('#econ-tabs [role=tab]');
if ($('#receipts') && tabs.length) {
 const select = index => {
  tabs.forEach((tab, i) => {
   tab.setAttribute('aria-selected', String(index === i));
   tab.tabIndex = index === i ? 0 : -1;
   if (i > 3) document.getElementById(tab.getAttribute('aria-controls')).hidden = index !== i;
  });
  $('h1').textContent = ['Kvitteringer', 'Uidentificerede billeder'][index - 4];
  document.title = 'Alfred · ' + $('h1').textContent;
  history.replaceState(null, '', tabs[index].getAttribute('href'));
 };
 tabs.forEach((tab, i) => {
  const here = tab.hasAttribute('aria-controls');
  if (here) tab.onclick = e => { e.preventDefault(); select(i); tab.focus(); };
  tab.onkeydown = e => {
   if (e.key === ' ') { e.preventDefault(); tab.click(); return; }
   const to = {ArrowRight: (i + 1) % tabs.length, ArrowLeft: (i + tabs.length - 1) % tabs.length, Home: 0, End: tabs.length - 1}[e.key];
   if (to === undefined) return;
   e.preventDefault();
   if (tabs[to].hasAttribute('aria-controls')) select(to);
   tabs[to].focus();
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

// Whether the page was reached by going back from a receipt or a picture.
const returned = location.hash === '#tilbage' || performance.getEntriesByType('navigation')[0]?.type === 'back_forward';
if (location.hash === '#tilbage') history.replaceState(null, '', location.pathname + location.search);
// What was done on the page just left is read aloud on this one.
try {
 const said = sessionStorage.getItem('alfred.said');
 sessionStorage.removeItem('alfred.said');
 if (said) announce(said);
} catch {}
// Receipt list filters.
const receiptFilters = $('#receipt-filters');
if (receiptFilters) {
 let rows = $$('#receipt-list tbody tr');
 const fields = $$('.ranges input:not(.native-date):not([role=combobox])', receiptFilters);
 const term = $('#receipt-term'), error = $('#receipt-error');
 const ticks = $$('.ticks input', receiptFilters);
 const currency = currencyCombo($('.combo', receiptFilters), () => filter());
 const box = filterBox('receipt', '#receipt-filter-body', [term, currency, ...fields, ...ticks], () => currency.value ? ' ' + currency.value : ' kr.');
 // Rows of one date share a colour, which changes at every new date among the rows shown.
 const band = () => {
  let previous, colored = false;
  for (const row of rows.filter(row => !row.hidden)) {
   if (row.dataset.day !== previous) { colored = !colored; previous = row.dataset.day; }
   row.classList.toggle('band', colored);
  }
 };
 const filter = () => {
  box.summarise();
  const [from, to, minimum, maximum] = fields;
  const min = amountBound(minimum, 0), max = amountBound(maximum, Infinity);
  const start = dateBound(from, -Infinity), end = dateBound(to, Infinity);
  error.textContent = Number.isNaN(start) || Number.isNaN(end) ? 'Angiv en gyldig dato, fx 19-12-2026.' :
   start > end ? 'Fra-datoen må ikke ligge efter til-datoen.' :
   Number.isNaN(min) || Number.isNaN(max) ? 'Brug beløb uden fortegn, fx 1.250,50.' :
   min > max ? 'Minimumsbeløbet må ikke overstige maksimumsbeløbet.' : '';
  const byDate = from.value.trim() || to.value.trim(), byAmount = minimum.value.trim() || maximum.value.trim();
  const needle = term.value.trim().toLowerCase();
  const [unmatched, unprocessed] = ticks.map(tick => tick.checked);
  let count = 0;
  for (const row of rows) {
   const date = row.dataset.date ? Date.parse(row.dataset.date) : NaN;
   const amount = row.dataset.amount ? Math.abs(Number(row.dataset.amount)) : NaN;
   row.hidden = !!error.textContent || !row.dataset.text.toLowerCase().includes(needle) ||
    (unmatched && 'matched' in row.dataset) || (unprocessed && 'done' in row.dataset) ||
    (currency.value && row.dataset.currency !== currency.value) ||
    (byDate && !(date >= start && date <= end)) || (byAmount && !(amount >= min && amount <= max));
   if (!row.hidden) count++;
  }
  band();
  storeChoices();
  $('#receipt-list').hidden = rows.length > 0 && !count;
  $('#receipt-result').textContent = error.textContent ? '' : count ?
   count + (count === 1 ? ' kvittering' : ' kvitteringer') : 'Ingen matchende kvitteringer.';
 };
 // Renaming a store: the choices are the names on the receipts the filters show, and only those are renamed.
 const storeForm = $('#store-rename'), storeFrom = $('#store-from'), storeTo = $('#store-to'), storeUpdate = $('#store-update');
 const shownAs = name => rows.filter(row => !row.hidden && row.dataset.store === name);
 const ready = () => {
  const name = storeTo.value.trim();
  storeUpdate.disabled = !storeFrom.value || !name || name === storeFrom.value;
 };
 function storeChoices() {
  const names = [...new Set(rows.filter(row => !row.hidden && row.dataset.store).map(row => row.dataset.store))]
   .sort((a, b) => a.localeCompare(b, 'da'));
  const chosen = storeFrom.value;
  storeFrom.replaceChildren(new Option('Vælg butik', ''), ...names.map(name => new Option(name, name)));
  storeFrom.value = names.includes(chosen) ? chosen : '';
  storeForm.hidden = !names.length;
  ready();
 }
 storeFrom.onchange = storeTo.oninput = ready;
 storeTo.onkeydown = e => { if (e.key === 'Enter') { e.preventDefault(); storeUpdate.click(); } };
 storeForm.onsubmit = e => e.preventDefault();
 storeUpdate.onclick = () => {
  const dialog = $('#picture-dialog'), from = storeFrom.value, to = storeTo.value.trim(), found = shownAs(from);
  const cancel = make('button', {type: 'button', textContent: 'Annuller', autofocus: true});
  cancel.onclick = () => dialog.close();
  const go = make('button', {type: 'button', className: 'primary', textContent: 'Omdøb'});
  go.dataset.op = '';
  go.onclick = async () => {
   const body = new URLSearchParams({from, to});
   for (const row of found) body.append('id', row.dataset.id);
   const answer = await work(go, () => send(storeForm.getAttribute('action'), body));
   if (!answer) return;
   dialog.close();
   if (!answer.ok) return announce(answer.text || failure);
   const fresh = $$('#receipt-list tbody tr', answer.page);
   $('#receipt-list tbody').replaceChildren(...fresh);
   rows = fresh;
   storeFrom.value = storeTo.value = '';
   filter();
   announce(found.length === 1 ? 'Kvitteringen er omdøbt.' : 'Kvitteringerne er omdøbt.');
  };
  dialog.replaceChildren(make('h2', {id: 'picture-title', textContent: 'Omdøb butik?'}),
   make('p', {textContent: 'Omdøb ' + found.length + (found.length === 1 ? ' kvittering' : ' kvitteringer') + ' fra "' + from + '" til "' + to + '"?'}),
   make('div', {className: 'row'}, cancel, go));
  dialog.showModal();
 };
 receiptFilters.oninput = filter;
 storeChoices();
 $('#receipt-reset').onclick = () => {
  for (const field of [term, ...fields]) field.value = '';
  currency.value = '';
  for (const tick of ticks) tick.checked = false;
  filter();
 };
 for (const row of rows) row.onclick = e => { if (!e.target.closest('a')) $('a', row).click(); };
 // Coming back from a receipt, the list is filtered and scrolled as it was left.
 const kept = 'alfred.receiptList', controls = [term, currency, ...fields, ...ticks];
 const state = control => control.type === 'checkbox' ? control.checked : control.value;
 addEventListener('pagehide', () => {
  try { sessionStorage.setItem(kept, JSON.stringify({values: controls.map(state), open: box.isOpen(), y: scrollY})); } catch {}
 });
 let left = null;
 // The pictures' tab keeps the filters too, so they are still there when the list is opened from it.
 const pictureTab = location.pathname === '/kvitteringer/uidentificerede';
 if (returned || pictureTab) {
  try { left = JSON.parse(sessionStorage.getItem(kept)); } catch {}
 }
 left?.values.forEach((value, i) => controls[i][controls[i].type === 'checkbox' ? 'checked' : 'value'] = value);
 box.open(!!left?.open);
 filter();
 if (left && !pictureTab) {
  scrollTo(0, left.y);
  addEventListener('load', () => scrollTo(0, left.y));
 }
}

// Unidentified pictures. Coming back, the list is scrolled as it was left, with the card in focus; an approved picture
// has left it, and the one that took its place gets the focus.
const inbox = $('#inbox');
if (inbox) {
 const kept = 'alfred.inbox', cards = $$('li', inbox);
 cards.forEach((card, at) => $$('a', card).forEach(link => link.addEventListener('click', () => {
  try { sessionStorage.setItem(kept, JSON.stringify({at, y: scrollY, files: card.dataset.files.split(' ')})); } catch {}
 })));
 let left = null;
 try { if (returned) left = JSON.parse(sessionStorage.getItem(kept)); } catch {}
 if (left) {
  const card = cards.find(item => item.dataset.files.split(' ').some(file => left.files.includes(file))) || cards[Math.min(left.at, cards.length - 1)];
  scrollTo(0, left.y);
  addEventListener('load', () => scrollTo(0, left.y));
  $('.preview-photo', card)?.focus({preventScroll: true});
 }
}

// Danish amounts, negative allowed: 1.250,50 or -10.
function parseAmount(raw) {
 const text = raw.trim().replace('−', '-');
 return /^-?(?:\d+|\d{1,3}(?:\.\d{3})+)(?:,\d{1,2})?$/.test(text) ? Number(text.replaceAll('.', '').replace(',', '.')) : NaN;
}
const format = value => value.toLocaleString('da-DK', {minimumFractionDigits: 2, maximumFractionDigits: 2});

// One receipt: what is typed, the lines and the match are drafts until Gem saves them all. Changes to the pictures
// take effect at once and leave the drafts as they are.
if ($('#receipt-view[data-home]') && new URLSearchParams(location.search).get('fra') === 'konti') {
 let from = null;
 try { from = JSON.parse(sessionStorage.getItem('alfred.fromPosting')); } catch {}
 // Only an address of the account pages is followed.
 if (from && /^\/konti(\/|$)/.test(from.href)) {
  const back = $('#receipt-back');
  back.textContent = '← Tilbage til posteringerne';
  back.href = from.href + '#tilbage';
 }
}
if ($('#receipt-view[data-home]')) {
 const view = () => $('#receipt-view');
 const form = () => $('#receipt-form');
 // Where the page belongs: the receipt, or one of the pictures not yet approved.
 let home = view().dataset.home;
 const draft = view().hasAttribute('data-draft');
 if (location.pathname !== home) history.replaceState(null, '', home + location.search);
 const matchDialog = $('#match-dialog'), pictureDialog = $('#picture-dialog'), unsaved = $('#unsaved');
 const names = ['merchant', 'date', 'total', 'currency', 'comment', 'match'];
 const rows = () => $$('tbody tr', $('table.lines', form()));
 const lineFields = ['line', 'text', 'note', 'quantity', 'price', 'amount'];
 const lineValues = row => lineFields.map(name => $('[name="' + name + '"]', row).value);
 const filled = () => rows().filter(row => lineValues(row).slice(1).some(value => value.trim()));
 const snapshot = () => !form() ? null : {
  fields: Object.fromEntries(names.map(name => [name, form().elements[name].value.trim()])),
  lines: JSON.stringify(filled().map(lineValues))
 };
 let saved = null, leaving = false;
 const changed = () => {
  const now = snapshot();
  return !!now && !!saved && (now.lines !== saved.lines || names.some(name => now.fields[name] !== saved.fields[name]));
 };

 // The sum of the lines, and what the receipt says when that is something else, in the currency the Valuta field
 // holds. An empty field is Danish kroner; a half typed code decides nothing yet.
 const total = () => {
  const cell = $('tfoot .amount', form());
  const code = form().elements.currency.value.trim().toUpperCase();
  if (!code || /^[A-Z]{3}$/.test(code)) cell.dataset.unit = !code || code === 'DKK' ? 'kr.' : code;
  const value = rows().reduce((all, row) => all + (parseAmount($('[name=amount]', row).value) || 0), 0);
  cell.replaceChildren(format(value) + ' ' + cell.dataset.unit);
  const stated = parseAmount(form().elements.total.value);
  if (Math.abs(value - stated) >= 0.005) cell.append(make('small', {textContent: 'Kvitteringen: ' + format(stated) + ' ' + cell.dataset.unit}));
  // What the bank booked stands beside the match of a receipt in another currency.
  tag();
 };
 const label = row => {
  const item = $('[name=text]', row).value.trim() || 'ny linje', remove = $('.remove', row);
  $('[name=text]', row).setAttribute('aria-label', 'Vare: ' + item);
  $('[name=note]', row).setAttribute('aria-label', 'Kommentar til ' + item);
  $('[name=amount]', row).setAttribute('aria-label', 'Beløb for ' + item);
  $('[name=quantity]', row).setAttribute('aria-label', 'Antal for ' + item);
  $('[name=price]', row).setAttribute('aria-label', 'Stk. pris for ' + item);
  remove.setAttribute('aria-label', remove.dataset.sure ? 'Fjern linjen ' + item + ' og dens kommentar' : 'Fjern linjen ' + item);
 };

 // The match tag shows the draft: an account, or that there is none, and whether that is saved.
 // A posting chosen from everything free is not among the page's own choices, so its row is kept.
 const picked = new Map();
 const offered = posting => $('#choose').content.querySelector('tr[data-posting="' + posting + '"]') || picked.get(posting);
 const tag = () => {
  const area = $('.tags', form());
  // Nothing is matched before approval.
  if (!area) return;
  const chosen = form().elements.match.value, before = form().elements['saved-match'].value;
  const pending = chosen !== before;
  const row = chosen && offered(chosen);
  const account = row ? row.dataset.account : '';
  const button = $('.tag', area);
  button.className = 'tag' + (pending ? ' pending' : chosen ? ' matched' : '');
  button.lastChild.textContent = (chosen ? account : pending ? 'Match fjernes' : '+ Match') + (pending ? ' · ikke gemt' : '');
  button.setAttribute('aria-label', (chosen ? 'Match med en postering på ' + account + '. Skift eller fjern' :
   pending ? 'Matchet fjernes' : 'Tilføj match med en bankpostering') + (pending ? '. Ikke gemt' : ''));
  $('a', area)?.remove();
  $('.booked', area)?.remove();
  const unit = $('tfoot .amount', form()).dataset.unit;
  if (row && unit !== 'kr.' && unit !== row.dataset.bankUnit)
   area.append(make('span', {className: 'booked', textContent: 'Bogført ' + row.dataset.booked}));
  if (chosen && !pending) area.append(make('a', {href: '/konti/postings/' + chosen, textContent: 'Gå til posteringen'}));
 };
 const choose = posting => {
  form().elements.match.value = posting;
  tag();
  matchDialog.close();
 };
 const wire = (table, current) => {
  for (const row of $$('tbody tr', table)) {
   const {posting} = row.dataset;
   const chosen = posting === current, pick = $('button', row), plain = row.cloneNode(true);
   if (chosen) {
    row.className = 'current';
    row.setAttribute('aria-current', 'true');
    $('.account', row).append(make('small', {textContent: '✓ Valgt'}));
   }
   pick.setAttribute('aria-label', (chosen ? 'Valgt: ' : 'Vælg ') + row.dataset.label);
   pick.onclick = () => {
    if (chosen) return matchDialog.close();
    picked.set(posting, plain);
    choose(posting);
   };
   row.onclick = e => { if (!e.target.closest('button')) pick.click(); };
  }
 };
 narrow(matchDialog, () => home + '/postings', found => wire(found, form().elements.match.value));
 // The receipt's side chooses among everything free; Gem on the page saves.
 const openChoices = async () => {
  const current = form().elements.match.value;
  const close = make('button', {type: 'button', textContent: 'Luk', autofocus: true});
  close.onclick = () => matchDialog.close();
  const all = make('div');
  matchDialog.className = 'wide';
  matchDialog.replaceChildren(make('div', {className: 'row'}, make('h2', {id: 'match-title', textContent: 'Vælg postering'}), close), all);
  if (current) {
   const remove = make('button', {type: 'button', className: 'unlink', textContent: 'Fjern match'});
   remove.onclick = () => choose('');
   matchDialog.append(make('p', {}, remove));
  }
  matchDialog.showModal();
  const response = await fetch(home + '/postings' + (current ? '?current=' + current : ''));
  if (!response.ok) return all.append(make('p', {className: 'line-error', textContent: failure}));
  all.replaceWith(...new DOMParser().parseFromString(await response.text(), 'text/html').body.children);
  wire($('.found', matchDialog), current);
 };
 matchDialog.addEventListener('close', () => $('.tag', view())?.focus());

 // Every value that cannot be used is marked, says why and has focus. Nothing is saved while one is wrong.
 const valid = (focus = true) => {
  const [values, lines] = $$('.line-error', form());
  $$('[aria-invalid]', form()).forEach(field => field.removeAttribute('aria-invalid'));
  const {date, total, currency} = form().elements;
  const day = dateBound(date, 0);
  const wrong = [[date, Number.isNaN(day)], [total, !!total.value.trim() && Number.isNaN(parseAmount(total.value))],
   [currency, !!currency.value.trim() && !/^[a-z]{3}$/i.test(currency.value.trim())]];
  const messages = ['Skriv datoen som dd-mm-åååå, fx 17-12-2026.', 'Skriv totalen som et beløb, fx 119,90 eller -10,00.',
   'Skriv valutaen som tre bogstaver, fx DKK eller EUR.'];
  for (const [field, bad] of wrong) if (bad) field.setAttribute('aria-invalid', 'true');
  values.textContent = messages.filter((_, i) => wrong[i][1]).join(' ');
  const badLines = [], said = new Set();
  const needed = 'Udfyld vare og beløb, fx 24,50 eller -10,00.';
  const wrongLine = (field, message) => { badLines.push(field); said.add(message); };
  for (const row of filled()) {
   const quantity = $('[name=quantity]', row), price = $('[name=price]', row);
   if (quantity.value.trim() && !(/^\d{1,9}(,\d{1,3})?$/.test(quantity.value.trim()) && Number(quantity.value.trim().replace(',', '.')) > 0))
    wrongLine(quantity, 'Antal skal være et tal over 0, fx 2 eller 0,452.');
   if (price.value.trim() && Number.isNaN(parseAmount(price.value))) wrongLine(price, 'Stk. pris skal være et beløb, fx 24,50.');
   const text = $('[name=text]', row), amount = $('[name=amount]', row);
   if (!text.value.trim()) wrongLine(text, needed);
   if (!(amount.hasAttribute('data-unread') && !amount.value.trim()) && Number.isNaN(parseAmount(amount.value))) wrongLine(amount, needed);
  }
  for (const field of badLines) field.setAttribute('aria-invalid', 'true');
  lines.textContent = [...said].join(' ');
  const first = $('[aria-invalid]', form());
  if (focus) first?.focus();
  return !first;
 };

 // What the page holds now, and where the owner is typing. An answer replaces the page, so both are carried over.
 const typedNow = () => ({
  fields: Object.fromEntries(names.map(name => [name, form().elements[name].value])),
  rows: rows().map(row => ({row, values: lineValues(row)}))
 });
 const typing = () => {
  const field = document.activeElement;
  return field?.name && form()?.contains(field) ? {name: field.name, row: field.closest('table.lines tbody tr'),
   at: $$('[name="' + field.name + '"]', form()).indexOf(field), from: field.selectionStart, to: field.selectionEnd} : null;
 };
 const resume = (was, field) => {
  if (!field) return false;
  field.focus({preventScroll: true});
  field.setSelectionRange(was.from, was.to);
  return true;
 };
 // After a save: what differs from what was sent was typed since. The lines sent come back in the same order; a line
 // that was still empty was not sent, so it is moved over as it is.
 const carry = (sent, now, was) => {
  for (const name of names) if (now.fields[name] !== sent.fields[name]) form().elements[name].value = now.fields[name];
  const fresh = rows(), places = new Map();
  let next = 0;
  for (const [i, {row, values}] of sent.rows.entries()) {
   const latest = now.rows[i].values;
   if (values.slice(1).some(value => value.trim())) {
    const place = fresh[next++];
    for (const [at, name] of lineFields.entries())
     if (latest[at] !== values[at]) $('[name="' + name + '"]', place).value = latest[at];
    label(place);
    places.set(row, place);
   } else if (latest.slice(1).some(value => value.trim()) || was?.row === row) {
    $('table.lines tbody', form()).append(row);
    places.set(row, row);
   }
  }
  tag();
  if (!was) return;
  const place = places.get(was.row);
  resume(was, was.row ? place && $('[name="' + was.name + '"]', place) : form().elements[was.name]);
 };

 // Of several pictures one shows. A new page keeps the one shown, or shows the first that was added.
 const shots = (root = view()) => $$('.shots figure', root);
 const shown = () => shots().find(figure => !figure.hidden)?.dataset.file;
 const show = file => {
  const all = shots();
  if (!all.length) return;
  const at = Math.max(0, all.findIndex(figure => figure.dataset.file === file));
  all.forEach((figure, i) => figure.hidden = i !== at);
  $('.picture-frame', all[at]).scrollTop = 0;
  $('.shot-nav span', view()).textContent = (at + 1) + ' af ' + all.length;
 };
 const turn = step => turnPictures(shots(), $('.shot-nav span', view()), step);

 // The page the server answers with replaces this one. Back stays where it led.
 const redraw = (page, sent) => {
  const next = $('#receipt-view', page);
  if (!next) { location.assign('/kvitteringer'); return false; }
  // The script reads the result aloud itself, so the server's copy is left empty.
  $$('p.sr-only[role=status]', next).forEach(note => note.textContent = '');
  const back = $('#receipt-back'), y = scrollY, now = sent && typedNow(), was = sent && typing();
  $('#receipt-back', next).replaceWith(back.cloneNode(true));
  const file = shown(), before = shots().map(figure => figure.dataset.file);
  // A single picture stands alone, so the one added to it is the first that was not there.
  const added = (before.length ? shots(next).find(figure => !before.includes(figure.dataset.file)) : shots(next)[1])?.dataset.file;
  view().replaceWith(next);
  home = next.dataset.home;
  if (location.pathname !== home) history.replaceState(null, '', home + location.search);
  show(added || file);
  saved = snapshot();
  scrollTo(0, y);
  if (sent) carry(sent, now, was);
  prepare();
  return true;
 };
 // The spinner stays until everything on the page is saved, also what is typed while it spins.
 const save = async control => {
  if (running || !valid()) return false;
  let done = busy(control);
  try {
   do {
    const sent = typedNow();
    const answer = await send(home + '/save', new URLSearchParams(new FormData(form())));
    if (!answer.ok) {
     $$('.line-error', form())[0].textContent = answer.text || failure;
     return false;
    }
    if (!redraw(answer.page, sent)) return false;
    // The new page has its own Gem button.
    if (!control.isConnected) {
     done();
     control = $('.save', view());
     done = busy(control);
    }
    // What cannot be saved yet is marked and stays, without taking the owner away from the field.
    if (changed() && !valid(false)) return false;
   } while (changed());
  } finally { done(); }
  if (!typing()) $('.save', view())?.focus({preventScroll: true});
  announce('Gemt');
  return true;
 };
 // A save that succeeds leaves the page the way the back link does, and is said there.
 const leaveFor = (address, said) => {
  leaving = true;
  try { sessionStorage.setItem('alfred.said', said); } catch {}
  location.assign(address);
 };
 // "Gem og godkend kvittering". Only a date and a total are required, which is said when it is pressed without them.
 const approve = async control => {
  if (running || !valid()) return;
  const {date, total} = form().elements;
  const empty = [['dato', 'datoen', date], ['total', 'totalen', total]].filter(([, , field]) => !field.value.trim());
  if (empty.length) {
   $('.needed', form()).textContent = 'Udfyld ' + (empty.length > 1 ? 'dato og total' : empty[0][1]) + ' for at godkende.';
   empty[0][2].focus();
   return;
  }
  const done = busy(control);
  const answer = await send(home + '/approve', new URLSearchParams(new FormData(form())));
  if (!answer.ok) {
   done();
   $$('.line-error', form())[0].textContent = answer.text || failure;
   return;
  }
  leaveFor($('#receipt-back').href, 'Kvitteringen er godkendt.');
 };
 // A change to the pictures keeps what is typed and not yet saved; the rest follows the server.
 const pictures = async (control, action, body, focus, said) => {
  const answer = await work(control, () => send(action, body));
  if (!answer) return;
  pictureDialog.close();
  if (!answer.page) { location.reload(); return; }
  // Read after the answer, so what was typed while it was on its way is kept too.
  const old = saved, draft = changed() ? typedNow() : null, was = typing();
  const lines = draft && snapshot().lines !== old.lines ? $('table.lines tbody', form()) : null;
  if (!redraw(answer.page)) return;
  if (draft && form()) {
   for (const name of names) if (draft.fields[name].trim() !== old.fields[name]) form().elements[name].value = draft.fields[name];
   if (lines) $('table.lines tbody', form()).replaceWith(lines);
   total();
   tag();
  }
  if (!(was && form() && resume(was, $$('[name="' + was.name + '"]', form())[was.at])))
   ($('[data-focus="' + focus + '"]', view()) || $('.add-picture', view()))?.focus({preventScroll: true});
  if (answer.ok) announce(said);
 };
 const confirmPictures = (title, text, label, run) => {
  const cancel = make('button', {type: 'button', textContent: 'Annuller', autofocus: true});
  cancel.onclick = () => pictureDialog.close();
  const go = make('button', {type: 'button', className: 'danger', textContent: label});
  go.dataset.op = '';
  go.onclick = () => run(go);
  pictureDialog.replaceChildren(make('h2', {id: 'picture-title', textContent: title}), make('p', {textContent: text}),
   make('div', {className: 'row'}, cancel, go));
  pictureDialog.showModal();
 };
 const templateForm = name => $('#' + name).content.querySelector('form').cloneNode(true);
 const take = control => {
  const {take: image, name} = control.dataset;
  confirmPictures('Tag ' + name + ' ud af kvitteringen?', 'Billedet lægges tilbage under Uidentificerede billeder.'
   + (pictureDialog.dataset.edited === 'yes' ? ' Oplysninger, kommentarer og match på kvitteringen ændres ikke.' : ''), 'Tag ud', go => {
   const body = templateForm('take-form');
   body.elements.image.value = image;
   pictures(go, body.getAttribute('action'), new URLSearchParams(new FormData(body)), 'add', 'Billedet er taget ud.');
  });
 };
 // Pictures not yet approved. Their files are moved to "Slettet" in Drive; a refusal keeps everything.
 const remove = control => {
  const many = $$('#receipt-view figure[data-file]').length;
  confirmPictures('Slet kvitteringen?', (many > 1 ? 'Alle ' + many + ' billeder flyttes' : 'Billedet flyttes')
   + ' til mappen "Slettet" i Google Drev. Det, du har skrevet på kvitteringen, slettes for altid.', 'Slet', async go => {
   const body = templateForm('delete-form');
   const answer = await work(go, () => send(body.getAttribute('action'), new URLSearchParams(new FormData(body))));
   if (!answer) return;
   if (!answer.ok) {
    pictureDialog.close();
    control.parentElement.querySelector(':scope>.notice')?.remove();
    control.before(make('p', {className: 'notice', role: 'alert', textContent: answer.text || failure}));
    return;
   }
   leaveFor($('#receipt-back').href, 'Kvitteringen er slettet.');
  });
 };
 const dissolve = () => confirmPictures('Opløs kvitteringen?',
  'Kvitteringen slettes, og billederne lægges tilbage under Uidentificerede billeder. Rettelser, varelinjer, kommentarer og match slettes for altid og kan ikke gendannes. Samler du billederne igen, læses de forfra.',
  'Opløs kvitteringen', async go => {
   const body = templateForm('dissolve-form');
   const answer = await work(go, () => send(body.getAttribute('action'), new URLSearchParams(new FormData(body))));
   if (!answer) return;
   if (!answer.ok) { pictureDialog.close(); redraw(answer.page); return; }
   leaving = true;
   location.assign('/kvitteringer/uidentificerede?done=dissolved');
  });
 // The order of selection is the order the pictures are added in.
 const add = () => {
  const body = templateForm('add-form');
  let picked = [];
  const cancel = make('button', {type: 'button', textContent: 'Annuller', autofocus: true});
  cancel.onclick = () => pictureDialog.close();
  const go = make('button', {type: 'button', className: 'primary', textContent: 'Tilføj (0)', disabled: true});
  go.dataset.op = '';
  go.onclick = () => {
   const fields = new URLSearchParams({revision: body.elements.revision.value});
   for (const box of picked) fields.append('image', box.value);
   pictures(go, body.getAttribute('action'), fields, 'add', picked.length === 1 ? 'Billedet er tilføjet.' : 'Billederne er tilføjet.');
  };
  const tiles = $$('input[type=checkbox]', body);
  for (const tick of tiles) tick.onchange = () => {
   picked = tick.checked ? [...picked, tick] : picked.filter(item => item !== tick);
   go.disabled = !picked.length;
   go.textContent = 'Tilføj (' + picked.length + ')';
  };
  body.onsubmit = e => e.preventDefault();
  pictureDialog.replaceChildren(make('h2', {id: 'picture-title', textContent: 'Tilføj billeder til kvitteringen'}), body,
   make('div', {className: 'row'}, cancel, ...(tiles.length ? [go] : [])));
  pictureDialog.showModal();
 };

 // Every way out of a receipt asks before typed changes are lost.
 let target = null;
 const [stay, discard, keep] = $$('button', unsaved);
 stay.onclick = () => unsaved.close();
 discard.onclick = () => { unsaved.close(); leaving = true; location.assign(target); };
 if (keep) keep.onclick = async () => {
  if (!valid()) { unsaved.close(); valid(); return; }
  const done = await save(keep);
  unsaved.close();
  if (done && !changed()) { leaving = true; location.assign(target); }
 };
 document.addEventListener('click', e => {
  const link = e.target.closest('a[href]');
  if (!link || link.closest('[data-src]') || e.ctrlKey || e.metaKey || e.shiftKey || !changed()) return;
  e.preventDefault();
  target = link.href;
  unsaved.showModal();
 });
 addEventListener('beforeunload', e => { if (!leaving && changed()) e.preventDefault(); });

 document.addEventListener('click', e => {
  const control = e.target.closest('#receipt-view button');
  if (!control) return;
  if (control.classList.contains('tag')) openChoices();
  else if (control.dataset.turn) turn(Number(control.dataset.turn));
  else if (control.dataset.take) take(control);
  else if (control.hasAttribute('data-dissolve')) dissolve();
  else if (control.hasAttribute('data-delete')) remove(control);
  else if (control.classList.contains('add-picture')) add();
  else if (control.classList.contains('add-line')) {
   const row = $('#new-line').content.querySelector('tr').cloneNode(true);
   $('table.lines tbody', form()).append(row);
   $('[name=text]', row).focus();
  } else if (control.classList.contains('remove')) {
   const row = control.closest('tr');
   // A line with a comment takes a second click.
   if ($('[name=note]', row).value.trim() && !control.dataset.sure) {
    control.dataset.sure = '1';
    control.textContent = 'Fjern med kommentar?';
    label(row);
    return;
   }
   const at = rows().indexOf(row);
   row.remove();
   total();
   (rows()[at] ? $('[name=text]', rows()[at]) : $('.add-line', form())).focus();
  }
 });
 document.addEventListener('focusout', e => {
  const remove = e.target.closest?.('.remove[data-sure]');
  if (!remove) return;
  delete remove.dataset.sure;
  remove.textContent = '×';
  label(remove.closest('tr'));
 });
 document.addEventListener('input', e => {
  if (!e.target.closest('#receipt-form')) return;
  e.target.removeAttribute('aria-invalid');
  const row = e.target.closest('table.lines tbody tr');
  if (row) label(row);
  $$('.line-error, .needed', form()).forEach(error => error.textContent = '');
  total();
 });
 document.addEventListener('submit', e => {
  if (!e.target.closest('#receipt-view')) return;
  e.preventDefault();
  if (e.target.id === 'receipt-form') {
   const button = $('.save', e.target);
   if (draft) approve(button);
   else save(button).then(done => { if (done && !changed()) leaveFor($('#receipt-back').href, 'Gemt'); });
   return;
  }
  // Moving a picture earlier or later.
  const [focus, step] = e.submitter.dataset.focus.split(':');
  pictures(e.submitter, e.target.getAttribute('action'), new URLSearchParams(new FormData(e.target)), focus + ':' + step, 'Rækkefølgen er ændret.');
 }, true);
 function prepare() { if (form()) total(); }
 saved = snapshot();
 prepare();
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

// Indstillinger: one panel at a time, each with its own address, #indstillinger-<item>. The older addresses of a panel still open it.
(()=>{
const menuNav=document.querySelector('#settings-menu');
if(!menuNav)return;
const settingsPanels={'google-drev':'#settings','google-kalender':'#calendar-settings',bank:'#bank-settings',aula:'#aula-settings',generelt:'#general-settings'};
const menuLink=name=>menuNav.querySelector('[href="#indstillinger-'+name+'"]');
const menuSection=id=>menuNav.querySelector('[data-section="'+id+'"]');
const menuTitle=id=>menuSection(id).querySelector('h2').textContent;
const alphabetical=(()=>{
 const compare=new Intl.Collator('da').compare;
 const sections=[...menuNav.querySelectorAll('[data-section]')].map(group=>group.dataset.section)
  .sort((a,b)=>(b==='general')-(a==='general')||compare(menuTitle(a),menuTitle(b)));
 const items=Object.fromEntries(sections.map(id=>[id,[...menuSection(id).querySelectorAll('a')]
  .sort((a,b)=>compare(a.textContent,b.textContent)).map(link=>link.hash.slice('#indstillinger-'.length))]));
 return {sections,items};
})();
const menuOrder=(()=>{
 let saved;
 try{saved=JSON.parse(menuNav.dataset.saved)}catch{}
 // What is stored is kept as far as it still fits; anything missing follows alphabetically.
 const complete=(stored,all)=>{
  const known=Array.isArray(stored)?[...new Set(stored)].filter(id=>all.includes(id)):[];
  return [...known,...all.filter(id=>!known.includes(id))];
 };
 return {mode:saved?.mode==='custom'?'custom':'alphabetical',sections:complete(saved?.sections,alphabetical.sections),
  items:Object.fromEntries(alphabetical.sections.map(id=>[id,complete(saved?.items?.[id],alphabetical.items[id])]))};
})();
function applyMenuOrder(){
 const view=menuOrder.mode==='custom'?menuOrder:alphabetical;
 for(const id of view.sections){
  const group=menuSection(id);
  group.append(...view.items[id].map(menuLink));
  menuNav.append(group);
 }
}
// Saved one after the other, so the last choice is the one kept.
let menuSaving=Promise.resolve();
function saveMenuOrder(){
 const body=JSON.stringify(menuOrder);
 menuSaving=menuSaving.then(async()=>{
  const answer=await fetch('/indstillinger/menu',{method:'POST',headers:{'Content-Type':'application/json'},body});
  if(!answer.ok)throw new Error();
 }).catch(()=>{document.querySelector('#menu-moved').textContent='Rækkefølgen kunne ikke gemmes.'});
}
const firstSettingsItem=()=>menuNav.querySelector('a').hash.slice('#indstillinger-'.length);
// section is empty for the row that moves a whole section.
function moveInMenu(section,id,step){
 const list=section?menuOrder.items[section]:menuOrder.sections;
 const from=list.indexOf(id),to=from+step;
 [list[from],list[to]]=[list[to],list[from]];
 saveMenuOrder();applyMenuOrder();drawMenuOrder();
 // Focus stays with the row, on the other button once it is at an end.
 const buttons=[...document.querySelector('[data-row="'+section+'/'+id+'"]').querySelectorAll('button')];
 const same=buttons[step<0?0:1];
 (same.disabled?buttons[step<0?1:0]:same).focus();
 document.querySelector('#menu-moved').textContent=(section?menuLink(id).textContent:menuTitle(id))+' er nu nr. '+(to+1)+' af '+list.length+'.';
}
function drawMenuOrder(){
 const box=document.querySelector('#menu-arrange');
 box.hidden=menuOrder.mode!=='custom';
 const element=(tag,...content)=>{const made=document.createElement(tag);made.append(...content);return made};
 const row=(section,id,index,length)=>{
  const name=section?menuLink(id).textContent:menuTitle(id);
  const line=element('div',element('span',name));
  line.className='menu-row';
  line.dataset.row=section+'/'+id;
  for(const [step,arrow,way] of [[-1,'↑','op'],[1,'↓','ned']]){
   const button=element('button',arrow);
   button.type='button';
   button.setAttribute('aria-label','Flyt '+(section?'':'afsnittet ')+name+' '+way);
   button.disabled=index+step<0||index+step>=length;
   button.onclick=()=>moveInMenu(section,id,step);
   line.append(button);
  }
  return line;
 };
 box.replaceChildren(element('ol',...menuOrder.sections.map((id,index)=>element('li',row('',id,index,menuOrder.sections.length),
  element('ol',...menuOrder.items[id].map((name,at)=>element('li',row(id,name,at,menuOrder.items[id].length))))))));
}
for(const radio of document.querySelectorAll('#menu-order input')){
 radio.checked=radio.value===menuOrder.mode;
 radio.onchange=()=>{menuOrder.mode=radio.value;saveMenuOrder();applyMenuOrder();drawMenuOrder()};
}
applyMenuOrder();
drawMenuOrder();
function openSettingsAddress(){
 const hash=location.hash.slice(1);
 const named=Object.keys(settingsPanels).find(name=>hash==='indstillinger-'+name||'#'+hash===settingsPanels[name]);
 const item=named||firstSettingsItem();
 for(const [name,selector] of Object.entries(settingsPanels)){
  const panel=document.querySelector(selector);
  if(panel)panel.hidden=name!==item;
  name===item?menuLink(name).setAttribute('aria-current','page'):menuLink(name).removeAttribute('aria-current');
 }
 if(!named)history.replaceState(null,'','#indstillinger-'+item);
}
addEventListener('hashchange',openSettingsAddress);
openSettingsAddress();
})();
