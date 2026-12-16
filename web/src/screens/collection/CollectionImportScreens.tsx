import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router'
import { ApiError } from '../../api/client'
import { useAuth } from '../../auth/authContext'
import { Card } from '../../ui/Card'
import { useFormats } from '../../i18n/languageContext'
import { CollectionList } from './CollectionList'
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
  const formats = useFormats()
  return (
    <>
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
              {data.status === 'ReadyToReplace'
                ? t('collectionImport.replacementReady')
                : importing(data)
                  ? t('collectionImport.running')
                  : data.status === 'Done'
                    ? t('collectionImport.imported', { count: data.importedCount })
                    : t('collectionImport.failed')}
            </p>
            {data.status === 'Done' && (
              <p>
                {t('collectionList.lastUpload', {
                  time: formats.dayTime(new Date(data.uploadedAt)),
                })}
              </p>
            )}
            <Link className="button" to={reportPath(data.id)}>
              {importing(data) ? t('collectionImport.viewProgress') : t('titles.importReport')}
            </Link>
            {!importing(data) && (data.status === 'Done' || data.replacesId) ? (
              <Link className="button collection-secondary" to="/collection/upload?replace=1">
                {t('collectionImport.uploadNew')}
              </Link>
            ) : null}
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
      {data && (data.status === 'Done' || data.replacesId || data.retryOfId) && <CollectionList />}
    </>
  )
}

export function CollectionUpload() {
  const { t } = useTranslation()
  const [params] = useSearchParams()
  const replacing = params.get('replace') === '1'
  return (
    <Card className="collection-import" as="section" aria-labelledby="upload-heading">
      <h2 id="upload-heading">
        {t(replacing ? 'collectionImport.uploadNew' : 'collectionImport.upload')}
      </h2>
      <UploadForm action={replacing ? 'preview' : 'first'} />
    </Card>
  )
}

function UploadForm({
  action,
  reportId,
}: {
  action: 'first' | 'retry' | 'preview' | 'confirm'
  reportId?: string
}) {
  const { t } = useTranslation()
  const { state, session } = useAuth()
  const navigate = useNavigate()
  const query = useQueryClient()
  const [file, setFile] = useState<File>()
  const tooLarge = !!file && file.size > maxCsvBytes
  const uploadPath =
    action === 'preview'
      ? '/collection/imports/replacement'
      : action === 'retry'
        ? `${reportPath(reportId!)}/retry`
        : action === 'confirm'
          ? `${reportPath(reportId!)}/replace`
          : '/collection/imports'
  const upload = useMutation({
    mutationFn: async (selected: File) =>
      uploadCsv(selected, await session.getAccessToken(), uploadPath),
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
          ? action === 'confirm'
            ? 'replacementMismatch'
            : 'sourceMismatch'
          : status === 409
            ? action === 'retry'
              ? 'retryUnavailable'
              : action === 'confirm'
                ? 'previewUnavailable'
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
      <p id="csv-help">{t(`collectionImport.uploadHelp.${action}`)}</p>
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
            : `collectionImport.uploadAction.${action}`,
        )}
      </button>
    </form>
  )
}

const steps = ['Queued', 'Reading', 'Matching', 'Comparing', 'Saving'] as const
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
  const visible = report.replacesId ? steps : steps.filter((status) => status !== 'Comparing')
  const step = visible.findIndex((status) => status === report.status)
  return (
    <Card className="collection-import" as="section" aria-labelledby="import-progress-heading">
      <h2 id="import-progress-heading">{t('collectionImport.running')}</h2>
      <progress aria-labelledby="import-progress-heading" value={step + 1} max={visible.length} />
      <ol className="collection-steps" aria-live="polite">
        {visible.map((status, index) => (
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

function ChangeCounts({ report }: { report: ImportReport }) {
  const { t } = useTranslation()
  return (
    <ul className="collection-counts">
      <li>{t('collectionImport.changeCount.New', { count: report.newCount ?? 0 })}</li>
      <li>{t('collectionImport.changeCount.Gone', { count: report.goneCount ?? 0 })}</li>
      <li>{t('collectionImport.changeCount.Changed', { count: report.changedCount ?? 0 })}</li>
    </ul>
  )
}

function ImportResult({ report }: { report: ImportReport }) {
  const { t } = useTranslation()
  const [visible, setVisible] = useState(pageSize)
  if (report.status === 'ReadyToReplace') {
    return (
      <Card className="collection-import" as="section" aria-labelledby="confirm-heading">
        <h2 id="confirm-heading">{t('collectionImport.replacementReady')}</h2>
        <ChangeCounts report={report} />
        <UploadForm action="confirm" reportId={report.id} />
        <Link to="/collection">{t('titles.collection')}</Link>
      </Card>
    )
  }
  const issue =
    report.error === 'invalidCsv' ||
    report.error === 'noMatches' ||
    report.error === 'sourceMismatch' ||
    report.error === 'nothingRecovered' ||
    report.error === 'incompleteReplacement' ||
    report.error === 'previewUnavailable'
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
          {report.replacesId ? (
            <>
              <p>{t('collectionImport.currentPreserved')}</p>
              <Link className="button" to="/collection/upload?replace=1">
                {t('collectionImport.uploadNew')}
              </Link>
              <Link to={reportPath(report.replacesId)}>{t('collectionImport.previousReport')}</Link>
            </>
          ) : report.retryOfId ? (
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
        <UploadForm action="retry" reportId={report.id} />
      ) : null}
      {report.replacesId && report.status === 'Done' ? (
        <>
          <ChangeCounts report={report} />
          <Link className="button" to={`${reportPath(report.id)}/changes`}>
            {t('titles.allChanges')}
          </Link>
          <Link to={reportPath(report.replacesId)}>{t('collectionImport.previousReport')}</Link>
        </>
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
