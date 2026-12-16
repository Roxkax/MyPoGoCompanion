import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, expect, it, vi } from 'vitest'
import { ash } from '../../testing/auth'
import { currentAddress, renderApp } from '../../testing/app'
import {
  ownedRaidCounters,
  pickedRaidBossPage,
  raidBossPage,
  shadowRaidBossPage,
} from '../../testing/raidBossPage'
import { raidRotations } from '../../testing/raidRotations'
import { raidCatchSpreads } from './raidBoss'

const wait = { timeout: 6000 }
const pagePath = `/battle/raids/gengar_mega?rotation=${raidBossPage.id}`

afterEach(() => vi.unstubAllGlobals())

function feeds(page = raidBossPage, owned = ownedRaidCounters) {
  const fresh = { outOfDate: false, lastUpdatedAt: null, daysSinceUpdate: null, limitDays: 3 }
  const send = vi.fn(async (request: Request) => {
    const url = new URL(request.url)
    if (url.pathname === '/freshness') return Response.json({ gameData: fresh, liveData: fresh })
    if (url.pathname === '/raids') return Response.json(raidRotations)
    if (url.pathname === '/raids/bosses/absol_shadow') return Response.json(shadowRaidBossPage)
    if (url.pathname.endsWith('/owned')) return Response.json(owned)
    if (url.pathname === '/raids/bosses/gengar_mega') {
      return Response.json(url.searchParams.has('charged') ? pickedRaidBossPage : page)
    }
    return Response.json({}, { status: 404 })
  })
  vi.stubGlobal('fetch', send)
  return send
}

it('follows the Battle link, re-ranks by move and shows the caught form on phone', async () => {
  const send = feeds()
  renderApp('/battle')
  const user = userEvent.setup()
  await user.click(await screen.findByRole('link', { name: /^Mega Gengar$/ }, wait))
  expect(currentAddress()).toBe(pagePath)
  const best = await screen.findByRole('region', { name: 'Best counters' }, wait)
  expect(within(best).getAllByRole('listitem')[0]).toHaveTextContent('Lick (Elite TM)')
  expect(screen.getByText(/rotation does not confirm its moves/)).toBeVisible()
  expect(
    within(screen.getByRole('combobox', { name: 'Fast move' })).queryByRole('option', {
      name: 'Lick',
    }),
  ).not.toBeInTheDocument()
  await user.selectOptions(screen.getByRole('combobox', { name: 'Fast move' }), 'SHADOW_CLAW')
  await user.selectOptions(screen.getByRole('combobox', { name: 'Charged move' }), 'FOCUS_BLAST')
  expect(await within(best).findByText(/lasts ~34 s/, {}, wait)).toBeVisible()
  expect(within(best).getAllByRole('listitem')[0]).toHaveTextContent('Absol')
  expect(
    send.mock.calls.some(([request]) => {
      const { searchParams } = new URL(request.url)
      return (
        searchParams.get('rotation') === raidBossPage.id &&
        searchParams.get('fast') === 'SHADOW_CLAW' &&
        searchParams.get('charged') === 'FOCUS_BLAST'
      )
    }),
  ).toBe(true)

  await user.click(screen.getByRole('link', { name: /^Boss$/ }))
  expect(screen.getByRole('region', { name: 'Boss' })).toHaveTextContent('Focus Blast')
  expect(screen.getByText('Hits Dark counters hard')).toBeVisible()
  await user.click(screen.getByRole('link', { name: /^Catch$/ }))
  const caught = screen.getByRole('region', { name: 'Catch' })
  expect(caught).toHaveTextContent('Encounter after the raid: Gengar')
  const cp = within(caught).getByRole('textbox')
  await user.type(cp, '1,644')
  expect(within(caught).getByRole('status')).toHaveTextContent('Guaranteed 100% IVs')
  await user.click(within(caught).getByRole('checkbox'))
  expect(within(caught).getByRole('status')).toHaveTextContent('No raid IVs match')
  await user.clear(cp)
  await user.type(cp, '1958')
  expect(within(caught).getByRole('status')).toHaveTextContent('10 / 10 / 10')
  expect(within(caught).getByRole('status')).toHaveTextContent('Below 100% IVs')
}, 15000)

it('loads owned copies only when signed in and uses the same boss selection as general counters', async () => {
  const send = feeds()
  const user = userEvent.setup()
  renderApp(pagePath + '&charged=FOCUS_BLAST', { layout: 'desktop', user: ash })
  const owned = await screen.findByRole('region', { name: 'Your counters' }, wait)
  expect(await within(owned).findByText(/L31.5 · 12\/13\/15 · 2,114 CP/, {}, wait)).toBeVisible()
  expect(within(owned).getByText('Snarl + Dark Pulse')).toBeVisible()
  expect(screen.queryByRole('navigation', { name: 'Raid boss sections' })).not.toBeInTheDocument()
  expect(screen.getByRole('region', { name: 'Boss' })).toBeVisible()
  expect(screen.getByRole('region', { name: 'Catch' })).toBeVisible()
  expect(
    send.mock.calls.some(([request]) => {
      const url = new URL(request.url)
      return url.pathname.endsWith('/owned') && url.searchParams.get('charged') === 'FOCUS_BLAST'
    }),
  ).toBe(true)
  await user.click(screen.getByText('How the raid score works'))
  expect(screen.getByText(/the fourth root/)).toBeVisible()
})

it('offers sign-in from Yours without requesting private data', async () => {
  const send = feeds()
  renderApp(pagePath + '#yours')
  const own = await screen.findByRole('region', { name: 'Your counters' }, wait)
  expect(within(own).getByRole('button', { name: 'Sign in' })).toBeVisible()
  expect(
    send.mock.calls.some(([request]) => new URL(request.url).pathname.endsWith('/owned')),
  ).toBe(false)
})

it('keeps the boss page usable with sparse raid data and an empty collection', async () => {
  feeds(
    { ...raidBossPage, catch: null, counters: [], estimatedMoves: [], event: null },
    { totalCopies: 0, counters: [] },
  )
  renderApp(pagePath, { layout: 'desktop', user: ash })
  expect(
    await screen.findByText('Counter rankings are unavailable for this boss.', {}, wait),
  ).toBeVisible()
  expect(screen.getByText('Move data is unavailable.')).toBeVisible()
  expect(screen.getByText('Catch CPs are unavailable for this raid.')).toBeVisible()
  expect(await screen.findByRole('link', { name: 'Import your collection' }, wait)).toHaveAttribute(
    'href',
    '/collection',
  )
  expect(screen.queryByRole('combobox', { name: 'Fast move' })).not.toBeInTheDocument()
})

it('returns every matching spread at the raid floor and rejects impossible CP', () => {
  const kyogre = { attack: 270, defense: 228, stamina: 205 }
  expect(raidCatchSpreads(kyogre, 0.5974, 2320, 10)).toEqual([
    { attack: 13, defense: 12, stamina: 15 },
    { attack: 13, defense: 13, stamina: 14 },
    { attack: 15, defense: 13, stamina: 11 },
    { attack: 15, defense: 14, stamina: 10 },
  ])
  expect(raidCatchSpreads(kyogre, 0.5974, 2259, 10)).toEqual([])
  expect(raidCatchSpreads(kyogre, 0.5974, 2259, 0)).not.toEqual([])
  expect(raidCatchSpreads(kyogre, 0.5974, 2320.5, 10)).toEqual([])
})

it('keeps Shadow perfect CPs visible without claiming an encounter floor', async () => {
  feeds()
  renderApp('/battle/raids')
  const user = userEvent.setup()
  await user.click(await screen.findByRole('link', { name: /^Shadow Absol$/ }, wait))
  await user.click(await screen.findByRole('link', { name: /^Catch$/ }, wait))
  const caught = screen.getByRole('region', { name: /^Catch$/ })
  expect(within(caught).getByText('1,443')).toBeVisible()
  expect(within(caught).getByText('1,805')).toBeVisible()
  expect(within(caught).getByText(/encounter IV floor is unverified/)).toBeVisible()
  expect(within(caught).queryByText(/lowest CP/i)).not.toBeInTheDocument()
  expect(within(caught).queryByRole('textbox')).not.toBeInTheDocument()
})
