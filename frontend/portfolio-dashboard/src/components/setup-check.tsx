import { Button } from '@/components/ui/button'
import { MatrixLoader } from '@/components/matrix-loader'
import { date, dateTime } from '@/lib/format'
import type { OptimizationCheck, SetupFix } from '@/lib/types'
import { cn } from '@/lib/utils'

/**
 * The setup check of a Math Optimization (AMIR-67): the instant checks of the form (`localProblems`) and the server's
 * check of the whole setup with the stored prices – every finding at once, Blocked or Warning, each with the fixes the
 * server computed. A fix changes the form only when its button is clicked. Text only (no icons).
 */
export function SetupCheckPanel({ check, stale, checking, error, localProblems, onCheck, onFix, onFit, fitting }: {
  check?: OptimizationCheck
  /** The form changed after this check. */
  stale: boolean
  checking: boolean
  error?: string
  localProblems: string[]
  /** A separate Check setup button; Solver leaves it out – Validate checks (owner, 2026-12-04, D-77). */
  onCheck?: () => void
  onFix: (fix: SetupFix) => void
  /** Fits every range at once (each kind's room, then the smallest change for clashes); shown only when something can be fitted. */
  onFit?: () => void
  /** Make it fit is waiting for the check to compute the change for a clash. */
  fitting?: boolean
}) {
  const blocked = localProblems.length > 0 || (!!check && !stale && !check.canRun)
  const status = checking ? 'Checking…'
    : localProblems.length > 0 ? 'Blocked'
    : !check ? 'Not checked yet'
    : stale ? 'Changed since the last check'
    : check.canRun ? (check.findings.length > 0 ? 'Ready, with notes' : 'Ready') : 'Blocked'
  const findings = check && !stale ? check.findings : []
  return (
    <section aria-label="Setup check" className="space-y-2">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <p className="text-sm">
          <span className="font-medium">Setup check: </span>
          <span role="status" className={cn(blocked ? 'text-destructive' : check && !stale ? 'text-foreground' : 'text-muted-foreground')}>{status}</span>
          {check && !stale && (
            <span className="text-xs text-muted-foreground">
              {' '}· {check.usable} of {check.stocks} stocks usable
              {check.periodStart && check.periodEnd && ` · ${date(check.periodStart)} – ${date(check.periodEnd)} (${check.observations} daily returns, ${check.currency})`}
              {' '}· checked {dateTime(check.checkedAtUtc)}
            </span>
          )}
        </p>
        <span className="flex gap-2">
          {onFit && (
            <Button type="button" size="sm" onClick={onFit} disabled={fitting}>{fitting && <MatrixLoader />} Make it fit</Button>
          )}
          {onCheck && (
            <Button type="button" variant="outline" size="sm" onClick={onCheck} disabled={checking}>
              {checking && <MatrixLoader />} Check setup
            </Button>
          )}
        </span>
      </div>
      {error && <p role="alert" className="text-xs text-destructive">The check failed: {error}</p>}
      {(localProblems.length > 0 || findings.length > 0) && (
        <ul className="space-y-1.5" aria-label="Findings">
          {localProblems.map((p) => <Finding key={p} severity="Blocked" area="Ranges" message={p} />)}
          {findings.map((f, i) => (
            <Finding key={i} severity={f.severity} area={f.area} message={f.message}>
              {f.fixes.map((x) => (
                <Button key={`${x.target}-${x.group}`} type="button" variant="outline" size="xs" onClick={() => onFix(x)}>
                  {x.target === 'FetchPrices' ? x.label : `Apply: ${x.label}`}
                </Button>
              ))}
            </Finding>
          ))}
        </ul>
      )}
    </section>
  )
}

function Finding({ severity, area, message, children }: { severity: 'Blocked' | 'Warning'; area: string; message: string; children?: React.ReactNode }) {
  return (
    <li className={cn('rounded-md border px-2.5 py-1.5 text-xs', severity === 'Blocked' ? 'border-destructive/40 bg-destructive/5' : 'border-warn/40')}>
      <span className={cn('font-medium', severity === 'Blocked' ? 'text-destructive' : 'text-warn')}>{severity}</span>
      <span className="text-muted-foreground"> · {area} · </span>
      {message}
      {children && <span className="mt-1 flex flex-wrap gap-1.5">{children}</span>}
    </li>
  )
}
