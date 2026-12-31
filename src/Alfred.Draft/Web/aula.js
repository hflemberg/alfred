// The Aula page, as in design/index.html, on what the app has fetched; the hand-over of a new login; and removing it.
(()=>{
const remove=document.querySelector('#aula-remove');
if(remove){
 const dialog=document.querySelector('#aula-remove-dialog');
 remove.onclick=()=>dialog.showModal();
 dialog.querySelector('[value=cancel]').onclick=()=>dialog.close();
}
const save=document.querySelector('#aula-save');
if(save){
 // The hand-over arrives behind #, which is never sent to the server. It is taken out of the address at once.
 let handover=null;
 const take=()=>{
  const found=new URLSearchParams(location.hash.slice(1));
  if(!found.get('data'))return;
  handover={ticket:found.get('ticket'),key:found.get('key'),iv:found.get('iv'),data:found.get('data')};
  history.replaceState(null,'',location.pathname);
  save.hidden=false;
  document.querySelector('#aula-connect-text').textContent='Loginet fra din pc er klar. Alfred læser kun fra Aula.';
  document.querySelector('#aula-connect-result').textContent='';
 };
 addEventListener('hashchange',take);
 take();
 save.onclick=async()=>{
  const result=document.querySelector('#aula-connect-result');
  save.disabled=true;save.setAttribute('aria-busy','true');
  let message='Forbindelsen kunne ikke gemmes. Prøv igen.', done=false;
  try{
   const response=await fetch('/aula/tilslut',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(handover)});
   if(response.ok)done=true;
   else message=(await response.json()).error||message;
  }catch{}
  save.disabled=false;save.removeAttribute('aria-busy');
  if(!done){result.textContent=message;return}
  save.hidden=true;handover=null;
  const link=Object.assign(document.createElement('a'),{href:'/aula',textContent:'Gå til Aula'});
  result.replaceChildren('Aula er tilsluttet. Du kan lukke vinduet på din pc. ',link);
 };
}
const days=document.querySelector('#aula-days');
if(!days)return;
const names=['Mandag','Tirsdag','Onsdag','Torsdag','Fredag'];
const months=['januar','februar','marts','april','maj','juni','juli','august','september','oktober','november','december'];
const find=id=>document.querySelector('#aula-'+id);
const make=(tag,text,props)=>Object.assign(document.createElement(tag),{textContent:text},props);
const list=(label,className,items)=>{const ul=make('ul','',{className});ul.setAttribute('aria-label',label);ul.append(...items);return ul};
const plus=(iso,n)=>{const d=new Date(iso+'T12:00Z');d.setUTCDate(d.getUTCDate()+n);return d.toISOString().slice(0,10)};
const mondayOf=iso=>plus(iso,-((new Date(iso+'T12:00Z').getUTCDay()+6)%7));
const parts=iso=>{const [year,month,day]=iso.split('-').map(Number);return{year,month:months[month-1],day}};
const weekNumber=monday=>{const thursday=plus(monday,3);return Math.floor((Date.parse(thursday)-Date.parse(thursday.slice(0,4)+'-01-01'))/6048e5)+1};
function range(monday){
 const a=parts(monday), b=parts(plus(monday,4));
 const from=a.day+'.'+(a.month===b.month?'':' '+a.month)+(a.year===b.year?'':' '+a.year);
 return from+'–'+b.day+'. '+b.month+' '+b.year;
}
let data=null, offset=0;
function dayBox(info,i,iso){
 const {day:number,month}=parts(iso);
 const box=make('div','',{className:'aula-day'+(info.closed?' closed':'')});
 box.setAttribute('role','group');
 box.setAttribute('aria-label',names[i]+' '+number+'. '+month);
 if(iso===data.today)box.setAttribute('aria-current','date');
 box.append(make('h3',names[i]+' '+number+'.'+(iso===data.today?' · i dag':'')));
 if(info.closed){
  box.append(make('span','Lukket',{className:'aula-shut'}),make('small',info.closed==='Lukket'?'':info.closed));
 }else if(info.lessons.length){
  const end=info.lessons.map(l=>l.end).sort().at(-1);
  box.append(make('small',info.lessons[0].start+'–'+end),list('Skema','aula-lessons',info.lessons.map(lesson=>{
   const item=make('li','');
   item.append(make('span',lesson.start),make('span',lesson.subject+(lesson.cancelled?' (aflyst)':'')));
   return item;
  })));
 }
 if(info.plan.length)box.append(list('Ugeplan','aula-plan',info.plan.map(entry=>{
  const item=make('li','');
  item.append(make('b',entry.subject),entry.text);
  return item;
 })));
 return box;
}
function week(){
 const monday=plus(mondayOf(data.today),offset*7), found=data.weeks[monday];
 find('week-title').textContent='Uge '+weekNumber(monday);
 find('week-range').textContent=range(monday)+(offset?'':' · denne uge');
 find('now').hidden=!offset;
 const allShut=found?.every(info=>info.closed);
 find('week-note').textContent=!found?'Der er ikke hentet noget for denne uge.':
  allShut?'Lukket hele ugen'+(found[0].closed==='Lukket'?'':' · '+found[0].closed):
  found.every(info=>!info.plan.length)?'Der er ingen ugeplan for denne uge.':'';
 find('week-note').hidden=!find('week-note').textContent;
 days.hidden=!found||allShut;
 days.replaceChildren(...(found&&!allShut?found.map((info,i)=>dayBox(info,i,plus(monday,i))):[]));
}
function render(){
 const status=find('status');
 status.className='aula-status'+(data.alert?' alert':'');
 status.replaceChildren(data.status);
 if(!data.connected)status.append(make('a','Tilslut Aula i Indstillinger',{href:'/indstillinger#aula-settings'}));
 week();
 find('posts').replaceChildren(...(data.posts.length?data.posts.map(post=>{
  const item=make('li','');
  item.append(make('h3',post.title),make('small',[post.from,post.date].filter(Boolean).join(' · ')),make('p',post.text));
  return item;
 }):[make('li','Ingen nye opslag.')]));
 find('mail').replaceChildren(...(data.mail.length?data.mail.map(message=>{
  const item=make('li','',{className:'aula-mail'}), words=make('div','');
  words.append(make('h3',message.subject),make('small',[message.from,message.date].filter(Boolean).join(' · ')));
  // Only Aula itself is linked to.
  if(message.url.startsWith('https://www.aula.dk/')){
   const link=make('a','Åbn i Aula',{href:message.url,target:'_blank',rel:'noopener noreferrer'});
   link.setAttribute('aria-label','Åbn i Aula: '+message.subject);
   item.append(words,link);
  }else item.append(words);
  return item;
 }):[make('li','Ingen beskeder.')]));
}
let tries=0;
async function load(){
 try{
  const response=await fetch('/aula/data');
  if(!response.ok)throw Error();
  data=await response.json();
  render();
  // Right after a login the first fetch is still running.
  if(data.fetching&&tries++<60)setTimeout(load,3000);
 }catch{
  const status=find('status');
  status.className='aula-status alert';
  const again=make('button','Prøv igen',{type:'button',className:'button',onclick:load});
  status.replaceChildren('Aula-oplysningerne kunne ikke hentes. ',again);
 }
}
find('previous').onclick=()=>{if(data){offset--;week()}};
find('next').onclick=()=>{if(data){offset++;week()}};
find('now').onclick=()=>{offset=0;week();find('next').focus()};
load();
})();
