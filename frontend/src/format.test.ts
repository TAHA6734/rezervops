import { describe, expect, it } from 'vitest'
import { addDays, formatDate, formatPrice, nights } from './format'

// Intl çıktısı bazı yerlerde normal boşluk yerine NBSP ( ) kullanır; karşılaştırmada normalleştir.
const plain = (s: string) => s.replace(/\s/g, ' ')

describe('formatDate', () => {
  it('Türkçe ay ve gün adı', () => {
    expect(plain(formatDate('2027-01-05'))).toBe('5 Ocak 2027 Sal')
  })

  it('gün kaymaz (UTC okunur ve yazılır)', () => {
    expect(formatDate('2027-03-01')).toContain('1 Mart 2027')
    expect(formatDate('2026-12-31')).toContain('31 Aralık 2026')
  })
})

describe('formatPrice', () => {
  it('₺, binlik nokta, kuruş virgül', () => {
    expect(plain(formatPrice(7500))).toBe('₺7.500,00')
    expect(plain(formatPrice(1234.5))).toBe('₺1.234,50')
  })
})

describe('nights', () => {
  it('normal aralık', () => expect(nights('2027-01-05', '2027-01-08')).toBe(3))
  it('ay ve yıl sonu', () => expect(nights('2026-12-31', '2027-01-02')).toBe(2))
  it('aynı gün 0', () => expect(nights('2027-01-05', '2027-01-05')).toBe(0))
  it('ters aralık 0', () => expect(nights('2027-01-08', '2027-01-05')).toBe(0))
  it('boş tarih 0 (NaN değil)', () => expect(nights('', '2027-01-05')).toBe(0))
})

describe('addDays', () => {
  it('ay sonu', () => expect(addDays('2027-01-31', 1)).toBe('2027-02-01'))
  it('yıl sonu', () => expect(addDays('2026-12-31', 1)).toBe('2027-01-01'))
  it('artık yıl 29 Şubat', () => expect(addDays('2028-02-28', 1)).toBe('2028-02-29'))
  it('geri gitme', () => expect(addDays('2027-03-01', -1)).toBe('2027-02-28'))
})
