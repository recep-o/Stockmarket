# Mimari ve veri akışı

Bu belge 20 Ekim 2026 kaynak koduna göre hazırlanmıştır. Sistem bir EOD analiz ve simülasyon uygulamasıdır; canlı işlem terminali değildir.

## Katmanlar

| Proje | Sorumluluk / bağımlılıklar |
|---|---|
| Domain | Entity, enum ve ortak türler |
| Application | Domain üzerinde gösterge, scoring, strateji, backtest, paper, seans takvimi, DTO ve servis arayüzleri; EF sorgu arayüzlerine de bağımlıdır |
| Infrastructure | EF DbContext ve iki migration seti, BIST HTTP/ZIP/CSV import, Redis, JWT ve bildirim sağlayıcıları |
| API | Controller, auth, CORS, limiter, sağlık kontrolleri, startup migration ve açık admin bootstrap |
| Worker | BackgroundService; seans sonrası import, uzlaştırma, tarama, auto-trade ve raporlama |
| frontend | Next.js App Router, React client ekranları, typed API istemcisi ve lightweight-charts |

Uygulama servis tabanlıdır; Hangfire, CQRS message bus, refresh-token servisi, websocket bildirimleri veya çalışan AI servisi bulunduğu varsayılmaz. Redis bir emir kuyruğu değildir. Bildirimler API üzerinden sorgulanır; Telegram isteğe bağlıdır.

```mermaid
flowchart LR
  BIST[Resmî günlük ZIP] --> Import[İndir / doğrula / import]
  Import --> DB[(SQLite veya SQL Server)]
  Worker[Worker + seans takvimi] --> Import
  Worker --> Scan[Gösterge / strateji / sinyal]
  Scan --> DB
  Worker --> Paper[Önceden kayıtlı paper emirlerini uzlaştır]
  Paper --> DB
  UI[Next.js] --> Proxy[Nginx]
  Proxy --> API[ASP.NET API]
  API --> DB
  API --> Cache[Redis / memory cache]
```

## Zamansal doğruluk

Seans kimliği `DateOnly`, günlük fiyat barı seans tarihinin UTC gece yarısıdır. Seans açılış/yayım saatleri Europe/Istanbul takviminden UTC'ye çevrilir. 2026 tatil/yarım günler gömülüdür; yeni yıllar yapılandırılmalıdır.

Worker son yayımlanmış seansı bulur; restart sırasında başarılı heartbeat'i yükler. Güncel import yoksa tarama/ileri emir hattını durdurur. Kesintiden kalan önceden taahhütlü emirleri hedef seansları için tarih sırasıyla uzlaştırır. Geçmişe yeni emir üretmez. Genel tarihçe boşlukları admin backfill ile kapatılır; worker tüm eksik yılları kendiliğinden doldurmaz.

Forward OPEN, önceden sabitlenmiş miktar ve hedef günle EOD'de muhasebeleştirilir. `CreatedAt < targetOpen`, `FilledAt >= publication`; `FilledAt` gerçek çalışma anı, `ExecutedSessionDate` hedef seans. Bu bir gecikmeli kâğıt simülasyonudur. Manuel paper emirleri en son bilinen günlük kapanış fiyatını kullanır.

Backtest yalnızca önceki barın sinyaliyle sonraki mevcut bar açılışında giriş yapar. Tahsis hesabı açılış fiyatlarını kullanır; günün kapanışını giriş büyüklüğüne sızdırmaz. 220 önceki bar warm-up için yüklenir. Her sembol kendi son barında kapatılır. Günlük OHLC içinde iki eşik birden görülürse stop önceliklidir. Güncel aktif evren ve otomatik düzeltilmeyen seriler nedeniyle survivorship/corporate-action riskleri devam eder.

## Kalıcılık ve izolasyon

`ProviderSpecificMigrationsAssembly`, aynı DbContext'in SQLite ve SQL Server namespace'lerini ayırır. Her sağlayıcının snapshot ve migration'ları korunur. Yeni nullable `BacktestRun.UserId`, eski sahipliği bilinmeyen sonuçları kullanıcılara açmadan izolasyon sağlar.

Paper hesaplarında nakit ve emir durumu concurrency token'dır. Tek SaveChanges transaction'ı stale yazmayı reddeder; API 409 döner. ClientOrderId aynı portföyde aynı payload için tekrar kullanılabilir; farklı miktar/sembol/yön reddedilir. Otomatik emir ID'si deterministiktir. Birden çok worker için dağıtık lider seçimi yoktur; operasyonel öneri tek worker'dır.

Import kimliği `(Provider, SessionDate, Sha256)` unique'dir; bar anahtarı sembol/timeframe/timestamp'tir. Revision transaction'ı fiyatları, önceki current durumunu, snapshot geçersizliğini ve etkilenen pending emir iptalini birlikte işler. Sonradan gelen geçmiş veriler sonraki gösterge seed'lerini geçersiz kılar. Tamamlanmış paper işlemleri geçmişe dönük sessizce yeniden yazılmaz.

Backfill job DB'de ilerleme saklar; yürütücü API sürecindedir. Pause/resume/cancel desteklenir. API ölünce iş otomatik yeniden başlamaz: operatör pause ardından resume uygular. Checkpoint sonraki tarihi gösterir; cached import yeni eklenen bar sayısına eklenmez.

## Güvenlik ve operasyon sınırları

JWT doğrulama issuer/audience/signature/lifetime kontrolleri yapar. Üretimde en az 32 byte benzersiz key gerekir. Yönetici bootstrap açık CLI komutudur; var olan admin varsa reddedilir. API rol/sahiplik kontrolleri asıl güvenlik sınırıdır; istemci görünürlüğü tek başına yetkilendirme değildir.

JWT tarayıcı localStorage'ındadır; XSS sonrası token çalınması ve token süresi dolana kadar hesap devre dışı bırakma gecikmesi kalan risklerdir. Anonim limiter IP'ye, kimliği doğrulanmış limiter kullanıcıya göre 120/dakika çalışır. Nginx arkasında anonim istemciler proxy IP bütçesini paylaşır; trusted-proxy ayarı deploy ortamına göre ayrıca tasarlanmalıdır.

Readiness, DB/cache/veri/worker kontrollerini içerir; liveness yalnızca host yaşamını belirtir. `200 /health/live` yeterli tarihçe veya doğru sinyal üretilmesini kanıtlamaz. Büyük evrenin yük/performance ve çoklu instance kesinti testleri tamamlanmış değildir.
