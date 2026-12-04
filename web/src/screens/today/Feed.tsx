import type { ReactNode } from 'react'
import { useTranslation } from 'react-i18next'

/** Keep each live feed usable while another is loading or being retried. */
export function Feed<T>({
  query,
  children,
  empty,
}: {
  query: { data?: T; isError: boolean; refetch: () => Promise<unknown> }
  children: (data: T) => ReactNode
  empty: string
}) {
  const { t } = useTranslation()
  if (query.data !== undefined) {
    return children(query.data) || <p className="today-note">{empty}</p>
  }
  if (query.isError) {
    return (
      <p className="today-note">
        {t('today.unavailable')}{' '}
        <button type="button" className="today-action" onClick={() => void query.refetch()}>
          {t('apiStatus.tryAgain')}
        </button>
      </p>
    )
  }
  return <p className="today-note">{t('today.loading')}</p>
}
