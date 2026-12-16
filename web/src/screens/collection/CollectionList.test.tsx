import { fireEvent, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, expect, it, vi } from 'vitest'
import type { Schemas } from '../../api/client'
import { renderApp } from '../../testing/app'
import { ash } from '../../testing/auth'
import { samplePokedex } from '../../testing/pokedex'
import { garchompPage } from '../../testing/pokemonPage'

const wait = { timeout: 8000 }
const id = '8a300400-be07-41ac-a614-ec8bc2be7955'
const garchomp: Schemas['CollectionCopy'] = {
  id,
  dex: 445,
  formId: 'garchomp',
  nameEn: 'Garchomp',
  namePt: null,
  sprite: null,
  spriteShiny: null,
  cp: 3370,
  level: 40,
  attackIv: 15,
  defenseIv: 15,
  staminaIv: 15,
  alignment: 'Normal',
  isShiny: true,
  isLucky: true,
  megaReady: true,
  nickname: 'Sandstorm',
  caughtOn: '2026-10-28',
  moves: [
    { nameEn: 'Mud Shot', namePt: null },
    { nameEn: 'Earth Power', namePt: null },
  ],
  leagues: [{ league: 'Master', rank: 1, level: 50, cp: 4479, formEn: 'Garchomp', formPt: null }],
  raid: { type: 'ground', percent: 87.5, megaEn: 'Garchomp (Mega)', megaPt: null },
}

const shadowGible: Schemas['CollectionCopy'] = {
  ...garchomp,
  id: '8a300400-be07-41ac-a614-ec8bc2be7956',
  dex: 443,
  formId: 'gible',
  nameEn: 'Gible',
  alignment: 'Shadow',
  isShiny: false,
  isLucky: false,
  megaReady: false,
  nickname: null,
  caughtOn: null,
  leagues: [],
  raid: null,
}

const fresh = { outOfDate: false, lastUpdatedAt: null, daysSinceUpdate: null, limitDays: 3 }

function commonResponse(path: string): Response {
  if (path === '/freshness') return Response.json({ gameData: fresh, liveData: fresh })
  if (path === '/pokedex') return Response.json(samplePokedex)
  if (path === '/pokedex/445') return Response.json(garchompPage)
  return new Response(null, { status: 404 })
}

afterEach(() => vi.unstubAllGlobals())

it('shows saved copies, sends filters and rank sort, and links to the exact Pokémon copy', async () => {
  const fetcher = vi.fn(async (request: Request) => {
    const url = new URL(request.url)
    if (url.pathname === '/collection/imports/latest') {
      return Response.json({
        id,
        uploadedAt: '2026-10-28T12:00:00Z',
        status: 'Done',
        importedCount: 100,
      })
    }
    if (url.pathname === '/collection') {
      const q = url.searchParams.get('q')
      const matches = q === 'missing' ? 0 : 100
      return Response.json({
        total: 100,
        matches,
        page: Number(url.searchParams.get('page')),
        pageSize: 50,
        copies: matches === 0 ? [] : [garchomp, shadowGible],
      })
    }
    return commonResponse(url.pathname)
  })
  vi.stubGlobal('fetch', fetcher)
  const { viewport } = renderApp('/collection', { user: ash })
  const user = userEvent.setup()
  let list = await screen.findByRole('region', { name: 'Saved Pokémon' }, wait)
  const copy = await within(list).findByRole('link', { name: 'Garchomp' }, wait)
  expect(copy).toHaveAttribute('href', `/pokedex/445?version=garchomp&copy=${id}`)
  expect(within(list).getByText('ML #1')).toBeVisible()
  expect(within(list).getByText('Ground 87.5%')).toBeVisible()
  expect(within(list).getByText('as Garchomp (Mega)')).toBeVisible()
  expect(screen.getByRole('link', { name: 'Upload new export' })).toBeVisible()
  expect(screen.getByRole('link', { name: 'Import report' })).toBeVisible()
  viewport.resize('desktop')
  const table = screen.getByRole('table', { name: 'Saved Pokémon' })
  expect(within(table).getByRole('columnheader', { name: 'Raid score' })).toBeVisible()
  expect(within(table).getByRole('rowheader', { name: /Garchomp/ })).toBeVisible()
  const unrated = within(table).getByRole('row', { name: /Gible/ })
  expect(within(unrated).getByRole('link', { name: 'Gible' })).toHaveAttribute(
    'href',
    `/pokedex/443?version=gible_shadow&copy=${shadowGible.id}`,
  )
  expect(within(unrated).getAllByText('—')).toHaveLength(5)
  viewport.resize('phone')
  list = screen.getByRole('region', { name: 'Saved Pokémon' })
  await user.click(within(list).getByRole('button', { name: 'Next' }))
  expect(await within(list).findByText('Page 2', undefined, wait)).toBeVisible()
  await user.click(within(list).getByRole('button', { name: 'Previous' }))
  expect(await within(list).findByText('Page 1', undefined, wait)).toBeVisible()
  await user.selectOptions(within(list).getByLabelText('Sort by'), 'rank')
  const shiny = within(list).getByRole('button', { name: 'Shiny' })
  await user.click(shiny)
  expect(shiny).toHaveAttribute('aria-pressed', 'true')
  fireEvent.change(within(list).getByRole('searchbox'), { target: { value: 'missing' } })
  expect(
    await within(list).findByText('No Pokémon match this search.', undefined, wait),
  ).toBeVisible()
  const calls = fetcher.mock.calls.map(([request]) => new URL(request.url))
  expect(
    calls.some(
      (url) =>
        url.pathname === '/collection' &&
        url.searchParams.get('q') === 'missing' &&
        url.searchParams.get('sort') === 'rank' &&
        url.searchParams.get('shiny') === 'true',
    ),
  ).toBe(true)
}, 20000)

it('opens private copy details alongside the ordinary Pokémon page', async () => {
  let unavailable = true
  vi.stubGlobal('fetch', async (request: Request) => {
    const path = new URL(request.url).pathname
    if (path === `/collection/${id}`) {
      return unavailable ? Response.json({}, { status: 404 }) : Response.json(garchomp)
    }
    return commonResponse(path)
  })
  renderApp(`/pokedex/445?version=garchomp&copy=${id}`, { user: ash })
  const retry = await screen.findByRole('button', { name: 'Try again' }, wait)
  unavailable = false
  await userEvent.setup().click(retry)
  expect(await screen.findByRole('heading', { name: 'Your Pokémon' }, wait)).toBeVisible()
  expect(screen.getByText('ML rank 1 as Garchomp, level 50, CP 4479')).toBeVisible()
  expect(screen.getByText('Mud Shot · Earth Power')).toBeVisible()
}, 15000)

it('keeps the public Pokémon page usable when a signed-out visitor opens a saved-copy link', async () => {
  const fetcher = vi.fn(async (request: Request) => commonResponse(new URL(request.url).pathname))
  vi.stubGlobal('fetch', fetcher)
  renderApp(`/pokedex/445?copy=${id}`)

  expect(await screen.findByRole('heading', { name: 'Garchomp', level: 1 }, wait)).toBeVisible()
  expect(screen.queryByRole('heading', { name: 'Your Pokémon' })).not.toBeInTheDocument()
  expect(
    fetcher.mock.calls.some(([request]) =>
      new URL(request.url).pathname.startsWith('/collection/'),
    ),
  ).toBe(false)
}, 15000)
