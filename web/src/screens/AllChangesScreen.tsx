import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useParams } from 'react-router'
import { api, dataOrThrow, type Schemas } from '../api/client'
import { SignedInOnly } from '../app/guards'
import { useAuth } from '../auth/authContext'
import { DetailScreen } from '../layout/Screen'
import { Card } from '../ui/Card'
import './collection/collection-import.css'

type Change = Schemas['CollectionChangeResponse']
type Copy = Schemas['CollectionChangeCopy']
const groups = ['Changed', 'New', 'Gone'] as const
const filters = ['All', ...groups] as const
const reasons = ['evolved', 'powered-up', 'new-moves', 'details-changed'] as const

export function AllChangesScreen() {
  const { id = '' } = useParams()
  return (
    <DetailScreen back={{ to: `/collection/imports/${id}`, label: 'report' }} title="allChanges">
      <SignedInOnly feature="collection">
        <Changes id={id} />
      </SignedInOnly>
    </DetailScreen>
  )
}

function Changes({ id }: { id: string }) {
  const { t, i18n } = useTranslation()
  const { state } = useAuth()
  const [filter, setFilter] = useState<(typeof filters)[number]>('All')
  const { data, isPending, isError, refetch } = useQuery({
    queryKey: ['collection-changes', state.status === 'signedIn' ? state.user.id : '', id],
    queryFn: async ({ signal }) =>
      dataOrThrow(
        await api.GET('/collection/imports/{id}/changes', {
          params: { path: { id } },
          signal,
        }),
      ),
  })
  if (isPending) return <p role="status">{t('collectionImport.loading')}</p>
  if (isError) {
    return (
      <Card className="collection-import">
        <p role="alert">{t('collectionImport.loadError')}</p>
        <button className="button" onClick={() => void refetch()}>
          {t('collectionImport.retry')}
        </button>
      </Card>
    )
  }

  const portuguese = i18n.language === 'pt-PT'
  const species = (copy: Copy) => (portuguese ? copy.speciesPt : null) ?? copy.speciesEn
  return (
    <div className="collection-import">
      <div
        className="collection-counts"
        role="group"
        aria-label={t('collectionImport.changeFilters')}
      >
        {filters.map((kind) => (
          <button
            key={kind}
            className="button collection-secondary"
            type="button"
            aria-pressed={filter === kind}
            onClick={() => setFilter(kind)}
          >
            {t(`collectionImport.changeFilter.${kind}`)}
          </button>
        ))}
      </div>
      {data.every((change) => filter !== 'All' && change.kind !== filter) ? (
        <p>{t('collectionImport.noChanges')}</p>
      ) : null}
      {groups
        .filter((kind) => filter === 'All' || filter === kind)
        .map((kind) => {
          const changes = data.filter((change) => change.kind === kind)
          if (changes.length === 0) return null
          return (
            <Card
              key={kind}
              className="collection-import"
              as="section"
              aria-label={t(`collectionImport.changeFilter.${kind}`)}
            >
              <h2>{t(`collectionImport.changeFilter.${kind}`)}</h2>
              {kind === 'Changed'
                ? changes.map((change) => (
                    <div key={change.id} className="collection-change">
                      <p>
                        {describe(change.before, portuguese)} → {describe(change.after, portuguese)}
                      </p>
                      <p>
                        {reasons
                          .filter((reason) => change.what.includes(reason))
                          .map((reason) => t(`collectionImport.changeReason.${reason}`))
                          .join(' · ')}
                      </p>
                    </div>
                  ))
                : groupCopies(changes, species)
                    .sort(([left], [right]) => left.localeCompare(right, i18n.language))
                    .map(([name, copies]) => (
                      <details key={name}>
                        <summary>
                          {name} · {copies.length}
                        </summary>
                        <ul>
                          {copies.map((change) => (
                            <li key={change.id}>
                              {describe(change.after ?? change.before, portuguese)}
                            </li>
                          ))}
                        </ul>
                      </details>
                    ))}
            </Card>
          )
        })}
    </div>
  )
}

function groupCopies(changes: Change[], species: (copy: Copy) => string): [string, Change[]][] {
  const result = new Map<string, Change[]>()
  for (const change of changes) {
    const copy = change.after ?? change.before
    if (!copy) continue
    const name = species(copy)
    const group = result.get(name) ?? []
    group.push(change)
    result.set(name, group)
  }
  return [...result]
}

function describe(copy: Copy | null | undefined, portuguese: boolean): string {
  if (!copy) return ''
  const name = (portuguese ? copy.namePt : null) ?? copy.nameEn
  const moves = [copy.fastMoveId, ...copy.chargedMoves]
    .filter(Boolean)
    .map((id) => id!.toLowerCase().replaceAll('_', ' '))
  return [name, `CP ${copy.cp}`, `Lv. ${copy.level}`, copy.ivs?.join('/'), ...moves]
    .filter(Boolean)
    .join(' · ')
}
