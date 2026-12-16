import { expect, test } from '@playwright/test'
import { raidRotations } from '../../../web/src/testing/raidRotations'

test('Battle shows current and upcoming raids with tier filters and boss details', async ({
  page,
}) => {
  test.setTimeout(60_000)
  const seen: string[] = []
  await page.route(/\/raids\?timeZone=/, (route) => {
    seen.push(route.request().url())
    return route.fulfill({ json: raidRotations })
  })
  await page.goto('/')
  await page.getByRole('link', { name: 'Battle', exact: true }).first().click()
  await expect(page).toHaveURL(/\/battle\/raids$/)
  const now = page.getByRole('region', { name: 'Now', exact: true })
  const upcoming = page.getByRole('region', { name: 'Coming up' })
  await expect(now.getByRole('link', { name: 'Mega Gengar' })).toBeVisible()
  await expect(now.getByRole('img', { name: 'Shiny available' })).toBeVisible()
  await expect(now.getByText('1,644')).toBeVisible()
  await expect(now.getByText('2,055 boosted')).toBeVisible()
  await expect(upcoming.getByText('×2.56')).toBeVisible()
  await expect(upcoming.getByText('End date unannounced')).toBeVisible()
  expect(seen.length).toBeGreaterThan(0)
  await page.getByRole('button', { name: 'Shadow', exact: true }).click()
  await expect(now.getByRole('link', { name: 'Shadow Absol' })).toBeVisible()
  await expect(now.getByRole('link', { name: 'Mega Gengar' })).toHaveCount(0)
  await expect(upcoming.getByText('No upcoming raid bosses for this tier.')).toBeVisible()
  await page.getByRole('button', { name: 'Mega', exact: true }).click()
  await expect(upcoming.getByRole('link', { name: 'Mega Rayquaza' })).toBeVisible()
  await now.getByRole('link', { name: 'Mega Gengar' }).click()
  await expect(page).toHaveURL(/\/battle\/raids\/gengar_mega\?rotation=/)
  await page.getByRole('link', { name: 'Raids', exact: true }).first().click()
  const switcher = page.getByRole('navigation', { name: 'Battle sections' })
  await switcher.getByRole('link', { name: 'Teams' }).click()
  await expect(page).toHaveURL(/\/battle\/teams$/)
  await switcher.getByRole('link', { name: 'Tier lists' }).click()
  await expect(page).toHaveURL(/\/battle\/tiers\/great-league$/)
  await switcher.getByRole('link', { name: 'Raids' }).click()
  await expect(switcher.getByRole('link', { name: 'Raids' })).toHaveAttribute(
    'aria-current',
    'page',
  )
})
