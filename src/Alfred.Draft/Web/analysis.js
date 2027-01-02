
// The Analyse tab, as in the mockup: calendar periods, the previous period, and group, category and expense.
(() => {
const root = $('#analysis');
if (!root) return;
const bank = $('#bank'), tabs = $$('#econ-tabs [role=tab]'), sync = $('#sync');
const DAY = 86400000, none = 'Ikke kategoriseret';
const utc = (y, m, d) => Date.UTC(y, m, d), parts = t => { const d = new Date(t); return [d.getUTCFullYear(), d.getUTCMonth(), d.getUTCDate()]; };
// Weeks run from Monday to Sunday.
const periods = [['today', 'I dag'], ['yesterday', 'I går'], ['week', 'Denne uge'], ['lastweek', 'Sidste uge'], ['month', 'Denne måned'],
 ['lastmonth', 'Sidste måned'], ['year', 'I år'], ['lastyear', 'Sidste år'], ['custom', 'Vælg datoer']];
// The same day in another month, at most the last one there.
const sameDay = (y, m, d) => utc(y, m, Math.min(d, new Date(utc(y, m + 1, 0)).getUTCDate()));
function resolve(key, today, custom) {
 const [y, m, d] = parts(today), monday = today - ((new Date(today).getUTCDay() + 6) % 7) * DAY;
 const range = (from, to, prevFrom, prevTo) => ({from, to, prevFrom, prevTo});
 switch (key) {
  case 'today': return range(today, today, today - DAY, today - DAY);
  case 'yesterday': return range(today - DAY, today - DAY, today - 2 * DAY, today - 2 * DAY);
  case 'week': return range(monday, today, monday - 7 * DAY, today - 7 * DAY);
  case 'lastweek': return range(monday - 7 * DAY, monday - DAY, monday - 14 * DAY, monday - 8 * DAY);
  case 'month': return range(utc(y, m, 1), today, utc(y, m - 1, 1), sameDay(y, m - 1, d));
  case 'lastmonth': return range(utc(y, m - 1, 1), utc(y, m, 0), utc(y, m - 2, 1), utc(y, m - 1, 0));
  case 'year': return range(utc(y, 0, 1), today, utc(y - 1, 0, 1), sameDay(y - 1, m, d));
  case 'lastyear': return range(utc(y - 1, 0, 1), utc(y - 1, 11, 31), utc(y - 2, 0, 1), utc(y - 2, 11, 31));
  default: { const length = custom.to - custom.from + DAY; return range(custom.from, custom.to, custom.from - length, custom.from - DAY); }
 }
}
const text = (t, options) => new Intl.DateTimeFormat('da-DK', {timeZone: 'UTC', ...options}).format(t);
const short = t => text(t, {weekday: 'short', day: 'numeric', month: 'short'}).replace(/^./, c => c.toUpperCase());
const span = (from, to) => (from === to ? short(from) : short(from) + (parts(from)[0] === parts(to)[0] ? '' : ' ' + parts(from)[0]) + ' – ' + short(to)) + ' ' + parts(to)[0];
const signed = value => (value < 0 ? '−' : '') + format(Math.abs(value));
const kr = value => signed(Math.round(value * 100) / 100) + ' kr.';

let data = null, today = 0, request = 0;
let period = 'month', openGroup = null, openCategory = null, limit = 20;
const result = $('#analysis-result'), alert = $('[role=alert]', root), dialog = $('#analysis-dialog');
const periodBar = $('.periods', root), custom = $('.custom', root);
for (const [key, label] of periods) {
 const button = make('button', {type: 'button', textContent: label});
 button.dataset.period = key;
 button.onclick = () => { period = key; limit = 20; draw(); };
 periodBar.append(button);
}

const names = () => new Map(data.groups.flatMap(group => group.categories.map(category => [category.id, category.name])));
const groupOf = category => data.groups.find(group => group.categories.some(c => c.name === category))?.name || none;

async function load() {
 const mine = ++request;
 if (!data) result.replaceChildren(make('small', {className: 'note'}, 'Henter forbruget …'));
 result.setAttribute('aria-busy', 'true');
 let next = null;
 try {
  const response = await fetch('/konti/analyse/data');
  if (response.ok) next = await response.json();
 } catch {}
 if (mine !== request) return false;
 result.setAttribute('aria-busy', 'false');
 if (!next) {
  data = null;
  const again = make('button', {type: 'button', className: 'more', textContent: 'Prøv igen'});
  again.onclick = () => work(again, load);
  result.replaceChildren(make('div', {className: 'ledger'}, make('p', {textContent: 'Forbruget kunne ikke hentes.'}), again));
  return false;
 }
 data = next;
 today = Date.parse(data.today);
 const category = names();
 data.expenses = data.expenses.map(e => ({...e, date: Date.parse(e.date),
  parts: e.parts.map(part => ({...part, category: category.get(part.category) || none}))}));
 draw();
 return true;
}

function readCustom() {
 const from = dateBound($('#analysis-from'), NaN), to = dateBound($('#analysis-to'), NaN);
 const empty = !$('#analysis-from').value || !$('#analysis-to').value;
 alert.textContent = empty ? 'Udfyld begge datoer.' : Number.isNaN(from) || Number.isNaN(to) ? 'Angiv en gyldig dato, fx 19-12-2026.'
  : from > to ? 'Fra-datoen må ikke ligge efter til-datoen.' : '';
 return alert.textContent ? null : {from, to};
}
// One row per expense, or per item line of its receipt.
const rows = (from, to) => data.expenses.filter(e => e.date >= from && e.date <= Math.min(to, today))
 .flatMap(expense => expense.parts.map(part => ({expense, part, category: part.category, amount: part.amount})));
const sum = list => list.reduce((total, row) => total + row.amount, 0);
function change(now, before) {
 const difference = Math.round(now - before);
 if (!difference) return 'Uændret';
 return (difference > 0 ? '▲ ' : '▼ ') + format(Math.abs(difference)).replace(/,00$/, '') + ' kr.'
  + (before > 0 ? ' (' + Math.round(Math.abs(difference) / before * 100) + ' %)' : '') + (difference > 0 ? ' mere' : ' mindre');
}
function line(label, note, now, before, max, expanded, toggle) {
 const button = make('button', {type: 'button', className: 'line'});
 button.setAttribute('aria-expanded', String(expanded));
 const width = value => Math.max(0, value) / max * 100 + '%';
 const current = make('i'), previous = make('i');
 current.style.width = width(now);
 previous.style.width = width(before);
 const bars = make('span', {className: 'bar'}, current, previous);
 bars.setAttribute('aria-hidden', 'true');
 button.append(make('span', {className: 'name'}, label, make('small', {}, note)), make('span', {className: 'value'}, kr(now), make('small', {}, change(now, before))), bars);
 button.title = 'Valgte periode ' + kr(now) + ' · forrige ' + kr(before);
 button.onclick = toggle;
 return button;
}
function chart(list, from, to) {
 const last = Math.min(to, today), days = Math.round((last - from) / DAY) + 1;
 if (days < 2) return null;
 const starts = [];
 if (days <= 31) for (let t = from; t <= last; t += DAY) starts.push(t);
 else if (days <= 92) for (let t = from; t <= last; t += 7 * DAY - ((new Date(t).getUTCDay() + 6) % 7) * DAY) starts.push(t);
 else for (let t = from; t <= last; t = utc(parts(t)[0], parts(t)[1] + 1, 1)) starts.push(t);
 const unit = days <= 31 ? 'dag' : days <= 92 ? 'uge' : 'måned';
 const values = starts.map((start, i) => sum(list.filter(row => row.expense.date >= start && row.expense.date < (starts[i + 1] ?? last + DAY))));
 const max = Math.max(1, ...values);
 const label = start => unit === 'dag' ? text(start, {day: 'numeric', month: 'short'}) : unit === 'uge' ? 'uge fra ' + text(start, {day: 'numeric', month: 'short'}) : text(start, {month: 'long', year: 'numeric'});
 const columns = make('div', {className: 'chart'}, make('small', {className: 'chart-max'}, 'Højeste ' + unit + ': ' + kr(Math.max(...values))));
 const readout = make('small', {}, 'Tryk på en søjle for beløbet.');
 readout.setAttribute('role', 'status');
 starts.forEach((start, i) => {
  const bar = make('i');
  bar.style.height = Math.max(0, values[i]) / max * 100 + '%';
  const button = make('button', {type: 'button', title: label(start) + ': ' + kr(values[i])}, bar);
  button.setAttribute('aria-label', button.title);
  button.onclick = button.onfocus = button.onpointerenter = () => readout.textContent = button.title;
  columns.append(button);
 });
 return make('div', {className: 'ledger'}, make('h2', {textContent: 'Udvikling pr. ' + unit + (openCategory ? ' · ' + openCategory : openGroup ? ' · ' + openGroup : '')}),
  columns, make('div', {className: 'axis'}, make('small', {}, label(starts[0])), make('small', {}, label(starts.at(-1)))), readout);
}
function expenseList(list) {
 const box = make('div', {className: 'expenses'});
 const sorted = [...list].sort((a, b) => b.expense.date - a.expense.date || b.expense.id - a.expense.id);
 let day, items;
 for (const {expense, part, category, amount} of sorted.slice(0, limit)) {
  if (expense.date !== day) {
   day = expense.date;
   items = make('ul');
   box.append(make('h3', {textContent: short(day) + (parts(day)[0] === parts(today)[0] ? '' : ' ' + parts(day)[0])}), items);
  }
  const button = make('button', {type: 'button', textContent: category === none ? '+ Vælg kategori' : 'Skift kategori'});
  button.setAttribute('aria-label', button.textContent + ' for ' + expense.name + ', ' + kr(amount));
  button.onclick = () => edit(expense, part, category);
  const note = [amount < 0 && 'Refusion', 'Betalt fra ' + expense.account,
   part.line && 'Fra kvittering: ' + part.item + ' · del af ' + kr(sum(expense.parts)),
   !part.line && expense.mixed && 'Blandet køb uden kvittering'].filter(Boolean).join(' · ');
  items.append(make('li', {}, make('span', {className: 'name'}, expense.name, make('small', {}, note)), button,
   make('span', {className: 'amount' + (amount < 0 ? ' pos' : ''), textContent: (amount < 0 ? '+' : '') + format(Math.abs(amount)) + ' kr.'})));
 }
 if (sorted.length > limit) {
  const more = make('button', {type: 'button', className: 'more', textContent: 'Vis flere (' + (sorted.length - limit) + ')'});
  more.onclick = () => { limit += 50; draw(); };
  box.append(more);
 }
 return box;
}
const focus = name => $$('.line .name', result).find(element => element.firstChild.textContent === name)?.closest('button').focus({preventScroll: true});

function draw() {
 for (const button of periodBar.children) button.setAttribute('aria-pressed', String(button.dataset.period === period));
 custom.hidden = period !== 'custom';
 alert.textContent = '';
 if (!data) return;
 drawRules();
 const chosen = period === 'custom' ? readCustom() : undefined;
 if (chosen === null) { result.replaceChildren(); return; }
 const {from, to, prevFrom, prevTo} = resolve(period, today, chosen);
 const now = rows(from, to), before = rows(prevFrom, prevTo), total = sum(now), earlier = sum(before);
 const card = make('div', {className: 'analysis-total'}, make('div', {}, 'Forbrug i alt · ' + periods.find(([key]) => key === period)[1].replace('Vælg datoer', 'Valgte datoer')),
  make('small', {className: 'dates'}, span(from, to)), make('strong', {textContent: kr(total)}),
  make('p', {textContent: change(total, earlier) + (Math.round(total - earlier) ? ' end forrige periode' : '')}), make('small', {className: 'previous'}, 'Forrige periode: ' + span(prevFrom, prevTo) + ' · ' + kr(earlier)));
 const groups = [...data.groups.map(group => ({name: group.name, account: group.account, categories: group.categories.map(c => c.name)})), {name: none, categories: [none]}]
  .map(group => ({...group, now: now.filter(row => groupOf(row.category) === group.name), before: before.filter(row => groupOf(row.category) === group.name)}))
  .filter(group => group.now.length || group.before.length);
 groups.sort((a, b) => (a.name === none) - (b.name === none) || sum(b.now) - sum(a.now));
 const max = Math.max(1, ...groups.flatMap(group => [sum(group.now), sum(group.before)]));
 const box = make('div', {className: 'box'});
 for (const group of groups) {
  const unsorted = group.name === none, open = openGroup === group.name;
  const block = make('div', {className: unsorted ? 'unsorted' : ''});
  block.dataset.group = group.name;
  const share = total > 0 ? Math.round(sum(group.now) / total * 100) + ' % af forbruget' : '';
  const account = unsorted ? 'mangler en regel' : group.account ? 'konto: ' + group.account : '';
  block.append(line(group.name, [share, account].filter(Boolean).join(' · '), sum(group.now), sum(group.before), max, open,
   () => { openGroup = open ? null : group.name; openCategory = unsorted && !open ? none : null; limit = 20; draw(); focus(group.name); }));
  if (open) {
   if (unsorted) block.append(expenseList(group.now));
   else {
    const inner = make('div', {className: 'categories'});
    const list = group.categories.map(name => ({name, now: group.now.filter(row => row.category === name), before: group.before.filter(row => row.category === name)}))
     .filter(item => item.now.length || item.before.length).sort((a, b) => sum(b.now) - sum(a.now));
    for (const item of list) {
     const shown = openCategory === item.name, part = make('div');
     part.dataset.category = item.name;
     part.append(line(item.name, item.now.length + (item.now.length === 1 ? ' udgift' : ' udgifter'), sum(item.now), sum(item.before), max, shown,
      () => { openCategory = shown ? null : item.name; limit = 20; draw(); focus(item.name); }));
     if (shown) part.append(item.now.length ? expenseList(item.now) : make('p', {className: 'note', textContent: 'Ingen udgifter i den valgte periode.'}));
     inner.append(part);
    }
    block.append(inner);
   }
  }
  box.append(block);
 }
 const shownRows = openCategory ? now.filter(row => row.category === openCategory) : openGroup ? now.filter(row => groupOf(row.category) === openGroup) : now;
 const legend = make('div', {className: 'legend'}, make('span', {}, 'Valgte periode'), make('span', {}, 'Forrige periode'));
 result.replaceChildren(card, ...[chart(shownRows, from, to)].filter(Boolean), make('h2', {className: 'part', textContent: 'Fordeling'}),
  ...(groups.length ? [legend, box] : [make('div', {className: 'ledger'}, 'Ingen udgifter i perioden.')]));
}

// A change is saved on the server, which then sends the figures again.
async function post(address, fields) {
 try {
  const response = await fetch(address, {method: 'POST', body: new URLSearchParams(fields)});
  return response.ok;
 } catch { return false; }
}
function drawRules() {
 $('.rules summary', root).textContent = 'Dine regler (' + data.rules.length + ')';
 const box = $('.rules .box', root), category = names();
 if (!data.rules.length) { box.replaceChildren(make('small', {className: 'note'}, 'Ingen endnu. Skift en kategori, og gør det til en regel.')); return; }
 const list = make('ul');
 for (const rule of data.rules) {
  const button = make('button', {type: 'button', textContent: 'Fjern regel'});
  button.setAttribute('aria-label', 'Fjern reglen for ' + rule.merchant);
  button.onclick = () => work(button, async () => {
   if (!await post('/konti/analyse/rules/' + rule.id + '/remove', {})) { alert.textContent = failure; return; }
   await load();
   announce('Reglen er fjernet');
  });
  list.append(make('li', {}, make('span', {className: 'name'}, rule.merchant, make('small', {}, '→ ' + (category.get(rule.category) || none))), button));
 }
 box.replaceChildren(list);
}
function edit(expense, part, current) {
 const select = make('select', {id: 'analysis-category'});
 select.setAttribute('aria-label', 'Kategori');
 for (const group of data.groups) select.append(make('optgroup', {label: group.name},
  ...group.categories.map(c => make('option', {value: String(c.id), textContent: c.name, selected: c.name === current}))));
 select.append(make('option', {value: '', textContent: none, selected: current === none}));
 const same = data.expenses.filter(e => e.name.toLocaleLowerCase('da-DK') === expense.name.toLocaleLowerCase('da-DK')).length;
 const rule = make('input', {type: 'checkbox'});
 const cancel = make('button', {type: 'button', textContent: 'Annuller'});
 cancel.onclick = () => dialog.close();
 const submit = make('button', {type: 'submit', textContent: 'Gem'});
 const error = make('p', {className: 'line-error'});
 error.setAttribute('role', 'alert');
 const form = make('form', {}, make('h2', {id: 'analysis-dialog-title', textContent: 'Skift kategori'}),
  make('p', {textContent: expense.name + ' · ' + short(expense.date) + ' · ' + kr(part.amount)}),
  make('label', {}, 'Kategori', select),
  ...(part.line ? [make('small', {}, 'Ændrer kun denne varelinje fra kvitteringen.')]
   : [make('label', {className: 'check'}, rule, 'Gør det til en regel for ' + expense.name + ' (' + same + ' posteringer og fremtidige)')]),
  error, make('div', {className: 'row'}, cancel, submit));
 form.onsubmit = event => {
  event.preventDefault();
  work(submit, async () => {
   error.textContent = '';
   const fields = {posting: expense.id, line: part.line ?? '', category: select.value, rule: rule.checked ? '1' : ''};
   if (!await post('/konti/analyse/category', fields)) { error.textContent = failure; return; }
   await load();
   dialog.close();
   announce(rule.checked ? 'Reglen er gemt' : 'Gemt');
  });
 };
 dialog.replaceChildren(form);
 dialog.showModal();
 select.focus();
}
for (const field of $$('.custom input', root)) field.oninput = () => draw();

// The tabs of Økonomi. The budget's two panels are filled by budget.js.
const hashes = ['', '#analyse', '#budget', '#budgetstatus'], titles = ['Konti', 'Analyse', 'Budget', 'Budget status'];
function choose(index) {
 tabs.forEach((tab, i) => { tab.setAttribute('aria-selected', String(i === index)); tab.tabIndex = i === index ? 0 : -1; });
 [bank, root, $('#budget'), $('#budget-status')].forEach((panel, i) => panel.hidden = i !== index);
 if (sync) sync.hidden = index !== 0;
 $('h1').textContent = titles[index];
 document.title = 'Alfred · ' + (index ? titles[index] : 'Økonomi');
 history.replaceState(null, '', location.pathname + hashes[index]);
 if (index === 1) { draw(); load(); }
 document.dispatchEvent(new CustomEvent('econ-tab', {detail: index}));
}
// The last two tabs are links to the receipt page. The arrows only focus those, so that another page is not
// opened in passing.
tabs.forEach((tab, i) => {
 if (tab.tagName === 'BUTTON') tab.onclick = () => choose(i);
 tab.onkeydown = e => {
  if (e.key === ' ' && tab.tagName === 'A') { e.preventDefault(); tab.click(); return; }
  const to = {ArrowRight: (i + 1) % tabs.length, ArrowLeft: (i + tabs.length - 1) % tabs.length, Home: 0, End: tabs.length - 1}[e.key];
  if (to === undefined) return;
  e.preventDefault();
  if (tabs[to].tagName === 'BUTTON') choose(to);
  tabs[to].focus();
 };
});
const fromHash = () => { const index = hashes.indexOf(location.hash); if (index > 0) choose(index); };
fromHash();
addEventListener('hashchange', fromHash);
})();
