import { useEffect, useState, type FormEvent } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { ApiError, createReservation, getRoom, type Room } from '../api'
import { addDays, formatPrice, nights, todayIso } from '../format'
import ErrorBanner from '../components/ErrorBanner'
import Spinner from '../components/Spinner'
import { btnCls, inputCls, labelCls } from '../components/ui'

type Field = 'guestName' | 'email' | 'checkIn' | 'checkOut'
type Errors = Partial<Record<Field, string>>

// Sunucunun 400 detail metnini anahtar kelimeyle bir alana eşler; eşleşmezse null (form üstü banner).
// Sıra önemli: "Çıkış tarihi giriş..." mesajı çıkış alanına gitsin diye çıkış girişten önce bakılır.
export function fieldForDetail(detail: string): Field | null {
  const d = detail.toLocaleLowerCase('tr-TR')
  if (d.includes('e-posta')) return 'email'
  if (d.includes('çıkış')) return 'checkOut'
  if (d.includes('giriş')) return 'checkIn'
  if (d.includes('tarih')) return 'checkOut'
  if (d.includes('misafir')) return 'guestName'
  return null
}

// Sunucudaki kalıpla aynı: domain parçalarında nokta yok (doğrusal süre). 254 = RFC 5321 yol sınırı.
// JS'te $ (m bayrağı yokken) sadece metnin sonu; .NET'teki \z ile aynı.
export const EMAIL_RE = /^[^@\s]+@[^@\s.]+(?:\.[^@\s.]+)+$/

export function validEmail(s: string): boolean {
  return s.length <= 254 && EMAIL_RE.test(s)
}

function validate(v: Record<Field, string>): Errors {
  const e: Errors = {}
  if (!v.guestName.trim()) e.guestName = 'Misafir adı boş olamaz.'
  if (!validEmail(v.email.trim())) e.email = 'Geçerli bir e-posta adresi girin.'
  if (!v.checkIn || v.checkIn < todayIso()) e.checkIn = 'Giriş tarihi bugünden önce olamaz.'
  if (!v.checkOut || v.checkOut <= v.checkIn) e.checkOut = 'Çıkış tarihi giriş tarihinden sonra olmalıdır.'
  return e
}

export default function ReservationForm() {
  const [params] = useSearchParams()
  const navigate = useNavigate()
  const roomId = params.get('roomId') ?? ''

  const [room, setRoom] = useState<Room | null>(null)
  const [notFound, setNotFound] = useState(!roomId)
  const [loadError, setLoadError] = useState('')

  const [v, setV] = useState<Record<Field, string>>({
    guestName: '',
    email: '',
    checkIn: params.get('checkIn') || todayIso(),
    checkOut: params.get('checkOut') || addDays(params.get('checkIn') || todayIso(), 1),
  })
  const [errors, setErrors] = useState<Errors>({})
  const [banner, setBanner] = useState<{ text: string; conflict?: boolean } | null>(null)
  const [submitting, setSubmitting] = useState(false)

  useEffect(() => {
    if (!roomId) return
    let ignore = false
    getRoom(roomId)
      .then((r) => !ignore && setRoom(r))
      .catch((e: ApiError) => {
        if (ignore) return
        if (e.status === 404) setNotFound(true)
        else setLoadError(e.message)
      })
    return () => {
      ignore = true
    }
  }, [roomId])

  if (notFound)
    return (
      <div className="mx-auto max-w-[72rem] px-4 py-10">
        <h1 className="text-3xl">Oda bulunamadı</h1>
        <Link to="/" className="mt-4 inline-block text-cini underline underline-offset-4">
          Aramaya dön
        </Link>
      </div>
    )
  if (loadError)
    return (
      <div className="mx-auto max-w-[72rem] px-4 py-10">
        <ErrorBanner>{loadError}</ErrorBanner>
      </div>
    )
  if (!room)
    return (
      <div className="mx-auto max-w-[72rem] px-4">
        <Spinner />
      </div>
    )

  const n = nights(v.checkIn, v.checkOut)
  const set = (f: Field) => (e: { target: { value: string } }) => {
    const value = e.target.value
    setV((p) => ({
      ...p,
      [f]: value,
      // giriş çıkışa yetişirse çıkışı bir gün ileri al
      ...(f === 'checkIn' && value && p.checkOut <= value ? { checkOut: addDays(value, 1) } : {}),
    }))
    setErrors((p) => ({ ...p, [f]: undefined }))
  }

  async function submit(e: FormEvent) {
    e.preventDefault()
    setBanner(null)
    const errs = validate(v)
    setErrors(errs)
    if (Object.keys(errs).length) return
    setSubmitting(true)
    try {
      const r = await createReservation({
        roomId: room!.id,
        guestName: v.guestName.trim(),
        email: v.email.trim(),
        checkIn: v.checkIn,
        checkOut: v.checkOut,
      })
      void navigate(`/rezervasyon/${r.id}`)
    } catch (err) {
      const e = err instanceof ApiError ? err : new ApiError(0, 'Beklenmeyen bir hata oluştu.')
      if (e.status === 400) {
        const f = fieldForDetail(e.message)
        if (f) setErrors({ [f]: e.message })
        else setBanner({ text: e.message })
      } else if (e.status === 409) {
        setBanner({
          text: 'Bu oda seçilen tarihlerde dolu. Farklı tarih seçin ya da başka bir oda deneyin.',
          conflict: true,
        })
      } else if (e.status === 404) {
        setBanner({ text: 'Oda bulunamadı.' })
      } else {
        setBanner({ text: e.message })
      }
      setSubmitting(false)
    }
  }

  const input = (f: Field, label: string, type: string, extra: object = {}) => (
    <div>
      <label htmlFor={f} className={labelCls}>
        {label}
      </label>
      <input
        id={f}
        type={type}
        value={v[f]}
        onChange={set(f)}
        aria-invalid={!!errors[f]}
        aria-describedby={errors[f] ? `${f}-err` : undefined}
        className={inputCls}
        {...extra}
      />
      {errors[f] && (
        <p id={`${f}-err`} className="mt-1 text-sm text-nar">
          {errors[f]}
        </p>
      )}
    </div>
  )

  return (
    <div className="mx-auto max-w-[72rem] px-4 py-10">
      <h1 className="text-3xl">Rezervasyon</h1>
      <div className="mt-6 grid gap-8 md:grid-cols-[1fr_20rem]">
        <form onSubmit={submit} noValidate className="grid gap-4 md:order-1">
          {banner && (
            <ErrorBanner>
              {banner.text}
              {banner.conflict && (
                <>
                  {' '}
                  <Link
                    to={`/oteller/${room.hotelId}?checkIn=${v.checkIn}&checkOut=${v.checkOut}`}
                    className="underline"
                  >
                    Otel sayfasına git
                  </Link>
                </>
              )}
            </ErrorBanner>
          )}
          {input('guestName', 'Ad soyad', 'text', { autoComplete: 'name' })}
          {input('email', 'E-posta', 'email', { autoComplete: 'email' })}
          <div className="grid gap-4 sm:grid-cols-2">
            {input('checkIn', 'Giriş tarihi', 'date', { min: todayIso() })}
            {input('checkOut', 'Çıkış tarihi', 'date', { min: v.checkIn ? addDays(v.checkIn, 1) : todayIso() })}
          </div>
          <button type="submit" disabled={submitting} className={`${btnCls} self-start`}>
            {submitting ? 'Gönderiliyor…' : 'Rezervasyonu tamamla'}
          </button>
        </form>

        <aside className="h-fit rounded-md border border-kum bg-white p-4 md:order-2" aria-label="Rezervasyon özeti">
          <h2 className="text-lg">Özet</h2>
          <dl className="mt-3 grid grid-cols-[auto_1fr] gap-x-4 gap-y-2 text-sm">
            <dt className="text-ink/70">Otel</dt>
            <dd>{room.hotelName}</dd>
            <dt className="text-ink/70">Oda</dt>
            <dd>{room.name}</dd>
            <dt className="text-ink/70">Gece</dt>
            <dd>{n}</dd>
            <dt className="text-ink/70">Toplam</dt>
            <dd className="font-medium">{n > 0 ? formatPrice(n * room.pricePerNight) : '-'}</dd>
          </dl>
        </aside>
      </div>
    </div>
  )
}
