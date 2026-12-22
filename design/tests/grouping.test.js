// @vitest-environment jsdom
import {it,expect} from 'vitest'
import {within,fireEvent} from '@testing-library/react'
import {readFileSync} from 'node:fs'
it('provides distinct real data routes and a demo return',()=>{
 document.body.innerHTML=readFileSync('../../src/Alfred.Draft/live.html','utf8')
 expect(within(document.body).getAllByRole('link').map(a=>a.getAttribute('href')).sort()).toEqual(['/','/live/bank','/live/receipts'])
})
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
 const count=document.querySelector('#image-count')
 expect(count?.textContent).toBe('3')
 expect(document.querySelector('#count-status').getAttribute('aria-live')).toBe('polite')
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
 expect([...grid.querySelectorAll('.rank')].map(rank=>rank.textContent)).toEqual(['2','1',''])
 const confirm=button('Opret kvittering (2)')
 const dialog=document.querySelector('#creation')
 dialog.showModal=()=>dialog.open=true
 dialog.close=()=>dialog.open=false
 fireEvent.click(confirm)
 expect(dialog.open).toBe(true)
 const submit=within(dialog).getByText('Opret kvittering')
 fireEvent.click(submit)
 fireEvent.click(submit)
 expect(document.querySelectorAll('#receipt-list tbody tr')).toHaveLength(9)
 expect(count.textContent).toBe('1')
 expect(document.querySelector('#receipt-list tbody tr').textContent).toContain('Ikke påbegyndt')
})
