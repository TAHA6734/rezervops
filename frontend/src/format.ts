const dateFmt = new Intl.DateTimeFormat('tr-TR', {
  day: 'numeric',
  month: 'long',
  year: 'numeric',
  weekday: 'short',
  timeZone: 'UTC',
})
const priceFmt = new Intl.NumberFormat('tr-TR', { style: 'currency', currency: 'TRY' })

const DAY = 86_400_000

// "YYYY-MM-DD" UTC gece yarısı olarak okunur ve UTC ile yazılır: yerel saat dilimi günü kaydırmaz.
const parse = (iso: string) => new Date(iso + 'T00:00:00Z')

export const formatDate = (iso: string) => dateFmt.format(parse(iso))

export const formatPrice = (n: number) => priceFmt.format(n)

export function nights(ci: string, co: string): number {
  const d = (parse(co).getTime() - parse(ci).getTime()) / DAY
  return Number.isFinite(d) && d > 0 ? Math.round(d) : 0
}

// Yerel tarih parçaları kullanılır; toISOString UTC'ye kayıp gece yarısı civarında yanlış gün verir.
const pad = (n: number) => String(n).padStart(2, '0')
const toIso = (d: Date) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`

export const todayIso = () => toIso(new Date())

export function addDays(iso: string, n: number): string {
  const [y, m, d] = iso.split('-').map(Number)
  return toIso(new Date(y, m - 1, d + n))
}
