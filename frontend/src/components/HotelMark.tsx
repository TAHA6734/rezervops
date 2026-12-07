import { starPattern } from './pattern'

const variants = [
  { bg: 'bg-cini', stroke: '#ffffff' },
  { bg: 'bg-turkuaz', stroke: '#ffffff' },
  { bg: 'bg-ink', stroke: '#2b8c88' },
]

// Otel adından basit hash ile 3 renk varyantından biri seçilir; görsel yerine desenli blok + baş harf.
export default function HotelMark({ name }: { name: string }) {
  let h = 0
  for (const ch of name) h = (h * 31 + ch.charCodeAt(0)) >>> 0
  const v = variants[h % variants.length]
  return (
    <div
      aria-hidden="true"
      className={`flex size-14 shrink-0 items-center justify-center rounded-md font-serif text-2xl text-white ${v.bg}`}
      style={{ backgroundImage: starPattern(v.stroke, 0.35, 28) }}
    >
      {name.charAt(0).toLocaleUpperCase('tr-TR')}
    </div>
  )
}
