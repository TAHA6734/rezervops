// Tek API modülü: tüm fetch çağrıları ve tipler burada. Yollar göreli (/api/...), aynı origin.

export const UNREACHABLE = 'Sunucuya şu an ulaşılamıyor. Lütfen biraz sonra tekrar deneyin.'

export type Hotel = { id: number; name: string; city: string; description: string }
export type Room = {
  id: number
  hotelId: number
  hotelName: string
  name: string
  capacity: number
  pricePerNight: number
}
export type Reservation = {
  id: number
  roomId: number
  guestName: string
  email: string
  checkIn: string
  checkOut: string
  status: 'Active' | 'Cancelled'
  createdAt: string
}
export type NewReservation = {
  roomId: number
  guestName: string
  email: string
  checkIn: string
  checkOut: string
}
export type Dates = { checkIn: string; checkOut: string }

export class ApiError extends Error {
  status: number
  constructor(status: number, message: string) {
    super(message)
    this.name = 'ApiError'
    this.status = status
  }
}

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  let res: Response
  try {
    res = await fetch(path, init)
  } catch {
    throw new ApiError(0, UNREACHABLE) // ağ hatası (TypeError)
  }
  if (!res.ok) {
    // Sadece ağ geçidi hataları "ulaşılamıyor": API kapalıyken nginx 502 döner.
    if ([502, 503, 504].includes(res.status)) throw new ApiError(0, UNREACHABLE)
    // Diğerlerinde gerçek status korunur. Route eşleşmezse API gövdesiz 404, bağlama hatasında düz metin 400 döner.
    const type = res.headers.get('content-type') ?? ''
    const detail = type.includes('json') ? ((await res.json().catch(() => null))?.detail ?? '') : ''
    throw new ApiError(res.status, detail || (res.status === 404 ? 'Bulunamadı.' : 'İşlem tamamlanamadı.'))
  }
  return res.json() as Promise<T>
}

const qs = (params: Record<string, string | undefined>) => {
  const p = new URLSearchParams()
  for (const [k, v] of Object.entries(params)) if (v) p.set(k, v)
  const s = p.toString()
  return s ? `?${s}` : ''
}

const json = (method: string, body?: unknown): RequestInit => ({
  method,
  headers: body ? { 'Content-Type': 'application/json' } : undefined,
  body: body ? JSON.stringify(body) : undefined,
})

export const getCities = () => request<string[]>('/api/cities')

export const getHotels = (q: { city?: string; checkIn?: string; checkOut?: string } = {}) =>
  request<Hotel[]>(`/api/hotels${qs(q)}`)

export const getRooms = (hotelId: number | string, dates?: Dates) =>
  request<Room[]>(`/api/hotels/${hotelId}/rooms${qs({ ...dates })}`)

export const getRoom = (id: number | string) => request<Room>(`/api/rooms/${id}`)

export const createReservation = (r: NewReservation) =>
  request<Reservation>('/api/reservations', json('POST', r))

export const getReservation = (id: number | string) =>
  request<Reservation>(`/api/reservations/${id}`)

export const listReservations = (email: string) =>
  request<Reservation[]>(`/api/reservations${qs({ email })}`)

export const cancelReservation = (id: number) =>
  request<Reservation>(`/api/reservations/${id}/cancel`, json('POST'))
