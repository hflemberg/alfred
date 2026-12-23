// @vitest-environment jsdom
import {describe,it,expect,beforeAll} from 'vitest'
import {within} from '@testing-library/react'
import {execFileSync} from 'node:child_process'

const pages={}
beforeAll(()=>{
  execFileSync('dotnet',['build','../../src/Receipt.Tests'],{stdio:'ignore',timeout:170000})
  for(const state of ['empty','list','disabled','enabled','read'])
    pages[state]=execFileSync('dotnet',['run','--no-build','--project','../../src/Receipt.Tests','--','--example',state],{encoding:'utf8'})
},180000)
const show=state=>{ document.documentElement.innerHTML=pages[state]; return within(document.body) }

describe('imported receipt list',()=>{
  it('offers an explicit import when nothing is imported',()=>{
    const ui=show('empty')
    expect(ui.getByText('Ingen billeder er hentet endnu.')).toBeTruthy()
    expect(ui.getByRole('button',{name:'Hent billedliste fra Drev'}).closest('form').getAttribute('method')).toBe('post')
    expect(ui.queryByRole('table')).toBeNull()
  })
  it('shows status, unknown values and escaped names',()=>{
    const ui=show('list')
    expect(ui.getAllByRole('columnheader').map(c=>c.textContent)).toEqual(['Filnavn','Status','Dato','Butiksnavn','Totalbeløb'])
    expect(ui.getByRole('link',{name:'Syntetisk <02>.png'}).getAttribute('href')).toBe('/live/receipts/2')
    const waiting=within(ui.getByRole('row',{name:/Syntetisk 01/}))
    expect(waiting.getByText('Ikke påbegyndt')).toBeTruthy()
    expect(waiting.getAllByText('—')).toHaveLength(3)
    expect(waiting.queryByText('Ikke bekræftet')).toBeNull()
    const total=within(ui.getByRole('row',{name:/Testkøbmanden/})).getByRole('cell',{name:/100,00 DKK/})
    expect(within(total).getByText('Ikke bekræftet')).toBeTruthy()
    expect(ui.queryByRole('button',{name:/Send/})).toBeNull()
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
  })
})
