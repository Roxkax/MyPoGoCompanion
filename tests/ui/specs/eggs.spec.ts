import { expect, test } from "@playwright/test";
import type { components } from "../../../web/src/api/generated/schema";

type Egg = components["schemas"]["LiveEgg"];
type ResearchTask = components["schemas"]["LiveResearchTask"];

test.use({ timezoneId: "Europe/Lisbon" });

test("opens Eggs & research from Today and renders the real live feeds", async ({
  page,
}, info) => {
  const feed = (path: string) =>
    page.waitForResponse((response) => {
      const url = new URL(response.url());
      return (
        url.pathname === path &&
        url.searchParams.get("timeZone") === "Europe/Lisbon"
      );
    });
  const eggsResponse = feed("/eggs");
  const researchResponse = feed("/research");
  await page.goto("/");
  const [eggs, research] = await Promise.all([eggsResponse, researchResponse]);
  expect(eggs.ok()).toBe(true);
  expect(research.ok()).toBe(true);
  // Read the same API URLs independently so Chromium can discard the page's response bodies.
  const [eggData, researchData] = await Promise.all([
    page.request.get(eggs.url()),
    page.request.get(research.url()),
  ]);
  const [[firstEgg], [firstTask]] = (await Promise.all([
    eggData.json(),
    researchData.json(),
  ])) as [Egg[], ResearchTask[]];

  await page
    .getByRole("region", { name: "Eggs & research" })
    .getByRole("link", { name: "View all" })
    .click();

  await expect(page).toHaveURL(/\/eggs$/);
  await expect(
    page.getByRole("heading", { level: 1, name: "Eggs & research" }),
  ).toBeVisible();
  const eggSection = page.getByRole("region", { name: "Eggs", exact: true });
  const researchSection = page.getByRole("region", { name: "Field Research" });
  if (firstEgg) {
    const tile = eggSection.getByRole("link").first();
    await expect(tile).toContainText(firstEgg.pokemon.nameEn);
    if (firstEgg.perfectCp != null) {
      await expect(tile).toContainText(
        `100% CP ${firstEgg.perfectCp.toLocaleString("en-GB")}`,
      );
    }
  } else {
    await expect(
      eggSection.getByText("No current egg pools listed."),
    ).toBeVisible();
  }
  if (firstTask) {
    const task = researchSection.getByRole("listitem").first();
    await expect(task.getByRole("heading")).toHaveText(firstTask.taskEn);
    const [firstReward] = firstTask.rewards;
    if (firstReward) {
      const link = task.getByRole("link").first();
      await expect(link).toContainText(firstReward.pokemon.nameEn);
      if (firstReward.perfectCp != null) {
        await expect(link).toContainText(
          `100% CP ${firstReward.perfectCp.toLocaleString("en-GB")}`,
        );
      }
    }
  } else {
    await expect(
      researchSection.getByText("No current Field Research tasks listed."),
    ).toBeVisible();
  }

  const [eggBox, researchBox] = await Promise.all([
    eggSection.boundingBox(),
    researchSection.boundingBox(),
  ]);
  expect(eggBox).not.toBeNull();
  expect(researchBox).not.toBeNull();
  if (eggBox && researchBox) {
    if (info.project.name.startsWith("phone")) {
      expect(researchBox.y).toBeGreaterThanOrEqual(eggBox.y + eggBox.height);
    } else {
      expect(researchBox.x).toBeGreaterThanOrEqual(eggBox.x + eggBox.width);
    }
  }

  await page
    .getByRole("link", { name: "Today", exact: true })
    .and(page.locator(".back-link"))
    .click();
  await expect(page).toHaveURL(/\/$/);
});

test("switches pools and follows a Field Research reward to the Pokémon page", async ({
  page,
}) => {
  const gible = {
    dex: 443,
    formId: "gible",
    nameEn: "Gible",
    namePt: null,
    types: ["dragon", "ground"],
    sprite: "pm443",
    spriteShiny: null,
    spriteGigantamax: null,
  };
  const egg: Egg = {
    egg: "TenKm",
    pokemon: gible,
    shinyAvailable: false,
    rarity: null,
    event: null,
    perfectCp: 635,
  };
  await page.route(/\/eggs\?/, (route) =>
    route.fulfill({
      json: [
        egg,
        {
          ...egg,
          egg: "Route",
          pokemon: {
            ...gible,
            dex: 147,
            formId: "dratini",
            nameEn: "Dratini",
            types: ["dragon"],
            sprite: "pm147",
          },
          perfectCp: 574,
        },
      ] satisfies Egg[],
    }),
  );
  await page.route(/\/research\?/, (route) =>
    route.fulfill({
      json: [
        {
          id: "raids",
          taskEn: "Win 3 raids",
          taskPt: null,
          event: null,
          rewards: [{ pokemon: gible, shinyAvailable: false, perfectCp: 477 }],
        },
      ] satisfies ResearchTask[],
    }),
  );
  await page.goto("/");
  await page.getByRole("link", { name: /10 km eggs/ }).click();
  const eggs = page.getByRole("region", { name: "Eggs", exact: true });
  await expect(
    eggs.getByRole("button", { name: "10 km", exact: true }),
  ).toHaveAttribute("aria-pressed", "true");
  await expect(eggs.getByRole("link", { name: /Gible.*635/ })).toBeVisible();
  await eggs.getByRole("button", { name: "Route", exact: true }).click();
  await expect(eggs.getByRole("link", { name: /Dratini.*574/ })).toBeVisible();
  await expect(eggs.getByRole("link", { name: /Gible/ })).toHaveCount(0);

  const research = page.getByRole("region", { name: "Field Research" });
  await expect(research.getByText("Win 3 raids")).toBeVisible();
  await research.getByRole("link", { name: /Gible.*477/ }).click();
  await expect(page).toHaveURL(/\/pokedex\/443\?version=gible$/);
  await expect(
    page.getByRole("heading", { name: "Gible", exact: true }),
  ).toBeVisible();
});
