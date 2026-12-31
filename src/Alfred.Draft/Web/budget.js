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

const today=()=>new Date((server.today||new Date().toISOString().slice(0,10))+'T00:00:00Z');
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
const blank=()=>({sections:[],costs:[],unbudgeted:[],years:{}});
// data er arket, der rettes i; saved er det, der ligger i databasen, og som Budget status viser.
let data=blank(),saved=blank(),server={today:null,account:null,accounts:[],postings:[]},ready=false,failed='';
const budgetYears=()=>Object.keys(data.years).map(Number).sort((a,b)=>a-b);
const pickDefault=()=>data.years[thisYear()]||!budgetYears().length?thisYear():budgetYears().at(-1);
let year=null,showSums=localStorage.getItem('alfred.budget.sums')!=='0';
// Læser i det gemte budget med de samme funktioner som i arket.
const fromSaved=run=>{const draft=data;data=saved;try{return run()}finally{data=draft}};
// Kun det, der kan ses i arket, tæller som en ændring: en tom måned og en overførsel på 0 er det samme som ingen.
const written_=d=>JSON.stringify([d.sections.map(s=>[s.id,s.year,s.name]),
 d.costs.map(c=>[c.id,c.year,c.section,c.parent||0,c.name,Object.entries(c.amounts[c.year]||{})]),
 Object.entries(d.years).map(([y,b])=>[y,b.opening??null,Object.entries(b.transfer).filter(([,v])=>v),Object.entries(b.known),!!b.replaced])]);
// En låst måned kan brugeren ikke rette under Budget. Budget status, som er Alfred selv, må stadig. Gemt med det samme.
const locked=new Set();
const isLocked=(y,m)=>locked.has(y+'-'+m);
const lockedMonths=y=>Array.from({length:12},(_,i)=>i+1).filter(m=>isLocked(y,m));
// Posteringer, der bare er gået gennem kontoen, kan undertrykkes. Det gemmes straks, ligesom links.
const suppressed=new Set();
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
const save=(run,text='Gem')=>{const node=button(text,'bud-btn primary',()=>work(node,run));node.dataset.op='';return node};
const buttons=(...list)=>el('div',{className:'bud-buttons'},...list);
const field=(label,node)=>{node.setAttribute('aria-label',label);return el('label',{},label,node)};
const check=(label,properties)=>{const input=el('input',{type:'checkbox',...properties});return [el('label',{className:'bud-check'},input,label),input]};
// Det, der ville ændre en låst måned fra Budget, afvises.
const refuse=what=>popup('Måneden er låst',el('p',{textContent:what+' Intet er ændret. Lås måneden op under Budget status, hvis det skal ændres.'}),buttons(button('Luk','bud-btn',()=>dialog.close(),{autofocus:true})));
const inLocked=cost=>lockedMonths(year).some(m=>has(cost,m));
function ask(title,text,run){
 const yes=button('Slet','bud-btn danger',()=>work(yes,async()=>{await run();dialog.close()}));
 yes.dataset.op='';
 popup(title,el('p',{textContent:text}),buttons(cancel(),yes));
}
// Mens musen er nede, tegnes der ikke om: så ville det, der klikkes på, forsvinde under klikket.
let down=false,later=false;
const redraw=()=>{if(down)later=true;else draw()};
const flush=()=>{if(later&&!dialog.open)draw()};
document.addEventListener('mousedown',()=>down=true,true);
document.addEventListener('mouseup',()=>{down=false;setTimeout(flush)},true);
dialog.addEventListener('close',()=>setTimeout(flush));
// En celle, der står åben med et nyt indhold, er også en ændring.
const pending=()=>!!editing&&editing.field.value.trim()!==editing.before;
// Kun det valgte år kan have ændringer, der ikke er gemt: før et andet år vises, spørges der.
const slice=(d,y)=>({sections:d.sections.filter(s=>s.year===y),costs:d.costs.filter(c=>c.year===y),years:d.years[y]?{[y]:d.years[y]}:{}});
function copyYear(from,to,y){
 const rows=structuredClone(slice(from,y));
 to.sections=[...to.sections.filter(s=>s.year!==y),...rows.sections];
 to.costs=[...to.costs.filter(c=>c.year!==y),...rows.costs];
 if(rows.years[y])to.years[y]=rows.years[y];else delete to.years[y];
}
const changed=y=>written_(slice(data,y))!==written_(slice(saved,y));
const dirty=()=>pending()||changed(year);
// Revisionen, som det gemte har nu, og den, arket er bygget på. Er de to ikke ens, afvises Gem, så intet overskrives.
const revisions={},based={};
const yearData=(d,y,revision)=>({revision,opening:d.years[y].opening,transfer:d.years[y].transfer,known:d.years[y].known,replaced:!!d.years[y].replaced,
 sections:d.sections.filter(s=>s.year===y).map(({id,name})=>({id,name})),
 costs:d.costs.filter(c=>c.year===y).map(c=>({id:c.id,section:c.section,parent:c.parent??null,name:c.name,amounts:c.amounts[y]||{}}))});
async function saveYear(){
 const y=year,sent=structuredClone(slice(data,y)),replaced=!!sent.years[y].replaced;
 const answer=await send('/konti/budget/years/'+y,yearData(sent,y,based[y]??0),y);
 if(!answer)return false;
 delete sent.years[y].replaced;delete data.years[y]?.replaced;
 copyYear(sent,saved,y);revisions[y]=based[y]=answer.revision;
 // Et indlæst regneark tager årets links med sig.
 if(replaced)await load();
 mark();
 return true;
}
// En handling fra Budget status gemmes straks i det gemte år, og lægges i arket uden at gemme arkets andre ændringer.
async function act(y,change,extra={}){
 const next=structuredClone(slice(saved,y));
 change(next);
 const answer=await send('/konti/budget/years/'+y,{...yearData(next,y,revisions[y]),...extra});
 if(!answer)return false;
 if(based[y]===revisions[y])based[y]=answer.revision;
 revisions[y]=answer.revision;
 change(data);
 copyYear(next,saved,y);
 await load();
 mark();
 return true;
}
function leave(go){
 if(editing&&!editing.commit())editing.close();
 if(!dirty()){go();return}
 const keepIt=button('Gem','bud-btn primary',()=>work(keepIt,async()=>{
  const ok=await saveYear();dialog.close();
  if(ok){done('Budgettet er gemt');go()}
 }));
 const drop=button('Kassér','bud-btn danger',()=>{copyYear(saved,data,year);based[year]=revisions[year];if(!data.years[year])year=pickDefault();done('Ændringerne er kasseret');dialog.close();go()});
 keepIt.dataset.op=drop.dataset.op='';
 popup('Gem ændringerne i '+year+'?',el('p',{textContent:'Der er ændringer i '+year+', som ikke er gemt. Gem dem eller kassér dem, før du går til et andet år.'}),buttons(cancel(),drop,keepIt));
}
// Knappen og teksten er de samme fra tegning til tegning, så spinneren bliver stående.
const unsavedNote=el('span',{className:'bud-unsaved',role:'status'});
const saveAll=button('Gem','bud-btn primary bud-save',()=>{
 if(editing&&!editing.commit())editing.close();
 work(saveAll,async()=>{if(await saveYear())done('Budgettet er gemt')});
});
saveAll.dataset.op='';
function mark(){
 const unsaved=ready&&dirty();
 saveAll.disabled=!unsaved;
 unsavedNote.textContent=unsaved?'Ikke gemte ændringer':'';
 unsavedNote.hidden=!unsaved;
}
addEventListener('beforeunload',e=>{if(waiting||ready&&dirty())e.preventDefault()});
const done=text=>{redraw();mark();announce(text)};


const repeats=[['all','Hver måned',1],['quarter','Hvert kvartal',3],['half','Hvert halve år',6],['year','Hvert år',12],['chosen','Valgte måneder',0]];
const every=(step,first)=>step?Array.from({length:12},(_,i)=>i+1).filter(m=>(m-first)%step===0):[];
const usual=values=>[...values].sort((a,b)=>values.filter(v=>v===b).length-values.filter(v=>v===a).length)[0];
// from: en ny udgift ud fra en postering i Budget status. Den læser det gemte budget.
function editCost(cost,from){
 const source=from?saved:data,of=from?from.year:year,under=c=>source.costs.filter(x=>x.parent===c.id);
 const own=cost?cost.amounts[of]||{}:{},whole=cost&&parts(cost).length>0;
 const name=el('input',{value:cost?.name||'',maxLength:60});
 const section=el('select',{},...source.sections.filter(s=>s.year===of).map(s=>el('option',{value:s.id,textContent:s.name,selected:s.id===cost?.section})));
 const parent=el('select',{});
 const listParents=()=>{
  const list=source.costs.filter(c=>c.section===section.value&&!c.parent&&c!==cost);
  parent.replaceChildren(el('option',{value:'',textContent:'Ingen, en post for sig'}),...list.map(c=>el('option',{value:c.id,textContent:c.name,selected:c.id===cost?.parent})));
 };
 listParents();
 const moves=el('small',{className:'bud-note'});
 parent.onchange=()=>{
  const to=source.costs.find(c=>c.id===parent.value);
  moves.textContent=to&&!under(to).length&&Object.values(to.amounts).some(a=>Object.keys(a).length)?'Det, der står på '+to.name+' i dag, beholdes som underposten “Øvrigt”.':'';
 };
 section.onchange=()=>{listParents();parent.onchange()};
 let typical=from?from.amount:usual(Object.values(own));
 const amount=el('input',{inputMode:'text',value:written(typical)});
 // Fortegnet gør det til en udgift eller en indtægt; det siges under feltet.
 const sign=el('div',{className:'bud-sign'});
 const tell=()=>{const n=signed(amount.value);sign.className='bud-sign '+(n>0?'plus':n<0?'minus':'');sign.textContent=n>0?'Indtægt på '+money(n)+' kr.':n<0?'Udgift på '+money(-n)+' kr.':''};
 const hint=el('small',{className:'bud-note',textContent:'Skriv minus foran en udgift, fx -299. Uden minus er det en indtægt.'});
 const repeat=el('select',{},...repeats.map(([id,label])=>el('option',{value:id,textContent:label})));
 const shut=from?[]:lockedMonths(year);
 const boxes=months.map((label,i)=>check(label,{checked:cost?own[i+1]!=null:from?i+1===from.month:!shut.includes(i+1),disabled:!!from&&i+1<from.month||shut.includes(i+1),value:i+1}));
 // Fra Budget status kan en gentagelse aldrig nå måneder før den viste.
 const repeated=(step,first)=>every(step,first).filter(m=>!from||m>=from.month);
 const chosen=()=>boxes.filter(([,box])=>box.checked).map(([,box])=>+box.value);
 const inputs=months.map((label,i)=>{const input=el('input',{inputMode:'decimal',disabled:shut.includes(i+1)});input.setAttribute('aria-label',label+', kr.');if(own[i+1]!=null)input.value=written(own[i+1]);return input});
 const perMonth=el('div',{className:'bud-months'},...inputs.map((input,i)=>el('label',{},months[i],input)));
 const show=()=>{const list=chosen();inputs.forEach((input,i)=>{const used=list.includes(i+1);input.parentElement.hidden=!used;if(used&&!input.value)input.value=amount.value})};
 const matching=()=>{const list=chosen();return repeats.find(([,,step])=>step&&list.length&&String(repeated(step,(list[0]-1)%step+1))===String(list))?.[0]||'chosen'};
 repeat.value=matching();
 repeat.onchange=()=>{
  const step=repeats.find(([id])=>id===repeat.value)[2];
  if(!step)return;
  // Ny gentagelse begynder i den første valgte måned, ellers i periodens sidste måned.
  const current=chosen(),first=from?from.month:current.length&&current.length<12?(current[0]-1)%step+1:step;
  boxes.forEach(([,box])=>{if(!shut.includes(+box.value))box.checked=repeated(step,first).includes(+box.value)});
  show();
 };
 for(const [,box] of boxes)box.onchange=()=>{repeat.value=matching();show()};
 amount.oninput=()=>{tell();const next=signed(amount.value);inputs.forEach((input,i)=>{if(!shut.includes(i+1)&&(!input.value||signed(input.value)===typical))input.value=amount.value});if(!Number.isNaN(next))typical=next};
 show();tell();
 const error=el('p',{role:'alert'});
 const submit=()=>{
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
  for(const m of shut)if(own[m]!=null)amounts[m]=own[m];else delete amounts[m];
  // En anden sektion eller post ændrer summerne i de låste måneder.
  if(cost&&inLocked(cost)&&(section.value!==cost.section||(parent.value||null)!==(cost.parent??null)))return refuse(cost.name+' har beløb i en låst måned og kan ikke flyttes.');
  if(from){
   if(!chosen().includes(from.month)){error.textContent='Vælg også '+months[from.month-1]+', som posteringen hører til.';return}
   return from.create({name:name.value.trim(),section:section.value,parent:parent.value||undefined,amounts}).then(()=>dialog.close());
  }
  const target=cost||{id:crypto.randomUUID(),year,amounts:{}};
  const to=data.costs.find(c=>c.id===parent.value);
  if(to&&!parts(to).length&&Object.values(to.amounts).some(a=>Object.keys(a).length)){data.costs.push({id:crypto.randomUUID(),year,section:to.section,parent:to.id,name:'Øvrigt',amounts:to.amounts});to.amounts={}}
  target.name=name.value.trim();target.section=section.value;target.parent=to?.id;
  if(whole)for(const part of parts(target))part.section=target.section;else target.amounts[year]=amounts;
  if(!cost)data.costs.push(target);
  if(to)opened.add(to.id);
  folded.delete(target.section);
  dialog.close();done('Udgiften er ændret');
 };
 const remove=cost?button('Slet','bud-btn danger',()=>inLocked(cost)?refuse(cost.name+' har beløb i en låst måned og kan ikke slettes.'):ask('Slet udgiften?',cost.name+(whole?' og dens underposter':'')+' slettes fra budgettet for '+year+'.',()=>{data.costs=data.costs.filter(c=>c!==cost&&c.parent!==cost.id);done('Udgiften er slettet')})):'';
 popup(cost?'Rediger udgift':'Ny udgift',field('Navn',name),field('Sektion',section),...(whole?[el('small',{className:'bud-note',textContent:'Beløbet er summen af underposterne. Ret dem hver for sig.'})]:[
   field('Del af',parent),moves,field('Beløb, kr.',amount),sign,hint,field('Gentagelse',repeat),
   el('fieldset',{},el('legend',{textContent:'Måneder i '+of}),el('div',{className:'bud-months'},...boxes.map(([label])=>label))),
   el('details',{},el('summary',{textContent:'Beløb måned for måned'}),perMonth)]),
  error,buttons(remove,cancel(),save(submit,from?'Gem':'OK')));
}
function editSection(section){
 const name=el('input',{value:section?.name||'',maxLength:40});
 const error=el('p',{role:'alert'});
 const count=section?data.costs.filter(c=>c.section===section.id).length:0;
 const remove=section?button('Slet','bud-btn danger',()=>data.costs.some(c=>c.section===section.id&&inLocked(c))?refuse(section.name+' har beløb i en låst måned og kan ikke slettes.'):ask('Slet sektionen?',section.name+' slettes'+(count?' med '+count+' udgifter.':'.'),()=>{data.sections.splice(data.sections.indexOf(section),1);data.costs=data.costs.filter(c=>c.section!==section.id);done('Sektionen er slettet')})):'';
 popup(section?'Rediger sektion':'Ny sektion',field('Navn',name),error,buttons(remove,cancel(),save(()=>{
  if(!name.value.trim()){name.setAttribute('aria-invalid','true');error.textContent='Skriv et navn.';return}
  if(name.value.trim().toLowerCase()==='ikke budgetteret'){name.setAttribute('aria-invalid','true');error.textContent='Navnet bruges af den faste sektion.';return}
  if(section)section.name=name.value.trim();else data.sections.push({id:crypto.randomUUID(),year,name:name.value.trim()});
  dialog.close();done('Sektionen er ændret');
 },'OK')));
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
  const close=()=>{editing=null;td.replaceChildren(show);mark()};
  const commit=()=>{
   if(field.value.trim()===before){close();return true}
   const wrong=store(field.value.trim());
   field.setAttribute('aria-invalid',String(!!wrong));
   if(wrong){announce(wrong);field.title=wrong;return false}
   editing=null;done('Ændret');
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
  editing={field,commit,close,before};
  field.oninput=mark;
  td.replaceChildren(field);
  field.focus({preventScroll:true});
  if(typed!=null)field.value=typed;else field.select();
  mark();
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
 // En låst måneds felter vises, men kan ikke rettes.
 const field_=(m,number,key,label,store,className='',empty='')=>isLocked(year,m)?cell(number,className,empty):input(number,key,label,store,className,empty);
 const top=el('tbody',{},
  row('Rest fra forrige md.',m=>{const td=field_(m,at(m,rows[m].rest),'rest:'+m,'Rest fra forrige md., '+months[m-1],text=>known(m,text),rows[m].known?'known':'','0,00');if(rows[m].known)td.title='Kendt saldo, skrevet ind';return td},none()),
  row('Overførsel',m=>field_(m,at(m,rows[m].transfer),'transfer:'+m,'Overførsel '+months[m-1],text=>transfer(m,text),'','0,00'),sums(list.map(m=>rows[m].transfer))),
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
   ...all.map(m=>month(m,()=>own.length?cell(has(cost,m)?value(cost,m):null,'','0,00'):field_(m,has(cost,m)?value(cost,m):null,'cost'+cost.id+':'+m,cost.name+', '+months[m-1],text=>store(m,text),'','0,00'))),...sums(values,all.some(m=>has(cost,m)))));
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
  el('thead',{},el('tr',{},el('th',{scope:'col',textContent:'Post'}),...months.map((name,i)=>{
    if(!isLocked(year,i+1))return el('th',{scope:'col',textContent:name});
    const icon=el('span',{className:'bud-lock',ariaHidden:'true'});
    icon.innerHTML='<svg viewBox="0 0 12 14"><path d="M3 6V4a3 3 0 0 1 6 0v2M2 6h8v7H2Z"/></svg>';
    return el('th',{scope:'col',ariaLabel:name+', låst',title:'Låst'},icon,el('span',{className:'bud-month',textContent:name}));
   }),el('th',{scope:'col',className:'bud-total first',textContent:'Pr. år'}),el('th',{scope:'col',className:'bud-total',textContent:'Pr. md.'}))),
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
  buttons(cancel(),save(()=>{
   const y=Number(name.value.trim());
   const wrong=!/^20\d\d$/.test(name.value.trim())?'Skriv et år, fx 2027.':data.years[y]?'Der findes allerede et budget for '+y+'.':'';
   name.setAttribute('aria-invalid',String(!!wrong));
   if(wrong){error.textContent=wrong;return}
   dialog.close();
   leave(()=>{
   const source=from.value?data.years[from.value]:null;
   if(source)copyRows(sectionsOf(+from.value),costsIn(+from.value),+from.value,y);
   data.years[y]={opening:null,transfer:source?Object.fromEntries(all.map(m=>[m,source.transfer[12]||0])):{},known:{}};
   year=y;
   // Et nyt år gemmes straks, uden at andre ændringer gemmes med.
   draw();
   send('/konti/budget/years/'+y,yearData(data,y,0),y).then(answer=>{
    if(!answer)return;
    revisions[y]=based[y]=answer.revision;copyYear(data,saved,y);
    done('Budgettet for '+y+' er oprettet');
   });
   });
  })));
}
function removeYear(){
 if(lockedMonths(year).length)return refuse('Budgettet for '+year+' har en låst måned og kan ikke slettes.');
 const gone=year,next=data.years[gone+1];
 ask('Slet budgettet for '+gone+'?','Sektioner, poster, beløb, overførsler, indtastede saldi og links for '+gone+' slettes. Andre år og indstillinger bliver.'+
  (next?' '+(gone+1)+' begynder derefter med '+(next.opening?money(next.opening)+' kr.':'0,00 kr.')+', medmindre en saldo er skrevet ind.':''),async()=>{
  if(!await send('/konti/budget/years/'+gone+'/delete'))return;
  for(const key of [...links.keys()])if(key.startsWith(gone+'-'))links.delete(key);
  for(const d of [data,saved]){
   delete d.years[gone];
   d.sections=d.sections.filter(section=>section.year!==gone);
   d.costs=d.costs.filter(cost=>cost.year!==gone);
  }
  delete revisions[gone];delete based[gone];
  const left=budgetYears();
  year=left.filter(y=>y<gone).at(-1)??left[0]??thisYear();
  done('Budgettet for '+gone+' er slettet');
 });
}
// Excel. Filen læses og skrives på serveren; et indlæst budget venter på Gem.
const refused='Filen har ikke samme opbygning som budgetarket. Intet er ændret.';
async function readBook(file){
 try{
  const response=await fetch('/konti/budget/import',{method:'POST',headers:{'Content-Type':'application/octet-stream'},body:file});
  const answer=await response.json();
  return response.ok?answer:{error:answer.error||failure};
 }catch{return {error:'Regnearket kunne ikke læses. Prøv igen.'}}
}
function importBook(){
 const name=el('input',{inputMode:'numeric',maxLength:4,value:data.years[year]?year:thisYear()});
 const file=el('input',{type:'file',accept:'.xlsx'});
 const error=el('p',{role:'alert'});
 const load_=(y,read)=>{
  data.sections=[...data.sections.filter(row=>row.year!==y),...read.sections.map(row=>({...row,year:y}))];
  data.costs=[...data.costs.filter(row=>row.year!==y),...read.costs.map(cost=>({...cost,year:y,amounts:{[y]:cost.amounts}}))];
  data.years[y]={opening:null,transfer:read.transfer,known:read.known,replaced:!!saved.years[y]};
  based[y]??=revisions[y]??0;
  year=y;dialog.close();done('Indlæst. Tryk Gem for at gemme.');
 };
 popup('Importér fra Excel',field('Regneark',file),field('År',name),
  el('small',{className:'bud-note',textContent:'Regnearket skal være bygget op som budgetarket. Intet gemmes, før du trykker Gem.'}),error,
  buttons(cancel(),save(async()=>{
   const y=Number(name.value.trim()),chosen=file.files[0];
   let wrong=!chosen?'Vælg en fil.':!/\.xlsx$/i.test(chosen.name)?refused:!/^20\d\d$/.test(name.value.trim())?'Skriv et år, fx 2027.':'';
   error.textContent=wrong;
   if(wrong)return;
   if(lockedMonths(y).length)return refuse('Budgettet for '+y+' har en låst måned og kan ikke erstattes af et regneark.');
   const read=await readBook(chosen);
   if(read.error){error.textContent=read.error;return}
   const go=()=>{
    if(!data.years[y])return load_(y,read);
    const replace=save(()=>load_(y,read),'Erstat');
    popup('Erstat budgettet for '+y+'?',el('p',{textContent:'Sektioner, poster, beløb, overførsler og saldi for '+y+' erstattes af regnearkets, og links i Budget status for året forsvinder, når du trykker Gem.'}),buttons(cancel(),replace));
   };
   if(y===year)return go();
   dialog.close();leave(go);
  },'Importér')));
}
function exportBook(){
 // Kolonnerne begynder i årets første måned med et beløb, og Pr. md. deler med antallet.
 const count=active(),first=months[12-count],y=year;
 const download=button('Eksportér','bud-btn primary',async()=>{
  const file=await work(download,async()=>{
   const body={...yearData(data,y,0),opening:balances(y)[13-count].rest};
   try{
    const response=await fetch('/konti/budget/years/'+y+'/export',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(body)});
    if(response.ok)return response.blob();
   }catch{}
   announce('Regnearket kunne ikke dannes. Prøv igen.');
  });
  if(!file)return;
  dialog.close();
  // Hentes, når spinneren er væk: så længe noget kører, standses alle klik, også dette.
  const link=el('a',{href:URL.createObjectURL(file),download:'budget-'+y+'.xlsx'});
  document.body.append(link);link.click();link.remove();
  setTimeout(()=>URL.revokeObjectURL(link.href),60000);
  announce('Filen er hentet.');
 });
 download.dataset.op='';
 popup('Eksportér til Excel',
  el('p',{textContent:'budget-'+y+'.xlsx: budgettet for '+y+', som det vises her, også ændringer, der ikke er gemt. Summer og saldo står som formler, så de følger med, når et tal rettes i Excel.'}),
  el('p',{textContent:'Kolonner: '+first+'–Dec, og Pr. md. er Pr. år divideret med '+count+'. Øverst står den faste månedlige overførsel, sat til Decembers budgetterede overførsel, som December henviser til.'}),
  el('p',{textContent:'Udseende som budgetarket: grøn over nul, orange under nul og grå sektionsoverskrifter. Underposter er grupperet og skjult.'}),
  buttons(cancel(),download));
}
function draw(){
 if(!ready){root.replaceChildren(el('p',{className:'notice',role:'status',textContent:failed||'Henter …'}));return}
 const scrolled=root.querySelector('.bud-scroll'),at=scrolled?.scrollLeft||0;
 editing=null;
 const years=budgetYears();
 const pickYear=el('select',{ariaLabel:'År'},...years.map(y=>el('option',{value:y,textContent:y,selected:y===year})));
 pickYear.onchange=()=>{
  const to=+pickYear.value;pickYear.value=year;
  leave(()=>{year=to;draw();root.querySelector('select').focus({preventScroll:true})});
 };
 const sumsBox=el('input',{type:'checkbox',checked:showSums});
 sumsBox.onchange=()=>{showSums=sumsBox.checked;localStorage.setItem('alfred.budget.sums',showSums?'1':'0');draw()};
 const bar=el('div',{className:'bud-bar'},...(years.length?[el('label',{},'År',pickYear)]:[]),button('Nyt år','bud-btn',newYear),
  ...(budget()?[button('Slet år','bud-btn',removeYear),el('label',{},sumsBox,'Vis Pr. år og Pr. md.')]:[]),
  unsavedNote,el('div',{className:'bud-actions'},
   ...(budget()?[button('Ny udgift','bud-btn',()=>sectionsOf(year).length?editCost():editSection())]:[]),button('Importér fra Excel','bud-btn',importBook),
   ...(budget()?[button('Eksportér til Excel','bud-btn',exportBook),button('Ny sektion','bud-btn',()=>editSection())]:[]),saveAll));
 let content;
 if(budget()){
  content=[grid()];
 }else content=[el('p',{textContent:'Der er intet budget endnu. Opret et med Nyt år. Dine poster og sektioner er her stadig.'})];
 later=false;
 root.replaceChildren(bar,...(failed?[el('p',{className:'notice',role:'alert',textContent:failed})]:[]),...content);
 mark();
 fit();
 if(at&&root.querySelector('.bud-scroll'))root.querySelector('.bud-scroll').scrollLeft=at;
}
// Alt, der sendes, sendes et ad gangen i den rækkefølge, det blev til.
let queue=Promise.resolve(),waiting=0;
const redrawAll=()=>{if(root&&!root.hidden)redraw();if(statusRoot&&!statusRoot.hidden)status()};
function take(found){
 const fresh=blank();
 for(const key of Object.keys(revisions))delete revisions[key];
 for(const item of found.years){
  revisions[item.year]=item.revision;
  fresh.years[item.year]={opening:item.opening,transfer:item.transfer,known:item.known};
  fresh.sections.push(...item.sections.map(section=>({...section,year:item.year})));
  fresh.costs.push(...item.costs.map(cost=>({...cost,year:item.year,amounts:{[item.year]:cost.amounts}})));
 }
 // Ændringer, der ikke er gemt, bliver stående i arket.
 const mine=ready&&year!=null&&changed(year);
 const next=structuredClone(fresh);
 if(mine)copyYear(data,next,year);
 for(const y of Object.keys(revisions))if(!(mine&&+y===year))based[y]=revisions[y];
 data=next;saved=fresh;
 server={today:found.today,account:found.account,accounts:found.accounts,postings:found.postings};
 links.clear();
 for(const link of found.links){
  const key=link.year+'-'+link.month+'-'+(link.cost??'transfer');
  links.set(key,[...(links.get(key)||[]),link.posting]);
 }
 locked.clear();for(const lock of found.locks)locked.add(lock.year+'-'+lock.month);
 suppressed.clear();for(const posting of found.suppressed)suppressed.add(posting);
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
// Et afslag siges højt, og siden henter det gemte igen. Er året ændret et andet sted, kasseres arkets ændringer i det.
function send(address,body,drafted){
 waiting++;
 root?.setAttribute('aria-busy','true');
 const result=queue.then(async()=>{
  let said=failure;
  try{
   const response=await fetch(address,body===undefined?{method:'POST'}:{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(body)});
   if(response.ok){failed='';return await response.json()}
   said=(await response.json()).error||said;
   if(response.status===409&&drafted!=null){copyYear(saved,data,drafted)}
  }catch{}
  await load();
  failed=said;
  redrawAll();
  mark();
  announce(said);
 });
 queue=result.catch(()=>{}).then(()=>{if(!--waiting)root?.removeAttribute('aria-busy')});
 return result;
}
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
async function suppress(tx,on){
 if(!await send('/konti/budget/suppressed/'+tx.id+(on?'':'/delete')))return;
 await load();status();announce(on?'Posteringen er undertrykt.':'Posteringen står under Uden for budget igen.');
}
let showSuppressed=false;
const two=n=>String(n).padStart(2,'0');
const iso=date=>date.toISOString().slice(0,10);
const dayText=text=>new Date(text+'T00:00:00Z').toLocaleDateString('da-DK',{weekday:'short',day:'numeric',month:'short',year:'numeric',timeZone:'UTC'});
const plus=v=>(v>0?'+':v<0?'−':'')+money(Math.abs(v));
const posted=()=>server.postings.filter(tx=>tx.account===server.account);
// Kun poster med et beløb i måneden. En post med underposter er én linje, for banken trækker den typisk samlet.
function expected(y,m){
 return fromSaved(()=>{
  const list=[],linked=key=>links.get(key)?.length;
  const transfer=data.years[y]?.transfer[m],first=y+'-'+m+'-transfer';
  if(transfer||linked(first)&&transfer!=null)list.push({key:first,name:'Overførsel',amount:transfer});
  for(const section of sectionsOf(y))for(const cost of costsOf(section)){
   const amount=value(cost,m,y),key=y+'-'+m+'-'+cost.id;
   // En linje med links bliver stående, også hvis den er sat til 0.
   if(amount||linked(key)&&has(cost,m,y))list.push({key,cost:cost.id,name:cost.name,amount});
  }
  return list;
 });
}
// Den viste måned, eller også de senere, der har et beløb på linjen, så ingen tom måned får et. Gemt med det samme.
// En post med underposter er deres sum, så forskellen i hver måned lægges i underposten “Difference”.
function updateBudget(line,actual,onward){
 const y=shownYear,m=shownMonth;
 const total=n=>fromSaved(()=>line.cost==null?data.years[y].transfer[n]||0:value(data.costs.find(c=>c.id===line.cost),n,y));
 const later=onward?range().filter(n=>n>m&&total(n)):[];
 // Forskellene regnes, før noget rettes.
 const gaps=[m,...later].map(n=>[n,sum([actual,-total(n)])]),id=crypto.randomUUID();
 return act(y,d=>{
  if(line.cost==null){for(const [n] of gaps)d.years[y].transfer[n]=actual;return}
  const cost=d.costs.find(c=>c.id===line.cost);
  if(!cost)return;
  const under=d.costs.filter(c=>c.parent===cost.id);
  if(!under.length){for(const [n] of gaps)(cost.amounts[y]??={})[n]=actual;return}
  let part=under.find(c=>c.name==='Difference');
  if(!part)d.costs.push(part={id,year:y,section:cost.section,parent:cost.id,name:'Difference',amounts:{}});
  const amounts=part.amounts[y]??={};
  for(const [n,gap] of gaps)if(gap)amounts[n]=sum([amounts[n]||0,gap]);
 }).then(ok=>{if(ok){status();announce('Budgettet er opdateret for '+line.name+'.')}});
}
// Posten, måneden og de to beløb i en lille tabel. Valget af måneder står i spørgsmålet, ikke på knapperne.
function askUpdate(line,actual){
 const kroner=v=>'Kr. '+(v<0?'−':'')+money(Math.abs(v));
 const post=fromSaved(()=>{
  const cost=data.costs.find(c=>c.id===line.cost),section=cost&&data.sections.find(row=>row.id===cost.section);
  return section?section.name+' - '+line.name:line.name;
 });
 const facts=el('table',{className:'bud-facts'},el('tbody',{},...[['Post',post],['Måned',months[shownMonth-1]+' '+shownYear],['Beløb',kroner(line.amount)],['Nyt beløb',kroner(actual)]]
  .map(([name,text])=>el('tr',{},el('th',{scope:'row',textContent:name}),el('td',{textContent:text})))));
 const pick=(text,checked)=>{const input=el('input',{type:'radio',name:'bud-months',checked});return [el('label',{className:'bud-check'},input,text),input]};
 const [only]=pick('Kun denne måned',true),[rest,onward]=pick('Denne og følgende måneder',false);
 const apply=button('Opdater','bud-btn primary',()=>work(apply,async()=>{await updateBudget(line,actual,onward.checked);dialog.close()}));
 apply.dataset.op='';
 popup('Opdater i budget',facts,...(shownMonth<12?[el('fieldset',{ariaLabel:'Måneder'},only,rest)]:[]),buttons(cancel(),apply));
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
// Fjerner linjen fra den viste måned og året ud, og gemmer straks. Har den intet tilbage, går hele posten.
function removeLine(line){
 const y=shownYear,m=shownMonth,later=Array.from({length:13-m},(_,i)=>m+i);
 return act(y,d=>{
  if(line.cost==null){for(const n of later)delete d.years[y].transfer[n];return}
  const rows=d.costs.filter(c=>c.id===line.cost||c.parent===line.cost);
  for(const row of rows)for(const n of later)delete row.amounts[y]?.[n];
  if(!rows.some(row=>Object.keys(row.amounts[y]||{}).length))d.costs=d.costs.filter(c=>!rows.includes(c));
 },{unlink:later.map(month=>({month,cost:line.cost??null}))}).then(ok=>{if(ok){status();announce(line.name+' er slettet fra budgettet.')}});
}
function askRemove(line){
 ask('Slet i budgettet?',line.name+' fjernes fra '+monthNames[shownMonth-1].toLowerCase()+' '+shownYear+' og resten af året. Tidligere måneder beholdes, og links i de måneder, der fjernes, forsvinder.',()=>removeLine(line));
}
// En postering, der ikke var ventet, bliver til en udgift i måneden og linkes til den, gemt i ét hug.
function createFrom(tx){
 const y=shownYear,m=shownMonth;
 if(!saved.sections.some(row=>row.year===y)){popup('Ny udgift',el('p',{textContent:'Opret og gem først en sektion under Budget.'}),buttons(cancel()));return}
 editCost(undefined,{year:y,month:m,amount:tx.value,create:made=>{
  const id=crypto.randomUUID(),other=crypto.randomUUID();
  return act(y,d=>{
   const to=made.parent&&d.costs.find(c=>c.id===made.parent);
   if(!d.sections.some(row=>row.id===made.section)||made.parent&&!to)return;
   if(to&&!d.costs.some(c=>c.parent===to.id)&&Object.values(to.amounts).some(a=>Object.keys(a).length)){
    d.costs.push({id:other,year:y,section:to.section,parent:to.id,name:'Øvrigt',amounts:to.amounts});to.amounts={};
   }
   d.costs.push({id,year:y,section:made.section,parent:made.parent,name:made.name,amounts:{[y]:{...made.amounts}}});
  },{link:[{posting:tx.id,year:y,month:m,cost:made.parent??id}]}).then(ok=>{if(ok){status();announce(made.name+' er oprettet og linket.')}});
 }});
}
function status(){
 const years=fromSaved(budgetYears),now=today();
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
 const shut=isLocked(shownYear,shownMonth);
 const lock=button(shut?'Lås op':'Lås budget','stat-lock',()=>work(lock,async()=>{
  const y=shownYear,m=shownMonth;
  if(!await send('/konti/budget/locks',{year:y,month:m,locked:!shut}))return;
  await load();status();statusRoot.querySelector('.stat-lock').focus();
  announce(monthNames[m-1]+' '+y+(shut?' er låst op.':' er låst.'));
 }));
 lock.dataset.op='';
 const bar=el('div',{className:'stat-bar'},lock,el('div',{className:'stat-picks'},pick('År',years.map(y=>[y,y]),shownYear,v=>shownYear=v),
  pick('Måned',monthNames.map((name,i)=>[i+1,name]),shownMonth,v=>shownMonth=v)));
 const all=posted(),lines=expected(shownYear,shownMonth);
 const linkedTo=line=>(links.get(line.key)||[]).map(id=>all.find(tx=>tx.id===id)).filter(Boolean);
 const row=(line,i)=>{
  const linked=linkedTo(line);
  const tag=button(linked.length?'✓ Link':'+ Link','state '+(linked.length?'matched':'none'),()=>openStatus(line),
   {ariaLabel:(linked.length?'Vis link for ':'Tilknyt postering til ')+line.name});
  tag.dataset.line=line.key;tag.setAttribute('aria-haspopup','dialog');
  const drawn=el('span',{className:'stat-actual'}),difference=el('span',{className:'stat-gap'}),diff=el('span',{className:'stat-diff'});
  if(linked.length){
   const actual=sum(linked.map(tx=>tx.value)),gap=sum([actual,-line.amount]);
   difference.append(el('span',{className:'stat-sum '+(gap>0?'pos':gap<0?'neg':''),textContent:plus(gap),title:'Difference'}));
   drawn.textContent=plus(actual);drawn.classList.add(actual>0?'pos':'neg');
   if(gap){
    diff.append(button('Opdater i budget','',()=>askUpdate(line,actual),{ariaLabel:'Opdater i budget for '+line.name}));
   }
  }else diff.append(button('Slet i budget','',()=>askRemove(line),{ariaLabel:'Slet i budget for '+line.name}));
  return el('li',{className:'tx listrow stat-line'+(linked.length?' stat-done':'')+(i%2?'':' band')},el('span',{className:'name',textContent:line.name}),
   el('span',{className:'status'},tag),el('span',{className:'amount '+(line.amount>0?'pos':'neg'),textContent:plus(line.amount)}),drawn,difference,diff);
 };
 // Overskrifterne over kolonnerne; knapkolonnen har ingen.
 const columns={
  done:['stat-line stat-done',[['name','Tekst'],['status','Link'],['amount','Forv. beløb'],['stat-actual','Fak. beløb'],['stat-gap','Diff.']]],
  wait:['stat-line',[['name','Tekst'],['status','Link'],['amount','Forv. beløb']]],
  loose:['stat-loose',[['name','Tekst'],['meta','Dato'],['amount','Beløb']]]
 };
 const head=([kind,list])=>el('div',{className:'tx listrow stat-head '+kind},...list.map(([name,text])=>el('span',{className:name,textContent:text})));
 const group=(title,list,empty,kind,make=row)=>el('div',{className:'ledger listbox',role:'region',ariaLabel:title},el('h2',{textContent:title}),
  ...(list.length?[head(columns[kind]),el('ul',{},...list.map(make))]:[el('p',{textContent:empty})]));
 // Alle månedens posteringer på kontoen, som ingen linje har.
 const used=taken(),month=shownYear+'-'+two(shownMonth);
 const free=all.filter(tx=>tx.date.startsWith(month)&&!used.has(tx.id)).sort((a,b)=>a.date.localeCompare(b.date));
 const unexpected=free.filter(tx=>!suppressed.has(tx.id)),hidden=free.filter(tx=>suppressed.has(tx.id));
 if(!hidden.length)showSuppressed=false;
 const action=(text,tx,run)=>button(text,'',run,{ariaLabel:text+': '+tx.name+', '+dayText(tx.date)+', '+plus(tx.value)+' kr.'});
 const transaction=(actions)=>(tx,i)=>el('li',{className:'tx listrow stat-loose'+(i%2?'':' band')},el('span',{className:'name',textContent:tx.name}),
  el('span',{className:'meta'},el('span',{textContent:dayText(tx.date)})),el('span',{className:'status'}),
  el('span',{className:'amount '+(tx.value>0?'pos':'neg'),textContent:plus(tx.value)}),
  el('span',{className:'stat-diff'},...actions(tx)));
 const loose=transaction(tx=>{const hide=action('Undertryk',tx,()=>work(hide,()=>suppress(tx,true)));hide.dataset.op='';return [action('Opret i budget',tx,()=>createFrom(tx)),hide]});
 const stray=transaction(tx=>{const back=action('Fortryd',tx,()=>work(back,()=>suppress(tx,false)));back.dataset.op='';return [back]});
 const toggle=button(showSuppressed?'Skjul undertrykte':'Vis undertrykte ('+hidden.length+')','stat-toggle',()=>{showSuppressed=!showSuppressed;status();statusRoot.querySelector('.stat-toggle').focus()},{ariaExpanded:String(showSuppressed)});
 statusRoot.replaceChildren(bar,...(lines.length?[
  group('Gennemført',lines.filter(line=>linkedTo(line).length),'Intet er linket endnu.','done'),
  group('Afventer',lines.filter(line=>!linkedTo(line).length),'Alt er linket.','wait')
 ]:[el('div',{className:'ledger listbox'},el('p',{textContent:'Der er ingen forventede poster i '+monthNames[shownMonth-1].toLowerCase()+' '+shownYear+'.'}))]),
  group('Uden for budget',unexpected,'Ingen posteringer uden for budget.','loose',loose),
  ...(hidden.length?[toggle]:[]),...(showSuppressed?[group('Undertrykte',hidden,'','loose',stray)]:[]));
}
const dmy=date=>two(date.getUTCDate())+'-'+two(date.getUTCMonth()+1)+'-'+date.getUTCFullYear();
const parsed=text=>{
 if(!text.trim())return '';
 const found=text.trim().match(/^(\d{2})-(\d{2})-(\d{4})$/);
 if(!found)return null;
 const date=new Date(Date.UTC(found[3],found[2]-1,found[1]));
 return dmy(date)===text.trim()?iso(date):null;
};
// En linket linje viser kun sine posteringer. Først når et link er fjernet, vises listen at vælge fra igen.
function openStatus(line,removed){
 matchDialog.className='';
 matchDialog.returnFocus=()=>statusRoot.querySelector('button[data-line="'+line.key+'"]');
 const close=button('Luk','',()=>matchDialog.close(),{autofocus:true});
 const all=posted(),mine=links.get(line.key)||[];
 matchDialog.replaceChildren(el('div',{className:'row'},el('h2',{id:'match-title',textContent:'Posteringer til '+line.name}),close),
  el('p',{textContent:monthNames[shownMonth-1]+' '+shownYear+' · budgetteret '+plus(line.amount)+' kr.'}));
  for(const tx of mine.map(id=>all.find(each=>each.id===id)).filter(Boolean)){
  const remove=button('Fjern link','unlink',()=>work(remove,async()=>{
   if(await send('/konti/budget/links/'+tx.id+'/delete')){await load();status();openStatus(line,true);announce('Linket er fjernet.')}else matchDialog.close();
  }),{ariaLabel:'Fjern link til '+tx.name+', '+dayText(tx.date)});
  remove.dataset.op='';
  matchDialog.append(el('div',{className:'stat-have'},el('div',{textContent:'✓ '+dayText(tx.date)+' · '+tx.name+' · '+plus(tx.value)+' kr.'}),
   el('small',{textContent:'Konto: '+server.accounts.find(account=>account.id===tx.account)?.name}),el('br'),remove));
 }
 if(!removed&&matchDialog.querySelector('.stat-have')){
  if(!matchDialog.open)matchDialog.showModal();
  return;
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
   note:used.has(tx.id)?'Brugt på '+used.get(tx.id).text:suppressed.has(tx.id)?'Undertrykt':'',label:dayText(tx.date)+', '+tx.name+', '+plus(tx.value)+' kr.',
   pick:e=>work(e.currentTarget,async()=>{
    const ok=await send('/konti/budget/links',{posting:tx.id,year:shownYear,month:shownMonth,cost:line.cost??null});
    if(ok){await load();status()}
    matchDialog.close();
    if(ok)announce('Linket er gemt.');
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
 budgetAccount.append(...(server.account==null?[el('option',{value:'',textContent:'Ikke valgt'})]:[]),...server.accounts.map(account=>el('option',{value:account.id,textContent:account.name})));
 budgetAccount.value=server.account??'';
 budgetAccount.disabled=!server.accounts.length;
 budgetAccount.onchange=async()=>{
  if(!budgetAccount.value)return;
  if(await send('/konti/budget/account',{account:Number(budgetAccount.value)}))announce('Budgetkontoen er gemt');
  else budgetAccount.value=server.account??'';
 };
});
})();
