import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import type { Schemas } from '../../api/client'
import { useCurrentLanguage, useFormats } from '../../i18n/languageContext'
import { Card } from '../../ui/Card'
import { isPokemonType, type PokemonType } from '../../ui/pokemonTypes'
import { raidCatchSpreads } from './raidBoss'

const weatherByType = {
  normal: 'partlyCloudy',
  fire: 'sunny',
  water: 'rainy',
  electric: 'rainy',
  grass: 'sunny',
  ice: 'snow',
  fighting: 'cloudy',
  poison: 'cloudy',
  ground: 'sunny',
  flying: 'windy',
  psychic: 'windy',
  bug: 'rainy',
  rock: 'partlyCloudy',
  ghost: 'fog',
  dragon: 'windy',
  dark: 'fog',
  steel: 'snow',
  fairy: 'cloudy',
} as const satisfies Record<PokemonType, string>

export function RaidCatchSection({
  caught,
  foughtId,
  shiny,
}: {
  caught: Schemas['RaidCatch'] | null
  foughtId: string
  shiny: boolean
}) {
  const { t } = useTranslation()
  const language = useCurrentLanguage()
  const formats = useFormats()
  const [boosted, setBoosted] = useState(false)
  if (!caught) {
    return (
      <Card as="section" id="raid-catch" className="raid-panel" aria-label={t('raidPage.catch')}>
        <h2>{t('raidPage.catch')}</h2>
        <p>{t('raidPage.noCatch')}</p>
      </Card>
    )
  }
  const { pokemon, ivFloor, normal, boosted: weather } = caught
  const level = boosted ? weather : normal
  const weatherNames = [
    ...new Set(pokemon.types.filter(isPokemonType).map((type) => weatherByType[type])),
  ]
  const conditions = new Intl.ListFormat(language, { type: 'disjunction' }).format(
    weatherNames.map((weather) => t(`raidPage.weather.${weather}`)),
  )

  return (
    <Card as="section" id="raid-catch" className="raid-panel" aria-label={t('raidPage.catch')}>
      <h2>{t('raidPage.catch')}</h2>
      {pokemon.formId !== foughtId && (
        <p>
          {t('raidPage.catchForm', {
            name: (language === 'pt-PT' && pokemon.namePt) || pokemon.nameEn,
          })}
        </p>
      )}
      {shiny && <p>✦ {t('today.shiny')}</p>}
      <dl className="raid-catch-cp">
        <div>
          <dt>{t('raidPage.cpNormal', { level: normal.level })}</dt>
          <dd>{formats.number(normal.perfectCp)}</dd>
        </div>
        <div>
          <dt>{t('raidPage.cpBoosted', { level: weather.level })}</dt>
          <dd>{formats.number(weather.perfectCp)}</dd>
          {conditions && <small>{conditions}</small>}
        </div>
        {ivFloor !== null && level.minimumCp !== null && (
          <div>
            <dt>{t('raidPage.floor', { iv: ivFloor })}</dt>
            <dd>{formats.number(level.minimumCp)}</dd>
          </div>
        )}
      </dl>
      {ivFloor === null ? (
        <p>{t('raidPage.unknownIvFloor')}</p>
      ) : (
        <RaidIvChecker
          caught={caught}
          ivFloor={ivFloor}
          boosted={boosted}
          setBoosted={setBoosted}
        />
      )}
    </Card>
  )
}

function RaidIvChecker({
  caught,
  ivFloor,
  boosted,
  setBoosted,
}: {
  caught: Schemas['RaidCatch']
  ivFloor: number
  boosted: boolean
  setBoosted: (boosted: boolean) => void
}) {
  const { t } = useTranslation()
  const formats = useFormats()
  const [input, setInput] = useState('')
  const { normal, boosted: weather } = caught
  const level = boosted ? weather : normal
  const entered = input.trim()
  const cp = /^(?:\d+|\d{1,3}(?:[,. \u00a0\u202f]\d{3})+)$/.test(entered)
    ? Number(entered.replace(/[^0-9]/g, ''))
    : NaN
  const matches = raidCatchSpreads(caught.stats, level.multiplier, cp, ivFloor)
  const hundo = matches.some(({ attack, defense, stamina }) => attack + defense + stamina === 45)

  return (
    <>
      <div className="raid-catch-inputs">
        <label>
          {t('raidPage.checkCp')}
          <input
            type="text"
            inputMode="numeric"
            value={input}
            onChange={(event) => setInput(event.target.value)}
          />
        </label>
        <label>
          <input
            type="checkbox"
            checked={boosted}
            onChange={(event) => setBoosted(event.target.checked)}
          />
          {t('raidPage.boosted')}
        </label>
      </div>
      {input.trim() && (
        <div role="status">
          <p>
            {matches.length === 0
              ? t('raidPage.noSpreads')
              : t('raidPage.spreads', { count: matches.length }) +
                ' · ' +
                t(
                  hundo
                    ? matches.length === 1
                      ? 'raidPage.hundo'
                      : 'raidPage.possibleHundo'
                    : 'raidPage.notHundo',
                )}
          </p>
          {matches.length > 0 && (
            <ul className="raid-spreads" aria-label={t('raidPage.ivOrder')}>
              {matches.map(({ attack, defense, stamina }) => (
                <li key={`${attack}/${defense}/${stamina}`}>
                  <strong>
                    {attack} / {defense} / {stamina}
                  </strong>
                  <span>{formats.percent((attack + defense + stamina) / 45)}</span>
                </li>
              ))}
            </ul>
          )}
        </div>
      )}
    </>
  )
}
