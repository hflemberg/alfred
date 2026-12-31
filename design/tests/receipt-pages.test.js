// @vitest-environment jsdom
import {describe,it,expect,beforeAll} from 'vitest'
import {within} from '@testing-library/react'
import {execFileSync} from 'node:child_process'

const pages={}
beforeAll(()=>{
  execFileSync('dotnet',['build','../../src/Receipt.Tests'],{stdio:'ignore',timeout:170000})
  for(const state of ['drive','empty','list','unidentified','folder','folder-off','receipt','linked','disabled','enabled','read'])
    pages[state]=execFileSync('dotnet',['run','--no-build','--project','../../src/Receipt.Tests','--','--example',state],{encoding:'utf8'})
},180000)
const show=state=>{ document.documentElement.innerHTML=pages[state]; return within(document.body) }
const menu=[['I dag','/'],['Alfred','/alfred'],['Kalender','/kalender'],['Aula','/aula'],['Økonomi','/konti'],['Træning','/traening'],['Bil','/bil'],
  ['Kvitteringer','/kvitteringer'],['Indstillinger','/indstillinger']]

describe('shared layout',()=>{
  it.each([['drive','Kvitteringer'],['list','Kvitteringer'],['unidentified','Kvitteringer'],['receipt','Kvitteringer'],['read','Kvitteringer'],['folder','Indstillinger']])(
    'gives the %s page the mockup menu and only the app\'s own style sheet and script',(state,current)=>{
    const ui=show(state)
    const rail=within(ui.getByRole('navigation',{name:'Hovedmenu'}))
    expect(rail.getAllByRole('link').map(a=>[a.getAttribute('aria-label'),a.getAttribute('href')])).toEqual(menu)
    expect(rail.getByRole('link',{current:'page'}).getAttribute('aria-label')).toBe(current)
    expect(ui.getByRole('main')).toBeTruthy()
    expect(document.querySelectorAll('style,[style],script:not([src])')).toHaveLength(0)
  })
})
describe('receipt tabs',()=>{
  const columns=['Dato','Butiksnavn','Filtype','Billeder og bank','Status','Totalbeløb']
  it('keeps the list of the design when there is no receipt yet',()=>{
    const ui=show('empty')
    expect(ui.getAllByRole('columnheader').map(c=>c.textContent)).toEqual(columns)
    expect(ui.getAllByRole('row')).toHaveLength(1)
    const [records,images]=ui.getAllByRole('tab')
    expect(records.getAttribute('aria-selected')).toBe('true')
    expect(images.getAttribute('href')).toBe('/kvitteringer/uidentificerede')
    expect(ui.queryByRole('button',{name:'Hent billedliste fra Drev'})).toBeNull()
  })
  it('lists one row per accepted receipt with what the filters read',()=>{
    const ui=show('list')
    expect(ui.getAllByRole('columnheader').map(c=>c.textContent)).toEqual(columns)
    const [first,second]=ui.getAllByRole('row').slice(1)
    expect(within(first).getByRole('link',{name:/^Åbn kvittering Syntetisk <02>\.png, .+, Testkøbmanden, 100,00 kr\.$/}).getAttribute('href')).toBe('/kvitteringer/r/7')
    expect(within(first).getByText('2 billeder')).toBeTruthy()
    expect(within(first).getByText('100,00 kr.')).toBeTruthy()
    expect([first.dataset.date,first.dataset.amount,first.dataset.text]).toEqual(['2026-01-02','100','Testkøbmanden'])
    // The number of pictures and the bank match have a column each.
    const cells=row=>[...row.querySelector('.meta.pictures').children].map(c=>c.textContent)
    expect([cells(first),cells(second)]).toEqual([['2 billeder',''],['1 billede','✓ Bank']])
    for(const name of ['Fra og med','Til og med','Min. beløb','Maks. beløb','Vælg fra-dato i kalender','Vælg til-dato i kalender']) expect(ui.getByLabelText(name)).toBeTruthy()
    expect(ui.getByRole('combobox',{name:'Valuta',hidden:true}).value).toBe('Alle')
    expect([first.dataset.currency,second.dataset.currency]).toEqual(['DKK','DKK'])
  })
  it('lets the owner pick unidentified files, grouped by the date read on them',()=>{
    const ui=show('unidentified')
    expect(ui.getAllByRole('heading',{level:2}).map(h=>h.textContent)).toContain('Fredag den 2. januar 2026')
    expect(ui.getAllByRole('list',{name:/^Uidentificerede billeder, /}).map(l=>l.getAttribute('aria-label')))
      .toEqual(['Uidentificerede billeder, Fredag den 2. januar 2026','Uidentificerede billeder, Uden dato'])
    const boxes=ui.getAllByRole('checkbox')
    expect(boxes.map(b=>b.getAttribute('aria-label'))).toEqual(['Vælg Syntetisk <02>.png','Vælg Syntetisk 01.png'])
    expect(boxes.every(b=>!b.checked && b.name==='image')).toBe(true)
    expect(document.querySelector('#collect').closest('form').getAttribute('action')).toBe('/kvitteringer/combine')
    expect(ui.getAllByText('Ikke bekræftet')).toHaveLength(2)
    expect(ui.getByRole('link',{name:'Vis Syntetisk 01.png'}).getAttribute('href')).toBe('/kvitteringer/1')
    expect(ui.getByRole('link',{name:'Detaljer for Syntetisk 01.png, Ukendt butik, —'})).toBeTruthy()
  })
})
describe('receipt folder settings',()=>{
  it('offers the folders, the import and the reading status',()=>{
    const ui=show('folder')
    const folder=ui.getByLabelText('Mappe med kvitteringer')
    expect([folder.disabled,folder.value,[...folder.options].map(o=>o.textContent)])
      .toEqual([false,'folder',['Testmappen','Testmappen › Rejser']])
    expect(ui.getByText(/Automatisk aflæsning er slået til.*3 af 450 sider/)).toBeTruthy()
    expect(ui.getByRole('button',{name:'Hent billedliste fra Drev'}).closest('form').getAttribute('method')).toBe('post')
    expect(ui.getByRole('link',{name:'Vis kvitteringer →'}).getAttribute('href')).toBe('/kvitteringer')
  })
  it('says when reading is off, and offers no choice without a list of folders',()=>{
    const ui=show('folder-off')
    expect(ui.getByText(/Aflæsning er slået fra/)).toBeTruthy()
    expect(ui.getByLabelText('Mappe med kvitteringer').disabled).toBe(true)
  })
})
describe('receipt page',()=>{
  const revisions=()=>[...document.querySelectorAll('#receipt-view form, template')]
    .flatMap(f=>[...(f.content??f).querySelectorAll('input[name=revision]')].map(i=>i.value))
  const choices=()=>[...document.querySelector('#choose').content.querySelectorAll('tr[data-posting]')].map(r=>r.dataset.label)
  it('offers ordering, pictures, editing and a match, each bound to the revision',()=>{
    const ui=show('receipt')
    expect(ui.getByRole('button',{name:'Flyt senere: Syntetisk <02>.png'})).toBeTruthy()
    expect(ui.queryByRole('button',{name:'Flyt tidligere: Syntetisk <02>.png'})).toBeNull()
    // Of several pictures one shows; the arrows turn to the others.
    expect([...document.querySelectorAll('.shots figure')].map(f=>f.hidden)).toEqual([false,true])
    expect(ui.getByRole('button',{name:'Flyt tidligere: Bon.pdf',hidden:true})).toBeTruthy()
    expect(ui.getByText('1 af 2')).toBeTruthy()
    for(const name of ['Forrige billede','Næste billede']) expect(ui.getByRole('button',{name})).toBeTruthy()
    expect(ui.getByRole('button',{name:'Tag ud: Bon.pdf',hidden:true})).toBeTruthy()
    for(const name of ['+ Tilføj billede','Opløs kvitteringen','Tilføj match med en bankpostering','+ Tilføj linje','Gem'])
      expect(ui.getByRole('button',{name})).toBeTruthy()
    // The popup asks the server for what is free; the page holds only the row of a match it already has.
    expect(choices()).toEqual([])
    expect(ui.getByText(/PDF'en har 5 sider. Kun de første 2/)).toBeTruthy()
    for(const name of ['Butik','Dato','Total','Valuta','Kommentar til kvitteringen']) expect(ui.getByLabelText(name)).toBeTruthy()
    expect(ui.getByLabelText('Vare: Kage').value).toBe('Kage')
    expect(ui.getByLabelText('Beløb for Kage').value).toBe('100,00')
    expect(revisions().length).toBeGreaterThan(3)
    expect(revisions().every(v=>v==='4')).toBe(true)
  })
  it('shows the matched account with a way to the posting',()=>{
    const ui=show('linked')
    expect(ui.getByRole('button',{name:'Match med en postering på Lønkonto. Skift eller fjern'})).toBeTruthy()
    expect(ui.getByRole('link',{name:'Gå til posteringen'}).getAttribute('href')).toBe('/konti/postings/9')
    expect(ui.queryByRole('button',{name:'Tilføj match med en bankpostering'})).toBeNull()
    expect(document.querySelector('[name=match]').value).toBe('9')
    expect(document.querySelector('[name=saved-match]').value).toBe('9')
  })
})
describe('receipt image page',()=>{
  it('has no way to send while reading is off',()=>{
    const ui=show('disabled')
    expect(ui.getByText(/Aflæsning er slået fra/)).toBeTruthy()
    expect(ui.queryByRole('button',{name:'Send og aflæs'})).toBeNull()
    expect(ui.queryByRole('checkbox')).toBeNull()
  })
  it('sends one image with the button alone',()=>{
    const ui=show('enabled')
    expect(ui.queryByRole('checkbox')).toBeNull()
    const form=ui.getByRole('button',{name:'Send og aflæs'}).closest('form')
    expect([form.getAttribute('action'),form.elements.confirm.type,form.elements.confirm.value]).toEqual(['/kvitteringer/1/analyze','hidden','yes'])
  })
  it('shows an unconfirmed reading, a total warning and dashes for missing values',()=>{
    const ui=show('read')
    expect(ui.getByText(/Ikke bekræftet/)).toBeTruthy()
    expect(ui.getByText(/Varelinjerne summer ikke til totalen/)).toBeTruthy()
    expect(ui.getByText('Ulæselig vare —')).toBeTruthy()
    expect(ui.queryByRole('button',{name:'Send og aflæs'})).toBeNull()
    expect(ui.getByRole('button',{name:'Godkend Syntetisk <02>.png som kvittering'})).toBeTruthy()
  })
})
