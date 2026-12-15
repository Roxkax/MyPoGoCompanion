import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { $api, type Schemas } from '../../api/client'
import { Icon } from '../../components/icons'
import { useCurrentLanguage, useFormats } from '../../i18n/languageContext'
import { Card } from '../../ui/Card'
import { Chip } from '../../ui/Chip'
import { isPokemonType } from '../../ui/pokemonTypes'
import { SpriteBox } from '../../ui/SpriteBox'
import { pictureSources } from '../../ui/sprites'
import { TypeBadge } from '../../ui/TypeBadge'
import { Feed } from '../today/Feed'
import '../../styles/eggs.css'

const eggKinds = [
  'TwoKm',
  'FiveKm',
  'SevenKm',
  'TenKm',
  'TwelveKm',
  'Route',
  'AdventureSyncFiveKm',
  'AdventureSyncTenKm',
] as const satisfies readonly Schemas['EggKind'][]

function PerfectCp({ cp }: { cp: number | null }) {
  const { t } = useTranslation()
  const formats = useFormats()
  return (
    <span className="egg-reward-cp">
      {cp == null ? t('eggs.unknownCp') : t('eggs.perfectCp', { cp: formats.number(cp) })}
    </span>
  )
}

function pokemonPath(pokemon: Schemas['LivePokemon']) {
  return `/pokedex/${pokemon.dex}?version=${encodeURIComponent(pokemon.formId)}`
}

function EggPools({ eggs }: { eggs: Schemas['LiveEgg'][] }) {
  const { t } = useTranslation()
  const portuguese = useCurrentLanguage() === 'pt-PT'
  const [choice, setChoice] = useState<Schemas['EggKind']>()
  // Keep the feed's order and show each form once when current pools overlap.
  const kind = choice ?? eggs[0]?.egg
  const forms = new Map<string, Schemas['LiveEgg']>()
  for (const entry of eggs) {
    if (entry.egg === kind && !forms.has(entry.pokemon.formId)) {
      forms.set(entry.pokemon.formId, entry)
    }
  }

  return (
    <>
      <div className="egg-kinds" role="group" aria-label={t('eggs.pool')}>
        {eggKinds.map((eggKind) => (
          <Chip key={eggKind} selected={eggKind === kind} onClick={() => setChoice(eggKind)}>
            {t(`eggs.kinds.${eggKind}`)}
          </Chip>
        ))}
      </div>
      {forms.size > 0 && (
        <ul className="egg-pool">
          {[...forms.values()].map(({ pokemon, perfectCp }) => (
            <Card as="li" padded={false} key={pokemon.formId}>
              <Link className="egg-pokemon" to={pokemonPath(pokemon)}>
                <SpriteBox src={pictureSources(pokemon)} alt="" size={52} />
                <strong>{(portuguese && pokemon.namePt) || pokemon.nameEn}</strong>
                <span className="egg-types">
                  {pokemon.types.filter(isPokemonType).map((type) => (
                    <TypeBadge key={type} type={type} />
                  ))}
                </span>
                <PerfectCp cp={perfectCp} />
              </Link>
            </Card>
          ))}
        </ul>
      )}
      <p className="egg-note" role="status">
        {t('eggs.hatchCount', { count: forms.size })}
        {forms.size > 0 && ` ${t('eggs.hatchLevel')}`}
      </p>
    </>
  )
}

function ResearchTasks({ tasks }: { tasks: Schemas['LiveResearchTask'][] }) {
  const { t } = useTranslation()
  const portuguese = useCurrentLanguage() === 'pt-PT'

  return (
    <>
      <ul className="ui-card egg-research-tasks">
        {tasks.map((task) => (
          <li key={task.id}>
            <h3>{(portuguese && task.taskPt) || task.taskEn}</h3>
            {task.rewards.map(({ pokemon, perfectCp }) => (
              <Link key={pokemon.formId} className="egg-research-reward" to={pokemonPath(pokemon)}>
                <SpriteBox src={pictureSources(pokemon)} alt="" size={40} />
                <span className="egg-reward-name">
                  <strong>{(portuguese && pokemon.namePt) || pokemon.nameEn}</strong>{' '}
                  <PerfectCp cp={perfectCp} />
                </span>
                <Icon name="chevron" size={16} />
              </Link>
            ))}
          </li>
        ))}
      </ul>
      <p className="egg-note">{t('eggs.researchLevel')}</p>
    </>
  )
}

const minute = 60_000
const refresh = { staleTime: minute, refetchInterval: minute }

export function EggsScreen() {
  const { t } = useTranslation()
  const timeZone = Intl.DateTimeFormat().resolvedOptions().timeZone
  const params = { params: { query: { timeZone } } }
  const eggs = $api.useQuery('get', '/eggs', params, refresh)
  const research = $api.useQuery('get', '/research', params, refresh)

  return (
    <div className="eggs-layout">
      <section aria-labelledby="egg-pools-title">
        <h2 id="egg-pools-title">{t('eggs.title')}</h2>
        <Feed query={eggs} empty={t('today.noEggs')}>
          {(data) => data.length > 0 && <EggPools eggs={data} />}
        </Feed>
      </section>
      <section aria-labelledby="egg-research-title">
        <h2 id="egg-research-title">{t('event.research')}</h2>
        <Feed query={research} empty={t('today.noResearch')}>
          {(data) => data.length > 0 && <ResearchTasks tasks={data} />}
        </Feed>
      </section>
    </div>
  )
}
