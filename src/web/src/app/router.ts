import { createRouter, createWebHistory, type RouterHistory } from 'vue-router'

/** Routes grow with each stage: competitions, ingredients and the dashboard arrive later. */
export function createAppRouter(history: RouterHistory = createWebHistory()) {
  return createRouter({
    history,
    routes: [
      { path: '/', name: 'home', component: () => import('../features/home/HomePage.vue'), meta: { wide: true } },
      {
        path: '/brews',
        name: 'brews',
        component: () => import('../features/brews/BrewCalendarPage.vue'),
        // The calendar uses the full width of the screen.
        meta: { wide: true },
      },
      {
        path: '/kegs',
        name: 'kegs',
        component: () => import('../features/kegs/KegGridPage.vue'),
        meta: { wide: true },
      },
      { path: '/taps', name: 'taps', component: () => import('../features/taps/TapBoardPage.vue'), meta: { wide: true } },
      { path: '/batches', name: 'batches', component: () => import('../features/brewfather/BatchesPage.vue'), meta: { wide: true } },
      { path: '/competitions', name: 'competitions', component: () => import('../features/competitions/CompetitionsPage.vue'), meta: { wide: true } },
      { path: '/ingredients', name: 'ingredients', component: () => import('../features/ingredients/IngredientsPage.vue'), meta: { wide: true } },
      { path: '/planner', name: 'planner', component: () => import('../features/planner/PlannerPage.vue'), meta: { wide: true } },
      { path: '/notifications', name: 'notifications', component: () => import('../features/competitions/NotificationsPage.vue') },
      { path: '/settings', name: 'settings', component: () => import('../features/settings/SettingsPage.vue') },
      { path: '/:pathMatch(.*)*', name: 'not-found', component: () => import('./NotFoundPage.vue') },
    ],
  })
}
