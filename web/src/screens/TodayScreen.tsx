import { useEffect, useState, type ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { $api, type Schemas } from '../api/client'
import { ApiStatus } from '../components/ApiStatus'
import { Icon } from '../components/icons'
import { useFormats } from '../i18n/languageContext'
import { TabScreen } from '../layout/Screen'
import { useIsDesktop } from '../layout/useMediaQuery'
import { BossTiles } from './today/BossTiles'
import { EggResearchRow } from './today/EggResearch'
import { EventList } from './today/EventList'
import { Feed } from './today/Feed'
import '../styles/today.css'

const raidTiers: readonly Schemas['RaidTier'][] = [
  'LegendaryMega',
  'Elite',
  'FiveStar',
  'Mega',
  'ThreeStar',
  'OneStar',
]

const minute = 60_000
const refresh = { staleTime: minute, refetchInterval: minute }

function Section({
  title,
  action,
  children,
}: {
  title: string
  action?: ReactNode
  children: ReactNode
}) {
  return (
    <section aria-label={title}>
      <div className="today-section-head">
        <h2>{title}</h2>
        {action}
      </div>
      {children}
    </section>
  )
}

export function TodayScreen() {
  const desktop = useIsDesktop()
  const { t } = useTranslation()
  const formats = useFormats()
  const [now, setNow] = useState(() => new Date())
  const [allMax, setAllMax] = useState(false)
  useEffect(() => {
    const timer = window.setInterval(() => setNow(new Date()), minute)
    return () => window.clearInterval(timer)
  }, [])
  const timeZone = Intl.DateTimeFormat().resolvedOptions().timeZone
  const params = { params: { query: { timeZone } } }
  const raids = $api.useQuery('get', '/raids', params, refresh)
  const max = $api.useQuery('get', '/max-battles', params, refresh)
  const events = $api.useQuery(
    'get',
    '/events',
    { params: { query: { timeZone, days: 31 } } },
    refresh,
  )
  const eggs = $api.useQuery('get', '/eggs', params, refresh)
  const research = $api.useQuery('get', '/research', params, refresh)
  return (
    <TabScreen
      title="today"
      subtitle={formats.longDay(now, desktop)}
      search
      actions={
        <Link
          to="/calendar"
          className="icon-button icon-button-soft"
          aria-label={t('nav.calendar')}
        >
          <Icon name="calendar" size={22} />
        </Link>
      }
    >
      <div className="today-grid">
        <div className="today-column">
          <Section
            title={t('today.raids')}
            action={<Link to="/battle/raids">{t('today.allBosses')}</Link>}
          >
            <Feed query={raids} empty={t('today.noRaids')}>
              {(data) =>
                data.now.length > 0 && (
                  <BossTiles
                    bosses={[...data.now].sort(
                      (a, b) => raidTiers.indexOf(a.tier) - raidTiers.indexOf(b.tier),
                    )}
                  />
                )
              }
            </Feed>
          </Section>
          <Section
            title={t('pokemon.getIt.kinds.MaxBattle')}
            action={
              max.data &&
              max.data.now.length > 3 && (
                <button
                  className="today-action"
                  aria-expanded={allMax}
                  onClick={() => setAllMax(!allMax)}
                >
                  {t(allMax ? 'today.showLess' : 'today.allMax')}
                </button>
              )
            }
          >
            <Feed query={max} empty={t('today.noMax')}>
              {(data) => {
                const sorted = [...data.now].sort((a, b) => b.stars - a.stars)
                return (
                  sorted.length > 0 && <BossTiles bosses={allMax ? sorted : sorted.slice(0, 3)} />
                )
              }}
            </Feed>
          </Section>
        </div>
        <div className="today-column">
          <Section
            title={t('today.events')}
            action={<Link to="/calendar">{t('today.openCalendar')}</Link>}
          >
            <Feed query={events} empty={t('today.noEvents')}>
              {(data) => <EventList events={data} now={now} />}
            </Feed>
          </Section>
          <Section title={t('nav.eggs')} action={<Link to="/eggs">{t('today.viewAll')}</Link>}>
            <div className="today-list">
              <Feed query={eggs} empty={t('today.noEggs')}>
                {(data) => data.length > 0 && <EggResearchRow eggs={data} />}
              </Feed>
              <Feed query={research} empty={t('today.noResearch')}>
                {(data) => data[0] && <EggResearchRow task={data[0]} />}
              </Feed>
            </div>
          </Section>
        </div>
      </div>
      <ApiStatus />
    </TabScreen>
  )
}
