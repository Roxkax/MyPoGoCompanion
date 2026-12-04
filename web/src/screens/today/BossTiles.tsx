import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import type { Schemas } from '../../api/client'
import { useCurrentLanguage, useFormats } from '../../i18n/languageContext'
import { isPokemonType } from '../../ui/pokemonTypes'
import { pictureSources } from '../../ui/sprites'
import { SpriteBox } from '../../ui/SpriteBox'
import { TypeBadge } from '../../ui/TypeBadge'
import { VersionMarker } from '../../ui/VersionMarker'

type Boss = Schemas['LiveRaidBoss'] | Schemas['LiveMaxBoss']

export function BossTiles({ bosses }: { bosses: Boss[] }) {
  const { t } = useTranslation()
  const language = useCurrentLanguage()
  const formats = useFormats()
  const ends = bosses[0]?.schedule.endsAt
  const sharedEnd = ends && bosses.every((boss) => boss.schedule.endsAt === ends)
  return (
    <>
      <div className="today-tiles">
        {bosses.map((boss) => {
          const pokemon = boss.pokemon
          const raid = 'tier' in boss
          const shadow = raid && boss.isShadow
          const gmax = !raid && boss.isGigantamax
          const name = (language === 'pt-PT' && pokemon.namePt) || pokemon.nameEn
          const tier = raid
            ? t(`today.tiers.${boss.tier}`)
            : `${boss.stars}★ ${t(gmax ? 'versions.gmax' : 'versions.dynamax')}`
          const to = raid
            ? `/battle/raids/${encodeURIComponent(pokemon.formId + (shadow ? '_shadow' : ''))}`
            : `/pokedex/${pokemon.dex}?version=${encodeURIComponent(pokemon.formId)}`
          return (
            <Link key={boss.id} to={to} className="today-tile">
              <span className="today-tier">
                {tier}
                {boss.shinyAvailable && (
                  <span
                    role="img"
                    aria-label={t('today.shiny')}
                    title={t('today.shiny')}
                    className="today-shiny"
                  >
                    ✦
                  </span>
                )}
              </span>
              <SpriteBox src={pictureSources(pokemon, { gigantamax: gmax })} alt="" />
              <strong>{name}</strong>
              {shadow && <VersionMarker kind="shadow" />}
              <span className="today-types">
                {pokemon.types.filter(isPokemonType).map((type) => (
                  <TypeBadge key={type} type={type} />
                ))}
              </span>
              {!sharedEnd && boss.schedule.endsAt && (
                <small>
                  {t('design.endsAt', { when: formats.dayTime(new Date(boss.schedule.endsAt)) })}
                </small>
              )}
            </Link>
          )
        })}
      </div>
      {sharedEnd && (
        <p className="today-note">
          {t('design.endsAt', { when: formats.dayTime(new Date(ends)) })}
        </p>
      )}
    </>
  )
}
