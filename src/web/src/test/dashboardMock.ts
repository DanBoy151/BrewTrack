import { http, HttpResponse } from 'msw'
import type { Dashboard } from '../features/home/dashboardApi'
import { problem } from './helpers'
import { server } from './setup'

/**
 * A dashboard response for the home screen tests, with every widget filled in. A test changes what it cares about. The shapes are the
 * generated API types, so a change to the response breaks the build here first.
 */
export const GENERATED_AT = '2026-11-18T09:00:00Z'

type Calendar = NonNullable<Dashboard['calendar']['data']>

export function dashboardFixture(): Dashboard {
  const weeks = ['2026-11-16', '2026-11-23', '2026-11-30', '2026-12-07', '2026-12-14'].map((weekStart, i) => ({
    weekStart,
    isoYear: 2026,
    isoWeek: 47 + i,
    month: weekStart.slice(0, 7),
    isCurrent: i === 0,
  }))
  const calendar: Calendar = {
    from: '2026-11-16',
    to: '2026-12-14',
    weeks,
    fermenters: [{ id: 'f1', name: 'Fermzilla', type: 'conical', capacityL: 30, pressureCapable: true, tempControlled: false, notes: null, sortOrder: 0, retiredAt: null, version: '1' }],
    brews: [
      {
        id: 'b1', name: 'Hazy IPA', style: 'Hazy IPA', colour: '#d9a441', fermenterId: 'f1', startWeek: '2026-11-16', durationWeeks: 3, endWeek: '2026-12-07',
        volumeL: 20, notes: null, source: 'manual', bfBatchId: null, bfRecipeId: null, isDone: false, deletedAt: null, version: '1',
      },
    ],
    overlaps: [],
    unscheduled: [],
    unscheduledCount: 0,
    layers: { deadlines: [{ kind: 'shipping_deadline', date: '2026-12-01', weekStart: '2026-11-30', competitionId: 'c1', competitionName: 'State Cup', label: 'Ship by: State Cup', isManual: false }] },
  } as Calendar

  return {
    generatedAt: GENERATED_AT,
    today: '2026-11-18',
    currentMonday: '2026-11-16',
    providers: {
      state: 'ok',
      error: null,
      data: [{ id: 'brewfather', name: 'Brewfather', state: 'healthy', lastSuccessAt: '2026-11-18T08:00:00Z', lastError: null, syncing: false, lastAttemptAt: '2026-11-18T08:00:00Z' }],
    },
    calendar: { state: 'ok', error: null, data: calendar },
    taps: {
      state: 'ok',
      error: null,
      data: {
        locations: [
          {
            id: 'l1', name: 'Kitchen', retiredAt: null,
            taps: [
              {
                tap: { id: 't1', name: 'Tap 1', typeId: 'ty', typeName: 'Normal', notes: null, retiredAt: null, version: '1' },
                current: {
                  assignmentId: 'a1', since: '2026-11-10T00:00:00Z', kegFill: { id: 'kf1', kegId: 'k1', kegName: 'Keg 01', volumeL: 19 },
                  beer: { brewId: 'b0', name: 'House Pale', style: 'American Pale Ale', colour: '#e0a030' }, volumeRemainingL: 7.5,
                },
                queue: [{ id: 'q1', tapId: 't1', brewId: 'b2', beerName: 'Winter Stout', colour: null, indicativeDate: null, kegFillId: null, sortOrder: 0, brewState: 'planned', notes: null, version: '1' }],
              },
              {
                tap: { id: 't2', name: 'Tap 2', typeId: 'ty', typeName: 'Normal', notes: null, retiredAt: null, version: '1' },
                current: null,
                queue: [],
              },
            ],
          },
        ],
      },
    },
    kegs: {
      state: 'ok',
      error: null,
      data: {
        emptySoonWeeks: 2,
        emptySoon: [
          {
            fill: {
              id: 'kf2', kegId: 'k2', brewId: null, label: 'Amber', beer: 'Amber Ale', colour: null, volumeL: 19, filledWeek: '2026-11-02', expectedEmptyWeek: '2026-11-30',
              estimatedEmptyAt: null, emptiedWeek: null, lastWeek: '2026-11-30', status: 'filled', notes: null, version: '1',
            },
            kegName: 'Keg 02', lastWeek: '2026-11-30', late: false, onTap: null,
          },
          {
            fill: {
              id: 'kf3', kegId: 'k3', brewId: null, label: 'Old', beer: 'Old Ale', colour: null, volumeL: 19, filledWeek: '2026-10-12', expectedEmptyWeek: '2026-11-09',
              estimatedEmptyAt: null, emptiedWeek: null, lastWeek: '2026-11-09', status: 'filled', notes: null, version: '1',
            },
            kegName: 'Keg 03', lastWeek: '2026-11-09', late: true, onTap: { tapId: 't1', tapName: 'Tap 1', fillId: 'kf3' },
          },
        ],
        loans: [
          { id: 'ln1', kegId: 'k4', kegName: 'Keg 04', borrower: 'Sam', dateOut: '2026-11-10', expectedReturn: '2026-12-20', returnedOn: null, notes: null, overdue: false, daysOverdue: 0, version: '1' },
          { id: 'ln2', kegId: 'k5', kegName: 'Keg 05', borrower: 'Alex', dateOut: '2026-10-01', expectedReturn: '2026-11-10', returnedOn: null, notes: null, overdue: true, daysOverdue: 8, version: '1' },
        ],
      },
    },
    competitions: {
      state: 'ok',
      error: null,
      data: {
        deadlinesFrom: '2026-11-18',
        deadlinesTo: '2027-01-17',
        deadlines: [
          { kind: 'shipping_deadline', date: '2026-12-01', weekStart: '2026-11-30', competitionId: 'c1', competitionName: 'State Cup', label: 'Ship by: State Cup', isManual: false },
          { kind: 'entry_deadline', date: '2026-11-19', weekStart: '2026-11-16', competitionId: 'c2', competitionName: 'Club Open', label: 'Entries close: Club Open', isManual: false },
        ],
        boty: {
          year: 2026, pointsPerMedal: { gold: 3, silver: 2, bronze: 1 }, totalPoints: 5, medals: { gold: 1, silver: 1, bronze: 0 },
          competitions: 2, entries: [], years: [2026],
        },
      },
    },
    batches: {
      state: 'ok',
      error: null,
      data: {
        batches: [
          {
            batch: {
              id: 'id-50', batchNo: 50, name: 'Hazy IPA', status: 'Fermenting', hidden: false, archived: false, brewDate: '2026-11-10', styleName: 'Hazy IPA',
              hasDrift: false, overrides: [], syncedAt: '2026-11-18T08:00:00Z',
            },
            latest: { at: '2026-11-15T09:00:00Z', sg: 1.012, temp: 18.5, comment: null, type: 'manual' },
            readingCount: 4, readingsFetchedAt: '2026-11-18T08:00:00Z',
          },
          {
            batch: {
              id: 'id-51', batchNo: 51, name: 'Dunkel', status: 'Conditioning', hidden: false, archived: false, brewDate: '2026-10-20', styleName: 'Dunkel',
              hasDrift: false, overrides: [], syncedAt: '2026-11-18T08:00:00Z',
            },
            latest: null, readingCount: 0, readingsFetchedAt: null,
          },
        ],
      },
    },
  } as unknown as Dashboard
}

export interface DashboardMock {
  dashboard: Dashboard
  requests: number
  /** Answer the next request with this problem instead of the dashboard. */
  failNext: { status: number; code: string; title: string } | null
}

export function mockDashboardApi(dashboard: Dashboard = dashboardFixture()): DashboardMock {
  const state: DashboardMock = { dashboard, requests: 0, failNext: null }
  server.use(
    http.get('*/api/dashboard', () => {
      state.requests++
      if (state.failNext) {
        const { status, code, title } = state.failNext
        state.failNext = null
        return problem(status, code, title)
      }
      return HttpResponse.json(state.dashboard)
    }),
  )
  return state
}
