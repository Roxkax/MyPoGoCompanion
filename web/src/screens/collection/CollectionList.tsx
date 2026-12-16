import { useQuery } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { api, dataOrThrow, type Schemas } from '../../api/client'
import { useAuth } from '../../auth/authContext'
import { LoadError } from '../../components/LoadError'
import { useCurrentLanguage, useFormats } from '../../i18n/languageContext'
import { locales } from '../../i18n/languages'
import { useIsDesktop } from '../../layout/useMediaQuery'
import { leagues } from '../../pokemon/page'
import { isPokemonType } from '../../ui/pokemonTypes'
import { Card } from '../../ui/Card'
import { pictureSources } from '../../ui/sprites'
import { SpriteBox } from '../../ui/SpriteBox'
import './collection-list.css'

type Copy = Schemas['CollectionCopy']
type League = Schemas['CollectionLeagueRating']['league']
const sorts = ['caught', 'cp', 'ivs', 'level', 'rank'] as const
const filters = ['shiny', 'lucky', 'shadow'] as const
const leagueLabels = { Great: 'GL', Ultra: 'UL', Master: 'ML' } as const

export function CollectionList() {
  const { t } = useTranslation()
  const formats = useFormats()
  const desktop = useIsDesktop()
  const { state } = useAuth()
  const userId = state.status === 'signedIn' ? state.user.id : ''
  const [search, setSearch] = useState('')
  const [q, setQuery] = useState('')
  const [sort, setSort] = useState<(typeof sorts)[number]>('caught')
  const [selected, setSelected] = useState({ shiny: false, lucky: false, shadow: false })
  const [page, setPage] = useState(1)

  useEffect(() => {
    if (search === q) return
    const timer = window.setTimeout(() => {
      setQuery(search)
      setPage(1)
    }, 250)
    return () => window.clearTimeout(timer)
  }, [search, q])

  const params = { q, sort, ...selected, page }
  const result = useQuery({
    queryKey: ['collection-list', userId, params],
    queryFn: async ({ signal }) =>
      dataOrThrow(await api.GET('/collection', { params: { query: params }, signal })),
  })
  const data = result.data

  return (
    <section className="collection-list" aria-label={t('collectionList.saved')}>
      <div className="collection-list-summary">
        {data && (
          <strong>
            {t('collectionList.count', { count: data.total, total: formats.number(data.total) })}
          </strong>
        )}
        <div className="collection-list-controls">
          <label>
            {t('collectionList.search')}
            <input
              type="search"
              value={search}
              maxLength={120}
              onChange={(event) => setSearch(event.currentTarget.value)}
            />
          </label>
          <label>
            {t('collectionList.sort')}
            <select
              value={sort}
              onChange={(event) => {
                setSort(event.currentTarget.value as (typeof sorts)[number])
                setPage(1)
              }}
            >
              {sorts.map((option) => (
                <option key={option} value={option}>
                  {t(`collectionList.sorts.${option}`)}
                </option>
              ))}
            </select>
          </label>
        </div>
        <div
          className="collection-list-filters"
          role="group"
          aria-label={t('collectionList.filters')}
        >
          {filters.map((filter) => (
            <button
              key={filter}
              type="button"
              className="button collection-secondary"
              aria-pressed={selected[filter]}
              onClick={() => {
                setSelected({ ...selected, [filter]: !selected[filter] })
                setPage(1)
              }}
            >
              {t(`collectionList.${filter}`)}
            </button>
          ))}
        </div>
      </div>
      <p className="collection-list-legend">{t('collectionList.legend')}</p>
      {result.isPending && <p role="status">{t('collectionImport.loading')}</p>}
      {result.isError && <LoadError error={result.error} onRetry={() => void result.refetch()} />}
      {data && data.copies.length === 0 && <p role="status">{t('collectionList.empty')}</p>}
      {data &&
        data.copies.length > 0 &&
        (desktop ? (
          <CollectionTable copies={data.copies} />
        ) : (
          <ul className="collection-cards">
            {data.copies.map((copy) => (
              <li key={copy.id}>
                <CollectionCard copy={copy} />
              </li>
            ))}
          </ul>
        ))}
      {data && (page > 1 || data.matches > data.pageSize) && (
        <nav className="collection-pages" aria-label={t('collectionList.pages')}>
          <button
            type="button"
            className="button collection-secondary"
            disabled={page === 1}
            onClick={() => setPage(page - 1)}
          >
            {t('collectionList.previous')}
          </button>
          <span>{t('collectionList.page', { page })}</span>
          <button
            type="button"
            className="button collection-secondary"
            disabled={page * data.pageSize >= data.matches}
            onClick={() => setPage(page + 1)}
          >
            {t('collectionList.next')}
          </button>
        </nav>
      )}
    </section>
  )
}

function CopyName({ copy, link = true }: { copy: Copy; link?: boolean }) {
  const language = useCurrentLanguage()
  const name = (language === 'pt-PT' ? copy.namePt : null) ?? copy.nameEn
  const version = copy.alignment === 'Shadow' ? `${copy.formId}_shadow` : copy.formId
  const path = `/pokedex/${copy.dex}?${new URLSearchParams({ version, copy: copy.id })}`
  return (
    <div className="collection-copy-name">
      <SpriteBox src={pictureSources(copy, { shiny: copy.isShiny })} alt="" size={45} />
      <div>
        {link ? <Link to={path}>{name}</Link> : <strong>{name}</strong>}
        {copy.nickname && <div>{copy.nickname}</div>}
        <CopyFlags copy={copy} />
      </div>
    </div>
  )
}

function CopyFlags({ copy }: { copy: Copy }) {
  const { t } = useTranslation()
  const labels = [
    copy.isShiny && t('collectionList.shiny'),
    copy.isLucky && t('collectionList.lucky'),
    copy.alignment === 'Shadow' && t('collectionList.shadow'),
    copy.alignment === 'Purified' && t('collectionList.purified'),
    copy.megaReady && t('collectionList.megaReady'),
  ].filter(Boolean)
  return labels.length > 0 && <small className="collection-copy-flags">{labels.join(' · ')}</small>
}

function IvText({ copy }: { copy: Copy }) {
  return <>{[copy.attackIv, copy.defenseIv, copy.staminaIv].join('/')}</>
}

function LeagueChip({ copy, league }: { copy: Copy; league: League }) {
  const { t } = useTranslation()
  const language = useCurrentLanguage()
  const rating = copy.leagues.find((entry) => entry.league === league)
  if (!rating) return null
  return (
    <span
      className="collection-rating league"
      title={t('collectionList.leagueChip', leagueDetails(rating, language))}
    >
      {leagueLabels[league]} #{rating.rank}
    </span>
  )
}

function leagueDetails(rating: Copy['leagues'][number], language: string) {
  return {
    league: leagueLabels[rating.league],
    rank: rating.rank,
    form: (language === 'pt-PT' ? rating.formPt : null) ?? rating.formEn,
    cp: rating.cp,
    level: rating.level,
  }
}

function RaidChip({ copy }: { copy: Copy }) {
  const { t } = useTranslation()
  const language = useCurrentLanguage()
  const formats = useFormats()
  if (!copy.raid || !isPokemonType(copy.raid.type)) return null
  const mega = (language === 'pt-PT' ? copy.raid.megaPt : null) ?? copy.raid.megaEn
  const percent = formats.number(copy.raid.percent / 100, {
    style: 'percent',
    maximumFractionDigits: 1,
  })
  const label = `${t(`types.${copy.raid.type}`)} ${percent}`
  return (
    <span className="collection-rating raid">
      {label}
      {mega && <small>{t('collectionList.as', { form: mega })}</small>}
    </span>
  )
}

function CopyRatings({ copy }: { copy: Copy }) {
  return (
    <div className="collection-copy-ratings">
      {leagues.map((league) => (
        <LeagueChip key={league} copy={copy} league={league} />
      ))}
      <RaidChip copy={copy} />
    </div>
  )
}

function CopyStats({ copy }: { copy: Copy }) {
  const { t } = useTranslation()
  const formats = useFormats()
  return (
    <p className="collection-copy-stats">
      {t('collectionList.cp')} {formats.number(copy.cp)} · {t('collectionList.level')}{' '}
      {formats.number(copy.level)} · {t('collectionList.ivs')} <IvText copy={copy} />
    </p>
  )
}

function CaughtDate({ date }: { date: Copy['caughtOn'] }) {
  const language = useCurrentLanguage()
  return date
    ? new Intl.DateTimeFormat(locales[language], { dateStyle: 'medium', timeZone: 'UTC' }).format(
        new Date(`${date}T00:00:00Z`),
      )
    : '—'
}

function CollectionCard({ copy }: { copy: Copy }) {
  const { t } = useTranslation()
  return (
    <Card className="collection-copy">
      <CopyName copy={copy} />
      <CopyStats copy={copy} />
      <CopyRatings copy={copy} />
      {copy.caughtOn && (
        <small>
          {t('collectionList.caught')} <CaughtDate date={copy.caughtOn} />
        </small>
      )}
    </Card>
  )
}

function CollectionTable({ copies }: { copies: readonly Copy[] }) {
  const { t } = useTranslation()
  const formats = useFormats()
  return (
    <div className="collection-table-scroll">
      <table className="collection-table" aria-label={t('collectionList.saved')}>
        <thead>
          <tr>
            {(['pokemon', 'level', 'ivs', 'cp'] as const).map((column) => (
              <th key={column} scope="col">
                {t(`collectionList.${column}`)}
              </th>
            ))}
            {leagues.map((league) => (
              <th key={league} scope="col">
                {leagueLabels[league]}
              </th>
            ))}
            <th scope="col">{t('collectionList.raid')}</th>
            <th scope="col">{t('collectionList.caught')}</th>
          </tr>
        </thead>
        <tbody>
          {copies.map((copy) => (
            <tr key={copy.id}>
              <th scope="row">
                <CopyName copy={copy} />
              </th>
              <td>{formats.number(copy.level)}</td>
              <td>
                <IvText copy={copy} />
              </td>
              <td>{formats.number(copy.cp)}</td>
              {leagues.map((league) => (
                <td key={league}>
                  {copy.leagues.some((entry) => entry.league === league) ? (
                    <LeagueChip copy={copy} league={league} />
                  ) : (
                    '—'
                  )}
                </td>
              ))}
              <td>{copy.raid ? <RaidChip copy={copy} /> : '—'}</td>
              <td>
                <CaughtDate date={copy.caughtOn} />
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

export function CollectionCopyDetail({ id, dex }: { id: string; dex: number }) {
  const { t } = useTranslation()
  const language = useCurrentLanguage()
  const { state } = useAuth()
  const userId = state.status === 'signedIn' ? state.user.id : ''
  const result = useQuery({
    queryKey: ['collection-copy', userId, id],
    enabled: state.status === 'signedIn',
    queryFn: async ({ signal }) =>
      dataOrThrow(await api.GET('/collection/{id}', { params: { path: { id } }, signal })),
  })
  if (state.status !== 'signedIn') return null
  if (result.isPending) return <p role="status">{t('collectionImport.loading')}</p>
  if (result.isError)
    return <LoadError error={result.error} onRetry={() => void result.refetch()} />
  const copy = result.data
  if (copy.dex !== dex) return null
  return (
    <Card as="section" className="collection-copy">
      <h2>{t('collectionList.yourCopy')}</h2>
      <CopyName copy={copy} link={false} />
      <CopyStats copy={copy} />
      {copy.leagues.length > 0 && (
        <ul className="collection-detail-ranks">
          {copy.leagues.map((rating) => (
            <li key={rating.league}>
              {t('collectionList.leagueChip', leagueDetails(rating, language))}
            </li>
          ))}
        </ul>
      )}
      <RaidChip copy={copy} />
      {copy.caughtOn && (
        <small>
          {t('collectionList.caught')} <CaughtDate date={copy.caughtOn} />
        </small>
      )}
      {copy.moves.length > 0 && (
        <p>
          {copy.moves
            .map((move) => (language === 'pt-PT' ? move.namePt : null) ?? move.nameEn)
            .join(' · ')}
        </p>
      )}
    </Card>
  )
}
