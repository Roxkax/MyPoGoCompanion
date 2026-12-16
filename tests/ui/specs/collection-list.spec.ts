import { expect, test } from "@playwright/test";

const id = "8a300400-be07-41ac-a614-ec8bc2be7955";
const copy = {
  id,
  dex: 445,
  formId: "garchomp",
  nameEn: "Garchomp",
  nickname: "Sandstorm",
  cp: 3370,
  level: 40,
  attackIv: 15,
  defenseIv: 15,
  staminaIv: 15,
  alignment: "Normal",
  isShiny: true,
  isLucky: true,
  megaReady: true,
  caughtOn: "2026-10-28",
  moves: [{ nameEn: "Mud Shot" }],
  raid: { type: "ground", percent: 87.5 },
  leagues: [
    { league: "Master", rank: 1, level: 50, cp: 4479, formEn: "Garchomp" },
  ],
};

test("opens Collection, filters and links to one saved copy", async ({
  page,
  isMobile,
}) => {
  await page.addInitScript(() => {
    if (!sessionStorage.getItem("collection-list-test")) {
      localStorage.setItem("mpgc.refreshToken", "x".repeat(43));
      sessionStorage.setItem("collection-list-test", "true");
    }
  });
  const user = {
    id,
    email: "collection@example.test",
    name: "Test collector",
    role: "User",
    language: "en",
    theme: "Device",
  };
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
  await page.route("**/collection/imports/latest", (route) =>
    route.fulfill({
      json: {
        id,
        status: "Done",
        uploadedAt: "2026-10-28T12:00:00Z",
        importedCount: 1,
        unrecognisedCount: 0,
      },
    }),
  );
  await page.route(
    (url) => url.pathname === "/collection" && url.searchParams.has("sort"),
    (route) => {
      const url = new URL(route.request().url());
      const matches =
        url.searchParams.get("shadow") !== "true" &&
        url.searchParams.get("q") !== "missing";
      return route.fulfill({
        json: {
          total: 1,
          matches: Number(matches),
          page: 1,
          pageSize: 50,
          copies: matches ? [copy] : [],
        },
      });
    },
  );
  await page.route(`**/collection/${id}`, (route) =>
    route.fulfill({ json: copy }),
  );

  await page.goto("/collection");
  const list = page.getByRole("region", { name: "Saved Pokémon" });
  await expect(list.getByText("ML #1")).toBeVisible();
  await expect(list.getByRole("table")).toHaveCount(isMobile ? 0 : 1);
  await list.getByRole("button", { name: "Shadow" }).click();
  await expect(list.getByText("No Pokémon match this search.")).toBeVisible();
  await list.getByRole("button", { name: "Shadow" }).click();
  await list.getByLabel("Sort by").selectOption("rank");
  await list.getByRole("searchbox").fill("missing");
  await expect(list.getByText("No Pokémon match this search.")).toBeVisible();
  await list.getByRole("searchbox").fill("Garchomp");
  await list.getByRole("link", { name: "Garchomp" }).click();
  await expect(page).toHaveURL(
    new RegExp(`/pokedex/445\\?version=garchomp&copy=${id}`),
  );
  const details = page.getByRole("heading", { name: "Your Pokémon" });
  await expect(details).toBeVisible();
  await expect(page.getByText("Sandstorm")).toBeVisible();
});
