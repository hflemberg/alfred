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
const menu=[['I dag','/'],['Kalender','/kalender'],['Økonomi','/konti'],['Træning','/traening'],['Bil','/bil'],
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
  const columns=['Filnavn','Billeder','Status','Dato','Butiksnavn','Totalbeløb']
  it('keeps the table of the design when there is no receipt yet',()=>{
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
    expect(within(first).getByRole('link',{name:'Åbn kvittering Syntetisk <02>.png'}).getAttribute('href')).toBe('/kvitteringer/r/7')
    expect(within(first).getByText('2 billeder')).toBeTruthy()
    expect(within(first).getByText('100,00 kr.')).toBeTruthy()
    expect([first.dataset.date,first.dataset.amount,first.dataset.text]).toEqual(['2026-01-02','100','Syntetisk <02>.png Testkøbmanden'])
    expect(within(second).getByText('1 billede')).toBeTruthy()
    for(const name of ['Fra og med','Til og med','Min. beløb (kr.)','Maks. beløb (kr.)']) expect(ui.getByLabelText(name)).toBeTruthy()
  })
  it('lets the owner pick unidentified files and says why they wait',()=>{
    const ui=show('unidentified')
    const boxes=ui.getAllByRole('checkbox')
    expect(boxes.map(b=>b.getAttribute('aria-label'))).toEqual(['Vælg Syntetisk 01.png','Vælg Syntetisk <02>.png'])
    expect(boxes.every(b=>!b.checked && b.name==='image')).toBe(true)
    expect(document.querySelector('#collect').closest('form').getAttribute('action')).toBe('/kvitteringer/combine')
    expect(ui.getByText(/Varelinjerne summer ikke.*Muligvis sammen med Syntetisk <03>.png/)).toBeTruthy()
    expect(ui.getByText('Ikke bekræftet',{exact:false})).toBeTruthy()
    expect(ui.getByRole('link',{name:'Vis Syntetisk 01.png'}).getAttribute('href')).toBe('/kvitteringer/1')
    expect(ui.getByRole('link',{name:'Detaljer for Syntetisk 01.png'})).toBeTruthy()
  })
})
describe('receipt folder settings',()=>{
  it('keeps the folder choice off and offers the import and the reading status',()=>{
    const ui=show('folder')
    const folder=ui.getByLabelText('Mappe med kvitteringer')
    expect([folder.disabled,folder.textContent]).toEqual([true,'Testmappen'])
    expect(ui.getByText(/Automatisk aflæsning er slået til.*3 af 450 sider/)).toBeTruthy()
    expect(ui.getByRole('button',{name:'Hent billedliste fra Drev'}).closest('form').getAttribute('method')).toBe('post')
    expect(ui.getByRole('link',{name:'Vis kvitteringer →'}).getAttribute('href')).toBe('/kvitteringer')
  })
  it('says when reading is off',()=>{
    expect(show('folder-off').getByText(/Aflæsning er slået fra/)).toBeTruthy()
  })
})
describe('receipt page',()=>{
  const revisions=()=>[...document.querySelectorAll('form')].map(f=>f.querySelector('input[name=revision]')?.value)
  it('offers ordering, removal, correction and a match, each bound to the revision',()=>{
    const ui=show('receipt')
    const order=within(ui.getByRole('list',{name:'Billeder i læserækkefølge'}))
    expect(order.getByRole('button',{name:'Flyt senere: Syntetisk <02>.png'})).toBeTruthy()
    expect(order.queryByRole('button',{name:'Flyt tidligere: Syntetisk <02>.png'})).toBeNull()
    expect(order.getByRole('button',{name:'Flyt tidligere: Bon.pdf'})).toBeTruthy()
    expect(order.getByRole('button',{name:'Tag ud: Bon.pdf'})).toBeTruthy()
    expect(ui.getByRole('button',{name:'Opløs kvitteringen'})).toBeTruthy()
    expect(ui.getByRole('button',{name:'Match med Kort <køb> 03-01-2026'})).toBeTruthy()
    expect(ui.getByText(/PDF'en har 5 sider. Kun de første 2/)).toBeTruthy()
    for(const name of ['Butik','Dato (dd-mm-åååå)','Total (negativ ved penge retur)','Valuta'])
      expect(ui.getByLabelText(name)).toBeTruthy()
    expect(revisions().every(v=>v==='4')).toBe(true)
  })
  it('shows the linked posting with a way to remove it',()=>{
    const ui=show('linked')
    expect(within(ui.getByRole('region',{name:'Bank'})).getByText(/Kort <køb>.*Lønkonto/)).toBeTruthy()
    expect(ui.getByRole('button',{name:'Fjern match'})).toBeTruthy()
    expect(ui.queryByRole('button',{name:/Match med/})).toBeNull()
  })
})
describe('receipt image page',()=>{
  it('has no way to send while reading is off',()=>{
    const ui=show('disabled')
    expect(ui.getByText(/Aflæsning er slået fra/)).toBeTruthy()
    expect(ui.queryByRole('button',{name:'Send og aflæs'})).toBeNull()
    expect(ui.queryByRole('checkbox')).toBeNull()
  })
  it('requires a ticked confirmation before sending one image',()=>{
    const ui=show('enabled')
    const box=ui.getByRole('checkbox',{name:'Jeg vil sende dette billede til Azure til aflæsning'})
    expect(box.required).toBe(true)
    expect(box.checked).toBe(false)
    expect(ui.getByRole('button',{name:'Send og aflæs'}).closest('form').getAttribute('action')).toBe('/kvitteringer/1/analyze')
  })
  it('shows an unconfirmed reading, a total warning and dashes for missing values',()=>{
    const ui=show('read')
    expect(ui.getByText(/Ikke bekræftet/)).toBeTruthy()
    expect(ui.getByText(/Tjek beløb/)).toBeTruthy()
    expect(within(ui.getByRole('row',{name:/Ulæselig vare/})).getAllByText('—')).toHaveLength(1)
    expect(ui.queryByRole('button',{name:'Send og aflæs'})).toBeNull()
    expect(ui.getByRole('button',{name:'Godkend som kvittering'})).toBeTruthy()
  })
})
