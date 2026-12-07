import { useEffect, useState, type FormEvent } from 'react'
import { useSearchParams } from 'react-router'
import { ApiError, cancelReservation, getRoom, listReservations, type Reservation, type Room } from '../api'
import { formatDate, formatPrice, nights } from '../format'
import ErrorBanner from '../components/ErrorBanner'
import Spinner from '../components/Spinner'
import { badgeCls, btnCls, inputCls, labelCls } from '../components/ui'

export default function MyReservations() {
  const [params, setParams] = useSearchParams()
  const qEmail = params.get('email') ?? ''
  const [email, setEmail] = useState(qEmail)
  const [items, setItems] = useState<Reservation[] | null>(null)
  const [rooms, setRooms] = useState<Map<number, Room>>(new Map())
  const [error, setError] = useState('')
  const [cancelError, setCancelError] = useState('')
  const [cancelling, setCancelling] = useState<number | null>(null)

  useEffect(() => {
    if (!qEmail) return
    let ignore = false
    setItems(null)
    setError('')
    listReservations(qEmail)
      .then(async (list) => {
        const ids = [...new Set(list.map((r) => r.roomId))]
        // Bir oda alınamazsa liste yine gösterilsin; o satır "Oda {id}" yedeğine düşer
        const found = await Promise.allSettled(ids.map(getRoom))
        if (ignore) return
        setRooms(new Map(found.flatMap((s) => (s.status === 'fulfilled' ? [[s.value.id, s.value] as const] : []))))
        setItems(list)
      })
      .catch((e: ApiError) => {
        if (ignore) return
        setItems([])
        setError(e.message)
      })
    return () => {
      ignore = true
    }
  }, [qEmail])

  function submit(e: FormEvent) {
    e.preventDefault()
    setCancelError('')
    setParams({ email: email.trim() })
  }

  async function cancel(r: Reservation) {
    if (!window.confirm(`#${r.id} numaralı rezervasyon iptal edilsin mi? Bu işlem geri alınamaz.`)) return
    setCancelError('')
    setCancelling(r.id)
    try {
      const updated = await cancelReservation(r.id)
      setItems((list) => list?.map((x) => (x.id === updated.id ? updated : x)) ?? null)
    } catch (e) {
      setCancelError(e instanceof ApiError ? e.message : 'Beklenmeyen bir hata oluştu.')
    } finally {
      setCancelling(null)
    }
  }

  return (
    <div className="mx-auto max-w-[72rem] px-4 py-10">
      <h1 className="text-3xl">Rezervasyonlarım</h1>
      <form onSubmit={submit} className="mt-6 flex max-w-xl flex-col gap-4 sm:flex-row sm:items-end">
        <div className="flex-1">
          <label htmlFor="email" className={labelCls}>
            E-posta
          </label>
          <input
            id="email"
            type="email"
            required
            autoComplete="email"
            value={email}
            onChange={(e) => setEmail(e.target.value)}
            className={inputCls}
          />
        </div>
        <button type="submit" className={btnCls}>
          Rezervasyonlarımı göster
        </button>
      </form>

      <section className="mt-8" aria-live="polite">
        {qEmail && items === null && <Spinner />}
        {error && <ErrorBanner>{error}</ErrorBanner>}
        {cancelError && (
          <div className="mb-4">
            <ErrorBanner>{cancelError}</ErrorBanner>
          </div>
        )}
        {items && items.length === 0 && !error && <p>Bu e-posta adresiyle rezervasyon bulunamadı.</p>}
        {items && items.length > 0 && (
          <ul className="grid gap-4">
            {items.map((r) => {
              const room = rooms.get(r.roomId)
              const n = nights(r.checkIn, r.checkOut)
              const active = r.status === 'Active'
              return (
                <li key={r.id} className="flex flex-col gap-3 rounded-md border border-kum bg-white p-4 sm:flex-row sm:items-center sm:justify-between">
                  <div>
                    <p className="flex items-center gap-2">
                      <span className="font-medium">#{r.id}</span>
                      <span className={`${badgeCls} ${active ? 'bg-turkuaz/15 text-[#1f6b68]' : 'bg-kum text-ink/70'}`}>
                        {active ? 'Aktif' : 'İptal edildi'}
                      </span>
                    </p>
                    <p className="mt-1 font-serif text-lg">
                      {room ? `${room.hotelName}, ${room.name}` : `Oda ${r.roomId}`}
                    </p>
                    <p className="text-sm text-ink/70">
                      {formatDate(r.checkIn)} - {formatDate(r.checkOut)}, {n} gece
                      {room && `, ${formatPrice(n * room.pricePerNight)}`}
                    </p>
                  </div>
                  {active && (
                    <button
                      type="button"
                      disabled={cancelling === r.id}
                      onClick={() => cancel(r)}
                      className="rounded-md border border-nar px-4 py-2 text-sm font-medium text-nar hover:bg-nar/5 disabled:opacity-60"
                    >
                      {cancelling === r.id ? 'İptal ediliyor…' : 'İptal et'}
                    </button>
                  )}
                </li>
              )
            })}
          </ul>
        )}
      </section>
    </div>
  )
}
