import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, expect, it, vi } from 'vitest'
import { LanguageStore } from '../../i18n/language'
import { renderApp } from '../../testing/app'
import { MemoryStorage } from '../../testing/auth'

afterEach(() => vi.unstubAllGlobals())

it('keeps rotations visible during a feed failure and retries localized event details', async () => {
  const startsAt = new Date(Date.now() - 300000).toISOString()
  const endsAt = new Date(Date.now() + 3600000).toISOString()
  const schedule = { startsAt, endsAt }
  const pokemon = { dex: 443, formId: 'gible', nameEn: 'Gible', namePt: null, sprite: 'pm443' }
  const boss = { id: 'boss', pokemon, schedule }
  let fail = true
  const responses: Record<string, unknown> = {
    '/events': [
      {
        id: 'hour',
        nameEn: 'Raid Hour',
        namePt: 'Hora especial',
        kind: 'RaidHour',
        schedule,
        pokemon: [{ pokemon }],
        bonuses: [{ textEn: 'Bonus', textPt: 'Bónus' }],
        moves: [{ pokemon, nameEn: 'Earth Power', namePt: 'Poder da Terra' }],
      },
    ],
    '/raids': { now: [{ ...boss, isShadow: true, tier: 'FiveStar' }], next: [] },
    '/max-battles': {
      now: [],
      next: [
        { ...boss, stars: 6, isGigantamax: true, schedule: { startsAt: endsAt, endsAt: null } },
      ],
    },
  }
  vi.stubGlobal('fetch', async (request: Request) => {
    const path = new URL(request.url).pathname
    if (path === '/events' && fail) return new Response(null, { status: 503 })
    return path in responses ? Response.json(responses[path]) : new Response(null, { status: 404 })
  })
  renderApp('/calendar', { languages: new LanguageStore(new MemoryStorage(), ['pt-PT']) })
  const retry = await screen.findByRole('button', { name: 'Tentar de novo' })
  expect(screen.getByRole('link', { name: /Sombroso/ })).toHaveAttribute(
    'href',
    '/battle/raids/gible_shadow?rotation=boss',
  )
  expect(screen.getByRole('link', { name: /6★/ })).toHaveAttribute(
    'href',
    '/pokedex/443?version=gible',
  )
  fail = false
  await userEvent.click(retry)
  const link = await screen.findByRole('link', { name: /Hora especial/ })
  expect(link).toHaveTextContent('Bónus · Gible · Poder da Terra')
})
