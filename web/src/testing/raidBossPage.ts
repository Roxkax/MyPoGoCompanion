import type { components } from '../api/generated/schema'
import { raidRotations } from './raidRotations'

type Schemas = components['schemas']

const rotation = raidRotations.now[1]!
const move = (id: string, nameEn: string, type: string, kind: 'Fast' | 'Charged') =>
  ({ id, nameEn, namePt: null, type, kind }) as const
const shadowClaw = move('SHADOW_CLAW', 'Shadow Claw', 'ghost', 'Fast')
const shadowBall = move('SHADOW_BALL', 'Shadow Ball', 'ghost', 'Charged')
const focusBlast = move('FOCUS_BLAST', 'Focus Blast', 'fighting', 'Charged')
const lick = move('LICK', 'Lick', 'ghost', 'Fast')
const gengar = { ...rotation.pokemon, formId: 'gengar', nameEn: 'Gengar', namePt: null }
const mega: Schemas['RaidPageCounter'] = {
  pokemon: rotation.pokemon,
  isShadow: false,
  isMega: true,
  fast: lick,
  charged: shadowBall,
  fastAvailability: 'EliteTm',
  chargedAvailability: 'Normal',
  dps: 20,
  seconds: 24,
  score: 44,
  shareOfBest: 1,
}
const absol: Schemas['RaidPageCounter'] = {
  ...mega,
  pokemon: raidRotations.now[0]!.pokemon,
  isMega: false,
  isShadow: true,
  fast: move('SNARL', 'Snarl', 'dark', 'Fast'),
  charged: move('DARK_PULSE', 'Dark Pulse', 'dark', 'Charged'),
  fastAvailability: 'Normal',
  dps: 18,
  seconds: 26,
  score: 40,
  shareOfBest: 40 / 44,
}

export const raidBossPage: Schemas['RaidBossPage'] = {
  id: rotation.id,
  pokemon: rotation.pokemon,
  tier: rotation.tier,
  isShadow: false,
  shinyAvailable: rotation.shinyAvailable,
  schedule: rotation.schedule,
  event: rotation.event,
  estimatedMoves: [shadowClaw, shadowBall, focusBlast],
  counters: [mega, absol],
  catch: {
    pokemon: gengar,
    ivFloor: 10,
    stats: { attack: 261, defense: 149, stamina: 155 },
    normal: { level: 20, multiplier: 0.5974, minimumCp: 1566, perfectCp: 1644 },
    boosted: { level: 25, multiplier: 0.667934, minimumCp: 1958, perfectCp: 2055 },
  },
}

const shadow = raidRotations.now[0]!
export const shadowRaidBossPage: Schemas['RaidBossPage'] = {
  ...raidBossPage,
  id: shadow.id,
  pokemon: shadow.pokemon,
  tier: shadow.tier,
  isShadow: shadow.isShadow,
  shinyAvailable: shadow.shinyAvailable,
  event: shadow.event,
  estimatedMoves: [absol.fast, absol.charged],
  catch: {
    pokemon: shadow.pokemon,
    stats: { attack: 246, defense: 120, stamina: 163 },
    ivFloor: null,
    normal: { level: 20, multiplier: 0.5974, minimumCp: null, perfectCp: 1443 },
    boosted: { level: 25, multiplier: 0.667934, minimumCp: null, perfectCp: 1805 },
  },
}

export const pickedRaidBossPage: Schemas['RaidBossPage'] = {
  ...raidBossPage,
  counters: [
    { ...absol, seconds: 34, score: 46, shareOfBest: 1 },
    { ...mega, shareOfBest: 44 / 46 },
  ],
}

export const ownedRaidCounters: Schemas['RaidOwnedCounters'] = {
  totalCopies: 2,
  counters: [
    {
      id: 'a65c3768-e20e-4c69-a592-665a638ce578',
      cp: 2114,
      level: 31.5,
      ivs: { attack: 12, defense: 13, stamina: 15 },
      nickname: 'Test copy',
      costumeSprite: null,
      isShiny: false,
      counter: { ...absol, dps: 12, seconds: 18, score: 28, shareOfBest: 1 },
    },
  ],
}
