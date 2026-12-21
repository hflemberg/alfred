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
 expect(button('Opret kvittering (0)').disabled).toBe(true)
 const photos=ui.getAllByRole('checkbox')
 expect(photos.every(p=>!p.checked)).toBe(true)
 fireEvent.click(photos[0])
 expect(button('Opret kvittering (1)').disabled).toBe(false)
 fireEvent.click(photos[1])
 expect(button('Opret kvittering (2)').disabled).toBe(false)
 fireEvent.click(photos[0])
 expect(button('Opret kvittering (1)').disabled).toBe(false)
})
