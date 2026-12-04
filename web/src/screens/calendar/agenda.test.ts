import { expect, it } from 'vitest'
import type { Schemas } from '../../api/client'
import { calendarDays } from './agenda'

const now = new Date(2026, 11, 4, 12)
function event(
  id: string,
  startDay: number,
  endDay: number | null,
  kind: Schemas['EventKind'] = 'Special',
): Schemas['LiveCalendarEvent'] {
  const at = (day: number) => new Date(2026, 11, day, 9).toISOString()
  return {
    id,
    kind,
    nameEn: id,
    namePt: null,
    summaryEn: null,
    summaryPt: null,
    bonuses: [],
    moves: [],
    pokemon: [],
    schedule: { startsAt: at(startDay), endsAt: endDay === null ? null : at(endDay) },
  }
}

it('groups live entries and future starts and endings by local day with an exclusive window', () => {
  const events = [
    event('future', 5, 6),
    event('live', 3, 5),
    event('unknown', 4, null),
    event('outside', 35, null),
    event('old', 3, null),
    event('ended', 2, 4),
  ]
  const days = calendarDays(now, 'all', events, [])
  expect([...days.keys()]).toEqual([
    'now',
    new Date(2026, 11, 5).toDateString(),
    new Date(2026, 11, 6).toDateString(),
  ])
  expect([...days.values()].map((rows) => rows.map((r) => r.key))).toEqual([
    ['events:event:live', 'events:event:unknown'],
    ['events:event:future', 'events:event:live:end'],
    ['events:event:future:end'],
  ])
})

it('classifies event kinds for each filter', () => {
  const kinds: Schemas['EventKind'][] = [
    'SpotlightHour',
    'RaidDay',
    'RaidHour',
    'CommunityDay',
    'MaxBattle',
    'Season',
    'Special',
  ]
  const events = kinds.map((k) => event(k, 4, null, k))
  for (const [filter, expected] of [
    ['raids', ['RaidDay', 'RaidHour']],
    ['max', ['MaxBattle']],
    ['events', ['SpotlightHour', 'CommunityDay', 'Season', 'Special']],
  ] as const) {
    expect(
      calendarDays(now, filter, events, [])
        .get('now')
        ?.map((row) => 'event' in row.entry && row.entry.event.kind),
    ).toEqual(expected)
  }
})
