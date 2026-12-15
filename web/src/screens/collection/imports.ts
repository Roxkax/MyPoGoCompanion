import { useQuery } from '@tanstack/react-query'
import { api, apiBaseUrl, dataOrThrow, type Schemas } from '../../api/client'
import { useAuth } from '../../auth/authContext'

export type ImportReport = Schemas['ImportReportResponse']

export const maxCsvBytes = 5 * 1024 * 1024

export const reportPath = (id: string) => `/collection/imports/${id}`

export const importKey = (account: string, id?: string) =>
  ['collection-import', account, id] as const

export function importing(report?: ImportReport | null): boolean {
  return !!report && report.status !== 'Done' && report.status !== 'Failed'
}

export async function uploadCsv(
  file: File,
  token: string | null,
  retryOfId?: string,
): Promise<ImportReport> {
  const path = retryOfId ? `${reportPath(retryOfId)}/retry` : '/collection/imports'
  const response = await fetch(
    new Request(`${apiBaseUrl()}${path}`, {
      method: 'POST',
      headers: {
        'Content-Type': 'text/csv',
        ...(token ? { Authorization: `Bearer ${token}` } : {}),
      },
      body: file,
    }),
  )
  return dataOrThrow<ImportReport>({
    response,
    data: response.ok ? ((await response.json()) as ImportReport) : undefined,
  })
}

export function useImportReport(id?: string) {
  const { state } = useAuth()
  return useQuery({
    queryKey: importKey(state.status === 'signedIn' ? state.user.id : '', id),
    queryFn: async ({ signal }) => {
      const result = id
        ? await api.GET('/collection/imports/{id}', { params: { path: { id } }, signal })
        : await api.GET('/collection/imports/latest', { signal })
      return result.response.status === 404 ? null : dataOrThrow(result)
    },
    refetchInterval: ({ state }) => (importing(state.data) ? 1000 : false),
  })
}
