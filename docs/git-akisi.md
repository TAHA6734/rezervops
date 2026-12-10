# Git akışı

Bu repoda kodun `main`'e nasıl girdiğini anlatan kurallar. `main` bir ruleset ile korunuyor
(ayrıntılar: [asama-2.md](asama-2.md)). Videoda `master` geçiyor, bizde aynı dalın adı `main`.

## Dal isimleri
| Dal | Ne için | Videodaki karşılığı |
|---|---|---|
| `main` | Her zaman çalışan, birleşmiş kod. Doğrudan push yok. | `master` |
| `features/<kisa-ad>` | Her iş kendi dalında (ör. `features/frontend`, `features/git-duzeni`). Kısa, küçük harf, tire ile. | Feature branch |
| `deney/<kisa-ad>` | Bilerek bozma deneyi (ör. `deney/kirik-test`). Draft PR açılır, **merge edilmeden** kapatılır, dal silinir. | (yok, öğrenme için) |
| `release/x.y` | **İleride (Aşama 4):** bir sürümü dondurup Acceptance'a göndermek için (ör. `release/1.0`). | Release dalı |

Bir dal bir iş içindir. İş merge edilince dal silinir.

## Commit mesajları
Biçim: `alan: ne yapıldı`. Türkçe, kısa, tek satır; gerekirse altına boş satır + açıklama.

- **alan:** değişen yer. `reservations-api`, `mail-service-api`, `frontend`, `compose`, `docs`, `github`, `claude`...
- **ne yapıldı:** sonucu anlat, şimdiki zaman ya da sonuç cümlesi.

Repodan gerçek örnekler:
```text
frontend: nginx proxy_connect_timeout 3s
frontend: tekrar aramada eski hata uyarısı temizlenir
compose: frontend servisi (API'ye bağımlılık yok)
docs: aşama 1c ekran görüntüleri
```
Küçük ve anlamlı commit: bir commit tek bir şeyi değiştirir. Böylece review kolaylaşır,
gerekirse tek commit geri alınabilir (`git revert`).

## PR akışı
Videodaki "feature → review → merge" döngüsü:

1. `main`'den dal aç: `git switch main; if ($?) { git pull }; if ($?) { git switch -c features/<kisa-ad> }`
   (PowerShell 5.1'de `;` önceki komutun sonucuna bakmaz; `if ($?)` önceki adım başarılıysa devam eder.
   Yoksa `pull` başarısız olsa da dal eski `main`'den açılır.)
2. Küçük commit'lerle çalış.
3. **Review:** PR açmadan önce `denetci` alt ajanı değişiklikleri inceler. Bulgular Taha'ya gösterilir,
   düzeltmeler ayrı commit olarak eklenir.
4. Taha onaylayınca push: `git push -u origin features/<kisa-ad>`
5. GitHub'da PR aç. Açıklama [PR şablonundan](../.github/pull_request_template.md) gelir; doldur.
6. PR'daki konuşmalar çözülünce merge et, dalı sil.
   CI (`backend`, `frontend`, `docker`) ruleset'te zorunlu check (ilk yeşil çalışmadan sonra eklenir): kırmızıyken merge düğmesi kilitli
   ([asama-3.md](asama-3.md), "3b").

## Güncel main'i dala çekmek
Videodaki "kesikli ok": sen dalda çalışırken başkasının işi `main`'e merge edildi. Kendi dalını
güncellemezsen PR'da çakışma çıkar ya da senin kodun eski `main` üzerinde test edilmiş olur.

```powershell
git fetch origin              # uzak depodaki yenilikleri indir (dosyalarına dokunmaz)
git merge origin/main         # güncel main'i kendi dalına birleştir
# çakışma çıkarsa: dosyaları düzelt, git add <dosya>, git commit
```
`fetch` sadece indirir; `merge` birleştirir. Rebase de olur ama push edilmiş dalda geçmişi
değiştirir (aşağıdaki kurala bak); bu projede `merge` kullanıyoruz.

## Sürüm etiketleri (SemVer)
Sürümler `vX.Y.Z` etiketiyle işaretlenir (ör. `v1.4.2`). Videodaki "release" karşılığı; Aşama 4'te
etiket Acceptance'a kurulumu tetikleyecek, GitHub Releases'ta görünecek.

**SemVer** (Semantic Versioning), her sayının bir anlamı var:
| Parça | Ne zaman artar | Örnek |
|---|---|---|
| `X` MAJOR | Geriye uyumsuz değişiklik (eski istemci bozulur, ör. API alanı silindi) | `1.4.2 → 2.0.0` |
| `Y` MINOR | Geriye uyumlu yeni özellik (ör. iptal endpoint'i eklendi) | `1.4.2 → 1.5.0` |
| `Z` PATCH | Geriye uyumlu hata düzeltmesi | `1.4.2 → 1.4.3` |

Büyük sayı artınca küçükler sıfırlanır. `0.x` sürümleri "henüz kararlı değil" demektir (Aşama 1 = v0.1).

Etiket, PR merge edildikten sonra güncel `main`'e atılır:
```powershell
git switch main; if ($?) { git pull }                            # etiket bu commit'e atılacak
if ($?) { git tag -a v0.1.0 -m "Aşama 1: uygulama v0.1" }        # açıklamalı etiket; pull başarısızsa atılmaz
if ($?) { git push origin v0.1.0 }                               # etiketler ayrıca push edilir
```
Not: ruleset sadece dalları koruyor; etiketler şimdilik korumasız (silinebilir, taşınabilir).
İleride ayrı bir tag ruleset'i eklenebilir.

## Geçmişi düzeltmek: push'tan önce serbest, sonra yasak
- **Push'tan önce** geçmiş sadece senin bilgisayarında. Düzeltmek serbest:
  `git commit --amend` (son commit'i düzelt), `git rebase -i` (commit'leri birleştir/sırala),
  `git commit --fixup=<hash>` + `git rebase -i --autosquash main` (düzeltmeyi hedef commit'e katar).
- **Push'tan sonra** başkası o commit'leri çekmiş olabilir. Geçmişi değiştirip `push --force` yaparsan
  onların geçmişi seninkinden ayrılır, iş kaybolabilir. Hata varsa **yeni commit** ile düzelt
  (gerekirse `git revert`).
- `main`'de bu kural zorunlu: ruleset force push'u ve dal silmeyi engelliyor.

**Sır istisnası:** push edilmiş bir sır ya da gerçek kişi verisi, kuralın tek istisnasıdır.
1. **Önce sır hemen geçersiz kılınır** (şifre/token değiştirilir). Public repoda push edilen sır
   saniyeler içinde kopyalanmış sayılır; geçmişi temizlemek tek başına yetmez.
2. Sonra geçmiş temizlenebilir. Sır `main`'e girdiyse ruleset force push'u engeller (bypass listesi boş);
   temizlik ruleset'in **geçici olarak kapatılmasını** gerektirir. Bu kararı Taha verir.

Karşılaştırma: Aşama 1'de ekran görüntülerindeki gerçek isim **push'tan önce** fark edildi. Bu yüzden
istisnaya gerek kalmadı, normal kuralla (rebase) temizlendi.
