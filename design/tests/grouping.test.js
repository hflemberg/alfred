// @vitest-environment jsdom
import {it,expect} from 'vitest'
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
 expect(ui.queryByRole('checkbox')).toBeNull()
 fireEvent.click(ui.getByRole('tab',{name:'Uidentificerede billeder'}))
 expect(button('Opret kvittering (0)').disabled).toBe(true)
 const photos=ui.getAllByRole('checkbox')
 const grid=ui.getByRole('list',{name:'Uidentificerede billeder'})
 expect(within(grid).getAllByRole('listitem')).toHaveLength(3)
 expect(within(grid).getAllByRole('button',{name:/Vis /})).toHaveLength(3)
 expect(photos.every(p=>!p.checked)).toBe(true)
 fireEvent.click(photos[0])
 expect(button('Opret kvittering (1)').disabled).toBe(false)
 fireEvent.click(photos[1])
 expect(button('Opret kvittering (2)').disabled).toBe(false)
 fireEvent.click(photos[0])
 expect(button('Opret kvittering (1)').disabled).toBe(false)
 fireEvent.click(photos[0])
 fireEvent.click(button('Opret kvittering (2)'))
 const confirm=button('Opret kvittering')
 expect(confirm.disabled).toBe(true)
 fireEvent.click(button('Placér IMG_8142.jpg'))
 expect(confirm.disabled).toBe(true)
 fireEvent.click(button('Placér SCAN_03.jpg'))
 expect(confirm.disabled).toBe(false)
 fireEvent.click(button('Placér IMG_8142.jpg'))
 expect(confirm.disabled).toBe(true)
 expect(button('Placér SCAN_03.jpg').textContent).toContain('1')
 fireEvent.click(button('Placér IMG_8142.jpg'))
 const dialog=document.querySelector('#creation')
 dialog.showModal=()=>dialog.open=true
 dialog.close=()=>dialog.open=false
 fireEvent.click(confirm)
 expect(dialog.open).toBe(true)
 const submit=within(dialog).getByText('Opret kvittering')
 fireEvent.click(submit)
 fireEvent.click(submit)
 expect(document.querySelectorAll('#receipt-list tbody tr')).toHaveLength(9)
})
