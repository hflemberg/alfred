// @vitest-environment jsdom
import {describe,it,expect,beforeAll,beforeEach,vi} from 'vitest'
import {within,waitFor} from '@testing-library/react'
import {execFileSync} from 'node:child_process'
import {readFileSync} from 'node:fs'

// The app's script over the app's own markup of the account list. jsdom has no layout, so dragging is left to Playwright.
let page
const script=readFileSync('../../src/Alfred.Draft/Web/app.js','utf8')
beforeAll(()=>{
  execFileSync('dotnet',['build','../../src/Receipt.Tests'],{stdio:'ignore',timeout:170000})
  page=execFileSync('dotnet',['run','--no-build','--project','../../src/Receipt.Tests','--','--example','accounts'],{encoding:'utf8'})
},180000)

let ui
beforeEach(()=>{
  document.documentElement.innerHTML=page
  window.matchMedia=()=>({})
  Element.prototype.scrollIntoView=()=>{}
  vi.stubGlobal('fetch',vi.fn())
  new Function(script)()
  ui=within(document.body)
})
const click=name=>ui.getByRole('button',{name}).click()
const group=()=>click('Gruppér')
const names=()=>ui.getAllByLabelText('Gruppenavn')
const type=(field,value)=>{ field.value=value; field.dispatchEvent(new Event('input',{bubbles:true})) }
const notice=()=>document.querySelector('#notice').textContent
const headings=()=>ui.getAllByRole('heading',{level:2}).map(h=>h.textContent)

describe('the Gruppér mode',()=>{
  it('edits a draft that Annuller discards',()=>{
    group()
    expect(names().map(n=>n.value)).toEqual(['Hverdag','Konti','Tom'])
    expect(document.activeElement).toBe(names()[0])
    expect(document.querySelector('#accounts').hidden).toBe(true)
    expect(ui.getByText('Bankens navn: Budget <Test>')).toBeTruthy()
    expect(ui.getByText('Ingen konti i gruppen.')).toBeTruthy()
    type(names()[0],'Andet')
    click('Flyt gruppen Andet ned')
    click('Annuller')
    expect(document.activeElement).toBe(ui.getByRole('button',{name:'Gruppér'}))
    expect(headings()).toEqual(['Hverdag','Konti'])
    group()
    expect(names().map(n=>n.value)).toEqual(['Hverdag','Konti','Tom'])
    expect(fetch).not.toHaveBeenCalled()
  })
  it('refuses a missing or repeated group name without a request',()=>{
    group()
    type(names()[2],'hverdag')
    click('Gem')
    expect(notice()).toBe('To grupper kan ikke begge hedde hverdag.')
    expect(document.activeElement).toBe(names()[2])
    type(names()[2],' ')
    click('Gem')
    expect(notice()).toBe('Giv gruppen et navn, eller slet den.')
    expect(fetch).not.toHaveBeenCalled()
  })
  it('sends the whole arrangement and keeps it when the save fails',async()=>{
    fetch.mockResolvedValueOnce(new Response('Listen har ændret sig.',{status:400}))
    group()
    click('Slet gruppen Hverdag')
    expect(notice()).toBe('Hverdag er slettet. Kontiene er flyttet til Konti.')
    click('+ Tilføj gruppe')
    expect(document.activeElement).toBe(names().at(-1))
    type(names().at(-1),'Ny')
    type(names()[0],'')
    type(ui.getByLabelText('Navn på Budget <Test>'),'Budget <Test>')
    const choice=ui.getByLabelText('Gruppe for Ferie')
    expect([...choice.options].map(o=>o.textContent)).toEqual(['Konti','Tom','Ny'])
    choice.value='2'
    choice.dispatchEvent(new Event('change'))
    click('Gem')
    await waitFor(()=>expect(notice()).toBe('Listen har ændret sig.'))
    const [address,{method,body}]=fetch.mock.calls[0]
    expect([address,method]).toEqual(['/konti/grupper','POST'])
    expect([...body]).toEqual([
      ['group','1'],['group-1-name','Konti'],['members-1','11'],['account-11-name',''],
      ['group','3'],['group-3-name','Tom'],
      ['group','new1'],['group-new1-name','Ny'],['members-new1','12'],['account-12-name',''],
      ['deleted','2']])
    expect(names().at(-1).value).toBe('Ny')
    expect(ui.getByRole('button',{name:'Gem'}).disabled).toBe(false)
  })
  it('draws the list from the server after a save',async()=>{
    fetch.mockResolvedValueOnce(new Response('')).mockResolvedValueOnce(new Response(page.replace('>Hverdag</h2>','>Gemt navn</h2>')))
    group()
    click('Gem')
    // As in the mockup the save is only read aloud; nothing is written on the page.
    await waitFor(()=>expect(ui.getByText('Gemt')).toBeTruthy())
    expect(notice()).toBe('')
    expect(headings()).toEqual(['Gemt navn','Konti'])
    expect(document.querySelector('#accounts').hidden).toBe(false)
    expect(document.activeElement).toBe(ui.getByRole('button',{name:'Gruppér'}))
  })
})
