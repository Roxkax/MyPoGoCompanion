import { useTranslation } from 'react-i18next'
import { Link, useSearchParams } from 'react-router'
import { $api, type Schemas } from '../../api/client'
import { useCurrentLanguage, useFormats } from '../../i18n/languageContext'
import { isPokemonType } from '../../ui/pokemonTypes'
import { SpriteBox } from '../../ui/SpriteBox'
import { pictureSources } from '../../ui/sprites'
import { TypeBadge } from '../../ui/TypeBadge'
import { VersionMarker } from '../../ui/VersionMarker'
import { Feed } from '../today/Feed'
import { chartTypes, defendingPower, multiplier } from '../type-chart/chart'
import './raids.css'

type Boss = Schemas['LiveRaidBoss']
const filters = ['all', 'FiveStar', 'Mega', 'shadow', 'ThreeStar', 'OneStar', 'Elite'] as const
type RaidFilter = (typeof filters)[number]
const priority = ['LegendaryMega', 'Elite', 'FiveStar', 'Mega', 'ThreeStar', 'OneStar'] as const
const minute = 60_000

function matches(boss: Boss, filter: RaidFilter) {
  if (filter === 'all') return true
  if (filter === 'shadow') return boss.isShadow
  return boss.tier === filter || (filter === 'Mega' && boss.tier === 'LegendaryMega')
}

export function RaidsScreen() {
  const { t } = useTranslation()
  const [params, setParams] = useSearchParams()
  const filter = filters.find((option) => option === params.get('tier')) ?? 'all'
  const timeZone = Intl.DateTimeFormat().resolvedOptions().timeZone
  const query = $api.useQuery(
    'get',
    '/raids',
    { params: { query: { timeZone } } },
    { staleTime: minute, refetchInterval: minute },
  )

  return (
    <div className="raid-screen">
      <div className="raid-choices" role="group" aria-label={t('raids.filter')}>
        {filters.map((option) => (
          <button
            key={option}
            type="button"
            className="button"
            aria-pressed={filter === option}
            onClick={() => {
              const next = new URLSearchParams(params)
              if (option === 'all') next.delete('tier')
              else next.set('tier', option)
              setParams(next)
            }}
          >
            {option === 'all'
              ? t('calendar.all')
              : option === 'shadow'
                ? t('versions.shadow')
                : t(`today.tiers.${option}`)}
          </button>
        ))}
      </div>
      <Feed query={query} empty={t('raids.noNow')}>
        {({ now, next }) => (
          <>
            <RaidSection
              bosses={now
                .filter((boss) => matches(boss, filter))
                .sort(
                  (left, right) =>
                    priority.indexOf(left.tier) - priority.indexOf(right.tier) ||
                    Number(right.isShadow) - Number(left.isShadow),
                )}
              upcoming={false}
            />
            <RaidSection bosses={next.filter((boss) => matches(boss, filter))} upcoming />
          </>
        )}
      </Feed>
    </div>
  )
}

function RaidSection({ bosses, upcoming }: { bosses: Boss[]; upcoming: boolean }) {
  const { t } = useTranslation()
  const formats = useFormats()
  const title = t(upcoming ? 'raids.upcoming' : 'calendar.now')
  const end = bosses[0]?.schedule.endsAt
  const sharedEnd =
    !upcoming && end && bosses.every((boss) => boss.schedule.endsAt === end) ? end : null
  return (
    <section aria-label={title} className="raid-section">
      <header>
        <h2>{title}</h2>
        {sharedEnd && (
          <time dateTime={sharedEnd}>
            {t('design.endsAt', { when: formats.dayTime(new Date(sharedEnd)) })}
          </time>
        )}
      </header>
      {bosses.length === 0 ? (
        <p>{t(upcoming ? 'raids.noUpcoming' : 'raids.noNow')}</p>
      ) : (
        <ul className="raid-cards">
          {bosses.map((boss) => (
            <RaidCard key={boss.id} boss={boss} upcoming={upcoming} sharedEnd={!!sharedEnd} />
          ))}
        </ul>
      )}
    </section>
  )
}

function RaidCard({
  boss,
  upcoming,
  sharedEnd,
}: {
  boss: Boss
  upcoming: boolean
  sharedEnd: boolean
}) {
  const { t } = useTranslation()
  const formats = useFormats()
  const language = useCurrentLanguage()
  const { pokemon, event, schedule } = boss
  const localized = (en: string, pt: string | null) => (language === 'pt-PT' && pt) || en
  const name = localized(pokemon.nameEn, pokemon.namePt)
  const types = pokemon.types.filter(isPokemonType)
  const weaknesses = chartTypes
    .map((type) => ({ type, power: defendingPower(type, types) }))
    .filter(({ power }) => power > 0)
    .sort((left, right) => right.power - left.power)
  const bossName = boss.isShadow ? t('pokemon.shadowOf', { name }) : name
  const slug = encodeURIComponent(pokemon.formId + (boss.isShadow ? '_shadow' : ''))
  return (
    <li className="raid-card">
      <div className="raid-badges">
        <strong>{t(`today.tiers.${boss.tier}`)}</strong>
        {boss.isShadow && <VersionMarker kind="shadow" />}
        {boss.shinyAvailable && (
          <span
            className="raid-shiny"
            role="img"
            aria-label={t('today.shiny')}
            title={t('today.shiny')}
          >
            ✦
          </span>
        )}
      </div>
      <div className="raid-identity">
        <SpriteBox src={pictureSources(pokemon)} alt="" size={56} />
        <div>
          <Link className="raid-name" to={`/battle/raids/${slug}`}>
            {bossName}
          </Link>
          <div className="raid-types">
            {types.map((type) => (
              <TypeBadge key={type} type={type} />
            ))}
          </div>
        </div>
      </div>
      {weaknesses.length > 0 && (
        <div className="raid-types">
          <span>{t('raids.weakTo')}</span>
          {weaknesses.map(({ type, power }) => (
            <span key={type} className="raid-weakness">
              <TypeBadge type={type} />
              {power > 1 && (
                <small>×{formats.number(multiplier(power), { maximumFractionDigits: 2 })}</small>
              )}
            </span>
          ))}
        </div>
      )}
      <div className="raid-schedule">
        {upcoming && (
          <time dateTime={schedule.startsAt}>
            {t('raids.from', { when: formats.dayTime(new Date(schedule.startsAt)) })}
          </time>
        )}
        {!sharedEnd &&
          (schedule.endsAt ? (
            <time dateTime={schedule.endsAt}>
              {t('design.endsAt', { when: formats.dayTime(new Date(schedule.endsAt)) })}
            </time>
          ) : (
            <span>{t('raids.unknownEnd')}</span>
          ))}
        {event && (
          <Link className="raid-event" to={`/calendar/${event.id}`}>
            {localized(event.nameEn, event.namePt)}
          </Link>
        )}
      </div>
      <div className="raid-cp">
        <strong>{t('raids.perfectCp')}</strong>
        <span>{boss.perfectCp === null ? '—' : formats.number(boss.perfectCp)}</span>
        <span>
          {t('raids.boosted', {
            cp:
              boss.weatherBoostedPerfectCp === null
                ? '—'
                : formats.number(boss.weatherBoostedPerfectCp),
          })}
        </span>
      </div>
    </li>
  )
}
