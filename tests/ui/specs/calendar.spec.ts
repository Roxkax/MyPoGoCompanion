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
  const instant = Date.now()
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
