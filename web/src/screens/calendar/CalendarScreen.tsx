import { useEffect, useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import { useTranslation } from 'react-i18next'
import { $api } from '../../api/client'
import { useCurrentLanguage, useFormats } from '../../i18n/languageContext'
import { Pill } from '../../ui/Pill'
import { SegmentedSwitch } from '../../ui/SegmentedSwitch'
import { SpriteBox } from '../../ui/SpriteBox'
import { pictureSources } from '../../ui/sprites'
import { calendarDays, filters, type Row } from './agenda'
import '../../styles/calendar.css'

function CalendarRow({ row }: { row: Row }) {
  const { t } = useTranslation()
  const formats = useFormats()
  const portuguese = useCurrentLanguage() === 'pt-PT'
  const local = (en: string, pt: string | null) => (portuguese && pt) || en
  const { entry, time, end, live, ending } = row
  let title, kind, to
  let notes: string[] = []
  let pictures
  let gigantamax = false
  if ('event' in entry) {
    const event = entry.event
    title = local(event.nameEn, event.namePt)
    kind = t(ending ? 'calendar.ends' : `calendar.${event.kind}`)
    to = '/calendar/' + event.id
    pictures = event.pokemon.map(({ pokemon }) => pokemon)
    if (!ending) {
      notes = [
        ...event.bonuses.map((b) => local(b.textEn, b.textPt)),
        ...event.moves.map(
          (m) => local(m.pokemon.nameEn, m.pokemon.namePt) + ' · ' + local(m.nameEn, m.namePt),
        ),
      ]
    }
  } else {
    const boss = entry.boss
    const pokemon = boss.pokemon
    title = local(pokemon.nameEn, pokemon.namePt)
    pictures = [pokemon]
    if ('tier' in boss) {
      kind = t('calendar.raids') + ' · ' + t(`today.tiers.${boss.tier}`)
      if (boss.isShadow) kind += ' · ' + t('versions.shadow')
      to = '/battle/raids/' + encodeURIComponent(pokemon.formId + (boss.isShadow ? '_shadow' : ''))
    } else {
      gigantamax = boss.isGigantamax
      kind = boss.stars + '★ ' + t(gigantamax ? 'versions.gmax' : 'versions.dynamax')
      to = '/pokedex/' + pokemon.dex + '?version=' + encodeURIComponent(pokemon.formId)
    }
  }
  let timing = formats.time(time)
  if (live) timing = end ? t('design.endsAt', { when: formats.dayTime(end) }) : ''
  else if (end) {
    const sameDay = time.toDateString() === end.toDateString()
    timing += '–' + (sameDay ? formats.time(end) : formats.dayTime(end))
  }
  return (
    <Link to={to} className="calendar-row">
      <span className="calendar-time">
        {live && (
          <Pill tone="live" dot>
            {t('design.liveNow')}
          </Pill>
        )}
        {timing}
      </span>
      <span className="calendar-body">
        <small>{kind}</small>
        <strong>{title}</strong>
        {notes.length > 0 && <span className="calendar-notes">{notes.join(' · ')}</span>}
      </span>
      <span className="calendar-pictures">
        {pictures.slice(0, 3).map((pokemon, i) => (
          <SpriteBox
            key={i}
            src={pictureSources(pokemon, { gigantamax })}
            size={36}
            alt={local(pokemon.nameEn, pokemon.namePt)}
          />
        ))}
      </span>
      <span aria-hidden="true">›</span>
    </Link>
  )
}

const refresh = { staleTime: 60_000, refetchInterval: 60_000 }

export function CalendarScreen() {
  const { t } = useTranslation()
  const formats = useFormats()
  const [params, setParams] = useSearchParams()
  const filter = filters.find((f) => f === params.get('filter')) ?? 'all'
  const [now, setNow] = useState(() => new Date())
  useEffect(() => {
    const timer = window.setInterval(() => setNow(new Date()), 60_000)
    return () => window.clearInterval(timer)
  }, [])
  const timeZone = Intl.DateTimeFormat().resolvedOptions().timeZone
  const date = [
    now.getFullYear(),
    String(now.getMonth() + 1).padStart(2, '0'),
    String(now.getDate()).padStart(2, '0'),
  ].join('-')
  const query = { params: { query: { timeZone } } }
  const events = $api.useQuery(
    'get',
    '/events',
    { params: { query: { timeZone, date, days: 31 } } },
    refresh,
  )
  const raids = $api.useQuery('get', '/raids', query, refresh)
  const max = $api.useQuery('get', '/max-battles', query, refresh)
  const feeds = [
    events,
    ...(filter === 'all' || filter === 'raids' ? [raids] : []),
    ...(filter === 'all' || filter === 'max' ? [max] : []),
  ]
  const failed = feeds.filter((feed) => feed.isError)
  const loading = feeds.some((feed) => feed.isPending)
  const bosses = [
    ...(raids.data?.now ?? []),
    ...(raids.data?.next ?? []),
    ...(max.data?.now ?? []),
    ...(max.data?.next ?? []),
  ]
  const days = calendarDays(now, filter, events.data ?? [], bosses)
  return (
    <div className="calendar-agenda">
      <SegmentedSwitch
        label={t('calendar.filter')}
        value={filter}
        options={filters.map((value) => ({ value, label: t(`calendar.${value}`) }))}
        onChange={(value) => {
          const next = new URLSearchParams(params)
          if (value === 'all') next.delete('filter')
          else next.set('filter', value)
          setParams(next)
        }}
      />
      {failed.length > 0 && (
        <p role="status">
          {t('today.unavailable')}{' '}
          <button onClick={() => failed.forEach((feed) => void feed.refetch())}>
            {t('apiStatus.tryAgain')}
          </button>
        </p>
      )}
      {loading && <p role="status">{t('today.loading')}</p>}
      {!days.size && !loading && !failed.length && <p>{t('calendar.empty')}</p>}
      {Array.from(days, ([day, rows]) => (
        <section key={day}>
          <h2>{day === 'now' ? t('calendar.now') : formats.day(rows[0]!.time)}</h2>
          <div className="calendar-list">
            {rows.map((row) => (
              <CalendarRow key={row.key} row={row} />
            ))}
          </div>
        </section>
      ))}
    </div>
  )
}
