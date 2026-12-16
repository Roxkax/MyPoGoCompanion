import type { ReactNode } from 'react'
import { Navigate, type RouteObject } from 'react-router'
import type { AppEnvironment } from '../environment'
import type { DataKind } from '../freshness/freshness'
import type { SoonKey, TitleKey } from '../i18n/keys'
import { AppShell, type ScreenHandle } from '../layout/AppShell'
import { battleSections, filterSections } from '../layout/nav'
import { DetailScreen, TabScreen, type BackTarget, type Sections } from '../layout/Screen'
import { AllChangesScreen } from '../screens/AllChangesScreen'
import { CalendarScreen } from '../screens/calendar/CalendarScreen'
import { EventScreen } from '../screens/calendar/EventScreen'
import { CallbackRoute } from '../screens/CallbackRoute'
import { ComingSoon } from '../screens/ComingSoon'
import {
  CollectionHome,
  CollectionImportReport,
  CollectionUpload,
} from '../screens/collection/CollectionImportScreens'
import { DesignScreen } from '../screens/DesignScreen'
import { EggsScreen } from '../screens/eggs/EggsScreen'
import { FilterBuilderScreen } from '../screens/filters/FilterBuilderScreen'
import { SavedFiltersScreen } from '../screens/filters/SavedFiltersScreen'
import { KeepersScreen } from '../screens/filters/KeepersScreen'
import { NotFoundScreen } from '../screens/NotFoundScreen'
import { MoveScreen } from '../screens/moves/MoveScreen'
import { MovesScreen } from '../screens/moves/MovesScreen'
import { PokedexScreen } from '../screens/pokedex/PokedexScreen'
import { PokemonScreen } from '../screens/pokemon/PokemonScreen'
import { RaidsScreen } from '../screens/raids/RaidsScreen'
import { RouteError } from '../screens/RouteError'
import { SettingsScreen } from '../screens/SettingsScreen'
import { SignInRoute } from '../screens/SignInRoute'
import { TodayScreen } from '../screens/TodayScreen'
import { TypeChartScreen } from '../screens/type-chart/TypeChartScreen'
import { AdminOnly, SignedInOnly } from './guards'
import { ScreenSlot } from './ScreenSlot'

/*
 * Every screen's address (decision 2026-11-01): English names in lowercase whatever the app language, filters after
 * "?". Screens not built yet show "Coming soon" inside the real shell; each feature swaps in its screen here.
 * Titles and labels here are keys of the texts (titles.<key>), shown in the app's language.
 */

const battle: Sections = { label: 'battle', links: battleSections, onDesktop: true }
const filters: Sections = { label: 'filters', links: filterSections, onDesktop: true }

/** A screen not built yet: its texts (soon.<id>), its code in the design and the feature that builds it. */
function soon(id: SoonKey, screen: string, feature: string): ReactNode {
  return <ComingSoon id={id} screen={screen} feature={feature} />
}

function tab(
  frame: { title: TitleKey; desktopTitle?: TitleKey; sections?: Sections; search?: boolean },
  content: ReactNode,
): ReactNode {
  return <TabScreen {...frame}>{content}</TabScreen>
}

function detail(back: BackTarget, title: TitleKey | undefined, content: ReactNode): ReactNode {
  return (
    <DetailScreen back={back} title={title}>
      {content}
    </DetailScreen>
  )
}

/*
 * The data each screen shows, for the out-of-date warning (E01-F07): `live` is raids and events (weekly AI
 * researcher), `game` is everything from the daily import. Screens without it (Settings, Admin, sign-in, uploads,
 * saved filters) never show the warning.
 */
const live: readonly DataKind[] = ['live']
const game: readonly DataKind[] = ['game']
const both: readonly DataKind[] = ['live', 'game']

const today: BackTarget = { to: '/', label: 'today' }
const calendar: BackTarget = { to: '/calendar', label: 'calendar' }
const raids: BackTarget = { to: '/battle/raids', label: 'raids' }
const collection: BackTarget = { to: '/collection', label: 'collection' }

function screen(path: string, element: ReactNode, handle: ScreenHandle): RouteObject {
  return { path, element, handle }
}

/** The app's routes. `/design` (the component gallery) exists only on QA and local copies. */
export function appRoutes(environment: AppEnvironment): RouteObject[] {
  const children: RouteObject[] = [
    // A. Today
    { index: true, element: <TodayScreen />, handle: { data: live } satisfies ScreenHandle },
    screen('calendar', detail(today, 'calendar', <CalendarScreen />), {
      title: 'calendar',
      data: live,
    }),
    screen('calendar/:event', detail(calendar, 'event', <EventScreen />), {
      title: 'event',
      data: live,
    }),
    screen('eggs', detail(today, 'eggs', <EggsScreen />), {
      title: 'eggs',
      data: live,
    }),

    // B. Pokédex
    screen('pokedex', <PokedexScreen />, { title: 'pokedex', data: game }),
    screen('pokedex/moves', <MovesScreen />, { title: 'moves', data: game }),
    screen('pokedex/moves/:move', <MoveScreen />, { title: 'move', data: both }),
    screen('pokedex/types', <TypeChartScreen />, { title: 'typeChart', data: game }),
    screen('pokedex/:pokemon', <PokemonScreen />, { title: 'pokemon', data: both }),

    // C. Battle
    { path: 'battle', element: <Navigate to="/battle/raids" replace /> },
    screen('battle/raids', tab({ title: 'battle', sections: battle }, <RaidsScreen />), {
      title: 'raids',
      data: both,
    }),
    screen(
      'battle/raids/:boss',
      detail(raids, undefined, soon('raidBoss', 'C2', 'E08-F02 Raid boss page')),
      { title: 'raidBoss', data: both },
    ),
    { path: 'battle/tiers', element: <Navigate to="/battle/tiers/great-league" replace /> },
    ...['battle/tiers/raids/:type?', 'battle/tiers/:league'].map((path) =>
      screen(
        path,
        tab({ title: 'battle', sections: battle }, soon('tierLists', 'C3', 'E08-F03 Tier lists')),
        { title: 'tierLists', data: game },
      ),
    ),
    screen(
      'battle/teams',
      tab({ title: 'battle', sections: battle }, soon('teams', 'C4', 'E08-F04 Best team')),
      { title: 'teams', data: both },
    ),

    // D. Filters
    screen('filters', tab({ title: 'filters', sections: filters }, <KeepersScreen />), {
      title: 'filters',
      data: game,
    }),
    screen(
      'filters/builder',
      tab({ title: 'filters', sections: filters }, <FilterBuilderScreen />),
      { title: 'filterBuilder', data: game },
    ),
    screen(
      'filters/saved',
      tab(
        { title: 'filters', sections: filters },
        <SignedInOnly feature="savedFilters">
          <SavedFiltersScreen />
        </SignedInOnly>,
      ),
      { title: 'savedFilters' },
    ),

    // E. Collection (signed in only)
    screen(
      'collection',
      tab(
        { title: 'collection' },
        <SignedInOnly feature="collection">
          <CollectionHome />
        </SignedInOnly>,
      ),
      { title: 'collection', data: game, personal: true },
    ),
    screen(
      'collection/upload',
      detail(
        collection,
        'upload',
        <SignedInOnly feature="collection">
          <CollectionUpload />
        </SignedInOnly>,
      ),
      { title: 'upload' },
    ),
    screen(
      'collection/imports/:id',
      detail(
        collection,
        'importReport',
        <SignedInOnly feature="collection">
          <CollectionImportReport />
        </SignedInOnly>,
      ),
      { title: 'importReport' },
    ),
    {
      path: 'collection/imports/:id/changes',
      handle: { title: 'allChanges' } satisfies ScreenHandle,
      Component: AllChangesScreen,
    },

    // F. Me
    {
      path: 'sign-in',
      element: <SignInRoute />,
      handle: { title: 'signIn' } satisfies ScreenHandle,
    },
    screen('settings', <SettingsScreen />, { title: 'settings', hideTabBar: true }),

    // G. Admin (admins only; everyone else gets "Page not found"). Back returns to where the admin came from (the
    // profile menu or the sidebar): a fixed "‹ Settings" would bounce between Admin and Settings, which both hide the
    // phone's tab bar. The design's "‹ Settings" fits once Settings has its Admin row (E09-F01).
    screen(
      'admin',
      detail(
        'history',
        'admin',
        <AdminOnly>{soon('dataStatus', 'G1', 'E10-F01 Data status and re-run')}</AdminOnly>,
      ),
      { title: 'admin', hideTabBar: true },
    ),
    screen(
      'admin/entries',
      detail(
        'history',
        'admin',
        <AdminOnly>{soon('entries', 'G2', 'E10-F02 Fix fetched entries')}</AdminOnly>,
      ),
      { title: 'admin', hideTabBar: true },
    ),

    // Google sends people back here after signing in.
    screen('auth/callback', <CallbackRoute />, { title: 'signingIn', hideTabBar: true }),
  ]

  if (environment.kind !== 'production') {
    children.push(screen('design', <DesignScreen />, { title: 'designSystem' }))
  }

  children.push(screen('*', <NotFoundScreen />, { title: 'pageNotFound' }))

  // A screen that breaks shows "Something went wrong" inside the frame (the slot's error screen); the outer one is
  // for the rare break in the frame itself.
  return [
    {
      path: '/',
      element: <AppShell environment={environment} />,
      errorElement: <RouteError />,
      children: [
        {
          element: <ScreenSlot environment={environment} />,
          errorElement: <RouteError />,
          children,
        },
      ],
    },
  ]
}
