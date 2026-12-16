import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { Schemas } from '../../api/client'
import { LanguageStore } from '../../i18n/language'
import { renderApp } from '../../testing/app'
import { MemoryStorage } from '../../testing/auth'

const pokemon: Schemas['LivePokemon'] = {
  dex: 443,
  formId: 'gible',
  nameEn: 'Gible',
  namePt: null,
  types: ['dragon', 'ground'],
  sprite: 'pm443',
  spriteShiny: null,
  spriteGigantamax: 'pm443.gmax',
}
const schedule = { startsAt: '2020-01-01T10:00:00Z', endsAt: null }
const raid = {
  id: 'raid',
  pokemon,
  schedule,
  tier: 'ThreeStar',
  isShadow: true,
  shinyAvailable: true,
}
const max = { pokemon, schedule, stars: 6, isGigantamax: true, shinyAvailable: false }
const egg = { egg: 'TenKm', pokemon }
const task = { taskEn: 'Win 3 raids', taskPt: 'Vence 3 reides', rewards: [{ pokemon }] }

function feeds(overrides: Record<string, () => Response> = {}) {
  const fresh = { lastUpdatedAt: null, daysSinceUpdate: null, outOfDate: false, limitDays: 9 }
  const values: Record<string, unknown> = {
    '/freshness': { gameData: fresh, liveData: fresh },
    '/raids': {
      now: [raid],
      next: [{ ...raid, id: 'future', pokemon: { ...pokemon, nameEn: 'Future boss' } }],
    },
    '/max-battles': {
      now: [0, 1, 2, 3].map((i) => ({ ...max, id: String(i), stars: 6 - i })),
      next: [],
    },
    '/events': [],
    '/eggs': [
      egg,
      egg,
      { ...egg, pokemon: { ...pokemon, formId: 'bagon' } },
      { ...egg, egg: 'TwoKm', pokemon: { ...pokemon, formId: 'pichu' } },
    ],
    '/research': [task],
    '/health': { status: 'Healthy', version: 'test', checks: { database: 'Healthy' } },
  }
  vi.stubGlobal('fetch', (request: Request) => {
    const { pathname } = new URL(request.url)
    return Promise.resolve(
      overrides[pathname]?.() ??
        (pathname in values
          ? Response.json(values[pathname])
          : new Response(null, { status: 404 })),
    )
  })
}
afterEach(() => vi.unstubAllGlobals())

describe('Today', () => {
  it('shows current bosses, their markers and links, and expands the Max rotation', async () => {
    feeds()
    renderApp('/')
    const raids = within(screen.getByRole('region', { name: 'Raids now' }))
    const tile = await raids.findByRole('link', { name: /Gible/ })
    expect(tile).toHaveAttribute('href', '/battle/raids/gible_shadow?rotation=raid')
    expect(tile).toHaveTextContent('3★')
    expect(tile).toHaveTextContent('Shadow')
    expect(raids.getByRole('img', { name: 'Shiny available' })).toBeInTheDocument()
    expect(screen.queryByText('Future boss')).toBeNull()
    const battles = within(screen.getByRole('region', { name: 'Max Battles' }))
    expect(battles.getAllByRole('link')).toHaveLength(3)
    await userEvent.click(battles.getByRole('button', { name: 'All Max Battles' }))
    expect(battles.getAllByRole('link')).toHaveLength(4)
    expect(battles.getAllByRole('link')[0]).toHaveAttribute('href', '/pokedex/443?version=gible')
    expect(battles.getAllByRole('link')[0]?.querySelector('img')).toHaveAttribute(
      'src',
      '/sprites/pm443.gmax.webp',
    )
    await userEvent.click(battles.getByRole('button', { name: 'Show fewer' }))
    expect(battles.getAllByRole('link')).toHaveLength(3)
    expect(screen.getByText('Gible and 1 more')).toBeVisible()
    expect(screen.getByText('Encounter: Gible')).toBeVisible()
  })

  it('shows live, ended and upcoming windows correctly in Portuguese, including an unknown end', async () => {
    const now = Date.now()
    const at = (delta: number) => new Date(now + delta * 60_000).toISOString()
    const event = (id: string, start: number, end: number | null) => ({
      id,
      nameEn: id,
      namePt: null,
      summaryEn: null,
      summaryPt: null,
      pokemon: [],
      bonuses: [],
      schedule: { startsAt: at(start), endsAt: end === null ? null : at(end) },
    })
    feeds({
      '/events': () =>
        Response.json([
          event('Ended', -10, -1),
          event('Previous day', -2 * 1440, null),
          {
            ...event('Live', -10, 32),
            namePt: 'Evento atual',
            bonuses: [{ textEn: 'Candy', textPt: 'Doces' }],
          },
          event('Unknown end', 0, null),
          event('Next', 60, 90),
          event('Second', 90, null),
          event('Third', 120, null),
          event('Fourth', 180, null),
        ]),
    })
    renderApp('/', { languages: new LanguageStore(new MemoryStorage(), ['pt-PT']) })
    const events = within(screen.getByRole('region', { name: 'Eventos' }))
    expect(await events.findByRole('link', { name: /Evento atual/ })).toHaveTextContent(
      'Faltam 32 minutos',
    )
    expect(events.getByText('Doces')).toBeVisible()
    expect(events.getByRole('link', { name: /Unknown end/ })).toHaveAttribute(
      'href',
      '/calendar/Unknown end',
    )
    expect(events.getByText('Next')).toBeVisible()
    for (const hidden of ['Ended', 'Previous day', 'Fourth'])
      expect(events.queryByText(hidden)).toBeNull()
    expect(screen.getByText('Vence 3 reides')).toBeVisible()
  })

  it('can retry one feed while other sections remain available', async () => {
    let failed = true
    feeds({
      '/raids': () =>
        failed
          ? Response.json({ title: 'Unavailable' }, { status: 503 })
          : Response.json({ now: [], next: [] }),
    })
    renderApp('/')
    const raids = within(screen.getByRole('region', { name: 'Raids now' }))
    expect(await raids.findByText('Couldn’t load this feed.')).toBeVisible()
    expect(screen.getByText('Win 3 raids')).toBeVisible()
    failed = false
    await userEvent.click(raids.getByRole('button', { name: 'Try again' }))
    expect(await raids.findByText('No current raid bosses listed.')).toBeVisible()
  })
})
