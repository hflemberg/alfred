// @vitest-environment jsdom
import {it,expect,vi} from 'vitest'
import {within,fireEvent} from '@testing-library/react'
import {readFileSync} from 'node:fs'
it('approves a picture only from its own page',()=>{
 const html=readFileSync('../index.html','utf8')
 document.body.innerHTML=html
 window.scrollTo=()=>{}
 // The receipts are a tab of Økonomi that a later script adds, so the page itself is opened.
 new Function(document.querySelector('script').textContent+';show(5)')()
 const ui=within(document.body)
 const button=name=>ui.getByRole('button',{name})
 expect(ui.getByRole('tab',{selected:true}).textContent).toBe('Kvitteringer')
 // The box for showing states is the mockup's own and not part of the design.
 const checkboxes=()=>ui.queryAllByRole('checkbox').filter(box=>!box.closest('#demo'))
 expect(checkboxes()).toHaveLength(0)
 const count=document.querySelector('#image-count')
 // Three readable pictures and five examples of files that are not read.
 expect(count?.textContent).toBe('8')
 expect(document.querySelector('#count-status').getAttribute('aria-live')).toBe('polite')
 fireEvent.click(ui.getByRole('tab',{name:'Uidentificerede billeder'}))
 const grid=ui.getByRole('list',{name:/^Uidentificerede billeder, /})
 expect(within(grid).getAllByRole('listitem')).toHaveLength(8)
 expect(checkboxes()).toHaveLength(0)
 expect(ui.queryByRole('button',{name:/Opret kvittering|Godkend som kvittering/})).toBeNull()
 const receipts=()=>document.querySelectorAll('#receipt-list tbody tr').length, before=receipts()
 fireEvent.click(button('Vis IMG_8143.jpg'))
 expect(ui.getByLabelText('Butik').value).toBe('Min Købmand')
 const submit=button('Gem og godkend kvittering')
 // The button spins until the operation is done; a second click meanwhile does nothing.
 vi.useFakeTimers()
 fireEvent.click(submit)
 fireEvent.click(submit)
 expect(submit.getAttribute('aria-busy')).toBe('true')
 expect(receipts()).toBe(before)
 vi.advanceTimersByTime(1000)
 vi.useRealTimers()
 expect(receipts()).toBe(before+1)
 expect(count.textContent).toBe('7')
 // Back on the pictures, without the approved one.
 expect(within(ui.getByRole('list',{name:/^Uidentificerede billeder, /})).getAllByRole('listitem')).toHaveLength(7)
})
