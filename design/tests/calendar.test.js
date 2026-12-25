// @vitest-environment jsdom
import {beforeAll, beforeEach, expect, it, vi} from 'vitest'
import {fireEvent, waitFor, within} from '@testing-library/react'
import {execFileSync} from 'node:child_process'
import {readFileSync} from 'node:fs'

const script = readFileSync('../../src/Alfred.Draft/Calendar/calendar.js','utf8')
const project = '../../src/Calendar.Tests'
const examples = {}
beforeAll(() => {
 execFileSync('dotnet',['build',project],{stdio:'ignore',timeout:170000})
 for (const mode of ['unconnected','connected']) {
  examples[mode] = execFileSync('dotnet',['run','--no-build','--project',project,'--','--example',mode],{encoding:'utf8'})
 }
},180000)

beforeEach(() => {
 document.adoptedStyleSheets = []
 CSSStyleSheet.prototype.replaceSync = function () {
  while (this.cssRules.length) this.deleteRule(0)
 }
 window.matchMedia = () => ({matches:true,addEventListener() {}})
 vi.stubGlobal('fetch',vi.fn())
 localStorage.clear()
})

function open(mode) {
 document.documentElement.innerHTML = examples[mode]
 new Function(script)()
 return within(document.body)
}

it('keeps the approved calendar frame inactive without a connection', () => {
 const ui = open('unconnected')
 expect(ui.getByLabelText('Visning').disabled).toBe(true)
 expect(ui.getByRole('button',{name:'Ny aftale'}).disabled).toBe(true)
 expect(ui.getByRole('button',{name:'Forrige periode'}).disabled).toBe(true)
 expect(ui.getByRole('link',{name:'Forbind Google Kalender i Indstillinger'}).getAttribute('href')).toBe('/indstillinger#calendar-settings')
 expect(ui.queryByText('Fiktive aftaler')).toBeNull()
 expect(fetch).not.toHaveBeenCalled()
})

it('announces provider failure and loads the requested period after retry', async () => {
 fetch.mockResolvedValueOnce(Response.json({message:'Syntetisk fejl'},{status:502}))
 fetch.mockResolvedValueOnce(Response.json({
  calendars:[{id:'owner',name:'Syntetisk kalender',group:'Egne',color:'blue',writable:true,primary:true}],events:[]
 }))
 const ui = open('connected')
 await waitFor(() => expect(ui.getByRole('alert').textContent).toBe('Syntetisk fejl'))
 fireEvent.change(ui.getByLabelText('Visning'),{target:{value:'work'}})
 await waitFor(() => expect(ui.getByRole('checkbox',{name:'Syntetisk kalender'}).checked).toBe(true))
 expect(fetch.mock.calls[1][0]).toBe('/kalender/data?start=2026-03-23&end=2026-03-28')
 expect(ui.queryByRole('alert')).toBeNull()
 expect(ui.getByRole('button',{name:'Ny aftale'}).disabled).toBe(false)
})
