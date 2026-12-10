# Aşama 2: Git düzeni

Videodaki karşılığı: "herkes kendi dalında çalışır, kod review'dan geçmeden master'a girmez".
Aşama 1'de bu kural sadece CLAUDE.md'de yazılıydı, yani söze dayanıyordu. Artık GitHub kendisi zorluyor.

## Ne yaptık
- `main` için **ruleset** (`main-koruma`) kuruldu, ayarları aşağıda.
- `.github/pull_request_template.md`: her PR açıklaması aynı başlıklarla gelir
  (Ne yapıldı / Neden / Nasıl test edildi / Bozma deneyi / Denetçi bulguları / Henüz yok) ve kontrol listesi
  (sır yok, docs güncel, ekran görüntüsünde gerçek kişi verisi yok, aşama notu yazıldı).
- `docs/git-akisi.md`: dal isimleri, commit mesajı biçimi, PR akışı, güncel main'i dala çekmek, SemVer etiketleri,
  geçmiş düzeltme kuralı.
- `CLAUDE.md` Git kuralları bu belgeye referans veriyor.

## Ruleset ayarları (`main-koruma`)
Değerler `gh api repos/TAHA6734/rezervops/rulesets/28956865` çıktısından alındı.

| Ayar | Değer | Neden |
|---|---|---|
| Enforcement | `active` | Kural gerçekten uygulanıyor (`evaluate` olsaydı sadece raporlardı). |
| Hedef | `~DEFAULT_BRANCH` (`main`) | Varsayılan dalın adı değişse de kural onu izler. |
| Bypass listesi | boş | Repo sahibi dahil kimse kuralı atlayamaz. Taha da PR açmak zorunda. |
| Restrict deletions | açık | `main` silinemez. |
| Block force pushes (`non_fast_forward`) | açık | Push edilmiş geçmiş yeniden yazılamaz. Başkalarının çektiği commit'ler kaybolmaz. |
| Restrict creations | açık | Bu kurala uyan dal (yani `main`) baştan oluşturulamaz. Silme yasağıyla birlikte `main`'i sil-yeniden yarat yolunu kapatır. |
| Require a pull request before merging | açık | Doğrudan push yok. Her değişiklik PR ile girer. Videodaki "review" adımının kapısı. |
| Required approvals | `0` | Aşağıda gerekçesi var. |
| Dismiss stale approvals on push | kapalı | Onay zorunlu olmadığı için anlamı yok. |
| Require review from Code Owners | kapalı | Tek kişilik projede `CODEOWNERS` yok. |
| Require approval of the most recent push | kapalı | Onay zorunlu olmadığı için anlamı yok. |
| Require conversation resolution | açık | Kod satırına yazılmış review yorumları "Resolve" edilmeden merge edilemez. PR'ın altındaki normal yorumları kilitlemez; tek kişilik projede yorumu Taha kendisi de çözebilir. |
| İzin verilen merge yöntemleri | merge, squash, rebase | Şimdilik hepsi açık. Bu projede merge commit kullanıyoruz (PR #1–#4 öyle). |
| Require status checks to pass | **yok** (Aşama 3b'de açıldı, bkz. [asama-3.md](asama-3.md)) | Henüz CI yok. Aşama 3'te açılacak (aşağıda). |

API çıktısında ayrıca `require_extra_approval_for_unattributed_changes: true` alanı var. Arayüzdeki karşılığı
(Aşama 3'te doğrulandı): **"Require an additional approval for unattributed Copilot pull requests"**. Copilot'un açtığı
ve bir kişiye atfedilmeyen PR'lar için ek bir onay ister. Zorunlu onay sayısı 0 olduğu için bu projede etkisiz.

## "Required approvals 0" kararı
- **Tek kişi:** repoda yazan tek kişi Taha. GitHub, PR açan kişinin **kendi PR'ını onaylamasına izin vermez**.
  Onay sayısı 1 olsaydı hiçbir PR merge edilemezdi (bypass listesi de boş).
- **Review yine var, sadece GitHub'ın dışında:** PR açılmadan önce `denetci` alt ajanı değişikliği taze bağlamda
  inceler ("şapka" etkisi: yazan ile kontrol eden farklı bağlamda). Bulgular PR açıklamasının
  "Denetçi bulguları" başlığına yazılır, yani review'un izi PR'da kalır.
- **Kapı yine kapalı:** onay 0 olsa da PR zorunlu, force push ve silme yasak. Gerçek bir ekipte bu değer en az 1 olur,
  Code Owners da açılır.

## Status checks: Aşama 3'te
"Require status checks to pass" şimdi açılmıyor, çünkü henüz hiç çalışan bir check yok: hiç çalışmamış bir check
zorunlu yapılırsa sonucu hiç gelmez ve **tüm PR'lar kilitlenir**. Aşama 3'te GitHub Actions (build + test + SonarCloud) bir kez çalışınca ruleset'e
eklenecek. O zaman bozuk test PR'ı kilitleyecek (videodaki "build kırmızıysa merge yok").

## Bilerek bozma deneyi: main'e doğrudan push
Beklenen: push reddedilir, hata mesajında ihlal edilen kural görünür.

Önce `git status` temiz olmalı: son satırdaki `reset --hard` commit edilmemiş değişiklikleri de siler.

```powershell
git status                                                   # "nothing to commit, working tree clean" olmalı
git switch main
git pull
git commit --allow-empty -m "deneme: main'e doğrudan push"   # boş commit, dosya değişmez
git push origin main                                         # REDDEDİLMELİ
git reset --hard origin/main                                 # yerel deneme commit'ini sil (push edilmediği için serbest)
```

**Gerçek sonuç (Taha çalıştırdı):**
```text
remote: error: GH013: Repository rule violations found for refs/heads/main.
remote: - Changes must be made through a pull request.
 ! [remote rejected] main -> main (push declined due to repository rule violations)
```
Ne gördük:
- Push **reddedildi**. Hata kodu `GH013`, ihlal edilen kural "Changes must be made through a pull request".
- Beklentinin bir kısmı tutmadı: mesajda ruleset'in adı (`main-koruma`) **görünmüyor**, sadece ihlal edilen kural yazıyor.
- Commit sunucuya gönderildi (`Writing objects`) ama GitHub kabul etmedi. Kural **sunucu tarafında** uygulanıyor:
  yerelde hiçbir ayar (hook, `--no-verify`) onu atlatamaz. Aşama 1'deki kural ("main'e commit yok") söze dayanıyordu,
  bu ise zorlanıyor.
- Sonra `git reset --hard origin/main` ile yerel deneme commit'i silindi. Push edilmediği için geçmiş düzeltmek serbestti.

## Denetçi düzeltmeleri
`denetci` kritik bulgu bulmadı; ruleset tablosunu API ile karşılaştırıp doğruladı. Düzeltilenler:
- "Conversation resolution" etkisi abartılmıştı: sadece kod satırı review yorumlarını kilitliyor.
- Force push ek deneyi kaldırıldı (beklentisi yanlıştı: her push zaten PR kuralına da takılır; kural kapanırsa riskli).
- Sır istisnası netleşti: push edilmiş sırda önce sır geçersiz kılınır, `main` temizliği ruleset'i geçici kapatmayı
  gerektirir. Aşama 1 örneği push öncesi olduğu için istisna değil.
- Küçükler: `reset --hard` öncesi `git status`, `--fixup=<hash>` + `rebase -i --autosquash`, etiketin hangi commit'e
  atılacağı ve etiketlerin korumasız olduğu, `claude` commit alanı, status checks gerekçesi.

## Komutlar
```powershell
gh api repos/TAHA6734/rezervops/rulesets          # ruleset listesi
gh api repos/TAHA6734/rezervops/rulesets/28956865 # main-koruma ayrıntıları
git switch -c features/<kisa-ad>                  # her iş yeni dalda
git fetch origin; git merge origin/main           # güncel main'i dala çek
```

## Henüz yok
- Status checks (Aşama 3, CI ile).
- `release/x.y` dalları ve `vX.Y.Z` etiketleri: kurallar [git-akisi.md](git-akisi.md)'de yazılı, kullanımı Aşama 4'te
  (etiket → Acceptance).
- `CODEOWNERS` ve zorunlu onay: tek kişilik projede anlamsız. Ekip olsaydı açılırdı.
- İzin verilen merge yöntemi tek yönteme indirilmedi (şimdilik üçü de açık).
