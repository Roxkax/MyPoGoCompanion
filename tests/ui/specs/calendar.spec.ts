import { expect, test } from '@playwright/test'

test.use({ timezoneId: 'Europe/Lisbon' })

test('Calendar opens from Today and requests local calendar days', async ({ page }) => {
  await page.goto('/')
  const response = page.waitForResponse((r) => {
    const url = new URL(r.url())
    return (
      url.pathname === '/events' &&
      url.searchParams.has('date') &&
      url.searchParams.get('days') === '31' &&
      url.searchParams.get('timeZone') === 'Europe/Lisbon'
    )
  })
  await page.getByRole('link', { name: 'View calendar' }).click()
  expect((await response).ok()).toBe(true)
  await expect(page.getByRole('radio', { name: 'All', exact: true })).toBeChecked()
})

test('filters the agenda and returns from event details to the same selection', async ({
  page,
}) => {
  const instant = Date.parse('2026-12-05T12:00:00Z')
  await page.clock.setFixedTime(instant)
  const at = (hours: number) => new Date(instant + hours * 3600000).toISOString()
  const event = {
    id: 'raid-hour',
    kind: 'RaidHour',
    nameEn: 'Kyogre hour',
    schedule: { startsAt: at(24), endsAt: at(25) },
    bonuses: [],
    moves: [],
    pokemon: [],
  }
  await page.route(/\/events\?/, (route) =>
    route.fulfill({
      json: [
        event,
        {
          ...event,
          id: 'spotlight',
          kind: 'SpotlightHour',
          nameEn: 'Snorunt hour',
          schedule: { startsAt: at(-1), endsAt: at(1) },
        },
      ],
    }),
  )
  await page.route(/\/(raids|max-battles)\?/, (route) =>
    route.fulfill({ json: { now: [], next: [] } }),
  )
  await page.goto('/calendar')
  await expect(page.getByRole('heading', { name: 'Now', exact: true })).toBeVisible()
  await page.getByRole('radio', { name: 'Max Battles' }).click()
  await expect(page.getByText('No entries for this filter in the next 31 days.')).toBeVisible()
  await page.getByRole('radio', { name: 'Raids' }).click()
  await expect(page.getByText('Snorunt hour')).toHaveCount(0)
  await page.getByRole('link', { name: /Kyogre hour/ }).click()
  await expect(page).toHaveURL(/\/calendar\/raid-hour$/)
  await page.goBack()
  await expect(page.getByRole('radio', { name: 'Raids' })).toBeChecked()
  await page.getByRole('radio', { name: 'Events', exact: true }).click()
  await expect(page.getByRole('link', { name: /Snorunt hour/ })).toBeVisible()
})

test("an event deep link shows the event after reload", async ({ page }) => {
  const id = "01960000-0000-7000-8000-000000000001";
  await page.route(new RegExp("/events/" + id + "\\?"), (route) =>
    route.fulfill({
      json: {
        event: {
          id,
          kind: "CommunityDay",
          nameEn: "Gible Community Day",
          schedule: {
            startsAt: "2027-01-02T14:00:00Z",
            endsAt: "2027-01-02T17:00:00Z",
          },
          bonuses: [{ textEn: "3× catch Stardust" }],
          pokemon: [],
          moves: [],
        },
        catchCp: [],
        moveStats: [],
        research: [],
      },
    }),
  );
  await page.goto("/calendar/" + id);
  await page.reload();
  await expect(
    page.getByRole("heading", { name: "Gible Community Day" }),
  ).toBeVisible();
  await expect(page.getByText("3× catch Stardust")).toBeVisible();
  await expect(page.getByText("14:00", { exact: false }).first()).toBeVisible();
  await expect(page.getByRole("heading", { name: "Your Pokémon" })).toHaveCount(
    0,
  );
  expect(
    await page.evaluate(() => document.documentElement.scrollWidth),
  ).toBeLessThanOrEqual(page.viewportSize()!.width);
});
