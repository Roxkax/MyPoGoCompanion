import type { Schemas } from '../../api/client'
import { cpOf, type Spread, type Stats } from '../../pokemon/page'

export function raidBossLink({ id, pokemon, isShadow }: Schemas['LiveRaidBoss']): string {
  const boss = encodeURIComponent(pokemon.formId + (isShadow ? '_shadow' : ''))
  return `/battle/raids/${boss}?rotation=${encodeURIComponent(id)}`
}

/** Raid encounters have a 10/10/10 floor. Every spread at the selected catch level can match the CP. */
export function raidCatchSpreads(stats: Stats, cpm: number, cp: number): Spread[] {
  if (!Number.isSafeInteger(cp)) return []
  const matches: Spread[] = []
  for (let attack = 10; attack <= 15; attack++) {
    for (let defense = 10; defense <= 15; defense++) {
      for (let stamina = 10; stamina <= 15; stamina++) {
        if (
          cpOf(stats.attack + attack, stats.defense + defense, stats.stamina + stamina, cpm) === cp
        ) {
          matches.push({ attack, defense, stamina })
        }
      }
    }
  }
  return matches
}
