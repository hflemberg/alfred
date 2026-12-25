(() => {
 const root = document.querySelector('#kalender')
 if (!root) return
 const find = id => root.querySelector('#cal-' + id)
 const [view, period, board, dialog, status] = ['view','period','board','dialog','status'].map(find)
 const format = (day, options) => new Intl.DateTimeFormat('da-DK', {timeZone:'UTC', ...options}).format(day)
 const fullDate = day => format(day, {dateStyle:'full'})
 const monthName = day => format(day, {month:'long',year:'numeric'})
 const dayNumber = day => day.getUTCDate()
 const date = (year, month, day = 1) => new Date(Date.UTC(year, month, day))
 const parse = key => new Date(key + 'T00:00:00Z')
 const key = day => day.toISOString().slice(0,10)
 const shift = (day, days) => date(day.getUTCFullYear(), day.getUTCMonth(), dayNumber(day) + days)
 const difference = (first, last) => Math.round((last - first) / 86400000)
 const weekday = day => (day.getUTCDay() + 6) % 7
 const monday = day => shift(day, -weekday(day))
 const weekNumber = start => {
  const thursday = shift(start, 3)
  return Math.floor(difference(monday(date(thursday.getUTCFullYear(),0,4)), start) / 7) + 1
 }
 const today = () => parse(new Intl.DateTimeFormat('sv-SE', {
  dateStyle:'short',timeZone:'Europe/Copenhagen'
 }).format(new Date()))
 const daysFrom = (start, count) => Array.from({length:count}, (_, index) => shift(start,index))
 const weekdays = ['Man','Tir','Ons','Tor','Fre','Lør','Søn']
 const options = {
  repeat:{custom:'Brugerdefineret',none:'Gentages ikke',daily:'Dagligt',weekdays:'På hverdage',weekly:'Ugentligt',monthly:'Månedligt',yearly:'Årligt'},
  color:{blue:'Blå',green:'Grøn',purple:'Lilla',orange:'Orange',teal:'Turkis',rose:'Rosa'},
  availability:{busy:'Optaget',free:'Ledig'},
  visibility:{default:'Standard',public:'Offentlig',private:'Privat'},
  notify:{custom:'Flere påmindelser',default:'Kalenderens standard',popup:'Notifikation',email:'E-mail',none:'Ingen'},
  eventStatus:{confirmed:'Bekræftet',tentative:'Foreløbig'},
  scope:{one:'Denne aftale',following:'Denne og de følgende',all:'Alle aftaler i serien'}
 }
 const connected = root.dataset.connected === 'true'
 const calendars = new Map()
 let events = []
 let request
 let loaded
 let version = 0
 let busy = false
 const errors = find('error')
 let focusId
 const layoutStyles = new CSSStyleSheet()
 document.adoptedStyleSheets = [...document.adoptedStyleSheets, layoutStyles]
 const calendarGroups = ['Egne','Delte','Abonnementer','Helligdage']
 const preferences = new Map()
 const choice = id => preferences.get(id) || {}
 const colorOf = id => choice(id).color || calendars.get(id)?.color || 'blue'
 const hidden = id => choice(id).hidden
 const writableCalendars = () => Object.fromEntries([...calendars.values()].filter(c => c.writable).map(c => [c.id,c.name]))
 try {
  for (const [id,value] of JSON.parse(localStorage.getItem('alfred.calendar') || '[]')) {
   preferences.set(id,{color:Object.hasOwn(options.color,value.color) ? value.color : '',hidden:value.hidden === true})
  }
 } catch {}
 function preference(id, update) {
  preferences.set(id,{...choice(id),...update})
  try { localStorage.setItem('alfred.calendar',JSON.stringify([...preferences])) } catch {}
 }
 const defaults = {
  title:'',allDay:false,startTime:'09:00',endTime:'10:00',zone:'Europe/Copenhagen',
  repeat:'none',until:'',calendar:'',color:'',availability:'busy',visibility:'default',
  notify:'default',minutes:10,eventStatus:'confirmed',guests:'',optional:'',location:'',
  description:'',guestInvite:true,guestList:true,guestEdit:false
 }
 let selected = parse(root.dataset.today)
 let returnFocus
 function occurrences(start, count) {
  const first = key(start), last = key(shift(start,count - 1))
  return events.filter(event => !hidden(event.calendar) && event.start <= last && event.end >= first)
   .sort((a,b) => Number(b.allDay) - Number(a.allDay) || a.start.localeCompare(b.start) || a.startTime.localeCompare(b.startTime))
 }
 function onDay(items, day) {
  const value = key(day)
  return items.filter(event => event.start <= value && (value < event.end ||
   (value === event.end && (event.allDay || event.endTime !== '00:00'))))
 }

 function node(tag, className = '', value = '') {
  const element = document.createElement(tag)
  element.className = className
  element.textContent = value
  return element
 }
 function button(label, run, className = '', accessibleName) {
  const control = node('button',className,label)
  control.type = 'button'
  if (accessibleName) control.setAttribute('aria-label',accessibleName)
  control.onclick = run
  return control
 }
 function renderCalendarList() {
  const list = find('calendars')
  list.replaceChildren()
  for (const heading of calendarGroups) {
   const group = [...calendars.values()].filter(calendar => calendar.group === heading)
   if (!group.length) continue
   const section = node('div','cal-list-group')
   section.append(node('p','cal-list-title',heading))
   for (const calendar of group) {
    const {id} = calendar
    const row = node('div','cal-list-row cal-color-' + colorOf(id))
    const toggle = field(calendar.name,'visible','checkbox',{visible:!hidden(id)})
    toggle.firstChild.onchange = () => {
     preference(id,{hidden:!toggle.firstChild.checked})
     render()
    }
    const color = field('Farve for ' + calendar.name,'color','select',{color:colorOf(id)},options.color).querySelector('select')
    color.onchange = () => {
     row.classList.replace('cal-color-' + colorOf(id),'cal-color-' + color.value)
     preference(id,{color:color.value})
     render()
    }
    row.append(toggle,color)
    if (!calendar.writable) row.append(node('small','','Skrivebeskyttet'))
    section.append(row)
   }
   list.append(section)
  }
  find('add').disabled = !Object.keys(writableCalendars()).length
 }
 function openDay(day, mode = 'day') {
  selected = day
  view.value = mode
  refresh()
 }
 function markToday(element, day) {
  if (key(day) === root.dataset.today) element.classList.add('cal-today')
 }
 function timeLabel(event, day) {
  if (event.allDay) return 'Hele dagen'
  return (key(day) === event.start ? event.startTime : '00:00') + '–' +
   (key(day) === event.end ? event.endTime : '24:00')
 }
 function eventButton(event, day) {
  const time = timeLabel(event,day)
  const control = button('', () => openEvent(event,control),
   'cal-event cal-color-' + (event.color || colorOf(event.calendar)),time + ' · ' + event.title)
  control.title = time + ' · ' + event.title
  control.dataset.key = event.calendar + '|' + event.id
  if (!event.allDay) control.append(node('span','',time))
  control.append(event.title)
  return control
 }
 function agenda(day, items, month = false) {
  const panel = node('div','cal-agenda')
  markToday(panel,day)
  panel.append(node('h3','',fullDate(day)))
  if (connected && loaded && !items.length) panel.append(node('small','','Ingen aftaler'))
  for (const item of items) panel.append(eventButton(item,day))
  if (month) panel.append(dayButton('Vis valgt dag', () => openDay(day)))
  return panel
 }
 function timeBoard(days, items) {
  const scroll = node('div','cal-time-scroll')
  scroll.tabIndex = 0
  scroll.setAttribute('role','region')
  scroll.setAttribute('aria-label','Tidsplan')
  const grid = node('div','cal-time-grid cal-days-' + days.length)
  const head = node('div','cal-time-head')
  head.append(node('small','','Hele dagen'))
  const ruler = node('div','cal-hours')
  for (let hour = 0; hour < 24; hour++) ruler.append(node('small','',String(hour).padStart(2,'0') + ':00'))
  grid.append(head,ruler)
  const mobile = node('div','cal-mobile')
  const minutes = value => Number(value.slice(0,2)) * 60 + Number(value.slice(3))
  for (const day of days) {
   const daily = onDay(items,day)
   const name = node('div','cal-day-name')
   markToday(name,day)
   name.append(dayButton(format(day,{weekday:'short',day:'numeric'}), () => openDay(day), '',fullDate(day)))
   for (const item of daily.filter(event => event.allDay)) name.append(eventButton(item,day))
   head.append(name)
   const track = node('div','cal-track')
   markToday(track,day)
   const lanes = []
   const blocks = []
   for (const item of daily.filter(event => !event.allDay)) {
    const [from,to] = timeLabel(item,day).split('–').map(minutes)
    blocks.push({item,from,to:Math.min(1440,Math.max(to,from+50))})
   }
   blocks.sort((a,b) => a.from - b.from)
   const finishCluster = cluster => {
    for (const {item, from, to, lane} of cluster) {
     const chip = eventButton(item,day)
     chip.id = 'cal-block-' + layoutStyles.cssRules.length
     layoutStyles.insertRule('#kalender #' + chip.id + '{top:' + from / 14.4 + '%;height:' + (to - from) / 14.4 +
      '%;left:' + 100 * lane / lanes.length + '%;width:' + 100 / lanes.length + '%}',layoutStyles.cssRules.length)
     track.append(chip)
    }
   }
   let cluster = [], clusterEnd = 0
   for (const block of blocks) {
    if (block.from >= clusterEnd && cluster.length) {
     finishCluster(cluster)
     cluster = []
     lanes.length = 0
    }
    const free = lanes.findIndex(end => end <= block.from)
    block.lane = free < 0 ? lanes.length : free
    lanes[block.lane] = block.to
    clusterEnd = Math.max(clusterEnd,block.to)
    cluster.push(block)
   }
   if (cluster.length) finishCluster(cluster)
   grid.append(track)
   mobile.append(agenda(day,daily))
  }
  scroll.append(grid)
  board.replaceChildren(scroll,mobile)
  scroll.scrollTop = 8 * 38
 }
 function renderMonth(year, month) {
  const first = date(year,month)
  const start = monday(first)
  const count = Math.ceil((weekday(first) + dayNumber(date(year,month+1,0))) / 7) * 7
  const items = occurrences(start,count)
  const grid = node('div','cal-month')
  weekdays.forEach(name => grid.append(node('small','cal-weekday',name)))
  for (const day of daysFrom(start,count)) {
   const cell = node('div','cal-cell')
   if (day.getUTCMonth() !== month) cell.classList.add('cal-outside')
   markToday(cell,day)
   const pick = dayButton(String(dayNumber(day)), () => {
    openDay(day,'month')
    board.querySelector('button[aria-pressed=true]')?.focus()
   },'',fullDate(day))
   pick.setAttribute('aria-pressed',String(key(day) === key(selected)))
   cell.append(pick)
   const actual = onDay(items,day)
   if (actual.length) {
    const dot = node('span','cal-dot')
    dot.setAttribute('aria-hidden','true')
    cell.append(dot)
    pick.setAttribute('aria-description',actual.length + ' aftaler')
    actual.slice(0,2).forEach(item => cell.append(eventButton(item,day)))
    if (actual.length > 2) cell.append(node('small','','+' + (actual.length - 2)))
   }
   grid.append(cell)
  }
  board.replaceChildren(grid,agenda(selected,onDay(items,selected),true))
 }
 function renderYear(year) {
  const items = occurrences(date(year,0),difference(date(year,0),date(year+1,0)))
  const grid = node('div','cal-year')
  for (let month = 0; month < 12; month++) {
   const first = date(year,month)
   const card = node('div','cal-year-month')
   const title = node('h3')
   title.append(dayButton(monthName(first), () => openDay(date(year,month), 'month')))
   const mini = node('div','cal-mini-month')
   weekdays.forEach(name => mini.append(node('span','',name[0])))
   for (let pad = 0; pad < weekday(first); pad++) mini.append(node('span'))
   for (const day of daysFrom(first,dayNumber(date(year,month+1,0)))) {
    const count = onDay(items,day).length
    const control = dayButton(String(dayNumber(day)), () => openDay(day), count ? 'cal-marked' : '', fullDate(day))
    markToday(control,day)
    if (count) control.setAttribute('aria-description',count + ' aftaler')
    mini.append(control)
   }
   card.append(title,mini)
   grid.append(card)
  }
  board.replaceChildren(grid)
 }
 function render() {
  layoutStyles.replaceSync('')
  const year = selected.getUTCFullYear(), month = selected.getUTCMonth()
  if (view.value === 'year') {
   period.textContent = year
   renderYear(year)
  } else if (view.value === 'month') {
   period.textContent = monthName(selected)
   renderMonth(year,month)
  } else {
   const dayMode = view.value === 'day'
   const start = dayMode ? selected : monday(selected)
   const count = dayMode ? 1 : view.value === 'work' ? 5 : 7
   const end = shift(start,count - 1)
   const short = day => format(day,{day:'numeric',month:'short'})
   period.textContent = dayMode ? fullDate(selected) : 'Uge ' + weekNumber(start) + ' · ' + short(start) + ' – ' + short(end) + ' ' + end.getUTCFullYear()
   timeBoard(daysFrom(start,count),occurrences(start,count))
  }
 }
 function dayButton(...args) {
  const control = button(...args)
  control.disabled = !connected
  return control
 }
 function bounds() {
  const year = selected.getUTCFullYear(), month = selected.getUTCMonth()
  if (view.value === 'year') return [date(year,0),date(year+1,0)]
  if (view.value === 'month') {
   const first = date(year,month)
   const start = monday(first)
   return [start,shift(start,Math.ceil((weekday(first) + dayNumber(date(year,month+1,0))) / 7) * 7)]
  }
  if (view.value === 'day') return [selected,shift(selected,1)]
  const start = monday(selected)
  return [start,shift(start,view.value === 'work' ? 5 : 7)]
 }
 async function api(path, body, signal) {
  const response = await fetch('/kalender/' + path,{
   method:body ? 'POST' : 'GET',headers:body ? {'Content-Type':'application/json'} : {},body:body && JSON.stringify(body),signal
  })
  if (response.status === 204) return
  const data = await response.json().catch(() => ({}))
  if (!response.ok) throw Object.assign(new Error(data.message || 'Google Kalender kunne ikke svare. Prøv igen.'),data)
  return data
 }
 function message(error) {
  errors.hidden = !error
  errors.textContent = error?.message || ''
  if (error?.reconnect) {
   const link = node('a','','Indstillinger')
   link.href = '/indstillinger#calendar-settings'
   errors.append(' ',link)
  }
 }
 async function refresh(force = false) {
  if (!connected) { render(); return }
  const [start,end] = bounds().map(key)
  const range = start + '/' + end
  if (!force && loaded === range) { render(); return }
  request?.abort()
  request = new AbortController()
  const run = ++version
  const query = new URLSearchParams({start,end})
  loaded = null
  events = []
  render()
  message()
  board.setAttribute('aria-busy','true')
  find('add').disabled = true
  try {
   const data = await api('data?' + query,null,request.signal)
   if (run !== version) return
   const old = JSON.stringify([...calendars.values()])
   calendars.clear()
   for (const calendar of data.calendars) calendars.set(calendar.id,calendar)
   if (old !== JSON.stringify([...calendars.values()])) renderCalendarList()
   else find('add').disabled = !Object.keys(writableCalendars()).length
   events = data.events
   loaded = range
   if (data.partial) message(new Error('Nogle kalendere kunne ikke hentes.'))
  } catch (error) {
   if (run === version && error.name !== 'AbortError') message(error)
  } finally {
   if (run === version) {
    board.removeAttribute('aria-busy')
    render()
   }
  }
 }
 function navigate(step) {
  if (view.value === 'month') selected = date(selected.getUTCFullYear(),selected.getUTCMonth()+step)
  else if (view.value === 'year') selected = date(selected.getUTCFullYear()+step,selected.getUTCMonth())
  else selected = shift(selected,step * (view.value === 'day' ? 1 : 7))
  refresh()
 }

 function shell(title, close = () => dialog.close()) {
  const body = node('div','cal-dialog-body')
  const head = node('div','cal-dialog-head')
  const heading = node('h2','',title)
  heading.id = 'cal-dialog-title'
  head.append(heading,button('Luk',close))
  body.append(head)
  dialog.replaceChildren(body)
  if (!dialog.open) dialog.showModal()
  return body
 }
 dialog.addEventListener('close', () => {
  const target = returnFocus?.isConnected ? returnFocus : [...board.querySelectorAll('.cal-event')]
   .find(control => control.dataset.key === focusId && control.getClientRects().length)
  if (target) target.focus()
  else find('add').focus()
 })
 function scopeField(values) {
  return field('Omfang','scope','select',values,options.scope)
 }
 function field(label, name, type, values, choices) {
  const tag = node('label',type === 'checkbox' ? 'cal-check' : '')
  const control = node(type === 'textarea' || type === 'select' ? type : 'input')
  control.name = name
  if (type === 'select') {
   control.setAttribute('aria-label',label)
   for (const [value,text] of Object.entries(choices)) {
    const option = node('option','',text)
    option.value = value
    control.append(option)
   }
  } else if (type !== 'textarea') control.type = type
  if (type === 'checkbox') {
   control.checked = values[name]
   tag.append(control,label)
  } else {
   control.value = values[name] ?? ''
   tag.append(label,control)
  }
  return tag
 }
 async function openEvent(event, opener) {
  returnFocus = opener
  focusId = opener.dataset.key
  const body = shell(event.title)
  body.setAttribute('aria-busy','true')
  try {
   const item = await api('aftale?' + new URLSearchParams({calendar:event.calendar,id:event.id}))
   if (dialog.open && dialog.contains(body)) readEvent(item)
  } catch (error) {
   if (dialog.open && dialog.contains(body)) showError(body,error)
  } finally { body.removeAttribute('aria-busy') }
 }
 function showError(body, error) {
  let alert = body.querySelector('[role=alert]')
  if (!alert) {
   alert = node('p')
   alert.setAttribute('role','alert')
   body.append(alert)
  }
  alert.textContent = error.message
 }
 function readEvent(item) {
  const event = item.form
  const calendar = calendars.get(event.calendar)
  const body = shell(item.title)
  const labels = (name) => options[name][event[name]]
  const timing = prefix => fullDate(parse(event[prefix])) + (event.allDay ? '' : ' · ' + event[prefix + 'Time'])
  const fields = [
   ['Start',timing('start')],['Slut',timing('end')],['Tid',event.allDay ? 'Hele dagen' : event.zone],
   ['Gentagelse',options.repeat[event.repeat] + (event.until ? ' · til ' + fullDate(parse(event.until)) : '')],
   ['Kalender',calendar.name],['Farve',options.color[event.color || colorOf(event.calendar)]],['Vis som',labels('availability')],
   ['Synlighed',labels('visibility')],['Status',labels('eventStatus')],['Sted',event.location],
   ['Gæster',event.guests],['Valgfrie gæster',event.optional],
   ['Påmindelse',labels('notify') + (['popup','email'].includes(event.notify) ? ' · ' + event.minutes + ' min. før' : '')],
   ['Beskrivelse',event.description]
  ]
  if (event.guests || event.optional) {
   const rights = [event.guestEdit && 'redigere aftalen',event.guestInvite && 'invitere andre',event.guestList && 'se gæstelisten'].filter(Boolean)
   fields.push(['Gæster må',rights.length ? rights.join(', ') : 'Ingen gæsterettigheder'])
  }
  const details = node('dl')
  for (const [label,value] of fields) {
   if (value) details.append(node('dt','',label),node('dd','',value))
  }
  body.append(details)
  if (item.editable) {
   const actions = node('div','cal-actions')
   const edit = button('Rediger', () => editor(item), 'cal-primary')
   actions.append(edit,button('Slet',() => confirmDelete(item),'cal-danger'))
   body.append(actions)
   edit.focus()
  } else {
   body.append(node('p','',calendar.writable ? 'Skrivebeskyttet aftale' : 'Skrivebeskyttet kalender'))
   body.querySelector('button').focus()
  }
 }
 const hasGuests = event => Boolean(event?.guests || event?.optional)
 const affectedGuests = (item, scope) => item?.guests || (scope !== 'one' && item?.seriesGuests)
 function payload(item, event, scope, send, requestId) {
  return {calendar:item?.form.calendar ?? event.calendar,id:item?.id,etag:item?.etag,seriesEtag:item?.seriesEtag,
   scope:scope || 'one',send,event,requestId}
 }
 async function submit(body, path, data, complete, needsGuests) {
  if (busy) return
  busy = true
  dialog.setAttribute('aria-busy','true')
  const disabled = [...dialog.querySelectorAll('button,input,select,textarea')].filter(control => !control.disabled)
  disabled.forEach(control => { control.disabled = true })
  dialog.oncancel = event => event.preventDefault()
  let promptForGuests = false
  try {
   await api(path,data)
   complete()
  } catch (error) {
   if (error.guests && needsGuests) promptForGuests = true
   else showError(body,error)
  } finally {
   busy = false
   dialog.removeAttribute('aria-busy')
   disabled.forEach(control => { control.disabled = false })
   dialog.oncancel = null
  }
  if (promptForGuests) needsGuests()
 }
 function confirmDelete(item) {
  if (!item.editable) return
  const body = shell('Slet aftale?')
  const form = node('form')
  form.append(node('p','',item.title))
  if (item.recurring) form.append(scopeField({scope:'one'}))
  const question = node('p','','Vil du sende aflysningen til gæsterne?')
  const scope = () => form.elements.namedItem('scope')?.value || 'one'
  let forcePrompt = false
  function remove(send) {
   submit(body,'slet',payload(item,null,scope(),send),() => complete('Aftalen er slettet.'),() => {
    forcePrompt = true
    updatePrompt()
    skip.focus()
   })
  }
  const actions = node('div','cal-actions')
  const confirm = button('Bekræft sletning',() => remove(null),'cal-danger')
  const send = button('Slet og send',() => remove(true),'cal-danger')
  const skip = button('Slet uden at sende',() => remove(false))
  const cancel = button('Annuller',() => readEvent(item))
  actions.append(confirm,send,skip,cancel)
  form.append(question,actions)
  function updatePrompt() {
   const guests = forcePrompt || affectedGuests(item,scope())
   question.hidden = send.hidden = skip.hidden = !guests
   confirm.hidden = guests
  }
  form.onchange = () => { forcePrompt = false; updatePrompt() }
  updatePrompt()
  body.append(form)
  cancel.focus()
 }
 function confirmSave(body, saveButton, editing, save) {
  function cancel() {
   dialog.oncancel = null
   dialog.replaceChildren(body)
   saveButton.focus()
  }
  const prompt = shell(editing ? 'Send opdatering?' : 'Send invitationer?',cancel)
  dialog.oncancel = event => {
   event.preventDefault()
   cancel()
  }
  const actions = node('div','cal-actions')
  const back = button('Annuller',cancel)
  function proceed(send) {
   cancel()
   save(send)
  }
  actions.append(button('Send',() => proceed(true),'cal-primary'),button('Send ikke',() => proceed(false)),back)
  prompt.append(node('p','',editing ? 'Vil du sende opdateringen til gæsterne?' : 'Vil du sende invitationer til gæsterne?'),actions)
  back.focus()
 }
 function editor(item) {
  if (item && !item.editable) return
  const day = view.value === 'work' && weekday(selected) > 4 ? monday(selected) : selected
  const choices = writableCalendars()
  const preferred = [...calendars.values()].find(c => c.primary && c.writable)?.id || Object.keys(choices)[0]
  const values = item ? {...item.form,scope:'one'} : {...defaults,calendar:preferred,start:key(day),end:key(day)}
  const requestId = crypto.randomUUID()
  const body = shell(item ? 'Rediger aftale' : 'Ny aftale')
  const form = node('form')
  const control = name => form.elements.namedItem(name)
  const add = (label,name,type = 'text') => {
   const value = values[name]
   const choices = options[name]
   let labels = choices
   if (name === 'repeat' || name === 'notify') {
    const {custom,...ordinary} = choices
    labels = value === 'custom' ? {...ordinary,custom} : ordinary
   }
   if (type === 'select' && value && !Object.hasOwn(labels,value)) labels = {...labels,[value]:'Fra Google Kalender'}
   return field(label,name,type,values,labels)
  }
  const group = (...fields) => {
   const row = node('div','cal-fields')
   row.append(...fields)
   return row
  }
  const temporal = group(add('Startdato','start','date'),add('Slutdato','end','date'),
   add('Starttid','startTime','time'),add('Sluttid','endTime','time'))
  const zone = add('Tidszone','zone')
  const until = add('Gentag til og med','until','date')
  const repeat = add('Gentagelse','repeat','select')
  const recurring = item?.recurring
  form.append(add('Titel','title'),add('Hele dagen','allDay','checkbox'),temporal,zone)
  if (recurring) form.append(scopeField(values))
  form.append(group(repeat,until),group(field('Kalender','calendar','select',values,choices),
   field('Farve','color','select',values,{'':'Kalenderens farve',...options.color})),
   add('Sted','location'),add('Beskrivelse','description','textarea'))
  const more = node('details')
  const minutes = add('Minutter før','minutes','number')
  more.append(node('summary','','Gæster og flere indstillinger'),
   add('Gæster','guests'),add('Valgfrie gæster','optional'),
   group(add('Påmindelse','notify','select'),minutes),
   group(add('Vis som','availability','select'),add('Synlighed','visibility','select'),
    add('Status','eventStatus','select')),
   add('Gæster må invitere andre','guestInvite','checkbox'),
   add('Gæster må se gæstelisten','guestList','checkbox'),
   add('Gæster må redigere aftalen','guestEdit','checkbox'))
  const error = node('p')
  error.setAttribute('role','alert')
  const actions = node('div','cal-actions')
  const saveButton = node('button','cal-primary','Gem')
  actions.append(saveButton,button('Annuller',() => item ? readEvent(item) : dialog.close()))
  form.append(more,error,actions)
  body.append(form)
  for (const name of ['title','start','end']) control(name).required = true
  control('minutes').min = 0
  control('minutes').max = 40320
  control('guests').placeholder = 'Adskil e-mailadresser med komma'
  control('optional').placeholder = 'Adskil e-mailadresser med komma'
  control('start').onchange = () => {
   if (control('end').value < control('start').value) control('end').value = control('start').value
  }
  function updateFields() {
   const timed = !control('allDay').checked
   for (const name of ['startTime','endTime','zone']) {
    control(name).closest('label').hidden = !timed
    control(name).required = timed
   }
   const seriesEdit = !recurring || control('scope').value !== 'one'
   control('calendar').disabled = recurring && !seriesEdit
   repeat.hidden = !seriesEdit
   until.hidden = !seriesEdit || control('repeat').value === 'none'
   minutes.hidden = !['popup','email'].includes(control('notify').value)
   control('minutes').required = !minutes.hidden
  }
  form.addEventListener('change',updateFields)
  updateFields()
  form.onsubmit = submission => {
   submission.preventDefault()
   const fields = Object.fromEntries(new FormData(form))
   const {scope,...event} = fields
   event.calendar = control('calendar').value
   event.minutes = Number(event.minutes || 10)
   for (const name of ['allDay','guestInvite','guestList','guestEdit']) event[name] = control(name).checked
   for (const name of ['title','zone','guests','optional','location','description']) event[name] = event[name].trim()
   if (event.repeat === 'none') event.until = ''
   if (!event.title || (!event.allDay && !event.zone)) {
    error.textContent = 'Udfyld titel og tidszone.'
    return
   }
   if (event.end < event.start || (!event.allDay && !item && event.end === event.start && event.endTime <= event.startTime)) {
    error.textContent = 'Slut skal ligge efter start.'
    return
   }
   if ((!recurring || scope !== 'one') && event.until && event.until < event.start) {
    error.textContent = 'Gentagelsen kan ikke slutte før startdatoen.'
    return
   }
   if ([event.guests,event.optional].flatMap(list => list.split(',')).some(email => email.trim() && !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(email.trim()))) {
    more.open = true
    error.textContent = 'Angiv gyldige e-mailadresser adskilt af komma.'
    return
   }
   function save(send = null) {
    submit(body,'gem',payload(item,event,scope,send,requestId),() => {
     selected = parse(event.start)
     complete((item ? 'Ændringerne er gemt.' : 'Aftalen er oprettet.') +
      (hidden(event.calendar) ? ' Kalenderen er skjult.' : ''))
    },ask)
   }
   const ask = () => confirmSave(body,saveButton,Boolean(item),save)
   if (hasGuests(event) || affectedGuests(item,scope || 'one')) ask()
   else save()
  }
  control('title').focus()
 }
 function complete(message) {
  dialog.close()
  status.textContent = message
  refresh(true)
 }
 const wideLayout = matchMedia('(min-width: 871px)')
 find('list').open = wideLayout.matches
 if (!connected) {
  const list = find('list').querySelector('summary')
  list.setAttribute('aria-disabled','true')
  list.tabIndex = -1
  list.onclick = event => event.preventDefault()
 } else {
  wideLayout.addEventListener('change',() => { find('list').open = wideLayout.matches })
  view.onchange = () => refresh()
  find('prev').onclick = () => navigate(-1)
  find('next').onclick = () => navigate(1)
  find('today').onclick = () => { selected = today(); root.dataset.today = key(selected); refresh(true) }
  find('add').onclick = event => {
   returnFocus = event.currentTarget
   focusId = null
   editor()
  }
 }
 refresh()
})()
