# Aşama 1: Uygulama v0.1 + docker compose (Dev)

Kapsam: **1a (reservations-api + Postgres + compose)** bitti. 1b (mail-service-api) ve
1c (frontend) henüz yapılmadı.

## Ne yaptık
- `services/reservations-api`: .NET 10 Web API, EF Core 10.0.15 + Npgsql 10.0.4, Swagger.
  Otel/oda listeleme, rezervasyon oluşturma/iptal/listeleme. Cevaplar record DTO'larla
  döner (`HotelDto`, `RoomDto`, `ReservationDto`); EF entity'leri dışarı sızmaz.
- Çakışan rezervasyon **uygulama kodunda değil, Postgres'te** engellenir: `btree_gist`
  exclusion constraint (`no_overlapping_reservations`). İhlal `23P01` hatası verir, API
  bunu HTTP 409'a çevirir. Böylece iki istek aynı anda gelse de çift rezervasyon olmaz.
- `Dockerfile` (multi-stage) ve kökte `docker-compose.yml` (postgres + api).
- Repo hazırlığı: `.gitignore`, `.env.example`, `.gitattributes`, repo-yerel `dotnet-ef` (10.0.15).

## DevOps dosyaları: ne yapıyor, neden var

### Dockerfile (videoda: Aşama 1, "uygulamayı konteynere koy")
- **Build aşaması** (SDK imajı): `csproj` ayrı kopyalanıp `dotnet restore` yapılır, sonra kaynak
  kopyalanır. Amaç katman cache'i: kod her değişir, paketler nadiren; restore katmanı cache'ten gelir.
- **Final aşaması** (`aspnet:10.0-alpine`): sadece yayınlanmış çıktı alınır. SDK ve kaynak kod
  imaja girmez, imaj küçük ve saldırı yüzeyi dar kalır.
- `USER app`: root olmayan kullanıcı; bu yüzden 1024 altı port yerine **8080** dinlenir.
- `.dockerignore`: `bin/obj/.git/.env` build bağlamına girmez, sırlar imaja sızmaz.

### docker-compose.yml (videoda: Dev ortamı, "tek komutla her şey")
- `postgres:17-alpine`: şifre/kullanıcı `.env`'den gelir (repoda yok, `.env.example` şablon).
  `pgdata` named volume: konteyner silinse de veri kalır.
- **Healthcheck + `condition: service_healthy`**: `depends_on` tek başına sadece "başladı"
  bekler, "hazır" beklemez. API, Postgres `pg_isready` verene kadar başlamaz.
- API için bağlantı dizesi ortam değişkeniyle verilir (`ConnectionStrings__Default`); host adı
  `postgres` = servis adı, compose ağında DNS ile çözülür.
- `ASPNETCORE_ENVIRONMENT: Development`: bu compose DTAP'in **D**'si. Belirtilmezse varsayılan
  Production olur (Swagger kapanır: kodda sadece Development'ta açılır).
- Portlar `127.0.0.1`'e bağlı: Postgres ve API sadece bu makineden erişilir. Compose'ta `POSTGRES_*` değişkenleri `:?` ile
  zorunlu: `.env` yoksa net bir hata verir, boş değerle sessizce ilerlemez.
- API healthcheck'i alpine'da `curl` olmadığı için busybox `wget` ile `/health`'e bakar.

## Ne gördük (çalışan stack'e karşı gerçek sonuçlar)
`docker compose ps`: `postgres` ve `reservations-api` ikisi de **healthy**.
API logunda `Hosting environment: Development`.

`GET /` **404** döner: kökte endpoint tanımlı değil, beklenen davranış (Swagger `/swagger`'da).

### Yakalanan hata: `IsFree` (tarihli arama 500 veriyordu)
Build temiz geçti, ama tarihli arama (`?checkIn=...&checkOut=...`) çalışırken **500** verdi. Sebep:
boşluk kontrolü bir C# metoduydu (`IsFree`) ve EF Core bunu SQL'e çeviremedi; çeviri hatası
derleme zamanında değil, sorgu çalışırken ortaya çıkar. Çözüm: koşulu `Where` içine satır içi yazmak
(bkz. `ApiEndpoints.cs`). Ders: "derleniyor" ≠ "çalışıyor". **Aşama 3'te CI'daki integration test
(gerçek Postgres'e karşı) bu sınıf hatayı otomatik yakalayacak.**

### Duman testi sonuçları
Not: Bu aşamada **otomatik test yoktur** (`tests/` Aşama 3/5'te gelecek). Aşağıdakiler
canlı API'ye `curl` ile atılan elle duman testidir. Test rezervasyonları sonda iptal edildi.

| # | İstek | Beklenen | Sonuç |
|---|-------|----------|-------|
| 1 | `GET /health` | 200 | 200 ✅ |
| 2 | `GET /` | 404 | 404 ✅ |
| 3 | `GET /swagger/v1/swagger.json` | 200 | 200 ✅ |
| 4 | `GET /api/cities` | 200 | 200 ✅ (Antalya, İstanbul, İzmir) |
| 5 | `GET /api/hotels` | 200 | 200 ✅ |
| 6 | `POST /api/reservations` 10–13 Mart 2027 | 201 | 201 ✅ |
| 7 | Aynı oda 12–15 Mart (çakışma) | 409 | 409 ✅ |
| 8 | Aynı oda 13–15 Mart (bitişik, çıkış=giriş günü) | 201 | 201 ✅ |
| 9 | Geçersiz e-posta | 400 | 400 ✅ |
| 10 | Çıkış ≤ giriş | 400 | 400 ✅ |
| 11 | Geçmiş tarih | 400 | 400 ✅ |
| 12 | Olmayan oda (99999) | 404 | 404 ✅ |
| 13 | `GET /api/reservations?email=...` | 200 | 200 ✅ |
| 14 | `POST /api/reservations/{id}/cancel` | 200 | 200 ✅ |
| 15 | İptalden sonra aynı tarihe yeniden rezervasyon | 201 | 201 ✅ |
| 16 | `GET /api/hotels?checkIn=2027-03-10&checkOut=2027-03-13` (oda 1 dolu) | 200, otel 1 listede | 200 ✅ (Akdeniz, Boğaz Palas, Ege Körfez) |
| 17 | `GET /api/hotels/1/rooms?checkIn=2027-03-10&checkOut=2027-03-13` | 200, oda 1 yok | 200 ✅ (oda 2, 3, 4) |
| 18 | `GET /api/hotels/1/rooms` (tarihsiz) | 200, oda 1 var | 200 ✅ (oda 1–4) |
| 19 | `GET /api/rooms/1` | 200 | 200 ✅ |
| 20 | `GET /api/rooms/999` | 404 | 404 ✅ |
| 21 | `docker compose logs reservations-api` → "Hosting environment" | Development | Development ✅ |

21/21 geçti. #16: Oda 1 dolu ama Boğaz Palas'ın 2, 3, 4 numaralı odaları boş; otel "en az bir boş odası var" koşuluyla
listede kalır. Otel ancak **tüm** odaları doluysa listeden düşer. #8 ve #15 önemli: kısıt `[giriş, çıkış)` aralığı kullanıyor, bitişik tarihler
çakışma sayılmıyor ve iptal edilen rezervasyon odayı serbest bırakıyor.

## Komutlar
```powershell
Copy-Item .env.example .env          # sonra .env içindeki şifreyi değiştir
docker compose up --build            # postgres + api'yi derleyip başlatır
docker compose ps                    # healthy mi?
docker compose logs reservations-api # "Hosting environment: Development"
docker compose down                  # durdur (veri volume'da kalır); -v ile volume da silinir
```
Swagger: http://localhost:5001/swagger

## Bilerek bozma deneyi
**Ana deney: healthcheck bağımlılığını kaldır.**
1. `docker-compose.yml`'de `reservations-api > depends_on > postgres` altındaki
   `condition: service_healthy` satırını sil (geriye `postgres:` kalır, yani sadece "başlasın").
2. `docker compose down -v` (volume da gider, Postgres sıfırdan kurulur, yavaş açılır)
3. `docker compose up --build`
4. Beklenen: API, Postgres hazır olmadan başlar, migration'da bağlantı hatasıyla düşer,
   `restart: unless-stopped` yüzünden **restart döngüsüne** girer.
   `docker compose logs reservations-api` ile bağlantı reddedildi hatalarını gör.
5. Satırı geri koy, tekrar `down -v` + `up --build` → temiz açılış.
Öğrendiğin: `depends_on` tek başına "hazır" demek değildir; healthcheck şart.

**Gerçek sonuç (Taha çalıştırdı):**
- `condition: service_started` ile ilk denemede API **çökmedi**: Postgres ~2 sn'de hazır oldu, API
  yarışı şansla kazandı. Bu bir **race condition**; yavaş bir CI makinesinde çökerdi. "Bende çalışıyor"
  güvence değildir.
- **Garantili deney:** `docker compose stop postgres` + `docker compose up --no-deps reservations-api`
  → DNS hatası (`Resource temporarily unavailable`, `Program.cs:20` `Migrate`) → `exited with code 139`
  (restarting) döngüsü → Postgres başlatılınca API **kendini toparladı**.
- **Ders:** `restart` belirtiyi örter (sonunda ayağa kalkar, sorun gizli kalır); **healthcheck sorunu
  çözer** (API, bağımlılık hazır olmadan hiç başlamaz).

**Yedek deney:** API bağlantı dizesindeki şifreyi yanlış yap → Postgres healthy, API kimlik doğrulama
hatasıyla düşer. Ya da `psql` ile exclusion constraint'i düşür, çakışan iki rezervasyon at → 409 yerine
201 gelir; kısıtın neden DB'de durması gerektiğini görürsün.

## Henüz yok / sonraki adım
- Otomatik test yok (CI aşamasında eklenecek).
- **Kimlik doğrulama yok (bilinçli kısayol, `shortcut:` yorumu `ApiEndpoints.cs`'te):** e-postayı bilen herkes o kişinin
  rezervasyonlarını listeler; ID'ler ardışık olduğundan herkes herkesin rezervasyonunu iptal edebilir.
  Kalıcı çözüm: rezervasyonda tahmin edilemeyen Guid iptal token'ı + kimlik doğrulama.
- **Imaj sürümleri yama düzeyinde sabit değil** (`sdk:10.0`, `aspnet:10.0-alpine`, `postgres:17-alpine`):
  Aşama 3'te tekrarlanabilir build için yama sürümü veya `@sha256` özetine sabitlenecek.
- **`/health` sadece liveness:** veritabanına bakmıyor. Aşama 4'te (Kubernetes) DB'ye bakan ayrı bir readiness
  kontrolü eklenecek.
- Sonraya bırakılanlar (denetçi önerileri): `"Active"/"Cancelled"` sabitleri, `GuestName`/`Email` uzunluk ve tarih
  aralığı sınırları, `dotnet ef` için ortam değişkeni notu, `Down` migration'ında `btree_gist`.
- 1b: mail-service-api + Mailpit, rezervasyon sonrası HTTP çağrısı. 1c: React frontend.
- Commit'ler `features/uygulama-v01` dalında; push/PR Taha onayı bekliyor.
