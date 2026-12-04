import { useQuery } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useParams } from 'react-router'
import { ApiError, api, dataOrThrow, type Schemas } from '../../api/client'
import { useAuth } from '../../auth/authContext'
import { LoadError } from '../../components/LoadError'
import { useCurrentLanguage, useFormats } from '../../i18n/languageContext'
import { Pill } from '../../ui/Pill'
import { isPokemonType } from '../../ui/pokemonTypes'
import { TypeBadge } from '../../ui/TypeBadge'
import { SpriteBox } from '../../ui/SpriteBox'
import { pictureSources } from '../../ui/sprites'
import '../../styles/event.css'

function PokemonLink({ pokemon }: { pokemon: Schemas['LivePokemon'] }) {
  const language = useCurrentLanguage()
  return (
    <Link
      className="event-pokemon"
      to={`/pokedex/${pokemon.dex}?version=${encodeURIComponent(pokemon.formId)}`}
    >
      <SpriteBox src={pictureSources(pokemon)} size={40} alt="" />
      {(language === 'pt-PT' && pokemon.namePt) || pokemon.nameEn}
    </Link>
  )
}

function YourCopies({
  id,
  userId,
  showEvolution,
}: {
  id: string
  userId: string
  showEvolution: boolean
}) {
  const { t } = useTranslation()
  const formats = useFormats()
  const language = useCurrentLanguage()
  const query = useQuery({
    queryKey: ['event-copies', userId, id],
    queryFn: async ({ signal }) =>
      dataOrThrow(await api.GET('/events/{id}/copies', { params: { path: { id } }, signal })),
    retry: false,
  })
  return (
    <section>
      <h2>{t('event.copies')}</h2>
      <div className="ui-card ui-card-padded">
        {query.isPending && <p role="status">{t('today.loading')}</p>}
        {query.isError && <LoadError error={query.error} onRetry={() => void query.refetch()} />}
        {query.data?.length === 0 && <p>{t('event.noCopies')}</p>}
        {query.data && query.data.length > 0 && (
          <>
            <ul className="event-list">
              {query.data.map((copy) => (
                <li key={copy.id}>
                  <PokemonLink pokemon={copy.pokemon} />
                  <div>
                    {copy.nickname && `${copy.nickname} · `}
                    {formats.number(copy.cp)} {t('event.cp')} · {copy.attackIv}/{copy.defenseIv}/
                    {copy.staminaIv}
                  </div>
                  <strong>
                    {t(
                      showEvolution || copy.advice !== 'Evolve'
                        ? `event.${copy.advice}`
                        : 'event.Keep',
                    )}
                  </strong>
                  {showEvolution && copy.evolveTo && (
                    <span>
                      {' '}
                      · {(language === 'pt-PT' && copy.evolveTo.namePt) || copy.evolveTo.nameEn}
                    </span>
                  )}
                  {copy.matchesPvpKeeper && <div>{t('event.keeper')}</div>}
                  {copy.advice === 'Transfer' && <div>{t('event.duplicate')}</div>}
                </li>
              ))}
            </ul>
            {showEvolution && query.data.some((copy) => copy.advice === 'Evolve') && (
              <p>{t('event.candy')}</p>
            )}
          </>
        )}
        <Link to="/collection">{t('nav.collection')}</Link>
      </div>
    </section>
  )
}

export function EventScreen() {
  const { event: id = '' } = useParams()
  const { t } = useTranslation()
  const timeZone = Intl.DateTimeFormat().resolvedOptions().timeZone
  const query = useQuery({
    queryKey: ['event', id, timeZone],
    queryFn: async ({ signal }) =>
      dataOrThrow(
        await api.GET('/events/{id}', { params: { path: { id }, query: { timeZone } }, signal }),
      ),
    staleTime: 60_000,
    retry: false,
  })

  if (query.data) return <EventDetails details={query.data} />
  if (query.error instanceof ApiError && query.error.status === 404)
    return <p>{t('event.notFound')}</p>
  if (query.isPending) return <p role="status">{t('today.loading')}</p>
  return <LoadError error={query.error} onRetry={() => void query.refetch()} />
}

function EventDetails({ details }: { details: Schemas['EventDetails'] }) {
  const { t } = useTranslation()
  const { state } = useAuth()
  const formats = useFormats()
  const portuguese = useCurrentLanguage() === 'pt-PT'
  const local = (en: string | null, pt: string | null) => (portuguese && pt) || en
  const [now, setNow] = useState(Date.now)
  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), 60_000)
    return () => window.clearInterval(timer)
  }, [])
  const { event, catchCp, research, moveStats } = details
  const start = new Date(event.schedule.startsAt)
  const end = event.schedule.endsAt ? new Date(event.schedule.endsAt) : null
  const upcoming = +start > now
  const live =
    !upcoming && (end ? +end > now : start.toDateString() === new Date(now).toDateString())
  const minutes = Math.ceil((+start - now) / 60_000)
  const featured = event.pokemon[0]?.pokemon
  return (
    <div className="event-details">
      <header className="ui-card ui-card-padded event-hero">
        <div>
          <strong>{t(`calendar.${event.kind}`)}</strong>
          <h1>{local(event.nameEn, event.namePt)}</h1>
          <p>
            <time dateTime={event.schedule.startsAt}>{formats.dayTime(start)}</time>
            {end && (
              <>
                {' '}
                –{' '}
                <time dateTime={event.schedule.endsAt ?? undefined}>
                  {start.toDateString() === end.toDateString()
                    ? formats.time(end)
                    : formats.dayTime(end)}
                </time>
              </>
            )}
          </p>
          <Pill tone={live ? 'live' : 'soft'} dot={live}>
            {upcoming
              ? minutes >= 1440
                ? t('event.inDays', { count: Math.ceil(minutes / 1440) })
                : minutes >= 60
                  ? t('event.inHours', { count: Math.ceil(minutes / 60) })
                  : t('event.inMinutes', { count: minutes })
              : t(live ? 'design.liveNow' : end ? 'event.ended' : 'event.endUnknown')}
          </Pill>
          {local(event.summaryEn, event.summaryPt) && (
            <p>{local(event.summaryEn, event.summaryPt)}</p>
          )}
        </div>
        {featured && <SpriteBox src={pictureSources(featured)} size={92} alt="" />}
      </header>
      <div className="event-sections">
        {event.moves.length > 0 && (
          <section>
            <h2>{t('event.moves')}</h2>
            <ul className="ui-card ui-card-padded event-list">
              {event.moves.map((move) => {
                const stats = moveStats.find(
                  (item) => item.formId === move.pokemon.formId && item.moveId === move.moveId,
                )
                return (
                  <li key={`${move.pokemon.formId}:${move.moveId}`}>
                    <PokemonLink pokemon={move.pokemon} />
                    <Link
                      to={`/pokedex/moves/${encodeURIComponent(move.moveId.toLowerCase().replaceAll('_', '-'))}`}
                    >
                      {local(move.nameEn, move.namePt)}
                    </Link>
                    {stats && isPokemonType(stats.type) && <TypeBadge type={stats.type} />}
                    {local(move.howEn, move.howPt) && <p>{local(move.howEn, move.howPt)}</p>}
                    {stats && (
                      <div>
                        <div>
                          {t('event.raidStats', {
                            power: formats.number(stats.raidPower),
                            seconds: formats.number(stats.raidDurationMs / 1000),
                            energy: formats.number(stats.raidEnergyDelta, {
                              signDisplay: 'exceptZero',
                            }),
                          })}
                        </div>
                        <div>
                          {t('event.pvpStats', {
                            power: formats.number(stats.pvpPower),
                            energy: formats.number(stats.pvpEnergyDelta, {
                              signDisplay: 'exceptZero',
                            }),
                          })}
                        </div>
                        {stats.raidRank != null && (
                          <div>{t('event.raidRank', { rank: formats.number(stats.raidRank) })}</div>
                        )}
                      </div>
                    )}
                  </li>
                )
              })}
            </ul>
          </section>
        )}
        {state.status === 'signedIn' && (
          <YourCopies
            key={state.user.id}
            id={event.id}
            userId={state.user.id}
            showEvolution={live || upcoming}
          />
        )}
        {event.bonuses.length > 0 && (
          <section>
            <h2>{t('event.bonuses')}</h2>
            <ul className="ui-card ui-card-padded event-list">
              {event.bonuses.map((bonus, index) => (
                <li key={index}>{local(bonus.textEn, bonus.textPt)}</li>
              ))}
            </ul>
          </section>
        )}
        {event.pokemon.length > 0 && (
          <section>
            <h2>{t('event.featured')}</h2>
            <ul className="ui-card ui-card-padded event-list">
              {event.pokemon.map(({ pokemon, shiny }) => {
                const cp = catchCp.find((item) => item.pokemon.formId === pokemon.formId)
                return (
                  <li key={pokemon.formId}>
                    <PokemonLink pokemon={pokemon} />
                    {shiny && <div>{t('today.shiny')}</div>}
                    {cp?.wildMax != null && cp.weatherBoostedMax != null && (
                      <div>
                        {t('event.wildCp', {
                          normal: formats.number(cp.wildMax),
                          boosted: formats.number(cp.weatherBoostedMax),
                        })}
                      </div>
                    )}
                  </li>
                )
              })}
            </ul>
          </section>
        )}
        {research.length > 0 && (
          <section>
            <h2>{t('event.research')}</h2>
            <ul className="ui-card ui-card-padded event-list">
              {research.map((task) => (
                <li key={task.id}>
                  <strong>{local(task.taskEn, task.taskPt)}</strong>
                  {task.rewards.map((reward) => (
                    <div key={reward.pokemon.formId}>
                      <PokemonLink pokemon={reward.pokemon} />
                      {reward.perfectCp != null && (
                        <span>
                          {' '}
                          · {t('event.perfectCp', { cp: formats.number(reward.perfectCp) })}
                        </span>
                      )}
                    </div>
                  ))}
                </li>
              ))}
            </ul>
          </section>
        )}
      </div>
    </div>
  )
}
