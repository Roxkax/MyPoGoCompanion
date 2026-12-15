import { fireEvent, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, expect, it, vi } from 'vitest'
import { currentAddress, renderApp } from '../../testing/app'
import { ash } from '../../testing/auth'
import type { ImportReport } from './imports'

const fresh = { outOfDate: false, lastUpdatedAt: null, daysSinceUpdate: null, limitDays: 3 }
const id = 'b3b84d81-c9e8-4483-9dd8-44039f437e92'
const queued: ImportReport = {
  id,
  status: 'Queued',
  uploadedAt: '2026-11-12T10:15:00Z',
  rowCount: 0,
  importedCount: 0,
  unrecognisedCount: 0,
  error: null,
  unrecognisedRows: [],
}
const report: ImportReport = {
  ...queued,
  status: 'Done',
  rowCount: 2,
  importedCount: 1,
  unrecognisedCount: 1,
  unrecognisedRows: [{ row: 2, name: 'Vulpix', form: 'New form', cp: 1002, reason: 'UnknownForm' }],
}

afterEach(() => vi.unstubAllGlobals())

it('opens the upload from Collection, polls and shows the row report', async () => {
  const send = vi.fn(async (request: Request) => {
    const path = new URL(request.url).pathname
    if (path === '/freshness') return Response.json({ gameData: fresh, liveData: fresh })
    if (path === '/collection/imports/latest')
      return Response.json({ status: 404 }, { status: 404 })
    if (path === '/collection/imports') return Response.json(queued, { status: 202 })
    if (path === `/collection/imports/${id}`) return Response.json(report)
    return new Response(null, { status: 404 })
  })
  vi.stubGlobal('fetch', send)
  const user = userEvent.setup()
  renderApp('/collection', { user: ash })

  await user.click(
    await screen.findByRole('link', { name: 'Upload Poke Genie CSV' }, { timeout: 5000 }),
  )
  const submit = await screen.findByRole('button', { name: 'Import collection' })
  expect(submit).toBeDisabled()
  await user.upload(
    screen.getByLabelText('Poke Genie CSV file'),
    new File(['test'], 'synthetic.csv', { type: 'text/csv' }),
  )
  fireEvent.submit(submit.closest('form')!)

  await waitFor(() => expect(currentAddress()).toBe(`/collection/imports/${id}`))
  expect(await screen.findByRole('heading', { name: 'Import complete' })).toBeVisible()
  expect(screen.getByText('1 Pokémon imported')).toBeVisible()
  expect(screen.getByText(/This form could not be matched/)).toBeVisible()
  const upload = send.mock.calls.find(([request]) => request.method === 'POST')?.[0]
  expect(upload?.headers.get('Content-Type')).toBe('text/csv')
  expect(upload?.headers.get('Authorization')).toMatch(/^Bearer /)
})

it('keeps the chosen file after the server rejects it', async () => {
  vi.stubGlobal('fetch', async (request: Request) =>
    request.method === 'POST' && new URL(request.url).pathname === '/collection/imports'
      ? Response.json({}, { status: 400 })
      : new Response(null, { status: 404 }),
  )
  const user = userEvent.setup()
  renderApp('/collection/upload', { user: ash })

  const input = screen.getByLabelText<HTMLInputElement>('Poke Genie CSV file')
  await user.upload(input, new File(['bad data'], 'bad.csv'))
  fireEvent.submit(input.closest('form')!)

  expect(await screen.findByRole('alert')).toHaveTextContent('Choose a valid UTF-8 Poke Genie CSV')
  expect(input.files?.[0]?.name).toBe('bad.csv')
  expect(screen.getByRole('button', { name: 'Import collection' })).toBeEnabled()
})

it('opens a partial report from Collection and retries only through its scoped upload', async () => {
  const recoveredId = 'b3b84d81-c9e8-4483-9dd8-44039f437e93'
  const send = vi.fn(async (request: Request) => {
    const path = new URL(request.url).pathname
    if (path === '/freshness') return Response.json({ gameData: fresh, liveData: fresh })
    if (path === '/collection/imports/latest' || path === `/collection/imports/${id}`)
      return Response.json(report)
    if (path === `/collection/imports/${id}/retry`)
      return Response.json({ ...queued, id: recoveredId, retryOfId: id }, { status: 202 })
    if (path === `/collection/imports/${recoveredId}`)
      return Response.json({
        ...report,
        id: recoveredId,
        retryOfId: id,
        importedCount: 2,
        unrecognisedCount: 0,
        unrecognisedRows: [],
      })
    return new Response(null, { status: 404 })
  })
  vi.stubGlobal('fetch', send)
  const user = userEvent.setup()
  renderApp('/collection', { user: ash })

  await user.click(await screen.findByRole('link', { name: 'Import report' }))
  expect(await screen.findByText('1 Pokémon imported')).toBeVisible()
  expect(screen.getByText(/original, unchanged Poke Genie CSV/)).toBeVisible()
  const retry = screen.getByRole('button', { name: 'Retry skipped rows' })
  expect(retry).toBeDisabled()
  await user.upload(
    screen.getByLabelText('Poke Genie CSV file'),
    new File(['synthetic'], 'original.csv'),
  )
  fireEvent.submit(retry.closest('form')!)

  await waitFor(() => expect(currentAddress()).toBe(`/collection/imports/${recoveredId}`))
  expect(await screen.findByText('2 Pokémon imported')).toBeVisible()
  expect(screen.getByRole('link', { name: 'Previous import report' })).toHaveAttribute(
    'href',
    `/collection/imports/${id}`,
  )
  expect(screen.queryByRole('button', { name: 'Retry skipped rows' })).not.toBeInTheDocument()
  expect(
    send.mock.calls
      .filter(([request]) => request.method === 'POST')
      .map(([request]) => new URL(request.url).pathname),
  ).toEqual([`/collection/imports/${id}/retry`])
})

it('explains a rejected recovery file and links back to the original partial report', async () => {
  const rejectedId = 'b3b84d81-c9e8-4483-9dd8-44039f437e94'
  vi.stubGlobal('fetch', async (request: Request) => {
    const path = new URL(request.url).pathname
    if (path === `/collection/imports/${rejectedId}`)
      return Response.json({
        ...queued,
        id: rejectedId,
        retryOfId: id,
        status: 'Failed',
        error: 'sourceMismatch',
      })
    return new Response(null, { status: 404 })
  })
  renderApp(`/collection/imports/${rejectedId}`, { user: ash })

  expect(await screen.findByRole('alert')).toHaveTextContent('Choose the original, unchanged CSV')
  expect(screen.getByRole('link', { name: 'Previous import report' })).toHaveAttribute(
    'href',
    `/collection/imports/${id}`,
  )
  expect(screen.queryByRole('link', { name: 'Upload Poke Genie CSV' })).not.toBeInTheDocument()
})
