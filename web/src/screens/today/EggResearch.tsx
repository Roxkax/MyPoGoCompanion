import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import type { Schemas } from '../../api/client'
import { Icon } from '../../components/icons'
import { useCurrentLanguage } from '../../i18n/languageContext'

type Summary = { eggs: Schemas['LiveEgg'][] } | { task: Schemas['LiveResearchTask'] }

export function EggResearchRow(props: Summary) {
  const { t } = useTranslation()
  const language = useCurrentLanguage()
  let pokemon: Schemas['LivePokemon'][]
  let title: string
  if ('eggs' in props) {
    const pool = props.eggs[0]?.egg
    if (!pool) return null
    title = t(`pokemon.getIt.eggs.${pool}`)
    pokemon = props.eggs.filter((entry) => entry.egg === pool).map((entry) => entry.pokemon)
  } else {
    title = (language === 'pt-PT' && props.task.taskPt) || props.task.taskEn
    pokemon = props.task.rewards.map((reward) => reward.pokemon)
  }
  const first = pokemon[0]
  const name = first && ((language === 'pt-PT' && first.namePt) || first.nameEn)
  const more = new Set(pokemon.map((form) => form.formId)).size - 1
  const summary = name && (more > 0 ? t('today.andMore', { name, count: more }) : name)
  return (
    <Link to="/eggs" className="today-summary">
      <Icon name={'eggs' in props ? 'egg' : 'calendar'} size={22} />
      <span>
        <strong>{title}</strong>
        {summary && (
          <small>{'task' in props ? t('today.reward', { name: summary }) : summary}</small>
        )}
      </span>
      <Icon name="chevron" size={16} />
    </Link>
  )
}
