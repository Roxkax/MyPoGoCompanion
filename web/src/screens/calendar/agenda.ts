import type { Schemas } from '../../api/client'

export const filters = ['all', 'raids', 'max', 'events'] as const
export type Filter = (typeof filters)[number]
type Boss = Schemas['LiveRaidBoss'] | Schemas['LiveMaxBoss']
type Entry = { event: Schemas['LiveCalendarEvent'] } | { boss: Boss }
export type Row = {
  key: string
  entry: Entry
  time: Date
  end: Date | null
  live: boolean
  ending: boolean
}

export function calendarDays(
  now: Date,
  filter: Filter,
  events: Schemas['LiveCalendarEvent'][],
  bosses: Boss[],
) {
  const limit = new Date(now)
  limit.setHours(0, 0, 0, 0)
  limit.setDate(limit.getDate() + 31)
  const rows: Row[] = []

  function add(entry: Entry, category: Filter) {
    if (filter !== 'all' && filter !== category) return
    const item = 'event' in entry ? entry.event : entry.boss
    const start = new Date(item.schedule.startsAt)
    const end = item.schedule.endsAt ? new Date(item.schedule.endsAt) : null
    if (start >= limit || (end && end <= now)) return
    if ('event' in entry && !end && start < now && start.toDateString() !== now.toDateString())
      return

    const key = category + ':' + ('event' in entry ? 'event:' : 'boss:') + item.id
    rows.push({ key, entry, time: start, end, live: start <= now, ending: false })
    if ('event' in entry && end && end < limit && start.toDateString() !== end.toDateString()) {
      rows.push({ key: key + ':end', entry, time: end, end: null, live: false, ending: true })
    }
  }

  for (const event of events) {
    const category =
      event.kind === 'RaidHour' || event.kind === 'RaidDay'
        ? 'raids'
        : event.kind === 'MaxBattle'
          ? 'max'
          : 'events'
    add({ event }, category)
  }
  for (const boss of bosses) add({ boss }, 'tier' in boss ? 'raids' : 'max')

  const days = new Map<string, Row[]>()
  for (const row of rows.sort((a, b) => Number(b.live) - Number(a.live) || +a.time - +b.time)) {
    const day = row.live ? 'now' : row.time.toDateString()
    if (!days.has(day)) days.set(day, [])
    days.get(day)!.push(row)
  }
  return days
}
