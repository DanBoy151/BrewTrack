import type { PieOption } from './ingredientsFormat'

export interface ChartHandle {
  update(option: PieOption): void
  dispose(): void
}

/**
 * Draws a pie chart into an element with ECharts. The library is loaded on first use, so it is a separate download that only the
 * ingredient screen asks for, and only the pie, tooltip and canvas parts of it are included.
 */
export async function mountPie(element: HTMLElement, option: PieOption): Promise<ChartHandle> {
  const [core, charts, components, renderers] = await Promise.all([
    import('echarts/core'),
    import('echarts/charts'),
    import('echarts/components'),
    import('echarts/renderers'),
  ])
  core.use([charts.PieChart, components.TooltipComponent, renderers.CanvasRenderer])
  const chart = core.init(element)
  chart.setOption(option as never)
  const observer = typeof ResizeObserver === 'undefined' ? null : new ResizeObserver(() => chart.resize())
  observer?.observe(element)
  return {
    update: (next) => chart.setOption(next as never, true),
    dispose: () => {
      observer?.disconnect()
      chart.dispose()
    },
  }
}
