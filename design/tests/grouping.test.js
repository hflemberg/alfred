// @vitest-environment jsdom
import {it,expect,vi} from 'vitest'
import {within,fireEvent} from '@testing-library/react'
import {readFileSync} from 'node:fs'
it('requires explicit selection and confirmation',()=>{
 const html=readFileSync('../index.html','utf8')
 document.body.innerHTML=html
 window.scrollTo=()=>{}
 new Function(document.querySelector('script').textContent)()
 const ui=within(document.body)
 const button=name=>ui.getByRole('button',{name})
 fireEvent.click(button('Kvitteringer'))
 expect(ui.getByRole('tab',{selected:true}).textContent).toBe('Kvitteringer')
 // The box for showing states is the mockup's own and not part of the design.
 const checkboxes=()=>ui.queryAllByRole('checkbox').filter(box=>!box.closest('#demo'))
 expect(checkboxes()).toHaveLength(0)
 const count=document.querySelector('#image-count')
 // Three pictures to group, and five examples of files that are not read.
 expect(count?.textContent).toBe('8')
 expect(document.querySelector('#count-status').getAttribute('aria-live')).toBe('polite')
 fireEvent.click(ui.getByRole('tab',{name:'Uidentificerede billeder'}))
 expect(button('Opret kvittering (0)').disabled).toBe(true)
 const photos=checkboxes()
 // The pictures are divided by the date read on them, one list a date.
 const grids=ui.getAllByRole('list',{name:/^Uidentificerede billeder, /})
 expect(grids.flatMap(grid=>within(grid).getAllByRole('listitem'))).toHaveLength(8)
 expect(grids.flatMap(grid=>within(grid).getAllByRole('button',{name:/Vis /}))).toHaveLength(8)
 expect(photos.every(p=>!p.checked)).toBe(true)
 fireEvent.click(photos[0])
 expect(button('Opret kvittering (1)').disabled).toBe(false)
 fireEvent.click(photos[1])
 expect(button('Opret kvittering (2)').disabled).toBe(false)
 fireEvent.click(photos[0])
 expect(button('Opret kvittering (1)').disabled).toBe(false)
 fireEvent.click(photos[0])
 expect([...document.querySelectorAll('#inbox .rank')].map(rank=>rank.textContent)).toEqual(['2','1','','','','','',''])
 const receipts=()=>document.querySelectorAll('#receipt-list tbody tr').length, before=receipts()
 const confirm=button('Opret kvittering (2)')
 const dialog=document.querySelector('#creation')
 dialog.showModal=()=>dialog.open=true
 dialog.close=()=>dialog.open=false
 fireEvent.click(confirm)
 expect(dialog.open).toBe(true)
 const submit=within(dialog).getByText('Opret kvittering')
 // The button spins until the operation is done; a second click meanwhile does nothing.
 vi.useFakeTimers()
 fireEvent.click(submit)
 fireEvent.click(submit)
 expect(submit.getAttribute('aria-busy')).toBe('true')
 expect(receipts()).toBe(before)
 vi.advanceTimersByTime(1000)
 vi.useRealTimers()
 expect(receipts()).toBe(before+1)
 expect(count.textContent).toBe('6')
 // It has no date yet, so it is listed last, and it has the focus.
 expect(document.activeElement.closest('tr').textContent).toContain('Ikke påbegyndt')
})
