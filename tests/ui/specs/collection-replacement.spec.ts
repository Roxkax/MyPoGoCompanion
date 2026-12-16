import { expect, test } from "@playwright/test";

const id = "fc86dbce-d67c-47ad-97ac-2ca7f2deb210";
const replacement = "e5b6aaf5-fd7d-4a68-8735-70265463bc6b";
const report = {
  id,
  status: "Done",
  uploadedAt: "2026-10-12T11:00:00Z",
  importedCount: 2,
  rowCount: 2,
  unrecognisedCount: 0,
  unrecognisedRows: [],
  error: null,
};
const preview = {
  ...report,
  id: replacement,
  replacesId: id,
  newCount: 1,
  goneCount: 1,
};

test("previews a synthetic replacement and confirms it explicitly from Collection", async ({
  page,
}) => {
  await page.addInitScript(() => {
    if (!sessionStorage.getItem("replacement-test")) {
      localStorage.setItem("mpgc.refreshToken", "x".repeat(43));
      sessionStorage.setItem("replacement-test", "true");
    }
  });
  const user = {
    id,
    email: "replacement@example.test",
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
  let applied = false;
  await page.route("**/collection/imports/latest", (route) =>
    route.fulfill({ json: report }),
  );
  await page.route("**/collection/imports/replacement", (route) =>
    route.fulfill({ status: 202, json: { ...preview, status: "Queued" } }),
  );
  await page.route(`**/collection/imports/${replacement}/replace`, (route) => {
    applied = true;
    return route.fulfill({
      status: 202,
      json: { ...preview, status: "Queued" },
    });
  });
  await page.route(`**/collection/imports/${replacement}`, (route) =>
    route.fulfill({
      json: { ...preview, status: applied ? "Done" : "ReadyToReplace" },
    }),
  );
  await page.route(`**/collection/imports/${replacement}/changes`, (route) =>
    route.fulfill({ json: [] }),
  );

  const csv = {
    name: "synthetic.csv",
    mimeType: "text/csv",
    buffer: Buffer.from(
      "Name,Form,Pokemon Number,CP,Atk IV,Def IV,Sta IV,Level Min\nGible,,443,100,15,15,15,5\n",
    ),
  };
  await page.goto("/collection");
  await page.getByRole("link", { name: "Upload new export" }).click();
  await page.getByLabel("Poke Genie CSV file").setInputFiles(csv);
  await page.getByRole("button", { name: "Preview changes" }).click();
  const confirmation = page.getByRole("button", { name: "Replace collection" });
  await expect(confirmation).toBeDisabled();
  expect(applied).toBe(false);
  await expect(page.getByText("1 gone")).toBeVisible();
  await page.getByLabel("Poke Genie CSV file").setInputFiles(csv);
  await confirmation.click();
  await page.getByRole("link", { name: "All changes" }).click();
  await expect(page.getByText("No changes to show.")).toBeVisible();
  expect(applied).toBe(true);
});
