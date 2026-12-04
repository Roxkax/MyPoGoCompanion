import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import type { Schemas } from '../../api/client'
import { useCurrentLanguage, useFormats } from '../../i18n/languageContext'
import { SpriteBox } from '../../ui/SpriteBox'
import { pictureSources } from '../../ui/sprites'
import { Pill } from '../../ui/Pill'

export function EventList({ events, now }: { events: Schemas['LiveCalendarEvent'][]; now: Date }) {
  const { t } = useTranslation()
  const formats = useFormats()
  const language = useCurrentLanguage()
  // An unknown end is published only on the start day by the calendar API.
  const current = events.filter(
    ({ schedule }) =>
      Date.parse(schedule.startsAt) <= +now &&
      (schedule.endsAt
        ? Date.parse(schedule.endsAt) > +now
        : new Date(schedule.startsAt).toDateString() === now.toDateString()),
  )
  const upcoming = events.filter(({ schedule }) => Date.parse(schedule.startsAt) > +now).slice(0, 3)
  if (!current.length && !upcoming.length)
    return <p className="today-note">{t('today.noEvents')}</p>
  return (
    <div className="today-list">
      {[...current, ...upcoming].map((event) => {
        const live = Date.parse(event.schedule.startsAt) <= +now
        const end = event.schedule.endsAt ? new Date(event.schedule.endsAt) : null
        const minutes = end ? Math.ceil((+end - +now) / 60000) : 0
        const remaining =
          minutes < 60
            ? t('today.minutesLeft', { count: minutes })
            : minutes < 1440
              ? t('today.hoursLeft', { count: Math.floor(minutes / 60) })
              : t('design.daysLeft', { count: Math.floor(minutes / 1440) })
        const start = new Date(event.schedule.startsAt)
        const featured = !live && event.pokemon[0]?.pokemon
        const summary = (language === 'pt-PT' && event.summaryPt) || event.summaryEn
        return (
          <Link key={event.id} to={`/calendar/${event.id}`} className="today-event">
            {featured && (
              <span className="today-event-picture">
                <SpriteBox src={pictureSources(featured)} size={44} alt="" />
              </span>
            )}
            <span className="today-event-time">
              {live ? (
                <>
                  <Pill tone="live" dot>
                    {t('design.liveNow')}
                  </Pill>
                  {end && (
                    <span>
                      {t('design.endsAt', { when: formats.dayTime(end) })} · {remaining}
                    </span>
                  )}
                </>
              ) : (
                <span>
                  {formats.dayTime(start)}
                  {end && (
                    <>
                      {' '}
                      –{' '}
                      {start.toDateString() === end.toDateString()
                        ? formats.time(end)
                        : formats.dayTime(end)}
                    </>
                  )}
                </span>
              )}
            </span>
            <strong>{(language === 'pt-PT' && event.namePt) || event.nameEn}</strong>
            {summary && <span>{summary}</span>}
            {live && event.bonuses.length > 0 && (
              <span className="today-bonuses">
                {event.bonuses.map((b, i) => (
                  <span key={i}>{(language === 'pt-PT' && b.textPt) || b.textEn}</span>
                ))}
              </span>
            )}
          </Link>
        )
      })}
    </div>
  )
}
