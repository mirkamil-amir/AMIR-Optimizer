import { Slider } from '@base-ui/react/slider'
import { Button } from '@/components/ui/button'
import { InfoTip } from '@/components/common'
import { describeRoom, groupHolds, makeItFit, roomOf, type RangeGroup, type WeightRules } from '@/lib/group-limits'
import { cn } from '@/lib/utils'

/** A group with the text shown beside its bar (e.g. the definition of a label). */
export type RangeRow = RangeGroup & { hint?: string }

/**
 * The ranges of one kind of limit (sectors, markets, currencies or one label dimension) in Math Optimization (AMIR-66):
 * one bar per group whose two ends are its minimum and maximum, dragged or moved with the arrow keys. The part of a bar
 * above what the group's stocks can hold at the maximum weight per asset is hatched. Under the bars a summary says whether
 * the kind fits the share to invest (the server's pre-check, `lib/group-limits.ts`), with "Make it fit" when it does not.
 */
export function GroupRanges({ title, noun, groups, otherStocks, rules, onChange }: {
  title: string
  /** Plural for the summary: "sectors", "markets", "Style labels". */
  noun: string
  groups: RangeRow[]
  /** Stocks of the universe in none of these groups (e.g. without a label of this dimension). */
  otherStocks: number
  rules: WeightRules
  onChange: (groups: RangeGroup[]) => void
}) {
  const room = roomOf(groups, otherStocks, rules)
  const fixed = room.fits ? null : makeItFit(groups, otherStocks, rules)
  const canFix = !!fixed && roomOf(fixed, otherStocks, rules).fits
  const set = (key: string, min?: number, max?: number) => onChange(groups.map((g) => (g.key === key ? { ...g, min, max } : g)))
  return (
    <section aria-label={`${title} limits`} className="space-y-1.5">
      <div className="flex items-baseline justify-between gap-2">
        <h4 className="text-xs font-medium">{title}</h4>
        {room.limited && (
          <Button type="button" variant="ghost" size="xs" onClick={() => onChange(groups.map((g) => ({ ...g, min: undefined, max: undefined })))}>
            Clear
          </Button>
        )}
      </div>
      <div className="space-y-1">
        {groups.map((g) => <RangeBar key={g.key} group={g} holds={groupHolds({ ...g, max: 100 }, rules)} onChange={(min, max) => set(g.key, min, max)} />)}
      </div>
      <div
        role="status"
        className={cn('flex flex-wrap items-center justify-between gap-2 rounded-md px-2 py-1 text-xs',
          room.fits ? 'text-muted-foreground' : 'bg-destructive/10 text-destructive')}
      >
        <span>{describeRoom(room, noun)}{!room.fits && !canFix && ' Raise the maximum weight per asset or add stocks.'}</span>
        {canFix && <Button type="button" variant="outline" size="xs" onClick={() => onChange(fixed!)}>Make it fit</Button>}
      </div>
    </section>
  )
}

/** One group: name and stock count, the two-ended bar, and the range as text. */
function RangeBar({ group: g, holds, onChange }: { group: RangeRow; holds: number; onChange: (min?: number, max?: number) => void }) {
  const min = g.min ?? 0
  const max = g.max ?? 100
  const text = min === 0 && max === 100 ? 'Any' : min === 0 ? `≤ ${max} %` : max === 100 ? `≥ ${min} %` : `${min}–${max} %`
  return (
    <div className="space-y-0.5">
      <div className="flex items-baseline justify-between gap-2 text-xs">
        <span className="min-w-0 truncate">
          <span className="font-medium">{g.hint ? <InfoTip of={g.name}>{g.hint}</InfoTip> : g.name}</span>
          <span className="text-muted-foreground"> · {g.stocks} stock{g.stocks === 1 ? '' : 's'} · up to {Math.round(holds)} %</span>
        </span>
        <span className={cn('shrink-0 tabular-nums', min === 0 && max === 100 && 'text-muted-foreground')}>{text}</span>
      </div>
      <Slider.Root
        value={[min, max]}
        min={0}
        max={100}
        step={1}
        largeStep={10}
        thumbCollisionBehavior="push"
        onValueChange={(v) => {
          const [lo, hi] = v as number[]
          onChange(lo > 0 ? lo : undefined, hi < 100 ? hi : undefined)
        }}
        className="w-full"
      >
        <Slider.Control className="relative flex h-5 w-full touch-none items-center select-none">
          <Slider.Track className="relative h-1.5 w-full rounded-full bg-muted">
            {holds < 100 && (
              // Above what the group's stocks can hold at the maximum weight per asset.
              <div aria-hidden className="absolute inset-y-0 right-0 rounded-r-full bg-[repeating-linear-gradient(45deg,var(--color-border)_0_2px,transparent_2px_5px)]"
                style={{ left: `${holds}%` }} />
            )}
            <Slider.Indicator className={cn('rounded-full', min === 0 && max === 100 ? 'bg-muted-foreground/30' : 'bg-primary')} />
            {[0, 1].map((i) => (
              <Slider.Thumb
                key={i}
                index={i}
                getAriaLabel={() => `${g.name} ${i === 0 ? 'minimum' : 'maximum'}`}
                getAriaValueText={(_, value) => (i === 0 ? (value === 0 ? 'no minimum' : `${value} %`) : (value === 100 ? 'no maximum' : `${value} %`))}
                className="size-3.5 rounded-full border-2 border-primary bg-background outline-none focus-visible:ring-3 focus-visible:ring-ring/50"
              />
            ))}
          </Slider.Track>
        </Slider.Control>
      </Slider.Root>
    </div>
  )
}
