import type { components } from '../api/generated/schema'

type Boss = components['schemas']['LiveRaidBoss']
const schedule = { startsAt: '2026-10-27T09:00:00Z', endsAt: '2026-11-03T10:00:00Z' }
const gengar: Boss = {
  id: '23d4737f-cc22-419d-ab81-1dd66fe2a88c',
  pokemon: {
    dex: 94,
    formId: 'gengar_mega',
    nameEn: 'Mega Gengar',
    namePt: 'Mega Gengar',
    types: ['ghost', 'poison'],
    sprite: 'pm94.fMEGA',
    spriteShiny: null,
    spriteGigantamax: null,
  },
  tier: 'Mega',
  isShadow: false,
  shinyAvailable: true,
  schedule,
  event: {
    id: '76ba47f2-54ca-4f31-9654-62ad91199654',
    nameEn: 'Halloween event',
    namePt: 'Evento de Halloween',
  },
  catchFormId: 'gengar',
  perfectCp: 1644,
  weatherBoostedPerfectCp: 2055,
}
const shadow: Boss = {
  ...gengar,
  id: '0fbbce41-daf8-47a0-9bba-6dffcd617bd5',
  tier: 'ThreeStar',
  isShadow: true,
  pokemon: {
    ...gengar.pokemon,
    dex: 359,
    formId: 'absol',
    nameEn: 'Absol',
    namePt: 'Absol',
    types: ['dark'],
    sprite: null,
  },
  event: null,
  shinyAvailable: false,
  perfectCp: 1443,
  weatherBoostedPerfectCp: 1805,
  catchFormId: 'absol',
}
const upcoming: Boss = {
  ...gengar,
  id: '9f667318-d359-4927-b997-f94846cf03b9',
  tier: 'FiveStar',
  pokemon: {
    ...gengar.pokemon,
    dex: 383,
    formId: 'groudon',
    nameEn: 'Groudon',
    namePt: 'Groudon',
    types: ['ground'],
    sprite: null,
  },
  schedule: { startsAt: schedule.endsAt, endsAt: null },
  event: null,
  perfectCp: null,
  weatherBoostedPerfectCp: 2939,
  catchFormId: 'groudon',
}
const legendary: Boss = {
  ...gengar,
  id: '3d5651a3-99be-44cc-b155-4abeb5862f57',
  tier: 'LegendaryMega',
  pokemon: {
    ...gengar.pokemon,
    dex: 384,
    formId: 'rayquaza_mega',
    nameEn: 'Mega Rayquaza',
    namePt: 'Mega Rayquaza',
    types: ['dragon', 'flying'],
    sprite: null,
  },
  schedule: { startsAt: '2026-11-05T10:00:00Z', endsAt: '2026-11-09T10:00:00Z' },
  event: null,
  catchFormId: 'rayquaza',
  perfectCp: 2191,
  weatherBoostedPerfectCp: null,
}
export const raidRotations = { now: [shadow, gengar], next: [upcoming, legendary] }
