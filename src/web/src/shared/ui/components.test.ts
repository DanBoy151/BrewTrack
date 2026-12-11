import userEvent from '@testing-library/user-event'
import { render, screen } from '@testing-library/vue'
import { describe, expect, it } from 'vitest'
import { createMemoryHistory } from 'vue-router'
import { createAppRouter } from '../../app/router'
import KegGlass from './KegGlass.vue'
import PageHeader from './PageHeader.vue'
import SegmentedControl from './SegmentedControl.vue'
import StatTile from './StatTile.vue'

describe('the shared parts', () => {
  it('heads a screen with its title, context and actions', () => {
    render(PageHeader, { props: { title: 'Kegs', subtitle: '11 kegs' }, slots: { actions: '<button>Fill a keg</button>' } })

    expect(screen.getByRole('heading', { level: 1, name: 'Kegs' })).toBeInTheDocument()
    expect(screen.getByText('11 kegs')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Fill a keg' })).toBeInTheDocument()
  })

  it('makes a stat tile a link only when it has somewhere to go', () => {
    const router = createAppRouter(createMemoryHistory())
    render(StatTile, { props: { label: 'On tap', value: 5, to: '/taps' }, global: { plugins: [router] } })
    render(StatTile, { props: { label: 'Empty', value: 2 }, global: { plugins: [router] } })

    expect(screen.getAllByRole('link')).toHaveLength(1)
    expect(screen.getByRole('link')).toHaveAttribute('href', '/taps')
  })

  it('shows which choice is on and reports a new one', async () => {
    const options = [{ value: 'all', label: 'All' }, { value: 'empty', label: 'Empty' }]
    const view = render(SegmentedControl, { props: { label: 'Show', options, modelValue: 'all' } })

    expect(screen.getByRole('button', { name: 'All' })).toHaveAttribute('aria-pressed', 'true')
    await userEvent.click(screen.getByRole('button', { name: 'Empty' }))

    expect(view.emitted('update:modelValue')).toEqual([['empty']])
  })

  it.each([
    [9.5, 19, '50%'],
    [25, 19, '100%'],
    [0, 19, '0%'],
  ])('fills the glass for %s L of %s L', (remaining, capacity, height) => {
    render(KegGlass, { props: { label: 'level', remaining, capacity } })

    expect((screen.getByRole('img', { name: 'level' }).firstElementChild as HTMLElement).style.height).toBe(height)
  })

  it('draws no level when the volume left is unknown', () => {
    render(KegGlass, { props: { label: 'level unknown', remaining: null, capacity: 19 } })

    expect(screen.getByRole('img').firstElementChild).toBeNull()
  })
})
