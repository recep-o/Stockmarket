import { test, expect } from "@playwright/test";

test("registration, API screens, watchlist and paper order persist", async ({ page }) => {
  const errors: string[] = [];
  page.on("pageerror", error => errors.push(error.message));
  await page.goto("/register");
  await page.getByPlaceholder("Adınız", { exact: true }).fill("Browser");
  await page.getByPlaceholder("Soyadınız", { exact: true }).fill("Audit");
  await page.locator('input[type="email"]').fill(`browser_${Date.now()}@example.test`);
  await page.locator('input[type="password"]').fill("BrowserTestPassword123!");
  await page.locator('button[type="submit"]').click();
  await expect(page).toHaveURL(/dashboard/);
  await expect(page.getByText("Browser Audit").first()).toBeVisible();
  const session = (await page.context().cookies()).find(c => c.name === "bistquant_session");
  expect(session?.httpOnly).toBe(true);
  expect(session?.sameSite).toBe("Strict");
  expect(await page.evaluate(() => localStorage.getItem("bistquant_auth_token"))).toBeNull();
  expect(await page.evaluate(() => document.cookie)).not.toContain("bistquant_session=");

  for (const route of ["scanner", "stocks/ASELS", "strategies", "backtests", "forward-testing", "alerts"]) {
    await page.locator(`a[href="/${route}"]`).first().click();
    await expect(page).toHaveURL(new RegExp(`/${route}$`));
    await expect(page.locator("main h1").first()).toBeVisible();
    if (route.startsWith("stocks/")) {
      await expect(page.locator("canvas").first()).toBeVisible();
      await page.getByRole("button", { name: "EMA 20", exact: true }).click();
      await page.getByRole("button", { name: "EMA 20", exact: true }).click();
    }
    await expect(page.locator("body")).not.toContainText("Application error");
  }

  await page.locator('a[href="/watchlists"]').first().click();
  await page.getByRole("button", { name: /Yeni Liste/ }).first().click();
  const listName = `Audit ${Date.now()}`;
  await page.getByPlaceholder("Örn: BIST 30 Favorilerim").fill(listName);
  await page.getByRole("button", { name: "Listeyi Oluştur", exact: true }).click();
  await expect(page.getByRole("button", { name: new RegExp(listName) })).toBeVisible();
  await page.reload();
  await expect(page.getByRole("button", { name: new RegExp(listName) })).toBeVisible();

  await page.locator('a[href="/paper-trading"]').first().click();
  await page.getByRole("button", { name: /Yeni.*Emir/ }).click();
  await page.locator("form select").selectOption("ASELS");
  await page.locator('form input[type="number"]').fill("1");
  const orderResponse = page.waitForResponse(r => r.url().endsWith("/paper-portfolios/orders") && r.request().method() === "POST");
  await page.locator('form button[type="submit"]').click();
  const response = await orderResponse;
  expect(response.status()).toBe(200);
  const trade = (await response.json()).data;
  expect(trade.quantity).toBe(1);
  expect(trade.symbol).toBe("ASELS");
  expect(trade.price).toBeGreaterThan(0);
  await page.reload();
  await expect(page.locator("main")).toContainText("ASELS");
  expect(errors).toEqual([]);
});

test("invalid login and expired token show recoverable authentication flow", async ({ page }) => {
  await page.goto("/login");
  await page.locator('input[type="email"]').fill("missing@example.test");
  await page.locator('input[type="password"]').fill("InvalidPassword123!");
  await page.locator('button[type="submit"]').click();
  await expect(page.getByText(/Invalid email or password/)).toBeVisible();
  await page.evaluate(() => localStorage.setItem("bistquant_session_present", "1"));
  await page.goto("/paper-trading");
  await expect(page).toHaveURL(/login/);
  expect(await page.evaluate(() => localStorage.getItem("bistquant_session_present"))).toBeNull();
});

test("mobile login fits viewport", async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto("/login");
  await expect(page.locator('button[type="submit"]')).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390);
});

test("strategy rule, backtest metrics and in-app alert work through forms", async ({ page, request }) => {
  const email = `forms_${Date.now()}@example.test`;
  const password = "BrowserTestPassword123!";
  const registration = await request.post(process.env.E2E_API_URL || "http://127.0.0.1:5000/api/auth/register", { data: { email, password, displayName: "Forms Audit" } });
  expect(registration.ok()).toBeTruthy();
  await page.goto("/login");
  await page.locator('input[type="email"]').fill(email);
  await page.locator('input[type="password"]').fill(password);
  await page.locator('button[type="submit"]').click();
  await expect(page).toHaveURL(/dashboard/);
  await page.locator('a[href="/strategies"]').first().click();
  await page.getByRole("button", { name: "Yeni Strateji Oluştur" }).click();
  const name = `RSI audit ${Date.now()}`;
  await page.getByPlaceholder("Örn: MACD + RSI Dip Tepkisi").fill(name);
  await page.getByLabel("Eşik değer").fill("30");
  const created = page.waitForResponse(r => r.url().endsWith("/strategies") && r.request().method() === "POST");
  await page.getByRole("button", { name: "Stratejiyi Kaydet" }).click();
  const strategy = (await (await created).json()).data;
  expect(strategy.rules[0].value).toBe(30);
  await page.locator('a[href="/backtests"]').first().click();
  await page.locator("main select").first().selectOption(String(strategy.id));
  const completed = page.waitForResponse(r => r.url().endsWith("/backtests") && r.request().method() === "POST");
  await page.getByRole("button", { name: "Backtest Başlat" }).click();
  const backtestResponse = await completed;
  expect(backtestResponse.ok()).toBeTruthy();
  const run = (await backtestResponse.json()).data;
  expect(run.status).toBe("Completed");
  expect(run.result.equityCurve.length).toBeGreaterThan(1);
  await expect(page.locator("main")).toContainText(`${run.result.totalReturn.toFixed(2)}%`);
  await page.locator('a[href="/alerts"]').first().click();
  await page.getByRole("button", { name: "Terminal İçi (In-App)" }).click();
  await page.getByRole("button", { name: "Alarmı Aktifleştir" }).click();
  await expect(page.getByText(/Alarm Başarıyla Kuruldu/)).toBeVisible();
  await page.goto("/admin/backfill");
  await expect(page.getByText(/API Hatası \(403\)/)).toBeVisible();
});
