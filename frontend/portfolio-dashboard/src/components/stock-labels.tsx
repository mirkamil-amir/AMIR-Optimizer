import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Badge } from '@/components/ui/badge'
import { InfoTip } from '@/components/common'
import { date, dateTime } from '@/lib/format'
import { useStockLabels } from '@/lib/queries'
import type { StockLabel } from '@/lib/types'

/**
 * The labels of one stock (AMIR-65) with the numbers behind each: style, size, momentum, volatility, quality, dividend,
 * cycle and blue chip, every ranked one against the stocks of the same market. Shown on the stock page and in the
 * stock-detail panel; nothing for ETFs and indices.
 */
export function StockLabelsCard({ symbol }: { symbol: string }) {
  const labels = useStockLabels(symbol)
  // Only labels that belong to the stock currently shown.
  const data = typeof labels.data?.symbol === 'string' && labels.data.symbol.toUpperCase() === symbol.toUpperCase() ? labels.data : undefined
  if (!data || data.status === 'NotApplicable') return null
  const own = data.dimensions.filter((d) => d.label)
  const simulated = data.dimensions.some((d) => d.isSimulated)
  return (
    <Card>
      <CardHeader>
        <CardTitle className="heading-display text-base">Labels</CardTitle>
        <CardDescription>
          {data.status === 'NotComputed'
            ? 'Not computed yet: labels appear after the first daily computation from stored prices and company figures.'
            : own.length > 0
              ? <span className="flex flex-wrap gap-1.5" aria-label="Labels of this stock">{own.map((d) => <Badge key={d.dimension} variant="secondary">{d.label}</Badge>)}</span>
              : 'No label applies: the stock sits in the middle of its market on every measure, or its figures are missing.'}
        </CardDescription>
      </CardHeader>
      {data.status === 'Available' && (
        <CardContent className="space-y-3">
          <dl className="grid gap-x-6 gap-y-3 sm:grid-cols-2 xl:grid-cols-4">
            {data.dimensions.map((d) => <Dimension key={d.dimension} d={d} />)}
          </dl>
          <p className="text-xs text-muted-foreground">
            Computed {data.computedAtUtc ? dateTime(data.computedAtUtc) : ''} from stored prices and company figures
            {simulated ? ' (partly SIMULATED data)' : ''}. Ranked labels compare the stock only with the stocks of its own market that
            Matrix covers (index members): the top and bottom 30 % get a label. A description of the past, not a forecast or a
            recommendation.
          </p>
        </CardContent>
      )}
    </Card>
  )
}

function Dimension({ d }: { d: StockLabel }) {
  return (
    <div className="min-w-0">
      <dt className="text-xs text-muted-foreground"><InfoTip of={d.dimensionName}>{d.method}</InfoTip></dt>
      <dd>
        <div className="text-sm font-semibold">
          {d.label ? (d.definition ? <InfoTip of={d.label}>{d.definition}</InfoTip> : d.label) : <span className="font-normal text-muted-foreground">No label</span>}
        </div>
        <p className="text-xs leading-snug text-muted-foreground">
          {d.explanation}{d.asOf ? ` Data as of ${date(d.asOf)}.` : ''}
        </p>
      </dd>
    </div>
  )
}
