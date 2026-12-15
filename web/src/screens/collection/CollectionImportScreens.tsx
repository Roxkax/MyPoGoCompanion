import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams } from 'react-router'
import { ApiError } from '../../api/client'
import { useAuth } from '../../auth/authContext'
import { Card } from '../../ui/Card'
import {
  importing,
  importKey,
  maxCsvBytes,
  reportPath,
  uploadCsv,
  useImportReport,
  type ImportReport,
} from './imports'
import './collection-import.css'

export function CollectionHome() {
  const { t } = useTranslation()
  const { data, isPending, isError, refetch } = useImportReport()
  return (
    <Card className="collection-import" as="section" aria-label={t('titles.collection')}>
      {isPending ? (
        <p role="status">{t('collectionImport.loading')}</p>
      ) : isError ? (
        <>
          <p role="alert">{t('collectionImport.loadError')}</p>
          <button
            className="button collection-secondary"
            type="button"
            onClick={() => void refetch()}
          >
            {t('collectionImport.retry')}
          </button>
        </>
      ) : data ? (
        <>
          <p>
            {importing(data)
              ? t('collectionImport.running')
              : data.status === 'Done'
                ? t('collectionImport.imported', { count: data.importedCount })
                : t('collectionImport.failed')}
          </p>
          <Link className="button" to={reportPath(data.id)}>
            {importing(data) ? t('collectionImport.viewProgress') : t('titles.importReport')}
          </Link>
        </>
      ) : (
        <>
          <p>{t('collectionImport.intro')}</p>
          <Link className="button" to="/collection/upload">
            {t('collectionImport.upload')}
          </Link>
        </>
      )}
    </Card>
  )
}

export function CollectionUpload() {
  const { t } = useTranslation()
  return (
    <Card className="collection-import" as="section" aria-labelledby="upload-heading">
      <h2 id="upload-heading">{t('collectionImport.upload')}</h2>
      <UploadForm />
    </Card>
  )
}

function UploadForm({ retryOfId }: { retryOfId?: string }) {
  const { t } = useTranslation()
  const { state, session } = useAuth()
  const navigate = useNavigate()
  const query = useQueryClient()
  const [file, setFile] = useState<File>()
  const tooLarge = !!file && file.size > maxCsvBytes
  const upload = useMutation({
    mutationFn: async (selected: File) =>
      uploadCsv(selected, await session.getAccessToken(), retryOfId),
    onSuccess: (report) => {
      if (state.status === 'signedIn') {
        query.setQueryData(importKey(state.user.id), report)
        query.setQueryData(importKey(state.user.id, report.id), report)
      }
      void navigate(reportPath(report.id), { replace: true })
    },
  })
  const status = upload.error instanceof ApiError ? upload.error.status : undefined
  const uploadIssue =
    status === 400 || status === 415
      ? 'invalidCsv'
      : status === 413
        ? 'tooLarge'
        : status === 422
          ? 'sourceMismatch'
          : status === 409
            ? retryOfId
              ? 'retryUnavailable'
              : 'existingImport'
            : status === 503
              ? 'busy'
              : 'uploadError'

  return (
    <form
      onSubmit={(event) => {
        event.preventDefault()
        if (file && !tooLarge && !upload.isPending) upload.mutate(file)
      }}
    >
      <p id="csv-help">
        {t(retryOfId ? 'collectionImport.retryHelp' : 'collectionImport.fileHelp')}
      </p>
      <label htmlFor="genie-csv">{t('collectionImport.file')}</label>
      <input
        id="genie-csv"
        type="file"
        accept=".csv,text/csv"
        aria-describedby="csv-help"
        required
        disabled={upload.isPending}
        onChange={(event) => {
          setFile(event.currentTarget.files?.[0])
          upload.reset()
        }}
      />
      {tooLarge || upload.isError ? (
        <p role="alert">{t(`collectionImport.errors.${tooLarge ? 'tooLarge' : uploadIssue}`)}</p>
      ) : null}
      {status === 409 ? <Link to="/collection">{t('titles.collection')}</Link> : null}
      <button className="button" type="submit" disabled={!file || tooLarge || upload.isPending}>
        {t(
          upload.isPending
            ? 'collectionImport.uploading'
            : retryOfId
              ? 'collectionImport.retrySkipped'
              : 'collectionImport.start',
        )}
      </button>
    </form>
  )
}

const steps = ['Queued', 'Reading', 'Matching', 'Saving'] as const
const pageSize = 50
const rowReasons = [
  'InvalidRow',
  'InvalidStats',
  'InvalidDetails',
  'UnknownSpecies',
  'UnknownForm',
  'UnknownCostume',
  'AmbiguousForm',
  'UnknownMove',
] as const

export function CollectionImportReport() {
  const { id } = useParams()
  const { t } = useTranslation()
  const { data, isPending, isError, refetch } = useImportReport(id)

  if (isPending || isError || !data) {
    return (
      <Card className="collection-import">
        {isPending ? (
          <p role="status">{t('collectionImport.loading')}</p>
        ) : (
          <>
            <p role="alert">
              {t(isError ? 'collectionImport.loadError' : 'collectionImport.missing')}
            </p>
            {isError ? (
              <button
                className="button collection-secondary"
                type="button"
                onClick={() => void refetch()}
              >
                {t('collectionImport.retry')}
              </button>
            ) : null}
          </>
        )}
      </Card>
    )
  }

  return importing(data) ? (
    <ImportProgress report={data} />
  ) : (
    <ImportResult key={data.id} report={data} />
  )
}

function ImportProgress({ report }: { report: ImportReport }) {
  const { t } = useTranslation()
  const step =
    report.status === 'Comparing' ? 2 : steps.findIndex((status) => status === report.status)
  return (
    <Card className="collection-import" as="section" aria-labelledby="import-progress-heading">
      <h2 id="import-progress-heading">{t('collectionImport.running')}</h2>
      <progress aria-labelledby="import-progress-heading" value={step + 1} max={steps.length} />
      <ol className="collection-steps" aria-live="polite">
        {steps.map((status, index) => (
          <li
            key={status}
            aria-current={index === step ? 'step' : undefined}
            data-complete={index < step}
          >
            {t(`collectionImport.steps.${status}`)}
          </li>
        ))}
      </ol>
      {report.rowCount > 0 ? <p>{t('collectionImport.rows', { count: report.rowCount })}</p> : null}
      <p>{t('collectionImport.leave')}</p>
    </Card>
  )
}

function ImportResult({ report }: { report: ImportReport }) {
  const { t } = useTranslation()
  const [visible, setVisible] = useState(pageSize)
  const issue =
    report.error === 'invalidCsv' ||
    report.error === 'noMatches' ||
    report.error === 'sourceMismatch' ||
    report.error === 'nothingRecovered'
      ? report.error
      : report.error === 'existingImport'
        ? 'retryUnavailable'
        : 'processingFailed'
  return (
    <Card className="collection-import" as="section" aria-labelledby="import-result-heading">
      <h2 id="import-result-heading">
        {t(report.status === 'Done' ? 'collectionImport.complete' : 'collectionImport.failed')}
      </h2>
      {report.status === 'Done' ? (
        <p>{t('collectionImport.imported', { count: report.importedCount })}</p>
      ) : (
        <>
          <p role="alert">{t(`collectionImport.errors.${issue}`)}</p>
          {report.retryOfId ? (
            <Link className="button" to={reportPath(report.retryOfId)}>
              {t('collectionImport.previousReport')}
            </Link>
          ) : (
            <Link className="button" to="/collection/upload">
              {t('collectionImport.upload')}
            </Link>
          )}
        </>
      )}
      {report.status === 'Done' && report.unrecognisedCount > 0 ? (
        <UploadForm retryOfId={report.id} />
      ) : null}
      {report.retryOfId && report.status === 'Done' ? (
        <Link to={reportPath(report.retryOfId)}>{t('collectionImport.previousReport')}</Link>
      ) : null}
      {report.unrecognisedCount > 0 ? (
        <>
          <h3>{t('collectionImport.unrecognised', { count: report.unrecognisedCount })}</h3>
          <ul className="collection-unrecognised">
            {report.unrecognisedRows.slice(0, visible).map((row) => {
              const reason = rowReasons.find((code) => code === row.reason)
              return (
                <li key={row.row}>
                  <strong>
                    {t('collectionImport.row', { row: row.row })}
                    {row.name && ` · ${row.name}`}
                  </strong>
                  <span>
                    {[
                      row.form,
                      row.cp == null ? null : `CP ${row.cp}`,
                      reason ? t(`collectionImport.reasons.${reason}`) : row.reason,
                    ]
                      .filter(Boolean)
                      .join(' · ')}
                  </span>
                </li>
              )
            })}
          </ul>
          {report.unrecognisedRows.length > visible ? (
            <button
              className="button collection-secondary"
              type="button"
              onClick={() => setVisible(visible + pageSize)}
            >
              {t('collectionImport.more')}
            </button>
          ) : null}
        </>
      ) : null}
    </Card>
  )
}
