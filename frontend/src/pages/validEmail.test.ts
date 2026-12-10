import { describe, expect, it } from 'vitest'
import { EMAIL_RE, validEmail } from './ReservationForm'

const email = (domainLen: number) => 'a'.repeat(64) + '@' + 'b'.repeat(domainLen) + '.com'

describe('validEmail', () => {
  it.each([
    ['ayse@example.com', true],
    ['ali@mail.co.uk', true],
    ['a@b', false],
    ['a@b..c', false],
    ['ay se@example.com', false],
  ])('%s → %s', (input, ok) => {
    expect(validEmail(input)).toBe(ok)
  })

  it('254 karakter geçerli, 255 reddedilir (RFC 5321)', () => {
    expect(validEmail(email(185))).toBe(true)
    expect(validEmail(email(186))).toBe(false)
  })

  // Eski kalıpta bu girdi ~2 sn sürüyordu (nokta iki gruba da girebildiği için karesel geri izleme).
  it('uzun kötü girdi hızlı reddedilir', () => {
    const t = performance.now()
    expect(validEmail('a@' + '.'.repeat(50_000) + '@')).toBe(false)
    expect(performance.now() - t).toBeLessThan(1000)
  })

  // Yukarıdaki test 254 sınırında durur; bu, kalıbın kendisinin doğrusal olduğunu ölçer.
  it('kalıp uzun kötü girdide doğrusal (sınır atlanarak)', () => {
    const t = performance.now()
    expect(EMAIL_RE.test('a@' + '.'.repeat(50_000) + '@')).toBe(false)
    expect(performance.now() - t).toBeLessThan(1000)
  })
})
