'use strict';
// The behaviour of the Alfred page in design/index.html, with chats from the server and answers as they arrive.
(() => {
 const root = $('#alfred');
 if (!root) return;
 const side = $('#chat-list'), overview = $('div', side), sideToggle = $('#chat-toggle'), log = $('#chat-log');
 const form = $('#chat-form'), input = $('#chat-input'), sendButton = $('#chat-send'), note = $('#chat-note');
 const said = $('#chat-said'), dialog = $('#chat-delete');
 const configured = root.dataset.configured === 'true';
 const unset = 'Alfred er ikke sat op endnu.';
 const icon = path => '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="' + path + '"/></svg>';

 // A chat that is not saved yet has no id. Messages are kept here while their answer is on its way.
 let chats = [], today = '', current = null;
 const busyChat = chat => !!chat && chat.busy;

 function groupOf(day) {
  const age = Math.round((Date.parse(today) - Date.parse(day)) / 86400000);
  if (age < 1) return 'I dag';
  if (age === 1) return 'I går';
  if (age <= 7) return 'Seneste 7 dage';
  if (age <= 30) return 'Seneste 30 dage';
  const month = new Intl.DateTimeFormat('da-DK', {timeZone: 'UTC', month: 'long', ...(day.slice(0, 4) !== today.slice(0, 4) && {year: 'numeric'})}).format(Date.parse(day));
  return month[0].toUpperCase() + month.slice(1);
 }
 const narrow = matchMedia('(max-width:700px)');
 function showList(open) {
  side.hidden = !open;
  sideToggle.setAttribute('aria-expanded', String(open));
 }
 function ready() { sendButton.disabled = !configured || !input.value.trim() || busyChat(current); }
 function fit() {
  input.style.height = 'auto';
  input.style.height = input.scrollHeight + 'px';
 }
 // Everything is shown as text: nothing in an answer or a stored value becomes markup.
 function bubble(message) {
  const user = message.from === 'user';
  const text = make('div', {className: 'text', textContent: message.text});
  if (user) return make('div', {className: 'message from-user'}, make('span', {className: 'sr-only', textContent: 'Du: '}), text);
  const face = make('span', {className: 'face', textContent: 'A'});
  face.setAttribute('aria-hidden', 'true');
  let body = text;
  if (!message.text) {
   body = make('span', {className: 'dots'}, make('i'), make('i'), make('i'));
   body.setAttribute('role', 'img');
   body.setAttribute('aria-label', 'Alfred tænker');
  }
  return make('div', {className: 'message from-alfred'}, face, make('div', {}, make('span', {className: 'who', textContent: 'Alfred'}), body));
 }
 function drawLog(keep) {
  const follow = log.scrollHeight - log.scrollTop - log.clientHeight < 60, top = log.scrollTop;
  let shown = current?.messages ?? [];
  // An answer being made elsewhere, for example before the page was left, has no text here yet.
  if (current?.busy && shown.at(-1)?.from === 'user') shown = [...shown, {from: 'alfred', text: ''}];
  log.replaceChildren(...(current && current.messages ? shown.map(bubble)
   : current ? [] : [make('h2', {id: 'chat-empty', textContent: configured ? 'Hvad kan jeg hjælpe med?' : unset})]));
  log.dataset.busy = String(busyChat(current));
  log.scrollTop = keep && !follow ? top : log.scrollHeight;
  ready();
 }
 function drawList() {
  const groups = new Map();
  for (const chat of chats) {
   const label = groupOf(chat.day);
   if (!groups.has(label)) groups.set(label, []);
   groups.get(label).push(chat);
  }
  overview.replaceChildren(...[...groups].flatMap(([label, members]) => {
   const rows = make('ul', {}, ...members.map(row));
   rows.setAttribute('aria-label', label);
   return [make('h3', {textContent: label}), rows];
  }));
 }
 function row(chat) {
  const open = make('button', {type: 'button', className: 'open-chat', textContent: chat.title, title: chat.title});
  if (chat === current) open.setAttribute('aria-current', 'true');
  open.onclick = () => {
   select(chat);
   if (narrow.matches) showList(false);
   input.focus();
  };
  const remove = make('button', {type: 'button', className: 'remove-chat', innerHTML: icon('M4 7H20M9 7V4H15V7M6 7L7 21H17L18 7M10 11V17M14 11V17')});
  remove.setAttribute('aria-label', 'Slet chatten ' + chat.title);
  remove.onclick = () => {
   const [cancel, confirm] = $$('button', dialog);
   $('p', dialog).textContent = chat.title;
   cancel.onclick = () => dialog.close();
   confirm.onclick = () => work(confirm, async () => {
    const response = await fetch('/alfred/chats/' + chat.id + '/delete', {method: 'POST'}).catch(() => null);
    dialog.close();
    if (!response || !(response.ok || response.status === 404)) { note.textContent = 'Chatten kunne ikke slettes. Prøv igen.'; return; }
    chats = chats.filter(c => c !== chat);
    if (current === chat) current = null;
    drawList();
    drawLog();
    input.focus();
   });
   dialog.showModal();
  };
  return make('li', {className: chat === current ? 'current' : ''}, open, remove);
 }
 function select(chat) {
  current = chat;
  said.textContent = '';
  note.textContent = configured ? '' : unset;
  drawList();
  drawLog();
  if (chat && !chat.sending) refresh(chat);
 }
 // What the server has saved. While it is still answering, it is asked again.
 async function refresh(chat) {
  const response = await fetch('/alfred/chats/' + chat.id).catch(() => null);
  if (chat.sending) return;
  if (!response?.ok) { note.textContent = 'Chatten kunne ikke hentes. Prøv igen.'; return; }
  const saved = await response.json();
  chat.messages = saved.messages;
  chat.busy = saved.busy;
  if (chat !== current) return;
  drawLog(true);
  if (chat.busy) setTimeout(() => { if (chat === current && !chat.sending) refresh(chat); }, 1500);
 }
 async function ask(question) {
  note.textContent = '';
  const chat = current ?? {id: null, title: question.replace(/\s+/g, ' ').slice(0, 60), messages: []};
  chat.messages ??= [];
  const sent = {from: 'user', text: question}, answer = {from: 'alfred', text: ''};
  chat.messages.push(sent, answer);
  chat.busy = chat.sending = true;
  chat.day = today;
  current = chat;
  // The last used chat is listed first. A new one is listed when the server has saved it.
  if (chat.id) chats = [chat, ...chats.filter(c => c !== chat)];
  input.value = '';
  fit();
  said.textContent = 'Alfred tænker';
  drawList();
  drawLog();
  input.focus();
  let failure = 'Alfred kunne ikke svare. Prøv igen.', done = false, saved = false;
  const take = line => {
   const part = JSON.parse(line);
   if (part.chat) {
    saved = true;
    chat.id = part.chat;
    chats = [chat, ...chats.filter(c => c !== chat)];
    drawList();
   }
   if (part.delta) answer.text += part.delta;
   if (part.error) failure = part.error;
   if (part.done) done = true;
   if (part.delta && chat === current) drawLog(true);
  };
  try {
   const response = await fetch('/alfred/send', {method: 'POST', headers: {'Content-Type': 'application/json'}, body: JSON.stringify({chat: chat.id, text: question})});
   if (!response.ok) failure = (await response.json().catch(() => null))?.error ?? failure;
   else {
    const reader = response.body.pipeThrough(new TextDecoderStream()).getReader();
    let rest = '';
    for (;;) {
     const {value, done: ended} = await reader.read();
     if (ended) break;
     const lines = (rest + value).split('\n');
     rest = lines.pop();
     lines.filter(Boolean).forEach(take);
    }
   }
  } catch {}
  chat.busy = chat.sending = false;
  const here = chat === current;
  if (!done) {
   chat.messages = chat.messages.filter(m => m !== answer && (saved || m !== sent));
   // What never reached the server is put back in the box.
   if (!saved && !input.value) { input.value = question; fit(); }
   if (here) {
    note.textContent = failure;
    if (!saved && !chat.id) current = null;
   }
  }
  if (here) {
   drawLog(true);
   said.textContent = done ? 'Alfred: ' + answer.text : '';
  } else ready();
  drawList();
 }
 form.onsubmit = e => {
  e.preventDefault();
  const question = input.value.trim();
  if (!configured || !question || busyChat(current)) return;
  ask(question);
 };
 input.oninput = () => { fit(); ready(); };
 input.onkeydown = e => {
  if (e.key !== 'Enter' || e.shiftKey || e.isComposing) return;
  e.preventDefault();
  form.requestSubmit();
 };
 sideToggle.onclick = () => showList(side.hidden);
 root.addEventListener('keydown', e => {
  if (e.key === 'Escape' && narrow.matches && !side.hidden && !dialog.open) { showList(false); sideToggle.focus(); }
 });
 $('#chat-new').onclick = () => {
  select(null);
  if (narrow.matches) showList(false);
  input.focus();
 };

 showList(!narrow.matches);
 narrow.onchange = () => showList(!narrow.matches);
 note.textContent = configured ? '' : unset;
 drawLog();
 input.focus({preventScroll: true});
 (async () => {
  const response = await fetch('/alfred/chats').catch(() => null);
  if (!response?.ok) { note.textContent = 'Tidligere chats kunne ikke hentes.'; return; }
  const listed = await response.json();
  today = listed.today;
  // A question sent before the list arrived is already in it or will be first.
  chats = [...chats, ...listed.chats.filter(c => !chats.some(own => own.id === c.id))];
  if (current) current.day = today;
  drawList();
 })();
})();
