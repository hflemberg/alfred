'use strict';
(()=>{
// The Træning page: the screens of design/index.html over the owner's own training, which the server keeps.
const el=(tag,props={},...children)=>{const node=Object.assign(document.createElement(tag),props);node.append(...children);return node};
const button=(text,cls,run,props={})=>el('button',{type:'button',textContent:text,className:cls,onclick:run,...props});

let today='', exercises={}, templates=[], sessions=[], loaded=false;
const counts=x=>x.side?'pr. '+x.side:'i alt';
const unit=x=>'kg '+counts(x);
const byName=values=>[...values].sort((a,b)=>a.name.localeCompare(b.name,'da'));
// Slettede øvelser vælges ikke mere, men huskes, så gamle pas og udviklingen kan vise dem.
const available=()=>byName(Object.values(exercises).filter(x=>!x.deleted));
const kg=n=>n.toLocaleString('da-DK',{maximumFractionDigits:2});
const day=iso=>new Date(iso+'T12:00:00Z').toLocaleDateString('da-DK',{day:'numeric',month:'short',timeZone:'UTC'});
const written=iso=>iso.split('-').reverse().join('-');
const number=text=>/^\d+([.,]\d{1,2})?$/.test(text.trim())?Number(text.trim().replace(',','.')):NaN;
const isWeight=n=>n>=0&&n<=999, isCount=n=>Number.isInteger(n)&&n>0&&n<=99, isDone=n=>Number.isInteger(n)&&n>=0&&n<=99;
const shownWeight=(n,x)=>kg(n)+' kg'+(x.side?' '+counts(x):'');
const goal=(x,exercise)=>x.sets+' sæt × '+x.reps+' gentagelser med '+kg(x.weight)+' '+unit(exercise);
// Et pas husker målet, som det var, og hvad der faktisk blev løftet.
// "kg" står lige efter tallet, så feltet er kun så bredt som det, der står i det.
function withUnit(input){
 // The width is a class, as the page allows no style attributes.
 const fit=()=>input.className=input.className.replace(/ ?tr-w\d/,'')+' tr-w'+Math.min(8,Math.max(1,input.value.length));
 input.addEventListener('input',fit);fit();
 return el('div',{className:'tr-value',onclick:()=>input.focus()},input,el('span',{textContent:'kg',ariaHidden:'true'}));
}
function numberField(input,step,min){
 const max=step===2.5?999:99, label=input.getAttribute('aria-label');
 const bump=direction=>{
  if(input.readOnly)return;
  const now=number(input.value);
  input.value=kg(Math.min(max,Math.max(min,(Number.isNaN(now)?min:now+direction*step)))).replace(/\./g,'');
  input.dispatchEvent(new Event('input'));input.dispatchEvent(new Event('change'));
 };
 input.onkeydown=e=>{
  if(e.key!=='ArrowUp'&&e.key!=='ArrowDown')return;
  e.preventDefault();bump(e.key==='ArrowUp'?1:-1);
 };
 const control=(text,direction,word)=>button(text,'plain tr-bump',()=>bump(direction),{disabled:input.readOnly,ariaLabel:word+', '+label});
 const less=control('−',-1,'Mindre'), more=control('+',1,'Mere');
 const shown=step===2.5?withUnit(input):input;
 // Det store tal har knapperne ved siderne, de små har dem over og under.
 return step===2.5&&input.classList.contains('tr-used')?el('div',{className:'tr-num wide'},less,shown,more):el('div',{className:'tr-num'},more,shown,less);
}
const under=x=>x.did.some(n=>n<x.reps);
const root=document.querySelector('#training'), tabsBar=root.querySelector('#tr-tabs'), panel=root.querySelector('#tr-panel');
const status=root.querySelector('#tr-status'), dialog=root.querySelector('#tr-dialog');
const say=text=>{status.textContent='';status.textContent=text};

// The whole state, as the server has it.
function apply(state){
 today=state.today;loaded=true;
 exercises=Object.fromEntries(state.exercises.map(x=>[x.id,x]));
 templates=state.templates;sessions=state.sessions;
 if(open)open=sessions.find(s=>s.id===open.id)||null;
}
async function call(address,body){
 let response, answer={};
 try{
  response=await fetch(address,body===undefined?{}:{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(body)});
  answer=await response.json();
 }catch{}
 if(response?.ok&&(answer.state||answer.exercises))return answer;
 throw {message:answer.error||(body===undefined?'Træningen kunne ikke hentes.':'Ændringerne kunne ikke gemmes. Prøv igen.'),status:response?.status};
}
// What is typed in the gym is saved one request at a time, without holding up the next tap.
let queue=Promise.resolve();
function quietly(address,body,failed){
 queue=queue.then(()=>call(address,body)).then(()=>{},e=>failed(e.message));
}
// A button that does work spins until the server has answered, and the page then shows what the server holds.
function save(node,address,body,done,failed){
 return work(node,async()=>{
  await queue;
  try{
   const answer=await call(address,body);
   apply(answer.state);done(answer.id);
  }catch(e){
   if(e.status===404)await load();
   failed(e.message);
  }
 });
}
async function load(){
 try{apply(await call('/traening/data'));render()}
 catch(e){
  panel.replaceChildren(el('p',{role:'alert',textContent:e.message}),button('Prøv igen','primary',load));
 }
}

let step=()=>{};
// Bench press, the exercise of the card on I dag, is shown first.
const first_=3;
let tab=0, open=null, current=0, draft=null, chosen=first_;
const tabNames=['Pas','Skabeloner','Øvelser','Udvikling'];
const tabButtons=tabNames.map((name,i)=>{
 const node=button(name,'',()=>{tab=i;open=null;render()},{role:'tab',id:'tr-tab-'+i});
 node.setAttribute('aria-controls','tr-panel');
 node.onkeydown=e=>{
  const to={ArrowRight:(i+1)%4,ArrowLeft:(i+3)%4,Home:0,End:3}[e.key];
  if(to===undefined)return;
  e.preventDefault();tabButtons[to].click();tabButtons[to].focus();
 };
 return node;
});
tabsBar.append(...tabButtons);

function render(){
 tabButtons.forEach((node,i)=>{node.setAttribute('aria-selected',String(i===tab));node.tabIndex=i===tab?0:-1});
 panel.setAttribute('aria-labelledby','tr-tab-'+tab);
 tabsBar.hidden=!!open;
 document.body.classList.toggle('gym-page',!!open);
 if(loaded)panel.replaceChildren(open?gym():[sessionList,templateTab,catalogue,progress][tab]());
}
function show_(title,...content){
 dialog.replaceChildren(el('h2',{id:'tr-dialog-title',textContent:title}),...content);
 if(!dialog.open)dialog.showModal();
}
const cancel=(text='Annuller')=>button(text,'plain',()=>dialog.close(),{autofocus:true});
function ask(title,text,address,done){
 const error=el('p',{className:'tr-error',role:'alert'});
 const go=button('Slet','danger',()=>save(go,address,{},()=>{dialog.close();done();render()},message=>error.textContent=message));
 show_(title,el('p',{textContent:text}),error,el('div',{className:'tr-actions'},cancel(),go));
}

// --- Pas ---
const done=s=>s.items.filter(x=>x.done).length;
function sessionList(){
 const ordered=[...sessions].sort((a,b)=>b.date.localeCompare(a.date)||b.id-a.id);
 const rows=ordered.map(s=>{
  const finished=done(s)===s.items.length;
  const state=finished?'✓ Færdigt':done(s)+' af '+s.items.length+' udført';
  return el('li',{},
   el('button',{type:'button',className:'tr-open',onclick:()=>openSession(s)},el('span',{},s.name,el('small',{textContent:day(s.date)+' · '+s.items.length+' øvelser'})),el('span',{className:'tr-state',textContent:state})),
   button('Slet','danger',()=>ask('Slet passet?',s.name+' den '+written(s.date)+' slettes.','/traening/pas/'+s.id+'/slet',()=>say('Passet er slettet.')),{ariaLabel:'Slet '+s.name+' '+day(s.date)}));
 });
 return el('div',{},el('div',{className:'tr-head'},el('h2',{textContent:'Træningspas'}),button('Nyt træningspas','primary',newSession)),
  rows.length?el('ul',{className:'tr-list'},...rows):el('p',{textContent:'Ingen træningspas endnu.'}));
}
function newSession(){
 if(!templates.length){
  show_('Nyt træningspas',el('p',{textContent:'Lav først en skabelon under Skabeloner.'}),el('div',{className:'tr-actions'},cancel('Luk')));
  return;
 }
 const pick=el('select',{},...byName(templates).map(t=>el('option',{value:t.id,textContent:t.name+' ('+t.items.length+' øvelser)'})));
 const date=el('input',{value:written(today),inputMode:'numeric',maxLength:10,placeholder:'dd-mm-åååå'});
 const error=el('p',{className:'tr-error',role:'alert'});
 const create=button('Opret pas','primary',()=>{
  const m=/^(\d\d)-(\d\d)-(\d{4})$/.exec(date.value.trim()), iso=m&&m[3]+'-'+m[2]+'-'+m[1];
  const real=iso&&!Number.isNaN(Date.parse(iso))&&new Date(iso).toISOString().startsWith(iso);
  date.setAttribute('aria-invalid',String(!real));
  if(!real){error.textContent='Skriv datoen som dd-mm-åååå.';date.focus();return}
  const t=templates.find(t=>t.id===+pick.value);
  if(!t.items.length){error.textContent='Skabelonen har ingen øvelser.';pick.focus();return}
  save(create,'/traening/pas',{template:t.id,date:iso},id=>{dialog.close();openSession(sessions.find(s=>s.id===id));say('Passet er oprettet.')},
   message=>error.textContent=message);
 });
 show_('Nyt træningspas',el('label',{},'Skabelon',pick),el('label',{},'Dato',date),error,el('div',{className:'tr-actions'},cancel(),create));
}
function openSession(s){
 open=s;tab=0;
 current=Math.max(0,s.items.findIndex(x=>!x.done));
 render();window.scrollTo(0,0);
}

// --- I centret ---
function gym(){
 const s=open, x=s.items[current], exercise=exercises[x.id], count=done(s);
 const go=(to,focus)=>{
  if(to<0||to>=s.items.length)return;
  const from=to>current?'from-right':to<current?'from-left':'';
  current=to;render();window.scrollTo(0,0);
  if(from)panel.querySelector('.tr-slide').classList.add(from);
  if(focus)panel.querySelector(focus)?.focus({preventScroll:true});
 };
 step=to=>go(current+to,'.tr-tick');
 const inTemplate=()=>templates.find(t=>t.id===s.template)?.items.find(i=>i.id===x.id);
 const next=el('p',{className:'tr-next'}), error=el('p',{className:'tr-error',role:'alert'});
 const showNext=()=>{
  const t=inTemplate();
  next.textContent=t&&(t.sets!==x.sets||t.reps!==x.reps||t.weight!==x.weight)?'Næste pas: '+goal(t,exercise):'';
 };
 showNext();
 const address='/traening/pas/'+s.id+'/oevelser/'+x.id;
 const failed=message=>{const line=panel.querySelector('.tr-gym .tr-error');if(line)line.textContent=message;else say(message)};
 const entry=(value,label,mode,valid,store)=>{
  const input=el('input',{value,inputMode:mode,maxLength:6,readOnly:x.done,autocomplete:'off',onfocus:e=>e.target.select(),onchange:e=>{
   const n=number(e.target.value), ok=valid(n);
   e.target.setAttribute('aria-invalid',String(!ok));
   if(ok){error.textContent='';store(n)}
  }});
  input.setAttribute('aria-label',label);
  return input;
 };
 const peek=(i,word)=>{
  const item=s.items[i];
  if(!item)return el('div');
  const name=exercises[item.id].name;
  return button('','tr-peek'+(item.done?' done':''),()=>go(i,'.tr-tick'),{ariaLabel:word+' øvelse: '+name+', '+(item.done?'udført':'ikke udført')});
 };
 const neighbour=(i,word)=>{
  const node=peek(i,word);
  if(s.items[i])node.append(el('span',{className:'tr-mark',textContent:s.items[i].done?'✓':word==='Forrige'?'‹':'›'}),el('span',{className:'tr-peek-name',textContent:exercises[s.items[i].id].name}));
  return node;
 };
 const weight=entry(kg(x.used),'Brugt vægt, '+unit(exercise),'decimal',isWeight,n=>{
  x.used=n;
  // Vægten er målet fremover, medmindre målet er sat med "Skift mål" i dette pas.
  const t=inTemplate();
  if(t&&!x.newGoal)t.weight=n;
  showNext();
  overview.children[current].querySelector('.tr-state').textContent=shownWeight(n,exercises[x.id]);
  quietly(address,{used:n},failed);
 });
 weight.className='tr-used';
 const reps=el('div',{className:'tr-reps',role:'group',ariaLabel:'Gentagelser udført pr. sæt'},
  ...x.did.map((n,i)=>el('div',{},el('div',{textContent:'Sæt '+(i+1),ariaHidden:'true'}),numberField(entry(n,'Gentagelser i sæt '+(i+1),'numeric',isDone,n=>{x.did[i]=n;quietly(address,{did:x.did},failed)}),1,0))));
 const tick=button(x.done?'✓ Udført – fortryd':'✓ Udført','tr-tick',()=>{
  if(x.done){
   save(tick,address,{done:false},()=>{go(current,'.tr-tick');say(exercise.name+' er ikke udført.')},failed);
   return;
  }
  const bad=[...panel.querySelectorAll('.tr-gym input')].find(input=>!(input===weight?isWeight:isDone)(number(input.value)));
  if(bad){
   bad.setAttribute('aria-invalid','true');bad.focus();
   error.textContent=bad===weight?'Vægten skal være et tal fra 0 til 999.':'Gentagelser skal være hele tal fra 0 til 99.';
   return;
  }
  // Everything goes with the tick, so a value whose own save failed is not lost.
  save(tick,address,{used:x.used,did:x.did,done:true},()=>{
   const items=open.items;
   const following=[...items.keys()].map(i=>(current+1+i)%items.length).find(i=>!items[i].done);
   current=following??current;
   render();window.scrollTo(0,0);panel.querySelector('.tr-tick')?.focus({preventScroll:true});
   say(exercise.name+' er udført.'+(following===undefined?' Passet er færdigt.':''));
  },failed);
 });
 tick.setAttribute('aria-pressed',String(x.done));
 const overview=el('ol',{className:'tr-list'},...s.items.map((item,i)=>{
  const row=el('button',{type:'button',className:'tr-open',onclick:()=>go(i,'.tr-tick')},
   el('span',{className:'tr-check'+(item.done?' on':''),textContent:item.done?'✓':''}),
   el('span',{className:'tr-grow'},exercises[item.id].name),el('span',{className:'tr-state',textContent:shownWeight(item.used,exercises[item.id])}));
  row.setAttribute('aria-label',(i+1)+'. '+exercises[item.id].name+', '+(item.done?'udført':'ikke udført'));
  if(i===current)row.setAttribute('aria-current','step');
  return el('li',{},row);
 }));
 const change=()=>{
  const t=inTemplate();
  const field=(label,value,mode,by,min,shown=label)=>{
   const input=el('input',{value,inputMode:mode,maxLength:6});
   input.setAttribute('aria-label',label);
   return [el('div',{},shown,numberField(input,by,min)),input];
  };
  const [weightField,w]=field('Vægt ('+unit(exercise)+')',kg(t.weight),'decimal',2.5,0,'Vægt '+counts(exercise));
  const [setsField,sets]=field('Sæt',t.sets,'numeric',1,1);
  const [repsField,count]=field('Gentagelser',t.reps,'numeric',1,1);
  const why=el('p',{className:'tr-error',role:'alert'});
  const keep=button('Gem mål','primary',()=>{
   const values=[number(w.value),number(sets.value),number(count.value)];
   const ok=[isWeight(values[0]),isCount(values[1]),isCount(values[2])];
   [w,sets,count].forEach((input,i)=>input.setAttribute('aria-invalid',String(!ok[i])));
   if(ok.includes(false)){why.textContent='Sæt og gentagelser skal være hele tal fra 1 til 99, vægten et tal fra 0 til 999.';return}
   save(keep,address+'/maal',{weight:values[0],sets:values[1],reps:values[2]},()=>{dialog.close();render();say('Målet er gemt til næste pas.')},
    message=>why.textContent=message);
  });
  show_('Skift mål',el('p',{textContent:exercise.name+'. Gælder fra næste pas.'}),el('div',{className:'tr-targets'},weightField,setsField,repsField),why,
   el('div',{className:'tr-actions'},cancel(),keep));
 };
 return el('div',{className:'tr-gym'},
  el('div',{className:'tr-head'},button('← Alle pas','plain',()=>{open=null;render()}),el('small',{textContent:s.name+' · '+day(s.date)+' · '+count+' af '+s.items.length+' udført'})),
  ...(count===s.items.length?[el('p',{className:'tr-box tr-done',textContent:'Passet er færdigt. Godt klaret!'})]:[]),
  el('div',{className:'tr-carousel'},neighbour(current-1,'Forrige'),
   el('div',{className:'tr-slide'},el('div',{className:'tr-box'},
    el('small',{textContent:'Øvelse '+(current+1)+' af '+s.items.length}),
    el('h2',{textContent:exercise.name}),
    el('p',{className:'tr-target',textContent:'Mål: '+goal(x,exercise)}),
    el('div',{},numberField(weight,2.5,0),el('small',{textContent:counts(exercise)})),
    reps,error,tick,next,
    ...(inTemplate()?[el('div',{className:'tr-step'},button('Skift mål','plain',change))]:[]),
    el('div',{className:'tr-step'},button('‹ Forrige','plain',()=>go(current-1,'.tr-tick'),{disabled:current===0}),button('Næste ›','plain',()=>go(current+1,'.tr-tick'),{disabled:current===s.items.length-1})))),
   neighbour(current+1,'Næste')),
  overview);
}

// --- Skabeloner ---
function templateTab(){
 if(draft)return editor();
 const edit=t=>{draft=t?{id:t.id,name:t.name,items:t.items.map(x=>({id:x.id,sets:String(x.sets),reps:String(x.reps),weight:kg(x.weight)}))}:{name:'',items:[]};render();panel.querySelector('input').focus()};
 const rows=byName(templates).map(t=>el('li',{},el('button',{type:'button',className:'tr-open',onclick:()=>edit(t)},
  el('span',{},t.name,el('small',{textContent:t.items.map(x=>exercises[x.id].name).join(' · ')})),el('span',{className:'tr-state',textContent:t.items.length+' øvelser'}))));
 return el('div',{},el('div',{className:'tr-head'},el('h2',{textContent:'Skabeloner'}),button('Ny skabelon','primary',()=>edit())),
  rows.length?el('ul',{className:'tr-list'},...rows):el('p',{textContent:'Ingen skabeloner endnu.'}));
}
function editor(){
 const name=el('input',{value:draft.name,maxLength:40,oninput:e=>draft.name=e.target.value});
 const error=el('p',{className:'tr-error',role:'alert'});
 const fields=[];
 const rows=draft.items.map((x,i)=>{
  const exercise=exercises[x.id];
  const field=(label,prop,mode,shown=label)=>{
   const input=el('input',{value:x[prop],inputMode:mode,maxLength:6,oninput:e=>x[prop]=e.target.value});
   input.setAttribute('aria-label',label+', '+exercise.name);
   fields.push([input,prop]);
   return el('div',{},shown,numberField(input,prop==='weight'?2.5:1,prop==='weight'?0:1));
  };
  const move=to=>{draft.items.splice(to,0,...draft.items.splice(i,1));render();
   const moved=panel.querySelectorAll('.tr-moves')[to];(moved.children[to<i?0:1].disabled?moved.children[to<i?1:0]:moved.children[to<i?0:1]).focus()};
  return el('div',{className:'tr-box tr-row',role:'group',ariaLabel:(i+1)+'. '+exercise.name},
   el('span',{className:'tr-name',textContent:exercise.name}),
   el('div',{className:'tr-moves'},
    button('↑','plain',()=>move(i-1),{disabled:!i,ariaLabel:'Flyt '+exercise.name+' op'}),
    button('↓','plain',()=>move(i+1),{disabled:i===draft.items.length-1,ariaLabel:'Flyt '+exercise.name+' ned'}),
    button('✕','danger',()=>{draft.items.splice(i,1);render();panel.querySelector('.tr-add').focus()},{ariaLabel:'Fjern '+exercise.name})),
   el('div',{className:'tr-numbers'},field('Sæt','sets','numeric'),field('Gentagelser','reps','numeric'),field('Vægt ('+unit(exercise)+')','weight','decimal','Vægt '+counts(exercise))));
 });
 const keep=button('Gem','primary',()=>{
  const bad=fields.filter(([input,prop])=>{
   const n=number(input.value), ok=(prop==='weight'?isWeight:isCount)(n);
   input.setAttribute('aria-invalid',String(!ok));return !ok;
  });
  const title=draft.name.trim(), taken=templates.some(t=>t.id!==draft.id&&t.name.toLowerCase()===title.toLowerCase());
  name.setAttribute('aria-invalid',String(!title||taken));
  const why=!title?'Giv skabelonen et navn.':taken?'Der er allerede en skabelon med det navn.':!draft.items.length?'Tilføj mindst én øvelse.':bad.length?'Sæt og gentagelser skal være hele tal fra 1 til 99, vægten et tal fra 0 til 999.':'';
  if(why){error.textContent=why;(!title||taken?name:bad[0]?.[0]||panel.querySelector('.tr-add')).focus();return}
  save(keep,'/traening/skabeloner',{id:draft.id,name:title,items:draft.items.map(x=>({exercise:x.id,sets:number(x.sets),reps:number(x.reps),weight:number(x.weight)}))},
   ()=>{draft=null;render();say('Skabelonen er gemt.')},message=>error.textContent=message);
 });
 const remove=draft.id?[button('Slet skabelon','danger left',()=>ask('Slet skabelonen?','"'+templates.find(t=>t.id===draft.id).name+'" slettes. Gamle træningspas beholdes.','/traening/skabeloner/'+draft.id+'/slet',()=>{
  draft=null;say('Skabelonen er slettet.');
 }))]:[];
 return el('div',{},el('div',{className:'tr-head'},el('h2',{textContent:draft.id?'Rediger skabelon':'Ny skabelon'})),
  el('label',{className:'tr-box'},'Skabelonens navn',name),...rows,
  button('+ Tilføj øvelse','plain tr-add',chooseExercise),error,
  el('div',{className:'tr-actions'},...remove,button('Annuller','plain',()=>{draft=null;render()}),keep));
}
function chooseExercise(){
 const free=available().filter(x=>!draft.items.some(i=>i.id===x.id));
 const rows=free.map(x=>el('li',{},el('button',{type:'button',onclick:()=>{
  // Sidst brugte vægt udfyldes, hvis øvelsen har været trænet.
  const last=history(x.id).at(-1);
  draft.items.push({id:x.id,sets:'3',reps:'10',weight:kg(last?.used??0)});
  dialog.close();render();panel.querySelector('[aria-label="Vægt ('+unit(x)+'), '+CSS.escape(x.name)+'"]')?.focus();
 }},x.name)));
 show_('Tilføj øvelse',rows.length?el('ul',{className:'tr-list'},...rows):el('p',{textContent:available().length?'Alle øvelser er allerede med.':'Der er ingen øvelser. Opret en under Øvelser.'}),el('div',{className:'tr-actions'},cancel('Luk')));
}

// --- Øvelser ---
function catalogue(){
 const rows=available().map(x=>el('li',{},el('button',{type:'button',className:'tr-open',onclick:()=>{chosen=x.id;tab=3;render();tabButtons[3].focus()}},
  el('span',{},x.name,el('small',{textContent:unit(x)}))),
  button('Rediger','plain tr-side',()=>editExercise(x),{ariaLabel:'Rediger '+x.name}),
  button('Slet','danger tr-side',()=>deleteExercise(x),{ariaLabel:'Slet '+x.name})));
 return el('div',{},el('div',{className:'tr-head'},el('h2',{textContent:'Øvelser'}),button('Ny øvelse','primary',()=>editExercise())),el('ul',{className:'tr-list'},...rows));
}
const trained=id=>sessions.some(s=>s.items.some(x=>x.done&&x.id===id));
function editExercise(old){
 const name=el('input',{maxLength:40,value:old?.name||''});
 const side=el('select',{},...[['','Nej – vægten er i alt'],['hånd','Ja – vægten er pr. hånd'],['arm','Ja – vægten er pr. arm'],['ben','Ja – vægten er pr. ben']]
  .map(([value,textContent])=>el('option',{value,textContent})));
 side.value=old?.side||'';
 // Trænede vægte må ikke skifte betydning.
 side.disabled=!!old&&trained(old.id);
 const error=el('p',{className:'tr-error',role:'alert'});
 const keep=button('Gem øvelse','primary',()=>{
  const title=name.value.trim(), taken=available().some(x=>x.id!==old?.id&&x.name.toLowerCase()===title.toLowerCase());
  name.setAttribute('aria-invalid',String(!title||taken));
  if(!title||taken){error.textContent=title?'Der er allerede en øvelse med det navn.':'Giv øvelsen et navn.';name.focus();return}
  save(keep,'/traening/oevelser',{id:old?.id,name:title,side:side.value},()=>{dialog.close();render();say('Øvelsen er gemt.')},
   message=>error.textContent=message);
 });
 show_(old?'Rediger øvelse':'Ny øvelse',el('label',{},'Navn',name),el('label',{},'Ensidig øvelse',side),
  ...(side.disabled?[el('small',{textContent:'Kan ikke ændres, når øvelsen er trænet.'})]:[]),error,el('div',{className:'tr-actions'},cancel(),keep));
}
function deleteExercise(x){
 const uses=byName(templates.filter(t=>t.items.some(i=>i.id===x.id))).map(t=>t.name);
 ask('Slet øvelsen?','"'+x.name+'" slettes.'+(uses.length?' Den fjernes også fra: '+uses.join(', ')+'.':'')+' Tidligere træningspas beholdes.','/traening/oevelser/'+x.id+'/slet',()=>{
  if(draft)draft.items=draft.items.filter(i=>i.id!==x.id);
  if(chosen===x.id)chosen=first_;
  say('Øvelsen er slettet.');
 });
}

// --- Udvikling ---
const history=id=>sessions.flatMap(s=>s.items.filter(x=>x.done&&x.id===id).map(x=>({...x,date:s.date})))
 .sort((a,b)=>a.date.localeCompare(b.date));
function chart(points,readout,title){
 const W=600,H=220,left=54,right=16,top=18,bottom=24;
 const times=points.map(p=>Date.parse(p.date)), first=times[0], span=times.at(-1)-first;
 let low=Math.min(...points.map(p=>p.used)), high=Math.max(...points.map(p=>p.used));
 const step=[1,2.5,5,10,20,50,100,200].find(s=>(high-low)/s<=4)||500;
 low=Math.max(0,Math.floor(low/step)*step-(low%step?0:step));high=Math.ceil(high/step)*step+(high%step?0:step);
 const x=i=>span?left+(W-left-right)*(times[i]-first)/span:(W+left-right)/2;
 const y=w=>top+(H-top-bottom)*(1-(w-low)/(high-low));
 let out='';
 for(let w=low;w<=high+.001;w+=step)out+=`<line class="grid" x1="${left}" x2="${W-right}" y1="${y(w)}" y2="${y(w)}"/><text x="${left-6}" y="${y(w)+4}" text-anchor="end">${kg(w)} kg</text>`;
 out+=`<polyline class="series" points="${points.map((p,i)=>x(i)+','+y(p.used)).join(' ')}"/>`;
 points.forEach((p,i)=>out+=`<circle class="dot${under(p)?' under':''}" cx="${x(i)}" cy="${y(p.used)}" r="4.5"/><circle class="hit" data-i="${i}" cx="${x(i)}" cy="${y(p.used)}" r="16"/>`);
 out+=`<text x="${left}" y="${H-6}">${day(points[0].date)}</text>`;
 if(span)out+=`<text x="${W-right}" y="${H-6}" text-anchor="end">${day(points.at(-1).date)}</text>`;
 const holder=el('div');
 holder.innerHTML=`<svg class="tr-chart" viewBox="0 0 ${W} ${H}" role="img">${out}</svg>`;
 const svg=holder.firstChild;
 svg.setAttribute('aria-label',title);
 svg.onpointerover=svg.onclick=e=>{const p=points[e.target.dataset?.i];if(p)readout.textContent=day(p.date)+' · '+kg(p.used)+' kg · '+p.did.join(', ')+(under(p)?' · under mål':'')};
 return svg;
}
function progress(){
 const choices=byName(Object.values(exercises)).filter(x=>!x.deleted||trained(x.id));
 if(!choices.length)return el('div',{},el('div',{className:'tr-head'},el('h2',{textContent:'Udvikling'})),el('p',{textContent:'Der er ingen øvelser endnu.'}));
 // The one shown before may be gone.
 if(!choices.some(x=>x.id===chosen))chosen=choices[0].id;
 const pick=el('select',{},...choices.map(x=>el('option',{value:x.id,textContent:x.name+(x.deleted?' (slettet)':'')})));
 pick.value=chosen;
 pick.onchange=()=>{chosen=+pick.value;render();panel.querySelector('select').focus()};
 const x=exercises[chosen], points=history(chosen);
 const head=el('div',{},el('div',{className:'tr-head'},el('h2',{textContent:'Udvikling'})),el('label',{className:'tr-box'},'Øvelse',pick));
 if(!points.length){head.append(el('p',{textContent:'Ingen udførte pas med denne øvelse endnu.'}));return head}
 const first=points[0], last=points.at(-1), change=last.used-first.used;
 const changed=(change>0?'+':change<0?'−':'±')+kg(Math.abs(change))+' kg siden '+day(first.date);
 const readout=el('div',{className:'tr-readout',textContent:'Peg eller tryk på et punkt for at se passet.'});
 const rows=[...points].reverse().map(p=>el('tr',{},...[written(p.date),kg(p.used)+' kg',p.did.join(', ')+(under(p)?' · under mål':''),p.sets+' × '+p.reps+' · '+kg(p.weight)+' kg'].map(textContent=>el('td',{textContent}))));
 head.append(el('div',{className:'tr-box'},el('small',{textContent:'Senest, '+day(last.date)}),el('strong',{className:'tr-stat',textContent:kg(last.used)+' '+unit(x)}),el('small',{textContent:changed}),
   chart(points,readout,x.name+', vægt i '+unit(x)+' fra '+day(first.date)+' til '+day(last.date)),readout,
   el('small',{textContent:'Et åbent punkt: færre gentagelser end målet.'})),
  el('div',{className:'tr-box'},el('table',{className:'tr-table'},el('thead',{},el('tr',{},...['Dato','Vægt','Udført','Mål'].map(t=>el('th',{scope:'col',textContent:t})))),el('tbody',{},...rows))));
 return head;
}

// Skift øvelse med piletaster eller et vandret strøg, men aldrig fra et felt eller en knap til tal.
const inGym=()=>open&&!dialog.open&&!panel.querySelector('[aria-busy=true]');
document.addEventListener('keydown',e=>{
 const to={ArrowLeft:-1,ArrowRight:1}[e.key];
 if(!to||!inGym()||e.altKey||e.ctrlKey||e.metaKey||e.shiftKey||e.target.closest('input,select,textarea'))return;
 e.preventDefault();step(to);
});
let swipe=null;
panel.addEventListener('pointerdown',e=>{
 swipe=inGym()&&e.isPrimary&&e.target.closest('.tr-carousel')&&!e.target.closest('input,button,select,.tr-num')?{x:e.clientX,y:e.clientY}:null;
});
panel.addEventListener('pointercancel',()=>swipe=null);
panel.addEventListener('pointerup',e=>{
 if(!swipe)return;
 const dx=e.clientX-swipe.x, dy=e.clientY-swipe.y;
 swipe=null;
 if(Math.abs(dx)>60&&Math.abs(dx)>2*Math.abs(dy))step(dx<0?1:-1);
});
render();
load();
})();
