# Codex çalışma kaydı

Son güncelleme: **20 Ekim 2026 UTC**. Genel durum **KISMEN ÇALIŞIR**: yerel geliştirme ve kontrollü simülasyon doğrulandı; gözetimsiz genel üretim onayı verilmedi. Ayrıntılar: [FINAL_SYSTEM_AUDIT](docs/FINAL_SYSTEM_AUDIT.md).

## Amaç ve bağlam

BIST resmî Daily bülteninden analiz, scanner, backtest ve sanal işlem üreten mevcut .NET 10 API/worker, Next.js 16, EF SQLite/SQL Server, Redis ve Nginx uygulamasını denetlemek, onarmak ve doğrulamak. Gerçek para/emir yok. Başlangıç main: `dcdc397f8ec3569ef564eff370a8075229fa0af1`. Branch: `fix/full-system-audit-production-readiness`.

Kullanım limiti kesintilerinden sonra mevcut checkout, commit ve değişiklikler korundu; reset/clean yapılmadı. Bağlam Git, kaynak, loglar ve yüklenen görevden geri kazanıldı. Erişilemeyen eski konuşmalar hakkında varsayım yapılmadı.

## Tamamlanan işler / commit'ler

- `0f9a5d2`: kullanıcı/portföy/backtest izolasyonu, emir doğrulama/idempotency/concurrency, nedensel EOD, muhasebe, backtest warm-up/açılış tahsisi, ADX/RSI, JWT/bootstrap ve worker catch-up.
- `0461469`: boş production DB ilk import, aynı SHA retry/rollback, gerçek chart indicator API.
- `0337f08`: frontend auth/chart/form/metric onarımları, Playwright akışları.
- `1fc26ec`: tarihçe revizyonu sonrası snapshot/sinyal/emir geçersizleştirme, güncel analiz ve backfill sayaç/checkpoint.
- `0767e6d`: container ownership/startup, Nginx health ve CI kontrolleri.
- `c3a7055`: ilk nihai denetim/kurulum belgeleri.
- `cd72dcd`: checksum doğrulamalı Gitleaks CLI; security taraması devre dışı bırakılmadı.
- `8cf460f`: gerçek SQL Server error 1785 cascade düzeltmesi, NO ACTION migration ve gerçek SQL CI smoke.
- `531dbdc`: VFS disk sınırı için restore/publish tek SDK katmanı.
- `2477224`: SQL CI migration öncesi restore.
- `73a2496`: worker'ın gerektirdiği Microsoft.AspNetCore.App için aspnet runtime tabanı.
- Son dokümantasyon commit'i bu dosya, README, DEPLOYMENT ve FINAL_SYSTEM_AUDIT'i son kanıtlarla günceller; kesin HEAD için `git log -1` kullanın.

## Son yarım kalan iş ve mevcut durum

**Tamamlandı:** API/worker/frontend Docker build, SQL Server tam Compose, yönetici bootstrap, resmî import/backfill, paper emir/idempotency/ownership ve restart/kalıcılık doğrulaması. Önceki GitHub ve Microsoft registry erişim engelleri sonraki oturumda tekrarlanmadı; artık BLOCKED olarak raporlanmıyor.

Gerçek SQL çalışması model kontrolünün yakalayamadığı multiple cascade paths hatasını buldu. SQL Server eşlemesi NO ACTION oldu; ilk kurulum için eski uygulanamayan migration adımı da düzeltildi. Yeni migration mevcut DB'leri normalize eder. SQLite SET NULL korundu. Worker'ın temel runtime imajı ASP.NET shared framework içermiyordu; düzeltildi ve gerçek heartbeat ile doğrulandı.

Kodlama/onarımlar tamamlandı; son dokümantasyon push'u ve PR kontrollerinin takibi teslim aşamasıdır. PR: https://github.com/recep-ui/Stockmarket/pull/1 . Merge veya dış üretim yayını yapılmadı.

## Son test ve runtime sonuçları

- 20 Ekim SQL düzeltmesi sonrası Release build: **0 hata, 0 uyarı**.
- .NET deterministik: **177 geçti (3 Domain + 100 Application + 74 Integration), 0 başarısız/atlandı**.
- Ayrı resmî 2026-09-07 fixture: **1 geçti**, 0 başarısız/atlandı (19 Ekim).
- SQLite ve SQL Server model check: fark yok; ayrıca gerçek SQL migration zinciri ve ikinci no-op uygulama geçti.
- npm ci, typecheck, production build başarılı; lint 0 hata / 79 uyarı.
- 20 Ekim production frontend konteyneri + ayrı demo API: **4 Playwright testi geçti**, 10.7 saniye. Eski karışmış E2E logu nihai kanıt sayılmadı.
- NuGet/npm runtime vulnerability audit: sıfır. npm dev zincirinde 5 high; Gitleaks tam Git geçmişinde sızıntı yok.
- `2477224` GitHub koşusu `39406725351`: **6/6 iş PASS** (backend, frontend, browser, EF, SQL migration, security). Güncel başlık kontrolleri PR Checks sekmesindedir.
- Her iki Compose config PASS; üç kaynak Dockerfile build PASS. Tam yerel production-config Compose: SQL Server, Redis, API, worker, frontend, Nginx.
- SQLite ve ayrı SQL Server DB'lerinde 631 symbol / 2511 bar / 4 import / duplicate bar anahtarı 0. Seanslar 14, 15, 16, 19 Ekim. Demo DB ayrı.
- SQL Server: aynı bülten SHA aynı ID; aynı ClientOrderId iki çağrı → tek paper trade; başka kullanıcı positions erişimi 403. Gerçek backfill 3 seans / 1883 bar / 0 hata.
- SQL Server, API ve worker restart sonrası 2511 bar, 1 paper trade, 4 import ve **1 başarılı heartbeat** korundu; scan tekrarlanmadı. API readiness Healthy/200 ve frontend 200.
- Worker 0 sembol değerlendirdi: 4 seans 220 bar warm-up için yetersizdir. Bu sonuç gerçek uzun dönem forward performansı değildir.

## Teknik kararlar / açık işler

Daily EOD: T+1 emir açılıştan önce kaydedilir; hedef bülten yayımlandığında OPEN fiyatıyla gecikmeli muhasebe yapılır. FilledAt gerçek zamandır. Forward kapanış stop/target → sonraki açılış modeli ile backtest OHLC modeli farklıdır. %3 kayıp sınırı günlük reset değil başlangıç bakiyesidir.

Üretim öncesi kalanlar: gerçek 220+ seans tarihçe, kurumsal işlem/takvim incelemesi, uzun dönem forward gözlemi, TLS/secret/backup/restore, yük/HA ve bağlantı kesintisi testleri. Çoklu worker lease yok; varsayılan portfolio ilk oluşturma yarışı için unique constraint yok. Backfill crash sonrası manuel pause/resume; forceRevisionCheck resume'a kalıcı taşınmıyor. Corporate action adjustment kapalı, survivor bias tamamen giderilmedi. JWT localStorage; disable mevcut token'ı anında revoke etmez. Tüm UI hata/filtre/admin dalları, Windows ve gerçek Telegram gönderimi NOT TESTED. Ayrıntılı sınırlar raporda.

## Dosyalar ve bir sonraki oturum

Son önemli dosyalar: `BistQuantDbContext.cs`, SQL Server FinalHardeningUpdates / RestrictPaperOrderTradeDeletion / snapshot, API ve Worker Dockerfile'ları, CI, README, architecture, DEPLOYMENT, FORWARD_TEST_RUNBOOK, FINAL_SYSTEM_AUDIT. Önceki servis/frontend/test değişiklikleri commit'lerde korunur. Tam liste: `git diff --stat dcdc397..HEAD`.

1. Git status, son commit'ler, bu kayıt ve denetim raporunu okuyun; tamamlanan işleri tekrarlamayın.
2. PR kontrollerini ve gerçek servis readiness'ini yeniden kontrol edin; süreçlerin snapshot sonrası sürdüğünü varsaymayın.
3. Sonraki geliştirme önceliği üretim kararına göre tarihçe/forward gözlemi ve HA/TLS/backup/auth açıklarıdır. SQL migration ve Docker başlangıç hataları artık çözüldü.
4. Onboarding install/start taslağı son kanıtlarla kaydedildi. Mevcut BIST erişimi korunup MCR CDN ve GitHub API domain'leri eklendi. **Taslak kaydı publish değildir**; ortam ayarlarında incele/kaydet ve publish gerekir.

SDK: `source /workspace/.setup/activate.sh`. .NET IPC mutex kısıtında desteklenen `require_escalated` kullanılır; review reddi bypass edilmez. npm cache `/workspace/.setup/npm`, Chromium `/usr/bin/chromium`. Next dev/build aynı `.next` üzerinde paralel çalıştırılmaz; frontend değişikliklerinde `frontend/AGENTS.md` okunur.

Kanıt/state `/workspace/.audit` içindedir; başka ortamda bulunmayabilir. `runtime-env.json` ve `compose.env` credential içerir: **çıktıya veya Git'e eklemeyin**. Aktif yerel test stack'i `docker-compose.prod.yml` + `/workspace/.audit/compose.override.json`, proje `bistquant-audit`, yalnızca loopback gateway8090. Eski standalone frontend/gateway smoke container'ları son testten sonra kaldırıldı; logları korundu. DB/bülten volume'leri silinmedi.

Docker çağrıları managed unix socket'e gider; inherited endpoint/context/TLS seçicileri temizlenir, proxy/credential config korunur. Build için `BUILDX_CONFIG=/workspace/.setup/buildx`, CA secret `proxy_ca`; runtime için read-only CA mount ve `SSL_CERT_FILE`. 32 GB VFS diskte build'leri sırala; kullanılmayan cache/eskimiş test imajlarını temizleyebilirsin, veritabanı volume'lerini koru.
