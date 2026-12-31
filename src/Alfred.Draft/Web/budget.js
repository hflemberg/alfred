// Økonomi · Budget and Budget status, as in the mockup, on the figures stored in the database.
(()=>{
if(!document.querySelector('#budget')&&!document.querySelector('#budget-account'))return;
const statusRoot=document.querySelector('#budget-status');
const links=new Map();
const root=document.querySelector('#budget');
const matchDialog=document.createElement('dialog');
matchDialog.id='match-dialog';
matchDialog.setAttribute('aria-labelledby','match-title');
matchDialog.addEventListener('close',()=>matchDialog.returnFocus?.()?.focus());
document.body.append(matchDialog);
const months=['Jan','Feb','Mar','Apr','Maj','Jun','Jul','Aug','Sep','Okt','Nov','Dec'];
const el=(tag,properties={},...children)=>{const node=document.createElement(tag);const {ariaLabel,role,...rest}=properties;Object.assign(node,rest);if(ariaLabel)node.setAttribute('aria-label',ariaLabel);if(role)node.setAttribute('role',role);node.append(...children);return node};
const button=(text,className,onclick,properties={})=>el('button',{type:'button',className,textContent:text,onclick,...properties});
// Alt regnes i øre, så summerne går op.
const sum=list=>list.reduce((total,value)=>total+Math.round((value||0)*100),0)/100;
const money=value=>value.toLocaleString('da-DK',{minimumFractionDigits:2,maximumFractionDigits:2});
const read=text=>{const t=text.trim().replace(/\s/g,'').replace('−','-');if(!/^-?(\d{1,3}(\.\d{3})+|\d+)(,\d{1,2})?$/.test(t))return NaN;return Number(t.replace(/\./g,'').replace(',','.'))};
const written=value=>value==null?'':String(value).replace('.',',');
// Fortegnet er det, der skrives: minus er en udgift, ellers er det en indtægt.
const signed=text=>read(text.trim().replace(/^\+/,''))||(/^[+−-]?0+([.,]0+)?$/.test(text.trim())?0:NaN);

const today=()=>new Date((data.today||new Date().toISOString().slice(0,10))+'T00:00:00Z');
function amountBound(field,fallback){
 const raw=field.value.trim();
 if(!raw)return fallback;
 if(!/^(?:\d+|\d{1,3}(?:\.\d{3})+)(?:,\d{1,2})?$/.test(raw))return NaN;
 const value=Number(raw.replaceAll('.','').replace(',','.'));
 return Number.isFinite(value)?value:NaN;
}
// Both match popups list their candidates in this table. A row is chosen as a whole.
function chooseTable(heads,items){
 const body=el('tbody');
 for(const {date,label,what,note,account,amount,amountClass='',current,pick} of items){
  const button=el('button',{type:'button',textContent:date});
  button.setAttribute('aria-label',(current?'Valgt: ':'Vælg ')+label);
  if(!current)button.dataset.op='';
  button.onclick=pick;
  const text=el('td',{className:'what',textContent:what}), cells=[el('td',{className:'date'},button),text];
  if(note)text.append(el('small',{textContent:note}));
  if(account!==undefined)cells.push(el('td',{className:'account',textContent:account}));
  if(current)cells.at(-1).append(el('small',{textContent:'✓ Valgt'}));
  const row=el('tr',{className:current?'current':''},...cells,el('td',{className:('amount '+amountClass).trim(),textContent:amount}));
  if(current)row.setAttribute('aria-current','true');
  row.onclick=e=>{if(!e.target.closest('button'))button.click()};
  body.append(row);
 }
 return el('table',{className:'choose'},el('thead',{},el('tr',{},...heads.map(head=>
  el('th',{scope:'col',textContent:head,className:head.startsWith('Beløb')?'amount':''})))),body);
}
// What is shown when nothing fits: filters over a list of everything free.
const pickList=options=>el('select',{},...options.map(([value,textContent])=>el('option',{value,textContent})));
const searchField=placeholder=>el('input',{type:'search',placeholder,autocomplete:'off'});
const found=(field,...texts)=>texts.join(' ').toLowerCase().includes(field.value.trim().toLowerCase());
const flowList=all=>pickList([['',all],['1','Indbetalinger'],['-1','Udbetalinger']]);
function browse(fields,list){
 const results=el('div',{className:'found'});
 const show=()=>{
  results.replaceChildren(...[list()].flat());
  results.scrollTop=0;
 };
 // Reset goes back to what the popup opened with. What is already chosen is not a filter and stays.
 const start=fields.map(([,field])=>field.value);
 const reset=el('button',{type:'button',className:'filter-reset',textContent:'Nulstil filtre'});
 reset.onclick=()=>{fields.forEach(([,field],i)=>field.value=start[i]);show()};
 for(const [,field] of fields)field.oninput=show;
 show();
 return [el('div',{className:'choose-filters'},...fields.map(([label,field])=>field.box??el('label',{className:'choose-account'},label,field)),reset),results];
}
// A date field for the popups, typed or picked. Its value is the text.
function dateField(label,calendar){
 const text=el('input',{placeholder:'dd-mm-åååå',maxLength:10,autocomplete:'off'});
 const picker=el('input',{type:'date',className:'native-date'});
 picker.setAttribute('aria-label','Vælg '+calendar+'-dato i kalender');
 const pick=el('span',{className:'pick'},picker);
 pick.insertAdjacentHTML('afterbegin','<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M4 5H20V21H4ZM4 10H20M8 3V7M16 3V7"/></svg>');
 text.box=el('label',{className:'choose-account'},label,el('span',{className:'date-field'},text,pick));
 return text;
}
// An amount interval for the popups. Either end may be left empty, and the sign does not count.
function amountRange(){
 const field=placeholder=>el('input',{inputMode:'decimal',placeholder,autocomplete:'off'});
 const minimum=field('0,00'), maximum=field('1.000,00');
 const read=()=>{
  const min=amountBound(minimum,0), max=amountBound(maximum,Infinity);
  const wrong=Number.isNaN(min)||Number.isNaN(max)?'Brug beløb uden fortegn, fx 1.250,50.':
   min>max?'Minimumsbeløbet må ikke overstige maksimumsbeløbet.':'';
  return {wrong,set:!!(minimum.value.trim()||maximum.value.trim()),holds:value=>Math.abs(value)>=min&&Math.abs(value)<=max};
 };
 return {minimum,maximum,read};
}
const nothing=text=>el('p',{textContent:text});
const thisYear=()=>today().getUTCFullYear();
const empty=()=>({sections:[],costs:[],unbudgeted:[],years:{},account:null,accounts:[],postings:[]});
let data=empty(),ready=false;
const budgetYears=()=>Object.keys(data.years).map(Number).sort((a,b)=>a-b);
const pickDefault=()=>data.years[thisYear()]||!budgetYears().length?thisYear():budgetYears().at(-1);
let year=null,showSums=localStorage.getItem('alfred.budget.sums')!=='0';
const folded=new Set(),opened=new Set();
const sectionsOf=of=>data.sections.filter(section=>section.year===of);
const costsIn=of=>data.costs.filter(cost=>cost.year===of);
// Et års sektioner, poster og underposter som nye, uafhængige rækker i et andet år, med beløbene.
function copyRows(sections,costs,from,to){
 const ids=new Map([...sections,...costs].map(row=>[row.id,crypto.randomUUID()]));
 data.sections.push(...sections.map(section=>({id:ids.get(section.id),year:to,name:section.name})));
 data.costs.push(...costs.map(cost=>({id:ids.get(cost.id),year:to,section:ids.get(cost.section),parent:ids.get(cost.parent),name:cost.name,amounts:cost.amounts[from]?{[to]:{...cost.amounts[from]}}:{}})));
}

const budget=()=>data.years[year];
const range=()=>Array.from({length:12},(_,i)=>i+1);
const outside=(month,of=year)=>sum((data.unbudgeted||[]).map(row=>row.amounts[of]?.[month]||0));
// Budgettets måneder er fra den første, der har et tal, til december.
const active=()=>{const b=budget(),first=range().find(m=>b.transfer[m]||b.known[m]||spent(m));return first?13-first:12};
const parts=cost=>data.costs.filter(c=>c.parent===cost.id);
const value=(cost,month,of=year)=>{const own=parts(cost);return own.length?sum(own.map(part=>value(part,month,of))):cost.amounts[of]?.[month]||0};
// Er der skrevet noget, også et 0? Uden det står en sum tom.
const has=(cost,month,of=year)=>parts(cost).length?parts(cost).some(part=>has(part,month,of)):cost.amounts[of]?.[month]!=null;
const costsOf=section=>data.costs.filter(c=>c.section===section.id&&!c.parent);
const spent=(month,of=year)=>sum([...costsIn(of).filter(c=>!c.parent).map(c=>value(c,month,of)),outside(month,of)]);
// Saldoen måned for måned. En kendt saldo afløser den beregnede.
function balances(of=year){
 const b=data.years[of],rows={};
 let left=data.years[of-1]?balances(of-1)[12].end:b.opening??0;
 for(let month=1;month<=12;month++){
  const known=b.known?.[month];
  const rest=known??left,transfer=b.transfer[month]||0,available=sum([rest,transfer]),costs=spent(month,of);
  left=sum([available,costs]);
  rows[month]={rest,known:known!=null,transfer,available,costs,end:left};
 }
 return rows;
}
// Det mindste, ens beløb i de måneder, der er tilbage, så ingen af dem ender under nul. Rundet op til hele 100 kr.

const dialog=el('dialog',{id:'bud-dialog'});
document.body.append(dialog);
dialog.setAttribute('aria-labelledby','bud-dialog-title');
function popup(title,...content){
 dialog.replaceChildren(el('h2',{id:'bud-dialog-title',textContent:title}),...content);
 if(!dialog.open)dialog.showModal();
}
const cancel=()=>button('Annuller','bud-btn',()=>dialog.close(),{autofocus:true});
const save=run=>{const node=button('Gem','bud-btn primary',()=>work(node,run));return node};
const buttons=(...list)=>el('div',{className:'bud-buttons'},...list);
const field=(label,node)=>{node.setAttribute('aria-label',label);return el('label',{},label,node)};
const check=(label,properties)=>{const input=el('input',{type:'checkbox',...properties});return [el('label',{className:'bud-check'},input,label),input]};
function ask(title,text,run){
 const yes=button('Slet','bud-btn danger',()=>work(yes,async()=>{await run();dialog.close()}));
 popup(title,el('p',{textContent:text}),buttons(cancel(),yes));
}
// Mens musen er nede, tegnes der ikke om: så ville det, der klikkes på, forsvinde under klikket.
let down=false,later=false;
const redraw=()=>{if(down)later=true;else draw()};
const flush=()=>{if(later&&!dialog.open)draw()};
document.addEventListener('mousedown',()=>down=true,true);
document.addEventListener('mouseup',()=>{down=false;setTimeout(flush)},true);
dialog.addEventListener('close',()=>setTimeout(flush));
const done=(text,changed=year)=>{redraw();return save_(changed).then(saved=>{if(saved)announce(text);return saved})};


const repeats=[['all','Hver måned',1],['quarter','Hvert kvartal',3],['half','Hvert halve år',6],['year','Hvert år',12],['chosen','Valgte måneder',0]];
const every=(step,first)=>step?Array.from({length:12},(_,i)=>i+1).filter(m=>(m-first)%step===0):[];
const usual=values=>[...values].sort((a,b)=>values.filter(v=>v===b).length-values.filter(v=>v===a).length)[0];
function editCost(cost){
 const own=cost?cost.amounts[year]||{}:{},whole=cost&&parts(cost).length>0;
 const name=el('input',{value:cost?.name||'',maxLength:60});
 const section=el('select',{},...sectionsOf(year).map(s=>el('option',{value:s.id,textContent:s.name,selected:s.id===cost?.section})));
 const parent=el('select',{});
 const listParents=()=>{
  const list=data.costs.filter(c=>c.section===section.value&&!c.parent&&c!==cost);
  parent.replaceChildren(el('option',{value:'',textContent:'Ingen, en post for sig'}),...list.map(c=>el('option',{value:c.id,textContent:c.name,selected:c.id===cost?.parent})));
 };
 listParents();
 const moves=el('small',{className:'bud-note'});
 parent.onchange=()=>{
  const to=data.costs.find(c=>c.id===parent.value);
  moves.textContent=to&&!parts(to).length&&Object.values(to.amounts).some(a=>Object.keys(a).length)?'Det, der står på '+to.name+' i dag, beholdes som underposten “Øvrigt”.':'';
 };
 section.onchange=()=>{listParents();parent.onchange()};
 let typical=usual(Object.values(own));
 const amount=el('input',{inputMode:'text',value:written(typical)});
 // Fortegnet gør det til en udgift eller en indtægt; det siges under feltet.
 const sign=el('div',{className:'bud-sign'});
 const tell=()=>{const n=signed(amount.value);sign.className='bud-sign '+(n>0?'plus':n<0?'minus':'');sign.textContent=n>0?'Indtægt på '+money(n)+' kr.':n<0?'Udgift på '+money(-n)+' kr.':''};
 const hint=el('small',{className:'bud-note',textContent:'Skriv minus foran en udgift, fx -299. Uden minus er det en indtægt.'});
 const repeat=el('select',{},...repeats.map(([id,label])=>el('option',{value:id,textContent:label})));
 const boxes=months.map((label,i)=>check(label,{checked:cost?own[i+1]!=null:true,value:i+1}));
 const chosen=()=>boxes.filter(([,box])=>box.checked).map(([,box])=>+box.value);
 const inputs=months.map((label,i)=>{const input=el('input',{inputMode:'decimal'});input.setAttribute('aria-label',label+', kr.');if(own[i+1]!=null)input.value=written(own[i+1]);return input});
 const perMonth=el('div',{className:'bud-months'},...inputs.map((input,i)=>el('label',{},months[i],input)));
 const show=()=>{const list=chosen();inputs.forEach((input,i)=>{const used=list.includes(i+1);input.parentElement.hidden=!used;if(used&&!input.value)input.value=amount.value})};
 const matching=()=>{const list=chosen();return repeats.find(([,,step])=>step&&list.length&&String(every(step,(list[0]-1)%step+1))===String(list))?.[0]||'chosen'};
 repeat.value=matching();
 repeat.onchange=()=>{
  const step=repeats.find(([id])=>id===repeat.value)[2];
  if(!step)return;
  // Ny gentagelse begynder i den første valgte måned, ellers i periodens sidste måned.
  const current=chosen(),first=current.length&&current.length<12?(current[0]-1)%step+1:step;
  boxes.forEach(([,box])=>box.checked=every(step,first).includes(+box.value));
  show();
 };
 for(const [,box] of boxes)box.onchange=()=>{repeat.value=matching();show()};
 amount.oninput=()=>{tell();const next=signed(amount.value);inputs.forEach(input=>{if(!input.value||signed(input.value)===typical)input.value=amount.value});if(!Number.isNaN(next))typical=next};
 show();tell();
 const error=el('p',{role:'alert'});
 const submit=async()=>{
  name.setAttribute('aria-invalid',String(!name.value.trim()));
  if(!name.value.trim()){error.textContent='Skriv et navn.';return}
  const amounts={};
  if(!whole)for(const m of chosen()){
   const n=signed(inputs[m-1].value||amount.value);
   const bad=Number.isNaN(n);
   inputs[m-1].setAttribute('aria-invalid',String(bad));amount.setAttribute('aria-invalid',String(bad));
   if(bad){error.textContent='Skriv et beløb, fx 1.250,00.';return}
   amounts[m]=n;
  }
  const target=cost||{id:crypto.randomUUID(),year,amounts:{}};
  const to=data.costs.find(c=>c.id===parent.value);
  if(to&&!parts(to).length&&Object.values(to.amounts).some(a=>Object.keys(a).length)){data.costs.push({id:crypto.randomUUID(),year,section:to.section,parent:to.id,name:'Øvrigt',amounts:to.amounts});to.amounts={}}
  target.name=name.value.trim();target.section=section.value;target.parent=to?.id;
  if(whole)for(const part of parts(target))part.section=target.section;else target.amounts[year]=amounts;
  if(!cost)data.costs.push(target);
  if(to)opened.add(to.id);
  folded.delete(target.section);
  await done('Udgiften er gemt');dialog.close();
 };
 const remove=cost?button('Slet','bud-btn danger',()=>ask('Slet udgiften?',cost.name+(whole?' og dens underposter':'')+' slettes fra budgettet for '+year+'.',()=>{data.costs=data.costs.filter(c=>c!==cost&&c.parent!==cost.id);return done('Udgiften er slettet')})):'';
 popup(cost?'Rediger udgift':'Ny udgift',field('Navn',name),field('Sektion',section),...(whole?[el('small',{className:'bud-note',textContent:'Beløbet er summen af underposterne. Ret dem hver for sig.'})]:[
   field('Del af',parent),moves,field('Beløb, kr.',amount),sign,hint,field('Gentagelse',repeat),
   el('fieldset',{},el('legend',{textContent:'Måneder i '+year}),el('div',{className:'bud-months'},...boxes.map(([label])=>label))),
   el('details',{},el('summary',{textContent:'Beløb måned for måned'}),perMonth)]),
  error,buttons(remove,cancel(),save(submit)));
}
function editSection(section){
 const name=el('input',{value:section?.name||'',maxLength:40});
 const error=el('p',{role:'alert'});
 const count=section?data.costs.filter(c=>c.section===section.id).length:0;
 const remove=section?button('Slet','bud-btn danger',()=>ask('Slet sektionen?',section.name+' slettes'+(count?' med '+count+' udgifter.':'.'),()=>{data.sections.splice(data.sections.indexOf(section),1);data.costs=data.costs.filter(c=>c.section!==section.id);return done('Sektionen er slettet')})):'';
 popup(section?'Rediger sektion':'Ny sektion',field('Navn',name),error,buttons(remove,cancel(),save(async()=>{
  if(!name.value.trim()){name.setAttribute('aria-invalid','true');error.textContent='Skriv et navn.';return}
  if(name.value.trim().toLowerCase()==='ikke budgetteret'){name.setAttribute('aria-invalid','true');error.textContent='Navnet bruges af den faste sektion.';return}
  if(section)section.name=name.value.trim();else data.sections.push({id:crypto.randomUUID(),year,name:name.value.trim()});
  await done('Sektionen er gemt');dialog.close();
 })));
}

const all=months.map((_,i)=>i+1);
const tone=number=>number>0?'plus':number<0?'minus':'';
const cell=(number,className='',empty='')=>el('td',{className:(className+' '+tone(number||0)).trim()},el('span',{textContent:number==null?'':number?money(number):empty}));
let editing=null;
// Cellen ved siden af, over eller under, som kan rettes. Alt andet springes over.
function neighbour(td,key){
 if(key==='ArrowLeft'||key==='ArrowRight'){
  let at=td;
  do at=key==='ArrowLeft'?at.previousElementSibling:at.nextElementSibling;while(at&&!at.dataset.cell);
  return at?.dataset.cell;
 }
 const rows=[...td.closest('table').rows],step=key==='ArrowUp'?-1:1;
 for(let i=td.parentElement.rowIndex+step;rows[i];i+=step){const at=rows[i].cells[td.cellIndex];if(at?.dataset.cell)return at.dataset.cell}
}
const find=key=>root.querySelector('[data-cell="'+key+'"]');
const focusCell=key=>find(key)?.querySelector('button')?.focus();
// Et felt, der får fokus, må ikke ligge skjult bag de faste rækker.
function reveal(node){
 // De faste rækker sættes først på plads efter det, browseren selv har rullet.
 follow();
 const table=node.closest('table'),at=node.getBoundingClientRect();
 const top=table.tHead.rows[0].cells[0].getBoundingClientRect().bottom,bottom=table.tFoot.rows[0].cells[0].getBoundingClientRect().top;
 if(at.bottom>bottom)scrollBy(0,at.bottom-bottom);else if(at.top<top)scrollBy(0,at.top-top);
}
// Et felt, der kan rettes. Piletaster flytter mellem felterne; et tal, Enter eller et klik begynder at rette.
function input(number,key,label,store,className='',empty=''){
 const show=button(number==null?'':number?money(number):empty,'',null,{ariaLabel:label+': '+(number==null?'tom':money(number))});
 const td=el('td',{className:(className+' '+tone(number||0)).trim()},show);
 td.dataset.cell=key;
 const open=typed=>{
  if(editing)return;
  const field=el('input',{value:number==null||!number&&!empty?'':written(number),inputMode:'text',autocomplete:'off',ariaLabel:label});
  const before=field.value;
  const close=()=>{editing=null;td.replaceChildren(show)};
  const commit=()=>{
   if(field.value.trim()===before){close();return true}
   const wrong=store(field.value.trim());
   field.setAttribute('aria-invalid',String(!!wrong));
   if(wrong){announce(wrong);field.title=wrong;return false}
   editing=null;done('Gemt');
   return true;
  };
  field.onkeydown=e=>{
   if(e.key==='Escape'){e.preventDefault();close();show.focus();return}
   let way=e.key==='Enter'?'ArrowDown':e.key==='Tab'?(e.shiftKey?'ArrowLeft':'ArrowRight'):e.key;
   if(!way.startsWith('Arrow'))return;
   // Til siden går markøren først gennem teksten. Er alt markeret, eller står den ved kanten, flyttes der.
   if(e.key==='ArrowLeft'||e.key==='ArrowRight'){
    const from=field.selectionStart,to=field.selectionEnd,size=field.value.length;
    const all=from===0&&to===size,edge=from===to&&(e.key==='ArrowLeft'?from===0:from===size);
    if(!all&&!edge)return;
   }
   const next=neighbour(td,way);
   if(e.key==='Tab'&&!next)return;
   e.preventDefault();
   if(commit())focusCell(next||key);
  };
  field.onblur=()=>{if(editing?.field===field&&!commit())close()};
  editing={field,commit,close};
  td.replaceChildren(field);
  field.focus({preventScroll:true});
  if(typed!=null)field.value=typed;else field.select();
 };
 show.onclick=()=>open();
 show.onfocus=()=>{if(!down)reveal(show)};
 show.onkeydown=e=>{
  if(e.ctrlKey||e.metaKey||e.altKey)return;
  if(e.key.startsWith('Arrow')){e.preventDefault();focusCell(neighbour(td,e.key))}
  else if(/^[\d+\-−,]$/.test(e.key)){e.preventDefault();open(e.key)}
  else if(e.key==='F2'){e.preventDefault();open()}
  else if(e.key==='Delete'||e.key==='Backspace'){e.preventDefault();if(number!=null&&!store('')){done('Slettet');focusCell(key)}}
 };
 // Et klik på et andet felt gemmer det åbne først. Tabellen tegnes om, så det nye felt findes igen.
 show.onmousedown=e=>{
  if(!editing)return;
  e.preventDefault();
  down=false;
  if(!editing.commit())editing.close();
  find(key)?.querySelector('button').click();
 };
 return td;
}
const invalid='Skriv et beløb, fx 1.250,00.';
function grid(){
 const b=budget(),list=range(),rows=balances(),count=active();
 // Måneder før budgettets første tal står tomme, men kan stadig udfyldes.
 const early=m=>m<13-count,at=(m,number)=>early(m)&&!number?null:number;
 const sums=(values,entered)=>{if(entered===false)return none();const total=sum(values),zero=entered?'0,00':'';return [cell(total,'bud-total first',zero),cell(Math.sign(total)*Math.round(Math.abs(total*100)/count+1e-6)/100,'bud-total',zero)]};
 const none=()=>[el('td',{className:'bud-total first'}),el('td',{className:'bud-total'})];
 const month=(m,make)=>make(m);
 const gap=()=>el('tr',{className:'bud-gap',ariaHidden:'true'},el('th'),...all.map(()=>el('td')),...none());
 const head=(...content)=>el('th',{scope:'row'},el('div',{},...content));
 const label=text=>head(el('span',{textContent:text}));
 const row=(text,make,end,className='')=>el('tr',{className},label(text),...all.map(m=>month(m,make)),...end);
 const known=(m,text)=>{
  if(!text){delete b.known[m];return}
  const n=signed(text);
  if(Number.isNaN(n))return invalid;
  b.known[m]=n;
 };
 const transfer=(m,text)=>{const n=text?signed(text):0;if(Number.isNaN(n))return invalid;b.transfer[m]=n};
 const top=el('tbody',{},
  row('Rest fra forrige md.',m=>{const td=input(at(m,rows[m].rest),'rest:'+m,'Rest fra forrige md., '+months[m-1],text=>known(m,text),rows[m].known?'known':'','0,00');if(rows[m].known)td.title='Kendt saldo, skrevet ind';return td},none()),
  row('Overførsel',m=>input(at(m,rows[m].transfer),'transfer:'+m,'Overførsel '+months[m-1],text=>transfer(m,text),'','0,00'),sums(list.map(m=>rows[m].transfer))),
  row('Til rådighed',m=>cell(at(m,rows[m].available),'','0,00'),none()));
 const body=el('tbody');
 const outsideHas=m=>(data.unbudgeted||[]).some(item=>item.amounts[year]?.[m]!=null),anyCost=m=>outsideHas(m)||costsIn(year).some(c=>has(c,m));
 const costRow=(cost,part)=>{
  const own=parts(cost),values=list.map(m=>value(cost,m));
  const fold=own.length?button(opened.has(cost.id)?'▾':'▸','bud-fold',()=>{opened.has(cost.id)?opened.delete(cost.id):opened.add(cost.id);draw();root.querySelector('[data-fold="'+cost.id+'"]').focus({preventScroll:true})},{ariaLabel:(opened.has(cost.id)?'Skjul':'Vis')+' underposter for '+cost.name}):part?'':el('span',{className:'bud-fold'});
  if(own.length){fold.dataset.fold=cost.id;fold.setAttribute('aria-expanded',String(opened.has(cost.id)))}
  const store=(m,text)=>{
   const n=text?signed(text):0;
   if(Number.isNaN(n))return invalid;
   const amounts=cost.amounts[year]??={};
   if(text)amounts[m]=n;else delete amounts[m];
  };
  body.append(el('tr',{className:part?'bud-part':''},head(fold,button(cost.name,'bud-name',()=>editCost(cost),{title:'Rediger '+cost.name})),
   ...all.map(m=>month(m,()=>own.length?cell(has(cost,m)?value(cost,m):null,'','0,00'):input(has(cost,m)?value(cost,m):null,'cost'+cost.id+':'+m,cost.name+', '+months[m-1],text=>store(m,text),'','0,00'))),...sums(values,all.some(m=>has(cost,m)))));
  if(opened.has(cost.id))for(const child of own)costRow(child,true);
 };
 body.append(gap());
 const folder=(id,name)=>{
  const shut=folded.has(id);
  const fold=button(name,'bud-name',()=>{shut?folded.delete(id):folded.add(id);draw();root.querySelector('[data-section="'+id+'"]').focus({preventScroll:true})},{title:shut?'Vis posterne':'Skjul posterne'});
  fold.dataset.section=id;fold.setAttribute('aria-expanded',String(!shut));
  return [shut,el('span',{className:'bud-fold',textContent:shut?'▸':'▾',ariaHidden:'true'}),fold];
 };
 // En sektions overskrift har ingen tal.
 const heading=(...content)=>body.append(el('tr',{className:'bud-section'},head(...content),...all.map(()=>el('td')),...none()));
 // Hver sektion slutter med sin sum, også når den er foldet sammen.
 const subtotal=(name,of,entered)=>{const values=list.map(of);body.append(el('tr',{className:'bud-subtotal'},head(el('span',{className:'bud-fold'}),el('span',{textContent:'I alt '+name.toLowerCase()})),...all.map(m=>cell(entered(m)?of(m):null,'','0,00')),...sums(values,all.some(entered))))};
 for(const section of sectionsOf(year)){
  const [shut,arrow,fold]=folder(section.id,section.name);
  heading(arrow,fold,button('✎','bud-edit bud-end',()=>editSection(section),{ariaLabel:'Rediger sektionen '+section.name}));
  if(!shut)for(const cost of costsOf(section))costRow(cost);
  subtotal(section.name,m=>sum(costsOf(section).map(c=>value(c,m))),m=>costsOf(section).some(c=>has(c,m)));
  body.append(gap());
 }
 // Den faste sektion. Senere kommer budgetkontoens øvrige posteringer her; de kan ikke rettes.
 const [shut,arrow,fold]=folder(0,'Ikke budgetteret');
 heading(arrow,fold);
 if(!shut){
  const found=data.unbudgeted||[];
  for(const item of found){const values=list.map(m=>item.amounts[year]?.[m]||0);body.append(el('tr',{className:'bud-outside'},head(el('span',{className:'bud-fold'}),el('span',{textContent:item.name})),...values.map(v=>cell(v)),...sums(values)))}
  if(!found.length)body.append(el('tr',{className:'bud-outside'},head(el('span',{className:'bud-fold'}),el('span',{textContent:'Ingen posteringer endnu'})),...all.map(()=>el('td')),...none()));
 }
 subtotal('Ikke budgetteret',m=>outside(m),outsideHas);
 return el('div',{className:'bud-scroll',role:'region',ariaLabel:'Budget '+year},el('table',{className:'bud-grid'+(showSums?'':' no-sums')},
  el('thead',{},el('tr',{},el('th',{scope:'col',textContent:'Post'}),...months.map(name=>el('th',{scope:'col',textContent:name})),el('th',{scope:'col',className:'bud-total first',textContent:'Pr. år'}),el('th',{scope:'col',className:'bud-total',textContent:'Pr. md.'}))),
  top,body,
  el('tfoot',{},row('Udgifter i alt',m=>cell(anyCost(m)?rows[m].costs:null,'','0,00'),sums(list.map(m=>rows[m].costs),all.some(anyCost))),
   row('Saldo ultimo',m=>cell(at(m,rows[m].end),'','0,00'),none()))));
}
// Hvor tabellen ruller til siden, følger overskrift og saldo med, når siden rulles.
function fit(){
 const box=root?.querySelector('.bud-scroll');
 if(!box||root.hidden)return;
 box.classList.remove('bud-narrow');
 box.classList.toggle('bud-narrow',box.firstChild.offsetWidth>box.clientWidth+1);
 follow();
}
function follow(){
 const box=root?.querySelector('.bud-scroll');
 if(!box||root.hidden)return;
 const table=box.firstChild,head=[...table.tHead.querySelectorAll('th')],foot=[...table.tFoot.querySelectorAll('th,td')];
 const rect=box.getBoundingClientRect(),room=rect.height-table.tHead.offsetHeight-table.tFoot.offsetHeight;
 const narrow=box.classList.contains('bud-narrow');
 const down=narrow?Math.max(0,Math.min(room,-rect.top)):0,up=narrow?Math.max(-room,Math.min(0,innerHeight-rect.bottom)):0;
 head.forEach(c=>c.style.transform=down?'translateY('+down+'px)':'');
 foot.forEach(c=>c.style.transform=up?'translateY('+up+'px)':'');
}
addEventListener('resize',fit);
addEventListener('scroll',follow,{passive:true});
// Et budgetår oprettes tomt eller som kopi af et andet. Posterne og sektionerne er fælles for årene.
function newYear(){
 const existing=budgetYears();
 const name=el('input',{inputMode:'numeric',maxLength:4,value:existing.length?existing.at(-1)+1:thisYear()});
 const from=el('select',{},el('option',{value:'',textContent:'Tomt budget'}),...existing.map(y=>el('option',{value:y,textContent:'Kopi af '+y})));
 const nearest=()=>{const y=+name.value,before=existing.filter(other=>other<y).at(-1);from.value=before??existing[0]??''};
 nearest();name.oninput=nearest;
 const error=el('p',{role:'alert'});
 popup('Nyt budgetår',field('År',name),field('Start med',from),
  el('small',{className:'bud-note',textContent:'En kopi får det valgte års sektioner, poster og beløb, som derefter rettes hver for sig, og hver måned den overførsel, det år sluttede med. Indtastede saldi kopieres ikke. Et tomt budget har kun Ikke budgetteret.'}),error,
  buttons(cancel(),save(async()=>{
   const y=Number(name.value.trim());
   const wrong=!/^20\d\d$/.test(name.value.trim())?'Skriv et år, fx 2027.':data.years[y]?'Der findes allerede et budget for '+y+'.':'';
   name.setAttribute('aria-invalid',String(!!wrong));
   if(wrong){error.textContent=wrong;return}
   const source=from.value?data.years[from.value]:null;
   if(source)copyRows(sectionsOf(+from.value),costsIn(+from.value),+from.value,y);
   data.years[y]={opening:null,transfer:source?Object.fromEntries(all.map(m=>[m,source.transfer[12]||0])):{},known:{}};
   year=y;
   await done('Budgettet for '+y+' er oprettet');dialog.close();
  })));
}
function removeYear(){
 const gone=year,next=data.years[gone+1];
 ask('Slet budgettet for '+gone+'?','Sektioner, poster, beløb, overførsler, indtastede saldi og links for '+gone+' slettes. Andre år og indstillinger bliver.'+
  (next?' '+(gone+1)+' begynder derefter med '+(next.opening?money(next.opening)+' kr.':'0,00 kr.')+', medmindre en saldo er skrevet ind.':''),async()=>{
  if(!await send('/konti/budget/years/'+gone+'/delete'))return;
  delete data.years[gone];delete revisions[gone];
  for(const key of [...links.keys()])if(key.startsWith(gone+'-'))links.delete(key);
  data.sections=data.sections.filter(section=>section.year!==gone);
  data.costs=data.costs.filter(cost=>cost.year!==gone);
  const left=budgetYears();
  year=left.filter(y=>y<gone).at(-1)??left[0]??thisYear();
  draw();announce('Budgettet for '+gone+' er slettet');
 });
}
function draw(){
 if(!ready){root.replaceChildren(el('p',{className:'notice',role:'status',textContent:failed||'Henter …'}));return}
 const scrolled=root.querySelector('.bud-scroll'),at=scrolled?.scrollLeft||0;
 editing=null;
 const years=budgetYears();
 const pickYear=el('select',{ariaLabel:'År'},...years.map(y=>el('option',{value:y,textContent:y,selected:y===year})));
 pickYear.onchange=()=>{year=+pickYear.value;draw();root.querySelector('select').focus({preventScroll:true})};
 const sumsBox=el('input',{type:'checkbox',checked:showSums});
 sumsBox.onchange=()=>{showSums=sumsBox.checked;localStorage.setItem('alfred.budget.sums',showSums?'1':'0');draw()};
 const bar=el('div',{className:'bud-bar'},...(years.length?[el('label',{},'År',pickYear)]:[]),button('Nyt år','bud-btn',newYear),
  ...(budget()?[button('Slet år','bud-btn',removeYear),el('label',{},sumsBox,'Vis Pr. år og Pr. md.')]:[]),
  ...(budget()?[el('div',{className:'bud-actions'},button('Ny sektion','bud-btn',()=>editSection()),
   button('Ny udgift','bud-btn primary',()=>sectionsOf(year).length?editCost():editSection()))]:[]));
 let content;
 if(budget()){
  content=[grid()];
 }else content=[el('p',{textContent:'Der er intet budget endnu. Opret et med Nyt år. Dine poster og sektioner er her stadig.'})];
 later=false;
 root.replaceChildren(bar,...(failed?[el('p',{className:'notice',role:'alert',textContent:failed})]:[]),...content);
 fit();
 if(at&&root.querySelector('.bud-scroll'))root.querySelector('.bud-scroll').scrollLeft=at;
}
// Gemningerne sendes en ad gangen i den rækkefølge, de blev til. Revisionen afviser en side, der er bagud.
const revisions={};
let queue=Promise.resolve(),waiting=0,failed='';
const redrawAll=()=>{if(!root.hidden)redraw();if(!statusRoot.hidden)status()};
function take(found){
 const years={},sections=[],costs=[];
 for(const key of Object.keys(revisions))delete revisions[key];
 for(const item of found.years){
  revisions[item.year]=item.revision;
  years[item.year]={opening:item.opening,transfer:item.transfer,known:item.known};
  sections.push(...item.sections.map(section=>({...section,year:item.year})));
  costs.push(...item.costs.map(cost=>({...cost,year:item.year,amounts:{[item.year]:cost.amounts}})));
 }
 data={sections,costs,unbudgeted:[],years,today:found.today,account:found.account,accounts:found.accounts,postings:found.postings};
 links.clear();
 for(const link of found.links){
  const key=link.year+'-'+link.month+'-'+(link.cost??'transfer');
  links.set(key,[...(links.get(key)||[]),link.posting]);
 }
 if(!data.years[year])year=pickDefault();
 ready=true;
}
async function load(){
 try{
  const response=await fetch('/konti/budget/data');
  if(!response.ok)throw new Error();
  take(await response.json());
  return true;
 }catch{failed='Budgettet kunne ikke hentes. Prøv igen.';return false}
}
// Et afslag siges højt, og siden henter det gemte igen.
async function send(address,body){
 let said=failure;
 try{
  const response=await fetch(address,body===undefined?{method:'POST'}:{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(body)});
  if(response.ok){failed='';return response.json()}
  said=(await response.json()).error||said;
 }catch{}
 await load();
 failed=said;
 redrawAll();
 announce(said);
}
const yearData=y=>({revision:revisions[y]??0,opening:data.years[y].opening,transfer:data.years[y].transfer,known:data.years[y].known,
 sections:sectionsOf(y).map(({id,name})=>({id,name})),
 costs:costsIn(y).map(cost=>({id:cost.id,section:cost.section,parent:cost.parent??null,name:cost.name,amounts:cost.amounts[y]||{}}))});
function save_(y){
 waiting++;
 root.setAttribute('aria-busy','true');
 const result=queue.then(async()=>{
  if(!data.years[y])return false;
  const saved=await send('/konti/budget/years/'+y,yearData(y));
  if(!saved)return false;
  revisions[y]=saved.revision;
  return true;
 });
 queue=result.catch(()=>false).then(()=>{if(!--waiting)root.removeAttribute('aria-busy')});
 return result;
}
addEventListener('beforeunload',e=>{if(waiting)e.preventDefault()});
// Fanen henter det gemte, hver gang den vises.
async function open(show){
 if(ready)show();
 await queue;
 await load();
 show();
}
// Budget status: det, der ventes på budgetkontoen i en måned, og de posteringer, det er linket til.

const monthNames=['Januar','Februar','Marts','April','Maj','Juni','Juli','August','September','Oktober','November','December'];
let shownYear=null,shownMonth=null;
// Hver forventet linje kan have flere posteringer; en postering hører kun til én linje.
const two=n=>String(n).padStart(2,'0');
const iso=date=>date.toISOString().slice(0,10);
const dayText=text=>new Date(text+'T00:00:00Z').toLocaleDateString('da-DK',{weekday:'short',day:'numeric',month:'short',year:'numeric',timeZone:'UTC'});
const plus=v=>(v>0?'+':v<0?'−':'')+money(Math.abs(v));
const posted=()=>data.postings.filter(posting=>posting.account===data.account);
// Kun poster med et beløb i måneden. En post med underposter er én linje, for banken trækker den typisk samlet.
function expected(y,m){
 const list=[];
 const transfer=data.years[y]?.transfer[m];
 if(transfer)list.push({key:y+'-'+m+'-transfer',cost:null,name:'Overførsel',note:'Til budgetkontoen',amount:transfer});
 for(const section of sectionsOf(y))for(const cost of costsOf(section)){
  const amount=value(cost,m,y);
  if(amount)list.push({key:y+'-'+m+'-'+cost.id,cost:cost.id,name:cost.name,amount,note:[section.name,parts(cost).filter(part=>value(part,m,y)).map(part=>part.name).join(', ')].filter(Boolean).join(' · ')});
 }
 return list;
}
// Posteringer, der allerede er brugt, med navnet på linjen. Forsvinder linjen, er de fri igen.
function taken(){
 const used=new Map();
 for(const [key,ids] of links){
  const [y,m]=key.split('-').map(Number),line=expected(y,m).find(item=>item.key===key);
  if(line)for(const id of ids)used.set(id,{key,text:line.name+', '+monthNames[m-1].toLowerCase()+' '+y});
 }
 return used;
}
function status(){
 const years=budgetYears(),now=today();
 if(!years.includes(shownYear)){
  shownYear=years.includes(now.getUTCFullYear())?now.getUTCFullYear():years.filter(y=>y<now.getUTCFullYear()).at(-1)??years[0]??null;
  shownMonth=shownYear===now.getUTCFullYear()?now.getUTCMonth()+1:shownYear<now.getUTCFullYear()?12:1;
 }
 if(!ready||failed&&!years.length){statusRoot.replaceChildren(el('p',{className:'notice',role:'status',textContent:failed||'Henter …'}));return}
 if(shownYear==null){statusRoot.replaceChildren(el('div',{className:'ledger'},el('p',{textContent:'Der er intet budget endnu. Opret et under Budget.'})));return}
 const pick=(label,list,current,run)=>{
  const select=el('select',{ariaLabel:label},...list.map(([v,text])=>el('option',{value:v,textContent:text,selected:v===current})));
  select.onchange=()=>{run(+select.value);status();statusRoot.querySelector('select[aria-label="'+label+'"]').focus()};
  return el('label',{},label,select);
 };
 const bar=el('div',{className:'stat-bar'},pick('År',years.map(y=>[y,y]),shownYear,v=>shownYear=v),
  pick('Måned',monthNames.map((name,i)=>[i+1,name]),shownMonth,v=>shownMonth=v));
 const all=posted(),lines=expected(shownYear,shownMonth);
 const linkedTo=line=>(links.get(line.key)||[]).map(id=>data.postings.find(tx=>tx.id===id)).filter(Boolean);
 const row=(line,i)=>{
  const linked=linkedTo(line);
  const tag=button(linked.length?'✓ Link':'+ Link','state '+(linked.length?'matched':'none'),()=>openStatus(line),
   {ariaLabel:(linked.length?'Vis link for ':'Tilknyt postering til ')+line.name});
  tag.dataset.line=line.key;tag.setAttribute('aria-haspopup','dialog');
  return el('li',{className:'tx listrow'+(i%2?'':' band')},el('span',{className:'name',textContent:line.name}),
   el('span',{className:'meta'},el('span',{textContent:line.note}),...linked.map(tx=>el('span',{className:'stat-linked',textContent:dayText(tx.date)+' · '+tx.name+' · '+plus(tx.value)}))),
   el('span',{className:'status'},tag),el('span',{className:'amount '+(line.amount>0?'pos':'neg'),textContent:plus(line.amount)}));
 };
 const group=(title,list,empty)=>el('div',{className:'ledger listbox',role:'region',ariaLabel:title},el('h2',{textContent:title}),
  list.length?el('ul',{},...list.map(row)):el('p',{textContent:empty}));
 statusRoot.replaceChildren(bar,...(lines.length?[
  group('Gennemført',lines.filter(line=>linkedTo(line).length),'Intet er linket endnu.'),
  group('Afventer',lines.filter(line=>!linkedTo(line).length),'Alt er linket.')
 ]:[el('div',{className:'ledger listbox'},el('p',{textContent:'Der er ingen forventede poster i '+monthNames[shownMonth-1].toLowerCase()+' '+shownYear+'.'}))]));
}
const dmy=date=>two(date.getUTCDate())+'-'+two(date.getUTCMonth()+1)+'-'+date.getUTCFullYear();
const parsed=text=>{
 if(!text.trim())return '';
 const found=text.trim().match(/^(\d{2})-(\d{2})-(\d{4})$/);
 if(!found)return null;
 const date=new Date(Date.UTC(found[3],found[2]-1,found[1]));
 return dmy(date)===text.trim()?iso(date):null;
};
function openStatus(line){
 matchDialog.className='';
 matchDialog.returnFocus=()=>statusRoot.querySelector('button[data-line="'+line.key+'"]');
 const close=button('Luk','',()=>matchDialog.close(),{autofocus:true});
 const all=posted(),mine=links.get(line.key)||[];
 matchDialog.replaceChildren(el('div',{className:'row'},el('h2',{id:'match-title',textContent:'Posteringer til '+line.name}),close),
  el('p',{textContent:monthNames[shownMonth-1]+' '+shownYear+' · budgetteret '+plus(line.amount)+' kr.'}));
  for(const tx of mine.map(id=>data.postings.find(each=>each.id===id)).filter(Boolean)){
  const remove=button('Fjern link','unlink',()=>work(remove,async()=>{
   if(await send('/konti/budget/links/'+tx.id+'/delete')){await load();status();openStatus(line);announce('Linket er fjernet.')}else matchDialog.close();
  }),{ariaLabel:'Fjern link til '+tx.name+', '+dayText(tx.date)});
  matchDialog.append(el('div',{className:'stat-have'},el('div',{textContent:'✓ '+dayText(tx.date)+' · '+tx.name+' · '+plus(tx.value)+' kr.'}),remove));
 }
 // Datoerne starter en uge før og efter måneden, for betalinger kan skride.
 const from=dateField('Fra dato','fra'),to=dateField('Til dato','til');
 from.value=dmy(new Date(Date.UTC(shownYear,shownMonth-1,-6)));
 to.value=dmy(new Date(Date.UTC(shownYear,shownMonth,7)));
 const flow=flowList('Alle posteringer'),term=searchField('Tekst eller beløb'),{minimum,maximum,read}=amountRange();
 const filters=browse([['Vis',flow],['Tekst',term],['Fra dato',from],['Til dato',to],['Min. beløb',minimum],['Maks. beløb',maximum]],()=>{
  const {wrong,holds}=read(),first=parsed(from.value),last=parsed(to.value);
  if(wrong)return el('p',{className:'line-error',textContent:wrong});
  if(first===null||last===null)return el('p',{className:'line-error',textContent:'Skriv datoer som dd-mm-åååå.'});
  const used=taken();
  const items=all.filter(tx=>!mine.includes(tx.id)&&(!first||tx.date>=first)&&(!last||tx.date<=last)&&holds(tx.value)
   &&(!flow.value||Math.sign(tx.value)===Number(flow.value))&&found(term,dayText(tx.date),tx.name,plus(tx.value),money(Math.abs(tx.value))))
   .sort((a,b)=>b.date.localeCompare(a.date));
  if(!items.length)return el('p',{textContent:'Ingen posteringer på kontoen matcher.'});
  const table=chooseTable(['Dato','Tekst','Beløb'],items.map(tx=>({date:dayText(tx.date),what:tx.name,amount:plus(tx.value),amountClass:tx.value>0?'pos':'neg',
   note:used.has(tx.id)?'Brugt på '+used.get(tx.id).text:'',label:dayText(tx.date)+', '+tx.name+', '+plus(tx.value)+' kr.',
   pick:e=>work(e.currentTarget,async()=>{
    const saved=await send('/konti/budget/links',{posting:tx.id,year:shownYear,month:shownMonth,cost:line.cost});
    if(saved){await load();status()}
    matchDialog.close();
    if(saved)announce('Linket er gemt.');
   })})));
  table.classList.add('single');
  [...table.tBodies[0].rows].forEach((row,i)=>{
   if(!used.has(items[i].id))return;
   const choose=row.querySelector('button');
   row.className='used';row.onclick=null;choose.disabled=true;delete choose.dataset.op;
  });
  return table;
 });
 matchDialog.append(...filters);
 if(!matchDialog.open)matchDialog.showModal();
 else close.focus();
}
const tab=index=>{if(index===2)open(draw);if(index===3)open(status)};
document.addEventListener('econ-tab',e=>tab(e.detail));
if(root)tab(['#budget','#budgetstatus'].indexOf(location.hash)+2||0);
// Kontoen, som budgettets udgifter findes på, vælges under Indstillinger.
const budgetAccount=document.querySelector('#budget-account');
if(budgetAccount)load().then(found=>{
 if(!found)return;
 budgetAccount.append(...(data.account==null?[el('option',{value:'',textContent:'Ikke valgt'})]:[]),...data.accounts.map(account=>el('option',{value:account.id,textContent:account.name})));
 budgetAccount.value=data.account??'';
 budgetAccount.disabled=!data.accounts.length;
 budgetAccount.onchange=async()=>{
  if(!budgetAccount.value)return;
  if(await send('/konti/budget/account',{account:Number(budgetAccount.value)}))announce('Budgetkontoen er gemt');
  else budgetAccount.value=data.account??'';
 };
});
})();
