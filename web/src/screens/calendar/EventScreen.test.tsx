import { screen, within } from '@testing-library/react'
import { afterEach, expect, it, vi } from 'vitest'
import type { Schemas } from '../../api/client'
import { admin, renderApp } from '../../testing/app'

const pokemon: Schemas['LivePokemon'] = {
  dex: 443,
  formId: 'gible',
  nameEn: 'Gible',
  namePt: null,
  types: ['dragon', 'ground'],
  sprite: null,
  spriteShiny: null,
  spriteGigantamax: null,
}

afterEach(() => vi.unstubAllGlobals())

it('shows the event, exclusive move, research and the signed-in player’s evolving copy', async () => {
  const startsAt = new Date(Date.now() - 3_600_000).toISOString()
  const endsAt = new Date(Date.now() + 3_600_000).toISOString()
  const data = {
    event: {
      id: 'gible-day',
      kind: 'CommunityDay',
      nameEn: 'Gible Community Day',
      schedule: { startsAt, endsAt },
      pokemon: [{ pokemon, shiny: true }],
      moves: [
        { pokemon, moveId: 'EARTH_POWER', nameEn: 'Earth Power', howEn: 'Evolve during the event' },
      ],
      bonuses: [{ textEn: '3× catch Stardust' }],
    },
    catchCp: [{ pokemon, wildMax: 954, weatherBoostedMax: 1033 }],
    moveStats: [
      {
        formId: 'gible',
        moveId: 'EARTH_POWER',
        raidPower: 100,
        raidDurationMs: 3500,
        raidEnergyDelta: -50,
        pvpPower: 90,
        pvpEnergyDelta: -50,
        raidRank: 12,
      },
    ],
    research: [
      { id: 'research', taskEn: 'Catch 15 Gible', rewards: [{ pokemon, perfectCp: 477 }] },
    ],
  }
  vi.stubGlobal('fetch', (request: Request) => {
    const { pathname } = new URL(request.url)
    if (pathname === '/events/gible-day') return Promise.resolve(Response.json(data))
    if (pathname === '/events/gible-day/copies') {
      return Promise.resolve(
        Response.json([
          {
            id: 'mine',
            pokemon,
            cp: 451,
            attackIv: 0,
            defenseIv: 15,
            staminaIv: 14,
            advice: 'Evolve',
            evolveTo: { ...pokemon, nameEn: 'Garchomp' },
            matchesPvpKeeper: true,
          },
        ]),
      )
    }
    return Promise.resolve(new Response(null, { status: 404 }))
  })
  renderApp('/calendar/gible-day', { user: admin })
  expect(await screen.findByRole('heading', { name: 'Gible Community Day' })).toBeVisible()
  expect(screen.getByText('Live now')).toBeVisible()
  expect(screen.getByRole('link', { name: 'Earth Power' })).toHaveAttribute(
    'href',
    '/pokedex/moves/earth-power',
  )
  expect(screen.getByText(/1,033/)).toBeVisible()
  expect(screen.getByText('Catch 15 Gible')).toBeVisible()
  const row = (await screen.findByText('451 CP · 0/15/14')).closest('li')!
  expect(within(row).getByText('Evolve')).toBeVisible()
  expect(row).toHaveTextContent('Garchomp')
})

it('shows a missing event as a specific empty state', async () => {
  vi.stubGlobal('fetch', () => Promise.resolve(new Response(null, { status: 404 })))
  renderApp('/calendar/missing')
  expect(await screen.findByText('Event not found.')).toBeVisible()
})
