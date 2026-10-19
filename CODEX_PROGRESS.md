# Codex çalışma kaydı

Son güncelleme: 19 Ekim 2026. Bu dosya mevcut kaynak ve güncel test kanıtlarını esas alır; eski README/test rozetleri doğrulama kanıtı değildir.

## Amaç ve bağlam

BIST resmî günlük bültenlerini işleyen .NET 10 API/worker, Next.js 16 arayüzü, EF Core SQLite/SQL Server, Redis ve Nginx tabanlı analiz ve sanal işlem platformunu denetlemek, düzeltmek, çalıştırmak ve sınırlarını belgelemek. Gerçek borsa emri veya gerçek para işlemi eklenmeyecek.

Başlangıç: `dcdc397f8ec3569ef564eff370a8075229fa0af1` (`main`). Çalışma branch'i: `fix/full-system-audit-production-readiness`. Mevcut checkout korunacak; reset/clean/worktree kullanılmayacak.

## Tamamlananlar

- `0f9a5d2`: portföy ve backtest sahiplik kontrolü, miktar/idempotency doğrulaması, nakit/emir optimistic concurrency, ADX hizalama ve düz seri RSI düzeltmesi, backtest açılış tahsisinde gelecek kapanış kullanımı düzeltmesi, warm-up ve son bar muhasebesi.
- T+1 emirleri açılıştan önce kaydedilir; resmî OPEN fiyatı ancak hedef gün bülteni yayımlandığında muhasebeleştirilir. `FilledAt` gerçek mutabakat zamanı, `ExecutedSessionDate` hedef seanstır. Stop/target kapanış koşulları sonraki açılışa satış kuyruğu oluşturur.
- Worker son yayımlanmış seansa yetişebilir; kesinti öncesinden kalan emirleri tarih sırasıyla uzlaştırır; geçmişe yeni emir yazmaz.
- İlk yönetici için açık `--bootstrap-admin` komutu; production JWT doğrulaması; NuGet Pkcs güncellemesi.
- Henüz commit edilmemiş ek düzeltmeler: boş production DB'de BIST market oluşturma; başarısız aynı SHA importunu yeniden deneme; rollback sonrası tracked değişiklik temizliği; kayıt/profil/auth DTO sözleşmeleri; bildirim okundu kaydı; development origin ve API proxy; strateji formuna gerçek giriş kuralı; üretimde demo/mock kapalı.
- Resmî 2026-10-16 ZIP indirildi: SHA256 `6b54bdfd7a60bac38e8151ca2ec4eb6e321de36809123a5cf0d719d310d39f24`. Boş production SQLite: 631 kabul edilen hisse, 628 bar; tekrar import aynı kayıt. 2026-09-07 resmî örnek testi ASELS/THYAO referans OHLCV değerlerini doğruladı.

## Devam eden iş / son kesinti

Kullanım limiti, `BacktestCausalityTests.cs` eklendikten sonra .NET test onay incelemesini durdurdu; bu test o noktada çalıştırılmamıştı. Yeniden başlatılan oturumda dosyalar ve önceki commit yerinde bulundu. Test yeniden başlatıldı. Backtest DTO artık zararlı işlem yoksa profit factor için null verir; veritabanındaki alan değişmedi.

## Son doğrulanmış sonuçlar

- Release build: 0 hata, 0 uyarı (son backtest ekinden önce).
- Domain: 3; Application: 99; Integration: 73 deterministik test geçti (ayrı son koşular). Yeni causality testi henüz bu sayılara dahil değil.
- Resmî fixture koşusu: 1 geçti. SQLite ve SQL Server `has-pending-model-changes`: fark yok.
- Frontend lint: 0 hata / 79 uyarı; tsc ve production build başarılı (son nullable backtest değişikliğinden önce).
- Playwright production: 2 geçti, 1 başarısız; sayfalar arası gezinmede locator zaman aşımı araştırılacak. Önceki koşuda kayıt DTO hatası ve 429 görüldü; kayıt düzeltildi, limiter authenticated kullanıcıya göre ayrıldı. Yanlış testi geçirerek sorun gizlenmeyecek.
- Gerçek worker: 2026-10-16 için başarılı heartbeat, 0 taranabilir hisse (tek günlük gerçek tarihçe, warm-up yetersiz). Redis konteyneri başladı.
- NuGet vulnerability taraması temiz; npm runtime taraması temiz. npm geliştirme zincirinde braces kaynaklı 5 high bulgu, önerilen güncelleme yok.
- SQL Server image ve .NET Docker build: Microsoft registry CDN `centralus.data.mcr.microsoft.com` erişimi Forbidden; tam Docker/SQL runtime henüz doğrulanmadı. GitHub API `gh api user`: Forbidden; push/PR henüz yapılmadı.

## Sıradaki işler

1. Son backtest regresyonunu ve E2E hatasını çöz; servislerin hâlâ çalıştığını varsayma.
2. Gerçek import DB sayıları, worker restart, Redis, backfill ve API yanıtlarını doğrula. SQL Server/Docker engelini net kaydet.
3. CI typecheck/E2E kontrolleri; README, architecture, DEPLOYMENT ve FORWARD_TEST_RUNBOOK düzeltmeleri; `docs/FINAL_SYSTEM_AUDIT.md` oluştur.
4. Mantıksal commit'ler; yetki varsa branch push ve PR. Yapılamayanları açıkça bildir.
5. Onboarding kurulum/start taslağındaki eski test sayıları ve artık geçersiz yönergeleri güncelle; taslağın publish edilmediğini belirt.

## Teknik kararlar / bilinen sınırlar

- EOD kaynağı intraday işlem kanıtı değildir. Paper forward modelinde önceden taahhüt + gecikmeli açılış mutabakatı kullanılır; gerçek zamanlı fill iddiası yoktur.
- Demo SQLite ve resmî veri SQLite ayrı tutulur. Production başlangıcında rastgele fiyat seed edilmez.
- Takvim 2026 için gömülüdür; sonraki yıllar yapılandırma gerektirir. Corporate action serileri otomatik düzeltilmez; continuity uyarıları forward girişlerini durdurur. Backtest survivor bias tamamen giderilmiş değildir.
- Arayüzün her form/filtre/hata dalı ve SQL Server kesinti senaryoları henüz bütünüyle sınanmadı. Eski belgelerde gerçek olmayan özellik ve production-verified iddiaları var; değiştirilecek.
- Kaynak mimarisi korunur; `frontend/AGENTS.md` gereği Next.js değişikliklerinde kurulu `node_modules/next/dist/docs` okunur.

## Devam komutları ve dosyalar

Cloud SDK: `source /workspace/.setup/activate.sh`. .NET işlemlerinde sandbox NuGet mutex kısıtı varsa desteklenen `require_escalated` kullanılır; onay hatası bypass edilmez. npm cache: `/workspace/.setup/npm`; Chromium: `/usr/bin/chromium`.

Kanıtlar ve yerel state: `/workspace/.audit` (loglar, TRX, ZIP, ayrı DB'ler). Bu klasör ortam değişince kaybolabilir. Secret içeren yerel dosyaları okuma çıktısına veya Git'e ekleme.

Son düzenlenen alanlar: `BacktestEngine.cs`, `BacktestDtos.cs`, `BacktestCausalityTests.cs`, bülten sağlayıcı ve integration testleri, `Program.cs`, `AdminBootstrap.cs`, frontend auth/strateji/metric sayfaları, `api.ts`, `types/index.ts`, Playwright test/config, Dockerfile/Compose/Nginx. Kesin liste için `git status --short` ve `git diff` kullan.
