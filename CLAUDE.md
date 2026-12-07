# RezervOps: Claude Code kuralları

## Proje
Otel rezervasyon sitesi (React) + reservations-api + mail-service-api (.NET 10)
etrafında uçtan uca DevOps öğrenme projesi. Amaç: şirketlerde kodun nasıl
geliştirilip canlıya çıktığını adım adım görmek. Repo public; sadece ücretsiz araçlar.

## Yapı
```
frontend/                 React + Vite + Tailwind, arayüz metinleri Türkçe
services/reservations-api .NET 10 Web API, EF Core, PostgreSQL
services/mail-service-api .NET 10 Web API, SMTP
tests/                    unit, integration, e2e, k6
deploy/                   Helm chart'ları, ortam ayarları
infra/                    Terraform
.github/workflows/        CI/CD pipeline'ları
.claude/agents/           alt ajanlar
docs/                     asama-N.md notları + ekran görüntüleri
```

## Teknik kararlar
- Veritabanı PostgreSQL; dev ve test ortamında mail Mailpit'e gider.
- reservations-api, rezervasyon başarılı olunca mail-service-api'yi HTTP ile çağırır.
- Sırlar (şifre, token, connection string) ASLA repoya girmez:
  user-secrets, `.env` (gitignore'da), GitHub Secrets kullan. Commit öncesi kontrol et.
- Sadece ücretsiz araçlar. Videodaki bir aşamaya karşılık gelmeyen araç ekleme.

## Öğrenme modu (en önemli kural)
- Taha DevOps'u öğreniyor. DevOps dosyalarını (Dockerfile, compose, workflow YAML,
  Helm, Terraform) Türkçe ve blok blok açıkla: ne yapıyor, neden var, videodaki
  hangi aşamaya karşılık geliyor.
- Uygulama kodunu hızlı geçebilirsin; DevOps dosyalarını asla açıklamasız bırakma.
- Önemli komutları Taha kendisi çalıştırsın; komutu ver, ne yapacağını söyle.
- Her aşamanın sonunda bir "bilerek bozma" deneyi öner (ör. testi boz → CI kırmızı).
- Aşama bitince `docs/asama-N.md` yaz: ne yaptık, ne gördük, hangi komutlar.

## Çalışma şekli
- Önce plan, Taha onaylamadan kod yazma.
- Ortam Windows + PowerShell: komutları PowerShell sözdizimiyle ver.
- Hatada tahminle ilerleme: hata mesajını oku, kök nedeni bul, sonra düzelt.
- Sen ekip liderisin. Alt ajanları kullan:
  - `kesifci`: kod tabanında bilgi toplama (değişiklik yapmaz)
  - `gelistirici`: net tanımlı uygulama görevleri
  - `denetci`: PR açmadan önce değişiklikleri incele (Git akışındaki "review")

## Git kuralları
Ayrıntılar (dal isimleri, commit biçimi, PR akışı, main'i dala çekme, SemVer, geçmiş düzeltme):
`docs/git-akisi.md`. `main` ruleset ile korunuyor: `docs/asama-2.md`.
- `main`'e doğrudan commit yok. Her iş `features/<kisa-ad>` dalında.
- Commit mesajı `alan: ne yapıldı`, Türkçe, kısa; commit'ler küçük ve anlamlı.
- Push edilmiş geçmiş yeniden yazılmaz (force push yok); düzeltme yeni commit ile.
  Tek istisna push edilmiş sır/kişi verisi (önce sırrı geçersiz kıl; ayrıntı `docs/git-akisi.md`).
- Push ve PR, Taha onaylamadan yapılmaz.
- PR açmadan önce `denetci` çalıştırılır, bulguları Taha'ya gösterilir ve PR şablonundaki
  "Denetçi bulguları" başlığına yazılır.

## Aşama haritası
0 Hazırlık · 1 Uygulama v0.1 + docker compose (Dev) · 2 Git düzeni ·
3 CI (Actions, test, SonarCloud, GHCR) · 4 Ortamlar (kind, Helm, Argo CD) ·
5 Test/Acceptance testleri · 6 Production operasyonları (izleme, alarm, log, rollback) ·
7 Audit, feedback, A/B testi