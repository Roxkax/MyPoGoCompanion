import { expect, test } from "@playwright/test";
import {
  ownedRaidCounters,
  pickedRaidBossPage,
  raidBossPage,
  shadowRaidBossPage,
} from "../../../web/src/testing/raidBossPage";
import { raidRotations } from "../../../web/src/testing/raidRotations";

test("opens the raid boss from Battle and uses its moves, counters and catch form", async ({
  page,
  isMobile,
}) => {
  test.setTimeout(60_000);
  await page.route(/\/raids\?timeZone=/, (route) =>
    route.fulfill({ json: raidRotations }),
  );
  await page.route(/\/raids\/bosses\/gengar_mega\?/, (route) => {
    const choices = new URL(route.request().url()).searchParams;
    expect(choices.get("rotation")).toBe(raidBossPage.id);
    return route.fulfill({
      json: choices.has("charged") ? pickedRaidBossPage : raidBossPage,
    });
  });
  await page.goto("/");
  await page.getByRole("link", { name: "Battle", exact: true }).first().click();
  await page.getByRole("link", { name: "Mega Gengar", exact: true }).click();
  await expect(
    page.getByRole("heading", { name: "Mega Gengar", level: 1 }),
  ).toBeVisible();
  const best = page.getByRole("region", { name: "Best counters" });
  await expect(best.getByRole("listitem").first()).toContainText(
    "Lick (Elite TM)",
  );
  await expect(
    page.getByRole("group", { name: "Estimate counters by boss move" }),
  ).toContainText("The raid rotation does not confirm its moves.");
  await expect(
    page
      .getByRole("combobox", { name: "Fast move" })
      .getByRole("option", { name: "Lick" }),
  ).toHaveCount(0);
  await page
    .getByRole("combobox", { name: "Fast move" })
    .selectOption("SHADOW_CLAW");
  await page
    .getByRole("combobox", { name: "Charged move" })
    .selectOption("FOCUS_BLAST");
  await expect(best.getByRole("listitem").first()).toContainText("Absol");
  await expect(best.getByRole("listitem").first()).toContainText("lasts ~34 s");
  await page.getByText("How the raid score works").click();
  await expect(best.getByText(/the fourth root/)).toBeVisible();
  if (isMobile) {
    const sections = page.getByRole("navigation", {
      name: "Raid boss sections",
    });
    await sections.getByRole("link", { name: "Boss" }).click();
  }
  const boss = page.getByRole("region", { name: "Boss", exact: true });
  await expect(
    boss.getByRole("heading", { name: "Estimated boss moves" }),
  ).toBeVisible();
  await expect(boss.getByText("Hits Dark counters hard")).toBeVisible();
  if (isMobile) {
    await page.getByRole("link", { name: "Catch", exact: true }).click();
  }
  const caught = page.getByRole("region", { name: "Catch", exact: true });
  await expect(
    caught.getByText("Encounter after the raid: Gengar"),
  ).toBeVisible();
  await expect(caught.getByText("2,055")).toBeVisible();
  await caught
    .getByRole("textbox", { name: "CP on the catch screen" })
    .fill("1,644");
  await expect(caught.getByRole("status")).toContainText("Guaranteed 100% IVs");
  await caught.getByRole("checkbox", { name: "Weather boosted" }).check();
  await expect(caught.getByRole("status")).toContainText("No raid IVs match");
  await caught.getByRole("textbox").fill("1,958");
  await expect(caught.getByRole("status")).toContainText("10 / 10 / 10");
  await expect(page.locator("main[data-tinted]")).toBeVisible();
  expect(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= window.innerWidth,
    ),
  ).toBe(true);
});

test("shows the signed-in saved copy from the Raid boss page", async ({
  page,
  isMobile,
}) => {
  test.setTimeout(60_000);
  const user = {
    id: raidBossPage.id,
    email: "raid-owner@example.test",
    name: "Raid tester",
    role: "User",
    language: "en",
    theme: "Device",
  };
  await page.addInitScript(() =>
    localStorage.setItem("mpgc.refreshToken", "x".repeat(43)),
  );
  await page.route("**/auth/refresh", (route) =>
    route.fulfill({
      json: {
        user,
        refreshToken: "x".repeat(43),
        accessToken: "synthetic",
        accessTokenExpiresAt: new Date(Date.now() + 3_600_000).toISOString(),
      },
    }),
  );
  await page.route("**/me", (route) => route.fulfill({ json: user }));
  await page.route(/\/raids\?timeZone=/, (route) =>
    route.fulfill({ json: raidRotations }),
  );
  await page.route(/\/raids\/bosses\/gengar_mega\?/, (route) =>
    route.fulfill({ json: raidBossPage }),
  );
  await page.route(/\/raids\/bosses\/gengar_mega\/owned\?/, (route) => {
    expect(route.request().headers().authorization).toBe("Bearer synthetic");
    return route.fulfill({ json: ownedRaidCounters });
  });
  await page.goto("/battle/raids");
  await page.getByRole("link", { name: "Mega Gengar", exact: true }).click();
  if (isMobile)
    await page.getByRole("link", { name: "Yours", exact: true }).click();
  const own = page.getByRole("region", { name: "Your counters" });
  await expect(own.getByText("Test copy")).toBeVisible();
  await expect(own.getByText("L31.5 · 12/13/15 · 2,114 CP")).toBeVisible();
  await expect(own.getByText("Snarl + Dark Pulse")).toBeVisible();
});

test("keeps Shadow perfect CPs without offering an unverified IV check", async ({
  page,
  isMobile,
}) => {
  await page.route(/\/raids\?timeZone=/, (route) =>
    route.fulfill({ json: raidRotations }),
  );
  await page.route(/\/raids\/bosses\/absol_shadow\?/, (route) =>
    route.fulfill({ json: shadowRaidBossPage }),
  );
  await page.goto("/battle/raids");
  await page.getByRole("link", { name: "Shadow Absol", exact: true }).click();
  if (isMobile)
    await page.getByRole("link", { name: "Catch", exact: true }).click();
  const caught = page.getByRole("region", { name: "Catch", exact: true });
  await expect(
    caught.getByText(/encounter IV floor is unverified/),
  ).toBeVisible();
  await expect(caught.getByText("1,443")).toBeVisible();
  await expect(caught.getByText("1,805")).toBeVisible();
  await expect(caught.getByText(/lowest CP/i)).toHaveCount(0);
  await expect(caught.getByRole("textbox")).toHaveCount(0);
});
