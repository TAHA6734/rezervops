import { describe, expect, it } from 'vitest'
import { fieldForDetail } from './ReservationForm'

// Girdiler reservations-api'nin gerçek 400 detail metinleri (ReservationRules.Validate).
describe('fieldForDetail', () => {
  it.each([
    ['Misafir adı boş olamaz.', 'guestName'],
    ['Geçerli bir e-posta adresi girin.', 'email'],
    ['Giriş tarihi bugünden önce olamaz.', 'checkIn'],
    // Metinde hem "çıkış" hem "giriş" geçiyor: çıkış önce kontrol edildiği için checkOut
    ['Çıkış tarihi giriş tarihinden sonra olmalıdır.', 'checkOut'],
    ['checkIn ve checkOut birlikte verilmelidir.', null],
  ])('%s → %s', (detail, field) => {
    expect(fieldForDetail(detail)).toBe(field)
  })

  it('Türkçe büyük harf (İ/I) doğru küçülür', () => {
    expect(fieldForDetail('ÇIKIŞ TARİHİ HATALI')).toBe('checkOut')
  })

  // Sadece 400'lerde çağrılır (409'un kendi dalı var); eşleşmeyen 400 metni banner'a gider.
  it('tanınmayan metin → null (form üstü banner)', () => {
    expect(fieldForDetail('email parametresi zorunludur.')).toBe(null)
  })
})
