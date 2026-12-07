import { useId } from 'react'
import { addDays, todayIso } from '../format'
import { inputCls, labelCls } from './ui'

type Props = { checkIn: string; checkOut: string; onChange: (checkIn: string, checkOut: string) => void }

export default function DateFields({ checkIn, checkOut, onChange }: Props) {
  const id = useId()
  return (
    <>
      <div>
        <label htmlFor={`${id}-in`} className={labelCls}>
          Giriş tarihi
        </label>
        <input
          id={`${id}-in`}
          type="date"
          required
          min={todayIso()}
          value={checkIn}
          onChange={(e) => {
            const ci = e.target.value
            onChange(ci, ci && checkOut <= ci ? addDays(ci, 1) : checkOut)
          }}
          className={inputCls}
        />
      </div>
      <div>
        <label htmlFor={`${id}-out`} className={labelCls}>
          Çıkış tarihi
        </label>
        <input
          id={`${id}-out`}
          type="date"
          required
          min={checkIn ? addDays(checkIn, 1) : todayIso()}
          value={checkOut}
          onChange={(e) => onChange(checkIn, e.target.value)}
          className={inputCls}
        />
      </div>
    </>
  )
}
