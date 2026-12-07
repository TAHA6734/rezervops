import { useEffect, useState, type FormEvent } from 'react'
import { Link, useParams, useSearchParams } from 'react-router'
import { ApiError, getHotels, getRooms, type Hotel, type Room } from '../api'
import { addDays, formatDate, formatPrice, nights, todayIso } from '../format'
import DateFields from '../components/DateFields'
import ErrorBanner from '../components/ErrorBanner'
import { PersonIcon, PinIcon } from '../components/Icons'
import Spinner from '../components/Spinner'
import { badgeCls, btnCls } from '../components/ui'

type Data = { hotel: Hotel | null; name: string; rooms: Room[]; available: Set<number> }

export default function HotelDetail() {
  const { id = '' } = useParams()
  const [params, setParams] = useSearchParams()
  const checkIn = params.get('checkIn') || todayIso()
  const checkOut = params.get('checkOut') || addDays(checkIn, 1)

  const [ci, setCi] = useState(checkIn)
  const [co, setCo] = useState(checkOut)
  const [formError, setFormError] = useState('')
  const [data, setData] = useState<Data | null>(null)
  const [notFound, setNotFound] = useState(false)
  const [error, setError] = useState('')

  useEffect(() => {
    let ignore = false
    setData(null)
    setError('')
    setNotFound(false)
    Promise.all([getRooms(id), getRooms(id, { checkIn, checkOut }), getHotels()])
      .then(([rooms, free, hotels]) => {
        if (ignore) return
        const hotel = hotels.find((h) => String(h.id) === id) ?? null
        if (!hotel && rooms.length === 0) return setNotFound(true)
        setData({
          hotel,
          name: hotel?.name ?? rooms[0].hotelName,
          rooms,
          available: new Set(free.map((r) => r.id)),
        })
      })
      .catch((e: ApiError) => {
        if (ignore) return
        if (e.status === 404) setNotFound(true)
        else setError(e.message)
      })
    return () => {
      ignore = true
    }
  }, [id, checkIn, checkOut])

  function submit(e: FormEvent) {
    e.preventDefault()
    if (co <= ci) return setFormError('Çıkış tarihi giriş tarihinden sonra olmalıdır.')
    setFormError('')
    setParams({ checkIn: ci, checkOut: co })
  }

  const n = nights(checkIn, checkOut)

  return (
    <div className="mx-auto max-w-[72rem] px-4 py-10">
      <Link to="/" className="text-sm text-cini underline underline-offset-4">
        Aramaya dön
      </Link>

      {notFound && <h1 className="mt-6 text-3xl">Otel bulunamadı</h1>}
      {error && (
        <div className="mt-6">
          <ErrorBanner>{error}</ErrorBanner>
        </div>
      )}
      {!data && !notFound && !error && <Spinner />}

      {data && (
        <>
          <h1 className="mt-6 text-3xl">{data.name}</h1>
          {data.hotel && (
            <>
              <p className="mt-1 flex items-center gap-1 text-ink/70">
                <PinIcon width={16} height={16} /> {data.hotel.city}
              </p>
              <p className="mt-3 max-w-2xl text-ink/80">{data.hotel.description}</p>
            </>
          )}

          <form onSubmit={submit} className="mt-8 grid gap-4 rounded-md border border-kum bg-white p-4 sm:grid-cols-3 sm:items-end">
            <DateFields
              checkIn={ci}
              checkOut={co}
              onChange={(a, b) => {
                setCi(a)
                setCo(b)
              }}
            />
            <button type="submit" className={btnCls}>
              Tarihleri güncelle
            </button>
            {formError && (
              <div className="sm:col-span-3">
                <ErrorBanner>{formError}</ErrorBanner>
              </div>
            )}
          </form>

          <h2 className="mt-10 text-2xl">Odalar</h2>
          <p className="mt-1 text-sm text-ink/70">
            {formatDate(checkIn)} - {formatDate(checkOut)}, {n} gece
          </p>
          {data.rooms.length === 0 && <p className="mt-4">Bu otelde oda bulunmuyor.</p>}
          <ul className="mt-4 grid gap-4 md:grid-cols-2">
            {data.rooms.map((r) => {
              const free = data.available.has(r.id)
              return (
                <li key={r.id} className="flex flex-col gap-3 rounded-md border border-kum bg-white p-4">
                  <div className="flex items-start justify-between gap-2">
                    <h3 className="text-lg">{r.name}</h3>
                    <span className={`${badgeCls} ${free ? 'bg-turkuaz/15 text-[#1f6b68]' : 'bg-nar/10 text-nar'}`}>
                      {free ? 'Müsait' : 'Bu tarihlerde dolu'}
                    </span>
                  </div>
                  <p className="flex items-center gap-1 text-sm text-ink/80">
                    <PersonIcon width={16} height={16} /> {r.capacity} kişilik
                  </p>
                  <p className="text-sm">
                    <span className="font-medium">{formatPrice(r.pricePerNight)}</span> / gece
                    {n > 0 && <span className="text-ink/70">, toplam {formatPrice(n * r.pricePerNight)}</span>}
                  </p>
                  {free && (
                    <Link
                      to={`/rezervasyon?roomId=${r.id}&checkIn=${checkIn}&checkOut=${checkOut}`}
                      className={`${btnCls} self-start`}
                    >
                      Rezervasyon yap
                    </Link>
                  )}
                </li>
              )
            })}
          </ul>
        </>
      )}
    </div>
  )
}
