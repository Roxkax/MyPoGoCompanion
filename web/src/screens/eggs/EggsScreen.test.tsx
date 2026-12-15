import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, expect, it, vi } from 'vitest'
import type { Schemas } from '../../api/client'
import { LanguageStore } from '../../i18n/language'
import { renderApp } from '../../testing/app'
import { MemoryStorage } from '../../testing/auth'

const gible: Schemas['LivePokemon'] = {
  dex: 443,
  formId: 'gible',
  nameEn: 'Gible',
  namePt: null,
  types: ['dragon', 'ground'],
  sprite: 'pm443',
  spriteShiny: null,
  spriteGigantamax: null,
}
const litwick = { ...gible, dex: 607, formId: 'litwick', nameEn: 'Litwick', types: ['ghost'] }
const egg = { egg: 'TenKm', pokemon: gible, perfectCp: 635 }
const tasks = [
  {
    id: 'raids',
    taskEn: 'Win 3 raids',
    taskPt: 'Vence 3 reides',
    rewards: [
      { pokemon: gible, perfectCp: 477 },
      { pokemon: litwick, perfectCp: null },
    ],
  },
]

function mockFeeds(eggs: () => Response, research: unknown[] = tasks) {
  vi.stubGlobal('fetch', async (request: Request) => {
    const { pathname } = new URL(request.url)
    if (pathname === '/eggs') return eggs()
    if (pathname === '/research') return Response.json(research)
    if (pathname === '/freshness') {
      const fresh = { lastUpdatedAt: null, daysSinceUpdate: null, outOfDate: false, limitDays: 9 }
      return Response.json({ gameData: fresh, liveData: fresh })
    }
    return new Response(null, { status: 404 })
  })
}

afterEach(() => vi.unstubAllGlobals())

it('shows each form once per pool and distinguishes normal and Adventure Sync eggs', async () => {
  mockFeeds(() =>
    Response.json([egg, egg, { ...egg, egg: 'AdventureSyncTenKm', pokemon: litwick }]),
  )
  renderApp('/eggs')
  const pool = within(screen.getByRole('region', { name: 'Eggs' }))
  const linkedGible = await pool.findByRole('link', { name: /Gible/ })
  expect(linkedGible).toHaveTextContent('DragonGround100% CP 635')
  expect(pool.getByRole('button', { name: '10 km', pressed: true })).toBeVisible()
  expect(pool.getByRole('status')).toHaveTextContent('1 Pokémon can hatch')
  await userEvent.click(pool.getByRole('button', { name: 'Adventure Sync · 10 km' }))
  expect(pool.getByRole('link', { name: /Litwick/ })).toBeVisible()
  expect(pool.queryByRole('link', { name: /Gible/ })).toBeNull()
  await userEvent.click(pool.getByRole('button', { name: '2 km' }))
  expect(pool.getByRole('status')).toHaveTextContent('No Pokémon listed for this egg pool')
})

it('localizes Field Research, shows every reward and keeps a missing CP distinct', async () => {
  mockFeeds(() => Response.json([]))
  renderApp('/eggs', { languages: new LanguageStore(new MemoryStorage(), ['pt-PT']) })
  const research = within(screen.getByRole('region', { name: 'Pesquisa de campo' }))
  expect(await research.findByRole('heading', { name: 'Vence 3 reides' })).toBeVisible()
  expect(research.getByRole('link', { name: 'Gible 100% PC 477' })).toHaveAttribute(
    'href',
    '/pokedex/443?version=gible',
  )
  expect(research.getByRole('link', { name: 'Litwick PC a 100% indisponível' })).toHaveAttribute(
    'href',
    '/pokedex/607?version=litwick',
  )
  expect(research.getByText(/nível 15/)).toBeVisible()
  expect(screen.getByText('Sem ovos atuais na lista.')).toBeVisible()
})

it('retries an unavailable egg feed without hiding the research section', async () => {
  let failed = true
  mockFeeds(() => (failed ? new Response(null, { status: 503 }) : Response.json([egg])))
  renderApp('/eggs')
  expect(await screen.findByRole('heading', { name: 'Win 3 raids' })).toBeVisible()
  const retry = await screen.findByRole('button', { name: 'Try again' })
  failed = false
  await userEvent.click(retry)
  expect(await screen.findByText('100% CP 635')).toBeVisible()
})
