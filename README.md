# BIST Quant Scanner

Borsa İstanbul resmî günlük bültenlerinden teknik analiz, tarama, backtest ve sanal işlem üreten .NET 10 / Next.js uygulaması. Gerçek borsa emri göndermez.

**21 Ekim 2026 durumu: yerel araştırma/staging doğrulandı.** 243 resmî seans/147642 bar, kalıcı backfill, cookie oturumları, çoklu worker kilidi, sınırlı SQL hesabı, yerel TLS ve yedekten dönüş kontrolü tamamlandı.193 .NET testi+1 resmî fixture ve4 tarayıcı testi geçti. Kurumsal işlem incelemesi ve uzun dönem forward gözlemi sürer; canlı hedef henüz yok. Kanıtlar: [denetim](docs/FINAL_SYSTEM_AUDIT.md), [ilerleme](CODEX_PROGRESS.md), [yerel TLS/dağıtım](docs/DEPLOYMENT.md).

## Teknolojiler

- .NET SDK 10.0.402; ASP.NET Core / EF Core 10, SQLite veya SQL Server 2022.
- Next.js 16.3.8, React 19.2.8, TypeScript, Tailwind 4, lightweight-charts 5.
- Redis isteğe bağlı önbellek; .NET BackgroundService worker; Nginx HTTP reverse proxy.
- xUnit ve gerçek API ile Playwright testleri. Kilitli npm bağımlılıkları için `npm ci` kullanın.

## Yerel geliştirme

.NET 10 SDK ve Node 22+ kurulu olmalıdır. Ayrı terminallerde:

```bash
dotnet restore BistQuant.slnx
dotnet build BistQuant.slnx -c Release
ASPNETCORE_ENVIRONMENT=Development ConnectionStrings__Redis='' dotnet run --project src/BistQuant.API -c Release --no-build --no-launch-profile --urls http://localhost:5000
```

```bash
cd frontend
npm ci
npm run dev
```

Frontend `http://localhost:3000`, API `http://localhost:5000`, Swagger `/swagger`. Development frontend `/api` isteklerini API'ye yönlendirir. Development API deterministik **demo fiyatları** ve yalnızca geliştirme için `demo@bistquant.com` / `Demo1234!` hesabını oluşturur. Bu DB'yi resmî ileri test için kullanmayın. Production modunda bu seed ve frontend otomatik demo girişi kapalıdır.

Windows PowerShell kurulumu, boş production DB, yönetici oluşturma, Docker, değişkenler ve yedekleme: [DEPLOYMENT.md](docs/DEPLOYMENT.md).

## Veri ve işlem modeli

- Doğrulanan adres: `https://www.borsaistanbul.com/data/thb/{YYYY}/{MM}/thb{YYYY}{MM}{DD}1.zip`.
- ZIP/CSV içerik, tarih, hisse sınıfı ve OHLCV kontrollerinden geçer. Aynı SHA yeniden bar oluşturmaz; düzeltme yeni revision olarak kaydedilir. Eski gösterge/sinyaller geçersiz kılınır.
- Kaynak **Daily EOD** sağlar. Arayüzdeki diğer timeframe türleri bu sağlayıcıyla veri üretmez.
- T seansının bülteniyle oluşturulan ileri test emri T+1 açılışından önce kaydedilir. T+1 OPEN fiyatı ancak T+1 bülteni yayımlandıktan sonra öğrenilir ve gecikmeli muhasebeleştirilir. Açılış anında işlem yapıldığı iddia edilmez.
- Stop/target ileri test çıkışları günlük kapanışta değerlendirilir ve sonraki seans açılışına önceden satış emri oluşturur. Backtest ise günlük OHLC içindeki stop/target temasını muhafazakâr stop önceliğiyle modeller; bu iki çıkış modeli aynı değildir.
- Forward girişleri en az 220 günlük bar, taze veri, likidite ve evren kapsama koşulları ister. Dört günlük doğrulama verisiyle işlem beklenmez.
- Kurumsal işlem fiyat düzeltmesi varsayılan kapalıdır. Uyarılı hisseler ileri test girişinde engellenir; araştırma sonuçları survivorship ve düzeltilmemiş seri riskleri taşır.

## İlk veri ve kullanım

Production yönetici hesabıyla girişten sonra `/admin/backfill` ekranında kısa bir tarih aralığıyla başlayın. `POST /api/admin/market-data/import-session` için gövde `{"sessionDate":"2026-10-16","force":false}`. Admin Bearer token zorunludur.

Tarama: `/scanner`; hisse grafiği: `/stocks/ASELS`; giriş kuralı oluşturma: `/strategies`; sahipli backtest: `/backtests`; manuel sanal işlemler: `/paper-trading`; ayrı ileri test portföyü: `/forward-testing`; takip listesi ve uygulama içi alarmlar: `/watchlists`, `/alerts`.

Worker API'nin uyguladığı migration'lardan sonra, **aynı DB bağlantısıyla** başlatılır. Ayrıntılı günlük işlem akışı: [FORWARD_TEST_RUNBOOK.md](docs/FORWARD_TEST_RUNBOOK.md).

## Kontroller

```bash
dotnet build BistQuant.slnx -c Release
dotnet test BistQuant.slnx -c Release --filter "Category!=OfficialSmokeTest"
cd frontend
npm ci
npm run lint
npm run typecheck
npm run build
```

E2E için Development API'yi 5000 portunda çalıştırın; frontend'i `NEXT_PUBLIC_API_URL=http://localhost:5000/api npm run build` ile derleyip `npm start` ile başlatın. `npx playwright install chromium` ardından `npm run test:e2e`. Cloud sistem Chromium'u için `CHROMIUM_PATH=/usr/bin/chromium` kullanılabilir. CI bu senaryoları ayrı demo DB ile çalıştırır; güncel branch CI sonucu henüz alınmamışsa yerel sonuçlardan çıkarım yapmayın.

Resmî örnek testi için indirilmiş **2026-09-07** ZIP dosyasını `BIST_OFFICIAL_BULLETIN_SAMPLE_PATH` ile verin. Veri olmadan bu test atlanır; deterministik testler ağdan bülten indirmez.

[Mimari](architecture.md) · [Dağıtım](docs/DEPLOYMENT.md) · [Denetim](docs/FINAL_SYSTEM_AUDIT.md)
