import { useEffect, useState, type FormEvent } from 'react'
import { Link, useSearchParams } from 'react-router'
import { ApiError, getCities, getHotels, type Hotel } from '../api'
import { addDays, todayIso } from '../format'
import DateFields from '../components/DateFields'
import ErrorBanner from '../components/ErrorBanner'
import HotelMark from '../components/HotelMark'
import { PinIcon } from '../components/Icons'
import Spinner from '../components/Spinner'
import { starPattern } from '../components/pattern'
import { btnCls, inputCls, labelCls } from '../components/ui'

export default function Home() {
  const [params, setParams] = useSearchParams()
  const qCity = params.get('city') ?? ''
  const qIn = params.get('checkIn') ?? ''
  const qOut = params.get('checkOut') ?? ''
  const searched = !!(qIn && qOut)

  const [city, setCity] = useState(qCity)
  const [checkIn, setCheckIn] = useState(qIn || todayIso())
  const [checkOut, setCheckOut] = useState(qOut || addDays(todayIso(), 1))
  const [formError, setFormError] = useState('')

  const [cities, setCities] = useState<string[]>([])
  const [citiesError, setCitiesError] = useState('')
  const [hotels, setHotels] = useState<Hotel[] | null>(null)
  const [error, setError] = useState('')
  // Aynı parametrelerle tekrar "Ara" URL'yi değiştirmez; bu sayaç effect'i yine de tetikler (hata sonrası yeniden deneme)
  const [searchCount, setSearchCount] = useState(0)

  useEffect(() => {
    let ignore = false
    getCities()
      .then((c) => !ignore && setCities(c))
      .catch((e: ApiError) => !ignore && setCitiesError(e.message))
    return () => {
      ignore = true
    }
  }, [])

  useEffect(() => {
    if (!qIn || !qOut) return
    let ignore = false
    setError('') // yeniden denerken eski uyarı "aranıyor" ile birlikte görünmesin
    getHotels({ city: qCity, checkIn: qIn, checkOut: qOut })
      .then((h) => {
        if (ignore) return
        setError('')
        setHotels(h)
      })
      .catch((e: ApiError) => {
        if (ignore) return
        setHotels([])
        setError(e.message)
      })
    return () => {
      ignore = true
      setHotels(null)
    }
  }, [qCity, qIn, qOut, searchCount])

  function submit(e: FormEvent) {
    e.preventDefault()
    if (checkOut <= checkIn) return setFormError('Çıkış tarihi giriş tarihinden sonra olmalıdır.')
    setFormError('')
    setParams({ ...(city && { city }), checkIn, checkOut })
    setSearchCount((n) => n + 1)
  }

  return (
    <>
      <section className="bg-cini pb-20" style={{ backgroundImage: starPattern('#ffffff', 0.12, 56) }}>
        <div className="mx-auto max-w-[72rem] px-4 pt-12 sm:pt-16">
          <h1 className="max-w-2xl text-4xl leading-tight text-white sm:text-5xl">
            Konaklayacağın oteli bul, tarihini ayır.
          </h1>
          <p className="mt-4 max-w-xl text-white/85">
            Şehrini ve tarihlerini seç; o günler için boş odası olan otelleri hemen görelim.
          </p>
        </div>
      </section>

      <div className="mx-auto max-w-[72rem] px-4">
        <form
          onSubmit={submit}
          className="relative -mt-12 grid gap-4 rounded-md border border-kum bg-white p-5 md:grid-cols-4 md:items-end"
        >
          <div>
            <label htmlFor="city" className={labelCls}>
              Şehir
            </label>
            <select id="city" value={city} onChange={(e) => setCity(e.target.value)} className={inputCls}>
              <option value="">Tüm şehirler</option>
              {cities.map((c) => (
                <option key={c} value={c}>
                  {c}
                </option>
              ))}
            </select>
          </div>
          <DateFields
            checkIn={checkIn}
            checkOut={checkOut}
            onChange={(ci, co) => {
              setCheckIn(ci)
              setCheckOut(co)
            }}
          />
          <button type="submit" className={btnCls}>
            Otel ara
          </button>
          {formError && (
            <div className="md:col-span-4">
              <ErrorBanner>{formError}</ErrorBanner>
            </div>
          )}
          {citiesError && (
            <div className="md:col-span-4">
              <ErrorBanner>{citiesError}</ErrorBanner>
            </div>
          )}
        </form>

        <section className="py-10" aria-live="polite">
          {searched && hotels === null && <Spinner text="Oteller aranıyor…" />}
          {error && <ErrorBanner>{error}</ErrorBanner>}
          {hotels && hotels.length === 0 && !error && (
            <p className="text-ink/80">
              Bu tarihlerde boş odası olan otel bulunamadı. Tarihleri değiştirip tekrar arayın.
            </p>
          )}
          {hotels && hotels.length > 0 && (
            <ul className="grid gap-4 md:grid-cols-2 lg:grid-cols-3">
              {hotels.map((h) => (
                <li key={h.id} className="flex flex-col gap-3 rounded-md border border-kum bg-white p-4">
                  <div className="flex items-center gap-3">
                    <HotelMark name={h.name} />
                    <div>
                      <h2 className="text-lg leading-snug">{h.name}</h2>
                      <p className="flex items-center gap-1 text-sm text-ink/70">
                        <PinIcon width={14} height={14} /> {h.city}
                      </p>
                    </div>
                  </div>
                  <p className="flex-1 text-sm text-ink/80">{h.description}</p>
                  <Link
                    to={`/oteller/${h.id}?checkIn=${qIn}&checkOut=${qOut}`}
                    className="self-start text-sm font-medium text-cini underline underline-offset-4"
                  >
                    Odaları gör
                  </Link>
                </li>
              ))}
            </ul>
          )}
        </section>
      </div>
    </>
  )
}
