import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, expect, it, vi } from 'vitest'
import { LanguageStore } from '../../i18n/language'
import { currentAddress, renderApp } from '../../testing/app'
import { MemoryStorage } from '../../testing/auth'
import { raidRotations } from '../../testing/raidRotations'

afterEach(() => vi.unstubAllGlobals())

const wait = { timeout: 6000 }

function feed(rotations = raidRotations) {
  const fresh = { outOfDate: false, lastUpdatedAt: null, daysSinceUpdate: null, limitDays: 3 }
  const send = vi.fn(async (request: Request) => {
    const path = new URL(request.url).pathname
    if (path === '/freshness') return Response.json({ gameData: fresh, liveData: fresh })
    if (path === '/raids') return Response.json(rotations)
    return Response.json({}, { status: 404 })
  })
  vi.stubGlobal('fetch', send)
  return send
}

it('shows raid card details and follows the existing Battle, boss and event links', async () => {
  const send = feed()
  renderApp('/battle')
  const now = await screen.findByRole('region', { name: /^Now$/ }, wait)
  const next = screen.getByRole('region', { name: 'Coming up' })
  const links = within(now).getAllByRole('link')
  expect(links[0]).toHaveTextContent('Mega Gengar')
  expect(links[0]).toHaveAttribute(
    'href',
    `/battle/raids/gengar_mega?rotation=${raidRotations.now[1]!.id}`,
  )
  expect(within(now).getByRole('link', { name: 'Shadow Absol' })).toHaveAttribute(
    'href',
    `/battle/raids/absol_shadow?rotation=${raidRotations.now[0]!.id}`,
  )
  expect(within(now).getByRole('link', { name: 'Halloween event' })).toHaveAttribute(
    'href',
    '/calendar/76ba47f2-54ca-4f31-9654-62ad91199654',
  )
  expect(within(now).getByRole('img', { name: 'Shiny available' })).toBeVisible()
  expect(within(now).getByText('1,644')).toBeVisible()
  expect(within(now).getByText('2,055 boosted')).toBeVisible()
  expect(within(next).getByText('End date unannounced')).toBeVisible()
  expect(within(next).getByText('×2.56')).toBeVisible()
  expect(now.querySelectorAll('time')).toHaveLength(1)
  expect(next.querySelectorAll('time')).toHaveLength(3)
  expect(
    send.mock.calls.some(([request]) => new URL(request.url).searchParams.has('timeZone')),
  ).toBeTruthy()
  const user = userEvent.setup()
  await user.click(links[0]!)
  expect(currentAddress()).toBe(`/battle/raids/gengar_mega?rotation=${raidRotations.now[1]!.id}`)
  expect(await screen.findByText('This raid boss is unavailable.', {}, wait)).toBeVisible()
}, 15000)

it('applies deep-linked filters to both sections and restores all tiers', async () => {
  feed()
  renderApp('/battle/raids?from=calendar&tier=Mega')
  const user = userEvent.setup()
  expect(await screen.findByRole('link', { name: 'Mega Rayquaza' }, wait)).toBeVisible()
  expect(screen.queryByRole('link', { name: 'Groudon' })).not.toBeInTheDocument()
  await user.click(screen.getByRole('button', { name: 'Shadow' }))
  expect(currentAddress()).toBe('/battle/raids?from=calendar&tier=shadow')
  expect(screen.getByRole('link', { name: 'Shadow Absol' })).toBeVisible()
  expect(screen.getByText('No upcoming raid bosses for this tier.')).toBeVisible()
  await user.click(screen.getByRole('button', { name: 'Elite' }))
  expect(screen.getByText('No current raid bosses for this tier.')).toBeVisible()
  await user.click(screen.getByRole('button', { name: 'All' }))
  expect(currentAddress()).toBe('/battle/raids?from=calendar')
  expect(screen.getByRole('link', { name: 'Groudon' })).toBeVisible()
}, 15000)

it('keeps per-boss end times when current rotations differ and localizes details', async () => {
  const shadow = raidRotations.now[0]!
  const gengar = raidRotations.now[1]!
  const regular = {
    ...shadow,
    id: '18cb77d8-27ee-4b58-b53c-1198df30af18',
    isShadow: false,
    pokemon: {
      ...shadow.pokemon,
      dex: 4,
      formId: 'charmander',
      nameEn: 'Charmander',
      namePt: null,
      types: ['fire'],
    },
    schedule: { ...shadow.schedule, endsAt: '2026-11-02T10:00:00Z' },
  }
  feed({ now: [regular, shadow, gengar], next: [] })
  const languages = new LanguageStore(new MemoryStorage(), ['pt-PT'])
  renderApp('/battle/raids', { languages })
  const event = await screen.findByRole('link', { name: 'Evento de Halloween' }, wait)
  const now = event.closest('section')!
  expect(now.querySelectorAll('time')).toHaveLength(3)
  expect(within(now).getAllByRole('listitem')[1]).toHaveTextContent('Absol')
  expect(within(now).getByRole('link', { name: 'Charmander' })).toBeVisible()
}, 15000)
