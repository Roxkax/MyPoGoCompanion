import { expect, test } from '@playwright/test'

test.use({ timezoneId: 'Europe/Lisbon' })

test('Today requests the five real feeds in the player’s time zone', async ({ page }) => {
  const paths = ['/raids', '/max-battles', '/events', '/eggs', '/research']
  const responses = Promise.all(
    paths.map((path) =>
      page.waitForResponse((response) => {
        const url = new URL(response.url())
        return url.pathname === path && url.searchParams.get('timeZone') === 'Europe/Lisbon'
      }),
    ),
  )
  await page.goto('/')
  for (const response of await responses) expect(response.ok(), response.url()).toBe(true)
  for (const name of ['Raids now', 'Max Battles', 'Events', 'Eggs & research']) {
    await expect(page.getByRole('region', { name, exact: true })).toBeVisible()
  }
  await expect(page.getByText('Loading…', { exact: true })).toHaveCount(0)
  await expect(page.getByText('Couldn’t load this feed.')).toHaveCount(0)
  await page.getByRole('link', { name: 'View calendar' }).click()
  await expect(page).toHaveURL(/\/calendar$/)
  await page.goBack()
  await page
    .getByRole('region', { name: 'Eggs & research' })
    .getByRole('link', { name: 'View all' })
    .click()
  await expect(page).toHaveURL(/\/eggs$/)
})

test('opens a live event and a Shadow boss from their home tiles', async ({ page }) => {
  const start = new Date(Date.now() - 3_600_000).toISOString()
  const end = new Date(Date.now() + 3_600_000).toISOString()
  const schedule = { startsAt: start, endsAt: end }
  const pokemon = {
    dex: 359,
    formId: 'absol',
    nameEn: 'Absol',
    namePt: null,
    types: ['dark'],
    sprite: 'pm359',
    spriteGigantamax: null,
    spriteShiny: null,
  }
  await page.route(/\/raids\?/, (route) =>
    route.fulfill({
      json: {
        now: [
          {
            id: 'one',
            pokemon,
            schedule,
            tier: 'ThreeStar',
            isShadow: true,
            shinyAvailable: true,
          },
        ],
        next: [],
      },
    }),
  )
  await page.route(/\/events\?/, (route) =>
    route.fulfill({
      json: [
        {
          id: 'raid-hour',
          nameEn: 'Raid Hour',
          summaryEn: null,
          schedule,
          bonuses: [],
        },
      ],
    }),
  )
  await page.goto('/')
  const boss = page.getByRole('link', { name: /Absol/ })
  await expect(boss.getByRole('img', { name: 'Shiny available' })).toBeVisible()
  await expect(boss).toContainText('Shadow')
  await boss.click()
  await expect(page).toHaveURL(/\/battle\/raids\/absol_shadow$/)
  await page.goBack()
  const event = page.getByRole('link', { name: /Raid Hour/ })
  await expect(event).toContainText('Live now')
  await expect(event).toContainText('left')
  await event.click()
  await expect(page).toHaveURL(/\/calendar\/raid-hour$/)
})
