import { useMemo } from 'react'
import { Combobox } from '@base-ui/react/combobox'
import { ChevronDownIcon } from 'lucide-react'
import { useBenchmarks } from '@/lib/queries'
import { BENCHMARK_GROUPS, benchmarkName, usedFor } from '@/lib/benchmarks'
import { cn } from '@/lib/utils'

/** One choice of the picker; `label` is what the closed picker shows. */
export interface BenchmarkOption { value: string; label: string; detail?: string; search: string }
interface Group { value: string; items: BenchmarkOption[] }

/**
 * The one benchmark picker (D-86): every index and ETF of the catalogue, grouped, name first (D-81), searchable, in a list
 * with a visible scroll bar. Never a single stock – a stored value that is not a benchmark stays visible, marked, so it
 * can be replaced. `extra` puts choices of the caller first (e.g. "The portfolio's benchmark").
 */
export function BenchmarkSelect({ id, value, onChange, extra = [], className, 'aria-label': ariaLabel = 'Benchmark' }: {
  id?: string
  value: string
  onChange: (value: string) => void
  extra?: BenchmarkOption[]
  className?: string
  'aria-label'?: string
}) {
  const benchmarks = useBenchmarks()
  const groups = useMemo<Group[]>(() => {
    const list = benchmarks.data ?? []
    const out: Group[] = []
    if (extra.length) out.push({ value: 'This portfolio', items: extra })
    for (const g of BENCHMARK_GROUPS) {
      const items = list.filter((b) => b.assetType === g.type).map((b): BenchmarkOption => ({
        value: b.symbol,
        label: `${benchmarkName(b)} · ${b.symbol} · ${b.currency}`,
        detail: [b.tracks ? `Tracks ${b.tracks}` : null, usedFor(b), b.hasPrices ? null : 'no prices yet – download them in Atlas'].filter(Boolean).join(' · '),
        search: `${b.name ?? ''} ${b.symbol} ${b.currency} ${b.tracks ?? ''} ${b.benchmarkOf.join(' ')}`.toLowerCase(),
      }))
      if (items.length) out.push({ value: g.label, items })
    }
    // A stored choice outside the list (a single stock from before D-86, or one not loaded yet) stays visible.
    if (value && !out.some((g) => g.items.some((o) => o.value === value))) {
      out.unshift({ value: 'Current choice', items: [{
        value, label: value,
        detail: benchmarks.data ? 'Not an index or ETF – choose a benchmark from the list' : undefined,
        search: value.toLowerCase(),
      }] })
    }
    return out
  }, [benchmarks.data, extra, value])
  const selected = useMemo(() => groups.flatMap((g) => g.items).find((o) => o.value === value) ?? null, [groups, value])

  return (
    <Combobox.Root<BenchmarkOption>
      items={groups}
      value={selected}
      onValueChange={(o) => { if (o) onChange(o.value) }}
      filter={(o, query) => query.trim() === '' || query.toLowerCase().split(/\s+/).filter(Boolean).every((t) => o.search.includes(t))}
    >
      <Combobox.Trigger id={id} aria-label={ariaLabel}
        className={cn(
          'flex h-8 w-full min-w-0 items-center justify-between gap-1.5 rounded-lg border border-input bg-transparent py-2 pr-2 pl-2.5 text-left text-sm transition-colors outline-none select-none focus-visible:border-ring focus-visible:ring-3 focus-visible:ring-ring/50 dark:bg-input/30 dark:hover:bg-input/50',
          className,
        )}>
        <span className="min-w-0 truncate">{selected?.label ?? (benchmarks.isLoading ? 'Loading benchmarks…' : 'Choose a benchmark')}</span>
        <ChevronDownIcon className="pointer-events-none size-4 shrink-0 text-muted-foreground" />
      </Combobox.Trigger>
      <Combobox.Portal>
        <Combobox.Positioner align="start" sideOffset={4} className="isolate z-50">
          <Combobox.Popup aria-label="Benchmarks"
            className="flex max-h-[min(26rem,var(--available-height))] w-[max(var(--anchor-width),22rem)] max-w-[var(--available-width)] flex-col overflow-hidden rounded-lg bg-popover text-popover-foreground shadow-md ring-1 ring-foreground/10">
            <div className="border-b p-1.5">
              <Combobox.Input placeholder="Search name, ticker, currency or what it tracks"
                className="h-8 w-full rounded-md border border-input bg-transparent px-2 text-sm outline-none placeholder:text-muted-foreground focus-visible:border-ring focus-visible:ring-2 focus-visible:ring-ring/50" />
            </div>
            <Combobox.Empty><div className="px-3 py-4 text-sm text-muted-foreground">No index or ETF matches.</div></Combobox.Empty>
            <Combobox.List className="scroll-visible min-h-0 flex-1 overflow-y-auto overscroll-contain p-1 empty:p-0">
              {(group: Group) => (
                <Combobox.Group key={group.value} items={group.items} className="pb-1 last:pb-0">
                  <Combobox.GroupLabel className="sticky top-0 z-10 bg-popover px-2 py-1.5 text-xs font-medium text-muted-foreground">{group.value}</Combobox.GroupLabel>
                  <Combobox.Collection>
                    {(o: BenchmarkOption) => (
                      <Combobox.Item key={o.value} value={o}
                        className="cursor-default rounded-md px-2 py-1.5 text-sm outline-none select-none data-highlighted:bg-accent data-highlighted:text-accent-foreground data-selected:font-medium">
                        <div className="truncate">{o.label}</div>
                        {o.detail && <div className="truncate text-xs text-muted-foreground">{o.detail}</div>}
                      </Combobox.Item>
                    )}
                  </Combobox.Collection>
                </Combobox.Group>
              )}
            </Combobox.List>
          </Combobox.Popup>
        </Combobox.Positioner>
      </Combobox.Portal>
    </Combobox.Root>
  )
}
