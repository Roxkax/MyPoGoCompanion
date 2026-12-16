import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useLocation, useNavigate, useParams } from 'react-router'
import { api, ApiError, dataOrThrow, type Schemas } from '../../api/client'
import { useAuth } from '../../auth/authContext'
import { LoadError } from '../../components/LoadError'
import { useCurrentLanguage, useFormats } from '../../i18n/languageContext'
import { DetailScreen } from '../../layout/Screen'
import { useIsDesktop } from '../../layout/useMediaQuery'
import { Card } from '../../ui/Card'
import { isPokemonType, type PokemonType } from '../../ui/pokemonTypes'
import { SpriteBox } from '../../ui/SpriteBox'
import { pictureSources } from '../../ui/sprites'
import { TypeBadge } from '../../ui/TypeBadge'
import { VersionMarker } from '../../ui/VersionMarker'
import { chartTypes, defendingPower, multiplier } from '../type-chart/chart'
import { RaidCatchSection } from './RaidCatchSection'
import './raidBoss.css'

type Page = Schemas['RaidBossPage']
type Move = Schemas['RaidPageMove']
type Counter = Schemas['RaidPageCounter']
type Copy = Schemas['RaidOwnedCopy']
type Availability = Schemas['MoveAvailability']
type Request = { boss: string; rotation?: string; timeZone: string }
type Picks = { fast?: string; charged?: string }

const back = { to: '/battle/raids', label: 'raids' } as const
const tabs = ['counters', 'yours', 'boss', 'catch'] as const
const staleTime = 60_000

function useBossPage({ boss, ...query }: Request, picks: Picks = {}, enabled = true) {
  const params = { path: { boss }, query: { ...query, ...picks } }
  return useQuery({
    queryKey: ['raid-boss-page', params],
    queryFn: async ({ signal }) =>
      dataOrThrow(await api.GET('/raids/bosses/{boss}', { params, signal })),
    staleTime,
    enabled,
    retry: (failureCount, error) =>
      !(error instanceof ApiError && error.status < 500) && failureCount < 2,
  })
}

export function RaidBossScreen() {
  const { t } = useTranslation()
  const { boss = '' } = useParams()
  const { search } = useLocation()
  const rotation = new URLSearchParams(search).get('rotation') ?? undefined
  const request = { boss, rotation, timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone }
  const result = useBossPage(request)

  if (result.data) {
    return (
      <RaidBossPageView
        key={result.data.id}
        page={result.data}
        request={{ ...request, rotation: result.data.id }}
      />
    )
  }

  return (
    <DetailScreen back={back} title="raidBoss">
      {result.error instanceof ApiError && result.error.status === 404 ? (
        <p role="status">{t('raidPage.unavailable')}</p>
      ) : result.isError ? (
        <LoadError error={result.error} onRetry={() => void result.refetch()} />
      ) : (
        <p role="status">{t('today.loading')}</p>
      )}
    </DetailScreen>
  )
}

function RaidBossPageView({ page, request }: { page: Page; request: Request }) {
  const { t } = useTranslation()
  const desktop = useIsDesktop()
  const location = useLocation()
  const navigate = useNavigate()
  const params = new URLSearchParams(location.search)
  const selected = tabs.find((tab) => location.hash === '#' + tab) ?? 'counters'
  const types = page.pokemon.types.filter(isPokemonType)
  const picks: Picks = {
    fast: page.estimatedMoves.find((move) => move.kind === 'Fast' && move.id === params.get('fast'))
      ?.id,
    charged: page.estimatedMoves.find(
      (move) => move.kind === 'Charged' && move.id === params.get('charged'),
    )?.id,
  }
  const choose = (kind: keyof Picks, value: string) => {
    if (value) params.set(kind, value)
    else params.delete(kind)
    void navigate(
      { search: params.toString(), hash: location.hash },
      { replace: true, preventScrollReset: true },
    )
  }
  const picker = <BossMovePicker page={page} picks={picks} onPick={choose} />
  const counters = <BestCounters page={page} request={request} picks={picks} />
  const yours = <YourCounters request={request} picks={picks} />
  const boss = <BossSection moves={page.estimatedMoves} types={types} />
  const caught = (
    <RaidCatchSection
      caught={page.catch}
      foughtId={page.pokemon.formId}
      shiny={page.shinyAvailable}
    />
  )
  return (
    <DetailScreen back={back} tint={types[0]}>
      <div className="raid-boss-page">
        <BossHeader page={page} types={types} />
        {!desktop && (
          <nav className="raid-boss-tabs" aria-label={t('raidPage.sections')}>
            {tabs.map((tab) => (
              <Link
                key={tab}
                to={{ search: location.search, hash: tab === 'counters' ? '' : '#' + tab }}
                aria-current={selected === tab ? 'page' : undefined}
                preventScrollReset
              >
                {t(`raidPage.${tab}`)}
              </Link>
            ))}
          </nav>
        )}
        {desktop ? (
          <div className="raid-boss-columns">
            <div>
              {picker}
              {counters}
            </div>
            <div>
              {yours}
              {boss}
              {caught}
            </div>
          </div>
        ) : (
          <div className="raid-boss-mobile">
            {(selected === 'counters' || selected === 'yours') && picker}
            {selected === 'counters' && counters}
            {selected === 'yours' && yours}
            {selected === 'boss' && boss}
            {selected === 'catch' && caught}
          </div>
        )}
      </div>
    </DetailScreen>
  )
}

function BossHeader({ page, types }: { page: Page; types: PokemonType[] }) {
  const { t } = useTranslation()
  const formats = useFormats()
  const language = useCurrentLanguage()
  const name = (language === 'pt-PT' && page.pokemon.namePt) || page.pokemon.nameEn
  const [openedAt] = useState(Date.now)
  const upcoming = new Date(page.schedule.startsAt).getTime() > openedAt
  const date = upcoming ? page.schedule.startsAt : page.schedule.endsAt

  return (
    <header className="raid-boss-hero">
      <SpriteBox src={pictureSources(page.pokemon)} alt="" size={100} />
      <div>
        <p className="raid-boss-meta">
          <strong>{t(`today.tiers.${page.tier}`)}</strong>
          {date && (
            <time dateTime={date}>
              {t(upcoming ? 'raids.from' : 'design.endsAt', {
                when: formats.dayTime(new Date(date)),
              })}
            </time>
          )}
        </p>
        <h1>{page.isShadow ? t('pokemon.shadowOf', { name }) : name}</h1>
        <div className="raid-types">
          {types.map((type) => (
            <TypeBadge key={type} type={type} />
          ))}
          {page.event && (
            <Link className="raid-event" to={`/calendar/${page.event.id}`}>
              {(language === 'pt-PT' && page.event.namePt) || page.event.nameEn}
            </Link>
          )}
        </div>
      </div>
    </header>
  )
}

function BossMovePicker({
  page,
  picks,
  onPick,
}: {
  page: Page
  picks: Picks
  onPick: (kind: keyof Picks, value: string) => void
}) {
  const { t } = useTranslation()
  const language = useCurrentLanguage()
  const options = {
    fast: page.estimatedMoves.filter((move) => move.kind === 'Fast'),
    charged: page.estimatedMoves.filter((move) => move.kind === 'Charged'),
  }
  if (options.fast.length === 0 || options.charged.length === 0) return null
  return (
    <fieldset className="raid-boss-picker">
      <legend>{t('raidPage.pickMoves')}</legend>
      <p className="raid-move-estimate">{t('raidPage.moveEstimate')}</p>
      {(['fast', 'charged'] as const).map((kind) => (
        <label key={kind}>
          {t(`raidPage.${kind}`)}
          <select value={picks[kind] ?? ''} onChange={(event) => onPick(kind, event.target.value)}>
            <option value="">{t('raidPage.average')}</option>
            {options[kind].map((move) => (
              <option key={move.id} value={move.id}>
                {(language === 'pt-PT' && move.namePt) || move.nameEn}
              </option>
            ))}
          </select>
        </label>
      ))}
    </fieldset>
  )
}

function BossSection({ moves, types }: { moves: Move[]; types: PokemonType[] }) {
  const { t } = useTranslation()
  const formats = useFormats()
  const language = useCurrentLanguage()
  const matchups = chartTypes.map((type) => ({ type, power: defendingPower(type, types) }))
  const weaknesses = matchups.filter(({ power }) => power > 0).sort((a, b) => b.power - a.power)
  const resists = matchups.filter(({ power }) => power < 0).sort((a, b) => a.power - b.power)
  const renderTypes = (entries: typeof matchups) => (
    <div className="raid-types">
      {entries.map(({ type, power }) => (
        <span className="raid-weakness" key={type}>
          <TypeBadge type={type} />
          <small>×{formats.number(multiplier(power), { maximumFractionDigits: 2 })}</small>
        </span>
      ))}
      {entries.length === 0 && <span>—</span>}
    </div>
  )
  return (
    <Card as="section" className="raid-panel" aria-label={t('raidPage.boss')}>
      <h2>{t('raidPage.boss')}</h2>
      <h3>{t('raids.weakTo')}</h3>
      {renderTypes(weaknesses)}
      <h3>{t('chart.resists')}</h3>
      {renderTypes(resists)}
      <h3>{t('raidPage.moves')}</h3>
      <p>{t(moves.length === 0 ? 'raidPage.noMoves' : 'raidPage.moveEstimate')}</p>
      <ul className="raid-boss-moves">
        {moves.map((move) => {
          const type = isPokemonType(move.type) ? move.type : undefined
          const threats = type
            ? weaknesses.filter(({ type: defender }) => defendingPower(type, [defender]) > 0)
            : []
          const resisted = type
            ? weaknesses.filter(({ type: defender }) => defendingPower(type, [defender]) < 0)
            : []
          const names = (entries: typeof weaknesses) =>
            new Intl.ListFormat(language).format(
              entries.map(({ type: defender }) => t(`types.${defender}`)),
            )
          return (
            <li key={move.id}>
              <strong>{(language === 'pt-PT' && move.namePt) || move.nameEn}</strong>
              {type && <TypeBadge type={type} />}
              <small>{t(move.kind === 'Fast' ? 'raidPage.fast' : 'raidPage.charged')}</small>
              {threats.length > 0 && (
                <div className="raid-move-warning">
                  {t('raidPage.warning', { types: names(threats) })}
                </div>
              )}
              {resisted.length > 0 && (
                <div className="raid-move-warning">
                  {t('raidPage.resistedMove', { types: names(resisted) })}
                </div>
              )}
            </li>
          )
        })}
      </ul>
    </Card>
  )
}

function BestCounters({ page, request, picks }: { page: Page; request: Request; picks: Picks }) {
  const { t } = useTranslation()
  const selected = !!(picks.fast || picks.charged)
  const query = useBossPage(request, picks, selected)
  const counters = selected ? query.data?.counters : page.counters
  return (
    <Card as="section" className="raid-panel" aria-label={t('raidPage.best')}>
      <h2>{t('raidPage.best')}</h2>
      {counters ? (
        counters.length === 0 ? (
          <p>{t('raidPage.noCounters')}</p>
        ) : (
          <ol className="raid-counter-list">
            {counters.map((counter, i) => (
              <CounterRow
                key={counter.pokemon.formId + counter.isShadow}
                counter={counter}
                rank={i + 1}
              />
            ))}
          </ol>
        )
      ) : query.isError ? (
        <LoadError error={query.error} onRetry={() => void query.refetch()} />
      ) : (
        <p role="status">{t('raidPage.calculating')}</p>
      )}
      <details className="raid-score-guide">
        <summary>{t('raidPage.explainer')}</summary>
        <p>{t('raidPage.explainFormula')}</p>
        <p>{t('raidPage.explainAverage')}</p>
        <p>{t('raidPage.explainShare')}</p>
      </details>
    </Card>
  )
}

function YourCounters({ request: { boss, ...query }, picks }: { request: Request; picks: Picks }) {
  const { t } = useTranslation()
  const formats = useFormats()
  const { state, openSignIn } = useAuth()
  const [limit, setLimit] = useState(6)
  const userId = state.status === 'signedIn' ? state.user.id : undefined
  const params = { path: { boss }, query: { ...query, ...picks } }
  const result = useQuery({
    queryKey: ['owned-raid-counters', userId, params],
    queryFn: async ({ signal }) =>
      dataOrThrow(await api.GET('/raids/bosses/{boss}/owned', { params, signal })),
    enabled: userId !== undefined,
    gcTime: 0,
  })
  const data = result.data
  return (
    <Card as="section" className="raid-panel" aria-label={t('raidPage.yoursTitle')}>
      <h2>{t('raidPage.yoursTitle')}</h2>
      {state.status === 'signedOut' ? (
        <>
          <p>{t('raidPage.signInCopy')}</p>
          <button type="button" className="button" onClick={() => openSignIn()}>
            {t('profile.signIn')}
          </button>
        </>
      ) : data ? (
        data.totalCopies === 0 ? (
          <Link to="/collection" className="button">
            {t('raidPage.import')}
          </Link>
        ) : data.counters.length === 0 ? (
          <p>{t('raidPage.noOwned')}</p>
        ) : (
          <>
            <p className="raid-owned-summary">
              {t('raidPage.ownedSummary', {
                count: Math.min(data.counters.length, limit),
                total: formats.number(data.totalCopies),
              })}
            </p>
            <ol className="raid-counter-list">
              {data.counters.slice(0, limit).map((copy, i) => (
                <CounterRow key={copy.id} counter={copy.counter} copy={copy} rank={i + 1} />
              ))}
            </ol>
            {data.counters.length > limit && (
              <button type="button" className="button" onClick={() => setLimit(limit + 24)}>
                {t('raidPage.moreOwned', { total: formats.number(data.counters.length) })}
              </button>
            )}
          </>
        )
      ) : result.isError ? (
        <LoadError error={result.error} onRetry={() => void result.refetch()} />
      ) : (
        <p role="status">{t('raidPage.calculating')}</p>
      )}
    </Card>
  )
}

function CounterRow({ counter, rank, copy }: { counter: Counter; rank: number; copy?: Copy }) {
  const { t } = useTranslation()
  const language = useCurrentLanguage()
  const formats = useFormats()
  const { pokemon, fast, charged } = counter
  const local = ({ nameEn, namePt }: { nameEn: string; namePt: string | null }) =>
    (language === 'pt-PT' && namePt) || nameEn
  const availability = (value: Availability) =>
    value === 'EliteTm' ? t('raidPage.elite') : value === 'Legacy' ? t('raidPage.legacy') : ''
  const pictures = pictureSources(
    { ...pokemon, sprite: copy?.costumeSprite ?? pokemon.sprite },
    { shiny: copy?.isShiny },
  )
  return (
    <li className="raid-counter">
      <span className="raid-counter-rank" aria-hidden="true">
        {rank}
      </span>
      <SpriteBox src={pictures} alt="" size={40} />
      <div className="raid-counter-details">
        <div className="raid-counter-name">
          <strong>{local(pokemon)}</strong>
          {counter.isShadow && <VersionMarker kind="shadow" />}
          {counter.isMega && copy && (
            <span className="raid-counter-badge">{t('collectionList.megaReady')}</span>
          )}
          {copy?.nickname && <small>{copy.nickname}</small>}
        </div>
        <small className="raid-counter-moves">
          {local(fast)} {availability(counter.fastAvailability)} + {local(charged)}{' '}
          {availability(counter.chargedAvailability)}
        </small>
        {copy && (
          <small>
            {t('raidPage.copyStats', {
              level: formats.number(copy.level),
              attack: copy.ivs.attack,
              defense: copy.ivs.defense,
              stamina: copy.ivs.stamina,
              cp: formats.number(copy.cp),
            })}
          </small>
        )}
        <small>
          {t('raidPage.performance', {
            dps: formats.number(counter.dps, { maximumFractionDigits: 1 }),
            seconds: formats.number(Math.round(counter.seconds)),
          })}
        </small>
      </div>
      <div className="raid-counter-score">
        <strong>
          {formats.number(counter.score, { minimumFractionDigits: 1, maximumFractionDigits: 1 })}
        </strong>
        <span className="raid-counter-meter" aria-hidden="true">
          <span style={{ width: `${counter.shareOfBest * 100}%` }} />
        </span>
        <small>{t('raidPage.share', { percent: formats.percent(counter.shareOfBest) })}</small>
      </div>
    </li>
  )
}
