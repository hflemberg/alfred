// @vitest-environment jsdom
import {describe,it,expect,beforeAll} from 'vitest'
import {within} from '@testing-library/react'
import {execFileSync} from 'node:child_process'

const pages={}
beforeAll(()=>{
  execFileSync('dotnet',['build','../../src/Receipt.Tests'],{stdio:'ignore',timeout:170000})
  for(const state of ['hub','drive','empty','list','unidentified','receipt','linked','disabled','enabled','read'])
    pages[state]=execFileSync('dotnet',['run','--no-build','--project','../../src/Receipt.Tests','--','--example',state],{encoding:'utf8'})
},180000)
const show=state=>{ document.documentElement.innerHTML=pages[state]; return within(document.body) }

describe('shared live layout',()=>{
  it.each([['hub','Egne data'],['drive','Kvitteringer'],['list','Kvitteringer'],['unidentified','Kvitteringer'],['receipt','Kvitteringer'],['read','Kvitteringer']])(
    'gives the %s page the rail, one style block and no outside asset',(state,current)=>{
    const ui=show(state)
    const rail=within(ui.getByRole('navigation',{name:'Hovedmenu'}))
    expect(rail.getAllByRole('link').map(a=>[a.getAttribute('aria-label'),a.getAttribute('href')]))
      .toEqual([['Egne data','/live'],['Konti','/live/bank'],['Kvitteringer','/live/receipts'],['Demo','/']])
    expect(rail.getByRole('link',{current:'page'}).getAttribute('aria-label')).toBe(current)
    expect(ui.getByRole('main')).toBeTruthy()
    expect(document.querySelectorAll('style')).toHaveLength(1)
    expect(document.querySelectorAll('script,link,[style]')).toHaveLength(0)
  })
  // Narrow screens lay each row out as labelled lines, so the roles and labels must be in the markup.
  it('keeps table semantics and cell labels in the list',()=>{
    const ui=show('list')
    const table=within(within(ui.getByRole('region',{name:'Kvitteringer'})).getByRole('table'))
    const headers=table.getAllByRole('columnheader').map(c=>c.textContent)
    for(const row of table.getAllByRole('row').slice(1)){
      expect(row.getAttribute('role')).toBe('row')
      expect([...row.children].map(c=>[c.getAttribute('role'),c.dataset.label])).toEqual(headers.map(h=>['cell',h]))
    }
  })
})
describe('owner hub',()=>{
  it('provides distinct real data routes and a demo return',()=>{
    const ui=show('hub')
    expect(within(ui.getByRole('main')).getAllByRole('link').map(a=>a.getAttribute('href'))).toEqual(['/live/bank','/live/receipts'])
    expect(ui.getByRole('link',{name:'Demo'}).getAttribute('href')).toBe('/')
  })
})
describe('receipt tabs',()=>{
  it('says when there is no receipt yet and offers an explicit import',()=>{
    const ui=show('empty')
    expect(ui.getByText('Ingen kvitteringer endnu.')).toBeTruthy()
    expect(ui.getByText(/Aflæsning er slået fra/)).toBeTruthy()
    expect(ui.getByRole('button',{name:'Hent billedliste fra Drev'}).closest('form').getAttribute('method')).toBe('post')
    expect(ui.queryByRole('table')).toBeNull()
    const tabs=within(ui.getByRole('navigation',{name:'Visning'}))
    expect(tabs.getByRole('link',{current:'page'}).textContent).toBe('Kvitteringer')
    expect(tabs.getByRole('link',{name:/Uidentificerede billeder 0/}).getAttribute('href')).toBe('/live/receipts/unidentified')
  })
  it('lists one row per accepted receipt with its bank state',()=>{
    const ui=show('list')
    expect(ui.getAllByRole('columnheader').map(c=>c.textContent)).toEqual(['Filnavn','Billeder','Status','Dato','Butiksnavn','Totalbeløb','Bank'])
    const [first,second]=ui.getAllByRole('row').slice(1).map(r=>within(r))
    expect(first.getByRole('link',{name:'Syntetisk <02>.png'}).getAttribute('href')).toBe('/live/receipts/r/7')
    expect(first.getByText('2 billeder')).toBeTruthy()
    expect(first.getByText('Ikke matchet')).toBeTruthy()
    expect(second.getByText('1 billede')).toBeTruthy()
    expect(second.getByText('Matchet')).toBeTruthy()
    expect(ui.getByText(/Automatisk aflæsning er slået til.*3 af 450 sider/)).toBeTruthy()
  })
  it('lets the owner pick unidentified files and says why they wait',()=>{
    const ui=show('unidentified')
    const boxes=ui.getAllByRole('checkbox')
    expect(boxes.map(b=>b.getAttribute('aria-label'))).toEqual(['Vælg Syntetisk 01.png','Vælg Syntetisk <02>.png'])
    expect(boxes.every(b=>!b.checked && b.name==='image')).toBe(true)
    expect(ui.getByRole('button',{name:'Saml til kvittering'}).closest('form').getAttribute('action')).toBe('/live/receipts/combine')
    expect(ui.getByText(/Varelinjerne summer ikke.*Muligvis sammen med Syntetisk <03>.png/)).toBeTruthy()
    expect(ui.getByText('Ikke bekræftet',{exact:false})).toBeTruthy()
    expect(ui.getByRole('link',{name:'Vis Syntetisk 01.png'}).getAttribute('href')).toBe('/live/receipts/1')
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
    expect(ui.queryByRole('button')).toBeNull()
    expect(ui.queryByRole('checkbox')).toBeNull()
  })
  it('requires a ticked confirmation before sending one image',()=>{
    const ui=show('enabled')
    const box=ui.getByRole('checkbox',{name:'Jeg vil sende dette billede til Azure til aflæsning'})
    expect(box.required).toBe(true)
    expect(box.checked).toBe(false)
    expect(ui.getByRole('button',{name:'Send og aflæs'}).closest('form').getAttribute('action')).toBe('/live/receipts/1/analyze')
  })
  it('shows an unconfirmed reading, a total warning and dashes for missing values',()=>{
    const ui=show('read')
    expect(ui.getByText(/Ikke bekræftet/)).toBeTruthy()
    expect(ui.getByText(/Tjek beløb/)).toBeTruthy()
    expect(within(ui.getByRole('row',{name:/Ulæselig vare/})).getAllByText('—')).toHaveLength(2)
    expect(ui.queryByRole('button',{name:'Send og aflæs'})).toBeNull()
    expect(ui.getByRole('button',{name:'Godkend som kvittering'})).toBeTruthy()
  })
})
