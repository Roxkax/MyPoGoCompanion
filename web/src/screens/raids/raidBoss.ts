import type { Schemas } from '../../api/client'
import { cpOf, type Spread, type Stats } from '../../pokemon/page'

export function raidBossLink({ id, pokemon, isShadow }: Schemas['LiveRaidBoss']): string {
  const boss = encodeURIComponent(pokemon.formId + (isShadow ? '_shadow' : ''))
  return `/battle/raids/${boss}?rotation=${encodeURIComponent(id)}`
}

/** Find every spread at the selected level and verified encounter floor that matches the CP. */
export function raidCatchSpreads(stats: Stats, cpm: number, cp: number, floor: number): Spread[] {
  if (!Number.isSafeInteger(cp)) return []
  const matches: Spread[] = []
  for (let attack = floor; attack <= 15; attack++) {
    for (let defense = floor; defense <= 15; defense++) {
      for (let stamina = floor; stamina <= 15; stamina++) {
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
