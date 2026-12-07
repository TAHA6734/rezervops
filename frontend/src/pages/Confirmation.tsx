import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router'
import { ApiError, getReservation, getRoom, type Reservation, type Room } from '../api'
import { formatDate, formatPrice, nights } from '../format'
import ErrorBanner from '../components/ErrorBanner'
import { CheckIcon } from '../components/Icons'
import Spinner from '../components/Spinner'

export default function Confirmation() {
  const { id = '' } = useParams()
  const [data, setData] = useState<{ r: Reservation; room: Room } | null>(null)
  const [notFound, setNotFound] = useState(false)
  const [error, setError] = useState('')

  useEffect(() => {
    let ignore = false
    setData(null)
    setError('')
    setNotFound(false)
    getReservation(id)
      .then(async (r) => ({ r, room: await getRoom(r.roomId) }))
      .then((d) => !ignore && setData(d))
      .catch((e: ApiError) => {
        if (ignore) return
        if (e.status === 404) setNotFound(true)
        else setError(e.message)
      })
    return () => {
      ignore = true
    }
  }, [id])

  if (notFound) return <Wrap><h1 className="text-3xl">Rezervasyon bulunamadı</h1></Wrap>
  if (error) return <Wrap><ErrorBanner>{error}</ErrorBanner></Wrap>
  if (!data) return <Wrap><Spinner /></Wrap>

  const { r, room } = data
  const n = nights(r.checkIn, r.checkOut)
  const rows: [string, string][] = [
    ['Rezervasyon no', `#${r.id}`],
    ['Misafir', r.guestName],
    ['E-posta', r.email],
    ['Otel / oda', `${room.hotelName}, ${room.name}`],
    ['Giriş', formatDate(r.checkIn)],
    ['Çıkış', formatDate(r.checkOut)],
    ['Gece', String(n)],
    ['Toplam', formatPrice(n * room.pricePerNight)],
  ]

  // Onay linki sonradan açılabilir: iptal edilmiş rezervasyon "alındı" diye gösterilmesin
  const cancelled = r.status === 'Cancelled'

  return (
    <Wrap>
      {cancelled ? (
        <>
          <span aria-hidden="true" className="flex size-12 items-center justify-center rounded-full bg-nar/10 text-3xl leading-none text-nar">
            ×
          </span>
          <h1 className="mt-4 text-4xl text-nar">Bu rezervasyon iptal edildi</h1>
        </>
      ) : (
        <>
          <span className="flex size-12 items-center justify-center rounded-full bg-turkuaz text-white">
            <CheckIcon width={26} height={26} />
          </span>
          <h1 className="mt-4 text-4xl">Rezervasyonunuz alındı</h1>
        </>
      )}
      <dl className="mt-8 grid max-w-xl grid-cols-[auto_1fr] gap-x-6 gap-y-3 rounded-md border border-kum bg-white p-5 text-sm">
        {rows.map(([k, v]) => (
          <div key={k} className="contents">
            <dt className="text-ink/70">{k}</dt>
            <dd className="font-medium">{v}</dd>
          </div>
        ))}
      </dl>
      {!cancelled && (
        <p className="mt-4 flex items-center gap-2 text-sm text-ink/70">
          <CheckIcon width={16} height={16} className="text-turkuaz" /> Onay maili {r.email} adresine gönderilecek.
        </p>
      )}
      <div className="mt-6 flex gap-6 text-sm font-medium">
        <Link to={`/rezervasyonlarim?email=${encodeURIComponent(r.email)}`} className="text-cini underline underline-offset-4">
          Rezervasyonlarım
        </Link>
        <Link to="/" className="text-cini underline underline-offset-4">
          Yeni arama
        </Link>
      </div>
    </Wrap>
  )
}

const Wrap = ({ children }: { children: React.ReactNode }) => (
  <div className="mx-auto max-w-[72rem] px-4 py-10">{children}</div>
)
