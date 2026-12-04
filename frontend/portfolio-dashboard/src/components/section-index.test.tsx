import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it } from 'vitest'
import { TooltipProvider } from '@/components/ui/tooltip'
import { Notice, ResultSection } from './common'
import { SectionIndexProvider, SectionJumpBar, sectionId } from './section-index'

function Page({ pageKey = 'core' }: { pageKey?: string }) {
  return (
    <TooltipProvider>
      <SectionIndexProvider pageKey={pageKey}>
        <SectionJumpBar />
        <ResultSection title="Summary" titleHidden><p>summary body</p></ResultSection>
        <ResultSection title="Holdings"><p>holdings body</p></ResultSection>
        <ResultSection title="Risk" collapsible summary="volatility 21%"><p>risk body</p></ResultSection>
        <ResultSection title="Allocation over time" collapsible defaultOpen><p>allocation body</p></ResultSection>
      </SectionIndexProvider>
    </TooltipProvider>
  )
}

const bar = () => screen.getByRole('navigation', { name: 'On this page' })

describe('section index and jump bar (AMIR-68)', () => {
  beforeEach(() => sessionStorage.clear())

  it('lists every section in page order, hidden titles included', () => {
    render(<Page />)
    expect(within(bar()).getAllByRole('link').map((a) => a.textContent)).toEqual(['Summary', 'Holdings', 'Risk', 'Allocation over time'])
    expect(within(bar()).getByRole('link', { name: 'Risk' })).toHaveAttribute('href', `#${sectionId('Risk')}`)
  })

  it('folds collapsible sections with their summary and opens them from the bar', async () => {
    render(<Page />)
    expect(screen.queryByText('risk body')).toBeNull()
    expect(screen.getByText('volatility 21%')).toBeInTheDocument()
    expect(screen.getByText('allocation body')).toBeInTheDocument()
    await userEvent.click(within(bar()).getByRole('link', { name: 'Risk' }))
    expect(screen.getByText('risk body')).toBeInTheDocument()
    expect(within(bar()).getByRole('link', { name: 'Risk' })).toHaveAttribute('aria-current', 'location')
  })

  it('remembers opened and closed sections of the page for the session', async () => {
    const first = render(<Page />)
    await userEvent.click(screen.getByRole('button', { name: 'Risk' }))
    await userEvent.click(screen.getByRole('button', { name: 'Allocation over time' }))
    first.unmount()
    render(<Page />)
    expect(screen.getByText('risk body')).toBeInTheDocument()
    expect(screen.queryByText('allocation body')).toBeNull()
  })

  it('keeps the remembered state of each page apart', async () => {
    const first = render(<Page pageKey="core" />)
    await userEvent.click(screen.getByRole('button', { name: 'Risk' }))
    first.unmount()
    render(<Page pageKey="optimize" />)
    expect(screen.queryByText('risk body')).toBeNull()
  })

  it('shows no bar for a page with fewer than three sections', () => {
    render(
      <TooltipProvider>
        <SectionIndexProvider pageKey="short">
          <SectionJumpBar />
          <ResultSection title="One"><p>1</p></ResultSection>
          <ResultSection title="Two"><p>2</p></ResultSection>
        </SectionIndexProvider>
      </TooltipProvider>,
    )
    expect(screen.queryByRole('navigation', { name: 'On this page' })).toBeNull()
  })

  it('works without a provider (no bar, folding still works)', async () => {
    render(<TooltipProvider><ResultSection title="Alone" collapsible><p>alone body</p></ResultSection></TooltipProvider>)
    expect(screen.queryByText('alone body')).toBeNull()
    await userEvent.click(screen.getByRole('button', { name: 'Alone' }))
    expect(screen.getByText('alone body')).toBeInTheDocument()
  })
})

describe('Notice levels (AMIR-68)', () => {
  it('announces an action-needed notice as an alert, with its action', () => {
    render(<Notice level="action" title="Paused by the system" action={<button type="button">Open Mandate</button>}>Nothing is traded.</Notice>)
    const alert = screen.getByRole('alert')
    expect(alert).toHaveTextContent('Action needed')
    expect(alert).toHaveTextContent('Paused by the system')
    expect(within(alert).getByRole('button', { name: 'Open Mandate' })).toBeInTheDocument()
  })

  it('announces warnings and notes as status, without the action label', () => {
    render(<><Notice level="warning" title="Stale prices" /><Notice level="note" title="How this is measured" /></>)
    const statuses = screen.getAllByRole('status')
    expect(statuses.map((s) => s.getAttribute('data-level'))).toEqual(['warning', 'note'])
    expect(screen.queryByText('Action needed')).toBeNull()
  })
})
